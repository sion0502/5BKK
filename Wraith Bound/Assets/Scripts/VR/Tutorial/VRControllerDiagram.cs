using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Quest 2 컨트롤러 그림(Resources/VR/Meta Quest 2 Touch/Quest2_controller — 메타 제공 선화, 배경 투명)에
/// 해당 버튼 자리를 파란 원으로 깜빡여 표시. 그립 = 손잡이 안쪽 면의 휜 판(가운데 손가락), 트리거 = 앞면 판 아래 튀어나온 부분(검지) — 2026-11-30 사용자 지적으로 다시 잼(처음엔 그립 판을 트리거로, 그립은 손잡이 아래로 잘못 잡았음).
/// 선화가 검은 선이라 밝은 종이 바탕 위에 놓음.
/// </summary>
public class VRControllerDiagram : MonoBehaviour
{
    private const string TexturePath = "VR/Meta Quest 2 Touch/Quest2_controller";
    public const float ImageAspect = 2784f / 1761f;

    private static readonly Color Blue = new Color(0.16f, 0.52f, 1f, 1f);
    private static readonly Color Paper = new Color(0.87f, 0.86f, 0.83f, 1f);

    // 그림 안 버튼 자리 (0~1, 왼쪽 아래 원점) — 그림을 2000×1265로 보고 잰 값
    private struct Spot
    {
        public VRButtons button;
        public Vector2 pos;
        public float size;      // 원 지름 (그림 폭 대비)
        public string label;
        public Vector2 labelOffset; // 원 중심에서 글자까지 (그림 폭 대비)
    }

    private static readonly Spot[] Spots =
    {
        new Spot { button = VRButtons.LeftStick,    pos = new Vector2(0.3125f, 0.643f), size = 0.075f, label = "왼손 스틱", labelOffset = new Vector2(0f, 0.1f) },
        new Spot { button = VRButtons.Menu,         pos = new Vector2(0.261f, 0.607f),  size = 0.04f,  label = "메뉴",     labelOffset = new Vector2(-0.06f, 0.03f) },
        new Spot { button = VRButtons.X,            pos = new Vector2(0.32f, 0.575f),   size = 0.045f, label = "X",        labelOffset = new Vector2(-0.02f, -0.055f) },
        new Spot { button = VRButtons.Y,            pos = new Vector2(0.359f, 0.575f),  size = 0.045f, label = "Y",        labelOffset = new Vector2(0.03f, -0.055f) },
        new Spot { button = VRButtons.LeftTrigger,  pos = new Vector2(0.372f, 0.438f),  size = 0.065f, label = "왼손 트리거\n(검지)", labelOffset = new Vector2(0.01f, -0.075f) },
        new Spot { button = VRButtons.LeftGrip,     pos = new Vector2(0.287f, 0.415f),  size = 0.07f,  label = "왼손 그립\n(가운데 손가락)", labelOffset = new Vector2(-0.105f, -0.035f) },
        new Spot { button = VRButtons.RightStick,   pos = new Vector2(0.734f, 0.64f),   size = 0.075f, label = "오른손 스틱", labelOffset = new Vector2(0f, 0.1f) },
        new Spot { button = VRButtons.B,            pos = new Vector2(0.6785f, 0.573f), size = 0.045f, label = "B",        labelOffset = new Vector2(-0.03f, -0.055f) },
        new Spot { button = VRButtons.A,            pos = new Vector2(0.72f, 0.573f),   size = 0.045f, label = "A",        labelOffset = new Vector2(0.02f, -0.055f) },
        new Spot { button = VRButtons.RightTrigger, pos = new Vector2(0.669f, 0.44f),   size = 0.065f, label = "오른손 트리거\n(검지)", labelOffset = new Vector2(-0.01f, -0.075f) },
        new Spot { button = VRButtons.RightGrip,    pos = new Vector2(0.7585f, 0.415f), size = 0.07f,  label = "오른손 그립\n(가운데 손가락)", labelOffset = new Vector2(0.11f, -0.035f) },
    };

    private static Texture2D texture;
    private static Sprite ringSprite;

    private readonly List<Graphic> pulsing = new();

