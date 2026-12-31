# 시험 4-2: 틀과 많이 다른 강아지. 뼈 위치도 같이 옮기고 걷기를 새 비율에 맞춘다. 뼈 이름, 개수, 부모, 회전 키는 그대로.
# 실행: blender -b --factory-startup --python morph_rig.py -- job.json
# job: {"glb", "camera", "tpl": [정면, 옆, 뒤 그림], "views": [정면, 옆, 뒤], "points": 쉬운 점만, "out", "tune",
#       "stages": {이름: {"leg","length","girth","muzzle","ear": 세기, "fix": 윤곽 맞춤 세기}}, "save": [파일로 남길 이름]}
# 단위: 키 = 1. X = 옆, F = 앞(엉덩이 뒤끝 = 0), U = 위(바닥 = 0)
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
TUNE = JOB.get('tune', {})
EASY = {v: {p[1]: (np.array(p[2], float), np.array(p[3], float)) for p in JOB['points'][v]} for v in ('front', 'side', 'back')}

# ---------- GLB 읽기 ----------
B = open(JOB['glb'], 'rb').read()
n0 = struct.unpack('<I', B[12:16])[0]
J, BASE = json.loads(B[20:20 + n0]), 28 + n0
KIND = {5126: '<f4', 5123: '<u2', 5125: '<u4', 5121: 'u1'}


def acc(i):
    a = J['accessors'][i]
    v = J['bufferViews'][a['bufferView']]
    w = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}[a['type']]
    assert not v.get('byteStride') or v['byteStride'] == w * np.dtype(KIND[a['componentType']]).itemsize
    return np.frombuffer(B, KIND[a['componentType']], a['count'] * w, BASE + v.get('byteOffset', 0) + a.get('byteOffset', 0)).reshape(a['count'], w)


