using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[RequireComponent(typeof(BoxCollider))]
public class ExitEventCube : MonoBehaviour
{
    [Header("Scene")]
    public string targetSceneName = "Hub";

    [Header("Fade")]
    public Image fadeImage;
    public float walkSpeed = 3f;
    public float walkDistance = 5f;
    public float blackHoldDuration = 0.35f;
    public AnimationCurve fadeCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("켜면 들어서는 순간 입력 없이 이 시간 동안 저절로 앞으로 걸어가며 페이드 아웃 → 허브 (2026-12-03 사용자 요청: 끝까지 안 걸어가도 되게. " +
             "예전엔 앞으로 키를 누른 채 walkDistance를 다 걸어야 했고, VR 스틱은 그 입력을 안 읽어 멈춰 있었음). 끄면 예전 방식")]
    public bool autoFade = true;
    public float autoFadeDuration = 1.1f;

    [Header("Direction")]
    public bool useNegativeForward = true;
    [Tooltip("켜면 큐브 방향 대신 '플레이어가 들어온 쪽 → 큐브 중심' 방향으로 걸어 나감 (2026-11-19: 시연 씬에서 큐브 방향이 대문 쪽이라 탈출구를 지나면 뒤로 걸었음)")]
    public bool walkAwayFromEntry = true;

    private bool isTransitioning;
    private BoxCollider trigger;

    private void Awake()
    {
        trigger = GetComponent<BoxCollider>();
        trigger.isTrigger = true;

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = gameObject.AddComponent<Rigidbody>();
        }

        rb.isKinematic = true;
        rb.useGravity = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (isTransitioning || !other.CompareTag("Player"))
        {
            return;
        }

        isTransitioning = true;
        StartCoroutine(ExitWalkFadeSequence(other.gameObject));
    }

    private IEnumerator ExitWalkFadeSequence(GameObject player)
    {
        CharacterController controller = player.GetComponent<CharacterController>();
        if (controller == null)
        {
            LoadHubImmediate();
            yield break;
        }

        Image fade = ScreenFader.Prepare(fadeImage);
        ScreenFader.SetAlpha(fade, 0f);

        MonoBehaviour mouseLook = player.GetComponentInChildren<Camera>(true)
            ?.GetComponent("MouseLook") as MonoBehaviour;

        SetPlayerScriptsEnabled(player, mouseLook, false);

        Vector3 walkDirection = useNegativeForward ? -transform.forward : transform.forward;
        if (walkAwayFromEntry)
        {
            Vector3 through = transform.position - player.transform.position;
            through.y = 0f;
            if (through.sqrMagnitude > 0.01f)
            {
                walkDirection = through;
            }
        }

        walkDirection.y = 0f;
        walkDirection.Normalize();

        float gravity = -10f;
        float verticalVelocity = 0f;
        float walked = 0f;

        if (autoFade)
        {
            // VR은 몸을 스크립트로 밀면 멀미 — 제자리에서 페이드만
            bool vr = VRTutorialContent.IsVR;
            for (float t = 0f; t < autoFadeDuration; t += Time.deltaTime)
            {
                if (!vr)
                {
                    verticalVelocity = controller.isGrounded ? -2f : verticalVelocity + gravity * Time.deltaTime;
                    Vector3 move = walkDirection * walkSpeed * 0.6f * Time.deltaTime;
                    move.y = verticalVelocity * Time.deltaTime;
                    if (controller.enabled) controller.Move(move);
                }

                ScreenFader.SetAlpha(fade, fadeCurve.Evaluate(Mathf.Clamp01(t / autoFadeDuration)));
                yield return null;
            }

            walked = walkDistance; // 아래 걷기 반복은 건너뜀
        }

        while (walked < walkDistance)
        {
            float inputZ = Input.GetAxisRaw("Vertical");
            float moveAmount = 0f;

            if (inputZ > 0.01f)
            {
                moveAmount = walkSpeed * inputZ * Time.deltaTime;
                Vector3 move = walkDirection * moveAmount;

                if (controller.isGrounded)
                {
                    verticalVelocity = -2f;
                }
                else
                {
                    verticalVelocity += gravity * Time.deltaTime;
                }

                move.y = verticalVelocity * Time.deltaTime;
                controller.Move(move);
                walked += moveAmount;
            }
            else if (controller.isGrounded)
            {
                verticalVelocity = -2f;
            }
            else
            {
                verticalVelocity += gravity * Time.deltaTime;
                controller.Move(Vector3.up * verticalVelocity * Time.deltaTime);
            }

            float progress = Mathf.Clamp01(walked / walkDistance);
            float alpha = fadeCurve.Evaluate(progress);
            ScreenFader.SetAlpha(fade, alpha);

            if (progress >= 1f)
            {
                break;
            }

            yield return null;
        }

        ScreenFader.SetAlpha(fade, 1f);
        yield return new WaitForSeconds(blackHoldDuration);

        ScreenFader.ShouldWakeUpInHub = true;
        ScreenFader.PersistBlack(fade);
        SceneManager.LoadScene(targetSceneName);
    }

    private void LoadHubImmediate()
    {
        ScreenFader.ShouldWakeUpInHub = true;
        ScreenFader.PersistBlack(fadeImage);
        SceneManager.LoadScene(targetSceneName);
    }

    private static void SetPlayerScriptsEnabled(GameObject player, MonoBehaviour mouseLook, bool enabled)
    {
        MonoBehaviour[] scripts = player.GetComponents<MonoBehaviour>();
        foreach (MonoBehaviour script in scripts)
        {
            // VR 리그·UI(머리 추적, 페이드 화면을 시야에 놓는 것)는 끄지 않음 — 끄면 VR에서 페이드가 안 보였음
            if (script is IVRKeepEnabledDuringPause)
                continue;
            if (script != null)
            {
                script.enabled = enabled;
            }
        }

        if (mouseLook != null)
        {
            mouseLook.enabled = enabled;
        }
    }
}
