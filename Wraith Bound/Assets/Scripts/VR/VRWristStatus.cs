using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VR 왼손목 밴드 — 화면 HUD(체력·스태미나) 대신.
/// 왼손 손목에 얇은 밴드를 두르고, 그 위에 체력(붉은)·기력(바랜 흰) 막대를 띄움.
/// 평소엔 흐리게 숨어 있고 손목을 쳐다보면(시선이 손목 쪽 25° 안) 또렷해짐. 체력이 줄면 2초 저절로 보임.
/// 체력 30% 이하면 맥박처럼 깜빡, 기력이 바닥나면(탈진) 기력 막대가 깜빡.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
public class VRWristStatus : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [Header("배치 (왼손 기준, m)")]
    [Tooltip("손목 위치 — 컨트롤러 쥐는 자리에서 팔 쪽으로")]
    [SerializeField] private Vector3 wristLocalPosition = new Vector3(0f, -0.005f, -0.11f);
    [Tooltip("막대 판이 손목에서 떠 있는 높이")]
    [SerializeField] private float panelLift = 0.035f;

    [Header("보이기")]
    [SerializeField] private float lookAngle = 25f;
    [SerializeField] private float idleAlpha = 0f;
    [SerializeField] private float showAfterDamageSeconds = 2f;

    [Header("색")]
    [SerializeField] private Color healthColor = new Color(0.72f, 0.1f, 0.08f, 1f);
    [SerializeField] private Color staminaColor = new Color(0.9f, 0.86f, 0.74f, 1f);
    [SerializeField] private Color trackColor = new Color(0f, 0f, 0f, 0.55f);

    private VRPlayerRig rig;
    private PlayerConditions conditions;
    private Transform wrist;
    private Transform panel;
    private CanvasGroup group;
    private RectTransform healthFill, staminaFill;
    private Image healthImage, staminaImage;
    private float lastHealth = -1f;
    private float showUntil;
    private float alpha;

    private const float Px = 1000f; // 캔버스 1단위 = 1mm

    public void Init(VRPlayerRig owner)
    {
        rig = owner;
        conditions = GetComponent<PlayerConditions>();
        Build();
    }

    private void Build()
    {
        // 손목 밴드(실물)
        wrist = new GameObject("VR_WristBand").transform;
        wrist.SetParent(rig.LeftHand, false);
        wrist.localPosition = wristLocalPosition;
        wrist.localRotation = Quaternion.Euler(90f, 0f, 0f); // 원기둥 축을 팔 방향(z)으로
        var cuff = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cuff.name = "Cuff";
        Destroy(cuff.GetComponent<Collider>());
        cuff.transform.SetParent(wrist, false);
        cuff.transform.localScale = new Vector3(0.062f, 0.018f, 0.062f);
        var cuffRenderer = cuff.GetComponent<Renderer>();
        cuffRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cuffRenderer.material.color = new Color(0.12f, 0.1f, 0.09f);

        // 막대 판 — 위치는 손목 위, 방향은 매 프레임 얼굴 쪽
        panel = new GameObject("VR_WristStatus").transform;
        panel.SetParent(rig.TrackingSpace, false);

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        canvasGo.transform.SetParent(panel, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 40;
        group = canvasGo.GetComponent<CanvasGroup>();
        var rt = (RectTransform)canvasGo.transform;
        rt.sizeDelta = new Vector2(96f, 34f);
        rt.localScale = Vector3.one / Px;

        var bg = MakeImage("Background", rt, new Color(0f, 0f, 0f, 0.35f));
        Stretch(bg.rectTransform, -4f);

        healthFill = MakeBar("Health", rt, 8f, healthColor, "체력", out healthImage);
        staminaFill = MakeBar("Stamina", rt, -8f, staminaColor, "기력", out staminaImage);
    }

    private RectTransform MakeBar(string name, RectTransform parent, float y, Color color, string label, out Image fillImage)
    {
        var text = new GameObject(name + "Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(parent, false);
        var font = UIFontConfig.UI;
        if (font != null) text.font = font;
        text.text = label;
        text.fontSize = 7f;
        text.color = new Color(0.93f, 0.86f, 0.74f, 0.9f);
        text.alignment = TextAlignmentOptions.Left;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        text.rectTransform.pivot = new Vector2(0f, 0.5f);
        text.rectTransform.anchoredPosition = new Vector2(4f, y);
        text.rectTransform.sizeDelta = new Vector2(20f, 10f);

        var track = MakeImage(name + "Track", parent, trackColor);
        track.rectTransform.anchorMin = track.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        track.rectTransform.pivot = new Vector2(0f, 0.5f);
        track.rectTransform.anchoredPosition = new Vector2(24f, y);
        track.rectTransform.sizeDelta = new Vector2(68f, 6f);

        fillImage = MakeImage(name + "Fill", track.rectTransform, color);
        var fill = fillImage.rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        return fill;
    }

    private void LateUpdate()
    {
        if (rig == null || !rig.IsActive || panel == null || rig.HeadCamera == null) return;

        Transform head = rig.HeadCamera.transform;
        float scale = Mathf.Abs(rig.TrackingSpace.lossyScale.y);
        Vector3 up = rig.TrackingSpace.up;
        Vector3 pos = wrist.position + up * panelLift * scale;
        panel.position = pos;
        Vector3 look = pos - head.position;
        if (look.sqrMagnitude > 1e-6f) panel.rotation = Quaternion.LookRotation(look, up);

        float health = conditions != null ? conditions.GetCurrentHealth() : 0f;
        float maxHealth = conditions != null ? Mathf.Max(1f, conditions.maxHealthPublic) : 1f;
        float stamina = conditions != null ? conditions.GetStaminaRatio() : 0f;
        float healthRatio = Mathf.Clamp01(health / maxHealth);

        if (lastHealth >= 0f && health < lastHealth - 0.01f) showUntil = Time.unscaledTime + showAfterDamageSeconds;
        lastHealth = health;

        healthFill.anchorMax = new Vector2(healthRatio, 1f);
        staminaFill.anchorMax = new Vector2(Mathf.Clamp01(stamina), 1f);

        float t = Time.unscaledTime;
        healthImage.color = healthRatio <= 0.3f
            ? Color.Lerp(healthColor * 0.5f, healthColor, 0.5f + 0.5f * Mathf.Sin(t * 6f))
            : healthColor;
        bool exhausted = conditions != null && conditions.IsStaminaExhausted;
        staminaImage.color = exhausted && Mathf.Repeat(t, 0.6f) < 0.3f ? staminaColor * 0.45f : staminaColor;

        bool looking = Vector3.Angle(head.forward, look) < lookAngle;
        float target = looking || t < showUntil ? 1f : idleAlpha;
        alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime * 5f);
        group.alpha = alpha;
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

    private static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }
}
