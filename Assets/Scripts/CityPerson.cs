using UnityEngine;

// A person who stays in one place: waiting at a bus stop or sitting on a bench.
// The characters only ship with a walk clip, so the pose is built from it:
// the mid-stride frame gives a standing body, and sitting bends hips and knees on top of that.
// Hands either hang down, rest on the thighs, or hold something (a phone or a newspaper).
// Small idle motion (looking around, shifting weight, breathing) keeps them from looking frozen.
public class CityPerson : MonoBehaviour
{
    public enum Pose { Stand, Sit }
    public enum Activity { None, Phone, Newspaper }

    public Pose pose = Pose.Stand;
    public Activity activity = Activity.None;
    [Tooltip("World point the head turns toward now and then, e.g. up the road for the bus.")]
    public Vector3 lookTarget;
    public bool hasLookTarget;
    public float seed;
    public Material phoneMaterial, screenMaterial, paperMaterial;

    const float PassingFrame = 0.26f;   // walk clip time with the feet together

    Transform _hips, _spine, _neck, _head, _lUpLeg, _rUpLeg, _lLeg, _rLeg, _lArm, _rArm, _lFore, _rFore, _lHand, _rHand;
    Quaternion _hipsRest, _spineRest, _neckRest, _headRest;
    Vector3 _hipsRestPos;
    Renderer[] _renderers;
    bool _shown = true;
    PersonDetail _detail;
    float _nextGlance, _glanceUntil, _glanceYaw, _curYaw;
    System.Random _rng;

