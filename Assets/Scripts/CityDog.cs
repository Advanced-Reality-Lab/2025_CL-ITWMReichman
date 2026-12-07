using UnityEngine;

// A dog on a leash. It moves along its owner's sidewalk loop (a CityWalker on the same
// GameObject does the walking); this script trots the legs, wags the tail and draws the leash
// from the owner's hand to the collar.
public class CityDog : MonoBehaviour
{
    public Transform[] legs = new Transform[4];   // front-left, front-right, back-left, back-right
    public Transform tail;
    public Transform head;
    public Transform collar;
    public Transform ownerHand;
    public LineRenderer leash;

    const int LeashPoints = 10;
    Vector3 _last;
    float _phase, _speed;
    Quaternion[] _legRest;
    Quaternion _tailRest, _headRest;

    void Start()
    {
        _last = transform.position;
        _legRest = new Quaternion[legs.Length];
        for (int i = 0; i < legs.Length; i++) if (legs[i] != null) _legRest[i] = legs[i].localRotation;
        if (tail != null) _tailRest = tail.localRotation;
        if (head != null) _headRest = head.localRotation;
        if (leash != null) leash.positionCount = LeashPoints;
    }

    void LateUpdate()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = transform.position - _last; d.y = 0f;
        _last = transform.position;
        _speed = Mathf.Lerp(_speed, d.magnitude / dt, 1f - Mathf.Exp(-5f * dt));

        // A trot: diagonal legs move together. Stride rate follows speed.
        _phase += dt * _speed * 5.5f;
        float swing = Mathf.Clamp01(_speed / 1.0f) * 30f;
        for (int i = 0; i < legs.Length; i++)
        {
            if (legs[i] == null) continue;
            bool diagA = i == 0 || i == 3;
            float a = Mathf.Sin(_phase + (diagA ? 0f : Mathf.PI)) * swing;
            legs[i].localRotation = _legRest[i] * Quaternion.Euler(a, 0f, 0f);
        }
        float t = Time.time + GetInstanceID() * 0.01f;
        if (tail != null) tail.localRotation = _tailRest * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 9f) * 25f);
        if (head != null) head.localRotation = _headRest * Quaternion.Euler(Mathf.Sin(_phase * 2f) * 3f, Mathf.Sin(t * 0.7f) * 12f, 0f);

        if (leash != null && ownerHand != null && collar != null)
        {
            if (leash.positionCount != LeashPoints) leash.positionCount = LeashPoints;
            Vector3 a = ownerHand.position, b = collar.position;
            float sag = Mathf.Clamp(0.45f - Vector3.Distance(a, b) * 0.15f, 0.08f, 0.35f);
            for (int i = 0; i < LeashPoints; i++)
            {
                float u = i / (LeashPoints - 1f);
                leash.SetPosition(i, Vector3.Lerp(a, b, u) + Vector3.down * sag * 4f * u * (1f - u));
            }
        }
    }
}
