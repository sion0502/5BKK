using UnityEngine;

/// <summary>
/// 아이템의 '쥐는 곳' 조인트 (프라모델 손처럼 손바닥 조인트와 맞춤).
/// 아이템 프리팹 안의 빈 자식에 붙임. VR에서 오른손에 들면 이 오브젝트의 위치·회전이
/// 손바닥 조인트(주먹 구멍 중심)와 같아지도록 아이템이 놓이고, 손가락은 아래 굽힘 값으로 쥠.
///
/// 축: +Z = 주먹 구멍 축(엄지·검지 쪽), −X = 손바닥이 닿는 쪽, +Y = 손목 쪽.
/// 오브젝트를 선택하면 씬 뷰에 반투명 손(이 값으로 쥔 모습)과 추정 레이저 방향(노란 선)이 보임 —
/// 손 모양을 보면서 위치·회전·굽힘을 맞추면 됨. 데스크톱·월드 배치에는 영향 없음(VR에서만 읽음).
/// </summary>
public class VRGripPoint : MonoBehaviour
{
    [Tooltip("검지 굽힘 (0 편 상태 ~ 1 꽉 쥠)")]
    [Range(0f, 1f)] public float indexCurl = 0.6f;
    [Tooltip("중지·약지·새끼 굽힘")]
    [Range(0f, 1f)] public float fingersCurl = 0.68f;
    [Tooltip("엄지 굽힘")]
    [Range(0f, 1f)] public float thumbCurl = 0.7f;

    [Tooltip("렌즈(빛·캠코더 렌즈)가 모델에 고정: 이 조인트의 −Z 방향(위 = −Y). 끄면 캠코더 렌즈 = 레이저 방향")]
    public bool lensOnPinkySide;

    [Header("쥐는 방법 여러 가지 (월드에서 집을 때 손 자세에 가장 가까운 것)")]
    [Tooltip("앞뒤를 뒤집어서도 쥘 수 있음 (정수·역수 둘 다)")]
    public bool allowReverse;
    [Tooltip("손잡이 축(Z) 둘레로 돌려 쥘 수 있는 각도 ± (°, 180 = 어느 방향이든)")]
    [Range(0f, 180f)] public float spinRange;
    [Tooltip("손잡이 축(Z)을 따라 미끄러져 쥘 수 있는 거리 ± (조인트 로컬 단위)")]
    public float slideRange;
    [Tooltip("뒤집어 쥘 때 손잡이를 손가락 끝 쪽으로 기울이는 각도 (°) — 손전등 정수 쥐기에서 빛이 위로 뜨지 않고 앞을 비추게")]
    [Range(-60f, 60f)] public float flippedTilt;

    /// <summary>렌즈가 향하는 회전 (역수 쥐기일 때) — 앞 = −Z, 위 = −Y.</summary>
    public Quaternion LensRotation => Quaternion.LookRotation(-transform.forward, -transform.up);

    /// <summary>
    /// 기즈모용: 컨트롤러 손잡이(grip)에서 레이저(aim)까지 앞으로 숙인 각도 추정값.
    /// 실제 값은 VR 실행 때 '[VR] grip→aim' 로그로 확인.
    /// </summary>
    public const float AssumedAimPitch = 45f;

#if UNITY_EDITOR
    private static VRHandPoser gizmoPoser;
    private static Mesh gizmoMesh;
    private static Vector3 gizmoCurls = new Vector3(-1f, -1f, -1f);
    private const string GizmoHandName = "__VRGripGizmoHand";

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = Matrix4x4.identity;
        Vector3 p = transform.position;
        Quaternion r = transform.rotation;

        // 주먹 구멍 축·손바닥 쪽·추정 레이저
        Gizmos.color = new Color(0.3f, 0.6f, 1f, 1f);
        Gizmos.DrawLine(p - r * Vector3.forward * 0.06f, p + r * Vector3.forward * 0.06f);
        Gizmos.color = new Color(1f, 0.4f, 0.3f, 1f);
        Gizmos.DrawLine(p, p + r * Vector3.left * 0.03f);
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(p, p + r * Quaternion.Euler(AssumedAimPitch, 0f, 0f) * Vector3.forward * 0.4f);
        if (lensOnPinkySide)
        {
            Gizmos.color = Color.cyan; // 렌즈(빛) 방향
            Gizmos.DrawLine(p, p - r * Vector3.forward * 0.4f);
        }

        Mesh mesh = GetGizmoHandMesh(new Vector3(indexCurl, fingersCurl, thumbCurl));
        if (mesh == null) return;
        Gizmos.color = new Color(1f, 0.82f, 0.7f, 0.45f);
        Gizmos.DrawMesh(mesh, p, r, Vector3.one);
        Gizmos.color = new Color(1f, 0.82f, 0.7f, 0.15f);
        Gizmos.DrawWireMesh(mesh, p, r, Vector3.one);
    }

    /// <summary>오른손을 손바닥 조인트 = 원점·기본 회전으로 쥔 모양을 구운 메쉬.</summary>
    internal static Mesh GetGizmoHandMesh(Vector3 curls)
    {
        if (gizmoPoser == null || gizmoPoser.Instance == null)
        {
            foreach (var old in Resources.FindObjectsOfTypeAll<GameObject>())
                if (old != null && old.name == GizmoHandName && old.scene.IsValid() == false) DestroyImmediate(old);

            var prefab = Resources.Load<GameObject>(VRHandPoser.ResourcePath);
            if (prefab == null) return null;
            var go = Instantiate(prefab);
            go.name = GizmoHandName;
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var animator = go.GetComponent<Animator>();
            if (animator != null) DestroyImmediate(animator);
            gizmoPoser = VRHandPoser.Create(go);
            if (gizmoPoser == null) { DestroyImmediate(go); return null; }
            gizmoPoser.SetHandHidden(true, true);
            gizmoCurls = new Vector3(-1f, -1f, -1f);
        }

        if (gizmoMesh != null && curls == gizmoCurls) return gizmoMesh;
        gizmoCurls = curls;
        gizmoPoser.PlaceAtPalm(false, Vector3.zero, Quaternion.identity, 1f);
        gizmoPoser.SetCurls(false, curls.x, curls.y, curls.z);
        var smr = gizmoPoser.Instance.GetComponentInChildren<SkinnedMeshRenderer>();
        if (gizmoMesh == null) gizmoMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        smr.BakeMesh(gizmoMesh, true);
        // 구운 메쉬는 렌더러 로컬 — 렌더러가 원점·기본 회전이 아니면 맞춰 줌
        if (smr.transform.position != Vector3.zero || smr.transform.rotation != Quaternion.identity)
        {
            var verts = gizmoMesh.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i] = smr.transform.TransformPoint(verts[i]);
            gizmoMesh.vertices = verts;
        }
        gizmoMesh.RecalculateNormals();
        gizmoMesh.RecalculateBounds();
        return gizmoMesh;
    }
#endif
}
