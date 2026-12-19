using System.Collections.Generic;
using UnityEngine;

/// A group of soldiers that patrol together: every member makes the same choice at each intersection.
public class Squad
{
    readonly Dictionary<(Vector2Int, Vector2Int), Vector2Int> memo = new();
    public Vector2Int Choose(Vector2Int node, Vector2Int heading)
    {
        if (!memo.TryGetValue((node, heading), out var d)) memo[(node, heading)] = d = StreetGrid.RandomHeading(node, heading);
        return d;
    }
}

/// Zone 1 infantry. Patrols the streets in squads at a walk; once the alert is hostile it runs the street grid toward the
/// player, stops when it has a clear line of sight and fires bursts. Shootable (Combatant), launchable by melee and blasts.
public class SoldierAgent : MonoBehaviour, ILaunchable
{
    public Animator animator;
    public CapsuleCollider hitCapsule;
    public float walkSpeed = 1.9f, runSpeed = 5.4f, engageRange = 50f, bulletDamage = 6f;
    public float corpseSeconds = 14f;
    [HideInInspector] public GameObject sourcePrefab;
    [HideInInspector] public Squad squad;

    public static readonly List<SoldierAgent> All = new();
    public enum State { Move, Engage, Flying, Down }
    public State Current { get; private set; }
    public bool Hunting { get; private set; }
    public int ShotsFired { get; private set; }
    public float Speed => speed;

    readonly LaneDriver driver = new();
    Combatant cb;
    float speed, nextBurst, nextShot, timer, spin, lastHealth;
    int burstLeft;
    bool inited;
    Vector3 vel; Vector3 spinAxis;
    Quaternion downFrom, downTo; Vector3 posFrom, posTo; float downT;
    static readonly int HashIdle = Animator.StringToHash("Idle"), HashRun = Animator.StringToHash("Run"), HashShoot = Animator.StringToHash("Shoot");
    int curAnim;

    public void Init()
    {
        if (inited) return;
        inited = true;
        cb = GetComponent<Combatant>();
        driver.turnRadius = 1.8f;
    }

    void Awake() { Init(); }
    void OnEnable() { All.Add(this); started = false; }
    void OnDisable() { All.Remove(this); }

    void Reset(float lane)
    {
        Init();
        driver.laneOffset = lane;
        Current = State.Move; speed = 0f; Hunting = false; ShotsFired = 0; burstLeft = 0; timer = 0f; curAnim = 0;
        nextBurst = Time.time + Random.Range(0.3f, 1.2f);
        if (cb != null) { cb.health = cb.maxHealth; lastHealth = cb.health; }
        if (hitCapsule != null) hitCapsule.enabled = true;
        driver.chooser = Choose;
    }

    Vector2Int Choose(Vector2Int n, Vector2Int h) => squad != null ? squad.Choose(n, h) : StreetGrid.RandomHeading(n, h);

    public void ResetOnRoad(Vector2Int from, Vector2Int heading, float along, float lane)
    {
        Reset(lane);
        gameObject.SetActive(false);
        driver.Place(transform, from, heading, along);
        gameObject.SetActive(true);
    }

    public void ResetAt(Vector3 pos, Vector2Int next, Vector2Int heading, float lane)
    {
        Reset(lane);
        gameObject.SetActive(false);
        driver.PlaceAt(transform, pos, next, heading);
        gameObject.SetActive(true);
    }

    void OnEnableAnim()
    {
        if (animator == null) return;
        animator.enabled = true; animator.Rebind(); animator.Update(0f);
        Play(HashIdle, 0f);
    }

    void Play(int hash, float fade)
    {
        if (animator == null || curAnim == hash) return;
        curAnim = hash;
        if (fade <= 0f) animator.Play(hash, 0, Random.value); else animator.CrossFadeInFixedTime(hash, fade);
    }

    bool started;
    void Update()
    {
        if (!started) { started = true; OnEnableAnim(); }
        float dt = Time.deltaTime;
        switch (Current)
        {
            case State.Move:
            case State.Engage:
                if (cb != null && !cb.Alive) { Die(); break; }
                Think(dt);
                break;
            case State.Flying: Fly(dt); break;
            case State.Down:
                downT = Mathf.Min(1f, downT + dt / 0.4f);
                float e = 1f - (1f - downT) * (1f - downT);
                transform.rotation = Quaternion.Slerp(downFrom, downTo, e);
                transform.position = Vector3.Lerp(posFrom, posTo, e);
                timer -= dt;
                if (timer <= 0f) SoldierManager.Release(this);
                break;
        }
    }

