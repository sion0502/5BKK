using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// VR 왼손 인벤토리. 왼손 그립을 쥐고 있는 동안 왼손 위에 칸 목록이 펼쳐짐(얼굴 쪽을 봄).
/// - 오른손 레이저로 칸을 가리키고 오른손 그립: 그 아이템을 손에 듦 — 손에 있던 건 인벤토리로(교체).
///   빈 칸을 고르면 손이 빔. (인벤토리 선택 칸 = 손에 든 아이템)
/// - 여는 동안엔 손에 든 아이템이 쓰이지 않음(GameInput.BlockXRItemUse — 트리거·A·X 무시),
///   오른손 그립은 칸 고르기 전용(월드 물건 집기·문 열기 안 함)
/// - 월드에서 집어 쥔 물건을 패널 가까이에서 놓기: 보관 (VRHandGrabber.Release가 IsOverPanel을 보고 TryStoreHeld)
/// 인벤토리 로직(칸 수·종류·최대 수량)은 InventoryManager 그대로.
/// 실행 순서 −510: VRHandGrabber(−500)보다 먼저 그립을 처리.
/// </summary>
[DefaultExecutionOrder(-510)]
public class VRLeftInventory : MonoBehaviour
{
    [Header("배치 (왼손 기준, m)")]
    [SerializeField] private Vector3 panelOffset = new Vector3(0.02f, 0.11f, 0.03f);
    [SerializeField] private float cellSize = 0.06f;
    [SerializeField] private float cellGap = 0.01f;
    [SerializeField] private int columns = 4;

    [Header("색")]
    [SerializeField] private Color cellColor = new Color(0.08f, 0.07f, 0.06f, 0.85f);
    [SerializeField] private Color emptyColor = new Color(0.08f, 0.07f, 0.06f, 0.45f);
    [SerializeField] private Color hoverColor = new Color(0.55f, 0.42f, 0.2f, 0.95f);
    [SerializeField] private Color heldBorder = new Color(1f, 0.82f, 0.4f, 1f);

    public bool IsOpen { get; private set; }

    private static VRLeftInventory instance;
    private const float Px = 1000f; // 캔버스 1단위 = 1mm

    private VRPlayerRig rig;
    private VRHeldItemMount mount;
    private VRHandGrabber grabber;
    private InventoryManager inventory;
    private PlayerController playerController;
    private PlayerInteractor interactor;

    private Transform panelRoot;
    private RectTransform panelRect;
    private TextMeshProUGUI titleLabel;
    private TextMeshProUGUI statusLabel;
    private float statusUntil;
    private readonly List<Cell> cells = new();
    private string layoutSignature;
    private int hoveredIndex = -1;

    private class Cell
    {
        public RectTransform rect;
        public Image background;
        public Image border;
        public Image icon;
        public TextMeshProUGUI nameLabel;
        public TextMeshProUGUI countLabel;
        public int slotIndex;      // 일반 칸 번호, −1 = 캠코더 칸
        public Items item;
        public int amount;
    }

    public void Init(VRPlayerRig owner, VRHeldItemMount heldMount, VRHandGrabber handGrabber)
    {
        instance = this;
        rig = owner;
        mount = heldMount;
        grabber = handGrabber;
        inventory = GetComponent<InventoryManager>();
        playerController = GetComponent<PlayerController>();
        interactor = GetComponent<PlayerInteractor>();
        BuildPanel();
        SetOpen(false);
    }

    /// <summary>VR 인벤토리 위에 잠깐 안내 문구 (패널이 닫혀 있으면 화면 안내로).</summary>
    public static void ShowStatus(string text, float seconds = 1.6f)
    {
        if (instance != null && instance.statusLabel != null && instance.IsOpen)
        {
            instance.statusLabel.text = text;
            instance.statusUntil = Time.unscaledTime + seconds;
            return;
        }
        ScreenMessageUI.Show(text, seconds);
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        GameInput.BlockXRItemUse = false;
    }

    // ── 매 프레임 ────────────────────────────────────────

