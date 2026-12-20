using UnityEngine;

/// LT / L2 lock-on (spec 2.2). While held in a firearm mode it picks the combatant closest to the camera's aim cone,
/// tracks the target's velocity, and PlayerCombat asks it for the launch direction: hitscan rounds are aimed straight at
/// the target, non-homing projectiles (Rocket, Grenade, Smoke and Flash kinds) are led with BallisticsHelper.SolveLead.
[DefaultExecutionOrder(-21)]
public sealed class RigLockOn : MonoBehaviour
{
    [Tooltip("Half angle (degrees) of the acquisition cone around the camera forward.")]
    public float acquireConeDegrees = 32f;
    public float maxRange = 150f;
    [Tooltip("Smoothing of the estimated target velocity (0 = none, 1 = frozen).")]
    [Range(0f, 0.95f)] public float velocitySmoothing = 0.55f;
    [Tooltip("How long a target may be hidden before the lock drops (s).")]
    public float lostLineOfSightGrace = 0.6f;
    [Tooltip("Lead non-homing projectiles (spec 2.2). Off = aim straight at the target (debug / verification baseline).")]
    public bool leadProjectiles = true;
    [Header("Aim assist (soft, skill-based)")]
    [Tooltip("How far lock-on pulls a shot from where you are actually aiming toward the target. 0 = none (pure aim), 1 = old hard snap.")]
    [Range(0f, 1f)] public float assistStrength = 0.4f;
    [Tooltip("Assist only helps when the crosshair is already within this many degrees of the target; further off it fades to zero.")]
    public float assistConeDegrees = 14f;
    [Tooltip("Assist lost at full run speed. Moving shooters get less help.")]
    [Range(0f, 1f)] public float movePenalty = 0.65f;
    [Tooltip("Assist lost when the target is moving fast. Strafing targets are harder to hit.")]
    [Range(0f, 1f)] public float targetMovePenalty = 0.45f;

    /// Set each frame by RigCombat (LT / L2 or RMB held while in a firearm mode).
    public bool Held { get; set; }
    public Combatant Target { get; private set; }
    public VehicleBody Vehicle { get; private set; }
    public Transform Identity => Vehicle ? Vehicle.transform : Target ? Target.transform : null;
    public bool HasTarget => Vehicle ? Vehicle.Targetable : Target && Target.Alive && Target.gameObject.activeInHierarchy;
    public string Label => Vehicle ? vehicleLabel : Target ? Target.displayName : "";
    string vehicleLabel;
    public bool CycleRequested { get; set; }
    /// Time the current target was acquired (drives the UI fade-in).
    public float AcquiredAt { get; private set; }
    public bool Obstructed { get; private set; }
    public Vector3 FocusPoint(float range, LayerMask mask)
    {
        if (Held && HasTarget) return TargetAimPoint;
        if (rival) return rival.AimPoint;
        var cam = rival ? null : Camera.main;
        if (cam && cam.TryGetComponent(out OverShoulderCamera ots)) return ots.GetWorldAimPoint(range, mask, false);
        return cam ? cam.transform.position + cam.transform.forward * range : Eye + transform.forward * range;
    }
    public Vector3 TargetVelocity { get; private set; }
    public Vector3 TargetAimPoint => Vehicle ? Vehicle.BodyPoint : HasTarget ? Target.AimPoint.position : Vector3.zero;
    /// The most recent lead solution used for a shot (for the reticle and the verification).
    public LeadSolution LastSolution { get; private set; }
    public bool LastShotWasLed { get; private set; }
    public int LeadShots { get; private set; }
    public int LockedShots { get; private set; }

    Combatant me;
    ArenaDuelist rival;
    Vector3 lastAim;
    float lastSampleTime;
    bool hasSample;
    float hiddenSince = -1f;
    readonly PhysicsHitBuffer rays = new();
    float nextScan;

    void Awake() { me = GetComponent<Combatant>(); rival = GetComponent<ArenaDuelist>(); }

    void Select(Combatant person, VehicleBody body)
    {
        Target = person;
        Vehicle = body;
        AcquiredAt = Time.time;
        if (body) vehicleLabel = body.name.Replace("(Clone)", "").Replace("Z1_", "").Replace('_',' ');
        hasSample = Obstructed = LastShotWasLed = false;
        hiddenSince = -1f;
        TargetVelocity = Vector3.zero;
        LastSolution = default;
    }

    void OnDisable() { Select(null, null); nextScan = 0; }

    void Update()
    {
        if (RigGamepad.Paused) return;
        bool cycle = CycleRequested;
        CycleRequested = false;
        if (!Held || (me && !me.Alive)) { Select(null, null); nextScan = 0; return; }
        if (!HasTarget || !StillValid())
        {
            Select(null, null);
            if (Time.time < nextScan) return;
            nextScan = Time.time + .1f;
            Acquire(false);
        }
        else if (cycle) Acquire(true);
        TrackVelocity();
        var cam = rival ? null : Camera.main;
        if (HasTarget && cam && cam.TryGetComponent(out OverShoulderCamera cameraRig))
            cameraRig.FollowLock(transform, TargetAimPoint);
    }

