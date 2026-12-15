using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Humanoid karakter için çalışma anında ragdoll kurar (sahnede ayar gerekmez).
/// Canlıyken kemik gövdeleri kinematik ve collider'ları kapalıdır; animasyonu etkilemez.
/// Ölünce animasyon kapanır, kemikler fiziğe geçer ve vuruş yönünde itilir.
/// Ölü gövdeye ateş edilirse yine itilir.
/// ShootingTarget bunu otomatik kullanır.
/// </summary>
[DefaultExecutionOrder(-50)]
public class EnemyRagdoll : MonoBehaviour
{
    [Header("Kütle")]
    [Tooltip("Ragdoll'un toplam kütlesi (kg)")]
    public float totalMass = 65f;

    [Header("Vuruş itmesi")]
    [Tooltip("Hasar başına uygulanan itme (N·s). Tabanca 25 hasar ≈ 22 N·s")]
    public float impulsePerDamage = 0.9f;
    public float minImpulse = 12f;
    public float maxImpulse = 140f;
    [Tooltip("İtmeye eklenen yukarı bileşen oranı (gövde hafif kalkar)")]
    [Range(0f, 0.6f)] public float upwardBias = 0.15f;
    [Tooltip("İtmenin vurulan kemiğe uygulanan kısmı; kalanı kalçaya gider (gövde bütün olarak savrulur)")]
    [Range(0f, 1f)] public float localImpulseShare = 0.6f;
    [Tooltip("Ölü gövdeye sonradan gelen vuruşların itme çarpanı")]
    public float corpseImpulseScale = 0.5f;

    [Header("Fizik")]
    public float drag = 0.05f;
    public float angularDrag = 0.6f;
    [Tooltip("Hız sınırı; çok güçlü vuruşlarda gövdenin uçup gitmesini engeller")]
    public float maxSpeed = 9f;

    public bool IsActive { get; private set; }

    class Part
    {
        public HumanBodyBones bone;
        public Transform t;
        public Rigidbody rb;
        public Collider col;
        public readonly List<Collider> extra = new List<Collider>();
    }

    readonly List<Part> parts = new List<Part>();
    readonly HashSet<Collider> owned = new HashSet<Collider>();
    Animator animator;
    NavMeshAgent agent;
    Knockback knockback;
    HitReaction hitReaction;
    Vector3 lastRootPos;
    Vector3 rootVelocity;
    bool built;

    public bool Owns(Collider c) => owned.Contains(c);

    void Awake() => Build();