    private void Update()
    {
        if (rig == null || !rig.IsActive || panelRoot == null) return;

        bool canOpen = GameInput.LeftGripHeldXR && interactor != null && interactor.isActiveAndEnabled && Time.timeScale > 0f;
        if (canOpen != IsOpen) SetOpen(canOpen);
        // 여는 동안엔 손에 든 아이템이 쓰이지 않게 (트리거·A·X)
        GameInput.BlockXRItemUse = IsOpen;
        if (!IsOpen) return;

        RefreshCellsIfChanged();
        PlacePanel();
        UpdateHover();
        HandleRightHand();
        RefreshVisuals();
    }

    private void LateUpdate()
    {
        // 몸이 움직인 뒤 최종 위치로 한 번 더
        if (IsOpen) PlacePanel();
    }

    private void SetOpen(bool open)
    {
        IsOpen = open;
        if (panelRoot != null) panelRoot.gameObject.SetActive(open);
        hoveredIndex = -1;
        if (open)
        {
            layoutSignature = null;
            RefreshCellsIfChanged();
            PlacePanel();
        }
    }

    private void PlacePanel()
    {
        Transform left = rig.LeftHand;
        Camera head = rig.HeadCamera;
        if (left == null || head == null) return;

        // 손 위쪽(머리 위 방향 기준)·손바닥 앞, 얼굴을 봄
        Vector3 up = rig.TrackingSpace.up;
        Vector3 toHead = head.transform.position - left.position;
        Vector3 flatToHead = Vector3.ProjectOnPlane(toHead, up).normalized;
        if (flatToHead.sqrMagnitude < 1e-4f) flatToHead = -head.transform.forward;
        Vector3 right = Vector3.Cross(up, flatToHead).normalized;
        float s = Mathf.Abs(rig.TrackingSpace.lossyScale.y);

        Vector3 pos = left.position + (up * panelOffset.y + flatToHead * panelOffset.z - right * panelOffset.x) * s;
        panelRoot.position = pos;
        Vector3 lookDir = pos - head.transform.position;
        if (lookDir.sqrMagnitude > 1e-6f) panelRoot.rotation = Quaternion.LookRotation(lookDir, up);
    }

    // ── 오른손 (레이저로 칸 가리키기) ─────────────────────

    private bool laserOnPanel;
    private float laserDistance;

    private void UpdateHover()
    {
        hoveredIndex = -1;
        laserOnPanel = false;
        Transform aim = rig.RightAim;
        if (aim == null || panelRect == null) return;

        // 패널 평면과 오른손 레이저의 교점
        var plane = new Plane(panelRect.forward, panelRect.position);
        var ray = new Ray(aim.position, aim.forward);
        if (!plane.Raycast(ray, out float enter) || enter <= 0f) return;
        float maxDistance = 2.5f * Mathf.Abs(rig.TrackingSpace.lossyScale.y);
        if (enter > maxDistance) return;

        Vector3 hit = ray.GetPoint(enter);
        Vector3 local = panelRect.InverseTransformPoint(hit); // mm
        Vector2 half = panelRect.sizeDelta * 0.5f;
        if (Mathf.Abs(local.x) > half.x + 10f || Mathf.Abs(local.y) > half.y + 30f) return;

        laserOnPanel = true;
        laserDistance = enter;

        float halfCell = cellSize * Px * 0.5f + cellGap * Px * 0.5f;
        for (int i = 0; i < cells.Count; i++)
        {
            Vector2 c = cells[i].rect.anchoredPosition;
            if (Mathf.Abs(local.x - c.x) <= halfCell && Mathf.Abs(local.y - c.y) <= halfCell)
            {
                hoveredIndex = i;
                break;
            }
        }
    }

    /// <summary>레이저 표시용 — 패널에 닿았는지·거리·칸 위인지.</summary>
    public bool TryGetLaserHit(out float distance, out bool onCell)
    {
        distance = laserDistance;
        onCell = hoveredIndex >= 0;
        return IsOpen && laserOnPanel;
    }

    /// <summary>손 위치가 펼쳐진 패널 가까이(앞뒤 8cm 안, 가장자리 3cm 여유)인지 — 쥔 물건을 놓아 보관할 때.</summary>
    public bool IsOverPanel(Vector3 worldPos)
    {
        if (!IsOpen || panelRect == null) return false;
        Vector3 local = panelRect.InverseTransformPoint(worldPos); // mm 단위
        Vector2 half = panelRect.sizeDelta * 0.5f;
        float margin = 30f;
        return Mathf.Abs(local.x) <= half.x + margin && Mathf.Abs(local.y) <= half.y + margin && Mathf.Abs(local.z) <= 80f;
    }

