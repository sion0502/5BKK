using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 프롤로그 고정 사망. 일반 사망 흐름(PlayerDeathDebug·EnemyJumpscare → 게임오버 화면)을 쓰지 않고 바로 허브로.
///  deadEnd=true(비상구 문 앞): 조작 잠김 → 문 덜컹 + "안 돼, 열려…!" → 뒤돌아봄 → 크리처가 덮침
///  deadEnd=false(도중에 잡힘): 바로 크리처 쪽으로 시선이 돌아가며 덮침
/// → 화면 튐·암전 → hubSceneName 로드.
/// </summary>
public class PrologueDeathSequence : MonoBehaviour
{
    [SerializeField] private string hubSceneName = "Hub";
    [SerializeField] private string deadEndLine = "안 돼, 열려… 열리라고…!";
    [SerializeField] private float rattleDuration = 1.5f;
    [SerializeField] private float turnDuration = 0.45f;
    [SerializeField] private float lungeDistance = 1.05f;

    [Header("Sound (비워 두면 무음)")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip rattleClip;
    [SerializeField] private AudioClip jumpscareClip;

    public bool IsRunning { get; private set; }

    public void Begin(PrologueNurse nurse, bool deadEnd, Vector3 deadEndDoorPoint)
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        StartCoroutine(Run(nurse, deadEnd, deadEndDoorPoint));
    }

    private IEnumerator Run(PrologueNurse nurse, bool deadEnd, Vector3 doorPoint)
    {
        GameObject player = GameObject.FindWithTag("Player");

        // 숨은 채 잡히면(추격 중 트롤리 밑으로 숨음 등) 숨는 곳에서 끌려 나온 뒤 덮침 (2026-12-03 버그:
        // 카메라가 트롤리 밑에 있는 채로 연출이 돌아 간호사가 트롤리에 가려져 점프스케어가 안 보였음)
        yield return PullOutOfHiding(player);

        VRPlayerRig rig = VRPlayerRig.Current;
        bool vr = rig != null && rig.IsPresenting && rig.HeadCamera != null;
        Camera cam = vr ? rig.HeadCamera : player.GetComponentInChildren<Camera>();
        PlayerControlLock.Lock(player); // 씬을 떠나므로 복구 안 함

        PlayerChaseEffectController chase = player.GetComponent<PlayerChaseEffectController>();

        if (deadEnd && !vr)
        {
            // 문 쪽을 보며 손잡이를 잡아당김 — 크리처는 뒤에서 천천히 다가옴
            nurse.SetChaseSpeed(1.6f);
            yield return TurnTo(player, cam, doorPoint, 0.25f);
            SubtitleUI.ShowForDuration("나", deadEndLine, rattleDuration + 0.6f);
            if (audioSource != null && rattleClip != null)
            {
                audioSource.PlayOneShot(rattleClip);
            }

            float t = 0f;
            Quaternion baseRot = cam.transform.localRotation;
            while (t < rattleDuration)
            {
                t += Time.deltaTime;
                float shake = Mathf.Sin(t * 38f) * 0.8f * (1f - t / rattleDuration * 0.5f);
                cam.transform.localRotation = baseRot * Quaternion.Euler(shake * 0.4f, shake, 0f);
                yield return null;
            }

            cam.transform.localRotation = baseRot;
        }

        if (deadEnd && vr)
        {
            // VR: 시야를 흔들지 않고 덜컹 소리·대사만 (점프스케어는 아래 공용 EnemyJumpscare가 VR로 — 괴물이 시선 앞으로 옴)
            nurse.SetChaseSpeed(1.6f);
            SubtitleUI.ShowForDuration("나", deadEndLine, rattleDuration + 0.6f);
            if (audioSource != null && rattleClip != null)
            {
                audioSource.PlayOneShot(rattleClip);
            }

            GameInput.Haptic(0.4f, 0.3f, false, true);
            yield return new WaitForSeconds(rattleDuration);
        }

        // 바로 등 뒤에 붙여 덮치게
        Vector3 toPlayer = player.transform.position - nurse.transform.position;
        toPlayer.y = 0f;
        Vector3 behind = player.transform.position - (deadEnd ? (doorPoint - player.transform.position).normalized : toPlayer.normalized) * lungeDistance;
        behind.y = player.transform.position.y;
        nurse.Appear(behind, Quaternion.identity);
        nurse.FaceTowards(player.transform.position);

        SubtitleUI.Clear();

        // 본편과 같은 간호사 점프스케어(EnemyJumpscare + NurseJumpscare 전용 연출) — 끝나면 게임오버 대신 암전·허브
        // (2026-12-03 사용자 '프롤로그에선 잡혀 죽으면 점프스케어가 안 나옴': 예전 자체 연출은 어두운 복도에서 고개만 돌려
        //  간호사가 거의 안 보였음)
        EnemyBase enemy = nurse.GetComponent<EnemyBase>();
        if (enemy != null)
        {
            nurse.Stop(); // 추격 중 SetDestination이 꺼진 에이전트에 불리지 않게
            if (chase != null)
            {
                chase.PlayDetectionBurst();
            }

            bool done = false;
            EnemyJumpscare scare = new GameObject("Prologue Jumpscare").AddComponent<EnemyJumpscare>();
            scare.CustomFinish = () => done = true;
            scare.Play(enemy, cam);
            float timeout = 0f;
            while (!done && timeout < 6f)
            {
                timeout += Time.unscaledDeltaTime;
                yield return null;
            }

            yield return Finish();
            yield break;
        }

        // (적 컴포넌트가 없을 때만) 예전 자체 연출
        yield return TurnTo(player, cam, nurse.EyePoint.position, turnDuration);
        nurse.PlayAttack();
        if (chase != null)
        {
            chase.PlayDetectionBurst();
        }

        if (audioSource != null && jumpscareClip != null)
        {
            audioSource.PlayOneShot(jumpscareClip);
        }

        float startFov = cam.fieldOfView;
        for (float t = 0f; t < 0.55f; t += Time.deltaTime)
        {
            float k = t / 0.55f;
            cam.fieldOfView = Mathf.Lerp(startFov, startFov - 18f, k * k);
            cam.transform.LookAt(nurse.EyePoint.position + Random.insideUnitSphere * 0.04f * k);
            yield return null;
        }

        yield return Finish();
    }