prim = J['meshes'][0]['primitives'][0]
at = prim['attributes']
RAW, RAWN = acc(at['POSITION']).astype(float), acc(at['NORMAL']).astype(float)
JI, JW = acc(at['JOINTS_0']).astype(int), acc(at['WEIGHTS_0']).astype(float)
TRI = acc(prim['indices']).reshape(-1, 3).astype(int)
SK = J['skins'][0]
IBM = acc(SK['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
NODES = SK['joints']
NAMES = [J['nodes'][n]['name'] for n in NODES]
nb = len(NODES)
assert np.abs(IBM[:, :3, :3] - np.eye(3)).max() < 1e-4, '뼈의 기본 각도가 0이 아님'
BIND = -IBM[:, :3, 3]
PARENT = [-1] * nb
for a, n in enumerate(NODES):
    for c in J['nodes'][n].get('children', []):
        PARENT[NODES.index(c)] = a
ORDER = [i for i in range(nb) if PARENT[i] < 0]
for i in ORDER:
    ORDER += [c for c in range(nb) if PARENT[c] == i]
ANIM = J['animations'][0]
ROT, TRN = {}, {}
for ch in ANIM['channels']:
    s = ANIM['samplers'][ch['sampler']]
    if ch['target']['node'] in NODES and ch['target']['path'] in ('rotation', 'translation'):
        (ROT if ch['target']['path'] == 'rotation' else TRN)[NODES.index(ch['target']['node'])] = acc(s['output']).astype(float)
NF = len(ROT[0])
ROOT = ORDER[0]
ARM_T = np.array(next(n for n in J['nodes'] if NODES[ROOT] in [*n.get('children', [])]).get('translation', [0, 0, 0]), float)

HR = np.ptp(RAW[:, 1])
FLOOR = RAW[:, 1].min()
K = CAM['size'] / CAM['ortho'] * (CAM['hi'][2] - CAM['lo'][2])  # 틀 그림에서 키 = 몇 px
C2 = CAM['size'] / 2
span = (CAM['hi'][2] - CAM['lo'][2])
MIDX, MIDF, SIDE = CAM['mid'][0] / span, -CAM['mid'][1] / span, CAM['side']
FOOT_PX = C2 + (CAM['mid'][2] - CAM['lo'][2]) / span * K


# ---------- 윤곽 ----------
def load_mask(path):
    im = bpy.data.images.load(path)
    w, h = im.size
    a = np.empty(w * h * 4, np.float32)
    im.pixels.foreach_get(a)
    m = a.reshape(h, w, 4)[::-1, :, 3] > 0.5
    return m


def shift_any(m, r, grow):
    """둥근 붓으로 키우거나 깎기"""
    d = np.pad((m if grow else ~m), r)
    c = np.cumsum(np.pad(d.astype(np.int32), ((0, 0), (1, 0))), 1)
    out = np.zeros_like(d)
    n = d.shape[1]
    for dy in range(-r, r + 1):
        k = int((r * r - dy * dy) ** 0.5)
        run = np.zeros_like(d)
        run[:, k:n - k] = (c[:, 2 * k + 1:] - c[:, :n - 2 * k]) > 0
        out |= np.roll(run, dy, 0)
    out = out[r:-r, r:-r]
    return out if grow else ~out


def runs(line):
    d = np.diff(np.r_[0, line.astype(int), 0])
    return list(zip(np.where(d == 1)[0], np.where(d == -1)[0] - 1))


def down(m, x, y):
    """그 점에서 아래로 이어진 마지막 줄"""
    x, y = int(x), int(y)
    c = np.where(~m[y:, x])[0]
    return y + (c[0] if len(c) else m.shape[0] - y) - 1


def auto_side(m, easy):
    """옆 그림의 부위를 윤곽에서 찾는다. 코가 오른쪽이 되게 뒤집어 계산"""
    w, flip = m.shape[1], easy['코'][0] < m.shape[1] / 2
    if flip:
        m = m[:, ::-1]
    fx = lambda p: np.array([w - 1 - p[0], p[1]]) if flip else np.array(p, float)
    nose, eye = fx(easy['코']), fx(easy['눈'])
    ys = np.where(m.sum(1) > 2)[0]
    top, bot = ys[0], ys[-1]
    H = bot - top
    row = runs(m[int(bot - 0.075 * H)])
    row = [r for r in row if r[1] - r[0] > 0.015 * H]
    gaps = [row[i + 1][0] - row[i][1] for i in range(len(row) - 1)]
    k = int(np.argmax(gaps)) + 1
    legs = {}
    for name, g in (('뒷발', row[:k]), ('앞발', row[k:])):
        low = max(g, key=lambda r: np.where(m[:, r[0]:r[1] + 1].any(1))[0][-1])
        yb = np.where(m[:, low[0]:low[1] + 1].any(1))[0][-1]
        foot = [r for r in runs(m[int(yb - 0.012 * H)]) if r[1] >= low[0] - 0.05 * H and r[0] <= low[1] + 0.05 * H]
        legs[name] = (min(r[0] for r in foot), max(r[1] for r in foot), yb, low, g)
    out = {}
    for name, (a, b, yb, _, _) in legs.items():
        out[name + ' 뒤'], out[name + ' 앞'] = (a, yb), (b, yb)
    r = max(int(0.03 * H), 2)
    trunk = shift_any(shift_any(m, r, False), r, True)
    mid = (legs['뒷발'][3][1] + legs['앞발'][3][0]) // 2
    under = lambda c: down(m, c, np.where(trunk[:, int(c)])[0][0] + 0.12 * H)  # 그 열의 등에서 배까지
    ex = int(legs['앞발'][4][0][0] - 0.06 * H)
    out['앞다리 뒤'] = (ex, under(ex))
    x0 = int(legs['뒷발'][4][-1][1])
    cols = np.arange(x0, x0 + int(0.4 * (ex - x0)))
    bottoms = np.array([under(c) for c in cols])
    g = np.where(bottoms <= bottoms.min() + 0.01 * H)[0][0]
    out['뒷다리 앞'] = (int(cols[g]), int(bottoms[g]))
    ey, gy = out['앞다리 뒤'][1], out['뒷다리 앞'][1]
    rows = np.arange(int(ey - 0.2 * H), ey)
    front = np.array([np.where(m[q])[0][-1] for q in rows])
    out['가슴 앞'] = (int(front.max()), int(rows[front.argmax()]))
    rows = np.arange(int(gy - 0.12 * H), gy)
    back = np.array([np.where(trunk[q])[0][0] for q in rows])
    out['엉덩이'] = (int(back.min()), int(rows[back.argmin()]))
    tops = lambda c: np.where(trunk[:, int(c)])[0][0]
    out['꼬리 뿌리'] = (int(out['엉덩이'][0] + 0.03 * H), int(tops(out['엉덩이'][0] + 0.03 * H)))
    out['등 가운데'] = (int(mid), int(tops(mid)))
    c = mid
    while tops(c) > tops(mid) - 0.04 * H:
        c += 1
    out['목덜미'] = (int(c), int(tops(c)))
    d = np.linalg.norm(nose - eye)
    c = int(nose[0] - 0.3 * d)
    while down(m, c, nose[1]) < nose[1] + 0.6 * d:
        c -= 1
    out['턱과 목 사이'] = (c, int(nose[1] + 0.45 * d))
    cols = np.where(m[top + 1])[0]
    out['머리 위'] = (int(cols.mean()), top)
    tail = m & ~shift_any(trunk, 2, True)  # 꼬리: 몸통에서 떨어진 가는 부분 중 엉덩이 쪽
    tail[:, int(out['엉덩이'][0] + 0.12 * H):] = False
    tail[int(legs['뒷발'][2] - 0.13 * H):] = False
    root, best = np.array(out['꼬리 뿌리'], float), None
    dist = np.full(m.shape, -1)
    yy, xx = np.where(tail)
    near = np.argsort((xx - root[0]) ** 2 + (yy - root[1]) ** 2)[:1]
    front_, step = [(yy[near[0]], xx[near[0]])], 0
    dist[front_[0]] = 0
    while front_:  # 뿌리에서부터 이어진 길이
        step += 1
        nxt = []
        for y, x in front_:
            for q in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
                if tail[q] and dist[q] < 0:
                    dist[q] = step
                    nxt.append(q)
        front_ = nxt
    far = dist.max()
    for name, k in (('꼬리 가운데', 0.5), ('꼬리 끝', 0.985)):
        y, x = np.where((dist >= far * k - 0.012 * far) & (dist >= 0) & (dist <= far * k + 0.015 * far + 1))
        out[name] = (float(x.mean()), float(y.mean()))
    info = {'H': H, 'legw': np.mean([legs[n][3][1] - legs[n][3][0] for n in legs]) / H}
    return {n: fx(p) for n, p in out.items()}, info


def auto_front(m, tips, low):
    """정면과 뒤 그림. tips = 귀 끝, low = 입이나 귀 끝 중 낮은 줄"""
    ys = np.where(m.sum(1) > 2)[0]
    top, bot = ys[0], ys[-1]
    H, out = bot - top, {}
    r = [q for q in runs(m[int(bot - 0.03 * H)]) if q[1] - q[0] > 0.02 * H]
    out['왼발'], out['오른발'] = (np.mean(r[0]), bot), (np.mean(r[-1]), bot)
    cx = (out['왼발'][0] + out['오른발'][0]) / 2
    out['머리 위'] = (cx, np.where(m[:, int(cx)])[0][0])
    rows = np.arange(int(low + 0.03 * H), int(low + 0.12 * H))
    wide = [np.where(m[q])[0] for q in rows]
    k = int(np.argmin([w[-1] - w[0] for w in wide]))
    out['목 왼쪽'], out['목 오른쪽'] = (wide[k][0], rows[k]), (wide[k][-1], rows[k])
    bottoms = [down(m, c, low + 0.12 * H) for c in range(int(cx - 0.055 * H), int(cx + 0.055 * H))]
    out['가슴 아래'] = (cx, min(bottoms))
    rows = np.arange(rows[-1], min(bottoms))
    wide = [np.where(m[q])[0] for q in rows]
    k = int(np.argmax([w[-1] - w[0] for w in wide]))
    out['몸 왼쪽'], out['몸 오른쪽'] = (wide[k][0], rows[k]), (wide[k][-1], rows[k])
    prof = np.array([(lambda w: (w[-1] - w[0]) / 2 if len(w) else 0)(np.where(m[q])[0]) for q in range(top, bot)])[::-1] / H
    return {n: np.array(p, float) for n, p in out.items()}, {'H': H, 'cx': cx, 'bot': bot, 'half': prof}


MI, MT = [load_mask(p) for p in JOB['views']], [load_mask(p) for p in JOB['tpl']]
S = [auto_side(MI[1], {n: p[0] for n, p in EASY['side'].items()}), auto_side(MT[1], {n: p[1] for n, p in EASY['side'].items()})]
FR, BK = [], []
for q, (mf, mb) in enumerate(((MI[0], MI[2]), (MT[0], MT[2]))):
    low = max(EASY['front'][n][q][1] for n in ('입', '왼귀 끝', '오른귀 끝'))
    FR.append(auto_front(mf, None, low))
    BK.append(auto_front(mb, None, low / FR[-1][1]['H'] * np.ptp(np.where(mb.sum(1) > 2)[0]) if q == 0 else low))

# 이미지와 틀을 같은 단위로
SI, ST = S[0][0], S[1][0]
dI = 1 if EASY['side']['코'][0][0] > SI['엉덩이'][0] else -1
dT = 1 if EASY['side']['코'][1][0] > ST['엉덩이'][0] else -1
hf, ff = (SI['뒷발 뒤'] + SI['뒷발 앞']) / 2, (SI['앞발 뒤'] + SI['앞발 앞']) / 2
floorI = lambda x: hf[1] + (ff[1] - hf[1]) * (x - hf[0]) / (ff[0] - hf[0])  # 원근 때문에 앞발이 더 아래에 있어 바닥 선을 씀
HI = floorI(SI['머리 위'][0]) - SI['머리 위'][1]
nI = lambda p: np.array([(p[0] - SI['엉덩이'][0]) * dI, floorI(p[0]) - p[1]]) / HI
nT = lambda p: np.array([(p[0] - ST['엉덩이'][0]) * dT, FOOT_PX - p[1]]) / K
A = {n: (nT(ST[n]), nI(SI[n])) for n in ST}
A.update({n: (nT(p[1]), nI(p[0])) for n, p in EASY['side'].items()})
F0 = MIDF + (ST['엉덩이'][0] - C2) * dT / K  # 엉덩이 뒤끝의 F
to_n = lambda p: np.stack([p[:, 0] / HR - MIDX, p[:, 2] / HR - F0, (p[:, 1] - FLOOR) / HR], 1)
to_raw = lambda q: np.stack([(q[:, 0] + MIDX) * HR, q[:, 2] * HR + FLOOR, (q[:, 1] + F0) * HR], 1)
P, JP = to_n(RAW), to_n(BIND)


def fpt(name):
    """정면의 좌우 쌍: 가운데에서 떨어진 거리와 높이"""
    out = []
    for q in (1, 0):
        l, r = EASY['front']['왼' + name][q], EASY['front']['오른' + name][q]
        i = FR[q][1]
        out.append((abs(r[0] - l[0]) / 2 / i['H'], (i['bot'] - (l[1] + r[1]) / 2) / i['H']))
    return out


EYE_X, TIP = fpt('눈'), fpt('귀 끝')

# ---------- 정점 묶기와 부위 ----------
_, first, inv = np.unique(np.round(P, 5), axis=0, return_index=True, return_inverse=True)
inv = inv.reshape(-1)
G = inv[TRI]
GOOD = (G[:, 0] != G[:, 1]) & (G[:, 1] != G[:, 2]) & (G[:, 0] != G[:, 2])
E = np.unique(np.sort(np.vstack([G[:, [0, 1]], G[:, [1, 2]], G[:, [2, 0]]]), 1), axis=0)
E = E[E[:, 0] != E[:, 1]]
E2 = np.vstack([E, E[:, ::-1]])
DEG = np.maximum(np.bincount(E2[:, 0], minlength=len(first)), 1)


def relax(v, n):
    v = np.asarray(v, float)
    for _ in range(n):
        v = 0.5 * v + 0.5 * np.bincount(E2[:, 0], v[E2[:, 1]], len(first)) / DEG
    return v


def by_bone(f):
    w = (JW * np.array([f(n) for n in NAMES])[JI]).sum(1)
    return np.bincount(inv, w, len(first)) / np.bincount(inv, minlength=len(first))


HEADW = {'neck_01': 0.0, 'neck1': 0.25, 'neck2': 0.7, 'neck_04': 0.9}
head_of = lambda n: 1.0 if n == 'head' or n.startswith('ear') else HEADW.get(n, 0.0)
W0 = P[first]
W_HEAD = relax(by_bone(head_of), 12)
W_TAIL = by_bone(lambda n: 1.0 if n.startswith('tail') else 0.0)
# 귀: 왼쪽 귀 뼈의 정점을 거울처럼 오른쪽에도 써서 좌우를 같게 고름
left = by_bone(lambda n: 1.0 if n.startswith('ear.L') else 0.0)
right = by_bone(lambda n: 1.0 if n.startswith('ear.R') else 0.0)
from mathutils.kdtree import KDTree  # noqa: E402

kd = KDTree(len(W0))
for i, q in enumerate(W0):
    kd.insert(q, i)
kd.balance()
MIR = np.array([kd.find(q * [-1, 1, 1])[1] for q in W0])
ear = np.maximum(np.maximum(left, right), np.maximum(left, right)[MIR])
W_EAR = relax(np.clip(ear * 1.3 - 0.15, 0, 1), 3) * (np.abs(W0[:, 0]) > 0.02)
W_HEAD = np.maximum(W_HEAD, W_EAR)

lerp = lambda a, b, s: a + (np.asarray(b) - a) * s


def pl(x, k, v):
    """꺾은선. 바깥은 끝 기울기 1로 이어 감"""
    k, v = np.asarray(k, float), np.asarray(v, float)
    return np.interp(x, k, v) + np.minimum(x - k[0], 0) + np.maximum(x - k[-1], 0)


foot = lambda q, n: (A[n + ' 뒤'][q][0] + A[n + ' 앞'][q][0]) / 2
FK = [[A['엉덩이'][q][0], foot(q, '뒷발'), A['뒷다리 앞'][q][0], A['앞다리 뒤'][q][0], foot(q, '앞발'), A['가슴 앞'][q][0]] for q in (0, 1)]
PAW = 0.065


def smooth_prof(i):
    h = i['half']
    return np.convolve(np.pad(h, 12, mode='edge'), np.ones(25) / 25, 'valid')


PROF = {n: [smooth_prof(v[q][1]) for q in (1, 0)] for n, v in (('front', FR), ('back', BK))}
half = lambda n, q, u: np.interp(u, np.linspace(0, 1, len(PROF[n][q])), PROF[n][q])


def body_map(p, s):
    x, f, u = p.T
    knots = lerp(np.array(FK[0]), FK[1], s['length'])
    body = [0, 2, 3, 5]
    f1 = pl(f, np.array(FK[0])[body], knots[body])
    belly = lambda q: np.interp(f, [FK[0][2], FK[0][3]], [A['뒷다리 앞'][q][1], A['앞다리 뒤'][q][1]])
    back = lambda q: np.interp(f, [A[n][0][0] for n in ('꼬리 뿌리', '등 가운데', '목덜미')], [A[n][q][1] for n in ('꼬리 뿌리', '등 가운데', '목덜미')])
    b0, t0 = belly(0), back(0)
    b1 = lerp(b0, belly(1), s['leg'])
    t1 = b1 + lerp(t0 - b0, back(1) - belly(1), s['girth'])
    paw = PAW * lerp(1.0, min(S[0][1]['legw'] / S[1][1]['legw'], 1.5), s['girth'])
    paw = np.minimum(paw, b1 * 0.55)
    # 다리는 앞뒤로 늘리지 않고 발 위치로 옮김. 배 가까이에서는 몸통 움직임으로 이어짐
    hind = f < (FK[0][2] + FK[0][3]) / 2
    c0, c1 = np.where(hind, FK[0][1], FK[0][4]), np.where(hind, knots[1], knots[4])
    lw = lerp(1.0, min(S[0][1]['legw'] / S[1][1]['legw'], 2.0), s['girth'])
    kl = np.clip((b0 * 1.05 - u) / (b0 * 0.45), 0, 1)
    kl = kl * kl * (3 - 2 * kl)
    line, bend = c0, 1.0
    if TUNE.get('keep_angles'):  # 다리 가운데 선의 앞뒤 꺾임도 다리 길이만큼 줄여 관절 각도를 지킴
        axis = lambda n: JP[[NAMES.index(q) for q in n][::-1]]
        h_, f_ = axis(['rearUpr.L', 'rearLwr.L', 'rearHorselink.L', 'rearFoot.L']), axis(['clavicle.L', 'frontLwr.L', 'frontHorselink.L', 'frontFoot.L'])
        line, bend = np.where(hind, np.interp(u, h_[:, 2], h_[:, 1]), np.interp(u, f_[:, 2], f_[:, 1])), b1 / b0
    f1 = f1 * (1 - kl) + (c1 + (line - c0) * bend + (f - line) * lw) * kl
    k = np.clip((u - PAW) / (b0 - PAW), 0, 1)
    u1 = np.where(u < PAW, u * paw / PAW, np.where(u < b0, paw + k * (b1 - paw), np.where(u < t0, b1 + (u - b0) / (t0 - b0) * (t1 - b1), t1 + u - t0)))
    # 폭: 정면은 앞쪽 절반, 뒤 그림은 뒤쪽 절반
    full = np.where(u < PAW, u, np.where(u < b0, PAW + k * (belly(1) - PAW), belly(1) + np.clip((u - b0) / (t0 - b0), 0, 0.62) * (back(1) - belly(1))))
    u0 = np.where(u < b0, u, b0 + np.clip((u - b0) / (t0 - b0), 0, 0.62) * (t0 - b0))
    r = [half(n, 1, full) / np.maximum(half(n, 0, u0), 0.02) for n in ('front', 'back')]
    m = np.clip((f - FK[0][2]) / (FK[0][3] - FK[0][2]), 0, 1)
    return np.stack([x * lerp(1.0, np.clip(r[1] * (1 - m) + r[0] * m, 0.6, 2.2), s['girth']), f1, u1], 1)


def head_map(p, s):
    x, f, u = p.T
    e0, e1, n0_, n1 = A['눈'][0], A['눈'][1], A['코'][0], A['코'][1]
    k = s['muzzle']
    chest, nape = [lerp(FK[0][-1], FK[1][-1], s['length'])], body_map(np.array([[0, A['목덜미'][0][0], A['목덜미'][0][1]]]), s)[0, 2]
    ef = chest[0] + lerp(e0[0] - FK[0][-1], e1[0] - FK[1][-1], k)
    eu = nape + lerp(e0[1] - A['목덜미'][0][1], e1[1] - A['목덜미'][1][1], k)
    top = (1 - e1[1]) / (1 - e0[1])
    drop = (e1[1] - n1[1]) / (e0[1] - n0_[1])
    skull = (top + drop) / 2
    muz = (n1[0] - e1[0]) / (n0_[0] - e0[0])
    df, du = f - e0[0], u - e0[1]
    blend = np.clip((df + 0.03) / 0.06, 0, 1)
    return np.stack([x * lerp(1.0, EYE_X[1][0] / EYE_X[0][0], k), ef + df * lerp(1.0, skull * (1 - blend) + muz * blend, k), eu + du * lerp(1.0, np.where(du > 0, top, drop), k)], 1)


ROOTS = JP[[NAMES.index('ear.L_01'), NAMES.index('ear.R_01')]]
EAR_LEN = None


def ear_map(p, s):
    global EAR_LEN
    out = head_map(p, s)
    for sign in (1, -1):
        k = np.sign(p[:, 0]) == sign
        root = np.array([sign * np.abs(ROOTS[:, 0]).mean(), ROOTS[:, 1].mean(), ROOTS[:, 2].mean()])
        tip = np.array([sign * TIP[0][0], A['귀 끝'][0][0], TIP[0][1]])
        r1 = head_map(root[None], s)[0]
        a, keep = tip - root, head_map(tip[None], s)[0] - r1
        e1, e0 = A['눈'][1], A['눈'][0]
        goal = np.array([sign * TIP[1][0], A['귀 끝'][1][0] - e1[0], TIP[1][1] - e1[1]]) + head_map(np.array([[0, e0[0], e0[1]]]), s)[0] - r1
        b = lerp(keep, goal, s['ear'])
        frame = lambda v: (lambda e, w: np.stack([e, w, np.cross(e, w)]))(v / np.linalg.norm(v), (lambda w: w / np.linalg.norm(w))(np.array([0, 1.0, 0]) - v * v[1] / (v @ v)))
        L = np.linalg.norm(b) / np.linalg.norm(a)
        EAR_LEN = [float(np.linalg.norm(a)), float(np.linalg.norm(goal))]
        size = lerp(1.0, EYE_X[1][0] / EYE_X[0][0], s['muzzle'])
        wide = lerp(size, max(size, TUNE.get('ear_wide', 1.9)), s['ear'])
        q = (p[k] - root) @ frame(a).T * [L, wide, size]
        out[k] = r1 + q @ frame(b)
    return out


def warp(p, wh, we, s):
    d = body_map(p, s)
    d = d * (1 - wh[:, None]) + head_map(p, s) * wh[:, None]
    return d * (1 - we[:, None]) + ear_map(p, s) * we[:, None]


J_HEAD = np.array([head_of(n) for n in NAMES])
J_EAR = np.array([1.0 if n.startswith('ear') else 0.0 for n in NAMES])
TAILS = [i for i, n in enumerate(NAMES) if n.startswith('tail')]


def rigid_tail(p, w, d, s):
    """꼬리는 모양 그대로, 뿌리만 따라감"""
    i = NAMES.index('tail1')
    mv = warp(JP[[i]], np.zeros(1), np.zeros(1), s)[0] - JP[i]
    return d * (1 - w[:, None]) + (p + mv) * w[:, None]


# ---------- 옆 윤곽 맞춤 ----------
def silhouette(p, res=420):
    q = np.stack([p[:, 1] * res + 200, res * 1.25 - p[:, 2] * res], 1)[G[GOOD & (W_TAIL[G].max(1) < 0.3)]]
    m = np.zeros((int(res * 1.35), int(res * 1.9) + 200), bool)
    lo, hi = np.maximum(np.floor(q.min(1)).astype(int), 0), np.ceil(q.max(1)).astype(int) + 1
    ar = (q[:, 1, 0] - q[:, 0, 0]) * (q[:, 2, 1] - q[:, 0, 1]) - (q[:, 2, 0] - q[:, 0, 0]) * (q[:, 1, 1] - q[:, 0, 1])
    for t in np.where(np.abs(ar) > 1e-9)[0]:
        (x0, y0), (x1, y1), (a, b, c) = lo[t], hi[t], q[t]
        px, py = np.arange(x0, x1) + 0.5, (np.arange(y0, y1) + 0.5)[:, None]
        w1 = ((px - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (py - a[1])) / ar[t]
        w2 = ((b[0] - a[0]) * (py - a[1]) - (px - a[0]) * (b[1] - a[1])) / ar[t]
        ok = (w1 >= -0.05) & (w2 >= -0.05) & (w1 + w2 <= 1.05)
        cut = m[y0:y1, x0:x1]
        cut |= ok[:cut.shape[0], :cut.shape[1]]
    return m


def edge_points(m, to, step):
    e = m & ~shift_any(m, 1, False)
    y, x = np.where(e)
    f = m.astype(float)
    for _ in range(3):
        f = (np.roll(f, 1, 0) + np.roll(f, -1, 0) + np.roll(f, 1, 1) + np.roll(f, -1, 1) + f) / 5
    gy, gx = np.gradient(f)
    n = -np.stack([gx[y, x], gy[y, x]], 1)
    n /= np.maximum(np.linalg.norm(n, axis=1), 1e-9)[:, None]
    return to(x[::step], y[::step]), n[::step]


tm = MI[1].copy()
r_ = max(int(0.03 * S[0][1]['H']), 2)
tm = shift_any(shift_any(tm, r_, False), r_, True) | (tm & (np.arange(tm.shape[1])[None] * dI > (SI['목덜미'][0]) * dI))
GOAL_P, GOAL_N = edge_points(tm, lambda x, y: np.stack([(x - SI['엉덩이'][0]) * dI, floorI(x) - y], 1) / HI, 1)
GOAL_N = GOAL_N * [dI, 1]


def outline(p):
    """옆 윤곽 점, 가장 가까운 이미지 윤곽까지의 차이. 다리와 귀 끝은 뺌"""
    q, n = edge_points(silhouette(p), lambda x, y: np.stack([(x - 200) / 420, 1.25 - y / 420], 1), 5)
    d = ((q[:, None] - GOAL_P[None]) ** 2).sum(-1) + 0.02 * (1 - n @ GOAL_N.T)
    j = d.argmin(1)
    gap = GOAL_P[j] - q
    low = np.interp(q[:, 0], [FK[1][2], FK[1][3]], [A['뒷다리 앞'][1][1], A['앞다리 뒤'][1][1]]) + 0.02
    ok = (q[:, 1] > low) & ((n * GOAL_N[j]).sum(1) > 0.6) & (np.linalg.norm(gap, axis=1) < 0.12)
    return q[ok], gap[ok]


def rbf(src, disp, lam):
    d = np.linalg.norm(src[:, None] - src[None], axis=2)
    n = len(src)
    M = np.zeros((n + 1, n + 1))
    M[:n, :n], M[:n, n], M[n, :n] = -d + lam * np.eye(n), 1, 1
    c = np.linalg.solve(M, np.vstack([disp, np.zeros((1, 3))]))
    return lambda q: -np.linalg.norm(q[:, None] - src[None], axis=2) @ c[:n] + c[n]


ALL = {'leg': 1, 'length': 1, 'girth': 1, 'muzzle': 1, 'ear': 1}


def shape(s):
    d = rigid_tail(W0, np.clip(W_TAIL * 1.5, 0, 1), warp(W0, W_HEAD, W_EAR, s), s)
    j = warp(JP, J_HEAD, J_EAR, s)
    j[TAILS] = JP[TAILS] + (warp(JP[[NAMES.index('tail1')]], np.zeros(1), np.zeros(1), s)[0] - JP[NAMES.index('tail1')])
    mv = d - W0
    return W0 + np.stack([relax(mv[:, k], TUNE.get('smooth', 4)) for k in range(3)], 1), j


full, jfull = shape(ALL)
FIELDS, gap0 = [], None
cur, jc = full.copy(), jfull.copy()
for _ in range(TUNE.get('outline_steps', 3)):
    q, g = outline(cur)
    gap0 = gap0 or float(np.linalg.norm(g, axis=1).mean())
    kd2 = cur[:, 1:]
    i = np.array([np.argmin(((kd2 - a) ** 2).sum(1) + 0.02 * cur[:, 0] ** 2 + 9 * (W_EAR > 0.3)) for a in q])
    legs_ = np.where(cur[:, 2] < A['앞다리 뒤'][1][1] * 0.8)[0]
    fixed = np.r_[np.random.default_rng(0).choice(legs_, 90, replace=False), np.where((W_TAIL > 0.6))[0][::25]]
    src = np.vstack([cur[i], cur[fixed]])
    disp = np.vstack([np.c_[np.zeros(len(g)), g * 0.7], np.zeros((len(fixed), 3))])
    _, uq = np.unique(np.round(src, 3), axis=0, return_index=True)
    fld = rbf(src[uq], disp[uq], TUNE.get('soft', 0.25))
    cur, jc = cur + fld(cur), jc + fld(jc)
FIX, JFIX = cur - full, jc - jfull
gap1 = float(np.linalg.norm(outline(cur)[1], axis=1).mean())


# ---------- 걷기 ----------
def quat(q):
    x, y, z, w = q.T
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w), 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], 1).reshape(-1, 3, 3)


