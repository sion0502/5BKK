using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// VR 전용 게임오버 무대 (2026-12-03 사용자 지적 'VR에서 게임오버 UI가 이상하고 어지러움').
/// 데스크톱 화면은 머리에 붙은 전체 화면이라, 74° 기운 채 흔들리는 '떨어진 캠코더 화면'·노이즈·튐이 고개를 따라 움직여 멀미가 났음.
/// VR에선 같은 컨셉을 공간에 고정: 어두운 공간, 발밑 바닥에 깨진 캠코더가 실제 물건으로 옆으로 쓰러져 있고
/// 그 화면(LCD)에 기존 연출(떨어진 시점 화면·REC→STOP·금 간 액정·노이즈)이, 눈앞 공중에 제목·생존 시간·선택지 판.
/// 둘 다 월드 공간 캔버스(UI 레이어 → VR_UiCamera가 그림, 후처리 없음), 머리 카메라는 검은 배경만.
/// 선택은 레이저(VRUiBridge.ExtraPointerCanvases에 등록 → VRUiPointer가 판정).
/// </summary>
public class GameOverVRStage : MonoBehaviour
{
    private const string CamcorderItemPath = "ItemDatas/Equipment/Camcorder";

    [Tooltip("캠코더 크기 배율 — 실제 크기(19cm)면 바닥에서 화면이 너무 작아 안 보임. 어두운 공간이라 커도 어색하지 않음")]
    [SerializeField] private float camcorderScale = 4f;
    [Tooltip("캠코더가 놓이는 곳 — 발에서 앞으로 (m)")]
    [SerializeField] private float camcorderForward = 0.6f;
    [Tooltip("선택지 판까지 거리 (m)")]
    [SerializeField] private float menuDistance = 1.7f;
    [Tooltip("선택지 판 1단위(px)의 크기 (m) — 제목~선택지(약 1000px)가 1.3m, 1.7m 거리에서 시야 약 40°")]
    [SerializeField] private float menuUnit = 0.0013f;

    private Camera head;
    private int uiLayer;
    private Canvas menuCanvas;
    private Canvas lcdCanvas;
    private GameObject fadeQuad;
    private Material fadeMat;
    private Material floorMat;
    private Texture2D floorTex;

    /// <summary>헤드셋에 그리는 VR 플레이어 리그가 있으면 VR 게임오버를 씀.</summary>
    public static bool ShouldUse
    {
        get
        {
            VRPlayerRig rig = VRPlayerRig.Current;
            return rig != null && rig.IsPresenting && rig.HeadCamera != null;
        }
    }

    /// <summary>LCD·선택지 캔버스(GameOverScreen이 만든 화면 오버레이)를 받아 공간에 놓음.</summary>
    public void Setup(Canvas lcd, Canvas menu)
    {
        VRPlayerRig rig = VRPlayerRig.Current;
        head = rig.HeadCamera;
        uiLayer = LayerMask.NameToLayer("UI");
        lcdCanvas = lcd;
        menuCanvas = menu;

        // 머리 카메라는 검은 공간만 — 캔버스·캠코더·바닥, 그리고 손 모델은 UI 레이어로 옮겨 VR_UiCamera가 그림
        // (손이 안 보이면 레이저가 어디서 나오는지 몰랐음 — 손목 팔찌·든 물건은 안 보임, 사용자 요청 '손만')
        head.clearFlags = CameraClearFlags.SolidColor;
        head.backgroundColor = Color.black;
        head.cullingMask = 0;
        ShowHandsOnly(rig);
        VRUiPointer.ShowIdleLaser = true; // 허공을 가리켜도 레이저가 보이게 (평소 손 레이저는 이 공간에서 안 보임)

        Vector3 eye = head.transform.position;
        Vector3 fwd = head.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        float floorY = FindFloorY(rig, eye);
        float scale = rig.TrackingSpace != null ? Mathf.Abs(rig.TrackingSpace.lossyScale.y) : 1f;

        transform.position = new Vector3(eye.x, floorY, eye.z);
        transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);

