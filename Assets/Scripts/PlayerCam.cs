using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Omuz üstü (over-the-shoulder) TPS kamera.
/// - Mouse / sağ stick ile orbit
/// - Nişan alırken yakınlaşma + FOV daralması, depar'da FOV genişlemesi
/// - V / sağ stick'e basma ile omuz değiştirme
/// - Duvar çarpışması (önce omuza, sonra geriye sphere cast)
/// - Ekran ortasında crosshair
/// Bu script'i Main Camera'ya ekle, Target'a oyuncuyu sürükle.
/// </summary>
[RequireComponent(typeof(Camera))]
public class TPSCamera : MonoBehaviour
{
    [Header("Hedef")]
    public Transform target;
    public float pivotHeight = 1.6f;
    public float crouchPivotHeight = 1.1f;
    public float followSmoothTime = 0.05f;

    [Header("Mesafe & Omuz")]
    public float distance = 3.2f;
    public float aimDistance = 1.5f;
    public float shoulderOffset = 0.55f;
    public float aimShoulderOffset = 0.65f;
    public bool startOnRightShoulder = true;
    public float transitionSpeed = 12f;

    [Header("Bakış")]
    public float mouseSensitivity = 0.1f;     // derece / piksel
    public float gamepadSensitivity = 220f;   // derece / saniye
    [Range(0.1f, 1f)] public float aimSensitivityMultiplier = 0.55f;
    public bool invertY = false;
    public float minPitch = -45f;
    public float maxPitch = 70f;

    [Header("FOV")]
    public float normalFov = 60f;
    public float aimFov = 42f;
    public float sprintFov = 68f;
    public float fovSpeed = 8f;

    [Header("Sarsıntı")]
    [Tooltip("Tam sarsıntıda en fazla dönme (derece)")]
    public float shakeMaxAngle = 3.5f;
    [Tooltip("Tam sarsıntıda en fazla kayma (m)")]
    public float shakeMaxOffset = 0.07f;
    public float shakeFrequency = 22f;
    [Tooltip("Sarsıntının saniyede sönme miktarı")]
    public float shakeDecay = 2.8f;
    [Tooltip("FOV vuruşunun sönme hızı")]
    public float fovPunchDecay = 14f;
    float trauma, fovPunchAmount, shakeSeed;

    [Header("Çarpışma")]
    public LayerMask collisionMask = ~0;
    public float collisionRadius = 0.2f;
    public float collisionRecoverSpeed = 6f;
    [Tooltip("Kamera bir objenin içine girerse karaktere doğru bu yarıçapla dışarı itilir.")]
    public float overlapRadius = 0.15f;
    [Tooltip("Kameranın yakın kesme düzlemi; büyük olursa yakın objeler ekranı kesip kaplar.")]
    public float nearClip = 0.05f;
    readonly Collider[] overlapBuf = new Collider[8];

    [Header("Diğer")]
    public bool lockCursor = true;
    public bool showCrosshair = true;
    public Color crosshairColor = Color.white;

    public float Yaw { get; private set; }
    public float Pitch { get; private set; }
    public bool IsRightShoulder => sideSign > 0f;
    /// <summary>Kameranın yatay ileri yönü (karakter hareketi için).</summary>
    public Vector3 PlanarForward => Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
    /// <summary>Ekran ortasından çıkan ışın (silah atışı için).</summary>
    public Ray AimRay => cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

    Camera cam;
    TPSCharacterController player;
    Vector3 pivot, pivotVelocity;
    float currentDistance, currentSide, currentCollisionDistance;
    float sideSign = 1f;
    float recoilKick; // crosshair'in ateş sonrası açılması (piksel)
    /// <summary>Aktif silahın crosshair açıklığı (pompalıda geniş).</summary>
    [System.NonSerialized] public float crosshairExtra;
    readonly RaycastHit[] hits = new RaycastHit[16];

    void Awake()
    {
        cam = GetComponent<Camera>();
    }

