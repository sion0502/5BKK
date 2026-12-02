using System.Collections;
using UnityEngine;

/// <summary>
/// 프롤로그 진행 (조작 시작 ~ 고정 사망). CutscenePlayerHandoff가 조작을 넘길 때 이 오브젝트를 켜서 시작.
///  ① 정문을 열어 보면 "왜 안 열리지…" (SealedDoorInteract) →② E1 복도 끝 캠코더로만 보이는 환자 → ③ 진료실 일지 + 그 옆 병실 열쇠 줍기
///  → ④ E2 소리(철문 쾅)로만 등장을 알림 + "당장 숨어야 해" → 열쇠로 병실 문을 열고 트롤리 밑에 숨음
///  → ⑤ 숨으면 간호사가 병실에 들어와 트롤리 앞에서 두리번거리다 들어온 쪽으로 돌아 나감(위기 넘김) / 제때 안 숨으면 나타나 추격
///  → ⑥ 뒷문으로 빠져 형광등이 켜진 긴 복도 끝 비상구 문에 E → ⑦ 마지막 컷씬(PrologueFinaleCutscene) → 허브
///  (제때 안 숨거나 들키면 추격 → 비상구 앞 막다른 길/잡힘 사망은 PrologueDeathSequence)
/// 부스 시연용: 각 단계에 시간 제한이 있어 머뭇거려도 다음 단계가 진행됨.
/// </summary>
public class PrologueDirector : MonoBehaviour
{
    [Header("Zones")]
    [SerializeField] private StoryZone corridorAZone;
    [SerializeField] private StoryZone exitDoorZone;

    [Header("Actors")]
    [SerializeField] private CamcorderOnlyApparition apparition;
    [SerializeField] private StoryDocumentPickup journal;
    [SerializeField] private PrologueNurse nurse;
    [SerializeField] private CutsceneDoorSwing steelDoor;
    [Tooltip("병실 입구 잠긴 문 — 플레이어가 닫아 두었으면 간호사가 지나갈 때 열림")]
    [SerializeField] private DoorClick wardDoor;
    [SerializeField] private PrologueDeathSequence death;
    [SerializeField] private PrologueFinaleCutscene finale;
    [SerializeField] private PrologueFinaleDoor finaleDoor;

    [Header("Points")]
    [SerializeField] private Transform nurseSpawn;
    [SerializeField] private Transform corridorAMid;
    [SerializeField] private Transform wardEntrance;
    [Tooltip("숨는 곳 앞까지 오는 경로 (병실 입구 → 왼쪽 → 앞). 앞에서 잠깐 두리번거린 뒤 returnRoute로 돌아 나감")]
    [SerializeField] private Transform hidePassStart;
    [SerializeField] private Transform hidePassFront;
    [SerializeField] private Transform hideSpotLookAt;
    [Tooltip("숨는 곳 앞에서 돌아 나가는 길 — 플레이어가 나갈 병실 뒷문·긴 복도 쪽이 아니라 들어온 쪽으로 (마지막 지점에서 사라짐)")]
    [SerializeField] private Transform[] returnRoute = { };
    [SerializeField] private Transform exitDoorFace;

    [Header("Timeouts (초)")]
    [SerializeField] private float e1Timeout = 40f;
    [SerializeField] private float apparitionTimeout = 22f;
    [Tooltip("형체가 나타난 뒤 캠코더 사용법 팝업까지 (초). 길면 플레이어가 복도를 지나쳐 형체를 못 봄")]
    [SerializeField] private float camcorderTipDelay = 0.6f;
    [Tooltip("진료실 열쇠를 안 주워도 이 시간이 지나면 E2")]
    [SerializeField] private float keyTimeout = 60f;
    [Tooltip("E2 소리 후 이 시간 안에 숨지 않으면 간호사가 나타나 추격")]
    [SerializeField] private float hideTimeout = 25f;
    [Tooltip("숨은 뒤 간호사가 나타나기까지")]
    [SerializeField] private float hiddenToAppearDelay = 1.5f;
    [Tooltip("숨는 곳 앞에서 잠깐 멈추는 시간 (0이면 그냥 지나감)")]
    [SerializeField] private float hidePauseSeconds = 1.5f;
    [Tooltip("위기를 넘긴 뒤 이 시간 안에 비상구 문을 열어 보지 않으면 간호사가 되돌아와 추격")]
    [SerializeField] private float finaleTimeout = 75f;
    [SerializeField] private float chaseCatchUpAfter = 25f;

