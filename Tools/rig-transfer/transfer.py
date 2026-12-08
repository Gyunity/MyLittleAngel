"""SampleDog 뼈대·웨이트·걷기 클립을 뼈 없는 메시(Meshy 리메시 GLB)에 이식한다.

Blender 4.4 헤드리스 실행:
  blender -b --factory-startup -P transfer.py -- <입력.glb> <출력.glb> [옵션]

옵션:
  --ref <glb>     기준 모델 (기본: Assets/StreamingAssets/SampleDog.glb)
  --yaw <deg>     기준 모델 방향을 강제 (0/90/180/270). 기본은 자동 선택(0 우선)
  --preview       출력 옆에 걷기 프레임 미리보기 PNG를 렌더링

처리 순서 (Docs/rig-transfer-automation.md):
  1. 기준·대상 GLB 불러오기
  2. 정점 2~98% 범위 상자로 초기 크기·위치 → ICP(균일 크기 + 이동)로 미세 조정.
     맞춘 변환은 기준 뼈대 오브젝트에 적용 (대상 메시는 원래 좌표 유지, 걷기 클립 키는 그대로 유효)
  3. parent_set(ARMATURE_NAME)
  4. data_transfer(가장 가까운 면 보간, 소스 모든 레이어 → 대상 이름) + 4개 제한 + normalize
  5. 기준 메시 삭제 후 GLB 내보내기 (걷기 클립 포함)
"""
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix
from mathutils.kdtree import KDTree

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
DEFAULT_REF = os.path.normpath(os.path.join(SCRIPT_DIR, "..", "..", "Assets", "StreamingAssets", "SampleDog.glb"))

PCT_LO, PCT_HI = 2.0, 98.0
ICP_SAMPLES = 4000
ICP_ITERS = 40
ICP_TRIM = 0.9          # 잔차가 작은 90% 쌍만 사용 (털 끝·떨어진 조각 무시)
YAW_SWITCH_RATIO = 0.85  # 0°보다 15% 이상 나을 때만 다른 방향 채택
MAX_INFLUENCES = 4


def log(msg):
    print(f"[transfer] {msg}", flush=True)


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    pos, opts = [], {"ref": DEFAULT_REF, "yaw": None, "preview": False}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == "--ref":
            opts["ref"] = argv[i + 1]; i += 2
        elif a == "--yaw":
            opts["yaw"] = float(argv[i + 1]); i += 2
        elif a == "--preview":
            opts["preview"] = True; i += 1
        else:
            pos.append(a); i += 1
    if len(pos) != 2:
        sys.exit("사용법: blender -b --factory-startup -P transfer.py -- <입력.glb> <출력.glb> [--ref glb] [--yaw deg] [--preview]")
    return os.path.abspath(pos[0]), os.path.abspath(pos[1]), opts


