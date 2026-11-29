using UnityEngine;

/// <summary>
/// VR 머리·손 기준점 — VRUiBridge(눈앞 UI 판)·VRUiPointer(메뉴 레이저)가 씀.
/// 게임 중엔 VRPlayerRig, 플레이어가 없는 메인 메뉴·컷씬에선 VRMenuRig.
/// </summary>
public interface IVRRig
{
    bool IsActive { get; }
    Camera HeadCamera { get; }
    Transform TrackingSpace { get; }
    Transform RightAim { get; }
}
