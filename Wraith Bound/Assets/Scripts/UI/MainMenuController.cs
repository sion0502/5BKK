using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>
/// 메인 메뉴. 진행 기록(GameProgress) 유무에 따라 두 가지로 동작합니다.
///
/// [첫 플레이] 진행 기록 없음
///  - Intro 씬(폐병원 외부)을 배경으로 Additive 로드 — 컷씬은 자동 재생하지 않고 대기
///  - 메뉴를 누를 때마다 카메라가 병원 곳곳의 다른 시점으로 날아감 (MainMenuViews)
///  - 새로운 게임: 병원 입구로 이동 → 암전 → 이미 로드된 인트로 컷씬을 그 자리에서 재생 (로딩 없음)
///
/// [이어서 하기 가능] 진행 기록 있음 (허브에 한 번이라도 도착) — 2026-11-19부터 배경은 똑같이 병원 바깥(인트로)
///  - 이어서 하기: 카메라가 '이어서 하기' 시점으로 날아가며 화면 가장자리부터 까맣게 → 인트로를 내리고 허브를 Additive 로드 →
///    가운데부터 열리며 플레이어 눈 시점의 허브가 보이고 확인 없이 바로 플레이 (EdgeFadeOverlay)
///  - 새로운 게임: 확인 후 진행 기록을 지우고 그 자리에서 인트로 컷씬 재생
///  - 인트로 씬이 빌드에 없으면 예전처럼 허브 배경 메뉴(Returning)
///
/// [플레이 방식 선택] (2026-11-29) 실행 후 처음 메뉴가 뜰 때 '일반 / VR' 선택 화면(PlayModeSelectUI)을 먼저 띄움
///  - VR을 고르면 VRSession이 헤드셋을 켜고 VRMenuRig가 메뉴를 헤드셋 눈앞 판으로 보여 줌 (레이저+트리거로 누름)
///  - '다음부터 묻지 않기'면 저장된 방식으로 바로 (VR인데 헤드셋이 없으면 선택 화면을 다시 띄움)
///  - 게임에서 메인 메뉴로 돌아오면 다시 묻지 않음 (한 번 실행에 한 번)
/// </summary>
public class MainMenuController : MonoBehaviour
{
    private const string HubSceneName = "Hub";
    private const string DefaultTitleFontPath =
        "Assets/TextMesh Pro/Fonts/Title/ZiKuXingQiuFeiYangTi-2 SDF.asset";
    private const string SourceTitleFontPath =
        "Assets/TextMesh Pro/Fonts/Title/ZiKuXingQiuFeiYangTi-2.ttf";
    private const string ResourcesTitleFontPath = "Fonts/Title/ZiKuXingQiuFeiYangTi-2";
    private const string TitleCharacters = "鬼行";

    private enum MenuMode
    {
        FirstPlay,
        Returning,
    }

    [Header("Scene")]
    [SerializeField] private string hubSceneName = HubSceneName;
    [Tooltip("새로운 게임에서 재생할 인트로 컷씬 씬. 첫 플레이 메뉴의 배경으로도 씀")]
    [SerializeField] private string introSceneName = "Intro";
    [SerializeField] private float introFadeDuration = 1.2f;

    [Header("References")]
    [SerializeField] private Camera menuCamera;
    [SerializeField] private Volume menuBlurVolume;

