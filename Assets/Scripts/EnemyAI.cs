using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Düşman yapay zekası (siperli).
/// Bekle -> (siper varsa) Sipere koş -> Saklan <-> Çık ve ateş et
///        -> (siper yoksa) Kovala -> Açıkta ateş et
/// - Oyuncuyu görüş açısı + mesafe + engelsiz görüş hattıyla algılar; vurulunca da uyanır.
/// - Siper, oyuncunun göremeyeceği ama ateş menzilinde kalan en uygun nokta olarak seçilir.
/// - Oyuncu yandan dolanıp siperi işe yaramaz hale getirirse ya da çok uzaklaşırsa yeni siper arar.
/// Ölüm/yeniden doğma ShootingTarget'ta; bu script o sırada kendini durdurur.
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyAI : MonoBehaviour
{
    public enum State { Idle, Chase, Attack, MoveToCover, Hide, Peek, Downed, Dead }

    [Header("Referanslar")]
    public Transform player;
    public PlayerHealth playerHealth;
    public Transform muzzle;

    [Header("Algı")]
    public float detectRange = 25f;
    [Tooltip("Takipteyken oyuncuyu bu mesafeden sonra bırakır.")]
    public float loseRange = 40f;
    public float fieldOfView = 140f;
    public float eyeHeight = 1.6f;
    public LayerMask sightMask = ~0;

    [Header("Hareket")]
    public float runSpeed = 4.5f;
    [Tooltip("Bu mesafede ve görüyorsa durup ateş eder.")]
    public float attackRange = 14f;

    [Header("Siper")]
    public bool useCover = true;
    [Tooltip("Siper ararken en fazla bu kadar uzağa koşar.")]
    public float coverSearchRadius = 14f;
    public Vector2 hideTime = new Vector2(1.0f, 2.2f);
    public Vector2 peekTime = new Vector2(1.2f, 2.0f);
    [Tooltip("Alçak siperde çömelince gövde bu yükseklikte sayılır (görünürlük testi).")]
    public float crouchBodyHeight = 0.8f;

    [Header("Ateş")]
    public float damage = 8f;
    public float fireInterval = 0.9f;
    [Tooltip("Ateşe başlamadan önceki tepki süresi.")]
    public float reactionTime = 0.6f;
    [Tooltip("Derece cinsinden temel dağılım.")]
    public float spread = 2.5f;
    [Tooltip("Oyuncu koşuyorsa eklenen dağılım.")]
    public float movingTargetSpread = 3f;
    public float range = 60f;
    public Material tracerMaterial;

    public State CurrentState { get; private set; } = State.Idle;

    NavMeshAgent agent;
    Animator anim;
    ShootingTarget health;
    TPSCharacterController playerMover;
    CharacterController playerCC;
    LineRenderer tracer;
    Light flash;
    float nextShotTime, fxOffTime, lastHealth, stateTimer, nextCoverSearch;
    float exposedTimer, coverPickedTime;
    float legSlowUntil;
    float lastShotTime = -10f;
    int burstShots;

    [Header("İsabet (oyuncuya tepki süresi tanır)")]
    [Tooltip("Bir süre ateş etmedikten sonraki ilk atışa eklenen sapma (derece). İlk mermi genelde ıskalar, oyuncu uyarılmış olur.")]
    public float firstShotExtraSpread = 4f;
    [Tooltip("İkinci atışa eklenen sapma (derece).")]
    public float secondShotExtraSpread = 1.5f;
    [Tooltip("Bu mesafeden sonra her metre için eklenen sapma (derece).")]
    public float spreadFalloffStart = 8f;
    public float spreadPerMeter = 0.2f;

    [Header("Vuruş tepkisi")]
    [Tooltip("Vurulunca ateşi bu kadar geciktirir (kafa/gövde/kol/bacak).")]
    public float flinchTime = 0.35f;
    public float headFlinchTime = 0.6f;
    [Tooltip("Bacaktan vurulunca bu süre boyunca yavaşlar.")]
    public float legSlowTime = 1.2f;
    [Range(0.1f, 1f)] public float legSlowMultiplier = 0.4f;

    [Header("Yere çökme (takedown fırsatı)")]
    [Tooltip("Bacaktan vurulunca yere çöker; oyuncu yaklaşıp infaz edebilir.")]
    public bool downOnLegHit = true;
    [Tooltip("Çökmek için bacaklara birikmesi gereken toplam hasar. Tabanca 25 => 3 mermi.")]
    public float legDownMinDamage = 70f;
    [Tooltip("Bu süre boyunca bacaktan vurulmazsa biriken bacak hasarı sıfırlanır (sn).")]
    public float legDamageResetTime = 4f;
    float legDamageAccum, lastLegHitTime = -100f;
    [Tooltip("Çökünce ayakta sersemleme (kabza + kafa atışı infazı) olasılığı; gerisi diz çökme (stomp).")]
    [Range(0f, 1f)] public float stunnedChance = 0.5f;
    /// <summary>0 = diz çöktü (stomp), 1 = ayakta sersem (kabza + kafa).</summary>
    public int DownStyle { get; private set; }
    static int lastDownStyle = -1, sameStyleStreak;
    [Tooltip("Çökünce konsola hangi infaz tipinin seçildiğini yaz.")]
    public bool logDowned = true;
    static readonly int DownStyleHash = Animator.StringToHash("DownStyle");
    [Tooltip("Yerde kalma süresi; sonra toparlanıp kalkar.")]
    public float downedTime = 5f;
    [Tooltip("Kalktıktan sonra bu süre boyunca tekrar çökmez.")]
    public float downCooldown = 6f;
    float downedUntil, nextDownAllowed;

    /// <summary>Yerde, infaz edilebilir.</summary>
    public bool IsDowned => CurrentState == State.Downed && !BeingFinished;
    /// <summary>İnfaz animasyonu sürüyor.</summary>
    public bool BeingFinished { get; private set; }
    bool victimAnimPlaying;
    static readonly int DownedHash = Animator.StringToHash("Downed");
    static readonly int VictimHash = Animator.StringToHash("TakedownVictim");

    [Header("Siper kararlılığı")]
    [Tooltip("Siper bu kadar süre kesintisiz açıkta kalırsa terk edilir (anlık görüşler sayılmaz).")]
    public float exposedGrace = 0.6f;
    [Tooltip("Yeni seçilen siperden en az bu kadar süre vazgeçilmez.")]
    public float coverCommitTime = 2f;
    [Tooltip("Siper bu mesafeden yakınken açıklık kontrolü yapılır; yoldayken önemsizdir.")]
    public float exposedCheckDistance = 3f;
    bool alerted, crouching, tookDamage;
    Vector3 lastKnownPos;
    int coverIndex = -1;
    CoverPointSystem.Point cover;
    Vector3 peekPos;
    readonly RaycastHit[] hits = new RaycastHit[16];
    readonly HashSet<int> animParams = new HashSet<int>();
    NavMeshPath path;

    static readonly int SpeedHash = Animator.StringToHash("Speed");
    static readonly int MoveXHash = Animator.StringToHash("MoveX");
    static readonly int MoveYHash = Animator.StringToHash("MoveY");
    static readonly int AimHash = Animator.StringToHash("Aim");
    static readonly int CrouchHash = Animator.StringToHash("Crouch");
    static readonly int CoverHash = Animator.StringToHash("Cover");
    static readonly int GroundedHash = Animator.StringToHash("Grounded");
    static readonly int TimeToGroundHash = Animator.StringToHash("TimeToGround");

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        anim = GetComponentInChildren<Animator>();
        health = GetComponent<ShootingTarget>();
        path = new NavMeshPath();
        if (player == null)
        {
            var pm = FindAnyObjectByType<TPSCharacterController>();
            if (pm != null) player = pm.transform;
        }
        if (player != null)
        {
            if (playerHealth == null) playerHealth = player.GetComponent<PlayerHealth>();
            playerMover = player.GetComponent<TPSCharacterController>();
            playerCC = player.GetComponent<CharacterController>();
        }
        if (anim != null) foreach (var p in anim.parameters) animParams.Add(p.nameHash);

        agent.speed = runSpeed;
        agent.angularSpeed = 720f;
        agent.acceleration = 20f;
        agent.stoppingDistance = 0.3f;
        agent.autoBraking = true;

        lastHealth = health != null ? health.maxHealth : 0f;
        BuildFx();
    }

    void OnDisable() { ReleaseCover(); }

    void Update()
    {
        if (player == null) return;

        if (health != null && health.IsDead) { EnterDead(); return; }
        if (CurrentState == State.Dead) Revive();
        agent.speed = Time.time < legSlowUntil ? runSpeed * legSlowMultiplier : runSpeed;
        if (CurrentState == State.Downed) { UpdateDowned(); UpdateAnimator(); return; }

        bool playerAlive = playerHealth == null || !playerHealth.IsDead;
        float dist = Vector3.Distance(transform.position, player.position);
        bool sees = playerAlive && CanSee(dist);
        if (sees) lastKnownPos = player.position;

        tookDamage = false;
        if (health != null)
        {
            if (health.Health < lastHealth && playerAlive) { alerted = true; tookDamage = true; lastKnownPos = player.position; }
            lastHealth = health.Health;
        }

        if (!playerAlive && CurrentState != State.Idle) GoIdle();

        switch (CurrentState)
        {
            case State.Idle: UpdateIdle(sees); break;
            case State.Chase: UpdateChase(sees, dist); break;
            case State.Attack: UpdateAttack(sees, dist); break;
            case State.MoveToCover: UpdateMoveToCover(); break;
            case State.Hide: UpdateHide(dist); break;
            case State.Peek: UpdatePeek(sees); break;
        }

        if (Time.time >= fxOffTime) { if (tracer) tracer.enabled = false; if (flash) flash.enabled = false; }
        UpdateAnimator();
    }

    // =============== Durumlar ===============
    void UpdateIdle(bool sees)
    {
        StopMoving();
        crouching = false;
        if (sees || alerted) Engage();
    }

    /// <summary>Çatışmaya gir: siper varsa ona koş, yoksa kovala.</summary>
    void Engage()
    {
        if (useCover && TryPickCover()) { CurrentState = State.MoveToCover; return; }
        CurrentState = State.Chase;
    }

    void UpdateChase(bool sees, float dist)
    {
        crouching = false;
        if (sees && dist <= attackRange) { StartAttack(); return; }
        if (!sees && dist > loseRange) { GoIdle(); return; }
        if (TryCoverPeriodically()) return;
        if (!agent.isOnNavMesh) return;
        agent.isStopped = false;
        agent.updateRotation = true;
        agent.SetDestination(sees ? player.position : lastKnownPos);
        if (!sees && !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.2f) GoIdle();
    }

    void UpdateAttack(bool sees, float dist)
    {
        StopMoving();
        crouching = false;
        FacePlayer();
        if (!sees || dist > attackRange * 1.15f) { CurrentState = State.Chase; return; }
        if (TryCoverPeriodically()) return;
        TryShoot();
    }

    void UpdateMoveToCover()
    {
        crouching = false;
        if (coverIndex < 0 || !agent.isOnNavMesh) { Engage(); return; }
        // Yolda siper açığa çıktıysa yenisini seç
        bool near = !agent.pathPending && agent.remainingDistance <= exposedCheckDistance;
        if (ExposedFor(near ? exposedGrace : exposedGrace * 2f) && Time.time - coverPickedTime > coverCommitTime)
        {
            int old = coverIndex;
            if (!TryPickCover(old)) { ReleaseCover(); CurrentState = State.Chase; }
            return;
        }

        agent.isStopped = false;
        agent.updateRotation = true;
        agent.SetDestination(cover.position);
        if (!agent.pathPending && agent.remainingDistance <= 0.35f)
        {
            CurrentState = State.Hide;
            stateTimer = Random.Range(hideTime.x, hideTime.y);
        }
    }

    void UpdateHide(float dist)
    {
        StopMoving();
        crouching = cover.low;
        // Yüksek siperde sırtını duvara ver, alçakta oyuncu tarafına dönük çömel
        FaceDirection(cover.low ? (-cover.normal + DirToPlayerFlat() * 0.5f) : cover.normal);

        if (ExposedFor(exposedGrace)) { ReleaseCover(); Engage(); return; }       // yandan dolanıldı
        if (dist > attackRange + 6f) { ReleaseCover(); Engage(); return; }        // oyuncu uzaklaştı

        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f) return;

        if (FindPeekPosition(out peekPos))
        {
            CurrentState = State.Peek;
            stateTimer = Random.Range(peekTime.x, peekTime.y);
            nextShotTime = Time.time + reactionTime * 0.6f;
        }
        else
        {
            // Bu siperden ateş edilemiyor: başka siper ya da açık alan
            ReleaseCover();
            if (TryPickCover()) CurrentState = State.MoveToCover;
            else CurrentState = State.Chase;
        }
    }

    void UpdatePeek(bool sees)
    {
        crouching = false;
        Vector3 flatTo = peekPos - transform.position; flatTo.y = 0f;
        if (flatTo.magnitude > 0.25f && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            agent.updateRotation = false;
            agent.SetDestination(peekPos);
        }
        else StopMoving();
        FacePlayer();

        if (sees) TryShoot();

        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f || tookDamage)
        {
            exposedTimer = 0f;
            CurrentState = State.MoveToCover; // saklanmaya dön
        }
    }

    // =============== Siper ===============
    bool TryCoverPeriodically()
    {
        if (!useCover || Time.time < nextCoverSearch) return false;
        nextCoverSearch = Time.time + 1.2f;
        if (TryPickCover()) { CurrentState = State.MoveToCover; return true; }
        return false;
    }

    /// <summary>Siper kesintisiz olarak 'grace' saniyeden uzun süredir açıkta mı?</summary>
    bool ExposedFor(float grace)
    {
        if (IsExposed(cover)) exposedTimer += Time.deltaTime;
        else exposedTimer = 0f;
        return exposedTimer > grace;
    }

    bool TryPickCover(int excludeIndex = -1)
    {
        var sys = CoverPointSystem.Instance;
        if (sys == null) return false;
        sys.EnsureBuilt();

        var pts = sys.Points;
        Vector3 myPos = transform.position;
        Vector3 playerPos = player.position;

        // Ucuz testlerle aday listesi
        var candidates = new List<KeyValuePair<int, float>>();
        for (int i = 0; i < pts.Count; i++)
        {
            if (i == excludeIndex || !sys.IsFree(i, this)) continue;
            var p = pts[i];
            float dMe = Vector3.Distance(myPos, p.position);
            if (dMe > coverSearchRadius) continue;
            float dPlayer = Vector3.Distance(playerPos, p.position);
            if (dPlayer < 4f || dPlayer > attackRange + 2f) continue;
            // Siper oyuncuyla nokta arasında olmalı (normal oyuncudan uzağa bakar)
            Vector3 toPlayer = Vector3.ProjectOnPlane(playerPos - p.position, Vector3.up).normalized;
            if (Vector3.Dot(-p.normal, toPlayer) < 0.3f) continue;
            float score = dMe + Mathf.Abs(dPlayer - attackRange * 0.7f) * 0.4f;
            candidates.Add(new KeyValuePair<int, float>(i, score));
        }
        candidates.Sort((a, b) => a.Value.CompareTo(b.Value));

        // Pahalı testler (görünürlük + yol) sadece en iyi birkaç aday için
        int tries = 0;
        foreach (var c in candidates)
        {
            if (tries++ >= 8) break;
            var p = pts[c.Key];
            if (IsExposed(p)) continue;
            if (agent.isOnNavMesh && (!agent.CalculatePath(p.position, path) || path.status != NavMeshPathStatus.PathComplete)) continue;

            coverIndex = c.Key;
            cover = p;
            sys.Claim(c.Key, this);
            exposedTimer = 0f;
            coverPickedTime = Time.time;
            return true;
        }
        return false;
    }

    void ReleaseCover()
    {
        if (CoverPointSystem.Instance != null) CoverPointSystem.Instance.Release(this);
        coverIndex = -1;
    }

    /// <summary>Oyuncu bu siper noktasında saklanan düşmanı görebilir mi?</summary>
    bool IsExposed(CoverPointSystem.Point p)
    {
        float h = p.low ? crouchBodyHeight : eyeHeight;
        return !Blocked(PlayerEye, p.position + Vector3.up * h);
    }

    /// <summary>Ateş edebileceği konum: alçak siperde ayağa kalkmak, yüksekte kenara çıkmak.</summary>
    bool FindPeekPosition(out Vector3 pos)
    {
        pos = cover.position;
        if (!Blocked(cover.position + Vector3.up * eyeHeight, PlayerChest)) return true; // ayakta görüyor

        foreach (float d in new[] { 0.9f, -0.9f, 1.3f, -1.3f })
        {
            Vector3 cand = cover.position + cover.tangent * d;
            if (!NavMesh.SamplePosition(cand, out NavMeshHit h, 0.3f, NavMesh.AllAreas)) continue;
            if (!Blocked(h.position + Vector3.up * eyeHeight, PlayerChest)) { pos = h.position; return true; }
        }
        return false;
    }

    /// <summary>İki nokta arasında karakter olmayan bir engel var mı?</summary>
    bool Blocked(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 0.01f) return false;
        int n = Physics.RaycastNonAlloc(a, d / len, hits, len, sightMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c.GetComponentInParent<ShootingTarget>() != null) continue;           // düşmanlar
            if (c.GetComponentInParent<TPSCharacterController>() != null) continue;   // oyuncu
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            return true;
        }
        return false;
    }

    // =============== Algı ===============
    Vector3 Eye => transform.position + Vector3.up * eyeHeight;
    float PlayerHeight => playerCC != null ? playerCC.height : 1.8f;
    // Göğüs yüksekliği karakterin o anki boyuna göre: çömelince alçak siperin arkasında kalır
    Vector3 PlayerChest => player.position + Vector3.up * (PlayerHeight * 0.65f);
    Vector3 PlayerEye => player.position + Vector3.up * (PlayerHeight * 0.9f);

    bool CanSee(float dist)
    {
        float maxDist = (alerted || CurrentState != State.Idle) ? loseRange : detectRange;
        if (dist > maxDist) return false;

        if (!alerted && CurrentState == State.Idle && dist > 4f)
        {
            Vector3 to = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up);
            if (Vector3.Angle(transform.forward, to) > fieldOfView * 0.5f) return false;
        }
        Vector3 eye = transform.position + Vector3.up * (crouching ? crouchBodyHeight + 0.2f : eyeHeight);
        return FirstHitIsPlayer(eye, PlayerChest - eye, dist + 1f, out _);
    }

    /// <summary>Kendi collider'larını atlayarak ilk çarpılan şey oyuncu mu?</summary>
    bool FirstHitIsPlayer(Vector3 origin, Vector3 dir, float maxDist, out RaycastHit firstHit)
    {
        firstHit = default;
        int n = Physics.RaycastNonAlloc(origin, dir.normalized, hits, maxDist, sightMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            if (hits[i].collider.transform.IsChildOf(transform)) continue;
            if (hits[i].distance < best) { best = hits[i].distance; firstHit = hits[i]; found = true; }
        }
        return found && firstHit.collider.transform.IsChildOf(player);
    }

    // =============== Yardımcılar ===============
    void StartAttack()
    {
        CurrentState = State.Attack;
        nextShotTime = Time.time + reactionTime;
    }

    void GoIdle()
    {
        ReleaseCover();
        CurrentState = State.Idle;
        alerted = false;
        crouching = false;
        StopMoving();
    }

    void StopMoving()
    {
        if (agent.enabled && agent.isOnNavMesh) { agent.isStopped = true; agent.ResetPath(); }
    }

    Vector3 DirToPlayerFlat()
    {
        Vector3 to = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up);
        return to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
    }

    void FacePlayer() { FaceDirection(DirToPlayerFlat()); }

    void FaceDirection(Vector3 dir)
    {
        agent.updateRotation = false;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f) return;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized), 10f * Time.deltaTime);
    }

    // =============== Yere çökme ===============
    void EnterDowned()
    {
        ReleaseCover();
        StopMoving();
        CurrentState = State.Downed;
        // Şans + aynı tipin üst üste 2'den fazla gelmemesi (tüm düşmanlar arasında)
        DownStyle = Random.value < stunnedChance ? 1 : 0;
        if (stunnedChance > 0f && stunnedChance < 1f && DownStyle == lastDownStyle && sameStyleStreak >= 2) DownStyle = 1 - DownStyle;
        sameStyleStreak = DownStyle == lastDownStyle ? sameStyleStreak + 1 : 1;
        lastDownStyle = DownStyle;
        if (logDowned) Debug.Log("[Takedown] " + name + " çöktü: " + (DownStyle == 1 ? "AYAKTA SERSEM (kabza + kafa)" : "DİZ ÇÖKTÜ (stomp)"), this);
        if (anim != null && animParams.Contains(DownStyleHash)) anim.SetInteger(DownStyleHash, DownStyle);
        crouching = false;
        victimAnimPlaying = false;
        alerted = true;
        BeingFinished = false;
        downedUntil = Time.time + downedTime;
        if (tracer) tracer.enabled = false;
        if (flash) flash.enabled = false;
    }

    void UpdateDowned()
    {
        StopMoving();
        crouching = false;
        if (BeingFinished)
        {
            if (player != null) FacePlayer();
            return;
        }
        if (Time.time >= downedUntil)
        {
            crouching = false;
            nextDownAllowed = Time.time + downCooldown;
            lastHealth = health != null ? health.Health : lastHealth;
            nextShotTime = Time.time + reactionTime;
            Engage();
        }
    }

    /// <summary>Oyuncu infaza başladı: düşman yerde kalır ve oyuncuya döner.</summary>
    public void BeginTakedown()
    {
        if (CurrentState != State.Downed) return;
        BeingFinished = true;
    }

    /// <summary>İnfaz darbesi: diz çökmüş halden sırtüstü düşme animasyonu.</summary>
    public void PlayTakedownFall()
    {
        victimAnimPlaying = true;
        if (anim != null && animParams.Contains(VictimHash)) anim.SetTrigger(VictimHash);
        if (anim != null && animParams.Contains(DownedHash)) anim.SetBool(DownedHash, false);
    }

    void EnterDead()
    {
        if (CurrentState == State.Dead) return;
        BeingFinished = false;
        ReleaseCover();
        CurrentState = State.Dead;
        crouching = false;
        victimAnimPlaying = false;
        if (anim != null && animParams.Contains(DownedHash)) anim.SetBool(DownedHash, false);
        if (agent.enabled) { if (agent.isOnNavMesh) agent.isStopped = true; agent.enabled = false; }
        if (tracer) tracer.enabled = false;
        if (flash) flash.enabled = false;
    }

    void Revive()
    {
        agent.enabled = true;
        agent.Warp(transform.position);
        CurrentState = State.Idle;
        alerted = false;
        crouching = false;
        BeingFinished = false;
        victimAnimPlaying = false;
        legDamageAccum = 0f;
        lastHealth = health != null ? health.Health : 0f;
    }

    // =============== Ateş ===============
    /// <summary>Vuruş tepkisi: ateşi geciktirir; koldan vurulursa nişanı bozulur, bacaktan vurulursa yavaşlar.</summary>
    public void Flinch(HitReaction.Zone zone, float damage)
    {
        float t = zone == HitReaction.Zone.Head ? headFlinchTime : flinchTime;
        if (zone == HitReaction.Zone.LeftArm || zone == HitReaction.Zone.RightArm) t *= 1.4f;
        nextShotTime = Mathf.Max(nextShotTime, Time.time + t);
        if (zone == HitReaction.Zone.LeftLeg || zone == HitReaction.Zone.RightLeg)
        {
            legSlowUntil = Time.time + legSlowTime;
            if (Time.time - lastLegHitTime > legDamageResetTime) legDamageAccum = 0f;
            lastLegHitTime = Time.time;
            legDamageAccum += damage;
            if (downOnLegHit && CurrentState != State.Downed && CurrentState != State.Dead
                && legDamageAccum >= legDownMinDamage && Time.time >= nextDownAllowed)
            {
                legDamageAccum = 0f;
                EnterDowned();
            }
        }
    }

    void TryShoot()
    {
        if (Time.time < nextShotTime) return;
        Shoot();
        nextShotTime = Time.time + fireInterval * Random.Range(0.85f, 1.15f);
    }

    void Shoot()
    {
        Vector3 origin = muzzle != null ? muzzle.position : Eye;
        Vector3 aim = (PlayerChest - origin).normalized;

        // Uzun aradan sonraki ilk atışlar daha isabetsiz (uyarı ateşi), mesafe arttıkça sapma artar
        if (Time.time - lastShotTime > 4f) burstShots = 0;
        lastShotTime = Time.time;
        float s = spread;
        if (burstShots == 0) s += firstShotExtraSpread;
        else if (burstShots == 1) s += secondShotExtraSpread;
        burstShots++;
        float dist = Vector3.Distance(origin, PlayerChest);
        if (dist > spreadFalloffStart) s += (dist - spreadFalloffStart) * spreadPerMeter;
        if (playerMover != null)
        {
            var v = playerMover.Velocity; v.y = 0f;
            if (v.magnitude > 3f) s += movingTargetSpread;
        }
        Quaternion jitter = Quaternion.Euler(Random.Range(-s, s), Random.Range(-s, s), 0f);
        Vector3 dir = Quaternion.LookRotation(aim) * jitter * Vector3.forward;

        Vector3 end = origin + dir * range;
        if (FirstHitIsPlayer(origin, dir, range, out RaycastHit hit))
        {
            end = hit.point;
            if (playerHealth != null) playerHealth.TakeDamage(damage, hit.point, dir);
        }
        else if (hit.collider != null)
        {
            end = hit.point;
        }

        if (tracer)
        {
            tracer.SetPosition(0, origin);
            tracer.SetPosition(1, end);
            tracer.enabled = true;
        }
        if (flash) { flash.transform.position = origin; flash.enabled = true; }
        fxOffTime = Time.time + 0.05f;
    }

    void BuildFx()
    {
        var tGO = new GameObject("EnemyTracer");
        tGO.transform.SetParent(transform, false);
        tracer = tGO.AddComponent<LineRenderer>();
        tracer.positionCount = 2;
        tracer.useWorldSpace = true;
        tracer.startWidth = 0.02f;
        tracer.endWidth = 0.005f;
        tracer.startColor = new Color(1f, 0.55f, 0.4f, 1f);
        tracer.endColor = new Color(1f, 0.55f, 0.4f, 0f);
        tracer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (tracerMaterial != null) tracer.sharedMaterial = tracerMaterial;
        tracer.enabled = false;

        var lGO = new GameObject("EnemyMuzzleFlash");
        lGO.transform.SetParent(transform, false);
        flash = lGO.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = new Color(1f, 0.7f, 0.35f);
        flash.range = 3.5f;
        flash.intensity = 5f;
        flash.shadows = LightShadows.None;
        flash.enabled = false;
    }

    // =============== Animasyon ===============
    void UpdateAnimator()
    {
        if (anim == null || !anim.enabled) return;
        Vector3 v = agent.enabled ? agent.velocity : Vector3.zero;
        Vector3 local = transform.InverseTransformDirection(v);
        SetF(SpeedHash, new Vector2(v.x, v.z).magnitude, true);
        SetF(MoveXHash, local.x, true);
        SetF(MoveYHash, local.z, true);
        SetF(TimeToGroundHash, 99f, false);
        bool aiming = CurrentState == State.Attack || CurrentState == State.Peek;
        if (animParams.Contains(AimHash)) anim.SetBool(AimHash, aiming);
        if (animParams.Contains(CrouchHash)) anim.SetBool(CrouchHash, crouching);
        if (animParams.Contains(CoverHash)) anim.SetBool(CoverHash, CurrentState == State.Hide && !cover.low);
        if (animParams.Contains(GroundedHash)) anim.SetBool(GroundedHash, true);
        if (animParams.Contains(DownedHash)) anim.SetBool(DownedHash, CurrentState == State.Downed && !victimAnimPlaying);
    }

    void SetF(int hash, float value, bool damp)
    {
        if (!animParams.Contains(hash)) return;
        if (damp) anim.SetFloat(hash, value, 0.1f, Time.deltaTime);
        else anim.SetFloat(hash, value);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 1f, 0f, 0.4f);
        Gizmos.DrawWireSphere(transform.position, detectRange);
        Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, attackRange);
        if (coverIndex >= 0)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position + Vector3.up, cover.position + Vector3.up);
        }
    }
}
