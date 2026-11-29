using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>플레이 방식 — 실행 직후 고르거나(PlayModeSelectUI) 메인 메뉴 설정의 VR 탭에서 바꿈.</summary>
public enum PlayMode
{
    Desktop = 0,
    VR = 1,
}

/// <summary>
/// 플레이어 설정 (PlayerPrefs에 저장, 게임 시작 시 자동 적용). 설정 패널(SettingsPanelUI)의 탭 순서대로 정리.
///
/// [오디오]
/// - MasterVolume: 전체 음량 (0~1) — 환경음·배경음 모두에 곱함
/// - EnvVolume: 환경음 (0~1) — AudioListener.volume(= 전체 × 환경음). 배경음(BGM)을 뺀 모든 소리
/// - BgmVolume: 배경음 (0~1) — BGM 스크립트는 BgmOutput(= 전체 × 배경음)을 곱함. BGM AudioSource는 ignoreListenerVolume
/// - MuteInBackground: 창이 비활성일 때 소리 끔
///
/// [화면]
/// - Fullscreen, Resolution, VSync, FrameLimit, Brightness(노출 보정, GameSettingsRuntime이 전역 볼륨으로 적용)
///
/// [조작]
/// - MouseSensitivity: 시점 감도 배율 (MouseLook·숨기 시점에 곱함, 1 = 기본), InvertY: 상하 반전
/// - CrouchToggle / RunToggle: 웅크리기·달리기를 누르는 동안(기본) 대신 한 번 눌러 켜고 끄기 (GameInput이 처리, 키보드·컨트롤러 공통)
///
/// [VR]
/// - PlayMode: 일반 / VR, AskPlayModeOnStart: 실행할 때마다 선택 화면
/// - SnapTurn / SnapTurnAngle / SmoothTurnSpeed: 오른쪽 스틱 회전 방식 (VRPlayerRig가 매 프레임 읽음)
/// - ComfortVignette: 이동·회전 중 시야 가장자리를 어둡게 (0 = 끔, VRComfortVignette)
/// </summary>
public static class GameSettings
{
    // 예전 '전체 음량' 키를 그대로 환경음으로 이어 씀 (저장된 값 유지)
    private const string VolumeKey = "WB_Settings_MasterVolume";
    private const string MasterKey = "WB_Settings_Master";
    private const string BgmVolumeKey = "WB_Settings_BgmVolume";
    private const string MuteBgKey = "WB_Settings_MuteInBackground";
    private const string SensitivityKey = "WB_Settings_MouseSensitivity";
    private const string InvertYKey = "WB_Settings_InvertY";
    private const string CrouchToggleKey = "WB_Settings_CrouchToggle";
    private const string RunToggleKey = "WB_Settings_RunToggle";
    private const string FullscreenKey = "WB_Settings_Fullscreen";
    private const string ResolutionKey = "WB_Settings_Resolution";
    private const string VSyncKey = "WB_Settings_VSync";
    private const string FrameLimitKey = "WB_Settings_FrameLimit";
    private const string BrightnessKey = "WB_Settings_Brightness";
    private const string PlayModeKey = "WB_Settings_PlayMode";
    private const string AskModeKey = "WB_Settings_AskPlayMode";
    private const string SnapTurnKey = "WB_Settings_VRSnapTurn";
    private const string SnapAngleKey = "WB_Settings_VRSnapAngle";
    private const string SmoothSpeedKey = "WB_Settings_VRSmoothSpeed";
    private const string VignetteKey = "WB_Settings_VRVignette";

    public const float MinSensitivity = 0.2f;
    public const float MaxSensitivity = 3f;
    public const float MinBrightness = -1f;
    public const float MaxBrightness = 1f;
    public const float MinSmoothTurnSpeed = 30f;
    public const float MaxSmoothTurnSpeed = 240f;

    public static readonly int[] FrameLimitOptions = { 0, 30, 60, 90, 120, 144 };
    public static readonly int[] SnapAngleOptions = { 30, 45, 60, 90 };

    /// <summary>설정 값이 바뀌면 (패널이 다른 곳에서 바뀐 값을 다시 그릴 때·런타임 적용용).</summary>
    public static event Action Changed;

    private static float masterVolume = 1f;
    private static float envVolume = 1f;
    private static float bgmVolume = 1f;
    private static bool muteInBackground;
    private static float mouseSensitivity = 1f;
    private static bool invertY;
    private static bool crouchToggle;
    private static bool runToggle;
    private static bool vSync = true;
    private static int frameLimit;
    private static float brightness;
    private static PlayMode playMode = PlayMode.Desktop;
    private static bool askPlayModeOnStart = true;
    private static bool snapTurn;
    private static int snapTurnAngle = 45;
    private static float smoothTurnSpeed = 120f;
    private static float comfortVignette = 0.5f;

