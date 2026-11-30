using System;

/// <summary>Quest 컨트롤러 버튼 — 튜토리얼 그림에서 파랗게 표시할 곳.</summary>
[Flags]
public enum VRButtons
{
    None = 0,
    LeftStick = 1 << 0,
    RightStick = 1 << 1,
    LeftTrigger = 1 << 2,
    RightTrigger = 1 << 3,
    LeftGrip = 1 << 4,
    RightGrip = 1 << 5,
    X = 1 << 6,
    Y = 1 << 7,
    A = 1 << 8,
    B = 1 << 9,
    Menu = 1 << 10,
}

/// <summary>VR 튜토리얼 한 항목 — 팝업 제목·설명, 팝업을 닫은 뒤 시야 아래 안내 문구, 파랗게 표시할 버튼.</summary>
public sealed class VRTutorialEntry
{
    public string title;
    public string message;
    public string objective;
    public VRButtons buttons;

    public VRTutorialEntry(string title, string message, string objective, VRButtons buttons)
    {
        this.title = title;
        this.message = message;
        this.objective = objective;
        this.buttons = buttons;
    }
}

/// <summary>
/// VR 튜토리얼 문구 (2026-11-30 사용자 회의 — VR에서도 키보드·마우스 설명이 나오던 것).
/// 데스크톱 문구(TutorialDefaults·프리팹)는 그대로 두고, VR이면 단계·팁 종류에 따라 여기 문구로 바꿔 보여 줌.
/// </summary>
public static class VRTutorialContent
{
    /// <summary>지금 VR로 플레이 중인지 — VR 세션이 켜졌거나 헤드셋 화면이 실제로 켜짐.</summary>
    public static bool IsVR => ForceForTest || VRSession.IsOn || GameInput.XRActive;

    /// <summary>에디터 확인용 — 헤드셋 없이 VR 튜토리얼 화면을 띄움 (진행 안내는 Camera.main 앞에).</summary>
    public static bool ForceForTest;

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => ForceForTest = false;

    public static VRTutorialEntry ForStep(TutorialCondition condition)
    {
        switch (condition)
        {
            case TutorialCondition.Move:
                return new VRTutorialEntry("이동",
                    "<b>왼손 스틱</b>을 밀면 그 방향으로 걸어갑니다.\n실제로 몇 걸음 걸어도 됩니다.",
                    "왼손 스틱으로 주변을 걸어 보세요", VRButtons.LeftStick);
            case TutorialCondition.VRTurn:
                return new VRTutorialEntry("회전",
                    "<b>오른손 스틱</b>을 좌우로 밀면 몸이 돌아갑니다.\n고개만 돌려도 주변을 둘러볼 수 있습니다.",
                    "오른손 스틱을 좌우로 밀어 몸을 돌려 보세요", VRButtons.RightStick);
            case TutorialCondition.Sprint:
                return new VRTutorialEntry("달리기",
                    "<b>왼손 트리거</b>를 누르고 있는 동안 달립니다.\n달리면 기력(왼손목 흰 줄)이 줄어듭니다.",
                    "왼손 트리거를 누른 채 앞으로 달려 보세요", VRButtons.LeftTrigger | VRButtons.LeftStick);
            case TutorialCondition.Crouch:
                return new VRTutorialEntry("웅크리기",
                    "<b>B</b>를 누르고 있는 동안 웅크립니다.\n웅크리면 발소리가 작아집니다.",
                    "B를 누른 채 웅크려 보세요", VRButtons.B);
            case TutorialCondition.RearView:
                return new VRTutorialEntry("뒤돌아보기",
                    "고개를 돌려 뒤를 확인하세요.\n쫓길 때 뒤를 보며 도망칠 수 있습니다.",
                    "고개를 돌려 뒤를 보세요", VRButtons.None);
            case TutorialCondition.CamcorderHold:
                return new VRTutorialEntry("캠코더",
                    "<b>Y</b>를 누르면 오른손에 캠코더를 꺼냅니다.\n다시 누르면 집어넣습니다.",
                    "Y로 캠코더를 꺼내세요", VRButtons.Y);
            case TutorialCondition.CamcorderViewfinder:
                return new VRTutorialEntry("캠코더 화면",
                    "캠코더를 든 채 <b>오른손 트리거</b>로 화면을 켭니다.\n화면을 눈앞에 바짝 대면 나이트비전으로 크게 봅니다.\n어둠 속을 볼 수 있습니다.",
                    "오른손 트리거로 캠코더 화면을 켜세요", VRButtons.RightTrigger);
            case TutorialCondition.CamcorderZoom:
                return new VRTutorialEntry("줌",
                    "화면을 켠 채 <b>오른손 스틱</b>을 위아래로 튕기면 확대·축소합니다.",
                    "오른손 스틱 위아래로 줌을 조절하세요", VRButtons.RightStick);
            case TutorialCondition.CamcorderStow:
                return new VRTutorialEntry("캠코더 넣기",
                    "<b>Y</b>를 누르면 캠코더를 집어넣습니다.",
                    "Y로 캠코더를 집어넣으세요", VRButtons.Y);
            case TutorialCondition.PickUpFlashlight:
                return new VRTutorialEntry("손전등 줍기",
                    "<b>오른손 레이저</b>로 앞의 데스크에 놓인 손전등을 가리키고\n<b>오른손 그립</b>을 누르면 손에 듭니다.\n가까이 있으면 손을 뻗어 직접 잡아도 됩니다.",
                    "레이저로 손전등을 가리키고 오른손 그립", VRButtons.RightGrip);
            case TutorialCondition.SelectFlashlight:
                return new VRTutorialEntry("손전등 들기",
                    "<b>왼손 그립</b>을 쥐면 인벤토리가 펼쳐집니다.\n레이저로 손전등 칸을 가리키고 <b>오른손 그립</b>을 누르세요.",
                    "인벤토리에서 손전등을 꺼내 드세요", VRButtons.LeftGrip | VRButtons.RightGrip);
            case TutorialCondition.FlashlightOn:
                return new VRTutorialEntry("손전등 켜기",
                    "손전등을 든 채 <b>오른손 트리거</b>를 누르면 켜고 끕니다.\n빛은 손전등 머리가 향하는 쪽으로 나갑니다.",
                    "오른손 트리거로 손전등을 켜세요", VRButtons.RightTrigger);
            case TutorialCondition.StatusInfo:
                return new VRTutorialEntry("손목 팔찌",
                    "<b>왼손목</b>을 보세요. 팔찌의 붉은 줄은 <b>체력</b>, 흰 줄은 <b>기력</b>입니다.\n줄이 짧아질수록 줄어든 것이고, 기력이 다 떨어지면 달릴 수 없습니다.",
                    "왼손목을 들어 팔찌를 보세요", VRButtons.None);
            case TutorialCondition.OpenCabinet:
                return new VRTutorialEntry("캐비닛",
                    "캐비닛 문을 <b>레이저</b>로 가리키고 <b>오른손 그립</b>으로 엽니다.\n안에 아이템이 들어 있을 수 있습니다.",
                    "레이저로 캐비닛 문을 가리키고 오른손 그립", VRButtons.RightGrip);
            case TutorialCondition.ExpandInventory:
                return new VRTutorialEntry("인벤토리",
                    "<b>왼손 그립</b>을 쥐고 있으면 왼손 위에 인벤토리 칸이 펼쳐집니다.\n오른손 레이저로 칸을 가리키고 <b>오른손 그립</b>을 누르면 그 아이템을 손에 듭니다.",
                    "왼손 그립을 쥐어 인벤토리를 펼쳐 보세요", VRButtons.LeftGrip | VRButtons.RightGrip);
        }

        return null;
    }

