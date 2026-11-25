using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 프롤로그 마지막 컷씬 (비상구 문에 E → 로딩 없이 바로, 플레이어 시점 그대로). 2026-11-25 사용자 요청으로 연출 교체.
///  ① 문을 급하게 덜컹 — 안 열림 ("안 돼… 왜 안 열려…!")
///  ② 복도 입구 쪽에서 다가오는 발소리 → 뒤돌아보면 간호사가 복도로 들어와 천천히 걸어옴
///  ③ 약 2초 뒤 복도 불이 전부 꺼지며 완전 암전 (형광등·초록 비상구 등·달빛·주변광·반사광)
///  ④ 손전등을 켜서 다가오는 간호사를 비춤 → 깜빡이며 약해지다 꺼짐(방전) + "안 돼, 안 돼… 제발 켜져…!"
///  ⑤ 어둠 속 발소리는 계속 다가옴 → 손전등을 '탁탁' 쳐서 다시 켜고 비추면 아무도 없음
///  ⑥ 손전등이 다시 꺼짐 → 잠시 뒤 바로 앞에서 신음 → 붉은 등에 간호사 → 돌진 → 암전 → 허브 (게임오버 화면 없음)
/// 데스크톱: 카메라가 자동으로 돌아보고 손전등이 간호사를 따라감.
/// VR(VRPlayerRig 켜짐): 시야를 절대 돌리지 않음 — 발소리로 돌아보게 하고, 손전등은 오른손에 켜져 플레이어가 직접 겨눔.
///   마지막 붉은 등·돌진은 플레이어가 보는 방향 앞에 간호사를 세우고 붉은 등을 그쪽으로 돌림.
/// </summary>
public class PrologueFinaleCutscene : MonoBehaviour
{
    [Header("Actors")]
    [SerializeField] private PrologueNurse nurse;
    [Tooltip("간호사 쪽(먼 쪽)부터 순서대로 — 이 순서로 꺼짐")]
    [SerializeField] private PrologueCeilingLight[] corridorLights = { };
    [Tooltip("비상구 문 위 비상구 표시등(초록) — 완전 암전 때 꺼짐. 붉은 등(redLight)은 같은 표시등을 빨갛게 켬")]
    [SerializeField] private PrologueCeilingLight exitSign;
    [SerializeField] private PrologueCeilingLight redLight;
    [Tooltip("완전 암전 때 같이 꺼지는 조명 (초록 비상구 표시등 등)")]
    [SerializeField] private Light[] extraLightsOff = { };
    [Tooltip("컷씬 동안 숨길 HUD 등")]
    [SerializeField] private GameObject[] hideDuringCutscene = { };

    [Header("Points")]
    [Tooltip("문을 열려고 서는 자리 (바닥)")]
    [SerializeField] private Transform standPoint;
    [Tooltip("문 손잡이 쪽 바라볼 점")]
    [SerializeField] private Transform doorLookPoint;
    [Tooltip("처음 서 있는 자리 (가장 먼 형광등 밑)")]
    [SerializeField] private Transform nurseStart;
    [Tooltip("깜빡일 때마다 옮겨 갈 자리 — 순서대로 점점 가까이 (첫 깜빡임은 nurseStart 그대로)")]
    [SerializeField] private Transform[] blinkPoints = { };
    [Tooltip("붉은 등에 비치는 마지막 자리")]
    [SerializeField] private Transform finalPoint;

    [Header("Timing (초)")]
    [SerializeField] private float rattleSeconds = 1.8f;
    [SerializeField] private float behindSoundPause = 1.0f;
    [SerializeField] private float turnSeconds = 1.3f;
    [SerializeField] private float stareSeconds = 1.8f;
    [Tooltip("뒤돌아본 뒤 간호사 쪽으로 줌인하는 FOV 감소량 — 이후 깜빡임 동안 유지, 붉은 등에서 원래대로")]
    [SerializeField] private float stareZoom = 26f;
    [SerializeField] private float lightOffInterval = 0.9f;
    [SerializeField] private float darkAfterLightsOff = 1.6f;
    [SerializeField] private float blinkDarkSeconds = 1.0f;
    [SerializeField] private Vector2 blinkOnSeconds = new Vector2(0.35f, 0.55f);
    [SerializeField] private float blackoutBeforeRed = 1.3f;
    [SerializeField] private float redHoldSeconds = 1.8f;
    [SerializeField] private float dashSeconds = 0.32f;
    [Tooltip("돌진 끝 — 간호사 몸과 카메라 사이 수평 거리")]
    [SerializeField] private float dashEndDistance = 1.1f;
    [SerializeField] private float blackHoldSeconds = 1.4f;

