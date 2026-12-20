using UnityEngine;

/// LB / L1 Kinetic Shield (spec 2.1). Hold to deploy dual shields in front of the Rig:
///   * the Rig stays mobile behind it: a brisk walk or jog in any direction (no sprint), jumps and falls keep it up,
///   * incoming rockets and missiles are deflected back at their shooter,
///   * frontal damage from bullets and blasts is blocked,
///   * a hit that lands inside the first moments after deploying is a timed parry: the attacker takes counter damage.
/// The parry window and the counter damage use the MSP Rig BlockWindow and BlockCounterDamage multipliers
/// (Shields Up / Impaler blueprint: +50% window, +25% counter damage).
/// Only available with the hands empty (DualRigMelee): the firearm override owns the arms otherwise.
[DefaultExecutionOrder(-10)]
public sealed class RigKineticShield : MonoBehaviour
{
    [Header("Timing")]
    [Tooltip("Parry window after deploying at base values (s). BlockWindowMultiplier scales it.")]
    public float baseParryWindow = 0.30f;
    [Header("Damage")]
    [Tooltip("Counter damage at base values. BlockCounterDamageMultiplier scales it.")]
    public float baseCounterDamage = 40f;
    [Tooltip("Damage multiplier applied to a projectile deflected inside the parry window, before the counter multiplier.")]
    public float parryProjectileBonus = 1.25f;
    [Header("Geometry")]
    [Tooltip("Half angle (degrees) of the protected cone in front of the Rig.")]
    public float coneHalfAngle = 70f;
    public float deflectRadius = 2.6f;
    [Tooltip("Radius of the curved barrier around the Rig (m).")]
    public float wallRadius = 0.95f;
    [Header("Mobility")]
    [Tooltip("Rig locomotion: stick magnitude cap while the shield is up (1 = full jog).")]
    [Range(0.2f, 1f)] public float rigMoveInput = 0.82f;
    [Tooltip("Rig locomotion: planar speed cap while the shield is up (m/s). Jog is 6.")]
    public float rigMaxSpeed = 4.9f;
    [Tooltip("Tactical motor: stick magnitude cap while the shield is up.")]
    [Range(0.2f, 1f)] public float tacticalMoveInput = 0.9f;

    public bool Held { get; set; }
    public bool Active { get; private set; }
    public float RaisedFor => Active ? Time.time - raisedAt : 0f;
    public float ParryWindow => baseParryWindow * (rig != null ? rig.Upgrades.BlockWindowMultiplier : 1f);
    public float CounterDamage => baseCounterDamage * (rig != null ? rig.Upgrades.BlockCounterDamageMultiplier : 1f);
    public bool InParryWindow => Active && RaisedFor <= ParryWindow;
    public int Blocks { get; private set; }
    public int Parries { get; private set; }
    public int Deflections { get; private set; }
    public float LastCounterDamage { get; private set; }
    public Combatant LastCounterTarget { get; private set; }
    public bool LastBlockWasParry { get; private set; }
    public Vector3 Facing => Quaternion.Euler(0f, motor != null ? motor.AimYaw : transform.eulerAngles.y, 0f) * Vector3.forward;
    /// 0..1 visual deployment (also drives the fallback pose).
    public float Deploy { get; private set; }
    public float ContactBeat { get; private set; }
    public float PressTime => raisedAt;
    public float ParryFlash { get; private set; }

    RigLocomotion rig;
    PlayerMotor motor;
    PlayerCombat combat;
    Combatant me;
    RigCombat hub;
    float raisedAt;
    Transform visualRoot;
    MeshRenderer wall;
    Material panelMat;
    readonly RigShieldFx.Ripples ripples = new RigShieldFx.Ripples();
    float smoothYaw, yawVel;
    const float WallBottom = -0.95f, WallTop = 1.05f;

    void Awake()
    {
        rig = GetComponent<RigLocomotion>();
        motor = GetComponent<PlayerMotor>();
        combat = GetComponent<PlayerCombat>();
        me = GetComponent<Combatant>();
        hub = GetComponent<RigCombat>();
        BuildVisual();
    }

