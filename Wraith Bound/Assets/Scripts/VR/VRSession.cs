using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

/// <summary>
/// VR(OpenXR)을 직접 켜고 끄는 곳. 예전엔 XR Plug-in Management의 'Initialize XR on Startup'으로 실행하자마자 켜져서
/// 헤드셋이 연결돼 있으면 무조건 VR이 됐음 → 이제 그 옵션은 끄고(XRGeneralSettingsPerBuildTarget m_InitManagerOnStart: 0)
/// 플레이 방식(GameSettings.PlayMode)을 고른 뒤에 여기서 켬.
///
///  · 메인 메뉴로 시작: 메뉴가 '일반 / VR' 선택 화면을 띄우고(PlayModeSelectUI) VR을 고르면 Begin()
///  · 메인 메뉴가 아닌 씬을 바로 Play(에디터 테스트): 저장된 PlayMode가 VR이거나 씬 이름이 "VR_"로 시작하면 자동으로 켬
///  · 켜지면 VRMenuRig(플레이어가 없는 메뉴·컷씬용 머리 추적·메뉴 레이저)를 만들고, 플레이어가 있는 씬에선 VRPlayerRig가 넘겨받음
///  · 켜진 채로 일반 모드로 바꾸면 End()로 끔 — 게임 도중엔 바꾸지 않음(VRPlayerRig는 되돌리지 않으므로 메인 메뉴에서만)
/// </summary>
public static class VRSession
{
    public enum Status { Off, Starting, On, Failed }

    private const string MainMenuSceneName = "MainMenu";
    private const float DeviceWaitSeconds = 4f;

    public static Status Current { get; private set; } = Status.Off;
    public static bool IsOn => Current == Status.On;
    public static bool IsBusy => Current == Status.Starting;

    /// <summary>마지막으로 켜기에 실패한 이유 (선택 화면에 보여 줌).</summary>
    public static string LastError { get; private set; } = "";

    public static event Action StatusChanged;

    private static Runner runner;

    private sealed class Runner : MonoBehaviour
    {
        private void OnApplicationQuit() => StopImmediate();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Current = Status.Off;
        LastError = "";
        StatusChanged = null;
        runner = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoStartOutsideMenu()
    {
        string first = SceneManager.GetActiveScene().name;
        if (first == MainMenuSceneName) return; // 메뉴가 직접 고르게 함

        bool forceVR = first.StartsWith("VR_");
        if (forceVR || GameSettings.PlayMode == PlayMode.VR)
        {
            Debug.Log("[VR] 메인 메뉴를 거치지 않고 시작 — " + (forceVR ? "VR 테스트 씬이라" : "저장된 플레이 방식이 VR이라") + " VR을 켭니다.");
            Begin();
        }
    }

    /// <summary>VR을 켬. 이미 켜져 있거나 켜는 중이면 무시. 끝나면 onDone(성공 여부).</summary>
    public static void Begin(Action<bool> onDone = null)
    {
        if (Current == Status.On) { onDone?.Invoke(true); return; }
        if (Current == Status.Starting) return;
        EnsureRunner().StartCoroutine(StartRoutine(onDone));
    }

    /// <summary>VR을 끔 (일반 모드로). 플레이어가 이미 VR로 바뀐 씬에선 부르지 말 것.</summary>
    public static void End()
    {
        if (Current == Status.Off) return;
        StopImmediate();
    }

    private static Runner EnsureRunner()
    {
        if (runner != null) return runner;
        var go = new GameObject("VRSession");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        runner = go.AddComponent<Runner>();
        return runner;
    }

    private static IEnumerator StartRoutine(Action<bool> onDone)
    {
        SetStatus(Status.Starting);
        LastError = "";

        XRManagerSettings manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager == null)
        {
            Fail("XR 설정(XR Plug-in Management)을 찾지 못했습니다.", onDone);
            yield break;
        }

        if (manager.activeLoader == null)
        {
            yield return manager.InitializeLoader();
        }

        if (manager.activeLoader == null)
        {
            Fail("헤드셋을 찾지 못했습니다.\nQuest Link(또는 Air Link)를 연결하고 다시 시도하세요.", onDone);
            yield break;
        }

        manager.StartSubsystems();

        // 디스플레이가 실제로 켜질 때까지 잠깐 기다림 (헤드셋을 안 쓰고 있으면 늦게 켜질 수 있음 — 그래도 켜진 것으로 봄)
        float waited = 0f;
        while (!UnityEngine.XR.XRSettings.isDeviceActive && waited < DeviceWaitSeconds)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        if (!UnityEngine.XR.XRSettings.isDeviceActive)
        {
            Debug.LogWarning("[VR] XR은 켜졌지만 헤드셋 화면이 아직 활성화되지 않았습니다. 헤드셋을 쓰면 이어서 켜집니다.");
        }

        VRMenuRig.Ensure();
        SetStatus(Status.On);
        Debug.Log("[VR] VR 켜짐 — " + manager.activeLoader.name);
        onDone?.Invoke(true);
    }

    private static void Fail(string message, Action<bool> onDone)
    {
        LastError = message;
        Debug.LogWarning("[VR] VR을 켜지 못함: " + message.Replace('\n', ' '));
        StopImmediate(Status.Failed);
        onDone?.Invoke(false);
    }

    private static void StopImmediate(Status after = Status.Off)
    {
        VRMenuRig.Shutdown();

        XRManagerSettings manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager != null && manager.activeLoader != null)
        {
            manager.StopSubsystems();
            manager.DeinitializeLoader();
            Debug.Log("[VR] VR 꺼짐");
        }

        SetStatus(after);
    }

    private static void SetStatus(Status status)
    {
        if (Current == status) return;
        Current = status;
        StatusChanged?.Invoke();
    }
}
