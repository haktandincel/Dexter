using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Canvas üzerindeki can barı (sol üst). Dolum ve hasar izi RectTransform genişliğiyle çizilir.
///  - Yumuşak dolum, hasar sonrası kısa süre kalan açık renkli iz
///  - Renk: yeşil -> sarı -> kırmızı, düşük canda yanıp söner
/// </summary>
public class HealthBarUI : MonoBehaviour
{
    public PlayerHealth health;
    public RectTransform fill;
    public RectTransform trail;
    public Image fillImage;
    public Text valueText;

    [Header("Renkler")]
    public Color fullColor = new Color(0.3f, 0.85f, 0.35f);
    public Color midColor = new Color(0.95f, 0.8f, 0.2f);
    public Color lowColor = new Color(0.9f, 0.18f, 0.12f);

    [Header("Hasar izi")]
    public float trailDelay = 0.45f;
    public float trailSpeed = 0.6f; // maxHealth / sn oranında

    float shown = -1f, trailValue, trailHold, prev;

    void Awake()
    {
        if (health == null) health = FindAnyObjectByType<PlayerHealth>();
    }

    void Update()
    {
        if (health == null) return;
        float max = Mathf.Max(1f, health.maxHealth);
        float hp = health.Health;
        float dt = Time.unscaledDeltaTime;

        if (shown < 0f) shown = trailValue = prev = hp;
        shown = Mathf.MoveTowards(shown, hp, Mathf.Max(60f, Mathf.Abs(hp - shown) * 10f) * dt);

        if (hp < prev - 0.01f) trailHold = 0f;     // yeni hasar: izi beklet
        prev = hp;
        if (hp >= trailValue) { trailValue = hp; trailHold = 0f; }
        else if (trailHold < trailDelay) trailHold += dt;
        else trailValue = Mathf.MoveTowards(trailValue, hp, max * trailSpeed * dt);

        SetWidth(fill, shown / max);
        SetWidth(trail, trailValue / max);

        if (fillImage != null)
        {
            float p = hp / max;
            Color c = p > 0.5f ? Color.Lerp(midColor, fullColor, (p - 0.5f) * 2f) : Color.Lerp(lowColor, midColor, p * 2f);
            if (p <= 0.25f && p > 0f) c = Color.Lerp(c, Color.white, (Mathf.Sin(Time.unscaledTime * 10f) * 0.5f + 0.5f) * 0.35f);
            fillImage.color = c;
        }
        if (valueText != null) valueText.text = Mathf.CeilToInt(hp) + " / " + Mathf.RoundToInt(max);
    }

    static void SetWidth(RectTransform rt, float pct)
    {
        if (rt == null) return;
        var a = rt.anchorMax;
        a.x = Mathf.Clamp01(pct);
        rt.anchorMax = a;
    }
}
