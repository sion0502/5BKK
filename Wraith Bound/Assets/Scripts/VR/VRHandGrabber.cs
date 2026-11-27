using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VR 오른손으로 월드 아이템을 실제로 집기.
///
/// - 오른손 그립: 손이 아이템에 닿아 있으면 그걸, 아니면 레이저로 가리킨 아이템을 손으로 끌어와 집음
/// - 장비(손전등 등, 손에 드는 모델이 있는 Equipment): 집으면 인벤토리에 들어가고 손에 붙음(그립을 놓아도 유지)
///   → 기존 손 아이템 로직(트리거로 켜기, 배터리)을 그대로 씀. 인벤토리에 자리가 없으면 일반 물건처럼 듦
/// - 그 밖의 물건(음식·열쇠·건전지 등): 그립을 쥐고 있는 동안만 들려 있고, 놓으면 손을 휘두른 속도로 떨어지거나 던져짐.
///   아직 인벤토리에 들어간 게 아님 — 왼손 인벤토리 칸에 넣어야 보관(4-3)
/// - 회복 아이템(음식·물·약)은 입에 가져가 잠깐 대고 있으면 먹음
/// - 같은 그립 입력으로 PlayerInteractor가 '획득'하지 않게 입력을 소비함(실행 순서 −500으로 먼저 처리)
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(-500)]
public class VRHandGrabber : MonoBehaviour
{
    [Header("집기")]
    [Tooltip("손에 닿았다고 보는 거리 (m)")]
    [SerializeField] private float nearRadius = 0.1f;
    [Tooltip("레이저로 가리킨 아이템이 손까지 날아오는 시간 (초)")]
    [SerializeField] private float pullDuration = 0.18f;

    [Header("놓기·던지기")]
    [SerializeField] private float throwVelocityScale = 1.2f;
    [SerializeField] private float maxThrowSpeed = 12f;

    [Header("먹기")]
    [Tooltip("입(눈 아래)에서 이 거리 안이면 먹는 중")]
    [SerializeField] private float mouthRadius = 0.16f;
    [SerializeField] private float mouthHoldSeconds = 0.5f;

    public bool IsHoldingObject => heldObject != null;
    public GameObject HeldObject => heldObject;
    public Items HeldItem => heldItem;
    public int HeldAmount => heldAmount;

    private VRPlayerRig rig;
    private VRLeftInventory leftInventory;
    private VRHeldItemMount mount;
    private InventoryManager inventory;
    private PlayerInteractor interactor;
    private PlayerController playerController;

    private GameObject heldObject;
    private Items heldItem;
    private int heldAmount;
    private Vector3 heldLocalPos;
    private Quaternion heldLocalRot;
    private float pullT = 1f;
    private Vector3 pullFromLocalPos;
    private Quaternion pullFromLocalRot;
    private readonly List<Collider> disabledColliders = new();
    private float mouthTimer;
    private bool stowedForGrab;

    private const int VelocitySamples = 6;
    private readonly Vector3[] handPositions = new Vector3[VelocitySamples];
    private readonly Quaternion[] handRotations = new Quaternion[VelocitySamples];
    private readonly float[] handTimes = new float[VelocitySamples];
    private int sampleIndex;
    private readonly Collider[] overlap = new Collider[16];

    public void Init(VRPlayerRig owner, VRHeldItemMount heldMount, VRLeftInventory inventoryPanel)
    {
        rig = owner;
        mount = heldMount;
        leftInventory = inventoryPanel;
        inventory = GetComponent<InventoryManager>();
        interactor = GetComponent<PlayerInteractor>();
        playerController = GetComponent<PlayerController>();
    }

    // 손바닥 조인트(주먹 구멍 중심) — 없으면 grip
    private Transform Hand => rig == null ? null : (rig.RightPalm != null ? rig.RightPalm : rig.RightHand);

    /// <summary>지금 쥔 월드 물건의 쥐는 곳 조인트 (없으면 null).</summary>
    public VRGripPoint HeldGripPoint { get; private set; }

    /// <summary>쥔 물건이 손에 다 끌려와 자리를 잡았는지 — 손가락 감싸기는 이때 계산.</summary>
    public bool IsSettled => heldObject != null && pullT >= 1f;

