using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UImage = UnityEngine.UI.Image;
using UText = UnityEngine.UI.Text;

/// <summary>
/// İnfaz (takedown): bacağından vurulup çöken düşmana yaklaşınca ekranda "[E] İnfaz" çıkar.
/// Düşman çökerken rastgele iki halden birine girer (EnemyAI.DownStyle):
///  - Diz çöker  -> Stomp: oyuncu tekmeyle sırtüstü devirir.
///  - Ayakta sersem -> Kabza + kafa: oyuncu silahın kabzasıyla kafasına vurur, sonra kafasına sıkar
///    (elde silah yoksa kafaya tekme).
/// Player objesine eklenir (TPSCharacterController ve MeleeKick ile birlikte).
/// </summary>
[DefaultExecutionOrder(-10)] // MeleeKick'ten (-5) önce: infaz mümkünse tekme tuşunu o almasın
public class TakedownSystem : MonoBehaviour
{
    [Header("Algılama")]
    [Tooltip("İnfaz için düşmana en fazla bu kadar yakın olmalısın (m).")]
    public float range = 2.4f;
    [Tooltip("Kameranın baktığı yönden en fazla bu açıda olmalı (derece).")]
    public float maxAngle = 80f;

    [Header("Konumlanma (Stomp + Kneel Hit To Back eşleşmesi)")]
    [Tooltip("Oyuncu kökü ile düşman kökü arası mesafe (m). Ayak, diz çökmüş düşmanın göğsüne bu mesafede denk gelir.")]
    public float strikeDistance = 1.3f;
    [Tooltip("Oyuncunun sola kayması (m): vuran sağ ayak düşmanın göğüs hizasına gelsin.")]
    public float lateralOffset = 0.08f;
    [Tooltip("Düşmanın önüne geçme süresi (sn).")]
    public float approachTime = 0.2f;

    [Header("Animasyon")]
    [Tooltip("Oyuncu animatöründeki tetik.")]
    public string animTrigger = "Stomp";
    [Tooltip("Stomp state hızı (animatördeki ile aynı olmalı).")]
    public float stompSpeed = 1.15f;
    [Tooltip("Klibin başından atlanan kısım (sn) - animatördeki geçiş offset'i ile aynı.")]
    public float stompStartOffset = 0.2f;
    [Tooltip("Stomp klibinde ayağın göğse değdiği an (klip saniyesi).")]
    public float stompContactTime = 0.65f;
    [Tooltip("Düşmanın sırtüstü yere yerleştiği an, düşme klibinin başından itibaren (sn). Sonra ragdoll devralır.")]
    public float victimSettleTime = 1.05f;
    [Tooltip("Darbeden sonra kontrolün geri verilmesine kadar geçen süre (sn).")]
    public float recoverTime = 0.75f;

    [Header("Kabza + kafa atışı (Smash + Dizzy Idle eşleşmesi)")]
    [Tooltip("Kabza darbesinde oyuncu-düşman kök mesafesi (m).")]
    public float smashDistance = 0.95f;
    [Tooltip("Düşmanın oyuncunun sağına kayması (m): savrulan kabza kafaya denk gelsin.")]
    public float smashLateral = 0.05f;
    public string smashTrigger = "Smash";
    public float smashSpeed = 1.3f;
    [Tooltip("Smash klibinin atlanan başı (sn) - animatördeki geçiş offset'i ile aynı.")]
    public float smashStartOffset = 0.35f;
    [Tooltip("Kabzanın kafaya değdiği an (klip saniyesi).")]
    public float smashContactTime = 0.97f;
    [Tooltip("Silahı kaldırıp kafaya nişan almaya başlama anı (klip saniyesi).")]
    public float smashAimTime = 1.45f;
    [Tooltip("Kafaya ateş anı (klip saniyesi).")]
    public float smashShotTime = 1.78f;
    [Tooltip("Kabza darbesinin vuruş tepkisi gücü.")]
    public float smashReactDamage = 45f;
    [Tooltip("Kafa atışının hasar çarpanı (kafa kesin kopsun).")]
    public float headshotDamageMultiplier = 4f;
    [Tooltip("Atıştan sonra kontrolün geri verilmesine kadar geçen süre (sn).")]
    public float headshotRecover = 0.45f;
    [Tooltip("Kafa atışında ragdoll'a uygulanacak en fazla itme; düşük = olduğu yere yığılır.")]
    public float headshotRagdollImpulse = 30f;

