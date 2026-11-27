using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 나이트비전 화면에서 작은 '알림 빛'(튜토리얼 강조·쪽지·부적·열쇠 주변 점광 등)이 하얗게 번지는 것 막기.
/// 나이트비전은 노출 +2.5EV(약 5.7배)·블룸이라, 맨눈용으로 맞춘 은은한 점광이 물건 주변을 하얀 덩어리로 만들었음
/// (특히 VR 전체 화면 뷰파인더 — 눈 카메라 자체가 나이트비전).
/// NightVision 볼륨 레이어를 보는 카메라(캠코더 렌즈·VR 전체 화면 눈 카메라·게임오버 카메라)가 그리는 동안만
/// 사거리 짧은 점광(range ≤ maxRange)을 끄고(dimFactor 0) 끝나면 되돌림 — 나이트비전은 적외선이 다 비추므로 알림 빛이 필요 없음. 플레이어에 붙은 빛(랜턴 등)은 제외.
/// 게임 로직(적 감지 등)이 읽는 빛 세기는 그대로.
/// </summary>
public static class NightVisionGlowDimmer
{
    public static float dimFactor = 0f; // 5%만 남겨도 물건 바로 위(30cm) 점광이라 하얗게 탐 — 끔
    public static float maxRange = 5f;

    private static readonly List<Light> lights = new();
    private static readonly List<float> saved = new();
    private static readonly List<Light> dimmed = new();
    private static float nextRefresh;
    private static int nightVisionLayer = -2;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        RenderPipelineManager.beginCameraRendering -= OnBegin;
        RenderPipelineManager.endCameraRendering -= OnEnd;
        RenderPipelineManager.beginCameraRendering += OnBegin;
        RenderPipelineManager.endCameraRendering += OnEnd;
    }

    private static bool IsNightVisionCamera(Camera cam)
    {
        if (nightVisionLayer == -2) nightVisionLayer = LayerMask.NameToLayer("NightVision");
        if (nightVisionLayer < 0 || cam == null || cam.cameraType != CameraType.Game) return false;
        if (!cam.TryGetComponent(out UniversalAdditionalCameraData data)) return false;
        return (data.volumeLayerMask & (1 << nightVisionLayer)) != 0;
    }

    private static void OnBegin(ScriptableRenderContext context, Camera cam)
    {
        RestoreAll();
        if (!IsNightVisionCamera(cam)) return;

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 1f;
            lights.Clear();
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light.type != LightType.Point || light.range > maxRange) continue;
                if (light.GetComponentInParent<PlayerController>() != null) continue;
                // 진짜 광원(던진 야광봉·타는 부적 불)은 나이트비전에서도 빛나야 함
                if (light.GetComponentInParent<GlowStickController>() != null) continue;
                if (light.GetComponentInParent<TalismanBurnEffect>() != null) continue;
                lights.Add(light);
            }
        }

        foreach (var light in lights)
        {
            if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f) continue;
            saved.Add(light.intensity);
            dimmed.Add(light);
            light.intensity *= dimFactor;
        }
    }

    private static void OnEnd(ScriptableRenderContext context, Camera cam) => RestoreAll();

    private static void RestoreAll()
    {
        for (int i = 0; i < dimmed.Count; i++)
            if (dimmed[i] != null) dimmed[i].intensity = saved[i];
        dimmed.Clear();
        saved.Clear();
    }
}
