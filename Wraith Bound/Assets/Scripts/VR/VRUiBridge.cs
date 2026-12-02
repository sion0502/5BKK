using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// VR 공용 UI 변환기 — 화면에 붙는 캔버스(Screen Space Overlay)는 헤드셋에 안 보이므로,
/// VR일 때만 실행 중에 월드 공간 판으로 바꿔 눈앞에 띄움. 각 UI 스크립트는 수정하지 않음.
///
///  · Panel(기본): 자막·안내 문구·튜토리얼·일지·일시정지 메뉴 등 — 1.5m 앞 판(가로 54°), 시선을 부드럽게 늦게 따라옴
///  · Fullscreen: 페이드·컷씬 암전·눈꺼풀·번쩍임·챕터 제목·게임오버 등 화면 전체 연출 — 머리에 고정, 시야 전체를 덮음
///  · Hidden: 화면 HUD(체력·스태미나·퀵 인벤토리)·조준 링·튜토리얼 HUD 화살표 등 — VR에선 다른 방식(손목 밴드 등)으로 대체
///
/// 모든 VR UI는 UI 레이어 + 눈 카메라에 쌓은 오버레이 카메라로 그려 벽에 가려지지 않고 후처리(나이트비전 등)도 안 받음.
/// 캔버스를 다른 부모로 옮기지 않고(씬 이동·DontDestroyOnLoad 유지) 매 프레임 위치만 맞춤.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(2000)]
public class VRUiBridge : MonoBehaviour, IVRKeepEnabledDuringPause
{
    public enum Kind { Panel, Fullscreen, Hidden }

    [Header("떠 있는 판")]
    [SerializeField] private float panelDistance = 1.5f;
    [SerializeField] private float panelHorizontalFov = 54f;
    [Tooltip("시선이 판에서 이만큼(°) 넘게 벗어나면 따라오기 시작")]
    [SerializeField] private float followStartAngle = 22f;
    [SerializeField] private float followStopAngle = 3f;
    [SerializeField] private float followSpeed = 4f;
    [Tooltip("판이 올라가고 내려가는 한도 (°)")]
    [SerializeField] private float maxPitch = 35f;

    [Header("시야 전체")]
    [SerializeField] private float fullscreenDistance = 1f;
    [SerializeField] private float fullscreenHorizontalFov = 130f;
    [Tooltip("컷씬 캠코더 화면(CutsceneCamcorderOverlay) 가로 시야(°) — 130°로 펼치면 REC·[HD]·배터리 같은 가장자리 표시가 헤드셋 시야(약 90°) 밖이라 가운데 꺾쇠만 보였음. 플레이 중 VR 뷰파인더 OSD(76°)와 맞춤")]
    [SerializeField] private float camcorderOverlayHorizontalFov = 76f;

    [SerializeField] private float scanInterval = 0.25f;

    private const string UiLayerName = "UI";

    private IVRRig rig;
    private Camera uiCamera;
    private int uiLayer = -1;
    private float nextScan;
    private Quaternion panelRotation;
    private bool following;
    private bool panelInitialized;

    private class Entry
    {
        public Canvas canvas;
        public Kind kind;
        public Vector2 size;
        public float fullscreenFov;
    }

    private readonly Dictionary<Canvas, Entry> entries = new();
    private readonly List<Canvas> removeBuffer = new();

    public Camera UiCamera => uiCamera;

    /// <summary>
    /// 이 변환기가 옮기지 않는, 처음부터 공간에 놓인 월드 캔버스 중 레이저로 누를 수 있어야 하는 것
    /// (VR 게임오버 선택지 판 — GameOverVRStage가 등록/해제).
    /// </summary>
    public static readonly HashSet<Canvas> ExtraPointerCanvases = new();