    void Start()
    {
        if (target == null)
        {
            Debug.LogWarning("TPSCamera: Target atanmadı.");
            enabled = false;
            return;
        }

        player = target.GetComponent<TPSCharacterController>();
        sideSign = startOnRightShoulder ? 1f : -1f;
        Yaw = target.eulerAngles.y;
        Pitch = 10f;
        pivot = target.position + Vector3.up * pivotHeight;
        currentDistance = currentCollisionDistance = distance;
        currentSide = shoulderOffset * sideSign;
        cam.fieldOfView = normalFov;
        if (cam.nearClipPlane > nearClip) cam.nearClipPlane = nearClip;

        if (lockCursor) SetCursorLocked(true);
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        recoilKick = Mathf.MoveTowards(recoilKick, 0f, 40f * dt);
        bool aiming = player != null && player.IsAiming;
        bool sprinting = player != null && player.IsSprinting;
        bool crouching = player != null && player.IsCrouching;

        HandleCursor();
        ReadLook(aiming);
        HandleShoulderSwap();

        // Pivot takibi (hafif gecikme = sinematik his)
        float h = crouching ? crouchPivotHeight : pivotHeight;
        pivot = Vector3.SmoothDamp(pivot, target.position + Vector3.up * h, ref pivotVelocity, followSmoothTime);

        // Mesafe & omuz geçişi
        float t = 1f - Mathf.Exp(-transitionSpeed * dt);
        currentDistance = Mathf.Lerp(currentDistance, aiming ? aimDistance : distance, t);
        currentSide = Mathf.Lerp(currentSide, sideSign * (aiming ? aimShoulderOffset : shoulderOffset), t);

        Quaternion rot = Quaternion.Euler(Pitch, Yaw, 0f);
        Vector3 right = Quaternion.Euler(0f, Yaw, 0f) * Vector3.right;

        // 1) Pivot -> omuz (yan duvar kontrolü)
        Vector3 shoulderTarget = pivot + right * currentSide;
        Vector3 toShoulder = shoulderTarget - pivot;
        Vector3 shoulder = pivot;
        if (toShoulder.sqrMagnitude > 0.0001f)
        {
            float d = SafeDistance(pivot, toShoulder.normalized, toShoulder.magnitude);
            shoulder = pivot + toShoulder.normalized * d;
        }

        // 2) Omuz -> geri (arka duvar kontrolü)
        Vector3 back = rot * Vector3.back;
        float allowed = SafeDistance(shoulder, back, currentDistance);
        if (allowed < currentCollisionDistance)
            currentCollisionDistance = allowed; // içeri anında gir (duvar içinden görmemek için)
        else
            currentCollisionDistance = Mathf.Lerp(currentCollisionDistance, allowed, 1f - Mathf.Exp(-collisionRecoverSpeed * dt));

        Vector3 camPos = shoulder + back * currentCollisionDistance;

        // 3) Kafa -> kamera görüş çizgisi: arada bir obje karakteri saklıyorsa kamerayı öne al
        Vector3 toCam = camPos - pivot;
        float camLen = toCam.magnitude;
        if (camLen > 0.01f)
        {
            float d = SafeDistance(pivot, toCam / camLen, camLen);
            if (d < camLen - 0.01f)
            {
                camPos = pivot + toCam / camLen * d;
                currentCollisionDistance = Mathf.Min(currentCollisionDistance, Vector3.Distance(shoulder, camPos));
            }
        }

        // 4) Hâlâ bir objenin içindeyse (spherecast başlangıçta iç içeyken kaçırır) karaktere doğru it
        camPos = PushOutOfGeometry(camPos, pivot);

        // Sarsıntı (trauma^2: küçük değerler hafif, büyükler sert)
        if (trauma > 0f)
        {
            float k = trauma * trauma;
            float tt = Time.time * shakeFrequency;
            float n1 = Mathf.PerlinNoise(shakeSeed, tt) * 2f - 1f;
            float n2 = Mathf.PerlinNoise(shakeSeed + 10f, tt) * 2f - 1f;
            float n3 = Mathf.PerlinNoise(shakeSeed + 20f, tt) * 2f - 1f;
            rot = rot * Quaternion.Euler(-Mathf.Abs(n1) * shakeMaxAngle * k, n2 * shakeMaxAngle * 0.6f * k, n3 * shakeMaxAngle * 0.8f * k);
            camPos += (rot * new Vector3(n2, n3, -Mathf.Abs(n1))) * shakeMaxOffset * k;
            trauma = Mathf.MoveTowards(trauma, 0f, shakeDecay * dt);
        }

        transform.SetPositionAndRotation(camPos, rot);

        // FOV
        float targetFov = aiming ? aimFov : sprinting ? sprintFov : normalFov;
        float baseFov = cam.fieldOfView - lastFovPunch;
        baseFov = Mathf.Lerp(baseFov, targetFov, 1f - Mathf.Exp(-fovSpeed * dt));
        fovPunchAmount = Mathf.Lerp(fovPunchAmount, 0f, 1f - Mathf.Exp(-fovPunchDecay * dt));
        lastFovPunch = fovPunchAmount;
        cam.fieldOfView = baseFov + fovPunchAmount;
    }

    float lastFovPunch;