RM = {i: quat(q / np.linalg.norm(q, axis=1)[:, None]) for i, q in ROT.items()}
WJ, WI = JW / np.maximum(JW.sum(1), 1e-9)[:, None], JI


def rig(jraw, ratio):
    """새 관절 위치에 맞춘 이동 키: 뼈 사이 간격만 바꾸고 root의 흔들림은 다리 비율만큼"""
    t = {}
    for i in range(nb):
        old = BIND[i] - (BIND[PARENT[i]] if PARENT[i] >= 0 else ARM_T)
        new = jraw[i] - (jraw[PARENT[i]] if PARENT[i] >= 0 else ARM_T)
        t[i] = new + (TRN[i] - old) * (ratio if i == ROOT else 1)
    return t


def pose(raw, jraw, t):
    out, R, T = np.empty((NF, len(raw), 3)), {}, {}
    for i in ORDER:
        q = PARENT[i]
        R[i] = RM[i] if q < 0 else R[q] @ RM[i]
        T[i] = ARM_T + t[i] if q < 0 else T[q] + np.einsum('fij,fj->fi', R[q], t[i])
    RR, TT = np.stack([R[i] for i in range(nb)], 1), np.stack([T[i] for i in range(nb)], 1)
    for f in range(NF):
        v = np.einsum('vkij,vkj->vki', RR[f][WI], raw[:, None] - jraw[WI]) + TT[f][WI]
        out[f] = (v * WJ[..., None]).sum(1)
    return out


