using System.Collections.Generic;
using UnityEngine;

// Play mode keeps the original building meshes, skips the shadow map and extra
// lights, and draws only the buildings near the camera.
// The ground stays on: a courtyard or terrain slab is one huge renderer, and
// turning it off by distance also kept the script from settling on the buildings.
public class CityPerformance : MonoBehaviour
{
    const float BuildingReach = 36f;
    const float PropReach = 22f;
    const int HeavyTris = 8000;
    const int HeavyBudget = 220000;

    struct Item
    {
        public Renderer renderer;
        public float reachSqr;
        public bool on;
        public int tris;
        public bool heavy;
    }

    Item[] _items;
    int[] _nearIds;
    float[] _nearDist;
    bool[] _keep;
    int _cursor;
    bool _caughtUp;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // The sun still lights the facades. It no longer redraws the city into a shadow map.
        QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.shadowDistance = 0f;
        QualitySettings.shadowCascades = 1;
        QualitySettings.pixelLightCount = 0;
        QualitySettings.antiAliasing = 0;
        QualitySettings.lodBias = 0.75f;
        QualitySettings.realtimeReflectionProbes = false;

        EnsureMainCamera();

        var go = new GameObject("CityPerformance");
        go.AddComponent<CityPerformance>();
    }

    // Camera.main is only a camera tagged MainCamera. The city scene has none,
    // so the distance pass never ran and every building copy stayed in view.
    static void EnsureMainCamera()
    {
        if (Camera.main != null)
        {
            Camera.main.useOcclusionCulling = true;
            return;
        }

        var cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < cams.Length; i++)
        {
            if (cams[i] == null || !cams[i].enabled) continue;
            cams[i].gameObject.tag = "MainCamera";
            cams[i].useOcclusionCulling = true;
            return;
        }

        var go = new GameObject("Main Camera");
        go.tag = "MainCamera";
        var cam = go.AddComponent<Camera>();
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 1000f;
        cam.fieldOfView = 60f;
        cam.useOcclusionCulling = true;
        go.AddComponent<AudioListener>();
        go.AddComponent<FreeflightCamera>();
        // Street height on the Israeli terrain, looking along +X. Right-mouse look, WASD to move.
        go.transform.position = new Vector3(63f, -3.4f, -22f);
        go.transform.rotation = Quaternion.Euler(8f, 90f, 0f);
    }

    void Start()
    {
        ThinPedestrians();

        var renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var list = new List<Item>(renderers.Length);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            // People hide themselves by distance.
            if (r.GetComponentInParent<CityWalker>() != null || r.GetComponentInParent<CityPerson>() != null)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                continue;
            }

            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (SkipDistanceCull(r)) continue;

            var size = r.bounds.size;
            int tris = CountTris(r);
            bool building = size.y > 6f && (size.x > 5f || size.z > 5f);
            bool heavy = building || tris >= HeavyTris;
            if (building) ForceSingleSided(r);

            float reach = heavy ? BuildingReach : PropReach;
            list.Add(new Item
            {
                renderer = r,
                reachSqr = reach * reach,
                on = r.enabled,
                tris = tris,
                heavy = heavy
            });
        }

        var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            var light = lights[i];
            if (light == null) continue;
            light.shadows = LightShadows.None;
            if (light.type != LightType.Directional)
                light.enabled = false;
        }

        _items = list.ToArray();
        _nearIds = new int[_items.Length];
        _nearDist = new float[_items.Length];
        _keep = new bool[_items.Length];
    }

    // One person each way per block. The saved crowd is denser than play mode needs.
    static void ThinPedestrians()
    {
        var walkers = Object.FindObjectsByType<CityWalker>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var groups = new Dictionary<int, List<CityWalker>>();
        for (int i = 0; i < walkers.Length; i++)
        {
            var w = walkers[i];
            if (w == null || w.companion) continue;
            int key = w.transform.parent != null ? w.transform.parent.GetInstanceID() : 0;
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<CityWalker>();
                groups[key] = list;
            }
            list.Add(w);
        }

        foreach (var list in groups.Values)
        {
            var forward = new List<CityWalker>();
            var back = new List<CityWalker>();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].reverse) back.Add(list[i]);
                else forward.Add(list[i]);
            }
            var keepFwd = Spread(forward);
            var keepBack = Spread(back);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != keepFwd && list[i] != keepBack)
                    list[i].gameObject.SetActive(false);
            }
        }
    }

    static CityWalker Spread(List<CityWalker> sameDir)
    {
        if (sameDir.Count == 0) return null;
        sameDir.Sort((a, b) => a.distance.CompareTo(b.distance));
        return sameDir[sameDir.Count / 2];
    }

    static bool SkipDistanceCull(Renderer r)
    {
        if (r.GetComponent<Terrain>() != null || r.GetComponentInParent<Terrain>() != null)
            return true;

        for (var t = r.transform; t != null; t = t.parent)
        {
            string n = t.name;
            if (n == "Terrain" || n == "Courtyard" || n.StartsWith("Road"))
                return true;
        }

        var s = r.bounds.size;
        return s.y < 3f && s.x > 20f && s.z > 20f;
    }

    // Photo buildings are solid shells. Leaves and playgrounds stay double-sided.
    static void ForceSingleSided(Renderer r)
    {
        for (var t = r.transform; t != null; t = t.parent)
        {
            string n = t.name;
            if (n.Contains("Playground") || n.Contains("Palm") || n.Contains("Tree") || n.Contains("Leaf"))
                return;
        }

        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
            SetBackfaceCull(mats[i]);
    }

    // glTFast writes a different property name per pipeline. 2 is Cull Back.
    static void SetBackfaceCull(Material m)
    {
        if (m == null) return;
        string[] props = { "_Cull", "_CullMode", "_BUILTIN_CullMode" };
        for (int i = 0; i < props.Length; i++)
        {
            if (!m.HasProperty(props[i])) continue;
            if (m.GetFloat(props[i]) < 0.5f)
                m.SetFloat(props[i], 2f);
        }
    }

    static int CountTris(Renderer r)
    {
        Mesh mesh = null;
        var filter = r.GetComponent<MeshFilter>();
        if (filter != null) mesh = filter.sharedMesh;
        else if (r is SkinnedMeshRenderer skin) mesh = skin.sharedMesh;
        if (mesh == null) return 0;
        int tris = 0;
        for (int s = 0; s < mesh.subMeshCount; s++)
            tris += (int)(mesh.GetIndexCount(s) / 3);
        return tris;
    }

    void Update()
    {
        var cam = Camera.main;
        if (cam == null || _items == null || _items.Length == 0) return;
        Vector3 p = cam.transform.position;
        ApplyHeavy(p);

        int budget = _caughtUp ? 24 : _items.Length;
        int flips = 0;
        int n = _items.Length;
        int step = 0;
        for (; step < n && flips < budget; step++)
        {
            int i = _cursor;
            _cursor = (_cursor + 1) % n;
            if (_items[i].heavy) continue;
            var r = _items[i].renderer;
            if (r == null) continue;
            bool on = (r.bounds.center - p).sqrMagnitude <= _items[i].reachSqr;
            if (on == _items[i].on) continue;
            r.enabled = on;
            _items[i].on = on;
            flips++;
        }
        if (!_caughtUp && step >= n)
            _caughtUp = true;
    }

    // The photo buildings are still hundreds of thousands of triangles.
    // Keep the nearest shells, and stop once the view is about 220k.
    void ApplyHeavy(Vector3 p)
    {
        System.Array.Clear(_keep, 0, _keep.Length);
        int n = 0;
        for (int i = 0; i < _items.Length; i++)
        {
            if (!_items[i].heavy || _items[i].renderer == null) continue;
            float d = (_items[i].renderer.bounds.center - p).sqrMagnitude;
            if (d > _items[i].reachSqr) continue;
            _nearIds[n] = i;
            _nearDist[n] = d;
            n++;
        }
        for (int a = 1; a < n; a++)
        {
            int id = _nearIds[a];
            float d = _nearDist[a];
            int b = a;
            while (b > 0 && _nearDist[b - 1] > d)
            {
                _nearIds[b] = _nearIds[b - 1];
                _nearDist[b] = _nearDist[b - 1];
                b--;
            }
            _nearIds[b] = id;
            _nearDist[b] = d;
        }

        int nearest = n > 0 ? _nearIds[0] : -1;
        int spent = 0;
        for (int k = 0; k < n; k++)
        {
            int i = _nearIds[k];
            if (spent + _items[i].tris > HeavyBudget && i != nearest) continue;
            _keep[i] = true;
            spent += _items[i].tris;
        }

        for (int i = 0; i < _items.Length; i++)
        {
            if (!_items[i].heavy) continue;
            var r = _items[i].renderer;
            if (r == null) continue;
            if (_keep[i] == _items[i].on) continue;
            r.enabled = _keep[i];
            _items[i].on = _keep[i];
        }
    }
}
