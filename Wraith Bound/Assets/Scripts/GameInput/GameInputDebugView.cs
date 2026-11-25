using TMPro;
using UnityEngine;

/// <summary>
/// VR 테스트용: GameInput 값을 월드 공간 글자로 실시간 표시. 버튼을 누르면 해당 줄이 노랗게 바뀜.
/// </summary>
public class GameInputDebugView : MonoBehaviour
{
    [SerializeField] private TextMeshPro label;

    private float lastScrollTime = -10f;
    private int lastScroll;

    private void Awake()
    {
        if (label == null) label = GetComponent<TextMeshPro>();
    }

    private void Update()
    {
        if (label == null) return;

        int scroll = GameInput.ScrollStep;
        if (scroll != 0) { lastScroll = scroll; lastScrollTime = Time.time; }

        Vector2 move = GameInput.Move;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("XR " + (GameInput.XRActive ? "<color=#7f7>ON</color>" : "<color=#f77>OFF</color>"));
        sb.AppendLine(Line("이동 (왼스틱)", move.sqrMagnitude > 0.01f, $"{move.x:+0.00;-0.00} {move.y:+0.00;-0.00}"));
        sb.AppendLine(Line("달리기 (왼손 트리거)", GameInput.RunHeld));
        sb.AppendLine(Line("웅크리기 (B)", GameInput.CrouchHeld));
        sb.AppendLine(Line("상호작용 (오른 그립)", GameInput.InteractHeld));
        sb.AppendLine(Line("보조 사용 (A)", GameInput.AltUseHeld));
        sb.AppendLine(Line("휠 (오른스틱 위/아래)", Time.time - lastScrollTime < 0.4f, lastScroll > 0 ? "▲" : "▼"));
        sb.AppendLine(Line("사용 (오른 트리거)", Flash(GameInput.UsePressed, ref useT)));
        sb.AppendLine(Line("충전 (X)", Flash(GameInput.ReloadPressed, ref reloadT)));
        sb.AppendLine(Line("캠코더 (Y)", Flash(GameInput.CamcorderPressed(KeyCode.F), ref camT)));
        sb.AppendLine(Line("메뉴 (왼손 ≡)", Flash(GameInput.PausePressed(KeyCode.Escape), ref menuT)));
        label.text = sb.ToString();
    }

    private float useT = -10f, reloadT = -10f, camT = -10f, menuT = -10f;

    private bool Flash(bool pressed, ref float t)
    {
        if (pressed) t = Time.time;
        return Time.time - t < 0.4f;
    }

    private static string Line(string name, bool on, string extra = "")
    {
        string text = extra.Length > 0 ? $"{name}  {extra}" : name;
        return on ? $"<color=#ffd84a>● {text}</color>" : $"<color=#888>○ {text}</color>";
    }
}