        BuildFloor(scale);
        Transform camcorder = BuildCamcorder(scale);
        PlaceLcd(camcorder);
        PlaceMenu(eye, fwd, scale);
        BuildLights(camcorder, scale);
        SetLayerRecursive(transform, uiLayer);
        SetLayerRecursive(menuCanvas.transform, uiLayer);
        VRUiBridge.ExtraPointerCanvases.Add(menuCanvas);
    }

    /// <summary>손 모델만 UI 레이어로 (씬을 떠나며 플레이어째 다시 만들어지므로 되돌리지 않음).</summary>
    private void ShowHandsOnly(VRPlayerRig rig)
    {
        VRHandModel hands = rig.GetComponent<VRHandModel>();
        GameObject model = hands != null ? hands.Instance : null;
        if (model == null)
            return;
        hands.SetRightHandHidden(false); // 눈에 댄 뷰파인더 중 죽었으면 오른손이 숨겨져 있음
        SetLayerRecursive(model.transform, uiLayer);
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            r.enabled = true;
    }

    private static float FindFloorY(VRPlayerRig rig, Vector3 eye)
    {
        // 플레이어 몸 기준점 = 발 (트래킹 공간 원점은 실제 눈높이를 게임 눈높이에 맞추느라 바닥이 아닐 수 있음)
        if (rig.transform.position.y < eye.y - 0.3f)
            return rig.transform.position.y;
        return Physics.Raycast(eye, Vector3.down, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : eye.y - 1.7f;
    }

    // ── 바닥 (빛 웅덩이로 발밑이 어딘지 보이게 — 완전한 허공이면 어지러움) ─────────────

    private void BuildFloor(float scale)
    {
        // 조명을 받는 넓은 판은 끝이 딱 잘린 회색 평면으로 보였음 → 가운데만 어둑하고 가장자리로 사라지는 빛 웅덩이(비조명)
        var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
        floor.name = "GameOverVR_Floor";
        Destroy(floor.GetComponent<Collider>());
        floor.transform.SetParent(transform, false);
        floor.transform.localPosition = Vector3.forward * camcorderForward * scale * 0.6f + Vector3.up * 0.002f;
        floor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        floor.transform.localScale = Vector3.one * 3.2f * scale;
        floorTex = RadialTexture(128);
        floorMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = floorTex };
        floorMat.color = new Color(0.16f, 0.17f, 0.19f, 1f);
        var r = floor.GetComponent<MeshRenderer>();
        r.sharedMaterial = floorMat;
        r.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static Texture2D RadialTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float c = (size - 1) * 0.5f;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
            float a = Mathf.Clamp01(1f - d);
            a = a * a * (3f - 2f * a);
            px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // ── 깨진 캠코더 (실제 캠코더 월드 모델, 옆으로 쓰러져 화면이 위를 봄) ─────────────

    private Transform BuildCamcorder(float scale)
    {
        var holder = new GameObject("GameOverVR_Camcorder").transform;
        holder.SetParent(transform, false);

        Items data = Resources.Load<Items>(CamcorderItemPath);
        GameObject prefab = data != null ? data.GetWorldDropPrefab() : null;
        GameObject model;
        if (prefab != null)
        {
            model = Instantiate(prefab);
            StripToVisual(model);
        }
        else
        {
            model = GameObject.CreatePrimitive(PrimitiveType.Cube); // 모델이 없을 때 대신
            Destroy(model.GetComponent<Collider>());
            model.transform.localScale = new Vector3(0.12f, 0.08f, 0.19f);
        }

        model.name = "Model";
        model.transform.SetParent(holder, false);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;

        // 화면(모델 왼쪽 면, 로컬 −x)이 위·플레이어 쪽을 보고, 화면 위쪽(로컬 +y)이 앞쪽을 향하게 쓰러뜨림
        Vector3 screenNormal = (Vector3.up + Vector3.back * 0.35f).normalized; // 홀더 기준(앞 = +z) — 살짝 플레이어 쪽으로
        Vector3 screenUp = Vector3.ProjectOnPlane(Vector3.forward, screenNormal).normalized;
        Quaternion lie = Quaternion.LookRotation(Vector3.Cross(-screenNormal, screenUp), screenUp);
        holder.localRotation = Quaternion.Euler(0f, Random.Range(-14f, 14f), 0f) * lie;
        holder.localScale = Vector3.one * camcorderScale * scale;

        // 바닥에 닿게 — 가장 낮은 점을 바닥으로
        Bounds b = WorldBounds(holder);
        holder.position = transform.position + transform.forward * camcorderForward * scale;
        b = WorldBounds(holder);
        holder.position += Vector3.up * (transform.position.y - b.min.y + 0.003f);
        return holder;
    }

    private static void StripToVisual(GameObject go)
    {
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
        foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
        foreach (var l in go.GetComponentsInChildren<Light>(true)) DestroyImmediate(l);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static Bounds WorldBounds(Transform root)
    {
        var rs = root.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(root.position, Vector3.zero);
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>LCD 캔버스를 캠코더 화면(Camcorder_Display) 바깥 면에 붙임 — 없으면 몸체 왼쪽 면.</summary>
    private void PlaceLcd(Transform camcorder)
    {
        Transform model = camcorder.Find("Model");
        Transform display = null;
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            if (t.name == "Camcorder_Display") { display = t; break; }

        // 모델 기준(홀더 로컬) 화면 크기·중심 — 화면은 모델 −x 쪽 얇은 판
        Vector3 center;
        float width, height, outerX;
        Renderer dr = display != null ? display.GetComponent<Renderer>() : null;
        if (dr != null)
        {
            Bounds lb = LocalBounds(camcorder, dr);
            center = lb.center;
            width = lb.size.z;
            height = lb.size.y;
            outerX = lb.min.x;
        }
        else
        {
            Bounds lb = new Bounds(Vector3.zero, Vector3.zero);
            foreach (var r in model.GetComponentsInChildren<Renderer>()) lb.Encapsulate(LocalBounds(camcorder, r));
            center = lb.center;
            width = lb.size.z * 0.8f;
            height = lb.size.y * 0.8f;
            outerX = lb.min.x;
        }

        // 16:9 화면이 판 안에 들어가게
        float w = Mathf.Min(width * 0.94f, height * 0.94f * 16f / 9f);
        var rt = (RectTransform)lcdCanvas.transform;
        lcdCanvas.renderMode = RenderMode.WorldSpace;
        rt.SetParent(camcorder, false);
        rt.sizeDelta = new Vector2(1920f, 1080f);
        rt.localPosition = new Vector3(outerX - 0.0015f, center.y, center.z);
        // 캔버스 +z(뒤) = 모델 +x(안쪽), 위 = 모델 +y
        rt.localRotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
        rt.localScale = Vector3.one * (w / 1920f);
        SetLayerRecursive(rt, uiLayer);
    }

    private static Bounds LocalBounds(Transform space, Renderer r)
    {
        // 렌더러 로컬 경계 8꼭짓점을 space 로컬로
        var mf = r.GetComponent<MeshFilter>();
        Bounds src = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(r.transform.InverseTransformPoint(r.bounds.center), Vector3.zero);
        Bounds outB = new Bounds(space.InverseTransformPoint(r.transform.TransformPoint(src.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = src.center + Vector3.Scale(src.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            outB.Encapsulate(space.InverseTransformPoint(r.transform.TransformPoint(c)));
        }
        return outB;
    }

    // ── 선택지 판 (눈앞 공중, 공간에 고정) ─────────────

    private void PlaceMenu(Vector3 eye, Vector3 fwd, float scale)
    {
        var rt = (RectTransform)menuCanvas.transform;
        menuCanvas.renderMode = RenderMode.WorldSpace;
        rt.SetParent(transform, true);
        rt.sizeDelta = new Vector2(1920f, 1080f);
        // 판 가운데(0,0)보다 선택지가 아래(-230)라, 판을 눈높이보다 조금 위에 두면 제목~선택지가 시선 가운데
        Vector3 pos = eye + fwd * menuDistance * scale + Vector3.up * 0.06f * scale;
        rt.position = pos;
        rt.rotation = Quaternion.LookRotation(pos - eye, Vector3.up);
        rt.localScale = Vector3.one * menuUnit * scale;
    }

    // ── 조명 (UI 레이어만 비춤) ─────────────

    private void BuildLights(Transform camcorder, float scale)
    {
        int mask = uiLayer >= 0 ? 1 << uiLayer : ~0;

        // 위에서 캠코더를 비추는 차가운 빛 웅덩이
        var spotGo = new GameObject("GameOverVR_Spot");
        spotGo.transform.SetParent(transform, false);
        spotGo.transform.position = camcorder.position + Vector3.up * 2.6f * scale;
        spotGo.transform.rotation = Quaternion.LookRotation(Vector3.down);
        var spot = spotGo.AddComponent<Light>();
        spot.type = LightType.Spot;
        spot.spotAngle = 55f;
        spot.innerSpotAngle = 20f;
        spot.range = 6f * scale;
        spot.intensity = 3.2f;
        spot.color = new Color(0.72f, 0.8f, 0.95f);
        spot.shadows = LightShadows.None;
        spot.cullingMask = mask;

        // 화면 불빛이 몸체·바닥에 번짐 (나이트비전 초록)
        var glowGo = new GameObject("GameOverVR_ScreenGlow");
        glowGo.transform.SetParent(transform, false);
        glowGo.transform.position = lcdCanvas.transform.position - lcdCanvas.transform.forward * 0.15f * scale;
        var glow = glowGo.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.range = 1.4f * scale;
        glow.intensity = 0.6f;
        glow.color = new Color(0.55f, 0.95f, 0.6f);
        glow.shadows = LightShadows.None;
        glow.cullingMask = mask;

        // 손을 비추는 은은한 빛 (머리 위) — 바닥 스포트는 캠코더 쪽이라 손이 어두움
        if (head != null)
        {
            var handGo = new GameObject("GameOverVR_HandLight");
            handGo.transform.SetParent(transform, false);
            handGo.transform.position = head.transform.position + Vector3.up * 0.4f * scale;
            var hand = handGo.AddComponent<Light>();
            hand.type = LightType.Point;
            hand.range = 2.2f * scale;
            hand.intensity = 0.7f;
            hand.color = new Color(0.8f, 0.85f, 0.95f);
            hand.shadows = LightShadows.None;
            hand.cullingMask = mask;
        }
    }

    // ── 화면 전체 암전 (머리 앞 검은 판 — 선택 후 나갈 때) ─────────────

    public void SetFade(float alpha)
    {
        if (head == null) return;
        if (fadeQuad == null)
        {
            fadeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fadeQuad.name = "GameOverVR_Fade";
            Destroy(fadeQuad.GetComponent<Collider>());
            fadeMat = new Material(Shader.Find("Sprites/Default")) { renderQueue = 5000 };
            var r = fadeQuad.GetComponent<MeshRenderer>();
            r.sharedMaterial = fadeMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            fadeQuad.layer = uiLayer;
            fadeQuad.transform.SetParent(head.transform, false);
            fadeQuad.transform.localPosition = new Vector3(0f, 0f, 0.08f); // VR_UiCamera near 0.05
            fadeQuad.transform.localScale = Vector3.one;
        }

        fadeQuad.SetActive(alpha > 0.001f);
        fadeMat.color = new Color(0f, 0f, 0f, alpha);
    }

    private static void SetLayerRecursive(Transform t, int layer)
    {
        if (layer < 0) return;
        t.gameObject.layer = layer;
        foreach (Transform c in t) SetLayerRecursive(c, layer);
    }

    private void OnDestroy()
    {
        VRUiPointer.ShowIdleLaser = false;
        if (menuCanvas != null) VRUiBridge.ExtraPointerCanvases.Remove(menuCanvas);
        if (fadeQuad != null) Destroy(fadeQuad);
        if (fadeMat != null) Destroy(fadeMat);
        if (floorMat != null) Destroy(floorMat);
        if (floorTex != null) Destroy(floorTex);
    }
}
