using UnityEngine;

// Drives the camera along the route like a car: driver eye height, right-hand lane,
// slows into corners. The path is baked in the editor from the road mesh.
// Up/Down: speed. Space: stop/go. Hold right mouse: look around (lets go back to the road).
[RequireComponent(typeof(Camera))]
public class RouteDriver : MonoBehaviour
{
    public Vector3[] path;
    public bool loop = true;
    public float cruiseSpeed = 9f;      // m/s, about 32 km/h
    public float cornerSpeed = 4f;
    public float lookAhead = 6f;
    public float eyeHeight = 1.25f;

    float _s;          // distance travelled along the path
    float _speed;
    float _speedScale = 1f;
    bool _stopped;
    float[] _cum;
    float _yawOffset, _pitchOffset;

    void Start()
    {
        if (path == null || path.Length < 2) { enabled = false; return; }
        _cum = new float[path.Length];
        for (int i = 1; i < path.Length; i++)
            _cum[i] = _cum[i - 1] + Vector3.Distance(path[i - 1], path[i]);
        transform.position = Sample(0f) + Vector3.up * eyeHeight;
        transform.rotation = Quaternion.LookRotation(Flat(Sample(lookAhead) - Sample(0f)));
    }

    float Length => _cum[_cum.Length - 1];

    Vector3 Sample(float s)
    {
        if (loop) { s %= Length; if (s < 0) s += Length; }
        else s = Mathf.Clamp(s, 0f, Length);
        int lo = 0, hi = _cum.Length - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (_cum[mid] <= s) lo = mid; else hi = mid; }
        float seg = _cum[hi] - _cum[lo];
        float t = seg > 1e-4f ? (s - _cum[lo]) / seg : 0f;
        return Vector3.Lerp(path[lo], path[hi], t);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v : Vector3.forward; }

    void Update()
    {
        float dt = Time.deltaTime;
        if (Input.GetKeyDown(KeyCode.Space)) _stopped = !_stopped;
        if (Input.GetKey(KeyCode.UpArrow)) _speedScale = Mathf.Min(3f, _speedScale + dt);
        if (Input.GetKey(KeyCode.DownArrow)) _speedScale = Mathf.Max(0.2f, _speedScale - dt);

        // How sharp is the road ahead? Slow down for corners and the U-turn.
        Vector3 a = Flat(Sample(_s + 4f) - Sample(_s));
        Vector3 b = Flat(Sample(_s + 14f) - Sample(_s + 4f));
        float bend = Vector3.Angle(a, b);
        float target = _stopped ? 0f : Mathf.Lerp(cruiseSpeed, cornerSpeed, Mathf.InverseLerp(10f, 70f, bend)) * _speedScale;
        _speed = Mathf.MoveTowards(_speed, target, (target < _speed ? 6f : 2.5f) * dt);

        _s += _speed * dt;
        if (!loop && _s >= Length) { _s = Length; _speed = 0f; }

        Vector3 pos = Sample(_s) + Vector3.up * eyeHeight;
        Vector3 ahead = Sample(_s + lookAhead) + Vector3.up * eyeHeight;
        Quaternion road = Quaternion.LookRotation(Flat(ahead - pos));

        if (Input.GetMouseButton(1))
        {
            _yawOffset = Mathf.Clamp(_yawOffset + Input.GetAxis("Mouse X") * 3f, -150f, 150f);
            _pitchOffset = Mathf.Clamp(_pitchOffset - Input.GetAxis("Mouse Y") * 3f, -40f, 40f);
        }
        else
        {
            _yawOffset = Mathf.Lerp(_yawOffset, 0f, 3f * dt);
            _pitchOffset = Mathf.Lerp(_pitchOffset, 0f, 3f * dt);
        }

        transform.position = pos;
        Quaternion want = road * Quaternion.Euler(_pitchOffset, _yawOffset, 0f);
        transform.rotation = Quaternion.Slerp(transform.rotation, want, 1f - Mathf.Exp(-6f * dt));
    }

    void OnDrawGizmosSelected()
    {
        if (path == null) return;
        Gizmos.color = Color.cyan;
        for (int i = 1; i < path.Length; i++) Gizmos.DrawLine(path[i - 1], path[i]);
    }
}
