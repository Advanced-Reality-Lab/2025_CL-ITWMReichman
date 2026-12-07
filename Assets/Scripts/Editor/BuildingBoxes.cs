using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Swaps every street building (40K-140K triangles each) for a painted box of 10 triangles.
// Each building model is photographed once, straight on, from its four sides and from above:
// colour, surface normals (so the sun still picks out balconies and window frames) and depth
// (recessed parts darkened a little). The box stops at the main roof, so water tanks, antennas
// and other roof clutter are gone; on the roof picture they are painted over with the roof
// around them.
//
// The original parts are only switched off, never deleted: Restore brings them back.
public static class BuildingBoxes
{
    const string Dir = "Assets/IsraeliStreet/BuildingBoxes";
    const int Atlas = 2048;
    const int Pad = 8;
    const float MaxDensity = 64f;      // pixels per metre at most
    const float ClutterAbove = 0.35f;  // roof pixels this far above the main roof are clutter
    static readonly string[] Roots = { "EuroBlocks", "IsraeliBuildings", "EmptyLotBuildings" };

    [MenuItem("Tools/Euro Blocks/Bake Building Boxes")]
    static void BakeMenu() { Debug.Log(BakeAll()); }

    [MenuItem("Tools/Euro Blocks/Restore Building Meshes")]
    static void RestoreMenu() { Debug.Log(Restore()); }

    // Deep balconies and loggias all over the front: a flat box can't show them, so these keep
    // their real mesh and only lose what stands on the roof.
    static readonly HashSet<string> KeepReal = new HashSet<string>
    {
        "Bld_BauhausApartment", "Bld_BauhausApartment_LP", "Bld_ApartmentBuilding", "Bld_ApartmentBuilding_LP"
    };

    class Baked { public Mesh mesh; public Material mat; public string info; public Dictionary<Mesh, Mesh> trimmed; }

    class Face
    {
        public string name;
        public Vector3 n, center, u, v;   // world, in the baking pose
        public float w, h;                // metres
        public int px, py, pw, ph;        // place in the atlas
    }

    public static string BakeAll()
    {
        Restore();
        Directory.CreateDirectory(Dir);
        var targets = new List<GameObject>();
        foreach (var rn in Roots)
        {
            var root = GameObject.Find(rn);
            if (root == null) continue;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var go = t.gameObject;
                if (!go.activeInHierarchy || !PrefabUtility.IsOutermostPrefabInstanceRoot(go)) continue;
                string n = ModelName(go);
                if (n == null || !n.StartsWith("Bld_") || n.Contains("Playground") || n.Contains("GasStation")) continue;
                targets.Add(go);
            }
        }