    private void HandleRightHand()
    {
        // 인벤토리를 여는 동안 오른손 그립은 칸 고르기 전용 (월드 물건 집기·문 열기 안 함)
        if (!GameInput.GripPressedXR) return;
        if (grabber != null && grabber.IsHoldingObject) return; // 쥔 물건은 패널 위에서 놓으면 보관
        GameInput.ConsumeInteract();

        if (hoveredIndex < 0) return;
        Equip(cells[hoveredIndex]);
    }

    /// <summary>고른 칸을 손에 듦 — 손에 있던 건 인벤토리로(선택만 바뀌므로 자동 교체). 빈 칸이면 손을 비움.</summary>
    private void Equip(Cell cell)
    {
        if (cell.slotIndex < 0)
        {
            if (!inventory.IsCamcorderHeld()) inventory.ToggleCamcorderHeld();
            if (mount != null) mount.Stowed = false;
            ShowStatus(cell.item != null ? cell.item.itemName : "캠코더");
            return;
        }

        if (inventory.IsCamcorderHeld()) inventory.ToggleCamcorderHeld();
        bool alreadySelected = inventory.selectedSlotIndex == cell.slotIndex;
        inventory.SetSelectedSlot(cell.slotIndex);

        if (cell.item == null)
        {
            if (mount != null) mount.Stowed = true;
            ShowStatus("빈손");
            return;
        }

        if (mount != null && (alreadySelected || mount.Stowed)) mount.Stowed = false;
        ShowStatus(cell.item.itemName);
    }

    // ── 칸 만들기·갱신 ───────────────────────────────────

