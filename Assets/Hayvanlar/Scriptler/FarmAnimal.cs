using System.Collections.Generic;
using UnityEngine;

// Low poly farm animal: wanders inside its FarmArea, animates its own parts procedurally and makes
// its sound now and then. Parts are found by name in the model (Govde, Bas, Bacak_*, Kanat_*, Kuyruk).
// Purely cosmetic: no NavMesh, no physics forces, nothing else in the game reads it.
public class FarmAnimal : MonoBehaviour
{
    public enum Kind { Chicken, Cow }

    [SerializeField] private Kind kind = Kind.Chicken;
    [SerializeField] private FarmArea area;

    [Header("Movement")]
    [SerializeField] private float walkSpeed = 0.6f;
    [SerializeField] private float turnSpeed = 220f;
    [SerializeField] private Vector2 idleTime = new(1.5f, 5f);
    [SerializeField] private Vector2 walkDistance = new(0.8f, 3.5f);
    [Tooltip("Optional: stays within this radius of home (for example chickens around the coop).")]
    [SerializeField] private Transform home;
    [SerializeField] private float homeRadius;
    [SerializeField] private float bodyRadius = 0.2f;
    [Tooltip("How far the animal keeps its centre from the area edge and looks ahead for obstacles (long animals need more).")]
    [SerializeField] private float edgeMargin = 0.3f;

    [Header("Animation")]
    [SerializeField] private float stepLength = 0.12f;
    [SerializeField] private float legSwing = 35f;
    [SerializeField] private float bodyBob = 0.015f;

    [Header("Sound")]
    [SerializeField] private AudioClip[] sounds;
    [SerializeField] private Vector2 soundInterval = new(5f, 14f);
    [SerializeField] private float volume = 0.8f;
    [SerializeField] private Vector2 pitchRange = new(0.92f, 1.1f);
    [SerializeField] private float hearDistance = 28f;

    private static readonly List<FarmAnimal> all = new();

    private Transform body, head, tail, wingL, wingR;
    private readonly List<Transform> legs = new();
    private readonly Dictionary<Transform, Quaternion> restRot = new();
    private Vector3 bodyRestPos, headRestPos;

    private AudioSource source;
    private Vector3 target;
    private bool walking;
    private float stateTimer, soundTimer, stepPhase, speed;
    private float headPitch, headPitchTarget, headYaw, headYawTarget, bodyPitch, bodyPitchTarget;
    private float actionTimer, tailPhase, flap, voiceTimer;
    private int pecksLeft;

    public Kind AnimalKind => kind;

    private void Awake()
    {
        if (area == null) area = GetComponentInParent<FarmArea>();
        FindParts();
        source = GetComponent<AudioSource>();
        if (source == null) source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = Mathf.Max(1f, hearDistance * 0.12f);
        source.maxDistance = hearDistance;
        source.dopplerLevel = 0f;
        source.outputAudioMixerGroup = Sfx.Group; // follows the SFX volume slider
    }

    private void OnEnable()
    {
        all.Add(this);
        stateTimer = Random.Range(idleTime.x, idleTime.y);
        soundTimer = Random.Range(soundInterval.x * 0.3f, soundInterval.y);
        tailPhase = Random.value * 10f;
        walking = false;
    }

    private void OnDisable() => all.Remove(this);