PAWS = {n: np.where((WJ * np.array([m.startswith(n[:-2]) and m.endswith(n[-2:]) and ('Foot' in m or 'Toe' in m) for m in NAMES])[WI]).sum(1) > 0.6)[0] for n in ('front.L', 'front.R', 'rear.L', 'rear.R')}


def bottoms(ps):
    return np.stack([ps[:, k, 1].min(1) for k in PAWS.values()], 1) / HR


und = {}
for t, f in enumerate(G):
    if GOOD[t]:
        for i, j in ((0, 1), (1, 2), (2, 0)):
            und.setdefault((min(f[i], f[j]), max(f[i], f[j])), []).append(t)
PAIRS = np.array([v for v in und.values() if len(v) == 2])


def unit_normals(p):
    n = np.cross(p[TRI[:, 1]] - p[TRI[:, 0]], p[TRI[:, 2]] - p[TRI[:, 0]])
    return n / np.maximum(np.linalg.norm(n, axis=1), 1e-15)[:, None]


def folded(p):
    n = unit_normals(p)
    return (n[PAIRS[:, 0]] * n[PAIRS[:, 1]]).sum(1) < -0.5


flat = (lambda n: (n[PAIRS[:, 0]] * n[PAIRS[:, 1]]).sum(1) > 0)(unit_normals(RAW))
VPART = np.array(['몸통'] * len(first), dtype=object)
legw = by_bone(lambda n: 1.0 if n.startswith(('front', 'rear')) else 0.0)
VPART[legw > 0.5] = '다리'
VPART[W_HEAD > 0.15] = '목'
VPART[by_bone(lambda n: 1.0 if n == 'head' else 0.0) > 0.5] = '머리와 눈 둘레'
VPART[(W0[:, 1] > A['눈'][0][0] + 0.02) & (W_HEAD > 0.8)] = '주둥이'
VPART[W_EAR > 0.35] = '귀'
VPART[W_TAIL > 0.5] = '꼬리'
PPART = VPART[G[PAIRS[:, 0], 0]]
base_pose = pose(RAW, BIND, TRN)
base_fold = np.array([folded(q) & flat for q in base_pose])
b0 = bottoms(base_pose)
ground0 = np.median(b0.min(1))
STANCE = b0 < ground0 + 0.012  # 변형 전 틀에서 그 발이 바닥에 닿은 순간
LEG0 = JP[NAMES.index('clavicle.L'), 2]
reach = lambda ps: float(np.mean([np.ptp(ps[:, k, 2].mean(1)) for k in PAWS.values()]) / HR)
edge_len = lambda p: np.linalg.norm(p[E[:, 0]] - p[E[:, 1]], axis=1)
EPART = VPART[E[:, 0]]
e_base = np.maximum(edge_len(W0), 1e-4)
report = {}


