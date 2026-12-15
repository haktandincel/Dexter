using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Hasar alabilen her şey (hedefler, düşmanlar) bunu uygular.</summary>
public interface IDamageable
{
    void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitDirection);
}

/// <summary>
/// Tabanca ateşi: sol tık / sağ tetik ile ateş, R / X ile reload.
/// Nişan almıyorsan karakteri kısa süre nişana sokar (Fortnite tarzı hip-fire).
/// Mermi crosshair'in gösterdiği noktaya, namludan hitscan olarak gider.
/// </summary>
[DefaultExecutionOrder(95)] // silah sekmesi AimOffset'ten (90) sonra uygulanır, onun tarafından iptal edilmesin
public class PistolShooter : MonoBehaviour
{
    [Header("Referanslar")]
    public TPSCharacterController character;
    public TPSCamera cam;
    public WeaponHolster holster;
    public Transform muzzle;        // namlu ucu
    public Transform weaponSocket;  // geri tepme animasyonu için

    [Header("Silah")]
    public float damage = 25f;
    public float range = 200f;
    [Tooltip("Saniyede en fazla kaç atış (yarı otomatik).")]
    public float fireRate = 5f;
    public int magazineSize = 12;
    public float reloadTime = 1.3f;
    public float hitForce = 6f;
    public LayerMask hitMask = ~0;
    [Tooltip("Bir atıştaki saçma sayısı (tabanca = 1).")]
    public int pellets = 1;
    [Tooltip("Saçma koni açısı (derece).")]
    public float spreadAngle = 0f;
    public float falloffStart = 1000f;
    public float falloffEnd = 1000f;
    [Range(0f, 1f)] public float falloffMinMultiplier = 1f;
    [Tooltip("Tam isabette geri itme mesafesi (m).")]
    public float knockback = 0f;
    public float knockbackTime = 0.25f;

    [Header("Hip-fire")]
    [Tooltip("Nişan almadan ateş edince karakter bu kadar süre nişanda kalır.")]
    public float hipFireAimTime = 0.8f;

    [Header("Geri tepme")]
    public float recoilUp = 1.6f;
    public float recoilSide = 0.5f;
    public float weaponKickBack = 0.04f;
    public float weaponKickUp = 6f;     // derece (kollar da tepiyor, o yüzden az)
    public float kickRecoverSpeed = 12f;

    [Header("Efektler")]
    public Color flashColor = new Color(1f, 0.75f, 0.35f);
    public float flashDuration = 0.05f;
    public Color tracerColor = new Color(1f, 0.9f, 0.6f, 1f);
    public float tracerDuration = 0.05f;
    [Tooltip("Boş bırakılırsa çalışma anında oluşturulur.")]
    public Material tracerMaterial;
    [Tooltip("Boş bırakılırsa çalışma anında oluşturulur.")]
    public Material sparkMaterial;
    public AudioClip fireSound;
    public AudioClip reloadSound;

    /// <summary>Her atışta tetiklenir (üst gövde tepmesi, sesler vb. buna bağlanır).</summary>
    public event System.Action OnFire;
    /// <summary>Reload başlayınca tetiklenir (animasyon için).</summary>
    public event System.Action OnReloadStart;

    /// <summary>Aktif silahın üst gövde tepme çarpanı.</summary>
    public float BodyRecoilScale { get; private set; } = 1f;
    public WeaponData CurrentWeapon { get; private set; }

    public int Ammo { get; private set; }
    public bool IsReloading { get; private set; }

    float nextFireTime;
    float lastHitTime = -10f;
    bool lastHitWasHead;
    /// <summary>Son isabetin kısa açıklaması (test/debug için).</summary>
    public string LastHitInfo { get; private set; } = "";
    bool shotQueued;
    Light flashLight;
    LineRenderer tracer;
    readonly System.Collections.Generic.List<LineRenderer> tracers = new System.Collections.Generic.List<LineRenderer>();
    readonly System.Collections.Generic.Dictionary<IDamageable, PelletHit> pelletHits = new System.Collections.Generic.Dictionary<IDamageable, PelletHit>();
    Coroutine reloadRoutine;
    struct PelletHit { public float damage; public Vector3 point; public Vector3 dir; public bool head; public int count; }
    ParticleSystem sparks;
    AudioSource audioSource;
    Vector3 socketBasePos;
    Quaternion socketBaseRot;
    float kick; // 0..1

