using UnityEngine;

// Undoes PlayerSmoothing's drawing shift before anything else reads or moves the player.
[DefaultExecutionOrder(-1000)]
public class PlayerSmoothingRestore : MonoBehaviour
{
    private PlayerSmoothing smoothing;

    private void Awake() => smoothing = GetComponent<PlayerSmoothing>();

    private void FixedUpdate() => smoothing.Restore();

    private void Update() => smoothing.Restore();
}
