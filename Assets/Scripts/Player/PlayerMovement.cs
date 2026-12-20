using PlayerScripts;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class PlayerMovement : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerStateMachine stateMachine;
    [SerializeField] private PlayerStaminaHandler staminaHandler;
    [SerializeField] private PlayerInteractionHandler interactHandler;
    [SerializeField] private Rigidbody rb;
    [SerializeField] private Transform detectionTransform;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private PlayerCameraFOVHelper fovHelper;

    [Header("Input Settings")]
    public InputActionReference move;
    public InputActionReference jump;
    public InputActionReference sprint;

    [Header("Movement Settings")]
    [SerializeField] private float moveForce = 5f;
    [SerializeField] private float rotateForce = 3f;
    [SerializeField] private float maxRotationMultiplier = 20f;
    [SerializeField] private float carryMultiplier = 0.5f;
    [SerializeField] private float sprintMultiplier = 2.0f;
    [SerializeField] private float maxAllowableVelocity = 7.5f;

    [Header("Movement Cost Settings")]
    [SerializeField] private float baseMoveCost = 1f;
    [SerializeField] private float carryCostMultiplier = 5f;
    [SerializeField] private float sprintCostMultiplier = 2.5f;
    [Tooltip("Walking speed factor while the stamina bar is empty (walking never stops completely).")]
    [SerializeField] private float exhaustedWalkMultiplier = 0.6f;

    [Header("Jump Settings")]
    [SerializeField] private float jumpForce = 5f;
    [Tooltip("A jump pressed this long before landing still counts.")]
    [SerializeField] private float jumpBufferTime = 0.15f;
    [Tooltip("The player can still jump this long after losing the ground (bumps, ledges).")]
    [SerializeField] private float coyoteTime = 0.12f;
    [Tooltip("Speed the player can reach in the air from a standing jump. A faster running jump keeps its speed.")]
    [SerializeField] private float airMoveSpeed = 3f;
    [SerializeField] private float airAcceleration = 15f;

    [Header("Damping Settings")]
    [SerializeField] private float defaultMoveDamping = 5f;
    [SerializeField] private float slipperyMoveDamping = 5f;
    [SerializeField] private float defaultRotationDamping = 0.05f;
    [SerializeField] private float slipperyRotationDamping = 0.01f;
    [SerializeField] private float onAirMoveDamping = 0.01f;
    [SerializeField] private float onAirRotationDamping = 0.01f;

    [Header("Step Settings")]
    [Tooltip("Highest ledge (curb, sidewalk) the player walks up without jumping.")]
    [SerializeField] private float maxStepHeight = 0.45f; // sidewalk curbs are ~0.42m above the road
    [Tooltip("How far in front of the capsule a ledge is detected.")]
    [SerializeField] private float stepCheckDistance = 0.15f;
    [Tooltip("Max height gained per physics step, smooths the climb.")]
    [SerializeField] private float stepClimbPerFrame = 0.08f;
    [Tooltip("Forward distance per physics step when moving onto the ledge after the climb.")]
    [SerializeField] private float stepForwardPerFrame = 0.04f;

    [Header("Ramp Settings")]
    [Tooltip("Extra push while walking up a SidewalkRamp, so walking speed climbs it without stalling.")]
    [SerializeField] private float rampAssistMultiplier = 1.6f;

    [Header("GroundCheck Settings")]
    [SerializeField] private LayerMask whatIsGround;
    [SerializeField] private float checkDistance;
    [SerializeField] private float walkStepDuration = 0.5f;
    [SerializeField] private float runStepDuration = 0.25f;

    [Header("Unity")]
    [SerializeField] private UnityEvent onWoodStepEvent;
    [SerializeField] private UnityEvent onWaterStepEvent;
    [SerializeField] private UnityEvent onJumpEvent;
    [SerializeField] private UnityEvent onLandEvent;

    // Code hooks for feel effects (foot dust, landing shake). The bool is true on water.
    public event System.Action<bool> Stepped;

    // Multiplayer: a step made by another player (their copy gets no input of its own), same sound as an own step.
    public void PlayRemoteStep(bool onWater)
    {
        if (onWater) onWaterStepEvent?.Invoke();
        else onWoodStepEvent?.Invoke();
    }
    public event System.Action Landed;

    private Vector2 moveInput;
    private float maxSpeedSqr;
    private float moveCost;
    private float stepCounter;
    private float currentStepDuration;

    private bool isActive;
    private bool isInputPresent;
    private bool isSprinting;
    private bool isJumping;
    private bool isSlipping;
    private bool isGrounded;
    private bool wasGrounded;
    private CapsuleCollider capsule;
    private bool isStepping;
    private float stepTargetY;
    private Vector3 stepDirection;
    private float stepRadius;
    private float stepForwardRemaining;
    private float surfaceSpeedMultiplier = 1f;

    private const float NoJump = -10f;
    private const float MinAirTime = 0.1f;
    private const float MaxLandingRiseSpeed = 0.5f;
    private const float MinSupportNormal = 0.6f; // steeper than ~53 degrees is a wall, not something to stand on
    private float jumpPressedTime = NoJump;
    private float lastGroundedTime = NoJump;
    private float jumpStartTime = NoJump;
    private float lastSupportTime = NoJump;
    private bool waitForJumpRelease;

    private void Awake()
    {
        capsule = GetComponent<CapsuleCollider>();
        if (!TryGetComponent<PlayerSmoothing>(out _)) gameObject.AddComponent<PlayerSmoothing>();
    }

    private void OnEnable()
    {
        if (move != null && move.action != null) move.action.Enable();
        if (jump != null && jump.action != null) jump.action.Enable();
        if (sprint != null && sprint.action != null) sprint.action.Enable();

        isActive = true;
        isSprinting = false;
        isJumping = false;
        wasGrounded = true;
        isSlipping = false;
        jumpPressedTime = lastGroundedTime = lastSupportTime = NoJump;
        maxSpeedSqr = maxAllowableVelocity * maxAllowableVelocity;
        rb.linearDamping = defaultMoveDamping;
        rb.angularDamping = defaultRotationDamping;
        moveCost = baseMoveCost;
    }

    private void OnDisable()
    {
        if (move != null && move.action != null) move.action.Disable();
        if (jump != null && jump.action != null) jump.action.Disable();
        if (sprint != null && sprint.action != null) sprint.action.Disable();
    }

    private void Update()
    {
        // Checked before isActive: a player state that ends behind an open menu (letting go of the hammer after the last
        // nail, for example) switches the movement back on, and the menu's A button would then make the player jump.
        if (MenuGamepadNavigation.MenuOpen)
        {
            StandStill();
            waitForJumpRelease = true;
            return;
        }
        if (!isActive) return;
        stepCounter += Time.deltaTime;
        CheckMovementInput();
        CheckJumpInput();
    }

    private void FixedUpdate()
    {
        if (!isActive) return;
        GroundCheck();
        if (isJumping)
        {
            rb.angularVelocity = Vector3.zero;
            HandleAirMovement();
            return;
        }
        HandleMovement();
        HandleStepUp();
        HandleRotation();
    }

    // Mud puddles slow the player down, 1 is normal speed.
    public void SetSurfaceSpeedMultiplier(float multiplier)
    {
        surfaceSpeedMultiplier = multiplier;
    }

    private void GroundCheck()
    {
        // The ray only looks 1 cm below the feet, straight under the middle and only at ground layers. On a fence, on an edge
        // or on a slope it misses, so whatever the capsule really stands on counts as well.
        bool rayHit = Physics.Raycast(detectionTransform.position, Vector3.down, out RaycastHit hit, checkDistance, whatIsGround, QueryTriggerInteraction.Ignore);

        if (rayHit || HasSupport())
        {
            isGrounded = true;
            lastGroundedTime = Time.time;

            if (isSprinting) currentStepDuration = runStepDuration;
            else currentStepDuration = walkStepDuration;

            if (stepCounter >= currentStepDuration && isInputPresent)
            {
                stepCounter = 0f;

                bool onWater = rayHit && hit.collider.CompareTag("Water");

                if (onWater)
                {
                    onWaterStepEvent?.Invoke();

                }
                else
                {
                    onWoodStepEvent?.Invoke();
                }

                Stepped?.Invoke(onWater);
            }
        }
        else
        {
            isGrounded = false;
        }

        if (isJumping)
        {
            // Brushing the top edge of a fence on the way up is not a landing.
            bool isFalling = Time.time - jumpStartTime > MinAirTime && rb.linearVelocity.y <= MaxLandingRiseSpeed;
            if (isGrounded && isFalling) Land();
        }
        else if (isGrounded && !wasGrounded)
        {
            SetJumping(false);
        }

        wasGrounded = isGrounded;
    }

    private void Land()
    {
        SetJumping(false);
        // Leave the air state now. Left running, its timer from this jump would cut the next one short.
        if (stateMachine.currentPlayerState == PlayerStates.OnAir)
        {
            if (isInputPresent) stateMachine.ChangeToNavigationState();
            else stateMachine.ChangeToIdleState();
        }
        onLandEvent?.Invoke();
        Landed?.Invoke();
    }

    private void OnCollisionEnter(Collision collision) => NoteSupport(collision);
    private void OnCollisionStay(Collision collision) => NoteSupport(collision);

    private void NoteSupport(Collision collision)
    {
        if (collision.collider.transform.IsChildOf(transform)) return; // own ragdoll parts

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y < MinSupportNormal) continue;
            lastSupportTime = Time.time;
            return;
        }
    }

    private bool HasSupport()
    {
        // A resting body falls asleep and reports no more contacts, it still stands where it stood.
        if (rb.IsSleeping() && isGrounded) return true;
        return Time.time - lastSupportTime <= Time.fixedDeltaTime * 1.5f;
    }

    private void CheckMovementInput()
    {
        if (move == null || move.action == null)
        {
            moveInput = Vector2.zero;
            isInputPresent = false;
            isSprinting = false;
            fovHelper.SetTargetFOV(60);
            return;
        }

        moveInput = move.action.ReadValue<Vector2>();
        isInputPresent = moveInput.sqrMagnitude > 0.01f;

        if (!isInputPresent)
        {
            isSprinting = false;
            fovHelper.SetTargetFOV(60);
            return;
        }

        if (sprint.action.IsPressed())
        {
            isSprinting = true;
            fovHelper.SetTargetFOV(75);
        }
        else
        {
            isSprinting = false;
            fovHelper.SetTargetFOV(60);
        }
    }

    private void CheckJumpInput()
    {
        if (jump == null || jump.action == null)
        {
            return;
        }

        // The press that closed a menu belongs to the menu.
        if (waitForJumpRelease)
        {
            if (jump.action.IsPressed()) return;
            waitForJumpRelease = false;
        }

        // The press is kept for a moment: on uneven ground the player is off the floor for single frames while running.
        if (jump.action.WasPressedThisFrame()) jumpPressedTime = Time.time;
        if (Time.time - jumpPressedTime <= jumpBufferTime) HandleJump();
    }

    private void StandStill()
    {
        moveInput = Vector2.zero;
        isInputPresent = false;
        isSprinting = false;
        jumpPressedTime = NoJump;
        fovHelper.SetTargetFOV(60);
    }

    private void HandleMovement()
    {
        if (!isInputPresent)
        {
            if (!interactHandler.IsInteracting() && isActive && !isSlipping)
            {
                stateMachine.ChangeToIdleState();
            }

            return;
        }

        if (!ShouldApplyForce()) return;

        Vector3 moveDirection = GetMovementDirection();
        float force = moveForce * surfaceSpeedMultiplier;
        moveCost = baseMoveCost;

        if (isSprinting)
        {
            force *= sprintMultiplier;
            moveCost *= sprintCostMultiplier;
        }

        if (interactHandler.IsCarrying())
        {
            force *= carryMultiplier;
            moveCost *= carryCostMultiplier;
        }

        if (!isSprinting && !interactHandler.IsCarrying())
        {
            moveCost = 0f;
        }

        if (!staminaHandler.HasEnoughEnergy(moveCost))
        {
            // Out of stamina: sprinting stops, but walking (even with a load) goes on slowly instead of freezing the
            // player in place, which also made curbs and ramps impossible to climb while carrying.
            if (isSprinting) return;
            force *= exhaustedWalkMultiplier;
            moveCost = 0f;
        }
        staminaHandler.ConsumeEnergy(moveCost);

        if (isGrounded && TryGetRampNormal(moveDirection, out Vector3 rampNormal))
        {
            // Push along the ramp surface instead of horizontally into it, plus a bit extra going up.
            Vector3 alongRamp = Vector3.ProjectOnPlane(moveDirection, rampNormal).normalized;
            if (alongRamp.y > 0f) force *= rampAssistMultiplier;
            moveDirection = alongRamp;
        }

        rb.AddForce(moveDirection * force, ForceMode.Force);

        if (isSlipping) return;
        stateMachine.ChangeToNavigationState();
    }

    // Without this a jump from standing goes straight up and comes down on the same spot, so a fence can not be crossed.
    private void HandleAirMovement()
    {
        if (!isInputPresent || isSlipping) return;

        Vector3 direction = GetMovementDirection();
        float missingSpeed = airMoveSpeed - Vector3.Dot(rb.linearVelocity, direction);
        if (missingSpeed <= 0f) return;

        rb.AddForce(direction * Mathf.Min(airAcceleration, missingSpeed / Time.fixedDeltaTime), ForceMode.Acceleration);
    }

    private void HandleRotation()
    {
        if (!isInputPresent) return;

        Vector3 moveDirection = GetMovementDirection();

        float angle = Vector3.Angle(transform.forward, moveDirection);

        if (angle > 170f)
        {
            rb.AddTorque(transform.up * rotateForce * maxRotationMultiplier, ForceMode.Acceleration);
            return;
        }

        Vector3 cross = Vector3.Cross(transform.forward, moveDirection);

        float normalizedAngle = angle / 180f;
        float rotationMultiplier = Mathf.Lerp(1f, maxRotationMultiplier, normalizedAngle * normalizedAngle);

        rb.AddTorque(transform.up * cross.y * rotateForce * rotationMultiplier, ForceMode.Acceleration);
    }

    // Finds a SidewalkRamp under the feet or just ahead of them (the capsule touches the ramp's
    // lower edge before the ground ray reaches it, which is where walking used to stall).
    private bool TryGetRampNormal(Vector3 direction, out Vector3 normal)
    {
        normal = Vector3.up;
        Vector3 feet = rb.position;

        if (Physics.Raycast(feet + Vector3.up * 0.1f, Vector3.down, out RaycastHit below, 0.3f, whatIsGround, QueryTriggerInteraction.Ignore)
            && below.collider.GetComponent<SidewalkRamp>() != null)
        {
            normal = below.normal;
            return true;
        }

        float radius = capsule != null ? capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : 0.3f;
        if (Physics.Raycast(feet + Vector3.up * 0.05f, direction, out RaycastHit ahead, radius + stepCheckDistance, whatIsGround, QueryTriggerInteraction.Ignore)
            && ahead.collider.GetComponent<SidewalkRamp>() != null
            && ahead.normal.y > 0.2f) // skip the ramp's vertical side faces
        {
            normal = ahead.normal;
            return true;
        }

        return false;
    }

    // Lifts the player onto low ledges (curbs, sidewalks) instead of getting stuck against them.
    // The climb keeps a target height and finishes over a few physics steps: once we are lifted the
    // short ground ray stops reaching the lower ground, so it can not depend on isGrounded.
    private const float StepSettleMargin = 0.05f;
    private const float StepHeightTolerance = 0.015f;

    private void HandleStepUp()
    {
        // Releasing the input mid-step still finishes it, otherwise the player drops back off the edge.
        if (isSlipping || (!isInputPresent && !isStepping))
        {
            isStepping = false;
            return;
        }

        if (isStepping)
        {
            ContinueStepUp();
            return;
        }

        if (!isGrounded) return;

        Vector3 direction = GetMovementDirection();
        if (direction.sqrMagnitude < 0.01f) return;

        float radius = capsule != null ? capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : 0.3f;
        Vector3 feet = rb.position;
        float reach = radius + stepCheckDistance;

        // Something blocks us just above the floor...
        if (!Physics.Raycast(feet + Vector3.up * 0.05f, direction, out RaycastHit blocker, reach, whatIsGround, QueryTriggerInteraction.Ignore)) return;
        // Ramps are walked up normally, and lifting the player onto them would fight the slope.
        if (blocker.collider.GetComponent<SidewalkRamp>() != null) return;
        // ...but nothing at step height, so it is a ledge and not a wall.
        if (Physics.Raycast(feet + Vector3.up * (maxStepHeight + 0.05f), direction, reach + 0.1f, whatIsGround, QueryTriggerInteraction.Ignore)) return;

        // Find the top of the ledge right in front of the capsule.
        Vector3 probe = feet + direction * reach + Vector3.up * (maxStepHeight + 0.05f);
        if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, maxStepHeight + 0.05f, whatIsGround, QueryTriggerInteraction.Ignore)) return;

        float stepHeight = top.point.y - feet.y;
        if (stepHeight <= 0.01f || stepHeight > maxStepHeight) return;

        isStepping = true;
        stepTargetY = top.point.y + 0.02f;
        stepDirection = direction;
        stepRadius = radius;
        stepForwardRemaining = radius + StepSettleMargin;
        ContinueStepUp();
    }

    private void ContinueStepUp()
    {
        // Drop the downward velocity so gravity does not pull us back off the edge.
        if (rb.linearVelocity.y < 0f) rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);

        float remaining = stepTargetY - rb.position.y;
        if (remaining > StepHeightTolerance)
        {
            rb.position += Vector3.up * Mathf.Min(remaining, stepClimbPerFrame);
            return;
        }

        // On top: carry the capsule's center over the ledge. Walking force alone is too weak to get
        // it there before gravity pulls the rounded bottom back off the edge; sprinting only made it on momentum.
        bool isBlocked = Physics.Raycast(rb.position + Vector3.up * 0.05f, stepDirection, stepRadius + StepSettleMargin, whatIsGround, QueryTriggerInteraction.Ignore);
        if (stepForwardRemaining <= 0f || isBlocked)
        {
            isStepping = false;
            return;
        }

        float move = Mathf.Min(stepForwardRemaining, stepForwardPerFrame);
        stepForwardRemaining -= move;
        Vector3 position = rb.position;
        position.y = Mathf.Max(position.y, stepTargetY);
        rb.position = position + stepDirection * move;
    }

    private void HandleJump()
    {
        if (isJumping) return;
        if (Time.time - lastGroundedTime > coyoteTime) return;

        jumpPressedTime = NoJump;
        if (interactHandler.IsCarrying())
        {
            WarningManager.ShowLocal("You can not jump while carrying");
            return;
        }
        onJumpEvent?.Invoke();
        SetJumping(true);
        jumpStartTime = Time.time;
        lastGroundedTime = NoJump;
        isStepping = false; // a ledge climb interrupted by the jump must not resume after the landing

        // Same height every time, also when the jump comes just after running off a ledge.
        Vector3 velocity = rb.linearVelocity;
        if (velocity.y < 0f) rb.linearVelocity = new Vector3(velocity.x, 0f, velocity.z);
        rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
    }

    #region UTILITIES

    public bool IsRunning()
    {
        return isSprinting;
    }
    public bool IsMoving()
    {
        return moveInput.sqrMagnitude > 0.01f;
    }
    public bool IsGrounded()
    {
        return isGrounded;
    }
    public void SetActivity(bool condition)
    {
        isActive = condition;
        if (!condition) jumpPressedTime = NoJump;
    }
    public void SetSlipping(bool condition)
    {
        if (condition)
        {
            isSlipping = true;
            rb.linearDamping = slipperyMoveDamping;
            rb.angularDamping = slipperyRotationDamping;
        }
        else
        {
            isSlipping = false;
            rb.linearDamping = defaultMoveDamping;
            rb.angularDamping = defaultRotationDamping;
        }
    }
    public void SetJumping(bool condition)
    {
        if (condition)
        {
            isJumping = true;

            rb.linearDamping = onAirMoveDamping;
            rb.angularDamping = onAirRotationDamping;
            stateMachine.ChangeToOnAirState();
        }
        else
        {
            isJumping = false;
            rb.linearDamping = defaultMoveDamping;
            rb.angularDamping = defaultRotationDamping;
        }
    }
    private bool ShouldApplyForce()
    {
        Vector3 horizontalVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
        return horizontalVelocity.sqrMagnitude < maxSpeedSqr;
    }
    private Vector3 GetMovementDirection()
    {
        Vector3 forward = cameraTransform.forward;
        Vector3 right = cameraTransform.right;

        // Ignore camera pitch.
        forward.y = 0f;
        right.y = 0f;

        forward.Normalize();
        right.Normalize();

        Vector3 direction = forward * moveInput.y + right * moveInput.x;
        return direction.normalized;
    }
    #endregion
}