using System.Collections.Generic;
using UnityEngine;

/// Lightweight ambient pedestrian for Zone 1 (no NavMesh, no physics bodies): walks a closed waypoint loop around a city
/// block (or loiters), panics when someone nearby is hurt, falls over when killed, and is thrown through the air by
/// melee (ILaunchable). Transform-driven, with three animation levels of detail so a crowd of 100+ stays cheap:
///   near  (< animFullDistance):  Animator runs every frame
///   mid   (< renderDistance):    Animator is stepped manually at animLowRateHz
///   far   (>= renderDistance):   skinned mesh and animator off (the agent keeps walking)
[DefaultExecutionOrder(50)]
public class CivilianAgent : MonoBehaviour, ILaunchable
{
    public Animator animator;
    public CapsuleCollider hitCapsule;
    public float walkSpeed = 1.4f;
    public float runSpeed = 4.2f;
    public float turnSpeed = 240f;
    public Vector2 pauseSeconds = new Vector2(2f, 6f);
    [Range(0f, 1f)] public float pauseChance = 0.25f;
    public bool loiter;
    public float panicRadius = 30f;
    public float panicSeconds = 7f;
    public float corpseSeconds = 14f;
    public float animFullDistance = 38f;
    public float renderDistance = 120f;
    public float shadowDistance = 38f;
    public float animLowRateHz = 12f;

    [HideInInspector] public GameObject sourcePrefab;
    [HideInInspector] public Object owner;      // the CivilianCrowd currently using this pooled instance

    /// World-space loop the builder fills in (y is ground height).
    [HideInInspector] public Vector3[] route;
    [HideInInspector] public int routeIndex;
    [HideInInspector] public int routeDir = 1;

    public static readonly List<CivilianAgent> All = new();

    public enum State { Walk, Pause, Loiter, Panic, Flying, Down }
    public State Current => state;
    State state = State.Walk;
    float timer;
    Vector3 panicFrom;
    Combatant combatant;
    SkinnedMeshRenderer[] smrs;
    float lastHealth;
    float animSeed;
    int tier = 0;                 // 0 near, 1 mid, 2 far
    float lodTimer, manualAccum;
    int wantedAnim;
    float wantedFade;
    bool animDirty;

    // down / flight
    Quaternion downFrom, downTo; Vector3 posFrom, posTo; float downT;
    Vector3 com, vel, spinAxis; float spin; int bounces; float flightTime;

    const float Gravity = 24f;
    const float CenterHeight = 0.9f;
    static readonly int HashIdle = Animator.StringToHash("Idle");
    static readonly int HashWalk = Animator.StringToHash("Walk");
    static readonly int HashRun = Animator.StringToHash("Run");
    State RestState => loiter ? State.Loiter : State.Walk;

    /// Caches components. Idempotent: pooled civilians are configured while still inactive, before Awake has run.
    public void Init()
    {
        if (smrs != null) return;
        combatant = GetComponent<Combatant>();
        smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        lastHealth = combatant != null ? combatant.health : 0f;
        lodTimer = Random.value * 0.4f;
    }

    void Awake() { Init(); }

    bool used;

    /// (Re)start this civilian at a pose with full health. Called by CivilianCrowd on a pooled instance.
    public void Respawn(Vector3 pos, Quaternion rot)
    {
        Init();
        gameObject.SetActive(false);
        transform.SetPositionAndRotation(pos, rot);
        if (combatant != null) { combatant.health = combatant.maxHealth; lastHealth = combatant.health; }
        if (hitCapsule != null) hitCapsule.enabled = true;
        foreach (var r in smrs) { r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; }
        tier = 0; manualAccum = 0f; flightTime = 0f; downT = 0f; bounces = 0;
        gameObject.SetActive(true);
    }

    void OnEnable()
    {
        All.Add(this);
        if (used && animator != null) { animator.enabled = true; animator.Rebind(); }   // back to the bind pose after a corpse or a throw
        used = true;
        animSeed = Random.value;
        // Ambient civilians share player locomotion clips that carry footstep events
        // without a receiver; disable event dispatch so the crowd does not spam errors.
        if (animator != null)
        {
            animator.fireEvents = false;
            animator.speed = Mathf.Clamp(walkSpeed / 1.45f, 0.7f, 1.3f);
        }
        state = RestState;
        SetAnim(loiter ? HashIdle : HashWalk, 0f);
        ApplyTier(0, true);
    }

    void OnDisable() { All.Remove(this); }

    // ------------------------------------------------------------------ animation / LOD
    void SetAnim(int hash, float fade) { wantedAnim = hash; wantedFade = fade; animDirty = true; }

