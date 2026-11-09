using UnityEngine;

// Play mode keeps the original building meshes, skips the shadow map and extra
// lights, and draws only the buildings near the camera.
public class CityPerformance : MonoBehaviour
{
    const float BuildingReach = 32f;
    const float PropReach = 28f;

    struct Item
    {
        public Renderer renderer;
        public float reachSqr;
        public bool on;
    }

    Item[] _items;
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

        var go = new GameObject("CityPerformance");
        go.AddComponent<CityPerformance>();
    }

    void Start()
    {
        var renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var list = new System.Collections.Generic.List<Item>(renderers.Length);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            if (r.GetComponentInParent<CityWalker>() != null) continue;

            var size = r.bounds.size;
            float big = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            bool building = size.y > 6f && (size.x > 5f || size.z > 5f);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            float reach = building ? BuildingReach : PropReach;
            list.Add(new Item
            {
                renderer = r,
                reachSqr = reach * reach,
                on = r.enabled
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
    }

    void Update()
    {
        var cam = Camera.main;
        if (cam == null || _items == null || _items.Length == 0) return;
        Vector3 p = cam.transform.position;
        int budget = _caughtUp ? 8 : _items.Length;
        int flips = 0;
        int n = _items.Length;
        int step = 0;
        for (; step < n && flips < budget; step++)
        {
            int i = _cursor;
            _cursor = (_cursor + 1) % n;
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
}