    [Header("고쳐 쥐기")]
    [Tooltip("손에 든 아이템을 앞뒤 뒤집기: 주변에 집을 게 없을 때 그립을 이 시간 안에 두 번")]
    [SerializeField] private float regripDoublePressSeconds = 0.4f;
    private float lastEmptyGripTime = -10f;

    private void Update()
    {
        if (rig == null || !rig.IsActive || Hand == null) return;
        SampleHand();

        if (heldObject != null)
        {
            UpdateHeldObject();
            return;
        }

        UpdateEatingSelected();

        if (!GameInput.GripPressedXR) return;
        if (!CanUseHands()) return;

        if (TryFindCandidate(out GameObject target, out bool fromLaser))
        {
            GameInput.ConsumeInteract();
            Grab(target, fromLaser);
            return;
        }

        // 집을 게 없고 레이저도 아무것도 안 가리킬 때 그립 두 번 = 손에 든 아이템 고쳐 쥐기(정수↔역수)
        if (mount == null || !mount.HoldingItem || (interactor != null && interactor.CurrentTarget != null)) return;
        if (mount.ViewHidden) return; // 안 보이는 손 아이템(캠코더를 눈에 댐)은 고쳐 쥐지 않음
        if (Time.unscaledTime - lastEmptyGripTime <= regripDoublePressSeconds)
        {
            lastEmptyGripTime = -10f;
            if (mount.ToggleReverse()) inventory?.PlayItemPickupSound();
        }
        else lastEmptyGripTime = Time.unscaledTime;
    }

    private bool CanUseHands()
    {
        // 컷씬·튜토리얼 팁 등으로 상호작용이 잠겨 있으면 집지 않음
        return interactor != null && interactor.isActiveAndEnabled;
    }

    // ── 집을 대상 찾기 ───────────────────────────────────

    private bool TryFindCandidate(out GameObject target, out bool fromLaser)
    {
        target = null;
        fromLaser = false;

        // 1. 손에 닿은 아이템 (가장 가까운 것)
        float scale = Mathf.Abs(transform.lossyScale.y);
        int count = Physics.OverlapSphereNonAlloc(Hand.position, nearRadius * scale, overlap,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            GameObject owner = FindGrabbable(overlap[i]);
            if (owner == null) continue;
            float d = (overlap[i].ClosestPoint(Hand.position) - Hand.position).sqrMagnitude;
            if (d < best) { best = d; target = owner; }
        }
        if (target != null) return true;

        // 2. 레이저로 가리킨 아이템 (PlayerInteractor가 이미 판정한 대상 — 거리·가림 검사 포함)
        if (interactor != null && interactor.CurrentTarget != null && interactor.CurrentHitCollider != null)
        {
            target = FindGrabbable(interactor.CurrentHitCollider);
            fromLaser = target != null;
        }
        return target != null;
    }

    private GameObject FindGrabbable(Collider col)
    {
        if (col == null || col.transform.IsChildOf(transform)) return null;
        var itemObject = col.GetComponentInParent<ItemObject>();
        if (itemObject != null && itemObject.isActiveAndEnabled && itemObject.itemData != null) return itemObject.gameObject;
        var interactable = col.GetComponentInParent<InteractableItem>();
        if (interactable != null && interactable.isActiveAndEnabled && interactable.TryGetItemData(out _)) return interactable.gameObject;
        return null;
    }

    private static bool TryReadItem(GameObject go, out Items item, out int amount)
    {
        item = null;
        amount = 1;
        var itemObject = go.GetComponent<ItemObject>();
        if (itemObject != null)
        {
            item = itemObject.itemData;
            amount = Mathf.Max(1, itemObject.amount);
            return item != null;
        }
        var interactable = go.GetComponent<InteractableItem>();
        if (interactable != null && interactable.TryGetItemData(out item))
        {
            var field = typeof(InteractableItem).GetField("amount",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field != null) amount = Mathf.Max(1, (int)field.GetValue(interactable));
            return true;
        }
        return false;
    }

    // ── 집기 ─────────────────────────────────────────────

