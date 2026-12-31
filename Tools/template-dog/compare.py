# Blender로 모델을 정면/옆/뒤/얼굴에서 그린다. 실행: blender -b --factory-startup --python compare.py -- jobs.json
# jobs.json: {"size": 800, "models": [{"glb": "...", "prefix": "..."}]}
import json
import sys

import bpy
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOBS = json.load(f)

# glTF의 앞(+Z)은 Blender에서 -Y
VIEWS = {'front': Vector((0, -1, 0)), 'side': Vector((1, 0, 0)), 'back': Vector((0, 1, 0)), 'face': Vector((0, -1, 0))}
NORMAL_STRENGTH = 0.3  # 앱의 GlbRuntimeLoader.normalStrength와 같게


def points(meshes, keep=None):
    dg = bpy.context.evaluated_depsgraph_get()
    out = []
    for m in meshes:
        e = m.evaluated_get(dg)
        me = e.to_mesh()
        ids = keep(m) if keep else None
        out += [e.matrix_world @ v.co for v in me.vertices if ids is None or v.index in ids]
        e.to_mesh_clear()
    return out


def box(pts):
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    return lo, hi


def head_vertices(arm):
    names = set()
    root = arm.data.bones.get('head') if arm else None
    if root:
        names = {root.name} | {b.name for b in root.children_recursive}

    def pick(m):
        groups = {g.index for g in m.vertex_groups if g.name in names}
        return {v.index for v in m.data.vertices if sum(g.weight for g in v.groups if g.group in groups) > 0.5}
    return pick if names else None


def even_materials():
    """발광과 반사를 끄고 노멀 세기를 앱과 맞춰, 모델끼리 조명 조건을 같게 한다"""
    for mat in bpy.data.materials:
        if not mat.use_nodes:
            continue
        for n in mat.node_tree.nodes:
            if n.type == 'NORMAL_MAP':
                n.inputs['Strength'].default_value = NORMAL_STRENGTH
            elif n.type == 'BSDF_PRINCIPLED':
                for key, val in (('Emission Strength', 0.0), ('Specular IOR Level', 0.0), ('Metallic', 0.0), ('Roughness', 1.0)):
                    for link in list(n.inputs[key].links):
                        mat.node_tree.links.remove(link)
                    n.inputs[key].default_value = val


def render(model):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=model['glb'])
    sc = bpy.context.scene
    arm = next((o for o in sc.objects if o.type == 'ARMATURE'), None)
    meshes = [o for o in sc.objects if o.type == 'MESH' and (arm is None or o.find_armature())]
    for o in sc.objects:
        if o.type == 'MESH' and o not in meshes:
            o.hide_render = True  # Blender가 뼈 표시용으로 만든 도형
    if arm:
        arm.data.pose_position = 'REST'
    bpy.context.view_layer.update()
    lo, hi = box(points(meshes))
    k = 1.0 / (hi.z - lo.z)  # 모든 모델을 같은 키로
    holder = bpy.data.objects.new('holder', None)
    sc.collection.objects.link(holder)
    for o in [o for o in sc.objects if o.parent is None and o is not holder]:
        o.parent = holder
    holder.scale = (k, k, k)
    bpy.context.view_layer.update()
    lo, hi = box(points(meshes))
    pick = head_vertices(arm)
    head = points(meshes, pick) if pick else []
    # 머리 뼈에 정수리만 묶인 모델(e8cf)이 있어, 머리가 너무 작게 잡히면 몸 앞쪽 위 부분으로 대신한다
    if not head or box(head)[1].z - box(head)[0].z < 0.25 * (hi.z - lo.z):
        head = [p for p in points(meshes) if p.z > lo.z + (hi.z - lo.z) * 0.62 and p.y < (lo.y + hi.y) / 2]
    even_materials()

    world = bpy.data.worlds.new('w')
    sc.world = world
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs[0].default_value = (1, 1, 1, 1)
    world.node_tree.nodes['Background'].inputs[1].default_value = 0.7
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    sun.data.energy = 1.2
    sun.data.angle = 0.5
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
    cam.data.type = 'ORTHO'
    sc.collection.objects.link(cam)
    sc.camera = cam
    sc.render.engine = 'BLENDER_EEVEE_NEXT'
    sc.render.film_transparent = True
    sc.render.resolution_x = sc.render.resolution_y = JOBS['size']
    sc.view_settings.view_transform = 'Standard'
    for view, d in VIEWS.items():
        a, b = box(head) if view == 'face' else (lo, hi)
        mid, ext = (a + b) / 2, b - a
        width = ext.y if view == 'side' else ext.x
        cam.data.ortho_scale = max(width, ext.z) * 1.08
        cam.location = mid + d * 10
        cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
        # 해는 항상 카메라 위쪽에 두어 어느 방향이든 밝기가 같게
        sun.rotation_euler = (-(d + Vector((0, 0, 0.8)))).to_track_quat('-Z', 'Y').to_euler()
        sc.render.filepath = f"{model['prefix']}_{view}.png"
        bpy.ops.render.render(write_still=True)


for job in JOBS['models']:
    render(job)
print('RENDER_OK')
