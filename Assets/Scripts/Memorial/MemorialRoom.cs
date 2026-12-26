// 28일차: 방 하나를 코드로 만든다 (테마가 모양을 정하고, 여기서는 도형과 재질을 맡음). 물건은 MemorialItems.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class MemorialRoom : MonoBehaviour
{
    [Tooltip("벽·바닥·액자에 쓰는 URP Lit 재질 (색만 바꿔 복제). 빌드에 셰이더가 들어가도록 반드시 연결")]
    [SerializeField] Material surfaceMaterial;
    [Tooltip("사진에 쓰는 URP Unlit 재질")]
    [SerializeField] Material photoMaterial;
    [SerializeField] Light sun;

    readonly Dictionary<Color, Material> surfaces = new();
    readonly List<Object> owned = new();   // 방과 함께 지울 재질, 텍스처, 메시
    readonly List<Object> photos = new();  // 액자 사진의 재질과 텍스처. 물건을 다시 놓을 때마다 지운다
    readonly List<(MemorialItem item, Transform root)> placed = new();
    Transform shell, items;
    Mesh disc;

    public RoomTheme Theme { get; private set; }
    public WalkArea Area { get; private set; }

    public void Build(RoomTheme theme, Camera cam)
    {
        if (shell != null) Destroy(shell.gameObject);
        shell = NewChild("Shell");
        Theme = theme;
        Area = new WalkArea(theme.Floor);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = theme.Background;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = theme.Ambient;
        sun.intensity = theme.LightIntensity;
        theme.Build(this);
    }

    /// <summary>물건을 자리에 놓는다. 모르는 종류나 이 테마에 없는 자리는 건너뜀 (저장 파일은 그대로)</summary>
    public void PlaceItems(MemorialData data)
    {
        if (items != null) Destroy(items.gameObject);
        ClearPhotos();
        placed.Clear();
        items = NewChild("Items");
        foreach (var item in data.Items)
        {
            if (item?.Type == null || item.Slot == null || !Theme.Slots.TryGetValue(item.Slot, out var pose))
            {
                Debug.LogWarning($"[MemorialRoom] 자리를 찾지 못해 건너뜀: {item?.Type} @ {item?.Slot}");
                continue;
            }
            var go = new GameObject($"{item.Type} @ {item.Slot}");
            go.transform.SetParent(items, false);
            go.transform.SetLocalPositionAndRotation(pose.position, pose.rotation);
            if (MemorialItems.TryBuild(item, data, this, go.transform))
            {
                placed.Add((item, go.transform));
                continue;
            }
            Debug.LogWarning($"[MemorialRoom] 모르는 물건이라 건너뜀: {item.Type}");
            Destroy(go);
        }
    }

    /// <summary>이 선에 닿는 사진 액자 중 가장 가까운 것. 없으면 null</summary>
    public MemorialItem PhotoAt(Ray ray)
    {
        MemorialItem hit = null;
        float nearest = float.MaxValue;
        foreach (var (item, root) in placed)
        {
            if (item.Type != MemorialItems.Photo) continue;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
                if (r.bounds.IntersectRay(ray, out float d) && d < nearest) { nearest = d; hit = item; }
        }
        return hit;
    }

    void ClearPhotos()
    {
        foreach (var o in photos) if (o != null) Destroy(o);
        photos.Clear();
    }

    // ---------- 도형 (기본은 방 기준, parent를 주면 그 자리 기준) ----------

    /// <summary>한 면짜리 사각형. rot의 뒤쪽(-forward)에서만 보인다</summary>
    public MeshRenderer AddQuad(string name, Vector3 pos, Quaternion rot, Vector2 size, Color color, Transform parent = null) =>
        AddShape(name, PrimitiveType.Quad, pos, rot, new Vector3(size.x, size.y, 1f), Surface(color), parent);

    public MeshRenderer AddBox(string name, Vector3 pos, Vector3 size, Color color, Transform parent = null) =>
        AddShape(name, PrimitiveType.Cube, pos, Quaternion.identity, size, Surface(color), parent);

    public MeshRenderer AddPhoto(Vector3 pos, Quaternion rot, Vector2 size, Texture2D texture, Transform parent)
    {
        var m = new Material(photoMaterial) { mainTexture = texture };
        photos.Add(m);
        photos.Add(texture);
        return AddShape("Photo", PrimitiveType.Quad, pos, rot, new Vector3(size.x, size.y, 1f), m, parent);
    }

    /// <summary>바닥에 까는 타원 (위에서만 보임)</summary>
    public void AddDisc(string name, Vector3 pos, Vector2 size, Color color)
    {
        if (disc == null) owned.Add(disc = BuildDisc());
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.GetComponent<MeshFilter>().sharedMesh = disc;
        Setup(go, pos, Quaternion.identity, new Vector3(size.x, 1f, size.y), Surface(color), null);
    }

    MeshRenderer AddShape(string name, PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 scale, Material material, Transform parent)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        return Setup(go, pos, rot, scale, material, parent);
    }

    MeshRenderer Setup(GameObject go, Vector3 pos, Quaternion rot, Vector3 scale, Material material, Transform parent)
    {
        go.transform.SetParent(parent != null ? parent : shell, false);
        go.transform.SetLocalPositionAndRotation(pos, rot);
        go.transform.localScale = scale;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;   // 강아지 그림자는 DogGroundShadow
        return r;
    }

    Material Surface(Color color)
    {
        if (surfaces.TryGetValue(color, out var m)) return m;
        m = new Material(surfaceMaterial) { color = color };
        owned.Add(m);
        return surfaces[color] = m;
    }

    Transform NewChild(string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(transform, false);
        return t;
    }

    static Mesh BuildDisc()
    {
        const int n = 64;
        var v = new Vector3[n + 1];
        var normals = new Vector3[n + 1];
        var tris = new int[n * 3];
        normals[n] = Vector3.up;
        for (int i = 0; i < n; i++)
        {
            float a = 2f * Mathf.PI * i / n;
            v[i] = new Vector3(Mathf.Sin(a) * 0.5f, 0f, Mathf.Cos(a) * 0.5f);
            normals[i] = Vector3.up;
            tris[i * 3] = n;
            tris[i * 3 + 1] = i;
            tris[i * 3 + 2] = (i + 1) % n;
        }
        var mesh = new Mesh { name = "Disc", vertices = v, normals = normals, triangles = tris };
        mesh.RecalculateBounds();
        return mesh;
    }

    void OnDestroy()
    {
        ClearPhotos();
        foreach (var o in owned) if (o != null) Destroy(o);
    }
}