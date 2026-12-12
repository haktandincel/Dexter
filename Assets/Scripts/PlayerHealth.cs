using System.Collections;
using UnityEngine;

/// <summary>
/// Oyuncu canı: hasar alır, bir süre hasar almazsa yenilenir, ölünce başlangıç noktasında doğar.
/// Sol altta can barı, vurulunca kırmızı ekran efekti.
/// </summary>
public class PlayerHealth : MonoBehaviour, IDamageable
{
    public float maxHealth = 100f;
    public float respawnDelay = 3f;

    [Header("Yenilenme")]
    public bool regenerate = true;
    [Tooltip("Son hasardan bu kadar saniye sonra can dolmaya başlar.")]
    public float regenDelay = 5f;
    public float regenPerSecond = 12f;

    public float Health { get; private set; }
    public bool IsDead => Health <= 0f;
    public event System.Action OnDied;
    public event System.Action OnRespawned;

    Vector3 spawnPos;
    Quaternion spawnRot;
    float lastDamageTime = -100f;
    float hurtFlash;
    TPSCharacterController mover;
    CharacterController cc;
    PistolShooter shooter;

    void Awake()
    {
        Health = maxHealth;
        spawnPos = transform.position;
        spawnRot = transform.rotation;
        mover = GetComponent<TPSCharacterController>();
        cc = GetComponent<CharacterController>();
        shooter = GetComponent<PistolShooter>();
    }

    public void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (IsDead) return;
        Health = Mathf.Max(0f, Health - amount);
        lastDamageTime = Time.time;
        hurtFlash = 1f;
        var reaction = GetComponent<HitReaction>();
        if (reaction != null) reaction.React(hitPoint, hitDirection, amount);
        if (Health <= 0f) StartCoroutine(DieAndRespawn());
    }

    void Update()
    {
        hurtFlash = Mathf.MoveTowards(hurtFlash, 0f, Time.deltaTime * 2.5f);
        if (regenerate && !IsDead && Health < maxHealth && Time.time - lastDamageTime > regenDelay)
            Health = Mathf.Min(maxHealth, Health + regenPerSecond * Time.deltaTime);
    }

    IEnumerator DieAndRespawn()
    {
        if (mover != null) mover.enabled = false;
        if (shooter != null) shooter.enabled = false;
        OnDied?.Invoke();

        yield return new WaitForSeconds(respawnDelay);

        if (cc != null) cc.enabled = false;
        transform.SetPositionAndRotation(spawnPos, spawnRot);
        if (cc != null) cc.enabled = true;
        Health = maxHealth;
        hurtFlash = 0f;
        if (mover != null) mover.enabled = true;
        if (shooter != null) shooter.enabled = true;
        OnRespawned?.Invoke();
    }

    [Header("Can barı (sol üst)")]
    [Tooltip("Canvas'taki HealthBarUI kullanılıyorsa kapalı kalsın (eski OnGUI barı).")]
    public bool drawImmediateBar = false;
    public Vector2 barPosition = new Vector2(24f, 24f);
    public Vector2 barSize = new Vector2(280f, 20f);
    [Tooltip("Barı bu kadar canlık dilimlere böler (0 = çizgi yok).")]
    public float barSegment = 25f;

    float shownHealth = -1f;   // yumuşak dolum
    float trailHealth = -1f;   // hasar izi (kaybedilen can kısa süre açık renkte kalır)
    float trailHold;
    float prevHealth;

    void DrawHealthBar()
    {
        if (shownHealth < 0f) shownHealth = trailHealth = prevHealth = Health;
        // OnGUI karede birkaç kez çağrılır; animasyonu sadece Repaint'te ilerlet
        float dt = Event.current.type == EventType.Repaint ? Time.unscaledDeltaTime : 0f;
        shownHealth = Mathf.MoveTowards(shownHealth, Health, Mathf.Max(60f, Mathf.Abs(Health - shownHealth) * 10f) * dt);
        if (Health >= trailHealth) { trailHealth = Health; trailHold = 0f; }
        else if (trailHold < 0.45f) trailHold += dt;          // hasardan sonra kısa bekle
        else trailHealth = Mathf.MoveTowards(trailHealth, Health, maxHealth * 0.6f * dt);
        if (Health < prevHealth - 0.01f) trailHold = 0f;   // yeni hasar: izi yeniden beklet
        prevHealth = Health;

        float x = barPosition.x, y = barPosition.y, w = barSize.x, h = barSize.y;
        float pct = Mathf.Clamp01(shownHealth / maxHealth);
        float trailPct = Mathf.Clamp01(trailHealth / maxHealth);
        var old = GUI.color;
        var tex = Texture2D.whiteTexture;

        // Başlık
        var label = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.LowerLeft };
        label.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
        GUI.Label(new Rect(x, y - 2f, 120f, 18f), "CAN", label);
        y += 18f;

        // Çerçeve + arka plan
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(x - 3f, y - 3f, w + 6f, h + 6f), tex);
        GUI.color = new Color(0.18f, 0.05f, 0.05f, 0.85f);
        GUI.DrawTexture(new Rect(x, y, w, h), tex);

        // Hasar izi
        GUI.color = new Color(1f, 0.85f, 0.6f, 0.9f);
        GUI.DrawTexture(new Rect(x, y, w * trailPct, h), tex);

        // Dolum: yeşil -> sarı -> kırmızı; düşük canda nabız gibi yanıp söner
        float hp = Health / maxHealth;
        Color full = new Color(0.3f, 0.85f, 0.35f), mid = new Color(0.95f, 0.8f, 0.2f), low = new Color(0.9f, 0.18f, 0.12f);
        Color fill = hp > 0.5f ? Color.Lerp(mid, full, (hp - 0.5f) * 2f) : Color.Lerp(low, mid, hp * 2f);
        if (hp <= 0.25f && !IsDead) fill = Color.Lerp(fill, Color.white, (Mathf.Sin(Time.unscaledTime * 10f) * 0.5f + 0.5f) * 0.35f);
        GUI.color = fill;
        GUI.DrawTexture(new Rect(x, y, w * pct, h), tex);
        // üst parlaklık
        GUI.color = new Color(1f, 1f, 1f, 0.18f);
        GUI.DrawTexture(new Rect(x, y, w * pct, h * 0.4f), tex);

        // Dilim çizgileri
        if (barSegment > 0f)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            for (float v = barSegment; v < maxHealth - 0.01f; v += barSegment)
                GUI.DrawTexture(new Rect(x + w * (v / maxHealth) - 1f, y, 2f, h), tex);
        }
        GUI.color = old;

        // Sayı
        var num = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        num.normal.textColor = new Color(0f, 0f, 0f, 0.6f);
        string txt = Mathf.CeilToInt(Health) + " / " + Mathf.RoundToInt(maxHealth);
        GUI.Label(new Rect(x + 1f, y + 1f, w, h), txt, num);
        num.normal.textColor = Color.white;
        GUI.Label(new Rect(x, y, w, h), txt, num);
    }

    void OnGUI()
    {
        // Vurulma efekti
        if (hurtFlash > 0f || IsDead)
        {
            var old = GUI.color;
            GUI.color = new Color(0.8f, 0f, 0f, IsDead ? 0.45f : hurtFlash * 0.3f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        if (drawImmediateBar) DrawHealthBar();

        if (IsDead)
        {
            var big = new GUIStyle(GUI.skin.label) { fontSize = 48, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            big.normal.textColor = Color.white;
            GUI.Label(new Rect(0, Screen.height * 0.4f, Screen.width, 80), "ÖLDÜN", big);
        }
    }
}