def run(name, s):
    w, j = shape({**{k: 0 for k in ALL}, **s})
    w, j = w + FIX * s.get('fix', 0), j + JFIX * s.get('fix', 0)
    raw, jraw = to_raw(P + (w - W0)[inv]), to_raw(j)
    raw = raw - [0, raw[:, 1].min() - FLOOR, 0]
    jraw = jraw - [0, (to_raw(P + (w - W0)[inv])[:, 1].min() - FLOOR), 0]
    ratio = float(jraw[NAMES.index('clavicle.L'), 1] - FLOOR) / HR / LEG0
    h = np.ptp(raw[:, 1])
    t = rig(jraw, ratio)
    ps = pose(raw, jraw, t)
    b = bottoms(ps)
    before = np.abs(b - ground0)[STANCE] * HR / h
    # 디딘 발의 뜸과 묻힘 중 큰 쪽이 가장 작아지는 높이
    fix = np.array([(b[f].min() + (b[f][STANCE[f]].max() if STANCE[f].any() else b[f].min())) / 2 for f in range(NF)]) - ground0
    t[ROOT] = t[ROOT] - np.stack([np.zeros(NF), fix * HR, np.zeros(NF)], 1)  # 발이 바닥에 닿게 root 높이만
    ps[..., 1] -= fix[:, None] * HR
    off = np.abs(bottoms(ps) - ground0)[STANCE] * HR / h
    under = float((ground0 - bottoms(ps).min()) * HR / h)
    # 기준에서 가장 벗어난 발과 그 순간
    dev = (bottoms(ps) - ground0) * HR / h
    bad = np.where(STANCE, np.abs(dev), np.maximum(-dev, 0))
    wf, wk = np.unravel_index(bad.argmax(), bad.shape)
    worst = {'foot': list(PAWS)[wk], 'key': int(wf), 'off': round(100 * float(dev[wf, wk]), 2)}
    fold = np.array([folded(q) & flat for q in ps])
    rest = folded(raw) & flat
    ln = edge_len(w) / e_base
    more = lambda k: round(100 * float((fold[:, k].mean(1) - base_fold[:, k].mean(1)).max()), 2)
    report[name] = {
        'strength': s, 'worst_foot': worst, 'fold_more_percent': more(np.ones(len(PAIRS), bool)), 'fold_parts': {k: more(PPART == k) for k in sorted(set(PPART))},
        'rest_fold_percent': round(100 * float(rest.mean()), 2),
        'foot_off_max': round(100 * float(off.max()), 2), 'foot_off_before_fix': round(100 * float(before.max()), 2), 'foot_under': round(100 * under, 2),
        'stretch_p95': {k: round(float(np.percentile(ln[EPART == k], 95)), 2) for k in sorted(set(EPART))},
        'stride_to_height': [round(reach(base_pose), 3), round(reach(ps) * HR / h, 3)], 'leg_ratio': round(ratio, 2), 'height': round(float(h / HR), 3),
    }
    r = report[name]
    r['broken'] = [m for m, bad in (('접힘', r['fold_more_percent'] > 1), ('발', max(r['foot_off_max'], r['foot_under']) > 2)) if bad]
    if name in JOB['save']:
        save(name, raw, jraw, t, w)


