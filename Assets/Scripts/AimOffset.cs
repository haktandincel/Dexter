using UnityEngine;

/// <summary>
/// Prosedürel aim offset: nişan alırken gövdeyi (bel, göğüs, üst göğüs) döndürerek
/// silahın namlusunu crosshair'in gösterdiği noktaya çevirir.
/// Animator'dan sonra, UpperBodyRecoil'dan önce çalışır.
///
/// Silah eldeyken açıyı ölçer ve hatırlar. Nişan bırakılınca (silah kılıfa geçince) artık
/// ölçmez; hatırlanan açıyı yumuşakça sıfıra indirir. Böylece kılıftaki silahın yönü
/// gövdeyi bükmez.
/// </summary>
[DefaultExecutionOrder(90)]
public class AimOffset : MonoBehaviour
{
    public Animator animator;
    public TPSCamera cam;
    public TPSCharacterController character;
    public WeaponHolster holster;
    [Tooltip("Namlu ucu (silahın ileri yönü bunun forward'ı).")]
    public Transform muzzle;

    [Header("Dağılım (toplam 1 olmalı)")]
    [Range(0f, 1f)] public float spineShare = 0.3f;
    [Range(0f, 1f)] public float chestShare = 0.35f;
    [Range(0f, 1f)] public float upperChestShare = 0.35f;

    [Header("Sınırlar")]
    public float maxPitch = 70f;
    public float maxYaw = 45f;
    [Tooltip("Hedef namluya bundan yakınsa düzeltme yapılmaz (silahın içine bakmasın).")]
    public float minTargetDistance = 1.5f;
    public float range = 200f;
    public LayerMask aimMask = ~0;

    [Header("Yumuşatma")]
    public float blendInSpeed = 8f;
    public float blendOutSpeed = 6f;
    [Tooltip("Tam ağırlıkta her karede kaç düzeltme turu (2 genelde yeterli).")]
    public int iterations = 2;

    Transform tSpine, tChest, tUpperChest;
    float weight;
    float lastPitch, lastYaw; // silah eldeyken bulunan son tam açılar

    public float Weight => weight;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (character == null) character = GetComponent<TPSCharacterController>();
        if (holster == null) holster = GetComponent<WeaponHolster>();
        if (cam == null && Camera.main != null) cam = Camera.main.GetComponent<TPSCamera>();
        CacheBones();
    }

    void CacheBones()
    {
        if (animator == null || !animator.isHuman) return;
        tSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
        tChest = animator.GetBoneTransform(HumanBodyBones.Chest);
        tUpperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
    }

    void LateUpdate()
    {
        bool gunInHand = holster != null ? holster.ReadyToFire : (character != null && character.IsAiming);
        bool aiming = gunInHand && (character == null || character.IsAiming);

        float speed = aiming ? blendInSpeed : blendOutSpeed;
        weight = Mathf.MoveTowards(weight, aiming ? 1f : 0f, speed * Time.deltaTime);
        if (weight <= 0.001f) return;

        if (aiming && cam != null && muzzle != null)
        {
            Vector3 target = cam.GetAimPoint(range, aimMask);
            if (weight >= 0.999f)
            {
                // Tam ağırlık: ölç + uygula, birkaç turla hassaslaştır
                Solve(target, 1f);
                return;
            }
            // Giriş sırasında: tek ölçüm, ağırlıkla ölçeklenmiş uygula
            if (Measure(target, out float p, out float y)) { lastPitch = p; lastYaw = y; }
        }

        // Giriş ya da çıkış: hatırlanan açıyı ağırlıkla uygula (çıkışta ölçüm YOK)
        Apply(lastPitch * weight, lastYaw * weight);
    }

    /// <summary>Namlunun hedefe bakması için gereken pitch/yaw farkını hesaplar (uygulamaz).</summary>
    bool Measure(Vector3 target, out float pitch, out float yaw)
    {
        pitch = yaw = 0f;
        Vector3 gunFwd = muzzle.forward;
        Vector3 toTarget = target - muzzle.position;
        if (toTarget.magnitude < minTargetDistance) return false;

        Vector3 flatGun = Vector3.ProjectOnPlane(gunFwd, Vector3.up);
        Vector3 flatTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        if (flatGun.sqrMagnitude < 1e-6f || flatTarget.sqrMagnitude < 1e-6f) return false;

        yaw = Vector3.SignedAngle(flatGun, flatTarget, Vector3.up);
        float elevGun = Mathf.Asin(Mathf.Clamp(gunFwd.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        float elevTarget = Mathf.Asin(Mathf.Clamp(toTarget.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        pitch = elevGun - elevTarget; // + = aşağı çevir

        pitch = Mathf.Clamp(pitch, -maxPitch, maxPitch);
        yaw = Mathf.Clamp(yaw, -maxYaw, maxYaw);
        return true;
    }

    /// <summary>Gövdeyi, namlu hedefe bakacak şekilde döndürür ve bulunan açıyı hatırlar.</summary>
    public void Solve(Vector3 target, float w)
    {
        if (tSpine == null) CacheBones();
        if (muzzle == null) return;

        float totalPitch = 0f, totalYaw = 0f;
        for (int i = 0; i < Mathf.Max(1, iterations); i++)
        {
            if (!Measure(target, out float pitch, out float yaw)) break;

            float newPitch = Mathf.Clamp(totalPitch + pitch, -maxPitch, maxPitch);
            float newYaw = Mathf.Clamp(totalYaw + yaw, -maxYaw, maxYaw);
            pitch = newPitch - totalPitch; yaw = newYaw - totalYaw;
            totalPitch = newPitch; totalYaw = newYaw;

            Apply(pitch * w, yaw * w);
        }
        lastPitch = totalPitch;
        lastYaw = totalYaw;
    }

    void Apply(float pitch, float yaw)
    {
        if (tSpine == null) CacheBones();
        Vector3 right = transform.right;
        Rot(tSpine, yaw * spineShare, pitch * spineShare, right);
        Rot(tChest, yaw * chestShare, pitch * chestShare, right);
        Rot(tUpperChest, yaw * upperChestShare, pitch * upperChestShare, right);
    }

    static void Rot(Transform t, float yaw, float pitch, Vector3 right)
    {
        if (t == null) return;
        t.rotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, right) * t.rotation;
    }
}
