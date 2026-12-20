using UnityEngine;
using UnityEngine.Events;

public class Car_Active : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private LayerMask whatIsPlayer;
    [SerializeField] private GameObject mockPlayerObject;
    [SerializeField] private Rigidbody rb;

    [Header("Settings")]
    [SerializeField] private float maxLifeTime;
    [SerializeField] private float maxMoveForce;
    [SerializeField] private float minMoveForce;

    [Header("Events")]
    [SerializeField] private UnityEvent onCrashEvent;

    private float movementForce;
    private float counter;
    private bool isOnLane;

    private void OnEnable()
    {
        counter = 0f;
        isOnLane = false;
        movementForce = Random.Range(minMoveForce, maxMoveForce);
        mockPlayerObject.SetActive(false);
        rb.WakeUp();
    }

    private void OnDisable()
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.Sleep();
    }

    private void FixedUpdate()
    {
        // Not in OnEnable: by the first physics step every spawner has put the car on its lane.
        if (!isOnLane) LockToLane();
        rb.AddForce(transform.forward * movementForce);
    }

    // The car weighs as much as the player and only its rotation was frozen, so a touch from the side pushed it out of its
    // lane for good. Frozen across the road and in height it can only drive along the lane, and the player is the one that
    // gives way. Physics can freeze world axes only: a road that is not along X or Z keeps the old behaviour sideways.
    private void LockToLane()
    {
        isOnLane = true;
        Vector3 forward = transform.forward;

        RigidbodyConstraints locked = RigidbodyConstraints.FreezeRotation;
        if (Mathf.Abs(forward.y) < 0.01f) locked |= RigidbodyConstraints.FreezePositionY;
        if (Mathf.Abs(forward.x) > 0.999f) locked |= RigidbodyConstraints.FreezePositionZ;
        else if (Mathf.Abs(forward.z) > 0.999f) locked |= RigidbodyConstraints.FreezePositionX;
        rb.constraints = locked;
    }

    private void Update()
    {
        counter += Time.deltaTime;

        if (counter >= maxLifeTime)
        {
            gameObject.SetActive(false);
        }
    }
    private void OnCollisionEnter(Collision collision)
    {
        if ((whatIsPlayer.value & (1 << collision.gameObject.layer)) == 0) return;
        Bump(collision.gameObject);
    }
    private void Bump(GameObject obj)
    {
        if (obj.TryGetComponent<PlayerStateMachine>(out var stateMachine))
        {
            stateMachine.ChangeToStunnedState();
        }
    }
    private void OnTriggerEnter(Collider other)
    {
        if ((whatIsPlayer.value & (1 << other.gameObject.layer)) == 0) return;
        Crash(other);
    }
    private void Crash(Collider other)
    {
        if (other.gameObject.TryGetComponent<PlayerStateMachine>(out var stateMachine))
        {
            if (stateMachine.isDead) return;
            stateMachine.SetTrackTarget(transform);
            stateMachine.SetDeathReason(DeathReason.Car);
            stateMachine.ChangeToDeadState();
            mockPlayerObject.SetActive(true);
            onCrashEvent?.Invoke();
        }
    }
    public float GetElapsedLifeTime()
    {
        return counter;
    }

    public float GetRemainingLifeTime()
    {
        return Mathf.Max(0f, maxLifeTime - counter);
    }
}