# 기본 틀을 강아지 이미지 세 장에 맞춰 변형한다. 정점 위치와 노멀만 바꾼다.
# 실행: blender -b --factory-startup --python morph.py -- job.json
# job.json: {"glb", "camera", "test": 점, "views": [정면, 옆, 뒤], "out": 앞말, "tune": {...}}
# 단위는 틀 그림의 픽셀(1400 그림). a = (월드 - mid) * K, 정면 x = 700 + a.x, 옆 x = 700 + a.y, 위아래 = 700 - a.z
import json
import struct
import sys
import time

import bpy
import numpy as np

T0 = time.perf_counter()
with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)
with open(JOB['camera'], encoding='utf-8') as f:
    CAM = json.load(f)
TEST, TUNE = JOB['test'], JOB.get('tune', {})
MID, K, HALF = np.array(CAM['mid']), CAM['size'] / CAM['ortho'], CAM['size'] / 2
SKIP = set(TUNE.get('skip', []))


# ---------- 읽기 ----------
def read_raw(path):
    b = open(path, 'rb').read()
    n = struct.unpack('<I', b[12:16])[0]
    j, base = json.loads(b[20:20 + n]), 28 + n
    at = j['meshes'][0]['primitives'][0]['attributes']

    def get(i):
        a, v = j['accessors'][i], j['bufferViews'][j['accessors'][i]['bufferView']]
        assert a['componentType'] == 5126 and a['type'] == 'VEC3'
        s, o = v.get('byteStride', 12), base + v.get('byteOffset', 0) + a.get('byteOffset', 0)
        return np.array([struct.unpack_from('<3f', b, o + s * k) for k in range(a['count'])])
    return get(at['POSITION']), get(at['NORMAL'])


bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=JOB['glb'])
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
arm.data.pose_position = 'REST'
body = next(o for o in bpy.data.objects if o.type == 'MESH' and o.find_armature())
bpy.context.view_layer.update()
ev = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
me = ev.to_mesh()
me.calc_loop_triangles()
MW = np.array(ev.matrix_world)
WORLD = np.array([v.co for v in me.vertices]) @ MW[:3, :3].T + MW[:3, 3]
TRI = np.array([t.vertices[:] for t in me.loop_triangles])
RAW, RAWN = read_raw(JOB['glb'])
assert len(RAW) == len(WORLD), '정점 수가 다름'
fit = np.linalg.lstsq(np.c_[RAW, np.ones(len(RAW))], WORLD, rcond=None)[0]
LIN, OFF = fit[:3], fit[3]  # 월드 = RAW @ LIN + OFF
err = np.abs(RAW @ LIN + OFF - WORLD).max() * K
assert err < 0.05, f'정점 순서가 다름 {err}'

A0 = (WORLD - MID) * K
_, first, inv = np.unique(np.round(A0, 2), axis=0, return_index=True, return_inverse=True)
inv = inv.reshape(-1)
P0, G = A0[first], inv[TRI]
G = G[(G[:, 0] != G[:, 1]) & (G[:, 1] != G[:, 2]) & (G[:, 0] != G[:, 2])]
names = {g.index: g.name for g in body.vertex_groups}


def weight(*starts):
    w = np.array([sum(g.weight for g in v.groups if names[g.group].lower().replace('r_', '').startswith(starts)) for v in body.data.vertices])
    return np.bincount(inv, w, len(P0)) / np.bincount(inv, minlength=len(P0))


W_LEG, W_TAIL, W_HEAD = weight('frontleg', 'backleg'), weight('tail'), weight('head', 'earend')
E = np.unique(np.sort(np.vstack([G[:, [0, 1]], G[:, [1, 2]], G[:, [2, 0]]]), 1), axis=0)
E2 = np.vstack([E, E[:, ::-1]])
DEG = np.maximum(np.bincount(E2[:, 0], minlength=len(P0)), 1)


def relax(v, n):
    for _ in range(n):
        v = 0.5 * v + 0.5 * np.bincount(E2[:, 0], v[E2[:, 1]], len(P0)) / DEG
    return v


# 다리와 꼬리는 고정
FREE = np.clip(1 - relax(np.clip(W_LEG * 1.2 + W_TAIL * 1.5, 0, 1), 6), 0, 1)

