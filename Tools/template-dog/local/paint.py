# 방법 B(이미지를 틀에 비추기)와 C(대표 색만 칠하기)의 색 그림을 만든다. Blender에 든 numpy만 쓴다.
# 실행: blender -b --factory-startup --python paint.py -- job.json
# job.json: {"test": points.json의 시험 하나, "glb": 틀, "camera": camera.json, "views": [정면, 옆, 뒤], "out": 앞말, "tune": {...}}
import json
import os
import sys
import time

import bpy
import numpy as np

T0 = time.perf_counter()
with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)
with open(JOB['camera'], encoding='utf-8') as f:
    CAM = json.load(f)
TEST, TUNE, N = JOB['test'], JOB.get('tune', {}), 2048
SIDE, SIZE = CAM['side'], CAM['size']


# ---------- 작은 도구 ----------
def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def load_image(img):
    w, h = img.size
    a = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(h, w, 4)


def box1(a, r, axis):
    pad = [(0, 0)] * a.ndim
    pad[axis] = (r + 1, r)
    c = np.cumsum(np.pad(a, pad, mode='edge').astype(np.float64), axis=axis)
    n = a.shape[axis]
    hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
    return ((hi - np.take(c, np.arange(n), axis=axis)) / (2 * r + 1)).astype(np.float32)


def blur(a, r):
    for _ in range(3):
        a = box1(box1(a, r, 0), r, 1)
    return a


def masked_blur(a, m, r):
    d = blur(m.astype(np.float32), r)
    return blur(a * (m[..., None] if a.ndim == 3 else m), r) / np.maximum(d[..., None] if a.ndim == 3 else d, 1e-4)


def bilinear(a, x, y):
    x, y = np.clip(x, 0, a.shape[1] - 1.001), np.clip(y, 0, a.shape[0] - 1.001)
    i, j = x.astype(np.int32), y.astype(np.int32)
    fx, fy = (x - i)[:, None], (y - j)[:, None]
    b = a if a.ndim == 3 else a[..., None]
    v = (b[j, i] * (1 - fx) + b[j, i + 1] * fx) * (1 - fy) + (b[j + 1, i] * (1 - fx) + b[j + 1, i + 1] * fx) * fy
    return v if a.ndim == 3 else v[:, 0]


