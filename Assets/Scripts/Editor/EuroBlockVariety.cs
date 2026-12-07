using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Mixes up the buildings on the blocks. The layout cycles through the row models in a fixed
// order and puts the same building on every corner, so a street reads as one repeating pattern.
// This keeps every lot (position, frontage, depth, facing) and changes what stands on it:
// a randomly picked model that suits the lot's width, a height a little above or below the
// block's, and a plaster shade.
//
// Detail follows the drive: lots beside the car route get the full-detail models, everything
// further away gets the low-poly ones, which nobody sees up close.
public static partial class EuroBlockLayout
{
    // Low-poly names; the full-detail model is the same name without "_LP".
    // The Arabic building has only one version, light enough for both.
    static readonly string[] VarietyRows =
        { "Bld_TelAvivBld_1_Meshy_LP", "Bld_ApartmentBuilding_LP", "Bld_BauhausApartment_LP", "Bld_BauhausBld_1_Toto_LP", "Bld_ArabicBuilding" };
    static readonly float[] VarietyRowWeights = { 1f, 1f, 1f, 0.7f, 0.4f };
    static readonly string[] VarietyCorners = { "Bld_BauhausBld_1_Toto_LP", "Bld_BauhausApartment_LP", "Bld_ApartmentBuilding_LP" };
    static readonly float[] VarietyCornerWeights = { 0.55f, 0.25f, 0.2f };

    // How far a model may be stretched or squeezed to fill a lot before the facade looks wrong.
    const float MinWidthFit = 0.7f, MaxWidthFit = 1.5f;

    // Lot centres this close to the drive path count as "beside the route".
    const float RouteCorridor = 24f;

    // Tel Aviv plaster: whites, creams, sand, peach, pale grey. Multiplied onto the textures, so kept light.
    static readonly Color[] Plaster =
    {
        new Color(1.00f, 1.00f, 1.00f), new Color(1.00f, 0.97f, 0.90f), new Color(0.98f, 0.93f, 0.82f),
        new Color(1.00f, 0.92f, 0.86f), new Color(0.93f, 0.93f, 0.92f), new Color(1.00f, 0.98f, 0.84f),
        new Color(0.96f, 0.90f, 0.86f), new Color(0.90f, 0.88f, 0.84f)
    };

    [MenuItem("Tools/Euro Blocks/Randomize Buildings")]
    static void RandomizeBuildingsMenu()
    {
        var driver = Object.FindObjectOfType<RouteDriver>();
        int n = RandomizeBuildings(Random.Range(1, 1000000), driver != null ? driver.path : null);
        Debug.Log("Randomized " + n + " buildings" + (driver == null ? " (no RouteDriver open: kept each lot's detail level)." : "."));
    }

    // route: the car's path. Without one, each lot keeps the detail level it has now.
    public static int RandomizeBuildings(int seed, Vector3[] route)
    {
        var root = GameObject.Find("EuroBlocks");
        if (root == null) return 0;
        var rng = new System.Random(seed);
        var rows = LoadAll(VarietyRows);
        var corners = LoadAll(VarietyCorners);
        var rowsHQ = LoadAll(FullDetail(VarietyRows));
        var cornersHQ = LoadAll(FullDetail(VarietyCorners));
        int count = 0;

        foreach (Transform block in root.transform)
        {
            var buildings = new List<GameObject>();
            foreach (Transform c in block)
                if (c.name.Contains("Bld_")) buildings.Add(c.gameObject);

            GameObject prev = null;
            foreach (var old in buildings)
            {
                // The layout only ever put the Toto building on corners.
                bool corner = old.name.StartsWith("Corner_") || (!old.name.StartsWith("Row_") && old.name.Contains("Toto"));
                float yaw = old.transform.eulerAngles.y - YawOffset(old);
                Vector3 outward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 tangent = new Vector3(outward.z, 0f, -outward.x);
                Bounds b = WorldBounds(old);
                float width = Span(old, tangent), depth = Span(old, outward);

                var src = PrefabUtility.GetCorrespondingObjectFromSource(old);
                bool fullDetail = route != null ? DistanceToPath(b.center, route) < RouteCorridor
                                                : !(src != null && src.name.EndsWith("_LP"));
                var pool = corner ? (fullDetail ? cornersHQ : corners) : (fullDetail ? rowsHQ : rows);
                var prefab = PickModel(pool, corner ? VarietyCornerWeights : VarietyRowWeights, width, prev, rng);
                if (prefab == null) { prev = src; continue; }

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                Undo.RegisterCreatedObjectUndo(inst, "Randomize buildings");
                inst.transform.SetParent(block, true);
                inst.transform.SetSiblingIndex(old.transform.GetSiblingIndex());
                inst.name = (corner ? "Corner_" : "Row_") + prefab.name;

                Vector3 native = prefab.transform.localScale;
                inst.transform.localScale = native;
                inst.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg + YawOffset(inst), 0f);
                float fw = width / Mathf.Max(0.5f, Span(inst, tangent));
                float fd = depth / Mathf.Max(0.5f, Span(inst, outward));
                bool xAlongTangent = Mathf.Abs(Vector3.Dot(inst.transform.right, tangent)) > 0.7f;
                inst.transform.localScale = new Vector3(native.x * (xAlongTangent ? fw : fd), native.y * fw, native.z * (xAlongTangent ? fd : fw));

                // Around the block's eaves height, with the same floor-stretch limits as the layout.
                float natural = Mathf.Max(0.5f, WorldBounds(inst).size.y);
                float want = b.size.y * (0.85f + (float)rng.NextDouble() * 0.35f);
                float f = Mathf.Clamp(want / natural, 0.75f, 1.3f);
                var sc = inst.transform.localScale;
                inst.transform.localScale = new Vector3(sc.x, sc.y * f, sc.z);
                Ground(inst, b.center);
                // Ground() puts the lowest vertex on the street; some scans have a stray spike
                // below the walls, which leaves the building floating. Sink by that gap.
                inst.transform.position += Vector3.down * BaseGap(prefab) * WorldBounds(inst).size.y;

                var tint = inst.AddComponent<BuildingTint>();
                tint.tint = Plaster[rng.Next(Plaster.Length)];
                tint.Apply();

                Undo.DestroyObjectImmediate(old);
                prev = prefab;
                count++;
            }
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
        return count;
    }

