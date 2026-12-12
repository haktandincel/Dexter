using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Uzuv koparma: ölümcül ve yeterince güçlü bir vuruş kol / bacak / kafaya gelirse o uzvu koparır.
///  - Uzuv, karakterin skinned mesh'inden o anki pozuyla kesilip ayrı bir fizik objesi olarak fırlar.
///  - Karakter üzerinde uzvun kemiği sıfıra ölçeklenir (uzuv görünmez olur, kesik yer kalır).
///  - Kesik yerden ve kopan parçadan hafif kan fışkırır / damlar, yerde küçük leke oluşur.
///  - Respawn'da her şey geri alınır.
/// </summary>
public class Dismemberment : MonoBehaviour
{
    [Header("Kurallar")]
    public bool enableDismemberment = true;
    [Tooltip("Sadece öldüren vuruşta kopar (canlıyken kopmaz).")]
    public bool onlyOnKill = true;
    [Tooltip("Kol/bacak için gereken minimum vuruş hasarı (pompalı saçmaları toplanmış hasar).")]
    public float limbDamageThreshold = 40f;
    [Tooltip("Kafa için gereken minimum vuruş hasarı.")]
    public float headDamageThreshold = 60f;
    [Range(0f, 1f)] public float chance = 1f;

    [Header("Parça")]
    public float pieceMass = 3f;
    public float launchSpeed = 3.5f;
    public float launchUp = 1.5f;
    public float spin = 8f;
    public float pieceLifetime = 12f;

    [Header("Kan")]
    public bool blood = true;
    public int burstCount = 28;
    public float dripDuration = 1.6f;
    public bool bloodPool = true;

    Animator animator;
    SkinnedMeshRenderer[] smrs;
    readonly Dictionary<SkinnedMeshRenderer, BoneWeight[]> weightCache = new Dictionary<SkinnedMeshRenderer, BoneWeight[]>();

    class Severed
    {
        public Transform bone;
        public Vector3 scale;
        public List<(Transform t, Transform parent, Vector3 pos, Quaternion rot)> moved = new List<(Transform, Transform, Vector3, Quaternion)>();
    }
    readonly List<Severed> severed = new List<Severed>();
    readonly List<GameObject> spawned = new List<GameObject>();

    void Awake() => Init();

    public void Init()
    {
        animator = GetComponentInChildren<Animator>();
        smrs = GetComponentsInChildren<SkinnedMeshRenderer>();
    }

    /// <summary>Vurulan kemiğe göre koparmayı dener. true dönerse bir uzuv koptu.</summary>
    public bool TrySever(HumanBodyBones hitBone, Vector3 hitDirection, float damage, bool fatal)
    {
        if (!enableDismemberment || animator == null || !animator.isHuman) return false;
        if (onlyOnKill && !fatal) return false;

        HumanBodyBones root;
        bool head = false;
        switch (hitBone)
        {
            case HumanBodyBones.Neck:
            case HumanBodyBones.Head: root = HumanBodyBones.Head; head = true; break;
            case HumanBodyBones.LeftUpperArm: case HumanBodyBones.LeftLowerArm:
            case HumanBodyBones.RightUpperArm: case HumanBodyBones.RightLowerArm:
            case HumanBodyBones.LeftUpperLeg: case HumanBodyBones.LeftLowerLeg:
            case HumanBodyBones.RightUpperLeg: case HumanBodyBones.RightLowerLeg:
                root = hitBone; break;
            case HumanBodyBones.LeftHand: root = HumanBodyBones.LeftLowerArm; break;
            case HumanBodyBones.RightHand: root = HumanBodyBones.RightLowerArm; break;
            case HumanBodyBones.LeftFoot: root = HumanBodyBones.LeftLowerLeg; break;
            case HumanBodyBones.RightFoot: root = HumanBodyBones.RightLowerLeg; break;
            default: return false; // gövde
        }
        if (damage < (head ? headDamageThreshold : limbDamageThreshold)) return false;
        if (Random.value > chance) return false;

        var bone = animator.GetBoneTransform(root);
        if (bone == null || bone.localScale == Vector3.zero) return false;
        Sever(bone, hitDirection);
        return true;
    }

