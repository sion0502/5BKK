using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VR 튜토리얼 진행 안내 — 팝업을 닫은 뒤 '이제 해 보세요'를 시야 아래쪽 작은 판에 (2026-11-30 사용자 결정).
/// 작은 컨트롤러 그림 + 단계 n/N + 할 일 한 줄, 완료하면 초록 체크. 시선 가운데를 가리지 않게 머리 정면에서 아래로 기울인 자리,
/// 고개를 많이 돌리면 부드럽게 따라옴. 월드 캔버스(UI 레이어 → VR_UiCamera가 그려 벽에 안 가려지고 후처리 안 받음).
/// </summary>
public class VRTutorialObjective : MonoBehaviour
{
    private static readonly Vector2 PanelSize = new Vector2(1000f, 260f);
    private const float MetersPerPixel = 0.00045f;
    private const float Distance = 1.0f;
    private const float PitchDown = 27f;
    private const float FollowStartAngle = 22f;
    private const float FollowStopAngle = 3f;

    private static readonly Color Green = new Color(0.35f, 0.85f, 0.45f, 1f);

    private Canvas canvas;
    private RectTransform panel;
    private RectTransform diagramHolder;
    private TextMeshProUGUI stepLabel;
    private TextMeshProUGUI textLabel;
    private TextMeshProUGUI checkLabel;
    private Image panelImage;
    private VRControllerDiagram diagram;
    private float yaw;
    private bool following;
    private bool placed;
    private bool visible;

    public static VRTutorialObjective Create()
    {
        var go = new GameObject("VRTutorialObjective");
        var objective = go.AddComponent<VRTutorialObjective>();
        objective.Build();
        return objective;
    }

    private void Build()
    {
        int uiLayer = LayerMask.NameToLayer("UI");
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;
        var rt = (RectTransform)transform;
        rt.sizeDelta = PanelSize;

        panel = new GameObject("Panel", typeof(RectTransform)).GetComponent<RectTransform>();
        panel.SetParent(transform, false);
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.one;
        panel.offsetMin = panel.offsetMax = Vector2.zero;
        panelImage = panel.gameObject.AddComponent<Image>();
        panelImage.color = new Color(0.04f, 0.04f, 0.05f, 0.9f);
        var outline = panel.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color(0.16f, 0.52f, 1f, 0.6f);
        outline.effectDistance = new Vector2(3f, -3f);

        diagramHolder = new GameObject("Diagram", typeof(RectTransform)).GetComponent<RectTransform>();
        diagramHolder.SetParent(panel, false);
        diagramHolder.anchorMin = diagramHolder.anchorMax = new Vector2(0f, 0.5f);
        diagramHolder.pivot = new Vector2(0f, 0.5f);
        diagramHolder.sizeDelta = new Vector2(340f, 340f / VRControllerDiagram.ImageAspect);
        diagramHolder.anchoredPosition = new Vector2(20f, 0f);

        stepLabel = Label("Step", new Vector2(380f, 70f), new Vector2(560f, 50f), 30f, new Color(0.55f, 0.7f, 1f, 1f));
        textLabel = Label("Text", new Vector2(380f, -20f), new Vector2(560f, 140f), 38f, new Color(0.92f, 0.9f, 0.86f, 1f));
        checkLabel = Label("Check", new Vector2(860f, 80f), new Vector2(120f, 50f), 32f, Green);
        checkLabel.alignment = TextAlignmentOptions.Center;
        checkLabel.text = "완료";

        if (uiLayer >= 0) SetLayer(transform, uiLayer);
        gameObject.SetActive(false);
    }

    private TextMeshProUGUI Label(string name, Vector2 leftCenter, Vector2 size, float fontSize, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(panel, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = leftCenter;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.font = UIFontConfig.UI;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.raycastTarget = false;
        tmp.richText = true;
        return tmp;
    }

    private static void SetLayer(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform child in t) SetLayer(child, layer);
    }

    // ── 표시 ────────────────────────────────────────

    public void ShowStep(VRTutorialEntry entry, int index, int total)
    {
        if (diagram != null) Destroy(diagram.gameObject);
        bool hasDiagram = entry.buttons != VRButtons.None;
        diagramHolder.gameObject.SetActive(hasDiagram);
        if (hasDiagram)
        {
            diagram = VRControllerDiagram.Create(diagramHolder, entry.buttons, 0f, 1.7f);
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0) SetLayer(diagram.transform, uiLayer);
        }

        float textLeft = hasDiagram ? 380f : 40f;
        float textWidth = hasDiagram ? 500f : 820f;
        Place(stepLabel, textLeft, textWidth);
        Place(textLabel, textLeft, textWidth);

        stepLabel.text = total > 0 ? "튜토리얼  " + (index + 1) + " / " + total : "튜토리얼";
        textLabel.text = entry.objective ?? entry.title;
        textLabel.color = new Color(0.92f, 0.9f, 0.86f, 1f);
        checkLabel.gameObject.SetActive(false);
        SetVisible(true);
    }

    public void MarkComplete()
    {
        checkLabel.gameObject.SetActive(true);
        textLabel.color = Green;
    }

    public void ShowFinished(string message)
    {
        if (diagram != null) Destroy(diagram.gameObject);
        diagramHolder.gameObject.SetActive(false);
        Place(stepLabel, 40f, 820f);
        Place(textLabel, 40f, 820f);
        stepLabel.text = "튜토리얼";
        textLabel.text = message;
        textLabel.color = Green;
        checkLabel.gameObject.SetActive(true);
        SetVisible(true);
    }

    public void Hide() => SetVisible(false);

    private static void Place(TextMeshProUGUI label, float left, float width)
    {
        var rt = label.rectTransform;
        rt.anchoredPosition = new Vector2(left, rt.anchoredPosition.y);
        rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
    }

    private void SetVisible(bool on)
    {
        visible = on;
        if (!on) placed = false;
        gameObject.SetActive(on);
    }

    // ── 자리 ────────────────────────────────────────

    private void LateUpdate()
    {
        if (!visible) return;
        VRPlayerRig rig = VRPlayerRig.Current;
        Camera head = rig != null && rig.IsActive ? rig.HeadCamera : null;
        if (head == null && VRTutorialContent.ForceForTest) head = Camera.main;
        if (head == null)
        {
            canvas.enabled = false;
            return;
        }

        // 팝업이 떠 있는 동안은 숨김 (팝업이 같은 자리를 설명함)
        canvas.enabled = !VRTutorialPopup.IsShowing;

        Vector3 f = head.transform.forward;
        f.y = 0f;
        float headYaw = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f).eulerAngles.y : yaw;
        float diff = Mathf.Abs(Mathf.DeltaAngle(yaw, headYaw));
        if (!placed)
        {
            yaw = headYaw;
            placed = true;
        }
        else
        {
            if (diff > FollowStartAngle) following = true;
            if (following)
            {
                yaw = Mathf.MoveTowardsAngle(yaw, headYaw, Mathf.Max(60f, diff * 4f) * Time.unscaledDeltaTime);
                if (Mathf.Abs(Mathf.DeltaAngle(yaw, headYaw)) < FollowStopAngle) following = false;
            }
        }

        float scale = rig != null && rig.TrackingSpace != null ? Mathf.Abs(rig.TrackingSpace.lossyScale.y) : 1f;
        Quaternion dir = Quaternion.Euler(PitchDown, yaw, 0f);
        transform.position = head.transform.position + dir * Vector3.forward * Distance * scale;
        transform.rotation = dir;
        transform.localScale = Vector3.one * MetersPerPixel * scale;
    }
}
