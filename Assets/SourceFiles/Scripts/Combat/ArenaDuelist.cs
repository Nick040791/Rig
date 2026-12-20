using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// Provides intent to the same motor, Rig and weapon components as the local operator.
/// Navigation only supplies steering. CharacterController and Rig still own every step.
[DefaultExecutionOrder(-40)]
public sealed class ArenaDuelist : MonoBehaviour
{
    public Combatant target;
    public GameObject hall, yards, field;
    public bool GunStrike { get; private set; }
    public bool CollectWeapon { get; private set; }
    public Vector2 Move { get; private set; }
    public Vector3 AimPoint { get; private set; }
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }
    public bool Sprint { get; private set; }
    public bool Jump { get; private set; }
    public bool Aim { get; private set; }
    public bool Shield { get; private set; }
    public bool Primary { get; private set; }
    public bool Secondary { get; private set; }
    public int SwitchTo { get; private set; } = -1;
    public bool ToggleWeapon { get; private set; }
    public bool Fire { get; private set; }
    public bool Reload { get; private set; }

    Combatant me;
    PlayerCombat weapon, opponent;
    RigLocomotion rig, opponentRig;
    readonly PhysicsHitBuffer rays = new();
    float nextBurst, shotAt, burstEnd, nextStrike, releaseAt, guardUntil, nextGuard;
    float nextCounter, clashPress, nextClashMash;
    float nextStrafe, nextJump;
    int strafe = 1, strikes;
    RigStripTarget supply;
    Vector3 Eye => transform.position + Vector3.up * 1.4f;

    void Start()
    {
        me = GetComponent<Combatant>();
        weapon = GetComponent<PlayerCombat>();
        opponent = target.GetComponent<PlayerCombat>();
        rig = GetComponent<RigLocomotion>();
        opponentRig = target.GetComponent<RigLocomotion>();
        BuildRoutes();
        ResetTactics();
    }

    public void ResetTactics()
    {
        Yaw = transform.eulerAngles.y;
        AimPoint = Eye + transform.forward * 10;
        nextBurst = Time.time + 1.6f;
        nextStrike = nextRoute = guardUntil = releaseAt = burstEnd = nextGuard = nextJump = nextCounter = clashPress = nextClashMash = 0;
        supply = null;
    }

    void Update()
    {
        if (RigGamepad.Paused) return;
        SwitchTo = -1;
        Move = Vector2.zero;
        GunStrike = CollectWeapon = Sprint = Jump = Aim = Shield = Primary = Secondary = ToggleWeapon = Fire = Reload = false;
        if (!me.Alive || !target || !target.Alive || GripTuner.Open || !arena.Contains(target.transform.position))
        {
            CancelBurst();
            return;
        }
        if (rig.Upgrades.UnlockMask != opponentRig.Upgrades.UnlockMask)
            rig.Upgrades.UnlockMask = opponentRig.Upgrades.UnlockMask;

        Vector3 delta = target.AimPoint.position - Eye;
        float distance = delta.magnitude;
        bool visible = ClearShot(Eye, delta);
        SeekWeapon(distance);
        Vector3 direction = Route(supply ? supply.Point : target.transform.position);
        AimPoint = visible ? target.AimPoint.position : Eye + direction * 8;
        var look = AimPoint - Eye;
        Yaw = Mathf.MoveTowardsAngle(Yaw, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, 360 * Time.deltaTime);
        Pitch = -Mathf.Asin(look.normalized.y) * Mathf.Rad2Deg;
        bool facing = Vector3.Angle(transform.forward, delta) < 40;

        bool sparring = visible && !opponent.IsArmed && distance < 5;
        if (visible && Time.time >= nextGuard && opponent.SecondsSinceLastShot < .24f && !weapon.Melee.Active)
        {
            guardUntil = Time.time + .72f;
            nextGuard = Time.time + 4.5f;
        }
        Shield = Time.time < guardUntil;
        bool handsFree = Shield || sparring;
        if (!weapon.Melee.Active)
        {
            if (!handsFree && weapon.TotalAmmo == 0 && weapon.Index != PlayerCombat.PistolIndex)
                SwitchTo = PlayerCombat.PistolIndex;
            else ToggleWeapon = handsFree ? weapon.IsArmed : !weapon.IsArmed;
        }

        // Approach at full speed across the open yards. Only engage within weapon range.
        bool engaging = distance <= Mathf.Min(32, weapon.Current.maxRange);
        bool ready = engaging && visible && !supply && !weapon.Melee.Active && !Shield && !ToggleWeapon && SwitchTo < 0 && !target.Invulnerable;
        if (ready && !handsFree && weapon.IsArmed && !weapon.Reloading)
        {
            Aim = true;
            if (facing && distance < RigMelee.RushRange - .5f && Time.time >= nextStrike && rig.Grounded &&
                !rig.IsAbilityState && Mathf.Abs(delta.y) < 1.2f)
            {
                CancelBurst();
                GunStrike = true;
                nextStrike = Time.time + 1.9f;
                return;
            }
            if (distance < 17)
            {
                if (Time.time >= nextStrafe)
                {
                    strafe = -strafe;
                    nextStrafe = Time.time + Random.Range(.65f, 1.35f);
                }
                direction = (Vector3.Cross(Vector3.up, delta.normalized) * strafe +
                             delta.normalized * Mathf.Clamp((distance - 10) * .25f, -1, 1)) * .52f;
            }
            if (facing && weapon.muzzle && ClearShot(weapon.muzzle.position, AimPoint - weapon.muzzle.position))
                ShootBurst();
            else CancelBurst();
        }
        else
        {
            CancelBurst();
            if (ready && !weapon.IsArmed)
                Strike(distance, facing, ref direction);
        }
        Reload = weapon.IsArmed &&
                 (weapon.Ammo == 0 || (!visible && weapon.Ammo < weapon.Magazine / 2));

        // Trade blows: meet an incoming strike with our own so it clashes, and keep mashing through a clash.
        if (visible && distance < 9f && opponent.Melee.Engaged && !weapon.Melee.Active && Time.time >= nextCounter)
        {
            nextCounter = Time.time + 2.5f;
            if (Random.value < .6f) clashPress = Time.time + .14f;
        }
        if (RigClash.InWindow(me) && !weapon.Melee.Active && Time.time >= nextClashMash)
        {
            nextClashMash = Time.time + .3f;
            if (Random.value < .75f) clashPress = Time.time + .12f;
        }
        if (Time.time < clashPress && !weapon.Melee.Active)
        {
            if (weapon.IsArmed) GunStrike = true; else Primary = true;
        }

        // React to a committed strike, with recovery time between evasions.
        if (visible && distance < 2.7f && opponent.Melee.Active && Time.time >= nextJump && !weapon.Melee.Active &&
            (!opponent.Melee.GunStrike || opponent.Melee.Started % 3 == 0))
        {
            Jump = RigThreat.TryGetImminent(me, rig.DodgeWindow, out _);
            if (Jump) nextJump = Time.time + 3;
        }
        var local = Quaternion.Euler(0, -Yaw, 0) * direction;
        Move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1);
        Sprint = (supply || !visible || !engaging) && !Shield && !weapon.Melee.Active && distance > 10 && straightDistance > 5;
    }

    // Take an actual ground rack on the approach. Deck pickups stay available to contest.
    void SeekWeapon(float distance)
    {
        if (distance <= 18 || weapon.Index != PlayerCombat.PistolIndex)
        {
            supply = null;
            return;
        }
        if (!supply || !supply.Available)
        {
            supply = null;
            float nearest = 22;
            foreach (var rack in RigStripTarget.All)
            {
                if (!rack || !rack.arenaPickup || !rack.Available || rack.Point.y > 1) continue;
                float range = Vector3.Distance(transform.position, rack.Point);
                if (range >= nearest) continue;
                nearest = range;
                supply = rack;
            }
            if (supply) nextRoute = 0;
        }
        if (supply && rig.Grounded && !weapon.Melee.Active &&
            RigStripTarget.FindNearest(transform, transform.forward) == supply)
        {
            CollectWeapon = true;
            nextRoute = 0;
        }
    }

    void Strike(float distance, bool facing, ref Vector3 direction)
    {
        if (distance > 1.8f) return;
        if (distance < 1.15f) direction = Vector3.zero;
        if (facing && Time.time >= nextStrike && !weapon.Melee.Active)
        {
            strikes++;
            releaseAt = Time.time + (strikes % 3 == 0 ? .58f : .08f);
            nextStrike = releaseAt + .46f;
        }
        Primary = Time.time < releaseAt && strikes % 2 == 1;
        Secondary = Time.time < releaseAt && !Primary;
    }

    bool ClearShot(Vector3 from, Vector3 delta)
    {
        foreach (var hit in rays.Ray(from, delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers))
            if (!hit.transform.IsChildOf(transform) && !hit.transform.IsChildOf(target.transform)) return false;
        return true;
    }

    void ShootBurst()
    {
        // Wind up before each short burst. The normal weapon interval, ammo and reload still apply.
        if (weapon.Ammo == 0) return;
        if (Time.time >= nextBurst)
        {
            const float windup = .55f;
            shotAt = Time.time + windup;
            burstEnd = shotAt + weapon.Current.interval * 1.75f;
            nextBurst = burstEnd + Random.Range(.9f, 1.35f);
            RigThreat.Announce(me, target, windup);
        }
        Fire = Time.time >= shotAt && Time.time < burstEnd;
        if (Fire && !weapon.Current.automatic) burstEnd = 0;
    }

    void CancelBurst()
    {
        if (shotAt > Time.time) RigThreat.Retract(me, target, shotAt);
        shotAt = burstEnd = 0;
    }

    // Box proxies respect the rotation and scale of the FBX parts, including the inclined ramps.
    // Rebuild only after cover breaks, so a new breach can become a shortcut.
    static readonly Bounds arena = new(Vector3.up * 32, new Vector3(138, 70, 194));
    readonly List<NavMeshBuildSource> sources = new();
    readonly List<DestructiblePart> cover = new();
    NavMeshData data;
    NavMeshDataInstance instance;
    NavMeshBuildSettings settings;
    AsyncOperation rebuild;
    NavMeshPath path;
    readonly Vector3[] corners = new Vector3[64];
    float nextRoute, straightDistance, nextCheck;
    Vector3 waypoint;

    void BuildRoutes()
    {
        path = new NavMeshPath();
        settings = NavMesh.GetSettingsByIndex(0);
        settings.agentRadius = .38f;
        settings.agentHeight = 1.75f;
        settings.agentClimb = .32f;
        settings.overrideVoxelSize = true;
        settings.voxelSize = .15f;
        Collect(hall);
        Collect(yards);
        if (field) Collect(field);
        data = NavMeshBuilder.BuildNavMeshData(settings, sources, arena, Vector3.zero, Quaternion.identity);
        instance = NavMesh.AddNavMeshData(data);
    }

    void Collect(GameObject root)
    {
        foreach (var col in root.GetComponentsInChildren<MeshCollider>())
        {
            if (!col.enabled || col.bounds.min.y > 13) continue;
            var bounds = col.sharedMesh.bounds;
            var part = col.GetComponent<DestructiblePart>();
            if (part && part.Detached) continue;
            sources.Add(new NavMeshBuildSource {
                shape = NavMeshBuildSourceShape.Box,
                transform = Matrix4x4.TRS(col.transform.TransformPoint(bounds.center), col.transform.rotation, Vector3.one),
                size = Vector3.Scale(bounds.size, col.transform.lossyScale),
                area = part ? 1 : 0
            });
            cover.Add(part);
        }
    }

    Vector3 Route(Vector3 goal)
    {
        if (Time.time >= nextCheck && (rebuild == null || rebuild.isDone))
        {
            nextCheck = Time.time + .6f;
            bool dirty = false;
            for (int i = cover.Count - 1; i >= 0; i--)
            {
                var part = cover[i];
                if (ReferenceEquals(part, null) || (part && !part.Detached)) continue;
                sources.RemoveAt(i);
                cover.RemoveAt(i);
                dirty = true;
            }
            if (dirty) rebuild = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, arena);
        }
        Vector3 pos = transform.position;
        if (Time.time >= nextRoute || (waypoint - pos).sqrMagnitude < .36f)
        {
            nextRoute = Time.time + .2f;
            waypoint = goal;
            if (NavMesh.SamplePosition(pos, out var start, 2, NavMesh.AllAreas) &&
                NavMesh.SamplePosition(goal, out var end, 4, NavMesh.AllAreas) &&
                NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path))
            {
                int count = path.GetCornersNonAlloc(corners);
                for (int i = 1; i < count; i++)
                {
                    waypoint = corners[i];
                    if ((waypoint - pos).sqrMagnitude > .36f) break;
                }
            }
        }
        var delta = waypoint - pos;
        delta.y = 0;
        straightDistance = delta.magnitude;
        return delta.normalized;
    }

    void OnDisable()
    {
        SwitchTo = -1;
        Move = Vector2.zero;
        GunStrike = CollectWeapon = Sprint = Jump = Aim = Shield = Primary = Secondary = ToggleWeapon = Fire = Reload = false;
        CancelBurst();
    }

    void OnDestroy()
    {
        if (instance.valid) instance.Remove();
        if (data) { NavMeshBuilder.Cancel(data); Destroy(data); }
    }
}
