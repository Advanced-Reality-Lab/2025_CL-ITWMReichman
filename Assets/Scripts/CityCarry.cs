using UnityEngine;

// Something carried in one hand that hangs straight down (a shopping bag),
// instead of spinning with the hand as the arm swings.
public class CityCarry : MonoBehaviour
{
    public Transform hand;
    public Transform body;          // the person, for facing
    public float hangBelow = 0.2f;  // from the wrist to the bag's centre

    void LateUpdate()
    {
        if (hand == null) return;
        Vector3 fwd = body != null ? body.forward : transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        transform.position = hand.position + Vector3.down * hangBelow;
        // bag side-on to the walking direction, as it hangs beside the leg
        transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);
    }
}
