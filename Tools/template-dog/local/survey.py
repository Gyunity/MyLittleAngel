# 설문용 촬영: 얼굴 정면, 비스듬한 전신, 옆 전신. 조명과 재질 조건은 ../compare.py와 같다.
# 실행: blender -b --factory-startup --python survey.py -- job.json
# job.json: {"side": 1 또는 -1 (1이면 왼쪽을 봄), "models": [{"glb": "...", "prefix": "..."}]}
# 카메라는 첫 모델에서 한 번만 정해 모두에게 똑같이 쓰고, 윤곽이 픽셀까지 같은지 확인한다.
import json
import sys

import bpy
import numpy as np
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)
SIDE = JOB['side']
VIEWS = {'face': (Vector((0, -1, 0)), 1200, 1200), 'angle': (Vector((SIDE * 0.75, -1, 0.25)).normalized(), 1200, 800), 'side': (Vector((SIDE, 0, 0)), 1200, 800)}
CAMS, ALPHA = {}, {}


def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    sc = bpy.context.scene
    arm = next(o for o in sc.objects if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    body = [o for o in sc.objects if o.type == 'MESH' and o.find_armature()]
    for o in sc.objects:
        if o.type == 'MESH' and o not in body:
            o.hide_render = True
    holder = bpy.data.objects.new('holder', None)
    sc.collection.objects.link(holder)
    for o in [o for o in sc.objects if o.parent is None and o is not holder]:
        o.parent = holder
    return sc, body, holder


def points(body):
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    out = []
    for m in body:
        e = m.evaluated_get(dg)
        me = e.to_mesh()
        a = np.empty(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get('co', a)
        w = np.array(e.matrix_world)
        out.append(a.reshape(-1, 3) @ w[:3, :3].T + w[:3, 3])
        e.to_mesh_clear()
    return np.vstack(out)


def even_materials():
    for mat in bpy.data.materials:
        for n in (mat.node_tree.nodes if mat.use_nodes else []):
            if n.type == 'NORMAL_MAP':
                n.inputs['Strength'].default_value = 0.3
            elif n.type == 'BSDF_PRINCIPLED':
                for key, val in (('Emission Strength', 0.0), ('Specular IOR Level', 0.0), ('Metallic', 0.0), ('Roughness', 1.0)):
                    for link in list(n.inputs[key].links):
                        mat.node_tree.links.remove(link)
                    n.inputs[key].default_value = val


def normals_off():
    """털 요철만 끔. 나머지 재질은 파일 그대로 두고, 후보끼리 같은지 볼 수 있게 요약을 돌려줌"""
    out = []
    for mat in sorted((m for m in bpy.data.materials if m.use_nodes), key=lambda m: m.name):
        for n in mat.node_tree.nodes:
            if n.type != 'BSDF_PRINCIPLED':
                continue
            for link in list(n.inputs['Normal'].links):
                mat.node_tree.links.remove(link)
            for s in n.inputs:
                if s.name != 'Base Color' and hasattr(s, 'default_value'):
                    v = s.default_value
                    out.append((s.name, tuple(v) if hasattr(v, '__len__') else v, [l.from_node.type for l in s.links]))
        for img in sorted({n.image.name for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE' and n.image and 'metallic' in n.image.name}):
            im = bpy.data.images[img]
            a = np.empty(im.size[0] * im.size[1] * 4, np.float32)
            im.pixels.foreach_get(a)
            out.append((img, tuple(im.size), float(a.astype(np.float64).sum())))
    return out


def decide_cameras(p):
    lo, hi = p.min(0), p.max(0)
    head = p[(p[:, 2] > lo[2] + (hi[2] - lo[2]) * 0.62) & (p[:, 1] < (lo[1] + hi[1]) / 2)]
    for view, (d, w, h) in VIEWS.items():
        q = head if view == 'face' else p
        rot = (-d).to_track_quat('-Z', 'Y')
        r = np.array(rot.to_matrix())
        c = q @ r  # 카메라 좌표의 오른쪽, 위
        a, b = c.min(0), c.max(0)
        CAMS[view] = [rot, Vector(r @ ((a + b) / 2)) + d * 10, max(b[0] - a[0], (b[1] - a[1]) * w / h) * 1.06]
    CAMS['angle'][2] = CAMS['side'][2] = max(CAMS['angle'][2], CAMS['side'][2])  # 두 전신은 같은 크기로


for model in JOB['models']:
    sc, body, holder = load(model['glb'])
    p = points(body)
    holder.scale = [1.0 / float(np.ptp(p[:, 2]))] * 3
    p = points(body)
    if not CAMS:
        decide_cameras(p)
    if JOB.get('onlyNormalOff'):
        state = normals_off()
        if state != ALPHA.setdefault('material', state):
            raise SystemExit('후보끼리 색 말고 다른 재질이 다름')
    else:
        even_materials()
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
    for view, (d, w, h) in VIEWS.items():
        rot, loc, ortho = CAMS[view]
        cam.rotation_euler, cam.location, cam.data.ortho_scale = rot.to_euler(), loc, ortho
        sun.rotation_euler = (-(d + Vector((0, 0, 0.8)))).to_track_quat('-Z', 'Y').to_euler()
        sc.render.resolution_x, sc.render.resolution_y = w, h
        sc.render.filepath = f"{model['prefix']}_{view}.png"
        bpy.ops.render.render(write_still=True)
        img = bpy.data.images.load(sc.render.filepath)
        px = np.empty(w * h * 4, np.float32)
        img.pixels.foreach_get(px)
        a = px.reshape(h, w, 4)[..., 3] > 0.5
        diff = int((a != ALPHA.setdefault(view, a)).sum())
        if diff > 20 or a[-1].any() or a[:, 0].any() or a[:, -1].any() or (view != 'face' and a[0].any()):
            raise SystemExit(f'윤곽이 다르거나 화면 밖으로 나감: {view} {diff}')
print('SURVEY_OK 세 후보의 윤곽이 모든 각도에서 같음')
