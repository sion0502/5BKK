using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Debug "Death" 발생 시 전체 정지. 나중에 UI 담당이 TriggerDeath()를 게임오버 UI로 교체.
/// </summary>
public static class PlayerDeathDebug
{
    public static bool IsDead { get; private set; }
    public static bool IsDying { get; private set; }
    public static bool EnemiesReleased { get; private set; }

    /// <summary>죽기 직전에 물어봄 — true를 돌려주면 죽지 않음(기 '구사일생' 부활, TraitRuntime이 등록).</summary>
    public static System.Func<bool> ReviveHandler;

    /// <summary>시연 갓모드(DemoGodMode) — ReviveHandler보다 먼저 물어봄. true면 죽지 않음(구사일생도 쓰지 않음).</summary>
    public static System.Func<bool> GodModeHandler;

    /// <summary>마지막으로 플레이어를 잡은 적 (점프스케어 시작 때 기록).</summary>
    public static EnemyBase LastCatcher { get; private set; }

    static bool TryAvoidDeath()
    {
        if (GodModeHandler != null && GodModeHandler())
            return true;
        return ReviveHandler != null && ReviveHandler();
    }

    /// <summary>실제로 죽었을 때 (기 해금 카운터).</summary>
    public static event System.Action Died;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        if (IsDead || IsDying) Time.timeScale = 1f;
        IsDead = false;
        IsDying = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        if (IsDead || IsDying) Time.timeScale = 1f;
        IsDead = false;
        IsDying = false;
    }

    public static void BeginJumpscare(EnemyBase enemy)
    {
        if (IsDead || IsDying) return;
        LastCatcher = enemy;
        Camera camera = enemy != null && enemy.Player != null
            ? enemy.Player.GetComponentInChildren<Camera>() : null;
        // VR: 헤드셋에 그려지는 머리 카메라 (플레이어 아래 첫 카메라는 꺼진 손 아이템 카메라 등일 수 있음 — 그러면 점프스케어 없이 바로 죽었음)
        VRPlayerRig rig = VRPlayerRig.Current;
        if (rig != null && rig.IsPresenting && rig.HeadCamera != null) camera = rig.HeadCamera;
        if (camera == null) camera = Camera.main;
        if (enemy == null || camera == null || !camera.isActiveAndEnabled)
        {
            TriggerDeath();
            return;
        }

        IsDying = true;
        Time.timeScale = 0f;
        FreezePlayer(false);
        FreezeAllEnemies();
        new GameObject("Death Jumpscare").AddComponent<EnemyJumpscare>().Play(enemy, camera);
    }

    public static void TriggerDeath()
    {
        if (IsDead)
            return;
        if (TryAvoidDeath())
            return;
        Died?.Invoke();

        IsDead = true;
        IsDying = false;
        Debug.Log("Death");

        Time.timeScale = 0f;
        FreezePlayer();
        FreezeAllEnemies();
    }

    public static void KeepViewAfterJumpscare()
    {
        if (TryAvoidDeath())
            return;
        Died?.Invoke();
        IsDead = true;
        IsDying = false;
        EnemiesReleased = false;
        Debug.Log("Death");
        Time.timeScale = 1f;
        FreezePlayer();
        EnableMouseLook();
        SnapEnemiesToPatrol(true);
    }

    /// <summary>
    /// 점프스케어 끝에서 죽지 않고 되살아남 (기 '구사일생'). 플레이어 조작을 돌려주고, 멈춰 있던 적은 순찰로 되돌림.
    /// 점프스케어 오브젝트는 지워 카메라·괴물 위치를 연출 전으로 복구.
    /// </summary>
    public static void ReviveFromJumpscare()
    {
        IsDead = false;
        IsDying = false;
        Time.timeScale = 1f;
        EnemyJumpscare scare = Object.FindFirstObjectByType<EnemyJumpscare>();
        if (scare != null)
            Object.Destroy(scare.gameObject);

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            foreach (Behaviour b in player.GetComponentsInChildren<Behaviour>(true))
            {
                if (b is PlayerController || b is MouseLook || b is PlayerAudioMixerController || b is PlayerHidingController)
                    b.enabled = true;
            }

            CharacterController controller = player.GetComponent<CharacterController>();
            if (controller != null)
                controller.enabled = true;
        }

        EnemyBase[] enemies = Object.FindObjectsByType<EnemyBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < enemies.Length; i++)
        {
            EnemyBase enemy = enemies[i];
            if (enemy == null)
                continue;

            enemy.enabled = true;
            if (enemy.Anim != null)
                enemy.Anim.enabled = true;
            if (enemy.Agent != null)
            {
                enemy.Agent.enabled = true;
                if (enemy.Agent.isOnNavMesh)
                    enemy.Agent.isStopped = false;
            }

            enemy.ReturnToPatrolAfterDeath();
            // ReturnToPatrolAfterDeath는 '이미 잡음'(PlayerDeadLogged)을 켜 둠 — 죽은 뒤엔 맞지만 되살아난 경우엔
            // 그 판 내내 어떤 적도 다시 못 잡게 됐음(구사일생 버그) → 되살아날 땐 다시 잡을 수 있게 풂.
            // (갓모드는 이 뒤에 잡았던 적만 다시 켬 — DemoGodMode)
            if (enemy.RuntimeState != null)
                enemy.RuntimeState.PlayerDeadLogged = false;
        }
    }

    public static void ReleaseEnemiesToPatrol()
    {
        if (!IsDead)
            return;

        EnemiesReleased = true;
        Time.timeScale = 1f;
        EnemyBase[] enemies = Object.FindObjectsByType<EnemyBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < enemies.Length; i++)
        {
            EnemyBase enemy = enemies[i];
            if (enemy == null)
                continue;

            enemy.enabled = true;
            if (enemy.Anim != null)
                enemy.Anim.enabled = true;

            NavMeshAgent agent = enemy.Agent;
            if (agent != null)
            {
                agent.enabled = true;
                if (agent.isOnNavMesh)
                {
                    agent.isStopped = false;
                    agent.updateRotation = true;
                }
            }

            enemy.ReturnToPatrolAfterDeath();
        }
    }

    static void SnapEnemiesToPatrol(bool hold)
    {
        EnemyBase[] enemies = Object.FindObjectsByType<EnemyBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < enemies.Length; i++)
        {
            if (enemies[i] != null)
                enemies[i].SnapToPatrolAnimation(hold);
        }
    }

    static void FreezePlayer(bool markDead = true)
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        PlayerConditions conditions = player.GetComponent<PlayerConditions>();
        if (markDead && conditions != null)
            conditions.Die();

        PlayerHidingController hiding = player.GetComponent<PlayerHidingController>();
        if (hiding != null) hiding.StopAllCoroutines();

        DisableIfExists<PlayerController>(player);
        DisableIfExists<MouseLook>(player);
        DisableIfExists<PlayerAudioMixerController>(player);
        DisableIfExists<PlayerHidingController>(player);

        CharacterController controller = player.GetComponent<CharacterController>();
        if (controller != null)
            controller.enabled = false;
    }

    static void FreezeAllEnemies()
    {
        EnemyBase[] enemies = Object.FindObjectsByType<EnemyBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        for (int i = 0; i < enemies.Length; i++)
        {
            EnemyBase enemy = enemies[i];
            if (enemy == null)
                continue;

            NavMeshAgent agent = enemy.GetComponent<NavMeshAgent>();
            if (agent != null && agent.enabled && agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.ResetPath();
                agent.velocity = Vector3.zero;
            }

            enemy.StopAllCoroutines();
            enemy.enabled = false;
        }
    }

    static void EnableMouseLook()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        MouseLook[] looks = player.GetComponentsInChildren<MouseLook>(true);
        for (int i = 0; i < looks.Length; i++)
        {
            if (looks[i] != null)
                looks[i].enabled = true;
        }
    }

    static void DisableIfExists<T>(GameObject root) where T : Behaviour
    {
        T behaviour = root.GetComponent<T>();
        if (behaviour != null)
            behaviour.enabled = false;

        T[] children = root.GetComponentsInChildren<T>(true);
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] != null)
                children[i].enabled = false;
        }
    }
}
