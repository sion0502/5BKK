using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 씬이 열릴 때마다 플레이어(PlayerController)에 VRPlayerRig를 붙임.
/// VRPlayerRig는 헤드셋이 실제로 켜진 뒤에만 전환하므로, 헤드셋 없이 하면 아무 일도 없음.
/// (에디터에서 Play한 첫 씬은 sceneLoaded가 안 오므로 AfterSceneLoad도 씀)
/// </summary>
public static class VRPlayerBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AttachAll();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachAll();

    static void AttachAll()
    {
        var players = Object.FindObjectsByType<PlayerController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var p in players)
        {
            if (p.GetComponent<VRPlayerRig>() == null)
                p.gameObject.AddComponent<VRPlayerRig>();
        }
    }
}
