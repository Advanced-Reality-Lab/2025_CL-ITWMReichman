using System.Collections.Generic;
using UnityEngine;

// Each person is about 50K triangles over up to seven skinned parts (body, coat, hair, ...).
// Past FarIn metres they are only a few dozen pixels tall, so they switch to a coarse copy:
// vertices merged on a ~3.5 cm grid, and the parts joined into one skinned mesh with one
// submesh per material. Same bones, same skin weights, same materials: nobody disappears
// and nothing visibly changes, the person just costs a fraction to draw.
//
// This class owns the enabled state of the person's skinned renderers.
public class PersonDetail
{
    const float FarIn = 45f, FarOut = 40f;   // hysteresis so nobody flickers between the two
    const float CellsPerHeight = 48f;
    const float UvCells = 32f;               // texture seams stay apart, so nothing smears

    static readonly Dictionary<Mesh, Mesh> _coarse = new Dictionary<Mesh, Mesh>();
    static readonly Dictionary<string, Merged> _merged = new Dictionary<string, Merged>();

    class Merged
    {
        public Mesh mesh;
        public string[] boneNames;
    }

    readonly SkinnedMeshRenderer[] _skins;
    readonly Mesh[] _full, _far;
    readonly SkinnedMeshRenderer _joined;    // all parts in one, far only
    bool _isFar, _shown = true, _applied;

    public PersonDetail(GameObject root)
    {
        _skins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        _full = new Mesh[_skins.Length];
        _far = new Mesh[_skins.Length];
        for (int i = 0; i < _skins.Length; i++)
        {
            _full[i] = _skins[i].sharedMesh;
            _far[i] = Coarse(_full[i]);
        }
        if (_skins.Length > 1) _joined = Join(_skins, _far);
    }

    public void Update(float distSqr, bool shown)
    {
        bool far = _isFar ? distSqr > FarOut * FarOut : distSqr > FarIn * FarIn;
        if (_applied && far == _isFar && shown == _shown) return;
        _applied = true;
        _isFar = far;
        _shown = shown;
        bool joined = far && _joined != null;
        for (int i = 0; i < _skins.Length; i++)
        {
            var s = _skins[i];
            if (s == null) continue;
            s.enabled = shown && !joined;
            if (!joined && _far[i] != null) s.sharedMesh = far ? _far[i] : _full[i];
        }
        if (_joined != null) _joined.enabled = shown && joined;
    }

    // One skinned renderer holding every part, submeshes grouped by material.
    static SkinnedMeshRenderer Join(SkinnedMeshRenderer[] parts, Mesh[] meshes)
    {
        var first = parts[0];
        var mats = new List<Material>();
        var groupOf = new List<int>();      // per (part, submesh): which merged submesh
        var key = new System.Text.StringBuilder();
        for (int p = 0; p < parts.Length; p++)
        {
            if (meshes[p] == null || parts[p].transform.parent != first.transform.parent) return null;
            var sm = parts[p].sharedMaterials;
            for (int s = 0; s < meshes[p].subMeshCount; s++)
            {
                var m = s < sm.Length ? sm[s] : null;
                int g = mats.IndexOf(m);
                if (g < 0) { g = mats.Count; mats.Add(m); }
                groupOf.Add(g);
                key.Append(meshes[p].GetInstanceID()).Append(':').Append(g).Append(',');
            }
        }

        Merged merged;
        if (!_merged.TryGetValue(key.ToString(), out merged))
        {
            merged = Build(parts, meshes, groupOf, mats.Count);
            _merged[key.ToString()] = merged;
        }
        if (merged == null) return null;

        // This person's own bones, matched by name.
        var byName = new Dictionary<string, Transform>();
        foreach (var part in parts)
            foreach (var b in part.bones)
                if (b != null) byName[b.name] = b;
        var bones = new Transform[merged.boneNames.Length];
        for (int i = 0; i < bones.Length; i++)
            if (!byName.TryGetValue(merged.boneNames[i], out bones[i])) return null;

        var go = new GameObject("FarJoined");
        go.transform.SetParent(first.transform.parent, false);
        go.transform.localPosition = first.transform.localPosition;
        go.transform.localRotation = first.transform.localRotation;
        go.transform.localScale = first.transform.localScale;
        var smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = merged.mesh;
        smr.bones = bones;
        smr.sharedMaterials = mats.ToArray();
        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        smr.receiveShadows = first.receiveShadows;
        smr.updateWhenOffscreen = false;
        var b2 = merged.mesh.bounds;
        b2.Expand(0.6f * b2.size.magnitude);   // room for the stride and the sitting pose
        smr.localBounds = b2;
        smr.enabled = false;
        return smr;
    }

