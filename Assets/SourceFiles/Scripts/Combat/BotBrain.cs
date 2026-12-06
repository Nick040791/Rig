using UnityEngine;

/// Free-for-all bot: picks a target, closes in, fires bursts, wanders when idle.
[RequireComponent(typeof(CharacterController))]
public class BotBrain : MonoBehaviour
{
    public float walkSpeed = 2.2f;
    public float sprintSpeed = 4.6f;
    public float gravity = -22f;
    public float viewRange = 40f;
    public float preferredRange = 9f;
    public float turnSpeed = 7f;
    public LayerMask sightMask = ~0;
    public Transform weaponMuzzle;

    CharacterController cc;
    Combatant me, target;
    Animator anim;
    Vector3 velocity;
    Vector3 wanderGoal;
    float nextTargetAt, nextShotAt, nextWanderAt, nextJumpAt;
    float fireInterval = 0.9f;
    float accuracy = 0.62f;
    float damageMin = 14f, damageMax = 20f;

    LineRenderer tracer;
    Light muzzleFlash;
    float tracerOffAt;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        me = GetComponent<Combatant>();
        anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.GetComponent<FootstepReceiver>() == null)
            anim.gameObject.AddComponent<FootstepReceiver>();

        var t = new GameObject("BotTracer");
        t.transform.SetParent(transform, false);
        tracer = t.AddComponent<LineRenderer>();
        tracer.positionCount = 2;
        tracer.startWidth = 0.014f;
        tracer.endWidth = 0.005f;
        tracer.material = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.75f, 0.35f, 0.9f) };
        tracer.enabled = false;

        var flashGo = new GameObject("BotMuzzleFlash");
        flashGo.transform.SetParent(transform, false);
        muzzleFlash = flashGo.AddComponent<Light>();
        muzzleFlash.type = LightType.Point;
        muzzleFlash.color = new Color(1f, 0.78f, 0.42f);
        muzzleFlash.range = 5f;
        muzzleFlash.intensity = 0f;
        muzzleFlash.shadows = LightShadows.None;
        ApplyDifficulty();
    }

    public void ConfigureDuel(float viewRangeValue, float preferredRangeValue, float interval, float accuracyCap, float walk)
    {
        viewRange = viewRangeValue;
        preferredRange = preferredRangeValue;
        fireInterval = interval;
        accuracy = Mathf.Min(accuracy, accuracyCap);
        walkSpeed = walk;
    }

    public void ApplyDifficulty()
    {
        switch (SessionConfig.Difficulty)
        {
            case BotDifficulty.Easy: fireInterval = 1.35f; accuracy = 0.42f; walkSpeed = 1.9f; sprintSpeed = 3.8f; break;
            case BotDifficulty.Hard: fireInterval = 0.62f; accuracy = 0.76f; walkSpeed = 2.6f; sprintSpeed = 5.4f; break;
            default: fireInterval = 0.9f; accuracy = 0.62f; walkSpeed = 2.2f; sprintSpeed = 4.6f; break;
        }
        damageMin = 95f;
        damageMax = 125f;
    }

    void Update()
    {
        if (tracer.enabled && Time.time > tracerOffAt) tracer.enabled = false;
        if (muzzleFlash != null && muzzleFlash.intensity > 0f)
            muzzleFlash.intensity = Mathf.Max(0f, muzzleFlash.intensity - Time.deltaTime * 50f);
        if (me == null || !me.Alive) { SetAnimSpeed(0f); return; }

        if (Time.time > nextTargetAt) { nextTargetAt = Time.time + 0.4f; PickTarget(); }

        float dist = target != null ? Flat(transform.position - target.transform.position).magnitude : float.MaxValue;
        bool canSee = target != null && dist < viewRange && HasLineOfSight(target);

        Vector3 move = Vector3.zero;
        float speed = walkSpeed;

        if (canSee)
        {
            FaceTarget();
            speed = dist > preferredRange * 1.3f ? sprintSpeed : walkSpeed;
            if (dist > preferredRange) move = Flat(target.transform.position - transform.position).normalized;
            else if (dist < preferredRange * 0.55f) move = -Flat(target.transform.position - transform.position).normalized;
            else move = Vector3.Cross(Vector3.up, Flat(target.transform.position - transform.position).normalized) * 0.55f;

            if (Time.time >= nextShotAt) Fire();
        }
        else
        {
            if (Time.time > nextWanderAt) NextWander();
            var toGoal = Flat(wanderGoal - transform.position);
            if (toGoal.magnitude < 1.2f) NextWander();
            move = toGoal.normalized;
            if (move.sqrMagnitude > 0.01f)
            {
                var look = Quaternion.LookRotation(move, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
            }
        }

        AvoidWalls(ref move);

        if (cc.isGrounded && velocity.y < 0f) velocity.y = -2f;
        velocity.y += gravity * Time.deltaTime;
        cc.Move((move.normalized * speed + Vector3.up * velocity.y) * Time.deltaTime);

        SetAnimSpeed(move.sqrMagnitude > 0.01f ? speed : 0f);
    }

    void OnDisable()
    {
        if (tracer != null) tracer.enabled = false;   // a dead bot must not leave a tracer hanging in the air
    }

    void SetAnimSpeed(float s)
    {
        if (anim == null) return;
        anim.SetFloat("Speed", s, 0.12f, Time.deltaTime);
        anim.SetFloat("MoveX", 0f, 0.12f, Time.deltaTime);
        anim.SetFloat("MoveY", s > 0.1f ? 1f : 0f, 0.12f, Time.deltaTime);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    void NextWander()
    {
        nextWanderAt = Time.time + Random.Range(2.5f, 5f);
        var r = Random.insideUnitCircle.normalized * Random.Range(6f, 16f);
        wanderGoal = transform.position + new Vector3(r.x, 0f, r.y);
    }

    void FaceTarget()
    {
        var d = Flat(target.transform.position - transform.position);
        if (d.sqrMagnitude < 0.001f) return;
        var look = Quaternion.LookRotation(d.normalized, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
    }

    /// Side-step when a wall is right in front, so bots do not grind into corners.
    void AvoidWalls(ref Vector3 move)
    {
        if (move.sqrMagnitude < 0.01f) return;
        var dir = move.normalized;
        if (Physics.SphereCast(transform.position + Vector3.up * 0.9f, 0.28f, dir, out _, 1.1f, sightMask))
        {
            var side = Vector3.Cross(Vector3.up, dir);
            move = (Physics.Raycast(transform.position + Vector3.up * 0.9f, side, 1.4f, sightMask) ? -side : side);
        }
    }

    bool HasLineOfSight(Combatant c)
    {
        var from = transform.position + Vector3.up * 1.45f;
        var to = c.AimPoint.position;
        var dir = to - from;
        float d = dir.magnitude;
        if (d < 0.1f) return true;
        if (!Physics.Raycast(from, dir.normalized, out var hit, d + 0.2f, sightMask, QueryTriggerInteraction.Ignore)) return true;

        // anything that belongs to the target still counts as "seen"
        var hc = hit.collider.GetComponentInParent<Combatant>();
        return hc == c;
    }

    void PickTarget()
    {
        if (MatchManager.I == null) return;
        float best = float.MaxValue;
        Combatant bestC = null;
        foreach (var c in MatchManager.I.Combatants)
        {
            if (c == null || c == me || !c.Alive) continue;
            float d = Flat(c.transform.position - transform.position).sqrMagnitude;
            if (d < best) { best = d; bestC = c; }
        }
        target = bestC;
    }

    void Fire()
    {
        if (target == null || !target.Alive) return;
        nextShotAt = Time.time + fireInterval * Random.Range(0.85f, 1.25f);

        var from = weaponMuzzle != null ? weaponMuzzle.position : transform.position + Vector3.up * 1.35f + transform.forward * 0.4f;
        var to = target.AimPoint.position;
        Vector3 dirToTarget = (to - from).normalized;
        float spread = Mathf.Lerp(2.0f, 0.25f, accuracy);
        Vector3 dir = Quaternion.Euler(
            Random.Range(-spread, spread), Random.Range(-spread, spread), 0f) * dirToTarget;

        Vector3 end = from + dir * 60f;
        bool hit = false;
        if (Physics.Raycast(from, dir, out var hitInfo, 60f, sightMask, QueryTriggerInteraction.Ignore))
        {
            end = hitInfo.point;
            var victim = hitInfo.collider.GetComponentInParent<Combatant>();
            if (victim != null && victim.Alive && victim != me)
            {
                victim.TakeDamage(Random.Range(damageMin, damageMax), me, hitInfo.point, dir);
                hit = true;
            }
        }

        if (muzzleFlash != null)
        {
            muzzleFlash.transform.position = from;
            muzzleFlash.intensity = 5.0f;
        }
        tracer.SetPosition(0, from);
        tracer.SetPosition(1, end);
        tracer.enabled = true;
        tracerOffAt = Time.time + 0.05f;
        if (hit) me.GetComponentInChildren<TacticalCharacterAnimation>(true)?.Fire();
    }
}
