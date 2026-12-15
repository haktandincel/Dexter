using System.Collections;
using UnityEngine;

/// <summary>
/// Test hedefi: vurulunca kırmızı yanıp söner, canı bitince kaybolur ve bir süre sonra geri gelir.
/// </summary>
public class ShootingTarget : MonoBehaviour, IDamageable
{
    public float maxHealth = 100f;
    public float respawnTime = 2f;
    public Color hitColor = new Color(1f, 0.25f, 0.2f);
    [Tooltip("Rigidbody yoksa ölünce vurulduğu yöne devrilir (karakterler için).")]
    public bool fallOverOnDeath = true;
    public float fallDuration = 0.35f;
    [Tooltip("Ölümcül vuruşta, poz donmadan önce vuruş tepkisinin oynayacağı süre.")]
    public float deathReactTime = 0.14f;
    [Tooltip("Yan taraftan gelen ölümcül vuruşta düşerken en fazla bu kadar döner.")]
    public float deathTwist = 35f;
    [Tooltip("Humanoid karakterlerde ölünce ragdoll'a geç (EnemyRagdoll otomatik eklenir).")]
    public bool useRagdoll = true;
    [Tooltip("Ragdoll gövdesinin yerde kalma süresi (sn), sonra yeniden doğar.")]
    public float corpseTime = 5f;

    public float Health { get; private set; }

    public enum KillType { Normal, Headshot, Takedown }
    /// <summary>Bir hedef öldüğünde tetiklenir (kill sayacı vb.).</summary>
    public static event System.Action<ShootingTarget, KillType> OnKilled;
    bool takedownPending;
    /// <summary>İnfaz sistemi öldürmeden önce çağırır: ölüm "infaz" sayılır.</summary>
    public void MarkTakedown() => takedownPending = true;

    void ReportKill(KillType normalType)
    {
        var t = takedownPending ? KillType.Takedown : normalType;
        takedownPending = false;
        OnKilled?.Invoke(this, t);
    }
    public bool IsDead => Health <= 0f;