    [Header("UI")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private TMP_FontAsset titleFont;
    [SerializeField] private int canvasSortOrder = 200;

    [Header("Transition")]
    [SerializeField] private float menuFadeDuration = 0.45f;
    [SerializeField] private float blurFadeDuration = 0.9f;
    [SerializeField] private float startupFadeDuration = 1.0f;
    [SerializeField] private float buttonWidth = 320f;
    [SerializeField] private float buttonHeight = 64f;
    [SerializeField] private float buttonSpacing = 20f;

    [Header("First Play (병원 배경 메뉴)")]
    [Tooltip("테스트용: 진행 기록이 있어도 첫 플레이 메뉴로 띄움")]
    [SerializeField] private bool forceFirstPlayMenu;
    [Tooltip("첫 플레이 메뉴에서 버튼 열의 가로 위치 (0 = 가운데). 배경이 가려지지 않게 왼쪽으로 뺌")]
    [SerializeField] private float firstPlayButtonsX = -620f;
    [Tooltip("첫 플레이 메뉴의 배경 블러 세기 (0이면 끔 — 배경을 또렷하게 보여 줌)")]
    [SerializeField, Range(0f, 1f)] private float firstPlayBlurWeight;
    [SerializeField] private float minCameraMoveDuration = 1.1f;
    [SerializeField] private float maxCameraMoveDuration = 2.8f;
    [Tooltip("이 거리(m) 이상이면 maxCameraMoveDuration으로 이동")]
    [SerializeField] private float longMoveDistance = 90f;
    [Tooltip("이동 중 위로 솟는 높이 = 거리 × 이 값 (나무·건물 위로 넘어가는 크레인 샷)")]
    [SerializeField] private float arcHeightPerMeter = 0.12f;
    [SerializeField] private float maxArcHeight = 12f;
    [Tooltip("가만히 있을 때 손에 든 카메라처럼 살짝 흔들리는 정도")]
    [SerializeField] private float idleSway = 1f;

    private MenuMode mode;
    private Canvas menuCanvas;
    private CanvasGroup menuCanvasGroup;
    private CanvasGroup mainButtonsGroup;
    private CanvasGroup settingsGroup;
    private CanvasGroup dialogGroup;
    private TextMeshProUGUI dialogMessage;
    private Button dialogYesButton;
    private Button dialogNoButton;
    private SettingsPanelUI settingsPanelUI;
    private PlayModeSelectUI playModeSelect;
    private bool choosingPlayMode;
    private TextMeshProUGUI titleText;
    private Image titleDivider;

    /// <summary>이번 실행에서 플레이 방식을 이미 정했는지 (게임 → 메인 메뉴로 돌아오면 다시 묻지 않음).</summary>
    private static bool playModeDecided;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => playModeDecided = false;
    private readonly Dictionary<CanvasGroup, Coroutine> fadeRoutines = new Dictionary<CanvasGroup, Coroutine>();

    private bool isReady;
    private bool isTransitioning;
    private bool isGameplayStarted;
    private bool panelOpen;

    // Returning 모드 (허브 배경)
    private GameObject hubPlayer;
    private Camera hubPlayerCamera;
    private AudioListener hubAudioListener;
    private AudioListener menuAudioListener;
    private CharacterController hubCharacterController;
    private readonly List<Behaviour> disabledHubBehaviours = new List<Behaviour>();

    // FirstPlay 모드 (인트로 배경)
    private Camera viewCamera;
    private CutsceneDirector introCutscene;
    private CutsceneBlackScreen introBlackScreen;
    private readonly Dictionary<MainMenuViews.Id, Pose> views = new Dictionary<MainMenuViews.Id, Pose>();
    private Vector3 basePosition;
    private Quaternion baseRotation = Quaternion.identity;
    private Coroutine moveRoutine;
    private bool swayActive;

    private CutsceneBlackScreen startupBlack;
    private bool hasSave;

    void Start()
    {
        // 진행 기록이 있어도 처음엔 병원 바깥 배경 (2026-11-19 사용자 요청) — 이어서 하기를 누르면 허브로 넘어감
        hasSave = GameProgress.HasSave && !forceFirstPlayMenu;
        mode = MenuMode.FirstPlay;
        if (!Application.CanStreamedLevelBeLoaded(introSceneName))
        {
            Debug.LogWarning($"[MainMenuController] '{introSceneName}' 씬이 빌드 세팅에 없어 허브 배경 메뉴로 띄웁니다.");
            mode = MenuMode.Returning;
        }

        menuAudioListener = menuCamera != null ? menuCamera.GetComponent<AudioListener>() : null;
        BuildMenuUI();
        SetGroupVisible(menuCanvasGroup, true);
        menuCanvasGroup.interactable = false; // 배경 준비가 끝나면 켬
        BeginPlayModeDecision();

        startupBlack = CutsceneBlackScreen.CreateRuntime(canvasSortOrder + 100, 1f);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        MenuMusic.Begin(); // 새로운 게임·이어서 하기를 누르기 전까지 메뉴 BGM

        StartCoroutine(mode == MenuMode.FirstPlay ? InitializeFirstPlayRoutine() : InitializeReturningRoutine());
    }

    void Update()
    {
        if (!isReady || isTransitioning || isGameplayStarted)
        {
            return;
        }

        // ESC 또는 VR 왼손 메뉴 버튼
        if (panelOpen && GameInput.PausePressed(KeyCode.Escape))
        {
            ClosePanels();
        }
    }

    void LateUpdate()
    {
        if (!swayActive || viewCamera == null)
        {
            return;
        }

        // 기준 자세 위에 아주 느린 흔들림을 얹음 (이동 중에도 계속 얹어서 끊김 없음)
        float t = Time.unscaledTime;
        float sway = VRSession.IsOn ? 0f : idleSway; // VR에선 머리가 직접 움직이므로 손떨림 흔들림은 멀미만 남 — 끔
        Vector3 offset = new Vector3(Mathf.Sin(t * 0.31f) * 0.05f, Mathf.Sin(t * 0.23f + 1f) * 0.03f, 0f) * sway;
        Quaternion wobble = Quaternion.Euler(Mathf.Sin(t * 0.27f) * 0.5f * sway, Mathf.Sin(t * 0.19f + 2f) * 0.8f * sway, 0f);
        viewCamera.transform.SetPositionAndRotation(basePosition + baseRotation * offset, baseRotation * wobble);
    }

    void OnDestroy()
    {
        CutsceneDirector.HoldAutoPlay = false;
        HubArrival.MenuBackdrop = false;
    }

    // ───────────────────────── 버튼 ─────────────────────────

    public void OnNewGameClicked()
    {
        if (!CanAcceptInput())
        {
            return;
        }

        if (mode == MenuMode.FirstPlay)
        {
            if (hasSave)
            {
                MoveCameraTo(MainMenuViews.Id.NewGame);
                ShowDialog(
                    "새로운 게임을 시작하면\n지금까지의 진행 기록이 사라집니다.\n계속할까요?",
                    "시작", () =>
                    {
                        SetGroupVisible(dialogGroup, false);
                        panelOpen = false;
                        MenuMusic.Stop();
                        StartCoroutine(StartIntroInPlaceRoutine());
                    },
                    "취소", ClosePanels);
                return;
            }

            MenuMusic.Stop();
            StartCoroutine(StartIntroInPlaceRoutine());
            return;
        }

        ShowDialog(
            "새로운 게임을 시작하면\n지금까지의 진행 기록이 사라집니다.\n계속할까요?",
            "시작", () =>
            {
                MenuMusic.Stop();
                GameProgress.Clear();
                StartCoroutine(LoadIntroSceneRoutine());
            },
            "취소", ClosePanels);
    }

    public void OnContinueClicked()
    {
        if (!CanAcceptInput())
        {
            return;
        }

        if (mode == MenuMode.FirstPlay)
        {
            if (hasSave)
            {
                StartCoroutine(ContinueFromIntroRoutine());
                return;
            }

            MoveCameraTo(MainMenuViews.Id.Continue);
            ShowDialog("아직 저장된 기록이 없습니다.", "확인", ClosePanels, null, null);
            return;
        }

        MenuMusic.Stop();
        StartCoroutine(StartGameRoutine());
    }

    public void OnSettingsClicked()
    {
        if (!CanAcceptInput())
        {
            return;
        }

        if (mode == MenuMode.FirstPlay)
        {
            MoveCameraTo(MainMenuViews.Id.Settings);
        }

        if (settingsPanelUI != null)
        {
            settingsPanelUI.Refresh();
        }
        OpenPanel(settingsGroup);
    }

    public void OnQuitClicked()
    {
        if (!CanAcceptInput())
        {
            return;
        }

        if (mode == MenuMode.FirstPlay)
        {
            MoveCameraTo(MainMenuViews.Id.Quit);
        }

        ShowDialog("게임을 종료할까요?", "종료", QuitGame, "취소", ClosePanels);
    }

    /// <summary>예전 이름 호환 (씬·이벤트에서 StartGame을 부르던 곳).</summary>
    public void StartGame()
    {
        if (mode == MenuMode.Returning)
        {
            OnContinueClicked();
        }
        else
        {
            OnNewGameClicked();
        }
    }

    public void QuitGame()
    {
        GameSettings.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private bool CanAcceptInput()
    {
        return isReady && !isTransitioning && !isGameplayStarted && !choosingPlayMode;
    }

    // ───────────────────────── 플레이 방식 (일반 / VR) ─────────────────────────

    private void BeginPlayModeDecision()
    {
        if (playModeDecided || VRSession.IsOn)
        {
            playModeDecided = true;
            return;
        }

        if (GameSettings.AskPlayModeOnStart)
        {
            ShowPlayModeSelect("");
            return;
        }

        if (GameSettings.PlayMode == PlayMode.VR)
        {
            // 묻지 않기 + VR: 바로 켜 보고, 헤드셋이 없으면 선택 화면
            ShowPlayModeSelect("헤드셋에 연결하는 중…");
            playModeSelect.SetBusy(true);
            VRSession.Begin(ok =>
            {
                playModeSelect.SetBusy(false);
                if (ok) FinishPlayModeDecision();
                else playModeSelect.SetStatus(VRSession.LastError, true);
            });
            return;
        }

        playModeDecided = true;
    }

    private void ShowPlayModeSelect(string status)
    {
        choosingPlayMode = true;
        if (!string.IsNullOrEmpty(status)) playModeSelect.SetStatus(status);
        SetGroupVisible(mainButtonsGroup, false);
        SetTitleVisible(false);
        SetGroupVisible(playModeSelect.Group, true);
    }

    private void OnPlayModeChosen(PlayMode mode, bool remember)
    {
        GameSettings.AskPlayModeOnStart = !remember;

        if (mode == PlayMode.Desktop)
        {
            VRSession.End();
            GameSettings.PlayMode = PlayMode.Desktop;
            GameSettings.Save();
            FinishPlayModeDecision();
            return;
        }

        playModeSelect.SetBusy(true);
        playModeSelect.SetStatus("헤드셋에 연결하는 중…");
        VRSession.Begin(ok =>
        {
            playModeSelect.SetBusy(false);
            if (!ok)
            {
                playModeSelect.SetStatus(VRSession.LastError, true);
                return;
            }

            GameSettings.PlayMode = PlayMode.VR;
            GameSettings.Save();
            FinishPlayModeDecision();
        });
    }

    private void FinishPlayModeDecision()
    {
        playModeDecided = true;
        choosingPlayMode = false;
        FadeGroup(playModeSelect.Group, 0f, menuFadeDuration * 0.6f);
        FadeGroup(mainButtonsGroup, 1f, menuFadeDuration);
        SetTitleVisible(true);
    }

    // ───────────────────────── 첫 플레이: 인트로 배경 ─────────────────────────

    private IEnumerator InitializeFirstPlayRoutine()
    {
        CutsceneDirector.HoldAutoPlay = true;

        AsyncOperation loadOperation = SceneManager.LoadSceneAsync(introSceneName, LoadSceneMode.Additive);
        if (loadOperation == null)
        {
            Debug.LogError("[MainMenuController] Intro 씬을 Additive로 로드하지 못했습니다.");
            yield break;
        }

        while (!loadOperation.isDone)
        {
            yield return null;
        }

        Scene introScene = SceneManager.GetSceneByName(introSceneName);
        if (!introScene.IsValid() || !introScene.isLoaded)
        {
            Debug.LogError("[MainMenuController] Intro scene is not loaded.");
            yield break;
        }

        SceneManager.SetActiveScene(introScene); // 안개·환경광은 활성 씬 설정을 따름
        SuppressEventSystems(introScene);

        introCutscene = FindInScene<CutsceneDirector>(introScene);
        introBlackScreen = FindInScene<CutsceneBlackScreen>(introScene);
        viewCamera = FindIntroCamera(introScene);

        // 인트로 검은 화면은 시작 알파 1 — 메뉴 동안엔 걷어 둠 (새로운 게임에서 다시 덮음)
        if (introBlackScreen != null)
        {
            introBlackScreen.Alpha = 0f;
        }

        if (viewCamera == null)
        {
            // 인트로 카메라를 못 찾으면 메뉴 카메라를 인트로 맵 위에서 씀
            viewCamera = menuCamera;
        }
        else
        {
            if (menuCamera != null)
            {
                menuCamera.enabled = false;
            }

            if (menuAudioListener != null)
            {
                menuAudioListener.enabled = false;
            }
        }

        ApplyMenuBlur(firstPlayBlurWeight);
        ResolveViews();

        Pose home = views[MainMenuViews.Id.Home];
        basePosition = home.position;
        baseRotation = home.rotation;
        viewCamera.transform.SetPositionAndRotation(basePosition, baseRotation);
        swayActive = true;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        yield return FinishStartupRoutine();
    }

    private IEnumerator StartIntroInPlaceRoutine()
    {
        isTransitioning = true;
        FadeGroup(mainButtonsGroup, 0f, menuFadeDuration);

        if (moveRoutine != null)
        {
            StopCoroutine(moveRoutine); // '홈으로 돌아가기' 이동 중에 눌렀을 수 있음
        }

        moveRoutine = StartCoroutine(MoveCameraRoutine(views[MainMenuViews.Id.NewGame]));
        yield return moveRoutine;

        if (introCutscene == null)
        {
            Debug.LogWarning("[MainMenuController] Intro 씬에서 CutsceneDirector를 찾지 못해 씬을 새로 로드합니다.");
            yield return LoadIntroSceneRoutine();
            yield break;
        }

        // 인트로 자체의 검은 화면(정렬 600)으로 덮음 — 타임라인 0초도 검은 화면이라 그대로 이어짐
        CutsceneBlackScreen black = introBlackScreen != null
            ? introBlackScreen
            : CutsceneBlackScreen.CreateRuntime(canvasSortOrder + 100);
        yield return black.FadeTo(1f, introFadeDuration);

        swayActive = false;
        SetGroupVisible(menuCanvasGroup, false);
        menuCanvas.gameObject.SetActive(false);
        ApplyMenuBlur(0f);

        if (viewCamera != null && viewCamera != menuCamera && menuCamera != null)
        {
            menuCamera.gameObject.SetActive(false);
        }

        GameProgress.Clear();
        CutsceneDirector.HoldAutoPlay = false;
        introCutscene.Play();
        isGameplayStarted = true;
    }

    private IEnumerator LoadIntroSceneRoutine()
    {
        isTransitioning = true;

        if (menuCanvasGroup != null)
        {
            menuCanvasGroup.interactable = false;
            menuCanvasGroup.blocksRaycasts = false;
        }

        CutsceneBlackScreen black = CutsceneBlackScreen.CreateRuntime(canvasSortOrder + 100);
        yield return black.FadeTo(1f, introFadeDuration);

        CutsceneDirector.HoldAutoPlay = false;
        SceneManager.LoadScene(introSceneName);
    }

    private void ResolveViews()
    {
        views.Clear();
        Dictionary<string, Transform> anchors = FindViewAnchors();

        foreach (MainMenuViews.Id id in System.Enum.GetValues(typeof(MainMenuViews.Id)))
        {
            if (anchors.TryGetValue(MainMenuViews.AnchorName(id), out Transform anchor))
            {
                views[id] = new Pose(anchor.position, anchor.rotation);
                continue;
            }

            MainMenuViews.View fallback = MainMenuViews.Default(id);
            views[id] = new Pose(fallback.Position, fallback.Rotation);
        }
    }

    /// <summary>열린 씬들에서 "MenuView_*" 오브젝트를 찾음 (루트 또는 "MenuViews" 루트의 자식).</summary>
    private static Dictionary<string, Transform> FindViewAnchors()
    {
        Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
            {
                continue;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(MainMenuViews.AnchorPrefix))
                {
                    anchors[root.name] = root.transform;
                }

                if (root.name != "MenuViews")
                {
                    continue;
                }

                foreach (Transform child in root.transform)
                {
                    if (child.name.StartsWith(MainMenuViews.AnchorPrefix))
                    {
                        anchors[child.name] = child;
                    }
                }
            }
        }

        return anchors;
    }