    void PushAnim()
    {
        if (!animDirty || animator == null || tier == 2 || state == State.Down || state == State.Flying) return;
        animDirty = false;
        if (wantedFade <= 0f) animator.Play(wantedAnim, 0, animSeed); else animator.CrossFadeInFixedTime(wantedAnim, wantedFade);
        if (!animator.enabled) animator.Update(0f);
    }

    void ApplyTier(int t, bool force = false)
    {
        if (t == tier && !force) return;
        tier = t;
        bool frozen = state == State.Down || state == State.Flying;
        foreach (var r in smrs) r.enabled = t < 2;
        if (animator != null && !frozen) animator.enabled = t == 0;
        manualAccum = 0f;
        animDirty = animDirty || t < 2;
    }

    void UpdateLod(float dt)
    {
        lodTimer -= dt;
        if (lodTimer > 0f) return;
        lodTimer = 0.35f;
        var cam = Camera.main;
        if (cam == null) return;
        float d2 = (cam.transform.position - transform.position).sqrMagnitude;
        int t = d2 < animFullDistance * animFullDistance ? 0 : (d2 < renderDistance * renderDistance ? 1 : 2);
        ApplyTier(t);
        if (t < 2)
        {
            var mode = d2 < shadowDistance * shadowDistance ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var r in smrs) if (r.shadowCastingMode != mode) r.shadowCastingMode = mode;
        }
    }

    // ------------------------------------------------------------------ events
    /// Every civilian within range bolts away from `from`.
    public static void BroadcastPanic(Vector3 from, float radius)
    {
        float r2 = radius * radius;
        for (int i = 0; i < All.Count; i++)
        {
            var c = All[i];
            if (c.state != State.Down && c.state != State.Flying && (c.transform.position - from).sqrMagnitude < r2) c.Panic(from);
        }
    }

    public void Panic(Vector3 from)
    {
        if (state == State.Down || state == State.Flying) return;
        state = State.Panic; timer = panicSeconds; panicFrom = from;
        SetAnim(HashRun, 0.15f);
    }

    /// Thrown by a melee blow. Ballistic arc with tumbling; bounces off walls and the ground, then lies still.
    public void Launch(Vector3 velocity)
    {
        if (state == State.Down || state == State.Flying) return;
        state = State.Flying; flightTime = 0f; bounces = 0;
        vel = velocity;
        com = transform.position + Vector3.up * CenterHeight;
        Vector3 side = Vector3.Cross(Vector3.up, velocity.sqrMagnitude > 0.01f ? velocity : transform.forward);
        spinAxis = (side.normalized + Random.insideUnitSphere * 0.25f).normalized;
        spin = Random.Range(380f, 640f) * (Random.value < 0.5f ? -1f : 1f);
        if (animator != null) animator.enabled = false;           // limbs stay in the pose they were struck in
        foreach (var r in smrs) r.enabled = true;
        if (hitCapsule != null) hitCapsule.enabled = false;
        BroadcastPanic(transform.position, panicRadius);
    }

    // ------------------------------------------------------------------ update
    void Update()
    {
        float dt = Time.deltaTime;
        if (state != State.Down && state != State.Flying)
        {
            UpdateLod(dt);
            if (combatant != null)
            {
                if (!combatant.Alive) { Fall(); return; }
                if (combatant.health < lastHealth - 0.01f) BroadcastPanic(transform.position, panicRadius);   // wounded: everyone nearby bolts
                lastHealth = combatant.health;
            }
        }

        switch (state)
        {
            case State.Walk: Walk(dt); break;
            case State.Pause:
                timer -= dt;
                if (timer <= 0f) { state = RestState; SetAnim(HashWalk, 0.25f); }
                break;
            case State.Loiter: break;
            case State.Panic: Flee(dt); break;
            case State.Flying: Fly(dt); return;
            case State.Down: Lie(dt); return;
        }

        PushAnim();
        if (tier == 1 && animator != null && !animator.enabled)
        {
            manualAccum += dt;
            float step = 1f / animLowRateHz;
            if (manualAccum >= step) { animator.Update(manualAccum); manualAccum = 0f; }
        }
    }

    void Walk(float dt)
    {
        if (route == null || route.Length < 2) return;
        Vector3 to = route[routeIndex] - transform.position; to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.4f)
        {
            routeIndex = (routeIndex + routeDir + route.Length) % route.Length;
            if (Random.value < pauseChance * 0.1f)
            {
                state = State.Pause; timer = Random.Range(pauseSeconds.x, pauseSeconds.y);
                SetAnim(HashIdle, 0.25f);
            }
            return;
        }
        Move(to / dist, walkSpeed, dt);
    }

    void Flee(float dt)
    {
        timer -= dt;
        Vector3 away = transform.position - panicFrom; away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = transform.forward;
        if (route != null && route.Length > 1)
        {
            // keep to the block loop, running whichever way leads away from the threat
            Vector3 a = route[(routeIndex + 1) % route.Length], b = route[(routeIndex - 1 + route.Length) % route.Length];
            routeDir = (Vector3.Dot(a - transform.position, away) >= Vector3.Dot(b - transform.position, away)) ? 1 : -1;
            Vector3 to = route[routeIndex] - transform.position; to.y = 0f;
            if (to.magnitude < 0.6f) routeIndex = (routeIndex + routeDir + route.Length) % route.Length;
            to = route[routeIndex] - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.0001f) Move(to.normalized, runSpeed, dt);
        }
        else Move(away.normalized, runSpeed, dt);
        if (timer <= 0f) { state = RestState; SetAnim(loiter ? HashIdle : HashWalk, 0.4f); }
    }

    void Move(Vector3 dir, float speed, float dt)
    {
        var look = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * dt);
        float align = Mathf.Clamp01(Vector3.Dot(transform.forward, dir) * 1.5f);
        transform.position += transform.forward * (speed * align * dt);
    }

    // ------------------------------------------------------------------ death
    void Fall()
    {
        BeginDown(Quaternion.AngleAxis(-90f, transform.right) * transform.rotation, transform.position + Vector3.up * 0.18f);
        BloodSplatter.SpawnPuddle(transform.position, 0.85f);
        BroadcastPanic(transform.position, panicRadius);
    }

    void BeginDown(Quaternion toRot, Vector3 toPos)
    {
        state = State.Down; downT = 0f; timer = corpseSeconds;
        if (animator != null) animator.enabled = false;           // freeze the pose where it ended
        foreach (var r in smrs) r.enabled = true;
        if (hitCapsule != null) hitCapsule.enabled = false;
        downFrom = transform.rotation; downTo = toRot; posFrom = transform.position; posTo = toPos;
    }

    void Lie(float dt)
    {
        downT = Mathf.Min(1f, downT + dt / 0.4f);
        float e = 1f - (1f - downT) * (1f - downT);
        transform.rotation = Quaternion.Slerp(downFrom, downTo, e);
        transform.position = Vector3.Lerp(posFrom, posTo, e);
        timer -= dt;
        if (timer <= 0f) CivilianPool.Release(this);
    }

    // ------------------------------------------------------------------ flight
    void Fly(float dt)
    {
        flightTime += dt;
        vel.y -= Gravity * dt;
        Vector3 step = vel * dt;
        const float radius = 0.32f;
        if (step.sqrMagnitude > 1e-8f &&
            Physics.SphereCast(com, radius, step.normalized, out var hit, step.magnitude + 0.02f, ~((1 << 2)), QueryTriggerInteraction.Ignore) &&
            hit.collider.GetComponentInParent<CivilianAgent>() != this)
        {
            com += step.normalized * Mathf.Max(0f, hit.distance - 0.02f);
            float impact = Vector3.Dot(vel, -hit.normal);
            if (impact > 3f) BloodSplatter.Spawn(hit.point + hit.normal * 0.05f, hit.normal, Mathf.Clamp(impact * 6f, 20f, 100f), false);
            bool floor = hit.normal.y > 0.6f;
            vel = Vector3.Reflect(vel, hit.normal) * (floor ? 0.32f : 0.28f);
            if (floor) { vel.x *= 0.65f; vel.z *= 0.65f; }
            bounces++;
            spin *= 0.6f;
        }
        else com += step;

        spinAxis = spinAxis.normalized;
        transform.rotation = Quaternion.AngleAxis(spin * dt, spinAxis) * transform.rotation;
        transform.position = com - transform.rotation * (Vector3.up * CenterHeight);

        bool slow = vel.sqrMagnitude < 4f && bounces > 0;
        if (bounces >= 3 || slow || flightTime > 4f)
        {
            Vector3 flat = new Vector3(vel.x, 0f, vel.z);
            if (flat.sqrMagnitude < 0.01f) flat = transform.forward;
            var ground = new Vector3(com.x, 0f, com.z);
            if (Physics.Raycast(com + Vector3.up * 0.5f, Vector3.down, out var g, 3f, ~(1 << 2), QueryTriggerInteraction.Ignore)) ground.y = g.point.y;
            BeginDown(Quaternion.LookRotation(flat.normalized, Vector3.up) * Quaternion.Euler(-90f, 0f, 0f), ground + Vector3.up * 0.2f);
            posFrom = transform.position;
            BloodSplatter.SpawnPuddle(ground, 0.9f);
        }
    }
}