def vnormal(p):
    n = np.cross(p[G[:, 1]] - p[G[:, 0]], p[G[:, 2]] - p[G[:, 0]])
    v = np.stack([np.bincount(G.ravel(), np.repeat(n[:, k], 3), len(p)) for k in range(3)], 1)
    return v / np.maximum(np.linalg.norm(v, axis=1), 1e-12)[:, None]


NB = vnormal(RAW[first])


def tri_at(view, x, y):
    """틀 그림의 그 픽셀에 보이는 표면. 윤곽 밖이면 가장 가까운 정점"""
    right, dep = {'front': (W0[:, 0], W0[:, 1]), 'back': (-W0[:, 0], -W0[:, 1]), 'side': ((W0[:, 1] + F0 - MIDF) * dT, W0[:, 0] * SIDE)}[view]
    q = np.stack([C2 + right * K, FOOT_PX - W0[:, 2] * K], 1)
    a, b, c = q[G[:, 0]], q[G[:, 1]], q[G[:, 2]]
    ar = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (b[:, 1] - a[:, 1])
    ar = np.where(np.abs(ar) < 1e-9, 1e-9, ar)
    w1 = ((x - a[:, 0]) * (c[:, 1] - a[:, 1]) - (c[:, 0] - a[:, 0]) * (y - a[:, 1])) / ar
    w2 = ((b[:, 0] - a[:, 0]) * (y - a[:, 1]) - (x - a[:, 0]) * (b[:, 1] - a[:, 1])) / ar
    w = np.stack([1 - w1 - w2, w1, w2], 1)
    k = np.where((w >= 0).all(1) & GOOD)[0]
    if len(k):
        t = k[np.argmax((dep[G[k]] * w[k]).sum(1))]
        return G[t], w[t]
    i = np.argmin(((q - [x, y]) ** 2).sum(1))
    return np.array([i] * 3), np.array([1.0, 0, 0])


