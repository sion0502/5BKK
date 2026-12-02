using System.Collections;
using UnityEngine;

/// <summary>자동 생성되는 사망 연출. 정지된 게임에서도 실제 시간으로 재생합니다.
/// 적에게 CreatureJumpscare(크리처 전용 연출)가 붙어 있으면 기본 돌진 대신 그것을 재생 — 카메라·적 위치 복구는 공통.</summary>
public sealed class EnemyJumpscare : MonoBehaviour
{
    Camera view;
    Transform monster;
    Vector3 cameraPosition;
    Quaternion cameraRotation;
    Vector3 monsterPosition;
    Quaternion monsterRotation;
    float originalFov;
    float originalNearClip;
    float blackout;
    bool finished;
    JumpscareStage stage;
    bool vr;
    GameObject vrBlackout;
    Material vrBlackoutMat;

    /// <summary>VR 연출에서 괴물 정면이 머리 방향을 따라가는 빠르기(도/초) — 고개를 돌려 피할 수 없게.</summary>
    const float VRFollowDegreesPerSecond = 160f;

    /// <summary>이 카메라가 지금 헤드셋에 그려지는 VR 머리 카메라인지.</summary>
    public static bool IsVRView(Camera camera)
    {
        VRPlayerRig rig = VRPlayerRig.Current;
        return camera != null && rig != null && rig.IsPresenting && rig.HeadCamera == camera;
    }

    static readonly Color FaceLightColor = new Color(0.78f, 0.84f, 1f);
    const float FaceSurfaceBrightness = 0.3f;

    /// <summary>
    /// 얼굴 비추는 조명 — 예전엔 세기 2.5 고정이라 얼굴이 0.6m까지 오면(밝기 ∝ 1/거리²) 하얗게 빛나 보였음.
    /// 세기를 거리²에 비례시켜 어느 거리에서든 비슷하게 어둑한 밝기로. 위치는 눈 살짝 위.
    /// </summary>
    public static void ApplyFaceLight(Light light, Vector3 eye, Vector3 face)
    {
        if (light == null)
            return;
        float d = Mathf.Max(0.3f, Vector3.Distance(eye, face));
        light.transform.position = eye + Vector3.up * 0.15f;
        light.intensity = Mathf.Clamp(FaceSurfaceBrightness * d * d, 0.03f, 2.5f);
        light.range = d + 2.5f;
    }

    /// <summary>전용 연출의 암전 컷 (0~1, OnGUI 검은 막).</summary>
    public void SetBlackout(float alpha) => blackout = Mathf.Clamp01(alpha);

    /// <summary>
    /// 설정하면 연출(돌진·얼굴)이 끝난 순간 이것만 부르고 끝냄 — 사망 처리(KeepViewAfterJumpscare·게임오버)·카메라 복구를 안 함.
    /// 프롤로그 고정 사망(PrologueDeathSequence)이 본편과 같은 점프스케어를 쓰고 바로 허브로 넘어가려고 씀 (2026-12-03).
    /// </summary>
    public System.Action CustomFinish;

    public void Play(EnemyBase enemy, Camera camera)
    {
        // VR (2026-12-03): 넘겨받은 카메라가 무엇이든 헤드셋에 그려지는 머리 카메라로 — 시선을 돌리지 않고 괴물을 시선 앞으로 데려옴
        VRPlayerRig rig = VRPlayerRig.Current;
        if (rig != null && rig.IsPresenting && rig.HeadCamera != null)
            camera = rig.HeadCamera;
        vr = IsVRView(camera);
        view = camera;
        monster = enemy.transform;
        cameraPosition = view.transform.position;
        cameraRotation = view.transform.rotation;
        originalFov = view.fieldOfView;
        originalNearClip = view.nearClipPlane;
        monsterPosition = monster.position;
        monsterRotation = monster.rotation;
        StartCoroutine(Sequence(enemy));
    }