    /// <summary>지금 보이는(숨김 아님·켜짐) VR 판 캔버스들 — 레이저 클릭(VRUiPointer)용.</summary>
    public void GetVisibleCanvases(List<Canvas> into)
    {
        into.Clear();
        ExtraPointerCanvases.RemoveWhere(c => c == null);
        foreach (var c in ExtraPointerCanvases)
            if (c.enabled && c.gameObject.activeInHierarchy) into.Add(c);
        foreach (var entry in entries.Values)
        {
            if (entry.canvas == null || entry.kind == Kind.Hidden) continue;
            if (!entry.canvas.enabled || !entry.canvas.gameObject.activeInHierarchy) continue;
            into.Add(entry.canvas);
        }
    }

    public void Init(IVRRig owner)
    {
        rig = owner;
        uiLayer = LayerMask.NameToLayer(UiLayerName);
        BuildUiCamera();
        Scan();
    }

    private void BuildUiCamera()
    {
        Camera eye = rig.HeadCamera;
        var go = new GameObject("VR_UiCamera");
        go.transform.SetParent(eye.transform, false);
        uiCamera = go.AddComponent<Camera>();
        uiCamera.clearFlags = CameraClearFlags.Depth;
        uiCamera.cullingMask = uiLayer >= 0 ? 1 << uiLayer : 0;
        uiCamera.nearClipPlane = 0.05f;
        uiCamera.farClipPlane = 50f;
        uiCamera.stereoTargetEye = StereoTargetEyeMask.Both;

        var data = uiCamera.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Overlay;
        data.renderPostProcessing = false;

        var eyeData = eye.GetUniversalAdditionalCameraData();
        if (eyeData != null && !eyeData.cameraStack.Contains(uiCamera)) eyeData.cameraStack.Add(uiCamera);
        if (uiLayer >= 0) eye.cullingMask &= ~(1 << uiLayer);
    }

    // ── 캔버스 찾기·분류 ─────────────────────────────────