        var cache = new Dictionary<string, Baked>();
        var sb = new System.Text.StringBuilder();
        int done = 0;
        foreach (var go in targets)
        {
            string n = ModelName(go);
            Baked b;
            if (!cache.TryGetValue(n, out b))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(go)));
                b = Bake(prefab, n);
                cache[n] = b;
                if (b != null) sb.Append(b.info).Append('\n');
            }
            if (b == null) continue;
            Apply(go, b);
            done++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        return "Boxed " + done + " buildings from " + cache.Count + " models.\n" + sb;
    }

    public static string Restore()
    {
        int n = 0;
        foreach (var m in Object.FindObjectsByType<BuildingBoxed>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (m.hidden != null)
                foreach (var h in m.hidden) if (h != null) h.SetActive(true);
            if (m.lodGroup != null) m.lodGroup.enabled = true;
            if (m.trimmedFilters != null)
                for (int i = 0; i < m.trimmedFilters.Length; i++)
                    if (m.trimmedFilters[i] != null) m.trimmedFilters[i].sharedMesh = m.originalMeshes[i];
            if (m.box != null) Object.DestroyImmediate(m.box);
            Object.DestroyImmediate(m);
            n++;
        }
        if (n > 0) UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        return "Restored " + n + " buildings.";
    }

    static string ModelName(GameObject go)
    {
        var src = PrefabUtility.GetCorrespondingObjectFromSource(go);
        return src == null ? null : Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(src));
    }

    static void Apply(GameObject go, Baked b)
    {
        if (b.trimmed != null)
        {
            var fs = new List<MeshFilter>();
            var orig = new List<Mesh>();
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh t;
                if (mf.sharedMesh == null) continue;
                if (!b.trimmed.TryGetValue(mf.sharedMesh, out t))
                {
                    // Some instances were given a different (much heavier) export of the same
                    // building; any trimmed mesh of the same size stands in for it.
                    t = null;
                    var sz = mf.sharedMesh.bounds.size;
                    foreach (var cand in b.trimmed.Values)
                        if ((cand.bounds.size - sz).magnitude < 0.05f * sz.magnitude) { t = cand; break; }
                    if (t == null) continue;
                }
                fs.Add(mf); orig.Add(mf.sharedMesh);
                mf.sharedMesh = t;
                // Matte copies of the shiny generated materials (see the _matte.mat files).
                var rend = mf.GetComponent<Renderer>();
                if (rend != null)
                {
                    var mats = rend.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null || mats[i].name.EndsWith("_matte")) continue;
                        var matte = AssetDatabase.LoadAssetAtPath<Material>(Dir + "/" + mats[i].name + "_matte.mat");
                        if (matte != null) mats[i] = matte;
                    }
                    rend.sharedMaterials = mats;
                }
            }
            var mk = go.GetComponent<BuildingBoxed>() ?? go.AddComponent<BuildingBoxed>();
            mk.trimmedFilters = fs.ToArray();
            mk.originalMeshes = orig.ToArray();
            return;
        }
        var hidden = new List<GameObject>();
        foreach (Transform c in go.transform)
            if (c.gameObject.activeSelf) { hidden.Add(c.gameObject); c.gameObject.SetActive(false); }
        var lod = go.GetComponent<LODGroup>();
        if (lod != null) lod.enabled = false;

        var box = new GameObject("BuildingBox");
        box.transform.SetParent(go.transform, false);
        box.AddComponent<MeshFilter>().sharedMesh = b.mesh;
        var r = box.AddComponent<MeshRenderer>();
        r.sharedMaterial = b.mat;

        var mark = go.GetComponent<BuildingBoxed>() ?? go.AddComponent<BuildingBoxed>();
        mark.box = box;
        mark.hidden = hidden.ToArray();
        mark.lodGroup = lod;
        var tint = go.GetComponent<BuildingTint>();
        if (tint != null) tint.Apply();
    }

    static Baked Bake(GameObject prefab, string name)
    {
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        inst.hideFlags = HideFlags.HideAndDontSave;
        inst.transform.position = Vector3.zero;
        var bakeShader = Shader.Find("Hidden/BoxBake");
        var camGo = new GameObject("BoxBakeCam") { hideFlags = HideFlags.HideAndDontSave };
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        var mats = new List<Material>();
        try
        {
            // The full-detail parts only (not the LOD1 copies).
            var rs = new List<Renderer>();
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && r.gameObject.activeInHierarchy && !r.name.StartsWith("LOD1")) rs.Add(r);
            if (rs.Count == 0) return null;
            var bake = new Material[rs.Count][];
            Bounds bb = rs[0].bounds;
            for (int i = 0; i < rs.Count; i++)
            {
                bb.Encapsulate(rs[i].bounds);
                var sm = rs[i].sharedMaterials;
                bake[i] = new Material[sm.Length];
                for (int s = 0; s < sm.Length; s++)
                {
                    var m = new Material(bakeShader) { hideFlags = HideFlags.HideAndDontSave };
                    mats.Add(m);
                    bake[i][s] = m;
                    var o = sm[s];
                    if (o == null) continue;
                    string tp = o.HasProperty("baseColorTexture") ? "baseColorTexture" : o.HasProperty("_MainTex") ? "_MainTex" : null;
                    if (tp != null)
                    {
                        m.SetTexture("_MainTex", o.GetTexture(tp));
                        m.SetTextureScale("_MainTex", o.GetTextureScale(tp));
                        m.SetTextureOffset("_MainTex", o.GetTextureOffset(tp));
                    }
                    if (o.HasProperty("baseColorFactor")) m.SetColor("_Color", o.GetColor("baseColorFactor"));
                    else if (o.HasProperty("_Color")) m.SetColor("_Color", o.GetColor("_Color"));
                }
            }

            // 1. Find the main roof: the most common height seen from above, in the upper part.
            float minY = bb.min.y, maxY = bb.max.y;
            var topN = Vector3.up;
            int hw = Mathf.CeilToInt(bb.size.x * 8f), hh = Mathf.CeilToInt(bb.size.z * 8f);
            var topCenter = new Vector3(bb.center.x, maxY, bb.center.z);
            Color[] hmap = Shoot(cam, rs, bake, 1, topCenter, topN, Vector3.forward, bb.size.x, bb.size.z, maxY - minY + 1f, maxY, hw, hh, out _);
            var hist = new int[Mathf.CeilToInt((maxY - minY) / 0.25f) + 2];
            int covered = 0;
            foreach (var c in hmap)
            {
                if (c.r == 0f && c.g == 0f && c.b == 0f) continue;   // nothing there
                float y = maxY - c.a;
                if (y < minY + 0.4f * (maxY - minY)) continue;
                hist[Mathf.Clamp(Mathf.FloorToInt((y - minY) / 0.25f), 0, hist.Length - 1)]++;
                covered++;
            }
            int mode = 0;
            for (int i = 1; i < hist.Length; i++) if (hist[i] > hist[mode]) mode = i;
            float roofY = minY + (mode + 1) * 0.25f;
            roofY = Mathf.Min(roofY, maxY);
            float H = roofY - minY;

            if (KeepReal.Contains(name))
            {
                var map = new Dictionary<Mesh, Mesh>();
                int cut = 0, total = 0;
                foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    var src = mf.sharedMesh;
                    if (src == null || map.ContainsKey(src)) continue;
                    int c, tot;
                    var trimmedMesh = TrimAbove(src, mf.transform.localToWorldMatrix, roofY + ClutterAbove, out c, out tot);
                    Straighten(trimmedMesh, inst.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix, true);
                    string mp = Dir + "/" + name + "_" + mf.name + "_roofless.asset";
                    var oldM = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
                    if (oldM != null) { EditorUtility.CopySerialized(trimmedMesh, oldM); Object.DestroyImmediate(trimmedMesh); trimmedMesh = oldM; oldM.MarkModified(); oldM.UploadMeshData(false); EditorUtility.SetDirty(oldM); }
                    else AssetDatabase.CreateAsset(trimmedMesh, mp);
                    map[src] = trimmedMesh;
                    cut += c; total += tot;
                }
                AssetDatabase.SaveAssets();
                return new Baked
                {
                    trimmed = map,
                    info = name + ": kept as real mesh, roof at " + H.ToString("F1") + " m, removed " + cut + " of " + total + " triangles above it"
                };
            }

            // 2. Faces of the box, in the baking pose.
            Vector3 c0 = new Vector3(bb.center.x, minY + H * 0.5f, bb.center.z);
            float ex = bb.extents.x, ez = bb.extents.z;
            var faces = new List<Face>
            {
                new Face { name = "+z", n = Vector3.forward, center = c0 + Vector3.forward * ez, w = bb.size.x, h = H },
                new Face { name = "-z", n = Vector3.back,    center = c0 + Vector3.back * ez,    w = bb.size.x, h = H },
                new Face { name = "+x", n = Vector3.right,   center = c0 + Vector3.right * ex,   w = bb.size.z, h = H },
                new Face { name = "-x", n = Vector3.left,    center = c0 + Vector3.left * ex,    w = bb.size.z, h = H },
                new Face { name = "top", n = Vector3.up, center = new Vector3(bb.center.x, roofY, bb.center.z), w = bb.size.x, h = bb.size.z },
            };
            float density = Pack(faces);

            var alb = new Color32[Atlas * Atlas];
            var nrm = new Color32[Atlas * Atlas];
            var occ = new Color32[Atlas * Atlas];
            var have = new bool[Atlas * Atlas];
            foreach (var f in faces)
            {
                bool top = f.n == Vector3.up;
                Vector3 up = top ? Vector3.forward : Vector3.up;
                float depthRange = top ? (maxY - minY) + 1f : 2f * Mathf.Max(ex, ez) + 1f;
                float plane = Vector3.Dot(f.n, f.center);
                Vector3 right;
                // Roof: shoot from above the clutter so it can be recognised and painted over.
                Vector3 shotCenter = top ? new Vector3(f.center.x, maxY, f.center.z) : f.center;
                float shotPlane = top ? maxY : plane;
                Color[] col = Shoot(cam, rs, bake, 0, shotCenter, f.n, up, f.w, f.h, depthRange, shotPlane, f.pw, f.ph, out right);
                Color[] nd = Shoot(cam, rs, bake, 1, shotCenter, f.n, up, f.w, f.h, depthRange, plane, f.pw, f.ph, out right);
                f.u = right;
                f.v = Vector3.Cross(f.n, right).normalized;
                if (Vector3.Dot(f.v, up) < 0f) f.v = -f.v;
                for (int y = 0; y < f.ph; y++)
                    for (int x = 0; x < f.pw; x++)
                    {
                        int i = y * f.pw + x;
                        if (col[i].a < 0.5f) continue;                 // nothing seen
                        float depth = nd[i].a;                         // metres behind the face
                        if (top && depth < -ClutterAbove) continue;    // roof clutter: paint over
                        Vector3 N = new Vector3(nd[i].r, nd[i].g, nd[i].b) * 2f - Vector3.one;
                        Vector3 tn = new Vector3(Vector3.Dot(N, f.u), Vector3.Dot(N, f.v), Mathf.Max(0.15f, Vector3.Dot(N, f.n))).normalized;
                        float o = 1f - 0.45f * Mathf.Clamp01((depth - 0.05f) / (top ? 3f : 1.2f));
                        int a = (f.py + y) * Atlas + f.px + x;
                        alb[a] = col[i];
                        nrm[a] = new Color(tn.x * 0.5f + 0.5f, tn.y * 0.5f + 0.5f, tn.z * 0.5f + 0.5f, 1f);
                        byte ob = (byte)Mathf.RoundToInt(o * 255f);
                        occ[a] = new Color32(ob, ob, ob, 255);
                        have[a] = true;
                    }
            }
            Fill(have, alb, nrm, occ, faces);

            string bas = Dir + "/" + name;
            var albT = Save(bas + "_color.png", alb, false, false);
            var nrmT = Save(bas + "_normal.png", nrm, true, false);
            var occT = Save(bas + "_occlusion.png", occ, false, true);

            string matPath = bas + "_box.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(mat, matPath); }
            mat.SetTexture("_MainTex", albT);
            mat.SetTexture("_BumpMap", nrmT);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_OcclusionMap", occT);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.SetFloat("_Glossiness", 0.12f);
            mat.SetFloat("_Metallic", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);

            var mesh = BoxMesh(faces, inst.transform, name);
            string meshPath = bas + "_box.asset";
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (old != null) { old.Clear(); EditorUtility.CopySerialized(mesh, old); Object.DestroyImmediate(mesh); mesh = old; EditorUtility.SetDirty(old); }
            else AssetDatabase.CreateAsset(mesh, meshPath);
            AssetDatabase.SaveAssets();

            return new Baked
            {
                mesh = mesh,
                mat = mat,
                info = name + ": " + bb.size.x.ToString("F1") + " x " + bb.size.z.ToString("F1") + " m, full height " + (maxY - minY).ToString("F1")
                       + " m, box roof at " + H.ToString("F1") + " m, " + density.ToString("F0") + " px/m"
            };
        }
        finally
        {
            Object.DestroyImmediate(inst);
            Object.DestroyImmediate(camGo);
            foreach (var m in mats) Object.DestroyImmediate(m);
        }
    }

    // Orthographic picture of the face: camera outside, looking back along -n.
    // pass 0 returns colour (a = 1 where something was hit), pass 1 normal and depth behind 'plane'.
    static Color[] Shoot(Camera cam, List<Renderer> rs, Material[][] bake, int pass, Vector3 center, Vector3 n, Vector3 up,
                         float w, float h, float depthRange, float plane, int pw, int ph, out Vector3 right)
    {
        cam.transform.position = center + n * 1f;
        cam.transform.rotation = Quaternion.LookRotation(-n, up);
        right = cam.transform.right;
        cam.orthographicSize = h * 0.5f;
        cam.aspect = w / h;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = depthRange + 2f;

        var fmt = pass == 0 ? RenderTextureFormat.ARGB32 : RenderTextureFormat.ARGBFloat;
        var rt = RenderTexture.GetTemporary(pw, ph, 24, fmt, RenderTextureReadWrite.Linear);
        var cmd = new CommandBuffer();
        cmd.SetRenderTarget(rt);
        cmd.ClearRenderTarget(true, true, new Color(0, 0, 0, 0));
        cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
        cmd.SetGlobalVector("_BakeFace", new Vector4(n.x, n.y, n.z, plane));
        for (int i = 0; i < rs.Count; i++)
        {
            int subs = rs[i].sharedMaterials.Length;
            for (int s = 0; s < subs; s++) cmd.DrawRenderer(rs[i], bake[i][s], s, pass);
        }
        Graphics.ExecuteCommandBuffer(cmd);
        cmd.Release();

        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(pw, ph, pass == 0 ? TextureFormat.RGBA32 : TextureFormat.RGBAFloat, false, true);
        tex.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        var px = tex.GetPixels();
        Object.DestroyImmediate(tex);
        return px;
    }

    // Shelf-packs the faces into the atlas at the highest density that fits.
    static float Pack(List<Face> faces)
    {
        for (float d = MaxDensity; d > 4f; d *= 0.95f)
        {
            int x = Pad, y = Pad, rowH = 0;
            bool ok = true;
            foreach (var f in faces)
            {
                f.pw = Mathf.Max(8, Mathf.CeilToInt(f.w * d));
                f.ph = Mathf.Max(8, Mathf.CeilToInt(f.h * d));
                if (x + f.pw + Pad > Atlas) { x = Pad; y += rowH + 2 * Pad; rowH = 0; }
                if (x + f.pw + Pad > Atlas || y + f.ph + Pad > Atlas) { ok = false; break; }
                f.px = x; f.py = y;
                x += f.pw + 2 * Pad;
                rowH = Mathf.Max(rowH, f.ph);
            }
            if (ok) return d;
        }
        return 4f;
    }

    // Every empty pixel takes the values of the nearest painted pixel: fills holes, painted-over
    // roof clutter and the padding between faces (so mipmaps don't bleed).
    static void Fill(bool[] have, Color32[] alb, Color32[] nrm, Color32[] occ, List<Face> faces)
    {
        var q = new Queue<int>();
        for (int i = 0; i < have.Length; i++) if (have[i]) q.Enqueue(i);
        if (q.Count == 0) return;
        // keep each face's holes filled from its own pixels: run inside each face rect first
        var faceOf = new int[have.Length];
        for (int i = 0; i < faceOf.Length; i++) faceOf[i] = -1;
        for (int k = 0; k < faces.Count; k++)
        {
            var f = faces[k];
            for (int y = Mathf.Max(0, f.py - Pad); y < Mathf.Min(Atlas, f.py + f.ph + Pad); y++)
                for (int x = Mathf.Max(0, f.px - Pad); x < Mathf.Min(Atlas, f.px + f.pw + Pad); x++)
                    faceOf[y * Atlas + x] = k;
        }
        while (q.Count > 0)
        {
            int p = q.Dequeue();
            int px = p % Atlas, py = p / Atlas;
            for (int k = 0; k < 4; k++)
            {
                int nx = px + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = py + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= Atlas || ny >= Atlas) continue;
                int n = ny * Atlas + nx;
                if (have[n] || faceOf[n] != faceOf[p]) continue;
                have[n] = true;
                alb[n] = alb[p];
                nrm[n] = nrm[p];
                occ[n] = occ[p];
                q.Enqueue(n);
            }
        }
        for (int i = 0; i < have.Length; i++)
            if (!have[i]) { alb[i] = new Color32(128, 128, 128, 255); nrm[i] = new Color32(128, 128, 255, 255); occ[i] = new Color32(255, 255, 255, 255); }
    }

    static Texture2D Save(string path, Color32[] px, bool normal, bool linear)
    {
        var tex = new Texture2D(Atlas, Atlas, TextureFormat.RGB24, false);
        tex.SetPixels32(px);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        imp.sRGBTexture = !(normal || linear);
        imp.mipmapEnabled = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.anisoLevel = 8;
        imp.maxTextureSize = Atlas;
        imp.textureCompression = TextureImporterCompression.CompressedHQ;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // Copy of the mesh without the triangles lying wholly above cutY (world height in the baking pose).
    static Mesh TrimAbove(Mesh src, Matrix4x4 toWorld, float cutY, out int cut, out int total)
    {
        var m = Object.Instantiate(src);
        m.name = src.name + "_roofless";
        var v = src.vertices;
        var y = new float[v.Length];
        for (int i = 0; i < v.Length; i++) y[i] = toWorld.MultiplyPoint3x4(v[i]).y;
        cut = 0; total = 0;
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var t = src.GetTriangles(s);
            var keep = new List<int>(t.Length);
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                total++;
                if (y[t[k]] > cutY && y[t[k + 1]] > cutY && y[t[k + 2]] > cutY) { cut++; continue; }
                keep.Add(t[k]); keep.Add(t[k + 1]); keep.Add(t[k + 2]);
            }
            m.SetTriangles(keep, s, false);
        }
        return m;
    }

    // Generated meshes carry normals that wander off the walls they sit on, so flat walls catch
    // the light in smears and wedges. Triangles that lie on a wall, floor or ceiling plane of the
    // building get exactly that direction (hard edge where two walls meet); curved parts such as
    // rounded balconies are shaded smoothly from their own triangles.
    static void Straighten(Mesh m, Matrix4x4 meshToRoot, bool flatWalls)
    {
        var n0 = m.normals;

        // Some triangles are wound backwards; the double-sided shader then lights them from
        // behind and they show up as dark or bright shards. Turn them to face their normals.
        var v = m.vertices;
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var t = m.GetTriangles(s);
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                var fn = Vector3.Cross(v[t[k + 1]] - v[t[k]], v[t[k + 2]] - v[t[k]]);
                if (Vector3.Dot(fn, n0[t[k]] + n0[t[k + 1]] + n0[t[k + 2]]) < 0f) { int x = t[k + 1]; t[k + 1] = t[k + 2]; t[k + 2] = x; }
            }
            m.SetTriangles(t, s, false);
        }
        if (flatWalls) FlatWalls(m, meshToRoot);
        m.RecalculateTangents();
    }

    const float WallSnapCos = 0.906f;    // within 25 degrees of a wall/floor direction: lies on that plane
    const float CreaseCos = 0.5f;        // curved parts blend only across bends under 60 degrees

    // Rebuilds the normals from the triangles alone (expects outward winding). Vertices are split
    // where neighbouring triangles want different normals, so each wall shades as one flat plane.
    public static void FlatWalls(Mesh m, Matrix4x4 meshToRoot)
    {
        var rootToMesh = meshToRoot.inverse;
        Vector3[] axes = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        for (int i = 0; i < axes.Length; i++) axes[i] = rootToMesh.MultiplyVector(axes[i]).normalized;

        var v = m.vertices;
        int subs = m.subMeshCount;
        var tris = new int[subs][];
        int triCount = 0;
        for (int s = 0; s < subs; s++) { tris[s] = m.GetTriangles(s); triCount += tris[s].Length / 3; }

        // Face normal, area and wall group (0-5 = axis, 6 = curved) of every triangle.
        var fn = new Vector3[triCount]; var fa = new float[triCount]; var group = new int[triCount];
        var weld = new Dictionary<Vector3Int, List<int>>();   // position -> triangles touching it
        int f = 0;
        for (int s = 0; s < subs; s++)
            for (int k = 0; k + 2 < tris[s].Length; k += 3, f++)
            {
                var c = Vector3.Cross(v[tris[s][k + 1]] - v[tris[s][k]], v[tris[s][k + 2]] - v[tris[s][k]]);
                float len = c.magnitude;
                fa[f] = len * 0.5f;
                fn[f] = len > 1e-12f ? c / len : Vector3.up;
                int best = 0; float bd = -2f;
                for (int a = 0; a < 6; a++) { float d = Vector3.Dot(fn[f], axes[a]); if (d > bd) { bd = d; best = a; } }
                group[f] = bd >= WallSnapCos ? best : 6;
                if (group[f] == 6)
                    for (int j = 0; j < 3; j++)
                    {
                        var key = WeldKey(v[tris[s][k + j]]);
                        List<int> list;
                        if (!weld.TryGetValue(key, out list)) weld[key] = list = new List<int>();
                        list.Add(f);
                    }
            }

        // One output vertex per (source vertex, normal) pair.
        var remap = new Dictionary<long, int>();
        var srcIndex = new List<int>();
        var normals = new List<Vector3>();
        var newTris = new int[subs][];
        f = 0;
        for (int s = 0; s < subs; s++)
        {
            newTris[s] = new int[tris[s].Length];
            for (int k = 0; k + 2 < tris[s].Length; k += 3, f++)
                for (int j = 0; j < 3; j++)
                {
                    int vi = tris[s][k + j];
                    Vector3 nn; long code;
                    if (group[f] < 6) { nn = axes[group[f]]; code = 1L << 30 | (long)group[f]; }
                    else
                    {
                        nn = Vector3.zero;
                        foreach (int g in weld[WeldKey(v[vi])])
                            if (Vector3.Dot(fn[g], fn[f]) > CreaseCos) nn += fn[g] * fa[g];
                        nn = nn.sqrMagnitude > 1e-20f ? nn.normalized : fn[f];
                        code = (long)Mathf.RoundToInt((nn.x + 1f) * 511f) << 20 | (long)Mathf.RoundToInt((nn.y + 1f) * 511f) << 10 | (long)Mathf.RoundToInt((nn.z + 1f) * 511f);
                    }
                    long rk = (long)vi << 31 | code;
                    int ni;
                    if (!remap.TryGetValue(rk, out ni))
                    {
                        ni = srcIndex.Count; remap[rk] = ni;
                        srcIndex.Add(vi); normals.Add(nn);
                    }
                    newTris[s][k + j] = ni;
                }
        }

        // Copy every other vertex attribute over to the split vertices.
        var uvs = new List<Vector4>[8];
        for (int ch = 0; ch < 8; ch++)
            if (m.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + ch)))
            { uvs[ch] = new List<Vector4>(); m.GetUVs(ch, uvs[ch]); }
        var cols = m.colors;
        var pos = new Vector3[srcIndex.Count];
        var outCols = cols.Length > 0 ? new Color[srcIndex.Count] : null;
        var outUvs = new List<Vector4>[8];
        for (int ch = 0; ch < 8; ch++) if (uvs[ch] != null) outUvs[ch] = new List<Vector4>(srcIndex.Count);
        for (int i = 0; i < srcIndex.Count; i++)
        {
            int si = srcIndex[i];
            pos[i] = v[si];
            if (outCols != null) outCols[i] = cols[si];
            for (int ch = 0; ch < 8; ch++) if (outUvs[ch] != null) outUvs[ch].Add(uvs[ch][si]);
        }

        var bounds = m.bounds;
        m.Clear();
        m.indexFormat = pos.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m.vertices = pos;
        m.SetNormals(normals);
        if (outCols != null) m.colors = outCols;
        for (int ch = 0; ch < 8; ch++) if (outUvs[ch] != null) m.SetUVs(ch, outUvs[ch]);
        m.subMeshCount = subs;
        for (int s = 0; s < subs; s++) m.SetTriangles(newTris[s], s, false);
        m.bounds = bounds;
    }

    static Vector3Int WeldKey(Vector3 p) { return new Vector3Int(Mathf.RoundToInt(p.x * 1e4f), Mathf.RoundToInt(p.y * 1e4f), Mathf.RoundToInt(p.z * 1e4f)); }

    // Re-shades the saved roofless meshes in place (Tools/Euro Blocks/Flatten Kept Building Walls).
    [MenuItem("Tools/Euro Blocks/Flatten Kept Building Walls")]
    public static void FlattenSavedWalls()
    {
        foreach (var guid in AssetDatabase.FindAssets("_roofless t:Mesh", new[] { Dir }))
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(p);
            if (mesh == null) continue;
            FlatWalls(mesh, Matrix4x4.identity);
            mesh.RecalculateTangents();
            mesh.MarkModified(); mesh.UploadMeshData(false);
            EditorUtility.SetDirty(mesh);
        }
        AssetDatabase.SaveAssets();
    }

    // Four walls and a roof (no floor), in the building root's own space.
    static Mesh BoxMesh(List<Face> faces, Transform root, string name)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<Vector4>(); var uv = new List<Vector2>(); var tri = new List<int>();
        foreach (var f in faces)
        {
            int b = v.Count;
            Vector3 hu = f.u * f.w * 0.5f, hv = f.v * f.h * 0.5f;
            Vector3[] corners = { f.center - hu - hv, f.center - hu + hv, f.center + hu + hv, f.center + hu - hv };
            Vector2[] uvs =
            {
                new Vector2(f.px, f.py), new Vector2(f.px, f.py + f.ph),
                new Vector2(f.px + f.pw, f.py + f.ph), new Vector2(f.px + f.pw, f.py)
            };
            Vector3 ln = root.InverseTransformDirection(f.n).normalized;
            Vector3 lu = root.InverseTransformDirection(f.u).normalized;
            Vector3 lv = root.InverseTransformDirection(f.v).normalized;
            float sign = Vector3.Dot(Vector3.Cross(ln, lu), lv) >= 0f ? 1f : -1f;
            for (int k = 0; k < 4; k++)
            {
                v.Add(root.InverseTransformPoint(corners[k]));
                n.Add(ln);
                t.Add(new Vector4(lu.x, lu.y, lu.z, sign));
                uv.Add(uvs[k] / Atlas);
            }
            tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
        }
        var m = new Mesh { name = name + "_box" };
        m.SetVertices(v); m.SetNormals(n); m.SetTangents(t); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        return m;
    }
}
