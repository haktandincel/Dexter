using System.Collections;
using UnityEngine;

/// <summary>
/// Hafif kan efektleri (prosedürel, ek asset gerektirmez):
///  - Burst: kısa fışkırma
///  - Drip: bir kemiğe bağlı, kısa süre damlayan akış
///  - Pool: yerde yavaşça büyüyen küçük kan lekesi
/// </summary>
public static class BloodFX
{
    static Material particleMat, poolMat;
    static Texture2D softDot;

    public static Color bloodColor = new Color(0.45f, 0.02f, 0.02f, 0.95f);

    static Texture2D SoftDot()
    {
        if (softDot != null) return softDot;
        const int n = 32;
        softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "BloodDot" };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                a = Mathf.SmoothStep(0f, 1f, a * 1.6f);
                softDot.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        softDot.Apply();
        return softDot;
    }

    static Material ParticleMat()
    {
        if (particleMat != null) return particleMat;
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        particleMat = new Material(sh) { name = "BloodParticle" };
        MakeTransparent(particleMat);
        particleMat.SetTexture("_BaseMap", SoftDot());
        particleMat.SetColor("_BaseColor", Color.white);
        return particleMat;
    }

    static Material PoolMat()
    {
        if (poolMat != null) return poolMat;
        var sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Transparent");
        poolMat = new Material(sh) { name = "BloodPool" };
        MakeTransparent(poolMat);
        poolMat.SetTexture("_BaseMap", SoftDot());
        poolMat.SetColor("_BaseColor", new Color(0.3f, 0.01f, 0.01f, 0.9f));
        return poolMat;
    }

    static void MakeTransparent(Material m)
    {
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    static ParticleSystem MakeSystem(string name, Transform parent, Vector3 pos, Quaternion rot)
    {
        var go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, rot);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startColor = bloodColor;
        main.gravityModifier = 1.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 300;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 25f;
        shape.radius = 0.02f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = ParticleMat();
        psr.renderMode = ParticleSystemRenderMode.Stretch;
        psr.velocityScale = 0.03f;
        psr.lengthScale = 1.2f;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return ps;
    }

    /// <summary>Kısa fışkırma (dünya uzayında, kendi kendini yok eder).</summary>
    public static void Burst(Vector3 pos, Vector3 dir, int count = 26, float speed = 3f)
    {
        if (dir.sqrMagnitude < 1e-4f) dir = Vector3.up;
        var ps = MakeSystem("BloodBurst", null, pos, Quaternion.LookRotation(dir));
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f);
        ps.Emit(count);
        Object.Destroy(ps.gameObject, 2f);
    }

    /// <summary>Bir kemiğe bağlı, kısa süre damlayan kan (kemikle birlikte hareket eder).</summary>
    public static ParticleSystem Drip(Transform bone, Vector3 localDir, float duration = 1.4f, float rate = 22f)
    {
        var rot = localDir.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(bone.TransformDirection(localDir)) : bone.rotation;
        var ps = MakeSystem("BloodDrip", bone, bone.position, rot);
        var main = ps.main;
        main.duration = duration;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = new ParticleSystem.MinMaxCurve(rate, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
        ps.Play();
        Object.Destroy(ps.gameObject, duration + 1.2f);
        return ps;
    }

    /// <summary>Yerde küçük, yavaşça büyüyen kan lekesi. Oluşturulan objeyi döndürür (temizlik için).</summary>
    public static GameObject Pool(MonoBehaviour host, Vector3 from, float size = 0.4f, float growTime = 1.5f, float delay = 0.25f, Transform ignore = null)
    {
        // Karakterin kendi colliderlarını (ve kopan parçaları) atla, gerçek zemini bul
        var hits = Physics.RaycastAll(from + Vector3.up * 0.3f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        RaycastHit hit = default;
        bool found = false;
        foreach (var h in hits)
        {
            if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
            if (h.rigidbody != null && !h.rigidbody.isKinematic) continue; // hareketli objeler (kopan uzuv vb.)
            hit = h; found = true; break;
        }
        if (!found) return null;
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "BloodPool";
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.position = hit.point + hit.normal * 0.005f;
        go.transform.rotation = Quaternion.LookRotation(-hit.normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        go.transform.localScale = Vector3.zero;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = PoolMat();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        host.StartCoroutine(Grow(go.transform, size * Random.Range(0.8f, 1.2f), growTime, delay));
        return go;
    }

    /// <summary>Gecikmeli kan lekesi: bekledikten sonra hedef noktanın (ör. düşmüş gövde) altına konur.</summary>
    public static void PoolLater(MonoBehaviour host, Transform at, System.Action<GameObject> onCreated, float delay = 0.6f, float size = 0.45f, float growTime = 1.6f, Transform ignore = null)
    {
        host.StartCoroutine(PoolLaterRoutine(host, at, onCreated, delay, size, growTime, ignore));
    }

    static IEnumerator PoolLaterRoutine(MonoBehaviour host, Transform at, System.Action<GameObject> onCreated, float delay, float size, float growTime, Transform ignore)
    {
        yield return new WaitForSeconds(delay);
        if (at == null || host == null) yield break;
        var go = Pool(host, at.position, size, growTime, 0f, ignore);
        if (go != null) onCreated?.Invoke(go);
    }

    static IEnumerator Grow(Transform t, float size, float time, float delay)
    {
        yield return new WaitForSeconds(delay);
        float k = 0f;
        while (k < 1f && t != null)
        {
            k += Time.deltaTime / time;
            float s = size * Mathf.Sqrt(Mathf.Clamp01(k));
            t.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
    }
}
