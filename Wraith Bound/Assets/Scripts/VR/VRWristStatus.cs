using UnityEngine;

/// <summary>
/// VR 왼손목 팔찌 — 화면 HUD(체력·스태미나) 대신.
/// 손목에 띠 두 줄이 둘러져 있음: 손 쪽 = 체력(붉은), 팔 쪽 = 기력(바랜 흰).
/// 수치가 줄면 띠가 손등 쪽 가운데를 기준으로 양끝부터 짧아짐(빈 자리엔 어두운 홈만 남음).
/// 평소엔 흐리고, 손목을 쳐다보면(시선 25° 안) 또렷. 체력이 줄면 2초 저절로 밝아짐.
/// 체력 30% 이하면 맥박처럼 깜빡, 탈진하면 기력 띠가 깜빡.
/// 위치는 손 모델(VRHandModel)의 왼손목 뼈를 따라감 — 실측 손목 단면 타원(손바닥 방향 반지름 2.2cm, 엄지 방향 3.2cm)에 맞춤.
/// 손 모델이 없으면 컨트롤러 기준 예전 자리.
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
[DefaultExecutionOrder(1030)]
public class VRWristStatus : MonoBehaviour, IVRKeepEnabledDuringPause
{
    [Header("배치 (손목 뼈 기준, m)")]
    [Tooltip("손목 단면 반지름 (x = 손바닥·손등 방향, y = 엄지 방향) — 띠 안쪽 면")]
    [SerializeField] private Vector2 wristRadius = new Vector2(0.025f, 0.035f);
    [Tooltip("손목 뼈에서 팔꿈치 쪽으로 — 체력 띠 / 기력 띠 중심")]
    [SerializeField] private float healthBandDistance = 0.022f;
    [SerializeField] private float staminaBandDistance = 0.039f;
    [Tooltip("띠 폭 / 두께")]
    [SerializeField] private float bandWidth = 0.011f;
    [SerializeField] private float bandThickness = 0.0025f;
    [Tooltip("손 모델이 없을 때 컨트롤러(grip) 기준 손목 위치")]
    [SerializeField] private Vector3 fallbackLocalPosition = new Vector3(-0.014f, 0.077f, -0.017f);

    [Header("보이기")]
    [SerializeField] private float lookAngle = 25f;
    [Tooltip("안 볼 때 밝기 (0~1)")]
    [SerializeField, Range(0f, 1f)] private float idleBrightness = 0.3f;
    [SerializeField] private float showAfterDamageSeconds = 2f;

    [Header("색")]
    [SerializeField] private Color healthColor = new Color(0.75f, 0.09f, 0.07f, 1f);
    [SerializeField] private Color staminaColor = new Color(0.9f, 0.86f, 0.74f, 1f);
    [SerializeField] private Color grooveColor = new Color(0.05f, 0.045f, 0.04f, 1f);

    private const int Segments = 72;

    private VRPlayerRig rig;
    private VRHandModel handModel;
    private PlayerConditions conditions;
    private Transform root;
    private Band health, stamina;
    private Material grooveMat;
    private float lastHealth = -1f;
    private float showUntil;
    private float brightness;

    private class Band
    {
        public float distance;
        public Mesh fillMesh;
        public Material fillMat;
        public float shownRatio = -1f;
    }

    public void Init(VRPlayerRig owner)
    {
        rig = owner;
        handModel = GetComponent<VRHandModel>();
        conditions = GetComponent<PlayerConditions>();
        Build();
    }

    // ── 만들기 ───────────────────────────────────────────

    private void Build()
    {
        root = new GameObject("VR_WristBands").transform;
        root.SetParent(rig.TrackingSpace, false);

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        grooveMat = new Material(unlit);
        grooveMat.SetColor("_BaseColor", grooveColor);

        health = BuildBand("Health", healthBandDistance, healthColor, unlit);
        stamina = BuildBand("Stamina", staminaBandDistance, staminaColor, unlit);

        int layer = LayerMask.NameToLayer("PickupItem"); // 손과 같은 레이어 (IR·손전등 빛 안 받음)
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = layer >= 0 ? layer : 0;
    }

    private Band BuildBand(string name, float distance, Color color, Shader shader)
    {
        var band = new Band { distance = distance };

        // 홈(전체 고리, 조금 안쪽·낮게) — 줄어든 자리가 보이게
        var groove = MakeRenderer(name + "_Groove", grooveMat);
        groove.sharedMesh = BuildRing(distance, bandWidth * 0.86f, 0f, bandThickness * 0.45f, 1f);

        band.fillMat = new Material(shader);
        band.fillMat.SetColor("_BaseColor", color);
        var fill = MakeRenderer(name + "_Fill", band.fillMat);
        band.fillMesh = new Mesh { name = name + "_Fill" };
        band.fillMesh.MarkDynamic();
        fill.sharedMesh = band.fillMesh;
        return band;
    }

