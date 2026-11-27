using UnityEngine;

/// <summary>
/// PolyOne 손 모델(양손 한 SkinnedMesh)의 뼈를 찾아 손 자세를 잡는 공용 도우미 — 런타임(VRHandModel)과
/// 에디터(VRGripPoint 기즈모·잡기 미리보기)가 같이 씀.
///
/// 기준 = '손바닥 조인트'(palm): 주먹 구멍 중심. 축은 모델 축과 같음 —
///   +Z = 주먹 구멍 축(엄지·검지 쪽), −X = 손바닥이 보는 쪽(오른손; 왼손은 +X), +Y = 손목·팔꿈치 쪽.
/// 런타임에선 palm = 컨트롤러 grip 포즈(손잡이 중심), 아이템은 자기 VRGripPoint를 palm에 맞춤.
/// </summary>
public class VRHandPoser
{
    public const string ResourcePath = "VR/VRHands";

    /// <summary>
    /// 손바닥 조인트에서 본 손목 뼈 위치 (오른손, m) — 굽힘 0.65(지름 5cm쯤 쥠)일 때 손가락 고리 중심을 정면 렌더로 실측.
    /// 손바닥 면에서 손가락 쪽으로 2.2cm, 손가락 마디 줄 가운데.
    /// </summary>
    public static readonly Vector3 WristFromPalmRight = new Vector3(0.036f, 0.089f, -0.007f);

    public static readonly Vector3 FingerCurlAngles = new Vector3(65f, 90f, 55f);
    public static readonly Vector3 ThumbCurlAngles = new Vector3(20f, 35f, 40f);

    public const int Index = 0, Middle = 1, Ring = 2, Pinky = 3, Thumb = 4;
    private static readonly string[] FingerNames = { "Index", "Middle", "Ring", "Pinky", "Thumb" };

    public GameObject Instance { get; private set; }

    private class Finger
    {
        public Transform[] joints = new Transform[3];
        public Quaternion[] bind = new Quaternion[3];
        public Vector3 axis;
        public bool thumb;
        public float curl;
        public Vector3 angles;
    }

    private class Hand
    {
        public bool isLeft;
        public Transform root;
        public Transform wrist;
        public Quaternion wristBindModel;
        public Vector3 rootBindScale;
        public Finger[] fingers;
    }

    private Hand left, right;

    /// <summary>손 모델 인스턴스(원래 자세 그대로)에서 뼈를 찾음. 실패하면 null.</summary>
    public static VRHandPoser Create(GameObject instance)
    {
        var poser = new VRHandPoser { Instance = instance };
        poser.left = poser.BuildHand(true);
        poser.right = poser.BuildHand(false);
        return poser.left != null && poser.right != null ? poser : null;
    }

    private Hand Get(bool isLeft) => isLeft ? left : right;

    public Transform Wrist(bool isLeft) => Get(isLeft).wrist;
    public Transform ForearmRoot(bool isLeft) => Get(isLeft).root;

    private Hand BuildHand(bool isLeft)
    {
        string side = isLeft ? "Left" : "Right";
        Transform root = FindDeep(Instance.transform, "J_" + side);
        Transform wrist = root != null ? root.Find("J_" + side + "_Hand") : null;
        if (wrist == null) return null;

        var hand = new Hand
        {
            isLeft = isLeft,
            root = root,
            wrist = wrist,
            wristBindModel = Quaternion.Inverse(Instance.transform.rotation) * wrist.rotation,
            rootBindScale = root.localScale,
        };

        // 손바닥이 향하는 쪽(모델 공간): 오른손 −X, 왼손 +X
        Vector3 palmWorld = Instance.transform.TransformDirection(isLeft ? Vector3.right : Vector3.left);

        hand.fingers = new Finger[FingerNames.Length];
        Transform middleBase = null;
        for (int f = 0; f < FingerNames.Length; f++)
        {
            var finger = new Finger { thumb = f == Thumb };
            for (int j = 0; j < 3; j++)
            {
                finger.joints[j] = FindDeep(wrist, "J_" + side + "_Hand" + FingerNames[f] + (j + 1));
                if (finger.joints[j] == null) return null;
                finger.bind[j] = finger.joints[j].localRotation;
            }
            if (f == Middle) middleBase = finger.joints[1];

            // 굽힘 축 = 관절 로컬 X. 부호는 손끝이 손바닥(엄지는 중지) 쪽으로 가는 쪽
            Vector3 toward = palmWorld;
            if (finger.thumb && middleBase != null)
                toward = (middleBase.position - finger.joints[2].position).normalized;
            finger.axis = PickCurlSign(finger, Vector3.right, toward);
            hand.fingers[f] = finger;
        }
        return hand;
    }