    void Start()
    {
        ApplyPose();
        // Skinned parts are switched by PersonDetail; this list is the props.
        _renderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(true), r => !(r is SkinnedMeshRenderer));
        foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            smr.updateWhenOffscreen = false;
        _detail = new PersonDetail(gameObject);
        _rng = new System.Random(Mathf.FloorToInt(seed * 1000f) + 17);
        _nextGlance = Time.time + Range(1f, 6f);
    }

    float Range(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

    static Transform Find(Transform root, string suffix)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.EndsWith(suffix)) return t;
        return null;
    }

    static Transform FirstChild(Transform t) => t != null && t.childCount > 0 ? t.GetChild(0) : null;

    // Public so the editor can preview the pose too.
    public void ApplyPose()
    {
        var anim = GetComponentInChildren<Animation>(true);
        if (anim != null)
        {
            var clip = anim.clip;
            if (clip != null) clip.SampleAnimation(anim.gameObject, PassingFrame * clip.length);
            anim.Stop();
            anim.enabled = false;
        }

        _hips = Find(transform, ":Hips");
        _spine = Find(transform, ":Spine1");
        _neck = Find(transform, ":Neck");
        _head = Find(transform, ":Head");
        _lUpLeg = Find(transform, ":LeftUpLeg");
        _rUpLeg = Find(transform, ":RightUpLeg");
        _lLeg = Find(transform, ":LeftLeg");
        _rLeg = Find(transform, ":RightLeg");
        _lArm = Find(transform, ":LeftArm");
        _rArm = Find(transform, ":RightArm");
        _lFore = Find(transform, ":LeftForeArm");
        _rFore = Find(transform, ":RightForeArm");
        _lHand = Find(transform, ":LeftHand");
        _rHand = Find(transform, ":RightHand");
        if (_hips == null) return;

        Vector3 right = transform.right, fwd = transform.forward, up = Vector3.up;
        StraightenLeg(_lUpLeg, _lLeg);
        StraightenLeg(_rUpLeg, _rLeg);

        if (pose == Pose.Sit)
        {
            Rotate(_lUpLeg, -88f, right); Rotate(_rUpLeg, -88f, right);
            Rotate(_lLeg, 92f, right); Rotate(_rLeg, 92f, right);
            Rotate(_lUpLeg, -6f, up); Rotate(_rUpLeg, 6f, up);   // knees slightly apart
            if (_spine != null) Rotate(_spine, -6f, right);        // lean back a little
            var foot = Find(transform, ":LeftFoot");
            if (foot != null)
            {
                float drop = foot.position.y - transform.position.y - 0.09f;
                _hips.position -= up * drop;
            }
        }

        // Arms. Default: hanging down when standing, resting on the thighs when sitting.
        bool sit = pose == Pose.Sit;
        Vector3 upperRest = sit ? fwd * 0.3f : fwd * 0.05f;
        Vector3 foreRest = sit ? fwd + Vector3.down * 0.5f : Vector3.down + fwd * 0.18f;
        AimArm(_lArm, _lFore, _lHand, (Vector3.down + upperRest - right * 0.08f).normalized, (foreRest + right * (sit ? 0.1f : -0.04f)).normalized);
        AimArm(_rArm, _rFore, _rHand, (Vector3.down + upperRest + right * 0.08f).normalized, (foreRest - right * (sit ? 0.1f : -0.04f)).normalized);

        if (activity == Activity.Phone)
        {
            PhoneArm(_rArm, _rFore, _rHand, transform, sit);
        }
        else if (activity == Activity.Newspaper)
        {
            AimArm(_lArm, _lFore, _lHand, (Vector3.down + fwd * 0.45f - right * 0.12f).normalized, (fwd + up * 0.55f + right * 0.22f).normalized);
            AimArm(_rArm, _rFore, _rHand, (Vector3.down + fwd * 0.45f + right * 0.12f).normalized, (fwd + up * 0.55f - right * 0.22f).normalized);
        }
        PlaceProps();

        _hipsRest = _hips.localRotation;
        _hipsRestPos = _hips.localPosition;
        if (_spine) _spineRest = _spine.localRotation;
        if (_neck) _neckRest = _neck.localRotation;
        if (_head) _headRest = _head.localRotation;
    }

    void PlaceProps()
    {
        var phone = _rHand != null ? _rHand.Find("Phone") : null;
        var paper = _rHand != null ? _rHand.Find("Newspaper") : null;
        if (activity != Activity.Phone && phone != null) DestroyProp(phone.gameObject);
        if (activity != Activity.Newspaper && paper != null) DestroyProp(paper.gameObject);
        if (_rHand == null || _head == null) return;

        Vector3 fwd = transform.forward;
        if (activity == Activity.Phone)
        {
            if (phone == null) phone = MakePhone(phoneMaterial, screenMaterial).transform;
            phone.SetParent(_rHand, true);
            HoldPhone(phone, _rHand, _rFore, _head);
        }
        else if (activity == Activity.Newspaper && _lHand != null)
        {
            if (paper == null) paper = MakeBox("Newspaper", new Vector3(0.56f, 0.38f, 0.004f), paperMaterial).transform;
            // just past the fingertips, so the hands grip it from behind
            Vector3 lTip = _lHand.position + (_lHand.position - _lFore.position).normalized * 0.15f;
            Vector3 rTip = _rHand.position + (_rHand.position - _rFore.position).normalized * 0.15f;
            Vector3 mid = (lTip + rTip) * 0.5f + fwd * 0.02f + Vector3.up * 0.1f;
            Vector3 toFace = _head.position - mid; toFace.y *= 0.4f;
            paper.SetParent(_rHand, true);
            paper.position = mid;
            paper.rotation = Quaternion.LookRotation(-toFace.normalized, Vector3.up);
        }
    }

    // In the palm, screen turned to the face.
    internal static void HoldPhone(Transform phone, Transform hand, Transform fore, Transform head)
    {
        Vector3 palm = hand.position + (hand.position - fore.position).normalized * 0.07f;
        Vector3 toFace = (head.position - palm).normalized;
        phone.position = palm + toFace * 0.015f;
        phone.rotation = Quaternion.LookRotation(-toFace, Vector3.up);
    }

    internal static GameObject MakePhone(Material phoneMaterial, Material screenMaterial)
    {
        var body = MakeBox("Phone", new Vector3(0.072f, 0.148f, 0.009f), phoneMaterial);
        var screen = MakeBox("Screen", new Vector3(0.064f, 0.134f, 0.001f), screenMaterial);
        screen.transform.SetParent(body.transform, false);
        // the screen faces the person: the phone's back points along +z
        screen.transform.localPosition = new Vector3(0f, 0f, -0.5f);
        screen.transform.localScale = new Vector3(0.064f / 0.072f, 0.134f / 0.148f, 0.15f);
        return body;
    }

    internal static GameObject MakeBox(string name, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) DestroyProp(col);
        go.transform.localScale = size;
        var r = go.GetComponent<Renderer>();
        if (mat != null) r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    static void DestroyProp(Object o)
    {
        if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
    }

    void StraightenLeg(Transform upLeg, Transform leg)
    {
        if (upLeg == null || leg == null) return;
        Aim(upLeg, leg, Vector3.down);
        Aim(leg, FirstChild(leg), Vector3.down);
    }

    // Right elbow by the side, phone in front of the chest.
    internal static void PhoneArm(Transform arm, Transform fore, Transform hand, Transform body, bool sit)
    {
        Vector3 fwd = body.forward, right = body.right;
        AimArm(arm, fore, hand, (Vector3.down + fwd * 0.3f + right * 0.06f).normalized,
               (fwd + Vector3.up * (sit ? 0.55f : 0.85f) - right * 0.45f).normalized);
    }

    static void AimArm(Transform arm, Transform fore, Transform hand, Vector3 upperDir, Vector3 foreDir)
    {
        Aim(arm, fore, upperDir);
        Aim(fore, hand, foreDir);
    }

    // Turn a bone so the direction to its child points along dir.
    internal static void Aim(Transform bone, Transform child, Vector3 dir)
    {
        if (bone == null || child == null) return;
        Vector3 cur = (child.position - bone.position).normalized;
        bone.rotation = Quaternion.FromToRotation(cur, dir) * bone.rotation;
    }

    static void Rotate(Transform t, float deg, Vector3 axis)
    {
        if (t == null) return;
        t.rotation = Quaternion.AngleAxis(deg, axis) * t.rotation;
    }

    void Update()
    {
        var cam = Camera.main;
        if (cam == null || _renderers == null) return;
        // Hidden only past the far clip plane, where the fog is already solid.
        float d2 = (transform.position - cam.transform.position).sqrMagnitude;
        bool show = d2 <= cam.farClipPlane * cam.farClipPlane;
        if (_detail != null) _detail.Update(d2, show);
        if (show != _shown)
        {
            _shown = show;
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].enabled = show;
        }
    }

    void LateUpdate()
    {
        if (!_shown || _hips == null || _rng == null) return;
        float t = Time.time + seed * 37f;

        // breathing and, for standing people, a slow weight shift
        if (_spine) _spine.localRotation = _spineRest * Quaternion.Euler(Mathf.Sin(t * 1.6f) * 1.2f, 0f, 0f);
        if (pose == Pose.Stand)
        {
            float sway = Mathf.Sin(t * 0.35f);
            _hips.localPosition = _hipsRestPos + _hips.parent.InverseTransformVector(transform.right * sway * 0.025f);
            _hips.localRotation = _hipsRest * Quaternion.Euler(0f, 0f, sway * 2f);
        }

        // glance around: up the road for the bus, or at whatever is going on.
        // People busy with a phone or paper look up less often.
        bool busy = activity != Activity.None;
        if (Time.time > _nextGlance)
        {
            _glanceUntil = Time.time + Range(1.5f, 3.5f);
            _nextGlance = _glanceUntil + (busy ? Range(8f, 16f) : Range(3f, 9f));
            if (hasLookTarget && _rng.NextDouble() < 0.7)
            {
                Vector3 to = lookTarget - transform.position; to.y = 0f;
                _glanceYaw = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to, Vector3.up), -70f, 70f);
            }
            else _glanceYaw = Range(-55f, 55f);
        }
        bool glancing = Time.time < _glanceUntil;
        float targetYaw = glancing ? _glanceYaw : 0f;
        _curYaw = Mathf.LerpAngle(_curYaw, targetYaw, 1f - Mathf.Exp(-3f * Time.deltaTime));
        float pitch = busy && !glancing ? 22f : 0f;   // looking down at the screen or page
        _curPitch = Mathf.Lerp(_curPitch, pitch, 1f - Mathf.Exp(-3f * Time.deltaTime));

        if (_neck) _neck.localRotation = _neckRest;
        if (_head) _head.localRotation = _headRest;
        Vector3 right = transform.right;
        if (_neck) _neck.rotation = Quaternion.AngleAxis(_curYaw * 0.4f, Vector3.up) * Quaternion.AngleAxis(_curPitch * 0.4f, right) * _neck.rotation;
        if (_head) _head.rotation = Quaternion.AngleAxis(_curYaw * 0.6f, Vector3.up) * Quaternion.AngleAxis(_curPitch * 0.6f, right) * _head.rotation;
    }

    float _curPitch;
}
