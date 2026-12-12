using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// GTA tarzı siper sistemi.
/// Q / RB: önündeki duvara yapış (alçak duvarda çömel, yüksekte ayakta).
/// Siperdeyken: sağ/sol ile duvar boyunca kay, kenarda dur.
/// Nişan: alçak siperde ayağa kalkıp üstten ateş, yüksek siperde kenardan eğilip ateş.
/// Çıkış: tekrar Q, geri yönde hareket, depar ya da zıplama.
/// </summary>
[DefaultExecutionOrder(-10)] // karakter kontrolcüsünden önce çalışıp override değerlerini yazar
public class CoverSystem : MonoBehaviour
{
    public TPSCharacterController character;
    public PlayerHealth health;

    [Header("Algılama")]
    [Tooltip("Duvara en fazla bu kadar uzakken siper alınabilir (karakter yüzeyinden).")]
    public float detectDistance = 1.0f;
    [Tooltip("Bu yükseklikte duvar varsa siper sayılır.")]
    public float lowProbeHeight = 0.6f;
    [Tooltip("Bu yükseklikte de duvar varsa yüksek siper (ayakta).")]
    public float highProbeHeight = 1.5f;
    public float maxSurfaceTilt = 25f;
    public LayerMask coverMask = ~0;

    [Header("Siperdeyken")]
    public float wallGap = 0.05f;
    [Tooltip("Alçak siperde (çömelerek) kayma hızı.")]
    public float moveSpeed = 2.2f;
    [Tooltip("Yüksek siperde (sırt duvarda, Cover Sneak animasyonu) kayma hızı. Animator'daki blend tree eşiğiyle aynı olmalı.")]
    public float highCoverMoveSpeed = 1.4f;
    [Tooltip("Duvar bitimine bu kadar kala durur.")]
    public float edgeStop = 0.25f;
    [Tooltip("Yüksek siperde nişan alınca kenardan ne kadar dışarı eğilir.")]
    public float peekDistance = 0.55f;
    [Tooltip("Yüksek siperde kenarı en fazla bu kadar uzakta arar; daha uzaksa eğilemez.")]
    public float peekSearchRange = 2.0f;
    [Tooltip("Kenara çıkma / geri dönme hızı.")]
    public float peekMoveSpeed = 4.5f;
    [Tooltip("Girdinin duvardan uzağa bakan kısmı bunu geçerse siperden çıkar.")]
    public float exitAwayThreshold = 0.7f;

    public bool InCover { get; private set; }
    public bool IsLowCover { get; private set; }
    public Vector3 WallNormal { get; private set; }

    CharacterController cc;
    Animator anim;
    static readonly int CoverHash = Animator.StringToHash("Cover");
    bool hasCoverParam;
    float sideSign = 1f;
    bool peeking;
    Vector3 peekTarget, coverAnchor;
    bool canEnter;
    Vector3 enterNormal;
    bool enterLow;
    readonly RaycastHit[] hits = new RaycastHit[8];

    void Awake()
    {
        if (character == null) character = GetComponent<TPSCharacterController>();
        if (health == null) health = GetComponent<PlayerHealth>();
        cc = GetComponent<CharacterController>();
        anim = GetComponentInChildren<Animator>();
        if (anim != null) foreach (var p in anim.parameters) if (p.nameHash == CoverHash) hasCoverParam = true;
    }

    /// <summary>Yüksek siperde dururken sırtı duvara dayalı poz (Animator "Cover" parametresi).</summary>
    void SetCoverPose(bool on)
    {
        if (hasCoverParam) anim.SetBool(CoverHash, on);
    }

    void OnDisable() { if (InCover) Exit(); }

    void Update()
    {
        if (character == null || cc == null) return;

        var kb = Keyboard.current;
        var gp = Gamepad.current;
        bool pressed = (kb != null && kb.qKey.wasPressedThisFrame) || (gp != null && gp.rightShoulder.wasPressedThisFrame);
        bool dead = health != null && health.IsDead;

        if (!InCover)
        {
            canEnter = !dead && character.enabled && character.IsGrounded
                       && Probe(transform.position, transform.forward, cc.radius + detectDistance, out _, out enterNormal, out enterLow);
            if (pressed && canEnter) Enter();
            return;
        }

        if (pressed || dead || !character.enabled || !character.IsGrounded || character.SprintHeld) { Exit(); return; }
        UpdateCover();
    }