    private void MoveCameraTo(MainMenuViews.Id id)
    {
        if (mode != MenuMode.FirstPlay || viewCamera == null || !views.TryGetValue(id, out Pose target))
        {
            return;
        }

        if (moveRoutine != null)
        {
            StopCoroutine(moveRoutine);
        }

        moveRoutine = StartCoroutine(MoveCameraRoutine(target));
    }

    /// <summary>현재 기준 자세에서 목표까지 위로 살짝 솟았다 내려앉는 곡선으로 이동.</summary>
    private IEnumerator MoveCameraRoutine(Pose target)
    {
        if (VRSession.IsOn)
        {
            // VR: 몇 초짜리 곡선 비행은 내 몸이 안 움직이는데 시야만 날아가서 멀미가 심함 — 순간 이동(끊어서 회전과 같은 방식)
            basePosition = target.position;
            baseRotation = target.rotation;
            moveRoutine = null;
            yield break;
        }

        Vector3 startPosition = basePosition;
        Quaternion startRotation = baseRotation;
        float distance = Vector3.Distance(startPosition, target.position);
        float duration = Mathf.Lerp(minCameraMoveDuration, maxCameraMoveDuration,
            longMoveDistance <= 0f ? 1f : Mathf.Clamp01(distance / longMoveDistance));
        float arc = Mathf.Min(distance * arcHeightPerMeter, maxArcHeight);

        float timer = 0f;
        while (timer < duration)
        {
            timer += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(timer / duration);
            float s = t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f; // ease in-out cubic

            basePosition = Vector3.Lerp(startPosition, target.position, s) + Vector3.up * (arc * Mathf.Sin(s * Mathf.PI));
            baseRotation = Quaternion.Slerp(startRotation, target.rotation, s);
            yield return null;
        }

        basePosition = target.position;
        baseRotation = target.rotation;
        moveRoutine = null;
    }