    private IEnumerator Finish()
    {
        CutsceneBlackScreen.CreateRuntime(5100, 1f); // 순간 암전
        yield return new WaitForSecondsRealtime(1.4f);
        TraitProgress.Add(TraitCatalog.Deaths); // 프롤로그 사망도 누적 사망 수에 (기 해금)
        HubArrival.FromPrologue = true; // 허브에서 바닥에 쓰러져 있다 깨어나는 연출
        SceneManager.LoadScene(hubSceneName);
    }

    /// <summary>숨어 있으면 숨는 곳의 원래 나오기 동작(PlayerHidingController.ExitHidingRoutine, 0.5초)으로 꺼냄.</summary>
    private static IEnumerator PullOutOfHiding(GameObject player)
    {
        PlayerHidingController hiding = player.GetComponent<PlayerHidingController>();
        if (hiding == null)
        {
            yield break;
        }

        float wait = 0f;
        while (hiding.IsTransitioning && wait < 1f) // 들어가는 중이면 끝날 때까지
        {
            wait += Time.deltaTime;
            yield return null;
        }

        if (!hiding.isHiding)
        {
            yield break;
        }

        var exit = typeof(PlayerHidingController).GetMethod("ExitHidingRoutine",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (exit == null)
        {
            yield break;
        }

        hiding.StartCoroutine((IEnumerator)exit.Invoke(hiding, null));
        wait = 0f;
        while (hiding.isHiding && wait < 1.5f)
        {
            wait += Time.deltaTime;
            yield return null;
        }
    }

    private static IEnumerator TurnTo(GameObject player, Camera cam, Vector3 point, float duration)
    {
        Vector3 dir = point - cam.transform.position;
        Quaternion look = Quaternion.LookRotation(dir);
        float targetYaw = look.eulerAngles.y;
        float targetPitch = Mathf.DeltaAngle(0f, look.eulerAngles.x);

        float startYaw = player.transform.eulerAngles.y;
        float startPitch = Mathf.DeltaAngle(0f, cam.transform.localEulerAngles.x);

        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / duration);
            player.transform.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(startYaw, targetYaw, k), 0f);
            cam.transform.localRotation = Quaternion.Euler(Mathf.Lerp(startPitch, targetPitch, k), 0f, 0f);
            yield return null;
        }

        player.transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
        cam.transform.localRotation = Quaternion.Euler(targetPitch, 0f, 0f);
    }
}