    /// <summary>Kamerayı bir noktaya çevirir (infazda nişanı hedefe kilitlemek için).</summary>
    public void LookAt(Vector3 worldPoint, float sharpness = 18f)
    {
        Vector3 d = worldPoint - transform.position;
        if (d.sqrMagnitude < 1e-4f) return;
        float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        float pitch = -Mathf.Asin(Mathf.Clamp(d.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        float k = 1f - Mathf.Exp(-sharpness * Time.unscaledDeltaTime);
        Yaw = Mathf.Repeat(Mathf.LerpAngle(Yaw, yaw, k), 360f);
        Pitch = Mathf.Clamp(Mathf.LerpAngle(Pitch, pitch, k), minPitch, maxPitch);
    }

    /// <summary>Kamera sarsıntısı ekler (0-1, birikir).</summary>
    public void AddShake(float amount)
    {
        if (trauma <= 0f) shakeSeed = Random.Range(0f, 100f);
        trauma = Mathf.Clamp01(trauma + amount);
    }

    /// <summary>Anlık FOV genişlemesi (derece), hızla söner.</summary>
    public void AddFovPunch(float degrees)
    {
        fovPunchAmount = Mathf.Max(fovPunchAmount, degrees);
    }

    /// <summary>Ateş edince kamerayı yukarı/yana teper ve crosshair'i açar.</summary>
    public void AddRecoil(float up, float side, float crosshairKick = 6f)
    {
        Pitch = Mathf.Clamp(Pitch - up, minPitch, maxPitch);
        Yaw = Mathf.Repeat(Yaw + side, 360f);
        recoilKick = Mathf.Min(recoilKick + crosshairKick, 18f);
    }

    void ReadLook(bool aiming)
    {
        Vector2 look = Vector2.zero;

        var ms = Mouse.current;
        if (ms != null && (!lockCursor || Cursor.lockState == CursorLockMode.Locked))
            look += ms.delta.ReadValue() * mouseSensitivity;

        var gp = Gamepad.current;
        if (gp != null)
            look += gp.rightStick.ReadValue() * gamepadSensitivity * Time.deltaTime;

        if (aiming) look *= aimSensitivityMultiplier;

        Yaw = Mathf.Repeat(Yaw + look.x, 360f);
        Pitch = Mathf.Clamp(Pitch + (invertY ? look.y : -look.y), minPitch, maxPitch);
    }

    void HandleShoulderSwap()
    {
        var kb = Keyboard.current;
        var gp = Gamepad.current;
        if ((kb != null && kb.vKey.wasPressedThisFrame) || (gp != null && gp.rightStickButton.wasPressedThisFrame))
            sideSign = -sideSign;
    }

    float SafeDistance(Vector3 origin, Vector3 dir, float maxDist)
    {
        int n = Physics.SphereCastNonAlloc(origin, collisionRadius, dir, hits, maxDist, collisionMask, QueryTriggerInteraction.Ignore);
        float best = maxDist;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            if (IgnoreForCamera(h.collider)) continue;            // oyuncu / karakterler
            if (h.distance <= 0f) continue;                       // başlangıçta iç içe olan
            if (h.distance < best) best = h.distance;
        }
        return Mathf.Max(best, 0f);
    }

    bool IgnoreForCamera(Collider c)
    {
        if (c.transform.IsChildOf(target)) return true;          // oyuncunun kendisi
        if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) return true; // küçük fizik objeleri
        return c.GetComponentInParent<ShootingTarget>() != null; // düşmanlar kamerayı itmesin
    }

    Vector3 PushOutOfGeometry(Vector3 pos, Vector3 towards)
    {
        Vector3 dir = towards - pos;
        float len = dir.magnitude;
        if (len < 0.01f) return pos;
        dir /= len;
        for (float step = 0f; step < len; step += 0.05f)
        {
            Vector3 p = pos + dir * step;
            int n = Physics.OverlapSphereNonAlloc(p, overlapRadius, overlapBuf, collisionMask, QueryTriggerInteraction.Ignore);
            bool inside = false;
            for (int i = 0; i < n; i++)
                if (!IgnoreForCamera(overlapBuf[i])) { inside = true; break; }
            if (!inside) return p;
        }
        return towards;
    }

    /// <summary>Crosshair'in gösterdiği dünya noktası. Silah mermisini buraya yönlendir.</summary>
    public Vector3 GetAimPoint(float maxDistance = 500f, int layerMask = ~0)
    {
        Ray ray = AimRay;
        int n = Physics.RaycastNonAlloc(ray, hits, maxDistance, layerMask, QueryTriggerInteraction.Ignore);
        float best = maxDistance;
        Vector3 point = ray.origin + ray.direction * maxDistance;
        for (int i = 0; i < n; i++)
        {
            if (hits[i].collider.transform.IsChildOf(target)) continue;
            if (hits[i].distance < best) { best = hits[i].distance; point = hits[i].point; }
        }
        return point;
    }

    void HandleCursor()
    {
        if (!lockCursor) return;
        var kb = Keyboard.current;
        var ms = Mouse.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) SetCursorLocked(false);
        else if (ms != null && ms.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked) SetCursorLocked(true);
    }

    static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    void OnGUI()
    {
        if (!showCrosshair || !enabled) return;

        bool aiming = player != null && player.IsAiming;
        float gap = (aiming ? 4f : 9f) + recoilKick + crosshairExtra; // nişan alınca daralır, ateş edince açılır
        float len = 7f, thick = 2f;
        float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;

        var old = GUI.color;
        GUI.color = crosshairColor;
        var tex = Texture2D.whiteTexture;
        GUI.DrawTexture(new Rect(cx - thick / 2, cy - gap - len, thick, len), tex); // üst
        GUI.DrawTexture(new Rect(cx - thick / 2, cy + gap, thick, len), tex);       // alt
        GUI.DrawTexture(new Rect(cx - gap - len, cy - thick / 2, len, thick), tex); // sol
        GUI.DrawTexture(new Rect(cx + gap, cy - thick / 2, len, thick), tex);       // sağ
        GUI.DrawTexture(new Rect(cx - 1, cy - 1, 2, 2), tex);                       // nokta
        GUI.color = old;
    }
}
