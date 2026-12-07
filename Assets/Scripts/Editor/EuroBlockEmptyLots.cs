using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Fills bare paved lots inside the city with buildings.
// A top-down render sorts every half metre of ground into road, curb, open paving or
// "something stands here" (buildings, parks, playgrounds, props). Open paving that is
// enclosed by roads and far enough from the kerb and from anything standing gets a
// building, biggest gaps first, front turned to the nearest road.
// Re-running replaces what the last run placed.
public static partial class EuroBlockLayout
{
    const string LotRootName = "EmptyLotBuildings";
    const float LotRes = 0.5f;           // metres per mask pixel
    const float KerbClear = 4.5f;        // sidewalk stays free; fronts stand at its back edge like the rows
    const float NeighbourClear = 1f;     // gap to existing buildings and parks
    const float MinLotSide = 8f, MaxLotSide = 24f;
    const float OutsideArea = 20000f;    // open areas bigger than this are countryside, not a lot

    const byte Free = 1, Road = 2, Taken = 3;

    [MenuItem("Tools/Euro Blocks/Fill Empty Lots")]
    static void FillEmptyLotsMenu()
    {
        Debug.Log(FillEmptyLots(12345, "Captures/empty_lots_mask.png"));
    }

    public static string FillEmptyLots(int seed, string maskPng)
    {
        var city = GameObject.Find("SceneCity");
        if (city == null) return "no SceneCity";
        var old = GameObject.Find(LotRootName);
        if (old != null) Undo.DestroyObjectImmediate(old);

        // City extent
        Bounds cb = new Bounds();
        bool init = false;
        var euro = GameObject.Find("EuroBlocks");
        foreach (var r in (euro != null ? euro : city).GetComponentsInChildren<Renderer>())
        {
            if (!init) { cb = r.bounds; init = true; } else cb.Encapsulate(r.bounds);
        }
        cb.Expand(new Vector3(30f, 0f, 30f));
        int W = Mathf.CeilToInt(cb.size.x / LotRes), H = Mathf.CeilToInt(cb.size.z / LotRes);
        float x0 = cb.min.x, z0 = cb.min.z;

        var cls = RenderClasses(city, cb, W, H);

        // Open paving reachable from the image border without crossing a road is countryside.
        var outside = new bool[W * H];
        var label = new int[W * H];
        var q = new Queue<int>();
        int nextLabel = 0;
        for (int i = 0; i < W * H; i++)
        {
            if (cls[i] == Road || label[i] != 0) continue;
            nextLabel++;
            var members = new List<int>();
            bool border = false;
            label[i] = nextLabel; q.Enqueue(i);
            while (q.Count > 0)
            {
                int p = q.Dequeue();
                members.Add(p);
                int px = p % W, pz = p / W;
                if (px == 0 || pz == 0 || px == W - 1 || pz == H - 1) border = true;
                if (px > 0) Visit(p - 1, cls, label, nextLabel, q);
                if (px < W - 1) Visit(p + 1, cls, label, nextLabel, q);
                if (pz > 0) Visit(p - W, cls, label, nextLabel, q);
                if (pz < H - 1) Visit(p + W, cls, label, nextLabel, q);
            }
            if (border || members.Count * LotRes * LotRes > OutsideArea)
                foreach (int m in members) outside[m] = true;
        }

        // Distances (metres) to the kerb/road/countryside and to anything standing.
        var roadSrc = new int[W * H];
        var dRoad = Distance(W, H, i => cls[i] == Road || outside[i], roadSrc);
        var taken = new bool[W * H];
        for (int i = 0; i < W * H; i++) taken[i] = cls[i] == Taken;
        var dTaken = Distance(W, H, i => taken[i], null);

        var route = Object.FindObjectOfType<RouteDriver>();
        var rows = LoadAll(VarietyRows);
        var rowsHQ = LoadAll(FullDetail(VarietyRows));
        var rng = new System.Random(seed);
        var root = new GameObject(LotRootName);
        Undo.RegisterCreatedObjectUndo(root, "Fill empty lots");
        root.transform.SetParent(city.transform, true);

        // Candidate centres on a 1 m grid, roomiest first. A candidate that fits nothing now
        // never will (space only shrinks), so each is tried once.
        var cand = new List<int>();
        for (int z = 0; z < H; z += 2)
            for (int x = 0; x < W; x += 2)
            {
                int i = z * W + x;
                if (cls[i] == Free && !outside[i] && dRoad[i] >= KerbClear + MinLotSide * 0.5f && dTaken[i] >= NeighbourClear + MinLotSide * 0.5f)
                    cand.Add(i);
            }
        cand.Sort((a, b) => Mathf.Min(dRoad[b], dTaken[b]).CompareTo(Mathf.Min(dRoad[a], dTaken[a])));

        // Frontage x depth, biggest first.
        var sizes = new List<Vector2>();
        for (float w = MaxLotSide; w >= MinLotSide; w -= 1.5f)
            foreach (float f in new[] { 0.8f, 1f, 0.65f, 1.25f })
            {
                float d = Mathf.Clamp(w * f, MinLotSide, 20f);
                sizes.Add(new Vector2(w, d));
            }
        sizes.Sort((a, b) => (b.x * b.y).CompareTo(a.x * a.y));

        var placedAt = new List<Vector4>();   // x, z, frontage, depth
        GameObject prev = null;
        foreach (int best in cand)
        {
            if (taken[best] || dTaken[best] < NeighbourClear + MinLotSide * 0.5f) continue;
            Vector3 center = new Vector3(x0 + (best % W + 0.5f) * LotRes, GroundY, z0 + (best / W + 0.5f) * LotRes);
            int rs = roadSrc[best];
            Vector3 toRoad = new Vector3(x0 + (rs % W + 0.5f) * LotRes - center.x, 0f, z0 + (rs / W + 0.5f) * LotRes - center.z);
            if (toRoad.sqrMagnitude < 1e-4f) continue;
            toRoad.Normalize();
            Vector3 tangent = new Vector3(toRoad.z, 0f, -toRoad.x);

            Vector2 fit = Vector2.zero;
            foreach (var s in sizes)
                if (RectClear(center, tangent, toRoad, s.x, s.y, x0, z0, W, H, dRoad, dTaken, cls, outside))
                { fit = s; break; }
            if (fit.x <= 0f) continue;

            bool fullDetail = route != null && route.path != null && DistanceToPath(center, route.path) < RouteCorridor;
            var pool = fullDetail ? rowsHQ : rows;
            var prefab = PickModel(pool, VarietyRowWeights, fit.x, prev, rng) ?? PickAny(pool, VarietyRowWeights, prev, rng);
            if (prefab == null) continue;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Undo.RegisterCreatedObjectUndo(inst, "Fill empty lots");
            inst.transform.SetParent(root.transform, true);
            inst.name = "Lot_" + prefab.name;
            Vector3 native = prefab.transform.localScale;
            inst.transform.localScale = native;
            float yaw = Mathf.Atan2(toRoad.x, toRoad.z) * Mathf.Rad2Deg;
            inst.transform.rotation = Quaternion.Euler(0f, yaw + YawOffset(inst), 0f);
            float fw = fit.x / Mathf.Max(0.5f, Span(inst, tangent));
            float fd = fit.y / Mathf.Max(0.5f, Span(inst, toRoad));
            bool xAlongTangent = Mathf.Abs(Vector3.Dot(inst.transform.right, tangent)) > 0.7f;
            float hf = Mathf.Clamp(fw, 0.75f, 1.3f) * (0.92f + (float)rng.NextDouble() * 0.2f);
            inst.transform.localScale = new Vector3(native.x * (xAlongTangent ? fw : fd), native.y * hf, native.z * (xAlongTangent ? fd : fw));
            Ground(inst, center);
            inst.transform.position += Vector3.down * BaseGap(prefab) * WorldBounds(inst).size.y;

            var tint = inst.AddComponent<BuildingTint>();
            tint.tint = Plaster[rng.Next(Plaster.Length)];
            tint.Apply();

            // The lot is taken now.
            float hw = fit.x * 0.5f, hd = fit.y * 0.5f;
            int r = Mathf.CeilToInt(Mathf.Sqrt(hw * hw + hd * hd) / LotRes) + 1;
            int cx = best % W, cz = best / W;
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int px = cx + dx, pz = cz + dz;
                    if (px < 0 || pz < 0 || px >= W || pz >= H) continue;
                    Vector3 wp = new Vector3(x0 + (px + 0.5f) * LotRes - center.x, 0f, z0 + (pz + 0.5f) * LotRes - center.z);
                    if (Mathf.Abs(Vector3.Dot(wp, tangent)) <= hw && Mathf.Abs(Vector3.Dot(wp, toRoad)) <= hd)
                        taken[pz * W + px] = true;
                }
            dTaken = Distance(W, H, i => taken[i], null);
            placedAt.Add(new Vector4(center.x, center.z, fit.x, fit.y));
            prev = prefab;
        }