    [Header("Darkness")]
    [Tooltip("형광등이 다 꺼졌을 때 남는 주변광 비율 — 0에 가까울수록 어둠 속 간호사가 안 보임(어둠 속에서 자리를 옮기는 연출)")]
    [SerializeField, Range(0f, 1f)] private float darkAmbient = 0.04f;
    [Tooltip("컷씬 시작 때 주변광 비율 — 낮을수록 형광등 밑 간호사의 그림자가 진함")]
    [SerializeField, Range(0f, 1f)] private float startAmbient = 0.3f;

    [Header("Pose")]
    [Tooltip("깜빡일 때마다 관절 꺾임 세기 (blinkPoints와 같은 순서, 첫 값은 nurseStart에서의 깜빡임)")]
    [SerializeField] private float[] blinkContortion = { 0f, 0.4f, 0.75f, 1.05f };
    [Tooltip("붉은 등에 비칠 때 관절 꺾기 세기 — 0이면 꺾임 없이 똑바로 선 채(사용자 결정: 돌진 전엔 그냥 서 있음)")]
    [SerializeField] private float finalContortion = 0f;
    [SerializeField] private float dashAnimSpeed = 2.6f;
    [Tooltip("처음 서 있을 때 고개 꺾기 (x=옆으로 갸웃, y=아래로 숙임)")]
    [SerializeField] private Vector2 standHeadTilt = new Vector2(28f, 18f);

    [Header("Text")]
    [SerializeField] private string rattleLine = "안 돼… 왜 안 열려…! 열려…!";
    [SerializeField] private string panicLine = "안 돼, 안 돼… 제발 켜져…!";

    [Header("새 연출 (2026-11-25)")]
    [Tooltip("간호사가 들어오는 복도 입구 쪽 자리 — 비면 가장 먼 형광등에서 2.5m 더 먼 곳")]
    [SerializeField] private Transform nurseEntrance;
    [SerializeField] private float approachSpeed = 1.1f;
    [Tooltip("돌아본 뒤 불이 꺼지기까지")]
    [SerializeField] private float walkBeforeBlackout = 2f;
    [Tooltip("VR: 플레이어가 돌아보기를 기다리는 최대 시간")]
    [SerializeField] private float vrLookTimeout = 6f;
    [SerializeField] private float darkBeforeFlashlight = 1.2f;
    [SerializeField] private float flashlightHoldSeconds = 2.6f;
    [SerializeField] private float flashlightDyingSeconds = 2.2f;
    [SerializeField] private float darkStepsSeconds = 2.6f;
    [Tooltip("어둠 속 발소리가 멈추는 거리(플레이어까지)")]
    [SerializeField] private float phantomStopDistance = 6f;
    [SerializeField] private float emptyCorridorSeconds = 2.2f;
    [SerializeField] private float silenceBeforeGroan = 1.5f;
    [SerializeField] private float groanBeforeRed = 1.1f;
    [SerializeField] private float stepInterval = 0.62f;
    [Header("간호사 원래 소리 (2026-11-25 — 발소리 NurseGhostFootsteps, 목소리 NurseGhostVoice)")]
    [Tooltip("손전등이 꺼진 뒤 어둠 속에서 (안 보이는 채로) 걸어오는 시간")]
    [SerializeField] private float darkApproachSeconds = 4f;
    [Tooltip("어둠 속에서 멈추는 거리 (플레이어까지, m)")]
    [SerializeField] private float darkStopDistance = 2.5f;
    [Tooltip("걸어오는 동안 목소리(신음) 간격 (초)")]
    [SerializeField] private Vector2 voiceGap = new Vector2(2.2f, 4f);
    [Tooltip("발소리·목소리가 들리기 시작하는 거리 (m) — 복도 입구부터 다가오는 게 들리게")]
    [SerializeField] private float soundMaxDistance = 45f;

    [Tooltip("암전 사이 간호사가 이 거리(m)까지 다가와 있음 — 손전등을 켜면 보이게")]
    [SerializeField] private float flashRevealDistance = 11f;

    [Header("새 연출 소리 (비워 두면 무음)")]
    [SerializeField] private AudioClip[] stepClips = { };
    [SerializeField] private AudioClip flashlightOnClip;
    [SerializeField] private AudioClip flashlightOffClip;
    [Tooltip("손전등을 손바닥으로 치는 소리")]
    [SerializeField] private AudioClip hitClip;
    [Tooltip("바로 앞에서 나는 신음")]
    [SerializeField] private AudioClip groanClip;

    [Header("Scene")]
    [SerializeField] private string hubSceneName = "Hub";

