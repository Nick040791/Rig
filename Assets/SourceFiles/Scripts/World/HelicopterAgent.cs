using System.Collections.Generic;
using UnityEngine;

/// Zone 1 helicopters (kinematic flight, no physics). Roles:
///  Attack    patrols the sky near the camera; when the alert is hostile it orbits the player, firing bursts and rockets.
///  Transport arrives when hostile, hovers over a street near the player, drops a squad and leaves.
///  Heavy     a big ambient flyer that crosses the sky at high altitude.
/// All can be shot down: they spiral to the ground and explode.
[RequireComponent(typeof(Rigidbody))]
public class HelicopterAgent : MonoBehaviour, IDestructible
{
    public enum Role { Attack, Transport, Heavy }
    public enum Mode { Patrol, Attack, Approach, Drop, Leave, Crash, Wreck }
    public Role role = Role.Attack;
    public Mode mode = Mode.Patrol;
    public float maxHealth = 350f, health;
    public Transform[] mainRotors; public Vector3[] mainAxes;
    public Transform tailRotor; public Vector3 tailAxis = Vector3.right;
    public Transform muzzle;
    public float cruiseSpeed = 24f, attackSpeed = 28f, patrolAltitude = 75f, orbitRadius = 38f, attackAltitude = 58f;
    public float rotorDegPerSec = 1300f;
    public int squadSize = 4;

    public static readonly List<HelicopterAgent> All = new();
    public int ShotsFired { get; private set; }
    public int Dropped { get; private set; }
    public Vector3 Velocity => vel;

    Vector3 vel, goal, dropPoint;
    float yaw, rotorSpeed = 1f, rotorAngle, tailAngle, orbitAngle, nextBurst, nextShot, nextRocket, modeTime, wreckLife;
    int burstLeft;
    Quaternion[] mainBase; Quaternion tailBase;
    Renderer[] renderers; Rigidbody rb;
    bool inited;
    Vector3 crashSpin;
    static MaterialPropertyBlock burnt;

    void Awake() { Init(); }
    void OnEnable() { All.Add(this); }
    void OnDisable() { All.Remove(this); }

    public void Init()
    {
        if (inited) return;
        inited = true;
        rb = GetComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        renderers = GetComponentsInChildren<Renderer>(true);
        mainBase = new Quaternion[mainRotors != null ? mainRotors.Length : 0];
        for (int i = 0; i < mainBase.Length; i++) mainBase[i] = mainRotors[i].localRotation;
        if (tailRotor != null) tailBase = tailRotor.localRotation;
        health = maxHealth;
        yaw = transform.eulerAngles.y;
        orbitAngle = Random.value * 6.28f;
        nextBurst = Time.time + 2f; nextRocket = Time.time + 4f;
    }

