using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 프롤로그 마지막 컷씬(새 연출, 2026-11-25)의 소리 슬롯을 프로젝트에 있는 소리로 채움.
/// PrologueFinaleSetup이 컷씬을 다시 만들 때도 부름. 메뉴: Tools > Story > Assign Prologue Finale Sounds.
/// </summary>
public static class PrologueFinaleSounds
{
    private const string Footsteps = "Assets/ExternalAssets/Gamemaster Audio - Footstep and Foley Sounds/Footsteps/footstep_concrete_walk_{0:00}.wav";
    private const string Horror = "Assets/ExternalAssets/Horror House - Sound Pack/";

    [MenuItem("Tools/Story/Assign Prologue Finale Sounds")]
    private static void AssignInOpenScene()
    {
        var cutscene = Object.FindFirstObjectByType<PrologueFinaleCutscene>(FindObjectsInactive.Include);
        if (cutscene == null)
        {
            Debug.LogWarning("[Prologue] 열린 씬에 PrologueFinaleCutscene이 없습니다.");
            return;
        }

        Assign(cutscene);
        EditorSceneManager.MarkSceneDirty(cutscene.gameObject.scene);
        Debug.Log("[Prologue] 마지막 컷씬 소리 연결 완료 — 씬을 저장하세요.");
    }

    public static void Assign(PrologueFinaleCutscene cutscene)
    {
        var so = new SerializedObject(cutscene);

        var steps = so.FindProperty("stepClips");
        steps.arraySize = 6;
        for (int i = 0; i < 6; i++)
            steps.GetArrayElementAtIndex(i).objectReferenceValue = Load(string.Format(Footsteps, i + 1));

        so.FindProperty("flashlightOnClip").objectReferenceValue = Load(Horror + "Item Interactions Destructibles/Flashlight_TurnOn.wav");
        so.FindProperty("flashlightOffClip").objectReferenceValue = Load(Horror + "Item Interactions Destructibles/Flashlight_TurnOff.wav");
        so.FindProperty("hitClip").objectReferenceValue = Load(Horror + "Doors Gates Openables/Door_Knocking_Hard_Wood_Single-002.wav");
        so.FindProperty("groanClip").objectReferenceValue = Load(Horror + "Monster Enemies/Demon_Voice_Breathing_Heavy.wav");
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static AudioClip Load(string path)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) Debug.LogWarning("[Prologue] 소리를 찾지 못함: " + path);
        return clip;
    }
}