# B에 쓸 점: 쉬운 점 + 윤곽에서 찾은 점. 변형 전과 후에 같은 점을 쓴다
PTS = {'front': {**{n: (p[0], p[1]) for n, p in EASY['front'].items()}, **{n: (FR[0][0][n], FR[1][0][n]) for n in FR[0][0]}},
       'side': {**{n: (p[0], p[1]) for n, p in EASY['side'].items()}, **{n: (SI[n], ST[n]) for n in ST}},
       'back': {**{n: (p[0], p[1]) for n, p in EASY['back'].items()}, **{n: (BK[0][0][n], BK[1][0][n]) for n in BK[0][0]}}}


def save(name, raw, jraw, t, w):
    a, b = NB[inv], vnormal(raw[first])[inv]
    v, c = np.cross(a, b), (a * b).sum(1)[:, None]
    nn = RAWN * c + np.cross(v, RAWN) + v * (v * RAWN).sum(1)[:, None] / np.maximum(1 + c, 1e-3)
    nn /= np.maximum(np.linalg.norm(nn, axis=1), 1e-12)[:, None]
    out = JOB['out'] + name
    raw.astype('<f4').tofile(out + '_pos.f32')
    nn.astype('<f4').tofile(out + '_nor.f32')
    ib = np.tile(np.eye(4), (nb, 1, 1))
    ib[:, :3, 3] = -jraw
    ib.transpose(0, 2, 1).astype('<f4').tofile(out + '_ibm.f32')
    rest = {NAMES[i]: (jraw[i] - (jraw[PARENT[i]] if PARENT[i] >= 0 else ARM_T)).tolist() for i in range(nb)}
    with open(out + '_rig.json', 'w') as f:
        json.dump({'rest': rest, 'keys': {NAMES[i]: t[i].tolist() for i in range(nb)}}, f)
    # 칠할 때 쓰는 카메라와 점 (Blender 좌표)
    bl = np.stack([raw[:, 0], -raw[:, 2], raw[:, 1]], 1) + [ARM_T[0], -ARM_T[2], ARM_T[1]]  # 뼈대가 놓인 높이까지 더해야 Blender에서 보이는 자리
    lo, hi = bl.min(0), bl.max(0)
    mid, ortho = (lo + hi) / 2, float((hi - lo).max() * 1.04)
    k1 = CAM['size'] / ortho
    wb = bl[first]
    pts = {}
    for view in PTS:
        pts[view] = []
        for i, (nm, (im, px)) in enumerate(PTS[view].items()):
            tri, bc = tri_at(view, *px)
            q0, q1 = (W0[tri] * bc[:, None]).sum(0), (wb[tri] * bc[:, None]).sum(0)
            r = {'front': [1, 0], 'back': [-1, 0], 'side': [0, SIDE]}[view]
            pts[view].append([i, nm, [round(float(z), 1) for z in im], [round(float(C2 + ((q1 - mid)[:2] @ r) * k1), 1), round(float(C2 - (q1 - mid)[2] * k1), 1)]])
    with open(out + '_points.json', 'w', encoding='utf-8') as f:
        json.dump(pts, f, ensure_ascii=False)
    with open(out + '_camera.json', 'w') as f:
        json.dump({'lo': lo.tolist(), 'hi': hi.tolist(), 'mid': mid.tolist(), 'ortho': ortho, 'size': CAM['size'], 'side': SIDE}, f)


