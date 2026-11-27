using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VR 상호작용 문구 — 화면 가운데 조준 링 대신, 오른손 레이저가 닿은 대상 옆에 작은 문구("[그립] 손전등 줍기").
/// 문구는 기존 InteractionAimIndicator.Current를 그대로 쓰고 키 이름만 VR 버튼으로 바꿈.
/// 멀어져도 같은 크기로 보이게 거리에 비례해 키움. UI 레이어(오버레이 카메라)라 벽에 가려지지 않음.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(2100)]
public class VRInteractionLabel : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [Tooltip("1m 거리에서의 글자 판 크기 배율")]
    [SerializeField] private float sizeAtOneMeter = 0.0011f;
    [Tooltip("대상 표면에서 눈 쪽으로 띄우는 비율")]
    [SerializeField] private float pullTowardEye = 0.12f;
    [Tooltip("대상에서 살짝 아래로 (°)")]
    [SerializeField] private float dropDegrees = 4f;

    private VRPlayerRig rig;
    private PlayerInteractor interactor;
    private InteractionAimIndicator indicator;
    private Transform root;
    private CanvasGroup group;
    private TextMeshProUGUI keyLabel;
    private TextMeshProUGUI actionLabel;
    private RectTransform badge;
    private float alpha;

    public void Init(VRPlayerRig owner)
    {
        rig = owner;
        interactor = GetComponent<PlayerInteractor>();
        indicator = GetComponent<InteractionAimIndicator>();
        Build();
    }

    /// <summary>키보드·마우스 키 이름 → Quest 버튼 이름.</summary>
    public static string ToVRKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        switch (key)
        {
            case "E": return "그립";
            case "좌클릭": case "LMB": return "트리거";
            case "우클릭": case "RMB": return "A";
            case "R": return "X";
            case "F": return "Y";
            default: return key;
        }
    }

    private void Build()
    {
        int uiLayer = LayerMask.NameToLayer("UI");
        var go = new GameObject("VR_InteractionLabel", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        if (uiLayer >= 0) go.layer = uiLayer;
        root = go.transform;
        root.SetParent(rig.TrackingSpace, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 300;
        group = go.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        var rt = (RectTransform)root;
        rt.sizeDelta = new Vector2(400f, 60f);

        var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        row.transform.SetParent(rt, false);
        var rowRt = (RectTransform)row.transform;
        rowRt.anchorMin = rowRt.anchorMax = rowRt.pivot = new Vector2(0.5f, 0.5f);
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var fitter = row.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var badgeGo = new GameObject("KeyBadge", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
        badgeGo.transform.SetParent(row.transform, false);
        badge = (RectTransform)badgeGo.transform;
        badgeGo.GetComponent<Image>().color = new Color(0.93f, 0.86f, 0.74f, 0.95f);
        var badgeLayout = badgeGo.GetComponent<HorizontalLayoutGroup>();
        badgeLayout.padding = new RectOffset(10, 10, 4, 4);
        badgeLayout.childControlWidth = badgeLayout.childControlHeight = true;
        keyLabel = MakeLabel("Key", badge, 24f, new Color(0.1f, 0.08f, 0.07f));

        var actionBg = new GameObject("ActionBg", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
        actionBg.transform.SetParent(row.transform, false);
        actionBg.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
        var actionLayout = actionBg.GetComponent<HorizontalLayoutGroup>();
        actionLayout.padding = new RectOffset(10, 10, 4, 4);
        actionLayout.childControlWidth = actionLayout.childControlHeight = true;
        actionLabel = MakeLabel("Action", actionBg.transform, 26f, new Color(0.95f, 0.92f, 0.86f));

        if (uiLayer >= 0)
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = uiLayer;
    }

    private static TextMeshProUGUI MakeLabel(string name, Transform parent, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        var font = UIFontConfig.UI;
        if (font != null) t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        return t;
    }

    private void LateUpdate()
    {
        if (rig == null || !rig.IsActive || root == null || rig.HeadCamera == null || rig.RightAim == null) return;
        if (indicator == null) indicator = GetComponent<InteractionAimIndicator>();

        InteractionPrompt prompt = indicator != null ? indicator.Current : InteractionPrompt.None;
        var panel = GetComponent<VRLeftInventory>();
        bool show = prompt.IsValid && (panel == null || !panel.IsOpen)
                    && interactor != null && interactor.isActiveAndEnabled; // 일시정지·컷씬 중엔 숨김

        if (show)
        {
            string key = ToVRKey(prompt.Key);
            badge.gameObject.SetActive(!string.IsNullOrEmpty(key));
            keyLabel.text = key ?? "";
            actionLabel.text = prompt.Action;
            Place();
        }

        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 8f);
        group.alpha = alpha;
    }

    private void Place()
    {
        Transform head = rig.HeadCamera.transform;
        // 조준 = PlayerInteractor가 쓰는 것(평소 오른손, 캠코더를 눈에 댄 전체 화면에선 시선)
        Transform aim = interactor != null && interactor.aimTransform != null ? interactor.aimTransform : rig.RightAim;
        float scale = Mathf.Abs(rig.TrackingSpace.lossyScale.y);

        float hitDistance = interactor != null && interactor.CurrentHitCollider != null
            ? interactor.CurrentHitDistance
            : 1.2f * scale;
        Vector3 hit = aim.position + aim.forward * hitDistance;

        // 대상 표면에서 눈 쪽으로 조금 당기고 살짝 아래로 — 대상을 가리지 않게
        Vector3 toEye = head.position - hit;
        Vector3 pos = hit + toEye * pullTowardEye;
        float distance = Vector3.Distance(head.position, pos);
        Vector3 dir = (pos - head.position).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
        if (right.sqrMagnitude > 1e-4f) dir = Quaternion.AngleAxis(dropDegrees, right) * dir;
        pos = head.position + dir * distance;

        root.position = pos;
        root.rotation = Quaternion.LookRotation(dir, Vector3.up);
        float size = sizeAtOneMeter * distance;
        Vector3 ps = root.parent != null ? root.parent.lossyScale : Vector3.one;
        root.localScale = new Vector3(size / ps.x, size / ps.y, size / ps.z);
    }
}
