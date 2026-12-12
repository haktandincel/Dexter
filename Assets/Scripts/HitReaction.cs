using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Prosedürel vuruş tepkisi: vurulan noktaya en yakın kemiği bulur ve o kemiğe, zincirindeki
/// komşularına ve kalçaya yaylı (spring) bir darbe uygular. Animasyonun üstüne eklenir,
/// ayrı tepki animasyonu gerektirmez.
///  - Kafa: kafa geriye/yana savrulur, boyun ve göğüs takip eder.
///  - Gövde: vurulan omur kemiği bükülür, gövde vuruş yönünde döner, kollar savrulur, kafa geride kalır (kamçı).
///  - Kol: kol vuruş yönünde savrulur, omuz ve göğüs hafifçe takip eder.
///  - Bacak: diz bükülür, kalça düşer, gövde öne eğilir (sendeleme).
/// </summary>
[DefaultExecutionOrder(120)] // AimOffset (90) ve UpperBodyRecoil (100) sonrası
public class HitReaction : MonoBehaviour
{
    public enum Zone { Head, Torso, LeftArm, RightArm, LeftLeg, RightLeg }

    [Header("Genel")]
    public Animator animator;
    [Tooltip("Tüm tepkilerin genel çarpanı (oyuncu için daha düşük tut).")]
    public float strength = 1f;
    [Tooltip("Bu hasar değeri 1x tepki verir; daha fazla hasar daha sert tepki.")]
    public float referenceDamage = 25f;
    public float maxStrengthMultiplier = 2.5f;

    [Header("Yay")]
    public float stiffness = 150f;
    public float damping = 15f;
    public float maxAngle = 50f;

    [Header("Darbe (derece/sn)")]
    public float headImpulse = 1300f;
    public float torsoImpulse = 850f;
    public float armImpulse = 1500f;
    public float legImpulse = 1000f;

    [Header("Kalça")]
    public float hipPushImpulse = 1.0f;     // m/s vuruş yönünde
    public float legHipDropImpulse = 1.4f;  // m/s aşağı (bacak vuruşunda)
    public float hipStiffness = 90f;
    public float hipDamping = 14f;

    /// <summary>Son vuruşun bölgesi ve vuruş yönüne göre yan tarafı (-1 sol, +1 sağ).</summary>
    public Zone LastZone { get; private set; } = Zone.Torso;
    public float LastSide { get; private set; }
    public Vector3 LastDirection { get; private set; } = Vector3.forward;
    /// <summary>Son vuruşta isabet eden kemik.</summary>
    public HumanBodyBones LastBone { get; private set; } = HumanBodyBones.Chest;

    /// <summary>Bölge, şiddet (1 = referans hasar).</summary>
    public event Action<Zone, float> OnHit;

    class BoneState
    {
        public Transform t;
        public HumanBodyBones id;
        public Vector3 angle;     // dünya uzayında eksen*derece
        public Vector3 velocity;
    }

    readonly List<BoneState> bones = new List<BoneState>();           // hiyerarşi sırasıyla
    readonly Dictionary<HumanBodyBones, BoneState> map = new Dictionary<HumanBodyBones, BoneState>();
    Vector3 hipOffset, hipVelocity;
    Transform hips;
    bool active;

