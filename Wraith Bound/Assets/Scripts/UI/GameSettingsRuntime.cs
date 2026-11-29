using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// GameSettings 중 계속 살아 있는 오브젝트가 필요한 것들을 적용 (실행 시 자동 생성, 씬을 넘어 유지).
///  · 밝기: 우선순위 높은 전역 볼륨의 Lift Gamma Gain(감마 오프셋) — 0이면 볼륨을 꺼서 장면 색감에 전혀 영향 없음.
///    (노출(Post Exposure)은 캠코더 나이트비전·글리치가 쓰므로 건드리지 않음)
///  · 창 비활성 시 음소거: 창이 포커스를 잃으면 AudioListener.pause (게임오버 화면이 쓰는 pause는 덮지 않게 우리가 건 것만 되돌림)
/// </summary>
public class GameSettingsRuntime : MonoBehaviour
{
    private const float VolumePriority = 900f;
    private const float GammaPerStep = 0.35f;

    private Volume volume;
    private VolumeProfile profile;
    private LiftGammaGain liftGammaGain;
    private bool pausedByUs;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindAnyObjectByType<GameSettingsRuntime>() != null) return;
        var go = new GameObject("GameSettingsRuntime");
        DontDestroyOnLoad(go);
        go.AddComponent<GameSettingsRuntime>();
    }

    private void Awake()
    {
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "SettingsBrightness (runtime)";
        liftGammaGain = profile.Add<LiftGammaGain>(true);
        liftGammaGain.lift.overrideState = false;
        liftGammaGain.gain.overrideState = false;
        liftGammaGain.gamma.overrideState = true;

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = VolumePriority;
        volume.sharedProfile = profile;

        GameSettings.Changed += Apply;
        Apply();
    }

    private void OnDestroy()
    {
        GameSettings.Changed -= Apply;
        if (profile != null) Destroy(profile);
    }

    private void Apply()
    {
        float b = GameSettings.Brightness;
        bool on = Mathf.Abs(b) > 0.001f;
        volume.enabled = on;
        volume.weight = on ? 1f : 0f;
        liftGammaGain.gamma.value = new Vector4(1f, 1f, 1f, b * GammaPerStep);

        if (!GameSettings.MuteInBackground && pausedByUs)
        {
            AudioListener.pause = false;
            pausedByUs = false;
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!GameSettings.MuteInBackground) return;
        // VR(Link)에선 헤드셋을 쓰면 PC 창이 포커스를 잃기 쉬움 — 음소거하지 않음
        if (!hasFocus && !VRSession.IsOn)
        {
            if (!AudioListener.pause)
            {
                AudioListener.pause = true;
                pausedByUs = true;
            }
        }
        else if (pausedByUs)
        {
            AudioListener.pause = false;
            pausedByUs = false;
        }
    }
}
