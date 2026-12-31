# 점을 찍을 틀 그림: 기본 자세를 정면/옆/뒤에서 직교로 그린다 (배경 투명, 빛 없이 원래 색).
# 실행: blender -b --factory-startup --python render_template.py -- jobs.json
# jobs.json: {"size": 1400, "models": [{"glb", "prefix", "side": 1 또는 -1}]}   side -1 = 머리가 오른쪽을 보는 옆모습
import json
import sys

import bpy
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOBS = json.load(f)

for model in JOBS['models']:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=model['glb'])
    sc = bpy.context.scene
    arm = next(o for o in sc.objects if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    body = next(o for o in sc.objects if o.type == 'MESH' and o.find_armature())
    for o in sc.objects:
        if o.type == 'MESH' and o is not body:
            o.hide_render = True
    bpy.context.view_layer.update()
    ev = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    mid, span = (lo + hi) / 2, max(hi - lo)
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
    sc.collection.objects.link(cam)
    sc.camera = cam
    cam.data.type = 'ORTHO'
    cam.data.ortho_scale = span * 1.04
    cam.data.clip_start, cam.data.clip_end = span * 0.01, span * 20
    sc.render.engine = 'BLENDER_WORKBENCH'
    sc.display.shading.light = 'FLAT'
    sc.display.shading.color_type = 'TEXTURE'
    sc.render.film_transparent = True
    sc.view_settings.view_transform = 'Standard'
    sc.render.resolution_x = sc.render.resolution_y = JOBS['size']
    info = {'lo': list(lo), 'hi': list(hi), 'mid': list(mid), 'ortho': span * 1.04, 'size': JOBS['size'], 'side': model['side']}
    for name, d in (('front', (0, -1, 0)), ('side', (model['side'], 0, 0)), ('back', (0, 1, 0))):
        d = Vector(d)
        cam.location = mid + d * span * 5
        cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
        sc.render.filepath = f"{model['prefix']}_{name}.png"
        bpy.ops.render.render(write_still=True)
    with open(f"{model['prefix']}_camera.json", 'w', encoding='utf-8') as f:
        json.dump(info, f)
print('TEMPLATE_OK')
