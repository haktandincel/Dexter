using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// Yakın dövüş tekmesi: F / gamepad Y (North).
/// Yerdeyken, nişan almıyorken, siperde ve çömelik değilken çalışır.
/// Yakındaki düşmana otomatik döner, vuruş anında sağ ayak çevresinde hasar verir ve geri iter.
/// </summary>
[DefaultExecutionOrder(-5)]
public class MeleeKick : MonoBehaviour
{
    [Header("Referanslar")]
    public Animator animator;

    [Header("Zamanlama (animasyon hızına göre gerçek saniye)")]
    public float animSpeed = 1.2f;
    [Tooltip("Klip süresi (kırpılmış), saniye.")]
    public float clipLength = 1.333f;
    [Tooltip("Vuruş penceresi, klip içinde saniye (hız uygulanmadan).")]
    public Vector2 hitWindow = new Vector2(0.37f, 0.63f);
    [Tooltip("Tekme bittikten sonra tekrar atabilmek için bekleme.")]
    public float cooldown = 0.15f;

    [Header("Vuruş")]
    public float damage = 40f;
    public float hitRadius = 0.45f;
    [Tooltip("Ayak kemiği bulunamazsa kullanılan nokta (karakter yerel uzayı).")]
    public Vector3 fallbackHitOffset = new Vector3(0f, 1.1f, 0.9f);
    public float knockbackDistance = 1.2f;
    public float knockbackTime = 0.25f;
    public LayerMask hitMask = ~0;

    [Header("Hedefe dönme")]
    public float autoTargetRange = 2.8f;
    public float autoTargetAngle = 70f;

    public bool IsKicking { get; private set; }

    static readonly int KickHash = Animator.StringToHash("Kick");

    TPSCharacterController character;
    CoverSystem cover;
    PlayerHealth health;
    Transform foot;
    Camera cam;
    float kickStart, nextKickTime;
    readonly HashSet<IDamageable> hitThisKick = new HashSet<IDamageable>();
    readonly Collider[] overlap = new Collider[16];
    bool hasKickParam;

    /// <summary>Test aracı için: bir sonraki karede tekme iste.</summary>
    public void RequestKick() => requested = true;
    bool requested;

    void Awake()
    {
        character = GetComponent<TPSCharacterController>();
        cover = GetComponent<CoverSystem>();
        health = GetComponent<PlayerHealth>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman) foot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        cam = Camera.main;
        if (animator != null)
            foreach (var p in animator.parameters)
                if (p.nameHash == KickHash) hasKickParam = true;
    }

    void Update()
    {
        var kb = Keyboard.current;
        var gp = Gamepad.current;
        bool pressed = requested
                       || (kb != null && kb.fKey.wasPressedThisFrame)
                       || (gp != null && gp.buttonNorth.wasPressedThisFrame);
        requested = false;

        if (IsKicking) { UpdateKick(); return; }
        if (pressed && CanKick()) StartKick();
    }

    bool CanKick()
    {
        if (Time.time < nextKickTime || character == null || !hasKickParam) return false;
        if (!character.IsGrounded || character.IsAiming || character.IsCrouching) return false;
        if (cover != null && cover.InCover) return false;
        if (character.overrideMovement) return false; // başka bir sistem kontrolü almış
        if (health != null && !health.enabled) return false;
        return true;
    }

    void StartKick()
    {
        IsKicking = true;
        kickStart = Time.time;
        hitThisKick.Clear();

        character.overrideMovement = true;
        character.overrideVelocity = Vector3.zero;
        character.overrideRotation = true;
        character.overrideYaw = PickYaw();
        character.blockJump = true;

        animator.SetTrigger(KickHash);
    }

    void UpdateKick()
    {
        float t = (Time.time - kickStart) * animSpeed; // klip zamanı
        character.overrideVelocity = Vector3.zero;

        if (t >= hitWindow.x && t <= hitWindow.y) DoHits();

        // Ölüm vb. ile iptal
        bool cancelled = health != null && !health.enabled;
        if (t >= clipLength * 0.88f || cancelled) EndKick();
    }

    void EndKick()
    {
        IsKicking = false;
        character.overrideMovement = false;
        character.overrideRotation = false;
        character.blockJump = false;
        nextKickTime = Time.time + cooldown;
    }

    void OnDisable()
    {
        if (IsKicking) EndKick();
    }

    float PickYaw()
    {
        Vector3 fwd = cam != null ? cam.transform.forward : transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = transform.forward;
        fwd.Normalize();

        // Yakındaki canlı düşmana kilitlen
        float best = float.MaxValue;
        Vector3 bestDir = fwd;
        foreach (var target in FindObjectsByType<ShootingTarget>())
        {
            if (target.IsDead) continue;
            Vector3 d = target.transform.position - transform.position; d.y = 0f;
            float dist = d.magnitude;
            if (dist > autoTargetRange || dist < 0.01f) continue;
            if (Vector3.Angle(fwd, d) > autoTargetAngle) continue;
            if (dist < best) { best = dist; bestDir = d / dist; }
        }
        return Mathf.Atan2(bestDir.x, bestDir.z) * Mathf.Rad2Deg;
    }

    void DoHits()
    {
        Vector3 center = foot != null ? foot.position : transform.TransformPoint(fallbackHitOffset);
        int n = Physics.OverlapSphereNonAlloc(center, hitRadius, overlap, hitMask, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            var col = overlap[i];
            if (col.transform.IsChildOf(transform)) continue;
            var dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null || hitThisKick.Contains(dmg)) continue;
            hitThisKick.Add(dmg);

            var zone = col.GetComponent<HitZone>();
            float amount = damage * (zone != null ? zone.damageMultiplier : 1f);
            Vector3 dir = ((Component)dmg).transform.position - transform.position; dir.y = 0f;
            dir = dir.sqrMagnitude > 0.001f ? dir.normalized : transform.forward;
            dmg.TakeDamage(amount, col.ClosestPoint(center), dir);

            var agent = ((Component)dmg).GetComponentInParent<NavMeshAgent>();
            if (agent != null && agent.enabled && agent.isOnNavMesh) StartCoroutine(Knockback(agent, dir));
        }
    }

    IEnumerator Knockback(NavMeshAgent agent, Vector3 dir)
    {
        float moved = 0f;
        while (moved < knockbackDistance && agent != null && agent.enabled && agent.isOnNavMesh)
        {
            float step = knockbackDistance / knockbackTime * Time.deltaTime;
            agent.Move(dir * step);
            moved += step;
            yield return null;
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Vector3 c = foot != null ? foot.position : transform.TransformPoint(fallbackHitOffset);
        Gizmos.DrawWireSphere(c, hitRadius);
    }
}
