// 추억의 장소 계산(PlaceCamera, PolygonWalkArea, PlaneFloor)과 사진 읽기(PlacePhoto), 배경 맞추기(PlaceBackdrop) 점검. Play·모델·네트워크가 필요 없다.
// 에디터: 메뉴 Tools/Dog/추억의 장소 점검
// 배치:  Unity -batchmode -projectPath . -executeMethod PlaceCheck.RunBatch -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static DogBodyAdjusterCheck;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

public static class PlaceCheck
{
    private const float Dog = 0.5f, Portrait = 0.75f, FrontY = 0.85f, BackDistance = 5f;

    // 사진을 찍은 실제 카메라와, 앞쪽만 / 앞뒤 모두 맞췄을 때 뒤쪽 크기 오차 (%). Docs/place-plan.md 3장의 표
    private static readonly (string name, float fov, float pitch, float height, float front, float both)[] Photos =
    {
        ("서서 찍음", 63f, 15f, 1.5f, -20f, 0f),
        ("앉아서 찍음", 63f, 10f, 0.7f, 18f, 0f),
        ("아주 낮게 찍음", 63f, 5f, 0.4f, 105f, 0f),
        ("초광각", 85f, 15f, 1.5f, -58f, 0f),
        ("많이 내려다봄", 63f, 28f, 1.5f, -97f, -7f),
    };

    private static readonly (string name, Func<string> body)[] Checks =
    {
        ("사진 좌표와 세로 화각이 Unity 카메라와 같음", MatchesUnityCamera),
        ("사진 → 바닥 → 사진이 제자리로 돌아옴", RoundTrip),
        ("3장의 표: 앞쪽만 / 앞뒤 모두 맞췄을 때의 오차", FitsPhotos),
        ("뒤쪽 크기를 10% 잘못 맞춰도 기울기 3도, 높이 8cm 안", ToleratesBackError),
        ("어떤 크기를 넣어도 값이 정상이고, 뒤쪽을 맞춰도 앞쪽 크기가 그대로", AnyInput),
        ("바닥 자르기: 지평선 위와 8m 밖을 잘라 냄", CutsFloor),
        ("걷는 범위: 벗어난 점은 가장 가까운 안쪽으로, 안쪽 점은 그대로", ClampsToNearest),
        ("걷는 범위: 네모 바닥에서는 방(WalkArea)과 같음", SameAsRoom),
        ("걷는 범위: 좁은 길에서도 걸을 곳이 남음", NarrowFloor),
        ("걷는 범위: 고른 점은 모두 안쪽이고 너무 가깝지 않음", Picks),
        ("걷는 범위: 넓이가 없는 바닥은 받지 않음", RejectsEmpty),
        ("평평한 바닥: 나누기 전 방의 계산과 같음", FloorSameAsBefore),
        ("첫값: 어떤 비율의 사진에서도 걸을 바닥과 설 자리가 있음", DefaultsWork),
        ("배경: 사진 비율이 그대로이고, 바닥의 점이 사진의 그 자리에 보임", BackdropKeepsShape),
        ("사진: 폰의 회전 표시(EXIF)대로 바로 섬", PhotoStandsUp),
        ("사진: 큰 사진은 비율대로 줄이고, 못 읽는 파일은 예외를 내고 그림을 남기지 않음", PhotoShrinksOrFails),
    };

    [MenuItem("Tools/Dog/추억의 장소 점검")]
    private static void RunMenu()
    {
        var (ok, report) = Run();
        Debug.Log(report);
        EditorUtility.DisplayDialog("추억의 장소 점검", ok ? "모두 통과 (콘솔 참고)" : "실패 항목 있음 (콘솔 참고)", "확인");
    }

