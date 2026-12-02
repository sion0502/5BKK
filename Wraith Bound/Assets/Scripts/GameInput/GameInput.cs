using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 게임 조작 입력을 한곳에서 읽는 공용 진입점.
/// 키보드·마우스는 예전과 똑같이 옛 Input(Input.GetKey 등)을 그대로 읽고,
/// VR 컨트롤러(Quest 2, OpenXR)는 Input System 액션으로 읽어 OR로 합칩니다.
/// 컨트롤러가 없으면 VR 쪽은 항상 0/false라 기존 조작에 영향이 없습니다.
///
/// Quest 2 배치 (오른손잡이 기준)
///   왼쪽 스틱 = 이동, 왼손 트리거 = 달리기(누르는 동안)
///   오른손 그립 = 상호작용(E), 오른손 트리거 = 사용(좌클릭), A = 보조 사용(우클릭 길게)
///   B = 웅크리기(누르는 동안), X = 충전(R), Y = 캠코더 꺼내기/넣기(F), 왼손 그립 = 인벤토리(VR)
///   오른쪽 스틱 위/아래 = 휠 한 칸(아이템 전환·캠코더 줌), 좌/우 = 스냅 회전(VR), 왼손 메뉴 = 일시정지(ESC)
///   확인(자막·팁·일지 닫기) = 오른손 트리거 또는 A
/// </summary>
public static class GameInput
{
    const float StickStepThreshold = 0.7f;
    const float StickStepRelease = 0.35f;

    static InputActionMap xrMap;
    static InputAction xrMove, xrRun, xrCrouch, xrInteract, xrUse, xrAlt, xrReload, xrCamcorder, xrScroll, xrMenu, xrLeftGrip, xrGripValue;
    static InputAction[] xrHandGrip, xrHandTrigger, xrHandTriggerTouch, xrHandThumbTouch;

    static int scrollFrame = -1;
    static int scrollStep;
    static bool scrollLatched;

    /// <summary>헤드셋이 실제로 켜져 있는지 (Link 연결 + XR 초기화).</summary>
    public static bool XRActive => UnityEngine.XR.XRSettings.isDeviceActive;

    /// <summary>
    /// 두 손 컨트롤러 진동 (세기 0~1, 초). VR이 아니거나 진동을 못 하는 장치면 아무것도 안 함.
    /// 점프스케어 흔들림을 VR에선 화면 대신 진동으로 (2026-12-03).
    /// </summary>
    public static void Haptic(float amplitude, float seconds, bool left = true, bool right = true)
    {
        if (!XRActive)
            return;
        amplitude = Mathf.Clamp01(amplitude);
        if (left) SendHaptic(UnityEngine.XR.XRNode.LeftHand, amplitude, seconds);
        if (right) SendHaptic(UnityEngine.XR.XRNode.RightHand, amplitude, seconds);
    }

