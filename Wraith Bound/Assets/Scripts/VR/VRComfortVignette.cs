using UnityEngine;

/// <summary>
/// VR 멀미 방지 — 스틱으로 이동·회전하는 동안 시야 가장자리를 어둡게 좁힘 (설정 > VR > 시야 좁힘, 0이면 끔).
/// 실제로 방을 걷거나 고개를 돌리는 건 멀미가 덜하므로 제외: CharacterController 속도(스틱 이동)와 회전 스틱 입력만 봄.
/// 눈 카메라 바로 앞의 머리 고정 판(UI 레이어 → VR_UiCamera가 그림, 메뉴 판보다 먼저 그려 메뉴는 가리지 않음).
/// VRPlayerRig가 VR로 전환할 때 붙임.
/// </summary>
public class VRComfortVignette : MonoBehaviour
{
    [SerializeField] private float distance = 0.25f;
    [Tooltip("이 속도(m/s, 플레이어 크기 비례)에서 최대로 좁힘")]
    [SerializeField] private float fullSpeed = 2.5f;
    [SerializeField] private float fadeIn = 6f;
    [SerializeField] private float fadeOut = 3f;
    [Tooltip("끊어서 회전할 때 잠깐 좁히는 시간 (초)")]
    [SerializeField] private float snapPulse = 0.2f;

    private const int TextureSize = 128;

    private VRPlayerRig rig;
    private CharacterController body;
    private Transform quad;
    private Material material;
    private Texture2D texture;
    private float builtStrength = -1f;
    private float amount;
    private float snapTimer;

    public void Init(VRPlayerRig owner)
    {
        rig = owner;
        body = GetComponent<CharacterController>();
        if (quad != null) return;

        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "VR_ComfortVignette";
        Destroy(go.GetComponent<Collider>());
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0) go.layer = uiLayer;
        quad = go.transform;
        quad.SetParent(rig.HeadCamera.transform, false);

        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingOrder = -1000; // 메뉴·자막 판보다 먼저 (그 아래에)
        material = new Material(Shader.Find("Sprites/Default"));
        r.sharedMaterial = material;
        go.SetActive(false);
    }

    /// <summary>끊어서 회전했을 때 VRPlayerRig가 부름.</summary>
    public void NotifySnapTurn() => snapTimer = snapPulse;

    private void LateUpdate()
    {
        if (rig == null || !rig.IsActive || quad == null) return;

        float strength = GameSettings.ComfortVignette;
        float target = 0f;
        if (strength > 0.001f && Time.timeScale > 0f)
        {
            float scale = Mathf.Abs(transform.lossyScale.y);
            if (body != null && body.enabled)
            {
                Vector3 v = body.velocity;
                v.y = 0f;
                target = Mathf.Clamp01(v.magnitude / Mathf.Max(0.01f, fullSpeed * scale));
            }

            if (!GameSettings.SnapTurn && Mathf.Abs(GameInput.TurnAxis) > 0.25f) target = 1f;
            if (snapTimer > 0f)
            {
                snapTimer -= Time.unscaledDeltaTime;
                target = 1f;
            }
        }

        float speed = target > amount ? fadeIn : fadeOut;
        amount = Mathf.MoveTowards(amount, target, speed * Time.unscaledDeltaTime);

        bool show = amount > 0.01f && strength > 0.001f;
        if (quad.gameObject.activeSelf != show) quad.gameObject.SetActive(show);
        if (!show) return;

        if (!Mathf.Approximately(builtStrength, strength)) BuildTexture(strength);

        // 시야(약 110°)보다 넉넉하게 덮는 크기 — 가장자리 바깥은 완전히 검음
        float d = distance * Mathf.Abs(rig.TrackingSpace != null ? rig.TrackingSpace.lossyScale.y : 1f);
        float size = 2f * d * Mathf.Tan(75f * Mathf.Deg2Rad);
        quad.localPosition = new Vector3(0f, 0f, distance);
        quad.localRotation = Quaternion.identity;
        Vector3 parentScale = quad.parent.lossyScale;
        quad.localScale = new Vector3(size / Mathf.Max(1e-6f, parentScale.x), size / Mathf.Max(1e-6f, parentScale.y), 1f);
        material.color = new Color(0f, 0f, 0f, amount);
    }

    /// <summary>가운데는 투명, 바깥으로 갈수록 검게 — 세기가 셀수록 열린 원이 작음.</summary>
    private void BuildTexture(float strength)
    {
        builtStrength = strength;
        if (texture == null)
        {
            texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "VR_ComfortVignette",
            };
        }

        // 판 반지름 1 = 75°. 열린 원 반지름: 약하게 ≈ 45°, 강하게 ≈ 22°
        float inner = Mathf.Lerp(0.6f, 0.3f, strength);
        float outer = inner + Mathf.Lerp(0.3f, 0.2f, strength);
        var pixels = new Color32[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                float u = (x + 0.5f) / TextureSize * 2f - 1f;
                float v = (y + 0.5f) / TextureSize * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, r));
                pixels[y * TextureSize + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        material.mainTexture = texture;
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (texture != null) Destroy(texture);
        if (quad != null) Destroy(quad.gameObject);
    }
}