    private void FindParts()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            switch (t.name)
            {
                case "Govde": body = t; break;
                case "Bas": head = t; break;
                case "Kuyruk": tail = t; break;
                case "Kanat_L": wingL = t; break;
                case "Kanat_R": wingR = t; break;
                default:
                    if (t.name.StartsWith("Bacak_")) legs.Add(t);
                    break;
            }
        }
        // The head, wings and tail ride on the body, so a tilted body carries them along.
        if (body != null)
        {
            foreach (var part in new[] { head, tail, wingL, wingR })
                if (part != null && part.parent != body) part.SetParent(body, true);
            bodyRestPos = body.localPosition;
        }
        if (head != null) headRestPos = head.localPosition;
        foreach (var t in new[] { body, head, tail, wingL, wingR })
            if (t != null) restRot[t] = t.localRotation;
        foreach (var leg in legs) restRot[leg] = leg.localRotation;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (walking) Walk(dt);
        else Idle(dt);

        Animate(dt);
        Voice(dt);
    }

    // ------------------------------------------------------------------ behaviour
    private void Idle(float dt)
    {
        speed = Mathf.MoveTowards(speed, 0f, dt * 2f);
        stateTimer -= dt;
        actionTimer -= dt;

        if (actionTimer <= 0f)
        {
            if (kind == Kind.Chicken)
            {
                if (pecksLeft <= 0 && Random.value < 0.55f) pecksLeft = Random.Range(2, 5);
                if (pecksLeft > 0)
                {
                    pecksLeft--;
                    bodyPitchTarget = 22f; headPitchTarget = 48f;
                    actionTimer = Random.Range(0.18f, 0.3f);
                }
                else
                {
                    bodyPitchTarget = 0f; headPitchTarget = Random.Range(-12f, 6f);
                    headYawTarget = Random.Range(-40f, 40f);
                    actionTimer = Random.Range(0.4f, 1.2f);
                }
            }
            else
            {
                bool graze = Random.value < 0.7f;
                headPitchTarget = graze ? Random.Range(32f, 42f) : Random.Range(-8f, 4f);
                headYawTarget = graze ? Random.Range(-10f, 10f) : Random.Range(-25f, 25f);
                actionTimer = Random.Range(2f, 5f);
            }
        }
        else if (kind == Kind.Chicken && pecksLeft > 0 && actionTimer < 0.09f)
        {
            headPitchTarget = 10f; // lift between pecks
        }

        if (stateTimer <= 0f) PickTarget();
    }

    private void PickTarget()
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 candidate;
            if (home != null && homeRadius > 0f)
            {
                var r = Random.insideUnitCircle * homeRadius;
                candidate = home.position + new Vector3(r.x, 0f, r.y);
            }
            else
            {
                var r = Random.insideUnitCircle.normalized * Random.Range(walkDistance.x, walkDistance.y);
                candidate = transform.position + new Vector3(r.x, 0f, r.y);
            }
            if (area != null && !area.Contains(candidate, edgeMargin)) continue;
            if (Crowded(candidate, bodyRadius * 2.5f)) continue;
            if (Blocked(candidate)) continue;
            target = candidate;
            walking = true;
            pecksLeft = 0;
            bodyPitchTarget = 0f; headPitchTarget = kind == Kind.Cow ? 8f : -4f; headYawTarget = 0f;
            stateTimer = 12f; // give up on a target after a while
            return;
        }
        stateTimer = Random.Range(idleTime.x, idleTime.y);
    }

    private void Walk(float dt)
    {
        stateTimer -= dt;
        Vector3 to = target - transform.position; to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.08f || stateTimer <= 0f) { StopWalking(); return; }

        var wanted = Quaternion.LookRotation(to / dist, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, wanted, turnSpeed * dt);
        float facing = Vector3.Angle(transform.forward, to);
        float wantedSpeed = facing < 35f ? walkSpeed * Mathf.Clamp01(dist / 0.4f + 0.3f) : 0f;
        speed = Mathf.MoveTowards(speed, wantedSpeed, dt * walkSpeed * 3f);

        Vector3 step = transform.forward * (speed * dt);
        Vector3 next = transform.position + step;
        if (area != null) next = area.Clamp(next, edgeMargin);
        if (Crowded(next, bodyRadius * 1.6f, true) || Blocked(next)) { StopWalking(); return; }

        stepPhase += step.magnitude / Mathf.Max(0.01f, stepLength) * Mathf.PI;
        next.y = GroundHeight(next);
        transform.position = next;
    }

    private void StopWalking()
    {
        walking = false;
        stateTimer = Random.Range(idleTime.x, idleTime.y);
        actionTimer = 0f;
    }

    // True when another animal is within radius of point. With fromHere set, only counts animals that
    // point is closer to than we are now, so an animal that already stands too close can still walk away.
    private bool Crowded(Vector3 point, float radius, bool fromHere = false)
    {
        foreach (var other in all)
        {
            if (other == this || other == null) continue;
            float r = radius + other.bodyRadius;
            Vector3 d = other.transform.position - point; d.y = 0f;
            if (d.sqrMagnitude >= r * r) continue;
            if (!fromHere) return true;
            Vector3 now = other.transform.position - transform.position; now.y = 0f;
            if (d.sqrMagnitude < now.sqrMagnitude) return true;
        }
        return false;
    }

    // Fences, the coop, troughs and other solid things on the way count as blocked.
    private bool Blocked(Vector3 point)
    {
        // High enough that the sphere never starts inside the ground.
        float lift = bodyRadius + 0.15f;
        Vector3 from = transform.position + Vector3.up * lift;
        Vector3 to = point + Vector3.up * lift;
        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len < 0.001f) return false;
        var hits = Physics.SphereCastAll(from, bodyRadius * 0.8f, dir / len, len + Mathf.Max(bodyRadius, edgeMargin), ~0, QueryTriggerInteraction.Ignore);
        int myLayer = gameObject.layer;
        foreach (var hit in hits)
        {
            var c = hit.collider;
            if (c.transform.IsChildOf(transform)) continue;
            if (c is TerrainCollider) continue;
            if (hit.normal.y > 0.7f) continue; // ground
            if (c.GetComponentInParent<FarmAnimal>() != null) continue; // handled by Crowded
            // Already standing inside it (a big volume such as the dog's patrol box): it is not a wall ahead.
            if (hit.distance <= 0f && hit.point == Vector3.zero) continue;
            // Colliders that would not physically stop us either: excluded layers (the dog's patrol
            // boundaries exclude everything) and layers the collision matrix ignores.
            if ((c.excludeLayers.value & (1 << myLayer)) != 0) continue;
            if (Physics.GetIgnoreLayerCollision(myLayer, c.gameObject.layer)) continue;
            return true;
        }
        return false;
    }

    private static float GroundHeight(Vector3 p)
    {
        var terrain = Terrain.activeTerrain;
        if (terrain != null) return terrain.SampleHeight(p) + terrain.transform.position.y;
        return Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;
    }

    // ------------------------------------------------------------------ animation
    private void Animate(float dt)
    {
        float move = Mathf.Clamp01(speed / Mathf.Max(0.01f, walkSpeed));
        float k = 1f - Mathf.Exp(-dt * (kind == Kind.Chicken ? 18f : 4f));
        headPitch = Mathf.Lerp(headPitch, headPitchTarget, k);
        headYaw = Mathf.Lerp(headYaw, headYawTarget, k * 0.6f);
        bodyPitch = Mathf.Lerp(bodyPitch, bodyPitchTarget, k);
        flap = Mathf.MoveTowards(flap, 0f, dt * 2.5f);

        Vector3 right = Vector3.right, up = Vector3.up, fwd = Vector3.forward;

        for (int i = 0; i < legs.Count; i++)
        {
            var leg = legs[i];
            // Chicken: L/R alternate. Cow: diagonal pairs (front-left with back-right).
            bool left = leg.name.EndsWith("L");
            bool front = !leg.name.Contains("_A");
            float sign = kind == Kind.Cow ? ((left == front) ? 1f : -1f) : (left ? 1f : -1f);
            float swing = Mathf.Sin(stepPhase) * legSwing * move * sign;
            leg.localRotation = Quaternion.AngleAxis(swing, Axis(leg, right)) * restRot[leg];
        }

        if (body != null)
        {
            float bob = Mathf.Abs(Mathf.Sin(stepPhase)) * bodyBob * move;
            float sway = kind == Kind.Cow ? Mathf.Sin(stepPhase) * 2.5f * move : Mathf.Sin(stepPhase) * 4f * move;
            if (kind == Kind.Cow) { sway += Mathf.Sin(Time.time * 1.3f + tailPhase) * 1.2f; bob += (Mathf.Sin(Time.time * 1.3f + tailPhase) * 0.5f + 0.5f) * 0.012f; } // breathing
            body.localPosition = bodyRestPos + Vector3.up * bob;
            body.localRotation = Quaternion.AngleAxis(bodyPitch, Axis(body, right)) * Quaternion.AngleAxis(sway, Axis(body, fwd)) * restRot[body];
        }

        if (head != null)
        {
            Vector3 offset = Vector3.zero;
            if (kind == Kind.Chicken && move > 0.05f)
            {
                // The classic chicken head bob: hold, then thrust forward with each step.
                float saw = Mathf.Repeat(stepPhase / Mathf.PI, 1f);
                offset = Axis(head, fwd) * (Mathf.SmoothStep(-0.02f, 0.025f, saw) * move);
            }
            head.localPosition = headRestPos + offset;
            float chew = kind == Kind.Cow && headPitch > 20f ? Mathf.Sin(Time.time * 6f + tailPhase) * 4f : 0f; // grazing nod
            head.localRotation = Quaternion.AngleAxis(headYaw, Axis(head, up)) * Quaternion.AngleAxis(headPitch + chew, Axis(head, right)) * restRot[head];
        }

        if (tail != null)
        {
            tailPhase += dt * (1.3f + Mathf.PerlinNoise(Time.time * 0.3f, tailPhase * 0.01f));
            float swish = Mathf.Sin(tailPhase * 2.2f) * (12f + 28f * Mathf.PerlinNoise(tailPhase * 0.2f, 3.1f));
            tail.localRotation = Quaternion.AngleAxis(swish, Axis(tail, fwd)) * restRot[tail];
        }

        float wing = flap * Mathf.Sin(Time.time * 38f) * 40f;
        if (wingL != null) wingL.localRotation = Quaternion.AngleAxis(-wing, Axis(wingL, fwd)) * restRot[wingL];
        if (wingR != null) wingR.localRotation = Quaternion.AngleAxis(wing, Axis(wingR, fwd)) * restRot[wingR];
    }

    // Converts one of the animal's own axes into the space a part is rotated in, so the import
    // orientation of the model never matters.
    private Vector3 Axis(Transform part, Vector3 animalAxis)
    {
        var parent = part.parent;
        var world = transform.TransformDirection(animalAxis);
        return parent != null ? parent.InverseTransformDirection(world) : world;
    }

    // ------------------------------------------------------------------ sound
    private void Voice(float dt)
    {
        soundTimer -= dt;
        if (voiceTimer > 0f)
        {
            voiceTimer -= dt;
            if (kind == Kind.Cow) headPitchTarget = -6f;
        }
        if (soundTimer > 0f || sounds == null || sounds.Length == 0) return;
        soundTimer = Random.Range(soundInterval.x, soundInterval.y);
        var clip = sounds[Random.Range(0, sounds.Length)];
        if (clip == null) return;
        source.pitch = Random.Range(pitchRange.x, pitchRange.y);
        source.PlayOneShot(clip, volume);
        voiceTimer = clip.length / Mathf.Max(0.1f, source.pitch);
        if (kind == Kind.Chicken && Random.value < 0.35f) flap = 1f;
    }
}
