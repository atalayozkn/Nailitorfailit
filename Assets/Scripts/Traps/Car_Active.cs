using System.Collections.Generic;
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

    [Header("Traffic")]
    [Tooltip("Gap kept to the car in front when queueing (metres).")]
    [SerializeField] private float followGap = 2f;
    [Tooltip("How hard the car brakes for a red light or the car in front (m/s²).")]
    [SerializeField] private float brakeDeceleration = 12f;
    [Tooltip("Cars further to the side than this are in another lane and are not followed (metres).")]
    [SerializeField] private float laneHalfWidth = 1.6f;

    [Header("Events")]
    [SerializeField] private UnityEvent onCrashEvent;

    // Cars currently driving, so a car can see the one in front without physics queries.
    public static readonly List<Car_Active> Active = new();

    private float movementForce;
    private float counter;
    private bool isOnLane;
    private bool waiting;
    private float frontOffset = 2f, rearOffset = 2f;
    private Collider[] ownColliders;
    private readonly List<(Collider car, Collider player)> ignoredPlayer = new();

    public bool IsWaiting => waiting;
    public Vector3 FrontPoint => transform.position + transform.forward * frontOffset;

    private void Awake()
    {
        ownColliders = GetComponentsInChildren<Collider>(true);
        MeasureLength();
    }

    private void OnEnable()
    {
        counter = 0f;
        isOnLane = false;
        movementForce = Random.Range(minMoveForce, maxMoveForce);
        mockPlayerObject.SetActive(false);
        waiting = false;
        Active.Add(this);
        rb.WakeUp();
    }

    private void OnDisable()
    {
        Active.Remove(this);
        foreach (var (car, player) in ignoredPlayer)
            if (car != null && player != null) Physics.IgnoreCollision(car, player, false);
        ignoredPlayer.Clear();
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.Sleep();
    }

    private void FixedUpdate()
    {
        // Not in OnEnable: by the first physics step every spawner has put the car on its lane.
        if (!isOnLane) LockToLane();

        // Red lights and the car in front cap the speed; otherwise drive as before.
        Vector3 forward = transform.forward;
        float allowed = AllowedSpeed();
        float speed = Vector3.Dot(rb.linearVelocity, forward);
        if (speed > allowed)
        {
            float slowed = Mathf.MoveTowards(speed, allowed, brakeDeceleration * 2f * Time.fixedDeltaTime);
            rb.linearVelocity += forward * (slowed - speed);
            speed = slowed;
        }
        else if (allowed - speed > 0.5f)
        {
            rb.AddForce(forward * movementForce);
        }
        waiting = allowed < 0.3f && speed < 0.3f;
    }

    private float AllowedSpeed()
    {
        float allowed = float.PositiveInfinity;

        foreach (var light in TrafficLights.All)
        {
            if (light != null && light.MustStop(this, out float toLine))
                allowed = Mathf.Min(allowed, StoppingSpeed(toLine - 0.3f));
        }

        Vector3 position = transform.position, forward = transform.forward;
        foreach (var other in Active)
        {
            if (other == this || other == null) continue;
            if (Vector3.Dot(other.transform.forward, forward) < 0.7f) continue; // oncoming or crossing
            Vector3 d = other.transform.position - position;
            d.y = 0f;
            float along = Vector3.Dot(d, forward);
            if (along <= 0f) continue; // behind us
            Vector3 side = d - forward * along;
            side.y = 0f;
            if (side.magnitude > laneHalfWidth) continue;
            float gap = along - frontOffset - other.rearOffset;
            allowed = Mathf.Min(allowed, StoppingSpeed(gap - followGap));
        }

        return allowed;
    }

    // Fastest speed from which the car can still stop within this distance.
    private float StoppingSpeed(float distance) => distance <= 0f ? 0f : Mathf.Sqrt(2f * brakeDeceleration * distance);

    // Distance from the pivot to the front and to the back of the solid colliders.
    private void MeasureLength()
    {
        float front = float.MinValue, rear = float.MaxValue;
        foreach (var box in GetComponentsInChildren<BoxCollider>(true))
        {
            if (box.isTrigger) continue;
            Vector3 h = box.size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                var corner = box.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
                float z = Vector3.Dot(box.transform.TransformPoint(corner) - transform.position, transform.forward);
                front = Mathf.Max(front, z);
                rear = Mathf.Min(rear, z);
            }
        }
        if (front > float.MinValue)
        {
            frontOffset = front;
            rearOffset = -rear;
        }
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
        // Waiting at a light or in a queue does not use up the car's life on the road.
        if (!waiting) counter += Time.deltaTime;

        if (counter >= maxLifeTime)
        {
            gameObject.SetActive(false);
        }
    }
    private void OnCollisionEnter(Collision collision)
    {
        if ((whatIsPlayer.value & (1 << collision.gameObject.layer)) == 0) return;
        // A dead player stays in place, invisible, until the respawn. Pushing that body along got the car stuck on
        // the play-area boundaries (the player collides with them, the car does not), so the car drives through it.
        if (collision.gameObject.TryGetComponent<PlayerStateMachine>(out var player) && player.isDead)
        {
            IgnorePlayer(player.gameObject);
            return;
        }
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

            // Death drops every carried item at the death spot, which is inside this car. Without this the car shoves
            // them out of the level (or under the road), so the player could never pick them up again.
            var carried = new List<GameObject>();
            var handler = stateMachine.interactionHandler;
            if (handler != null)
            {
                for (int i = 0; i < PlayerInteractionHandler.InventorySize; i++)
                {
                    var item = handler.GetSlotItem(i);
                    if (item != null) carried.Add(item.gameObject);
                }
            }

            stateMachine.ChangeToDeadState();
            IgnorePlayer(stateMachine.gameObject);
            // After the drop, because the item colliders are only switched back on there.
            for (int i = 0; i < carried.Count; i++)
            {
                if (carried[i] == null) continue;
                IgnorePlayer(carried[i]);
                PlaceOnRoad(carried[i], stateMachine.transform.position, i, carried.Count);
            }
            mockPlayerObject.SetActive(true);
            onCrashEvent?.Invoke();
        }
    }
    // The drop happens where the hit happened: items can start low (knocked-down body) or inside the thin road
    // collider and get pushed under it, onto the terrain inside the road mesh, where they can't be seen (oil can) or
    // stick half out (planks). Put each one just above the road surface around the death spot instead.
    private readonly RaycastHit[] roadHits = new RaycastHit[16];
    private void PlaceOnRoad(GameObject item, Vector3 around, int index, int count)
    {
        Vector3 spot = around;
        if (count > 1)
        {
            float angle = index * Mathf.PI * 2f / count;
            spot += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.5f;
        }

        Vector3 origin = new Vector3(spot.x, around.y + 3f, spot.z);
        int hitCount = Physics.RaycastNonAlloc(origin, Vector3.down, roadHits, 10f, ~0, QueryTriggerInteraction.Ignore);
        float groundY = float.MinValue;
        for (int i = 0; i < hitCount; i++)
        {
            Collider col = roadHits[i].collider;
            Rigidbody body = col.attachedRigidbody;
            if (body != null && !body.isKinematic) continue;          // other items, the player, cars
            if (body != null && body.GetComponent<Car_Active>() != null) continue;
            if (col.transform.IsChildOf(item.transform)) continue;
            groundY = Mathf.Max(groundY, roadHits[i].point.y);         // the top surface (road over terrain)
        }
        if (groundY == float.MinValue) return;                       // nothing below, leave it where it fell

        float halfHeight = 0.25f;
        foreach (Collider col in item.GetComponentsInChildren<Collider>())
            if (col.enabled && !col.isTrigger) halfHeight = Mathf.Max(halfHeight, col.bounds.extents.y);

        Vector3 position = new Vector3(spot.x, groundY + halfHeight + 0.15f, spot.z);
        if (item.TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.position = position;
        }
        item.transform.position = position;
    }

    private void IgnorePlayer(GameObject player)
    {
        foreach (var playerCol in player.GetComponentsInChildren<Collider>())
        foreach (var carCol in ownColliders)
        {
            if (carCol == null || playerCol == null) continue;
            Physics.IgnoreCollision(carCol, playerCol, true);
            ignoredPlayer.Add((carCol, playerCol));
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