    private static Vector3 PickCurlSign(Finger finger, Vector3 axis, Vector3 towardWorld)
    {
        Transform baseJoint = finger.joints[0];
        Transform tip = finger.joints[2].childCount > 0 ? finger.joints[2].GetChild(0) : finger.joints[2];
        Vector3 before = tip.position;
        Quaternion saved = baseJoint.localRotation;
        baseJoint.localRotation = saved * Quaternion.AngleAxis(20f, axis);
        float plus = Vector3.Dot(tip.position - before, towardWorld);
        baseJoint.localRotation = saved;
        return plus >= 0f ? axis : -axis;
    }

    /// <summary>손을 손바닥 조인트(월드 위치·회전)에 맞춤. scale = 손 모델의 월드 배율.</summary>
    public void PlaceAtPalm(bool isLeft, Vector3 palmPosition, Quaternion palmRotation, float scale)
    {
        Hand hand = Get(isLeft);
        Vector3 offset = WristFromPalmRight;
        if (isLeft) offset.x = -offset.x;

        Quaternion wristRot = palmRotation * hand.wristBindModel;
        Vector3 wristPos = palmPosition + palmRotation * (offset * scale);

        hand.root.rotation = wristRot * Quaternion.Inverse(hand.wrist.localRotation);
        hand.root.position += wristPos - hand.wrist.position;
    }

    public float GetCurl(bool isLeft, int finger) => Get(isLeft).fingers[finger].curl;

    /// <summary>굽힘 값(0~1)을 마디별 각도(°)로.</summary>
    public static Vector3 CurlToAngles(int finger, float curl) => (finger == Thumb ? ThumbCurlAngles : FingerCurlAngles) * curl;

    /// <summary>손가락 하나 굽힘 (0 = 편 상태, 1 = 꽉 쥠).</summary>
    public void SetCurl(bool isLeft, int finger, float curl)
    {
        SetJointAngles(isLeft, finger, CurlToAngles(finger, curl));
        Get(isLeft).fingers[finger].curl = curl;
    }

    public Vector3 GetJointAngles(bool isLeft, int finger) => Get(isLeft).fingers[finger].angles;

    /// <summary>손가락 마디 셋을 각각 굽힘 (°, 뿌리·가운데·끝).</summary>
    public void SetJointAngles(bool isLeft, int finger, Vector3 angles)
    {
        var f = Get(isLeft).fingers[finger];
        f.angles = angles;
        Vector3 full = f.thumb ? ThumbCurlAngles : FingerCurlAngles;
        f.curl = (angles.x + angles.y + angles.z) / Mathf.Max(1f, full.x + full.y + full.z);
        for (int j = 0; j < 3; j++)
            f.joints[j].localRotation = f.bind[j] * Quaternion.AngleAxis(angles[j], f.axis);
    }

    /// <summary>
    /// 물건 표면에서 멈추는 손가락 감싸기. 손을 이미 물건에 맞춰 놓은 상태에서 부름.
    /// 손가락마다 뿌리 마디부터 차례로 굽히다가 그 마디 끝쪽 마디가 물건에 닿으면 멈추고 다음 마디로 (실제 쥐는 순서).
    /// maxCurls = 검지·나머지·엄지 최대 굽힘 — 닿는 게 없으면 거기까지.
    /// segmentHits(a, b, 반지름) = 그 손가락 마디 캡슐이 물건과 겹치는지(월드).
    /// 결과 = 손가락 5개 마디별 각도. 손가락 자세는 원래대로 되돌려 둠.
    /// </summary>
    /// <summary>펴진 상태에서 이미 표면에 닿은 손가락은 살갗 두께의 이 비율(뼈대)로 판정 — 살짝 파묻히는 대신 표면에서 멈춤.</summary>
    private const float ContactCoreRatio = 0.35f;

