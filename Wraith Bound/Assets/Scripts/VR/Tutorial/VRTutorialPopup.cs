using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VR 튜토리얼 팝업 — 제목, 컨트롤러 그림(해당 버튼 파랗게), 설명, [확인](+[튜토리얼 건너뛰기]).
/// 게임 정지·입력 잠금·닫기 입력은 TutorialTipPopupUI가 그대로 맡고, VR이면 그 팝업 대신 이걸 보여 줌.
/// 화면 오버레이 캔버스로 만들어 두면 VRUiBridge가 눈앞 판으로 바꾸고, VRUiPointer 레이저+트리거로 버튼을 누름.
/// </summary>
public class VRTutorialPopup : MonoBehaviour
{
    private const int SortingOrder = 690;
    private static readonly Vector2 CardSizeWithDiagram = new Vector2(1240f, 1000f);
    private static readonly Vector2 CardSizeTextOnly = new Vector2(1160f, 520f);

    private static VRTutorialPopup instance;

    private Canvas canvas;
    private RectTransform content;
    private Action onConfirm;
    private Action onSkip;

    public static bool IsShowing => instance != null && instance.canvas != null && instance.canvas.enabled;

    public static void Show(VRTutorialEntry entry, Action confirm, Action skip)
    {
        if (instance == null)
        {
            instance = new GameObject("VRTutorialPopup").AddComponent<VRTutorialPopup>();
            instance.Init();
        }

        instance.Open(entry, confirm, skip);
    }

    public static void Hide()
    {
        if (instance == null) return;
        instance.onConfirm = null;
        instance.onSkip = null;
        instance.canvas.enabled = false;
    }

    private void Init()
    {
        canvas = MenuUIUtility.CreateOverlayCanvas("Canvas", SortingOrder, transform);
        canvas.enabled = false;
    }

    private void Open(VRTutorialEntry entry, Action confirm, Action skip)
    {
        onConfirm = confirm;
        onSkip = skip;

        if (content != null) Destroy(content.gameObject);

        bool diagram = entry.buttons != VRButtons.None;
        Vector2 size = diagram ? CardSizeWithDiagram : CardSizeTextOnly;
        content = MenuUIUtility.CreateCenteredPanel(canvas.transform, "Card", Vector2.zero, size, new Color(0.05f, 0.05f, 0.06f, 0.96f));
        var outline = content.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color(0.16f, 0.52f, 1f, 0.7f);
        outline.effectDistance = new Vector2(3f, -3f);

        float top = size.y * 0.5f;
        TMP_FontAsset font = UIFontConfig.UI;
        MenuUIUtility.CreateHeader(content, entry.title, UIFontConfig.UIBold ?? font, new Vector2(0f, top - 70f), 520f);

        float y = top - 130f;
        if (diagram)
        {
            const float diagramWidth = 900f;
            float diagramHeight = diagramWidth / VRControllerDiagram.ImageAspect;
            var holder = new GameObject("DiagramHolder", typeof(RectTransform));
            holder.transform.SetParent(content, false);
            var hrt = (RectTransform)holder.transform;
            hrt.sizeDelta = new Vector2(diagramWidth, diagramHeight);
            hrt.anchoredPosition = new Vector2(0f, y - diagramHeight * 0.5f);
            VRControllerDiagram.Create(hrt, entry.buttons, 30f);
            y -= diagramHeight + 20f;
        }

        float messageHeight = diagram ? 140f : 220f;
        TextMeshProUGUI message = MenuUIUtility.CreateLabel(content, entry.message, font, new Vector2(0f, y - messageHeight * 0.5f),
            new Vector2(size.x - 120f, messageHeight), 30f, TextAlignmentOptions.Center, MenuSkin.Text);
        message.richText = true;
        message.lineSpacing = 8f;

        // 설명이 칸보다 길면 창을 그만큼 늘림 (2026-12-03: 부적 팁 6줄이 그림 있는 팝업의 3줄 칸을 뚫고 나갔음)
        float need = message.GetPreferredValues(entry.message, size.x - 120f, 0f).y + 16f;
        if (need > messageHeight)
        {
            float grow = need - messageHeight;
            size.y += grow;
            content.sizeDelta = size;
            foreach (RectTransform child in content)
            {
                if (child.anchorMin != child.anchorMax) continue; // 창을 꽉 채우는 장식(테두리·연기)은 창과 같이 늘어남
                child.anchoredPosition += new Vector2(0f, grow * 0.5f); // 위쪽 기준 요소들은 위로
            }
            var mrt = message.rectTransform;
            mrt.sizeDelta = new Vector2(mrt.sizeDelta.x, need);
            mrt.anchoredPosition -= new Vector2(0f, grow * 0.5f); // 설명 칸 윗변은 그대로, 아래로 늘어남
            top = size.y * 0.5f;
        }

        float buttonY = -top + 60f;
        if (onSkip != null)
        {
            MenuUIUtility.CreateMenuButton(content, "확인", font, new Vector2(-170f, buttonY), new Vector2(260f, 64f), Confirm);
            MenuUIUtility.CreateMenuButton(content, "튜토리얼 건너뛰기", font, new Vector2(230f, buttonY), new Vector2(380f, 64f), Skip);
        }
        else
        {
            MenuUIUtility.CreateMenuButton(content, "확인", font, new Vector2(0f, buttonY), new Vector2(300f, 64f), Confirm);
        }

        canvas.enabled = true;
    }

    private void Confirm()
    {
        Action callback = onConfirm;
        callback?.Invoke();
    }

    private void Skip()
    {
        Action callback = onSkip;
        callback?.Invoke();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}