    /// <summary>팁의 VR 문구 — 팁에 직접 넣은 VR 문구(vrMessage)가 있으면 그것, 없으면 종류별 기본.</summary>
    public static VRTutorialEntry ForTip(TutorialTip tip)
    {
        if (tip == null) return null;
        if (!string.IsNullOrEmpty(tip.vrMessage))
            return new VRTutorialEntry(tip.title, tip.vrMessage, null, tip.vrButtons);

        switch (tip.trigger)
        {
            case TutorialTipTrigger.AcquireUsableItem:
                return new VRTutorialEntry(tip.title,
                    "<b>왼손 그립</b>으로 인벤토리를 펼치고, 레이저로 아이템을 가리킨 뒤 <b>오른손 그립</b>으로 손에 듭니다.\n손에 든 채 <b>A를 길게</b> 누르면 사용합니다.\n먹을 것은 입에 갖다 대도 먹을 수 있습니다.",
                    null, VRButtons.LeftGrip | VRButtons.RightGrip | VRButtons.A);
            case TutorialTipTrigger.AcquireBattery:
                return new VRTutorialEntry(tip.title,
                    "손전등을 손에 든 채 <b>X</b>를 누르면\n건전지로 손전등을 충전합니다.",
                    null, VRButtons.X);
            case TutorialTipTrigger.AimHidingSpot:
                return new VRTutorialEntry(tip.title,
                    "숨을 수 있는 곳입니다. 레이저로 가리키고 <b>오른손 그립</b>으로 들어가 숨고\n다시 <b>오른손 그립</b>을 누르면 나옵니다.\n숨어 있으면 적에게 들키지 않습니다.",
                    null, VRButtons.RightGrip);
            case TutorialTipTrigger.AimDoor:
                return new VRTutorialEntry(tip.title,
                    "문을 레이저로 가리키고 <b>오른손 그립</b>을 누르면 열고 닫을 수 있습니다.\n문을 닫아 두면 적의 시야를 가릴 수 있습니다.",
                    null, VRButtons.RightGrip);
            case TutorialTipTrigger.AimLockedDoorKey:
                return new VRTutorialEntry(tip.title,
                    "자물쇠로 잠긴 문입니다.\n<b>열쇠</b>를 가지고 있다면 문을 레이저로 가리키고 <b>오른손 트리거</b>로 엽니다.",
                    null, VRButtons.RightTrigger);
            case TutorialTipTrigger.AimLockedDoorLever:
                return new VRTutorialEntry(tip.title,
                    "장치로 잠긴 문입니다.\n주변에서 <b>레버나 스위치</b>를 찾아 작동시키면 열립니다.",
                    null, VRButtons.None);
            case TutorialTipTrigger.AimLampSwitch:
                return new VRTutorialEntry(tip.title,
                    "전등 스위치입니다. 레이저로 가리키고 <b>오른손 그립</b>으로 누르면\n연결된 구역의 전등이 켜집니다.",
                    null, VRButtons.RightGrip);
        }

        return new VRTutorialEntry(tip.title, tip.message, null, VRButtons.None);
    }
}
