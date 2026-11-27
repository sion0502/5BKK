using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// VR 전체 화면 뷰파인더(눈 카메라 = 나이트비전)에서 손·손목 띠·손에 든 것이 하얗게 타지 않게.
/// 나이트비전은 노출 +2.5EV(약 5.7배)·블룸이라 눈앞의 손이 그대로 증폭돼 하얗게 떴음.
/// 눈 카메라가 그리는 동안만 PickupItem 레이어(손 쪽) 렌더러의 색·발광을 brightness배로 낮추고 끝나면 되돌림
/// (MaterialPropertyBlock — 재질은 안 건드림). 매끈함도 낮춰 반짝이는 반사가 타지 않게. 원래 있던 블록 값은 그대로 두고 색만 덧씀.
/// VRCamcorderViewfinder가 붙임.
/// </summary>
public class VRNightVisionHandTone : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [Tooltip("나이트비전에서 손 밝기 배율 (노출이 약 5.7배라 0.18이면 맨눈과 비슷)")]
    [SerializeField, Range(0f, 1f)] private float brightness = 0.3f;
    [Tooltip("나이트비전에서 매끈함 배율 — 반짝이는 반사(주변 반사·하이라이트)도 노출에 증폭돼 하얗게 번졌음")]
    [SerializeField, Range(0f, 1f)] private float smoothness = 0.25f;
    [SerializeField] private string handLayerName = "PickupItem";

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

    private VRPlayerRig rig;
    private VRCamcorderViewfinder viewfinder;
    private int handLayer = -1;
    private float nextRefresh;

    private readonly List<Renderer> renderers = new();
    private readonly List<Renderer> applied = new();
    private readonly List<MaterialPropertyBlock> savedBlocks = new();
    private readonly List<bool> hadBlock = new();
    private readonly List<Renderer> scan = new();
    private MaterialPropertyBlock work;

    public void Init(VRPlayerRig owner, VRCamcorderViewfinder finder)
    {
        rig = owner;
        viewfinder = finder;
        handLayer = LayerMask.NameToLayer(handLayerName);
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBegin;
        RenderPipelineManager.endCameraRendering += OnEnd;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBegin;
        RenderPipelineManager.endCameraRendering -= OnEnd;
        Restore();
    }

    private void OnBegin(ScriptableRenderContext context, Camera cam)
    {
        Restore();
        if (rig == null || viewfinder == null || handLayer < 0 || !viewfinder.IsFullscreen) return;
        if (cam != rig.HeadCamera || rig.TrackingSpace == null) return;

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            renderers.Clear();
            rig.TrackingSpace.GetComponentsInChildren(false, scan);
            foreach (var r in scan)
                if (r != null && r.gameObject.layer == handLayer) renderers.Add(r);
        }

        work ??= new MaterialPropertyBlock();
        foreach (var r in renderers)
        {
            if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
            Material mat = r.sharedMaterial;
            if (mat == null) continue;

            int index = applied.Count;
            if (savedBlocks.Count <= index) savedBlocks.Add(new MaterialPropertyBlock());
            MaterialPropertyBlock saved = savedBlocks[index];
            bool has = r.HasPropertyBlock();
            saved.Clear();
            if (has) r.GetPropertyBlock(saved);
            hadBlock.Add(has);
            applied.Add(r);

            work.Clear();
            if (has) r.GetPropertyBlock(work);
            Dim(work, saved, mat, BaseColorId);
            Dim(work, saved, mat, ColorId);
            Dim(work, saved, mat, EmissionId);
            if (mat.HasProperty(SmoothnessId))
                work.SetFloat(SmoothnessId, (saved.HasFloat(SmoothnessId) ? saved.GetFloat(SmoothnessId) : mat.GetFloat(SmoothnessId)) * smoothness);
            r.SetPropertyBlock(work);
        }
    }

    private void Dim(MaterialPropertyBlock block, MaterialPropertyBlock saved, Material mat, int id)
    {
        if (!mat.HasProperty(id)) return;
        Color c = saved.HasColor(id) ? saved.GetColor(id) : mat.GetColor(id);
        block.SetColor(id, new Color(c.r * brightness, c.g * brightness, c.b * brightness, c.a));
    }

    private void OnEnd(ScriptableRenderContext context, Camera cam) => Restore();

    private void Restore()
    {
        for (int i = 0; i < applied.Count; i++)
        {
            if (applied[i] == null) continue;
            applied[i].SetPropertyBlock(hadBlock[i] ? savedBlocks[i] : null);
        }
        applied.Clear();
        hadBlock.Clear();
    }
}