    [Header("Silahsız yedek: kafaya tekme")]
    public string kickTrigger = "Kick";
    public float kickDistance = 1.0f;
    public float kickImpactTime = 0.32f;
    public float kickRagdollPush = 150f;

    [Header("Darbe")]
    [Tooltip("Darbe anında oyun hızı.")]
    [Range(0.05f, 1f)] public float slowMoScale = 0.3f;
    [Tooltip("Ağır çekim süresi (gerçek saniye).")]
    public float slowMoTime = 0.3f;
    [Range(0f, 1f)] public float cameraShake = 0.7f;
    public float fovPunch = 6f;

    [Header("Arayüz")]
    public string promptText = "[E] İnfaz";

    public bool IsPerforming { get; private set; }
    /// <summary>Yakın dövüş hareketi sürüyor (silahın üst gövde katmanı kapalı olmalı).</summary>
    public bool InMeleePhase { get; private set; }
    /// <summary>Şu an infaz edilebilecek düşman (yoksa null).</summary>
    public EnemyAI Candidate { get; private set; }

    TPSCharacterController character;
    PistolShooter shooter;
    MeleeKick kick;
    CoverSystem cover;
    PlayerHealth health;
    Animator animator;
    TPSCamera cam;
    WeaponHolster holster;
    int triggerHash;
    bool requested;

    GameObject promptGO;
    UText promptLabel;

    /// <summary>Test aracı için: bir sonraki karede infaz iste.</summary>
    public void RequestTakedown() => requested = true;

    void Awake()
    {
        character = GetComponent<TPSCharacterController>();
        shooter = GetComponent<PistolShooter>();
        kick = GetComponent<MeleeKick>();
        holster = GetComponent<WeaponHolster>();
        cover = GetComponent<CoverSystem>();
        health = GetComponent<PlayerHealth>();
        animator = GetComponentInChildren<Animator>();
        if (Camera.main != null) cam = Camera.main.GetComponent<TPSCamera>();
        triggerHash = Animator.StringToHash(animTrigger);
        BuildPrompt();
    }

    void Update()
    {
        if (IsPerforming) { SetPrompt(false); return; }

        Candidate = FindCandidate();
        SetPrompt(Candidate != null);

        var kb = Keyboard.current;
        var gp = Gamepad.current;
        bool pressed = requested
                       || (kb != null && kb.eKey.wasPressedThisFrame)
                       || (Candidate != null && gp != null && gp.buttonNorth.wasPressedThisFrame);
        requested = false;

        if (pressed && Candidate != null) StartCoroutine(Perform(Candidate));
    }

    bool CanAct()
    {
        if (character == null || !character.enabled) return false;
        if (!character.IsGrounded || character.overrideMovement) return false;
        if (kick != null && kick.IsKicking) return false;
        if (cover != null && cover.InCover) return false;
        if (health != null && health.IsDead) return false;
        return true;
    }

    EnemyAI FindCandidate()
    {
        if (!CanAct()) return null;
        Vector3 look = cam != null ? cam.transform.forward : transform.forward;
        look.y = 0f;
        if (look.sqrMagnitude < 1e-4f) look = transform.forward;
        look.Normalize();

        EnemyAI best = null;
        float bestScore = float.MaxValue;
        foreach (var ai in FindObjectsByType<EnemyAI>())
        {
            if (!ai.IsDowned) continue;
            Vector3 d = ai.transform.position - transform.position; d.y = 0f;
            float dist = d.magnitude;
            if (dist > range) continue;
            float ang = dist > 0.01f ? Vector3.Angle(look, d) : 0f;
            if (ang > maxAngle) continue;
            float score = dist + ang * 0.01f;
            if (score < bestScore) { bestScore = score; best = ai; }
        }
        return best;
    }