def raster(xy, w, h, depth=None):
    """삼각형 번호와 무게중심 좌표. depth가 있으면 가까운(값이 큰) 쪽만 남긴다."""
    tid, bc = np.full((h, w), -1, np.int32), np.zeros((h, w, 3), np.float32)
    zb = np.full((h, w), -np.inf, np.float32) if depth is not None else None
    lo, hi = np.floor(xy.min(1) - 0.5).astype(int), np.ceil(xy.max(1) - 0.5).astype(int) + 1
    lo, hi = np.maximum(lo, 0), np.minimum(hi, (w, h))
    area = (xy[:, 1, 0] - xy[:, 0, 0]) * (xy[:, 2, 1] - xy[:, 0, 1]) - (xy[:, 2, 0] - xy[:, 0, 0]) * (xy[:, 1, 1] - xy[:, 0, 1])
    for t in np.where((np.abs(area) > 1e-9) & (hi > lo).all(1))[0]:
        (x0, y0), (x1, y1), (a, b, c) = lo[t], hi[t], xy[t]
        px, py = np.arange(x0, x1) + 0.5, (np.arange(y0, y1) + 0.5)[:, None]
        w1 = ((px - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (py - a[1])) / area[t]
        w2 = ((b[0] - a[0]) * (py - a[1]) - (px - a[0]) * (b[1] - a[1])) / area[t]
        w0 = 1 - w1 - w2
        ok = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
        if depth is not None:
            z = w0 * depth[t, 0] + w1 * depth[t, 1] + w2 * depth[t, 2]
            ok &= z > zb[y0:y1, x0:x1]
            zb[y0:y1, x0:x1][ok] = z[ok]
            continue
        tid[y0:y1, x0:x1][ok] = t
        bc[y0:y1, x0:x1][ok] = np.stack([w0, w1, w2], -1)[ok]
    return zb if depth is not None else (tid, bc)


def tps(src, dst, lam=1e-4):
    """src 점을 dst 점으로 보내는 얇은 판 스플라인 (점 사이를 부드럽게 이어 줌)"""
    src, dst = np.asarray(src, float), np.asarray(dst, float)
    c, s, n = src.mean(0), src.std(), len(src)
    p = (src - c) / s
    ker = lambda d2: 0.5 * d2 * np.log(np.maximum(d2, 1e-12))
    A = np.zeros((n + 3, n + 3))
    A[:n, :n] = ker(((p[:, None] - p[None]) ** 2).sum(-1)) + lam * np.eye(n)
    A[:n, n], A[:n, n + 1:], A[n, :n], A[n + 1:, :n] = 1, p, 1, p.T
    k = np.linalg.solve(A, np.vstack([dst, np.zeros((3, 2))]))
    step = 5  # 촘촘한 격자에서 계산해 두고 사이는 직선으로
    g = np.arange(0, SIZE + step + 1, step)
    q = (np.stack(np.meshgrid(g, g), -1).reshape(-1, 2) - c) / s
    out = ker(((q[:, None] - p[None]) ** 2).sum(-1)) @ k[:n] + k[n] + q @ k[n + 1:]
    grid = out.reshape(len(g), len(g), 2).astype(np.float32)
    return lambda x, y: bilinear(grid, x / step, y / step)


def curve(p):
    """세 점(뿌리, 가운데, 끝)을 지나는 곡선"""
    a, m, b = [np.asarray(v, float) for v in p]
    c, t = 2 * m - (a + b) / 2, np.linspace(-0.15, 1.1, 200)[:, None]
    q = (1 - t) ** 2 * a + 2 * t * (1 - t) * c + t * t * b
    d = np.gradient(q, axis=0)
    d /= np.linalg.norm(d, axis=1)[:, None]
    return q, np.stack([-d[:, 1], d[:, 0]], 1)


def lab(rgb):
    c = np.where(rgb > 0.04045, ((rgb + 0.055) / 1.055) ** 2.4, rgb / 12.92)
    x = c @ np.array([[0.4124, 0.2126, 0.0193], [0.3576, 0.7152, 0.1192], [0.1805, 0.0722, 0.9505]]) / np.array([0.9505, 1, 1.089])
    f = np.where(x > 0.008856, np.cbrt(np.maximum(x, 1e-9)), 7.787 * x + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


def pt(view, name):
    return next(p for p in TEST[view] if p[1] == name)


# ---------- 틀 읽기 ----------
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
V = np.empty(len(me.vertices) * 3, np.float32)
me.vertices.foreach_get('co', V)
V = V.reshape(-1, 3) @ MW[:3, :3].T + MW[:3, 3]
F = np.empty(len(me.loop_triangles) * 3, np.int32)
me.loop_triangles.foreach_get('vertices', F)
L = np.empty_like(F)
me.loop_triangles.foreach_get('loops', L)
UV = np.empty(len(me.loops) * 2, np.float32)
me.uv_layers[0].data.foreach_get('uv', UV)
F, UVT = F.reshape(-1, 3), UV.reshape(-1, 2)[L].reshape(-1, 3, 2)
mid, span = np.array(CAM['mid']), CAM['ortho'] / 1.04
V = (V - mid) / span  # 가운데 0, 가장 긴 쪽 1
tails = {g.index for g in body.vertex_groups if g.name.lower().startswith('tail')}
tail_v = np.array([sum(g.weight for g in v.groups if g.group in tails) for v in body.data.vertices], np.float32)

# 같은 자리의 정점을 하나로 묶은 표면 (색 번지기와 노멀용)
_, first, M = np.unique(np.round(V, 5), axis=0, return_index=True, return_inverse=True)
M = M.reshape(-1)
P, G, K = V[first], M[F], len(first)
fn = np.cross(P[G[:, 1]] - P[G[:, 0]], P[G[:, 2]] - P[G[:, 0]])
E = np.vstack([G[:, [0, 1]], G[:, [1, 2]], G[:, [2, 0]]])
E = np.unique(np.sort(E, 1), axis=0)
E = E[E[:, 0] != E[:, 1]]
if TUNE.get('link'):  # 털 조각이 서로 떨어진 틀(SampleDog)은 가까운 점끼리도 이어, 조각마다 색이 달라지지 않게 함
    from mathutils.kdtree import KDTree
    kd = KDTree(K)
    for i, p in enumerate(P):
        kd.insert(p, i)
    kd.balance()
    near_i = np.array([[i, j] for i, p in enumerate(P) for _, j, d in kd.find_n(p, 10) if j != i and d < TUNE['link']])
    E = np.unique(np.sort(np.vstack([E, near_i]), 1), axis=0)
E = np.vstack([E, E[:, ::-1]])
DEG = np.maximum(np.bincount(E[:, 0], minlength=K), 1)[:, None]


def spread(a):
    return np.stack([np.bincount(E[:, 0], a[E[:, 1], c], minlength=K) for c in range(a.shape[1])], 1) / DEG


NV = np.stack([np.bincount(G.ravel(), np.repeat(fn[:, c], 3), minlength=K) for c in range(3)], 1)
NV /= np.maximum(np.linalg.norm(NV, axis=1), 1e-12)[:, None]
for _ in range(TUNE.get('normal_smooth', 3)):
    NV = NV + spread(NV)
    NV /= np.maximum(np.linalg.norm(NV, axis=1), 1e-12)[:, None]
VAREA = np.bincount(G.ravel(), np.repeat(np.linalg.norm(fn, axis=1), 3), minlength=K)
TV = np.bincount(M, tail_v, minlength=K) / np.bincount(M, minlength=K)

tid, bc = raster(UVT * N, N, N)
MASK = tid >= 0
ti, tb = tid[MASK], bc[MASK]


def on_texels(a):
    q = a[G[ti]]
    return (q * (tb[..., None] if a.ndim == 2 else tb)).sum(1)


TP, TN, TT = on_texels(P), on_texels(NV), on_texels(TV)
TN /= np.maximum(np.linalg.norm(TN, axis=1), 1e-9)[:, None]
CLEAN = TUNE.get('clean', False)  # 틀의 색 그림을 읽지도 않음
if CLEAN:
    # 코드로 만든 잔무늬: 3차원 난수 칸을 부드럽게 이은 값
    LAT = np.random.default_rng(1).random((64, 64, 64), dtype=np.float32)

    def noise(p):
        i = np.floor(p).astype(np.int64)
        f = p - i
        f, out = f * f * (3 - 2 * f), 0
        for k in range(8):
            o = np.array([k & 1, k >> 1 & 1, k >> 2 & 1])
            n = (i + o) % 64
            out = out + np.where(o, f, 1 - f).prod(1) * LAT[n[:, 0], n[:, 1], n[:, 2]]
        return out

    DETAIL = 1 + TUNE.get('grain', 0.14) * (noise(TP * 260) * 0.6 + noise(TP * 520 + 7) * 0.4 - 0.5)
else:
    mat = body.data.materials[0].node_tree
    base = next(l.from_node.image for n in mat.nodes if n.type == 'BSDF_PRINCIPLED' for l in n.inputs['Base Color'].links)
    if base.size[0] != N:
        base.scale(N, N)
    TPL = load_image(base)[..., :3]
    TL = TPL.mean(-1)
    DETAIL = np.clip(TL / np.maximum(masked_blur(TL, MASK, 7), 0.02), 0.7, 1.12)[MASK]  # 틀의 잔털 결만

# ---------- 보낸 이미지 준비 ----------
VIEWS = {'front': (np.array([0, -1, 0]), np.array([1, 0, 0])), 'side': (np.array([SIDE, 0, 0]), np.array([0, SIDE, 0])), 'back': (np.array([0, 1, 0]), np.array([-1, 0, 0]))}
scale_px = SIZE / 1.04


def to_view(p, right):
    return SIZE / 2 + (p @ right) * scale_px, SIZE / 2 - p[:, 2] * scale_px


def prepare(path):
    a = load_image(bpy.data.images.load(path))[::-1]  # 위에서 아래로
    m = a[..., 3] > 0.5
    er = TUNE.get('erode', 5)
    inner = box1(box1(m.astype(np.float32), er, 0), er, 1) > 0.999  # 밝은 테두리를 깎음
    rgb, known = a[..., :3] * inner[..., None], inner.astype(np.float32)
    out, cov = rgb.copy(), known.copy()
    for r in (2, 4, 8, 16, 32, 64, 128):  # 안쪽 색을 바깥으로 늘림
        d = blur(known, r)
        s = blur(rgb, r) / np.maximum(d, 1e-5)[..., None]
        new = (cov < 0.5) & (d > 0.004)
        out[new], cov[new] = s[new], 1
    out[cov < 0.5] = a[..., :3][inner].mean(0)
    low = blur(out, 5)
    return out, low, blur(known, 3)


IMG = {v: prepare(p) for v, p in zip(('front', 'side', 'back'), JOB['views'])}
body_pts = {v: [p for p in TEST[v] if not (v == 'side' and p[1] in ('꼬리 가운데', '꼬리 끝'))] for v in VIEWS}
WARP = {v: tps([p[3] for p in q], [p[2] for p in q]) for v, q in body_pts.items()}

# 옆모습 꼬리: 말린 모양이 서로 달라 가운데 선을 따라 짝을 맞춤
roots = [p for p in TEST['side'] if p[1].startswith('꼬리 뿌리')]
ends = [pt('side', '꼬리 가운데'), pt('side', '꼬리 끝')]
ci, ni = curve([np.mean([p[2] for p in roots], 0)] + [p[2] for p in ends])
ct, nt = curve([np.mean([p[3] for p in roots], 0)] + [p[3] for p in ends])
width = np.linalg.norm(np.subtract(roots[0][2], roots[1][2])) / np.linalg.norm(np.subtract(roots[0][3], roots[1][3])) if len(roots) == 2 else TUNE.get('tail_width', 0.55)


def tail_map(x, y):
    q, out = np.stack([x, y], 1), np.empty((len(x), 2))
    for i in range(0, len(q), 100000):
        d = q[i:i + 100000, None] - ct[None]
        k = (d ** 2).sum(-1).argmin(1)
        off = (d[np.arange(len(k)), k] * nt[k]).sum(1) * width
        out[i:i + 100000] = ci[k] + ni[k] * off[:, None]
    return out


SHAPE = TEST.get('shape')


def oval(q, name, r, k=1.0):
    """정면 이미지 좌표에서 그 부위의 타원 안이면 1보다 작음"""
    c = pt('front', name)[2]
    return np.hypot((q[:, 0] - c[0]) / r[0], (q[:, 1] - c[1]) / r[1]) / k


def pick_color(name, r, percent):
    """보낸 정면 이미지에서 그 부위의 색"""
    a = IMG['front'][0]
    y, x = np.mgrid[0:a.shape[0], 0:a.shape[1]]
    q = a.reshape(-1, 3)[oval(np.stack([x.ravel(), y.ravel()], 1), name, r) < 0.9]
    k = q.mean(1)
    return q[k <= np.percentile(k, percent)].mean(0)


e1, e2, nose = pt('front', '왼눈')[3], pt('front', '오른눈')[3], pt('front', '코')[3]
eye = np.linalg.norm(np.subtract(e1, e2))
chin_y = (pt('front', '턱') if any(p[1] == '턱' for p in TEST['front']) else pt('front', '입'))[3][1]
neck_y = pt('front', '목 왼쪽')[3][1]
belly_y = (pt('front', '다리 사이') if any(p[1] == '다리 사이' for p in TEST['front']) else pt('front', '가슴 아래'))[3][1]
nape = pt('side', '목덜미')[3][0]


def near(x, y, c, r):
    return np.hypot(x - c[0], y - c[1]) / r


def project(p, n, tail, texel):
    """표면의 점마다 각 이미지의 색(넓은 색, 털결)과 믿을 수 있는 정도를 구한다"""
    fx, fy = to_view(p, VIEWS['front'][1])
    head = (fy < neck_y + 0.05 * SIZE) & (-p[:, 1] > 0)
    soft_neck = BLEND.get('soft_neck') if BLEND else None  # 머리와 몸의 경계를 한 줄로 자르지 않음
    if soft_neck:
        head = smooth(neck_y + soft_neck * SIZE, neck_y, fy) * smooth(-0.02, 0.06, -p[:, 1])
    res = []
    for v, (d, right) in VIEWS.items():
        for flip in ((1, -1) if v == 'side' else (1,)):
            dd = d * flip
            x, y = to_view(p, right)
            z = ZB[v, flip]
            tx, ty = to_view(p, right * (1 if v != 'side' else 1))
            hit = z[np.clip(ty, 0, SIZE - 1).astype(int), np.clip(tx, 0, SIZE - 1).astype(int)]
            face = n @ dd
            w = smooth(0.05, 0.85, face) ** 1.5 * smooth(-2.5 * TOL, -TOL, p @ dd - hit)
            fwd = -p[:, 1]
            if v == 'front':
                w = w * smooth(-0.05, 0.1, fwd) * (tail < 0.4)
                w = w * (1 + (TUNE['face_front'] - 1) * head * smooth(0.08, 0.3, face)) if 'face_front' in TUNE else np.where(head & (face > 0.2), w * 3, w)
                m = np.minimum.reduce([near(x, y, e1, eye * 0.3), near(x, y, e2, eye * 0.3), near(x, y, nose, eye * 0.42)])
                w = w * (1 + 30 * smooth(1.3, 0.8, m) * head)
            if v == 'back':
                up = smooth(neck_y + soft_neck * SIZE, neck_y, fy) if soft_neck else fy < neck_y
                w = w * (up + (1 - up) * smooth(0.05, -0.1, fwd))
            q = WARP[v](x, y)
            if v == 'side':
                k = tail > 0.5
                if k.any():
                    q[k] = tail_map(x[k], y[k])
            full, low, ok = IMG[v]
            if BLEND:
                near_hit = NEAR[v, flip][np.clip(ty, 0, SIZE - 1).astype(int), np.clip(tx, 0, SIZE - 1).astype(int)]
                sure = smooth(*BLEND['face'], face) * smooth(-2.5 * TIGHT, -TIGHT, p @ dd - near_hit)
            else:
                sure = None
            if BLEND and v == 'side':  # 옆 이미지의 눈은 쓰지 않는다. 눈은 정면 이미지가 맡고, 가려진 자리에 눈이 또 찍히는 것을 막음
                c, r = pt('side', '눈')[2], np.mean(SHAPE['eye']) * BLEND['side_eye']
                away = smooth(1.0, 1.5, np.hypot(q[:, 0] - c[0], q[:, 1] - c[1]) / r)
                w = w * away
            w = w * (0.03 + 0.97 * smooth(0.5, 1.0, bilinear(ok, q[:, 0], q[:, 1])))
            res.append((v, w.astype(np.float32), bilinear(full, q[:, 0], q[:, 1]), bilinear(low, q[:, 0], q[:, 1]), sure))
    return res


BLEND, NEAR = TUNE.get('blend'), {}
ZB, TOL = {}, TUNE.get('depth_tol', 0.012)
TIGHT = TOL * (BLEND or {}).get('tight', 1)  # 섞을 때 '가려지지 않았다'고 보는 깊이 여유
for v, (d, right) in VIEWS.items():
    x, y = to_view(P, right)
    xy = np.stack([x, y], 1)[G]
    for flip in ((1, -1) if v == 'side' else (1,)):
        ZB[v, flip] = raster(xy, SIZE, SIZE, depth=(P @ (d * flip))[G])
        if BLEND:  # 앞을 가리는 것(귀, 주둥이)의 둘레도 가려진 것으로 봄. 이미지와 틀이 조금 어긋나 옆의 색이 묻는 자리
            z = ZB[v, flip].copy()
            for _ in range(BLEND.get('guard', 0)):
                z = np.maximum.reduce([z, np.roll(z, 1, 0), np.roll(z, -1, 0), np.roll(z, 1, 1), np.roll(z, -1, 1)])
            NEAR[v, flip] = z

def gains(res):
    """겹치는 곳에서 옆 이미지에 밝기를 맞춘다"""
    g = {'side': np.ones(3)}
    sw = np.maximum(res[1][1], res[2][1])
    for i, v in ((0, 'front'), (3, 'back')):
        k = (np.minimum(res[i][1], sw) > 0.12)
        r = np.median(res[1][3][k], 0) / np.maximum(np.median(res[i][3][k], 0), 0.02) if k.sum() > 50 else np.ones(3)
        g[v] = np.clip(r, *TUNE.get('gain', [0.85, 1.18]))
    return g


def mix(res, g):
    tot = sum(r[1] for r in res)
    low = sum(r[1][:, None] * r[3] * g[r[0]] for r in res) / np.maximum(tot, 1e-6)[:, None]
    sharp = [r[1] ** 4 for r in res]
    high = sum(s[:, None] * (r[2] - r[3]) for s, r in zip(sharp, res)) / np.maximum(sum(sharp), 1e-9)[:, None]
    return low, high, tot


# 표면 정점의 색과 안 보이는 곳 채우기
vres = project(P, NV, TV, False)
GAIN = gains(vres)
vlow, _, vtot = mix(vres, GAIN)
known = np.clip(vtot / 0.15, 0, 1)[:, None]
fill = np.where(known > 0.5, vlow, np.average(vlow, axis=0, weights=VAREA * known[:, 0]))
for _ in range(600):
    fill = known * vlow + (1 - known) * spread(fill)
T1 = time.perf_counter()


def save(name, texels):
    img = np.zeros((N, N, 3), np.float32)
    img[MASK] = np.clip(texels, 0, 1)
    m = MASK.astype(np.float32)
    for r in (1, 2, 4, 8, 16):  # 조각 사이 빈 곳으로 색을 늘려 이음새를 막음
        d = blur(m, r)
        k = (m < 0.5) & (d > 1e-3)
        img[k] = (blur(img * m[..., None], r) / np.maximum(d, 1e-5)[..., None])[k]
        m = np.where(k, 1, m).astype(np.float32)
    img[m < 0.5] = img[MASK].mean(0)
    o = bpy.data.images.new(name, N, N)
    o.pixels.foreach_set(np.concatenate([img, np.ones((N, N, 1), np.float32)], -1).ravel())
    o.filepath_raw, o.file_format = f"{JOB['out']}_{name}.png", 'PNG'
    o.save()


# ---------- B: 비추기 ----------
tres = project(TP, TN, TT, True)
low, high, tot = mix(tres, GAIN)
trust = smooth(0.02, 0.2, tot)[:, None]
b = (low + high * TUNE.get('sharpen', 1.0)) * trust + on_texels(fill) * (1 - trust)
fx, fy = to_view(TP, VIEWS['front'][1])
is_head = (fy < neck_y + 0.05 * SIZE) & (TP[:, 1] < 0)
feature = np.minimum.reduce([near(fx, fy, e1, eye * 0.3), near(fx, fy, e2, eye * 0.3), near(fx, fy, nose, eye * 0.42)])
keep = smooth(1.0, 1.4, feature) + (~is_head)
if not CLEAN:
    b *= 1 + (DETAIL[:, None] - 1) * np.clip((1 - trust) * 0.8 + TUNE.get('hair', 0.0), 0, 1) * np.clip(keep, 0, 1)[:, None]
save('B', b)


def blend():
    """잘 보이는 곳은 b, 안 보이거나 늘어나는 곳은 틀의 원래 무늬. 원래 무늬의 색을 b에 맞춘 뒤 부드럽게 섞는다"""
    mat = body.data.materials[0].node_tree
    img = next(l.from_node.image for n in mat.nodes if n.type == 'BSDF_PRINCIPLED' for l in n.inputs['Base Color'].links)
    if img.size[0] != N:
        img.scale(N, N)
    old = load_image(img)[..., :3][MASK]
    # 1) 얼마나 믿을지: 실제로 색을 준 이미지가 그 면을 얼마나 똑바로 봤는지
    sure = lambda res: sum(r[1] * r[4] for r in res) / np.maximum(sum(r[1] for r in res), 1e-6) * smooth(0.02, 0.2, sum(r[1] for r in res))
    sv = sure(vres)
    for _ in range(BLEND['shrink']):  # 경계를 조금 안쪽으로 들인 뒤 부드럽게
        low_n = np.full(K, 9.0)
        np.minimum.at(low_n, E[:, 0], sv[E[:, 1]])
        sv = np.minimum(sv, low_n)
    for _ in range(BLEND['soft']):
        sv = 0.5 * sv + 0.5 * spread(sv[:, None])[:, 0]
    a = np.minimum(on_texels(sv), smooth(0.0, 0.6, sure(tres)))
    hit = ZB['front', 1][np.clip(fy, 0, SIZE - 1).astype(int), np.clip(fx, 0, SIZE - 1).astype(int)]
    a = np.maximum(a, smooth(1.5, 1.15, feature) * is_head * smooth(-2.5 * TIGHT, -TIGHT, -TP[:, 1] - hit))  # 눈과 코는 이미지의 것 하나만
    # 2) 색 맞추기: 정점마다 평균 색의 차이를 구하고, 믿는 곳의 차이를 안 보이는 곳까지 이어 줌
    gi, share = G[ti].ravel(), tb.ravel().astype(np.float64)
    tw = np.maximum(np.bincount(gi, share, minlength=K), 1e-9)
    to_v = lambda c: np.stack([np.bincount(gi, share * np.repeat(c[:, k], 3), minlength=K) for k in range(3)], 1) / tw[:, None]
    ov, bv = to_v(old), to_v(b)
    for _ in range(3):
        ov, bv = 0.5 * ov + 0.5 * spread(ov), 0.5 * bv + 0.5 * spread(bv)
    good = sv > 0.7
    diff = bv - ov
    base = np.median(diff[good], 0)
    dist = np.linalg.norm(diff - base, axis=1)
    k = (np.clip(sv * 2 - 0.4, 0, 1) * np.exp(-(dist / BLEND['trust_diff']) ** 2))[:, None]  # 무늬가 어긋난 곳(갈색과 검정)의 차이는 믿지 않음
    d = np.tile(base, (K, 1))
    for _ in range(800):
        d = (k * diff + (1 - k) * spread(d) + 0.002 * base) / 1.002
    # 3) 털결의 세기도 맞춤
    ot, bt = on_texels(ov), on_texels(bv)
    g = a > 0.9
    ratio = float(np.clip(np.std((b - bt)[g]) / max(np.std((old - ot)[g]), 1e-4), *BLEND['contrast']))
    new = ot + on_texels(d) + (old - ot) * ratio
    save('blend', a[:, None] * b + (1 - a[:, None]) * new)
    save('mask', np.repeat(a[:, None], 3, 1))
    area = lambda m: round(100 * float(VAREA[m].sum() / VAREA.sum()), 1)
    # 눈 자국 확인: 눈 바로 아래에서, 원래 무늬에 맞춘 색보다 얼마나 어두운가 (가장 어두운 5%의 경계, 0~255)
    old_b = os.path.join(os.path.dirname(JOB['out']), 'old_B.png')
    before = load_image(bpy.data.images.load(old_b))[..., :3][MASK]
    out, want, marks = a[:, None] * b + (1 - a[:, None]) * new, ot + on_texels(d), {}
    for name, c in (('화면 왼쪽 눈', e1), ('화면 오른쪽 눈', e2)):
        m = is_head & (np.abs(fx - c[0]) < 0.3 * eye) & (fy > c[1] + 0.16 * eye) & (fy < c[1] + 0.47 * eye) & (TP[:, 1] < -0.05)
        dark = lambda q: round(255 * float(np.percentile((q - want).mean(1)[m], 5)), 1)
        side = np.maximum(tres[1][1], tres[2][1])[m] / np.maximum(sum(r[1] for r in tres)[m], 1e-6)
        marks[name] = {'전의 B': dark(before), '섞은 것': dark(out), '원래 모델': dark(old + on_texels(d)), '옆 이미지 비율': round(float((side * a[m]).mean()), 2)}
    rep = {'B_percent': area(sv > 0.9), 'old_percent': area(sv < 0.1), 'color_shift_median': np.round(base * 255, 1).tolist(), 'color_shift_p5_p95': np.round(np.percentile(d * 255, [5, 95], axis=0), 1).tolist(), 'hair_contrast': round(ratio, 2), 'under_eye': marks}
    with open(f"{JOB['out']}_blend.json", 'w', encoding='utf-8') as f:
        json.dump(rep, f, ensure_ascii=False, indent=1)
    print('PAINT_OK', json.dumps(rep, ensure_ascii=False))


if BLEND:
    blend()
    sys.exit(0)
T2 = time.perf_counter()

if TUNE.get('only_B'):
    with open(f"{JOB['out']}_paint.json", 'w', encoding='utf-8') as f:
        json.dump({'prep_sec': T1 - T0, 'b_sec': T2 - T1, 'seen_percent': round(100 * float(VAREA[vtot > 0.05].sum() / VAREA.sum()), 1), 'gain': {k: np.round(v, 3).tolist() for k, v in GAIN.items()}}, f, ensure_ascii=False, indent=1)
    print('PAINT_OK', JOB['out'], f'{T2 - T0:.1f}s B')
    sys.exit(0)

# ---------- C: 대표 색만 ----------
vx, vy = to_view(P, VIEWS['front'][1])
sx, _ = to_view(P, VIEWS['side'][1])
in_front = (sx < nape) if SIDE > 0 else (sx > nape)
neck_l, neck_r = pt('front', '목 왼쪽')[3][0], pt('front', '목 오른쪽')[3][0]
part = np.full(K, '옆구리', dtype=object)
part[NV[:, 2] > 0.45] = '등'
part[NV[:, 2] < -0.35] = '배'
part[vy > belly_y] = '다리'
hd = in_front & (vy < chin_y + 5)
part[hd] = '얼굴'
part[hd & ((vx < neck_l) | (vx > neck_r))] = '귀'
part[TV > 0.5] = '꼬리'
spot = (np.minimum.reduce([near(vx, vy, e1, eye * 0.33), near(vx, vy, e2, eye * 0.33), near(vx, vy, nose, eye * 0.45)]) < 1) & hd
if SHAPE:
    vq = WARP['front'](vx, vy)
    spot = (np.minimum.reduce([oval(vq, '왼눈', SHAPE['eye'], 1.5), oval(vq, '오른눈', SHAPE['eye'], 1.5), oval(vq, '코', SHAPE['nose'], 1.35)]) < 1) & hd
clean, kn = fill.copy(), (~spot).astype(float)[:, None]
for _ in range(200):  # 눈과 코 자리는 주변 털색으로
    clean = kn * fill + (1 - kn) * spread(clean)
W = VAREA * (1 + 3 * hd)
X = lab(clean)
rng = np.random.default_rng(0)
cen = X[rng.choice(K, 1, p=W / W.sum())]
while len(cen) < 4:  # 서로 먼 색부터 고름
    d = ((X[:, None] - cen[None]) ** 2).sum(-1).min(1)
    cen = np.vstack([cen, X[np.argmax(np.where(d <= np.percentile(d, 99), d, 0))]])
for _ in range(40):
    lab_i = ((X[:, None] - cen[None]) ** 2).sum(-1).argmin(1)
    cen = np.array([np.average(X[lab_i == k], axis=0, weights=W[lab_i == k]) if (lab_i == k).any() else cen[k] for k in range(len(cen))])
while len(cen) > (1 if 'merge' in TUNE else 2):  # 거의 같은 색은 합침
    d = np.sqrt(((cen[:, None] - cen[None]) ** 2).sum(-1)) + 1e9 * np.eye(len(cen))
    if d.min() > TUNE.get('merge', 9):
        break
    i, j = np.unravel_index(d.argmin(), d.shape)
    wi, wj = W[lab_i == i].sum(), W[lab_i == j].sum()
    cen[i] = (cen[i] * wi + cen[j] * wj) / (wi + wj)
    cen = np.delete(cen, j, 0)
    lab_i = ((X[:, None] - cen[None]) ** 2).sum(-1).argmin(1)
rgb = np.array([np.average(clean[lab_i == k], axis=0, weights=W[lab_i == k]) for k in range(len(cen))])
soft = np.eye(len(cen))[lab_i]
report = {}
for name in ('등', '옆구리', '배', '다리', '얼굴', '귀', '꼬리'):  # 부위마다 아주 적은 색은 버림
    k = part == name
    if not k.any():
        continue
    share = (soft[k] * VAREA[k, None]).sum(0) / VAREA[k].sum()
    drop = share < (TUNE['keep'] if 'keep' in TUNE else 0.03 if name in ('얼굴', '다리') else 0.08)
    q = soft[k] * ~drop
    q[q.sum(1) == 0, share.argmax()] = 1
    soft[k] = q
    report[name] = {'#%02x%02x%02x' % tuple((rgb[c] * 255).round().astype(int)): round(float(share[c]), 2) for c in np.argsort(-share) if not drop[c]}
mirror = P * [-1, 1, 1]  # 좌우를 같게
from mathutils.kdtree import KDTree
kd = KDTree(K)
for i, p in enumerate(P):
    kd.insert(p, i)
kd.balance()
soft = (soft + soft[[kd.find(p)[1] for p in mirror]]) / 2
for _ in range(4):
    soft = 0.5 * soft + 0.5 * spread(soft)
soft = soft ** 3
soft /= soft.sum(1, keepdims=True)
c = on_texels(soft @ rgb) * DETAIL[:, None]
if CLEAN:
    # 눈, 코, 입은 단순한 모양으로 새로 그림. 모든 강아지에 같은 규칙이고 색만 보낸 이미지에서 가져옴
    q = WARP['front'](fx, fy)
    hit = ZB['front', 1][np.clip(fy, 0, SIZE - 1).astype(int), np.clip(fx, 0, SIZE - 1).astype(int)]
    show = is_head * smooth(-0.1, -0.05, -TP[:, 1] - hit)

    def draw(color, dist, edge=0.12):
        global c
        a = (smooth(1 + edge, 1 - edge, dist) * show)[:, None]
        c = c * (1 - a) + color * a

    for name in ('왼눈', '오른눈'):
        r = SHAPE['eye']
        draw(pick_color(name, r, 10), oval(q, name, r))
        draw(pick_color(name, r, 100), oval(q, name, r, 0.85))
        draw(pick_color(name, r, 10), oval(q, name, r, 0.5))
        ex, ey = pt('front', name)[2]
        draw(np.array([0.9, 0.9, 0.9]), np.hypot(q[:, 0] - ex - r[0] * 0.2, q[:, 1] - ey + r[1] * 0.3) / (r[0] * 0.16), 0.3)
    draw(pick_color('코', SHAPE['nose'], 60), oval(q, '코', SHAPE['nose']))
    ml, mc, mr = [np.array(pt('front', n)[2], float) for n in ('입꼬리 왼쪽', '입', '입꼬리 오른쪽')]
    k = np.clip((q[:, 0] - ml[0]) / (mr[0] - ml[0]), 0, 1)
    line = np.interp(k, [0, (mc[0] - ml[0]) / (mr[0] - ml[0]), 1], [ml[1], mc[1], mr[1]])
    out_x = np.maximum(np.maximum(ml[0] - q[:, 0], q[:, 0] - mr[0]), 0)
    draw(pick_color('코', SHAPE['nose'], 20), np.hypot(out_x, q[:, 1] - line) / 1.3, 0.4)
    save('C', c)
else:
    tpl = TPL[MASK]
    dark = smooth(0.42, 0.25, tpl.mean(1))
    shape = np.maximum(smooth(1.25, 1.0, feature), smooth(1.2, 0.9, near(fx, (fy - pt('front', '입')[3][1]) * 3 + pt('front', '입')[3][1], pt('front', '입')[3], eye * 0.35)))
    front_hit = ZB['front', 1][np.clip(fy, 0, SIZE - 1).astype(int), np.clip(fx, 0, SIZE - 1).astype(int)]
    a = (dark * shape * is_head * smooth(-0.1, -0.05, -TP[:, 1] - front_hit))[:, None]  # 눈, 코, 입은 틀의 것
    save('C', c * (1 - a) + tpl * a)
T3 = time.perf_counter()

seen = VAREA[vtot > 0.05].sum() / VAREA.sum()
with open(f"{JOB['out']}_paint.json", 'w', encoding='utf-8') as f:
    json.dump({'prep_sec': T1 - T0, 'b_sec': T2 - T1, 'c_sec': T3 - T2, 'seen_percent': round(100 * float(seen), 1),
               'gain': {k: np.round(v, 3).tolist() for k, v in GAIN.items()}, 'colors': report}, f, ensure_ascii=False, indent=1)
print('PAINT_OK', JOB['out'], f'{T3 - T0:.1f}s seen={100 * seen:.0f}% colors={len(cen)}')
