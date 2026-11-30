using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 튜토리얼 단계·팁의 완료 조건 판정.
/// 기존 플레이어 스크립트의 공개 상태값을 읽기만 하고, 아무것도 변경하지 않습니다.
/// </summary>
public class TutorialConditions
{
    private const string FlashlightResourcePath = "ItemDatas/Equipment/FlashLight";
    private const string BatteryResourcePath = "ItemDatas/Active/Battery";

    private readonly GameObject player;
    private readonly PlayerController playerController;
    private readonly InventoryManager inventory;
    private readonly EquipmentViewController equipmentView;
    private readonly CamcorderEnergyController camcorderEnergy;
    private readonly PlayerHidingController hidingController;
    private readonly Camera playerCamera;
    private readonly Equipment flashlightItem;
    private readonly ActiveItem batteryItem;

    private readonly VRLeftInventory vrInventory;
    private float lastYaw;

    private TutorialStep trackedStep;
    private float progressAmount;
    private Vector3 lastPosition;
    private int lastSelectedSlot;
    private bool hasSwitchedSlot;
    private readonly List<DoorClick> closedCabinetDoors = new List<DoorClick>();
    private TutorialWorldObjects.AimTarget cachedAimTarget;
    private int cachedAimFrame = -1;

    public Equipment FlashlightItem => flashlightItem;
    public bool IsValid => player != null && playerController != null && inventory != null;

    public TutorialConditions(GameObject player)
    {
        this.player = player;
        if (player == null)
        {
            return;
        }

        playerController = player.GetComponent<PlayerController>();
        inventory = player.GetComponent<InventoryManager>();
        equipmentView = player.GetComponent<EquipmentViewController>();
        camcorderEnergy = player.GetComponent<CamcorderEnergyController>();
        hidingController = player.GetComponent<PlayerHidingController>();
        vrInventory = player.GetComponent<VRLeftInventory>();
        playerCamera = player.GetComponentInChildren<Camera>();
        if (playerCamera == null)
        {
            playerCamera = Camera.main;
        }

        flashlightItem = Resources.Load<Equipment>(FlashlightResourcePath);
        batteryItem = Resources.Load<ActiveItem>(BatteryResourcePath);
    }

    /// <summary>새 단계 시작 시 누적값을 초기화합니다.</summary>
    public void BeginStep(TutorialStep step)
    {
        trackedStep = step;
        progressAmount = 0f;
        lastPosition = player != null ? player.transform.position : Vector3.zero;
        lastSelectedSlot = inventory != null ? inventory.selectedSlotIndex : 0;
        lastYaw = player != null ? player.transform.eulerAngles.y : 0f;
        hasSwitchedSlot = false;

        if (step != null && step.condition == TutorialCondition.OpenCabinet)
        {
            TutorialWorldObjects.CollectClosedCabinetDoors(closedCabinetDoors);
        }
    }

    /// <summary>현재 단계 진행도(0~1). 1이면 완료.</summary>
    public float EvaluateStep(TutorialStep step)
    {
        if (step != trackedStep)
        {
            BeginStep(step);
        }

        switch (step.condition)
        {
            case TutorialCondition.Move:
                return Accumulate(GetMovedDistance(), step.requiredAmount);

            case TutorialCondition.Sprint:
                return Accumulate(playerController.isRun ? Time.deltaTime : 0f, step.requiredAmount);

            case TutorialCondition.Crouch:
                return Accumulate(playerController.isCrouching ? Time.deltaTime : 0f, step.requiredAmount);

            case TutorialCondition.CamcorderHold:
                return ToProgress(inventory.IsCamcorderHeld());

            case TutorialCondition.CamcorderViewfinder:
                return ToProgress(IsViewfinderActive());

            case TutorialCondition.CamcorderZoom:
                bool zoomed = IsViewfinderActive() && GameInput.ScrollStep != 0;
                return Accumulate(zoomed ? 1f : 0f, step.requiredAmount);

            case TutorialCondition.CamcorderStow:
                return ToProgress(!inventory.IsCamcorderHeld());

            case TutorialCondition.PickUpFlashlight:
                return ToProgress(HasFlashlight());

            case TutorialCondition.SelectFlashlight:
                // 이미 손전등이 선택돼 있어도, 숫자키·휠로 한 번은 직접 전환해야 완료
                TrackSlotSwitch();
                return ToProgress(hasSwitchedSlot && IsFlashlightSelected());

            case TutorialCondition.FlashlightOn:
                return ToProgress(IsFlashlightOn());

            case TutorialCondition.OpenCabinet:
                return ToProgress(HasOpenedCabinet());

            case TutorialCondition.ExpandInventory:
                return ToProgress(Input.GetKeyDown(KeyCode.Tab) || IsVRInventoryOpen());

            case TutorialCondition.VRTurn:
                return Accumulate(GetStickTurn(), step.requiredAmount);

            case TutorialCondition.RearView:
                return Accumulate(Input.GetKey(KeyCode.Space) ? Time.deltaTime : 0f, step.requiredAmount);

            case TutorialCondition.StatusInfo when VRTutorialContent.IsVR:
                // VR: 왼손목 팔찌를 0.8초 쳐다보면 (못 찾으면 시간으로)
                return Accumulate(IsLookingAtLeftWrist() ? Time.unscaledDeltaTime * (step.requiredAmount / 0.8f) : 0f, step.requiredAmount);

            case TutorialCondition.StatusInfo:
                // 읽는 단계 — 일정 시간이 지나거나 Enter
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    return 1f;
                }

                return Accumulate(Time.unscaledDeltaTime, step.requiredAmount);
        }

