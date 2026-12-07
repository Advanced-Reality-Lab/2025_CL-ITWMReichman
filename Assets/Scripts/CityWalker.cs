using UnityEngine;

// Walks a closed loop of sidewalk points (world space) in Play mode, playing the model's walk clip.
public class CityWalker : MonoBehaviour
{
    public Vector3[] path;
    public float speed = 1.3f;
    public float distance;          // current distance along the loop
    public bool reverse;
    [Tooltip("Sideways shift from the path, so two people can walk side by side on the same loop.")]
    public float sideOffset;
    [Tooltip("Part of a pair or group. Play mode keeps it instead of thinning the crowd.")]
    public bool companion;
    [Range(0f, 1f)] public float animPhase;   // so people walking together don't step in lockstep

    float[] _cum;
    float _total;
    Renderer[] _renderers;
    Animation[] _anims;
    bool _shown = true;
    PersonDetail _detail;

    void Start()
    {
        Prepare();
        // Skinned parts are switched by PersonDetail; this list is the props.
        _renderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(true), r => !(r is SkinnedMeshRenderer));
        _anims = GetComponentsInChildren<Animation>(true);
        _detail = new PersonDetail(gameObject);
        foreach (var anim in _anims)
        {
            anim.wrapMode = WrapMode.Loop;
            if (anim.clip != null) anim[anim.clip.name].speed = speed / 1.3f;
            anim.Play();
            if (anim.clip != null && animPhase > 0f) anim[anim.clip.name].normalizedTime = animPhase;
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
            // Hidden only past the far clip plane, where the fog is already solid,
            // so nobody can be seen popping in.
            float reach = cam.farClipPlane * cam.farClipPlane;
            float d2 = (transform.position - cam.transform.position).sqrMagnitude;
            bool show = d2 <= reach;
            if (show != _shown) SetShown(show);
            if (_detail != null) _detail.Update(d2, show);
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
        if (sideOffset != 0f && dir.sqrMagnitude > 1e-4f)
            transform.position += Vector3.Cross(Vector3.up, dir).normalized * sideOffset;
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
