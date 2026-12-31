# 시험 4 촬영. 털 요철, 반사, 발광을 모두 끄고 같은 조명으로 찍는다.
# job.json: {"mode": "views" | "walk", "models": [{"glb", "prefix", "throat": [y, z], "nape": [y, z]}]}
#   throat/nape: 키 = 1, 발바닥 = 0, 몸 앞뒤 가운데 = 0으로 잰 목 앞과 목덜미. 얼굴 그림은 이 선 아래를 잘라 몸과 꼬리를 숨긴다.
import json
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)
V3 = lambda *a: Vector(a).normalized()
FACE = {'face_front': V3(0, -1, 0), 'face_side': V3(1, 0, 0), 'face_angle': V3(0.75, -1, 0.15)}
BODY = {'body_angle': V3(0.75, -1, 0.25), 'body_side': V3(1, 0, 0), 'back': V3(0, 1, 0)}


def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    sc = bpy.context.scene
    arm = next(o for o in sc.objects if o.type == 'ARMATURE')
    body = next(o for o in sc.objects if o.type == 'MESH' and o.find_armature())
    for o in sc.objects:
        if o.type == 'MESH' and o is not body:
            o.hide_render = True
    holder = bpy.data.objects.new('holder', None)
    sc.collection.objects.link(holder)
    for o in [o for o in sc.objects if o.parent is None and o is not holder]:
        o.parent = holder
    arm.data.pose_position = 'REST'
    p = points(body)
    k = 1 / float(np.ptp(p[:, 2]))
    holder.scale = (k, k, k)
    p = points(body)
    holder.location = (-(p[:, 0].min() + p[:, 0].max()) / 2, 0, -p[:, 2].min())
    bpy.context.view_layer.update()
    for mat in bpy.data.materials:
        for n in (mat.node_tree.nodes if mat.use_nodes else []):
            if n.type == 'BSDF_PRINCIPLED':
                for key, val in (('Normal', None), ('Emission Strength', 0.0), ('Specular IOR Level', 0.0), ('Metallic', 0.0), ('Roughness', 1.0)):
                    for link in list(n.inputs[key].links):
                        mat.node_tree.links.remove(link)
                    if val is not None:
                        n.inputs[key].default_value = val
    sc.world = bpy.data.worlds.new('w')
    sc.world.use_nodes = True
    bg = sc.world.node_tree.nodes['Background'].inputs
    bg[0].default_value, bg[1].default_value = (1, 1, 1, 1), 0.7
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    sun.data.energy, sun.data.angle = 1.2, 0.5
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
    cam.data.type = 'ORTHO'
    for o in (sun, cam):
        sc.collection.objects.link(o)
    sc.camera = cam
    sc.render.engine, sc.render.film_transparent = 'BLENDER_EEVEE_NEXT', True
    sc.view_settings.view_transform = 'Standard'
    return sc, arm, body, cam, sun


def points(body):
    bpy.context.view_layer.update()
    e = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = e.to_mesh()
    a = np.empty(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get('co', a)
    w = np.array(e.matrix_world)
    e.to_mesh_clear()
    return a.reshape(-1, 3) @ w[:3, :3].T + w[:3, 3]


def shoot(sc, cam, sun, d, center, scale, w, h, path):
    cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    cam.location, cam.data.ortho_scale = Vector(center) + d * 10, scale
    sun.rotation_euler = (-(d + Vector((0, 0, 0.8)))).to_track_quat('-Z', 'Y').to_euler()
    sc.render.resolution_x, sc.render.resolution_y, sc.render.filepath = w, h, path
    bpy.ops.render.render(write_still=True)


def middle(p, d):
    r = np.array((-d).to_track_quat('-Z', 'Y').to_matrix())
    c = p @ r
    return r @ ((c.min(0) + c.max(0)) / 2)


def views(m):
    sc, arm, body, cam, sun = load(m['glb'])
    p = points(body)
    cy = (p[p[:, 2] < 0.1, 1].min() + p[p[:, 2] < 0.1, 1].max()) / 2  # 네 발의 가운데
    for name, d in BODY.items():
        shoot(sc, cam, sun, d, (0, cy, 0.5), 1.62, 1200, 900, f"{m['prefix']}_{name}.png")
    # 목 선 아래를 잘라 낸다
    (y0, z0), (y1, z1) = m['throat'], m['nape']
    t = Vector((0, y1 - y0, z1 - z0))
    no = Vector((0, -t.z, t.y))
    no = no if no.z > 0 else -no
    inv = body.matrix_world.inverted()
    co, n2 = inv @ Vector((0, y0 + cy, z0)), (body.matrix_world.to_3x3().transposed() @ no).normalized()
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=co, plane_no=n2, clear_inner=True, dist=1e-9)
    # 목덜미보다 뒤로 남은 조각(꼬리)도 지운다
    mw = body.matrix_world
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if (mw @ v.co).y > y1 + cy + 0.06], context='VERTS')
    bm.to_mesh(body.data)
    bm.free()
    q = points(body)
    for name, d in FACE.items():
        shoot(sc, cam, sun, d, middle(q, d), 0.66, 1000, 1000, f"{m['prefix']}_{name}.png")