    // ── 오디오 ───────────────────────────────────────────

    public static float MasterVolume
    {
        get => masterVolume;
        set { masterVolume = Mathf.Clamp01(value); ApplyListenerVolume(); PlayerPrefs.SetFloat(MasterKey, masterVolume); Notify(); }
    }

    public static float EnvVolume
    {
        get => envVolume;
        set { envVolume = Mathf.Clamp01(value); ApplyListenerVolume(); PlayerPrefs.SetFloat(VolumeKey, envVolume); Notify(); }
    }

    /// <summary>배경음 슬라이더 값 (0~1). 실제로 BGM에 곱할 값은 BgmOutput.</summary>
    public static float BgmVolume
    {
        get => bgmVolume;
        set { bgmVolume = Mathf.Clamp01(value); PlayerPrefs.SetFloat(BgmVolumeKey, bgmVolume); Notify(); }
    }

    /// <summary>BGM AudioSource에 곱할 값 = 전체 × 배경음.</summary>
    public static float BgmOutput => masterVolume * bgmVolume;

    public static bool MuteInBackground
    {
        get => muteInBackground;
        set { muteInBackground = value; PlayerPrefs.SetInt(MuteBgKey, value ? 1 : 0); Notify(); }
    }

    private static void ApplyListenerVolume()
    {
        AudioListener.volume = masterVolume * envVolume;
    }

    // ── 화면 ─────────────────────────────────────────────

    public static bool Fullscreen
    {
        get => Screen.fullScreen;
        set
        {
            Screen.fullScreen = value;
            PlayerPrefs.SetInt(FullscreenKey, value ? 1 : 0);
            Notify();
        }
    }

    /// <summary>고를 수 있는 해상도 (같은 크기는 하나로, 작은 것부터).</summary>
    public static List<Vector2Int> AvailableResolutions()
    {
        var list = new List<Vector2Int>();
        foreach (Resolution r in Screen.resolutions)
        {
            var size = new Vector2Int(r.width, r.height);
            if (size.x >= 800 && !list.Contains(size)) list.Add(size);
        }

        if (list.Count == 0) list.Add(new Vector2Int(Screen.width, Screen.height));
        list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        return list;
    }

    /// <summary>지금 해상도 (전체 화면이면 출력 해상도, 창이면 창 크기).</summary>
    public static Vector2Int CurrentResolution => new Vector2Int(Screen.width, Screen.height);

    public static void SetResolution(Vector2Int size)
    {
        Screen.SetResolution(size.x, size.y, Screen.fullScreenMode);
        PlayerPrefs.SetString(ResolutionKey, size.x + "x" + size.y);
        Notify();
    }

    public static bool VSync
    {
        get => vSync;
        set { vSync = value; ApplyFrameSettings(); PlayerPrefs.SetInt(VSyncKey, value ? 1 : 0); Notify(); }
    }

    /// <summary>최대 프레임 (0 = 제한 없음). 수직 동기화가 켜져 있으면 모니터 주사율을 따름.</summary>
    public static int FrameLimit
    {
        get => frameLimit;
        set { frameLimit = Mathf.Max(0, value); ApplyFrameSettings(); PlayerPrefs.SetInt(FrameLimitKey, frameLimit); Notify(); }
    }

    private static void ApplyFrameSettings()
    {
        // VR은 헤드셋 주사율에 맞춰 XR이 직접 프레임을 조절하므로 데스크톱 값만 바꿈
        QualitySettings.vSyncCount = vSync ? 1 : 0;
        Application.targetFrameRate = vSync || frameLimit <= 0 ? -1 : frameLimit;
    }

    /// <summary>밝기 (노출 보정 EV, −1 ~ 1, 0 = 기본).</summary>
    public static float Brightness
    {
        get => brightness;
        set { brightness = Mathf.Clamp(value, MinBrightness, MaxBrightness); PlayerPrefs.SetFloat(BrightnessKey, brightness); Notify(); }
    }

    // ── 조작 ─────────────────────────────────────────────

