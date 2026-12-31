# 재질 비교와 약한 요철 만들기. 모드: measure | bump | render
import json
import math
import sys

import bpy
import numpy as np
from mathutils import Vector

with open(sys.argv[sys.argv.index('--') + 1], encoding='utf-8') as f:
    JOB = json.load(f)


def pixels(path):
    """왼쪽 위가 원점인 (h, w, 3), 파일에 적힌 값 그대로"""
    im = bpy.data.images.load(path)
    im.colorspace_settings.name = 'Non-Color'
    w, h = im.size
    a = np.empty(w * h * 4, np.float32)
    im.pixels.foreach_get(a)
    return a.reshape(h, w, 4)[::-1, :, :3].copy()


def mesh(m):
    pos = np.fromfile(m['pos'], np.float64).reshape(-1, 3)
    return pos, np.fromfile(m['uv'], np.float64).reshape(-1, 2), np.fromfile(m['idx'], np.uint32).reshape(-1, 3)


def surface(m):
    """겉넓이에 비례해 고른 점의 UV와 높이 (발바닥 0, 키 1)"""
    pos, uv, tri = mesh(m)
    e1, e2 = pos[tri[:, 1]] - pos[tri[:, 0]], pos[tri[:, 2]] - pos[tri[:, 0]]
    area = np.linalg.norm(np.cross(e1, e2), axis=1)
    rng = np.random.default_rng(1)
    t = rng.choice(len(tri), 200000, p=area / area.sum())
    r = rng.random((len(t), 2))
    r[r.sum(1) > 1] = 1 - r[r.sum(1) > 1]
    b = np.column_stack([1 - r.sum(1), r])[:, :, None]
    return (uv[tri[t]] * b).sum(1)


def sample(img, uv):
    h, w = img.shape[:2]
    return img[np.clip((uv[:, 1] % 1 * h).astype(int), 0, h - 1), np.clip((uv[:, 0] % 1 * w).astype(int), 0, w - 1)]


def tilt(img, uv):
    n = sample(img, uv) * 2 - 1
    n /= np.maximum(np.linalg.norm(n, axis=1), 1e-6)[:, None]
    return np.degrees(np.arccos(np.clip(n[:, 2], -1, 1)))


def measure():
    out = {}
    for name, m in JOB['models'].items():
        uv, r = surface(m), {}
        for role, f in m['images'].items():
            s = sample(pixels(f), uv)
            if role == 'normal':
                t = tilt(pixels(f), uv)
                r[role] = {'tilt_mean': float(t.mean()), 'tilt_p95': float(np.percentile(t, 95))}
            elif role == 'mr':
                r[role] = {k: {'mean': float(s[:, c].mean()), 'std': float(s[:, c].std())} for k, c in (('rough', 1), ('metal', 2))}
            else:
                y = s @ [0.2126, 0.7152, 0.0722]
                r[role] = {'rgb': [round(float(x) * 255, 1) for x in s.mean(0)], 'luma': round(float(y.mean()) * 255, 1)}
        out[name] = r
    with open(JOB['out'], 'w', encoding='utf-8') as f:
        json.dump(out, f, indent=1)


def coverage(m, h, w):
    _, uv, tri = mesh(m)
    mask = np.zeros((h, w), bool)
    p = uv[tri] * [w, h] - 0.5
    for a, b, c in p:
        x0, y0 = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)).astype(int), 0)
        x1, y1 = np.ceil(np.maximum(np.maximum(a, b), c)).astype(int)
        x1, y1 = min(x1, w - 1), min(y1, h - 1)
        d = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
        if abs(d) < 1e-9 or x1 < x0 or y1 < y0:
            continue
        x, y = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        u = ((x - a[0]) * (c[1] - a[1]) - (y - a[1]) * (c[0] - a[0])) / d
        v = ((b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0])) / d
        mask[y0:y1 + 1, x0:x1 + 1] |= (u >= 0) & (v >= 0) & (u + v <= 1)
    return mask