    IEnumerator Perform(EnemyAI target)
    {
        IsPerforming = true;
        InMeleePhase = true;
        target.BeginTakedown();
        if (shooter != null) shooter.enabled = false;
        character.overrideMovement = true;
        character.overrideRotation = true;
        character.blockJump = true;
        character.suppressAim = true; // vururken nişan pozuna girmesin

        if (target.DownStyle == 0) yield return Stomp(target);
        else if (HasGunInHand()) yield return SmashHeadshot(target);
        else yield return HeadKick(target);

        End();
    }

    bool HasGunInHand()
    {
        if (shooter == null || holster == null) return false;
        return holster.InHand || holster.ReadyToFire;
    }

    // Düşmanı oyuncuya döndür, oyuncuyu vuruş noktasına kaydır
    IEnumerator Approach(EnemyAI target, float distance, float lateral, System.Action<Quaternion, float, Vector3> done)
    {
        Transform et = target.transform;
        Vector3 toPlayer = transform.position - et.position; toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < 1e-4f) toPlayer = et.forward;
        toPlayer.Normalize();
        Quaternion enemyFrom = et.rotation;
        Quaternion enemyTo = Quaternion.LookRotation(toPlayer);
        Vector3 playerFwd = -toPlayer;
        Vector3 playerRight = Vector3.Cross(Vector3.up, playerFwd);
        Vector3 standPos = et.position + toPlayer * distance - playerRight * lateral;
        float yaw = Mathf.Atan2(playerFwd.x, playerFwd.z) * Mathf.Rad2Deg;

