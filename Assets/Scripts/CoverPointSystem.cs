using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Düşmanların kullandığı siper noktaları. Oyun başında (ilk istekte) kendi altındaki
/// collider'ların etrafında, NavMesh üstünde kalan noktaları üretir.
/// Bu component'i siper objelerinin bulunduğu kök objeye (ör. "Cover") koy.
/// </summary>
public class CoverPointSystem : MonoBehaviour
{
    public struct Point
    {
        public Vector3 position;  // NavMesh üstünde, ayak hizası
        public Vector3 normal;    // siperden dışarı (siperin arkası = -normal)
        public Vector3 tangent;   // siper yüzeyi boyunca
        public bool low;          // alçak siper (çömelerek)
    }

    [Tooltip("Siper yüzeyinden ne kadar uzakta durulsun.")]
    public float standOff = 0.6f;
    [Tooltip("Yüzey boyunca nokta aralığı.")]
    public float spacing = 0.9f;
    [Tooltip("Bundan alçak objeler siper sayılmaz.")]
    public float minHeight = 0.8f;
    [Tooltip("Bundan alçaksa 'alçak siper' (çömelerek).")]
    public float lowHeight = 1.4f;

    public static CoverPointSystem Instance { get; private set; }
    public IReadOnlyList<Point> Points => points;

    readonly List<Point> points = new List<Point>();
    readonly Dictionary<int, Object> claims = new Dictionary<int, Object>();
    bool built;

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    public void EnsureBuilt()
    {
        if (built) return;
        built = true;
        points.Clear();
        foreach (var col in GetComponentsInChildren<Collider>())
        {
            if (!col.enabled) continue;
            var box = col as BoxCollider;
            if (box != null) AddBoxPoints(box);
            else AddBoundsPoints(col.bounds);
        }
    }

    void AddBoxPoints(BoxCollider box)
    {
        Transform t = box.transform;
        Vector3 half = Vector3.Scale(box.size, t.lossyScale) * 0.5f;
        Vector3 center = t.TransformPoint(box.center);
        Bounds b = box.bounds;
        float height = b.max.y - GroundY(b);
        if (height < minHeight) return;
        bool low = height < lowHeight;

        // Yatay dört yüz: ±X ve ±Z (yerel)
        Vector3 rx = Vector3.ProjectOnPlane(t.right, Vector3.up).normalized;
        Vector3 rz = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
        AddFace(center, rx, rz, half.x, half.z, b, low);
        AddFace(center, -rx, rz, half.x, half.z, b, low);
        AddFace(center, rz, rx, half.z, half.x, b, low);
        AddFace(center, -rz, rx, half.z, half.x, b, low);
    }

    void AddFace(Vector3 center, Vector3 normal, Vector3 tangent, float depthHalf, float lengthHalf, Bounds b, bool low)
    {
        Vector3 faceCenter = center + normal * depthHalf;
        int count = Mathf.Max(1, Mathf.FloorToInt(lengthHalf * 2f / spacing));
        float step = lengthHalf * 2f / count;
        for (int i = 0; i < count; i++)
        {
            float off = -lengthHalf + step * (i + 0.5f);
            Vector3 p = faceCenter + tangent * off + normal * standOff;
            p.y = GroundY(b) + 0.1f;
            TryAdd(p, normal, tangent, low);
        }
    }

    void AddBoundsPoints(Bounds b)
    {
        float height = b.max.y - GroundY(b);
        if (height < minHeight) return;
        bool low = height < lowHeight;
        AddFace(b.center, Vector3.right, Vector3.forward, b.extents.x, b.extents.z, b, low);
        AddFace(b.center, Vector3.left, Vector3.forward, b.extents.x, b.extents.z, b, low);
        AddFace(b.center, Vector3.forward, Vector3.right, b.extents.z, b.extents.x, b, low);
        AddFace(b.center, Vector3.back, Vector3.right, b.extents.z, b.extents.x, b, low);
    }

    float GroundY(Bounds b)
    {
        // Objenin altındaki zemini bul (istif kutular için önemli)
        if (NavMesh.SamplePosition(new Vector3(b.center.x, b.min.y, b.center.z), out NavMeshHit h, 3f, NavMesh.AllAreas))
            return Mathf.Min(h.position.y, b.min.y);
        return b.min.y;
    }

    void TryAdd(Vector3 p, Vector3 normal, Vector3 tangent, bool low)
    {
        if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.4f, NavMesh.AllAreas)) return;
        foreach (var e in points)
            if ((e.position - hit.position).sqrMagnitude < 0.3f * 0.3f) return; // köşelerde çift olmasın
        points.Add(new Point { position = hit.position, normal = normal, tangent = tangent, low = low });
    }

    // ---------------- Sahiplik ----------------
    public bool IsFree(int index, Object owner)
    {
        return !claims.TryGetValue(index, out var o) || o == null || o == owner;
    }

    public void Claim(int index, Object owner)
    {
        Release(owner);
        if (index >= 0) claims[index] = owner;
    }

    public void Release(Object owner)
    {
        int found = -1;
        foreach (var kv in claims) if (kv.Value == owner) { found = kv.Key; break; }
        if (found >= 0) claims.Remove(found);
    }

    void OnDrawGizmosSelected()
    {
        foreach (var p in points)
        {
            Gizmos.color = p.low ? new Color(0.2f, 0.8f, 1f) : new Color(0.2f, 1f, 0.3f);
            Gizmos.DrawSphere(p.position + Vector3.up * 0.1f, 0.12f);
            Gizmos.DrawLine(p.position + Vector3.up * 0.1f, p.position + Vector3.up * 0.1f - p.normal * 0.4f);
        }
    }
}
