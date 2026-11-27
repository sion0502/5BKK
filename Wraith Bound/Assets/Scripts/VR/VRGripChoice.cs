using UnityEngine;

/// <summary>
/// 물건을 '어떻게' 쥐었는지 — 쥐는 곳 조인트(VRGripPoint) 중 몇 번째를, 뒤집었는지(정·역), 축 둘레로 몇 도 돌렸는지,
/// 축을 따라 얼마나 미끄러졌는지. 조인트 기준이라 같은 아이템의 월드 모델·손 아이템 모델에 그대로 옮겨 씀
/// (두 프리팹의 조인트 순서·설정을 같게 둘 것).
/// </summary>
public struct VRGripChoice
{
    public int index;
    public bool flipped;
    public float spin;
    public float slide;

    public static readonly VRGripChoice Default = new VRGripChoice();

    /// <summary>이 선택으로 쥘 때 손바닥 조인트와 맞출 '가상 조인트'의 월드 자세.</summary>
    public void Resolve(VRGripPoint grip, out Vector3 position, out Quaternion rotation)
    {
        Transform t = grip.transform;
        rotation = t.rotation * Quaternion.AngleAxis(spin, Vector3.forward) * (flipped ? Flip * Tilt(grip) : Quaternion.identity);
        position = t.TransformPoint(new Vector3(0f, 0f, slide));
    }

    /// <summary>앞뒤 뒤집기 = 손바닥 쪽 축(X) 둘레 180° — 손바닥이 닿는 면은 그대로, 손잡이 방향만 반대.</summary>
    public static readonly Quaternion Flip = Quaternion.AngleAxis(180f, Vector3.right);

    /// <summary>뒤집어 쥘 때 기울임 (손바닥 축 X 둘레) — 손잡이가 손가락 끝 쪽으로 숙음.</summary>
    public static Quaternion Tilt(VRGripPoint grip) => Quaternion.AngleAxis(-grip.flippedTilt, Vector3.right);

    /// <summary>
    /// 손바닥 조인트(월드 위치·회전)에 가장 가깝게 쥘 수 있는 선택. grips가 비면 Default.
    /// 점수 = 회전 차이(°) + 위치 차이(1cm = 4°).
    /// </summary>
    public static VRGripChoice ChooseBest(VRGripPoint[] grips, Vector3 palmPosition, Quaternion palmRotation)
    {
        VRGripChoice best = Default;
        float bestScore = float.MaxValue;
        if (grips == null) return best;

        for (int i = 0; i < grips.Length; i++)
        {
            VRGripPoint grip = grips[i];
            if (grip == null) continue;
            Transform t = grip.transform;

            Vector3 local = t.InverseTransformPoint(palmPosition);
            float slide = Mathf.Clamp(local.z, -grip.slideRange, grip.slideRange);
            float posError = Vector3.Distance(palmPosition, t.TransformPoint(new Vector3(0f, 0f, slide)));

            for (int f = 0; f < (grip.allowReverse ? 2 : 1); f++)
            {
                bool flipped = f == 1;
                Quaternion flip = flipped ? Flip * Tilt(grip) : Quaternion.identity;
                // 축 둘레 최적 각도 = (조인트 → 손바닥) 회전의 Z축 비틀림 성분
                Quaternion d = Quaternion.Inverse(t.rotation) * palmRotation * Quaternion.Inverse(flip);
                float spin = 2f * Mathf.Atan2(d.z, d.w) * Mathf.Rad2Deg;
                spin = Mathf.DeltaAngle(0f, spin);
                spin = Mathf.Clamp(spin, -grip.spinRange, grip.spinRange);

                Quaternion r = t.rotation * Quaternion.AngleAxis(spin, Vector3.forward) * flip;
                float score = Quaternion.Angle(r, palmRotation) + posError * 400f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new VRGripChoice { index = i, flipped = flipped, spin = spin, slide = slide };
                }
            }
        }
        return best;
    }

    public override string ToString() => $"#{index}{(flipped ? " 뒤집음" : "")} 돌림 {spin:0}° 밀림 {slide:0.000}";
}