    void Sever(Transform bone, Vector3 dir)
    {
        // 1) Kopacak kemik seti
        var set = new HashSet<Transform>(bone.GetComponentsInChildren<Transform>(true));

        // 2) Parça objesi: her SMR'den uzva ait üçgenleri o anki pozla kes
        var piece = new GameObject(name + "_" + bone.name.Replace("mixamorig:", "") + "_Piece");
        Vector3 pivot = bone.position;
        piece.transform.position = pivot;
        piece.transform.rotation = transform.rotation;
        var bounds = new Bounds(Vector3.zero, Vector3.zero);
        bool any = false;

        foreach (var smr in smrs)
        {
            if (smr == null || smr.sharedMesh == null) continue;
            var mesh = CutMesh(smr, set, piece.transform, out Bounds b);
            if (mesh == null) continue;
            var child = new GameObject(smr.name);
            child.transform.SetParent(piece.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = child.AddComponent<MeshRenderer>();
            mr.sharedMaterials = smr.sharedMaterials;
            if (!any) bounds = b; else bounds.Encapsulate(b);
            any = true;
        }
        if (!any) { Destroy(piece); return; }

        // 3) Uzvun üstündeki eşyalar (ör. eldeki silah) parçayla gitsin
        var sev = new Severed { bone = bone, scale = bone.localScale };
        foreach (var t in bone.GetComponentsInChildren<Transform>(true))
        {
            if (t == bone || IsBone(t)) continue;
            if (t.parent == null || !IsBone(t.parent)) continue; // sadece kemiğe doğrudan bağlı objeler
            if (t.GetComponentInChildren<Renderer>(true) == null) continue;
            sev.moved.Add((t, t.parent, t.localPosition, t.localRotation));
            t.SetParent(piece.transform, true);
        }

        // 4) Fizik
        var box = piece.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size * 0.85f, Vector3.one * 0.06f);
        var rb = piece.AddComponent<Rigidbody>();
        rb.mass = pieceMass;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        Vector3 flat = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        rb.linearVelocity = flat * launchSpeed + Vector3.up * launchUp;
        rb.angularVelocity = Random.onUnitSphere * spin;
        // Karakterin kendi colliderlarıyla çarpışmasın
        foreach (var c in GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(box, c);

        // 5) Karakterde uzvu gizle
        bone.localScale = Vector3.zero;
        severed.Add(sev);
        spawned.Add(piece);
        if (sev.moved.Count == 0) Destroy(piece, pieceLifetime); // eşya taşıyan parça respawn'da temizlenir

        // 6) Kan
        if (blood)
        {
            Transform stump = bone.parent;
            Vector3 outDir = (bone.position - stump.position).normalized;
            BloodFX.Burst(pivot, outDir + flat * 0.5f, burstCount, 3f);
            BloodFX.Burst(pivot, -outDir + Vector3.up * 0.3f, burstCount / 2, 2f);
            BloodFX.Drip(stump, stump.InverseTransformDirection(outDir), dripDuration);
            var tip = new GameObject("PieceBloodPoint").transform;
            tip.SetParent(piece.transform, false);
            BloodFX.Drip(tip, Vector3.zero, dripDuration * 0.8f, 14f);
            if (bloodPool)
            {
                // Gövde devrildikten sonra kesik yerin altına leke
                BloodFX.PoolLater(this, stump, g => spawned.Add(g), 0.6f, 0.45f, 1.6f, transform);
            }
        }
    }

    bool IsBone(Transform t)
    {
        foreach (var smr in smrs)
            if (smr != null && System.Array.IndexOf(smr.bones, t) >= 0) return true;
        return false;
    }

    /// <summary>SMR'in o anki pozundan, set'teki kemiklere bağlı üçgenleri ayrı bir mesh olarak çıkarır (parça uzayında).</summary>
    public UnityEngine.Mesh CutMesh(SkinnedMeshRenderer smr, HashSet<Transform> set, Transform space, out Bounds bounds)
    {
        bounds = default;
        var src = smr.sharedMesh;
        if (!weightCache.TryGetValue(smr, out var weights)) { weights = src.boneWeights; weightCache[smr] = weights; }
        if (weights == null || weights.Length == 0) return null;

        var bones = smr.bones;
        var inSet = new bool[bones.Length];
        bool anyBone = false;
        for (int i = 0; i < bones.Length; i++) { inSet[i] = bones[i] != null && set.Contains(bones[i]); anyBone |= inSet[i]; }
        if (!anyBone) return null;

        var vMask = new bool[weights.Length];
        int count = 0;
        for (int v = 0; v < weights.Length; v++)
        {
            var w = weights[v];
            float s = (inSet[w.boneIndex0] ? w.weight0 : 0f) + (inSet[w.boneIndex1] ? w.weight1 : 0f)
                    + (inSet[w.boneIndex2] ? w.weight2 : 0f) + (inSet[w.boneIndex3] ? w.weight3 : 0f);
            vMask[v] = s >= 0.5f;
            if (vMask[v]) count++;
        }
        if (count < 3) return null;

        var baked = new UnityEngine.Mesh();
        smr.BakeMesh(baked);
        var bv = baked.vertices; var bn = baked.normals;
        // UV ve üçgenleri pişmiş (baked) mesh'ten al: Read/Write kapalı modellerde de çalışır
        var uv = baked.uv;

        var remap = new Dictionary<int, int>();
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>();
        int subCount = baked.subMeshCount;
        var subTris = new List<int>[subCount];
        Transform st = smr.transform;
        bool first = true;
        for (int sm = 0; sm < subCount; sm++)
        {
            var tris = baked.GetTriangles(sm);
            var outTris = new List<int>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                int k = (vMask[a] ? 1 : 0) + (vMask[b] ? 1 : 0) + (vMask[c] ? 1 : 0);
                if (k < 2) continue;
                foreach (int idx in new[] { a, b, c })
                {
                    if (!remap.TryGetValue(idx, out int ni))
                    {
                        ni = verts.Count;
                        remap[idx] = ni;
                        Vector3 world = st.position + st.rotation * bv[idx];
                        Vector3 local = space.InverseTransformPoint(world);
                        verts.Add(local);
                        norms.Add(space.InverseTransformDirection(st.rotation * (bn != null && bn.Length > idx ? bn[idx] : Vector3.up)));
                        uvs.Add(uv != null && uv.Length > idx ? uv[idx] : Vector2.zero);
                        if (first) { bounds = new Bounds(local, Vector3.zero); first = false; }
                        else bounds.Encapsulate(local);
                    }
                    outTris.Add(ni);
                }
            }
            subTris[sm] = outTris;
        }
        if (Application.isPlaying) Destroy(baked); else DestroyImmediate(baked);
        if (verts.Count < 3) return null;

        var m = new UnityEngine.Mesh { name = src.name + "_cut" };
        if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs);
        m.subMeshCount = subCount;
        for (int sm = 0; sm < subCount; sm++) m.SetTriangles(subTris[sm], sm);
        m.RecalculateBounds();
        return m;
    }

    /// <summary>Respawn: uzuvları geri getir, parçaları ve kanı temizle.</summary>
    public void Restore()
    {
        foreach (var s in severed)
        {
            if (s.bone != null) s.bone.localScale = s.scale;
            foreach (var m in s.moved)
            {
                if (m.t == null) continue;
                m.t.SetParent(m.parent, false);
                m.t.localPosition = m.pos;
                m.t.localRotation = m.rot;
            }
        }
        severed.Clear();
        foreach (var g in spawned) if (g != null) Destroy(g);
        spawned.Clear();
    }
}