def walk(m):
    """걷는 자세 네 개. 관절 둘레를 가까이 찍고, 변형 전 틀보다 더 늘어나거나 뒤집힌 곳을 센다"""
    out = {}
    for key in ('base', 'glb'):
        sc, arm, body, cam, sun = load(m[key])
        rest = points(body)
        tri = np.array([t.vertices[:] for t in body.data.loop_triangles]) if len(body.data.loop_triangles) else None
        if tri is None:
            body.data.calc_loop_triangles()
            tri = np.array([t.vertices[:] for t in body.data.loop_triangles])
        e = np.unique(np.sort(np.vstack([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]), 1), axis=0)
        length = lambda p: np.linalg.norm(p[e[:, 0]] - p[e[:, 1]], axis=1)
        nor = lambda p: np.cross(p[tri[:, 1]] - p[tri[:, 0]], p[tri[:, 2]] - p[tri[:, 0]])
        arm.data.pose_position = 'POSE'
        act = arm.animation_data.action or bpy.data.actions[0]
        arm.animation_data.action = act
        a, b = act.frame_range
        frames = [round(a + (b - a) * k / 4) for k in range(4)]
        stretch, folds, r0 = [], [], np.maximum(length(rest), 1e-5)
        vn = {'rest': nor(rest)}
        _, inv = np.unique(np.round(rest, 5), axis=0, return_inverse=True)
        inv = inv.reshape(-1)
        und = {}
        for t, f in enumerate(tri):
            for i, j in ((0, 1), (1, 2), (2, 0)):
                und.setdefault(tuple(sorted((inv[f[i]], inv[f[j]]))), []).append(t)
        pairs = np.array([v for v in und.values() if len(v) == 2])
        unit = lambda n: n / np.maximum(np.linalg.norm(n, axis=1), 1e-12)[:, None]
        rest_cos = (unit(vn['rest'])[pairs[:, 0]] * unit(vn['rest'])[pairs[:, 1]]).sum(1)
        for i, fr in enumerate(frames):
            sc.frame_set(fr)
            p = points(body)
            stretch.append(length(p) / r0)
            n = unit(nor(p))
            c = (n[pairs[:, 0]] * n[pairs[:, 1]]).sum(1)
            folds.append(int(((c < -0.5) & (rest_cos > 0)).sum()))  # 기본 자세에서 펴져 있다가 접힌 곳
            if key == 'glb':
                bone = lambda n: np.array(arm.matrix_world @ arm.pose.bones[n].head)
                spots = (('body', V3(1, -0.15, 0.1), None, 1.45), ('neck', V3(0.8, 0.9, 0.45), bone('head') + [0, 0.08, 0.03], 0.6),
                         ('front', V3(0.55, -1, 0.05), bone('frontleg0') * [0, 1, 1] + [0, 0, 0.0], 0.6), ('rear', V3(1, 0.5, 0.05), bone('backleg0') * [0, 1, 1], 0.62))
                for tag, d, c, scale in spots:
                    shoot(sc, cam, sun, d, middle(p, d) if c is None else c, scale, 900 if tag == 'body' else 640, 640, f"{m['prefix']}_walk{i}_{tag}.png")
        out[key] = {'frames': frames, 'stretch': np.array(stretch), 'folds': folds}
    s0, s1 = out['base']['stretch'], out['glb']['stretch']
    rep = {'frames': out['glb']['frames'], 'folds_before': out['base']['folds'], 'folds_after': out['glb']['folds'], 'edges': s1.shape[1],
           'stretched_1.6x_before': [int(x) for x in (s0 > 1.6).sum(1)], 'stretched_1.6x_after': [int(x) for x in (s1 > 1.6).sum(1)],
           'max_stretch_before': round(float(s0.max()), 2), 'max_stretch_after': round(float(s1.max()), 2)}
    with open(m['prefix'] + '_walk.json', 'w', encoding='utf-8') as f:
        json.dump(rep, f, indent=1)
    print('WALK', json.dumps(rep))


if __name__ == '__main__':
    for model in JOB['models']:
        (views if JOB['mode'] == 'views' else walk)(model)
    print('T4_OK')
