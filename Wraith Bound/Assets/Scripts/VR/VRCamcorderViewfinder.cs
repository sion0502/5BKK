using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// VR 캠코더 뷰파인더 전체 화면.
/// 캠코더를 든 채 트리거로 켜고(손의 LCD에 화면) 캠코더 화면을 얼굴 가까이 가져가면
/// 검게 페이드 → 시야 전체가 캠코더 뷰파인더(나이트비전·캠코더 전용 귀신 보임·IR 조명, 머리 움직임 그대로) → 페이드 인.
/// 트리거를 다시 누르면(캠코더가 꺼지면) 페이드 → 원래 시야.
///
/// 렌더는 렌즈 RT를 띄우지 않고 눈 카메라(스테레오) 자체에 나이트비전 Volume 레이어·CamcorderOnly 레이어를 더해서
/// 입체감·머리 추적이 그대로 — 멀미 없음. REC·배터리 표시는 시야에 고정된 작은 OSD.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
public class VRCamcorderViewfinder : MonoBehaviour
{
    [Tooltip("캠코더 화면이 눈에서 이 거리(m) 안으로 오면 뷰파인더로 들어감")]
    [SerializeField] private float enterDistance = 0.2f;
    [SerializeField] private float fadeOutSeconds = 0.22f;
    [SerializeField] private float fadeInSeconds = 0.35f;
    [SerializeField] private string camcorderOnlyLayerName = "CamcorderOnly";

    public bool IsFullscreen { get; private set; }

    /// <summary>전체 화면(나이트비전) 중 — 오른손 숨김, 조준(상호작용·집기)은 시선 가운데.</summary>
    public bool GazeAiming { get; private set; }

    private VRHandModel handModel;
    private PlayerInteractor interactor;
    private PlayerHidingController hiding;
    private Image reticle;

    private VRPlayerRig rig;
    private VRHeldItemMount mount;
    private InventoryManager inventory;
    private EquipmentViewController equipmentView;
    private CamcorderEnergyController energy;

    private Renderer fadeQuad;
    private Material fadeMaterial;
    private float fadeAlpha;
    private GameObject osdRoot;
    private Image recDot;
    private Coroutine transition;

    private int savedCullingMask;
    private LayerMask savedVolumeMask;

    public void Init(VRPlayerRig owner, VRHeldItemMount heldMount)
    {
        rig = owner;
        mount = heldMount;
        inventory = GetComponent<InventoryManager>();
        equipmentView = GetComponent<EquipmentViewController>();
        energy = GetComponent<CamcorderEnergyController>();
        handModel = GetComponent<VRHandModel>();
        interactor = GetComponent<PlayerInteractor>();
        hiding = GetComponent<PlayerHidingController>();
        var tone = GetComponent<VRNightVisionHandTone>();
        if (tone == null) tone = gameObject.AddComponent<VRNightVisionHandTone>();
        tone.Init(owner, this);
        BuildFade();
        BuildOsd();
    }

    private void Update()
    {
        if (rig == null || !rig.IsActive || rig.HeadCamera == null) return;

        CamcorderController camcorder = GetHeldCamcorder(out Transform screen);
        bool on = camcorder != null && camcorder.IsViewfinderActive;

        if (transition == null)
        {
            if (!IsFullscreen && on && screen != null && IsNearFace(screen.position))
                transition = StartCoroutine(Switch(true));
            else if (IsFullscreen && !on)
                transition = StartCoroutine(Switch(false));
        }

        if (IsFullscreen)
        {
            UpdateGaze(screen);
            UpdateOsd();
        }
    }

    /// <summary>
    /// 전체 화면(나이트비전) 동안은 항상 오른손·캠코더를 숨기고 상호작용 조준 = 시선 가운데(가운데 점)
    /// — 사용자 결정(2026-11-28): 나이트비전으로 보는 동안 오른손은 없어야 함. 예전엔 화면을 눈에서 떼면(36cm) 손·레이저가 돌아왔음.
    /// </summary>
    private void UpdateGaze(Transform screen) => SetGaze(true);

    private void SetGaze(bool gaze)
    {
        GazeAiming = gaze;
        if (mount != null) mount.ViewHidden = gaze;
        if (handModel != null) handModel.SetRightHandHidden(gaze);
        Transform aim = gaze && rig.HeadCamera != null ? rig.HeadCamera.transform : rig.RightAim;
        if (interactor != null) interactor.aimTransform = aim;
        if (hiding != null) hiding.aimTransform = aim;
        if (reticle != null)
        {
            reticle.enabled = gaze;
            bool target = interactor != null && interactor.CurrentTarget != null;
            reticle.color = target ? new Color(1f, 0.82f, 0.35f, 0.95f) : new Color(1f, 1f, 1f, 0.45f);
        }
    }