    public static void RunBatch()
    {
        var (ok, report) = Run();
        Debug.Log(report);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static (bool ok, string report) Run()
    {
        var sb = new StringBuilder("[PlaceCheck]\n");
        bool all = true;
        var random = Random.state;
        Random.InitState(1);
        foreach (var (name, body) in Checks)
        {
            string error;
            try { error = body(); }
            catch (Exception e) { error = "예외: " + e; }
            all &= error == null;
            sb.AppendLine($"{(error == null ? "통과" : "실패")}  {name}{(error == null ? "" : "\n      → " + error)}");
        }
        Random.state = random;
        sb.AppendLine(all ? "=> 모두 통과" : "=> 실패 있음");
        foreach (var p in Photos)
        {
            var (front, both, middle, fit) = Errors(p);
            sb.AppendLine($"{p.name}: 앞쪽만 {front:+0;-0;0}%, 앞뒤 모두 {both:+0;-0;0}% (중간 거리 {middle:+0;-0;0}%), " +
                          $"찾은 기울기 {fit.Pitch:0.0}도 높이 {fit.Height:0.00}m (실제 {p.pitch:0}도 {p.height:0.0}m)");
        }
        return (all, sb.ToString());
    }

    // ---------- 카메라 ----------

    private static T WithCamera<T>(PlaceCamera place, Func<Camera, T> body)
    {
        var go = new GameObject("PlaceCheck") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.aspect = place.Aspect;
            cam.fieldOfView = place.VerticalFov;
            cam.transform.SetPositionAndRotation(place.Position, place.Rotation);
            return body(cam);
        }
        finally { Object.DestroyImmediate(go); }
    }