    void BuildVisual()
    {
        var root = new GameObject("KineticShield");
        root.transform.SetParent(transform, false);
        visualRoot = root.transform;

        // One curved hard-light wall wrapped around the front arc. It unfurls from the centre seam (the two emitters).
        var meshGo = new GameObject("ShieldWall");
        meshGo.transform.SetParent(visualRoot, false);
        meshGo.AddComponent<MeshFilter>().sharedMesh = RigShieldFx.BuildArc(wallRadius, coneHalfAngle, WallBottom, WallTop);
        wall = meshGo.AddComponent<MeshRenderer>();
        panelMat = RigShieldFx.NewShieldMaterial(new Color(0.25f, 0.85f, 1f, 1f), "Kinetic shield");
        float arcLen = wallRadius * 2f * coneHalfAngle * Mathf.Deg2Rad;
        panelMat.SetVector("_HexScale", new Vector4(arcLen * 5.5f, (WallTop - WallBottom) * 5.5f, 0f, 0f));
        panelMat.SetFloat("_Base", 0.11f);
        panelMat.SetFloat("_Rim", 1.15f);
        panelMat.SetFloat("_RimPower", 2.2f);
        panelMat.SetFloat("_HexAlpha", 0.85f);
        wall.sharedMaterial = panelMat;
        wall.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        wall.receiveShadows = false;
        wall.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        wall.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        visualRoot.gameObject.SetActive(false);
    }

    void OnDestroy() { if (panelMat) Destroy(panelMat); }

    /// Light up the wall where something hit it. Takes a world point; the ripple is stored on the wall surface.
    void Ripple(Vector3 worldPoint, float strength)
    {
        if (visualRoot == null) return;
        Vector3 l = visualRoot.InverseTransformPoint(worldPoint);
        Vector3 flat = new Vector3(l.x, 0f, l.z);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        flat = flat.normalized * wallRadius;
        ripples.Add(new Vector3(flat.x, Mathf.Clamp(l.y, WallBottom, WallTop), flat.z), strength);
    }

    void Update()
    {
        if (RigGamepad.Paused) return;
        bool alive = me == null || me.Alive;
        bool handsFree = combat == null || combat.Mode == WeaponModeState.DualRigMelee;
        bool stripping = hub != null && hub.Stripping;
        bool want = Held && alive && handsFree && !stripping && (combat == null || !combat.Melee.Active);
        if (want && !Active)
        {
            raisedAt = Time.time;
            Blocks = 0;
            Deploy = Mathf.Max(.2f, Deploy);
            smoothYaw = Mathf.Atan2(Facing.x, Facing.z) * Mathf.Rad2Deg;
            yawVel = 0f;
        }
        Active = want;
        ContactBeat = Mathf.MoveTowards(ContactBeat, 0, Time.deltaTime * 4.5f);
        Deploy = Mathf.MoveTowards(Deploy, Active ? 1f : 0f, Time.deltaTime * (Active ? 7f : 10f));
        ParryFlash = Mathf.MoveTowards(ParryFlash, 0f, Time.deltaTime * 3.5f);
        if (Active) DeflectProjectiles();
    }

    // After the Rig has presented its interpolated position, so the wall never lags the body.
    void LateUpdate() { UpdateVisual(); }

    void UpdateVisual()
    {
        if (visualRoot == null) return;
        bool show = Deploy > 0.01f;
        if (visualRoot.gameObject.activeSelf != show) visualRoot.gameObject.SetActive(show);
        if (!show) return;
        Vector3 f = Facing;
        float targetYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        // A touch of inertia so turning while on the move makes the wall swing instead of snapping.
        smoothYaw = Mathf.SmoothDampAngle(smoothYaw, targetYaw, ref yawVel, 0.045f);
        Vector3 dir = Quaternion.Euler(0f, smoothYaw, 0f) * Vector3.forward;
        float bob = rig != null ? Mathf.Sin(Time.time * 9f) * Mathf.Clamp01(rig.PlanarSpeed / 5f) * .015f : 0f;
        visualRoot.position = transform.position + Vector3.up * (0.95f + bob) + dir * (ContactBeat * .12f);
        visualRoot.rotation = Quaternion.LookRotation(dir, Vector3.up);

        float unfurl = Mathf.SmoothStep(0f, 1.1f, Deploy);
        float breathe = 0.5f + 0.5f * Mathf.Sin(Time.time * 3.1f);
        Color cyan = new Color(0.25f, 0.85f, 1f, 1f);
        Color tint = Color.Lerp(cyan, new Color(1f, 0.82f, 0.32f, 1f), ParryFlash);
        panelMat.SetColor("_Color", tint);
        panelMat.SetColor("_HotColor", Color.Lerp(new Color(.85f, 1f, 1f), new Color(1f, .95f, .7f), ParryFlash));
        panelMat.SetFloat("_Deploy", unfurl);
        panelMat.SetFloat("_Fade", Mathf.Lerp(.8f, 1.05f, breathe) * Deploy);
        panelMat.SetFloat("_Flash", ParryFlash * .6f);
        ripples.Apply(panelMat);
    }

