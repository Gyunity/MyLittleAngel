# UV가 다를 때만 쓰는 대안: 결과 모델의 색을 틀의 UV로 다시 굽는다 (무료, 이 PC에서 실행)
# 실행: blender -b --factory-startup --python bake.py -- 결과.glb 보낸틀.glb 나올그림.png 크기
import sys

import bpy
from mathutils import Vector

result, template, out, size = sys.argv[sys.argv.index('--') + 1:]
bpy.ops.wm.read_factory_settings(use_empty=True)


def load(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    objs = [o for o in bpy.data.objects if o not in before and o.type == 'MESH']
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    # 가운데와 크기를 맞춤
    co = [v.co for v in o.data.vertices]
    lo = Vector([min(c[i] for c in co) for i in range(3)])
    hi = Vector([max(c[i] for c in co) for i in range(3)])
    mid, k = (lo + hi) / 2, 1.0 / max(hi - lo)
    for v in o.data.vertices:
        v.co = (v.co - mid) * k
    return o


src, dst = load(result), load(template)
for mat in src.data.materials:  # 색만 옮기도록 발광으로 바꿈
    nt = mat.node_tree
    tex = nt.nodes['Principled BSDF'].inputs['Base Color'].links[0].from_node
    em = nt.nodes.new('ShaderNodeEmission')
    nt.links.new(tex.outputs['Color'], em.inputs['Color'])
    nt.links.new(em.outputs[0], next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL').inputs['Surface'])

img = bpy.data.images.new('baked', int(size), int(size))
mat = bpy.data.materials.new('target')
mat.use_nodes = True
node = mat.node_tree.nodes.new('ShaderNodeTexImage')
node.image = img
mat.node_tree.nodes.active = node
dst.data.materials.clear()
dst.data.materials.append(mat)
sc = bpy.context.scene
sc.render.engine = 'CYCLES'
sc.cycles.samples = 1
sc.view_settings.view_transform = 'Standard'
bpy.ops.object.select_all(action='DESELECT')
src.select_set(True)
dst.select_set(True)
bpy.context.view_layer.objects.active = dst
bpy.ops.object.bake(type='EMIT', use_selected_to_active=True, cage_extrusion=0.002, max_ray_distance=0.004, margin=16)
img.filepath_raw = out
img.file_format = 'PNG'
img.save()
print('BAKE_OK')
