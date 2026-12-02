using UnityEngine;
using UnityEngine.InputSystem.XR;

/// <summary>
/// 헤드셋이 켜져 있을 때 기존 1인칭 플레이어를 VR용으로 바꿈 (프리팹·씬은 그대로, 실행 중에만).
///
/// 실행 중 구조:
///   Player (CharacterController, 몸 방향 = 머리 방향을 따라감)
///     └ VR_HeadAnchor   ← 기존 스크립트가 '카메라'로 쓰는 기준점 (웅크리기 높이·숨기 이동은 이걸 움직임)
///         └ VR_TrackingSpace  ← 실제 방 공간. 머리가 기준점에 오도록 매 프레임 보정
///             ├ Main Camera (TrackedPoseDriver = 실제 머리)
///             ├ VR_LeftHand / VR_RightHand (컨트롤러 위치)
///             └ VR_RightAim (오른손 가리키는 방향 — 상호작용·숨는 곳 조준, 레이저 표시)
///
/// - 몸 방향이 머리 방향을 따라감 → 스틱 앞 = 보는 방향, 몸 방향 기준 판정(적 감지·숨는 곳 앞면)도 그대로 맞음
/// - 방 안에서 실제로 걸으면 몸이 따라옴 — CharacterController.Move가 아니라 캡슐 검사 후 위치를 옮겨서
///   발소리·적이 듣는 소음(둘 다 CharacterController.velocity로 판정)에 안 잡힘. 벽은 머리를 밀어냄
/// - 오른쪽 스틱 좌우 = 회전(기본 부드럽게, snapTurn 켜면 45°씩), 기준점은 항상 수평
/// - 마우스 시점·Space 뒤돌아보기·직교 손 아이템 카메라는 끔
/// </summary>
[DefaultExecutionOrder(1000)]
public class VRPlayerRig : MonoBehaviour, IVRKeepEnabledDuringPause, IVRRig
{
    [Header("회전")]
    // 회전 방식·각도·속도는 설정(GameSettings.SnapTurn / SnapTurnAngle / SmoothTurnSpeed, 설정 > VR 탭)에서 매 프레임 읽음
    [SerializeField] private float smoothTurnDeadZone = 0.25f;

    [Header("방 걷기")]
    [Tooltip("머리가 몸 중심에서 이만큼(m) 넘게 벗어나야 몸을 따라 옮김")]
    [SerializeField] private float roomScaleDeadZone = 0.02f;
    [Tooltip("헤드셋 추적이 처음 잡힌 뒤 이 시간 뒤에 키를 재서 기준을 맞춤")]
    [SerializeField] private float recenterDelay = 0.4f;

    [Header("상호작용")]
    [Tooltip("VR에서 손으로 상호작용하는 최대 거리 (m, 플레이어 크기 비례)")]
    [SerializeField] private float vrInteractionReach = 2f;

    [Header("오른손 레이저")]
    [SerializeField] private float laserLength = 1.6f;
    [SerializeField] private Color laserIdle = new Color(1f, 1f, 1f, 0.12f);
    [SerializeField] private Color laserTarget = new Color(1f, 0.85f, 0.45f, 0.75f);

    public bool IsActive { get; private set; }

    /// <summary>
    /// 지금 헤드셋 화면을 이 리그가 맡고 있는지 — VR로 바뀌었고 플레이어 카메라가 켜져 있음.
    /// 컷씬(CutscenePlayerHandoff 등)이 플레이어 카메라를 끄면 false → VRMenuRig가 컷씬 카메라를 머리 추적으로 넘겨받고,
    /// 화면 UI 변환(VRUiBridge)·UI 레이저(VRUiPointer)도 그쪽으로 넘어감.
    /// </summary>
    public bool IsPresenting => IsActive && isActiveAndEnabled && headCamera != null && headCamera.enabled;

    bool IVRRig.IsActive => IsPresenting;