    public Vector3[] SolveWrap(bool isLeft, Vector3 maxCurls, System.Func<Vector3, Vector3, float, bool> segmentHits, float handScale, int steps = 40)
    {
        Hand hand = Get(isLeft);
        var result = new Vector3[FingerNames.Length];
        for (int f = 0; f < FingerNames.Length; f++)
        {
            var finger = hand.fingers[f];
            Vector3 saved = finger.angles;
            float maxCurl = f == Index ? maxCurls.x : f == Thumb ? maxCurls.z : maxCurls.y;
            Vector3 max = CurlToAngles(f, Mathf.Clamp01(maxCurl));
            float radius = (finger.thumb ? 0.0095f : 0.0085f) * handScale;

            Vector3 angles = Vector3.zero;
            SetJointAngles(isLeft, f, angles);
            for (int j = 0; j < 3; j++)
            {
                if (max[j] <= 0.01f) continue;
                float step = max[j] / steps;
                // 펴진 상태에서 이미 살갗(캡슐)이 표면에 닿아 있으면(새끼·엄지가 굵은 손잡이에 걸침) 가는 뼈대 기준으로 판정 —
                // 예전엔 '빠져나올 때까지 무시'라 오목 충돌체 안쪽(겹침으로 안 잡힘)으로 들어가 끝까지 말리며 물건을 뚫었음.
                // 뼈대마저 닿아 있으면 이 마디는 굽히지 않음
                float r = radius;
                if (SegmentsHit(finger, j, r, segmentHits))
                {
                    r = radius * ContactCoreRatio;
                    if (SegmentsHit(finger, j, r, segmentHits)) continue;
                }
                for (int k = 0; k < steps; k++)
                {
                    angles[j] += step;
                    SetJointAngles(isLeft, f, angles);
                    if (!SegmentsHit(finger, j, r, segmentHits)) continue;
                    angles[j] -= step;
                    SetJointAngles(isLeft, f, angles);
                    break;
                }
            }
            result[f] = angles;
            SetJointAngles(isLeft, f, saved);
        }
        return result;
    }

    /// <summary>마디 from부터 손끝까지의 캡슐이 닿는지.</summary>
    private static bool SegmentsHit(Finger finger, int from, float radius, System.Func<Vector3, Vector3, float, bool> segmentHits)
    {
        for (int s = from; s < 3; s++)
        {
            Vector3 a = finger.joints[s].position;
            Vector3 b = s < 2 ? finger.joints[s + 1].position : TipPosition(finger);
            if (segmentHits(a, b, radius)) return true;
        }
        return false;
    }

    private static Vector3 TipPosition(Finger finger)
    {
        Transform last = finger.joints[2];
        if (last.childCount > 0) return last.GetChild(0).position;
        Vector3 dir = last.position - finger.joints[1].position;
        return last.position + dir * 0.8f;
    }

    /// <summary>검지 / 중지·약지·새끼 / 엄지를 한 번에.</summary>
    public void SetCurls(bool isLeft, float index, float others, float thumb)
    {
        SetCurl(isLeft, Index, index);
        SetCurl(isLeft, Middle, others);
        SetCurl(isLeft, Ring, others);
        SetCurl(isLeft, Pinky, others);
        SetCurl(isLeft, Thumb, thumb);
    }

    /// <summary>한쪽 손을 안 보이게(뼈 크기 0 — 정점이 한 점으로 모임). 미리보기용.</summary>
    public void SetHandHidden(bool isLeft, bool hidden)
    {
        Hand hand = Get(isLeft);
        hand.root.localScale = hidden ? Vector3.one * 1e-4f : hand.rootBindScale;
    }

    public static Transform FindDeep(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var found = FindDeep(parent.GetChild(i), name);
            if (found != null) return found;
        }
        return null;
    }
}
