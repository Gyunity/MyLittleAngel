# 섞은 무늬 확인용 촬영. 재질은 파일 그대로, 요철 세기만 앱처럼 0.3. 하늘빛 + 햇빛.
# job.json: {"glb", "prefix", "size", "views": [...], "flat": true면 조명 없이 색 그림만, "eyes": [Blender 좌표 비율], "pose": 걷기 프레임 비율 또는 null}
import json
import sys

import bpy
import numpy as np
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=JOB['glb'])
sc = bpy.context.scene
arm = next(o for o in sc.objects if o.type == 'ARMATURE')
body = next(o for o in sc.objects if o.type == 'MESH' and o.find_armature())
for o in sc.objects:
    if o.type == 'MESH' and o is not body:
        o.hide_render = True
arm.data.pose_position = 'REST'
if JOB.get('pose') is not None:
    arm.data.pose_position = 'POSE'
    act = arm.animation_data.action or bpy.data.actions[0]
    a, b = act.frame_range
    sc.frame_set(round(a + (b - a) * JOB['pose']))
bpy.context.view_layer.update()
e = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
me = e.to_mesh()
p = np.empty(len(me.vertices) * 3, np.float32)
me.vertices.foreach_get('co', p)
w = np.array(e.matrix_world)
p = p.reshape(-1, 3) @ w[:3, :3].T + w[:3, 3]
e.to_mesh_clear()
lo, hi = p.min(0), p.max(0)
H = float(hi[2] - lo[2])
for mat in bpy.data.materials:
    if not mat.use_nodes:
        continue
    nt = mat.node_tree
    for n in list(nt.nodes):
        if n.type == 'NORMAL_MAP':
            n.inputs['Strength'].default_value = 0.3
        if n.type == 'BSDF_PRINCIPLED' and JOB.get('flat'):
            src = n.inputs['Base Color'].links[0].from_socket
            em = nt.nodes.new('ShaderNodeEmission')
            nt.links.new(src, em.inputs[0])
            out = next(o for o in nt.nodes if o.type == 'OUTPUT_MATERIAL')
            nt.links.new(em.outputs[0], out.inputs[0])
world = sc.world = bpy.data.worlds.new('w')
world.use_nodes = True
world.node_tree.nodes['Background'].inputs[0].default_value = (0.62, 0.66, 0.72, 1)
world.node_tree.nodes['Background'].inputs[1].default_value = 0.6
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
sun.data.energy, sun.data.angle = 2.2, 0.3
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
cam.data.type = 'ORTHO'
cam.data.clip_start, cam.data.clip_end = H * 0.01, H * 30
for o in (sun, cam):
    sc.collection.objects.link(o)
sc.camera = cam
sc.render.engine, sc.render.film_transparent = 'BLENDER_EEVEE_NEXT', True
sc.view_settings.view_transform = 'Standard'
sc.render.resolution_x = sc.render.resolution_y = JOB.get('size', 560)

mid = (lo + hi) / 2
head = p[(p[:, 2] > lo[2] + H * 0.62) & (p[:, 1] < mid[1])]
hc = (head.min(0) + head.max(0)) / 2
hs = float(max(np.ptp(head[:, 0]), np.ptp(head[:, 2])))
eyes = np.array(JOB['eyes']) if JOB.get('eyes') else hc
L = float(max(hi - lo))
back = np.array([mid[0], mid[1] + 0.1 * L, hi[2] - 0.3 * H])
VIEWS = {  # 이름: (보는 쪽, 가운데, 크기)
    'face': ((0, -1, 0.05), hc, hs * 1.15), 'eyes': ((0, -1, 0), eyes, hs * 0.5),
    'faceL': ((0.75, -1, 0.1), hc, hs * 1.25), 'faceR': ((-0.75, -1, 0.1), hc, hs * 1.25),
    'nape': ((0.35, 1, 0.9), hc, hs * 1.4), 'top': ((0.15, 0.35, 1), mid, L * 1.12), 'topface': ((0.2, -0.8, 1), hc, hs * 1.3),
    'sideL': ((1, 0, 0.1), mid, L * 1.08), 'sideR': ((-1, 0, 0.1), mid, L * 1.08), 'rear': ((0.6, 1, 0.6), mid, L * 1.12), 'app': ((0.7, -1, 0.45), mid, L * 1.12),
}
for v in JOB['views']:
    d, c, s = VIEWS[v]
    d = Vector(d).normalized()
    cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    cam.location, cam.data.ortho_scale = Vector(c) + d * L * 5, s
    sun.rotation_euler = (-(d + Vector((0.3, 0, 0.9)))).to_track_quat('-Z', 'Y').to_euler()
    sc.render.filepath = f"{JOB['prefix']}_{v}.png"
    bpy.ops.render.render(write_still=True)
print('SHOT_OK')