        if (!string.IsNullOrEmpty(maskPng)) SaveMask(maskPng, cls, outside, taken, W, H);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(city.scene);

        var sb = new System.Text.StringBuilder("Filled " + placedAt.Count + " empty lots:");
        foreach (var p in placedAt) sb.Append(" (" + p.x.ToString("F0") + "," + p.y.ToString("F0") + " " + p.z.ToString("F0") + "m)");
        return sb.ToString();
    }

    // Every pixel under the footprint is open paving, back from the kerb and clear of neighbours.
    static bool RectClear(Vector3 c, Vector3 tangent, Vector3 toRoad, float w, float d, float x0, float z0, int W, int H,
                          float[] dRoad, float[] dTaken, byte[] cls, bool[] outside)
    {
        for (float a = -w * 0.5f; a <= w * 0.5f + 1e-3f; a += LotRes)
            for (float b = -d * 0.5f; b <= d * 0.5f + 1e-3f; b += LotRes)
            {
                Vector3 p = c + tangent * a + toRoad * b;
                int px = Mathf.FloorToInt((p.x - x0) / LotRes), pz = Mathf.FloorToInt((p.z - z0) / LotRes);
                if (px < 0 || pz < 0 || px >= W || pz >= H) return false;
                int i = pz * W + px;
                if (cls[i] != Free || outside[i] || dRoad[i] < KerbClear || dTaken[i] < NeighbourClear) return false;
            }
        return true;
    }

    static void Visit(int n, byte[] cls, int[] label, int id, Queue<int> q)
    {
        if (cls[n] == Road || label[n] != 0) return;
        label[n] = id;
        q.Enqueue(n);
    }

    static GameObject PickAny(List<GameObject> models, float[] weights, GameObject prev, System.Random rng)
    {
        float total = 0f;
        for (int i = 0; i < models.Count; i++) if (models[i] != null && models[i] != prev) total += weights[i];
        double r = rng.NextDouble() * total;
        for (int i = 0; i < models.Count; i++)
        {
            if (models[i] == null || models[i] == prev) continue;
            r -= weights[i];
            if (r <= 0) return models[i];
        }
        return null;
    }

    // Two-pass chamfer distance in metres to the nearest pixel where isSource is true.
    // src (optional) receives the index of that nearest pixel.
    static float[] Distance(int W, int H, System.Func<int, bool> isSource, int[] src)
    {
        var d = new float[W * H];
        const float big = 1e9f, a = LotRes, b = LotRes * 1.41421f;
        for (int i = 0; i < d.Length; i++)
        {
            bool s = isSource(i);
            d[i] = s ? 0f : big;
            if (src != null) src[i] = s ? i : -1;
        }
        for (int z = 0; z < H; z++)
            for (int x = 0; x < W; x++)
            {
                int i = z * W + x;
                if (x > 0) Relax(d, src, i, i - 1, a);
                if (z > 0) Relax(d, src, i, i - W, a);
                if (x > 0 && z > 0) Relax(d, src, i, i - W - 1, b);
                if (x < W - 1 && z > 0) Relax(d, src, i, i - W + 1, b);
            }
        for (int z = H - 1; z >= 0; z--)
            for (int x = W - 1; x >= 0; x--)
            {
                int i = z * W + x;
                if (x < W - 1) Relax(d, src, i, i + 1, a);
                if (z < H - 1) Relax(d, src, i, i + W, a);
                if (x < W - 1 && z < H - 1) Relax(d, src, i, i + W + 1, b);
                if (x > 0 && z < H - 1) Relax(d, src, i, i + W - 1, b);
            }
        return d;
    }

    static void Relax(float[] d, int[] src, int i, int n, float step)
    {
        if (d[n] + step < d[i])
        {
            d[i] = d[n] + step;
            if (src != null) src[i] = src[n];
        }
    }

    // Draws the city from above with flat colours: green = open paving, red = road or kerb,
    // white = something stands there. Later draws win (no depth test).
    static byte[] RenderClasses(GameObject city, Bounds cb, int W, int H)
    {
        var shader = Shader.Find("Hidden/Internal-Colored");
        System.Func<Color, Material> mat = c =>
        {
            var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            m.SetColor("_Color", c);
            m.SetInt("_ZTest", (int)CompareFunction.Always);
            m.SetInt("_ZWrite", 0);
            m.SetInt("_Cull", (int)CullMode.Off);
            return m;
        };
        Material green = mat(Color.green), red = mat(Color.red), white = mat(Color.white);

        var camGo = new GameObject("LotMaskCam") { hideFlags = HideFlags.HideAndDontSave };
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.orthographicSize = cb.size.z * 0.5f;
        cam.aspect = cb.size.x / cb.size.z;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 500f;
        camGo.transform.position = new Vector3(cb.center.x, 200f, cb.center.z);
        camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        var rt = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32);
        var cmd = new CommandBuffer();
        cmd.SetRenderTarget(rt);
        cmd.ClearRenderTarget(true, true, Color.black);
        cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);

        var ground = GameObject.Find("Landschaft_Main");
        var standing = new List<Renderer>();
        var free = new List<Renderer>();
        var roads = new List<KeyValuePair<Renderer, int>>();
        if (ground != null)
            foreach (var r in ground.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int s = 0; s < mats.Length; s++)
                {
                    string n = mats[s] != null ? mats[s].name : "";
                    if (n.Contains("gehweg")) free.Add(r);   // drawn whole below; roads go on top
                    else roads.Add(new KeyValuePair<Renderer, int>(r, s));
                }
            }
        var brick = GameObject.Find("BlockBrickSidewalk");
        if (brick != null) free.Add(brick.GetComponent<Renderer>());

        var life = GameObject.Find("CityLife");
        foreach (var r in city.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is SkinnedMeshRenderer) continue;
            if (life != null && r.transform.IsChildOf(life.transform)) continue;
            if (ground != null && r.transform.IsChildOf(ground.transform)) continue;
            string mn = r.sharedMaterial != null ? r.sharedMaterial.name : "";
            bool flat = r.bounds.size.y < 0.4f;
            if (flat && mn.Contains("InfillLot")) { free.Add(r); continue; }
            if (flat && r.name.StartsWith("Road")) { roads.Add(new KeyValuePair<Renderer, int>(r, -1)); continue; }
            standing.Add(r);
        }

        foreach (var r in free)
        {
            int n = r.sharedMaterials.Length;
            for (int s = 0; s < n; s++) cmd.DrawRenderer(r, green, s);
        }
        foreach (var kv in roads)
        {
            if (kv.Value >= 0) cmd.DrawRenderer(kv.Key, red, kv.Value);
            else for (int s = 0; s < kv.Key.sharedMaterials.Length; s++) cmd.DrawRenderer(kv.Key, red, s);
        }
        foreach (var r in standing)
            for (int s = 0; s < r.sharedMaterials.Length; s++) cmd.DrawRenderer(r, white, s);
        Graphics.ExecuteCommandBuffer(cmd);

        var prevRt = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = prevRt;
        var px = tex.GetPixels32();
        var cls = new byte[W * H];
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            if (c.r > 128 && c.g > 128) cls[i] = Taken;
            else if (c.r > 128) cls[i] = Road;
            else if (c.g > 128) cls[i] = Free;
            else cls[i] = Road;   // nothing drawn: treat like the outside
        }

        cmd.Release();
        rt.Release();
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(green); Object.DestroyImmediate(red); Object.DestroyImmediate(white);
        return cls;
    }

    static void SaveMask(string path, byte[] cls, bool[] outside, bool[] taken, int W, int H)
    {
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        var px = new Color32[W * H];
        for (int i = 0; i < px.Length; i++)
        {
            if (cls[i] == Road) px[i] = new Color32(90, 90, 90, 255);
            else if (outside[i]) px[i] = new Color32(40, 40, 60, 255);
            else if (cls[i] == Taken) px[i] = new Color32(230, 230, 230, 255);
            else if (taken[i]) px[i] = new Color32(255, 140, 0, 255);   // new buildings
            else px[i] = new Color32(60, 170, 60, 255);
        }
        tex.SetPixels32(px);
        tex.Apply();
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
    }
}
