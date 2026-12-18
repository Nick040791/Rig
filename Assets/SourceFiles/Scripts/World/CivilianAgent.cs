using UnityEngine;

/// Lightweight ambient pedestrian for Zone 1 (no NavMesh, no physics): walks a closed waypoint loop around a city block,
/// pauses now and then, panics (runs away) when another civilian nearby is shot, and falls over when its Combatant dies.
/// Everything is transform-driven so it costs almost nothing while far from the camera; the Animator culls offscreen.
[DefaultExecutionOrder(50)]
public class CivilianAgent : MonoBehaviour
{
    public Animator animator;
    public CapsuleCollider hitCapsule;
    public float walkSpeed = 1.4f;
    public float runSpeed = 4.2f;
    public float turnSpeed = 240f;
    public Vector2 pauseSeconds = new Vector2(2f, 6f);
    [Range(0f, 1f)] public float pauseChance = 0.25f;
    public float panicRadius = 30f;
    public float panicSeconds = 7f;
    public float corpseSeconds = 12f;
    [Tooltip("Beyond this camera distance the skinned mesh and animator are switched off (the 11-material rigs are the expensive part); the agent keeps walking.")]
    public float renderDistance = 90f;
    [Tooltip("Shadows only within this camera distance.")]
    public float shadowDistance = 35f;

    /// World-space loop the builder fills in (y is ground height).
    [HideInInspector] public Vector3[] route;
    [HideInInspector] public int routeIndex;
    [HideInInspector] public int routeDir = 1;

    enum State { Walk, Pause, Panic, Down }
    State state = State.Walk;
    float timer;
    Vector3 panicFrom;
    Combatant combatant;
    float downT;
    Quaternion downFrom, downTo;
    float animSeed;
    SkinnedMeshRenderer[] smrs;
    float lodTimer;
    bool visible = true;
    float lastHealth;

    static readonly int HashIdle = Animator.StringToHash("Idle");
    static readonly int HashWalk = Animator.StringToHash("Walk");
    static readonly int HashRun = Animator.StringToHash("Run");

    void Awake() { smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true); lodTimer = Random.value * 0.5f; combatant = GetComponent<Combatant>(); lastHealth = combatant != null ? combatant.health : 0f; }

    void OnEnable()
    {
        animSeed = Random.value;
        Play(HashWalk, 0f);
        if (animator != null) animator.speed = Random.Range(0.92f, 1.08f);
    }

    void Play(int hash, float fade)
    {
        if (animator == null) return;
        if (fade <= 0f) animator.Play(hash, 0, animSeed); else animator.CrossFadeInFixedTime(hash, fade);
    }

    /// Called by whichever civilian was just shot; every civilian within range bolts.
    public static void BroadcastPanic(Vector3 from, float radius)
    {
        foreach (var c in FindObjectsByType<CivilianAgent>())
            if (c.state != State.Down && (c.transform.position - from).sqrMagnitude < radius * radius) c.Panic(from);
    }

    public void Panic(Vector3 from)
    {
        if (state == State.Down) return;
        state = State.Panic; timer = panicSeconds; panicFrom = from;
        Play(HashRun, 0.15f);
    }

    void UpdateLod(float dt)
    {
        lodTimer -= dt;
        if (lodTimer > 0f) return;
        lodTimer = 0.4f;
        var cam = Camera.main;
        if (cam == null) return;
        float d2 = (cam.transform.position - transform.position).sqrMagnitude;
        bool vis = d2 < renderDistance * renderDistance;
        if (vis != visible)
        {
            visible = vis;
            foreach (var r in smrs) r.enabled = vis;
            if (animator != null && state != State.Down) animator.enabled = vis;
        }
        if (vis)
        {
            var mode = d2 < shadowDistance * shadowDistance ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var r in smrs) if (r.shadowCastingMode != mode) r.shadowCastingMode = mode;
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        UpdateLod(dt);
        if (state != State.Down && combatant != null)
        {
            if (!combatant.Alive) { Fall(); return; }
            if (combatant.health < lastHealth - 0.01f) BroadcastPanic(transform.position, panicRadius);   // wounded: everyone nearby (incl. this one) bolts
            lastHealth = combatant.health;
        }

        switch (state)
        {
            case State.Walk: Walk(dt); break;
            case State.Pause:
                timer -= dt;
                if (timer <= 0f) { state = State.Walk; Play(HashWalk, 0.25f); }
                break;
            case State.Panic: Flee(dt); break;
            case State.Down: Lie(dt); break;
        }
    }

    void Walk(float dt)
    {
        if (route == null || route.Length < 2) return;
        Vector3 target = route[routeIndex];
        Vector3 to = target - transform.position; to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.4f)
        {
            routeIndex = (routeIndex + routeDir + route.Length) % route.Length;
            if (Random.value < pauseChance * 0.1f)
            {
                state = State.Pause; timer = Random.Range(pauseSeconds.x, pauseSeconds.y);
                Play(HashIdle, 0.25f);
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
        // keep to the block loop: run along the route in whichever direction leads away from the threat
        if (route != null && route.Length > 1)
        {
            Vector3 a = route[(routeIndex + 1) % route.Length], b = route[(routeIndex - 1 + route.Length) % route.Length];
            routeDir = (Vector3.Dot(a - transform.position, away) >= Vector3.Dot(b - transform.position, away)) ? 1 : -1;
            Vector3 to = route[routeIndex] - transform.position; to.y = 0f;
            if (to.magnitude < 0.6f) routeIndex = (routeIndex + routeDir + route.Length) % route.Length;
            to = route[routeIndex] - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.0001f) Move(to.normalized, runSpeed, dt);
        }
        else Move(away.normalized, runSpeed, dt);
        if (timer <= 0f) { state = State.Walk; Play(HashWalk, 0.4f); }
    }

    void Move(Vector3 dir, float speed, float dt)
    {
        var look = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * dt);
        float align = Mathf.Clamp01(Vector3.Dot(transform.forward, dir) * 1.5f);
        transform.position += transform.forward * (speed * align * dt);
    }

    void Fall()
    {
        state = State.Down; downT = 0f; timer = corpseSeconds;
        if (animator != null) animator.enabled = false;           // freeze the pose where it was shot
        if (hitCapsule != null) hitCapsule.enabled = false;
        downFrom = transform.rotation;
        // topple backwards relative to facing, flat on the ground
        downTo = Quaternion.AngleAxis(-90f, transform.right) * transform.rotation;
        BroadcastPanic(transform.position, panicRadius);
    }

    void Lie(float dt)
    {
        downT = Mathf.Min(1f, downT + dt / 0.45f);
        float e = 1f - (1f - downT) * (1f - downT);
        transform.rotation = Quaternion.Slerp(downFrom, downTo, e);
        timer -= dt;
        if (timer <= 0f) gameObject.SetActive(false);
    }
}