    [Header("Chase")]
    [Tooltip("플레이어 달리기 속도 대비 추격 속도 (1보다 작아야 비상구까지 도착)")]
    [SerializeField] private float chaseSpeedRatio = 0.85f;
    [SerializeField] private float tooCloseDistance = 3.5f;

    private GameObject player;
    private PlayerHidingController hiding;
    private PlayerChaseEffectController chaseEffect;
    private InventoryManager inventory;
    private float playerRunSpeed = 6f;
    [Header("Sound (비워 두면 무음 — 등장은 소리로 알림)")]
    [SerializeField] private AudioSource e2AudioSource;
    [SerializeField] private AudioClip e2Clip;

    private bool chasing;
    private float chaseStartTime;

    private void Start()
    {
        player = GameObject.FindWithTag("Player");
        hiding = player.GetComponent<PlayerHidingController>();
        chaseEffect = player.GetComponent<PlayerChaseEffectController>();
        inventory = player.GetComponent<InventoryManager>();
        // 프롤로그는 배터리 관리 없이 — 캠코더 배터리가 닳지 않음
        CamcorderEnergyController energy = player.GetComponentInChildren<CamcorderEnergyController>();
        if (energy != null)
        {
            energy.InfiniteEnergy = true;
        }
        PlayerController controller = player.GetComponent<PlayerController>();
        if (controller != null && controller.runSpeed > 0f)
        {
            playerRunSpeed = controller.runSpeed;
        }

        // 달빛(Directional)은 벽 모듈 틈·그림자 거리(40m) 밖으로 건물 안까지 새 들어옴 — 정문이 닫힌 뒤로 바깥은 안 보이므로 끔 (2026-11-25)
        foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.type == LightType.Directional)
            {
                light.enabled = false;
            }
        }

        nurse.Caught += OnNurseCaught;
        nurse.gameObject.SetActive(false);
        StartCoroutine(Run());
    }

    private bool PlayerHidden => hiding != null && hiding.isHiding;

    private static void Log(string message)
    {
        Debug.Log("[Prologue] " + message);
    }

    private IEnumerator Run()
    {
        // 진료실 책상 위 일지·병실 열쇠는 처음부터 강조 — 관람객이 그냥 지나쳐 숨을 곳(병실)을 못 열었음
        StartCoroutine(HighlightPickups());

        // ① 갇힘 — 대사는 플레이어가 정문을 열어 보려 할 때 정문(SealedDoorInteract)이 띄움

        // E1 철문은 처음엔 열려 있음 — 문 안쪽 대기실에 형체가 서 있다가 캠코더에 담기면 쾅 닫힘 (2026-12-03 사용자 요청)
        if (steelDoor != null)
        {
            steelDoor.Blend = 0f;
        }

        // ② E1 — 복도 A에 들어서면 (또는 시간 초과) 끝에 형체
        yield return WaitUntilOrTimeout(() => corridorAZone.HasFired, e1Timeout);
        Log("E1 캠코더 형체 (구역 진입=" + corridorAZone.HasFired + ")");
        yield return RunApparition();

        // ③ 진료실 일지 옆 병실 열쇠를 주우면 진행 (안 주워도 시간 지나면 진행 — 그땐 숨을 곳이 없어 추격으로)
        bool read = false;
        journal.Read += () => read = true;
        yield return WaitUntilOrTimeout(() => inventory != null && inventory.HasKey(), keyTimeout);
        bool hasKey = inventory != null && inventory.HasKey();
        Log("열쇠 단계 끝 (열쇠=" + hasKey + ", 일지 읽음=" + read + ")");
        if (hasKey)
        {
            yield return new WaitForSeconds(0.5f);
            SubtitleUI.ShowForDuration("나", "…열쇠? 병실 열쇠인가 봐.", 2.6f);
            yield return new WaitForSeconds(2.8f);
        }

        // ④ E2 — 소리로만 등장을 알림 → 숨으면 간호사가 사물함 앞을 지나감
        yield return RunSoundCue();
        bool passed = false;
        yield return RunHidePass(result => passed = result);

        Log(passed ? "사물함 위기 넘김" : "숨지 않아 들킴 → 추격");
        if (!passed)
        {
            yield break; // 추격 중 — 잡히면 OnNurseCaught
        }

        // ⑥ 몰래 빠져나가기 — 긴 복도는 조용함. 켜진 형광등을 따라 끝 비상구 문에 E → 마지막 컷씬(PrologueFinaleCutscene)
        //    부스용: 너무 오래 안 가면 간호사가 되돌아와 추격(비상구 앞 막다른 길 사망은 ChaseWatch)
        SubtitleUI.ShowForDuration("나", "…지나갔어. …지금이야, 나가자.", 3f);
        finaleDoor.Arm(true);
        yield return WaitUntilOrTimeout(() => finale.IsRunning, finaleTimeout);
        if (finale.IsRunning)
        {
            yield break;
        }

        finaleDoor.Arm(false);
        Log("비상구까지 시간 초과 → 간호사 복귀");
        nurse.Appear(wardEntrance.position, wardEntrance.rotation);
        StartChase();
    }

    private IEnumerator RunApparition()
    {
        bool seen = false;
        apparition.Seen += () => seen = true;
        apparition.VanishWhenSeen = false; // 스스로 깜빡여 사라지지 않고, 철문이 쾅 닫히며 가려짐
        apparition.Show();
        SubtitleUI.ShowForDuration("나", "…? 방금 저 끝에서 뭐가 움직였는데.", 3f);

        // 형체가 나타나자마자(대사 첫마디) 게임을 멈추고 캠코더 사용법 팝업 (튜토리얼 상황형 팁과 같은 UI)
        //  — 예전엔 대사가 끝난 3.1초 뒤라, 그사이 플레이어가 복도를 지나쳐 형체를 못 보고 넘어갔음
        yield return new WaitForSecondsRealtime(camcorderTipDelay);
        if (!seen) // 그새 캠코더로 이미 봤으면 생략
        {
            yield return ShowCamcorderTip();
        }

        yield return WaitUntilOrTimeout(() => seen, apparitionTimeout);

        // 캠코더에 담기면(또는 시간 초과) 그 문이 쾅 닫히며 형체를 가림 — 맨눈으로도 문이 닫히는 게 보임
        // (예전엔 형체가 깜빡이며 사라졌는데, VR은 화면을 눈에 대기 전에 사라져 못 봤음)
        yield return new WaitForSeconds(seen ? 0.35f : 0f);
        yield return SlamSteelDoor();
        apparition.HideSilently();
        if (seen)
        {
            yield return new WaitForSeconds(0.6f);
            SubtitleUI.ShowForDuration("나", "…방금, 뭐였지?", 2.6f);
        }
    }

    // 열린 철문이 확 닫힘 (CutsceneDoorSwing 곡선: 앞부분 끼익 → 마지막 쾅, 쾅 소리는 문의 slamClip)
    private IEnumerator SlamSteelDoor()
    {
        if (steelDoor == null || steelDoor.Blend >= 0.99f)
        {
            yield break;
        }

        float from = steelDoor.Blend;
        const float duration = 0.45f;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            steelDoor.Blend = Mathf.Lerp(from, 1f, k * k);
            yield return null;
        }

        steelDoor.Blend = 1f;
    }

    private IEnumerator ShowCamcorderTip()
    {
        TutorialTipPopupUI popup = FindFirstObjectByType<TutorialTipPopupUI>(FindObjectsInactive.Include);
        if (popup == null || !popup.isActiveAndEnabled)
        {
            ScreenMessageUI.Show(VRTutorialContent.IsVR ? "[Y] 캠코더 꺼내기   [트리거] 화면 보기" : "[F] 캠코더 꺼내기   [좌클릭] 화면 보기", 4.5f); // 팝업이 없는 씬이면 예전 안내
            yield break;
        }

        while (popup.IsShowing) // 튜토리얼 팁이 이미 떠 있으면 닫힐 때까지
        {
            yield return null;
        }

        bool holding = inventory != null && inventory.IsCamcorderHeld();
        string howTo = holding
            ? "<b>좌클릭</b>으로 캠코더 화면을 봅니다."
            : "<b>F</b>로 캠코더를 꺼내고 <b>좌클릭</b>으로 화면을 봅니다.";
        var tip = new TutorialTip(default, "캠코더",
            howTo + "\n캠코더 화면에는 <b>맨눈으로 보이지 않는 것</b>이 비칩니다.\n<b>마우스 휠</b>로 확대, 다시 <b>좌클릭</b>하면 내립니다.");

        // VR (2026-11-30): Y 꺼내기 → 오른손 트리거 화면 → 화면을 눈에 대면 나이트비전
        tip.vrMessage = (holding ? "" : "<b>Y</b>로 오른손에 캠코더를 꺼내고 ")
            + "<b>오른손 트리거</b>로 캠코더 화면을 켭니다.\n캠코더 화면에는 <b>맨눈으로 보이지 않는 것</b>이 비칩니다.\n"
            + "화면을 <b>눈앞에 바짝 대면</b> 나이트비전으로 크게 봅니다. 다시 트리거를 누르면 끕니다.";
        tip.vrButtons = (holding ? VRButtons.None : VRButtons.Y) | VRButtons.RightTrigger;

        bool closed = false;
        popup.Show(tip, new TutorialInputBlocker(player), () => closed = true);
        Log("캠코더 팁 표시 (게임 정지)");
        while (!closed)
        {
            yield return null;
        }
    }

    // 괴물은 아직 안 보임 — 복도 끝 소리 + 대사. 철문은 아직 닫힌 채 (2026-12-02 사용자 요청:
    // 예전엔 소리와 함께 철문이 열려 있어 '안 나왔는데 문만 열림' → 간호사가 실제로 나올 때 OpenSteelDoor)
    private IEnumerator RunSoundCue()
    {
        if (e2AudioSource != null && e2Clip != null)
        {
            e2AudioSource.PlayOneShot(e2Clip);
        }

        yield return new WaitForSeconds(0.9f);
        SubtitleUI.ShowForDuration("나", "이게 무슨 소리지…?! 당장 숨어야 해.", 3.2f);
    }

    // 간호사가 대기실에서 나오는 순간 철문이 쾅 열림 (1=닫힘 → 0=열림, 곡선상 처음에 확 열림) — 이미 열려 있으면 바로
    private IEnumerator OpenSteelDoor()
    {
        if (steelDoor == null || steelDoor.Blend <= 0.01f)
        {
            yield break;
        }

        float from = steelDoor.Blend;
        for (float t = 0f; t < 0.5f; t += Time.deltaTime)
        {
            steelDoor.Blend = from * (1f - t / 0.5f);
            yield return null;
        }

        steelDoor.Blend = 0f;
        yield return new WaitForSeconds(0.15f);
    }

    // ⑤ 숨을 때까지 기다림 → 숨으면 간호사가 병실로 들어와 트롤리 앞에서 두리번거린 뒤 들어온 쪽으로 돌아 나감(true)
    //    제때 안 숨거나, 지나가는 동안 숨는 곳에서 나와 들키면 추격(false)
    private IEnumerator RunHidePass(System.Action<bool> done)
    {
        // 숨을 곳(트롤리)에 외곽선을 맥박치듯 켜서 유도 — 벽·문 너머에서도 보이게. 숨거나 시간이 지나면 끔
        TutorialHighlight hideHighlight = BeginHideSpotHighlight();
        yield return WaitUntilOrTimeout(() => PlayerHidden, hideTimeout);
        if (hideHighlight != null)
        {
            hideHighlight.End();
        }

        if (hideSpotLod != null)
        {
            hideSpotLod.ForceLOD(-1); // 원래대로 거리별 LOD
            hideSpotLod = null;
        }

        if (!PlayerHidden)
        {
            Log("제때 숨지 않음");
            yield return OpenSteelDoor();
            nurse.Appear(nurseSpawn.position, nurseSpawn.rotation);
            StartChase();
            done(false);
            yield break;
        }

        yield return new WaitForSeconds(hiddenToAppearDelay);
        ForceOpen(wardDoor);
        yield return OpenSteelDoor();
        nurse.Appear(nurseSpawn.position, nurseSpawn.rotation);

        var route = new System.Collections.Generic.List<Transform> { corridorAMid, wardEntrance, hidePassStart, hidePassFront };
        route.AddRange(returnRoute);
        foreach (Transform point in route)
        {
            bool arrived = false;
            nurse.WalkTo(point.position, () => arrived = true);
            while (!arrived)
            {
                if (SpotsPlayerUp(tooCloseDistance))
                {
                    StartChase();
                    done(false);
                    yield break;
                }

                yield return null;
            }

            if (point == hidePassFront && hidePauseSeconds > 0f)
            {
                // 트롤리 쪽으로 천천히 돌아보고 멈칫 → 돌아갈 쪽으로 천천히 돌아선 뒤 걸음 (확 돌면 발이 미끄러져 보였음)
                nurse.Stop();
                nurse.TurnTowards(hideSpotLookAt.position);
                yield return new WaitForSeconds(hidePauseSeconds);
                if (returnRoute.Length > 0 && returnRoute[0] != null)
                {
                    nurse.TurnTowards(returnRoute[0].position);
                    while (nurse.IsTurning)
                    {
                        if (SpotsPlayerUp(tooCloseDistance))
                        {
                            StartChase();
                            done(false);
                            yield break;
                        }

                        yield return null;
                    }
                }
            }
        }

        nurse.Vanish();
        done(true);
    }

    private LODGroup hideSpotLod;

    // 일지·열쇠: 맥박치는 노란 외곽선 + 작은 빛. 읽거나 주우면 각각 꺼짐
    private IEnumerator HighlightPickups()
    {
        GameObject key = FindKeyPickup();
        TutorialHighlight journalHighlight = journal != null ? BeginPickupHighlight("JournalHighlight", journal.transform) : null;
        TutorialHighlight keyHighlight = key != null ? BeginPickupHighlight("KeyHighlight", key.transform) : null;
        Log("일지·열쇠 강조 (일지=" + (journalHighlight != null) + ", 열쇠=" + (keyHighlight != null) + ")");

        bool journalRead = false;
        if (journal != null)
        {
            journal.Read += () => journalRead = true;
        }

        while (journalHighlight != null || keyHighlight != null)
        {
            if (journalHighlight != null && (journalRead || journal == null || !journal.gameObject.activeInHierarchy))
            {
                journalHighlight.End();
                journalHighlight = null;
            }

            if (keyHighlight != null && (key == null || !key.activeInHierarchy || (inventory != null && inventory.HasKey())))
            {
                keyHighlight.End();
                keyHighlight = null;
            }

            yield return null;
        }
    }

    private TutorialHighlight BeginPickupHighlight(string name, Transform target)
    {
        // 숨는 곳 강조(이 오브젝트의 TutorialHighlight)와 따로 쓰도록 자식 오브젝트에 하나씩
        GameObject holder = new GameObject(name);
        holder.transform.SetParent(transform, false);
        TutorialHighlight highlight = holder.AddComponent<TutorialHighlight>();
        highlight.Glow = true;
        highlight.Begin(target);
        return highlight;
    }

    // 일지 옆(진료실)의 병실 열쇠 — 일지에서 가장 가까운 열쇠 아이템
    private GameObject FindKeyPickup()
    {
        Items keyData = Resources.Load<Items>("ItemDatas/Active/Key");
        Vector3 near = journal != null ? journal.transform.position : player.transform.position;
        GameObject best = null;
        float bestDist = 12f;
        foreach (ItemObject item in FindObjectsByType<ItemObject>(FindObjectsSortMode.None))
        {
            if (item.itemData == null || (keyData != null ? item.itemData != keyData : !item.itemData.name.Contains("Key")))
            {
                continue;
            }

            float d = Vector3.Distance(item.transform.position, near);
            if (d < bestDist)
            {
                bestDist = d;
                best = item.gameObject;
            }
        }

        // 씬의 병실 열쇠(World_Key (병실))는 ItemObject가 아니라 InteractableItem이라 위에서 못 찾아 강조가 안 됐음 (2026-12-02)
        foreach (InteractableItem item in FindObjectsByType<InteractableItem>(FindObjectsSortMode.None))
        {
            if (!item.TryGetItemData(out Items data) || data == null
                || (keyData != null ? data != keyData : !data.name.Contains("Key")))
            {
                continue;
            }

            float d = Vector3.Distance(item.transform.position, near);
            if (d < bestDist)
            {
                bestDist = d;
                best = item.gameObject;
            }
        }

        return best;
    }

    private TutorialHighlight BeginHideSpotHighlight()
    {
        Vector3 near = hideSpotLookAt != null ? hideSpotLookAt.position : (hidePassFront != null ? hidePassFront.position : transform.position);
        HidingSpot best = null;
        float bestDist = 8f;
        foreach (HidingSpot spot in FindObjectsByType<HidingSpot>(FindObjectsSortMode.None))
        {
            float d = Vector3.Distance(spot.transform.position, near);
            if (d < bestDist)
            {
                bestDist = d;
                best = spot;
            }
        }

        if (best == null)
        {
            Log("숨을 곳 외곽선: 근처 HidingSpot을 못 찾음");
            return null;
        }

        TutorialHighlight highlight = GetComponent<TutorialHighlight>();
        if (highlight == null)
        {
            highlight = gameObject.AddComponent<TutorialHighlight>(); // 튜토리얼 프리팹의 하이라이트와 따로 (서로 끄지 않게)
        }

        highlight.ShowThroughWalls = true;
        highlight.Begin(best.transform);

        // 트롤리는 LOD 모델이라 외곽선이 가까울 때 쓰는 LOD0에만 붙어 있음 → 멀리서(병실 밖) 보면 LOD1·2로 바뀌어 외곽선이 안 보였음.
        // 강조하는 동안엔 LOD0으로 고정
        hideSpotLod = best.GetComponentInParent<LODGroup>();
        if (hideSpotLod != null)
        {
            hideSpotLod.ForceLOD(0);
        }
        Log("숨을 곳 외곽선 켬: " + best.name);
        return highlight;
    }

    // 플레이어가 병실 문을 닫고 숨었으면 간호사가 지나갈 수 있게 열어 둠 (DoorClick 내부 상태를 E로 연 것과 같게)
    private static void ForceOpen(DoorClick door)
    {
        if (door == null || door.IsOpen())
        {
            return;
        }

        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        System.Type type = typeof(DoorClick);
        type.GetMethod("SetDoorDirection", flags)?.Invoke(door, null);
        type.GetField("open", flags)?.SetValue(door, true);
        type.GetMethod("SyncNavMeshObstacle", flags)?.Invoke(door, new object[] { true });
    }

    private bool SpotsPlayerUp(float distance)
    {
        if (PlayerHidden)
        {
            return false;
        }

        float d = Vector3.Distance(nurse.transform.position, player.transform.position);
        return d <= distance && nurse.CanSee(player.transform);
    }

    private void StartChase()
    {
        chasing = true;
        chaseStartTime = Time.time;
        nurse.Chase(player.transform, playerRunSpeed * chaseSpeedRatio);
        StartCoroutine(ChaseEffectWhenSeen());
        StartCoroutine(ChaseWatch());
    }

    // 추격 연출(발각·붉은 화면 등)은 간호사가 플레이어를 실제로 본 순간부터 — 소리 듣고 찾아오는 중엔 안 켬 (본편 PlayerChaseStateLink와 같은 기준)
    private IEnumerator ChaseEffectWhenSeen()
    {
        while (chasing && !death.IsRunning)
        {
            if (!PlayerHidden && nurse.CanSee(player.transform))
            {
                Log("간호사가 플레이어를 봄 → 추격 연출");
                if (chaseEffect != null)
                {
                    chaseEffect.SetBeingChased(true);
                }

                yield break;
            }

            yield return null;
        }
    }

    // 추격 중: 비상구 앞에 닿으면 막다른 길 사망, 너무 오래 버티면(빙빙 돌기) 따라잡게
    private IEnumerator ChaseWatch()
    {
        while (chasing && !death.IsRunning)
        {
            if (exitDoorZone.IsPlayerInside)
            {
                Log("비상구 막다른 길 → 사망");
                chasing = false;
                death.Begin(nurse, true, exitDoorFace.position);
                yield break;
            }

            if (Time.time - chaseStartTime > chaseCatchUpAfter)
            {
                nurse.SetChaseSpeed(playerRunSpeed * 1.15f);
            }

            yield return null;
        }
    }

    private void OnNurseCaught()
    {
        if (death.IsRunning)
        {
            return;
        }

        chasing = false;
        bool atExit = exitDoorZone.IsPlayerInside;
        Log("잡힘 (거리 " + Vector3.Distance(nurse.transform.position, player.transform.position).ToString("F1") + "m, 비상구=" + atExit + ")");
        death.Begin(nurse, atExit, exitDoorFace.position);
    }

    private static IEnumerator WaitUntilOrTimeout(System.Func<bool> condition, float timeout)
    {
        float t = 0f;
        while (!condition() && t < timeout)
        {
            t += Time.deltaTime;
            yield return null;
        }
    }
}
