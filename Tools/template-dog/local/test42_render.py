# 시험 4-2 촬영. 조명, 재질, 얼굴 자르기는 시험 4(test4_render.py)와 같다. 뼈 이름과 화면 크기만 다르다.
# job: {"mode": "views"|"walk", "side": 1|-1, "models": [{"glb", "base", "prefix", "throat", "nape", "marks": 표시할지, "feet": 발도 표시할지}]}
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

sys.dont_write_bytecode = True  # __pycache__를 만들지 않음
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import test4_render as T  # noqa: E402

JOB, V3 = T.JOB, T.V3
S = JOB.get('side', 1)


def feet_mid(p):
    low = p[p[:, 2] < 0.08, 1]
    return (low.min() + low.max()) / 2


def ring(sc, cam, at, d, r):
    m = bpy.data.materials.get('ring') or bpy.data.materials.new('ring')
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    e, o = nt.nodes.new('ShaderNodeEmission'), nt.nodes.new('ShaderNodeOutputMaterial')
    e.inputs[0].default_value = (1, 0.02, 0.02, 1)
    nt.links.new(e.outputs[0], o.inputs[0])
    bpy.ops.mesh.primitive_torus_add(major_radius=r, minor_radius=r * 0.09, location=Vector(at) + d * 4, rotation=(-d).to_track_quat('-Z', 'Y').to_euler())
    ob = bpy.context.object
    ob.data.materials.append(m)
    return ob


def tris(body):
    body.data.calc_loop_triangles()
    return np.array([t.vertices[:] for t in body.data.loop_triangles])


def pairs_of(rest, tri):
    _, inv = np.unique(np.round(rest, 5), axis=0, return_inverse=True)
    inv, und = inv.reshape(-1), {}
    for t, f in enumerate(tri):
        for i, j in ((0, 1), (1, 2), (2, 0)):
            und.setdefault(tuple(sorted((inv[f[i]], inv[f[j]]))), []).append(t)
    return np.array([v for v in und.values() if len(v) == 2])


def bends(p, tri, pr):
    n = np.cross(p[tri[:, 1]] - p[tri[:, 0]], p[tri[:, 2]] - p[tri[:, 0]])
    n /= np.maximum(np.linalg.norm(n, axis=1), 1e-15)[:, None]
    return (n[pr[:, 0]] * n[pr[:, 1]]).sum(1)


def start(path):
    sc, arm, body, cam, sun = T.load(path)
    act = arm.animation_data.action or bpy.data.actions[0]
    arm.animation_data.action = act
    a, b = act.frame_range
    return sc, arm, body, cam, sun, [round(a + (b - a) * k / 4) for k in range(4)]