    [Header("Sound (비워 두면 무음)")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip rattleClip;
    [Tooltip("등 뒤에서 다가오는 소리 (간호사 쪽에서 재생)")]
    [SerializeField] private AudioClip approachClip;
    [SerializeField] private AudioClip blackoutClip;
    [SerializeField] private AudioClip dashClip;

    public bool IsRunning { get; private set; }

    // 시선 대상 = 실제 머리 뼈 (관절을 꺾으면 머리가 고정 EyePoint에서 벗어남)
    private Vector3 NurseHead
    {
        get
        {
            Transform head = nurse.Animator != null && nurse.Animator.isHuman ? nurse.Animator.GetBoneTransform(HumanBodyBones.Head) : null;
            return head != null ? head.position : nurse.EyePoint.position;
        }
    }

    private GameObject player;
    private Camera cam;
    private Light[] playerLights = { };
    private float yaw;
    private float pitch;
    private float baseFov;
    private bool tiltHead;
    private Color ambientSky;
    private Color ambientEquator;
    private Color ambientGround;
    private float ambientIntensity;
    private float reflectionIntensity;

    public void Begin()
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        StartCoroutine(Run());
    }

    private static void Log(string message)
    {
        Debug.Log("[Prologue] " + message);
    }

    private void LateUpdate()
    {
        // 손전등 등 플레이어 쪽 조명은 컷씬 내내 끔 (켜져 있으면 어둠 연출이 무너짐 — 손전등 스크립트가 매 프레임 다시 켤 수 있어 여기서 계속 끔)
        if (!IsRunning)
        {
            return;
        }

        if (tiltHead && nurse != null && nurse.Animator != null && nurse.Animator.isHuman)
        {
            Transform head = nurse.Animator.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) // Animator·관절 꺾기가 포즈를 쓴 뒤라 매 프레임 덧씌워도 누적 안 됨
            {
                Transform n = nurse.transform;
                head.rotation = Quaternion.AngleAxis(standHeadTilt.x, n.forward) * Quaternion.AngleAxis(standHeadTilt.y, n.right) * head.rotation;
            }
        }

        foreach (Light l in playerLights)
        {
            if (l != null && l != flashLight)
            {
                l.enabled = false;
            }
        }