    private void BuildPanel()
    {
        var root = new GameObject("VR_LeftInventory");
        panelRoot = root.transform;
        panelRoot.SetParent(rig.TrackingSpace, false);

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.transform.SetParent(panelRoot, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;
        panelRect = (RectTransform)canvasGo.transform;
        panelRect.localScale = Vector3.one / Px;
        panelRect.localPosition = Vector3.zero;
        panelRect.localRotation = Quaternion.identity;

        var bg = MakeImage("Background", panelRect, new Color(0f, 0f, 0f, 0.35f));
        bg.rectTransform.anchorMin = Vector2.zero;
        bg.rectTransform.anchorMax = Vector2.one;
        bg.rectTransform.offsetMin = new Vector2(-8f, -8f);
        bg.rectTransform.offsetMax = new Vector2(8f, 26f);

        titleLabel = MakeLabel("Title", panelRect, 11f, TextAlignmentOptions.TopLeft, new Color(0.93f, 0.86f, 0.74f));
        titleLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
        titleLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
        titleLabel.rectTransform.pivot = new Vector2(0.5f, 0f);
        titleLabel.rectTransform.sizeDelta = new Vector2(0f, 16f);
        titleLabel.rectTransform.anchoredPosition = new Vector2(0f, 4f);

        statusLabel = MakeLabel("Status", panelRect, 11f, TextAlignmentOptions.TopRight, new Color(1f, 0.82f, 0.45f));
        statusLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
        statusLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
        statusLabel.rectTransform.pivot = new Vector2(0.5f, 0f);
        statusLabel.rectTransform.sizeDelta = new Vector2(0f, 16f);
        statusLabel.rectTransform.anchoredPosition = new Vector2(0f, 4f);
    }

    private void RefreshCellsIfChanged()
    {
        string sig = BuildSignature();
        if (sig == layoutSignature) return;
        layoutSignature = sig;

        foreach (var c in cells) if (c.rect != null) Destroy(c.rect.gameObject);
        cells.Clear();

        int capacity = inventory != null ? inventory.capacity : 0;
        for (int i = 0; i < capacity; i++)
        {
            InventorySlot slot = i < inventory.slots.Count ? inventory.slots[i] : null;
            cells.Add(CreateCell(i, slot != null ? slot.item : null, slot != null ? slot.amount : 0));
        }
        if (inventory != null && inventory.HasCamcorder)
            cells.Add(CreateCell(-1, inventory.GetCamcorder(), 1));

        LayoutCells();
        titleLabel.text = $"소지품 {inventory.slots.Count}/{capacity}";
    }

    private string BuildSignature()
    {
        if (inventory == null) return "";
        var sb = new System.Text.StringBuilder();
        sb.Append(inventory.capacity).Append('|').Append(inventory.HasCamcorder);
        foreach (var slot in inventory.slots)
            sb.Append('|').Append(slot != null && slot.item != null ? slot.item.GetInstanceID() : 0).Append('x').Append(slot != null ? slot.amount : 0);
        return sb.ToString();
    }

    private void LayoutCells()
    {
        float sizePx = cellSize * Px;
        float gapPx = cellGap * Px;
        int cols = Mathf.Max(1, Mathf.Min(columns, cells.Count));
        int rows = Mathf.Max(1, Mathf.CeilToInt(cells.Count / (float)cols));
        float width = cols * sizePx + (cols - 1) * gapPx;
        float height = rows * sizePx + (rows - 1) * gapPx;
        panelRect.sizeDelta = new Vector2(width, height);

        for (int i = 0; i < cells.Count; i++)
        {
            int col = i % cols;
            int row = i / cols;
            var rt = cells[i].rect;
            rt.sizeDelta = new Vector2(sizePx, sizePx);
            rt.anchoredPosition = new Vector2(-width * 0.5f + sizePx * 0.5f + col * (sizePx + gapPx),
                                              height * 0.5f - sizePx * 0.5f - row * (sizePx + gapPx));
        }
    }

    private Cell CreateCell(int slotIndex, Items item, int amount)
    {
        var go = new GameObject(slotIndex < 0 ? "Cell_Camcorder" : "Cell_" + slotIndex, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(panelRect, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);

        var cell = new Cell { rect = rt, slotIndex = slotIndex, item = item, amount = amount };

        cell.border = MakeImage("Border", rt, heldBorder);
        Stretch(cell.border.rectTransform, -2.5f);
        cell.background = MakeImage("Background", rt, item != null ? cellColor : emptyColor);
        Stretch(cell.background.rectTransform, 0f);

        if (item != null && item.icon != null)
        {
            cell.icon = MakeImage("Icon", rt, Color.white);
            cell.icon.sprite = item.icon;
            cell.icon.preserveAspect = true;
            Stretch(cell.icon.rectTransform, 7f);
            cell.icon.rectTransform.offsetMin = new Vector2(7f, 13f);
        }

        cell.nameLabel = MakeLabel("Name", rt, 8f, TextAlignmentOptions.Bottom, new Color(0.93f, 0.86f, 0.74f));
        Stretch(cell.nameLabel.rectTransform, 2f);
        cell.nameLabel.text = item != null ? item.itemName : "";
        if (item != null && item.icon == null)
        {
            cell.nameLabel.alignment = TextAlignmentOptions.Center;
            cell.nameLabel.fontSize = 10f;
        }

        cell.countLabel = MakeLabel("Count", rt, 9f, TextAlignmentOptions.TopRight, Color.white);
        Stretch(cell.countLabel.rectTransform, 3f);
        cell.countLabel.text = item != null && amount > 1 ? "x" + amount : "";

        return cell;
    }

    private void RefreshVisuals()
    {
        // 손에 든 칸: 캠코더를 들었으면 캠코더 칸, 아니면 선택 칸 (넣어 둔 상태면 없음)
        bool handVisible = mount == null || !mount.Stowed;
        bool camcorderHeld = inventory != null && inventory.IsCamcorderHeld();

        for (int i = 0; i < cells.Count; i++)
        {
            Cell c = cells[i];
            bool isHeld = handVisible && c.item != null &&
                          (c.slotIndex < 0 ? camcorderHeld : (!camcorderHeld && inventory.selectedSlotIndex == c.slotIndex));
            c.border.enabled = isHeld;
            c.background.color = i == hoveredIndex ? hoverColor : (c.item != null ? cellColor : emptyColor);
        }

        if (statusLabel != null && Time.unscaledTime > statusUntil) statusLabel.text = "";
        if (titleLabel != null) titleLabel.enabled = statusLabel == null || string.IsNullOrEmpty(statusLabel.text);
    }

    // ── UI 도우미 ────────────────────────────────────────

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static TextMeshProUGUI MakeLabel(string name, Transform parent, float size, TextAlignmentOptions align, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        var font = UIFontConfig.UI;
        if (font != null) t.font = font;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }
}
