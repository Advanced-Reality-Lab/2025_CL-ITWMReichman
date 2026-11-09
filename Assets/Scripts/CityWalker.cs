using UnityEngine;

// Walks a closed loop of sidewalk points (world space) in Play mode, playing the model's walk clip.
public class CityWalker : MonoBehaviour
{
    public Vector3[] path;
    public float speed = 1.3f;
    public float distance;          // current distance along the loop
    public bool reverse;

    const float ActiveDistance = 48f;

    float[] _cum;
    float _total;
    Renderer[] _renderers;
    Animation[] _anims;
    bool _shown = true;

    void Start()
    {
        Prepare();
        _renderers = GetComponentsInChildren<Renderer>(true);
        _anims = GetComponentsInChildren<Animation>(true);
        foreach (var anim in _anims)
        {
            anim.wrapMode = WrapMode.Loop;
            if (anim.clip != null) anim[anim.clip.name].speed = speed / 1.3f;
            anim.Play();
        }
    }

    void Prepare()
    {
        if (path == null || path.Length < 2) return;
        _cum = new float[path.Length + 1];
        for (int i = 0; i < path.Length; i++)
            _cum[i + 1] = _cum[i] + Vector3.Distance(path[i], path[(i + 1) % path.Length]);
        _total = _cum[path.Length];
    }

    void Update()
    {
        var cam = Camera.main;
        if (cam != null)
        {
            float reach = ActiveDistance * ActiveDistance;
            bool show = (transform.position - cam.transform.position).sqrMagnitude <= reach;
            if (show != _shown) SetShown(show);
            if (!show)
            {
                if (_cum == null) Prepare();
                if (_total > 0.1f)
                    distance = Mathf.Repeat(distance + (reverse ? -speed : speed) * Time.deltaTime, _total);
                return;
            }
        }
        Step(Time.deltaTime);
    }

    void SetShown(bool show)
    {
        _shown = show;
        if (_renderers != null)
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].enabled = show;
        if (_anims != null)
            for (int i = 0; i < _anims.Length; i++)
                if (_anims[i] != null) _anims[i].enabled = show;
    }

    // Also driven from the editor by Tools/Euro Blocks/Preview Pedestrians Walking.
    public void Step(float dt)
    {
        if (_cum == null) Prepare();
        if (_cum == null || _total < 0.1f) return;
        distance = Mathf.Repeat(distance + (reverse ? -speed : speed) * dt, _total);
        Vector3 dir;
        transform.position = Sample(distance, out dir);
        if (reverse) dir = -dir;
        if (dir.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), 6f * dt);
    }

    public Vector3 Sample(float s, out Vector3 dir)
    {
        if (_cum == null) Prepare();
        int n = path.Length;
        for (int i = 0; i < n; i++)
        {
            if (s > _cum[i + 1]) continue;
            Vector3 a = path[i], b = path[(i + 1) % n];
            float seg = _cum[i + 1] - _cum[i];
            dir = (b - a).normalized;
            return Vector3.Lerp(a, b, seg < 1e-4f ? 0f : (s - _cum[i]) / seg);
        }
        dir = (path[1] - path[0]).normalized;
        return path[0];
    }
}
