using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 플레이어(VRPlayerRig)가 없는 곳 — 메인 메뉴·인트로 컷씬 등 — 에서 쓰는 VR 머리·손.
/// VR이 켜지면(VRSession) 하나 만들어 씬을 넘어 유지하고, VR로 전환된 플레이어가 생기면 그쪽에 넘겨줌.
///
/// 동작:
///  · 지금 화면을 그리던 카메라(메뉴 카메라·인트로 카메라·컷씬 카메라)를 찾아 끄고, 그 위치·좌우 방향을 따라가는
///    머리 추적 카메라로 대신 그림 — 원래 카메라는 스크립트·타임라인이 그대로 움직이므로 연출은 유지되고 고개만 돌릴 수 있음
///  · 화면 UI(메뉴·설정·대화상자·암전)는 VRUiBridge로 눈앞 판, 오른손 레이저(VRUiPointer)+트리거로 누름
///  · 메뉴 버튼(왼손) = ESC (패널 닫기) — GameInput.PausePressed
///  · 플레이어 카메라(PlayerController 아래)는 훔치지 않음 — VRPlayerRig가 그 카메라를 머리로 씀
/// </summary>
[DefaultExecutionOrder(1500)]
public class VRMenuRig : MonoBehaviour, IVRRig
{
    private const float LaserLength = 3f;

    public static VRMenuRig Instance { get; private set; }

    public bool IsActive { get; private set; }
    public Camera HeadCamera => headCamera;
    public Transform TrackingSpace => trackingSpace;
    public Transform RightAim => rightAim;