    bool InCone(Vector3 toPoint)
    {
        toPoint.y = 0f;
        if (toPoint.sqrMagnitude < 1e-4f) return true;
        return Vector3.Angle(Facing, toPoint) <= coneHalfAngle;
    }

    void DeflectProjectiles()
    {
        Vector3 centre = transform.position + Vector3.up * 1.0f;
        var list = PlayerCombatProjectile.Active;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var p = list[i];
            if (p == null || !p.InFlight || !p.CanReflect(me)) continue;
            Vector3 to = p.transform.position - centre;
            float advance = Mathf.Min(Time.deltaTime, Vector3.Dot(-to, p.Velocity) / Mathf.Max(.01f, p.Velocity.sqrMagnitude));
            if (to.magnitude > deflectRadius && (to + p.Velocity * advance).magnitude > deflectRadius) continue;
            // Only projectiles heading at us, from the front.
            if (Vector3.Dot(p.Velocity, -to) <= 0f || !InCone(to)) continue;

            Combatant origin = p.Shooter;
            Vector3 dir;
            if (origin != null && origin.Alive)
                dir = (origin.AimPoint.position - p.transform.position).normalized;
            else if (p.Launcher) dir = (p.Launcher.position + Vector3.up - p.transform.position).normalized;
            else
                dir = Vector3.Reflect(p.Velocity.normalized, -Facing);
            float speed = Mathf.Max(p.Velocity.magnitude, 14f) * 1.1f;
            bool parry = InParryWindow;
            float scale = parry ? parryProjectileBonus * (rig != null ? rig.Upgrades.BlockCounterDamageMultiplier : 1f) : 1f;
            Ripple(p.transform.position, 1.4f);
            p.Deflect(dir * speed, me, scale, 4f);
            Deflections++;
            ContactBeat = parry ? 1 : -.6f;
            LastBlockWasParry = parry;
            if (parry) Parries++;
            ParryFlash = 1f;
            hub?.OnShieldEvent(parry ? "PARRY" : "DEFLECT");
        }
    }

    /// Called from Combatant.TakeDamage. Returns true when the hit was absorbed (no damage taken).
    public bool TryAbsorb(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (!Active) return false;
        Vector3 incoming = hitDirection.sqrMagnitude > 1e-4f ? hitDirection.normalized
            : (from != null ? (transform.position - from.transform.position).normalized : Vector3.zero);
        if (incoming.sqrMagnitude < 1e-4f) return false;
        if (!InCone(-incoming)) return false;   // from behind or the side: the Rig is exposed

        Blocks++;
        Ripple(hitPoint.sqrMagnitude > 1e-4f ? hitPoint : transform.position + Vector3.up * .95f - incoming * wallRadius, Mathf.Clamp(amount / 30f, .6f, 1.5f));
        RigShieldFx.PlayAt(RigShieldFx.HitClip(), transform.position + Vector3.up - incoming * .6f, .5f, 1.25f);
        ContactBeat = -.72f;
        bool parry = InParryWindow;
        LastBlockWasParry = parry;
        ParryFlash = parry ? 1f : Mathf.Max(ParryFlash, 0.55f);
        if (parry && from != null && from != me && from.Alive)
        {
            Parries++;
            LastCounterDamage = CounterDamage;
            LastCounterTarget = from;
            Vector3 point = from.AimPoint != null ? from.AimPoint.position : from.transform.position + Vector3.up;
            Vector3 dir = (point - transform.position).normalized;
            from.TakeDamage(CounterDamage, me, point, dir);
        }
        hub?.OnShieldEvent(parry ? "PARRY" : "BLOCK");
        return true;
    }
}