def bump():
    """B 무늬의 잔무늬만 높낮이로 본다. 큰 명암(눈, 코, 그늘)은 빼고, 진한 선은 눌러서 주름이 되지 않게 한다"""
    m = JOB['model']
    lum = pixels(m['images']['color']) @ np.array([0.2126, 0.7152, 0.0722])
    h, w = lum.shape
    mask = coverage(m, h, w).astype(np.float64)
    fy, fx = np.fft.fftfreq(h)[:, None], np.fft.rfftfreq(w)[None]
    blur = lambda a, s: np.fft.irfft2(np.fft.rfft2(a) * np.exp(-2 * (math.pi * s) ** 2 * (fx ** 2 + fy ** 2)), (h, w))
    soft = lambda s: blur(lum * mask, s) / np.maximum(blur(mask, s), 1e-3)
    fine = soft(JOB['fine']) - soft(JOB['coarse'])
    limit = 1.5 * fine[mask > 0].std()
    fine = np.tanh(fine / limit) * limit
    inside = blur(mask, 1.5) > 0.98  # 조각 경계는 평평하게
    dx = np.where(inside, (np.roll(fine, -1, 1) - np.roll(fine, 1, 1)) / 2, 0)
    dy = np.where(inside, (np.roll(fine, -1, 0) - np.roll(fine, 1, 0)) / 2, 0)
    uv = surface(m)

    def normal(k):
        n = np.dstack([-dx * k, dy * k, np.ones_like(dx)])  # glTF는 초록이 그림의 위쪽
        return n / np.linalg.norm(n, axis=2, keepdims=True) * 0.5 + 0.5

    lo, hi = 0.0, 1000.0
    for _ in range(18):
        k = (lo + hi) / 2
        lo, hi = (k, hi) if tilt(normal(k), uv).mean() < JOB['tilt'] else (lo, k)
    n = normal(k)
    im = bpy.data.images.new('n', w, h, alpha=False)
    im.colorspace_settings.name = 'Non-Color'
    im.pixels.foreach_set(np.dstack([n, np.ones((h, w))])[::-1].astype(np.float32).ravel())
    im.filepath_raw, im.file_format = JOB['out'], 'PNG'
    im.save()
    t = tilt(pixels(JOB['out']), uv)
    print('BUMP', json.dumps({'k': round(k, 2), 'tilt_mean': round(float(t.mean()), 2), 'tilt_p95': round(float(np.percentile(t, 95)), 2), 'covered': round(float(mask.mean()), 3)}))


def facets(pos, nor, tri):
    """음영이 얼마나 끊기나: 같은 자리 정점의 노멀이 벌어진 각도, 평평하게 칠해진 면의 비율"""
    _, inv = np.unique(np.round(pos, 6), axis=0, return_inverse=True)
    inv = inv.reshape(-1)
    s = np.zeros((inv.max() + 1, 3))
    np.add.at(s, inv, nor)
    s /= np.maximum(np.linalg.norm(s, axis=1), 1e-9)[:, None]
    split = np.degrees(np.arccos(np.clip((nor * s[inv]).sum(1), -1, 1)))
    c = nor[tri]
    flat = ((c[:, 0] * c[:, 1]).sum(1) > 0.9999) & ((c[:, 0] * c[:, 2]).sum(1) > 0.9999)
    return {'verts': len(pos), 'places': len(s), 'tris': len(tri), 'split_mean_deg': round(float(split.mean()), 1), 'flat_tri_pct': round(100 * float(flat.mean()), 1)}


def smooth():
    out = {}
    for name, m in JOB['models'].items():
        pos, _, tri = mesh(m)
        out[name] = facets(pos, np.fromfile(m['nor'], np.float64).reshape(-1, 3), tri)
        if name != JOB['target']:
            continue
        # 같은 자리의 정점을 하나로 보고 면 넓이로 평균한 뒤, 이웃과 몇 번 섞는다. 위치는 바꾸지 않는다
        _, inv = np.unique(np.round(pos, 6), axis=0, return_inverse=True)
        inv = inv.reshape(-1)
        t = inv[tri]
        n = np.zeros((inv.max() + 1, 3))
        fn = np.cross(pos[tri[:, 1]] - pos[tri[:, 0]], pos[tri[:, 2]] - pos[tri[:, 0]])
        for k in range(3):
            np.add.at(n, t[:, k], fn)
        n /= np.maximum(np.linalg.norm(n, axis=1), 1e-12)[:, None]
        for _ in range(JOB['rounds']):
            s = n.copy()
            for a, b in ((0, 1), (1, 2), (2, 0)):
                np.add.at(s, t[:, a], n[t[:, b]])
                np.add.at(s, t[:, b], n[t[:, a]])
            n = s / np.maximum(np.linalg.norm(s, axis=1), 1e-12)[:, None]
        n[inv].astype(np.float32).tofile(JOB['out'])
        out['smoothed'] = facets(pos, n[inv], tri)
    print('FACETS', json.dumps(out))


