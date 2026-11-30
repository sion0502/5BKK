using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 설정 패널 — 메인 메뉴와 일시정지 메뉴가 같이 씀. 탭 네 개로 나눔:
///   오디오(전체·배경음·환경음·창 비활성 음소거) / 화면(화면 모드·해상도·수직 동기화·최대 프레임·밝기)
///   조작(마우스 감도·상하 반전·웅크리기·달리기 방식 + 키보드·VR 컨트롤러 조작 안내)
///   VR(플레이 방식·시작 시 묻기·회전 방식·각도·속도·시야 좁힘·정면 다시 맞추기)
/// 값은 GameSettings에 바로 반영되고, 저장(PlayerPrefs.Save)은 호출한 쪽이 패널을 닫을 때 한다.
///
/// VR 레이저(VRUiPointer)는 클릭만 하므로 선택지는 '&lt;  값  &gt;' 버튼(값을 눌러도 다음으로), 슬라이더는 누른 자리로 이동.
/// 플레이 방식은 메인 메뉴에서만 바꿀 수 있음(inGame이면 표시만) — 게임 도중엔 플레이어를 VR↔일반으로 되돌리지 않으므로.
/// </summary>
public sealed class SettingsPanelUI
{
    private enum Tab { Audio, Display, Controls, VR }

    private static readonly string[] TabNames = { "오디오", "화면", "조작", "VR" };
    private static readonly string[] OnOff = { "꺼짐", "켜짐" };

    private const float PanelWidth = 1100f;
    private const float PanelHeight = 800f;
    private const float RowTop = 150f;
    private const float RowStep = 58f;
    private const float LabelX = -300f;
    private const float ControlX = 170f;

    private TMP_FontAsset font;
    private bool inGame;
    private RectTransform panel;
    private readonly RectTransform[] tabRoots = new RectTransform[4];
    private readonly MenuButtonStyle[] tabStyles = new MenuButtonStyle[4];
    private Image tabUnderline;
    private Tab currentTab = Tab.Audio;
    private readonly List<Action> refreshers = new List<Action>();
    private int rowIndex;
    private bool needsDeferredRefresh;

    private static Tab lastTab = Tab.Audio; // 다시 열면 마지막 탭

    /// <param name="parent">패널을 올릴 부모(보통 CanvasGroup이 붙은 전체 화면 루트)</param>
    /// <param name="onBack">'뒤로' 버튼</param>
    /// <param name="inGame">일시정지 메뉴에서 열었는지 (플레이 방식 변경 막음, 정면 맞추기 허용)</param>
    public static SettingsPanelUI Build(RectTransform parent, TMP_FontAsset font, Vector2 backButtonSize, Action onBack, bool inGame = false)
    {
        SettingsPanelUI ui = new SettingsPanelUI();
        ui.BuildInternal(parent, font, backButtonSize, onBack, inGame);
        return ui;
    }

    private void BuildInternal(RectTransform parent, TMP_FontAsset menuFont, Vector2 backButtonSize, Action onBack, bool openedInGame)
    {
        font = menuFont;
        inGame = openedInGame;

        panel = MenuUIUtility.CreateCenteredPanel(parent, "Background", new Vector2(0f, -40f),
            new Vector2(PanelWidth, PanelHeight), new Color(0.05f, 0.05f, 0.06f, 0.88f));

        MenuUIUtility.CreateHeader(panel, "설정", font, new Vector2(0f, PanelHeight * 0.5f - 60f), 560f);
        BuildTabs();

        BuildAudioTab(CreateTabRoot(Tab.Audio));
        BuildDisplayTab(CreateTabRoot(Tab.Display));
        BuildControlsTab(CreateTabRoot(Tab.Controls));
        BuildVRTab(CreateTabRoot(Tab.VR));

        Button back = MenuUIUtility.CreateMenuButton(panel, "뒤로", font, new Vector2(0f, -PanelHeight * 0.5f + 55f), backButtonSize,
            () => onBack?.Invoke());
        AddHoverSound(back);

        // 패널이 살아 있는 동안 다른 곳(VR 켜기 결과 등)에서 바뀐 값도 다시 그림
        GameSettings.Changed += OnSettingsChanged;
        VRSession.StatusChanged += OnSettingsChanged;
        panel.gameObject.AddComponent<SettingsPanelLifetime>().Bind(this);

        ShowTab(lastTab);
    }