    private MeshFilter MakeRenderer(string name, Material mat)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(root, false);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.GetComponent<MeshFilter>();
    }

    /// <summary>
    /// 손목을 두르는 띠 (root 로컬: +Y = 팔꿈치 쪽, −X = 손등, ±Z = 엄지/새끼 쪽).
    /// ratio만큼 손등 가운데 기준으로 양쪽으로 펼침. 바깥 면 + 양 옆면.
    /// </summary>
    private Mesh BuildRing(float distance, float width, float lift, float thickness, float ratio, Mesh mesh = null)
    {
        if (mesh == null) mesh = new Mesh();
        mesh.Clear();
        ratio = Mathf.Clamp01(ratio);
        if (ratio <= 0.001f) return mesh;

        int seg = Mathf.Max(2, Mathf.CeilToInt(Segments * ratio));
        float span = ratio * Mathf.PI * 2f;
        float y0 = distance - width * 0.5f, y1 = distance + width * 0.5f;
        float rIn = lift, rOut = lift + thickness;

        var verts = new System.Collections.Generic.List<Vector3>();
        var tris = new System.Collections.Generic.List<int>();

        for (int i = 0; i <= seg; i++)
        {
            float a = -span * 0.5f + span * i / seg;
            Vector3 outer = Ellipse(a, rOut), inner = Ellipse(a, rIn);
            verts.Add(new Vector3(outer.x, y0, outer.z)); // 0 바깥 아래
            verts.Add(new Vector3(outer.x, y1, outer.z)); // 1 바깥 위
            verts.Add(new Vector3(inner.x, y0, inner.z)); // 2 안쪽 아래
            verts.Add(new Vector3(inner.x, y1, inner.z)); // 3 안쪽 위
        }
        for (int i = 0; i < seg; i++)
        {
            int a = i * 4, b = (i + 1) * 4;
            // 바깥 면
            Quad(tris, a + 0, a + 1, b + 1, b + 0);
            // 손 쪽 옆면 / 팔 쪽 옆면
            Quad(tris, a + 2, a + 0, b + 0, b + 2);
            Quad(tris, a + 1, a + 3, b + 3, b + 1);
        }
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private Vector3 Ellipse(float angle, float extra)
    {
        // angle 0 = 손등(−X)
        return new Vector3(-Mathf.Cos(angle) * (wristRadius.x + extra), 0f, Mathf.Sin(angle) * (wristRadius.y + extra));
    }

    private static void Quad(System.Collections.Generic.List<int> tris, int a, int b, int c, int d)
    {
        // 양면 — 띠가 얇아 뒤집혀 보이는 각도가 있어도 안 사라지게
        tris.Add(a); tris.Add(b); tris.Add(c);
        tris.Add(a); tris.Add(c); tris.Add(d);
        tris.Add(a); tris.Add(c); tris.Add(b);
        tris.Add(a); tris.Add(d); tris.Add(c);
    }

    // ── 매 프레임 ────────────────────────────────────────

    private void LateUpdate()
    {
        if (rig == null || !rig.IsActive || root == null || rig.HeadCamera == null) return;

        // 컷씬이 플레이어 카메라를 끈 동안(메뉴 리그가 화면을 맡음)은 숨김 — 프롤로그 오프닝에서 손 모델은 숨었는데
        // 팔찌만 서 있는 플레이어 발밑(손목 뼈가 안 움직임)에 보였음 (2026-12-02)
        bool presenting = rig.IsPresenting;
        if (root.gameObject.activeSelf != presenting) root.gameObject.SetActive(presenting);
        if (!presenting) return;

        PlaceOnWrist();

        float hp = conditions != null ? conditions.GetCurrentHealth() : 0f;
        float maxHp = conditions != null ? Mathf.Max(1f, conditions.maxHealthPublic) : 1f;
        float healthRatio = Mathf.Clamp01(hp / maxHp);
        float staminaRatio = conditions != null ? Mathf.Clamp01(conditions.GetStaminaRatio()) : 0f;

        if (lastHealth >= 0f && hp < lastHealth - 0.01f) showUntil = Time.unscaledTime + showAfterDamageSeconds;
        lastHealth = hp;

        UpdateFill(health, healthRatio);
        UpdateFill(stamina, staminaRatio);

        // 밝기: 손목을 보면 또렷
        Transform head = rig.HeadCamera.transform;
        Vector3 look = root.position - head.position;
        float t = Time.unscaledTime;
        bool looking = Vector3.Angle(head.forward, look) < lookAngle;
        float target = looking || t < showUntil ? 1f : idleBrightness;
        brightness = Mathf.MoveTowards(brightness, target, Time.unscaledDeltaTime * 4f);

        float hpPulse = healthRatio <= 0.3f ? 0.55f + 0.45f * Mathf.Sin(t * 6f) : 1f;
        bool exhausted = conditions != null && conditions.IsStaminaExhausted;
        float stPulse = exhausted && Mathf.Repeat(t, 0.6f) < 0.3f ? 0.4f : 1f;

        health.fillMat.SetColor("_BaseColor", Scale(healthColor, brightness * hpPulse));
        stamina.fillMat.SetColor("_BaseColor", Scale(staminaColor, brightness * stPulse));
    }

    private void PlaceOnWrist()
    {
        Transform wrist = handModel != null ? handModel.LeftWrist : null;
        if (wrist != null)
        {
            // 손 모델 축(= grip 축): +Y 팔꿈치 쪽, −X 손등
            root.SetPositionAndRotation(wrist.position, handModel.LeftHandFrame);
            return;
        }

        Transform grip = rig.LeftHand;
        if (grip == null) return;
        root.SetPositionAndRotation(grip.TransformPoint(fallbackLocalPosition), grip.rotation);
    }

    private void UpdateFill(Band band, float ratio)
    {
        if (Mathf.Abs(ratio - band.shownRatio) < 0.002f) return;
        band.shownRatio = ratio;
        BuildRing(band.distance, bandWidth, 0f, bandThickness, ratio, band.fillMesh);
    }

    private static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    private void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
    }
}