# ---------- 이미지 좌표를 틀 좌표로 ----------
TOP, FEET = HALF - P0[:, 2].max(), HALF - P0[:, 2].min()


def load_mask(path):
    im = bpy.data.images.load(path)
    w, h = im.size
    a = np.empty(w * h * 4, np.float32)
    im.pixels.foreach_get(a)
    return a.reshape(h, w, 4)[::-1, :, 3] > 0.5


MASK = {v: load_mask(p) for v, p in zip(('front', 'side'), JOB['views'])}
MAP = {}
for v, m in MASK.items():
    ys = np.where(m.sum(1) > 2)[0]
    MAP[v] = [ys[0], (FEET - TOP) / (ys[-1] - ys[0])]


def pt(view, name):
    return next(p for p in TEST[view] if p[1] == name)


CX = np.mean([pt('front', n)[2][0] for n in ('왼눈', '오른눈', '왼귀 바깥', '오른귀 바깥', '코')])
feet = [pt('side', n) for n in ('앞발 앞', '앞발 뒤', '뒷발 앞', '뒷발 뒤')]  # 다리를 고정하므로 앞뒤 위치는 네 발 평균에 맞춤
SX, SY = np.mean([p[2][0] for p in feet]), np.mean([p[3][0] for p in feet])


def to_z(view, y):
    return HALF - (TOP + (y - MAP[view][0]) * MAP[view][1])


def to_side(x):
    return SY + (x - SX) * MAP['side'][1] - HALF