def import_glb(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    return [o for o in bpy.data.objects if o not in before]


def world_verts(obj):
    """평가된(현재 포즈 적용) 메시의 월드 좌표 정점 (N,3)."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    co = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    ev.to_mesh_clear()
    co = co.reshape(-1, 3)
    m = np.array(obj.matrix_world)
    return co @ m[:3, :3].T + m[:3, 3]


def build_tree(pts):
    t = KDTree(len(pts))
    for i, p in enumerate(pts):
        t.insert(p, i)
    t.balance()
    return t


def nearest(tree, pts, ref_pts):
    idx = np.fromiter((tree.find(p)[1] for p in pts), dtype=np.int64, count=len(pts))
    return ref_pts[idx]


def solve_scale_translation(P, Q):
    """min Σ|s·p + t − q|² (회전 없음)."""
    pm, qm = P.mean(0), Q.mean(0)
    Pc, Qc = P - pm, Q - qm
    s = float((Pc * Qc).sum() / (Pc * Pc).sum())
    return s, qm - s * pm


def trimmed(P, Q):
    d = np.linalg.norm(P - Q, axis=1)
    keep = d <= np.quantile(d, ICP_TRIM)
    return P[keep], Q[keep], d[keep]


def fit(ref_pts, tgt_pts, rng):
    """ref_pts(이미 yaw 회전됨) → tgt_pts 로 보내는 (s, t, rms)."""
    lo_r, hi_r = np.percentile(ref_pts, [PCT_LO, PCT_HI], axis=0)
    lo_t, hi_t = np.percentile(tgt_pts, [PCT_LO, PCT_HI], axis=0)
    s = float(np.prod((hi_t - lo_t) / (hi_r - lo_r)) ** (1 / 3))
    t = (lo_t + hi_t) / 2 - s * (lo_r + hi_r) / 2
    s_box = s

    R = ref_pts[rng.choice(len(ref_pts), min(ICP_SAMPLES, len(ref_pts)), replace=False)]
    T = tgt_pts[rng.choice(len(tgt_pts), min(ICP_SAMPLES, len(tgt_pts)), replace=False)]
    tree_tgt = build_tree(tgt_pts)
    tree_ref = build_tree(ref_pts)

    rms = float("inf")
    for _ in range(ICP_ITERS):
        # 기준 → 대상
        Rw = R * s + t
        P1, Q1, _ = trimmed(R, nearest(tree_tgt, Rw, tgt_pts))  # P1은 기준 공간, Q1은 대상 공간
        # 대상 → 기준 (대상 점을 기준 공간으로 역변환해 찾음)
        Tr = (T - t) / s
        P2_ref = nearest(tree_ref, Tr, ref_pts)
        P2, Q2, _ = trimmed(P2_ref * s + t, T)
        P2 = (P2 - t) / s
        P = np.vstack([P1, P2]); Q = np.vstack([Q1, Q2])
        s_new, t_new = solve_scale_translation(P, Q)
        d = np.linalg.norm(P * s_new + t_new - Q, axis=1)
        new_rms = float(np.sqrt((d ** 2).mean()))
        s, t = s_new, t_new
        if abs(rms - new_rms) < 1e-7 * max(1.0, s):
            rms = new_rms
            break
        rms = new_rms
    size = float(np.linalg.norm(hi_t - lo_t))
    return s, t, rms / size, s_box


def rot_z(deg):
    a = math.radians(deg)
    return np.array([[math.cos(a), -math.sin(a), 0], [math.sin(a), math.cos(a), 0], [0, 0, 1]])


def main():
    in_path, out_path, opts = parse_args()
    log(f"입력 {in_path}")
    log(f"기준 {opts['ref']}")
    log(f"출력 {out_path}")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    # 1. 불러오기 ------------------------------------------------------------
    ref_objs = import_glb(opts["ref"])
    arm = next(o for o in ref_objs if o.type == "ARMATURE")
    ref_mesh = next(o for o in ref_objs if o.type == "MESH" and o.vertex_groups
                    and any(m.type == "ARMATURE" for m in o.modifiers))
    for o in ref_objs:  # 기준 GLB의 나머지 (Icosphere 등) 제거
        if o not in (arm, ref_mesh) and o.type in {"MESH", "EMPTY", "CAMERA", "LIGHT"}:
            bpy.data.objects.remove(o, do_unlink=True)
    action = arm.animation_data.action if arm.animation_data else None
    if action is None and bpy.data.actions:
        action = bpy.data.actions[0]
    log(f"기준 뼈대 {arm.name} 뼈 {len(arm.data.bones)}개, 클립 {action.name if action else '없음'}")

    tgt_objs = import_glb(in_path)
    tgt_meshes = [o for o in tgt_objs if o.type == "MESH"]
    if not tgt_meshes:
        sys.exit("입력 GLB에 메시가 없음")
    bpy.ops.object.select_all(action="DESELECT")
    for o in tgt_meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = tgt_meshes[0]
    if len(tgt_meshes) > 1:
        bpy.ops.object.join()
    tgt = bpy.context.view_layer.objects.active
    # 대상 메시의 부모(빈 노드 등)를 떼고 변환을 메시에 굽기
    mw = tgt.matrix_world.copy()
    tgt.parent = None
    tgt.matrix_world = mw
    bpy.ops.object.select_all(action="DESELECT")
    tgt.select_set(True)
    bpy.context.view_layer.objects.active = tgt
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    for o in tgt_objs:
        if o is not tgt and o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)
    tgt.vertex_groups.clear()
    log(f"대상 메시 {tgt.name} 정점 {len(tgt.data.vertices)}개")

    # 2. 크기·위치 맞추기 -----------------------------------------------------
    arm.data.pose_position = "REST"
    bpy.context.view_layer.update()
    ref_pts0 = world_verts(ref_mesh)
    tgt_pts = world_verts(tgt)
    arm_origin = np.array(arm.matrix_world.translation)

    rng = np.random.default_rng(0)
    yaws = [opts["yaw"]] if opts["yaw"] is not None else [0.0, 90.0, 180.0, 270.0]
    results = {}
    for yaw in yaws:
        Rz = rot_z(yaw)
        s, t, err, s_box = fit(ref_pts0 @ Rz.T, tgt_pts, rng)
        results[yaw] = (s, t, err)
        log(f"yaw {yaw:5.0f}°: 상자 크기 {s_box:.4f} → ICP 크기 {s:.4f}, 잔차 {err * 100:.2f}% (대각선 대비)")
    best = min(results, key=lambda y: results[y][2])
    if opts["yaw"] is None and best != 0.0 and results[best][2] > results[0.0][2] * YAW_SWITCH_RATIO:
        best = 0.0
    if best != 0.0:
        log(f"주의: 기준 모델을 {best:.0f}° 돌려야 더 잘 맞음. 입력 모델이 +Z(glTF 정면)를 보지 않을 수 있음")
    s, t, err = results[best]
    log(f"선택 yaw {best:.0f}°, 크기 x{s:.4f}, 잔차 {err * 100:.2f}%")

    # 월드 변환 X' = s·Rz·X + t 를 뼈대 오브젝트(자식 기준 메시 포함)에 적용
    M = np.eye(4)
    M[:3, :3] = s * rot_z(best)
    M[:3, 3] = t
    arm.matrix_world = Matrix(M.tolist()) @ arm.matrix_world
    bpy.context.view_layer.update()

    # 3. 뼈대 연결 ------------------------------------------------------------
    bpy.ops.object.select_all(action="DESELECT")
    tgt.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.parent_set(type="ARMATURE_NAME", keep_transform=True)

    # 4. 웨이트 전송 ----------------------------------------------------------
    bpy.ops.object.select_all(action="DESELECT")
    tgt.select_set(True)
    ref_mesh.select_set(True)
    bpy.context.view_layer.objects.active = ref_mesh  # 소스 = 활성
    bpy.ops.object.data_transfer(
        use_reverse_transfer=False,
        data_type="VGROUP_WEIGHTS",
        vert_mapping="POLYINTERP_NEAREST",
        layers_select_src="ALL",
        layers_select_dst="NAME",
        mix_mode="REPLACE",
    )
    bpy.ops.object.select_all(action="DESELECT")
    tgt.select_set(True)
    bpy.context.view_layer.objects.active = tgt
    bpy.ops.object.vertex_group_clean(group_select_mode="ALL", limit=0.001)
    bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=MAX_INFLUENCES)
    bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)

    unweighted = sum(1 for v in tgt.data.vertices if not any(g.weight > 0 for g in v.groups))
    log(f"웨이트 없는 정점 {unweighted}/{len(tgt.data.vertices)}")
    used = {tgt.vertex_groups[g.group].name for v in tgt.data.vertices for g in v.groups if g.weight > 0}
    unused = [b.name for b in arm.data.bones if b.name not in used]
    log(f"웨이트가 0인 뼈: {', '.join(unused) if unused else '없음'}")

    # 5. 정리 후 내보내기 -----------------------------------------------------
    bpy.data.objects.remove(ref_mesh, do_unlink=True)
    arm.data.pose_position = "POSE"
    if action:
        arm.animation_data_create().action = action
        scene.frame_start, scene.frame_end = int(action.frame_range[0]), int(action.frame_range[1])
    for a in list(bpy.data.actions):
        if a is not action:
            bpy.data.actions.remove(a)

    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    tgt.select_set(True)
    bpy.ops.export_scene.gltf(
        filepath=out_path,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_skins=True,
        export_animations=True,
        export_apply=False,
    )
    log(f"완료: {out_path} ({os.path.getsize(out_path) / 1e6:.1f} MB)")

    if opts["preview"]:
        render_preview(arm, tgt, action, out_path)


def render_preview(arm, tgt, action, out_path):
    """옆·앞에서 본 걷기 프레임 4장 (확인용)."""
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = 640, 480
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "TEXTURE"
    pts = world_verts(tgt)
    lo, hi = pts.min(0), pts.max(0)
    c = (lo + hi) / 2
    r = float(np.linalg.norm(hi - lo))
    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = r * 1.1
    cam = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    base = os.path.splitext(out_path)[0]
    f0, f1 = (int(action.frame_range[0]), int(action.frame_range[1])) if action else (0, 0)
    frames = sorted({f0 + (f1 - f0) * k // 4 for k in range(4)})
    for view, loc, rot in (
        ("side", (c[0] + r * 2, c[1], c[2]), (math.pi / 2, 0, math.pi / 2)),
        ("front", (c[0], c[1] - r * 2, c[2]), (math.pi / 2, 0, 0)),
    ):
        cam.location = loc
        cam.rotation_euler = rot
        for f in frames:
            scene.frame_set(f)
            scene.render.filepath = f"{base}_{view}_f{f:02d}.png"
            bpy.ops.render.render(write_still=True)
    log(f"미리보기 저장: {base}_*.png")


if __name__ == "__main__":
    main()
