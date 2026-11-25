using UnityEngine;

/// <summary>
/// VR: '손에 든 아이템'을 오른손 컨트롤러에 붙임. 인벤토리의 선택 칸 = 손에 든 아이템.
/// - 장비(손전등·캠코더 등): EquipmentViewController가 ItemViewAnchor 아래에 만드는 뷰를 그대로 손에 (기존 불빛·배터리 로직 그대로)
/// - 장비가 아닌 아이템(통조림·열쇠 등): 월드 모델을 장식용으로 만들어 손에 (사용은 기존처럼 A 길게 = 우클릭 홀드)
/// - 손전등 빛은 눈이 아니라 손의 손전등에서 나감 (FlashlightBeamCameraAlign.KeepLightOnModel)
/// - 아이템 레이어(PickupItem)를 눈 카메라가 그리도록 함
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(1010)]
public class VRHeldItemMount : MonoBehaviour
{
    [Tooltip("오른손 가리키는 방향(aim) 기준 손 아이템 위치")]
    [SerializeField] private Vector3 holdLocalPosition = new Vector3(0f, -0.015f, -0.05f);
    [SerializeField] private Vector3 holdLocalEuler = Vector3.zero;
    [Tooltip("장비가 아닌 아이템 모델의 손 기준 위치")]
    [SerializeField] private Vector3 propLocalPosition = new Vector3(0f, -0.02f, 0.03f);
    [SerializeField] private string viewLayerName = "PickupItem";

    private Transform anchor;
    private Transform hand;
    private Camera eyeCamera;
    private InventoryManager inventory;
    private FlashlightEnergyController flashlightEnergy;

    private bool stowed;
    private object stowedKey;
    private bool viewHidden;

    private Items propItem;
    private GameObject propModel;

    private void Awake()
    {
        inventory = GetComponent<InventoryManager>();
        flashlightEnergy = GetComponent<FlashlightEnergyController>();
    }

    /// <summary>VRPlayerRig가 호출.</summary>
    public void Init(Transform rightAim, Camera headCamera)
    {
        hand = rightAim;
        eyeCamera = headCamera;

        var equipment = GetComponent<EquipmentViewController>();
        Camera itemViewCamera = equipment != null ? equipment.ItemViewCamera : null;
        anchor = itemViewCamera != null ? itemViewCamera.transform.Find("ItemViewAnchor") : null;
        if (anchor == null)
        {
            Debug.LogWarning("[VR] ItemViewAnchor를 찾지 못해 손 아이템을 손에 붙이지 못함");
            enabled = false;
            return;
        }

        anchor.SetParent(hand, false);
        ApplyPose();

        int layer = LayerMask.NameToLayer(viewLayerName);
        if (layer >= 0 && eyeCamera != null) eyeCamera.cullingMask |= 1 << layer;

        FlashlightBeamCameraAlign.KeepLightOnModel = true;
        CamcorderController.HandheldMode = true;
    }

    // ── 상태 ─────────────────────────────────────────────

    /// <summary>
    /// 손에 든 아이템을 넣어 둠(손이 빔). 인벤토리 선택은 그대로.
    /// 다른 칸을 고르면(선택이 바뀌면) 자동으로 다시 보임.
    /// </summary>
    public bool Stowed
    {
        get => stowed;
        set
        {
            if (stowed == value) return;
            stowed = value;
            if (stowed) TurnOffHeldLight();
            stowedKey = stowed ? CurrentKey() : null;
            if (anchor != null) anchor.gameObject.SetActive(!stowed);
        }
    }