    IEnumerator Sequence(EnemyBase enemy)
    {
        if (enemy.Anim != null) enemy.Anim.enabled = false;
        if (enemy.Agent != null) enemy.Agent.enabled = false;

        Transform face = FindFace(enemy);
        Vector3 faceOffset = monster.InverseTransformPoint(
            face != null ? face.position : GetFaceFallback(enemy));

        Vector3 toFace = monster.TransformPoint(faceOffset) - cameraPosition;
        if (toFace.sqrMagnitude < 0.001f)
            toFace = cameraRotation * Vector3.forward;
        toFace.y = 0f;
        if (toFace.sqrMagnitude < 0.001f)
            toFace = cameraRotation * Vector3.forward;
        Quaternion scareRotation = Quaternion.LookRotation(toFace.normalized, Vector3.up);

        if (vr)
        {
            // 고개를 돌리게 하지 않음 — 지금 보는 방향(좌우)이 연출 정면
            Vector3 look = view.transform.forward;
            look.y = 0f;
            if (look.sqrMagnitude > 0.0001f)
                scareRotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            cameraPosition = view.transform.position;
        }

        float turnTime = vr ? 1f : 0f;
        while (turnTime < 0.14f && view != null && monster != null)
        {
            view.transform.rotation = Quaternion.Slerp(cameraRotation, scareRotation,
                Mathf.SmoothStep(0f, 1f, turnTime / 0.14f));
            turnTime += Time.unscaledDeltaTime;
            yield return null;
        }
        if (view == null || monster == null)
        {
            finished = true;
            if (CustomFinish != null)
            {
                CustomFinish();
                yield break;
            }

            PlayerDeathDebug.TriggerDeath();
            yield break;
        }

        if (!vr)
            view.transform.rotation = scareRotation;
        Vector3 forward = scareRotation * Vector3.forward;
        FaceCamera(monster, forward);
        Vector3 faceWorld = monster.TransformPoint(faceOffset);
        if (!FaceFrontToCamera(enemy, monster))
            FaceCameraIfShowingBack(monster, faceWorld, cameraPosition, forward);
        Vector3 rotatedOffset = monster.TransformVector(faceOffset);

        view.nearClipPlane = 0.03f;
        float faceDistance = GetSafeFaceDistance(monster.TransformPoint(faceOffset), forward);
        faceDistance = Mathf.Clamp(faceDistance, 0.55f, 1.05f);

        Light faceLight = gameObject.AddComponent<Light>();
        faceLight.type = LightType.Point;
        faceLight.color = FaceLightColor;
        ApplyFaceLight(faceLight, cameraPosition, monster.TransformPoint(faceOffset));
        transform.position = cameraPosition;

        CreatureJumpscare custom = enemy.GetComponent<CreatureJumpscare>();
        if (custom != null && custom.isActiveAndEnabled)
        {
            // 크리처 전용 연출 — 소리·포즈·배치·카메라를 연출이 직접 다룸
            stage = new JumpscareStage(this, view, enemy, face, cameraPosition, scareRotation,
                monsterPosition.y, faceDistance, faceLight);
            yield return custom.Play(stage);
            stage.Cleanup();
            stage = null;
        }
        else if (enemy.jumpscareSound != null)
        {
            AudioSource sound = gameObject.AddComponent<AudioSource>();
            sound.spatialBlend = 0f;
            sound.ignoreListenerPause = true;
            sound.PlayOneShot(enemy.jumpscareSound, 0.8f);
        }

        float duration = Mathf.Clamp(enemy.jumpscareDuration, 0.3f, 2f);
        float elapsed = custom != null && custom.isActiveAndEnabled ? duration : 0f;
        float vrYaw = scareRotation.eulerAngles.y;
        while (elapsed < duration && view != null && monster != null)
        {
            if (vr)
            {
                // 머리를 따라감 — 위치·정면만 갱신, 카메라는 그대로
                cameraPosition = view.transform.position;
                Vector3 hf = view.transform.forward;
                hf.y = 0f;
                if (hf.sqrMagnitude > 0.0001f)
                    vrYaw = Mathf.MoveTowardsAngle(vrYaw, Quaternion.LookRotation(hf).eulerAngles.y, VRFollowDegreesPerSecond * Time.unscaledDeltaTime);
                scareRotation = Quaternion.Euler(0f, vrYaw, 0f);
                forward = scareRotation * Vector3.forward;
                FaceCamera(monster, forward);
                rotatedOffset = monster.TransformVector(faceOffset);
            }

            float lunge = Mathf.Clamp01(elapsed / 0.16f);
            float distance = Mathf.Lerp(faceDistance + 1.15f, faceDistance,
                1f - Mathf.Pow(1f - lunge, 3f));
            monster.position = cameraPosition + forward * distance - rotatedOffset;
            ApplyFaceLight(faceLight, cameraPosition, cameraPosition + forward * distance);
            float shake = Mathf.Sin(Mathf.Clamp01(elapsed / duration) * Mathf.PI);
            if (vr)
            {
                GameInput.Haptic(Mathf.Lerp(0.2f, 1f, shake), 0.05f);
                elapsed += Time.unscaledDeltaTime;
                yield return null;
                continue;
            }
            view.transform.SetPositionAndRotation(cameraPosition,
                scareRotation * Quaternion.Euler(
                    Mathf.Sin(elapsed * 83f) * shake * 1.2f,
                    Mathf.Sin(elapsed * 67f) * shake * 1.2f,
                    Mathf.Sin(elapsed * 57f) * shake * 1.8f));
            view.fieldOfView = Mathf.Lerp(originalFov, 48f, lunge);
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (CustomFinish != null)
        {
            finished = true;
            CustomFinish();
            yield break;
        }

        if (faceLight != null)
            faceLight.enabled = false;
        RestoreScareView();
        if (enemy.Anim != null)
            enemy.Anim.enabled = true;
        if (enemy.Agent != null)
            enemy.Agent.enabled = true;
        finished = true;
        PlayerDeathDebug.KeepViewAfterJumpscare();
        yield return new WaitForSecondsRealtime(3f);
        PlayerDeathDebug.ReleaseEnemiesToPatrol();
        Destroy(gameObject);
    }

    static void FaceCamera(Transform monster, Vector3 cameraForward)
    {
        Vector3 want = -cameraForward;
        want.y = 0f;
        if (want.sqrMagnitude < 0.01f)
            want = -monster.forward;
        want.Normalize();
        monster.rotation = Quaternion.LookRotation(want, Vector3.up);
    }

    // 시야 기준점(EyePoint)의 정면 방향이 카메라를 향하도록 보정 (등이 보이는 것 방지)
    static bool FaceFrontToCamera(EnemyBase enemy, Transform monster)
    {
        Transform eye = enemy.EyePoint;
        if (eye == null || eye == monster)
            return false;

        Vector3 eyeForward = eye.forward;
        eyeForward.y = 0f;
        Vector3 bodyForward = monster.forward;
        bodyForward.y = 0f;
        if (eyeForward.sqrMagnitude < 0.01f || bodyForward.sqrMagnitude < 0.01f)
            return false;

        float dot = Vector3.Dot(eyeForward.normalized, bodyForward.normalized);
        if (Mathf.Abs(dot) < 0.3f)
            return false;

        if (dot < 0f)
            monster.Rotate(0f, 180f, 0f, Space.World);
        return true;
    }

    static void FaceCameraIfShowingBack(
        Transform monster, Vector3 faceWorld, Vector3 cameraPosition, Vector3 cameraForward)
    {
        Vector3 body = GetRendererCenter(monster);
        float faceAlong = Vector3.Dot(faceWorld - cameraPosition, cameraForward);
        float bodyAlong = Vector3.Dot(body - cameraPosition, cameraForward);
        if (bodyAlong + 0.05f >= faceAlong)
            return;

        monster.Rotate(0f, 180f, 0f, Space.World);
    }

    static Vector3 GetRendererCenter(Transform monster)
    {
        Renderer[] renderers = monster.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return monster.position + Vector3.up;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].enabled)
                bounds.Encapsulate(renderers[i].bounds);
        }

        return bounds.center;
    }

    static Transform FindFace(EnemyBase enemy)
    {
        if (enemy.jumpscareFacePoint != null)
            return enemy.jumpscareFacePoint;

        Animator anim = enemy.Anim != null
            ? enemy.Anim
            : enemy.GetComponentInChildren<Animator>(true);
        if (anim != null && anim.isHuman)
        {
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            if (head != null)
                return head;
        }

        Transform named = FindNamedBone(enemy.transform, "Head", "head", "mixamorig:Head", "HeadTop_End");
        if (named != null)
            return named;

        if (enemy.EyePoint != null && enemy.EyePoint != enemy.transform)
            return enemy.EyePoint;

        return null;
    }

    static Transform FindNamedBone(Transform root, params string[] names)
    {
        Transform[] bones = root.GetComponentsInChildren<Transform>(true);
        for (int n = 0; n < names.Length; n++)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && bones[i].name == names[n])
                    return bones[i];
            }
        }

        return null;
    }

    static Vector3 GetFaceFallback(EnemyBase enemy)
    {
        Renderer[] renderers = enemy.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return enemy.transform.position + enemy.transform.forward * 0.25f + Vector3.up * 1.5f;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].enabled)
                bounds.Encapsulate(renderers[i].bounds);
        }

        Vector3 forward = enemy.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f)
            forward = Vector3.forward;
        forward.Normalize();
        return bounds.center + Vector3.up * bounds.extents.y * 0.45f + forward * bounds.extents.z * 0.35f;
    }

    float GetSafeFaceDistance(Vector3 facePosition, Vector3 forward)
    {
        float nearestSurface = 0f;
        const float headRadius = 0.45f;
        const float headRadiusSq = headRadius * headRadius;

        foreach (SkinnedMeshRenderer skin in monster.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!skin.enabled || skin.sharedMesh == null)
                continue;

            Mesh pose = new Mesh();
            try
            {
                skin.BakeMesh(pose);
                Vector3[] vertices = pose.vertices;
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 world = skin.transform.TransformPoint(vertices[i]);
                    if ((world - facePosition).sqrMagnitude > headRadiusSq)
                        continue;
                    nearestSurface = Mathf.Min(nearestSurface, Vector3.Dot(world - facePosition, forward));
                }
            }
            finally
            {
                Destroy(pose);
            }
        }

        foreach (MeshFilter filter in monster.GetComponentsInChildren<MeshFilter>())
        {
            Renderer renderer = filter.GetComponent<Renderer>();
            if (filter.sharedMesh == null || renderer == null || !renderer.enabled)
                continue;

            Bounds bounds = filter.sharedMesh.bounds;
            Vector3 worldCenter = filter.transform.TransformPoint(bounds.center);
            if ((worldCenter - facePosition).sqrMagnitude > 1.5f)
                continue;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 world = filter.transform.TransformPoint(corner);
                nearestSurface = Mathf.Min(nearestSurface, Vector3.Dot(world - facePosition, forward));
            }
        }

        return Mathf.Max(0.55f, -nearestSurface + view.nearClipPlane + 0.22f);
    }

    void Update()
    {
        // VR: 전용 연출 코루틴보다 먼저 눈·정면을 실제 머리로
        if (stage != null && vr)
            stage.FollowHead(VRFollowDegreesPerSecond);
        UpdateVRBlackout();
    }

    /// <summary>VR은 OnGUI가 헤드셋에 안 그려짐 → 머리 카메라 바로 앞 검은 판으로 암전.</summary>
    void UpdateVRBlackout()
    {
        if (!vr || view == null)
        {
            if (vrBlackout != null)
                vrBlackout.SetActive(false);
            return;
        }

        if (blackout <= 0f)
        {
            if (vrBlackout != null)
                vrBlackout.SetActive(false);
            return;
        }

        if (vrBlackout == null)
        {
            vrBlackout = GameObject.CreatePrimitive(PrimitiveType.Quad);
            vrBlackout.name = "VR_JumpscareBlackout";
            Destroy(vrBlackout.GetComponent<Collider>());
            vrBlackoutMat = new Material(Shader.Find("Sprites/Default"));
            vrBlackoutMat.renderQueue = 5000;
            var r = vrBlackout.GetComponent<MeshRenderer>();
            r.sharedMaterial = vrBlackoutMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            vrBlackout.layer = 0;
        }

        vrBlackout.SetActive(true);
        Transform t = vrBlackout.transform;
        if (t.parent != view.transform)
        {
            t.SetParent(view.transform, false);
            t.localPosition = new Vector3(0f, 0f, Mathf.Max(0.06f, view.nearClipPlane + 0.02f));
            t.localRotation = Quaternion.identity;
            t.localScale = new Vector3(1f, 1f, 1f);
        }
        vrBlackoutMat.color = new Color(0f, 0f, 0f, blackout);
    }

    void LateUpdate()
    {
        // Animator가 포즈를 쓴 뒤에 전용 연출의 뼈 보정을 덧씌움
        stage?.LateApply();
    }

    void RestoreScareView()
    {
        if (view != null)
        {
            if (!vr) // VR 머리는 추적이 맡음
            {
                view.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                view.fieldOfView = originalFov;
            }
            view.nearClipPlane = originalNearClip;
        }

        if (monster != null)
            monster.SetPositionAndRotation(monsterPosition, monsterRotation);

        view = null;
        monster = null;
    }

    void OnGUI()
    {
        if (blackout <= 0f)
            return;
        Color previous = GUI.color;
        int previousDepth = GUI.depth;
        GUI.depth = -1000;
        GUI.color = new Color(0f, 0f, 0f, blackout);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = previous;
        GUI.depth = previousDepth;
    }

    void OnDestroy()
    {
        if (stage != null)
        {
            stage.Cleanup();
            stage = null;
        }
        if (view != null)
        {
            if (!vr)
            {
                view.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                view.fieldOfView = originalFov;
            }
            view.nearClipPlane = originalNearClip;
        }
        if (vrBlackout != null)
            Destroy(vrBlackout);
        if (vrBlackoutMat != null)
            Destroy(vrBlackoutMat);
        if (monster != null)
            monster.SetPositionAndRotation(monsterPosition, monsterRotation);
        if (!finished && gameObject.scene.isLoaded && PlayerDeathDebug.IsDying)
            PlayerDeathDebug.TriggerDeath();
    }
}