for name, s in JOB['stages'].items():
    run(name, s)
np.save(JOB['out'] + 'parts.npy', VPART[inv].astype('U12'))
hand = {}
for view in ('front', 'side', 'back'):  # 자동으로 찾은 점과 전에 사람이 확인한 점의 차이 (키의 %)
    for p in JOB.get('approved', {}).get(view, []):
        if p[1] in PTS[view] and p[1] not in EASY[view]:
            hi_ = (S[0][1]['H'] if view == 'side' else FR[0][1]['H'], K)
            hand[f'{view} {p[1]}'] = [round(100 * float(np.linalg.norm(PTS[view][p[1]][q] - np.array(p[2 + q]))) / hi_[q], 1) for q in (0, 1)]
pct = lambda a, b: round(100 * float(b / a - 1))
change = {'다리': pct(A['앞다리 뒤'][0][1], A['앞다리 뒤'][1][1]), '몸 길이': pct(FK[0][-1], FK[1][-1]),
          '몸통 폭': pct(PROF['front'][0][int(.45 * len(PROF['front'][0])):int(.75 * len(PROF['front'][0]))].max(), PROF['front'][1][int(.3 * len(PROF['front'][1])):int(.6 * len(PROF['front'][1]))].max()),
          '몸통 두께': pct(A['등 가운데'][0][1] - A['앞다리 뒤'][0][1], A['등 가운데'][1][1] - A['앞다리 뒤'][1][1]),
          '주둥이': pct(A['코'][0][0] - A['눈'][0][0], A['코'][1][0] - A['눈'][1][0]), '귀': pct(*EAR_LEN)}
res = {'seconds': round(time.perf_counter() - T0, 1), 'change_percent': change, 'outline_percent': [round(100 * gap0, 2), round(100 * gap1, 2)], 'auto_vs_hand': hand,
       'landmarks': {k: [v[0].round(3).tolist(), v[1].round(3).tolist()] for k, v in A.items()}, 'stages': report}
with open(JOB['out'] + 'report.json', 'w', encoding='utf-8') as f:
    json.dump(res, f, ensure_ascii=False, indent=1)
print('RIG_OK', json.dumps({k: res[k] for k in ('seconds', 'change_percent', 'outline_percent', 'auto_vs_hand')}, ensure_ascii=False))
for k, v in report.items():
    print('STAGE', k, 'fold', v['fold_more_percent'], v['fold_parts'], 'rest', v['rest_fold_percent'], 'foot', v['foot_off_before_fix'], '->', v['foot_off_max'], 'under', v['foot_under'], 'stride', v['stride_to_height'], 'stretch', v['stretch_p95'], v['broken'])