def render():
    """재질을 파일에 적힌 그대로 쓰고, 하늘빛이 비치는 곳에서 찍는다. 요철 세기만 앱처럼 0.3"""
    for m in JOB['models']:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=m['glb'])
        sc = bpy.context.scene
        arm = next(o for o in sc.objects if o.type == 'ARMATURE')
        body = next(o for o in sc.objects if o.type == 'MESH' and o.find_armature())
        for o in sc.objects:
            if o.type == 'MESH' and o is not body:
                o.hide_render = True
        arm.data.pose_position = 'REST'
        for mat in bpy.data.materials:
            for n in (mat.node_tree.nodes if mat.use_nodes else []):
                if n.type == 'NORMAL_MAP':
                    n.inputs['Strength'].default_value = 0.3
                if n.type == 'BSDF_PRINCIPLED' and m.get('plain'):  # 틀의 모양만 보려고 발광과 금속성을 끔
                    n.inputs['Emission Strength'].default_value = n.inputs['Metallic'].default_value = 0.0
        bpy.context.view_layer.update()
        e = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
        me = e.to_mesh()
        p = np.array([(e.matrix_world @ v.co)[:] for v in me.vertices])
        e.to_mesh_clear()
        lo, hi = p.min(0), p.max(0)
        size = hi[2] - lo[2]
        head = p[(p[:, 2] > lo[2] + size * 0.6) & (p[:, 1] < (lo[1] + hi[1]) / 2)]
        world = sc.world = bpy.data.worlds.new('w')
        world.use_nodes = True
        nt = world.node_tree
        co, sep, ramp = nt.nodes.new('ShaderNodeTexCoord'), nt.nodes.new('ShaderNodeSeparateXYZ'), nt.nodes.new('ShaderNodeValToRGB')
        half = nt.nodes.new('ShaderNodeMapRange')
        half.inputs['From Min'].default_value = -1
        nt.links.new(co.outputs['Generated'], sep.inputs[0])
        nt.links.new(sep.outputs['Z'], half.inputs['Value'])
        nt.links.new(half.outputs['Result'], ramp.inputs[0])
        nt.links.new(ramp.outputs[0], nt.nodes['Background'].inputs[0])
        el = ramp.color_ramp.elements  # Unity 기본 하늘과 비슷한 색
        el[0].position, el[0].color = 0.48, (0.13, 0.12, 0.11, 1)
        el[1].position, el[1].color = 1.0, (0.12, 0.22, 0.42, 1)
        mid = el.new(0.52)
        mid.color = (0.55, 0.62, 0.70, 1)
        sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
        sun.data.energy = 2.6
        sun.rotation_euler = (-Vector((0.5, -0.8, 1))).to_track_quat('-Z', 'Y').to_euler()
        cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
        cam.data.type = 'ORTHO'
        for o in (sun, cam):
            sc.collection.objects.link(o)
        sc.camera = cam
        sc.render.engine, sc.render.film_transparent = 'BLENDER_EEVEE_NEXT', True
        sc.view_settings.view_transform = 'Standard'
        for tag, q, d in (('face', head, Vector((0.25, -1, 0.1))), ('body', p, Vector((0.8, -1, 0.25)))):
            rot = (-d).to_track_quat('-Z', 'Y')
            r = np.array(rot.to_matrix())
            c = q @ r
            a, b = c.min(0), c.max(0)
            cam.rotation_euler = rot.to_euler()
            cam.data.ortho_scale = float(max(b[0] - a[0], b[1] - a[1])) * 1.06
            cam.location = Vector(r @ ((a + b) / 2)) + d.normalized() * size * 5
            cam.data.clip_start, cam.data.clip_end = size * 0.01, size * 20
            sc.render.resolution_x = sc.render.resolution_y = 560
            sc.render.filepath = f"{m['prefix']}_{tag}.png"
            bpy.ops.render.render(write_still=True)


{'measure': measure, 'bump': bump, 'smooth': smooth, 'render': render}[JOB['mode']]()
print('MATERIAL_OK')
