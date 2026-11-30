using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 튜토리얼 진행 관리.
///  • 기본 진행: 우상단 안내, 직접 해봐야 다음 단계로 (steps 순서대로)
///  • 상황형 팁: 조건이 처음 충족될 때 중앙 팝업 + 시간 정지 (tips, 각 1회)
///  • E 길게 누르기: 튜토리얼 전체 건너뛰기
///  • 한 번 나온 단계·팁은 기록해 두고(PlayerPrefs) 다른 씬에서 다시 띄우지 않음
///    — 프롤로그에서 본 이동·손전등·문·잠긴 문 안내가 본 게임(시연 맵)에서 또 나오지 않게.
///    기록은 '새로운 게임'과 운영자 전체 초기화(F5)에서 지워짐.
/// SceneStarter가 있으면 착지 연출이 끝난 뒤 시작합니다. Tutorial 프리팹을 씬에 놓기만 하면 동작합니다.
/// </summary>
public class TutorialManager : MonoBehaviour
{
    private const string CompletedPrefsKey = "Tutorial.Completed";
    private const string SeenPrefsKey = "Tutorial.Seen";

    private static HashSet<string> seen;
    private TutorialHudPointer hudPointer;

    [Header("Mode")]
    [Tooltip("켜면 매번 표시(시연용). 끄면 한 번 완료·건너뛰기한 뒤로는 표시하지 않습니다.")]
    [SerializeField] private bool showEveryTime = true;
    [Tooltip("SceneStarter가 없는 씬(테스트 씬 등)에서 시작까지 기다리는 시간")]
    [SerializeField] private float startDelayWithoutStarter = 1f;

    [Header("Steps")]
    [SerializeField] private List<TutorialStep> steps = new List<TutorialStep>();
    [SerializeField] private List<TutorialTip> tips = new List<TutorialTip>();
    [Tooltip("비어 있지 않으면 이 단계만 이 순서로 진행 (프롤로그처럼 짧게 — 나머지 단계는 건너뜀). 상황형 팁은 그대로")]
    [SerializeField] private List<TutorialCondition> onlySteps = new List<TutorialCondition>();
    [SerializeField] private string compactFinishMessage = "";

    [Header("Timing")]
    [SerializeField] private float stepCompleteDelay = 0.8f;
    [SerializeField] private float finishMessageDuration = 2.5f;
    [SerializeField] private string finishMessage = "튜토리얼 완료\n어둠 속에서 살아남으세요";

    [Header("Skip")]
    [SerializeField] private float skipHoldDuration = 2f;

    [Header("References")]
    [SerializeField] private TutorialPromptUI promptUI;
    [SerializeField] private TutorialTipPopupUI tipPopup;
    [SerializeField] private TutorialHighlight highlight;

    private TutorialConditions conditions;
    private TutorialInputBlocker inputBlocker;
    private Transform playerTransform;
    private readonly HashSet<int> shownTips = new HashSet<int>();

    // VR (2026-11-30): 단계마다 컨트롤러 그림 팝업(게임 정지) → [확인] → 시야 아래 진행 안내(VRTutorialObjective)
    private bool vrMode;
    private VRTutorialObjective vrObjective;

    private int stepIndex = -1;
    private bool stepsRunning;
    private bool isAdvancing;
    private bool tutorialActive;
    private float skipHoldTimer;

    /// <summary>인스펙터 우클릭 메뉴 / 프리팹 빌더에서 기본 문구로 되돌릴 때 사용.</summary>
    [ContextMenu("기본 단계·팁 문구로 초기화")]
    public void ResetToDefaults()
    {
        steps = TutorialDefaults.CreateSteps();
        tips = TutorialDefaults.CreateTips();
    }

    [ContextMenu("완료 기록 지우기 (PlayerPrefs)")]
    private void ClearCompletedRecord()
    {
        PlayerPrefs.DeleteKey(CompletedPrefsKey);
    }

    /// <summary>튜토리얼 완료·본 기록 삭제 (새로운 게임 / 운영자 전체 초기화 F5에서 부름).</summary>
    public static void ClearSavedProgress()
    {
        PlayerPrefs.DeleteKey(CompletedPrefsKey);
        PlayerPrefs.DeleteKey(SeenPrefsKey);
        seen = null;
    }

    // ───────── 한 번 나온 단계·팁 기록 ─────────

    // 에디터에서 도메인 리로드 없이 다시 플레이해도 저장값(PlayerPrefs)부터 다시 읽게
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSeenCache()
    {
        seen = null;
    }

