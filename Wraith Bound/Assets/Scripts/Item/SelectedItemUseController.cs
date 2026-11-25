using UnityEngine;
using UnityEngine.EventSystems;

public class SelectedItemUseController : MonoBehaviour
{
    [Header("Use Timing")]
    [SerializeField] private float activeItemHoldTime = 0.75f;

    private InventoryManager inventory;
    private PlayerController player;
    private SmartPhoneHolderToggle smartPhoneToggle;
    private EquipmentViewController equipmentView;
    private FlashlightEnergyController flashlightEnergy;
    private CamcorderEnergyController camcorderEnergy;
    private PassiveLanternController passiveLantern;
    private InteractionCrosshairUI crosshairUI;
    private ActiveItem holdingActiveItem;
    private float holdTimer;

    void Awake()
    {
        inventory = GetComponent<InventoryManager>();
        player = GetComponent<PlayerController>();
        smartPhoneToggle = GetComponent<SmartPhoneHolderToggle>();
        equipmentView = GetComponent<EquipmentViewController>();
        flashlightEnergy = GetComponent<FlashlightEnergyController>();

        crosshairUI = GetComponent<InteractionCrosshairUI>();
        if (crosshairUI == null)
        {
            crosshairUI = gameObject.AddComponent<InteractionCrosshairUI>();
        }

        if (flashlightEnergy == null)
        {
            flashlightEnergy = gameObject.AddComponent<FlashlightEnergyController>();
        }

        camcorderEnergy = GetComponent<CamcorderEnergyController>();
        if (camcorderEnergy == null)
        {
            camcorderEnergy = gameObject.AddComponent<CamcorderEnergyController>();
        }

        passiveLantern = GetComponent<PassiveLanternController>();
    }

    void Update()
    {
        if (IsPointerOverUI())
        {
            ResetActiveHold();
            return;
        }

        HandleFlashlightBatteryRecharge();
        HandlePassiveLampToggle();
        HandleEquipmentUse();
        HandleActiveItemHoldUse();
    }

    private void HandlePassiveLampToggle()
    {
        if (!GameInput.AltUsePressed || passiveLantern == null || !passiveLantern.HasToggleableLamp())
        {
            return;
        }

        Items selectedItem = inventory != null ? inventory.GetSelectedItem() : null;
        if (selectedItem is ActiveItem)
        {
            return;
        }

        passiveLantern.ToggleLamp();
    }

    private void HandleFlashlightBatteryRecharge()
    {
        if (gameObject.scene.name == Chapter1TileTestNavigation.TestSceneName ||
            !GameInput.ReloadPressed || flashlightEnergy == null)
        {
            return;
        }

        flashlightEnergy.TryRechargeFromInventoryBattery();
    }

    private void HandleEquipmentUse()
    {
        if (!GameInput.UsePressed)
        {
            return;
        }

        // 열쇠 잠긴 문을 조준한 좌클릭은 문(LockedDoor)만 처리 — 캠코더 뷰파인더·손전등 토글이 같이 실행되던 문제
        PlayerInteractor aimSource = GetComponent<PlayerInteractor>();
        Transform aimOrigin = aimSource != null && aimSource.aimTransform != null ? aimSource.aimTransform : (player != null ? player.cameraTransform : null);
        if (aimOrigin != null && LockedDoor.ClaimsLeftClickThisFrame(aimOrigin))
        {
            return;
        }

        if (inventory != null && inventory.IsCamcorderHeld() && inventory.HasCamcorder)
        {
            Equipment camcorder = inventory.GetCamcorder();
            if (equipmentView != null
                && equipmentView.TryGetCurrentView(camcorder, out GameObject camcorderView))
            {
                CamcorderController camcorderController =
                    camcorderView.GetComponentInChildren<CamcorderController>(true);
                if (camcorderController != null)
                {
                    if (!camcorderController.IsViewfinderActive
                        && camcorderEnergy != null
                        && !camcorderEnergy.CanOpenViewfinder)
                    {
                        Debug.LogWarning("[Camcorder] 배터리가 방전되어 뷰파인더를 켤 수 없습니다.");
                        return;
                    }

                    camcorderController.ToggleRaise();
                    return;
                }
            }
        }

        Items selectedItem = inventory != null ? inventory.GetSelectedItem() : null;
        if (selectedItem is not Equipment equipment)
        {
            return;
        }

        if (inventory != null && inventory.IsCamcorderItem(equipment))
        {
            return;
        }

        if (smartPhoneToggle != null && smartPhoneToggle.IsSmartPhoneItem(equipment))
        {
            if (equipmentView != null)
            {
                equipmentView.HideCurrent();
            }

            smartPhoneToggle.ToggleSelectedSmartPhone();
            return;
        }

        if (equipment.useMode == EquipmentUseMode.PassiveOnSelect)
        {
            return;
        }

        if (equipment.useMode == EquipmentUseMode.ToggleOnClick && TryToggleEquipmentLight(equipment))
        {
            return;
        }

        equipment.Use(player);
    }

