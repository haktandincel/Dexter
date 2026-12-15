using UnityEngine;
using UImage = UnityEngine.UI.Image;
using UText = UnityEngine.UI.Text;
using UOutline = UnityEngine.UI.Outline;

/// <summary>
/// Sağ üstte öldürme sayacı. Her ölümde sayı "zıplar", altında kısa bir etiket çıkar:
///  +1  /  +1 KAFADAN  /  +1 İNFAZ
/// Arayüzü kendisi kurar; HUD Canvas'ına eklemek yeterli.
/// </summary>
public class KillCounterUI : MonoBehaviour
{
    [Header("Görünüm")]
    public Vector2 anchoredPosition = new Vector2(-30f, -26f);
    public int fontSize = 30;
    public Color counterColor = Color.white;
    public Color normalColor = new Color(1f, 1f, 1f, 1f);
    public Color headshotColor = new Color(1f, 0.3f, 0.25f, 1f);
    public Color takedownColor = new Color(1f, 0.75f, 0.2f, 1f);

    [Header("Animasyon")]
    public float popScale = 1.45f;
    public float popTime = 0.25f;
    public float labelTime = 1.4f;

    public int Kills { get; private set; }
    public int Headshots { get; private set; }
    public int Takedowns { get; private set; }

    RectTransform root, countRT;
    UText countText, labelText;
    float popT = 1f, labelT = 99f;

    void Awake() => Build();

    void OnEnable() => ShootingTarget.OnKilled += HandleKill;
    void OnDisable() => ShootingTarget.OnKilled -= HandleKill;

    void HandleKill(ShootingTarget target, ShootingTarget.KillType type)
    {
        Kills++;
        string label;
        Color c;
        switch (type)
        {
            case ShootingTarget.KillType.Headshot: Headshots++; label = "+1 KAFADAN"; c = headshotColor; break;
            case ShootingTarget.KillType.Takedown: Takedowns++; label = "+1 İNFAZ"; c = takedownColor; break;
            default: label = "+1"; c = normalColor; break;
        }
        countText.text = Kills.ToString();
        labelText.text = label;
        labelText.color = c;
        popT = 0f;
        labelT = 0f;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime; // yavaş çekimde de akıcı
        if (popT < 1f)
        {
            popT = Mathf.Min(1f, popT + dt / Mathf.Max(0.01f, popTime));
            float k = 1f - popT;
            float s = 1f + (popScale - 1f) * k * k;
            countRT.localScale = new Vector3(s, s, 1f);
        }
        if (labelT < labelTime)
        {
            labelT += dt;
            float a = labelT < 0.12f ? labelT / 0.12f : 1f - Mathf.Clamp01((labelT - labelTime * 0.6f) / (labelTime * 0.4f));
            var c = labelText.color; c.a = a; labelText.color = c;
            labelText.rectTransform.anchoredPosition = new Vector2(0f, -20f - labelT * 10f);
        }
        else if (labelText.color.a > 0f)
        {
            var c = labelText.color; c.a = 0f; labelText.color = c;
        }
    }

    void Build()
    {
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) { enabled = false; return; }
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        root = new GameObject("KillCounter", typeof(RectTransform)).GetComponent<RectTransform>();
        root.SetParent(canvas.transform, false);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(1f, 1f);
        root.anchoredPosition = anchoredPosition;
        root.sizeDelta = new Vector2(170f, 52f);

        var bg = root.gameObject.AddComponent<UImage>();
        bg.color = new Color(0f, 0f, 0f, 0.45f);
        bg.raycastTarget = false;

        // "ÖLDÜRME" başlığı
        var title = MakeText(root, "Title", font, 15, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.75f));
        title.text = "ÖLDÜRME";
        title.fontStyle = FontStyle.Bold;
        var trt = title.rectTransform;
        trt.anchorMin = new Vector2(0f, 0f); trt.anchorMax = new Vector2(0.6f, 1f);
        trt.offsetMin = new Vector2(14f, 0f); trt.offsetMax = Vector2.zero;

        // Sayı
        countText = MakeText(root, "Count", font, fontSize, TextAnchor.MiddleRight, counterColor);
        countText.fontStyle = FontStyle.Bold;
        countText.text = "0";
        countRT = countText.rectTransform;
        countRT.anchorMin = new Vector2(0.55f, 0f); countRT.anchorMax = new Vector2(1f, 1f);
        countRT.offsetMin = Vector2.zero; countRT.offsetMax = new Vector2(-14f, 0f);
        countRT.pivot = new Vector2(0.8f, 0.5f);

        // Altındaki etiket (+1 KAFADAN vb.)
        labelText = MakeText(root, "Label", font, 18, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0f));
        labelText.fontStyle = FontStyle.Bold;
        var lrt = labelText.rectTransform;
        lrt.anchorMin = lrt.anchorMax = new Vector2(1f, 0f);
        lrt.pivot = new Vector2(1f, 0.5f);
        lrt.sizeDelta = new Vector2(220f, 26f);
        lrt.anchoredPosition = new Vector2(0f, -20f);
    }

    static UText MakeText(Transform parent, string name, Font font, int size, TextAnchor align, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<UText>();
        t.font = font;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        var o = go.AddComponent<UOutline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.6f);
        o.effectDistance = new Vector2(1f, -1f);
        return t;
    }
}