    private void Grab(GameObject target, bool fromLaser)
    {
        if (!TryReadItem(target, out Items item, out int amount)) return;

        // 손전등을 이미 가졌으면 기존처럼 배터리 충전만
        if (FlashlightDuplicatePickup.WouldRefill(item))
        {
            target.GetComponent<IInteractable>()?.Interact(gameObject);
            return;
        }

        // 인벤토리에 자리가 있으면 바로 넣고 그 아이템을 손에 듦(그립을 놓아도 손에 고정) — 손에 있던 건 인벤토리로
        if (CanStoreWithoutSwap(item, amount) && inventory.TryAcquireItem(item, amount))
        {
            // 집은 손 자세에 가장 가까운 쥐는 방법을 손 아이템에도 그대로 (정수·역수, 돌림)
            var grips = target.GetComponentsInChildren<VRGripPoint>(false);
            if (mount != null && grips.Length > 0)
                mount.SetGripChoice(item, VRGripChoice.ChooseBest(grips, Hand.position, Hand.rotation));
            if (mount != null) mount.Stowed = false;
            EquipAcquired(item);
            Destroy(target);
            return;
        }

        // 자리가 없으면 그립을 쥐고 있는 동안만 들고 있음(놓으면 떨어짐) — 왼손 인벤토리에서 빈자리를 만들고 패널 위에서 놓으면 보관
        VRLeftInventory.ShowStatus("인벤토리가 가득 찼다");
        HoldObject(target, item, amount, fromLaser);
    }

    /// <summary>방금 인벤토리에 넣은 아이템을 손에 듦 — 캠코더는 캠코더 칸, 패시브는 손에 들지 않음.</summary>
    private void EquipAcquired(Items item)
    {
        // 캠코더 뷰파인더(전체 화면) 중엔 캠코더를 계속 들고 있게 — 주운 건 인벤토리에만
        var viewfinder = GetComponent<VRCamcorderViewfinder>();
        if (viewfinder != null && viewfinder.IsFullscreen) return;

        if (inventory.IsCamcorderItem(item))
        {
            if (!inventory.IsCamcorderHeld()) inventory.ToggleCamcorderHeld();
            return;
        }
        if (item is PassiveItem) return;
        SelectItem(item);
    }

    /// <summary>교체(선택 칸을 바닥으로 버림) 없이 인벤토리에 들어갈 수 있는지.</summary>
    public bool CanStoreWithoutSwap(Items item, int amount)
    {
        if (inventory == null || item == null) return false;
        if (inventory.IsCamcorderItem(item)) return !inventory.HasCamcorder;
        if (item is PassiveItem) return inventory.GetPassiveItem() == null;

        int maxCount = Mathf.Max(1, item.maxCount);
        foreach (var slot in inventory.slots)
        {
            if (slot != null && slot.item == item)
                return slot.amount + amount <= maxCount;
        }
        return inventory.slots.Count < inventory.capacity && amount <= maxCount;
    }

    private void SelectItem(Items item)
    {
        int index = inventory.slots.FindIndex(s => s != null && s.item == item);
        if (index < 0) return;
        if (inventory.IsCamcorderHeld()) inventory.ToggleCamcorderHeld();
        inventory.SetSelectedSlot(index);
    }

    private void HoldObject(GameObject target, Items item, int amount, bool fromLaser)
    {
        // 손에 아이템이 보이고 있으면 잠깐 넣어 둠 (오른손은 하나만) — 놓으면 다시 손에
        stowedForGrab = false;
        if (mount != null && mount.HoldingItem) { mount.Stowed = true; stowedForGrab = true; }

        heldObject = target;
        var grips = target.GetComponentsInChildren<VRGripPoint>(false);
        VRGripChoice choice = VRGripChoice.ChooseBest(grips, Hand.position, Hand.rotation);
        HeldGripPoint = grips.Length > 0 ? grips[choice.index] : null;
        heldItem = item;
        heldAmount = amount;
        mouthTimer = 0f;

        foreach (var rb in target.GetComponentsInChildren<Rigidbody>())
        {
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
        }
        disabledColliders.Clear();
        foreach (var col in target.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled) continue;
            col.enabled = false;
            disabledColliders.Add(col);
        }

        Transform hand = Hand;
        target.transform.SetParent(hand, true);

