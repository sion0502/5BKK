using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 실행 직후 메인 메뉴 위에 뜨는 '일반 플레이 / VR 플레이' 선택 화면 (MainMenuController가 만듦).
/// 모니터에서 고르는 화면 — VR을 고르면 VRSession이 헤드셋을 켜고, 성공하면 메인 메뉴가 헤드셋 눈앞 판으로 이어짐.
/// '다음부터 묻지 않기'를 켜면 다음 실행부터 저장된 방식으로 바로 시작 (설정 > VR > 시작할 때 묻기로 되돌림).
/// </summary>
public sealed class PlayModeSelectUI
{
    public CanvasGroup Group { get; private set; }

    private TextMeshProUGUI statusText;
    private TextMeshProUGUI rememberLabel;
    private Button desktopButton;
    private Button vrButton;
    private bool remember;
    private bool busy;
    private Action<PlayMode, bool> onChosen;

    /// <param name="onChosen">고른 방식, '다음부터 묻지 않기' 여부</param>
    public static PlayModeSelectUI Build(RectTransform parent, TMP_FontAsset font, Action<PlayMode, bool> onChosen)
    {
        var ui = new PlayModeSelectUI { onChosen = onChosen };
        ui.BuildInternal(parent, font);
        return ui;
    }

    private void BuildInternal(RectTransform parent, TMP_FontAsset font)
    {
        GameObject rootObject = new GameObject("PlayModeSelect", typeof(RectTransform));
        rootObject.transform.SetParent(parent, false);
        RectTransform root = rootObject.GetComponent<RectTransform>();
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;
        Group = rootObject.AddComponent<CanvasGroup>();

        RectTransform panel = MenuUIUtility.CreateCenteredPanel(root, "Background", new Vector2(0f, -70f),
            new Vector2(1060f, 560f), new Color(0.05f, 0.05f, 0.06f, 0.9f));

        MenuUIUtility.CreateHeader(panel, "플레이 방식", font, new Vector2(0f, 215f), 560f);

        desktopButton = BuildCard(panel, font, new Vector2(-250f, 30f), "일반 플레이",
            "모니터 · 키보드와 마우스", () => Choose(PlayMode.Desktop));
        vrButton = BuildCard(panel, font, new Vector2(250f, 30f), "VR 플레이",
            "Quest 2 · Quest Link / Air Link 연결 필요", () => Choose(PlayMode.VR));

        statusText = MenuUIUtility.CreateLabel(panel, "", font, new Vector2(0f, -120f), new Vector2(900f, 60f), 21f,
            TextAlignmentOptions.Center, MenuSkin.TextDim);

        Button rememberButton = MenuUIUtility.CreateMenuButton(panel, "", font, new Vector2(0f, -200f), new Vector2(420f, 50f), () =>
        {
            remember = !remember;
            RefreshRemember();
        });
        AddHoverSound(rememberButton);
        rememberLabel = rememberButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (rememberLabel != null)
        {
            rememberLabel.fontSize = 22f;
            rememberLabel.characterSpacing = 2f;
            rememberLabel.richText = false;
        }

        remember = !GameSettings.AskPlayModeOnStart;
        RefreshRemember();
        SetStatus(GameSettings.PlayMode == PlayMode.VR ? "지난번에는 VR로 플레이했습니다" : "");
    }

    private Button BuildCard(RectTransform parent, TMP_FontAsset font, Vector2 position, string title, string subtitle, Action onClick)
    {
        RectTransform card = MenuUIUtility.CreateCenteredPanel(parent, "Card_" + title, position, new Vector2(420f, 190f),
            new Color(0.08f, 0.08f, 0.09f, 0.55f));
        Button button = MenuUIUtility.CreateMenuButton(card, title, font, new Vector2(0f, 22f), new Vector2(380f, 80f), () => onClick());
        AddHoverSound(button);
        TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.fontSize = 36f;

        // 카드 아래쪽 설명 — 카드 어디를 눌러도 되게 버튼 영역을 카드 전체로 넓힘
        MenuUIUtility.CreateLabel(card, subtitle, font, new Vector2(0f, -48f), new Vector2(390f, 40f), 19f,
            TextAlignmentOptions.Center, MenuSkin.TextDim);
        RectTransform hit = (RectTransform)button.transform;
        hit.sizeDelta = new Vector2(400f, 170f);
        hit.anchoredPosition = Vector2.zero;
        if (label != null)
        {
            label.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            label.rectTransform.anchorMax = new Vector2(1f, 1f);
            label.rectTransform.offsetMin = new Vector2(0f, 0f);
            label.rectTransform.offsetMax = new Vector2(0f, -20f);
        }

        return button;
    }

    private void Choose(PlayMode mode)
    {
        if (busy) return;
        onChosen?.Invoke(mode, remember);
    }

    private void RefreshRemember()
    {
        if (rememberLabel != null) rememberLabel.text = (remember ? "[v]" : "[  ]") + "  다음부터 묻지 않기";
    }

    /// <summary>헤드셋 연결 중 — 버튼을 막고 안내.</summary>
    public void SetBusy(bool value)
    {
        busy = value;
        if (desktopButton != null) desktopButton.interactable = !value;
        if (vrButton != null) vrButton.interactable = !value;
    }

    public void SetStatus(string text, bool warning = false)
    {
        if (statusText == null) return;
        statusText.text = text;
        statusText.color = warning ? MenuSkin.TextHover : MenuSkin.TextDim;
    }

    private static void AddHoverSound(Button button)
    {
        if (button != null && button.GetComponent<MenuHoverSound>() == null)
        {
            button.gameObject.AddComponent<MenuHoverSound>();
        }
    }
}