    internal void Unbind()
    {
        GameSettings.Changed -= OnSettingsChanged;
        VRSession.StatusChanged -= OnSettingsChanged;
    }

    internal void Tick()
    {
        // Screen.fullScreen·해상도는 다음 프레임에 바뀌므로 한 번 더 그림
        if (!needsDeferredRefresh) return;
        needsDeferredRefresh = false;
        Refresh();
    }

    private void OnSettingsChanged()
    {
        if (panel == null) { Unbind(); return; }
        Refresh();
    }

    public void Refresh()
    {
        foreach (Action refresh in refreshers) refresh();
    }

    // ── 탭 ───────────────────────────────────────────────

    private void BuildTabs()
    {
        float y = PanelHeight * 0.5f - 140f;
        float spacing = 230f;
        Vector2 size = new Vector2(200f, 52f);
        for (int i = 0; i < TabNames.Length; i++)
        {
            Tab tab = (Tab)i;
            float x = (i - (TabNames.Length - 1) * 0.5f) * spacing;
            Button b = MenuUIUtility.CreateMenuButton(panel, TabNames[i], font, new Vector2(x, y), size, () => ShowTab(tab));
            AddHoverSound(b);
            tabStyles[i] = b.GetComponent<MenuButtonStyle>();
        }

        tabUnderline = MenuSkin.AddImage(panel, "TabUnderline", MenuSkin.LineFade, MenuSkin.Accent);
        MenuSkin.Place(tabUnderline, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y - 30f), new Vector2(170f, 3f));
        MenuUIUtility.CreateDivider(panel, new Vector2(0f, y - 50f), PanelWidth - 160f);
    }

    private RectTransform CreateTabRoot(Tab tab)
    {
        GameObject go = new GameObject("Tab_" + tab, typeof(RectTransform));
        go.transform.SetParent(panel, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        tabRoots[(int)tab] = rect;
        rowIndex = 0;
        return rect;
    }

    private void ShowTab(Tab tab)
    {
        currentTab = tab;
        lastTab = tab;
        for (int i = 0; i < tabRoots.Length; i++)
        {
            if (tabRoots[i] != null) tabRoots[i].gameObject.SetActive(i == (int)tab);
            if (tabStyles[i] != null) tabStyles[i].dim = i == (int)tab ? 1f : 0.5f;
        }

        if (tabUnderline != null)
        {
            float spacing = 230f;
            Vector2 p = tabUnderline.rectTransform.anchoredPosition;
            p.x = ((int)tab - (TabNames.Length - 1) * 0.5f) * spacing;
            tabUnderline.rectTransform.anchoredPosition = p;
        }

        Refresh();
    }

    // ── 오디오 ───────────────────────────────────────────

    private void BuildAudioTab(RectTransform root)
    {
        AddSliderRow(root, "전체 음량", 0f, 1f, () => GameSettings.MasterVolume, v => GameSettings.MasterVolume = v, Percent);
        AddSliderRow(root, "배경음", 0f, 1f, () => GameSettings.BgmVolume, v => GameSettings.BgmVolume = v, Percent);
        AddSliderRow(root, "환경음", 0f, 1f, () => GameSettings.EnvVolume, v => GameSettings.EnvVolume = v, Percent);
        AddChoiceRow(root, "창 비활성 시 음소거", OnOff, () => GameSettings.MuteInBackground ? 1 : 0,
            i => GameSettings.MuteInBackground = i == 1);
        AddNote(root, "환경음 = 발소리·괴물·문·효과음 등 배경음을 뺀 모든 소리", 1);
    }

    // ── 화면 ─────────────────────────────────────────────

    private void BuildDisplayTab(RectTransform root)
    {
        AddChoiceRow(root, "화면 모드", new[] { "창 모드", "전체 화면" }, () => Screen.fullScreen ? 1 : 0, i =>
        {
            GameSettings.Fullscreen = i == 1;
            needsDeferredRefresh = true;
        });

        List<Vector2Int> resolutions = GameSettings.AvailableResolutions();
        string[] resLabels = new string[resolutions.Count];
        for (int i = 0; i < resolutions.Count; i++) resLabels[i] = resolutions[i].x + " × " + resolutions[i].y;
        AddChoiceRow(root, "해상도", resLabels, () => ClosestResolution(resolutions), i =>
        {
            GameSettings.SetResolution(resolutions[i]);
            needsDeferredRefresh = true;
        });

        AddChoiceRow(root, "수직 동기화", OnOff, () => GameSettings.VSync ? 1 : 0, i => GameSettings.VSync = i == 1);

        int[] limits = GameSettings.FrameLimitOptions;
        string[] limitLabels = new string[limits.Length];
        for (int i = 0; i < limits.Length; i++) limitLabels[i] = limits[i] <= 0 ? "제한 없음" : limits[i] + " FPS";
        AddChoiceRow(root, "최대 프레임", limitLabels, () => Mathf.Max(0, Array.IndexOf(limits, GameSettings.FrameLimit)),
            i => GameSettings.FrameLimit = limits[i], () => !GameSettings.VSync);

        AddSliderRow(root, "밝기", GameSettings.MinBrightness, GameSettings.MaxBrightness, () => GameSettings.Brightness,
            v => GameSettings.Brightness = Mathf.Abs(v) < 0.05f ? 0f : v, v => (v >= 0f ? "+" : "") + v.ToString("0.0"));

        AddNote(root, VRSession.IsOn
            ? "VR에서는 헤드셋 해상도·주사율을 따릅니다 (밝기는 VR에도 적용)"
            : "최대 프레임은 수직 동기화를 끈 경우에만 적용됩니다", 1,
            () => VRSession.IsOn
                ? "VR에서는 헤드셋 해상도·주사율을 따릅니다 (밝기는 VR에도 적용)"
                : "최대 프레임은 수직 동기화를 끈 경우에만 적용됩니다");
    }

    private static int ClosestResolution(List<Vector2Int> list)
    {
        Vector2Int now = GameSettings.CurrentResolution;
        int best = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            int diff = Mathf.Abs(list[i].x - now.x) + Mathf.Abs(list[i].y - now.y);
            if (diff < bestDiff) { bestDiff = diff; best = i; }
        }

        return best;
    }

    // ── 조작 ─────────────────────────────────────────────

    private void BuildControlsTab(RectTransform root)
    {
        AddSliderRow(root, "마우스 감도", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, () => GameSettings.MouseSensitivity,
            v => GameSettings.MouseSensitivity = v, v => v.ToString("0.0") + "x");
        AddChoiceRow(root, "마우스 상하 반전", OnOff, () => GameSettings.InvertY ? 1 : 0, i => GameSettings.InvertY = i == 1);
        AddChoiceRow(root, "웅크리기", new[] { "누르는 동안", "눌러서 전환" }, () => GameSettings.CrouchToggle ? 1 : 0,
            i => GameSettings.CrouchToggle = i == 1);
        AddChoiceRow(root, "달리기", new[] { "누르는 동안", "눌러서 전환" }, () => GameSettings.RunToggle ? 1 : 0,
            i => GameSettings.RunToggle = i == 1);

        // 조작 안내 (키보드 | VR 컨트롤러)
        float lastRowY = RowTop - RowStep * (rowIndex - 1);
        float dividerY = lastRowY - 46f;
        MenuUIUtility.CreateDivider(root, new Vector2(0f, dividerY), PanelWidth - 260f);
        float y = dividerY - 30f; // 안내 제목 줄
        CreateGuide(root, "키보드 · 마우스",
            "이동  WASD      달리기  Shift\n" +
            "웅크리기  Ctrl      상호작용  E\n" +
            "사용  좌클릭      보조 사용  우클릭\n" +
            "충전  R      캠코더  F      아이템  휠\n" +
            "일시정지  ESC",
            new Vector2(-250f, y));
        CreateGuide(root, "VR 컨트롤러 (Quest)",
            "이동  왼쪽 스틱      회전  오른쪽 스틱 좌우\n" +
            "달리기  왼손 트리거      웅크리기  B\n" +
            "상호작용·집기  오른손 그립      사용  오른손 트리거\n" +
            "보조 사용  A      충전  X      캠코더  Y\n" +
            "인벤토리  왼손 그립      아이템  오른쪽 스틱 위아래\n" +
            "일시정지  왼손 메뉴 버튼",
            new Vector2(250f, y));
    }

    private void CreateGuide(RectTransform root, string title, string body, Vector2 center)
    {
        // center = 제목 줄 가운데, 본문은 그 아래부터 위쪽 정렬 (6줄 ≈ 160)
        TextMeshProUGUI t = MenuUIUtility.CreateLabel(root, title, font, center, new Vector2(460f, 34f), 22f,
            TextAlignmentOptions.Center, MenuSkin.Text);
        t.characterSpacing = 4f;
        TextMeshProUGUI b = MenuUIUtility.CreateLabel(root, body, font, center + new Vector2(0f, -105f), new Vector2(470f, 170f), 17f,
            TextAlignmentOptions.Top, MenuSkin.TextDim);
        b.lineSpacing = 6f;
    }

    // ── VR ───────────────────────────────────────────────

    private void BuildVRTab(RectTransform root)
    {
        AddChoiceRow(root, "플레이 방식", new[] { "일반", "VR" }, () => VRSession.IsOn ? 1 : 0, OnPlayModeChosen,
            () => !inGame && !VRSession.IsBusy);
        AddChoiceRow(root, "시작할 때 묻기", OnOff, () => GameSettings.AskPlayModeOnStart ? 1 : 0,
            i => GameSettings.AskPlayModeOnStart = i == 1);
        AddChoiceRow(root, "회전 방식", new[] { "부드럽게", "끊어서" }, () => GameSettings.SnapTurn ? 1 : 0,
            i => GameSettings.SnapTurn = i == 1);

        int[] angles = GameSettings.SnapAngleOptions;
        string[] angleLabels = new string[angles.Length];
        for (int i = 0; i < angles.Length; i++) angleLabels[i] = angles[i] + "°";
        AddChoiceRow(root, "끊어서 회전 각도", angleLabels, () => Mathf.Max(0, Array.IndexOf(angles, GameSettings.SnapTurnAngle)),
            i => GameSettings.SnapTurnAngle = angles[i], () => GameSettings.SnapTurn);

        AddSliderRow(root, "부드러운 회전 속도", GameSettings.MinSmoothTurnSpeed, GameSettings.MaxSmoothTurnSpeed,
            () => GameSettings.SmoothTurnSpeed, v => GameSettings.SmoothTurnSpeed = Mathf.Round(v / 10f) * 10f,
            v => Mathf.RoundToInt(v) + "°/s", () => !GameSettings.SnapTurn);

        AddSliderRow(root, "이동 중 시야 좁힘", 0f, 1f, () => GameSettings.ComfortVignette,
            v => GameSettings.ComfortVignette = v < 0.05f ? 0f : v, v => v < 0.05f ? "끔" : Mathf.RoundToInt(v * 100f) + "%");

        AddButtonRow(root, "정면 다시 맞추기", "지금 보는 방향으로", RecenterVR, () => VRSession.IsOn);

        AddNote(root, "", 0, VRStatusText);
    }

    private void OnPlayModeChosen(int index)
    {
        if (inGame) return;
        if (index == 1)
        {
            VRSession.Begin(ok =>
            {
                if (ok) GameSettings.PlayMode = PlayMode.VR;
                Refresh();
            });
        }
        else
        {
            VRSession.End();
            GameSettings.PlayMode = PlayMode.Desktop;
        }

        Refresh();
    }

    private string VRStatusText()
    {
        switch (VRSession.Current)
        {
            case VRSession.Status.Starting: return "헤드셋에 연결하는 중…";
            case VRSession.Status.Failed: return VRSession.LastError.Replace('\n', ' ');
        }

        if (inGame) return "플레이 방식은 메인 메뉴의 설정에서 바꿀 수 있습니다";
        return VRSession.IsOn
            ? "VR 켜짐 — 오른손 레이저로 가리키고 트리거로 누릅니다"
            : "VR은 Quest Link(또는 Air Link)로 PC에 연결된 헤드셋이 필요합니다";
    }

    private static void RecenterVR()
    {
        if (VRPlayerRig.Current != null && VRPlayerRig.Current.IsPresenting) VRPlayerRig.Current.Recenter();
        else if (VRMenuRig.Instance != null) VRMenuRig.Instance.Recenter();
    }

    // ── 행 만들기 ────────────────────────────────────────

    private float NextRowY() => RowTop - RowStep * rowIndex++;

    private TextMeshProUGUI AddRowLabel(RectTransform root, string text, float y)
    {
        return MenuUIUtility.CreateLabel(root, text, font, new Vector2(LabelX, y), new Vector2(340f, 50f), 26f,
            TextAlignmentOptions.Left, MenuSkin.Text);
    }

    /// <summary>슬라이더 + 값 글자. enabledWhen이 false면 흐리게·조작 불가.</summary>
    private void AddSliderRow(RectTransform root, string label, float min, float max, Func<float> get, Action<float> set,
        Func<float, string> format, Func<bool> enabledWhen = null)
    {
        float y = NextRowY();
        TextMeshProUGUI labelText = AddRowLabel(root, label, y);
        TextMeshProUGUI valueText = null;
        Slider slider = MenuUIUtility.CreateSlider(root, new Vector2(ControlX - 20f, y), new Vector2(320f, 36f), min, max, get(), v =>
        {
            set(v);
            if (valueText != null) valueText.text = format(get());
        });
        valueText = MenuUIUtility.CreateLabel(root, "", font, new Vector2(ControlX + 225f, y), new Vector2(120f, 50f), 24f,
            TextAlignmentOptions.Right, MenuSkin.Text);

        refreshers.Add(() =>
        {
            slider.SetValueWithoutNotify(get());
            valueText.text = format(get());
            bool on = enabledWhen == null || enabledWhen();
            slider.interactable = on;
            SetDim(labelText, on);
            SetDim(valueText, on);
        });
    }

    /// <summary>'&lt;  값  &gt;' 선택지. 값 글자를 눌러도 다음으로 넘어감.</summary>
    private void AddChoiceRow(RectTransform root, string label, string[] options, Func<int> getIndex, Action<int> setIndex,
        Func<bool> enabledWhen = null)
    {
        float y = NextRowY();
        TextMeshProUGUI labelText = AddRowLabel(root, label, y);
        int count = Mathf.Max(1, options.Length);

        void Step(int delta)
        {
            if (enabledWhen != null && !enabledWhen()) return;
            int next = ((getIndex() + delta) % count + count) % count;
            setIndex(next);
            Refresh();
        }

        Button prev = MenuUIUtility.CreateMenuButton(root, "<", font, new Vector2(ControlX - 150f, y), new Vector2(70f, 48f), () => Step(-1));
        Button value = MenuUIUtility.CreateMenuButton(root, "", font, new Vector2(ControlX + 20f, y), new Vector2(250f, 48f), () => Step(1));
        Button next = MenuUIUtility.CreateMenuButton(root, ">", font, new Vector2(ControlX + 190f, y), new Vector2(70f, 48f), () => Step(1));
        foreach (Button b in new[] { prev, value, next })
        {
            AddHoverSound(b);
            TextMeshProUGUI t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) t.richText = false; // '<' '>'가 태그로 읽히지 않게
        }

        HidePins(prev);
        HidePins(next);
        TextMeshProUGUI valueLabel = value.GetComponentInChildren<TextMeshProUGUI>(true);
        if (valueLabel != null)
        {
            valueLabel.fontSize = 24f;
            valueLabel.characterSpacing = 2f;
        }

        refreshers.Add(() =>
        {
            int i = Mathf.Clamp(getIndex(), 0, options.Length - 1);
            if (valueLabel != null) valueLabel.text = options.Length > 0 ? options[i] : "";
            bool on = enabledWhen == null || enabledWhen();
            prev.interactable = on;
            value.interactable = on;
            next.interactable = on;
            SetDim(labelText, on);
            float dim = on ? 1f : 0.35f;
            foreach (Button b in new[] { prev, value, next })
            {
                MenuButtonStyle s = b.GetComponent<MenuButtonStyle>();
                if (s != null) s.dim = dim;
            }
        });
    }

    private void AddButtonRow(RectTransform root, string label, string buttonText, Action onClick, Func<bool> enabledWhen = null)
    {
        float y = NextRowY();
        TextMeshProUGUI labelText = AddRowLabel(root, label, y);
        Button b = MenuUIUtility.CreateMenuButton(root, buttonText, font, new Vector2(ControlX + 20f, y), new Vector2(330f, 48f), () =>
        {
            if (enabledWhen == null || enabledWhen()) onClick?.Invoke();
        });
        AddHoverSound(b);
        TextMeshProUGUI t = b.GetComponentInChildren<TextMeshProUGUI>(true);
        if (t != null) t.fontSize = 24f;

        refreshers.Add(() =>
        {
            bool on = enabledWhen == null || enabledWhen();
            b.interactable = on;
            SetDim(labelText, on);
            MenuButtonStyle s = b.GetComponent<MenuButtonStyle>();
            if (s != null) s.dim = on ? 1f : 0.35f;
        });
    }

    /// <summary>탭 아래쪽 안내 문구. dynamicText가 있으면 새로 그릴 때마다 바꿈.</summary>
    private void AddNote(RectTransform root, string text, int gapRows, Func<string> dynamicText = null)
    {
        float y = RowTop - RowStep * (rowIndex + gapRows) + 10f;
        TextMeshProUGUI note = MenuUIUtility.CreateLabel(root, text, font, new Vector2(0f, y), new Vector2(PanelWidth - 200f, 40f), 19f,
            TextAlignmentOptions.Center, MenuSkin.TextDim);
        if (dynamicText != null) refreshers.Add(() => note.text = dynamicText());
    }

    private static void SetDim(TextMeshProUGUI text, bool on)
    {
        if (text == null) return;
        Color c = MenuSkin.Text;
        c.a = on ? 1f : 0.35f;
        text.color = c;
    }

    private static void HidePins(Button button)
    {
        MenuButtonStyle s = button.GetComponent<MenuButtonStyle>();
        if (s == null) return;
        if (s.leftPin != null) s.leftPin.gameObject.SetActive(false);
        if (s.rightPin != null) s.rightPin.gameObject.SetActive(false);
        s.leftPin = null;
        s.rightPin = null;
    }

    private static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";

    private static void AddHoverSound(Button button)
    {
        if (button != null && button.GetComponent<MenuHoverSound>() == null)
        {
            button.gameObject.AddComponent<MenuHoverSound>();
        }
    }
}

/// <summary>설정 패널이 사라질 때 이벤트 구독을 풀고, 다음 프레임 갱신을 돌려 주는 작은 도우미.</summary>
public sealed class SettingsPanelLifetime : MonoBehaviour
{
    private SettingsPanelUI owner;

    public void Bind(SettingsPanelUI ui) => owner = ui;

    private void Update() => owner?.Tick();

    private void OnEnable() => owner?.Refresh();

    private void OnDestroy() => owner?.Unbind();
}
