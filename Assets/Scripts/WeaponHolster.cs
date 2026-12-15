using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Silah envanteri + kılıf yönetimi.
///  - Tabanca: nişan alınca kalçadan ele gelir, bırakınca kalçaya döner (siperde elde kalır).
///  - Tüfek tipi (pompalı): seçiliyken sırttan çekilir (Rifle Pull Out) ve elde taşınır (Rifle Idle),
///    nişan alınca Rifle Aim Idle. Başka silaha geçerken / H tuşuyla sırta takılır (Rifle Put Away).
///    Sırttayken nişan alırsan veya ateş edersen önce otomatik çekilir.
///  - Silah değiştirme: 1/2/.. tuşları, fare tekerleği, gamepad D-pad yukarı.
///    Seçili tüfeğin tuşuna tekrar basmak (veya H / D-pad aşağı) onu sırta takar / geri çeker.
/// Tek silahlı eski kurulum (sadece 'weapon' alanı dolu) da çalışmaya devam eder.
/// </summary>
public class WeaponHolster : MonoBehaviour
{
    public enum RifleState { Holstered, Drawing, Drawn, Holstering }

    [Header("Referanslar")]
    public TPSCharacterController character;
    [Tooltip("Varsa siperdeyken tabanca elde kalır.")]
    public CoverSystem cover;
    public PistolShooter shooter;
    public AimOffset aimOffset;
    public TPSCamera cam;
    public Animator animator;
    public MeleeKick melee;
    public TakedownSystem takedown;
    public Transform handSocket;     // sağ el altındaki WeaponSocket

    [Header("Silahlar")]
    public List<WeaponData> weapons = new List<WeaponData>();
    public int startIndex = 0;

    [Header("Eski tek silah kurulumu (weapons boşsa)")]
    public Transform weapon;
    public Transform holsterSocket;
    public Vector3 handLocalPosition = new Vector3(0f, 0.02f, 0.075f);
    public Vector3 handLocalEuler = Vector3.zero;
    public Vector3 holsterLocalPosition = Vector3.zero;
    public Vector3 holsterLocalEuler = Vector3.zero;

    [Header("Tabanca zamanlaması")]
    public float drawDelay = 0.05f;
    public float holsterDelay = 0.15f;
    [Tooltip("Silah değiştirirken yeni silahın hazır olmasına kadar geçen süre (tabanca).")]
    public float switchTime = 0.3f;

    [Header("Tüfek animasyonları")]
    public string rifleLayerName = "Rifle Upper";
    public float rifleLayerBlendSpeed = 8f;
    [Tooltip("Rifle Pull Out klibinin uzunluğu (sn, hız uygulanmadan).")]
    public float drawClipLength = 2.033f;
    public float drawSpeed = 1.4f;
    public float holsterSpeed = 1.6f;
    [Tooltip("Pull Out klibinde elin silahı kavradığı an (klip saniyesi).")]
    public float grabClipTime = 0.4f;
    [Tooltip("Rifle Put Away klibinin uzunluğu (sn, hız uygulanmadan).")]
    public float holsterClipLength = 2.3f;
    [Tooltip("Put Away klibinde silahın sırta bırakıldığı an (klip saniyesi).")]
    public float releaseClipTime = 1.27f;
    [Tooltip("Pull Out klibinin bu oranında silah hazır sayılır (ateş edilebilir).")]
    [Range(0.5f, 1f)] public float drawReadyFraction = 0.82f;
    [Tooltip("Tüfek reload klibinin uzunluğu (sn). Hız, silahın reloadTime değerine göre ayarlanır.")]
    public float reloadClipLength = 3.3f;
    [Tooltip("Silahın sırt ile el arasında yumuşak geçiş süresi.")]
    public float attachBlendTime = 0.18f;

    [Header("Seçenek")]
    public bool hideWhenHolstered = false;

    public bool InHand { get; private set; }
    public bool IsSwitching => switchTimer > 0f || pendingIndex >= 0;
    public WeaponData Current => weapons.Count > 0 ? weapons[currentIndex] : null;
    public int CurrentIndex => currentIndex;
    public RifleState CurrentRifleState => rstate;
    /// <summary>Tüfek katmanının o anki ağırlığı (0..1).</summary>
    public float RifleWeight => rifleWeight;
    /// <summary>Sol el IK ağırlığı (tüfek elde ve hazırken 1).</summary>
    public float LeftHandIKWeight => ikWeight * rifleWeight;
    /// <summary>Ateş etmeye hazır mı (silah elde, çekme/takma animasyonu bitmiş).</summary>
    public bool ReadyToFire
    {
        get
        {
            if (IsRifle(Current)) return InHand && rstate == RifleState.Drawn;
            return InHand && switchTimer <= 0f;
        }
    }
    public event System.Action<WeaponData> OnWeaponChanged;