    void Awake()
    {
        if (character == null) character = GetComponent<TPSCharacterController>();
        if (holster == null) holster = GetComponent<WeaponHolster>();
        if (cam == null && Camera.main != null) cam = Camera.main.GetComponent<TPSCamera>();
        if (Ammo == 0 && !IsReloading) Ammo = magazineSize;
    }

    /// <summary>WeaponHolster silah değiştirince çağırır: aktif silahın değerlerini yükler.</summary>
    public void ApplyWeapon(WeaponData w)
    {
        if (w == null) return;
        if (CurrentWeapon != null) CurrentWeapon.ammo = Ammo;
        if (reloadRoutine != null) { StopCoroutine(reloadRoutine); reloadRoutine = null; }
        IsReloading = false;
        shotQueued = false;

        CurrentWeapon = w;
        if (w.muzzle != null) muzzle = w.muzzle;
        damage = w.damage; pellets = Mathf.Max(1, w.pellets); spreadAngle = w.spreadAngle;
        range = w.range; falloffStart = w.falloffStart; falloffEnd = w.falloffEnd; falloffMinMultiplier = w.falloffMinMultiplier;
        fireRate = w.fireRate; magazineSize = w.magazineSize; reloadTime = w.reloadTime; hitForce = w.hitForce;
        knockback = w.knockback; knockbackTime = w.knockbackTime;
        recoilUp = w.recoilUp; recoilSide = w.recoilSide;
        weaponKickBack = w.weaponKickBack; weaponKickUp = w.weaponKickUp;
        BodyRecoilScale = w.bodyRecoilScale;
        if (w.fireSound != null) fireSound = w.fireSound;
        if (w.reloadSound != null) reloadSound = w.reloadSound;
        if (audioSource == null && (fireSound != null || reloadSound != null || w.cycleSound != null))
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0.15f;
            audioSource.playOnAwake = false;
        }

