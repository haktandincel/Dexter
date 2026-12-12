using UnityEngine;

/// <summary>
/// İki elli silahlarda sol eli silahın ön kabzasına (WeaponData.leftHandGrip) kilitler.
/// Basit iki kemikli IK; nişan, geri tepme ve vuruş tepkilerinden SONRA çalışır,
/// böylece silah tepse de el pompadan kopmaz.
/// </summary>
[DefaultExecutionOrder(130)]
public class LeftHandIK : MonoBehaviour
{
    public Animator animator;
    public WeaponHolster holster;
    [Range(0f, 1f)] public float maxWeight = 1f;
    [Tooltip("Elin rotasyonunu da kabzaya hizala (kapalıysa animasyondaki el açısı korunur).")]
    public bool matchRotation = true;
    [Tooltip("Kabza noktasına göre elin ek rotasyonu (derece).")]
    public Vector3 handRotationOffset = Vector3.zero;

    Transform upper, lower, hand;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (holster == null) holster = GetComponent<WeaponHolster>();
        if (animator != null && animator.isHuman)
        {
            upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        }
    }

    void LateUpdate()
    {
        if (holster == null || upper == null) return;
        var w = holster.Current;
        if (w == null || w.leftHandGrip == null || !holster.InHand) return;
        float weight = holster.LeftHandIKWeight * maxWeight;
        if (weight <= 0.001f) return;
        Solve(w.leftHandGrip, weight);
    }

    /// <summary>Sol eli hedefe taşır (editör önizlemesinde de çağrılabilir).</summary>
    public void Solve(Transform target, float weight)
    {
        if (upper == null) Awake();
        if (upper == null || target == null) return;

        Quaternion upperOrig = upper.rotation, lowerOrig = lower.rotation, handOrig = hand.rotation;

        Vector3 a = upper.position, b = lower.position, c = hand.position, t = target.position;
        float lab = Vector3.Distance(a, b), lbc = Vector3.Distance(b, c);
        float lat = Mathf.Clamp(Vector3.Distance(a, t), 0.01f, lab + lbc - 0.001f);

        // Dirsek iç açısı (kosinüs teoremi)
        float desired = Mathf.Acos(Mathf.Clamp((lab * lab + lbc * lbc - lat * lat) / (2f * lab * lbc), -1f, 1f)) * Mathf.Rad2Deg;
        float current = Vector3.Angle(a - b, c - b);
        Vector3 n = Vector3.Cross(c - b, a - b);
        if (n.sqrMagnitude < 1e-8f) n = -upper.right; // tam düz kolda varsayılan bükülme düzlemi
        lower.rotation = Quaternion.AngleAxis(current - desired, n.normalized) * lower.rotation;

        // Omuzdan hedefe çevir
        Vector3 cNew = hand.position;
        upper.rotation = Quaternion.FromToRotation(cNew - a, t - a) * upper.rotation;

        if (matchRotation) hand.rotation = target.rotation * Quaternion.Euler(handRotationOffset);
        else hand.rotation = handOrig;

        if (weight < 0.999f)
        {
            upper.rotation = Quaternion.Slerp(upperOrig, upper.rotation, weight);
            lower.rotation = Quaternion.Slerp(lowerOrig, lower.rotation, weight);
            hand.rotation = Quaternion.Slerp(handOrig, hand.rotation, weight);
        }
    }
}
