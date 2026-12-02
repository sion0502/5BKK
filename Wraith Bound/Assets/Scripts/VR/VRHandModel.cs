using UnityEngine;

/// <summary>
/// VR 양손 모델 (PolyOne Free VR Hands — Resources/VR/VRHands). 자세 계산은 VRHandPoser.
///
/// 기준 = 손바닥 조인트(VR_RightPalm / VR_LeftPalm, 각 컨트롤러 grip 아래): 주먹 구멍 중심.
///   grip 포즈 원점이 실제 손이 쥔 손잡이 중심이라 기본은 grip과 같은 자리·방향, palmOffset/palmRotation으로 미세 조정.
/// 손에 든 아이템은 자기 VRGripPoint를 이 조인트에 맞추고(VRHeldItemMount·VRHandGrabber),
/// 손가락은 물건 표면에서 멈추게 감쌈(VRHandPoser.SolveWrap + VRGripProxy) — VRGripPoint의 굽힘 값은 '최대',
/// VRGripPoint가 없으면 holdCurl이 최대. 쥔 물건·쥐는 방법이 바뀔 때만 한 번 계산.
/// 평소 손가락은 그립(중지·약지·새끼)·트리거(검지)·엄지 터치로 굽힘.
/// 손은 PickupItem 레이어 — 캠코더 적외선·손전등 빛을 안 받음(눈앞 10cm라 하얗게 번졌음).
/// </summary>
[DefaultExecutionOrder(1020)]
public class VRHandModel : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [Header("손바닥 조인트 (오른손 기준 grip 로컬, 왼손은 좌우 대칭)")]
    [Tooltip("주먹 구멍 중심 위치 (m)")]
    [SerializeField] private Vector3 palmOffset = Vector3.zero;
    [Tooltip("주먹 구멍 축 회전 (°)")]
    [SerializeField] private Vector3 palmRotation = Vector3.zero;

    [Header("손가락")]
    [Tooltip("아무것도 안 누를 때 살짝 굽힘 (0~1)")]
    [SerializeField, Range(0f, 1f)] private float restCurl = 0.15f;
    [Tooltip("손가락이 따라가는 속도")]
    [SerializeField] private float curlSpeed = 18f;
    [Tooltip("쥐는 곳(VRGripPoint)이 없는 물건을 들 때 최대 굽힘 (검지·나머지·엄지) — 표면에 닿으면 그 전에 멈춤")]
    [SerializeField] private Vector3 holdCurl = new Vector3(1f, 1f, 0.9f);
    [Tooltip("손가락이 물건 표면에서 멈추게 감싸기")]
    [SerializeField] private bool wrapToSurface = true;
    [SerializeField] private string handLayerName = "PickupItem";

    private IVRRig rig; // 게임 중 VRPlayerRig, 플레이어 없는 메뉴·인트로에선 VRMenuRig (2026-11-30)
    private VRHeldItemMount heldMount;
    private VRHandGrabber grabber;
    private Transform leftGrip, rightGrip;
    private Transform leftPalm, rightPalm;
    private GameObject instance;
    private VRHandPoser poser;

    // 손가락 감싸기 결과 (쥔 물건·자세가 같으면 다시 안 함)
    private VRGripProxy wrapProxy;
    private Transform wrapRoot;
    private int wrapVersion = -1;
    private int wrapRendererCount = -1;
    private Vector3 wrapCurls;
    private Vector3[] wrapAngles;
    private readonly System.Collections.Generic.List<Renderer> rendererBuffer = new();

    public bool IsReady => poser != null;
    /// <summary>손 모델 오브젝트 (에셋이 없어 임시 블록 손이면 null) — VR 게임오버가 손만 보이게 레이어를 바꿈.</summary>
    public GameObject Instance => instance;
    public Transform RightPalm => rightPalm;
    public Transform LeftPalm => leftPalm;

    /// <summary>왼손 손목 뼈 (팔찌용). 손 모델이 없으면 null.</summary>
    public Transform LeftWrist => poser != null ? poser.Wrist(true) : null;
    /// <summary>왼손 모델 축의 월드 회전 (+Y 팔꿈치 쪽, −X 손등, +Z 엄지 쪽).</summary>
    public Quaternion LeftHandFrame => leftPalm != null ? leftPalm.rotation : Quaternion.identity;

    /// <summary>VRPlayerRig가 손 모델보다 먼저 손바닥 조인트를 만들 때 씀(아이템 장착이 먼저 초기화되므로).</summary>
    public static Transform CreatePalmJoint(Transform grip, string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(grip, false);
        return t;
    }

    public void Init(IVRRig owner, Transform leftGripPose, Transform rightGripPose, Transform leftPalmJoint, Transform rightPalmJoint,
                     VRHeldItemMount mount, VRHandGrabber handGrabber)
    {
        rig = owner;
        leftGrip = leftGripPose;
        rightGrip = rightGripPose;
        leftPalm = leftPalmJoint;
        rightPalm = rightPalmJoint;
        heldMount = mount;
        grabber = handGrabber;
        ApplyPalmOffsets();

        var prefab = Resources.Load<GameObject>(VRHandPoser.ResourcePath);
        if (prefab == null)
        {
            Debug.LogWarning("[VR] 손 모델(Resources/" + VRHandPoser.ResourcePath + ")이 없어 임시 손을 씀");
            return;
        }

        instance = Instantiate(prefab, rig.TrackingSpace, false);
        instance.name = "VR_HandModel";
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;
        var animator = instance.GetComponent<Animator>();
        if (animator != null) Destroy(animator);

        foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            smr.updateWhenOffscreen = true;  // 뼈가 따로 멀리 움직여 원래 bounds가 안 맞음
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        // 손 아이템과 같은 레이어: 눈 카메라는 그리고(VRHeldItemMount가 켬), 캠코더 IR·손전등·렌즈는 제외
        int handLayer = LayerMask.NameToLayer(handLayerName);
        SetLayerRecursive(instance, handLayer >= 0 ? handLayer : 0);

        poser = VRHandPoser.Create(instance);
        if (poser == null)
        {
            Debug.LogWarning("[VR] 손 모델 뼈를 찾지 못함");
            Destroy(instance);
            instance = null;
        }
    }

    private void ApplyPalmOffsets()
    {
        if (rightPalm != null)
        {
            rightPalm.localPosition = palmOffset;
            rightPalm.localRotation = Quaternion.Euler(palmRotation);
        }
        if (leftPalm != null)
        {
            leftPalm.localPosition = new Vector3(-palmOffset.x, palmOffset.y, palmOffset.z);
            leftPalm.localRotation = Quaternion.Euler(palmRotation.x, -palmRotation.y, -palmRotation.z);
        }
    }

    private void LateUpdate()
    {
        // 리그가 화면을 맡지 않을 때(컷씬이 플레이어 카메라를 끔·메뉴 리그가 내려놓음)는 손 숨김
        bool active = rig != null && rig.IsActive;
        if (instance != null && instance.activeSelf != active) instance.SetActive(active);
        if (!active) return;
        ApplyPalmOffsets(); // 인스펙터 조절 바로 반영
        if (poser == null) return;

        float scale = Mathf.Abs(instance.transform.lossyScale.y);
        float dt = Time.unscaledDeltaTime;

        poser.PlaceAtPalm(true, leftPalm.position, leftPalm.rotation, scale);
        poser.PlaceAtPalm(false, rightPalm.position, rightPalm.rotation, scale);

        Vector3? holding = HeldCurls(out Transform heldRoot, out int heldVersion);
        Vector3[] holdAngles = null;
        if (holding.HasValue)
            holdAngles = wrapToSurface && heldRoot != null ? WrapAngles(heldRoot, heldVersion, holding.Value, scale) : null;
        else ClearWrap();

        UpdateFingers(true, null, null, dt);
        UpdateFingers(false, holding, holdAngles, dt);
    }

    /// <summary>쥔 물건 표면에서 멈추는 손가락 각도 — 물건·쥐는 방법·모델(렌더러 수)이 바뀌면 다시 계산.</summary>
    private Vector3[] WrapAngles(Transform heldRoot, int version, Vector3 maxCurls, float scale)
    {
        heldRoot.GetComponentsInChildren(false, rendererBuffer);
        int rendererCount = rendererBuffer.Count;
        if (heldRoot == wrapRoot && version == wrapVersion && rendererCount == wrapRendererCount && maxCurls == wrapCurls)
            return wrapAngles;

        wrapRoot = heldRoot;
        wrapVersion = version;
        wrapRendererCount = rendererCount;
        wrapCurls = maxCurls;
        wrapProxy?.Dispose();
        wrapProxy = VRGripProxy.Build(heldRoot);
        wrapAngles = wrapProxy != null ? poser.SolveWrap(false, maxCurls, wrapProxy.SegmentHits, scale) : null;
        return wrapAngles;
    }

    private void ClearWrap()
    {
        if (wrapRoot == null && wrapProxy == null) return;
        wrapProxy?.Dispose();
        wrapProxy = null;
        wrapRoot = null;
        wrapVersion = -1;
        wrapAngles = null;
    }

    private void OnDestroy() => ClearWrap();

    /// <summary>오른손에 든 물건의 최대 손가락 굽힘 — 안 들었으면 null. root = 감싸기 충돌 검사할 모델(아직 자리를 안 잡았으면 null).</summary>
    private Vector3? HeldCurls(out Transform root, out int version)
    {
        VRGripPoint grip = null;
        bool holding = false;
        root = null;
        version = 0;
        if (grabber != null && grabber.IsHoldingObject)
        {
            holding = true;
            grip = grabber.HeldGripPoint;
            if (grabber.IsSettled) root = grabber.HeldObject.transform;
            version = -2; // 월드 물건은 집을 때마다 새 오브젝트(root)라 버전 불필요
        }
        else if (heldMount != null && heldMount.HoldingItem && !heldMount.ViewHidden)
        {
            holding = true;
            grip = heldMount.CurrentGripPoint;
            root = heldMount.HeldVisualRoot;
            version = heldMount.PoseVersion;
        }
        if (!holding) return null;
        return grip != null ? new Vector3(grip.indexCurl, grip.fingersCurl, grip.thumbCurl) : holdCurl;
    }

    private void UpdateFingers(bool isLeft, Vector3? holding, Vector3[] holdAngles, float dt)
    {
        float k = 1f - Mathf.Exp(-curlSpeed * dt);
        if (holdAngles != null)
        {
            for (int f = 0; f < holdAngles.Length; f++) StepAngles(isLeft, f, holdAngles[f], k);
            return;
        }

        float index, others, thumb;
        if (holding.HasValue)
        {
            index = holding.Value.x;
            others = holding.Value.y;
            thumb = holding.Value.z;
        }
        else
        {
            GameInput.ReadHandPose(isLeft, out float gripValue, out float trigger, out bool triggerTouched, out bool thumbTouched);
            index = Mathf.Lerp(restCurl, 1f, Mathf.Max(trigger, triggerTouched ? 0.3f : 0f));
            others = Mathf.Lerp(restCurl, 1f, gripValue);
            thumb = Mathf.Lerp(restCurl, 1f, thumbTouched ? 0.75f : 0.1f);
        }

        Step(isLeft, VRHandPoser.Index, index, k);
        Step(isLeft, VRHandPoser.Middle, others, k);
        Step(isLeft, VRHandPoser.Ring, others, k);
        Step(isLeft, VRHandPoser.Pinky, others, k);
        Step(isLeft, VRHandPoser.Thumb, thumb, k);
    }

    private void Step(bool isLeft, int finger, float target, float k)
    {
        StepAngles(isLeft, finger, VRHandPoser.CurlToAngles(finger, target), k);
    }

    private void StepAngles(bool isLeft, int finger, Vector3 target, float k)
    {
        poser.SetJointAngles(isLeft, finger, Vector3.Lerp(poser.GetJointAngles(isLeft, finger), target, k));
    }

    private bool rightHidden;

    /// <summary>오른손만 숨김 (캠코더를 눈에 댄 전체 화면 뷰파인더 — 눈앞을 가리므로).</summary>
    public void SetRightHandHidden(bool hidden)
    {
        if (poser == null || rightHidden == hidden) return;
        rightHidden = hidden;
        poser.SetHandHidden(false, hidden);
    }

    public void SetVisible(bool visible)
    {
        if (instance != null && instance.activeSelf != visible) instance.SetActive(visible);
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform) SetLayerRecursive(child.gameObject, layer);
    }
}