# ---------- 화면에서 표면 찾기 ----------
def tri_hit(p, view, x, y):
    """그 픽셀에서 가장 앞에 보이는 표면의 3차원 점. 없으면 가장 가까운 정점"""
    q = np.stack([HALF + p[:, 0 if view == 'front' else 1], HALF - p[:, 2]], 1)
    depth = -p[:, 1] if view == 'front' else p[:, 0]
    a, b, c = q[G[:, 0]], q[G[:, 1]], q[G[:, 2]]
    area = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (b[:, 1] - a[:, 1])
    area = np.where(np.abs(area) < 1e-9, 1e-9, area)
    w1 = ((x - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (y - a[:, 1])) / area
    w2 = ((b[:, 0] - a[:, 0]) * (y - a[:, 1]) - (x - a[:, 0]) * (b[:, 1] - a[:, 1])) / area
    w = np.stack([1 - w1 - w2, w1, w2], 1)
    k = np.where((w >= -1e-6).all(1))[0]
    if len(k):
        t = k[np.argmax((depth[G[k]] * w[k]).sum(1))]
        return G[t], w[t]
    i = np.argmin((q[:, 0] - x) ** 2 + (q[:, 1] - y) ** 2 - 1e-3 * depth)
    return np.array([i, i, i]), np.array([1.0, 0, 0])


def mid_hit(p, x, y):
    """몸 가운데 선에서 옆 그림의 그 점에 가장 가까운 정점"""
    i = np.argmin((HALF + p[:, 1] - x) ** 2 + (HALF - p[:, 2] - y) ** 2 + (0.6 * p[:, 0]) ** 2)
    return np.array([i, i, i]), np.array([1.0, 0, 0])


at = lambda p, h: (p[h[0]] * h[1][:, None]).sum(0)

# ---------- 맞출 점: (표면 위치, 목표, 어느 축을 맞출지) ----------
side_dy = lambda n: to_side(pt('side', n)[2][0]) - (pt('side', n)[3][0] - HALF)
NOSE, STOP, EYE = side_dy('코'), side_dy('이마와 콧등 사이'), side_dy('눈')
EAR = 0 if '귀 앞' in SKIP else (side_dy('귀 앞') + side_dy('귀 뒤')) / 2
LAND = []


def add(name, hit, goal, w=1.0):
    if name not in SKIP:
        LAND.append((name, hit, np.array(goal, float), w))


def pair(left, right, dy, w=1.0):
    """좌우 한 쌍은 이미지에서 잰 값을 평균해 대칭으로"""
    l, r = pt('front', left), pt('front', right)
    half = (r[2][0] - l[2][0]) / 2 * MAP['front'][1]
    z = to_z('front', (l[2][1] + r[2][1]) / 2)
    for p, s in ((l, -1), (r, 1)):
        h = tri_hit(P0, 'front', *p[3])
        add(p[1], h, [s * half, at(P0, h)[1] + dy, z], w)


pair('왼눈', '오른눈', EYE)
pair('코 왼쪽', '코 오른쪽', NOSE)
pair('입꼬리 왼쪽', '입꼬리 오른쪽', NOSE * 0.8, 0.7)
pair('주둥이 왼쪽', '주둥이 오른쪽', NOSE * 0.6, 0.5)
pair('볼 왼쪽', '볼 오른쪽', EYE, 0.7)
pair('귀 붙는 곳 왼쪽', '귀 붙는 곳 오른쪽', EYE, 0.5)
pair('왼귀 바깥', '오른귀 바깥', EAR)
pair('왼귀 아래', '오른귀 아래', EAR)
for n, w in (('코', 1), ('입', 0.7), ('턱', 1)):
    p = pt('front', n)
    h = tri_hit(P0, 'front', *p[3])
    add(n, h, [0, at(P0, h)[1] + (NOSE if n == '코' else side_dy('턱 앞')), to_z('front', p[2][1])], w)
for n, w in (('이마와 콧등 사이', 1), ('이마 앞', 1), ('머리 위', 1), ('뒤통수', 1), ('턱과 목 사이', 0.7), ('목덜미', 0.6)):
    p = pt('side', n)
    h = mid_hit(P0, *p[3])
    s = at(P0, h)
    k = 0.6 if n == '목덜미' else 1
    add(n, h, [s[0], s[1] + side_dy(n) * k, s[2] + (to_z('side', p[2][1]) - (HALF - p[3][1])) * k], w)
for n in [q for q in ('귀 앞', '귀 뒤', '귀 뒤 아래') if any(e[1] == q for e in TEST['side'])]:  # 귀 앞뒤 폭
    p = pt('side', n)
    h = tri_hit(P0, 'side', *p[3])
    s = at(P0, h)
    m = np.argmin(((P0 - s * [-1, 1, 1]) ** 2).sum(1))
    for hh in (h, (np.array([m] * 3), np.array([1.0, 0, 0]))):
        q = at(P0, hh)
        add(n, hh, [q[0], q[1] + side_dy(n) * TUNE.get('ear_depth', 0.7), q[2] + (to_z('side', p[2][1]) - (HALF - p[3][1])) * 0.5], 0.3)
if TUNE.get('brow'):  # 눈 위 털이 앞으로 튀어나온 만큼을 줄여 옆에서도 눈이 보이게. gap = 눈보다 앞으로 나와도 되는 양(px)
    for n in ('왼눈', '오른눈'):
        q = pt('front', n)
        e = tri_hit(P0, 'front', *q[3])
        s = -1 if n == '왼눈' else 1
        for dx, up in ((-22, 42), (5, 46), (32, 38), (48, 15)):
            h = tri_hit(P0, 'front', q[3][0] + s * dx, q[3][1] - up)
            a, target = at(P0, h), at(P0, e)[1] + EYE - TUNE.get('gap', 16)
            now = a[1] + EYE
            goal = next(g for m, _, g, _ in LAND if m == n)
            add('눈썹', h, [goal[0] + (a[0] - at(P0, e)[0]), now + max(target - now, 0) * TUNE['brow'], goal[2] + up], TUNE.get('brow_w', 0.7))
p = pt('side', '등 가운데')
h = mid_hit(P0, *p[3])
add('등 가운데', h, at(P0, h) + [0, 0, (to_z('side', p[2][1]) - (HALF - p[3][1])) * 0.7], 0.7)
p = pt('side', '가슴 앞')
h = mid_hit(P0, *p[3])
add('가슴 앞', h, at(P0, h) + [0, side_dy('가슴 앞') * 0.3, 0], 0.7)

# 움직이면 안 되는 곳
rng = np.random.default_rng(0)
neck_z = HALF - pt('side', '턱과 목 사이')[3][1]
low = np.where((P0[:, 2] < neck_z - 170) & (W_HEAD < 0.05))[0]
ANCHOR = np.concatenate([rng.choice(low, 160, replace=False), rng.choice(np.where(W_TAIL > 0.5)[0], 25, replace=False)])


# ---------- 부드러운 변형 (3차원 점 보간) ----------
def solve(src, disp, w, lam):
    s = 300.0
    x = src / s
    d = np.linalg.norm(x[:, None] - x[None], axis=2)
    n = len(x)
    M = np.zeros((n + 4, n + 4))
    M[:n, :n] = -d + np.diag(lam / np.maximum(w, 1e-3))
    M[:n, n], M[:n, n + 1:], M[n, :n], M[n + 1:, :n] = 1, x, 1, x.T
    c = np.linalg.solve(M, np.vstack([disp, np.zeros((4, 3))]))

    def field(q):
        q = q / s
        return -np.linalg.norm(q[:, None] - x[None], axis=2) @ c[:n] + c[n] + q @ c[n + 1:]
    return field


# ---------- 윤곽 ----------
def tpl_mask(p, view):
    from bpy_extras import view3d_utils  # noqa: F401  (Blender 안에서만 실행)
    n = int(HALF * 2)
    q = np.stack([HALF + p[:, 0 if view == 'front' else 1], HALF - p[:, 2]], 1)[G]
    m = np.zeros((n, n), bool)
    lo, hi = np.maximum(np.floor(q.min(1)).astype(int), 0), np.minimum(np.ceil(q.max(1)).astype(int) + 1, n)
    area = (q[:, 1, 0] - q[:, 0, 0]) * (q[:, 2, 1] - q[:, 0, 1]) - (q[:, 2, 0] - q[:, 0, 0]) * (q[:, 1, 1] - q[:, 0, 1])
    keep = (q[:, :, 1].min(1) < 720) & (np.abs(area) > 1e-6)  # 머리와 등까지만 필요
    for t in np.where(keep)[0]:
        (x0, y0), (x1, y1), (a, b, c) = lo[t], hi[t], q[t]
        px, py = np.arange(x0, x1) + 0.5, (np.arange(y0, y1) + 0.5)[:, None]
        w1 = ((px - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (py - a[1])) / area[t]
        w2 = ((b[0] - a[0]) * (py - a[1]) - (px - a[0]) * (b[1] - a[1])) / area[t]
        m[y0:y1, x0:x1] |= (w1 >= -0.01) & (w2 >= -0.01) & (w1 + w2 <= 1.01)
    return m


RAY = np.arange(0, 420, 1.0)
ANG = {'front': np.radians(np.arange(-215, 36, 3.0)), 'side': np.radians(np.arange(-222, 9, 3.0))}  # 0 = 오른쪽, -90 = 위
CEN = {'front': np.array([HALF, 375.0]), 'side': np.array([255.0, 375.0])}


def radius(view, inside):
    d = np.stack([np.cos(ANG[view]), np.sin(ANG[view])], 1)
    q = CEN[view] + d[:, None] * RAY[None, :, None]
    ok = inside(q[..., 0], q[..., 1])
    r = np.where(ok.all(1), RAY[-1], RAY[np.argmin(ok, axis=1)])
    pad = np.pad(r, 4, mode='edge')  # 삐친 털은 무시: 가운데값, 그다음 평균
    r = np.median(np.lib.stride_tricks.sliding_window_view(pad, 5), 1)
    return np.convolve(r, np.ones(5) / 5, 'valid')


def img_inside(view):
    m, (y0, k) = MASK[view], MAP[view]

    def f(x, y):
        ix = (x - HALF) / k + CX if view == 'front' else (x - SY) / k + SX
        iy = (y - TOP) / k + y0
        i, j = np.clip(np.round(ix).astype(int), 0, m.shape[1] - 1), np.clip(np.round(iy).astype(int), 0, m.shape[0] - 1)
        return m[j, i]
    return f


GOAL = {v: radius(v, img_inside(v)) for v in ANG}
mirror = lambda r: (r + np.interp(-np.pi - ANG['front'], ANG['front'], r)) / 2
GOAL['front'] = mirror(GOAL['front'])


def contour(p):
    out = {}
    for v in ANG:
        m = tpl_mask(p, v)
        r = radius(v, lambda x, y: m[np.clip(y, 0, len(m) - 1).astype(int), np.clip(x, 0, len(m) - 1).astype(int)])
        out[v] = mirror(r) if v == 'front' else r
    return out


nose_ang = np.arctan2(pt('side', '코')[3][1] - CEN['side'][1], pt('side', '코')[3][0] - CEN['side'][0]) % (2 * np.pi) - 2 * np.pi


def contour_points(p, now):
    src, disp = [], []
    for v in ANG:
        d = np.stack([np.cos(ANG[v]), np.sin(ANG[v])], 1)
        ax = 0 if v == 'front' else 1
        q = np.stack([HALF + p[:, ax], HALF - p[:, 2]], 1)
        for i, (r, g) in enumerate(zip(now[v], GOAL[v])):
            if v == 'side' and abs(ANG[v][i] - nose_ang) < np.radians(14):
                continue
            s = CEN[v] + d[i] * r
            j = np.argmin(((q - s) ** 2).sum(1) + (0 if v == 'front' else 0.05 * p[:, 0] ** 2))
            u = d[i] * np.clip(g - r, -45, 45)
            m = np.zeros(3)
            m[ax], m[2] = u[0], -u[1]
            src.append(p[j])
            disp.append(m)
    return np.array(src), np.array(disp)


# ---------- 맞추기 ----------
def land_error(p):
    return {f'{n} {i}': np.linalg.norm((g - at(p, h))[[0, 2]]) for i, (n, h, g, _) in enumerate(LAND)}


p, start = P0.copy(), contour(P0)
FIELDS = []
for step in range(TUNE.get('steps', 4)):
    src = [at(p, h) for _, h, _, _ in LAND]
    disp = [g - s for (_, _, g, _), s in zip(LAND, src)]
    w = [x[3] for x in LAND]
    if step:
        cs, cd = contour_points(p, contour(p))
        src, disp, w = src + list(cs), disp + list(cd * 0.8), w + [TUNE.get('contour', 0.35)] * len(cs)
    src, disp, w = np.vstack([src, p[ANCHOR]]), np.vstack([disp, np.zeros((len(ANCHOR), 3))]), np.array(w + [1.0] * len(ANCHOR))
    _, uniq = np.unique(np.round(src, 1), axis=0, return_index=True)
    f = solve(src[uniq], disp[uniq], w[uniq], TUNE.get('soft', 0.05))
    FIELDS.append(f)
    d = f(p)
    d = (d + d[np.argmin(((p[:, None, ::2] - p[None, :, ::2] * [-1, 1]) ** 2).sum(-1) + (p[:, None, 1] - p[None, :, 1]) ** 2, 1)] * [-1, 1, 1]) / 2 if TUNE.get('mirror') else d
    p = p + d * FREE[:, None]
if TUNE.get('smooth'):  # 움직임만 부드럽게 해서 표면의 잔굴곡은 살림
    d = p - P0
    p = P0 + np.stack([relax(d[:, k], TUNE['smooth']) for k in range(3)], 1) * np.where(FREE > 0.02, 1, 0)[:, None]
end = contour(p)


# ---------- 노멀과 검사 ----------
def normals(q):
    n = np.cross(q[G[:, 1]] - q[G[:, 0]], q[G[:, 2]] - q[G[:, 0]])
    v = np.stack([np.bincount(G.ravel(), np.repeat(n[:, k], 3), len(q)) for k in range(3)], 1)
    return n, v / np.maximum(np.linalg.norm(v, axis=1), 1e-12)[:, None]


f0, n0 = normals(P0)
f1, n1 = normals(p)
cos = (f0 * f1).sum(1) / np.maximum(np.linalg.norm(f0, axis=1) * np.linalg.norm(f1, axis=1), 1e-12)
ratio = np.linalg.norm(f1, axis=1) / np.maximum(np.linalg.norm(f0, axis=1), 1e-12)
# 원래 노멀을 표면이 돌아간 만큼만 돌림
rot = np.linalg.qr(LIN.T)[0]
rot = rot @ np.diag(np.sign(np.diag(rot.T @ LIN.T)))
wn = RAWN @ rot.T
a, b = n0[inv], n1[inv]
v = np.cross(a, b)
c = (a * b).sum(1)[:, None]
wn2 = wn * c + np.cross(v, wn) + v * (v * wn).sum(1)[:, None] / np.maximum(1 + c, 1e-6)
newn = wn2 @ rot
newn /= np.maximum(np.linalg.norm(newn, axis=1), 1e-12)[:, None]

A1 = A0 + (p - P0)[inv]
WORLD1 = A1 / K + MID
raw1 = (WORLD1 - OFF) @ np.linalg.inv(LIN)
keep = np.abs(p - P0).max(1)[inv] < 1e-9
raw1[keep], newn[keep] = RAW[keep], RAWN[keep]
raw1.astype('<f4').tofile(JOB['out'] + '_pos.f32')
newn.astype('<f4').tofile(JOB['out'] + '_nor.f32')

# 칠하기에 쓸 점과 카메라: 같은 표면 점이 변형 뒤 어디로 갔는지
lo, hi = WORLD1.min(0), WORLD1.max(0)
mid1, ortho1 = (lo + hi) / 2, float((hi - lo).max() * 1.04)
K1, test1 = CAM['size'] / ortho1, json.loads(json.dumps(TEST))
for view in ('front', 'side', 'back'):
    for q in test1[view]:
        x, y = q[3]
        if view == 'back':
            flip = P0 * [-1, -1, 1]
            h = tri_hit(flip, 'front', x, y)
        else:
            h = tri_hit(P0, view, x, y)
        move = (at(p, h) - at(P0, h))
        sx = {'front': move[0], 'side': move[1], 'back': -move[0]}[view]
        base = np.array([x - HALF + sx, HALF - y + move[2]])  # 옛 카메라 단위
        ax = {'front': 0, 'side': 1, 'back': 0}[view]
        sign = -1 if view == 'back' else 1
        wx, wz = base[0] * sign / K + MID[ax], base[1] / K + MID[2]
        q[3] = [round(float(HALF + (wx - mid1[ax]) * sign * K1), 1), round(float(HALF - (wz - mid1[2]) * K1), 1)]
with open(JOB['out'] + '_points.json', 'w', encoding='utf-8') as f:
    json.dump(test1, f, ensure_ascii=False)
with open(JOB['out'] + '_camera.json', 'w', encoding='utf-8') as f:
    json.dump({'lo': lo.tolist(), 'hi': hi.tolist(), 'mid': mid1.tolist(), 'ortho': ortho1, 'size': CAM['size'], 'side': CAM['side']}, f)

H = FEET - TOP
pc = lambda x: round(float(100 * x / H), 2)
bones = {}
for bn in arm.data.bones:
    q = ((np.array(arm.matrix_world @ bn.head_local) - MID) * K)[None]
    s = q.copy()
    near = np.argsort(((P0 - q) ** 2).sum(1))[:40]
    gate = FREE[near].mean()
    for fl in FIELDS:
        s = s + fl(s) * gate
    bones[bn.name] = pc(np.linalg.norm(s - q))
e0, e1 = land_error(P0), land_error(p)
report = {
    'seconds': round(time.perf_counter() - T0, 1),
    'contour_percent': {v: [pc(np.abs(start[v] - GOAL[v]).mean()), pc(np.abs(end[v] - GOAL[v]).mean())] for v in ANG},
    'landmark_percent': [pc(np.mean(list(e0.values()))), pc(np.mean(list(e1.values())))],
    'landmarks': {k: [pc(e0[k]), pc(e1[k])] for k in e0},
    'move_max_percent': pc(np.linalg.norm(p - P0, axis=1).max()),
    'flipped_triangles': int((cos < 0).sum()), 'turned_over_60deg': int((cos < 0.5).sum()), 'triangles': len(G),
    'area_ratio_1_50_99': [round(float(x), 2) for x in np.percentile(ratio, [1, 50, 99])],
    'bones_over_2_percent': {k: v for k, v in bones.items() if v > 2}, 'bone_max': max(bones.items(), key=lambda x: x[1]),
}
with open(JOB['out'] + '_report.json', 'w', encoding='utf-8') as f:
    json.dump(report, f, ensure_ascii=False, indent=1)
print('MORPH_OK', json.dumps({k: v for k, v in report.items() if k != 'landmarks'}, ensure_ascii=False))