    Renderer[] renderers;
    Collider[] colliders;
    MaterialPropertyBlock mpb;
    Vector3 startPos;
    Quaternion startRot;
    Rigidbody rb;
    float flash;
    Animator animator;
    Vector3 lastHitDir = Vector3.forward;
    HitReaction reaction;
    EnemyAI ai;
    Dismemberment dismember;
    EnemyRagdoll ragdoll;
    Vector3 lastHitPoint;
    float lastDamage;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>();
        rb = GetComponent<Rigidbody>();
        animator = GetComponentInChildren<Animator>();
        ragdoll = GetComponent<EnemyRagdoll>();
        if (ragdoll == null && useRagdoll && rb == null && animator != null && animator.isHuman)
            ragdoll = gameObject.AddComponent<EnemyRagdoll>();
        if (ragdoll != null && !ragdoll.enabled) ragdoll = null;
        // Ragdoll collider'ları canlıyken kapalı kalır; onları ShootingTarget yönetmez
        var cols = new System.Collections.Generic.List<Collider>();
        foreach (var c in GetComponentsInChildren<Collider>())
            if (ragdoll == null || !ragdoll.Owns(c)) cols.Add(c);
        colliders = cols.ToArray();
        reaction = GetComponent<HitReaction>();
        ai = GetComponent<EnemyAI>();
        dismember = GetComponent<Dismemberment>();
        mpb = new MaterialPropertyBlock();
        startPos = transform.position;
        startRot = transform.rotation;
        Health = maxHealth;
    }

    public void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (Health <= 0f)
        {
            // Ölü gövdeye vuruş: ragdoll'u it
            if (ragdoll != null) ragdoll.Hit(hitPoint, hitDirection, amount);
            return;
        }
        Health -= amount;
        lastHitDir = hitDirection;
        lastHitPoint = hitPoint;
        lastDamage = amount;
        flash = 1f;
        bool fatal = Health <= 0f;
        if (reaction != null) reaction.React(hitPoint, hitDirection, fatal ? amount * 1.6f : amount);
        if (dismember != null && reaction != null) dismember.TrySever(reaction.LastBone, hitDirection, amount, fatal);
        if (!fatal && ai != null && reaction != null) ai.Flinch(reaction.LastZone, amount);
        if (Health <= 0f)
        {
            bool head = reaction != null && reaction.LastZone == HitReaction.Zone.Head;
            ReportKill(head ? KillType.Headshot : KillType.Normal);
            StartCoroutine(DieAndRespawn());
        }
    }

    /// <summary>Hasar tepkisi/uzuv koparma olmadan öldürür (infaz sonrası). Ragdoll hafifçe 'dir' yönünde bırakılır.</summary>
    public void Kill(Vector3 direction)
    {
        if (Health <= 0f) return;
        Health = 0f;
        lastHitDir = direction;
        lastHitPoint = transform.position + Vector3.up * 0.3f;
        lastDamage = 0f;
        ReportKill(KillType.Normal);
        StartCoroutine(DieAndRespawn());
    }

    void Update()
    {
        if (flash <= 0f) return;
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 6f);
        foreach (var r in renderers)
        {
            r.GetPropertyBlock(mpb);
            Color baseCol = r.sharedMaterial != null && r.sharedMaterial.HasProperty(BaseColorId) ? r.sharedMaterial.GetColor(BaseColorId) : Color.white;
            Color c = Color.Lerp(baseCol, hitColor, flash);
            mpb.SetColor(BaseColorId, c);
            mpb.SetColor(ColorId, c);
            r.SetPropertyBlock(mpb);
        }
    }

    IEnumerator DieAndRespawn()
    {
        if (ragdoll != null)
        {
            foreach (var c in colliders) c.enabled = false;
            ragdoll.Activate(lastHitPoint, lastHitDir, lastDamage);
            yield return new WaitForSeconds(corpseTime);
            transform.SetPositionAndRotation(startPos, startRot);
            Health = maxHealth;
            if (dismember != null) dismember.Restore();
            ragdoll.Deactivate();
            foreach (var c in colliders) c.enabled = true;
            yield break;
        }

        if (rb == null && fallOverOnDeath)
        {
            foreach (var c in colliders) c.enabled = false;
            // Vuruş tepkisi kısa süre oynasın, sonra poz donsun
            if (reaction != null && deathReactTime > 0f) yield return new WaitForSeconds(deathReactTime);
            if (animator != null) animator.enabled = false; // pozu dondur
            Vector3 flat = Vector3.ProjectOnPlane(lastHitDir, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = -transform.forward;
            flat.Normalize();

            // Vurulan bölgeye göre düşüş: bacaktan vurulan dizleri üstüne öne çöker,
            // kafa/gövdeden vurulan vuruş yönünde geriye devrilir; yandan vuruşta döner.
            float twist = 0f;
            if (reaction != null)
            {
                var z = reaction.LastZone;
                if (z == HitReaction.Zone.LeftLeg || z == HitReaction.Zone.RightLeg)
                    flat = Vector3.Slerp(-flat, transform.forward, 0.3f).normalized;
                twist = -reaction.LastSide * deathTwist * Mathf.Abs(Vector3.Dot(flat, transform.right));
            }
            Vector3 axis = Vector3.Cross(Vector3.up, flat);
            Quaternion from = transform.rotation;
            Quaternion to = Quaternion.AngleAxis(90f, axis) * Quaternion.AngleAxis(twist, Vector3.up) * from;
            float t = 0f;
            while (t < 1f)
            {
                t += Time.deltaTime / fallDuration;
                float e = t * t; // yerçekimi gibi hızlanarak
                transform.rotation = Quaternion.Slerp(from, to, Mathf.Clamp01(e));
                yield return null;
            }
            yield return new WaitForSeconds(respawnTime);
            transform.SetPositionAndRotation(startPos, startRot);
            Health = maxHealth;
            if (dismember != null) dismember.Restore();
            if (animator != null) animator.enabled = true;
            foreach (var c in colliders) c.enabled = true;
            yield break;
        }

        SetActive(false);
        yield return new WaitForSeconds(respawnTime);
        transform.SetPositionAndRotation(startPos, startRot);
        if (rb != null && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        Health = maxHealth;
        SetActive(true);
    }

    void SetActive(bool on)
    {
        foreach (var r in renderers) r.enabled = on;
        foreach (var c in colliders) c.enabled = on;
        if (rb != null) rb.isKinematic = !on;
    }
}
