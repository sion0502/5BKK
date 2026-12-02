using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// VR 메뉴 클릭 — 오른손 레이저로 눈앞 판(VRUiBridge가 바꾼 캔버스)의 버튼·카드를 가리키고 트리거로 누름.
/// 기존 UI(버튼·마우스 올림 강조·스크롤)를 그대로 쓰기 위해, 캔버스의 이벤트 카메라를 오른손에 붙인
/// 보이지 않는 카메라로 두고 그 화면 가운데(= 레이저 방향)로 GraphicRaycaster를 돌림.
///  · 가리키기 = 마우스 올림(Enter/Exit) · 트리거 = 클릭(Down/Up/Click) · 오른쪽 스틱 위아래 = 스크롤
///  · UI를 가리키는 동안 트리거는 UI 전용(손에 든 아이템이 안 쓰임)
/// 실행 순서 −600: 아이템 사용(SelectedItemUseController)·인벤토리·집기보다 먼저 트리거를 처리.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(-600)]
public class VRUiPointer : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [SerializeField] private float maxDistance = 6f;
    [SerializeField] private Color laserColor = new Color(1f, 0.85f, 0.45f, 0.8f);
    [Tooltip("ShowIdleLaser일 때 UI를 안 가리키는 동안의 레이저 색·길이")]
    [SerializeField] private Color idleLaserColor = new Color(0.9f, 0.9f, 0.95f, 0.35f);
    [SerializeField] private float idleLaserLength = 2.5f;

    /// <summary>
    /// 켜면 UI를 안 가리킬 때도 레이저를 흐리게 보여 줌 — 평소엔 손 레이저(VRPlayerRig)가 따로 보이지만,
    /// 세상을 안 그리는 VR 게임오버(GameOverVRStage)에선 그 레이저가 안 보여 어디를 가리키는지 몰랐음 (2026-12-03).
    /// </summary>
    public static bool ShowIdleLaser;

    public bool IsPointingUi { get; private set; }

    private IVRRig rig;
    private VRUiBridge bridge;
    private Camera pointerCamera;
    private LineRenderer laser;
    private GameObject hovered;
    private PointerEventData eventData;
    private EventSystem eventSystem;
    private readonly List<RaycastResult> results = new();
    private readonly List<Canvas> canvases = new();

    public Camera PointerCamera => pointerCamera;

    public void Init(IVRRig owner, VRUiBridge uiBridge)
    {
        rig = owner;
        bridge = uiBridge;

        var go = new GameObject("VR_UiPointerCamera");
        go.transform.SetParent(rig.RightAim, false);
        pointerCamera = go.AddComponent<Camera>();
        pointerCamera.enabled = false;              // 그리지 않음 — 이벤트 판정용
        pointerCamera.stereoTargetEye = StereoTargetEyeMask.None;
        pointerCamera.fieldOfView = 5f;
        pointerCamera.nearClipPlane = 0.01f;
        pointerCamera.farClipPlane = maxDistance * 2f;
        pointerCamera.cullingMask = 0;

        laser = go.AddComponent<LineRenderer>();
        laser.useWorldSpace = true;
        laser.positionCount = 2;
        laser.widthMultiplier = 0.004f;
        laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laser.receiveShadows = false;
        laser.material = new Material(Shader.Find("Sprites/Default"));
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0) go.layer = uiLayer; // 메뉴 위로 보이게 (오버레이 카메라)
        laser.enabled = false;
    }

    private void Update()
    {
        if (rig == null || !rig.IsActive || bridge == null || pointerCamera == null) return;
        EventSystem es = EventSystem.current;
        if (es == null) { SetHover(null); IsPointingUi = false; laser.enabled = false; return; }
        if (eventData == null || eventSystem != es) { eventData = new PointerEventData(es); eventSystem = es; hovered = null; }

        // 이벤트 카메라를 손으로
        bridge.GetVisibleCanvases(canvases);
        foreach (var c in canvases) if (c.worldCamera != pointerCamera) c.worldCamera = pointerCamera;

        eventData.Reset();
        eventData.position = new Vector2(pointerCamera.pixelWidth * 0.5f, pointerCamera.pixelHeight * 0.5f);
        eventData.button = PointerEventData.InputButton.Left;

        RaycastResult best = default;
        bool found = false;
        canvases.Sort((a, b) => b.sortingOrder.CompareTo(a.sortingOrder));
        foreach (var canvas in canvases)
        {
            var raycaster = canvas.GetComponent<GraphicRaycaster>();
            if (raycaster == null || !raycaster.isActiveAndEnabled) continue;
            results.Clear();
            raycaster.Raycast(eventData, results);
            foreach (var r in results)
            {
                if (r.gameObject == null || r.distance > maxDistance * Mathf.Abs(rig.TrackingSpace.lossyScale.y)) continue;
                if (!found || r.depth > best.depth) { best = r; found = true; }
            }
            if (found) break; // 위에 그려지는 캔버스 우선
        }

        IsPointingUi = found;
        eventData.pointerCurrentRaycast = best;
        GameObject target = found ? best.gameObject : null;
        SetHover(target);
        if (!found && ShowIdleLaser)
            DrawLaser(rig.RightAim.position + rig.RightAim.forward * idleLaserLength * Mathf.Abs(rig.TrackingSpace.lossyScale.y), true, idleLaserColor);
        else
            DrawLaser(found ? best.worldPosition : Vector3.zero, found, laserColor);

        if (!found) return;

        // UI를 가리키는 동안 트리거·그립은 UI 전용
        if (GameInput.TriggerPressedXR)
        {
            GameInput.ConsumeUse();
            Click(target);
        }
        if (GameInput.GripPressedXR) GameInput.ConsumeInteract();

        int scroll = GameInput.ScrollStep;
        if (scroll != 0)
        {
            eventData.scrollDelta = new Vector2(0f, scroll * 1f);
            ExecuteEvents.ExecuteHierarchy(target, eventData, ExecuteEvents.scrollHandler);
        }
    }

    private void SetHover(GameObject target)
    {
        GameObject newHandler = target != null ? ExecuteEvents.GetEventHandler<IPointerEnterHandler>(target) : null;
        if (newHandler == hovered) return;
        if (hovered != null && eventData != null) ExecuteEvents.Execute(hovered, eventData, ExecuteEvents.pointerExitHandler);
        hovered = newHandler;
        if (hovered != null && eventData != null)
        {
            eventData.pointerEnter = hovered;
            ExecuteEvents.Execute(hovered, eventData, ExecuteEvents.pointerEnterHandler);
        }
    }

    private void Click(GameObject target)
    {
        eventData.pressPosition = eventData.position;
        eventData.pointerPressRaycast = eventData.pointerCurrentRaycast;
        eventData.clickCount = 1;
        eventData.clickTime = Time.unscaledTime;

        GameObject down = ExecuteEvents.ExecuteHierarchy(target, eventData, ExecuteEvents.pointerDownHandler);
        GameObject clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
        eventData.pointerPress = down != null ? down : clickHandler;
        eventData.rawPointerPress = target;

        ExecuteEvents.Execute(eventData.pointerPress, eventData, ExecuteEvents.pointerUpHandler);
        if (clickHandler != null) ExecuteEvents.Execute(clickHandler, eventData, ExecuteEvents.pointerClickHandler);
        eventData.pointerPress = null;
    }

    private void DrawLaser(Vector3 end, bool on, Color color)
    {
        laser.enabled = on;
        if (!on) return;
        Vector3 start = rig.RightAim.position;
        laser.SetPosition(0, start);
        laser.SetPosition(1, end);
        laser.startColor = color;
        laser.endColor = color;
    }

    private void OnDisable()
    {
        SetHover(null);
        if (laser != null) laser.enabled = false;
        IsPointingUi = false;
    }
}