    private static void SendHaptic(UnityEngine.XR.XRNode node, float amplitude, float seconds)
    {
        UnityEngine.XR.InputDevice device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid && device.TryGetHapticCapabilities(out UnityEngine.XR.HapticCapabilities caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0, amplitude, seconds);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        xrMap?.Dispose();
        xrMap = null;
        scrollFrame = -1;
        scrollStep = 0;
        scrollLatched = false;
        turnFrame = -1;
        turnStep = 0;
        turnLatched = false;
        BlockXRItemUse = false;
        toggleFrame = -1;
        ResetToggles();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single) ResetToggles();
    }

    static void Ensure()
    {
        if (xrMap != null) return;

        xrMap = new InputActionMap("GameInput_XR");
        xrMove = Add("Move", InputActionType.Value, "<XRController>{LeftHand}/{Primary2DAxis}", "Vector2");
        xrRun = Add("Run", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");
        xrCrouch = Add("Crouch", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
        xrInteract = Add("Interact", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
        xrUse = Add("Use", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        xrAlt = Add("AltUse", InputActionType.Button, "<XRController>{RightHand}/{PrimaryButton}");
        xrReload = Add("Reload", InputActionType.Button, "<XRController>{LeftHand}/{PrimaryButton}");
        xrCamcorder = Add("Camcorder", InputActionType.Button, "<XRController>{LeftHand}/{SecondaryButton}");
        xrScroll = Add("Scroll", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}", "Vector2");
        xrMenu = Add("Menu", InputActionType.Button, "<XRController>{LeftHand}/{MenuButton}");
        xrLeftGrip = Add("LeftGrip", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
        xrGripValue = Add("GripValue", InputActionType.Value, "<XRController>{RightHand}/{Grip}", "Axis");
        xrHandGrip = new InputAction[2];
        xrHandTrigger = new InputAction[2];
        xrHandTriggerTouch = new InputAction[2];
        xrHandThumbTouch = new InputAction[2];
        for (int i = 0; i < 2; i++)
        {
            string hand = i == 0 ? "{LeftHand}" : "{RightHand}";
            xrHandGrip[i] = Add("HandGrip" + i, InputActionType.Value, "<XRController>" + hand + "/{Grip}", "Axis");
            xrHandTrigger[i] = Add("HandTrigger" + i, InputActionType.Value, "<XRController>" + hand + "/{Trigger}", "Axis");
            xrHandTriggerTouch[i] = Add("HandTriggerTouch" + i, InputActionType.Button, "<XRController>" + hand + "/triggerTouched");
            // 엄지: 스틱·버튼·엄지 받침 중 하나라도 닿아 있으면
            var thumb = xrMap.AddAction("HandThumbTouch" + i, InputActionType.Button);
            thumb.AddBinding("<XRController>" + hand + "/thumbstickTouched");
            thumb.AddBinding("<XRController>" + hand + "/primaryTouched");
            thumb.AddBinding("<XRController>" + hand + "/secondaryTouched");
            thumb.AddBinding("<XRController>" + hand + "/thumbrestTouched");
            xrHandThumbTouch[i] = thumb;
        }
        xrMap.Enable();
    }

    /// <summary>VR 손 모양용 원시 값 (left: 왼손). 입력 소비·막기와 무관.</summary>
    public static void ReadHandPose(bool left, out float grip, out float trigger, out bool triggerTouched, out bool thumbTouched)
    {
        Ensure();
        int i = left ? 0 : 1;
        grip = xrHandGrip[i].ReadValue<float>();
        trigger = xrHandTrigger[i].ReadValue<float>();
        triggerTouched = xrHandTriggerTouch[i].IsPressed() || trigger > 0.05f;
        thumbTouched = xrHandThumbTouch[i].IsPressed();
    }

    static InputAction Add(string name, InputActionType type, string binding, string expectedControlType = null)
    {
        var action = xrMap.AddAction(name, type, binding);
        if (expectedControlType != null) action.expectedControlType = expectedControlType;
        return action;
    }

    static bool Pressed(ref InputAction a) { Ensure(); return a.WasPressedThisFrame(); }
    static bool Released(ref InputAction a) { Ensure(); return a.WasReleasedThisFrame(); }
    static bool Held(ref InputAction a) { Ensure(); return a.IsPressed(); }

    // ── 이동 ─────────────────────────────────────────────

    /// <summary>이동 입력 (x = 좌우, y = 앞뒤). 키보드는 GetAxisRaw 그대로, 스틱이 더 크면 스틱.</summary>
    public static Vector2 Move
    {
        get
        {
            Ensure();
            var key = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            var stick = xrMove.ReadValue<Vector2>();
            if (stick.sqrMagnitude < 0.15f * 0.15f) stick = Vector2.zero;
            return stick.sqrMagnitude > key.sqrMagnitude ? stick : key;
        }
    }

    // 설정의 '누르기 / 한 번 눌러 켜기'(GameSettings.RunToggle·CrouchToggle)에 따라 같은 이름으로 돌려줌 —
    // 토글 모드에선 한 번 누를 때마다 Held가 켜졌다 꺼지고, 그 순간에 Pressed/Released가 한 번씩 옴.
    static bool RawRunHeld => Input.GetKey(KeyCode.LeftShift) || Held(ref xrRun);
    static bool RawRunPressed => Input.GetKeyDown(KeyCode.LeftShift) || Pressed(ref xrRun);
    static bool RawRunReleased => Input.GetKeyUp(KeyCode.LeftShift) || Released(ref xrRun);
    static bool RawCrouchHeld => Input.GetKey(KeyCode.LeftControl) || Held(ref xrCrouch);
    static bool RawCrouchPressed => Input.GetKeyDown(KeyCode.LeftControl) || Pressed(ref xrCrouch);
    static bool RawCrouchReleased => Input.GetKeyUp(KeyCode.LeftControl) || Released(ref xrCrouch);

    static int toggleFrame = -1;
    static bool runToggled, runToggleOn, runToggleOff;
    static bool crouchToggled, crouchToggleOn, crouchToggleOff;

    /// <summary>토글 상태를 한 프레임에 한 번만 갱신 (여러 스크립트가 읽어도 같은 값).</summary>
    static void UpdateToggles()
    {
        if (toggleFrame == Time.frameCount) return;
        toggleFrame = Time.frameCount;
        runToggleOn = runToggleOff = crouchToggleOn = crouchToggleOff = false;

        if (GameSettings.RunToggle)
        {
            if (RawRunPressed)
            {
                runToggled = !runToggled;
                if (runToggled) runToggleOn = true; else runToggleOff = true;
            }
            // 앞으로 가기를 멈추면 달리기 토글은 꺼짐 (다시 걸을 때 저절로 뛰지 않게)
            else if (runToggled && Move.y <= 0.1f)
            {
                runToggled = false;
                runToggleOff = true;
            }
        }
        else runToggled = false;

        if (GameSettings.CrouchToggle)
        {
            if (RawCrouchPressed)
            {
                crouchToggled = !crouchToggled;
                if (crouchToggled) crouchToggleOn = true; else crouchToggleOff = true;
            }
        }
        else crouchToggled = false;
    }

    public static bool RunHeld { get { if (!GameSettings.RunToggle) return RawRunHeld; UpdateToggles(); return runToggled; } }
    public static bool RunReleased { get { if (!GameSettings.RunToggle) return RawRunReleased; UpdateToggles(); return runToggleOff; } }

    public static bool CrouchHeld { get { if (!GameSettings.CrouchToggle) return RawCrouchHeld; UpdateToggles(); return crouchToggled; } }
    public static bool CrouchPressed { get { if (!GameSettings.CrouchToggle) return RawCrouchPressed; UpdateToggles(); return crouchToggleOn; } }
    public static bool CrouchReleased { get { if (!GameSettings.CrouchToggle) return RawCrouchReleased; UpdateToggles(); return crouchToggleOff; } }

    /// <summary>토글된 달리기·웅크리기를 끔 (씬 이동·숨기 등에서 남지 않게).</summary>
    public static void ResetToggles()
    {
        runToggled = crouchToggled = false;
        runToggleOn = runToggleOff = crouchToggleOn = crouchToggleOff = false;
    }

    // ── 상호작용·사용 ───────────────────────────────────

    /// <summary>E (Input Manager "Interact").</summary>
    public static bool InteractPressed =>
        interactConsumedFrame != Time.frameCount
        && (Input.GetButtonDown("Interact") || Pressed(ref xrInteract));
    public static bool InteractHeld => Input.GetButton("Interact") || Held(ref xrInteract);

    static int interactConsumedFrame = -1;

    /// <summary>
    /// 이번 프레임의 상호작용 입력을 다른 곳이 처리했음 — 이후 InteractPressed는 false.
    /// (VR: 오른손 그립으로 아이템을 집으면 PlayerInteractor가 같은 그립으로 '획득'하지 않게)
    /// </summary>
    public static void ConsumeInteract() => interactConsumedFrame = Time.frameCount;

    /// <summary>VR 왼손 그립 (인벤토리 열기).</summary>
    public static bool LeftGripHeldXR => Held(ref xrLeftGrip);

    /// <summary>이번 프레임의 사용(트리거·좌클릭) 입력을 다른 곳이 처리했음 — 이후 UsePressed·ConfirmPressed의 트리거는 false.</summary>
    public static void ConsumeUse() => useConsumedFrame = Time.frameCount;
    static int useConsumedFrame = -1;

    /// <summary>VR 오른손 트리거만 (마우스 제외).</summary>
    public static bool TriggerPressedXR => useConsumedFrame != Time.frameCount && Pressed(ref xrUse);

    /// <summary>VR 오른손 그립만 (키보드 E 제외).</summary>
    public static bool GripPressedXR => interactConsumedFrame != Time.frameCount && Pressed(ref xrInteract);
    /// <summary>
    /// VR 오른손 그립을 쥐고 있는지 — 버튼 판정(절반 이상)보다 느슨하게(값 0.2 이상)
    /// 쥔 물건이 살짝 힘을 뺄 때마다 놓쳐 던져지지 않게.
    /// </summary>
    public static bool GripHeldXR
    {
        get
        {
            if (Held(ref xrInteract)) return true;
            Ensure();
            return xrGripValue.ReadValue<float>() > 0.2f;
        }
    }

    /// <summary>
    /// VR: 켜져 있으면 컨트롤러의 아이템 사용 입력(트리거·A·X)을 무시 — 왼손 인벤토리를 여는 동안 손에 든 아이템이 쓰이지 않게.
    /// 키보드·마우스엔 영향 없음.
    /// </summary>
    public static bool BlockXRItemUse;

    static bool XRUseAllowed => !BlockXRItemUse && useConsumedFrame != Time.frameCount;

    /// <summary>좌클릭 — 장비 사용, 잠긴 문 열쇠.</summary>
    public static bool UsePressed => Input.GetKeyDown(KeyCode.Mouse0) || (XRUseAllowed && Pressed(ref xrUse));

    /// <summary>우클릭 — Active 아이템 길게 사용, 램프 켜기.</summary>
    public static bool AltUsePressed => Input.GetKeyDown(KeyCode.Mouse1) || (!BlockXRItemUse && Pressed(ref xrAlt));
    public static bool AltUseHeld => Input.GetKey(KeyCode.Mouse1) || (!BlockXRItemUse && Held(ref xrAlt));

    /// <summary>R — 손전등 충전.</summary>
    public static bool ReloadPressed => Input.GetKeyDown(KeyCode.R) || (!BlockXRItemUse && Pressed(ref xrReload));

    /// <summary>F(인스펙터 키) — 캠코더 꺼내기/넣기.</summary>
    public static bool CamcorderPressed(KeyCode key) => Input.GetKeyDown(key) || Pressed(ref xrCamcorder);

    // ── 휠 ───────────────────────────────────────────────

    /// <summary>
    /// 휠 한 칸 (+1 = 위로, −1 = 아래로, 0 = 없음). 마우스 휠 또는 오른쪽 스틱을 위/아래로 한 번 튕김.
    /// 같은 프레임에 여러 스크립트가 읽어도 같은 값.
    /// </summary>
    public static int ScrollStep
    {
        get
        {
            if (scrollFrame == Time.frameCount) return scrollStep;
            scrollFrame = Time.frameCount;
            Ensure();

            float wheel = Input.mouseScrollDelta.y;
            int step = wheel > 0.01f ? 1 : wheel < -0.01f ? -1 : 0;

            Vector2 rs = xrScroll.ReadValue<Vector2>();
            float y = rs.y;
            if (!scrollLatched && Mathf.Abs(y) > StickStepThreshold && Mathf.Abs(y) > Mathf.Abs(rs.x))
            {
                scrollLatched = true;
                if (step == 0) step = y > 0f ? 1 : -1;
            }
            else if (scrollLatched && Mathf.Abs(y) < StickStepRelease)
            {
                scrollLatched = false;
            }

            scrollStep = step;
            return step;
        }
    }

    /// <summary>
    /// VR 스냅 회전 한 번 (+1 = 오른쪽, −1 = 왼쪽, 0 = 없음). 오른쪽 스틱을 좌우로 튕김.
    /// 같은 프레임에 여러 번 읽어도 같은 값.
    /// </summary>
    public static int TurnStep
    {
        get
        {
            if (turnFrame == Time.frameCount) return turnStep;
            turnFrame = Time.frameCount;
            Ensure();

            Vector2 rs = xrScroll.ReadValue<Vector2>();
            int step = 0;
            if (!turnLatched && Mathf.Abs(rs.x) > StickStepThreshold && Mathf.Abs(rs.x) > Mathf.Abs(rs.y))
            {
                turnLatched = true;
                step = rs.x > 0f ? 1 : -1;
            }
            else if (turnLatched && Mathf.Abs(rs.x) < StickStepRelease)
            {
                turnLatched = false;
            }

            turnStep = step;
            return step;
        }
    }

    /// <summary>VR 부드러운 회전 입력 (오른쪽 스틱 좌우, −1~1). 위아래(휠)가 더 크면 0.</summary>
    public static float TurnAxis
    {
        get
        {
            Ensure();
            Vector2 rs = xrScroll.ReadValue<Vector2>();
            return Mathf.Abs(rs.x) > Mathf.Abs(rs.y) ? rs.x : 0f;
        }
    }

    static int turnFrame = -1;
    static int turnStep;
    static bool turnLatched;

    /// <summary>마우스 휠 한 칸만 (+1/−1/0) — 오른쪽 스틱은 안 봄. 인벤토리 칸 넘기기용
    /// (2026-12-03 사용자 요청: VR에서 오른쪽 스틱 위아래로 손 아이템이 바뀌는 것 삭제 — 스틱 위아래는 캠코더 줌·UI 스크롤만).</summary>
    public static int MouseScrollStep
    {
        get
        {
            float wheel = Input.mouseScrollDelta.y;
            return wheel > 0.01f ? 1 : wheel < -0.01f ? -1 : 0;
        }
    }

    /// <summary>캠코더 줌처럼 휠 양이 필요한 곳 — 마우스는 원래 값, 스틱 한 칸은 1.</summary>
    public static float ScrollAmount
    {
        get
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f) { _ = ScrollStep; return wheel; }
            return ScrollStep;
        }
    }

    // ── 확인·메뉴 ────────────────────────────────────────

    /// <summary>자막·팁·일지 닫기 — 좌클릭·Space·Enter 또는 오른손 트리거·A.</summary>
    public static bool ConfirmPressed =>
        Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)
        || (useConsumedFrame != Time.frameCount && Pressed(ref xrUse)) || Pressed(ref xrAlt);

    /// <summary>ESC(인스펙터 키) — 일시정지, 팝업 닫기.</summary>
    public static bool PausePressed(KeyCode key) => Input.GetKeyDown(key) || Pressed(ref xrMenu);

    /// <summary>Quest 컨트롤러 버튼 아무거나 (트리거·그립·A·B·X·Y·메뉴) — '아무 키나 눌러 진행'용. 옛 Input.anyKeyDown은 컨트롤러를 못 봄.</summary>
    public static bool AnyButtonPressedXR =>
        Pressed(ref xrUse) || Pressed(ref xrAlt) || Pressed(ref xrInteract) || Pressed(ref xrCrouch)
        || Pressed(ref xrReload) || Pressed(ref xrCamcorder) || Pressed(ref xrMenu) || Pressed(ref xrLeftGrip) || Pressed(ref xrRun);
}