    private static Camera FindIntroCamera(Scene scene)
    {
        Camera fallback = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
            {
                if (cam.CompareTag("MainCamera"))
                {
                    return cam;
                }

                if (fallback == null)
                {
                    fallback = cam;
                }
            }
        }

        return fallback;
    }

    private static T FindInScene<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    // ───────────────────────── 이어서 하기: 허브 배경 ─────────────────────────

    private IEnumerator InitializeReturningRoutine()
    {
        yield return LoadHubBackdropRoutine();
        yield return FinishStartupRoutine();
    }

    /// <summary>
    /// 병원 바깥 메뉴에서 '이어서 하기' (2026-11-19): 카메라가 이어서 하기 시점으로 날아가며 화면 가장자리부터 까맣게 조여 듦 →
    /// 인트로 내리고 허브 로드(메뉴 카메라 = 플레이어 눈, 몸 렌더러 숨김) → 가운데부터 열리며 허브가 보이고 확인 없이 바로 플레이.
    /// </summary>
    private IEnumerator ContinueFromIntroRoutine()
    {
        isTransitioning = true;
        FadeGroup(mainButtonsGroup, 0f, menuFadeDuration);
        if (moveRoutine != null)
        {
            StopCoroutine(moveRoutine);
        }

        // 카메라가 '이어서 하기' 시점으로 날아가는 동안 화면 가장자리부터 까맣게 조여 듦 (2026-11-19 사용자 요청)
        EdgeFadeOverlay edge = EdgeFadeOverlay.Create(canvasSortOrder + 100, transform); // 메뉴 오브젝트 자식 — 인트로를 내려도 안 지워짐
        if (views.TryGetValue(MainMenuViews.Id.Continue, out Pose continueView))
        {
            moveRoutine = StartCoroutine(MoveCameraRoutine(continueView));
        }

        yield return edge.Close(1.6f);
        FadeGroup(menuCanvasGroup, 0f, 0.2f); // 제목·버튼도 숨김 (허브에선 바로 플레이)

        // 인트로 배경 내리기 — 메뉴 카메라로 되돌림
        swayActive = false;
        if (menuCamera != null)
        {
            menuCamera.gameObject.SetActive(true);
            menuCamera.enabled = true;
        }

        if (menuAudioListener != null)
        {
            menuAudioListener.enabled = true;
        }

        Scene intro = SceneManager.GetSceneByName(introSceneName);
        if (intro.IsValid() && intro.isLoaded)
        {
            AsyncOperation unload = SceneManager.UnloadSceneAsync(intro);
            while (unload != null && !unload.isDone)
            {
                yield return null;
            }
        }

        CutsceneDirector.HoldAutoPlay = false;
        introCutscene = null;
        introBlackScreen = null;
        viewCamera = menuCamera;
        ApplyMenuBlur(0f);

        yield return LoadHubBackdropRoutine(); // 메뉴 카메라 = 플레이어 눈 시점 (몸이 안 보이게 뒤에서 미끄러져 들어오지 않음)
        mode = MenuMode.Returning;
        SetHubPlayerRenderersVisible(false); // 혹시 몸이 비치지 않게 — 플레이 시작 때 되돌림

        // '이어서 하시겠습니까?' 확인 없이 바로 시작 (사용자 요청) — 가운데부터 열리며 허브가 보이고 그대로 플레이
        MenuMusic.Stop();
        StartCoroutine(edge.Open(1.4f));
        isTransitioning = false;
        yield return StartGameRoutine();
        SetHubPlayerRenderersVisible(true);
        yield return new WaitForSecondsRealtime(1.5f);
        Destroy(edge.gameObject);
    }

    private readonly List<Renderer> hiddenPlayerRenderers = new List<Renderer>();

    private void SetHubPlayerRenderersVisible(bool visible)
    {
        if (!visible)
        {
            hiddenPlayerRenderers.Clear();
            if (hubPlayer == null)
            {
                return;
            }

            foreach (Renderer r in hubPlayer.GetComponentsInChildren<Renderer>())
            {
                if (r.enabled)
                {
                    r.enabled = false;
                    hiddenPlayerRenderers.Add(r);
                }
            }

            return;
        }

        foreach (Renderer r in hiddenPlayerRenderers)
        {
            if (r != null)
            {
                r.enabled = true;
            }
        }

        hiddenPlayerRenderers.Clear();
    }

    private IEnumerator LoadHubBackdropRoutine()
    {
        HubArrival.MenuBackdrop = true; // 허브 깨어남 연출·독백이 메뉴 위에서 시작되지 않게
        HubArrival.FromPrologue = false;

        AsyncOperation loadOperation = SceneManager.LoadSceneAsync(hubSceneName, LoadSceneMode.Additive);
        if (loadOperation == null)
        {
            Debug.LogError("[MainMenuController] Failed to load Hub scene additively.");
            yield break;
        }

        while (!loadOperation.isDone)
        {
            yield return null;
        }

        Scene hubScene = SceneManager.GetSceneByName(hubSceneName);
        if (!hubScene.IsValid() || !hubScene.isLoaded)
        {
            Debug.LogError("[MainMenuController] Hub scene is not loaded.");
            yield break;
        }

        SceneManager.SetActiveScene(hubScene);
        CacheHubReferences(hubScene);
        AlignMenuCameraToHubView();
        SetHubGameplayEnabled(false);
        SuppressEventSystems(hubScene);
        viewCamera = menuCamera;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private IEnumerator StartGameRoutine()
    {
        isTransitioning = true;

        float menuTimer = 0f;
        while (menuTimer < menuFadeDuration)
        {
            menuTimer += Time.unscaledDeltaTime;
            float t = menuFadeDuration <= 0f ? 1f : Mathf.Clamp01(menuTimer / menuFadeDuration);
            if (menuCanvasGroup != null)
            {
                menuCanvasGroup.alpha = 1f - t;
            }

            yield return null;
        }

        SetGroupVisible(menuCanvasGroup, false);

        if (menuBlurVolume != null)
        {
            float blurTimer = 0f;
            float startWeight = menuBlurVolume.weight;
            while (blurTimer < blurFadeDuration)
            {
                blurTimer += Time.unscaledDeltaTime;
                float t = blurFadeDuration <= 0f ? 1f : Mathf.Clamp01(blurTimer / blurFadeDuration);
                menuBlurVolume.weight = Mathf.Lerp(startWeight, 0f, t);
                yield return null;
            }

            menuBlurVolume.weight = 0f;
            menuBlurVolume.gameObject.SetActive(false);
        }

        if (menuCamera != null)
        {
            menuCamera.enabled = false;
        }

        if (menuAudioListener != null)
        {
            menuAudioListener.enabled = false;
        }

        if (hubPlayerCamera != null)
        {
            hubPlayerCamera.enabled = true;
        }

        if (hubAudioListener != null)
        {
            hubAudioListener.enabled = true;
        }

        SetHubGameplayEnabled(true);
        HubArrival.MenuBackdrop = false; // 여기서부터 허브 진행(독백·재촉) 시작
        GameProgress.MarkHubReached();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        isGameplayStarted = true;
        isTransitioning = false;
    }

    private void CacheHubReferences(Scene hubScene)
    {
        hubPlayer = null;
        hubPlayerCamera = null;
        hubAudioListener = null;
        hubCharacterController = null;

        foreach (GameObject rootObject in hubScene.GetRootGameObjects())
        {
            if (hubPlayer == null && rootObject.CompareTag("Player"))
            {
                hubPlayer = rootObject;
            }
        }

        if (hubPlayer == null)
        {
            GameObject taggedPlayer = GameObject.FindWithTag("Player");
            if (taggedPlayer != null && taggedPlayer.scene.name == hubSceneName)
            {
                hubPlayer = taggedPlayer;
            }
        }

        if (hubPlayer == null)
        {
            Debug.LogWarning("[MainMenuController] Hub player not found.");
            return;
        }

        hubCharacterController = hubPlayer.GetComponent<CharacterController>();
        hubPlayerCamera = hubPlayer.GetComponentInChildren<Camera>(true);
        if (hubPlayerCamera != null)
        {
            hubAudioListener = hubPlayerCamera.GetComponent<AudioListener>();
        }
    }

    private void AlignMenuCameraToHubView()
    {
        if (menuCamera == null || hubPlayerCamera == null)
        {
            return;
        }

        Transform menuCameraTransform = menuCamera.transform;
        Transform hubCameraTransform = hubPlayerCamera.transform;
        menuCameraTransform.SetPositionAndRotation(
            hubCameraTransform.position,
            hubCameraTransform.rotation);
    }

    private void SetHubGameplayEnabled(bool enabled)
    {
        if (hubPlayer == null)
        {
            return;
        }

        if (!enabled)
        {
            disabledHubBehaviours.Clear();

            Behaviour[] behaviours = hubPlayer.GetComponentsInChildren<Behaviour>(true);
            foreach (Behaviour behaviour in behaviours)
            {
                if (behaviour == null || !behaviour.enabled)
                {
                    continue;
                }

                behaviour.enabled = false;
                disabledHubBehaviours.Add(behaviour);
            }

            if (hubCharacterController != null)
            {
                hubCharacterController.enabled = false;
            }

            if (hubPlayerCamera != null)
            {
                hubPlayerCamera.enabled = false;
            }

            if (hubAudioListener != null)
            {
                hubAudioListener.enabled = false;
            }

            return;
        }

        foreach (Behaviour behaviour in disabledHubBehaviours)
        {
            if (behaviour != null)
            {
                behaviour.enabled = true;
            }
        }

        disabledHubBehaviours.Clear();

        if (hubCharacterController != null)
        {
            hubCharacterController.enabled = true;
        }
    }

    // ───────────────────────── 공통 ─────────────────────────

    private IEnumerator FinishStartupRoutine()
    {
        if (startupBlack != null)
        {
            yield return startupBlack.FadeTo(0f, startupFadeDuration);
            Destroy(startupBlack.gameObject);
            startupBlack = null;
        }

        menuCanvasGroup.interactable = true;
        menuCanvasGroup.blocksRaycasts = true;
        isReady = true;
    }

    private void ApplyMenuBlur(float weight)
    {
        if (menuBlurVolume == null)
        {
            return;
        }

        menuBlurVolume.weight = weight;
        menuBlurVolume.gameObject.SetActive(weight > 0.001f);
    }

    /// <summary>배경 씬의 EventSystem은 끔 (메뉴 씬 것 하나만 남김).</summary>
    private static void SuppressEventSystems(Scene scene)
    {
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            foreach (UnityEngine.EventSystems.EventSystem eventSystem in
                     rootObject.GetComponentsInChildren<UnityEngine.EventSystems.EventSystem>(true))
            {
                eventSystem.gameObject.SetActive(false);
            }
        }
    }

    private void OpenPanel(CanvasGroup panel)
    {
        panelOpen = true;
        FadeGroup(mainButtonsGroup, 0f, menuFadeDuration);
        SetTitleVisible(panel != settingsGroup); // 탭 설정 패널은 키가 커서 제목과 겹침
        if (panel != settingsGroup)
        {
            SetGroupVisible(settingsGroup, false);
        }

        if (panel != dialogGroup)
        {
            SetGroupVisible(dialogGroup, false);
        }

        FadeGroup(panel, 1f, menuFadeDuration);
    }

    private void ClosePanels()
    {
        GameSettings.Save();
        panelOpen = false;
        FadeGroup(settingsGroup, 0f, menuFadeDuration * 0.6f);
        FadeGroup(dialogGroup, 0f, menuFadeDuration * 0.6f);
        FadeGroup(mainButtonsGroup, 1f, menuFadeDuration);
        SetTitleVisible(true);
        MoveCameraTo(MainMenuViews.Id.Home);
    }

    private void SetTitleVisible(bool visible)
    {
        if (titleText != null) titleText.gameObject.SetActive(visible);
        if (titleDivider != null) titleDivider.gameObject.SetActive(visible);
    }

    private void ShowDialog(string message, string yesLabel, UnityEngine.Events.UnityAction onYes,
        string noLabel, UnityEngine.Events.UnityAction onNo)
    {
        dialogMessage.text = message;
        ConfigureDialogButton(dialogYesButton, yesLabel, onYes);

        bool hasNo = !string.IsNullOrEmpty(noLabel);
        dialogNoButton.gameObject.SetActive(hasNo);
        if (hasNo)
        {
            ConfigureDialogButton(dialogNoButton, noLabel, onNo);
        }

        float buttonY = -80f;
        float halfGap = (buttonWidth * 0.7f + buttonSpacing) * 0.5f;
        ((RectTransform)dialogYesButton.transform).anchoredPosition = new Vector2(hasNo ? -halfGap : 0f, buttonY);
        ((RectTransform)dialogNoButton.transform).anchoredPosition = new Vector2(halfGap, buttonY);

        OpenPanel(dialogGroup);
    }

    private static void ConfigureDialogButton(Button button, string label, UnityEngine.Events.UnityAction onClick)
    {
        button.onClick.RemoveAllListeners();
        if (onClick != null)
        {
            button.onClick.AddListener(onClick);
        }

        TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (text != null)
        {
            text.text = label;
        }
    }

    private void FadeGroup(CanvasGroup group, float target, float duration)
    {
        if (group == null)
        {
            return;
        }

        if (fadeRoutines.TryGetValue(group, out Coroutine running) && running != null)
        {
            StopCoroutine(running);
        }

        fadeRoutines[group] = StartCoroutine(FadeGroupRoutine(group, target, duration));
    }

    private IEnumerator FadeGroupRoutine(CanvasGroup group, float target, float duration)
    {
        bool show = target > 0.5f;
        group.interactable = false;
        group.blocksRaycasts = show;

        float start = group.alpha;
        float timer = 0f;
        while (timer < duration)
        {
            timer += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(start, target, duration <= 0f ? 1f : Mathf.Clamp01(timer / duration));
            yield return null;
        }

        SetGroupVisible(group, show);
        fadeRoutines[group] = null;
    }

    private static void SetGroupVisible(CanvasGroup group, bool visible)
    {
        if (group == null)
        {
            return;
        }

        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }

    // ───────────────────────── UI 생성 ─────────────────────────

    private void BuildMenuUI()
    {
        TMP_FontAsset menuFont = UIFontConfig.UI; // 메뉴 선택지 = Pretendard (제목은 붓글씨 그대로)
        TMP_FontAsset resolvedTitleFont = ResolveTitleFont();

        menuCanvas = MenuUIUtility.CreateOverlayCanvas("MainMenuCanvas", canvasSortOrder);
        menuCanvasGroup = menuCanvas.gameObject.AddComponent<CanvasGroup>();

        RectTransform canvasRect = menuCanvas.GetComponent<RectTransform>();

        titleText = MenuUIUtility.CreateTitle(
            canvasRect,
            "鬼行",
            resolvedTitleFont,
            new Vector2(0f, -80f),
            160f,
            new Color(0.85f, 0.12f, 0.12f, 1f));

        // 제목 아래 장식 구분선
        titleDivider = MenuUIUtility.CreateDivider(canvasRect, new Vector2(0f, -292f), 560f, new Vector2(0.5f, 1f));

        BuildMainButtons(canvasRect, menuFont);
        BuildSettingsPanel(canvasRect, menuFont);
        BuildDialog(canvasRect, menuFont);
        playModeSelect = PlayModeSelectUI.Build(canvasRect, menuFont, OnPlayModeChosen);

        SetGroupVisible(mainButtonsGroup, true);
        SetGroupVisible(settingsGroup, false);
        SetGroupVisible(dialogGroup, false);
        SetGroupVisible(playModeSelect.Group, false);
    }

    private void BuildMainButtons(RectTransform canvasRect, TMP_FontAsset menuFont)
    {
        RectTransform column = CreateGroupRoot(canvasRect, "MainButtons", out mainButtonsGroup);

        float x = mode == MenuMode.FirstPlay ? firstPlayButtonsX : 0f;
        float topY = 120f;
        float step = buttonHeight + buttonSpacing;
        Vector2 size = new Vector2(buttonWidth, buttonHeight);

        AddHoverSound(MenuUIUtility.CreateMenuButton(column, "새로운 게임", menuFont, new Vector2(x, topY), size, OnNewGameClicked));
        Button continueButton = MenuUIUtility.CreateMenuButton(column, "이어서 하기", menuFont, new Vector2(x, topY - step), size, OnContinueClicked);
        AddHoverSound(continueButton);
        AddHoverSound(MenuUIUtility.CreateMenuButton(column, "설정", menuFont, new Vector2(x, topY - step * 2f), size, OnSettingsClicked));
        AddHoverSound(MenuUIUtility.CreateMenuButton(column, "게임 종료", menuFont, new Vector2(x, topY - step * 3f), size, OnQuitClicked));

        if (mode == MenuMode.FirstPlay)
        {
            // 기록이 없으면 흐리게 (누르면 카메라는 움직이고 '기록 없음' 안내)
            MenuButtonStyle style = continueButton.GetComponent<MenuButtonStyle>();
            if (style != null)
            {
                style.dim = 0.4f;
            }
        }
    }

    private void BuildSettingsPanel(RectTransform canvasRect, TMP_FontAsset menuFont)
    {
        RectTransform root = CreateGroupRoot(canvasRect, "SettingsPanel", out settingsGroup);
        settingsPanelUI = SettingsPanelUI.Build(root, menuFont,
            new Vector2(buttonWidth * 0.7f, buttonHeight * 0.85f), ClosePanels);
    }

    private void BuildDialog(RectTransform canvasRect, TMP_FontAsset menuFont)
    {
        RectTransform root = CreateGroupRoot(canvasRect, "Dialog", out dialogGroup);
        RectTransform panel = MenuUIUtility.CreateCenteredPanel(root, "Background", new Vector2(0f, -60f),
            new Vector2(640f, 300f), new Color(0.05f, 0.05f, 0.06f, 0.88f));

        dialogMessage = MenuUIUtility.CreateLabel(panel, "", menuFont, new Vector2(0f, 45f), new Vector2(580f, 150f), 30f,
            TextAlignmentOptions.Center, MenuSkin.Text);
        MenuUIUtility.CreateDivider(panel, new Vector2(0f, -38f), 480f);

        Vector2 size = new Vector2(buttonWidth * 0.7f, buttonHeight * 0.85f);
        dialogYesButton = MenuUIUtility.CreateMenuButton(panel, "확인", menuFont, new Vector2(-120f, -80f), size, null);
        dialogNoButton = MenuUIUtility.CreateMenuButton(panel, "취소", menuFont, new Vector2(120f, -80f), size, null);
        AddHoverSound(dialogYesButton);
        AddHoverSound(dialogNoButton);
    }

    // 버튼에 마우스를 올리면 EscHover 소리
    private static void AddHoverSound(Button button)
    {
        if (button != null && button.GetComponent<MenuHoverSound>() == null)
        {
            button.gameObject.AddComponent<MenuHoverSound>();
        }
    }

    private static RectTransform CreateGroupRoot(RectTransform parent, string name, out CanvasGroup group)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        group = go.AddComponent<CanvasGroup>();
        return rect;
    }

    private TMP_FontAsset ResolveTitleFont()
    {
        if (titleFont != null)
        {
            return titleFont;
        }

#if UNITY_EDITOR
        titleFont = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultTitleFontPath);
        if (titleFont != null)
        {
            return titleFont;
        }
#endif

        titleFont = CreateTitleFontFromSource();
        if (titleFont != null)
        {
            return titleFont;
        }

        return MenuUIUtility.LoadPolFont(font);
    }

    private TMP_FontAsset CreateTitleFontFromSource()
    {
        Font sourceFont = null;

#if UNITY_EDITOR
        sourceFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(SourceTitleFontPath);
#endif

        if (sourceFont == null)
        {
            sourceFont = Resources.Load<Font>(ResourcesTitleFontPath);
        }

        if (sourceFont == null)
        {
            return null;
        }

        TMP_FontAsset createdFont = TMP_FontAsset.CreateFontAsset(
            sourceFont,
            160,
            8,
            GlyphRenderMode.SDFAA,
            1024,
            1024,
            AtlasPopulationMode.Dynamic);

        createdFont.TryAddCharacters(TitleCharacters, out _);
        return createdFont;
    }
}
