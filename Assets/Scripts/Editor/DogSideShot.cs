// 27일차: 강아지 옆모습 스크린샷 (Play 중, 말림 비교 기준용).
// 서 있는 자세(걷기 첫 프레임) + 부위 조절로 맞춰 옆에서 직교 카메라로 찍으므로 항상 같은 자세·방향이다.
// 배치 전이어도 찍을 수 있다 (잠깐 켰다가 되돌림). 저장: 프로젝트 Logs/DogShots (git 제외)
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class DogSideShot
{
    private const string NowMenu = "Tools/Dog/옆모습 스크린샷 (지금 값)";
    private const string SeriesMenu = "Tools/Dog/옆모습 스크린샷 (말림 0·45·90·135도)";
    private const int ShotLayer = 31;   // 강아지만 찍기 위해 잠깐 쓰는 레이어
    private const int Width = 1200, Height = 900;

    public static string OutputDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "DogShots"));

    [MenuItem(NowMenu)]
    private static void ShootNow() => ShootMenu(null);

    [MenuItem(SeriesMenu)]
    private static void ShootSeries() => ShootMenu(new[] { 0f, 45f, 90f, 135f });

    [MenuItem(NowMenu, true)]
    [MenuItem(SeriesMenu, true)]
    private static bool CanShoot() => EditorApplication.isPlaying;

    private static void ShootMenu(float[] curls)
    {
        var loader = Object.FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
        if (loader == null || !loader.IsLoaded)
        {
            Debug.LogWarning("[DogSideShot] 불러온 강아지가 없습니다");
            return;
        }
        var files = Shoot(loader, curls, OutputDir);
        if (files.Count > 0) EditorUtility.RevealInFinder(files[files.Count - 1]);
    }

    /// <param name="curls">찍을 말림 합계들 (들기·길이는 지금 값). null이면 지금 값 그대로 한 장</param>
    public static List<string> Shoot(GlbRuntimeLoader loader, float[] curls, string dir)
    {
        var files = new List<string>();
        var adjuster = loader.Adjuster;
        var original = adjuster.Values.Clone();
        var opened = new List<GameObject>();
        for (var t = loader.transform; t != null; t = t.parent)
            if (!t.gameObject.activeSelf) { t.gameObject.SetActive(true); opened.Add(t.gameObject); }
        try
        {
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            // job 모델은 파일 이름이 모두 model.glb라 폴더 이름도 넣는다
            string model = $"{Path.GetFileName(Path.GetDirectoryName(loader.LoadedPath))}_{Path.GetFileNameWithoutExtension(loader.LoadedPath)}";
            foreach (var curl in curls ?? new[] { original.TailCurl })
            {
                var v = original.Clone();
                v.TailCurl = curl;
                adjuster.SetValues(v);
                // 이 모델의 제한이 걸린 실제 값을 이름에 넣는다
                var file = Path.Combine(dir, $"{stamp}_{model}_curl{adjuster.Effective.TailCurl:000}_lift{adjuster.Effective.TailLift:00}_len{adjuster.Effective.TailLength:0.00}.png");
                if (files.Contains(file)) continue;
                if (!loader.WithStandingPose(() => Render(loader, file)))
                {
                    Debug.LogWarning("[DogSideShot] 걷는 중에는 찍을 수 없습니다. 멈춘 뒤 다시 누르세요");
                    break;
                }
                files.Add(file);
                Debug.Log($"[DogSideShot] 저장: {file}\n{adjuster.Describe()}");
            }
        }
        finally
        {
            adjuster.SetValues(original);
            foreach (var go in opened) go.SetActive(false);
        }
        return files;
    }

    private static void Render(GlbRuntimeLoader loader, string file)
    {
        var layers = new List<(GameObject go, int layer)>();
        var skins = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();
        var map = loader.BoneMap;
        var forward = map.Root.TransformDirection(map.ForwardHint != Vector3.zero ? map.ForwardHint : Vector3.forward);
        var side = Vector3.Cross(Vector3.up, forward).normalized;   // 강아지 오른쪽에서 봄 (머리가 화면 오른쪽)
        // 한 번에 찍는 여러 장이 같은 구도가 되도록 불러온 모델의 범위를 쓴다
        float length = loader.LocalBounds.size.magnitude * loader.transform.lossyScale.x;
        var ground = loader.transform.parent != null ? loader.transform.parent.position : loader.transform.position;
        var center = ground + Vector3.up * (length * 0.32f);

        var camGo = new GameObject("DogSideShotCamera") { hideFlags = HideFlags.HideAndDontSave };
        var rt = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var oldActive = RenderTexture.active;
        Texture2D tex = null;
        try
        {
            foreach (var r in loader.GetComponentsInChildren<Renderer>())
            {
                if (r is LineRenderer) continue;   // 어깨 표시선
                layers.Add((r.gameObject, r.gameObject.layer));
                r.gameObject.layer = ShotLayer;
                if (r is not SkinnedMeshRenderer smr) continue;
                // 같은 프레임에 자세를 바꿔 가며 찍으므로 찍을 때마다 뼈 행렬을 다시 계산하게 한다
                skins.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                smr.forceMatrixRecalculationPerRender = true;
                smr.updateWhenOffscreen = true;
            }
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = length * 0.42f;
            cam.nearClipPlane = 0.001f;
            cam.farClipPlane = length * 4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.85f, 0.85f, 0.85f);
            cam.cullingMask = 1 << ShotLayer;
            cam.targetTexture = rt;
            camGo.transform.SetPositionAndRotation(center + side * (length * 2f), Quaternion.LookRotation(-side, Vector3.up));
            cam.Render();

            RenderTexture.active = rt;
            tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = oldActive;
            RenderTexture.ReleaseTemporary(rt);
            foreach (var (go, layer) in layers) go.layer = layer;
            foreach (var (smr, force, offscreen) in skins)
            {
                smr.forceMatrixRecalculationPerRender = force;
                smr.updateWhenOffscreen = offscreen;
            }
            Object.DestroyImmediate(camGo);
            if (tex != null) Object.DestroyImmediate(tex);
        }
    }
}
