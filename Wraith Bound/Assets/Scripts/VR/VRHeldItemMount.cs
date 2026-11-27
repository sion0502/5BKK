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
    [Tooltip("손아귀(grip 원점) 기준 손잡이 지점 추가 이동 (aim 방향 축, m)")]
    [SerializeField] private Vector3 holdLocalPosition = Vector3.zero;
    [Tooltip("aim(레이저) 방향 기준 추가 회전 — 아이템은 레이저 방향을 향함")]
    [SerializeField] private Vector3 holdLocalEuler = Vector3.zero;
    [Tooltip("길쭉한 아이템(손전등 등)은 가운데보다 이만큼(길이 비율) 뒤를 쥠")]
    [SerializeField, Range(0f, 0.45f)] private float elongatedGripBack = 0.22f;
    [Tooltip("장비가 아닌 아이템 모델의 손 기준 위치")]
    [SerializeField] private Vector3 propLocalPosition = new Vector3(0f, -0.02f, 0.03f);
    [SerializeField] private string viewLayerName = "PickupItem";

    private Transform anchor;
    private Transform hand;   // 손바닥 조인트 (주먹 구멍 중심)
    private Transform aim;    // 레이저 방향
    private object gripKey;
    private int gripRendererCount = -1;
    private float gripMeasureAt;
    private Vector3 gripPointInAnchor;
    private Transform lensPose;

    /// <summary>지금 손에 든 모델의 쥐는 곳 조인트 (없으면 null).</summary>
    public VRGripPoint CurrentGripPoint { get; private set; }

    /// <summary>
    /// 역수(아이스픽)로 쥔 손전등·캠코더: 빛과 캠코더 렌즈가 모델의 렌즈 방향(새끼손가락 쪽)을 향함 —
    /// 실제처럼 손목을 들어 주먹 아래를 앞으로 향해야 비춤. 그 밖엔 캠코더 렌즈는 레이저(aim) 방향.
    /// 빛이 나가는 자리(렌즈)는 모델 그대로(FlashlightBeamCameraAlign.KeepLightOnModel).
    /// </summary>
    private void UpdateLens(VRGripPoint grip)
    {
        if (grip == null || !grip.lensOnPinkySide)
        {
            CamcorderController.HandheldLensPose = aim;
            return;
        }

        if (lensPose == null)
        {
            lensPose = new GameObject("VR_HeldLens").transform;
            lensPose.SetParent(hand, false);
        }
        Transform gp = grip.transform;
        float scale = Mathf.Abs(hand.lossyScale.y);
        lensPose.SetPositionAndRotation(gp.position - gp.forward * (0.08f * scale), grip.LensRotation);
        CamcorderController.HandheldLensPose = lensPose;

        // 꺼진 손전등(오브젝트 비활성)도 미리 맞춰 둬야 켜는 순간 엉뚱한 쪽을 비추지 않음
        foreach (var light in anchor.GetComponentsInChildren<Light>(true))
            if (light.type == LightType.Spot) light.transform.rotation = lensPose.rotation;
    }

    // ── 쥐는 방법 (아이템마다 기억) ──────────────────────
    private readonly System.Collections.Generic.Dictionary<object, VRGripChoice> gripChoices = new();
    private readonly System.Collections.Generic.List<VRGripPoint> gripBuffer = new();
    private object poseKey;
    private VRGripChoice poseChoice;
    private int poseGripIndex = -1;

    /// <summary>손에 든 모델의 손 기준 자세가 바뀔 때마다 올라감 — 손가락 감싸기를 다시 계산하는 기준.</summary>
    public int PoseVersion { get; private set; }

    /// <summary>손가락 감싸기 충돌 검사에 쓸 손 아이템 모델의 기준(앵커). 손에 아무것도 안 보이면 null.</summary>
    public Transform HeldVisualRoot => HoldingItem && !viewHidden ? anchor : null;

    /// <summary>이 아이템을 어떻게 쥘지 (월드에서 집을 때 VRHandGrabber가 정함). 다음에 꺼내도 같은 방법.</summary>
    public void SetGripChoice(Items item, VRGripChoice choice)
    {
        if (item != null) gripChoices[item] = choice;
    }

    /// <summary>손에 든 아이템을 앞뒤 뒤집어 고쳐 쥠(정수↔역수). 뒤집을 수 없는 아이템이면 false.</summary>
    public bool ToggleReverse()
    {
        object key = CurrentKey();
        if (key == null || CurrentGripPoint == null || !CurrentGripPoint.allowReverse) return false;
        gripChoices.TryGetValue(key, out VRGripChoice c);
        c.flipped = !c.flipped;
        gripChoices[key] = c;
        return true;
    }

    private VRGripPoint FindGripPoint(out VRGripChoice choice)
    {
        choice = VRGripChoice.Default;
        if (stowed) return null;
        anchor.GetComponentsInChildren(false, gripBuffer);
        if (gripBuffer.Count == 0) return null;
        object key = CurrentKey();
        if (key != null && gripChoices.TryGetValue(key, out VRGripChoice saved)) choice = saved;
        if (choice.index < 0 || choice.index >= gripBuffer.Count) choice = VRGripChoice.Default;
        return gripBuffer[choice.index];
    }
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
    public void Init(Transform rightPalm, Transform rightAim, Camera headCamera)
    {
        hand = rightPalm;
        aim = rightAim;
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
        CamcorderController.HandheldLensPose = aim;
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

        // 플레이어 크기(1.3배 등)와 무관하게 아이템은 원래 크기로
        Vector3 s = hand.lossyScale;
        anchor.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));

        // 쥐는 곳 조인트가 있으면 그걸 손바닥 조인트에 맞춤 (위치·회전 둘 다)
        CurrentGripPoint = FindGripPoint(out VRGripChoice choice);
        object key = CurrentKey();
        int gripIndex = CurrentGripPoint != null ? choice.index : -1;
        if (key != poseKey || gripIndex != poseGripIndex || !SameChoice(choice, poseChoice))
        {
            poseKey = key;
            poseGripIndex = gripIndex;
            poseChoice = choice;
            PoseVersion++;
        }

        if (CurrentGripPoint != null)
        {
            choice.Resolve(CurrentGripPoint, out Vector3 gpPos, out Quaternion gpRot);
            Quaternion relRot = Quaternion.Inverse(anchor.rotation) * gpRot;
            Vector3 relPos = anchor.InverseTransformPoint(gpPos);
            anchor.rotation = hand.rotation * Quaternion.Inverse(relRot);
            anchor.position += hand.position - anchor.TransformPoint(relPos);
            UpdateLens(CurrentGripPoint);
            return;
        }
        UpdateLens(null);

        // 없으면: 방향은 레이저(aim) 쪽, 위치는 모델 경계로 추측한 쥐는 지점
        Quaternion rot = (aim != null ? aim.rotation : hand.rotation) * Quaternion.Euler(holdLocalEuler);
        anchor.rotation = rot;

        // 아이템의 손잡이 지점이 손아귀 중심(grip 원점)에 오게
        UpdateGripPoint();
        Vector3 target = hand.position + rot * holdLocalPosition * Mathf.Abs(s.y);
        anchor.position = target - anchor.TransformVector(gripPointInAnchor);
    }

    /// <summary>
    /// 손에 든 모델의 쥐는 지점(앵커 로컬): 렌더러 경계 중심, 길쭉하면(앞뒤가 가장 길면) 조금 뒤.
    /// 아이템이 바뀌거나 렌더러 수가 바뀌면 다시 잼(뷰가 한두 프레임 늦게 생기므로 0.3초 뒤 한 번 더).
    /// </summary>
    private void UpdateGripPoint()
    {
        object key = CurrentKey();
        int count = anchor.GetComponentsInChildren<Renderer>(false).Length;
        bool changed = key != gripKey || count != gripRendererCount;
        if (changed)
        {
            gripKey = key;
            gripRendererCount = count;
            gripMeasureAt = Time.unscaledTime + 0.3f;
            MeasureGripPoint();
        }
        else if (gripMeasureAt > 0f && Time.unscaledTime >= gripMeasureAt)
        {
            gripMeasureAt = -1f;
            MeasureGripPoint();
        }
    }

    private void MeasureGripPoint()
    {
        bool any = false;
        Bounds local = new Bounds();
        foreach (var r in anchor.GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (r.GetComponentInParent<Canvas>() != null) continue; // LCD 글자·OSD는 빼고 본체만
            Bounds b = r.bounds;
            Vector3 c = b.center, e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = anchor.InverseTransformPoint(corner);
                if (!any) { local = new Bounds(p, Vector3.zero); any = true; }
                else local.Encapsulate(p);
            }
        }
        if (!any) { gripPointInAnchor = Vector3.zero; return; }

        Vector3 size = local.size;
        Vector3 grip = local.center;
        if (size.z > size.x * 1.5f && size.z > size.y * 1.5f)
            grip.z -= size.z * elongatedGripBack;
        gripPointInAnchor = grip;
    }

    private static bool SameChoice(VRGripChoice a, VRGripChoice b)
        => a.index == b.index && a.flipped == b.flipped && Mathf.Approximately(a.spin, b.spin) && Mathf.Approximately(a.slide, b.slide);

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
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            if (!(mb is VRGripPoint)) Destroy(mb); // 쥐는 곳 조인트는 남김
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
        if (CamcorderController.HandheldLensPose == aim || (lensPose != null && CamcorderController.HandheldLensPose == lensPose))
            CamcorderController.HandheldLensPose = null;
    }
}