    private void Update()
    {
        if (rig == null || !rig.IsActive)
        {
            // 이 리그가 화면을 내려놓음(컷씬이 플레이어 카메라를 끔 등) — 다른 리그의 변환기가 잡을 수 있게 되돌림
            if (entries.Count > 0) ReleaseAll();
            return;
        }

        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + scanInterval;
            Scan();
        }
    }

    private void Scan()
    {
        removeBuffer.Clear();
        foreach (var kv in entries)
            if (kv.Key == null) removeBuffer.Add(kv.Key);
        foreach (var c in removeBuffer) entries.Remove(c);

        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (canvas == null || !canvas.isRootCanvas) continue;

            if (!entries.TryGetValue(canvas, out Entry entry))
            {
                if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
                entry = new Entry { canvas = canvas, kind = Classify(canvas) };
                entry.fullscreenFov = canvas.GetComponent<CutsceneCamcorderOverlay>() != null
                    ? camcorderOverlayHorizontalFov : fullscreenHorizontalFov;
                entries[canvas] = entry;
                Convert(entry);
            }

            // 실행 중에 생긴 자식(자막 줄 등)도 UI 레이어로
            if (entry.kind != Kind.Hidden) SetLayerRecursive(canvas.transform, uiLayer);
            // 화면 전체를 어둡게 덮는 막은 판에선 '검은 창'이 되므로 끔
            if (entry.kind == Kind.Panel) HideDimmers(canvas, entry.size);
            // 다른 스크립트가 다시 Overlay로 바꾸면 되돌림
            if (entry.kind != Kind.Hidden && canvas.renderMode != RenderMode.WorldSpace) Convert(entry);
        }
    }

    private static Kind Classify(Canvas canvas)
    {
        string n = canvas.gameObject.name;
        GameObject go = canvas.gameObject;

        // 화면 HUD·조준 링 등 — VR에선 손목 밴드·손 레이저가 대신
        // (TutorialHudPointer 컴포넌트는 튜토리얼 매니저에 붙고 캔버스는 따로 'TutorialHudPointer' 이름으로 만듦)
        if (n == "InteractionCrosshairCanvas" || n == "CamcorderTalismanSense" || n == "TutorialHudPointer"
            || go.GetComponentInChildren<PlayerStatusHudUI>(true) != null
            || go.GetComponentInChildren<QuickInventoryHudUI>(true) != null)
            return Kind.Hidden;

        // 화면 전체 연출
        if (n == "ScreenFadeOverlay" || n == "FadeImage" || n == "Flash" || n == "HubAwakening_Overlay" || n == "EdgeFadeOverlay"
            || n == "ChapterTitleScreen"
            || go.GetComponent<CutsceneBlackScreen>() != null
            || go.GetComponent<CutsceneCamcorderOverlay>() != null
            || go.GetComponentInParent<GameOverScreen>() != null || go.GetComponentInChildren<GameOverScreen>(true) != null)
            return Kind.Fullscreen;

        return Kind.Panel;
    }

    private void Convert(Entry entry)
    {
        Canvas canvas = entry.canvas;
        if (entry.kind == Kind.Hidden)
        {
            canvas.enabled = false;
            return;
        }

        // 기준 해상도(CanvasScaler) 크기의 판으로
        Vector2 size = new Vector2(1920f, 1080f);
        var scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize
            && scaler.referenceResolution.x > 1f && scaler.referenceResolution.y > 1f)
            size = scaler.referenceResolution;
        entry.size = size;

        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = uiCamera;
        var rt = (RectTransform)canvas.transform;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        SetLayerRecursive(canvas.transform, uiLayer);
        PlaceEntry(entry);
    }

    // ── 매 프레임 자리 맞추기 ────────────────────────────

    private void LateUpdate()
    {
        if (rig == null || !rig.IsActive || rig.HeadCamera == null) return;
        UpdatePanelRotation();

        foreach (var entry in entries.Values)
        {
            if (entry.canvas == null) continue;
            if (entry.kind == Kind.Hidden)
            {
                if (entry.canvas.enabled) entry.canvas.enabled = false;
                continue;
            }
            PlaceEntry(entry);
        }
    }

    private void UpdatePanelRotation()
    {
        Transform head = rig.HeadCamera.transform;
        Vector3 up = rig.TrackingSpace != null ? rig.TrackingSpace.up : Vector3.up;
        Quaternion target = LookRotationClamped(head.forward, up);

        if (!panelInitialized)
        {
            panelRotation = target;
            panelInitialized = true;
            return;
        }

        float angle = Quaternion.Angle(panelRotation, target);
        if (!following && angle > followStartAngle) following = true;
        if (following)
        {
            panelRotation = Quaternion.Slerp(panelRotation, target, 1f - Mathf.Exp(-followSpeed * Time.unscaledDeltaTime));
            if (angle < followStopAngle) following = false;
        }
    }

    private Quaternion LookRotationClamped(Vector3 forward, Vector3 up)
    {
        Vector3 flat = Vector3.ProjectOnPlane(forward, up);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(rig.HeadCamera.transform.up, up);
        flat.Normalize();
        float pitch = Mathf.Clamp(Vector3.SignedAngle(flat, forward, Vector3.Cross(up, flat)), -maxPitch, maxPitch);
        Quaternion yaw = Quaternion.LookRotation(flat, up);
        return yaw * Quaternion.Euler(pitch, 0f, 0f);
    }

    private void PlaceEntry(Entry entry)
    {
        Transform head = rig.HeadCamera.transform;
        float scale = rig.TrackingSpace != null ? Mathf.Abs(rig.TrackingSpace.lossyScale.y) : 1f;
        var rt = (RectTransform)entry.canvas.transform;

        Quaternion rot;
        float distance, fov;
        if (entry.kind == Kind.Fullscreen)
        {
            rot = head.rotation;
            distance = fullscreenDistance;
            fov = entry.fullscreenFov > 1f ? entry.fullscreenFov : fullscreenHorizontalFov;
        }
        else
        {
            rot = panelRotation;
            distance = panelDistance;
            fov = panelHorizontalFov;
        }

        distance *= scale;
        float width = 2f * distance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        float unit = width / Mathf.Max(1f, entry.size.x);

        rt.SetPositionAndRotation(head.position + rot * Vector3.forward * distance, rot);
        if (rt.sizeDelta != entry.size) rt.sizeDelta = entry.size;

        Vector3 parentScale = rt.parent != null ? rt.parent.lossyScale : Vector3.one;
        rt.localScale = new Vector3(unit / Mathf.Max(1e-6f, Mathf.Abs(parentScale.x)),
                                    unit / Mathf.Max(1e-6f, Mathf.Abs(parentScale.y)),
                                    unit / Mathf.Max(1e-6f, Mathf.Abs(parentScale.z)));
    }

    /// <summary>
    /// 바꿔 둔 캔버스를 전부 원래(화면 오버레이)대로 되돌림 — 메뉴 리그(VRMenuRig)가 플레이어 리그에 넘겨줄 때·VR을 끌 때.
    /// 넘겨받는 쪽 VRUiBridge는 화면 오버레이 캔버스만 새로 잡으므로 되돌려 놔야 함.
    /// </summary>
    public void ReleaseAll()
    {
        foreach (var entry in entries.Values)
        {
            Canvas canvas = entry.canvas;
            if (canvas == null) continue;
            if (entry.kind == Kind.Hidden)
            {
                canvas.enabled = true;
                continue;
            }

            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.worldCamera = null;
            canvas.transform.localScale = Vector3.one;
        }

        foreach (var g in hiddenDimmers)
            if (g != null) g.enabled = true;

        entries.Clear();
        checkedGraphics.Clear();
        hiddenDimmers.Clear();
        panelInitialized = false;
        following = false;
    }

    private void OnDisable()
    {
        // 꺼질 때(메인 메뉴가 허브 배경의 플레이어 스크립트를 전부 끔 등) 바꿔 둔 캔버스를 쥔 채로 두지 않음
        if (entries.Count > 0) ReleaseAll();
    }

    private void OnDestroy()
    {
        if (uiCamera != null) Destroy(uiCamera.gameObject);
    }

    private readonly HashSet<Graphic> checkedGraphics = new();
    private readonly List<Graphic> hiddenDimmers = new();

    /// <summary>
    /// 판(Panel) 안에서 캔버스 거의 전체(85% 이상)를 덮는 어두운 단색 이미지(일지·튜토리얼 팁의 배경 어둡게 하는 막)를 끔.
    /// 모니터에선 화면 전체가 살짝 어두워지는 효과지만 VR 판에선 판 크기의 검은 창으로 보였음.
    /// </summary>
    private void HideDimmers(Canvas canvas, Vector2 canvasSize)
    {
        float canvasArea = Mathf.Max(1f, canvasSize.x * canvasSize.y);
        foreach (var g in canvas.GetComponentsInChildren<Graphic>(false))
        {
            if (!g.enabled || checkedGraphics.Contains(g)) continue;
            checkedGraphics.Add(g);
            if (!(g is Image || g is RawImage)) continue;
            if (g is Image img && img.sprite != null && img.type != Image.Type.Simple && img.type != Image.Type.Sliced) continue;
            if (g is RawImage raw && raw.texture != null) continue;

            Rect r = g.rectTransform.rect;
            Vector3 s = g.rectTransform.lossyScale;
            Vector3 cs = canvas.transform.lossyScale;
            float area = r.width * r.height * (Mathf.Abs(s.x * s.y) / Mathf.Max(1e-12f, Mathf.Abs(cs.x * cs.y)));
            Color c = g.color;
            bool dark = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < 0.25f;
            if (dark && area >= canvasArea * 0.85f)
            {
                g.enabled = false;
                hiddenDimmers.Add(g);
            }
        }
    }

    private static void SetLayerRecursive(Transform t, int layer)
    {
        if (layer < 0) return;
        if (t.gameObject.layer != layer) t.gameObject.layer = layer;
        for (int i = 0; i < t.childCount; i++) SetLayerRecursive(t.GetChild(i), layer);
    }
}