        // 쥐는 곳 조인트가 있으면 손바닥 조인트에 맞춰 쏙 들어옴(닿아서 집어도 짧게 끌려옴)
        if (HeldGripPoint != null)
        {
            pullFromLocalPos = target.transform.localPosition;
            pullFromLocalRot = target.transform.localRotation;
            choice.Resolve(HeldGripPoint, out Vector3 gpPos, out Quaternion gpRot);
            GripPointHold(target, gpPos, gpRot, out heldLocalPos, out heldLocalRot);
            pullT = 0f;
        }
        // 손에 쥔 자리: 닿아서 집었으면 지금 상대 위치 그대로, 레이저면 손바닥 앞으로 날아옴
        else if (fromLaser)
        {
            pullFromLocalPos = target.transform.localPosition;
            pullFromLocalRot = target.transform.localRotation;
            heldLocalPos = HoldPointLocal(target);
            heldLocalRot = pullFromLocalRot;
            pullT = 0f;
        }
        else
        {
            heldLocalPos = target.transform.localPosition;
            heldLocalRot = target.transform.localRotation;
            pullT = 1f;
        }

        inventory?.PlayItemPickupSound();
    }

    /// <summary>인벤토리에서 꺼낸(새로 만든) 물건을 손에 쥠.</summary>
    public void HoldSpawned(GameObject go, Items item, int amount)
    {
        Transform hand = Hand;
        go.transform.SetPositionAndRotation(hand.position, hand.rotation);
        HoldObject(go, item, amount, false);
        if (HeldGripPoint != null) return;
        heldLocalPos = HoldPointLocal(go);
        heldLocalRot = Quaternion.identity;
    }

    /// <summary>쥐는 곳(가상 조인트, 월드 자세)이 손바닥 조인트(= 손 로컬 원점·기본 회전)에 오는 물건의 손 로컬 자세.</summary>
    private static void GripPointHold(GameObject target, Vector3 gripPosition, Quaternion gripRotation, out Vector3 localPos, out Quaternion localRot)
    {
        Transform obj = target.transform;
        Transform hand = obj.parent;
        // 물건 기준 조인트 자세
        Quaternion gpInObj = Quaternion.Inverse(obj.rotation) * gripRotation;
        Vector3 gpPosInObj = obj.InverseTransformPoint(gripPosition);
        // 손 로컬에서 조인트가 원점·기본 회전이 되게
        localRot = Quaternion.Inverse(gpInObj);
        Vector3 objScaleInHand = new Vector3(
            obj.lossyScale.x / Mathf.Max(1e-6f, hand.lossyScale.x),
            obj.lossyScale.y / Mathf.Max(1e-6f, hand.lossyScale.y),
            obj.lossyScale.z / Mathf.Max(1e-6f, hand.lossyScale.z));
        localPos = -(localRot * Vector3.Scale(gpPosInObj, objScaleInHand));
    }

    /// <summary>물건 중심이 손바닥 조금 앞에 오게 하는 손 로컬 위치.</summary>
    private Vector3 HoldPointLocal(GameObject target)
    {
        Vector3 centerOffsetWorld = Vector3.zero;
        var renderers = target.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            centerOffsetWorld = b.center - target.transform.position;
        }
        Transform hand = Hand;
        // grip 원점 = 손아귀(주먹 구멍) 중심 — 손 모델이 거기를 감싸 쥠
        Vector3 palm = hand.position;
        return hand.InverseTransformPoint(palm - centerOffsetWorld);
    }

    // ── 들고 있는 동안 ───────────────────────────────────

    private void UpdateHeldObject()
    {
        if (heldObject == null) return;

        if (pullT < 1f)
        {
            pullT = Mathf.Min(1f, pullT + Time.deltaTime / Mathf.Max(0.01f, pullDuration));
            float k = 1f - (1f - pullT) * (1f - pullT);
            heldObject.transform.localPosition = Vector3.Lerp(pullFromLocalPos, heldLocalPos, k);
            heldObject.transform.localRotation = Quaternion.Slerp(pullFromLocalRot, heldLocalRot, k);
        }
        else
        {
            heldObject.transform.localPosition = heldLocalPos;
            heldObject.transform.localRotation = heldLocalRot;
        }

        if (!GameInput.GripHeldXR)
        {
            Release();
            return;
        }

        UpdateEating();
    }

    private void UpdateEating()
    {
        if (!(heldItem is ActiveItem active) || active.effectType == ActiveEffectType.None) { mouthTimer = 0f; return; }
        Camera head = rig.HeadCamera;
        if (head == null) return;

        float scale = Mathf.Abs(transform.lossyScale.y);
        Vector3 mouth = head.transform.position - head.transform.up * 0.08f * scale + head.transform.forward * 0.05f * scale;
        float d = Vector3.Distance(heldObject.transform.position, mouth);
        var r = heldObject.GetComponentInChildren<Renderer>();
        if (r != null) d = Mathf.Min(d, Vector3.Distance(r.bounds.ClosestPoint(mouth), mouth));

        if (d > mouthRadius * scale) { mouthTimer = 0f; return; }
        mouthTimer += Time.deltaTime;
        if (mouthTimer < mouthHoldSeconds) return;

        Eat(active);
    }

    /// <summary>손에 든(선택 칸) 음식·물·약을 입에 대고 있으면 먹음 — 기존 사용(ActiveItem.Use, 인벤토리 1개 소모).</summary>
    private void UpdateEatingSelected()
    {
        if (mount == null || !mount.HoldingItem || inventory == null || inventory.IsCamcorderHeld()
            || !(inventory.GetSelectedItem() is ActiveItem active)
            || active.effectType == ActiveEffectType.None || active.isThrowable || GameInput.BlockXRItemUse)
        {
            selectedMouthTimer = 0f;
            return;
        }

        Camera head = rig.HeadCamera;
        if (head == null || rig.RightAim == null) return;
        float scale = Mathf.Abs(transform.lossyScale.y);
        Vector3 mouth = head.transform.position - head.transform.up * 0.08f * scale + head.transform.forward * 0.05f * scale;
        if (Vector3.Distance(rig.RightAim.position, mouth) > (mouthRadius + 0.04f) * scale)
        {
            selectedMouthTimer = 0f;
            ateAtMouth = false;
            return;
        }
        if (ateAtMouth) return; // 한 번 먹으면 입에서 뗐다가 다시 가져와야 다음 것

        selectedMouthTimer += Time.deltaTime;
        if (selectedMouthTimer < mouthHoldSeconds) return;
        selectedMouthTimer = 0f;
        ateAtMouth = true;
        if (playerController != null) active.Use(playerController);
    }

    private float selectedMouthTimer;
    private bool ateAtMouth;

    private void Eat(ActiveItem active)
    {
        // 인벤토리 밖에 있는 물건이라 ActiveItem.Use(인벤토리에서 1개 소모)를 쓰지 않고 효과·소리만
        var apply = typeof(ActiveItem).GetMethod("ApplyRecoveryEffect",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (apply != null && playerController != null) apply.Invoke(active, new object[] { playerController });
        if (active.useSound != null) GameSfx.PlayClip(active.useSound, active.useSoundVolume);

        heldAmount--;
        if (heldAmount > 0)
        {
            SetWorldAmount(heldObject, heldAmount);
            mouthTimer = 0f;
            return;
        }

        GameObject eaten = heldObject;
        ClearHeld();
        Destroy(eaten);
    }

    // ── 놓기 ─────────────────────────────────────────────

    private void Release()
    {
        GameObject obj = heldObject;
        if (obj == null) return;

        // 열린 왼손 인벤토리 위에서 놓으면 보관
        if (leftInventory != null && leftInventory.IsOpen && leftInventory.IsOverPanel(Hand.position))
        {
            if (TryStoreHeld()) return;
        }

        obj.transform.SetParent(null, true);
        foreach (var col in disabledColliders)
            if (col != null) col.enabled = true;

        Rigidbody rb = obj.GetComponent<Rigidbody>();
        if (rb == null)
        {
            MakeCollidersPhysicsSafe(obj);
            rb = obj.AddComponent<Rigidbody>();
            rb.mass = 0.4f;
        }
        // 손은 몸(CharacterController 캡슐) 안에 있는 경우가 많아, 그대로 놓으면 물리가 물건을 몸 밖으로 세게 밀어내 튕겨 나갔음
        var body = GetComponent<CharacterController>();
        if (body != null)
            foreach (var col in obj.GetComponentsInChildren<Collider>())
                Physics.IgnoreCollision(col, body, true);

        rb.isKinematic = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        EstimateHandVelocity(out Vector3 velocity, out Vector3 angular);
        velocity *= throwVelocityScale;
        if (velocity.magnitude > maxThrowSpeed) velocity = velocity.normalized * maxThrowSpeed;
        rb.linearVelocity = velocity;
        rb.angularVelocity = angular;

        ClearHeld();
    }

    /// <summary>
    /// 오목 MeshCollider에는 움직이는 Rigidbody를 붙일 수 없어 볼록으로.
    /// 충돌체가 전부 트리거면 바닥을 뚫고 떨어지므로 모델 크기의 BoxCollider를 하나 더함.
    /// </summary>
    private static void MakeCollidersPhysicsSafe(GameObject obj)
    {
        bool hasSolid = false;
        foreach (var col in obj.GetComponentsInChildren<Collider>())
        {
            if (col is MeshCollider mc && !mc.convex) mc.convex = true;
            if (col.enabled && !col.isTrigger) hasSolid = true;
        }
        if (hasSolid) return;

        var renderers = obj.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;
        Bounds world = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) world.Encapsulate(renderers[i].bounds);
        var box = obj.AddComponent<BoxCollider>();
        Vector3 s = obj.transform.lossyScale;
        box.center = obj.transform.InverseTransformPoint(world.center);
        box.size = new Vector3(world.size.x / Mathf.Max(1e-4f, Mathf.Abs(s.x)),
                               world.size.y / Mathf.Max(1e-4f, Mathf.Abs(s.y)),
                               world.size.z / Mathf.Max(1e-4f, Mathf.Abs(s.z)));
    }

    private void ClearHeld()
    {
        // 물건을 집느라 넣어 둔 손 아이템은 다시 손에
        if (stowedForGrab && mount != null) mount.Stowed = false;
        stowedForGrab = false;
        heldObject = null;
        HeldGripPoint = null;
        heldItem = null;
        heldAmount = 0;
        disabledColliders.Clear();
        mouthTimer = 0f;
    }

    /// <summary>
    /// 들고 있던 물건을 인벤토리에 넣고 손에서 없앰(왼손 인벤토리에서 부름).
    /// 넣지 못하면 false(손에 그대로).
    /// </summary>
    public bool TryStoreHeld()
    {
        if (heldObject == null || heldItem == null) return false;
        if (!CanStoreWithoutSwap(heldItem, heldAmount))
        {
            VRLeftInventory.ShowStatus("인벤토리가 가득 찼다");
            return false;
        }
        if (!inventory.TryAcquireItem(heldItem, heldAmount)) return false;

        GameObject stored = heldObject;
        ClearHeld();
        Destroy(stored);
        return true;
    }

    private static void SetWorldAmount(GameObject go, int amount)
    {
        var itemObject = go.GetComponent<ItemObject>();
        if (itemObject != null) { itemObject.amount = amount; return; }
        var interactable = go.GetComponent<InteractableItem>();
        if (interactable != null && interactable.TryGetItemData(out Items item)) interactable.SetDroppedItem(item, amount);
    }

    // ── 손 속도 ──────────────────────────────────────────

    private void SampleHand()
    {
        sampleIndex = (sampleIndex + 1) % VelocitySamples;
        handPositions[sampleIndex] = Hand.position;
        handRotations[sampleIndex] = Hand.rotation;
        handTimes[sampleIndex] = Time.time;
    }

    private void EstimateHandVelocity(out Vector3 velocity, out Vector3 angular)
    {
        int newest = sampleIndex;
        int oldest = (sampleIndex + 1) % VelocitySamples;
        float dt = handTimes[newest] - handTimes[oldest];
        if (dt <= 1e-4f) { velocity = Vector3.zero; angular = Vector3.zero; return; }

        velocity = (handPositions[newest] - handPositions[oldest]) / dt;
        Quaternion delta = handRotations[newest] * Quaternion.Inverse(handRotations[oldest]);
        delta.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        angular = float.IsNaN(axis.x) ? Vector3.zero : axis * (angle * Mathf.Deg2Rad / dt);
    }
}