        float t = 0f;
        while (t < approachTime)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / approachTime);
            et.rotation = Quaternion.Slerp(enemyFrom, enemyTo, k * (2f - k));
            character.overrideYaw = yaw;
            Vector3 delta = standPos - transform.position; delta.y = 0f;
            float left = Mathf.Max(0.03f, approachTime - t);
            character.overrideVelocity = Vector3.ClampMagnitude(delta / left, 9f);
            yield return null;
        }
        et.rotation = enemyTo;
        character.overrideVelocity = Vector3.zero;
        done(enemyTo, yaw, playerFwd);
    }

    IEnumerator Hold(float seconds, float yaw, Transform enemy, Quaternion enemyRot)
    {
        float t = 0f;
        while (t < seconds)
        {
            character.overrideYaw = yaw;
            character.overrideVelocity = Vector3.zero;
            if (enemy != null) enemy.rotation = enemyRot;
            t += Time.deltaTime;
            yield return null;
        }
    }

    // ---------- 1) Diz çökmüş düşman: Stomp ----------
    IEnumerator Stomp(EnemyAI target)
    {
        Quaternion eRot = default; float yaw = 0f; Vector3 fwd = Vector3.forward;
        yield return Approach(target, strikeDistance, lateralOffset, (r, y, f) => { eRot = r; yaw = y; fwd = f; });

        if (animator != null) animator.SetTrigger(triggerHash);
        yield return Hold(Mathf.Max(0f, (stompContactTime - stompStartOffset) / Mathf.Max(0.01f, stompSpeed)), yaw, target.transform, eRot);

        target.PlayTakedownFall();
        Impact(cameraShake, fovPunch);
        StartCoroutine(FinishVictim(target, fwd));
        yield return Hold(recoverTime, yaw, null, eRot);
    }

    // ---------- 2) Ayakta sersem düşman: kabza + kafaya atış ----------
    IEnumerator SmashHeadshot(EnemyAI target)
    {
        Quaternion eRot = default; float yaw = 0f; Vector3 fwd = Vector3.forward;
        yield return Approach(target, smashDistance, smashLateral, (r, y, f) => { eRot = r; yaw = y; fwd = f; });

        float spd = Mathf.Max(0.01f, smashSpeed);
        animator.SetTrigger(Animator.StringToHash(smashTrigger));
        yield return Hold(Mathf.Max(0f, (smashContactTime - smashStartOffset) / spd), yaw, target.transform, eRot);

        // Kabza kafaya: kafa savrulur, düşman sendeler (henüz ölmez)
        Transform head = HeadOf(target);
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        var react = target.GetComponent<HitReaction>();
        if (react != null && head != null) react.React(head.position + right * 0.08f, (-right + fwd * 0.4f).normalized, smashReactDamage);
        Impact(cameraShake * 0.6f, fovPunch * 0.5f, slowMoTime * 0.7f);

        // Nişan pozuna girmeden: Smash'in toparlanma pozunda göğsü çevirip namluyu eğik şekilde kafaya doğrult
        headAimTarget = head;
        float t = 0f;
        float toShot = Mathf.Max(0.05f, (smashShotTime - smashContactTime) / spd);
        float blendStart = Mathf.Max(0f, (smashAimTime - smashContactTime) / spd);
        while (t < toShot)
        {
            headAimWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(blendStart, toShot, t));
            character.overrideYaw = yaw;
            character.overrideVelocity = Vector3.zero;
            target.transform.rotation = eRot;
            t += Time.deltaTime;
            yield return null;
        }
        headAimWeight = 1f;

        // Kafaya sık
        var st = target.GetComponent<ShootingTarget>();
        Vector3 aim = head != null ? head.position + Vector3.up * 0.04f : target.transform.position + Vector3.up * 1.55f;
        // İnfazda gövde savrulmasın, olduğu yere yığılsın: ragdoll itmesini geçici olarak kıs
        var rd = target.GetComponent<EnemyRagdoll>();
        float oldMax = rd != null ? rd.maxImpulse : 0f;
        if (rd != null) rd.maxImpulse = headshotRagdollImpulse;
        if (st != null) st.MarkTakedown();
        if (shooter != null) { shooter.enabled = true; shooter.FireScripted(aim, headshotDamageMultiplier); shooter.enabled = false; }
        if (st != null && !st.IsDead) st.TakeDamage(9999f, aim, fwd); // garanti
        if (rd != null) rd.maxImpulse = oldMax;
        Impact(cameraShake, fovPunch);

        // Silahı yavaşça indir
        t = 0f;
        while (t < headshotRecover)
        {
            headAimWeight = 1f - Mathf.SmoothStep(0f, 1f, t / headshotRecover);
            character.overrideYaw = yaw;
            character.overrideVelocity = Vector3.zero;
            t += Time.deltaTime;
            yield return null;
        }
        headAimWeight = 0f;
        headAimTarget = null;
    }

    // ---- Göğüs döndürme ile namluyu kafaya çevirme (nişan pozu kullanmadan) ----
    Transform headAimTarget;
    float headAimWeight;
    Vector3 headAimPoint;

    void LateUpdate()
    {
        if (headAimWeight <= 0.001f || animator == null || shooter == null || shooter.muzzle == null) return;
        if (headAimTarget != null) headAimPoint = headAimTarget.position + Vector3.up * 0.04f;
        var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        var spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (chest == null || hand == null) return;
        // İki adımda (omurga + göğüs) çevir; namlu yönü = el -> namlu ucu
        for (int i = 0; i < 2; i++)
        {
            Transform bone = i == 0 && spine != null ? spine : chest;
            Vector3 barrel = shooter.muzzle.position - hand.position;
            Vector3 want = headAimPoint - hand.position; // namlu ekseni kafadan geçsin
            if (barrel.sqrMagnitude < 1e-6f || want.sqrMagnitude < 1e-6f) continue;
            Quaternion delta = Quaternion.FromToRotation(barrel.normalized, want.normalized);
            delta = Quaternion.Slerp(Quaternion.identity, delta, headAimWeight * (i == 0 ? 0.45f : 1f));
            bone.rotation = delta * bone.rotation;
        }
    }

    // ---------- 3) Silah elde değilse: kafaya tekme ----------
    IEnumerator HeadKick(EnemyAI target)
    {
        Quaternion eRot = default; float yaw = 0f; Vector3 fwd = Vector3.forward;
        yield return Approach(target, kickDistance, 0f, (r, y, f) => { eRot = r; yaw = y; fwd = f; });
        animator.SetTrigger(Animator.StringToHash(kickTrigger));
        yield return Hold(kickImpactTime, yaw, target.transform, eRot);

        Transform head = HeadOf(target);
        Vector3 p = head != null ? head.position : target.transform.position + Vector3.up * 1.5f;
        Vector3 dir = (fwd + Vector3.up * 0.3f).normalized;
        var st = target.GetComponent<ShootingTarget>();
        if (st != null && !st.IsDead)
        {
            st.MarkTakedown();
            st.TakeDamage(999f, p, dir);
            var rd = target.GetComponent<EnemyRagdoll>();
            if (rd != null && rd.IsActive) rd.AddImpulse(p, dir, kickRagdollPush);
        }
        Impact(cameraShake, fovPunch);
        yield return Hold(recoverTime, yaw, null, eRot);
    }

    static Transform HeadOf(EnemyAI target)
    {
        var a = target.GetComponentInChildren<Animator>();
        return a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
    }

    void Impact(float shake, float fov, float slowTime = -1f)
    {
        if (cam != null) { cam.AddShake(shake); cam.AddFovPunch(fov); }
        StartCoroutine(SlowMo(slowTime > 0f ? slowTime : slowMoTime));
    }

    // Düşme animasyonu bitince ölümü işle; ragdoll yerdeki pozdan devralır
    IEnumerator FinishVictim(EnemyAI target, Vector3 dir)
    {
        yield return new WaitForSeconds(victimSettleTime);
        if (target == null) yield break;
        var st = target.GetComponent<ShootingTarget>();
        if (st != null && !st.IsDead) { st.MarkTakedown(); st.Kill(dir); }
    }

    IEnumerator SlowMo(float duration)
    {
        if (Time.timeScale < 0.99f) yield break;
        baseFixedDt = Time.fixedDeltaTime;
        Time.timeScale = slowMoScale;
        Time.fixedDeltaTime = baseFixedDt * slowMoScale;
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            // sona doğru yumuşakça normale dön
            float k = Mathf.Clamp01((t - duration * 0.6f) / (duration * 0.4f));
            Time.timeScale = Mathf.Lerp(slowMoScale, 1f, k * k);
            Time.fixedDeltaTime = baseFixedDt * Time.timeScale;
            yield return null;
        }
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDt;
    }

    float baseFixedDt = 0.02f;

    void End()
    {
        IsPerforming = false;
        InMeleePhase = false;
        headAimWeight = 0f;
        headAimTarget = null;
        if (character != null)
        {
            character.overrideMovement = false;
            character.overrideRotation = false;
            character.blockJump = false;
            character.suppressAim = false;
        }
        if (shooter != null) shooter.enabled = true;
    }

    void OnDisable()
    {
        if (IsPerforming) { StopAllCoroutines(); End(); }
        if (Time.timeScale < 1f) { Time.timeScale = 1f; Time.fixedDeltaTime = baseFixedDt; }
        SetPrompt(false);
    }

    // ================= Arayüz =================
    void BuildPrompt()
    {
        var hud = GameObject.Find("HUD");
        var canvas = hud != null ? hud.GetComponent<Canvas>() : FindAnyObjectByType<Canvas>();
        if (canvas == null) return;

        promptGO = new GameObject("TakedownPrompt", typeof(RectTransform));
        var rt = (RectTransform)promptGO.transform;
        rt.SetParent(canvas.transform, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, -90f);
        rt.sizeDelta = new Vector2(200f, 44f);

        var bg = promptGO.AddComponent<UImage>();
        bg.color = new Color(0f, 0f, 0f, 0.55f);
        bg.raycastTarget = false;

        var textGO = new GameObject("Label", typeof(RectTransform));
        var trt = (RectTransform)textGO.transform;
        trt.SetParent(rt, false);
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        promptLabel = textGO.AddComponent<UText>();
        promptLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        promptLabel.fontSize = 24;
        promptLabel.fontStyle = FontStyle.Bold;
        promptLabel.alignment = TextAnchor.MiddleCenter;
        promptLabel.color = new Color(1f, 0.35f, 0.3f);
        promptLabel.raycastTarget = false;
        promptLabel.text = promptText;

        promptGO.SetActive(false);
    }

    void SetPrompt(bool on)
    {
        if (promptGO == null) return;
        if (on && promptLabel != null)
        {
            var gp = Gamepad.current;
            promptLabel.text = gp != null ? promptText.Replace("[E]", "[Y]") : promptText;
            // hafif nabız
            float p = 1f + Mathf.Sin(Time.unscaledTime * 8f) * 0.04f;
            promptGO.transform.localScale = new Vector3(p, p, 1f);
        }
        if (promptGO.activeSelf != on) promptGO.SetActive(on);
    }
}