    int currentIndex;
    int pendingIndex = -1;
    float timer, switchTimer;
    int rifleLayer = -1;
    float rifleWeight, ikWeight;

    // Tüfek durum makinesi
    RifleState rstate = RifleState.Holstered;
    float rtimer;
    bool rifleWanted;

    // Sırt <-> el yumuşak geçiş
    Transform blendObj;
    Vector3 blendFromPos, blendToPos;
    Quaternion blendFromRot, blendToRot;
    float blendT = 1f;

    static readonly int RifleAimHash = Animator.StringToHash("RifleAim");
    static readonly int RifleDrawHash = Animator.StringToHash("RifleDraw");
    static readonly int RifleHolsterHash = Animator.StringToHash("RifleHolster");
    static readonly int RifleDrawSpeedHash = Animator.StringToHash("RifleDrawSpeed");
    static readonly int RifleHolsterSpeedHash = Animator.StringToHash("RifleHolsterSpeed");
    static readonly int ReloadHash = Animator.StringToHash("Reload");
    static readonly int ReloadSpeedHash = Animator.StringToHash("ReloadSpeed");
    readonly HashSet<int> animParams = new HashSet<int>();

    float DrawDuration => drawClipLength / Mathf.Max(0.01f, drawSpeed);
    float HolsterDuration => holsterClipLength / Mathf.Max(0.01f, holsterSpeed);

    static bool IsRifle(WeaponData w) => w != null && w.holdType == WeaponData.HoldType.Rifle;

    void Awake()
    {
        if (character == null) character = GetComponentInParent<TPSCharacterController>();
        if (cover == null) cover = GetComponent<CoverSystem>();
        if (shooter == null) shooter = GetComponent<PistolShooter>();
        if (aimOffset == null) aimOffset = GetComponent<AimOffset>();
        if (melee == null) melee = GetComponent<MeleeKick>();
        if (takedown == null) takedown = GetComponent<TakedownSystem>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (cam == null && Camera.main != null) cam = Camera.main.GetComponent<TPSCamera>();
        weapons.RemoveAll(w => w == null);
        if (shooter != null) shooter.OnReloadStart += HandleReloadStart;
        if (animator != null)
        {
            rifleLayer = animator.GetLayerIndex(rifleLayerName);
            foreach (var p in animator.parameters) animParams.Add(p.nameHash);
        }
    }

    void Start()
    {
        currentIndex = Mathf.Clamp(startIndex, 0, Mathf.Max(0, weapons.Count - 1));
        foreach (var w in weapons) PlaceInHolster(w);
        if (Current != null) ActivateCurrent();
        if (!IsRifle(Current)) Apply(character != null && character.IsAiming);
    }

    void Update()
    {
        var kb = Keyboard.current;
        var ms = Mouse.current;
        var gp = Gamepad.current;

        if (IsRifle(Current) && ((kb != null && kb.hKey.wasPressedThisFrame) || (gp != null && gp.dpad.down.wasPressedThisFrame)))
            ToggleRifle();

        if (weapons.Count < 2) return;
        if (kb != null)
        {
            for (int i = 0; i < weapons.Count; i++)
            {
                int slot = weapons[i].slot;
                if (slot >= 1 && slot <= 9 && kb[(Key)((int)Key.Digit1 + slot - 1)].wasPressedThisFrame) { Select(i); return; }
            }
        }
        if (ms != null && Cursor.lockState == CursorLockMode.Locked)
        {
            float s = ms.scroll.ReadValue().y;
            if (s > 0.1f) { Select((currentIndex + 1) % weapons.Count); return; }
            if (s < -0.1f) { Select((currentIndex - 1 + weapons.Count) % weapons.Count); return; }
        }
        if (gp != null && gp.dpad.up.wasPressedThisFrame) Select((currentIndex + 1) % weapons.Count);
    }

    void OnDestroy()
    {
        if (shooter != null) shooter.OnReloadStart -= HandleReloadStart;
    }

    void HandleReloadStart()
    {
        var w = Current;
        if (!IsRifle(w) || rstate != RifleState.Drawn) return;
        SetFloat(ReloadSpeedHash, reloadClipLength / Mathf.Max(0.1f, w.reloadTime));
        SetTrigger(ReloadHash);
    }

