using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 캠코더로 부적 찾기 — VR판 (2026-12-01 사용자 지적 'VR에서 작동 안 함').
/// 데스크톱판(DemoCamcorderTalismanSense)은 화면 오버레이라 VR에선 VRUiBridge가 숨김.
/// VR에선 부적 자리에 실제 3D 기운(쿼드)을 두고 CamcorderOnly 레이어로 → 캠코더로 볼 때만 보임:
/// 손 LCD(렌즈 카메라)·눈에 댄 나이트비전 전체 화면(눈 카메라가 CamcorderOnly를 그림) 둘 다.
/// 벽 너머로도 보이게 깊이 검사 없이(UI/Default의 unity_GUIZTestMode = Always), 거리와 상관없이 일정한 시야 크기.
/// 보는 화면 밖이면 그 화면 가장자리에 화살표(보는 카메라 앞에 붙임).
/// </summary>
public class DemoCamcorderTalismanSenseVR : MonoBehaviour
{
    [Tooltip("기운의 시야 크기(도) — 가까울수록 이보다 커짐")]
    [SerializeField] private float glowAngle = 5f;
    [Tooltip("나이트비전 노출(+2.5EV)로 하얗게 타지 않게 색을 낮춤")]
    [SerializeField] private float brightness = 0.32f;
    [Tooltip("눈에 댄 전체 화면에서 화살표를 놓는 테두리 가로 시야(도) — VR 뷰파인더 OSD와 같게")]
    [SerializeField] private float fullscreenFrameFov = 76f;

    private Transform glow;
    private Transform arrow;
    private Material glowMat;
    private Material arrowMat;
    private int layer = -1;

    public static DemoCamcorderTalismanSenseVR Create(Transform parent, Texture2D glowTex, Texture2D arrowTex)
    {
        var go = new GameObject("CamcorderTalismanSenseVR");
        go.transform.SetParent(parent, false);
        var sense = go.AddComponent<DemoCamcorderTalismanSenseVR>();
        sense.Build(glowTex, arrowTex);
        return sense;
    }

    private void Build(Texture2D glowTex, Texture2D arrowTex)
    {
        layer = LayerMask.NameToLayer(CamcorderOnlyApparition.LayerName);
        glow = MakeQuad("Glow", glowTex, out glowMat);
        arrow = MakeQuad("Arrow", arrowTex, out arrowMat);
        Hide();
    }

    private Transform MakeQuad(string name, Texture2D tex, out Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        if (layer >= 0) go.layer = layer;

        mat = new Material(Shader.Find("UI/Default"));
        mat.mainTexture = tex;
        mat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always); // 벽 너머로도
        mat.renderQueue = 4000;

        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    public void Hide()
    {
        if (glow != null) glow.gameObject.SetActive(false);
        if (arrow != null) arrow.gameObject.SetActive(false);
    }

    /// <param name="viewer">지금 캠코더 화면을 그리는 카메라 (손 LCD = 렌즈, 전체 화면 = 눈)</param>
    /// <param name="fullscreen">눈에 댄 전체 화면인지 — 화살표 테두리를 OSD 시야로</param>
    public void Show(Camera viewer, bool fullscreen, Vector3 world, Color color, float flicker)
    {
        if (viewer == null || glow == null) return;

        Transform cam = viewer.transform;
        Vector3 toTarget = world - cam.position;
        float dist = toTarget.magnitude;
        Color c = color * brightness;
        c.a = Mathf.Clamp01(0.6f + 0.4f * Mathf.InverseLerp(120f, 10f, dist)) * flicker;

        // 보는 틀의 반각 (전체 화면은 OSD 테두리, LCD는 렌즈 카메라 시야)
        float halfV, halfH;
        if (fullscreen)
        {
            halfH = fullscreenFrameFov * 0.5f;
            halfV = Mathf.Atan(Mathf.Tan(halfH * Mathf.Deg2Rad) * 0.75f) * Mathf.Rad2Deg; // 4:3
        }
        else
        {
            halfV = viewer.fieldOfView * 0.5f;
            halfH = Mathf.Atan(Mathf.Tan(halfV * Mathf.Deg2Rad) * viewer.aspect) * Mathf.Rad2Deg;
        }

        Vector3 local = cam.InverseTransformDirection(toTarget);
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
        bool inFrame = local.z > 0f && Mathf.Abs(yaw) < halfH * 0.92f && Mathf.Abs(pitch) < halfV * 0.9f;

        if (inFrame)
        {
            arrow.gameObject.SetActive(false);
            glow.gameObject.SetActive(true);
            float breathe = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 2.4f);
            float angle = Mathf.Max(glowAngle, Mathf.Min(glowAngle * 3f, 120f / Mathf.Max(dist, 1f)));
            float size = 2f * dist * Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad) * breathe;
            glow.position = world;
            glow.rotation = Quaternion.LookRotation(world - cam.position, cam.up); // 쿼드 앞면 = 보는 쪽
            glow.localScale = new Vector3(size, size * 1.35f, 1f);
            glowMat.color = c;
            return;
        }

        // 틀 밖: 보는 카메라 앞 가까이, 틀 가장자리에서 그 방향을 가리키는 화살표
        glow.gameObject.SetActive(false);
        arrow.gameObject.SetActive(true);
        Vector2 dir = new Vector2(local.x, local.y);
        if (dir.sqrMagnitude < 1e-6f) dir = Vector2.down;
        dir.Normalize();

        const float d = 0.5f;
        float ex = d * Mathf.Tan(halfH * 0.85f * Mathf.Deg2Rad);
        float ey = d * Mathf.Tan(halfV * 0.82f * Mathf.Deg2Rad);
        float k = Mathf.Min(ex / Mathf.Max(Mathf.Abs(dir.x), 1e-4f), ey / Mathf.Max(Mathf.Abs(dir.y), 1e-4f));
        Vector2 p = dir * k;
        arrow.position = cam.TransformPoint(new Vector3(p.x, p.y, d));
        arrow.rotation = cam.rotation * Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
        float a = 2f * d * Mathf.Tan(halfV * Mathf.Deg2Rad) * 0.07f;
        arrow.localScale = new Vector3(a, a, 1f);
        Color ac = color * brightness;
        ac.a = 0.85f * flicker;
        arrowMat.color = ac;
    }

    private void OnDestroy()
    {
        if (glowMat != null) Destroy(glowMat);
        if (arrowMat != null) Destroy(arrowMat);
    }
}