    private CamcorderController GetHeldCamcorder(out Transform screen)
    {
        screen = null;
        if (inventory == null || equipmentView == null || !inventory.IsCamcorderHeld()) return null;
        if (mount != null && mount.Stowed) return null;
        if (!equipmentView.TryGetCurrentView(inventory.GetCamcorder(), out GameObject view)) return null;
        var camcorder = view.GetComponentInChildren<CamcorderController>(true);
        var screenGo = FindChild(view.transform, "Camcorder_Screen");
        screen = screenGo != null ? screenGo : view.transform;
        return camcorder;
    }

    private bool IsNearFace(Vector3 worldPos)
    {
        Transform head = rig.HeadCamera.transform;
        float scale = Mathf.Abs(rig.TrackingSpace.lossyScale.y);
        Vector3 toScreen = worldPos - head.position;
        // 눈앞쪽에 있을 때만 (머리 뒤·옆에 둔 건 제외)
        return toScreen.magnitude < enterDistance * scale && Vector3.Dot(toScreen.normalized, head.forward) > 0.3f;
    }

    // ── 전환 ─────────────────────────────────────────────

    private IEnumerator Switch(bool toFullscreen)
    {
        yield return Fade(0f, 1f, fadeOutSeconds);

        if (toFullscreen) EnterFullscreen();
        else ExitFullscreen();

        yield return null; // 한 프레임 검은 채로 (렌즈·볼륨 전환 반영)
        yield return Fade(1f, 0f, fadeInSeconds);
        transition = null;
    }

    private void EnterFullscreen()
    {
        Camera eye = rig.HeadCamera;
        savedCullingMask = eye.cullingMask;
        int ghostLayer = LayerMask.NameToLayer(camcorderOnlyLayerName);
        if (ghostLayer >= 0) eye.cullingMask |= 1 << ghostLayer;
        // 손·손목 띠·손에 든 것은 계속 보임 — 나이트비전 노출에 하얗게 타지 않게 VRNightVisionHandTone이 그리는 동안만 어둡게

        var eyeData = eye.GetUniversalAdditionalCameraData();
        if (eyeData != null)
        {
            savedVolumeMask = eyeData.volumeLayerMask;
            int nv = LayerMask.NameToLayer(GetNightVisionLayerName());
            if (nv >= 0) eyeData.volumeLayerMask |= 1 << nv;
            eyeData.renderPostProcessing = true;
        }

        // 글자(TMP)는 켜진 오브젝트에서 만들어야 글꼴이 초기화됨 — 먼저 켬
        if (osdRoot != null) osdRoot.SetActive(true);
        EnsureOsdContent(GetHeldCamcorder(out _));
        CamcorderController.VRFullscreen = true;
        IsFullscreen = true;
        SetGaze(true); // 화면을 눈에 대서 들어왔으므로
    }

    private void ExitFullscreen()
    {
        Camera eye = rig.HeadCamera;
        eye.cullingMask = savedCullingMask;
        var eyeData = eye.GetUniversalAdditionalCameraData();
        if (eyeData != null) eyeData.volumeLayerMask = savedVolumeMask;

        CamcorderController.VRFullscreen = false;
        SetGaze(false);
        if (osdRoot != null) osdRoot.SetActive(false);
        IsFullscreen = false;
    }

    private string GetNightVisionLayerName()
    {
        CamcorderController camcorder = GetHeldCamcorder(out _);
        return camcorder != null ? camcorder.NightVisionLayerName : "NightVision";
    }

    private void OnDisable()
    {
        if (IsFullscreen && rig != null && rig.HeadCamera != null) ExitFullscreen();
        CamcorderController.VRFullscreen = false;
        SetFade(0f);
    }

    // ── 페이드 (눈앞에 붙은 검은 판) ─────────────────────