    static float DistanceToPath(Vector3 p, Vector3[] path)
    {
        float best = float.MaxValue;
        var q = new Vector2(p.x, p.z);
        for (int i = 0; i + 1 < path.Length; i++)
        {
            var a = new Vector2(path[i].x, path[i].z);
            var ab = new Vector2(path[i + 1].x, path[i + 1].z) - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
            best = Mathf.Min(best, (q - (a + ab * t)).magnitude);
        }
        return best;
    }

    static readonly Dictionary<GameObject, float> _baseGap = new Dictionary<GameObject, float>();

    // How far, as a share of the model's height, its walls start above its lowest vertex:
    // the lowest 10 cm slice that holds at least 1% of the vertices. Only gaps over 25 cm count;
    // smaller ones are kerbs and steps that belong on the street.
    static float BaseGap(GameObject prefab)
    {
        float gap;
        if (_baseGap.TryGetValue(prefab, out gap)) return gap;
        gap = 0f;
        var lod = prefab.GetComponentInChildren<LODGroup>(true);
        Renderer r = lod != null && lod.GetLODs().Length > 0 && lod.GetLODs()[0].renderers.Length > 0
            ? lod.GetLODs()[0].renderers[0] : prefab.GetComponentInChildren<Renderer>(true);
        var mf = r != null ? r.GetComponent<MeshFilter>() : null;
        if (mf != null && mf.sharedMesh != null)
        {
            var v = mf.sharedMesh.vertices;
            var ys = new float[v.Length];
            for (int i = 0; i < v.Length; i++) ys[i] = mf.transform.TransformPoint(v[i]).y;
            System.Array.Sort(ys);
            float lo = ys[0], height = ys[ys.Length - 1] - lo;
            var bins = new int[200];
            foreach (var y in ys) { int k = (int)((y - lo) / 0.1f); if (k < bins.Length) bins[k]++; }
            for (int k = 0; k < bins.Length; k++)
                if (bins[k] >= v.Length * 0.01f)
                {
                    float g = k * 0.1f;
                    if (g > 0.25f && height > 0f) gap = g / height;
                    break;
                }
        }
        _baseGap[prefab] = gap;
        return gap;
    }

    static string[] FullDetail(string[] names)
    {
        var r = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
            r[i] = names[i].EndsWith("_LP") ? names[i].Substring(0, names[i].Length - 3) : names[i];
        return r;
    }

    static List<GameObject> LoadAll(string[] names)
    {
        var list = new List<GameObject>();
        foreach (var n in names) list.Add(Load(n));
        return list;
    }

    // Weighted pick among models that fit the lot width, never the same as the neighbour.
    static GameObject PickModel(List<GameObject> models, float[] weights, float width, GameObject prev, System.Random rng)
    {
        var ok = new List<int>();
        float total = 0f;
        for (int i = 0; i < models.Count; i++)
        {
            if (models[i] == null || models[i] == prev) continue;
            float fit = width / NativeWidth(models[i]);
            if (fit < MinWidthFit || fit > MaxWidthFit) continue;
            ok.Add(i);
            total += weights[i];
        }
        if (ok.Count == 0) return null;
        double r = rng.NextDouble() * total;
        foreach (int i in ok)
        {
            r -= weights[i];
            if (r <= 0) return models[i];
        }
        return models[ok[ok.Count - 1]];
    }
}
