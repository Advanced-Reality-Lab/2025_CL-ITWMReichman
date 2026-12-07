using UnityEngine;

// Someone walking while looking at their phone. The walk clip keeps playing; after it,
// each frame the right arm is bent up so the phone sits in front of the chest, and the
// head tips down to the screen, looking up now and then to see where they are going.
// Goes next to a CityWalker, which does the moving.
public class CityPhoneUser : MonoBehaviour
{
    public Material phoneMaterial, screenMaterial;
    public float seed;

    Transform _rArm, _rFore, _rHand, _neck, _head, _phone;
    Renderer _phoneRenderer;
    float _nextGlance, _glanceUntil, _pitch;
    System.Random _rng;

    static Transform Find(Transform root, string suffix)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.EndsWith(suffix)) return t;
        return null;
    }

    // Also run from the editor, so the phone is saved with the scene.
    public void Setup()
    {
        _rArm = Find(transform, ":RightArm");
        _rFore = Find(transform, ":RightForeArm");
        _rHand = Find(transform, ":RightHand");
        _neck = Find(transform, ":Neck");
        _head = Find(transform, ":Head");
        if (_rHand == null || _rFore == null || _head == null) return;

        _phone = _rHand.Find("Phone");
        if (_phone == null)
        {
            _phone = CityPerson.MakePhone(phoneMaterial, screenMaterial).transform;
            _phone.SetParent(_rHand, false);
        }
        _phoneRenderer = _phone.GetComponent<Renderer>();
        // "Based on renderers" evaluates the clip again while drawing, after LateUpdate,
        // which drops the arm back down. CityWalker already turns far-away animations off.
        foreach (var anim in GetComponentsInChildren<Animation>(true))
            anim.cullingType = AnimationCullingType.AlwaysAnimate;
        Hold();
    }

    void Start()
    {
        Setup();
        _rng = new System.Random(Mathf.FloorToInt(seed * 1000f) + 31);
        _nextGlance = Time.time + Range(2f, 8f);
    }

    float Range(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

    void Hold()
    {
        CityPerson.PhoneArm(_rArm, _rFore, _rHand, transform, false);
        CityPerson.HoldPhone(_phone, _rHand, _rFore, _head);
    }

    void LateUpdate()
    {
        // CityWalker hides far-away people; nothing to do then.
        if (_phone == null || _rng == null || (_phoneRenderer != null && !_phoneRenderer.enabled)) return;
        Hold();

        if (Time.time > _nextGlance)
        {
            _glanceUntil = Time.time + Range(0.8f, 1.8f);
            _nextGlance = _glanceUntil + Range(4f, 10f);
        }
        float target = Time.time < _glanceUntil ? 0f : 24f;
        _pitch = Mathf.Lerp(_pitch, target, 1f - Mathf.Exp(-4f * Time.deltaTime));

        Vector3 right = transform.right;
        if (_neck) _neck.rotation = Quaternion.AngleAxis(_pitch * 0.4f, right) * _neck.rotation;
        if (_head) _head.rotation = Quaternion.AngleAxis(_pitch * 0.6f, right) * _head.rotation;
    }
}
