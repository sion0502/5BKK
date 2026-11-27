using UnityEngine;

/// <summary>
/// 손가락 감싸기(VRHandPoser.SolveWrap)용 '쥔 물건의 충돌 대리' — 물건 모델의 메쉬마다 충돌체를 만들어
/// 맵 아래 먼 곳(Origin)에 물건 기준 좌표 그대로 둠(메쉬 모양 그대로, 오목 허용). 손가락 마디를 물건 기준 좌표로 바꿔 거기서 겹침 검사.
/// 실제 물건은 손에 든 동안 충돌체가 꺼져 있거나(월드 물건) 아예 없어서(손 아이템 뷰) 이렇게 따로 둠.
/// 레이어 Ignore Raycast + 먼 곳이라 게임의 다른 레이캐스트·물리와 안 섞임.
/// 메쉬가 Read/Write 꺼진 빌드에선 메쉬 경계 상자로 대신.
/// </summary>
public class VRGripProxy
{
    private static readonly Vector3 Origin = new Vector3(0f, -5000f, 0f);
    private const int ProxyLayer = 2; // Ignore Raycast

    private GameObject root;
    private Transform source;
    private float sourceScale = 1f;

    public Transform Source => source;
    public bool IsValid => root != null && source != null;

    /// <summary>source(물건 기준 오브젝트) 아래 보이는 메쉬로 대리 충돌체를 만듦. 메쉬가 없으면 null.</summary>
    public static VRGripProxy Build(Transform source)
    {
        if (source == null) return null;
        var proxy = new VRGripProxy { source = source };
        Vector3 ls = source.lossyScale;
        proxy.sourceScale = Mathf.Max(1e-4f, (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f);

        proxy.root = new GameObject("__VRGripProxy") { hideFlags = HideFlags.HideAndDontSave, layer = ProxyLayer };
        proxy.root.transform.position = Origin;
        Matrix4x4 toSource = source.worldToLocalMatrix;

        int count = 0;
        foreach (var renderer in source.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer.enabled) continue;
            if (renderer.GetComponentInParent<Canvas>() != null) continue; // 화면 글자·UI
            Mesh mesh = null;
            if (renderer is MeshRenderer)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                mesh = filter != null ? filter.sharedMesh : null;
            }
            else if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            if (mesh == null) continue;

            Matrix4x4 m = toSource * renderer.transform.localToWorldMatrix;
            var go = new GameObject(renderer.name) { hideFlags = HideFlags.HideAndDontSave, layer = ProxyLayer };
            go.transform.SetParent(proxy.root.transform, false);
            go.transform.localPosition = m.GetPosition();
            go.transform.localRotation = m.rotation;
            go.transform.localScale = m.lossyScale;

            bool useMesh = renderer is MeshRenderer && (mesh.isReadable || Application.isEditor) && mesh.vertexCount >= 4;
            if (useMesh)
            {
                var mc = go.AddComponent<MeshCollider>();
                // 오목 그대로 — 볼록으로 감싸면 머리가 넓은 손전등은 몸통 위에 비스듬한 가짜 면이 생겨
                // 손가락이 허공에서 멈추거나(새끼 빠짐) 엄지가 '안에서 시작'으로 보여 뚫고 지나갔음.
                // 리지드바디 없는 정적 충돌체라 오목이어도 CheckCapsule이 됨(표면과 겹칠 때만 잡힘)
                mc.convex = false;
                mc.sharedMesh = mesh;
            }
            else
            {
                var box = go.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = mesh.bounds.size;
            }
            count++;
        }

        if (count == 0)
        {
            proxy.Dispose();
            return null;
        }
        Physics.SyncTransforms();
        return proxy;
    }

    /// <summary>손가락 마디 캡슐(월드)이 물건과 겹치는지.</summary>
    public bool SegmentHits(Vector3 aWorld, Vector3 bWorld, float radiusWorld)
    {
        if (!IsValid) return false;
        Vector3 a = Origin + source.InverseTransformPoint(aWorld);
        Vector3 b = Origin + source.InverseTransformPoint(bWorld);
        return Physics.CheckCapsule(a, b, radiusWorld / sourceScale, 1 << ProxyLayer, QueryTriggerInteraction.Ignore);
    }

    public void Dispose()
    {
        if (root == null) return;
        root.SetActive(false); // 같은 자리에 새 대리를 바로 만들 수 있게 즉시 빼 둠(Destroy는 프레임 끝)
        if (Application.isPlaying) Object.Destroy(root);
        else Object.DestroyImmediate(root);
        root = null;
    }
}