    private static string MatchesUnityCamera()
    {
        foreach (float aspect in new[] { 0.5625f, 0.75f, 1f, 1.778f })
            foreach (float pitch in new[] { -10f, 0f, 15f, 40f })
            {
                var place = new PlaceCamera(63f, aspect, pitch, 1.3f);
                string error = WithCamera(place, cam =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        var world = new Vector3(Random.Range(-2f, 2f), Random.Range(0f, 1f), Random.Range(2f, 8f));
                        var v = cam.WorldToViewportPoint(world);
                        if (!place.TryGetPhoto(world, out var photo)) return $"{world}이 카메라 뒤로 나옴";
                        if ((photo - new Vector2(v.x, 1f - v.y)).magnitude > 1e-3f) return $"{world}: {photo} (Unity {v.x}, {1f - v.y})";
                    }
                    return null;
                });
                if (error != null) return $"비율 {aspect}, 기울기 {pitch}: {error}";
                float half = Mathf.Tan(place.VerticalFov * 0.5f * Mathf.Deg2Rad) * Mathf.Max(1f, aspect);
                if (Near("긴 변 화각", 2f * Mathf.Atan(half) * Mathf.Rad2Deg, 63f) is { } fov) return fov;
            }
        return null;
    }

    private static string RoundTrip()
    {
        foreach (float pitch in new[] { -5f, 5f, 20f, 45f })
            for (float x = 0f; x <= 1f; x += 0.25f)
                for (float y = 0f; y <= 1f; y += 0.1f)
                {
                    var place = new PlaceCamera(63f, Portrait, pitch, 0.9f);
                    if (!place.TryGetFloor(new Vector2(x, y), out var floor) || floor.z > 50f) continue;
                    if (floor.y != 0f) return $"바닥 높이 {floor.y}";
                    if (!place.TryGetPhoto(floor, out var back)) return $"기울기 {pitch} ({x}, {y}): 바닥이 카메라 뒤";
                    if ((back - new Vector2(x, y)).magnitude > 1e-3f) return $"기울기 {pitch} ({x}, {y}) → {floor} → {back}";
                }
        if (new PlaceCamera(63f, Portrait, 0f, 1f).TryGetFloor(new Vector2(0.5f, 0.49f), out _)) return "지평선 위인데 바닥이 나옴";
        return null;
    }

    private static float FootY(PlaceCamera camera, float distance)
    {
        camera.TryGetPhoto(new Vector3(0f, 0f, distance), out var photo);
        return photo.y;
    }

    // 실제 카메라로 찍힌 크기를 보호자가 정확히 맞췄다고 보고 거꾸로 찾는다. 앱은 화각을 늘 63도로 안다
    private static (float front, float both, float middle, PlaceCamera fit) Errors((string name, float fov, float pitch, float height, float, float) p)
    {
        var real = new PlaceCamera(p.fov, Portrait, p.pitch, p.height);
        real.TryGetFloor(new Vector2(0.5f, FrontY), out var near);
        float backY = FootY(real, BackDistance), middleY = FootY(real, (near.z + BackDistance) / 2f);
        float frontSize = real.DogSize(FrontY, Dog), backSize = real.DogSize(backY, Dog);
        var front = PlaceCamera.FitFront(PlaceCamera.DefaultFov, Portrait, Dog, FrontY, frontSize);
        var both = PlaceCamera.FitBoth(PlaceCamera.DefaultFov, Portrait, Dog, FrontY, frontSize, backY, backSize);
        float Error(PlaceCamera c, float y) => (c.DogSize(y, Dog) / real.DogSize(y, Dog) - 1f) * 100f;
        return (Error(front, backY), Error(both, backY), Error(both, middleY), both);
    }

    private static string FitsPhotos()
    {
        foreach (var p in Photos)
        {
            var (front, both, middle, fit) = Errors(p);
            string error = First(Near("앞쪽만", front, p.front, 1f), Near("앞뒤 모두", both, p.both, 1f),
                Mathf.Abs(middle) > 5f ? $"중간 거리 오차 {middle}%" : null,
                p.both == 0f && p.fov == PlaceCamera.DefaultFov ? First(Near("기울기", fit.Pitch, p.pitch, 0.1f), Near("높이", fit.Height, p.height, 0.01f)) : null);
            if (error != null) return $"{p.name}: {error}";
        }
        // 크기 계산이 실제 투영과 같은지 (머리 위 점을 사진에 찍어 본다)
        var c = new PlaceCamera(63f, Portrait, 15f, 1.5f);
        c.TryGetFloor(new Vector2(0.2f, FrontY), out var foot);
        c.TryGetPhoto(foot + Vector3.up * Dog, out var top);
        return Near("보이는 크기", c.DogSize(FrontY, Dog), FrontY - top.y, 1e-3f);
    }

    private static string ToleratesBackError()
    {
        var real = new PlaceCamera(63f, Portrait, 15f, 1.5f);
        float backY = FootY(real, BackDistance);
        foreach (float wrong in new[] { 0.9f, 1.1f })
        {
            var fit = PlaceCamera.FitBoth(63f, Portrait, Dog, FrontY, real.DogSize(FrontY, Dog), backY, real.DogSize(backY, Dog) * wrong);
            if (First(Near("기울기", fit.Pitch, 15f, 3f), Near("높이", fit.Height, 1.5f, 0.08f)) is { } error) return $"x{wrong}: {error}";
        }
        return null;
    }

    private static string AnyInput()
    {
        foreach (float aspect in new[] { 0.5625f, 0.75f, 1.333f, 1.778f })
            foreach (float frontY in new[] { 0.3f, 0.5f, 0.7f, 0.85f, 1f })
                foreach (float backY in new[] { 0.1f, 0.3f, 0.5f, 0.65f, 0.9f })
                    foreach (float frontSize in new[] { 0f, 0.02f, 0.1f, 0.3f, 0.6f, 1f })
                        foreach (float backSize in new[] { 0f, 0.01f, 0.05f, 0.2f, 1f })
                        {
                            string where = $"비율 {aspect}, 앞 {frontY}/{frontSize}, 뒤 {backY}/{backSize}";
                            var front = PlaceCamera.FitFront(63f, aspect, Dog, frontY, frontSize);
                            var both = PlaceCamera.FitBoth(63f, aspect, Dog, frontY, frontSize, backY, backSize);
                            foreach (var c in new[] { front, both })
                            {
                                if (!(c.Height > 0f) || float.IsInfinity(c.Height) || !(Mathf.Abs(c.Pitch) < 90f)) return $"{where}: 기울기 {c.Pitch}, 높이 {c.Height}";
                                if (!c.TryGetFloor(new Vector2(0.5f, frontY), out _)) return $"{where}: 앞쪽이 지평선 위";
                                float size = c.DogSize(frontY, Dog), want = Mathf.Max(frontSize, 0.005f);
                                if (Mathf.Abs(size - want) > want * 0.01f) return $"{where}: 앞쪽 크기 {size} (기대 {want})";
                            }
                        }
        return null;
    }

    private static string CutsFloor()
    {
        var place = new PlaceCamera(63f, Portrait, 10f, 1.4f);
        var corners = new[] { new Vector2(0.1f, 0.95f), new Vector2(0.9f, 0.95f), new Vector2(0.8f, 0.1f), new Vector2(0.2f, 0.1f) };
        var cut = place.FloorPolygon(corners);
        if (cut.Count != 4) return $"꼭짓점 {cut.Count}개";
        if (Near("가장 먼 곳", cut.Max(p => p.z), PlaceCamera.MaxDistance, 0.02f) is { } far) return far;

        // 다 가까우면 자르지 않는다
        corners[2].y = corners[3].y = 0.7f;
        var whole = place.FloorPolygon(corners);
        for (int i = 0; i < 4; i++)
        {
            place.TryGetFloor(corners[i], out var want);
            if (whole.Count != 4 || (whole[i] - want).magnitude > 1e-4f) return "가까운 바닥이 바뀜";
        }
        for (int i = 0; i < 4; i++) corners[i].y = 0.05f + 0.1f * (i / 2);
        return place.FloorPolygon(corners).Count == 0 ? null : "하늘인데 바닥이 남음";
    }

    // ---------- 걷는 범위 ----------

    private static PolygonWalkArea Area(params (float x, float z)[] points) => new(points.Select(p => new Vector3(p.x, 0f, p.z)));
    private static readonly (float, float)[] Trapezoid = { (-1f, 1f), (1f, 1f), (2.5f, 6f), (-1.5f, 5f) };

    private static string ClampsToNearest()
    {
        const float radius = 0.3f;
        foreach (var area in new[] { Area(Trapezoid), Area(Trapezoid.Reverse().ToArray()) })   // 도는 방향과 관계없음
        {
            var inside = new List<Vector3>();
            for (int i = 0; i < 300; i++)
            {
                var p = new Vector3(Random.Range(-4f, 4f), 0.7f, Random.Range(-1f, 8f));
                var q = area.Clamp(p, radius);
                if (q.y != p.y) return "높이가 바뀜";
                if (area.Clamp(q, radius) != q) return $"{q}: 다시 옮겨짐";
                // 몸이 범위 안: 반경만큼 떨어진 둘레가 모두 안쪽
                for (int k = 0; k < 16; k++)
                    if (!area.Contains(q + Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward * (radius - 0.001f))) return $"{q}: 몸이 밖으로 나감";
                inside.Add(q);
                if (area.Clamp(p, 0f) == p != area.Contains(p)) return $"{p}: Contains와 다름";
            }
            // 안쪽 점 가운데 더 가까운 것이 있으면 안 됨
            for (int i = 0; i < 100; i++)
            {
                var p = new Vector3(Random.Range(-4f, 4f), 0.7f, Random.Range(-1f, 8f));
                float d = (area.Clamp(p, radius) - p).magnitude;
                if (inside.Any(q => (q - p).magnitude < d - 1e-3f)) return $"{p}: 더 가까운 안쪽이 있음";
            }
        }
        return null;
    }

    private static string SameAsRoom()
    {
        var room = new WalkArea(new Rect(-2f, -1.5f, 4f, 3f));
        var area = Area((-2f, -1.5f), (2f, -1.5f), (2f, 1.5f), (-2f, 1.5f));
        for (int i = 0; i < 300; i++)
        {
            var p = new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f));
            if ((room.Clamp(p, 0.4f) - area.Clamp(p, 0.4f)).magnitude > 1e-3f) return $"{p}: {area.Clamp(p, 0.4f)} (방 {room.Clamp(p, 0.4f)})";
            if (room.Contains(p) != area.Contains(p)) return $"{p}: Contains가 다름";
        }
        return null;
    }

    private static string NarrowFloor()
    {
        // 폭 40cm, 길이 5m 산책로에 몸 반경 50cm
        var path = Area((-0.2f, 1f), (0.2f, 1f), (0.2f, 6f), (-0.2f, 6f));
        var side = path.Clamp(new Vector3(3f, 0f, 3f), 0.5f);
        string error = First(Near("옆으로 들인 폭", side.x, 0.1f, 1e-3f), Near("앞뒤 자리", side.z, 3f, 1e-3f));
        if (error != null) return error;
        float min = 9f, max = 0f;
        var at = path.Clamp(Vector3.zero, 0.5f);
        for (int i = 0; i < 200; i++)
        {
            if (!path.TryPick(at, 0.5f, 0.5f, out var next)) return "걸을 곳을 못 찾음";
            (min, max) = (Mathf.Min(min, next.z), Mathf.Max(max, next.z));
            at = next;
        }
        if (max - min < 4f) return $"앞뒤로 {max - min:0.0}m만 걸음";

        // 50cm보다 짧은 바닥에서도 조금씩 걷고, 서 있을 자리뿐이면 가만히 있는다
        var small = Area((0f, 0f), (0.5f, 0f), (0.5f, 0.5f), (0f, 0.5f));
        if (!small.TryPick(small.Clamp(Vector3.zero, 0.5f), 0.5f, 0.5f, out _)) return "50cm 바닥에서 걷지 않음";
        var spot = Area((0f, 0f), (0.1f, 0f), (0.1f, 0.1f), (0f, 0.1f));
        return spot.TryPick(spot.Clamp(Vector3.zero, 0.5f), 0.5f, 0.5f, out _) ? "10cm 바닥에서 걸으려 함" : null;
    }

    private static string Picks()
    {
        var area = Area(Trapezoid);
        var at = area.Clamp(Vector3.zero, 0.3f);
        for (int i = 0; i < 500; i++)
        {
            if (!area.TryPick(at, 0.3f, 0.5f, out var next)) return "걸을 곳을 못 찾음";
            if ((next - at).magnitude < 0.499f) return $"너무 가까움: {(next - at).magnitude}";
            if ((area.Clamp(next, 0.3f) - next).magnitude > 1e-3f) return $"{next}: 안쪽이 아님";
            if (!area.IsClear(at, next, 0.3f)) return "안쪽끼리인데 막힘";
            at = next;
        }
        return null;
    }

    private static string RejectsEmpty()
    {
        foreach (var points in new[] { new (float, float)[0], new[] { (0f, 0f), (1f, 0f) }, new[] { (0f, 0f), (1f, 1f), (2f, 2f) }, new[] { (1f, 1f), (1f, 1f), (1f, 1f) } })
        {
            try { Area(points); }
            catch (ArgumentException) { continue; }
            return $"꼭짓점 {points.Length}개를 받아들임";
        }
        return null;
    }

    private static string FloorSameAsBefore()
    {
        var place = new PlaceCamera(63f, Portrait, 20f, 1.6f);
        var room = new WalkArea(new Rect(-1f, 1f, 2f, 3f));
        return WithCamera(place, cam =>
        {
            var floor = new PlaneFloor(cam, room);
            int hits = 0;
            for (int i = 0; i < 500; i++)
            {
                var screen = new Vector2(Random.value * cam.pixelWidth, Random.value * cam.pixelHeight);
                var ray = cam.ScreenPointToRay(screen);
                bool want = new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance) && room.Contains(ray.GetPoint(distance));
                if (floor.TryGetPoint(screen, out var pose) != want) return $"{screen}: 바닥인지가 다름";
                if (!want) continue;
                hits++;
                if (pose.position != ray.GetPoint(distance)) return $"{screen}: 자리가 다름";
            }
            return hits is 0 or 500 ? $"시험이 치우침 (바닥 {hits}번)" : null;
        });
    }

    // ---------- 사진과 배경 ----------

    private static string DefaultsWork()
    {
        foreach (float aspect in new[] { 0.4f, 0.5625f, 0.75f, 1f, 1.333f, 1.778f, 3f })
        {
            var draft = new PlaceDraft(aspect);
            var area = new PolygonWalkArea(draft.Camera.FloorPolygon(draft.Corners));
            if (!draft.Camera.TryGetFloor(draft.Start, out var start) || !area.Contains(start)) return $"비율 {aspect}: 설 자리가 바닥 밖";
            if (!area.TryPick(area.Clamp(start, 0.4f), 0.4f, 0.5f, out _)) return $"비율 {aspect}: 걸을 곳이 없음";
        }
        return null;
    }

    private static string BackdropKeepsShape()
    {
        foreach (float aspect in new[] { 0.5625f, 0.75f, 1f, 1.333f, 1.778f })
            foreach (float screen in new[] { 0.45f, 0.5625f, 1f, 1.778f, 2.2f })
            {
                string where = $"사진 {aspect}, 화면 {screen}";
                var area = PlaceBackdrop.PhotoArea(aspect, screen);
                string error = First(Near("비율", area.width * screen / area.height, aspect, 1e-3f), Near("꽉 찬 쪽", Mathf.Max(area.width, area.height), 1f, 1e-4f));
                if (error != null) return $"{where}: {error}";
                var place = new PlaceDraft(aspect).Camera;
                error = WithCamera(place, cam =>
                {
                    cam.aspect = screen;
                    cam.fieldOfView = PlaceBackdrop.ScreenFov(place, screen);
                    for (int i = 0; i < 30; i++)
                    {
                        var photo = new Vector2(Random.value, Random.Range(0.6f, 1f));
                        place.TryGetFloor(photo, out var floor);
                        var v = cam.WorldToViewportPoint(floor);
                        var want = new Vector2(area.xMin + photo.x * area.width, area.yMax - photo.y * area.height);
                        if (((Vector2)v - want).magnitude > 1e-3f) return $"사진 {photo}의 바닥이 {v}에 보임 (기대 {want})";
                    }
                    return null;
                });
                if (error != null) return $"{where}: {error}";
            }
        return null;
    }

    private static readonly Color32[] CornerColors = { new(255, 0, 0, 255), new(0, 255, 0, 255), new(0, 0, 255, 255), new(255, 255, 255, 255) };

    // 바로 세웠을 때 가로 w, 세로 h이고 왼쪽 위·오른쪽 위·왼쪽 아래·오른쪽 아래가 빨강·초록·파랑·흰색인 사진.
    // 폰처럼 픽셀은 누인 채 두고 회전 표시만 넣는다
    private static byte[] PhonePhoto(int w, int h, int orientation)
    {
        bool lying = orientation >= 5;
        int cols = lying ? h : w, rows = lying ? w : h;
        var texture = new Texture2D(cols, rows, TextureFormat.RGB24, false);
        try
        {
            var px = new Color32[cols * rows];
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < cols; col++)
                {
                    // EXIF 규격: 6은 첫 줄이 오른쪽·첫 칸이 위, 8은 첫 줄이 왼쪽·첫 칸이 아래, 3은 첫 줄이 아래·첫 칸이 오른쪽
                    var (x, y) = orientation switch { 6 => (w - 1 - row, col), 8 => (row, h - 1 - col), 3 => (w - 1 - col, h - 1 - row), _ => (col, row) };
                    px[(rows - 1 - row) * cols + col] = CornerColors[(x < w / 2 ? 0 : 1) + (y < h / 2 ? 0 : 2)];
                }
            texture.SetPixels32(px);
            var jpeg = texture.EncodeToJPG(95);
            var exif = new byte[] { 0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
                0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0 };
            return jpeg.Take(2).Concat(exif).Concat(jpeg.Skip(2)).ToArray();
        }
        finally { Object.DestroyImmediate(texture); }
    }

    private static T WithFile<T>(string name, byte[] bytes, Func<string, T> body)
    {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", name));
        File.WriteAllBytes(path, bytes);
        try { return body(path); }
        finally { File.Delete(path); }
    }

    private static string PhotoStandsUp()
    {
        foreach (int orientation in new[] { 1, 3, 6, 8 })
            foreach (var (w, h) in new[] { (64, 96), (96, 64) })
            {
                string error = WithFile("PlaceCheck.jpg", PhonePhoto(w, h, orientation), path =>
                {
                    var photo = PlacePhoto.Load(path, 1024);
                    try
                    {
                        if (photo.width != w || photo.height != h) return $"{photo.width}x{photo.height} (기대 {w}x{h})";
                        if (photo.isReadable) return "메모리에 사본이 남음";
                        var px = ReadPixels(photo);
                        for (int i = 0; i < 4; i++)
                        {
                            Color32 c = px[(i < 2 ? h * 3 / 4 : h / 4) * w + (i % 2 == 0 ? w / 4 : w * 3 / 4)], want = CornerColors[i];
                            if (Mathf.Abs(c.r - want.r) + Mathf.Abs(c.g - want.g) + Mathf.Abs(c.b - want.b) > 60) return $"{i}번 모서리 색 {c} (기대 {want})";
                        }
                        return null;
                    }
                    finally { Object.DestroyImmediate(photo); }
                });
                if (error != null) return $"표시 {orientation}, {w}x{h}: {error}";
            }
        return null;
    }

    private static Color32[] ReadPixels(Texture2D texture)
    {
        var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var copy = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
        var before = RenderTexture.active;
        try
        {
            Graphics.Blit(texture, rt);
            RenderTexture.active = rt;
            copy.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(copy);
        }
    }

    private static int PhotoCount() => Resources.FindObjectsOfTypeAll<Texture2D>().Count(t => t.name == PlacePhoto.TextureName);

    private static string PhotoShrinksOrFails()
    {
        string error = First(Near("작은 화면", PlacePhoto.SideFor(300, 500), 1024), Near("폰", PlacePhoto.SideFor(1080, 1920), 1920), Near("큰 화면", PlacePhoto.SideFor(1440, 3200), 2048));
        if (error != null) return error;
        int before = PhotoCount();
        error = WithFile("PlaceCheck.jpg", PhonePhoto(1500, 2000, 6), path =>
        {
            var photo = PlacePhoto.Load(path, 1024);
            try { return photo.width == 768 && photo.height == 1024 ? null : $"1500x2000 → {photo.width}x{photo.height} (기대 768x1024)"; }
            finally { Object.DestroyImmediate(photo); }
        });
        if (error != null) return error;
        foreach (var (name, bytes) in new[] { ("PlaceCheck.jpg", new byte[] { 1, 2, 3 }), ("PlaceCheck.png", new byte[0]), ("PlaceCheck.heic", new byte[] { 1 }) })
        {
            error = WithFile(name, bytes, path =>
            {
                try { PlacePhoto.Load(path, 1024); }
                catch (ArgumentException) { return null; }
                return $"{name}: 깨진 파일을 받아들임";
            });
            if (error != null) return error;
        }
        return PhotoCount() == before ? null : "지우지 않은 그림이 남음";
    }
}
