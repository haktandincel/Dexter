using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Fortnite / GTA tarzı üçüncü şahıs karakter kontrolcüsü.
/// - Kameraya göre hareket, karakter hareket yönüne döner
/// - Nişan alırken (sağ tık / sol tetik) kameraya kilitlenip strafe yapar
/// - Yürü / koş / depar / çömel, analog stick desteği
/// - Coyote time + jump buffer + değişken zıplama yüksekliği
/// Gereken: CharacterController (otomatik eklenir), Input System paketi.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class TPSCharacterController : MonoBehaviour
{
    [Header("Referanslar")]
    public TPSCamera cam;
    public Animator animator;

    [Header("Hız (m/s)")]
    public float walkSpeed = 2f;      // Sol Alt basılıyken
    public float runSpeed = 5f;       // varsayılan (Fortnite gibi koşarak başlar)
    public float sprintSpeed = 7.5f;  // Sol Shift / sol stick'e basma
    public float crouchSpeed = 2.2f;
    public float aimSpeed = 3f;

    [Header("İvme")]
    public float acceleration = 35f;
    public float deceleration = 45f;
    [Range(0f, 1f)] public float airControl = 0.35f;

    [Header("Dönüş")]
    public float rotationSmoothTime = 0.09f;
    public float aimRotationSmoothTime = 0.03f;

    [Header("Zıplama / Yerçekimi")]
    public float jumpHeight = 1.25f;
    public float gravity = -22f;
    public float fallGravityMultiplier = 1.7f;   // düşerken daha ağır
    public float lowJumpMultiplier = 2.2f;       // tuşu erken bırakınca kısa zıplama
    public float coyoteTime = 0.12f;
    public float jumpBufferTime = 0.15f;
    public float terminalVelocity = -45f;

    [Header("Çömelme")]
    public float standHeight = 1.8f;
    public float crouchHeight = 1.1f;
    public float crouchTransitionSpeed = 8f;
    public LayerMask ceilingMask = ~0;

    [Header("Fizik")]
    public float pushPower = 2f; // rigidbody'leri itme

    [Header("İniş tahmini")]
    public LayerMask groundMask = ~0;
    public float groundCheckDistance = 20f; // aşağı doğru en fazla bu kadar bakılır

    // Dışarıdan okunabilir durumlar (kamera, silah, animasyon için)
    public bool IsGrounded { get; private set; }
    public bool IsSprinting { get; private set; }
    public bool IsCrouching { get; private set; }
    public bool IsAiming { get; private set; }
    /// <summary>Oyuncu nişan tuşunu şu an basılı tutuyor mu (hip-fire isteğinden bağımsız).</summary>
    public bool AimHeld => aimHeld;
    public Vector3 Velocity => horizontalVelocity + Vector3.up * verticalVelocity;

    // ---- Dış sistemler (siper vb.) için kontrol noktaları ----
    /// <summary>Ham hareket girdisi (-1..1).</summary>
    public Vector2 MoveInput => moveInput;
    /// <summary>Kameraya göre dünya uzayında hareket yönü (büyüklüğü = stick büyüklüğü).</summary>
    public Vector3 InputDirection => inputDir;
    public bool SprintHeld => sprintHeld;
    /// <summary>true iken yatay hızı overrideVelocity belirler (girdi yok sayılır).</summary>
    [System.NonSerialized] public bool overrideMovement;
    [System.NonSerialized] public Vector3 overrideVelocity;
    /// <summary>true iken (nişan almıyorsa) karakter overrideYaw yönüne döner.</summary>
    [System.NonSerialized] public bool overrideRotation;
    [System.NonSerialized] public float overrideYaw;
    /// <summary>true iken zıplama girdisi yok sayılır (ör. tekme sırasında).</summary>
    [System.NonSerialized] public bool blockJump;
    /// <summary>true iken nişan alınamaz (infaz/yakın dövüş animasyonları sırasında).</summary>
    [System.NonSerialized] public bool suppressAim;
    /// <summary>true iken karakter çömelik tutulur; false olunca (zorla çömeltildiyse) kalkar.</summary>
    public bool ForceCrouch { get; set; }
    bool crouchForced;
    /// <summary>Düşerken zemine çarpmaya kalan tahmini süre (sn). Yerdeyken veya yükselirken 99.</summary>
    public float TimeToGround { get; private set; } = 99f;

    CharacterController cc;
    Vector3 horizontalVelocity;
    float verticalVelocity;
    float rotationVelocity;
    float lastGroundedTime = -10f;
    float lastJumpPressedTime = -10f;
    bool jumpedThisFrame;
    float aimRequestUntil;
    bool prevAimHeld;

    // input
    Vector2 moveInput;
    bool jumpPressed, jumpHeld, crouchPressed, sprintHeld, walkHeld, aimHeld, gamepadSprintLatch;

    readonly Collider[] overlapBuffer = new Collider[16];
    readonly RaycastHit[] groundHits = new RaycastHit[8];

    // Animator parametreleri (olmayanlar sessizce atlanır)
    static readonly int SpeedHash = Animator.StringToHash("Speed");
    static readonly int MoveXHash = Animator.StringToHash("MoveX");
    static readonly int MoveYHash = Animator.StringToHash("MoveY");
    static readonly int GroundedHash = Animator.StringToHash("Grounded");
    static readonly int JumpHash = Animator.StringToHash("Jump");
    static readonly int CrouchHash = Animator.StringToHash("Crouch");
    static readonly int AimHash = Animator.StringToHash("Aim");
    static readonly int SprintHash = Animator.StringToHash("Sprint");
    static readonly int VertVelHash = Animator.StringToHash("VerticalVelocity");
    static readonly int TimeToGroundHash = Animator.StringToHash("TimeToGround");
    readonly HashSet<int> animParams = new HashSet<int>();

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        if (cam == null && Camera.main != null) cam = Camera.main.GetComponent<TPSCamera>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null)
            foreach (var p in animator.parameters) animParams.Add(p.nameHash);

        cc.height = standHeight;
        cc.center = new Vector3(0f, standHeight * 0.5f, 0f);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        jumpedThisFrame = false;

        ReadInput();

        HandleCrouch(dt);
        HandleGroundAndJump(dt);
        HandleMovement(dt);
        HandleRotation();

        cc.Move((horizontalVelocity + Vector3.up * verticalVelocity) * dt);

        // Kafayı tavana vurunca yukarı hızı sıfırla
        if ((cc.collisionFlags & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
            verticalVelocity = 0f;

        UpdateTimeToGround();
        UpdateAnimator(dt);
    }

    // ---------------- İNİŞ TAHMİNİ ----------------
    // Land animasyonu yere değmeden biraz önce başlasın diye çarpmaya kalan süreyi hesaplar.
    void UpdateTimeToGround()
    {
        TimeToGround = 99f;
        if (IsGrounded || verticalVelocity >= 0f) return;

        float r = cc.radius * 0.9f;
        Vector3 origin = transform.position + Vector3.up * (cc.radius + 0.05f);
        int n = Physics.SphereCastNonAlloc(origin, r, Vector3.down, groundHits, groundCheckDistance, groundMask, QueryTriggerInteraction.Ignore);

        float dist = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (groundHits[i].collider.transform.IsChildOf(transform)) continue;
            if (groundHits[i].distance <= 0f) continue;
            dist = Mathf.Min(dist, groundHits[i].distance);
        }
        if (dist == float.MaxValue) return;

        // Ayak tabanı ile zemin arası (küre başlangıç ofsetini düş)
        float gap = Mathf.Max(0f, dist - (cc.radius - r) - 0.05f);

        // d = v*t + 0.5*g*t^2  ->  t
        float v = -verticalVelocity;
        float g = -gravity * fallGravityMultiplier;
        TimeToGround = (-v + Mathf.Sqrt(v * v + 2f * g * gap)) / g;
    }

    /// <summary>Nişan tuşuna basılmasa bile karakteri bir süre nişan moduna sokar (hip-fire için).</summary>
    public void RequestAim(float duration)
    {
        aimRequestUntil = Mathf.Max(aimRequestUntil, Time.time + duration);
    }

    // ---------------- INPUT ----------------
    void ReadInput()
    {
        var kb = Keyboard.current;
        var ms = Mouse.current;
        var gp = Gamepad.current;

        moveInput = Vector2.zero;
        jumpPressed = jumpHeld = crouchPressed = sprintHeld = walkHeld = aimHeld = false;

        if (kb != null)
        {
            moveInput += new Vector2(
                (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f),
                (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f));
            jumpPressed |= kb.spaceKey.wasPressedThisFrame;
            jumpHeld |= kb.spaceKey.isPressed;
            crouchPressed |= kb.cKey.wasPressedThisFrame || kb.leftCtrlKey.wasPressedThisFrame;
            sprintHeld |= kb.leftShiftKey.isPressed;
            walkHeld |= kb.leftAltKey.isPressed;
        }

        if (ms != null) aimHeld |= ms.rightButton.isPressed;

        if (gp != null)
        {
            moveInput += gp.leftStick.ReadValue();
            jumpPressed |= gp.buttonSouth.wasPressedThisFrame;
            jumpHeld |= gp.buttonSouth.isPressed;
            crouchPressed |= gp.buttonEast.wasPressedThisFrame;
            aimHeld |= gp.leftTrigger.isPressed;
            if (gp.leftStickButton.wasPressedThisFrame) gamepadSprintLatch = true;
        }

        moveInput = Vector2.ClampMagnitude(moveInput, 1f);

        // Gamepad depar'ı stick bırakılınca biter (Fortnite/GTA davranışı)
        if (moveInput.sqrMagnitude < 0.04f) gamepadSprintLatch = false;
        sprintHeld |= gamepadSprintLatch;
    }

    // ---------------- ÇÖMELME ----------------
    void HandleCrouch(float dt)
    {
        if (crouchPressed && !overrideMovement)
        {
            if (IsCrouching) { if (CanStand()) IsCrouching = false; }
            else if (IsGrounded) IsCrouching = true;
        }

        // Depara basınca ayağa kalk
        if (IsCrouching && !ForceCrouch && sprintHeld && moveInput.sqrMagnitude > 0.25f && CanStand())
            IsCrouching = false;

        // Siper gibi sistemlerin zorla çömeltmesi
        if (ForceCrouch)
        {
            if (!IsCrouching && IsGrounded) { IsCrouching = true; crouchForced = true; }
        }
        else if (crouchForced)
        {
            crouchForced = false;
            if (IsCrouching && CanStand()) IsCrouching = false;
        }

        float targetH = IsCrouching ? crouchHeight : standHeight;
        if (!Mathf.Approximately(cc.height, targetH))
        {
            cc.height = Mathf.MoveTowards(cc.height, targetH, crouchTransitionSpeed * dt);
            cc.center = new Vector3(0f, cc.height * 0.5f, 0f);
        }
    }

    bool CanStand()
    {
        float r = cc.radius * 0.9f;
        Vector3 p = transform.position;
        Vector3 bottom = p + Vector3.up * (cc.radius + 0.1f);
        Vector3 top = p + Vector3.up * (standHeight - cc.radius);
        int n = Physics.OverlapCapsuleNonAlloc(bottom, top, r, overlapBuffer, ceilingMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (overlapBuffer[i].transform.IsChildOf(transform)) continue; // kendi collider'ımız
            return false;
        }
        return true;
    }

    // ---------------- ZEMİN + ZIPLAMA ----------------
    void HandleGroundAndJump(float dt)
    {
        IsGrounded = cc.isGrounded;

        if (IsGrounded)
        {
            lastGroundedTime = Time.time;
            if (verticalVelocity < 0f) verticalVelocity = -2f; // zemine yapışık kal
        }

        if (jumpPressed && !blockJump) lastJumpPressedTime = Time.time;

        bool coyoteOk = Time.time - lastGroundedTime <= coyoteTime;
        bool bufferOk = Time.time - lastJumpPressedTime <= jumpBufferTime;

        if (coyoteOk && bufferOk && verticalVelocity <= 0.01f)
        {
            bool blocked = false;
            if (IsCrouching)
            {
                if (CanStand()) IsCrouching = false;
                else blocked = true;
            }

            if (!blocked)
            {
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                lastGroundedTime = -10f;
                lastJumpPressedTime = -10f;
                jumpedThisFrame = true;
                IsGrounded = false;
            }
        }

        // Yerçekimi
        if (!IsGrounded || verticalVelocity > 0f)
        {
            float g = gravity;
            if (verticalVelocity < 0f) g *= fallGravityMultiplier;
            else if (verticalVelocity > 0f && !jumpHeld) g *= lowJumpMultiplier;

            verticalVelocity = Mathf.Max(verticalVelocity + g * dt, terminalVelocity);
        }
    }

    // ---------------- HAREKET ----------------
    Vector3 inputDir;

    void HandleMovement(float dt)
    {
        // Nişan tuşu bırakıldığı an bekleyen hip-fire isteğini iptal et (gecikmesiz bırakma)
        if (prevAimHeld && !aimHeld) aimRequestUntil = 0f;
        prevAimHeld = aimHeld;
        if (suppressAim) aimRequestUntil = 0f;
        IsAiming = !suppressAim && (aimHeld || Time.time < aimRequestUntil);

        Vector3 camF = cam != null ? cam.PlanarForward : transform.forward;
        Vector3 camR = Vector3.Cross(Vector3.up, camF);
        inputDir = camF * moveInput.y + camR * moveInput.x; // büyüklüğü = stick büyüklüğü (analog)
        float inputMag = inputDir.magnitude;

        if (overrideMovement)
        {
            IsSprinting = false;
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, overrideVelocity, acceleration * dt);
            return;
        }

        IsSprinting = sprintHeld && !IsAiming && !IsCrouching && inputMag > 0.5f;

        float maxSpeed =
            IsCrouching ? crouchSpeed :
            IsAiming ? aimSpeed :
            IsSprinting ? sprintSpeed :
            walkHeld ? walkSpeed :
            runSpeed;

        Vector3 target = inputDir * maxSpeed;
        float rate = inputMag > 0.01f ? acceleration : deceleration;
        if (!IsGrounded) rate *= airControl;

        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, rate * dt);
    }

    void HandleRotation()
    {
        float targetYaw;
        float smooth;

        if (IsAiming && cam != null)
        {
            // Nişan: kameranın baktığı yöne kilitlen, strafe
            targetYaw = cam.Yaw;
            smooth = aimRotationSmoothTime;
        }
        else if (overrideRotation)
        {
            targetYaw = overrideYaw;
            smooth = rotationSmoothTime;
        }
        else if (inputDir.sqrMagnitude > 0.0001f)
        {
            // Serbest: hareket yönüne dön
            targetYaw = Mathf.Atan2(inputDir.x, inputDir.z) * Mathf.Rad2Deg;
            smooth = rotationSmoothTime;
        }
        else return;

        float yaw = Mathf.SmoothDampAngle(transform.eulerAngles.y, targetYaw, ref rotationVelocity, smooth);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    // ---------------- ANİMASYON ----------------
    void UpdateAnimator(float dt)
    {
        if (animator == null) return;

        Vector3 local = transform.InverseTransformDirection(horizontalVelocity);

        SetFloat(SpeedHash, horizontalVelocity.magnitude, dt);
        SetFloat(MoveXHash, local.x, dt);
        SetFloat(MoveYHash, local.z, dt);
        SetFloat(VertVelHash, verticalVelocity, 0f);
        SetFloat(TimeToGroundHash, TimeToGround, 0f);
        SetBool(GroundedHash, IsGrounded);
        SetBool(CrouchHash, IsCrouching);
        SetBool(AimHash, IsAiming);
        SetBool(SprintHash, IsSprinting);
        if (jumpedThisFrame && animParams.Contains(JumpHash)) animator.SetTrigger(JumpHash);
    }

    void SetFloat(int hash, float v, float dt)
    {
        if (!animParams.Contains(hash)) return;
        if (dt > 0f) animator.SetFloat(hash, v, 0.1f, dt);
        else animator.SetFloat(hash, v);
    }

    void SetBool(int hash, bool v)
    {
        if (animParams.Contains(hash)) animator.SetBool(hash, v);
    }

    // ---------------- FİZİK ETKİLEŞİMİ ----------------
    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        var rb = hit.collider.attachedRigidbody;
        if (rb == null || rb.isKinematic || hit.moveDirection.y < -0.3f) return;
        Vector3 push = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z);
        rb.AddForce(push * pushPower, ForceMode.Impulse);
    }
}
