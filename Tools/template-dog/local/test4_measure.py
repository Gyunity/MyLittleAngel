# 변형이 끝난 뒤에만 쓰는 측정: 원래 모델(e8cf) 표면까지의 거리. 변형이나 다듬기에는 쓰지 않는다.
# job.json: {"target": {"glb", "throat", "nape"}, "models": {이름: {"glb", "throat", "nape"}}, "base": 이름, "camera", "out"}
# 키 = 1로 맞추고 꼬리는 뺀다. 몸 전체는 네 발 가운데를, 머리는 위치만 가장 잘 맞게 옮겨서 잰다(크기와 각도는 그대로).
import json
import sys

import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)
with open(JOB['camera'], encoding='utf-8') as f:
    CAM = json.load(f)
rng = np.random.default_rng(1)


def load(m):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=m['glb'])
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    body = next(o for o in bpy.data.objects if o.type == 'MESH' and o.find_armature())
    bpy.context.view_layer.update()
    e = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = e.to_mesh()
    me.calc_loop_triangles()
    w = np.array(e.matrix_world)
    p = np.array([v.co for v in me.vertices]) @ w[:3, :3].T + w[:3, 3]
    t = np.array([x.vertices[:] for x in me.loop_triangles])
    names = {g.index: g.name.lower() for g in body.vertex_groups}
    tail = np.array([sum(g.weight for g in v.groups if names[g.group].startswith('tail')) for v in body.data.vertices])
    assert tail.max() > 0.5, '꼬리 뼈를 못 찾음'
    p = p / np.ptp(p[:, 2])
    low = p[p[:, 2] < p[:, 2].min() + 0.1]
    p = p - [(p[:, 0].min() + p[:, 0].max()) / 2, (low[:, 1].min() + low[:, 1].max()) / 2, p[:, 2].min()]
    (y0, z0), (y1, z1) = m['throat'], m['nape']
    c = p[t].mean(1)
    keep = tail[t].max(1) < 0.3
    head = keep & (c[:, 2] > z0 + (c[:, 1] - y0) * (z1 - z0) / (y1 - y0)) & (c[:, 1] < y1 + 0.06)
    return p, t, keep, head


def sample(p, t, mask, n=20000):
    k = np.where(mask)[0]
    q = p[t[k]]
    a = np.linalg.norm(np.cross(q[:, 1] - q[:, 0], q[:, 2] - q[:, 0]), axis=1)
    i = rng.choice(len(k), n, p=a / a.sum())
    r = np.sqrt(rng.random(n))
    s = rng.random(n)
    return q[i, 0] * (1 - r)[:, None] + q[i, 1] * (r * (1 - s))[:, None] + q[i, 2] * (r * s)[:, None], k[i]


def nearest(tree, q):
    r = [tree.find_nearest(x) for x in q]
    return np.array([x[0] for x in r]), np.array([x[3] for x in r])


tree = lambda p, t, mask: BVHTree.FromPolygons(p.tolist(), t[mask].tolist())
pc = lambda d: round(float(d) * 100, 2)
TP, TT, TK, TH = load(JOB['target'])
GOAL = {'body': tree(TP, TT, TK), 'head': tree(TP, TT, TH)}
GS = {'body': sample(TP, TT, TK)[0], 'head': sample(TP, TT, TH)[0]}
data = {n: load(m) for n, m in JOB['models'].items()}

# 머리 부위는 변형 전 틀에서 나누고, 같은 삼각형을 그대로 따라간다 (틀 그림 픽셀 기준)
p, t, _, head = data[JOB['base']]
top, h = CAM['size'] / 2 - (CAM['hi'][2] - CAM['mid'][2]) * CAM['size'] / CAM['ortho'], (CAM['hi'][2] - CAM['lo'][2]) * CAM['size'] / CAM['ortho']
c = p[t].mean(1)
raw_y = c[:, 1] - p[:, 1].min()
px, py = raw_y * h + (CAM['size'] / 2 - (CAM['mid'][1] - CAM['lo'][1]) * CAM['size'] / CAM['ortho']), top + (1 - c[:, 2]) * h
ax = np.abs(c[:, 0]) * h
PART = np.full(len(t), '볼과 눈 둘레', dtype=object)
PART[(px > 300)] = '머리 뒤'
PART[(py < 370) & (px <= 300)] = '이마와 머리 위'
PART[(px < 125) & (py >= 370)] = '주둥이와 턱'
PART[(ax > 132) & (py > 290)] = '귀'

if JOB.get('labels'):  # 정점마다 붙인 부위 이름이 있으면 그것을 씀
    PART = np.load(JOB['labels'])[t[:, 0]].astype(object)

out = {}
for n, (p, t, keep, head) in data.items():
    tt = [tuple(x) for x in t[:50]]
    assert tt == [tuple(x) for x in data[JOB['base']][1][:50]]
    q, _ = sample(p, t, keep)
    body = (nearest(GOAL['body'], q)[1].mean() + nearest(tree(p, t, keep), GS['body'])[1].mean()) / 2
    q, tri = sample(p, t, head)
    move = np.zeros(3)
    for _ in range(25):  # 위치만 맞춤
        near, _d = nearest(GOAL['head'], q[::5] + move)
        back, _d = nearest(tree(p + move, t, head), GS['head'][::5])
        move += ((near - q[::5] - move).mean(0) + (GS['head'][::5] - back).mean(0)) / 2
    d = nearest(GOAL['head'], q + move)[1]
    d2 = nearest(tree(p + move, t, head), GS['head'])[1]
    out[n] = {'body': pc(body), 'head': pc((d.mean() + d2.mean()) / 2), 'head_95': pc(np.percentile(np.r_[d, d2], 95)),
              'parts': {k: pc(d[PART[tri] == k].mean()) for k in sorted(set(PART[tri]))}, 'head_move': [pc(x) for x in move]}
with open(JOB['out'], 'w', encoding='utf-8') as f:
    json.dump(out, f, ensure_ascii=False, indent=1)
print('MEASURE_OK', json.dumps(out, ensure_ascii=False))
