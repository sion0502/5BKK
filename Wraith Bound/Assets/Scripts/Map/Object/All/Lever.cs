using UnityEngine;

public class Lever : MonoBehaviour
{
    [SerializeField] private LockDoor targetDoor;

    private bool isActivated = false;

    // 플레이어가 레버 트리거 안에 있는지 — OnTriggerStay는 물리 단계(FixedUpdate)라 거기서 GetKeyDown을 읽으면
    // 누른 프레임을 놓칠 수 있어서, 머문 시각만 기록하고 입력은 Update에서 읽음
    private float lastPlayerStay = -1f;
    private const float StayGrace = 0.15f;

    private void OnTriggerStay(Collider other)
    {
        if (other.GetComponentInParent<PlayerController>() != null)
            lastPlayerStay = Time.time;
    }

    private void Update()
    {
        // 플레이어가 레버 근처에서 E(VR: 오른손 그립)를 누르면 — 2026-11-30 VR 대응: GameInput
        if (!isActivated && Time.time - lastPlayerStay <= StayGrace && GameInput.InteractPressed)
        {
            ActivateLever();
        }
    }

    private void ActivateLever()
    {
        isActivated = true;
        Debug.Log(gameObject.name + " 작동됨!");

        // 연결된 특정 문만 잠금 해제!
        if (targetDoor != null)
        {
            targetDoor.UnlockDoor();
        }
    }
}