    private static HashSet<string> Seen
    {
        get
        {
            if (seen == null)
            {
                seen = new HashSet<string>();
                foreach (string token in PlayerPrefs.GetString(SeenPrefsKey, string.Empty).Split(','))
                {
                    if (!string.IsNullOrEmpty(token))
                    {
                        seen.Add(token);
                    }
                }
            }

            return seen;
        }
    }

    private static string StepToken(TutorialCondition condition) => "S" + (int)condition;
    private static string TipToken(TutorialTipTrigger trigger) => "T" + (int)trigger;

    private static void MarkSeen(string token)
    {
        if (Seen.Add(token))
        {
            PlayerPrefs.SetString(SeenPrefsKey, string.Join(",", Seen));
            PlayerPrefs.Save();
        }
    }

    // 다른 씬에서 이미 나온 단계는 빼고, 이미 나온 팁은 '보여줌' 처리
    private void SkipAlreadySeen()
    {
        int before = steps.Count;
        steps.RemoveAll(step => step != null && Seen.Contains(StepToken(step.condition)));

        for (int i = 0; i < tips.Count; i++)
        {
            if (tips[i] != null && Seen.Contains(TipToken(tips[i].trigger)))
            {
                shownTips.Add(i);
            }
        }

        if (before != steps.Count || shownTips.Count > 0)
        {
            Debug.Log("[Tutorial] 이미 본 안내 제외 — 단계 " + (before - steps.Count) + "개, 팁 " + shownTips.Count + "개");
        }
    }

    void Start()
    {
        if (!showEveryTime && PlayerPrefs.GetInt(CompletedPrefsKey, 0) == 1)
        {
            gameObject.SetActive(false);
            return;
        }

        // 비어 있으면 전부, 아니면 나중에 추가된 기본 단계·팁만 채움 (기존 문구는 유지)
        TutorialDefaultsMerger.MergeMissingSteps(steps);
        TutorialDefaultsMerger.MergeMissingTips(tips);
        ApplyOnlySteps();
        SkipAlreadySeen();
        if (steps.Count == 0 && shownTips.Count >= tips.Count)
        {
            return; // 전부 이미 본 안내 — 띄울 것 없음
        }

        GameObject player = GameObject.FindWithTag("Player");
        if (player == null)
        {
            Debug.LogWarning("[Tutorial] Player 태그 오브젝트가 없어 튜토리얼을 시작하지 않습니다.");
            return;
        }

        playerTransform = player.transform;
        conditions = new TutorialConditions(player);
        inputBlocker = new TutorialInputBlocker(player);

        if (!conditions.IsValid)
        {
            Debug.LogWarning("[Tutorial] 플레이어 컴포넌트(PlayerController/InventoryManager)를 찾지 못했습니다.");
            return;
        }

        SceneStarter starter = FindFirstObjectByType<SceneStarter>();
        if (starter != null && !starter.IsSequenceFinished)
        {
            starter.OnSequenceFinished += HandleIntroFinished;
        }
        else
        {
            StartCoroutine(StartAfterDelay(startDelayWithoutStarter));
        }
    }

    // onlySteps 순서대로 골라냄 (같은 조건이 여러 개면 첫 번째만)
    private void ApplyOnlySteps()
    {
        if (onlySteps == null || onlySteps.Count == 0)
        {
            return;
        }

        var picked = new List<TutorialStep>();
        foreach (TutorialCondition condition in onlySteps)
        {
            TutorialStep step = steps.Find(s => s.condition == condition);
            if (step != null && !picked.Contains(step))
            {
                picked.Add(step);
            }
        }

        steps = picked;
        finishMessage = compactFinishMessage;
    }

    void OnDestroy()
    {
        SceneStarter starter = FindFirstObjectByType<SceneStarter>();
        if (starter != null)
        {
            starter.OnSequenceFinished -= HandleIntroFinished;
        }
    }

    private void HandleIntroFinished()
    {
        BeginTutorial();
    }