    private bool TryToggleEquipmentLight(Equipment equipment)
    {
        if (equipmentView == null || !equipmentView.TryGetCurrentView(equipment, out GameObject currentView))
        {
            return false;
        }

        Light light = currentView.GetComponentInChildren<Light>(true);
        if (light == null)
        {
            return false;
        }

        bool turningOn = !light.enabled;

        if (turningOn
            && flashlightEnergy != null
            && flashlightEnergy.IsFlashlightEquipment(equipment)
            && !flashlightEnergy.CanTurnLightOn)
        {
            Debug.LogWarning("[Flashlight] 배터리가 없어 켤 수 없습니다. 건전지로 R키 충전.");
            return true;
        }

        light.enabled = turningOn;

        if (flashlightEnergy != null && flashlightEnergy.IsFlashlightEquipment(equipment))
        {
            flashlightEnergy.PlayToggleSound(turningOn, currentView.transform.position);
            flashlightEnergy.OnFlashlightToggled(turningOn);
        }

        return true;
    }

    private void HandleActiveItemHoldUse()
    {
        if (GameInput.AltUsePressed)
        {
            Items selectedItem = inventory != null ? inventory.GetSelectedItem() : null;
            holdingActiveItem = selectedItem as ActiveItem;
            // 열쇠·건전지 등 홀드 사용 효과가 없는 아이템은 게이지도 띄우지 않고 소모하지 않음
            if (holdingActiveItem != null && !holdingActiveItem.IsHoldUsable)
            {
                holdingActiveItem = null;
            }

            holdTimer = 0f;
        }

        if (!GameInput.AltUseHeld)
        {
            ResetActiveHold();
            return;
        }

        if (holdingActiveItem == null)
        {
            return;
        }

        Items currentItem = inventory != null ? inventory.GetSelectedItem() : null;
        if (currentItem != holdingActiveItem)
        {
            ResetActiveHold();
            return;
        }

        holdTimer += Time.deltaTime;

        float progress = activeItemHoldTime > 0f ? holdTimer / activeItemHoldTime : 1f;
        if (crosshairUI != null)
        {
            crosshairUI.SetActiveItemHoldProgress(Mathf.Clamp01(progress));
        }

        if (holdTimer < activeItemHoldTime)
        {
            return;
        }

        if (holdingActiveItem.deployPrefab != null)
        {
            Debug.LogWarning($"[Item Use] {holdingActiveItem.itemName}은(는) 설치형 아이템이라 아직 사용하지 않습니다.");
            ResetActiveHold();
            return;
        }

        holdingActiveItem.Use(player);
        ResetActiveHold();
    }

    private void ResetActiveHold()
    {
        holdingActiveItem = null;
        holdTimer = 0f;

        if (crosshairUI != null)
        {
            crosshairUI.SetActiveItemHoldProgress(0f);
        }
    }

    private bool IsPointerOverUI()
    {
        // VR에선 마우스 커서가 모니터 아무 데나 있어 UI 위로 오면 손전등 등이 막혔음 — 무시
        if (GameInput.XRActive) return false;
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }
}