    static Merged Build(SkinnedMeshRenderer[] parts, Mesh[] meshes, List<int> groupOf, int groups)
    {
        var names = new List<string>();
        var index = new Dictionary<string, int>();
        var bind = new List<Matrix4x4>();
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var weights = new List<BoneWeight>();
        var tris = new List<int>[groups];
        for (int g = 0; g < groups; g++) tris[g] = new List<int>();
        var firstInv = parts[0].transform.worldToLocalMatrix;
        int slot = 0;

        for (int p = 0; p < parts.Length; p++)
        {
            var mesh = meshes[p];
            var rel = firstInv * parts[p].transform.localToWorldMatrix;   // part space -> joined space
            var relInv = rel.inverse;
            var pb = parts[p].bones;
            var pBind = mesh.bindposes;
            var remap = new int[pb.Length];
            for (int b = 0; b < pb.Length; b++)
            {
                if (pb[b] == null) return null;
                int id;
                if (!index.TryGetValue(pb[b].name, out id))
                {
                    id = names.Count;
                    index[pb[b].name] = id;
                    names.Add(pb[b].name);
                    bind.Add(pBind[b] * relInv);
                }
                remap[b] = id;
            }

            int baseV = verts.Count;
            var v = mesh.vertices; var n = mesh.normals; var uv = mesh.uv; var bw = mesh.boneWeights;
            for (int i = 0; i < v.Length; i++)
            {
                verts.Add(rel.MultiplyPoint3x4(v[i]));
                norms.Add(i < n.Length ? rel.MultiplyVector(n[i]).normalized : Vector3.up);
                uvs.Add(i < uv.Length ? uv[i] : Vector2.zero);
                var w = bw[i];
                w.boneIndex0 = remap[w.boneIndex0]; w.boneIndex1 = remap[w.boneIndex1];
                w.boneIndex2 = remap[w.boneIndex2]; w.boneIndex3 = remap[w.boneIndex3];
                weights.Add(w);
            }
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var t = mesh.GetTriangles(s);
                var dst = tris[groupOf[slot++]];
                for (int k = 0; k < t.Length; k++) dst.Add(baseV + t[k]);
            }
        }

        var m = new Mesh { name = "PersonFar" };
        if (verts.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.boneWeights = weights.ToArray();
        m.bindposes = bind.ToArray();
        m.subMeshCount = groups;
        for (int g = 0; g < groups; g++) m.SetTriangles(tris[g], g, false);
        m.RecalculateBounds();
        return new Merged { mesh = m, boneNames = names.ToArray() };
    }

    static Mesh Coarse(Mesh src)
    {
        if (src == null) return null;
        Mesh m;
        if (_coarse.TryGetValue(src, out m)) return m;
        m = null;
        if (src.isReadable || Application.isEditor)
            m = Simplify(src);
        _coarse[src] = m;
        return m;
    }

    // Vertex clustering: one vertex per grid cell (and texture region), triangles that
    // collapse are dropped. Skin weights come from the vertex that represents the cell.
    static Mesh Simplify(Mesh src)
    {
        var v = src.vertices;
        var n = src.normals;
        var uv = src.uv;
        var bw = src.boneWeights;
        if (v.Length == 0 || bw.Length != v.Length) return null;
        bool hasN = n.Length == v.Length, hasUv = uv.Length == v.Length;

        var size = src.bounds.size;
        float cell = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) / CellsPerHeight;
        var map = new int[v.Length];
        var keys = new Dictionary<long, int>();
        var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nuv = new List<Vector2>(); var nbw = new List<BoneWeight>();
        for (int i = 0; i < v.Length; i++)
        {
            long x = Mathf.FloorToInt(v[i].x / cell) & 0x3FF, y = Mathf.FloorToInt(v[i].y / cell) & 0x3FF, z = Mathf.FloorToInt(v[i].z / cell) & 0x3FF;
            long u = 0, w = 0;
            if (hasUv) { u = Mathf.FloorToInt(uv[i].x * UvCells) & 0x7FF; w = Mathf.FloorToInt(uv[i].y * UvCells) & 0x7FF; }
            long key = x | (y << 10) | (z << 20) | (u << 30) | (w << 41);
            int id;
            if (!keys.TryGetValue(key, out id))
            {
                id = nv.Count;
                keys[key] = id;
                nv.Add(v[i]);
                nn.Add(hasN ? n[i] : Vector3.up);
                nuv.Add(hasUv ? uv[i] : Vector2.zero);
                nbw.Add(bw[i]);
            }
            map[i] = id;
        }

        var m = new Mesh { name = src.name + "_Far" };
        if (nv.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(nv);
        m.SetNormals(nn);
        if (hasUv) m.SetUVs(0, nuv);
        m.boneWeights = nbw.ToArray();
        m.bindposes = src.bindposes;
        m.subMeshCount = src.subMeshCount;
        var seen = new HashSet<long>();
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var t = src.GetTriangles(s);
            var outTris = new List<int>(t.Length / 4);
            seen.Clear();
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                int a = map[t[k]], b = map[t[k + 1]], c = map[t[k + 2]];
                if (a == b || b == c || a == c) continue;
                int lo = Mathf.Min(a, Mathf.Min(b, c)), hi = Mathf.Max(a, Mathf.Max(b, c)), mid = a + b + c - lo - hi;
                if (!seen.Add(((long)lo * 1000003L + mid) * 1000003L + hi)) continue;
                outTris.Add(a); outTris.Add(b); outTris.Add(c);
            }
            m.SetTriangles(outTris, s, false);
        }
        m.bounds = src.bounds;
        return m;
    }
}