    private Transform anchor;
    private Transform trackingSpace;
    private Camera headCamera;
    private Transform rightHand, leftHand, rightAim;
    private LineRenderer idleLaser;
    private VRUiBridge bridge;
    private VRUiPointer pointer;
    private VRHandModel hands;
    private Camera followed;
    private bool recentered;
    private float trackedSince = -1f;
    private int uiLayer = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    public static VRMenuRig Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("VR_MenuRig");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<VRMenuRig>();
        Instance.Build();
        return Instance;
    }

    /// <summary>VR을 끌 때 — 판을 되돌리고 따라가던 카메라를 다시 켬.</summary>
    public static void Shutdown()
    {
        if (Instance == null) return;
        Instance.StandDown(restoreFollowed: true);
        Destroy(Instance.gameObject);
        Instance = null;
    }

    private void Build()
    {
        uiLayer = LayerMask.NameToLayer("UI");

        anchor = new GameObject("VR_MenuAnchor").transform;
        anchor.SetParent(transform, false);
        trackingSpace = new GameObject("VR_TrackingSpace").transform;
        trackingSpace.SetParent(anchor, false);

        var camGo = new GameObject("VR_MenuHeadCamera");
        camGo.transform.SetParent(trackingSpace, false);
        headCamera = camGo.AddComponent<Camera>();
        headCamera.stereoTargetEye = StereoTargetEyeMask.Both;
        headCamera.nearClipPlane = 0.02f;
        headCamera.enabled = false;
        camGo.AddComponent<UniversalAdditionalCameraData>();
        AddPoseDriver(camGo, "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation", "<XRHMD>/trackingState");

        rightHand = CreateTracked("VR_RightHand", "RightHand", "devicePosition", "deviceRotation");
        leftHand = CreateTracked("VR_LeftHand", "LeftHand", "devicePosition", "deviceRotation");
        rightAim = CreateTracked("VR_RightAim", "RightHand", "pointerPosition", "pointerRotation");
        // 손 모델 (게임 중과 같은 VRHands — 2026-11-30, 예전엔 인트로·메뉴에서 상자 모양). 손 에셋이 없는 PC면 예전 상자
        Transform leftPalm = VRHandModel.CreatePalmJoint(leftHand, "VR_LeftPalm");
        Transform rightPalm = VRHandModel.CreatePalmJoint(rightHand, "VR_RightPalm");
        hands = gameObject.AddComponent<VRHandModel>();
        hands.Init(this, leftHand, rightHand, leftPalm, rightPalm, null, null);
        if (!hands.IsReady)
        {
            AddControllerBlock(rightHand);
            AddControllerBlock(leftHand);
        }

        idleLaser = rightAim.gameObject.AddComponent<LineRenderer>();
        idleLaser.useWorldSpace = true;
        idleLaser.positionCount = 2;
        idleLaser.widthMultiplier = 0.004f;
        idleLaser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        idleLaser.receiveShadows = false;
        idleLaser.material = new Material(Shader.Find("Sprites/Default"));
        if (uiLayer >= 0) rightAim.gameObject.layer = uiLayer;
        idleLaser.enabled = false;

        bridge = gameObject.AddComponent<VRUiBridge>();
        pointer = gameObject.AddComponent<VRUiPointer>();
        bridge.Init(this);
        pointer.Init(this, bridge);
    }

    private Transform CreateTracked(string name, string hand, string positionControl, string rotationControl)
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

    private void AddControllerBlock(Transform hand)
    {
        // 메뉴에선 손 모델 대신 작은 컨트롤러 모양만 (어디를 가리키는지 알 수 있게)
        var vis = GameObject.CreatePrimitive(PrimitiveType.Cube);
        vis.name = "Visual";
        Destroy(vis.GetComponent<Collider>());
        vis.transform.SetParent(hand, false);
        vis.transform.localScale = new Vector3(0.04f, 0.04f, 0.1f);
        if (uiLayer >= 0) vis.layer = uiLayer; // 메뉴 판과 같은 UI 카메라로 — 어두운 배경·후처리와 무관하게 보이게
        var r = vis.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.material = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.55f, 0.5f, 0.45f, 1f) };
    }

    // ── 매 프레임 ────────────────────────────────────────

    private void LateUpdate()
    {
        // 플레이어 카메라가 켜져 있을 때만 플레이어 리그에 맡김 — 컷씬이 플레이어 카메라를 끄면 여기서 컷씬 카메라를 따라감
        bool playerHasIt = VRPlayerRig.Current != null && VRPlayerRig.Current.IsPresenting;
        if (!VRSession.IsOn || playerHasIt)
        {
            if (IsActive) StandDown(restoreFollowed: false);
            return;
        }

        Camera candidate = FindRenderingCamera();
        if (candidate != null && candidate != followed) Follow(candidate);
        if (followed == null)
        {
            // 따라갈 카메라가 없음 (씬 전환 중 등) — 마지막 자리를 그대로 보여 줌
            if (!IsActive) return;
        }
        else
        {
            if (followed.enabled) followed.enabled = false; // 스크립트가 다시 켜면 다시 끔
            anchor.SetPositionAndRotation(followed.transform.position,
                Quaternion.Euler(0f, followed.transform.eulerAngles.y, 0f));
        }

        if (!IsActive)
        {
            IsActive = true;
            headCamera.enabled = true;
        }

        if (!recentered) TryRecenter();
        UpdateIdleLaser();

        // 패널 닫기 (메인 메뉴의 ESC 처리는 MainMenuController가 GameInput.PausePressed로 읽음)
    }

    /// <summary>지금 헤드셋에 그려질 카메라 — 켜진 Base 카메라 중 우리 것·플레이어 것·텍스처용이 아닌 것, depth가 가장 큰 것.</summary>
    private Camera FindRenderingCamera()
    {
        Camera best = null;
        foreach (Camera cam in Camera.allCameras) // 켜진 카메라만
        {
            if (cam == headCamera || cam.transform.IsChildOf(transform)) continue;
            if (cam.targetTexture != null || cam.stereoTargetEye == StereoTargetEyeMask.None) continue;
            var data = cam.GetUniversalAdditionalCameraData();
            if (data != null && data.renderType != CameraRenderType.Base) continue;
            if (cam.GetComponentInParent<PlayerController>(true) != null) continue;
            if (best == null || cam.depth > best.depth) best = cam;
        }

        return best;
    }

    private void Follow(Camera cam)
    {
        ReturnFollowed(force: false);
        followed = cam;
        followed.enabled = false;

        headCamera.clearFlags = cam.clearFlags;
        headCamera.backgroundColor = cam.backgroundColor;
        headCamera.cullingMask = cam.cullingMask;
        if (uiLayer >= 0) headCamera.cullingMask &= ~(1 << uiLayer); // UI는 VR_UiCamera가
        int handLayer = LayerMask.NameToLayer("PickupItem");
        if (handLayer >= 0) headCamera.cullingMask |= 1 << handLayer; // 손 모델 (따라가는 카메라가 이 레이어를 안 그려도)
        headCamera.farClipPlane = cam.farClipPlane;
        headCamera.depth = cam.depth;

        var src = cam.GetUniversalAdditionalCameraData();
        var dst = headCamera.GetUniversalAdditionalCameraData();
        if (src != null && dst != null)
        {
            dst.renderPostProcessing = src.renderPostProcessing;
            dst.antialiasing = src.antialiasing;
            dst.volumeLayerMask = src.volumeLayerMask;
            dst.renderShadows = src.renderShadows;
            dst.requiresDepthTexture = src.requiresDepthTexture;
            dst.requiresColorTexture = src.requiresColorTexture;
        }

        Debug.Log("[VR] 메뉴 리그가 카메라를 따라감: " + cam.name + " (" + cam.gameObject.scene.name + ")");
    }

    private void StandDown(bool restoreFollowed)
    {
        if (bridge != null) bridge.ReleaseAll();
        ReturnFollowed(force: restoreFollowed);
        followed = null;
        if (headCamera != null) headCamera.enabled = false;
        if (idleLaser != null) idleLaser.enabled = false;
        IsActive = false;
        recentered = false;
        trackedSince = -1f;
    }

    /// <summary>
    /// 꺼 뒀던 카메라를 놓아줄 때 Camera.enabled를 되돌릴지.
    ///  · force(VR 끔): 항상 되켬
    ///  · 아니면 그 오브젝트가 이미 꺼져(SetActive(false)) 있을 때만 — 스크립트가 오브젝트째 끈 것이니 우리가 끈 enabled만 원래대로
    ///    (안 하면 다음 컷씬에서 오브젝트를 다시 켜도 카메라가 꺼진 채라 화면이 안 나옴)
    ///  · 오브젝트가 켜져 있으면 그대로 둠 — 스크립트가 enabled로 끈 것일 수 있고, 되켜면 플레이어 화면 위에 덮어 그림
    /// </summary>
    private void ReturnFollowed(bool force)
    {
        if (followed == null) return;
        if (force || !followed.gameObject.activeInHierarchy) followed.enabled = true;
    }

    private void TryRecenter()
    {
        bool tracked = headCamera.transform.localPosition.sqrMagnitude > 0.0001f;
        if (!tracked) { trackedSince = -1f; return; }
        if (trackedSince < 0f) trackedSince = Time.unscaledTime;
        if (Time.unscaledTime - trackedSince < 0.4f) return;
        Recenter();
    }

    /// <summary>지금 머리 위치·방향을 따라가는 카메라 자리·정면에 맞춤.</summary>
    public void Recenter()
    {
        if (headCamera == null) return;
        Transform cam = headCamera.transform;
        Vector3 f = cam.localRotation * Vector3.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
        float yaw = Quaternion.LookRotation(f.normalized).eulerAngles.y;
        trackingSpace.localRotation = Quaternion.Euler(0f, -yaw, 0f);
        trackingSpace.localPosition = Vector3.zero;
        trackingSpace.localPosition = -anchor.InverseTransformPoint(cam.position);
        recentered = true;
    }

    private void UpdateIdleLaser()
    {
        // UI를 가리킬 땐 VRUiPointer가 노란 레이저를 그림 — 그 밖엔 흐린 레이저로 손 방향만
        bool show = pointer == null || !pointer.IsPointingUi;
        idleLaser.enabled = show;
        if (!show) return;
        float scale = Mathf.Abs(trackingSpace.lossyScale.y);
        Vector3 start = rightAim.position;
        idleLaser.SetPosition(0, start);
        idleLaser.SetPosition(1, start + rightAim.forward * LaserLength * scale);
        idleLaser.startColor = new Color(1f, 1f, 1f, 0.25f);
        idleLaser.endColor = new Color(1f, 1f, 1f, 0f);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