    public void StartAt(Vector3 pos, float yawDeg)
    {
        Init();
        transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDeg, 0f));
        yaw = yawDeg; vel = transform.forward * cruiseSpeed * 0.6f;
        PickPatrolGoal();
    }

    void PickPatrolGoal()
    {
        var cam = Camera.main;
        Vector3 c = cam != null ? cam.transform.position : transform.position;
        float a = Random.value * 6.28f, r = Random.Range(60f, 230f);
        goal = new Vector3(c.x + Mathf.Cos(a) * r, role == Role.Heavy ? patrolAltitude + 30f : patrolAltitude, c.z + Mathf.Sin(a) * r);
    }

    // ------------------------------------------------------------------ update
    void Update()
    {
        float dt = Time.deltaTime;
        modeTime += dt;
        SpinRotors(dt);
        switch (mode)
        {
            case Mode.Patrol: PatrolUpdate(dt); break;
            case Mode.Attack: AttackUpdate(dt); break;
            case Mode.Approach: ApproachUpdate(dt); break;
            case Mode.Drop: DropUpdate(dt); break;
            case Mode.Leave: LeaveUpdate(dt); break;
            case Mode.Crash: CrashUpdate(dt); break;
            case Mode.Wreck:
                wreckLife -= dt;
                if (wreckLife <= 0f) Destroy(gameObject);
                break;
        }
    }

    bool Provoked => health < maxHealth - 0.5f;

    void PatrolUpdate(float dt)
    {
        var target = ZoneAlert.Player;
        bool hostile = (ZoneAlert.Hostile || Provoked) && target != null && target.Alive && role != Role.Heavy;
        if (hostile)
        {
            if (role == Role.Attack) { SetMode(Mode.Attack); return; }
            if (role == Role.Transport) { ChooseDropPoint(target.transform.position); SetMode(Mode.Approach); return; }
        }
        Vector3 flat = goal - transform.position; flat.y = 0f;
        if (flat.magnitude < 14f && Mathf.Abs(goal.y - transform.position.y) < 6f) PickPatrolGoal();
        FlyTo(goal, cruiseSpeed * (role == Role.Heavy ? 0.7f : 1f), dt, null);
    }

    void AttackUpdate(float dt)
    {
        var target = ZoneAlert.Player;
        if (target == null || !target.Alive || (!ZoneAlert.Hostile && !Provoked)) { SetMode(Mode.Patrol); PickPatrolGoal(); return; }
        Vector3 tp = target.transform.position;
        orbitAngle += (cruiseSpeed * 0.55f / orbitRadius) * dt;
        Vector3 g = tp + new Vector3(Mathf.Cos(orbitAngle), 0f, Mathf.Sin(orbitAngle)) * orbitRadius; g.y = attackAltitude;
        FlyTo(g, attackSpeed, dt, tp);

        Vector3 aim = target.AimPoint.position;
        Vector3 from = muzzle != null ? muzzle.position : transform.position;
        float dist = Vector3.Distance(from, aim);
        if (dist > 130f || !CombatUtil.Visible(from, aim, transform)) return;
        ZoneAlert.Refresh(ZoneAlert.HostileLevel + 8f);
        if (burstLeft == 0 && Time.time >= nextBurst) { burstLeft = 7; nextShot = Time.time; }
        if (burstLeft > 0 && Time.time >= nextShot)
        {
            CombatUtil.Shoot(from, aim, 6f, 0.025f + dist * 0.0006f, 150f, 0.3f);
            ShotsFired++; burstLeft--; nextShot = Time.time + 0.085f;
            if (burstLeft == 0) nextBurst = Time.time + Random.Range(1.4f, 2.4f);
        }
        if (Time.time >= nextRocket)
        {
            nextRocket = Time.time + Random.Range(5f, 7f);
            var shot = CombatUtil.Shoot(from, aim, 40f, 0.01f, 150f, 3f);
            ShotsFired++;
            if (shot.hitAnything) Blast.Explode(shot.endPoint, 4.5f, 75f, null, transform, 0f);
        }
    }

    void ChooseDropPoint(Vector3 playerPos)
    {
        // an intersection 55-110 m from the player, clear of buildings above it
        Vector2Int best = StreetGrid.NearestNode(playerPos); float bestScore = float.MaxValue;
        for (int x = 0; x < StreetGrid.N; x++)
            for (int z = 0; z < StreetGrid.N; z++)
            {
                var n = new Vector2Int(x, z);
                float d = Vector3.Distance(StreetGrid.NodePos(n), playerPos);
                float score = Mathf.Abs(d - 75f) + Vector3.Distance(StreetGrid.NodePos(n), transform.position) * 0.05f;
                if (score < bestScore) { bestScore = score; best = n; }
            }
        dropPoint = StreetGrid.NodePos(best);
    }

    void ApproachUpdate(float dt)
    {
        Vector3 g = dropPoint + Vector3.up * 26f;
        FlyTo(g, cruiseSpeed, dt, null);
        if ((g - transform.position).sqrMagnitude < 12f * 12f) SetMode(Mode.Drop);
    }

    void DropUpdate(float dt)
    {
        FlyTo(dropPoint + Vector3.up * 17f, 8f, dt, null);
        if (modeTime > 3.5f && Dropped == 0)
        {
            Dropped = squadSize;
            var target = ZoneAlert.Player;
            Vector3 face = target != null ? target.transform.position - dropPoint : transform.forward;
            SoldierManager.SpawnSquadAt(dropPoint, face, squadSize);
            ZoneAlert.Report(dropPoint, 10f);
        }
        if (modeTime > 6.5f) SetMode(Mode.Leave);
    }

    void LeaveUpdate(float dt)
    {
        var cam = Camera.main;
        Vector3 away = transform.position - (cam != null ? cam.transform.position : Vector3.zero); away.y = 0f;
        if (away.sqrMagnitude < 1f) away = transform.forward;
        Vector3 g = transform.position + away.normalized * 200f; g.y = 95f;
        FlyTo(g, cruiseSpeed * 1.2f, dt, null);
        if (modeTime > 4f && away.magnitude > 340f) Destroy(gameObject);
        if (modeTime > 45f) Destroy(gameObject);
    }

    void SetMode(Mode m) { mode = m; modeTime = 0f; }

    // ------------------------------------------------------------------ flight
    void FlyTo(Vector3 g, float maxSpeed, float dt, Vector3? faceTarget)
    {
        Vector3 to = g - transform.position; float dist = to.magnitude;
        float sp = Mathf.Min(maxSpeed, dist * 0.8f);
        Vector3 desired = dist > 0.01f ? to / dist * sp : Vector3.zero;
        vel = Vector3.MoveTowards(vel, desired, 13f * dt);
        transform.position += vel * dt;

        Vector3 flatV = new Vector3(vel.x, 0f, vel.z);
        float wantYaw = yaw;
        if (faceTarget.HasValue) { Vector3 f = faceTarget.Value - transform.position; f.y = 0f; if (f.sqrMagnitude > 1f) wantYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
        else if (flatV.sqrMagnitude > 4f) wantYaw = Mathf.Atan2(flatV.x, flatV.z) * Mathf.Rad2Deg;
        yaw = Mathf.MoveTowardsAngle(yaw, wantYaw, 70f * dt);
        var yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 lv = Quaternion.Inverse(yawRot) * flatV;
        float pitch = Mathf.Clamp(lv.z * 0.55f, -12f, 16f), roll = Mathf.Clamp(-lv.x * 0.9f, -22f, 22f);
        var want = yawRot * Quaternion.Euler(pitch, 0f, roll);
        transform.rotation = Quaternion.Slerp(transform.rotation, want, 1f - Mathf.Exp(-4f * dt));
    }

    void SpinRotors(float dt)
    {
        float target = (mode == Mode.Wreck) ? 0f : 1f;
        rotorSpeed = Mathf.MoveTowards(rotorSpeed, target, dt * (mode == Mode.Wreck ? 0.4f : 1f));
        rotorAngle = (rotorAngle + rotorDegPerSec * rotorSpeed * dt) % 360f;
        tailAngle = (tailAngle + rotorDegPerSec * 1.4f * rotorSpeed * dt) % 360f;
        for (int i = 0; i < mainBase.Length; i++)
            if (mainRotors[i] != null) mainRotors[i].localRotation = mainBase[i] * Quaternion.AngleAxis(rotorAngle * (i % 2 == 0 ? 1f : -1f), mainAxes != null && i < mainAxes.Length ? mainAxes[i] : Vector3.up);
        if (tailRotor != null) tailRotor.localRotation = tailBase * Quaternion.AngleAxis(tailAngle, tailAxis);
    }

    // ------------------------------------------------------------------ damage
    public void TakeDamage(float amount, Vector3 point, Vector3 direction)
    {
        if (mode == Mode.Crash || mode == Mode.Wreck || amount <= 0f) return;
        health -= amount;
        if (health <= 0f) StartCrash();
    }

    void StartCrash()
    {
        SetMode(Mode.Crash);
        crashSpin = new Vector3(Random.Range(-40f, 40f), Random.Range(260f, 420f) * (Random.value < 0.5f ? -1f : 1f), Random.Range(-60f, 60f));
        ZoneAlert.Report(transform.position, 40f);
    }

    void CrashUpdate(float dt)
    {
        vel.y -= 22f * dt;
        vel.x *= 1f - 0.2f * dt; vel.z *= 1f - 0.2f * dt;
        Vector3 step = vel * dt;
        bool ground = transform.position.y + step.y < 1.5f ||
            Physics.SphereCast(transform.position, 2.2f, step.normalized, out _, step.magnitude + 0.5f, ~(1 << 2), QueryTriggerInteraction.Ignore);
        transform.position += step;
        transform.Rotate(crashSpin * dt, Space.Self);
        if (ground && modeTime > 0.3f) Impact();
    }

    void Impact()
    {
        Blast.Explode(transform.position, role == Role.Heavy ? 16f : 11f, 420f, null, transform, 70f);
        SetMode(Mode.Wreck); wreckLife = 9f; vel = Vector3.zero;
        burnt ??= new MaterialPropertyBlock();
        burnt.SetColor("_BaseColor", new Color(0.1f, 0.1f, 0.09f));
        foreach (var r in renderers) r.SetPropertyBlock(burnt);
        var p = transform.position; if (p.y < 0.2f) transform.position = new Vector3(p.x, 0.2f, p.z);
    }
}