    void Build()
    {
        if (built) return;
        animator = GetComponentInChildren<Animator>();
        agent = GetComponent<NavMeshAgent>();
        hitReaction = GetComponent<HitReaction>();
        if (animator == null || !animator.isHuman) { enabled = false; return; }
        built = true;

        Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
        var hips = B(HumanBodyBones.Hips);
        var spine = B(HumanBodyBones.Spine);
        var chest = B(HumanBodyBones.Chest) ?? spine;
        var upperChest = B(HumanBodyBones.UpperChest);
        var neck = B(HumanBodyBones.Neck);
        var head = B(HumanBodyBones.Head);
        var lUL = B(HumanBodyBones.LeftUpperLeg); var rUL = B(HumanBodyBones.RightUpperLeg);
        var lLL = B(HumanBodyBones.LeftLowerLeg); var rLL = B(HumanBodyBones.RightLowerLeg);
        var lF = B(HumanBodyBones.LeftFoot); var rF = B(HumanBodyBones.RightFoot);
        var lUA = B(HumanBodyBones.LeftUpperArm); var rUA = B(HumanBodyBones.RightUpperArm);
        var lLA = B(HumanBodyBones.LeftLowerArm); var rLA = B(HumanBodyBones.RightLowerArm);
        var lH = B(HumanBodyBones.LeftHand); var rH = B(HumanBodyBones.RightHand);

        // Karakter ölçeği: kalça-ayak mesafesi (≈0.9 m'lik bacak için 1)
        float s = Mathf.Max(0.3f, (Vector3.Distance(lUL.position, lLL.position) + Vector3.Distance(lLL.position, lF.position)) / 0.9f);
        Vector3 fwd = transform.forward, right = transform.right, up = transform.up;
        Vector3 chestTop = neck != null ? neck.position : (upperChest != null ? upperChest.position : chest.position + up * 0.25f * s);

        // --- Gövde ---
        var pHips = AddPart(HumanBodyBones.Hips, hips, 0.18f, null);
        AddCapsule(pHips, hips.position - up * 0.03f * s, spine.position, 0.14f * s, true);

        Part pSpine = pHips;
        if (chest != spine)
        {
            pSpine = AddPart(HumanBodyBones.Spine, spine, 0.14f, pHips);
            AddCapsule(pSpine, spine.position, chest.position, 0.13f * s, true);
            Twist(pSpine, up, 15f, 25f, 15f);
        }
        var pChest = AddPart(HumanBodyBones.Chest, chest, 0.2f, pSpine);
        AddCapsule(pChest, chest.position, chestTop, 0.15f * s, true);
        Twist(pChest, up, 15f, 25f, 15f);

        var pHead = AddPart(HumanBodyBones.Head, head, 0.08f, pChest);
        var headSphere = head.gameObject.AddComponent<SphereCollider>();
        headSphere.radius = 0.11f * s / Mathf.Max(1e-4f, head.lossyScale.x);
        headSphere.center = head.InverseTransformPoint(head.position + up * 0.09f * s);
        SetPartCollider(pHead, headSphere);
        Twist(pHead, up, 30f, 35f, 30f);

        // --- Kollar ---
        foreach (var (ua, la, h, ub, lb) in new[] {
            (lUA, lLA, lH, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (rUA, rLA, rH, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm) })
        {
            var pUA = AddPart(ub, ua, 0.04f, pChest);
            AddCapsule(pUA, ua.position, la.position, 0.055f * s, false);
            Twist(pUA, (la.position - ua.position).normalized, 30f, 75f, 60f);

            var pLA = AddPart(lb, la, 0.03f, pUA);
            AddCapsule(pLA, la.position, h.position + (h.position - la.position).normalized * 0.08f * s, 0.045f * s, false);
            // Dirsek: önkol vücudun önüne doğru kıvrılır
            Hinge(pLA, (la.position - ua.position).normalized, fwd, 125f);
        }

        // --- Bacaklar ---
        foreach (var (ul, ll, f, ub, lb) in new[] {
            (lUL, lLL, lF, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (rUL, rLL, rF, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg) })
        {
            var pUL = AddPart(ub, ul, 0.12f, pHips);
            AddCapsule(pUL, ul.position, ll.position, 0.085f * s, false);
            Twist(pUL, (ll.position - ul.position).normalized, 15f, 60f, 35f);

            var pLL = AddPart(lb, ll, 0.07f, pUL);
            AddCapsule(pLL, ll.position, f.position, 0.065f * s, false);
            // Diz: baldır geriye doğru kıvrılır
            Hinge(pLL, (f.position - ll.position).normalized, -fwd, 130f);

            // Ayak: baldır gövdesine bağlı küçük kutu (yere gömülmesin)
            var foot = f.gameObject.AddComponent<BoxCollider>();
            Vector3 toe = f.position + fwd * 0.12f * s - up * 0.04f * s;
            foot.center = f.InverseTransformPoint(Vector3.Lerp(f.position, toe, 0.5f));
            float ls = Mathf.Max(1e-4f, f.lossyScale.x);
            foot.size = new Vector3(0.1f, 0.1f, 0.1f) * s / ls * 1.6f;
            pLL.extra.Add(foot);
            owned.Add(foot);
        }

        // Kütleleri toplam kütleye ölçekle
        float sum = 0f;
        foreach (var p in parts) sum += p.rb.mass;
        foreach (var p in parts) p.rb.mass *= totalMass / Mathf.Max(0.01f, sum);

        // Ragdoll parçaları kendi kafa/kök collider'larıyla çarpışmasın
        var selfCols = GetComponentsInChildren<Collider>(true);
        foreach (var a in owned)
            foreach (var b in selfCols)
                if (!owned.Contains(b)) Physics.IgnoreCollision(a, b, true);

        SetPhysics(false);
        lastRootPos = transform.position;
    }

    Part AddPart(HumanBodyBones bone, Transform t, float massShare, Part parent)
    {
        var rb = t.gameObject.GetComponent<Rigidbody>();
        if (rb == null) rb = t.gameObject.AddComponent<Rigidbody>();
        rb.mass = massShare * 100f;
        rb.linearDamping = drag;
        rb.angularDamping = angularDrag;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        rb.solverIterations = 12;
        rb.solverVelocityIterations = 4;
        rb.maxDepenetrationVelocity = 3f;
        var p = new Part { bone = bone, t = t, rb = rb };
        if (parent != null)
        {
            var j = t.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent.rb;
            j.enablePreprocessing = false;
            j.enableProjection = true;
            j.projectionDistance = 0.05f;
            j.projectionAngle = 10f;
        }
        parts.Add(p);
        return p;
    }

    void SetPartCollider(Part p, Collider c)
    {
        p.col = c;
        owned.Add(c);
    }

    // Kemikten 'to' noktasına uzanan kapsül (kemiğin yerel eksenine en yakın yöne hizalı)
    void AddCapsule(Part p, Vector3 from, Vector3 to, float radius, bool fat)
    {
        var t = p.t;
        var c = t.gameObject.AddComponent<CapsuleCollider>();
        Vector3 a = t.InverseTransformPoint(from), b = t.InverseTransformPoint(to);
        Vector3 d = b - a;
        float ls = Mathf.Max(1e-4f, t.lossyScale.x);
        int axis = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (Mathf.Abs(d.x) > Mathf.Abs(d.z) ? 0 : 2) : (Mathf.Abs(d.y) > Mathf.Abs(d.z) ? 1 : 2);
        c.direction = axis;
        c.center = (a + b) * 0.5f;
        c.radius = radius / ls;
        c.height = d.magnitude + (fat ? radius / ls : radius * 2f / ls);
        SetPartCollider(p, c);
    }

    // Serbest eklem: kemik ekseni etrafında burulma ± twist, iki yönde sallanma
    void Twist(Part p, Vector3 worldTwistAxis, float twist, float swing1, float swing2)
    {
        var j = p.t.GetComponent<CharacterJoint>();
        if (j == null) return;
        Vector3 swingAxis = Vector3.Cross(worldTwistAxis, transform.forward);
        if (swingAxis.sqrMagnitude < 1e-4f) swingAxis = transform.right;
        j.axis = p.t.InverseTransformDirection(worldTwistAxis).normalized;
        j.swingAxis = p.t.InverseTransformDirection(swingAxis.normalized).normalized;
        j.lowTwistLimit = new SoftJointLimit { limit = -twist };
        j.highTwistLimit = new SoftJointLimit { limit = twist };
        j.swing1Limit = new SoftJointLimit { limit = swing1 };
        j.swing2Limit = new SoftJointLimit { limit = swing2 };
    }

    // Menteşe eklem (diz/dirsek): segment 'bendToward' yönüne doğru en fazla maxBend derece kıvrılır
    void Hinge(Part p, Vector3 segmentDir, Vector3 bendToward, float maxBend)
    {
        var j = p.t.GetComponent<CharacterJoint>();
        if (j == null) return;
        Vector3 axis = Vector3.Cross(segmentDir, bendToward);
        if (axis.sqrMagnitude < 1e-4f) axis = transform.right;
        axis.Normalize();
        j.axis = p.t.InverseTransformDirection(axis).normalized;
        j.swingAxis = p.t.InverseTransformDirection(segmentDir).normalized;
        // CharacterJoint'te eksen etrafındaki pozitif dönüş negatif burulma açısı sayılır
        j.lowTwistLimit = new SoftJointLimit { limit = -maxBend };
        j.highTwistLimit = new SoftJointLimit { limit = 3f };
        j.swing1Limit = new SoftJointLimit { limit = 6f };
        j.swing2Limit = new SoftJointLimit { limit = 6f };
    }

    void SetPhysics(bool on)
    {
        foreach (var p in parts)
        {
            // Koparılmış (ölçeği sıfırlanmış) uzuvların collider'ı kapalı kalsın
            bool alive = p.t.lossyScale.sqrMagnitude > 1e-6f;
            p.rb.isKinematic = !on;
            p.rb.interpolation = on ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            if (p.col != null) p.col.enabled = on && alive;
            foreach (var c in p.extra) c.enabled = on && alive;
        }
    }

    void FixedUpdate()
    {
        if (!IsActive)
        {
            float dt = Time.fixedDeltaTime;
            Vector3 v = (transform.position - lastRootPos) / Mathf.Max(1e-4f, dt);
            rootVelocity = Vector3.Lerp(rootVelocity, v, 0.5f);
            lastRootPos = transform.position;
            return;
        }
        foreach (var p in parts)
            if (p.rb.linearVelocity.sqrMagnitude > maxSpeed * maxSpeed)
                p.rb.linearVelocity = p.rb.linearVelocity.normalized * maxSpeed;
    }

    /// <summary>Ragdoll'a geç ve vuruş noktasından it.</summary>
    public void Activate(Vector3 hitPoint, Vector3 hitDirection, float damage)
    {
        if (!built) Build();
        if (!built || IsActive) return;
        IsActive = true;

        if (knockback == null) knockback = GetComponent<Knockback>();
        if (knockback != null) knockback.enabled = false;
        if (agent != null && agent.enabled)
        {
            if (agent.isOnNavMesh) agent.isStopped = true;
            agent.enabled = false;
        }
        if (hitReaction != null) hitReaction.enabled = false;
        animator.enabled = false;

        SetPhysics(true);
        // Oyuncu gövdeye takılmasın / üstüne çıkmasın
        var player = FindAnyObjectByType<PlayerHealth>();
        var cc = player != null ? player.GetComponent<CharacterController>() : null;
        if (cc != null) foreach (var c in owned) Physics.IgnoreCollision(c, cc, true);
        Vector3 carry = rootVelocity; carry.y = Mathf.Max(0f, carry.y);
        foreach (var p in parts)
        {
            p.rb.linearVelocity = carry;
            p.rb.angularVelocity = Vector3.zero;
        }
        Push(hitPoint, hitDirection, damage, 1f);
    }

    /// <summary>Ölü gövdeye gelen vuruş.</summary>
    public void Hit(Vector3 hitPoint, Vector3 hitDirection, float damage)
    {
        if (IsActive) Push(hitPoint, hitDirection, damage, corpseImpulseScale);
    }

    /// <summary>Ek itme (silaha özel güç). Ragdoll aktif değilse bir şey yapmaz.</summary>
    public void AddImpulse(Vector3 hitPoint, Vector3 hitDirection, float damage)
    {
        if (IsActive) Push(hitPoint, hitDirection, damage, 1f);
    }

    void Push(Vector3 point, Vector3 dir, float damage, float scale)
    {
        if (dir.sqrMagnitude < 1e-6f) dir = -transform.forward;
        dir.Normalize();
        dir = (dir + Vector3.up * upwardBias).normalized;
        float mag = Mathf.Clamp(damage * impulsePerDamage, minImpulse, maxImpulse) * scale;

        Part best = null; float bestD = float.MaxValue;
        foreach (var p in parts)
        {
            if (p.col == null || !p.col.enabled) continue;
            float d = (p.col.ClosestPoint(point) - point).sqrMagnitude;
            if (d < bestD) { bestD = d; best = p; }
        }
        if (best == null) best = parts[0];
        best.rb.AddForceAtPosition(dir * mag * localImpulseShare, point, ForceMode.Impulse);
        parts[0].rb.AddForce(dir * mag * (1f - localImpulseShare), ForceMode.Impulse);
    }

    /// <summary>Animasyona geri dön (yeniden doğma).</summary>
    public void Deactivate()
    {
        if (!IsActive) return;
        IsActive = false;
        foreach (var p in parts) { p.rb.linearVelocity = Vector3.zero; p.rb.angularVelocity = Vector3.zero; }
        SetPhysics(false);
        animator.enabled = true;
        animator.Rebind();
        animator.Update(0f);
        if (hitReaction != null) hitReaction.enabled = true;
        if (knockback != null) knockback.enabled = true;
        lastRootPos = transform.position;
        rootVelocity = Vector3.zero;
    }

    /// <summary>Ölü gövdenin kalça konumu (kamera, ganimet vb. için).</summary>
    public Vector3 BodyPosition => parts.Count > 0 ? parts[0].t.position : transform.position;
}