    // ---------------- Algılama ----------------
    bool ValidCollider(Collider c)
    {
        if (c.transform.IsChildOf(transform)) return false;
        if (c.GetComponentInParent<ShootingTarget>() != null) return false; // düşmanlar siper değil
        if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) return false; // itilebilen objeler değil
        return true;
    }

    /// <summary>Verilen yönde, alçak yükseklikte dikey bir yüzey arar; varsa yüksek mi alçak mı belirler.</summary>
    bool Probe(Vector3 basePos, Vector3 dir, float maxDist, out Vector3 point, out Vector3 normal, out bool low)
    {
        point = default; normal = default; low = false;
        Vector3 origin = basePos + Vector3.up * lowProbeHeight;
        if (!Cast(origin, dir, maxDist, out RaycastHit hit)) return false;

        float tilt = Vector3.Angle(hit.normal, Vector3.ProjectOnPlane(hit.normal, Vector3.up));
        if (tilt > maxSurfaceTilt) return false;

        normal = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
        point = hit.point;

        Vector3 highOrigin = new Vector3(hit.point.x, basePos.y + highProbeHeight, hit.point.z) + normal * 0.3f;
        low = !Cast(highOrigin, -normal, 0.6f, out _);
        return true;
    }

    bool Cast(Vector3 origin, Vector3 dir, float dist, out RaycastHit best)
    {
        best = default;
        int n = Physics.RaycastNonAlloc(origin, dir.normalized, hits, dist, coverMask, QueryTriggerInteraction.Ignore);
        float bestD = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            if (!ValidCollider(hits[i].collider)) continue;
            if (hits[i].distance < bestD) { bestD = hits[i].distance; best = hits[i]; found = true; }
        }
        return found;
    }

    bool WallAt(Vector3 basePos, Vector3 normal)
    {
        return Cast(basePos + Vector3.up * lowProbeHeight, -normal, cc.radius + wallGap + 0.4f, out _);
    }

    // ---------------- Siper ----------------
    void Enter()
    {
        InCover = true;
        WallNormal = enterNormal;
        IsLowCover = enterLow;
        peeking = false;

        Vector3 tangent = Vector3.Cross(Vector3.up, WallNormal);
        // Başlangıçta kameranın sağına en yakın yöne bak
        var cam = Camera.main;
        Vector3 refRight = cam != null ? cam.transform.right : transform.right;
        sideSign = Vector3.Dot(refRight, tangent) >= 0f ? 1f : -1f;

        character.overrideMovement = true;
        character.overrideRotation = true;
        character.overrideVelocity = Vector3.zero;
        character.ForceCrouch = IsLowCover;
    }

    void Exit()
    {
        InCover = false;
        peeking = false;
        character.overrideMovement = false;
        character.overrideRotation = false;
        character.ForceCrouch = false;
        SetCoverPose(false);
    }

    void UpdateCover()
    {
        Vector3 pos = transform.position;

        // Duvarı yeniden bul (normal güncellenir, eğri yüzeylerde de çalışır)
        // Kenardan eğilirken karakter duvarın dışında: duvarı siper noktasından ara
        Vector3 probeBase = peeking ? coverAnchor : pos;
        if (!Probe(probeBase, -WallNormal, cc.radius + wallGap + 0.6f, out Vector3 wallPoint, out Vector3 n, out bool low))
        {
            Exit();
            return;
        }
        WallNormal = n;
        if (!peeking) IsLowCover = low;

        Vector3 tangent = Vector3.Cross(Vector3.up, WallNormal);
        Vector3 input = character.InputDirection;
        float along = Vector3.Dot(input, tangent);
        float away = Vector3.Dot(input, WallNormal);
        bool aiming = character.IsAiming;

        // Duvara yapışık kal
        Vector3 desired = wallPoint + WallNormal * (cc.radius + wallGap);
        Vector3 snap = Vector3.Project(desired - pos, WallNormal);
        snap.y = 0f;
        Vector3 snapVel = snap * 10f;

        if (!aiming && !peeking && away > exitAwayThreshold) { Exit(); return; }

        if (aiming || peeking) SetCoverPose(false);

        if (aiming)
        {
            if (IsLowCover)
            {
                character.ForceCrouch = false; // ayağa kalk, duvarın üstünden ateş et
                character.overrideVelocity = snapVel;
            }
            else
            {
                if (!peeking)
                {
                    coverAnchor = pos;
                    peeking = TryFindPeek(pos, tangent, out peekTarget);
                }
                Vector3 to = peekTarget - pos; to.y = 0f;
                character.overrideVelocity = peeking ? Vector3.ClampMagnitude(to * 10f, peekMoveSpeed) : snapVel;
            }
            return;
        }

        if (peeking)
        {
            // Nişan bitti: siper noktasına geri dön
            Vector3 back = coverAnchor - pos; back.y = 0f;
            if (back.magnitude > 0.05f)
            {
                character.overrideVelocity = Vector3.ClampMagnitude(back * 10f, peekMoveSpeed);
                return;
            }
            peeking = false;
        }

        character.ForceCrouch = IsLowCover;

        // Duvar boyunca kay
        float move = 0f;
        if (Mathf.Abs(along) > 0.2f)
        {
            float dirSign = Mathf.Sign(along);
            sideSign = dirSign;
            if (WallAt(pos + tangent * dirSign * (edgeStop + 0.1f), WallNormal))
                move = dirSign * Mathf.Min(1f, Mathf.Abs(along));
        }

        float speed = IsLowCover ? moveSpeed : highCoverMoveSpeed;
        character.overrideVelocity = tangent * move * speed + snapVel;

        // Yüksek siperde sırt hep duvarda (yanlara Cover Sneak ile kayar);
        // alçak siperde çömelerek gittiği yöne bakar
        SetCoverPose(!IsLowCover);
        Vector3 face = !IsLowCover ? WallNormal : tangent * sideSign;
        character.overrideYaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
    }

    bool TryFindPeek(Vector3 pos, Vector3 tangent, out Vector3 target)
    {
        target = pos;
        foreach (float s in new[] { sideSign, -sideSign })
        {
            for (float d = 0.2f; d <= peekSearchRange + 0.01f; d += 0.1f)
            {
                if (!WallAt(pos + tangent * s * d, WallNormal))
                {
                    Vector3 t = pos + tangent * s * (d - 0.1f + peekDistance);
                    // Çıkılacak yer boş mu?
                    if (!Cast(pos + Vector3.up * 1.0f, (t - pos), Vector3.Distance(pos, t) + cc.radius, out _))
                    {
                        target = t;
                        return true;
                    }
                    break;
                }
            }
        }
        return false;
    }

    void OnGUI()
    {
        if (!InCover && !canEnter) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = new Color(1f, 1f, 1f, 0.9f);
        string text = InCover ? "[Q] Siperden çık" : "[Q] Siper";
        GUI.Label(new Rect(0, Screen.height - 110, Screen.width, 30), text, style);
    }
}
