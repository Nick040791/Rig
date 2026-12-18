using UnityEngine;

/// RB / R1 Kinetic Shield (spec 2.1). Hold to deploy dual shields in front of the Rig:
///   * movement is locked in place while it is raised (RigCombat.MovementLocked -> RigLocomotion / PlayerMotor),
///   * frontal projectiles (rockets, grenades, thrown ordnance) are deflected back at their shooter,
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
    public float shieldSeparation = 0.42f;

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
    public float ParryFlash { get; private set; }

    RigLocomotion rig;
    PlayerMotor motor;
    PlayerCombat combat;
    Combatant me;
    RigCombat hub;
    float raisedAt;
    Transform visualRoot;
    Renderer[] panels;
    Material panelMat;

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
        panelMat = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.25f, 0.85f, 1f, 0.28f) };
        panels = new Renderer[2];
        for (int i = 0; i < 2; i++)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = i == 0 ? "ShieldLeft" : "ShieldRight";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(visualRoot, false);
            q.transform.localScale = new Vector3(0.78f, 1.55f, 1f);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = panelMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            panels[i] = r;
        }
        visualRoot.gameObject.SetActive(false);
    }

    void Update()
    {
        bool alive = me == null || me.Alive;
        bool grounded = motor != null ? motor.Grounded : (rig == null || rig.Grounded);
        bool handsFree = combat == null || combat.Mode == WeaponModeState.DualRigMelee;
        bool stripping = hub != null && hub.Stripping;
        bool want = Held && alive && grounded && handsFree && !stripping && (combat == null || !combat.Melee.Active);
        if (want && !Active) { raisedAt = Time.time; Blocks = 0; }
        Active = want;
        Deploy = Mathf.MoveTowards(Deploy, Active ? 1f : 0f, Time.deltaTime * 9f);
        ParryFlash = Mathf.MoveTowards(ParryFlash, 0f, Time.deltaTime * 3.5f);
        UpdateVisual();
    }

    void UpdateVisual()
    {
        if (visualRoot == null) return;
        bool show = Deploy > 0.01f;
        if (visualRoot.gameObject.activeSelf != show) visualRoot.gameObject.SetActive(show);
        if (!show) return;
        Vector3 f = Facing;
        Vector3 r = Vector3.Cross(Vector3.up, f);
        visualRoot.position = transform.position + Vector3.up * 0.95f + f * 0.55f;
        visualRoot.rotation = Quaternion.LookRotation(f, Vector3.up);
        float spread = Mathf.SmoothStep(0.1f, 1f, Deploy);
        panels[0].transform.localPosition = new Vector3(-shieldSeparation * spread, 0f, 0f);
        panels[1].transform.localPosition = new Vector3(shieldSeparation * spread, 0f, 0f);
        panels[0].transform.localRotation = Quaternion.Euler(0f, 180f - 12f, 0f);
        panels[1].transform.localRotation = Quaternion.Euler(0f, 180f + 12f, 0f);
        float a = Mathf.Lerp(0.18f, 0.34f, Mathf.Sin(Time.time * 7f) * 0.5f + 0.5f) * Deploy;
        Color c = Color.Lerp(new Color(0.25f, 0.85f, 1f, a), new Color(1f, 0.95f, 0.55f, 0.85f), ParryFlash);
        panelMat.color = c;
    }

    void FixedUpdate()
    {
        if (!Active) return;
        DeflectProjectiles();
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
            if (p == null || p.Detonated || p.Shooter == me || p.DeflectCount >= 3) continue;
            Vector3 to = p.transform.position - centre;
            if (to.magnitude > deflectRadius) continue;
            // Only projectiles heading at us, from the front.
            if (Vector3.Dot(p.Velocity, -to) <= 0f || !InCone(to)) continue;

            Combatant origin = p.Shooter;
            Vector3 dir;
            if (origin != null && origin.Alive)
                dir = (origin.AimPoint.position - p.transform.position).normalized;
            else
                dir = Vector3.Reflect(p.Velocity.normalized, -Facing);
            float speed = Mathf.Max(p.Velocity.magnitude, 14f) * 1.1f;
            bool parry = InParryWindow;
            float scale = parry ? parryProjectileBonus * (rig != null ? rig.Upgrades.BlockCounterDamageMultiplier : 1f) : 1f;
            p.Deflect(dir * speed, me, scale, 4f);
            Deflections++;
            if (parry) { Parries++; LastBlockWasParry = true; }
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