    /// <summary>Seçili tüfeği sırta tak / sırttan çek.</summary>
    public void ToggleRifle()
    {
        if (!IsRifle(Current) || pendingIndex >= 0) return;
        rifleWanted = !(rstate == RifleState.Drawn || rstate == RifleState.Drawing);
    }

    /// <summary>Listedeki sıraya göre silah seç.</summary>
    public void Select(int index)
    {
        if (index < 0 || index >= weapons.Count) return;
        if (index == currentIndex)
        {
            if (pendingIndex >= 0) { pendingIndex = -1; rifleWanted = true; } // geçişten vazgeç
            else if (IsRifle(Current)) ToggleRifle();
            return;
        }
        // Tüfek elde/yolda: önce sırta takılsın, sonra geçilsin
        if (IsRifle(Current) && rstate != RifleState.Holstered)
        {
            pendingIndex = index;
            rifleWanted = false;
            return;
        }
        DoSelect(index);
    }

    /// <summary>Yuva numarasına (1, 2, ...) göre silah seç.</summary>
    public void SelectSlot(int slot)
    {
        for (int i = 0; i < weapons.Count; i++)
            if (weapons[i].slot == slot) { Select(i); return; }
    }

    void DoSelect(int index)
    {
        PlaceInHolster(Current); // eski silah kılıfına
        InHand = false;
        timer = 0f;
        pendingIndex = -1;
        currentIndex = index;
        switchTimer = switchTime;
        ActivateCurrent();
        if (IsRifle(Current)) { rstate = RifleState.Holstered; rifleWanted = true; }
    }

    void ActivateCurrent()
    {
        var w = Current;
        if (shooter != null) shooter.ApplyWeapon(w);
        if (aimOffset != null && w.muzzle != null) aimOffset.muzzle = w.muzzle;
        if (cam != null) cam.crosshairExtra = w.crosshairExtra;
        OnWeaponChanged?.Invoke(w);
    }

    void LateUpdate()
    {
        if (character == null) return;
        float dt = Time.deltaTime;
        if (switchTimer > 0f) switchTimer -= dt;

        var cur = Current;
        if (IsRifle(cur)) UpdateRifle(cur, dt);
        else UpdatePistol(cur);

        UpdateRifleLayer(cur, dt);
        UpdateAttachBlend(dt);
    }

    // ================= Tabanca =================
    void UpdatePistol(WeaponData cur)
    {
        bool coverHold = cover != null && cover.InCover;
        bool wantHand = (character.IsAiming || coverHold) && switchTimer <= 0f;
        if (cur == null && weapon == null) return;
        if (wantHand == InHand) { timer = 0f; return; }
        timer += Time.deltaTime;
        if (timer >= (wantHand ? drawDelay : holsterDelay)) Apply(wantHand);
    }

    // ================= Tüfek =================
    void UpdateRifle(WeaponData cur, float dt)
    {
        if (pendingIndex >= 0) rifleWanted = false;
        else if (character.IsAiming) rifleWanted = true; // sırttayken nişan / ateş: otomatik çek

        switch (rstate)
        {
            case RifleState.Holstered:
                if (pendingIndex >= 0) { DoSelect(pendingIndex); return; }
                if (rifleWanted && switchTimer <= 0f) StartDraw();
                break;

            case RifleState.Drawing:
                rtimer += dt;
                if (!InHand && rtimer >= grabClipTime / drawSpeed) AttachToHand(cur);
                if (rtimer >= DrawDuration * drawReadyFraction)
                {
                    if (!InHand) AttachToHand(cur);
                    rstate = RifleState.Drawn;
                }
                break;

            case RifleState.Drawn:
                if (!rifleWanted) StartHolster();
                break;

            case RifleState.Holstering:
                rtimer += dt;
                float release = releaseClipTime / holsterSpeed;
                if (InHand && rtimer >= release) AttachToBack(cur);
                if (rtimer >= HolsterDuration * 0.95f)
                {
                    if (InHand) AttachToBack(cur);
                    rstate = RifleState.Holstered;
                }
                break;
        }
    }

    void StartDraw()
    {
        rstate = RifleState.Drawing;
        rtimer = 0f;
        SetFloat(RifleDrawSpeedHash, drawSpeed);
        SetTrigger(RifleDrawHash);
    }

    void StartHolster()
    {
        rstate = RifleState.Holstering;
        rtimer = 0f;
        SetFloat(RifleHolsterSpeedHash, holsterSpeed);
        SetTrigger(RifleHolsterHash);
    }