    void TrackVelocity()
    {
        if (!HasTarget) { TargetVelocity = Vector3.zero; hasSample = false; return; }
        Vector3 pos = TargetAimPoint;
        float dt = Time.time - lastSampleTime;
        if (hasSample && dt > 1e-4f)
        {
            Vector3 v = (pos - lastAim) / dt;
            TargetVelocity = Vector3.Lerp(v, TargetVelocity, Mathf.Pow(velocitySmoothing, dt * 60f));
        }
        else TargetVelocity = Vector3.zero;
        lastAim = pos;
        lastSampleTime = Time.time;
        hasSample = true;
    }

    Vector3 Eye => transform.position + Vector3.up * 1.5f;

    bool StillValid()
    {
        if (Vector3.Distance(Eye, TargetAimPoint) > maxRange) return false;
        if (Visible(Eye, Identity, TargetAimPoint)) { hiddenSince = -1f; return true; }
        if (hiddenSince < 0f) hiddenSince = Time.time;
        return Time.time - hiddenSince < lostLineOfSightGrace;
    }

    bool Visible(Vector3 from, Transform identity, Vector3 point)
    {
        Vector3 delta = point - from;
        foreach (var hit in rays.Ray(from, delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers))
        {
            var tr = hit.collider.transform;
            if (!tr.IsChildOf(transform) && !tr.IsChildOf(identity)) return false;
        }
        return true;
    }

    void Acquire(bool cycle)
    {
        var cam = rival ? null : Camera.main;
        Vector3 origin = cam ? cam.transform.position : Eye;
        Vector3 forward = cam ? cam.transform.forward : transform.forward;
        Combatant person = null;
        VehicleBody vehicle = null;
        float best = float.MaxValue;
        // Cycle in world azimuth order so three nearby targets never ping-pong.
        void Consider(Combatant c, VehicleBody body, Vector3 point)
        {
            Transform id = body ? body.transform : c.transform;
            if (id == Identity) return;
            Vector3 to = point - origin;
            float dist = Vector3.Distance(Eye, point);
            if (dist > maxRange || dist < .15f) return;
            float angle = Vector3.Angle(forward, to);
            if (angle > (cycle ? 70f : acquireConeDegrees)) return;
            float score = cycle ? Mathf.Repeat(Vector3.SignedAngle(
                Vector3.ProjectOnPlane(TargetAimPoint - Eye, Vector3.up),
                Vector3.ProjectOnPlane(point - Eye, Vector3.up), Vector3.up), 360f) : angle + dist * .04f;
            if (score >= best || !Visible(Eye, id, point)) return;
            best = score;
            person = c;
            vehicle = body;
        }
        foreach (var c in Object.FindObjectsByType<Combatant>(FindObjectsInactive.Exclude))
            if (c != me && c.Alive && !c.GetComponentInParent<VehicleBody>()) Consider(c, null, c.AimPoint.position);
        foreach (var body in VehicleBody.All)
            if (body && body.Targetable) Consider(null, body, body.BodyPoint);
        if (person || vehicle) Select(person, vehicle);
    }

    PlayerMotor motor;

    /// Soft assist: pull the shot from the player's aim toward the target, only when already close, and less so while
    /// the player or the target is moving. Misses stay possible, so aim and movement matter.
    Vector3 Assist(Vector3 playerDir, Vector3 toTarget)
    {
        if (playerDir.sqrMagnitude < .01f) return toTarget;
        float angle = Vector3.Angle(playerDir, toTarget);
        float near = 1f - Mathf.Clamp01(angle / Mathf.Max(1f, assistConeDegrees));
        if (!motor) motor = GetComponent<PlayerMotor>();
        float mine = motor ? Mathf.Clamp01(motor.PlanarSpeed / 8f) : 0f;
        float theirs = Mathf.Clamp01(TargetVelocity.magnitude / 8f);
        float pull = assistStrength * near * (1f - movePenalty * mine) * (1f - targetMovePenalty * theirs);
        return Vector3.Slerp(playerDir.normalized, toTarget, pull).normalized;
    }

    public LeadSolution Preview(Vector3 muzzle, float speed, float gravity) =>
        BallisticsHelper.SolveLead(muzzle, TargetAimPoint, leadProjectiles ? TargetVelocity : Vector3.zero, speed, gravity);

    /// Launch direction for a shot from `muzzle`. Returns false when nothing is locked.
    public bool TryGetAim(Vector3 muzzle, bool projectile, float speed, float gravity, Vector3 playerDir, out Vector3 direction)
    {
        direction = playerDir;
        LastShotWasLed = false;
        if (!Held || !HasTarget) return false;
        Vector3 aim = TargetAimPoint;
        Obstructed = !Visible(muzzle, Identity, aim);
        if (Obstructed || Vector3.Angle(transform.forward, aim - muzzle) > 75f) return false;
        if (!projectile)
        {
            direction = Assist(playerDir, (aim - muzzle).normalized);
            LockedShots++;
            return true;
        }
        var solution = Preview(muzzle, speed, gravity);
        Obstructed = !Visible(muzzle, Identity, solution.intercept);
        if (Obstructed) return false;
        LastSolution = solution;
        LockedShots++;
        LastShotWasLed = leadProjectiles && solution.valid;
        if (LastShotWasLed) LeadShots++;
        direction = Assist(playerDir, solution.direction);
        return true;
    }
}
