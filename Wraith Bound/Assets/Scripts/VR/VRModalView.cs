using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// VR: 튜토리얼 팁 팝업·일지(쪽지)를 보는 동안 시간을 멈추고 주변 세상을 흐리게(블러).
/// UI는 오버레이 카메라(후처리 없음)로 그려져 블러를 안 받고 선명하게 남음.
///  · 시간: 팁은 원래 멈추지만(TutorialTipPopupUI) 일지는 조작만 잠그던 것 → 둘 다 멈춤, 내가 멈췄을 때만 되돌림
///  · 블러: 눈 카메라 볼륨 레이어에 Gaussian 피사계 심도(가까운 곳부터 흐림) 볼륨을 0.2초 페이드
/// VRPlayerRig가 VR로 전환할 때 붙임. 일시정지 메뉴 중에도 켜져 있어야 해서 IVRKeepEnabledDuringPause.
/// </summary>
public class VRModalView : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [SerializeField] private float fadeSeconds = 0.2f;
    [SerializeField] private float blurStart = 0.05f;
    [SerializeField] private float blurEnd = 0.6f;
    [SerializeField] private float blurRadius = 1.5f;

    private VRPlayerRig rig;
    private Volume volume;
    private VolumeProfile profile;
    private TutorialTipPopupUI[] tips = { };
    private float nextTipScan;
    private bool modal;
    private bool pausedByMe;

    public void Init(VRPlayerRig owner)
    {
        rig = owner;
        BuildVolume();
    }

    private void BuildVolume()
    {
        var go = new GameObject("VR_ModalBlur");
        go.transform.SetParent(transform, false);

        // 눈 카메라가 보는 볼륨 레이어 중 하나에 둠
        var eyeData = rig.HeadCamera != null ? rig.HeadCamera.GetUniversalAdditionalCameraData() : null;
        int mask = eyeData != null ? eyeData.volumeLayerMask.value : 1;
        int layer = 0;
        for (int i = 0; i < 32; i++)
        {
            if ((mask & (1 << i)) != 0) { layer = i; break; }
        }
        go.layer = layer;

        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 200f;
        volume.weight = 0f;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var dof = profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianStart.Override(blurStart);
        dof.gaussianEnd.Override(blurEnd);
        dof.gaussianMaxRadius.Override(blurRadius);
        dof.highQualitySampling.Override(true);
        volume.sharedProfile = profile;
    }

    private void Update()
    {
        if (rig == null || !rig.IsActive) return;

        if (Time.unscaledTime >= nextTipScan)
        {
            nextTipScan = Time.unscaledTime + 1f;
            tips = FindObjectsByType<TutorialTipPopupUI>(FindObjectsSortMode.None);
        }

        bool showing = StoryDocumentReader.IsOpen;
        foreach (var tip in tips)
        {
            if (tip != null && tip.IsShowing) { showing = true; break; }
        }

        if (showing && !modal)
        {
            modal = true;
            if (Time.timeScale > 0f)
            {
                Time.timeScale = 0f;
                pausedByMe = true;
            }
        }
        else if (!showing && modal)
        {
            modal = false;
            if (pausedByMe && Time.timeScale == 0f) Time.timeScale = 1f;
            pausedByMe = false;
        }
        else if (modal && pausedByMe && Time.timeScale != 0f)
        {
            Time.timeScale = 0f; // 다른 곳(일시정지 해제 등)이 풀어도 보는 동안엔 멈춤
        }

        if (volume != null)
        {
            float target = modal ? 1f : 0f;
            volume.weight = Mathf.MoveTowards(volume.weight, target, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));
            if (volume.enabled != volume.weight > 0f) volume.enabled = volume.weight > 0f;
        }
    }

    private void OnDisable()
    {
        if (pausedByMe && Time.timeScale == 0f) Time.timeScale = 1f;
        pausedByMe = false;
        modal = false;
        if (volume != null) volume.weight = 0f;
    }

    private void OnDestroy()
    {
        if (profile != null) Destroy(profile);
    }
}