    void AttachToHand(WeaponData w)
    {
        InHand = true;
        BeginBlend(w.transform, handSocket, w.handLocalPosition, Quaternion.Euler(w.handLocalEuler));
        SetVisible(w.transform, true);
    }

    void AttachToBack(WeaponData w)
    {
        InHand = false;
        if (w.holsterSocket != null)
            BeginBlend(w.transform, w.holsterSocket, w.holsterLocalPosition, Quaternion.Euler(w.holsterLocalEuler));
        SetVisible(w.transform, !hideWhenHolstered);
    }

    void BeginBlend(Transform obj, Transform newParent, Vector3 toPos, Quaternion toRot)
    {
        obj.SetParent(newParent, true); // dünya pozunu koru, oradan hedefe kay
        blendObj = obj;
        blendFromPos = obj.localPosition; blendFromRot = obj.localRotation;
        blendToPos = toPos; blendToRot = toRot;
        blendT = attachBlendTime > 0f ? 0f : 1f;
        if (blendT >= 1f) { obj.localPosition = toPos; obj.localRotation = toRot; }
    }

    void UpdateAttachBlend(float dt)
    {
        if (blendObj == null || blendT >= 1f) return;
        blendT = Mathf.Min(1f, blendT + dt / attachBlendTime);
        float k = blendT * blendT * (3f - 2f * blendT);
        blendObj.localPosition = Vector3.Lerp(blendFromPos, blendToPos, k);
        blendObj.localRotation = Quaternion.Slerp(blendFromRot, blendToRot, k);
    }

    void UpdateRifleLayer(WeaponData cur, float dt)
    {
        bool rifle = IsRifle(cur);
        bool kicking = (melee != null && melee.IsKicking) || (takedown != null && takedown.InMeleePhase);
        float target = rifle && rstate != RifleState.Holstered && !kicking ? 1f : 0f;
        if (rifleLayer >= 0 && animator != null)
        {
            rifleWeight = Mathf.MoveTowards(rifleWeight, target, rifleLayerBlendSpeed * dt);
            animator.SetLayerWeight(rifleLayer, rifleWeight);
        }
        else rifleWeight = target;

        SetBool(RifleAimHash, rifle && rstate == RifleState.Drawn && character.IsAiming);
        bool reloading = shooter != null && shooter.IsReloading;
        float ikTarget = rifle && rstate == RifleState.Drawn && InHand && !kicking && !reloading ? 1f : 0f;
        ikWeight = Mathf.MoveTowards(ikWeight, ikTarget, 6f * dt);
    }

    // ================= Yerleştirme =================
    void Apply(bool toHand)
    {
        InHand = toHand;
        timer = 0f;

        var cur = Current;
        if (cur != null)
        {
            if (toHand) PlaceInHand(cur);
            else PlaceInHolster(cur);
            return;
        }

        // Eski tek silah kurulumu
        if (weapon == null) return;
        Transform target = toHand ? handSocket : holsterSocket;
        if (target != null)
        {
            weapon.SetParent(target, false);
            weapon.localPosition = toHand ? handLocalPosition : holsterLocalPosition;
            weapon.localRotation = Quaternion.Euler(toHand ? handLocalEuler : holsterLocalEuler);
        }
        SetVisible(weapon, toHand || !hideWhenHolstered);
    }

    void PlaceInHand(WeaponData w)
    {
        if (w == null || handSocket == null) return;
        if (blendObj == w.transform) blendT = 1f;
        w.transform.SetParent(handSocket, false);
        w.transform.localPosition = w.handLocalPosition;
        w.transform.localRotation = Quaternion.Euler(w.handLocalEuler);
        SetVisible(w.transform, true);
    }

    void PlaceInHolster(WeaponData w)
    {
        if (w == null) return;
        if (blendObj == w.transform) blendT = 1f;
        if (w.holsterSocket != null)
        {
            w.transform.SetParent(w.holsterSocket, false);
            w.transform.localPosition = w.holsterLocalPosition;
            w.transform.localRotation = Quaternion.Euler(w.holsterLocalEuler);
        }
        SetVisible(w.transform, !hideWhenHolstered);
    }

    static void SetVisible(Transform t, bool on)
    {
        foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = on;
    }

    void SetTrigger(int h) { if (animator != null && animParams.Contains(h)) animator.SetTrigger(h); }
    void SetBool(int h, bool v) { if (animator != null && animParams.Contains(h)) animator.SetBool(h, v); }
    void SetFloat(int h, float v) { if (animator != null && animParams.Contains(h)) animator.SetFloat(h, v); }
}