    void Think(float dt)
    {
        var target = ZoneAlert.Player;
        bool hostile = (ZoneAlert.Hostile || (cb != null && cb.health < lastHealth - 0.01f)) && target != null && target.Alive;
        if (cb != null) lastHealth = cb.health;
        Hunting = hostile;
        float want = walkSpeed;
        Current = State.Move;
        if (hostile)
        {
            Vector3 aim = target.AimPoint.position, eye = transform.position + Vector3.up * 1.45f;
            Vector3 flat = aim - transform.position; flat.y = 0f;
            float d = flat.magnitude;
            bool los = d < engageRange && CombatUtil.Visible(eye, aim, transform);
            if (los)
            {
                ZoneAlert.Refresh(ZoneAlert.HostileLevel + 8f);
                Current = State.Engage; want = 0f;
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), 420f * dt);
                Fire(aim, eye, d);
            }
            else
            {
                want = runSpeed;
                Vector2Int goal = StreetGrid.NearestNode(target.transform.position);
                Vector3 tp = target.transform.position;
                driver.chooser = (n, h) =>
                {
                    var step = StreetGrid.StepToward(n, goal, h);
                    if (step != Vector2Int.zero) return step;
                    Vector2Int best = h; float bestDot = float.MinValue; Vector3 np = StreetGrid.NodePos(n);
                    foreach (var dd in StreetGrid.Dirs)
                    {
                        if (dd == -h || !StreetGrid.Valid(n + dd)) continue;
                        float dot = Vector3.Dot(StreetGrid.Dir(dd), (tp - np).normalized);
                        if (dot > bestDot) { bestDot = dot; best = dd; }
                    }
                    return best;
                };
            }
        }
        else driver.chooser = Choose;

        speed = Mathf.MoveTowards(speed, want, (want > speed ? 6f : 14f) * dt);
        if (Current == State.Move && speed > 0.05f) driver.Step(transform, speed, dt);

        if (Current == State.Engage && burstLeft > 0) Play(HashShoot, 0.05f);
        else if (speed > 0.3f) { Play(HashRun, 0.15f); if (animator != null) animator.speed = Mathf.Clamp(speed / 4.2f, 0.45f, 1.35f); }
        else { Play(HashIdle, 0.2f); if (animator != null) animator.speed = 1f; }
    }

    void Fire(Vector3 aim, Vector3 eye, float dist)
    {
        if (burstLeft == 0)
        {
            if (Time.time < nextBurst) return;
            burstLeft = Random.Range(3, 6); nextShot = Time.time;
            curAnim = 0;
        }
        if (Time.time < nextShot) return;
        Vector3 muzzle = eye + transform.forward * 0.8f + transform.right * 0.15f - Vector3.up * 0.1f;
        CombatUtil.Shoot(muzzle, aim, bulletDamage, 0.02f + dist * 0.0009f, 130f, 0.3f);
        ShotsFired++;
        burstLeft--; nextShot = Time.time + 0.11f;
        if (burstLeft == 0) { nextBurst = Time.time + Random.Range(0.9f, 1.9f); curAnim = 0; }
    }

    // ------------------------------------------------------------------ death / launch
    void Die()
    {
        BeginDown(Quaternion.AngleAxis(-90f, transform.right) * transform.rotation, transform.position + Vector3.up * 0.18f);
        BloodSplatter.SpawnPuddle(transform.position, 0.85f);
        CivilianAgent.BroadcastPanic(transform.position, 35f);
    }

    void BeginDown(Quaternion toRot, Vector3 toPos)
    {
        Current = State.Down; downT = 0f; timer = corpseSeconds;
        if (animator != null) animator.enabled = false;
        if (hitCapsule != null) hitCapsule.enabled = false;
        downFrom = transform.rotation; downTo = toRot; posFrom = transform.position; posTo = toPos;
    }

    public void Launch(Vector3 velocity)
    {
        if (Current == State.Down || Current == State.Flying) return;
        Current = State.Flying; vel = velocity; timer = 0f;
        spinAxis = Vector3.Cross(Vector3.up, new Vector3(velocity.x, 0f, velocity.z)).normalized;
        if (spinAxis.sqrMagnitude < 0.1f) spinAxis = transform.right;
        spin = 420f;
        if (animator != null) animator.enabled = false;
        if (hitCapsule != null) hitCapsule.enabled = false;
    }

    void Fly(float dt)
    {
        timer += dt;
        vel.y -= 24f * dt;
        Vector3 step = vel * dt;
        Vector3 c = transform.position + Vector3.up * 0.9f;
        if (step.sqrMagnitude > 1e-8f && Physics.SphereCast(c, 0.3f, step.normalized, out var hit, step.magnitude + 0.02f, ~(1 << 2), QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<SoldierAgent>() != this)
        {
            transform.position += step.normalized * Mathf.Max(0f, hit.distance - 0.02f);
            vel = Vector3.Reflect(vel, hit.normal) * 0.3f; vel.x *= 0.7f; vel.z *= 0.7f; spin *= 0.6f;
            if (hit.normal.y > 0.6f && vel.sqrMagnitude < 9f) timer = 5f;
        }
        else transform.position += step;
        transform.rotation = Quaternion.AngleAxis(spin * dt, spinAxis) * transform.rotation;
        if (timer > 4f || (timer > 0.4f && vel.sqrMagnitude < 4f))
        {
            Vector3 flat = new Vector3(vel.x, 0f, vel.z); if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
            var ground = transform.position; ground.y = 0f;
            if (Physics.Raycast(transform.position + Vector3.up * 1f, Vector3.down, out var g, 4f, ~(1 << 2), QueryTriggerInteraction.Ignore)) ground.y = g.point.y;
            BeginDown(Quaternion.LookRotation(flat.normalized, Vector3.up) * Quaternion.Euler(-90f, 0f, 0f), ground + Vector3.up * 0.2f);
            posFrom = transform.position;
            if (cb != null && cb.Alive) cb.TakeDamage(15f, null, transform.position, Vector3.down, null);
        }
    }
}