def walk(m):
    sc, arm, body, cam, sun, frames = start(m['base'])
    tri, rest = tris(body), T.points(body)
    pr = pairs_of(rest, tri)
    flat = bends(rest, tri, pr) > 0
    names = {g.index: g.name for g in body.vertex_groups}
    paw = {}
    for v in body.data.vertices:
        g = max(v.groups, key=lambda q: q.weight)
        n = names[g.group]
        if ('Foot' in n or 'Toe' in n) and g.weight > 0.6:
            paw.setdefault((n[:4], n[-1]), []).append(v.index)
    arm.data.pose_position, old, down = 'POSE', [], []
    for fr in frames:
        sc.frame_set(fr)
        p = T.points(body)
        old.append(bends(p, tri, pr) < -0.5)
        down.append({k: p[i, 2].min() for k, i in paw.items()})
    ground = np.median([min(d.values()) for d in down])
    k0 = bpy.data.objects['holder'].scale[0]
    sc, arm, body, cam, sun, frames = start(m['glb'])
    floor = ground * bpy.data.objects['holder'].scale[0] / k0  # 키가 달라져 확대 비율도 달라지므로 바닥 높이도 맞춤
    w = m.get('foot')
    pick = min(range(4), key=lambda i: min(abs(frames[i] - w['key']), 16 - abs(frames[i] - w['key']))) if w else -1
    arm.data.pose_position, info = 'POSE', []
    for i, fr in enumerate(frames):
        sc.frame_set(fr)
        p = T.points(body)
        new = (bends(p, tri, pr) < -0.5) & flat & ~old[i]
        spots = []
        if m.get('marks'):
            c = p[tri[pr[new, 0]]].mean(1)
            while len(c) >= 6 and len(spots) < 4:  # 새로 접힌 곳이 모인 자리
                near = np.linalg.norm(c[:, None] - c[None], axis=2) < 0.07
                k = near.sum(1).argmax()
                if near[k].sum() < 6:
                    break
                spots.append((c[near[k]].mean(0), 0.06))
                c = c[~near[k]]
        feet = {}
        for k, ids in paw.items():
            z = p[ids, 2].min()
            off = z - floor
            if (down[i][k] < ground + 0.012 and abs(off) > 0.02) or off < -0.02:
                feet['/'.join(k)] = round(float(off) * 100, 1)
                if m.get('marks') and not (i == pick and k == (w['foot'][:4], w['foot'][-1])):
                    spots.append((p[ids].mean(0), 0.075))
            if i == pick and k == (w['foot'][:4], w['foot'][-1]):  # 가장 나쁜 발은 그 순간에 가장 가까운 자세에 표시
                spots.append((p[ids].mean(0), 0.1))
        side = V3(S, -0.15, 0.1)
        c = T.middle(p, side)
        rings = [ring(sc, cam, at, side, r) for at, r in spots]
        T.shoot(sc, cam, sun, side, c, 1.95, 1000, 640, f"{m['prefix']}_walk{i}_body.png")
        for o in rings:
            bpy.data.objects.remove(o)
        bone = lambda n: np.array(arm.matrix_world @ arm.pose.bones[n].head)
        for tag, d, at, sc_ in (('neck', V3(0.8 * S, 0.9, 0.45), bone('neck2'), 0.8), ('front', V3(0.55 * S, -1, 0.05), bone('frontLwr.L') * [0, 1, 1], 0.7), ('rear', V3(S, 0.5, 0.05), bone('rearLwr.L') * [0, 1, 1], 0.75)):
            T.shoot(sc, cam, sun, d, at, sc_, 640, 640, f"{m['prefix']}_walk{i}_{tag}.png")
        info.append({'frame': fr, 'new_folds': int(new.sum()), 'marks': len(spots), 'feet': feet})
    with open(m['prefix'] + '_walk.json', 'w', encoding='utf-8') as f:
        json.dump(info, f, indent=1)
    print('WALK', m['prefix'].split('\\')[-1], json.dumps(info))


def views(m):
    import bmesh
    sc, arm, body, cam, sun = T.load(m['glb'])
    p = T.points(body)
    cy = feet_mid(p)
    for name, d in {'body_angle': V3(0.75 * S, -1, 0.25), 'body_side': V3(S, 0, 0), 'back': V3(0, 1, 0)}.items():
        T.shoot(sc, cam, sun, d, T.middle(p, d) * [1, 1, 0] + [0, 0, 0.5], 1.95, 1300, 900, f"{m['prefix']}_{name}.png")
    (y0, z0), (y1, z1) = m['throat'], m['nape']
    t = Vector((0, y1 - y0, z1 - z0))
    no = Vector((0, -t.z, t.y))
    no = no if no.z > 0 else -no
    inv = body.matrix_world.inverted()
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=inv @ Vector((0, y0 + cy, z0)), plane_no=(body.matrix_world.to_3x3().transposed() @ no).normalized(), clear_inner=True, dist=1e-9)
    mw = body.matrix_world
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if (mw @ v.co).y > y1 + cy + 0.03], context='VERTS')
    bm.to_mesh(body.data)
    bm.free()
    q = T.points(body)
    for name, d in {'face_front': V3(0, -1, 0), 'face_side': V3(S, 0, 0), 'face_angle': V3(0.75 * S, -1, 0.15)}.items():
        size = max(np.ptp(q[:, 1]), np.ptp(q[:, 2]), np.ptp(q[:, 0])) * 1.12  # 머리 크기가 서로 많이 달라 얼굴 그림은 머리 크기를 맞춤
        T.shoot(sc, cam, sun, d, T.middle(q, d), size, 1000, 1000, f"{m['prefix']}_{name}.png")


for model in JOB['models']:
    (views if JOB['mode'] == 'views' else walk)(model)
print('T42_OK')