    /// <summary>손에 든 걸 보이지 않게만(캠코더 뷰파인더 화면 중). 장비는 계속 동작.</summary>
    public bool ViewHidden
    {
        get => viewHidden;
        set
        {
            if (viewHidden == value) return;
            viewHidden = value;
            if (anchor == null) return;
            foreach (var r in anchor.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = value;
        }
    }

    /// <summary>지금 손에 장비가 보이는지.</summary>
    public bool HoldingEquipment => !stowed && inventory != null && inventory.GetActiveHeldEquipment() != null;

    /// <summary>지금 손에 무엇이든(장비·그 밖의 아이템) 들려 있는지.</summary>
    public bool HoldingItem => !stowed && CurrentKey() != null;

    /// <summary>손에 든 것의 기준 — 캠코더면 캠코더, 아니면 선택 칸 아이템.</summary>
    private object CurrentKey()
    {
        if (inventory == null) return null;
        if (inventory.IsCamcorderHeld()) return inventory.GetCamcorder();
        return inventory.GetSelectedItem();
    }

    // ── 매 프레임 ────────────────────────────────────────

    private void Update()
    {
        if (anchor == null) return;

        // 넣어 둔 뒤 다른 칸을 고르면(스틱·숫자키·왼손 인벤토리) 다시 손에 보임
        if (stowed && CurrentKey() != stowedKey)
            Stowed = false;

        UpdateProp();
        HideDesktopHeldItem();
    }

    private void LateUpdate()
    {
        // 캠코더 들어올리기 등이 앵커를 움직여도 손 자리로 되돌림
        if (anchor != null && hand != null) ApplyPose();
    }

    private void ApplyPose()
    {
        if (anchor.parent != hand) anchor.SetParent(hand, false);
        anchor.localPosition = holdLocalPosition;
        anchor.localRotation = Quaternion.Euler(holdLocalEuler);

        // 플레이어 크기(1.3배 등)와 무관하게 아이템은 원래 크기로
        Vector3 s = hand.lossyScale;
        anchor.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
    }

    /// <summary>장비가 아닌 선택 아이템은 월드 모델을 장식용으로 손에.</summary>
    private void UpdateProp()
    {
        Items want = null;
        if (inventory != null && !inventory.IsCamcorderHeld())
        {
            Items selected = inventory.GetSelectedItem();
            if (selected != null && !(selected is Equipment)) want = selected;
        }

        if (want == propItem) return;
        propItem = want;
        if (propModel != null) Destroy(propModel);
        propModel = null;
        if (want == null) return;

        GameObject prefab = want.GetWorldDropPrefab();
        if (prefab == null) return;

        propModel = Instantiate(prefab, anchor);
        propModel.name = want.itemName + "_VRProp";
        StripToVisual(propModel);
        propModel.transform.localPosition = propLocalPosition;
        propModel.transform.localRotation = Quaternion.identity;
        propModel.transform.localScale = prefab.transform.localScale;

        int layer = LayerMask.NameToLayer(viewLayerName);
        foreach (var t in propModel.GetComponentsInChildren<Transform>(true))
        {
            if (layer >= 0) t.gameObject.layer = layer;
        }
        foreach (var r in propModel.GetComponentsInChildren<Renderer>(true))
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.forceRenderingOff = viewHidden;
        }
    }

    /// <summary>장식용 — 충돌체·물리·스크립트·빛을 뗌(줍기 대상이 되거나 기존 로직이 돌지 않게).</summary>
    private static void StripToVisual(GameObject go)
    {
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) Destroy(mb);
        foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
        foreach (var col in go.GetComponentsInChildren<Collider>(true)) Destroy(col);
        foreach (var light in go.GetComponentsInChildren<Light>(true)) Destroy(light);
    }

    /// <summary>데스크톱용 손 아이템(holdPos, 눈 앞)이 생기면 VR에선 숨김 — 손 모델은 위 UpdateProp이 맡음.</summary>
    private void HideDesktopHeldItem()
    {
        if (inventory != null && inventory.currentHeldItem != null && inventory.currentHeldItem.activeSelf)
            inventory.currentHeldItem.SetActive(false);
    }

    private void TurnOffHeldLight()
    {
        if (anchor == null) return;
        foreach (var light in anchor.GetComponentsInChildren<Light>(false))
        {
            if (!light.enabled) continue;
            light.enabled = false;
            if (flashlightEnergy != null) flashlightEnergy.OnFlashlightToggled(false);
        }
    }

    private void OnDestroy()
    {
        FlashlightBeamCameraAlign.KeepLightOnModel = false;
        CamcorderController.HandheldMode = false;
    }
}