    private IEnumerator StartAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        BeginTutorial();
    }

    private void BeginTutorial()
    {
        if (tutorialActive)
        {
            return;
        }

        tutorialActive = true;
        vrMode = VRTutorialContent.IsVR;
        if (vrMode)
        {
            ConvertStepsForVR();
            vrObjective = VRTutorialObjective.Create();
            if (promptUI != null)
            {
                promptUI.Hide();
            }
        }

        stepsRunning = steps.Count > 0;
        if (promptUI != null)
        {
            promptUI.SetSkipVisible(stepsRunning); // 남은 단계가 없으면(팁만) 건너뛰기 안내도 숨김
        }

        if (stepsRunning)
        {
            EnterStep(0);
        }
    }

    // VR에서 의미 없는 단계는 빼고(뒤돌아보기 = 고개, 손전등 선택 = 주우면 바로 손에 듦), 이동 뒤에 스틱 회전 단계를 끼움
    private void ConvertStepsForVR()
    {
        steps.RemoveAll(step => step == null
            || step.condition == TutorialCondition.RearView
            || step.condition == TutorialCondition.SelectFlashlight);

        int move = steps.FindIndex(step => step.condition == TutorialCondition.Move);
        bool hasTurn = steps.Exists(step => step.condition == TutorialCondition.VRTurn);
        if (move >= 0 && !hasTurn && !Seen.Contains(StepToken(TutorialCondition.VRTurn)))
        {
            steps.Insert(move + 1, new TutorialStep(TutorialCondition.VRTurn, "", "", 90f));
        }

        stepsRunning = steps.Count > 0;
    }

    void Update()
    {
        if (!tutorialActive)
        {
            return;
        }

        bool tipShowing = tipPopup != null && tipPopup.IsShowing;

        // 팁이 없는데 시간이 멈춰 있으면 일시정지 메뉴가 열린 상태 → 아무것도 하지 않음
        if (!tipShowing && Time.timeScale == 0f)
        {
            return;
        }

        if (HandleSkipInput())
        {
            return;
        }

        if (tipShowing)
        {
            return;
        }

        if (TryShowTip())
        {
            return;
        }

        UpdateCurrentStep();
    }

    // ───────── 기본 진행 ─────────

    private void EnterStep(int index)
    {
        stepIndex = index;
        TutorialStep step = steps[index];
        MarkSeen(StepToken(step.condition));

        conditions.BeginStep(step);
        if (vrMode)
        {
            EnterStepVR(step, index);
        }
        else if (promptUI != null)
        {
            promptUI.ShowStep(step, index, steps.Count);
        }

        // 체력·스태미나 HUD 가리키기 (2026-11-19)
        if (hudPointer == null)
        {
            hudPointer = gameObject.AddComponent<TutorialHudPointer>();
        }

        if (vrMode)
        {
            hudPointer.Hide(); // VR엔 화면 HUD가 없음 — 체력·기력은 왼손목 팔찌
        }
        else if (step.condition == TutorialCondition.StatusInfo)
        {
            hudPointer.Show((TutorialHudPointer.Health, "체력"), (TutorialHudPointer.Stamina, "스태미나"));
        }
        else if (step.condition == TutorialCondition.Sprint)
        {
            hudPointer.Show((TutorialHudPointer.Stamina, "스태미나"));
        }
        else
        {
            hudPointer.Hide();
        }

        if (highlight != null)
        {
            if (step.highlightTarget && step.condition == TutorialCondition.OpenCabinet)
            {
                highlight.ShowThroughWalls = true; // 벽 너머에서도 보이게 (2026-11-19)
                highlight.Begin(conditions.FindNearestClosedCabinet());
            }
            else if (step.highlightTarget)
            {
                highlight.ShowThroughWalls = false;
                highlight.Begin(conditions.FlashlightItem, playerTransform);
            }
            else
            {
                highlight.End();
            }
        }
    }

    private void EnterStepVR(TutorialStep step, int index)
    {
        VRTutorialEntry entry = VRTutorialContent.ForStep(step.condition)
            ?? new VRTutorialEntry(step.keyLabel, step.message, step.message, VRButtons.None);
        int total = steps.Count;
        if (vrObjective != null)
        {
            vrObjective.Hide();
        }

        if (tipPopup == null)
        {
            vrObjective?.ShowStep(entry, index, total);
            return;
        }

        tipPopup.Show(new TutorialTip(default, entry.title, entry.message), inputBlocker,
            () =>
            {
                if (vrObjective != null && stepsRunning && stepIndex == index)
                {
                    vrObjective.ShowStep(entry, index, total);
                }
            },
            entry, SkipTutorial);
    }

    private void UpdateCurrentStep()
    {
        if (!stepsRunning || isAdvancing || stepIndex < 0 || stepIndex >= steps.Count)
        {
            return;
        }

        if (conditions.EvaluateStep(steps[stepIndex]) >= 1f)
        {
            StartCoroutine(CompleteStepRoutine());
        }
    }

    private IEnumerator CompleteStepRoutine()
    {
        isAdvancing = true;

        if (vrMode)
        {
            vrObjective?.MarkComplete();
        }
        else if (promptUI != null)
        {
            promptUI.MarkComplete();
        }

        if (highlight != null && steps[stepIndex].highlightTarget)
        {
            highlight.End();
        }

        yield return new WaitForSecondsRealtime(stepCompleteDelay);

        // 팁이 떠 있는 동안에는 다음 단계로 넘어가지 않음
        while (tipPopup != null && tipPopup.IsShowing)
        {
            yield return null;
        }

        isAdvancing = false;

        int next = stepIndex + 1;
        if (next < steps.Count)
        {
            EnterStep(next);
        }
        else
        {
            StartCoroutine(FinishStepsRoutine());
        }
    }

    private IEnumerator FinishStepsRoutine()
    {
        stepsRunning = false;
        if (hudPointer != null)
        {
            hudPointer.Hide();
        }

        MarkCompleted();

        bool hasFinishMessage = !string.IsNullOrEmpty(finishMessage); // 짧은 모드(onlySteps)는 완료 문구 없이 바로 닫음
        if (vrMode)
        {
            if (hasFinishMessage)
            {
                vrObjective?.ShowFinished(finishMessage.Replace("\n", " "));
            }
        }
        else if (promptUI != null && hasFinishMessage)
        {
            promptUI.ShowFinished(finishMessage);
        }

        yield return new WaitForSecondsRealtime(hasFinishMessage ? finishMessageDuration : stepCompleteDelay);

        if (vrMode)
        {
            vrObjective?.Hide();
        }
        else if (promptUI != null)
        {
            promptUI.Hide();
        }

        // 상황형 팁은 기본 진행이 끝난 뒤에도 남은 것이 있으면 계속 감시
        if (shownTips.Count >= tips.Count)
        {
            tutorialActive = false;
        }
    }

    // ───────── 상황형 팁 ─────────

    private bool TryShowTip()
    {
        if (tipPopup == null)
        {
            return false;
        }

        for (int i = 0; i < tips.Count; i++)
        {
            if (shownTips.Contains(i) || !conditions.IsTipTriggered(tips[i].trigger))
            {
                continue;
            }

            shownTips.Add(i);
            MarkSeen(TipToken(tips[i].trigger));
            tipPopup.Show(tips[i], inputBlocker, HandleTipClosed);
            return true;
        }

        return false;
    }

    private void HandleTipClosed()
    {
        if (!stepsRunning && shownTips.Count >= tips.Count)
        {
            tutorialActive = false;
        }
    }

    // ───────── 건너뛰기 ─────────

    /// <returns>건너뛰기가 실행되면 true</returns>
    private bool HandleSkipInput()
    {
        if (!stepsRunning || vrMode)
        {
            return false; // VR: 그립을 쥔 채 물건을 들고 있으면 잘못 건너뛰어짐 → 단계 팝업의 [튜토리얼 건너뛰기] 버튼으로
        }

        if (GameInput.InteractHeld)
        {
            skipHoldTimer += Time.unscaledDeltaTime;
        }
        else
        {
            skipHoldTimer = 0f;
        }

        if (promptUI != null)
        {
            promptUI.SetSkipProgress(skipHoldDuration > 0f ? skipHoldTimer / skipHoldDuration : 1f);
        }

        if (skipHoldTimer < skipHoldDuration)
        {
            return false;
        }

        SkipTutorial();
        return true;
    }

    public void SkipTutorial()
    {
        StopAllCoroutines();

        tutorialActive = false;
        stepsRunning = false;
        isAdvancing = false;
        skipHoldTimer = 0f;

        if (tipPopup != null)
        {
            tipPopup.ForceClose();
        }

        if (highlight != null)
        {
            highlight.End();
        }

        if (hudPointer != null)
        {
            hudPointer.Hide();
        }

        vrObjective?.Hide();

        if (promptUI != null)
        {
            promptUI.SetSkipProgress(0f);
            promptUI.Hide();
        }

        MarkCompleted();
        Debug.Log("[Tutorial] 튜토리얼을 건너뛰었습니다.");
    }

    private static void MarkCompleted()
    {
        PlayerPrefs.SetInt(CompletedPrefsKey, 1);
        PlayerPrefs.Save();
    }
}