    /// <summary>지금 VR로 전환된 플레이어 리그 (없으면 null) — 설정의 '정면 다시 맞추기'·메뉴 리그 넘겨주기에 씀.</summary>
    public static VRPlayerRig Current { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Current = null;
    public Transform HeadAnchor => headAnchor;
    public Transform TrackingSpace => trackingSpace;
    public Camera HeadCamera => headCamera;
    public Transform LeftHand => leftHand;
    public Transform RightHand => rightHand;
    public Transform RightAim => rightAim;
    public Transform LeftAim => leftAim;
    /// <summary>손바닥 조인트(주먹 구멍 중심, grip 아래) — 손에 든 아이템의 VRGripPoint가 여기에 맞춰짐.</summary>
    public Transform RightPalm => rightPalm;
    public Transform LeftPalm => leftPalm;

    private PlayerController playerController;
    private PlayerHidingController hiding;
    private PlayerInteractor interactor;
    private CharacterController characterController;
    private InventoryManager inventory;
    private GameObject rightHandVisual, leftHandVisual;
    private VRHandModel handModel;
    private VRHeldItemMount heldMount;
    private VRHandGrabber grabber;
    private Camera headCamera;
    private Transform headAnchor;
    private Transform trackingSpace;
    private Transform leftHand, rightHand, rightAim, leftAim, rightPalm, leftPalm;
    private LineRenderer laser;
    private Behaviour mouseLook;
    private Behaviour rearview;
    private Camera itemViewCamera;
    private readonly Collider[] overlapBuffer = new Collider[8];

    private VRComfortVignette vignette;
    private float trackedSince = -1f;
    private bool recentered;

    private void Awake()
    {
        playerController = GetComponent<PlayerController>();
        hiding = GetComponent<PlayerHidingController>();
        interactor = GetComponent<PlayerInteractor>();
        characterController = GetComponent<CharacterController>();
        inventory = GetComponent<InventoryManager>();
    }

    private void Update()
    {
        if (!IsActive)
        {
            if (GameInput.XRActive && playerController != null && playerController.cameraTransform != null)
                Activate();
            return;
        }

        if (headCamera == null) return;

        KeepDesktopLookOff();
        HandleTurn();
        UpdateHandVisuals();
    }

    private void UpdateHandVisuals()
    {
        // 손 모델이 있으면 임시 블록은 안 씀
        if (handModel != null && handModel.IsReady) return;
        // 오른손에 아이템을 들고 있으면 임시 블록 손은 숨김. 컷씬이 화면을 맡은 동안은 양손 다 숨김
        if (rightHandVisual == null) return;
        bool presenting = IsPresenting;
        bool holding = (heldMount != null && heldMount.HoldingItem && !heldMount.ViewHidden) || (grabber != null && grabber.IsHoldingObject);
        bool showRight = presenting && !holding;
        if (rightHandVisual.activeSelf != showRight) rightHandVisual.SetActive(showRight);
        if (leftHandVisual != null && leftHandVisual.activeSelf != presenting) leftHandVisual.SetActive(presenting);
    }

    private void LateUpdate()
    {
        if (!IsActive || headCamera == null) return;

        // 스크립트가 기준점을 기울였어도(컷씬 시선·숨는 곳 각도) 세상은 수평 유지 — 좌우 방향만 남김
        headAnchor.rotation = Quaternion.Euler(0f, headAnchor.eulerAngles.y, 0f);

        UpdateLaser();

        if (!recentered)
        {
            TryRecenter();
            return;
        }

        if (!IsFreeMoving()) return;

        FollowHeadYaw();
        FollowHeadPosition();
    }

    // ── 켜기 ─────────────────────────────────────────────

    private void Activate()
    {
        Transform cam = playerController.cameraTransform;
        headCamera = cam.GetComponent<Camera>();
        if (headCamera == null)
        {
            Debug.LogWarning("[VR] 플레이어 카메라에 Camera가 없어 VR로 바꾸지 못함: " + cam.name);
            enabled = false;
            return;
        }

        Vector3 eyeLocal = cam.localPosition;

        headAnchor = new GameObject("VR_HeadAnchor").transform;
        headAnchor.SetParent(transform, false);
        headAnchor.localPosition = new Vector3(0f, eyeLocal.y, 0f);
        headAnchor.localRotation = Quaternion.identity;

        trackingSpace = new GameObject("VR_TrackingSpace").transform;
        trackingSpace.SetParent(headAnchor, false);

        cam.SetParent(trackingSpace, false);
        cam.localPosition = Vector3.zero;
        cam.localRotation = Quaternion.identity;
        cam.localScale = Vector3.one;
        AddPoseDriver(cam.gameObject, "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation", "<XRHMD>/trackingState");

        leftHand = CreateHand("VR_LeftHand", "LeftHand", "devicePosition", "deviceRotation");
        rightHand = CreateHand("VR_RightHand", "RightHand", "devicePosition", "deviceRotation");
        rightAim = CreateHand("VR_RightAim", "RightHand", "pointerPosition", "pointerRotation");
        leftAim = CreateHand("VR_LeftAim", "LeftHand", "pointerPosition", "pointerRotation");
        rightPalm = VRHandModel.CreatePalmJoint(rightHand, "VR_RightPalm");
        leftPalm = VRHandModel.CreatePalmJoint(leftHand, "VR_LeftPalm");
        leftHandVisual = AddHandVisual(leftHand);
        rightHandVisual = AddHandVisual(rightHand);
        laser = CreateLaser(rightAim);

        // 기존 스크립트가 움직이던 '카메라'는 이제 기준점, 조준은 오른손
        playerController.cameraTransform = headAnchor;
        if (hiding != null)
        {
            hiding.playerCamera = headAnchor;
            hiding.aimTransform = rightAim;
        }
        if (interactor != null) interactor.aimTransform = rightAim;

        mouseLook = cam.GetComponent<MouseLook>();
        rearview = cam.GetComponent<RearviewCamera>();
        var equipment = GetComponent<EquipmentViewController>();
        if (equipment != null) itemViewCamera = equipment.ItemViewCamera;
        KeepDesktopLookOff();

        // 손에 든 아이템(손전등 등)을 오른손에
        var mount = GetComponent<VRHeldItemMount>();
        if (mount == null) mount = gameObject.AddComponent<VRHeldItemMount>();
        mount.Init(rightPalm, rightAim, headCamera);
        heldMount = mount;

        // 오른손으로 월드 아이템 집기
        grabber = GetComponent<VRHandGrabber>();
        if (grabber == null) grabber = gameObject.AddComponent<VRHandGrabber>();
        var panel = GetComponent<VRLeftInventory>();
        if (panel == null) panel = gameObject.AddComponent<VRLeftInventory>();
        grabber.Init(this, mount, panel);
        panel.Init(this, mount, grabber);

        // 손 모델 (PolyOne) — 있으면 임시 블록 손 대신
        handModel = GetComponent<VRHandModel>();
        if (handModel == null) handModel = gameObject.AddComponent<VRHandModel>();
        handModel.Init(this, leftHand, rightHand, leftPalm, rightPalm, mount, grabber);
        if (handModel.IsReady)
        {
            leftHandVisual.SetActive(false);
            rightHandVisual.SetActive(false);
        }

        // 캠코더를 얼굴로 가져가면 시야 전체가 뷰파인더
        var viewfinder = GetComponent<VRCamcorderViewfinder>();
        if (viewfinder == null) viewfinder = gameObject.AddComponent<VRCamcorderViewfinder>();
        viewfinder.Init(this, mount);

        // 화면 UI(자막·안내·메뉴 등)를 눈앞 판으로
        var uiBridge = GetComponent<VRUiBridge>();
        if (uiBridge == null) uiBridge = gameObject.AddComponent<VRUiBridge>();
        uiBridge.Init(this);

        // 체력·스태미나는 왼손목 밴드로
        var wrist = GetComponent<VRWristStatus>();
        if (wrist == null) wrist = gameObject.AddComponent<VRWristStatus>();
        wrist.Init(this);

        // 상호작용 문구는 레이저 끝에
        var label = GetComponent<VRInteractionLabel>();
        if (label == null) label = gameObject.AddComponent<VRInteractionLabel>();
        label.Init(this);

        // 메뉴 버튼은 레이저로 가리키고 트리거
        var uiPointer = GetComponent<VRUiPointer>();
        if (uiPointer == null) uiPointer = gameObject.AddComponent<VRUiPointer>();
        uiPointer.Init(this, uiBridge);

        // 팁·일지를 보는 동안 시간 정지 + 주변 블러
        var modalView = GetComponent<VRModalView>();
        if (modalView == null) modalView = gameObject.AddComponent<VRModalView>();
        modalView.Init(this);

        // 상호작용은 손 닿는 거리까지만 (손 레이저로 5m 밖까지 다 되던 것)
        PlayerInteractor.VRReach = vrInteractionReach * Mathf.Abs(transform.lossyScale.y);

        // 이동·회전 중 시야 가장자리를 어둡게 (멀미 방지, 설정 > VR > 시야 좁힘)
        vignette = GetComponent<VRComfortVignette>();
        if (vignette == null) vignette = gameObject.AddComponent<VRComfortVignette>();
        vignette.Init(this);

        // 손이 눈 가까이 오므로 근평면을 당김
        headCamera.nearClipPlane = Mathf.Min(headCamera.nearClipPlane, 0.02f);

        IsActive = true;
        Current = this;
        Debug.Log("[VR] 플레이어를 VR 모드로 전환: " + name);
    }

    private Transform CreateHand(string name, string hand, string positionControl, string rotationControl)
    {
        var t = new GameObject(name).transform;
        t.SetParent(trackingSpace, false);
        string device = "<XRController>{" + hand + "}/";
        AddPoseDriver(t.gameObject, device + positionControl, device + rotationControl, device + "trackingState");
        return t;
    }

    private static void AddPoseDriver(GameObject go, string position, string rotation, string tracking)
    {
        var driver = go.AddComponent<TrackedPoseDriver>();
        driver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        driver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        driver.positionInput = new UnityEngine.InputSystem.InputActionProperty(
            new UnityEngine.InputSystem.InputAction(go.name + " Position", binding: position, expectedControlType: "Vector3"));
        driver.rotationInput = new UnityEngine.InputSystem.InputActionProperty(
            new UnityEngine.InputSystem.InputAction(go.name + " Rotation", binding: rotation, expectedControlType: "Quaternion"));
        driver.trackingStateInput = new UnityEngine.InputSystem.InputActionProperty(
            new UnityEngine.InputSystem.InputAction(go.name + " Tracking", binding: tracking, expectedControlType: "Integer"));
    }

    private static GameObject AddHandVisual(Transform hand)
    {
        // 임시 손 모양(블록) — 아이템 집기 단계에서 교체
        var vis = GameObject.CreatePrimitive(PrimitiveType.Cube);
        vis.name = "Visual";
        Destroy(vis.GetComponent<Collider>());
        vis.transform.SetParent(hand, false);
        vis.transform.localScale = new Vector3(0.045f, 0.045f, 0.11f);
        var r = vis.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.material.color = new Color(0.55f, 0.5f, 0.45f);
        return vis;
    }

    private LineRenderer CreateLaser(Transform aim)
    {
        var lr = aim.gameObject.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.widthMultiplier = 0.004f;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.material = new Material(Shader.Find("Sprites/Default"));
        return lr;
    }

    private void KeepDesktopLookOff()
    {
        // 컷씬 넘김·숨기 해제 때 다른 스크립트가 다시 켜므로 매 프레임 끔
        if (mouseLook != null && mouseLook.enabled) mouseLook.enabled = false;
        if (rearview != null && rearview.enabled) rearview.enabled = false;
        // 직교 손 아이템 카메라는 VR에서 깨짐 — 손에 쥐는 방식으로 바꿀 때까지 끔
        if (itemViewCamera != null && itemViewCamera.enabled) itemViewCamera.enabled = false;
    }

    // ── 기준 맞추기 ──────────────────────────────────────

    private void TryRecenter()
    {
        bool tracked = headCamera.transform.localPosition.sqrMagnitude > 0.0001f;
        if (!tracked) { trackedSince = -1f; return; }
        if (trackedSince < 0f) trackedSince = Time.unscaledTime;
        if (Time.unscaledTime - trackedSince < recenterDelay) return;
        Recenter();
    }

    /// <summary>지금 머리 위치·방향을 기준점(게임 눈높이·몸 정면)에 맞춤. 서 있는 자세에서 부르기.</summary>
    public void Recenter()
    {
        if (!IsActive) return;
        Transform cam = headCamera.transform;

        float headYawInSpace = Quaternion.LookRotation(Flat(cam.localRotation * Vector3.forward)).eulerAngles.y;
        trackingSpace.localRotation = Quaternion.Euler(0f, -headYawInSpace, 0f);

        Vector3 headInAnchor = headAnchor.InverseTransformPoint(cam.position);
        trackingSpace.localPosition -= headInAnchor;

        recentered = true;

        // 실제 컨트롤러의 손잡이(grip)→레이저(aim) 각도 — VRGripPoint.AssumedAimPitch(쥐는 곳 기울기 기준) 확인용
        if (rightHand != null && rightAim != null)
        {
            Vector3 rel = (Quaternion.Inverse(rightHand.rotation) * rightAim.rotation).eulerAngles;
            Debug.Log("[VR] grip→aim 상대 회전 (오른손): " + rel.ToString("F1") + " — 쥐는 곳 기울기 추정값 " + VRGripPoint.AssumedAimPitch + "°");
        }
    }

    // ── 매 프레임 ────────────────────────────────────────

    private bool IsFreeMoving()
    {
        if (characterController == null || !characterController.enabled) return false;
        if (playerController == null || !playerController.enabled) return false;
        if (hiding != null && hiding.isHiding) return false;
        return true;
    }

    private void HandleTurn()
    {
        if (!recentered || !IsFreeMoving()) return;

        if (GameSettings.SnapTurn)
        {
            int turn = GameInput.TurnStep;
            if (turn != 0)
            {
                transform.Rotate(0f, turn * GameSettings.SnapTurnAngle, 0f, Space.World);
                if (vignette != null) vignette.NotifySnapTurn();
            }
            return;
        }

        float x = GameInput.TurnAxis;
        if (Mathf.Abs(x) < smoothTurnDeadZone) return;
        float k = (Mathf.Abs(x) - smoothTurnDeadZone) / (1f - smoothTurnDeadZone);
        transform.Rotate(0f, Mathf.Sign(x) * k * GameSettings.SmoothTurnSpeed * Time.deltaTime, 0f, Space.World);
    }

    private void FollowHeadYaw()
    {
        Transform cam = headCamera.transform;
        float delta = Mathf.DeltaAngle(transform.eulerAngles.y, Quaternion.LookRotation(Flat(cam.forward)).eulerAngles.y);
        if (Mathf.Abs(delta) < 0.01f) return;

        Vector3 pivot = headAnchor.InverseTransformPoint(cam.position);
        transform.Rotate(0f, delta, 0f, Space.World);
        headAnchor.rotation = Quaternion.Euler(0f, headAnchor.eulerAngles.y, 0f);

        // 몸이 돈 만큼 트래킹 공간을 머리 기준으로 되돌려 시야는 그대로
        Quaternion back = Quaternion.Euler(0f, -delta, 0f);
        trackingSpace.localRotation = back * trackingSpace.localRotation;
        trackingSpace.localPosition = pivot + back * (trackingSpace.localPosition - pivot);
    }

    private void FollowHeadPosition()
    {
        Vector3 headInAnchor = headAnchor.InverseTransformPoint(headCamera.transform.position);
        Vector3 offset = new Vector3(headInAnchor.x, 0f, headInAnchor.z);
        if (offset.magnitude < roomScaleDeadZone) return;

        // 머리는 항상 기준점으로 되돌리고, 몸은 막히지 않은 만큼만 옮김 (막힌 만큼은 머리가 밀려남)
        Vector3 worldDelta = headAnchor.TransformVector(offset);
        trackingSpace.localPosition -= offset;
        MoveBodyWithoutVelocity(worldDelta);
    }

    /// <summary>
    /// CharacterController.Move를 쓰면 velocity가 바뀌어 발소리·소음으로 잡히므로,
    /// 캡슐로 앞을 검사해 막히지 않는 만큼만 위치를 직접 옮김.
    /// </summary>
    private void MoveBodyWithoutVelocity(Vector3 worldDelta)
    {
        float distance = worldDelta.magnitude;
        if (distance < 1e-5f) return;

        Vector3 dir = worldDelta / distance;
        GetCapsule(out Vector3 p1, out Vector3 p2, out float radius);
        int mask = Physics.DefaultRaycastLayers & ~(1 << gameObject.layer);
        float skin = characterController.skinWidth;

        if (Physics.CapsuleCast(p1, p2, radius, dir, out RaycastHit hit, distance + skin, mask, QueryTriggerInteraction.Ignore)
            && !hit.collider.transform.IsChildOf(transform))
        {
            distance = Mathf.Max(0f, hit.distance - skin);
        }

        if (distance <= 0f) return;
        transform.position += dir * distance;
        Physics.SyncTransforms();
    }

    private void GetCapsule(out Vector3 p1, out Vector3 p2, out float radius)
    {
        Vector3 scale = transform.lossyScale;
        float horizontalScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        radius = characterController.radius * horizontalScale;
        float height = Mathf.Max(characterController.height * Mathf.Abs(scale.y), radius * 2f);
        Vector3 center = transform.TransformPoint(characterController.center);
        float half = height * 0.5f - radius;
        // 발 쪽은 계단·문턱에 걸리지 않게 stepOffset만큼 올려서 검사
        float stepLift = Mathf.Min(characterController.stepOffset * Mathf.Abs(scale.y), half);
        p1 = center + Vector3.up * (-half + stepLift);
        p2 = center + Vector3.up * half;
    }

    private EquipmentViewController equipmentView;
    private float heldLightOnAt = -10f;

    /// <summary>
    /// 오른손에 든 장비(손전등)의 빛이 켜져 있는지. 저배터리 깜빡임으로 잠깐 꺼져도 레이저가 번쩍이지 않게 0.4초 유지.
    /// (레이저가 숨어도 조준·상호작용 판정은 그대로 오른손 방향)
    /// </summary>
    private bool IsHeldLightOn()
    {
        if (inventory == null || heldMount == null || !heldMount.HoldingItem || inventory.IsCamcorderHeld()) return false;
        if (equipmentView == null) equipmentView = GetComponent<EquipmentViewController>();
        if (equipmentView != null && inventory.GetSelectedItem() is Equipment equipment
            && equipmentView.TryGetEquipmentLight(equipment, out Light light) && light != null && light.enabled)
        {
            heldLightOnAt = Time.unscaledTime;
            return true;
        }

        return Time.unscaledTime - heldLightOnAt < 0.4f && inventory.GetSelectedItem() is Equipment;
    }

    private void UpdateLaser()
    {
        if (laser == null || rightAim == null) return;

        var viewfinder = GetComponent<VRCamcorderViewfinder>();
        var uiPointer = GetComponent<VRUiPointer>();
        bool canAim = interactor != null && interactor.isActiveAndEnabled && (hiding == null || !hiding.isHiding)
                      && (viewfinder == null || !viewfinder.GazeAiming) // 캠코더를 눈에 댄 동안은 시선 가운데 조준점
                      && (uiPointer == null || !uiPointer.IsPointingUi)
                      && !IsHeldLightOn(); // 손전등을 켜 둔 동안은 빛이 조준선 역할 — 레이저 숨김 (2026-11-30 사용자 요청)
        laser.enabled = canAim;
        if (!canAim) return;

        bool hasTarget = interactor.CurrentTarget != null;
        float length = laserLength * Mathf.Abs(transform.lossyScale.y);
        if (interactor.CurrentHitCollider != null) length = Mathf.Min(length, interactor.CurrentHitDistance);

        // 왼손 인벤토리가 열려 있으면 레이저는 칸을 가리킴
        var panel = GetComponent<VRLeftInventory>();
        if (panel != null && panel.IsOpen)
        {
            hasTarget = panel.TryGetLaserHit(out float panelDistance, out bool onCell);
            if (hasTarget) length = panelDistance;
            hasTarget = hasTarget && onCell;
        }

        Vector3 start = rightAim.position;
        laser.SetPosition(0, start);
        laser.SetPosition(1, start + rightAim.forward * length);
        Color c = hasTarget ? laserTarget : laserIdle;
        laser.startColor = c;
        laser.endColor = new Color(c.r, c.g, c.b, hasTarget ? c.a : 0f);
    }

    private void OnDestroy()
    {
        if (IsActive) PlayerInteractor.VRReach = 0f;
        if (Current == this) Current = null;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized;
    }
}
