// 추억의 장소: 사진을 배경으로 세우고, 사진을 찍은 카메라로 강아지를 본다.
// 사진 전체를 비율대로 화면 안에 맞추고 남는 곳은 띠로 가린다 (사진 밖으로 나온 강아지도 함께 가려짐).
using UnityEngine;

public class PlaceBackdrop : MonoBehaviour
{
    const float Distance = 25f;   // 카메라가 보는 끝(30m)보다 앞, 강아지가 걷는 곳(8m)보다 뒤
    static readonly Color BarColor = UiKit.Paper;

    Camera cam;
    Material material;
    Texture2D photo;
    PlaceCamera place;
    Transform board;
    RectTransform barA, barB;
    float shownAspect;

    /// <param name="photoMaterial">빛을 받지 않는 사진 재질 (복제해 씀)</param>
    public void Bind(Camera camera, Material photoMaterial)
    {
        cam = camera;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = BarColor;
        material = new Material(photoMaterial);

        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "PlacePhoto";
        Destroy(go.GetComponent<Collider>());
        board = go.transform;
        board.SetParent(cam.transform, false);
        board.localPosition = Vector3.forward * Distance;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.SetActive(false);

        var canvas = UiKit.NewCanvas("PlaceBars", transform, 10);
        barA = UiKit.NewUI("BarA", canvas.transform);
        barB = UiKit.NewUI("BarB", canvas.transform);
        UiKit.AddImage(barA, BarColor);
        UiKit.AddImage(barB, BarColor);
        UiKit.Stretch(barA, 0f, 0f, 0f, 0f);
        UiKit.Stretch(barB, 0f, 0f, 0f, 0f);
    }

    /// <summary>texture는 여기서 맡아, 바꾸거나 나갈 때 지운다</summary>
    public void Show(Texture2D texture, PlaceCamera camera)
    {
        if (photo != null && photo != texture) Destroy(photo);
        photo = texture;
        place = camera;
        material.mainTexture = photo;
        cam.transform.SetPositionAndRotation(place.Position, place.Rotation);
        float height = 2f * Distance * Mathf.Tan(place.VerticalFov * 0.5f * Mathf.Deg2Rad);
        board.localScale = new Vector3(height * place.Aspect, height, 1f);
        board.gameObject.SetActive(true);
        Fit();
    }

    /// <summary>화면에서 사진이 차지하는 자리 (0~1)</summary>
    public static Rect PhotoArea(float photoAspect, float screenAspect)
    {
        float width = Mathf.Min(1f, photoAspect / screenAspect), height = Mathf.Min(1f, screenAspect / photoAspect);
        return new Rect((1f - width) / 2f, (1f - height) / 2f, width, height);
    }

    /// <summary>사진이 그 자리에 오게 하는 화면 전체의 세로 화각</summary>
    public static float ScreenFov(PlaceCamera place, float screenAspect) =>
        2f * Mathf.Atan(Mathf.Tan(place.VerticalFov * 0.5f * Mathf.Deg2Rad) / PhotoArea(place.Aspect, screenAspect).height) * Mathf.Rad2Deg;

    // 폰을 돌리거나 창 크기가 바뀌면 다시 맞춘다
    void LateUpdate()
    {
        if (photo != null && cam.aspect != shownAspect) Fit();
    }

    void Fit()
    {
        shownAspect = cam.aspect;
        cam.fieldOfView = ScreenFov(place, shownAspect);
        var area = PhotoArea(place.Aspect, shownAspect);
        if (area.width < 1f)
        {
            UiKit.Stretch(barA, 0f, 0f, area.xMin, 1f);
            UiKit.Stretch(barB, area.xMax, 0f, 1f, 1f);
        }
        else
        {
            UiKit.Stretch(barA, 0f, 0f, 1f, area.yMin);
            UiKit.Stretch(barB, 0f, area.yMax, 1f, 1f);
        }
    }

    void OnDestroy()
    {
        if (photo != null) Destroy(photo);
        if (material != null) Destroy(material);
    }
}