    static readonly HumanBodyBones[] Order =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
        HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
    };

    // Yakınlık testi için kemik parçaları: (başlangıç, bitiş, bölge)
    struct Segment { public HumanBodyBones a, b; public Zone zone; public float endExtra; }
    static readonly Segment[] Segments =
    {
        new Segment { a = HumanBodyBones.Hips, b = HumanBodyBones.Spine, zone = Zone.Torso },
        new Segment { a = HumanBodyBones.Spine, b = HumanBodyBones.Chest, zone = Zone.Torso },
        new Segment { a = HumanBodyBones.Chest, b = HumanBodyBones.Neck, zone = Zone.Torso },
        new Segment { a = HumanBodyBones.Neck, b = HumanBodyBones.Head, zone = Zone.Head },
        new Segment { a = HumanBodyBones.Head, b = HumanBodyBones.Head, zone = Zone.Head, endExtra = 0.2f },
        new Segment { a = HumanBodyBones.LeftUpperArm, b = HumanBodyBones.LeftLowerArm, zone = Zone.LeftArm },
        new Segment { a = HumanBodyBones.LeftLowerArm, b = HumanBodyBones.LeftHand, zone = Zone.LeftArm },
        new Segment { a = HumanBodyBones.RightUpperArm, b = HumanBodyBones.RightLowerArm, zone = Zone.RightArm },
        new Segment { a = HumanBodyBones.RightLowerArm, b = HumanBodyBones.RightHand, zone = Zone.RightArm },
        new Segment { a = HumanBodyBones.LeftUpperLeg, b = HumanBodyBones.LeftLowerLeg, zone = Zone.LeftLeg },
        new Segment { a = HumanBodyBones.LeftLowerLeg, b = HumanBodyBones.LeftFoot, zone = Zone.LeftLeg },
        new Segment { a = HumanBodyBones.RightUpperLeg, b = HumanBodyBones.RightLowerLeg, zone = Zone.RightLeg },
        new Segment { a = HumanBodyBones.RightLowerLeg, b = HumanBodyBones.RightFoot, zone = Zone.RightLeg },
    };

    void Awake() => Init();

    public void Init()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        bones.Clear(); map.Clear();
        if (animator == null || !animator.isHuman) { enabled = false; return; }
        foreach (var id in Order)
        {
            var t = animator.GetBoneTransform(id);
            if (t == null) continue;
            var s = new BoneState { t = t, id = id };
            bones.Add(s); map[id] = s;
        }
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
    }

    // ================= Darbe =================
    /// <summary>Vuruş noktası (dünya), mermi/tekme yönü ve hasar ile tepki ver.</summary>
    public void React(Vector3 point, Vector3 direction, float damage)
    {
        if (bones.Count == 0) Init();
        if (bones.Count == 0) return;
        if (direction.sqrMagnitude < 1e-6f) direction = -transform.forward;
        direction.Normalize();

        float s = strength * Mathf.Clamp(damage / Mathf.Max(1f, referenceDamage), 0.4f, maxStrengthMultiplier);

        HumanBodyBones hitBone = ClosestBone(point, out Zone zone);
        Vector3 up = transform.up;
        Vector3 center = hips != null ? hips.position : transform.position;
        Vector3 flatDir = Vector3.ProjectOnPlane(direction, up).normalized;
        if (flatDir.sqrMagnitude < 1e-4f) flatDir = -transform.forward;

        // Vuruş yönünden uzağa bükülme ekseni + yan vuruşta gövde dönmesi (twist)
        Vector3 bendAxis = Vector3.Cross(up, flatDir);
        Vector3 lateral = Vector3.ProjectOnPlane(point - center, up);
        float twist = Vector3.Dot(Vector3.Cross(lateral, flatDir), up); // + => sola döner
        Vector3 bodyAxis = (bendAxis + up * Mathf.Clamp(twist * 2.5f, -1f, 1f)).normalized;

        Vector3 right = transform.right;
        LastZone = zone;
        LastBone = hitBone;
        LastSide = Mathf.Sign(Vector3.Dot(point - center, right));
        LastDirection = direction;

        switch (zone)
        {
            case Zone.Head:
                Kick(HumanBodyBones.Head, bodyAxis, headImpulse * s);
                Kick(HumanBodyBones.Neck, bodyAxis, headImpulse * 0.45f * s);
                Kick(HumanBodyBones.UpperChest, bodyAxis, headImpulse * 0.15f * s);
                Kick(HumanBodyBones.Chest, bodyAxis, headImpulse * 0.1f * s);
                hipVelocity += flatDir * hipPushImpulse * 0.4f * s;
                break;

            case Zone.Torso:
                Kick(hitBone, bodyAxis, torsoImpulse * s);
                Kick(Parent(hitBone), bodyAxis, torsoImpulse * 0.5f * s);
                Kick(Child(hitBone), bodyAxis, torsoImpulse * 0.4f * s);
                Kick(HumanBodyBones.Head, bodyAxis, -torsoImpulse * 0.35f * s);   // kamçı: kafa geride kalır
                // kollar gövdenin tersine savrulur
                Kick(HumanBodyBones.LeftUpperArm, bendAxis, -armImpulse * 0.25f * s);
                Kick(HumanBodyBones.RightUpperArm, bendAxis, -armImpulse * 0.25f * s);
                hipVelocity += flatDir * hipPushImpulse * s;
                break;

            case Zone.LeftArm:
            case Zone.RightArm:
            {
                var bs = map.TryGetValue(hitBone, out var st) ? st : null;
                Vector3 lever = bs != null ? point - bs.t.position : Vector3.down;
                Vector3 axis = Vector3.Cross(lever, direction);
                if (axis.sqrMagnitude < 1e-5f) axis = bendAxis;
                axis.Normalize();
                Kick(hitBone, axis, armImpulse * s);
                bool left = zone == Zone.LeftArm;
                Kick(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, axis, armImpulse * 0.5f * s);
                Kick(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, axis, armImpulse * 0.3f * s);
                Kick(HumanBodyBones.Chest, bodyAxis, torsoImpulse * 0.35f * s);
                hipVelocity += flatDir * hipPushImpulse * 0.3f * s;
                break;
            }

            case Zone.LeftLeg:
            case Zone.RightLeg:
            {
                bool left = zone == Zone.LeftLeg;
                // Diz bükülmesi: uyluk öne, baldır geriye (karakterin sağ ekseni etrafında)
                Kick(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, right, -legImpulse * 0.6f * s);
                Kick(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, right, legImpulse * 1.1f * s);
                // Vurulan bacak vuruş yönünde savrulur
                Kick(hitBone, bendAxis, legImpulse * 0.4f * s);
                // Gövde öne eğilip vurulan tarafa düşer
                Kick(HumanBodyBones.Spine, right, torsoImpulse * 0.45f * s);
                Kick(HumanBodyBones.Chest, right, torsoImpulse * 0.3f * s);
                Kick(HumanBodyBones.Hips, transform.forward, (left ? 1f : -1f) * torsoImpulse * 0.3f * s);
                hipVelocity += -up * legHipDropImpulse * s + flatDir * hipPushImpulse * 0.3f * s;
                break;
            }
        }

        active = true;
        OnHit?.Invoke(zone, s);
    }

    void Kick(HumanBodyBones id, Vector3 axis, float degPerSec)
    {
        if (map.TryGetValue(id, out var b)) b.velocity += axis * degPerSec;
    }

    HumanBodyBones Parent(HumanBodyBones id)
    {
        switch (id)
        {
            case HumanBodyBones.Spine: return HumanBodyBones.Hips;
            case HumanBodyBones.Chest: return HumanBodyBones.Spine;
            case HumanBodyBones.UpperChest: return HumanBodyBones.Chest;
            case HumanBodyBones.Neck: return map.ContainsKey(HumanBodyBones.UpperChest) ? HumanBodyBones.UpperChest : HumanBodyBones.Chest;
            default: return HumanBodyBones.Spine;
        }
    }

    HumanBodyBones Child(HumanBodyBones id)
    {
        switch (id)
        {
            case HumanBodyBones.Hips: return HumanBodyBones.Spine;
            case HumanBodyBones.Spine: return HumanBodyBones.Chest;
            case HumanBodyBones.Chest: return map.ContainsKey(HumanBodyBones.UpperChest) ? HumanBodyBones.UpperChest : HumanBodyBones.Neck;
            default: return HumanBodyBones.Neck;
        }
    }

    HumanBodyBones ClosestBone(Vector3 p, out Zone zone)
    {
        float best = float.MaxValue;
        HumanBodyBones bestBone = HumanBodyBones.Chest;
        zone = Zone.Torso;
        foreach (var seg in Segments)
        {
            var ta = animator.GetBoneTransform(seg.a);
            var tb = animator.GetBoneTransform(seg.b);
            if (ta == null || tb == null) continue;
            Vector3 a = ta.position;
            Vector3 b = seg.endExtra > 0f ? a + transform.up * seg.endExtra : tb.position;
            float d = DistToSegment(p, a, b);
            if (d < best) { best = d; bestBone = seg.a; zone = seg.zone; }
        }
        // Gövde parçasında en yakın omur kemiğini seç
        if (zone == Zone.Torso && bestBone == HumanBodyBones.Chest && map.ContainsKey(HumanBodyBones.UpperChest))
        {
            var uc = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            var ch = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (Vector3.Distance(p, uc.position) < Vector3.Distance(p, ch.position)) bestBone = HumanBodyBones.UpperChest;
        }
        return bestBone;
    }

    static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float l2 = ab.sqrMagnitude;
        if (l2 < 1e-6f) return Vector3.Distance(p, a);
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / l2);
        return Vector3.Distance(p, a + ab * t);
    }

    // ================= Simülasyon =================
    void LateUpdate()
    {
        if (!active) return;
        if (animator == null || !animator.enabled)
        {
            // Animator kapalıyken (ölüm donması) kemikler sıfırlanmaz; ekleme yapma
            ResetState();
            return;
        }
        Tick(Time.deltaTime);
    }

    /// <summary>Yayları ilerletir ve ofsetleri kemiklere uygular (editör önizlemesinde de çağrılabilir).</summary>
    public void Tick(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        bool any = false;
        foreach (var b in bones)
        {
            Vector3 acc = -stiffness * b.angle - damping * b.velocity;
            b.velocity += acc * dt;
            b.angle += b.velocity * dt;
            float mag = b.angle.magnitude;
            if (mag > maxAngle) { b.angle *= maxAngle / mag; mag = maxAngle; }
            if (mag > 0.05f || b.velocity.sqrMagnitude > 1f)
            {
                any = true;
                b.t.rotation = Quaternion.AngleAxis(mag, b.angle / Mathf.Max(mag, 1e-4f)) * b.t.rotation;
            }
        }

        Vector3 hacc = -hipStiffness * hipOffset - hipDamping * hipVelocity;
        hipVelocity += hacc * dt;
        hipOffset += hipVelocity * dt;
        hipOffset = Vector3.ClampMagnitude(hipOffset, 0.25f);
        if (hips != null && (hipOffset.sqrMagnitude > 1e-6f || hipVelocity.sqrMagnitude > 1e-4f))
        {
            any = true;
            hips.position += hipOffset;
        }

        if (!any) active = false;
    }

    public void ResetState()
    {
        foreach (var b in bones) { b.angle = Vector3.zero; b.velocity = Vector3.zero; }
        hipOffset = hipVelocity = Vector3.zero;
        active = false;
    }
}
