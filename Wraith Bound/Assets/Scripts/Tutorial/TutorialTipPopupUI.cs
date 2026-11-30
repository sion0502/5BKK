using System;
using TMPro;
using UnityEngine;

/// <summary>
/// 화면 중앙 상황형 팁 팝업. 표시 중에는 시간을 멈추고(timeScale=0) 입력을 잠그며,
/// Space / ESC / 클릭으로 닫습니다. 떠 있는 동안 ESC는 일시정지 메뉴가 아니라 팝업 닫기(PauseMenuSuppressor).
/// </summary>
public class TutorialTipPopupUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private CanvasGroup rootGroup;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text messageText;
    [SerializeField] private TMP_Text continueText;

    [Header("Timing")]
    [Tooltip("뜨자마자 실수로 닫히지 않도록 입력을 무시하는 시간(실시간 초)")]
    [SerializeField] private float inputDelay = 0.4f;
    [SerializeField] private float fadeSpeed = 6f;

    private TutorialInputBlocker inputBlocker;
    private Action onClosed;
    private float shownAt;
    private bool isClosing;
    private int unblockFrame = -1;
    private bool suppressingPauseMenu;

    private const string ContinueText = "Space · ESC · 클릭으로 계속";
    private const string LegacyContinueText = "Space · Enter · 클릭으로 계속"; // 프리팹에 저장된 예전 문구

    public bool IsShowing { get; private set; }

    // VR이면 이 팝업(화면 UI) 대신 VRTutorialPopup(컨트롤러 그림+파란 버튼 표시+[확인])을 보여 줌 — 멈춤·잠금·닫기 입력은 여기서 그대로
    private bool vrMode;

    void Awake()
    {
        ApplyFallbackFont();

        if (rootGroup != null)
        {
            rootGroup.alpha = 0f;
            rootGroup.blocksRaycasts = false;
        }
    }

    public void Show(TutorialTip tip, TutorialInputBlocker blocker, Action closed)
    {
        Show(tip, blocker, closed, null, null);
    }

    /// <param name="vrEntry">VR에서 보여 줄 내용 (null이면 VRTutorialContent.ForTip(tip))</param>
    /// <param name="vrSkip">VR 팝업의 [튜토리얼 건너뛰기] 버튼 (null이면 버튼 없음)</param>
    public void Show(TutorialTip tip, TutorialInputBlocker blocker, Action closed, VRTutorialEntry vrEntry, Action vrSkip)
    {
        if (IsShowing)
        {
            return;
        }

        vrMode = VRTutorialContent.IsVR;
        if (vrMode)
        {
            VRTutorialPopup.Show(vrEntry ?? VRTutorialContent.ForTip(tip), Close, vrSkip);
        }

        if (titleText != null)
        {
            titleText.text = tip.title;
        }

        if (messageText != null)
        {
            messageText.text = tip.message;
        }

        if (continueText != null && (string.IsNullOrEmpty(continueText.text) || continueText.text == LegacyContinueText))
        {
            continueText.text = ContinueText;
        }

        // 바로 전 팁을 닫은 직후(입력 잠금 해제가 다음 프레임으로 미뤄진 사이)에 새 팁이 뜨면,
        // 예전 잠금을 풀지 않은 채 덮어써서 플레이어가 영영 못 움직였음
        // (예: 프롤로그에서 잠긴 문 팁을 닫자마자 캠코더 팁이 뜸 — 둘은 서로 다른 잠금 객체를 씀).
        if (unblockFrame >= 0)
        {
            unblockFrame = -1;
            if (inputBlocker != null && inputBlocker != blocker)
            {
                inputBlocker.Unblock(); // 다른 잠금이면 지금 풀고 새 잠금으로 다시 잠금
            }
            // 같은 잠금이면 아직 잠겨 있으니 그대로 이어서 씀 (Block은 이미 잠긴 상태면 아무것도 안 함)
        }

        inputBlocker = blocker;
        onClosed = closed;
        shownAt = Time.unscaledTime;
        isClosing = false;
        IsShowing = true;

        // 팝업 중 ESC는 일시정지 메뉴가 아니라 팝업 닫기 (이미 메뉴가 열려 있으면 = 커서 보임, 메뉴에 맡김)
        if (!suppressingPauseMenu && !Cursor.visible)
        {
            PauseMenuSuppressor.Suppress();
            suppressingPauseMenu = true;
        }

        inputBlocker?.Block();
        Time.timeScale = 0f;

        // 팁은 커서 없이 동작. 이후 커서가 보이면 일시정지 메뉴가 열린 것으로 판단합니다.
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    /// <summary>튜토리얼 건너뛰기 등으로 즉시 닫을 때 사용합니다.</summary>
    public void ForceClose()
    {
        if (!IsShowing)
        {
            return;
        }

        Close();
    }

    void Update()
    {
        if (rootGroup != null)
        {
            float target = IsShowing && !isClosing && !vrMode ? 1f : 0f;
            rootGroup.alpha = Mathf.MoveTowards(rootGroup.alpha, target, Time.unscaledDeltaTime * fadeSpeed);
        }

        // 닫은 다음 프레임에 입력 잠금을 풀어, 닫기 클릭이 손전등 토글 등으로 새지 않게 함
        if (unblockFrame >= 0 && Time.frameCount > unblockFrame)
        {
            unblockFrame = -1;
            inputBlocker?.Unblock();
        }

        if (!IsShowing)
        {
            return;
        }

        // 일시정지 메뉴가 커서를 띄운 상태면 팁 입력은 무시 (메뉴 버튼 클릭이 팁을 닫지 않도록)
        if (Cursor.visible)
        {
            return;
        }

        // 일시정지 메뉴에서 '계속하기'를 누르면 timeScale이 1로 돌아오므로 다시 멈춤
        if (Time.timeScale != 0f)
        {
            Time.timeScale = 0f;
        }

        if (Time.unscaledTime - shownAt < inputDelay)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Space)
            || GameInput.PausePressed(KeyCode.Escape)
            || Input.GetMouseButtonDown(0)
            || (GameInput.ConfirmPressed && !Input.GetKeyDown(KeyCode.Return)))
        {
            Close();
        }
    }

    private void Close()
    {
        if (!IsShowing)
        {
            return; // [확인] 버튼과 확인 입력이 같은 프레임에 둘 다 오면 한 번만
        }

        if (vrMode)
        {
            VRTutorialPopup.Hide();
        }

        IsShowing = false;
        isClosing = true;
        Time.timeScale = 1f;
        unblockFrame = Time.frameCount;
        ReleasePauseMenu(); // 이번 프레임까지는 계속 막힘 — 닫은 ESC로 메뉴가 열리지 않음

        Action callback = onClosed;
        onClosed = null;
        callback?.Invoke();
    }

    void OnDisable()
    {
        if (IsShowing)
        {
            IsShowing = false;
            Time.timeScale = 1f;
            VRTutorialPopup.Hide();
        }

        inputBlocker?.Unblock();
        unblockFrame = -1;
        ReleasePauseMenu();
    }

    private void ReleasePauseMenu()
    {
        if (suppressingPauseMenu)
        {
            suppressingPauseMenu = false;
            PauseMenuSuppressor.Release();
        }
    }

    private void ApplyFallbackFont()
    {
        // 튜토리얼 = Pretendard (2026-11-17 폰트 역할 분리) — 프리팹에 구워진 예전 Pol도 덮어씀
        TMP_FontAsset font = UIFontConfig.UI;
        if (font == null)
        {
            return;
        }

        foreach (TMP_Text text in GetComponentsInChildren<TMP_Text>(true))
        {
            text.font = font;
        }
    }
}
