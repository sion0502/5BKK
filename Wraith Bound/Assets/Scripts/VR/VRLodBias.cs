using UnityEngine;

/// <summary>
/// VR에선 물체가 멀리서 사라지는(팝인) 거리를 더 늘림 (2026-12-02 사용자 '오브젝트 팝인이 너무 심함').
/// LOD 전환·컬링은 화면에서 차지하는 높이 비율로 정하는데, 헤드셋 세로 시야(약 95°)가 데스크톱(60°)보다 넓어
/// 같은 물체가 화면에서 작게 잡혀 거의 절반 거리에서 사라졌음 → VR이 켜진 동안 lodBias에 시야 보정 배율을 곱하고 끄면 되돌림.
/// 기본값(데스크톱)은 QualitySettings — 빌드 기본 Ultra = 2, 에디터 High도 1→2로 맞춤.
/// </summary>
public static class VRLodBias
{
    /// <summary>tan(95°/2) / tan(60°/2) ≈ 1.9 → 2.</summary>
    public const float VRMultiplier = 2f;

    private static float baseBias = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        baseBias = -1f;
        VRSession.StatusChanged += Apply; // VRSession은 SubsystemRegistration에서 이벤트를 비우므로 그 뒤에 구독
        Apply();
    }

    private static void Apply()
    {
        if (VRSession.IsOn)
        {
            if (baseBias < 0f) baseBias = QualitySettings.lodBias;
            QualitySettings.lodBias = baseBias * VRMultiplier;
        }
        else if (baseBias >= 0f)
        {
            QualitySettings.lodBias = baseBias;
            baseBias = -1f;
        }
    }
}