    private void BuildFade()
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "VR_ViewfinderFade";
        Destroy(quad.GetComponent<Collider>());
        quad.transform.SetParent(rig.HeadCamera.transform, false);
        quad.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        quad.transform.localScale = new Vector3(1f, 1f, 1f);
        fadeQuad = quad.GetComponent<Renderer>();
        fadeQuad.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        fadeQuad.receiveShadows = false;
        fadeMaterial = new Material(Shader.Find("Sprites/Default")) { renderQueue = 5000 };
        fadeQuad.sharedMaterial = fadeMaterial;
        SetFade(0f);
    }

    private IEnumerator Fade(float from, float to, float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            SetFade(Mathf.Lerp(from, to, Mathf.Clamp01(t / seconds)));
            yield return null;
        }
        SetFade(to);
    }

    private void SetFade(float alpha)
    {
        fadeAlpha = alpha;
        if (fadeMaterial != null) fadeMaterial.color = new Color(0f, 0f, 0f, alpha);
        if (fadeQuad != null) fadeQuad.enabled = alpha > 0.001f;
    }

    // ── 뷰파인더 표시 — 데스크톱 캠코더와 같은 스프라이트·960×720 배치를 시야 가장자리까지 펼쳐 고정 ────

    [Header("뷰파인더 표시 (시야 고정)")]
    [Tooltip("표시 판까지 거리 (m)")]
    [SerializeField] private float osdDistance = 1f;
    [Tooltip("표시 판이 덮는 가로 시야각 (°) — 테두리가 시야 가장자리에 오게")]
    [SerializeField] private float osdHorizontalFov = 76f;

    private const float RefWidth = 960f;
    private const float RefHeight = 720f;
    private Image batteryImage;
    private CamcorderController osdSource;

    private void BuildOsd()
    {
        osdRoot = new GameObject("VR_ViewfinderOSD");
        osdRoot.transform.SetParent(rig.HeadCamera.transform, false);
        osdRoot.SetActive(false);
    }

    /// <summary>처음 뷰파인더에 들어갈 때 그 캠코더의 스프라이트로 만듦.</summary>
    private void EnsureOsdContent(CamcorderController source)
    {
        if (source == null || source == osdSource) return;
        osdSource = source;
        foreach (Transform child in osdRoot.transform) Destroy(child.gameObject);

        float width = 2f * osdDistance * Mathf.Tan(osdHorizontalFov * 0.5f * Mathf.Deg2Rad);
        osdRoot.transform.localPosition = new Vector3(0f, 0f, osdDistance);

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.transform.SetParent(osdRoot.transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        var lcd = (RectTransform)canvasGo.transform;
        lcd.sizeDelta = new Vector2(RefWidth, RefHeight);
        lcd.localScale = Vector3.one * (width / RefWidth);

        if (source.FrameSprite != null)
        {
            var frame = MakeImage("Frame", lcd, Color.white);
            frame.sprite = source.FrameSprite;
            Stretch(frame.rectTransform);
        }

        if (source.RecordingDotSprite != null)
        {
            recDot = MakeImage("RecDot", lcd, new Color(1f, 0.15f, 0.15f, 1f));
            recDot.sprite = source.RecordingDotSprite;
            Anchor(recDot.rectTransform, new Vector2(0f, 1f), new Vector2(60f, -110f), new Vector2(24f, 24f));
        }

        batteryImage = MakeImage("Battery", lcd, Color.white);
        batteryImage.preserveAspect = true;
        Anchor(batteryImage.rectTransform, new Vector2(1f, 1f), new Vector2(-70f, -110f), new Vector2(80f, 36f));

        // [HD]/AUTO/F2.4 — 플레이 캠코더·컷씬과 같은 클래스
        new CamcorderViewfinderDetails(lcd, null, 20f, 60f);

        // 가운데 조준점 (눈에 댄 동안 상호작용·집기 조준 — 대상이 있으면 금빛)
        reticle = MakeImage("Reticle", lcd, new Color(1f, 1f, 1f, 0.45f));
        reticle.sprite = MakeDotSprite();
        Anchor(reticle.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(9f, 9f));
    }

    private void UpdateOsd()
    {
        if (recDot != null)
        {
            // 플레이 캠코더와 같은 깜빡임
            float a = Mathf.PingPong(Time.unscaledTime * 1.6f, 1f);
            var c = recDot.color; c.a = Mathf.Lerp(0.25f, 1f, a); recDot.color = c;
        }
        if (batteryImage != null && osdSource != null && energy != null)
        {
            int level = energy.InfiniteEnergy ? 4 : energy.GetBatteryLevelIndex();
            batteryImage.sprite = osdSource.GetBatterySprite(level);
            batteryImage.enabled = batteryImage.sprite != null && (level > 1 || Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.5f);
        }
    }

    private static Sprite dotSprite;

    private static Sprite MakeDotSprite()
    {
        if (dotSprite != null) return dotSprite;
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - 1f - d)));
        }
        tex.Apply();
        dotSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        return dotSprite;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static void Anchor(RectTransform rt, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }
}