        if (flashLight != null)
        {
            flashLight.enabled = flashOn;
            flashLight.intensity = flashBaseIntensity * flashLevel;
        }
    }

    private IEnumerator Run()
    {
        Log("마지막 컷씬 시작");
        player = GameObject.FindWithTag("Player");
        cam = Camera.main != null ? Camera.main : player.GetComponentInChildren<Camera>();
        vrRig = player.GetComponent<VRPlayerRig>();
        vr = vrRig != null && vrRig.IsActive;
        PlayerControlLock.Lock(player); // 씬을 떠나므로 복구 안 함
        // 문을 열려고 상호작용한 순간부터 발소리 끔 (W를 누른 채 E를 눌러도 걸음 소리가 이어지지 않게)
        PlayerAudioMixerController footsteps = player.GetComponent<PlayerAudioMixerController>();
        if (footsteps != null)
        {
            footsteps.enabled = false;
        }

        playerLights = player.GetComponentsInChildren<Light>(true);
        CamcorderController camcorder = player.GetComponentInChildren<CamcorderController>();
        if (camcorder != null && camcorder.IsViewfinderActive)
        {
            camcorder.SetActive(false); // 뷰파인더로 보던 중이면 내림
        }

        // 데스크톱: 손에 든 장비는 화면에서 치움 — 두 손으로 문을 잡아당기는 장면 (손전등을 켤 때 다시 보임)
        if (!vr)
        {
            hiddenRenderers = cam.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in hiddenRenderers)
            {
                r.enabled = false;
            }
        }

        PlayerChaseEffectController chase = player.GetComponent<PlayerChaseEffectController>();
        if (chase != null)
        {
            chase.SetBeingChased(false);
        }

        foreach (GameObject go in hideDuringCutscene)
        {
            if (go != null)
            {
                go.SetActive(false);
            }
        }

        yaw = player.transform.eulerAngles.y;
        pitch = Mathf.DeltaAngle(0f, cam.transform.localEulerAngles.x);
        CaptureAmbient();
        SetAmbient(startAmbient);
        CreateStepSource();

        // 간호사는 숨겨 둠 — 문을 열려고 할 때 복도 입구로 등장
        PrepareNurseSounds();
        nurse.Vanish();

        // ① 문 앞으로 다가서며 문을 봄 → 덜컹
        yield return MoveAndLook(standPoint.position, doorLookPoint.position, 0.35f);
        Play(rattleClip);
        GameSfx.PlayDoorRattle();
        SubtitleUI.ShowForDuration("나", rattleLine, rattleSeconds + 0.4f);
        for (float t = 0f; t < rattleSeconds; t += Time.deltaTime)
        {
            float k = 1f - t / rattleSeconds * 0.5f;
            Apply(yaw + Mathf.Sin(t * 41f) * 0.9f * k, pitch + Mathf.Sin(t * 29f + 1f) * 0.6f * k, Mathf.Sin(t * 23f) * 0.6f * k);
            yield return null;
        }

        Apply(yaw, pitch, 0f);

        // ② 복도 입구로 들어와 천천히 걸어옴 — 발소리가 먼저 들림
        Vector3 entrance = GetEntrancePosition();
        nurse.Appear(entrance, Quaternion.LookRotation(Flat(standPoint.position - entrance)));
        nurse.WalkTo(standPoint.position);
        nurse.SetChaseSpeed(approachSpeed);
        voiceOn = true;
        nextVoice = Time.time + 0.6f;
        yield return new WaitForSeconds(behindSoundPause);

        if (vr)
        {
            // 시야는 안 돌림 — 플레이어가 소리를 듣고 돌아볼 때까지(최대 vrLookTimeout)
            for (float t = 0f; t < vrLookTimeout && !IsLookingAt(NurseHead, 40f); t += Time.deltaTime)
            {
                yield return null;
            }
        }
        else
        {
            yield return LookAt(NurseHead, turnSeconds);
            trackNurse = true; // 걸어오는 간호사를 시선이 따라감
        }

        yield return new WaitForSeconds(walkBeforeBlackout);

        // ③ 복도 불이 전부 꺼지며 완전 암전
        Log("암전");
        yield return Blackout();
        // 어둠 속에서 훌쩍 다가와 있음 — 손전등을 켜면 생각보다 가까이 (멀면 빛이 안 닿아 안 보였음)
        CloseInDuringDark();
        yield return new WaitForSeconds(darkBeforeFlashlight);

        // ④ 손전등을 켜서 비춤 → 깜빡이며 약해지다 꺼짐
        PrepareFlashlight();
        PlayAtPlayer(flashlightOnClip);
        flashOn = true;
        flashLevel = 1f;
        yield return new WaitForSeconds(flashlightHoldSeconds);

        for (float t = 0f; t < flashlightDyingSeconds; t += Time.deltaTime)
        {
            float k = t / flashlightDyingSeconds;
            flashLevel = Mathf.Lerp(1f, 0.08f, k * k);
            // 갈수록 자주·길게 끊김
            flashOn = Random.value > Mathf.Lerp(0.04f, 0.45f, k);
            yield return null;
        }

        flashOn = false;
        PlayAtPlayer(flashlightOffClip);
        SubtitleUI.ShowForDuration("나", panicLine, 2.4f);
        trackNurse = false;

        // 어둠 속에서 (안 보이는 채로) 실제로 계속 걸어옴 — 원래 발소리·목소리가 진짜로 가까워짐
        SetNurseVisible(false);
        Vector3 toNurse = FlatPoint(nurse.transform.position) - FlatPoint(standPoint.position);
        Vector3 stopAt = standPoint.position + toNurse.normalized * Mathf.Min(darkStopDistance, toNurse.magnitude);
        stopAt.y = nurse.transform.position.y;
        nurse.WalkTo(stopAt);
        nurse.SetChaseSpeed(approachSpeed * 1.15f);
        for (float t = 0f; t < darkApproachSeconds; t += Time.deltaTime)
        {
            yield return null;
        }

        // ⑤ 손전등을 쳐서 다시 켬 → 아무도 없음
        phantomPos = nurse.transform.position;
        voiceOn = false;
        nurse.Vanish();
        SetNurseVisible(true);
        PlayAtPlayer(hitClip);
        yield return new WaitForSeconds(0.28f);
        PlayAtPlayer(hitClip);
        yield return new WaitForSeconds(0.22f);
        flashLevel = 0.9f;
        flashOn = true;
        yield return new WaitForSeconds(0.06f);
        flashOn = false;
        yield return new WaitForSeconds(0.1f);
        flashOn = true;
        if (!vr)
        {
            // 걸어오던 쪽을 비춤 — 비어 있음
            yield return LookAt(phantomPos + Vector3.up * 1.5f, 0.35f);
        }

        yield return new WaitForSeconds(emptyCorridorSeconds);

        // ⑥ 다시 꺼짐 → 정적 → 바로 앞에서 신음 → 붉은 등
        flashOn = false;
        yield return new WaitForSeconds(0.08f);
        flashOn = true;
        yield return new WaitForSeconds(0.05f);
        flashOn = false;
        PlayAtPlayer(flashlightOffClip);
        yield return new WaitForSeconds(silenceBeforeGroan);

        Vector3 finalPos = GetFinalPosition();
        AudioClip groan = voiceClips.Length > 0 ? voiceClips[Random.Range(0, voiceClips.Length)] : groanClip;
        PlayAt(groan, finalPos + Vector3.up * 1.5f);
        yield return new WaitForSeconds(groanBeforeRed);

        Play(blackoutClip);
        JointPoser poser = new JointPoser(nurse);
        nurse.Pin(finalPos, HeadPosition);
        poser.Freeze();
        yield return poser.Contort(finalContortion, faceForward: true);
        if (!vr)
        {
            yield return LookAt(NurseHead, 0.2f);
        }

        yield return new WaitForSeconds(0.6f); // 발 붙이기가 자세에 맞춰질 시간
        if (redLight != null)
        {
            AimRedLight(finalPos);
            redLight.SwitchOn();
        }

        yield return new WaitForSeconds(redHoldSeconds);

        // 돌진
        Log("돌진");
        Play(dashClip);
        nurse.SetAnimatorState(2);
        nurse.Animator.speed = dashAnimSpeed;
        poser.Frenzy();
        Vector3 from = finalPos;
        Vector3 toHead = HeadPosition - from;
        toHead.y = 0f;
        Vector3 to = HeadPosition - toHead.normalized * dashEndDistance;
        to.y = from.y;
        float startFov = cam.fieldOfView;
        for (float t = 0f; t < dashSeconds; t += Time.deltaTime)
        {
            float k = t / dashSeconds;
            nurse.transform.position = Vector3.Lerp(from, to, k * k);
            if (!vr)
            {
                Quaternion q = Quaternion.LookRotation(NurseHead - cam.transform.position);
                yaw = q.eulerAngles.y;
                pitch = Mathf.DeltaAngle(0f, q.eulerAngles.x);
                Apply(yaw + Random.Range(-1f, 1f) * k, pitch + Random.Range(-1f, 1f) * k, Random.Range(-2f, 2f) * k);
                cam.fieldOfView = Mathf.Lerp(startFov, startFov - 14f, k);
            }
            yield return null;
        }

        CutsceneBlackScreen.CreateRuntime(5100, 1f); // 닿는 순간 암전
        yield return new WaitForSecondsRealtime(blackHoldSeconds);
        TraitProgress.Add(TraitCatalog.Deaths); // 프롤로그 사망도 누적 사망 수에 (기 해금)
        HubArrival.FromPrologue = true; // 허브에서 바닥에 쓰러져 있다 깨어나는 연출
        SceneManager.LoadScene(hubSceneName);
    }

    // ── 새 연출 도우미 ────────────────────────────────────

    private VRPlayerRig vrRig;
    private bool vr;
    private Renderer[] hiddenRenderers = { };
    private Light flashLight;
    private bool flashOn;
    private float flashLevel = 1f;
    private float flashBaseIntensity = 15f;
    private bool trackNurse;
    private AudioSource stepSource;
    private bool stepsOn;
    private bool stepsFollowNurse;
    private Vector3 phantomPos;
    private float nextStep;
    private int stepIndex;

    private Vector3 HeadPosition => vr && vrRig.HeadCamera != null ? vrRig.HeadCamera.transform.position : cam.transform.position;

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }

    private static Vector3 FlatPoint(Vector3 p)
    {
        p.y = 0f;
        return p;
    }

    private Vector3 GetEntrancePosition()
    {
        if (nurseEntrance != null) return nurseEntrance.position;
        // 가장 먼 형광등(첫 번째)에서 플레이어 반대쪽으로 2.5m — 몇 걸음이면 빛 웅덩이로 들어옴
        if (corridorLights.Length > 0 && corridorLights[0] != null)
        {
            Vector3 lamp = corridorLights[0].transform.position;
            Vector3 p = lamp + Flat(lamp - standPoint.position) * 2.5f;
            p.y = standPoint.position.y;
            return p;
        }
        return nurseStart.position;
    }

    private AudioClip[] voiceClips = { };
    private AudioSource voiceSource;
    private bool voiceOn;
    private float nextVoice;

    /// <summary>
    /// 간호사에게 원래 들어 있는 소리를 씀 — 발소리(NurseGhostFootsteps, 발이 닿을 때 자동)는 멀리서도 들리게 거리만 늘리고,
    /// 목소리는 NurseGhostHideVoice/NurseGhostSound의 NurseGhostVoice를 입 높이에서 간격을 두고 재생.
    /// 안 보이게 숨겨도 발이 계속 움직이게 Animator는 화면 밖에서도 갱신.
    /// </summary>
    private void PrepareNurseSounds()
    {
        if (nurse.Animator != null) nurse.Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        foreach (MonoBehaviour mb in nurse.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            string type = mb.GetType().Name;
            if (type == "SpatialSoundFx")
            {
                SetPrivate(mb, "maxDistance", soundMaxDistance);
                SetPrivate(mb, "farVolume", 0.12f);
                // 거리 곡선은 Awake에서 AudioSource에 한 번 적용되므로 다시 적용
                var apply = mb.GetType().GetMethod("Apply", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (apply != null)
                    foreach (AudioSource source in mb.GetComponents<AudioSource>()) apply.Invoke(mb, new object[] { source });
            }
            if (voiceClips.Length == 0 && (type == "NurseGhostHideVoice" || type == "NurseGhostSound"))
            {
                var field = mb.GetType().GetField("clips", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (field != null && field.GetValue(mb) is AudioClip[] clips && clips.Length > 0) voiceClips = clips;
            }
        }

        var go = new GameObject("Finale_Voice");
        go.transform.SetParent(nurse.transform, false);
        go.transform.localPosition = new Vector3(0f, 1.5f, 0f);
        voiceSource = go.AddComponent<AudioSource>();
        voiceSource.playOnAwake = false;
        voiceSource.spatialBlend = 1f;
        voiceSource.dopplerLevel = 0f;
        voiceSource.rolloffMode = AudioRolloffMode.Logarithmic; // 가까워질수록 확 커짐
        voiceSource.minDistance = 1.5f;
        voiceSource.maxDistance = soundMaxDistance;
    }

    private static void SetPrivate(object target, string name, float value)
    {
        var field = target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (field != null && field.FieldType == typeof(float)) field.SetValue(target, value);
    }

    /// <summary>간호사를 안 보이게만(렌더러) — 걷기·발소리·목소리는 그대로.</summary>
    private void SetNurseVisible(bool visible)
    {
        foreach (Renderer r in nurse.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = !visible;
    }

    private void CloseInDuringDark()
    {
        Vector3 toNurse = FlatPoint(nurse.transform.position) - FlatPoint(standPoint.position);
        if (toNurse.magnitude <= flashRevealDistance) return;
        Vector3 p = standPoint.position + toNurse.normalized * flashRevealDistance;
        p.y = nurse.transform.position.y;
        nurse.Appear(p, Quaternion.LookRotation(Flat(standPoint.position - p)));
        nurse.WalkTo(standPoint.position);
        nurse.SetChaseSpeed(approachSpeed);
    }

    private bool IsLookingAt(Vector3 point, float maxAngle)
    {
        Transform head = vr ? vrRig.HeadCamera.transform : cam.transform;
        Vector3 to = point - head.position;
        Vector3 f = head.forward;
        to.y = 0f;
        f.y = 0f;
        return Vector3.Angle(f, to) < maxAngle;
    }

    /// <summary>복도 불·비상구 등·달빛·주변광·반사광까지 모두 끔 (달빛이 남아 암전 뒤에도 복도가 보였음).</summary>
    private IEnumerator Blackout()
    {
        if (corridorLights.Length > 0)
        {
            corridorLights[corridorLights.Length - 1].PlayFlickerSound();
        }

        SetCorridor(false);
        yield return new WaitForSeconds(0.07f);
        SetCorridor(true);
        yield return new WaitForSeconds(0.05f);
        SetCorridor(false);
        Play(blackoutClip);

        if (exitSign != null)
        {
            exitSign.Set(false);
        }

        foreach (Light l in extraLightsOff)
        {
            if (l != null) l.enabled = false;
        }

        foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l != null && l.type == LightType.Directional) l.enabled = false;
        }

        SetAmbient(0f);
    }

    /// <summary>손전등을 손에 듦 — 없으면 하나 지급. 배터리 스크립트는 끄고 빛은 연출이 직접 조절.</summary>
    private void PrepareFlashlight()
    {
        var inventory = player.GetComponent<InventoryManager>();
        var energy = player.GetComponent<FlashlightEnergyController>();
        var view = player.GetComponent<EquipmentViewController>();
        Equipment flashlight = energy != null ? energy.FlashlightEquipment : null;
        if (flashlight == null) flashlight = Resources.Load<Equipment>("ItemDatas/Equipment/FlashLight");
        if (inventory == null || flashlight == null || view == null) return;

        if (inventory.CountItem(flashlight) == 0) inventory.TryAcquireItem(flashlight, 1);
        if (inventory.IsCamcorderHeld()) inventory.ToggleCamcorderHeld();
        int index = inventory.slots.FindIndex(slot => slot != null && slot.item == flashlight);
        if (index >= 0) inventory.SetSelectedSlot(index);
        var mount = player.GetComponent<VRHeldItemMount>();
        if (mount != null) mount.Stowed = false;

        if (energy != null) energy.enabled = false;
        if (view.TryGetEquipmentLight(flashlight, out Light light))
        {
            flashLight = light;
            flashBaseIntensity = Mathf.Max(12f, light.intensity);
        }

        // 데스크톱: 문 앞에서 숨겼던 손을 다시 보임
        foreach (Renderer r in hiddenRenderers)
        {
            if (r != null) r.enabled = true;
        }
        if (!vr && view.ItemViewCamera != null)
        {
            foreach (Renderer r in view.ItemViewCamera.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
        }
    }

    /// <summary>마지막 자리 — 데스크톱은 정해 둔 자리, VR은 플레이어가 보는 방향 앞(벽이 가까우면 정해 둔 자리).</summary>
    private Vector3 GetFinalPosition()
    {
        if (!vr) return finalPoint.position;

        Transform head = vrRig.HeadCamera.transform;
        Vector3 dir = Flat(head.forward);
        float want = Vector3.Distance(FlatPoint(finalPoint.position), FlatPoint(standPoint.position));
        want = Mathf.Clamp(want, 2.5f, 4f);
        Vector3 origin = head.position;
        if (Physics.Raycast(origin, dir, out RaycastHit hit, want + 0.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !hit.collider.transform.IsChildOf(player.transform))
        {
            want = hit.distance - 0.6f;
        }
        if (want < 1.8f) return finalPoint.position;

        Vector3 p = origin + dir * want;
        p.y = standPoint.position.y;
        return p;
    }

    /// <summary>붉은 등(비상구 표시등의 스포트)을 간호사 가슴 쪽으로.</summary>
    private void AimRedLight(Vector3 nursePos)
    {
        Light red = redLight.GetComponent<Light>();
        if (red == null || red.type != LightType.Spot) return;
        Vector3 target = nursePos + Vector3.up * 1.4f;
        red.transform.rotation = Quaternion.LookRotation(target - red.transform.position);
        float d = Vector3.Distance(red.transform.position, target);
        if (red.range < d + 2f) red.range = d + 2f;
    }

    private void CreateStepSource()
    {
        var go = new GameObject("Finale_Steps");
        go.transform.SetParent(transform, false);
        stepSource = go.AddComponent<AudioSource>();
        stepSource.playOnAwake = false;
        stepSource.spatialBlend = 1f;
        stepSource.rolloffMode = AudioRolloffMode.Linear;
        stepSource.minDistance = 4f;
        stepSource.maxDistance = 60f;
        stepSource.dopplerLevel = 0f;
    }

    private void Update()
    {
        if (!IsRunning) return;

        // 걸어오는 동안 간호사 목소리(신음)
        if (voiceOn && voiceSource != null && voiceClips.Length > 0 && Time.time >= nextVoice && nurse.gameObject.activeInHierarchy)
        {
            nextVoice = Time.time + Random.Range(voiceGap.x, voiceGap.y);
            AudioClip v = voiceClips[Random.Range(0, voiceClips.Length)];
            if (v != null) voiceSource.PlayOneShot(v, 1f);
        }

        // (예전 자체 발소리 — 지금은 간호사 원래 발소리를 씀, stepsOn을 켜지 않음)
        if (stepsOn && stepSource != null && stepClips.Length > 0 && Time.time >= nextStep)
        {
            nextStep = Time.time + stepInterval;
            stepSource.transform.position = stepsFollowNurse && nurse.gameObject.activeInHierarchy ? nurse.transform.position : phantomPos;
            AudioClip clip = stepClips[stepIndex++ % stepClips.Length];
            if (clip != null) stepSource.PlayOneShot(clip, 0.9f);
        }

        // 데스크톱: 걸어오는 간호사를 시선이 따라감
        if (trackNurse && !vr && nurse.gameObject.activeInHierarchy)
        {
            Quaternion q = Quaternion.LookRotation(NurseHead - cam.transform.position);
            yaw = Mathf.LerpAngle(yaw, q.eulerAngles.y, Time.deltaTime * 3f);
            pitch = Mathf.Lerp(pitch, Mathf.DeltaAngle(0f, q.eulerAngles.x), Time.deltaTime * 3f);
            Apply(yaw, pitch, 0f);
        }
    }

    private void PlayAtPlayer(AudioClip clip)
    {
        if (clip == null) return;
        if (audioSource != null) audioSource.PlayOneShot(clip);
        else AudioSource.PlayClipAtPoint(clip, HeadPosition);
    }

    // 모든 형광등이 함께 지직 켜졌다 꺼짐
    private IEnumerator Blink(float onSeconds, int index)
    {
        if (corridorLights.Length > 0)
        {
            corridorLights[Mathf.Min(index, corridorLights.Length - 1)].PlayFlickerSound();
        }

        SetCorridor(true);
        yield return new WaitForSeconds(0.07f);
        SetCorridor(false);
        yield return new WaitForSeconds(0.06f);
        SetCorridor(true);
        // 켜진 동안 시선이 간호사에게 끌려감
        Vector3 eye = NurseHead;
        float startYaw = yaw, startPitch = pitch;
        Quaternion q = Quaternion.LookRotation(eye - cam.transform.position);
        for (float t = 0f; t < onSeconds; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / onSeconds);
            Apply(Mathf.LerpAngle(startYaw, q.eulerAngles.y, k), Mathf.Lerp(startPitch, Mathf.DeltaAngle(0f, q.eulerAngles.x), k), 0f);
            yield return null;
        }

        yaw = q.eulerAngles.y;
        pitch = Mathf.DeltaAngle(0f, q.eulerAngles.x);
        SetCorridor(false);
    }

    private void CaptureAmbient()
    {
        ambientSky = RenderSettings.ambientSkyColor;
        ambientEquator = RenderSettings.ambientEquatorColor;
        ambientGround = RenderSettings.ambientGroundColor;
        ambientIntensity = RenderSettings.ambientIntensity;
        reflectionIntensity = RenderSettings.reflectionIntensity;
    }

    // 씬을 떠나므로 되돌리지 않음
    private void SetAmbient(float k)
    {
        RenderSettings.ambientSkyColor = ambientSky * k;
        RenderSettings.ambientEquatorColor = ambientEquator * k;
        RenderSettings.ambientGroundColor = ambientGround * k;
        RenderSettings.ambientIntensity = ambientIntensity * k;
        RenderSettings.reflectionIntensity = reflectionIntensity * k;
    }

    private void SetCorridor(bool on)
    {
        foreach (PrologueCeilingLight l in corridorLights)
        {
            l.Set(on);
        }
    }

    private IEnumerator MoveAndLook(Vector3 position, Vector3 lookPoint, float duration)
    {
        Vector3 start = player.transform.position;
        position.y = start.y;
        CharacterController cc = player.GetComponent<CharacterController>();
        bool ccWasEnabled = cc != null && cc.enabled;
        if (cc != null)
        {
            cc.enabled = false; // 직접 옮기는 동안 충돌 보정이 끼어들지 않게
        }

        float startYaw = yaw, startPitch = pitch;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / duration);
            player.transform.position = Vector3.Lerp(start, position, k);
            if (!vr)
            {
                Quaternion q = Quaternion.LookRotation(lookPoint - cam.transform.position);
                Apply(Mathf.LerpAngle(startYaw, q.eulerAngles.y, k), Mathf.Lerp(startPitch, Mathf.DeltaAngle(0f, q.eulerAngles.x), k), 0f);
            }
            yield return null;
        }

        player.transform.position = position;
        if (!vr)
        {
            Quaternion end = Quaternion.LookRotation(lookPoint - cam.transform.position);
            yaw = end.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0f, end.eulerAngles.x);
            Apply(yaw, pitch, 0f);
        }
        if (cc != null)
        {
            cc.enabled = ccWasEnabled;
        }
    }

    private IEnumerator LookAt(Vector3 point, float duration)
    {
        Quaternion q = Quaternion.LookRotation(point - cam.transform.position);
        float startYaw = yaw, startPitch = pitch;
        float endYaw = q.eulerAngles.y, endPitch = Mathf.DeltaAngle(0f, q.eulerAngles.x);
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / duration);
            Apply(Mathf.LerpAngle(startYaw, endYaw, k), Mathf.Lerp(startPitch, endPitch, k), 0f);
            yield return null;
        }

        yaw = endYaw;
        pitch = endPitch;
        Apply(yaw, pitch, 0f);
    }

    private void Apply(float y, float p, float roll)
    {
        if (vr) return; // VR에선 시야를 강제로 돌리지 않음
        player.transform.rotation = Quaternion.Euler(0f, y, 0f);
        cam.transform.localRotation = Quaternion.Euler(p, 0f, roll);
    }

    private void Play(AudioClip clip)
    {
        if (audioSource != null && clip != null)
        {
            audioSource.PlayOneShot(clip);
        }
    }

    private static void PlayAt(AudioClip clip, Vector3 position)
    {
        if (clip != null)
        {
            AudioSource.PlayClipAtPoint(clip, position);
        }
    }

    /// <summary>간호사 자세 — 평소 애니메이션을 멈춰 굳히고, 관절 꺾기를 원하는 세기로 '뚝' 바꾼 뒤 다시 굳힘.</summary>
    private sealed class JointPoser
    {
        private readonly PrologueNurse nurse;
        private readonly CreatureJointSnap snap;

        public JointPoser(PrologueNurse nurse)
        {
            this.nurse = nurse;
            snap = nurse.GetComponent<CreatureJointSnap>();
            if (snap == null)
            {
                snap = nurse.gameObject.AddComponent<CreatureJointSnap>();
            }
        }

        public void Freeze()
        {
            nurse.Animator.speed = 0f; // 대기 자세 그대로 정지 (숨 쉬듯 움직이지도 않게)
            snap.SetForced(true, 0f);
        }

        /// <summary>어둠 속에서 호출 — 짧게 새 각도로 꺾은 뒤 그대로 굳힘. 세기 0이면 꺾임 없이 원래 자세.</summary>
        public IEnumerator Contort(float amount, bool faceForward = false)
        {
            nurse.Animator.speed = 0f;
            if (amount <= 0f)
            {
                snap.ResetBones(AllBones);
                snap.SetForced(true, 0f);
                yield break;
            }

            snap.SetForced(true, amount);
            yield return new WaitForSeconds(0.12f);
            if (faceForward)
            {
                snap.ResetBones(HumanBodyBones.Head, HumanBodyBones.Neck); // 마지막엔 고개를 세워 플레이어를 똑바로 봄
            }

            snap.SetForced(true, 0f);
        }

        public void Frenzy()
        {
            snap.SetForced(true, 0.8f);
        }

        private static readonly HumanBodyBones[] AllBones =
        {
            HumanBodyBones.Head, HumanBodyBones.Neck, HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine,
            HumanBodyBones.Hips, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, HumanBodyBones.LeftUpperArm,
            HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightHand, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        };
    }
}
