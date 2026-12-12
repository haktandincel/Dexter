using UnityEngine;

/// <summary>
/// Prosedürel üst gövde geri tepmesi. Animator'dan sonra (LateUpdate) kemiklere ek dönüş uygular:
/// gövde geriye yaslanır, kollar ve bilekler yukarı seker, sonra yay gibi yerine döner.
/// PistolShooter.OnFire olayına bağlanır.
/// </summary>
[DefaultExecutionOrder(100)]
public class UpperBodyRecoil : MonoBehaviour
{
    public Animator animator;
    public PistolShooter shooter;
    public WeaponHolster holster;

    [Header("Açılar (derece, tepe noktasında)")]
    public float spine = 2f;
    public float chest = 2.5f;
    public float upperChest = 1.5f;
    public float head = -2f;          // eksi: kafa ters yöne, bakış sabit kalsın
    public float upperArm = 7f;
    public float foreArm = 5f;
    public float hand = 12f;
    [Tooltip("Her atışta küçük rastgele yana sapma (derece).")]
    public float randomTwist = 1.5f;

    [Header("Yay")]
    public float stiffness = 320f;
    public float damping = 24f;
    public float impulse = 42f;
    [Tooltip("Arka arkaya atışlarda birikebilecek en fazla tepme (1 = tek atış tepesi).")]
    public float maxAmount = 1.6f;

    Transform tSpine, tChest, tUpperChest, tHead, rUpper, rFore, rHand, lUpper, lFore, lHand;
    float amount, velocity, twist;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (shooter == null) shooter = GetComponent<PistolShooter>();
        if (holster == null) holster = GetComponent<WeaponHolster>();
        CacheBones();
    }

    void OnEnable() { if (shooter != null) shooter.OnFire += Kick; }
    void OnDisable() { if (shooter != null) shooter.OnFire -= Kick; }

    void CacheBones()
    {
        if (animator == null || !animator.isHuman) return;
        tSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
        tChest = animator.GetBoneTransform(HumanBodyBones.Chest);
        tUpperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        tHead = animator.GetBoneTransform(HumanBodyBones.Head);
        rUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rFore = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        lFore = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
    }

    public void Kick()
    {
        velocity += impulse * (shooter != null ? shooter.BodyRecoilScale : 1f);
        twist = Random.Range(-randomTwist, randomTwist);
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        // Yay-sönüm: x'' = -k x - c x'
        float accel = -stiffness * amount - damping * velocity;
        velocity += accel * dt;
        amount += velocity * dt;
        if (amount > maxAmount) { amount = maxAmount; velocity = Mathf.Min(velocity, 0f); }

        if (holster != null && !holster.InHand) return;
        if (Mathf.Abs(amount) < 0.0005f) return;
        ApplyPose(amount, twist);
    }

    /// <summary>Verilen tepme miktarını o anki poza uygular (editörde önizleme için de kullanılır).</summary>
    public void ApplyPose(float a, float twistDeg = 0f)
    {
        if (tSpine == null) CacheBones();
        Vector3 right = transform.right;
        Vector3 up = transform.up;

        // Eksi açı = sağ eksen etrafında "yukarı/geri" dönüş
        Rot(tSpine, right, -spine * a);
        Rot(tChest, right, -chest * a, up, twistDeg * a * 0.5f);
        Rot(tUpperChest, right, -upperChest * a, up, twistDeg * a * 0.5f);
        Rot(tHead, right, -head * a);
        Rot(rUpper, right, -upperArm * a);
        Rot(rFore, right, -foreArm * a);
        Rot(rHand, right, -hand * a);
        Rot(lUpper, right, -upperArm * a);
        Rot(lFore, right, -foreArm * a);
        Rot(lHand, right, -hand * a);
    }

    static void Rot(Transform t, Vector3 axis, float angle, Vector3 axis2 = default, float angle2 = 0f)
    {
        if (t == null) return;
        Quaternion q = Quaternion.AngleAxis(angle, axis);
        if (angle2 != 0f) q = Quaternion.AngleAxis(angle2, axis2) * q;
        t.rotation = q * t.rotation;
    }
}