        return 1f;
    }

    public bool IsTipTriggered(TutorialTipTrigger trigger)
    {
        switch (trigger)
        {
            case TutorialTipTrigger.AcquireUsableItem:
                return HasUsableActiveItem();

            case TutorialTipTrigger.AcquireBattery:
                return batteryItem != null && inventory.CountItem(batteryItem) > 0;

            case TutorialTipTrigger.AimHidingSpot:
                return IsAimingHidingSpot();

            case TutorialTipTrigger.AimDoor:
                return IsAimingAt(TutorialWorldObjects.AimTarget.Door);

            case TutorialTipTrigger.AimLockedDoorKey:
                return IsAimingAt(TutorialWorldObjects.AimTarget.LockedDoorKey);

            case TutorialTipTrigger.AimLockedDoorLever:
                return IsAimingAt(TutorialWorldObjects.AimTarget.LockedDoorLever);

            case TutorialTipTrigger.AimLampSwitch:
                return IsAimingAt(TutorialWorldObjects.AimTarget.LampSwitch);
        }

        return false;
    }

    private float Accumulate(float delta, float required)
    {
        progressAmount += delta;
        return required > 0f ? Mathf.Clamp01(progressAmount / required) : (progressAmount > 0f ? 1f : 0f);
    }

    private static float ToProgress(bool done) => done ? 1f : 0f;

    private bool IsVRInventoryOpen()
    {
        if (vrInventory != null)
        {
            return vrInventory.IsOpen;
        }

        VRLeftInventory found = player != null ? player.GetComponent<VRLeftInventory>() : null; // 실행 중 VR 리그가 붙임
        return found != null && found.IsOpen;
    }

    // 오른손 스틱을 민 프레임의 몸 회전량(°) — VR에선 몸이 고개도 따라 돌아서 스틱을 밀었을 때만 셈
    private float GetStickTurn()
    {
        float yaw = player.transform.eulerAngles.y;
        float delta = Mathf.Abs(Mathf.DeltaAngle(lastYaw, yaw));
        lastYaw = yaw;
        return Mathf.Abs(GameInput.TurnAxis) > 0.3f && delta < 90f ? delta : 0f;
    }

    private bool IsLookingAtLeftWrist()
    {
        VRPlayerRig rig = VRPlayerRig.Current;
        if (rig == null || rig.HeadCamera == null)
        {
            return true; // VR 리그가 없으면 시간으로
        }

        VRHandModel hands = rig.GetComponent<VRHandModel>();
        Transform wrist = hands != null && hands.LeftWrist != null ? hands.LeftWrist : rig.LeftHand;
        if (wrist == null)
        {
            return true;
        }

        Transform head = rig.HeadCamera.transform;
        return Vector3.Angle(head.forward, wrist.position - head.position) < 25f;
    }

    private float GetMovedDistance()
    {
        Vector3 current = player.transform.position;
        Vector3 delta = current - lastPosition;
        lastPosition = current;

        // 순간이동(낙하 보정 등)은 이동으로 치지 않음
        delta.y = 0f;
        float distance = delta.magnitude;
        return playerController.enabled && distance < 2f ? distance : 0f;
    }

    private void TrackSlotSwitch()
    {
        int current = inventory.selectedSlotIndex;
        if (current != lastSelectedSlot)
        {
            hasSwitchedSlot = true;
            lastSelectedSlot = current;
        }

        // 같은 슬롯 번호를 다시 누르거나, 슬롯이 하나뿐이라 인덱스가 안 바뀌는 경우도 전환 시도로 인정
        if (!inventory.IsCamcorderHeld() && (IsNumberKeyDown() || GameInput.ScrollStep != 0))
        {
            hasSwitchedSlot = true;
        }
    }

    private static bool IsNumberKeyDown()
    {
        for (int i = 0; i < 9; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsViewfinderActive()
    {
        return camcorderEnergy != null && camcorderEnergy.IsViewfinderActive;
    }

    private bool HasFlashlight()
    {
        return flashlightItem != null && inventory.CountItem(flashlightItem) > 0;
    }

    private bool IsFlashlightSelected()
    {
        return flashlightItem != null
            && !inventory.IsCamcorderHeld()
            && inventory.GetSelectedItem() == flashlightItem;
    }

    private bool IsFlashlightOn()
    {
        return IsFlashlightSelected()
            && equipmentView != null
            && equipmentView.TryGetEquipmentLight(flashlightItem, out Light light)
            && light != null
            && light.enabled;
    }

    private bool HasUsableActiveItem()
    {
        foreach (InventorySlot slot in inventory.slots)
        {
            if (slot != null
                && slot.item is ActiveItem active
                && active != batteryItem
                && (active.effectType != ActiveEffectType.None || active.isThrowable))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsAimingAt(TutorialWorldObjects.AimTarget target)
    {
        if (hidingController != null && hidingController.isHiding)
        {
            return false;
        }

        // 조준형 팁 여러 개가 같은 프레임에 판정하므로 레이캐스트는 프레임당 한 번만
        if (cachedAimFrame != Time.frameCount)
        {
            cachedAimFrame = Time.frameCount;
            cachedAimTarget = TutorialWorldObjects.GetAimTarget(playerCamera);
        }

        return cachedAimTarget == target;
    }

    /// <summary>OpenCabinet 단계에서 하이라이트할, 플레이어와 가장 가까운 닫힌 캐비닛.</summary>
    public Transform FindNearestClosedCabinet()
    {
        // 직선거리로만 고르면 벽 너머 옆방·다른 층 캐비닛이 골라져 강조가 안 보였음 (2026-11-19)
        // → 눈에서 가리는 것 없이 보이는 캐비닛을 먼저, 없으면 같은 층(높이 차 2.5m 안)에서 가장 가까운 것, 그것도 없으면 그냥 가장 가까운 것
        // 시연 맵: 무조건 입구 타일(Tile_Entranc) 안 캐비닛 (2026-11-19 사용자 결정 — 시작 지점 바로 옆 옷장 2개)
        Transform entrance = null;
        float entranceSqr = float.MaxValue;
        foreach (DoorClick door in closedCabinetDoors)
        {
            if (door == null || !IsUnderEntranceTile(door.transform))
            {
                continue;
            }

            Transform root = TutorialWorldObjects.GetCabinetRoot(door);
            float sqr = (door.transform.position - player.transform.position).sqrMagnitude;
            if (root != null && sqr < entranceSqr)
            {
                entranceSqr = sqr;
                entrance = root;
            }
        }

        if (entrance != null)
        {
            return entrance;
        }

        Camera eye = Camera.main;
        Vector3 eyePos = eye != null ? eye.transform.position : player.transform.position + Vector3.up * 1.6f;
        Transform visible = null, sameFloor = null, any = null;
        float visibleSqr = float.MaxValue, sameSqr = float.MaxValue, anySqr = float.MaxValue;

        foreach (DoorClick door in closedCabinetDoors)
        {
            if (door == null)
            {
                continue;
            }

            Transform root = TutorialWorldObjects.GetCabinetRoot(door);
            if (root == null)
            {
                continue;
            }

            float sqr = (door.transform.position - player.transform.position).sqrMagnitude;
            if (sqr < anySqr)
            {
                anySqr = sqr;
                any = root;
            }

            if (Mathf.Abs(door.transform.position.y - player.transform.position.y) < 2.5f && sqr < sameSqr)
            {
                sameSqr = sqr;
                sameFloor = root;
            }

            if (sqr < visibleSqr && sqr < 30f * 30f && IsVisibleFrom(eyePos, door.transform, root))
            {
                visibleSqr = sqr;
                visible = root;
            }
        }

        return visible != null ? visible : (sameFloor != null ? sameFloor : any);
    }

    private static bool IsUnderEntranceTile(Transform t)
    {
        for (Transform c = t; c != null; c = c.parent)
        {
            if (c.name.StartsWith("Tile_Entranc"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsVisibleFrom(Vector3 eye, Transform door, Transform root)
    {
        Collider col = door.GetComponentInChildren<Collider>();
        Vector3 target = col != null ? col.bounds.center : door.position;
        foreach (RaycastHit hit in Physics.RaycastAll(eye, target - eye, Vector3.Distance(eye, target), ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(root) || hit.collider.CompareTag("Player") || hit.collider.GetComponentInParent<CharacterController>() != null)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private bool HasOpenedCabinet()
    {
        // 캐비닛이 없는 씬(테스트 씬 등)에서는 막히지 않도록 바로 완료
        if (closedCabinetDoors.Count == 0)
        {
            return true;
        }

        foreach (DoorClick door in closedCabinetDoors)
        {
            if (door != null && door.IsOpen())
            {
                return true;
            }
        }

        return false;
    }

    private bool IsAimingHidingSpot()
    {
        if (hidingController == null || hidingController.isHiding || playerCamera == null)
        {
            return false;
        }

        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        return Physics.Raycast(
                ray,
                out RaycastHit hit,
                hidingController.interactionDistance,
                hidingController.interactableLayer,
                QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<HidingSpot>() != null;
    }
}
