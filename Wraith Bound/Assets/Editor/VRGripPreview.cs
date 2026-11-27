using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// VR 잡기 미리보기 — 아이템 프리팹의 VRGripPoint(쥐는 곳 조인트)를 손바닥 조인트에 맞춰
/// 손 모델이 쥔 모습을 3방향(바깥·손바닥 쪽·눈높이)으로 렌더해 PNG로 저장. 헤드셋 없이 쥐는 자리 맞출 때.
/// 메뉴 Tools > VR > Render Grip Previews → 프로젝트 Temp/VRGripPreview/ (탐색기로 열림).
/// 노란 막대 = 추정 레이저 방향(VRGripPoint.AssumedAimPitch).
/// </summary>
public static class VRGripPreview
{
    private const string ItemPrefabRoot = "Assets/Prefab/Item";

    [MenuItem("Tools/VR/Render Grip Previews")]
    private static void RenderAllMenu()
    {
        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp/VRGripPreview"));
        var done = RenderAll(dir);
        Debug.Log("[VRGripPreview] " + done.Count + "개 → " + dir);
        EditorUtility.RevealInFinder(dir);
    }

    /// <summary>VRGripPoint가 있는 아이템 프리팹 전부. 저장한 파일 경로 목록.</summary>
    public static List<string> RenderAll(string outDir)
    {
        var result = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { ItemPrefabRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null || prefab.GetComponentInChildren<VRGripPoint>(true) == null) continue;
            string png = Path.Combine(outDir, prefab.name + ".png");
            if (Render(path, png)) result.Add(png);
            // 뒤집어 쥘 수 있으면 그 모습도
            var first = prefab.GetComponentInChildren<VRGripPoint>(true);
            if (first.allowReverse)
            {
                string flipped = Path.Combine(outDir, prefab.name + "_reverse.png");
                if (Render(path, flipped, 512, new VRGripChoice { flipped = true })) result.Add(flipped);
            }
        }
        return result;
    }

    /// <summary>
    /// 프리팹에 쥐는 곳 조인트(자식 "VR_Grip" + VRGripPoint)를 만들거나 고침.
    /// parentPath = 조인트를 둘 자식 경로(빈 문자열이면 루트) — 흔들림·들어올리기로 움직이는 모델 쪽에 두면 손에선 고정됨.
    /// forward/up = 부모 로컬에서 주먹 구멍 축(+Z)과 손목 쪽(+Y). 위치도 부모 로컬.
    /// </summary>
    public static bool SetGrip(string prefabPath, string parentPath, Vector3 localPosition, Vector3 forward, Vector3 up, Vector3 curls, bool lensOnPinkySide = false)
    {
        var contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            Transform parent = string.IsNullOrEmpty(parentPath) ? contents.transform : contents.transform.Find(parentPath);
            if (parent == null) { Debug.LogWarning("[VRGripPreview] 경로 없음: " + parentPath); return false; }

            var existing = contents.GetComponentInChildren<VRGripPoint>(true);
            Transform grip = existing != null ? existing.transform : new GameObject("VR_Grip").transform;
            if (grip.parent != parent) grip.SetParent(parent, false);
            grip.localPosition = localPosition;
            grip.localRotation = Quaternion.LookRotation(forward, up);
            grip.localScale = Vector3.one;

            var point = grip.GetComponent<VRGripPoint>();
            if (point == null) point = grip.gameObject.AddComponent<VRGripPoint>();
            point.indexCurl = curls.x;
            point.fingersCurl = curls.y;
            point.thumbCurl = curls.z;
            point.lensOnPinkySide = lensOnPinkySide;

            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>쥐는 곳 조인트의 쥐는 방법·굽힘(최대)만 바꿈. index = 프리팹 안 몇 번째 VRGripPoint.</summary>
    public static bool SetGripOptions(string prefabPath, int index, bool allowReverse, float spinRange, float slideRange, Vector3? curls = null)
    {
        var contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var grips = contents.GetComponentsInChildren<VRGripPoint>(true);
            if (index < 0 || index >= grips.Length) return false;
            var g = grips[index];
            g.allowReverse = allowReverse;
            g.spinRange = spinRange;
            g.slideRange = slideRange;
            if (curls.HasValue)
            {
                g.indexCurl = curls.Value.x;
                g.fingersCurl = curls.Value.y;
                g.thumbCurl = curls.Value.z;
            }
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>프리팹 하나를 쥔 모습 3장을 가로로 이어 저장. 손가락은 실제처럼 표면에서 멈추게 감쌈.</summary>
    public static bool Render(string prefabPath, string outPng, int size = 512, VRGripChoice? choice = null, bool wrap = true, bool palmViews = false)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        var handPrefab = Resources.Load<GameObject>(VRHandPoser.ResourcePath);
        if (prefab == null || handPrefab == null) return false;

        var root = new GameObject("__VRGripPreview") { hideFlags = HideFlags.HideAndDontSave };
        root.transform.position = new Vector3(0f, 3000f, 0f);
        try
        {
            // 손바닥 조인트: 실제로 컨트롤러를 쥔 것처럼 레이저가 수평이 되게 앞으로 젖힘
            var palm = new GameObject("Palm").transform;
            palm.SetParent(root.transform, false);
            palm.localRotation = Quaternion.Euler(-VRGripPoint.AssumedAimPitch, 0f, 0f);

            // 아이템: 쥐는 곳 조인트를 손바닥 조인트에 맞춤
            var item = Object.Instantiate(prefab);
            item.hideFlags = HideFlags.HideAndDontSave;
            item.transform.SetParent(root.transform, true);
            var grips = item.GetComponentsInChildren<VRGripPoint>(true);
            if (grips.Length == 0) return false;
            VRGripChoice c = choice ?? VRGripChoice.Default;
            if (c.index < 0 || c.index >= grips.Length) c.index = 0;
            var grip = grips[c.index];
            c.Resolve(grip, out Vector3 gpPos, out Quaternion gpRot);
            Quaternion relRot = Quaternion.Inverse(item.transform.rotation) * gpRot;
            Vector3 relPos = item.transform.InverseTransformPoint(gpPos);
            item.transform.rotation = palm.rotation * Quaternion.Inverse(relRot);
            item.transform.position += palm.position - item.transform.TransformPoint(relPos);
            foreach (var light in item.GetComponentsInChildren<Light>(true)) light.enabled = false;

            // 손
            var hand = Object.Instantiate(handPrefab, root.transform, false);
            hand.hideFlags = HideFlags.HideAndDontSave;
            var animator = hand.GetComponent<Animator>();
            if (animator != null) Object.DestroyImmediate(animator);
            foreach (var smr in hand.GetComponentsInChildren<SkinnedMeshRenderer>()) smr.updateWhenOffscreen = true;
            var poser = VRHandPoser.Create(hand);
            if (poser == null) return false;
            poser.SetHandHidden(true, true);
            poser.PlaceAtPalm(false, palm.position, palm.rotation, 1f);
            poser.SetCurls(false, grip.indexCurl, grip.fingersCurl, grip.thumbCurl);
            if (wrap)
            {
                var proxy = VRGripProxy.Build(item.transform);
                if (proxy != null)
                {
                    var angles = poser.SolveWrap(false, new Vector3(grip.indexCurl, grip.fingersCurl, grip.thumbCurl), proxy.SegmentHits, 1f);
                    for (int f = 0; f < angles.Length; f++) poser.SetJointAngles(false, f, angles[f]);
                    proxy.Dispose();
                }
            }

            // 레이저 방향 막대
            var aim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(aim.GetComponent<Collider>());
            aim.transform.SetParent(root.transform, false);
            Vector3 aimDir = palm.rotation * Quaternion.Euler(VRGripPoint.AssumedAimPitch, 0f, 0f) * Vector3.forward;
            aim.transform.position = palm.position + aimDir * 0.25f;
            aim.transform.rotation = Quaternion.FromToRotation(Vector3.up, aimDir);
            aim.transform.localScale = new Vector3(0.003f, 0.2f, 0.003f);
            var aimMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            aimMat.SetColor("_BaseColor", Color.yellow);
            aim.GetComponent<Renderer>().sharedMaterial = aimMat;

            // 빛
            var keyLight = new GameObject("Key").AddComponent<Light>();
            keyLight.transform.SetParent(root.transform, false);
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.4f;
            keyLight.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var fill = new GameObject("Fill").AddComponent<Light>();
            fill.transform.SetParent(root.transform, false);
            fill.type = LightType.Directional;
            fill.intensity = 0.6f;
            fill.transform.rotation = Quaternion.Euler(-20f, 150f, 0f);

            // 카메라 3방향: 바깥(손등 쪽 = 오른쪽), 손바닥 쪽(왼쪽), 주먹 구멍 정면
            var camGo = new GameObject("Cam");
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.22f, 0.25f, 0.3f);
            cam.nearClipPlane = 0.01f;
            cam.fieldOfView = 40f;
            cam.cullingMask = ~0;

            Vector3 center = palm.position + Vector3.up * 0.03f;
            Vector3[] eyes =
            {
                center + new Vector3(0.42f, 0.05f, 0.02f),
                center + new Vector3(-0.42f, 0.05f, 0.02f),
                palm.position + palm.rotation * new Vector3(0.02f, 0.02f, 0.45f), // 주먹 구멍 축 정면
            };
            Vector3[] ups = { Vector3.up, Vector3.up, Vector3.up };
            if (palmViews)
            {
                // 손 기준 4방향: 손등 쪽(+X)·손바닥 쪽(−X)·손가락 끝 쪽(−Y)·주먹 구멍 축(+Z) — 위 = 손목/엄지 쪽
                center = palm.position;
                eyes = new[]
                {
                    palm.position + palm.rotation * new Vector3(0.3f, 0f, 0f),
                    palm.position + palm.rotation * new Vector3(-0.3f, 0f, 0f),
                    palm.position + palm.rotation * new Vector3(0f, -0.3f, 0f),
                    palm.position + palm.rotation * new Vector3(0f, 0f, 0.3f),
                };
                ups = new[] { palm.rotation * Vector3.up, palm.rotation * Vector3.up, palm.rotation * Vector3.forward, palm.rotation * Vector3.up };
            }

            var rt = new RenderTexture(size, size, 24);
            var sheet = new Texture2D(size * eyes.Length, size, TextureFormat.RGB24, false);
            cam.targetTexture = rt;
            for (int i = 0; i < eyes.Length; i++)
            {
                cam.transform.position = eyes[i];
                cam.transform.LookAt(center, ups[i]);
                cam.Render();
                RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, size, size), size * i, 0);
            }
            sheet.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);

            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            File.WriteAllBytes(outPng, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Object.DestroyImmediate(aimMat);
            return true;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
