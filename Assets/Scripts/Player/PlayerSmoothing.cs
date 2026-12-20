using UnityEngine;

// Physics runs at 50 Hz and the screen faster, so the player stood still in some frames (stutter). Rigidbody
// interpolation fights the active ragdoll, so only what is drawn is smoothed: after the ragdoll has posed the body the
// whole player is shifted to between the last two physics steps, and PlayerSmoothingRestore puts it back before any
// game logic or physics runs again.
[DefaultExecutionOrder(-40)] // after PlayerActiveRagdoll (-50), before the camera and UI
public class PlayerSmoothing : MonoBehaviour
{
    private const float TeleportDistance = 1f; // further than this in one step is a respawn, not movement

    private Rigidbody rb;
    private Vector3 previous, simulated, drawn;
    private bool sampled, shifted;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        if (!TryGetComponent<PlayerSmoothingRestore>(out _)) gameObject.AddComponent<PlayerSmoothingRestore>();
    }

    private void OnDisable()
    {
        Restore();
        sampled = false;
    }

    private void FixedUpdate()
    {
        previous = rb.position;
        sampled = true;
    }

    private void LateUpdate()
    {
        // A kinematic body is moved by something else (network copy).
        if (!sampled || shifted || rb.isKinematic) return;
        Vector3 step = rb.position - previous;
        if (step.sqrMagnitude > TeleportDistance * TeleportDistance) return;

        float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
        simulated = transform.localPosition;
        transform.position -= step * (1f - alpha);
        drawn = transform.localPosition;
        shifted = true;
    }

    public void Restore()
    {
        if (!shifted) return;
        shifted = false;
        // Moved by someone else since it was drawn (teleport): leave it there.
        if (transform.localPosition == drawn) transform.localPosition = simulated;
        // Hand the move to physics now: left pending it overwrites a later rb.position write (step climbing).
        Physics.SyncTransforms();
    }
}