    public static float MouseSensitivity
    {
        get => mouseSensitivity;
        set { mouseSensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity); PlayerPrefs.SetFloat(SensitivityKey, mouseSensitivity); Notify(); }
    }

    /// <summary>마우스 상하 반전.</summary>
    public static bool InvertY
    {
        get => invertY;
        set { invertY = value; PlayerPrefs.SetInt(InvertYKey, value ? 1 : 0); Notify(); }
    }

    /// <summary>마우스 Y 입력에 곱할 부호 (반전이면 −1).</summary>
    public static float LookYSign => invertY ? -1f : 1f;

    public static bool CrouchToggle
    {
        get => crouchToggle;
        set { crouchToggle = value; PlayerPrefs.SetInt(CrouchToggleKey, value ? 1 : 0); Notify(); }
    }

    public static bool RunToggle
    {
        get => runToggle;
        set { runToggle = value; PlayerPrefs.SetInt(RunToggleKey, value ? 1 : 0); Notify(); }
    }

    // ── VR ───────────────────────────────────────────────

    /// <summary>저장된 플레이 방식. 실제로 VR이 켜졌는지는 VRSession.IsOn.</summary>
    public static PlayMode PlayMode
    {
        get => playMode;
        set { playMode = value; PlayerPrefs.SetInt(PlayModeKey, (int)value); Notify(); }
    }

    /// <summary>실행할 때마다 '일반 / VR' 선택 화면을 띄움 (끄면 저장된 PlayMode로 바로 시작).</summary>
    public static bool AskPlayModeOnStart
    {
        get => askPlayModeOnStart;
        set { askPlayModeOnStart = value; PlayerPrefs.SetInt(AskModeKey, value ? 1 : 0); Notify(); }
    }

    public static bool SnapTurn
    {
        get => snapTurn;
        set { snapTurn = value; PlayerPrefs.SetInt(SnapTurnKey, value ? 1 : 0); Notify(); }
    }

    public static int SnapTurnAngle
    {
        get => snapTurnAngle;
        set { snapTurnAngle = Mathf.Clamp(value, 10, 180); PlayerPrefs.SetInt(SnapAngleKey, snapTurnAngle); Notify(); }
    }

    /// <summary>부드러운 회전 속도 (°/초).</summary>
    public static float SmoothTurnSpeed
    {
        get => smoothTurnSpeed;
        set { smoothTurnSpeed = Mathf.Clamp(value, MinSmoothTurnSpeed, MaxSmoothTurnSpeed); PlayerPrefs.SetFloat(SmoothSpeedKey, smoothTurnSpeed); Notify(); }
    }

    /// <summary>멀미 방지 시야 좁힘 세기 (0 = 끔 ~ 1 = 강하게).</summary>
    public static float ComfortVignette
    {
        get => comfortVignette;
        set { comfortVignette = Mathf.Clamp01(value); PlayerPrefs.SetFloat(VignetteKey, comfortVignette); Notify(); }
    }

    // ── 저장·불러오기 ────────────────────────────────────

    public static void Save()
    {
        PlayerPrefs.Save();
    }

    private static void Notify()
    {
        Changed?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Changed = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Load()
    {
        masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MasterKey, 1f));
        envVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
        bgmVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(BgmVolumeKey, 1f));
        muteInBackground = PlayerPrefs.GetInt(MuteBgKey, 0) == 1;
        mouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, 1f), MinSensitivity, MaxSensitivity);
        invertY = PlayerPrefs.GetInt(InvertYKey, 0) == 1;
        crouchToggle = PlayerPrefs.GetInt(CrouchToggleKey, 0) == 1;
        runToggle = PlayerPrefs.GetInt(RunToggleKey, 0) == 1;
        vSync = PlayerPrefs.GetInt(VSyncKey, 1) == 1;
        frameLimit = Mathf.Max(0, PlayerPrefs.GetInt(FrameLimitKey, 0));
        brightness = Mathf.Clamp(PlayerPrefs.GetFloat(BrightnessKey, 0f), MinBrightness, MaxBrightness);
        playMode = PlayerPrefs.GetInt(PlayModeKey, 0) == 1 ? PlayMode.VR : PlayMode.Desktop;
        askPlayModeOnStart = PlayerPrefs.GetInt(AskModeKey, 1) == 1;
        snapTurn = PlayerPrefs.GetInt(SnapTurnKey, 0) == 1;
        snapTurnAngle = Mathf.Clamp(PlayerPrefs.GetInt(SnapAngleKey, 45), 10, 180);
        smoothTurnSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(SmoothSpeedKey, 120f), MinSmoothTurnSpeed, MaxSmoothTurnSpeed);
        comfortVignette = Mathf.Clamp01(PlayerPrefs.GetFloat(VignetteKey, 0.5f));

        ApplyListenerVolume();

#if !UNITY_EDITOR
        // 에디터 Game 뷰 크기·주사율은 건드리지 않음
        ApplyFrameSettings();

        if (PlayerPrefs.HasKey(FullscreenKey))
        {
            Screen.fullScreen = PlayerPrefs.GetInt(FullscreenKey, 1) == 1;
        }

        string res = PlayerPrefs.GetString(ResolutionKey, "");
        string[] parts = res.Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h) && w >= 640 && h >= 360)
        {
            Screen.SetResolution(w, h, Screen.fullScreenMode);
        }
#endif
    }
}