        Ammo = w.ammo < 0 ? magazineSize : Mathf.Min(w.ammo, magazineSize);
        nextFireTime = Mathf.Max(nextFireTime, Time.time + 0.1f);
    }

    void Start()
    {
        if (weaponSocket != null)
        {
            socketBasePos = weaponSocket.localPosition;
            socketBaseRot = weaponSocket.localRotation;
        }
        BuildEffects();
    }

    void Update()
    {
        var ms = Mouse.current;
        var kb = Keyboard.current;
        var gp = Gamepad.current;

        bool firePressed = (ms != null && ms.leftButton.wasPressedThisFrame && Cursor.lockState == CursorLockMode.Locked)
                           || (gp != null && gp.rightTrigger.wasPressedThisFrame);
        bool reloadPressed = (kb != null && kb.rKey.wasPressedThisFrame) || (gp != null && gp.buttonWest.wasPressedThisFrame);

        if (reloadPressed) TryReload();

        if (firePressed)
        {
            if (Ammo <= 0) TryReload();
            else shotQueued = true;
        }

        if (shotQueued)
        {
            // Silah elde değilse önce çıkar, sonra ateş et.
            // Sadece hip-fire'da (nişan tuşu basılı değilken) karakteri nişanda tut.
            if (!character.AimHeld) character.RequestAim(hipFireAimTime);
            bool ready = holster == null || holster.ReadyToFire;
            if (ready && !IsReloading && Time.time >= nextFireTime)
            {
                Fire();
                shotQueued = false;
            }
        }
    }

    void LateUpdate()
    {
        UpdateKick();
    }

    Vector3? forcedAim;
    float scriptedDamageMult = 1f;

    /// <summary>İnfaz vb. için: belirtilen noktaya (ör. kafaya) tek atış. Mermi/hazırlık şartı aranmaz.</summary>
    public void FireScripted(Vector3 target, float damageMultiplier = 1f)
    {
        forcedAim = target;
        scriptedDamageMult = damageMultiplier;
        if (Ammo <= 0) Ammo = 1;
        Fire();
        forcedAim = null;
        scriptedDamageMult = 1f;
    }

    void Fire()
    {
        nextFireTime = Time.time + 1f / fireRate;
        Ammo--;

        Vector3 origin = muzzle != null ? muzzle.position : transform.position + Vector3.up * 1.4f;
        Vector3 aimPoint = forcedAim ?? (cam != null ? cam.GetAimPoint(range, hitMask) : origin + transform.forward * range);
        Vector3 aimDir = (aimPoint - origin).normalized;

        pelletHits.Clear();
        bool heavyHit = false;
        var ends = new Vector3[pellets];
        for (int i = 0; i < pellets; i++)
        {
            Vector3 dir = pellets > 1 || spreadAngle > 0f ? SpreadDirection(aimDir, spreadAngle, i) : aimDir;
            Vector3 endPoint = origin + dir * range;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, range, hitMask, QueryTriggerInteraction.Ignore)
                && !hit.collider.transform.IsChildOf(transform))
            {
                endPoint = hit.point;

                var dmg = hit.collider.GetComponentInParent<IDamageable>();
                if (dmg != null)
                {
                    var zone = hit.collider.GetComponent<HitZone>();
                    float amount = damage * scriptedDamageMult * (zone != null ? zone.damageMultiplier : 1f) * Falloff(hit.distance);
                    pelletHits.TryGetValue(dmg, out var ph);
                    if (ph.count == 0) { ph.point = hit.point; ph.dir = dir; }
                    ph.damage += amount;
                    ph.head |= zone != null && zone.isHead;
                    ph.count++;
                    pelletHits[dmg] = ph;
                }

                if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
                    hit.rigidbody.AddForceAtPosition(dir * hitForce / pellets, hit.point, ForceMode.Impulse);

                if (sparks != null)
                {
                    sparks.transform.SetPositionAndRotation(hit.point, Quaternion.LookRotation(hit.normal));
                    sparks.Emit(pellets > 1 ? 4 : 12);
                }
            }
            ends[i] = endPoint;
        }

        // Saçmalar: hedef başına tek hasar (tepki ve hitmarker tek ve güçlü olsun)
        foreach (var kv in pelletHits)
        {
            var ph = kv.Value;
            kv.Key.TakeDamage(ph.damage, ph.point, ph.dir);
            var w = CurrentWeapon;
            if (w != null)
            {
                // Öldüren ağır atış: ragdoll'u silahın gücüyle ekstra it
                if (w.ragdollForceMultiplier > 1f)
                {
                    var rd = ((Component)kv.Key).GetComponent<EnemyRagdoll>();
                    if (rd != null && rd.IsActive) rd.AddImpulse(ph.point, ph.dir, ph.damage * (w.ragdollForceMultiplier - 1f));
                }
                if (w.hitStop > 0f && ph.damage >= w.hitStopMinDamage) heavyHit = true;
            }
            if (knockback > 0f)
            {
                // İsabet eden hasar oranı kadar it (8/8 yakın atış = tam mesafe)
                float frac = Mathf.Clamp01(ph.damage / Mathf.Max(0.01f, damage * pellets));
                Knockback.Push(((Component)kv.Key).gameObject, ph.dir, knockback * frac, knockbackTime);
            }
            lastHitTime = Time.time;
            lastHitWasHead = ph.head;
            LastHitInfo = (ph.head ? "HEAD " : "BODY ") + ((Component)kv.Key).name + " -" + ph.damage.ToString("0")
                          + (pellets > 1 ? " (" + ph.count + "/" + pellets + ")" : "");
        }

        StartCoroutine(ShotFx(origin, ends));

        if (cam != null)
        {
            cam.AddRecoil(recoilUp, Random.Range(-recoilSide, recoilSide));
            if (CurrentWeapon != null)
            {
                cam.AddShake(CurrentWeapon.cameraShake);
                if (CurrentWeapon.fovPunch > 0f) cam.AddFovPunch(CurrentWeapon.fovPunch);
            }
        }
        kick = 1f;
        OnFire?.Invoke();
        if (audioSource != null && fireSound != null)
        {
            audioSource.pitch = Random.Range(0.95f, 1.05f);
            audioSource.PlayOneShot(fireSound, CurrentWeapon != null ? CurrentWeapon.fireVolume : 1f);
        }
        if (audioSource != null && CurrentWeapon != null && CurrentWeapon.cycleSound != null && Ammo > 0)
            StartCoroutine(PlayCycle(CurrentWeapon, CurrentWeapon.cycleSound, CurrentWeapon.cycleDelay));
        if (heavyHit) StartCoroutine(HitStop(CurrentWeapon.hitStop));

        if (Ammo <= 0) TryReload();
    }

    IEnumerator PlayCycle(WeaponData w, AudioClip clip, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (CurrentWeapon == w && !IsReloading && audioSource != null) audioSource.PlayOneShot(clip, 0.8f);
    }

    static bool hitStopping;
    /// <summary>Ağır isabette oyunu çok kısa yavaşlatır (gerçek zamanla ölçülür).</summary>
    static IEnumerator HitStop(float duration)
    {
        if (hitStopping || Time.timeScale < 0.99f) yield break;
        hitStopping = true;
        Time.timeScale = 0.05f;
        yield return new WaitForSecondsRealtime(duration);
        Time.timeScale = 1f;
        hitStopping = false;
    }

    float Falloff(float dist)
    {
        if (dist <= falloffStart || falloffEnd <= falloffStart) return 1f;
        float t = Mathf.Clamp01((dist - falloffStart) / (falloffEnd - falloffStart));
        return Mathf.Lerp(1f, falloffMinMultiplier, t);
    }

    /// <summary>Koni içinde saçma yönü: ilk saçma merkeze yakın, diğerleri halka halka (rastgele titreşimli).</summary>
    static Vector3 SpreadDirection(Vector3 forward, float angle, int index)
    {
        Vector2 r = Random.insideUnitCircle;
        if (index == 0) r *= 0.25f;
        Quaternion basis = Quaternion.LookRotation(forward);
        float rad = Mathf.Tan(angle * Mathf.Deg2Rad);
        return (basis * new Vector3(r.x * rad, r.y * rad, 1f)).normalized;
    }

    LineRenderer GetTracer(int i)
    {
        if (i == 0 && tracer != null) return tracer;
        while (tracers.Count < i)
        {
            var go = new GameObject("BulletTracer_" + (tracers.Count + 1));
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2; lr.useWorldSpace = true;
            lr.startWidth = tracer != null ? tracer.startWidth : 0.02f;
            lr.endWidth = tracer != null ? tracer.endWidth : 0.005f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = tracer != null ? tracer.sharedMaterial : null;
            lr.enabled = false;
            tracers.Add(lr);
        }
        return tracers[i - 1];
    }

    IEnumerator ShotFx(Vector3 from, Vector3[] ends)
    {
        if (flashLight != null)
        {
            flashLight.transform.position = from;
            flashLight.intensity = pellets > 1 ? 10f : 6f;
            flashLight.enabled = true;
        }
        var lines = new LineRenderer[ends.Length];
        for (int i = 0; i < ends.Length; i++)
        {
            lines[i] = GetTracer(i);
            if (lines[i] == null) continue;
            lines[i].SetPosition(0, from);
            lines[i].SetPosition(1, ends[i]);
            lines[i].enabled = true;
        }

        float t = 0f;
        float total = Mathf.Max(flashDuration, tracerDuration);
        while (t < total)
        {
            t += Time.deltaTime;
            if (flashLight != null && t >= flashDuration) flashLight.enabled = false;
            float a = 1f - Mathf.Clamp01(t / tracerDuration);
            var c = tracerColor; c.a *= a;
            foreach (var lr in lines)
            {
                if (lr == null) continue;
                lr.startColor = c; lr.endColor = new Color(c.r, c.g, c.b, 0f);
                if (t >= tracerDuration) lr.enabled = false;
            }
            yield return null;
        }
        if (flashLight != null) flashLight.enabled = false;
        foreach (var lr in lines) if (lr != null) lr.enabled = false;
    }

    void TryReload()
    {
        if (IsReloading || Ammo >= magazineSize) return;
        // Tüfek tipi silah sırttayken / çekilirken reload yapılmaz (animasyon silah elde oynar)
        if (holster != null && CurrentWeapon != null && CurrentWeapon.holdType == WeaponData.HoldType.Rifle && !holster.ReadyToFire) return;
        reloadRoutine = StartCoroutine(Reload());
    }

    IEnumerator Reload()
    {
        IsReloading = true;
        shotQueued = false;
        OnReloadStart?.Invoke();
        if (audioSource != null && reloadSound != null) audioSource.PlayOneShot(reloadSound);
        yield return new WaitForSeconds(reloadTime);
        Ammo = magazineSize;
        IsReloading = false;
        reloadRoutine = null;
    }

    void UpdateKick()
    {
        if (weaponSocket == null) return;
        kick = Mathf.MoveTowards(kick, 0f, kickRecoverSpeed * Time.deltaTime);
        float k = kick * kick; // hızlı tepme, yumuşak dönüş
        // Socket'in kendi uzayında: -Z geri, X ekseni etrafında namlu yukarı
        weaponSocket.localPosition = socketBasePos + socketBaseRot * (Vector3.back * weaponKickBack * k);
        weaponSocket.localRotation = socketBaseRot * Quaternion.Euler(-weaponKickUp * k, 0f, 0f);
    }

    void BuildEffects()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null && (fireSound != null || reloadSound != null))
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0.15f;
            audioSource.playOnAwake = false;
        }

        // Namlu alevi ışığı
        var lightGO = new GameObject("MuzzleFlashLight");
        lightGO.transform.SetParent(transform, false);
        flashLight = lightGO.AddComponent<Light>();
        flashLight.type = LightType.Point;
        flashLight.color = flashColor;
        flashLight.range = 4f;
        flashLight.intensity = 6f;
        flashLight.shadows = LightShadows.None;
        flashLight.enabled = false;

        Shader unlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");

        // Mermi izi
        var tracerGO = new GameObject("BulletTracer");
        tracerGO.transform.SetParent(transform, false);
        tracer = tracerGO.AddComponent<LineRenderer>();
        tracer.positionCount = 2;
        tracer.useWorldSpace = true;
        tracer.startWidth = 0.02f;
        tracer.endWidth = 0.005f;
        tracer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tracer.receiveShadows = false;
        tracer.sharedMaterial = tracerMaterial != null ? tracerMaterial : MakeAdditive(unlit);
        tracer.enabled = false;

        // İsabet kıvılcımı
        var sparkGO = new GameObject("HitSparks");
        sparks = sparkGO.AddComponent<ParticleSystem>();
        sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = sparks.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.05f);
        main.startColor = new Color(1f, 0.8f, 0.4f);
        main.gravityModifier = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 200;
        var emission = sparks.emission;
        emission.enabled = false;
        var shape = sparks.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.01f;
        var psr = sparkGO.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = sparkMaterial != null ? sparkMaterial : MakeAdditive(unlit);
        psr.renderMode = ParticleSystemRenderMode.Stretch;
        psr.velocityScale = 0.04f;
        psr.lengthScale = 1f;
    }

    /// <summary>URP Particles/Unlit için saydam + additive (parlayan) materyal.</summary>
    public static Material MakeAdditive(Shader shader)
    {
        var m = new Material(shader);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_BLENDMODE_ADD");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.SetColor("_BaseColor", Color.white);
        return m;
    }

    void OnGUI()
    {
        // İsabet işareti (hitmarker): crosshair etrafında kısa süreli X, kafada kırmızı
        float since = Time.time - lastHitTime;
        if (since < 0.18f)
        {
            float a = 1f - since / 0.18f;
            var old = GUI.color;
            GUI.color = lastHitWasHead ? new Color(1f, 0.25f, 0.2f, a) : new Color(1f, 1f, 1f, a);
            Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            for (int i = 0; i < 4; i++)
            {
                var m = GUI.matrix;
                GUIUtility.RotateAroundPivot(45f + 90f * i, c);
                GUI.DrawTexture(new Rect(c.x + 8f, c.y - 1f, 9f, 2f), Texture2D.whiteTexture);
                GUI.matrix = m;
            }
            GUI.color = old;
        }

        // Sağ altta mermi sayacı
        var style = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.LowerRight, fontStyle = FontStyle.Bold };
        style.normal.textColor = Ammo == 0 || IsReloading ? new Color(1f, 0.4f, 0.3f) : Color.white;
        string text = IsReloading ? "RELOAD..." : Ammo + " / " + magazineSize;
        GUI.Label(new Rect(Screen.width - 260, Screen.height - 70, 230, 50), text, style);
        if (CurrentWeapon != null)
        {
            var nameStyle = new GUIStyle(style) { fontSize = 16 };
            nameStyle.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            GUI.Label(new Rect(Screen.width - 260, Screen.height - 100, 230, 30), CurrentWeapon.displayName, nameStyle);
        }
    }
}