    /// <summary>parent 안을 꽉 채우는 그림(가로세로 비 유지) + 버튼 표시. 버튼이 없으면 그림만.</summary>
    /// <param name="fontSize">버튼 이름 글자 크기 — 0이면 이름 없이 원만 (작은 진행 안내용)</param>
    public static VRControllerDiagram Create(RectTransform parent, VRButtons buttons, float fontSize, float ringScale = 1f, bool paperBackground = true)
    {
        var go = new GameObject("ControllerDiagram", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        if (paperBackground)
        {
            var bg = go.AddComponent<Image>();
            bg.color = Paper;
            bg.raycastTarget = false;
        }

        // 그림 영역 (가로세로 비 맞춤)
        var picGo = new GameObject("Picture", typeof(RectTransform));
        picGo.transform.SetParent(rt, false);
        var pic = (RectTransform)picGo.transform;
        pic.anchorMin = pic.anchorMax = new Vector2(0.5f, 0.5f);
        var fitter = picGo.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fitter.aspectRatio = ImageAspect;

        if (texture == null) texture = Resources.Load<Texture2D>(TexturePath);
        var raw = picGo.AddComponent<RawImage>();
        raw.texture = texture;
        raw.color = new Color(0.12f, 0.12f, 0.13f, 1f);
        raw.raycastTarget = false;

        var diagram = go.AddComponent<VRControllerDiagram>();
        diagram.Build(pic, buttons, fontSize, ringScale);
        return diagram;
    }

    private void Build(RectTransform pic, VRButtons buttons, float fontSize, float ringScale)
    {
        if (ringSprite == null) ringSprite = MakeRingSprite();

        foreach (Spot spot in Spots)
        {
            if ((buttons & spot.button) == 0) continue;

            // 원 (그림 폭 비례 — 앵커로 위치, 크기는 폭 기준이라 LateUpdate에서 맞춤)
            var ring = new GameObject(spot.button + "_Mark", typeof(RectTransform));
            ring.transform.SetParent(pic, false);
            var rrt = (RectTransform)ring.transform;
            rrt.anchorMin = rrt.anchorMax = spot.pos;
            var img = ring.AddComponent<Image>();
            img.sprite = ringSprite;
            img.color = Blue;
            img.raycastTarget = false;
            pulsing.Add(img);
            sized.Add((rrt, spot.size * ringScale));

            if (fontSize <= 0f) continue;

            // 글자
            var labelGo = new GameObject(spot.button + "_Label", typeof(RectTransform));
            labelGo.transform.SetParent(pic, false);
            var lrt = (RectTransform)labelGo.transform;
            lrt.anchorMin = lrt.anchorMax = spot.pos + new Vector2(spot.labelOffset.x, spot.labelOffset.y * ImageAspect);
            lrt.sizeDelta = new Vector2(fontSize * 9f, fontSize * 2.6f);
            var tmp = labelGo.AddComponent<TextMeshProUGUI>();
            tmp.text = spot.label;
            tmp.font = UIFontConfig.UIBold;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(0.08f, 0.32f, 0.78f, 1f);
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
        }
    }

    private readonly List<(RectTransform rt, float size)> sized = new();

    private void LateUpdate()
    {
        var pic = transform.Find("Picture") as RectTransform;
        float width = pic != null ? pic.rect.width : 0f;
        foreach (var (rt, size) in sized)
            if (rt != null) rt.sizeDelta = Vector2.one * size * width;

        // 깜빡임 (시간이 멈춘 팝업에서도 — 실제 시간)
        float a = 0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 6f);
        float s = 1f + 0.12f * Mathf.Sin(Time.unscaledTime * 6f);
        foreach (Graphic g in pulsing)
        {
            if (g == null) continue;
            var c = g.color;
            c.a = a;
            g.color = c;
            g.rectTransform.localScale = Vector3.one * s;
        }
    }

    private static Sprite MakeRingSprite()
    {
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        float c = (n - 1) * 0.5f;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c; // 0~1
            // 테두리 링 + 안쪽 옅게 채움
            float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.86f) / 0.12f);
            float fill = d < 0.8f ? 0.28f : 0f;
            float alpha = Mathf.Max(ring, fill) * Mathf.Clamp01((1f - d) * 30f + 1f);
            if (d > 1f) alpha = 0f;
            px[y * n + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
    }
}
