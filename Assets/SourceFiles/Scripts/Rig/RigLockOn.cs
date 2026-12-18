using System.Collections.Generic;
using UnityEngine;

/// LT / L2 lock-on (spec 2.2). While held in a firearm mode it picks the combatant closest to the camera's aim cone,
/// tracks the target's velocity, and PlayerCombat asks it for the launch direction: hitscan rounds are aimed straight at
/// the target, non-homing projectiles (Rocket, Grenade, Smoke and Flash kinds) are led with BallisticsHelper.SolveLead.
[DefaultExecutionOrder(-5)]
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

    /// Set each frame by RigCombat (LT / L2 or RMB held while in a firearm mode).
    public bool Held { get; set; }
    public Combatant Target { get; private set; }
    public bool HasTarget => Target != null && Target.Alive;
    public Vector3 TargetVelocity { get; private set; }
    public Vector3 TargetAimPoint => HasTarget ? Target.AimPoint.position : Vector3.zero;
    /// The most recent lead solution used for a shot (for the reticle and the verification).
    public LeadSolution LastSolution { get; private set; }
    public bool LastShotWasLed { get; private set; }
    public int LeadShots { get; private set; }
    public int LockedShots { get; private set; }

    Combatant me;
    Vector3 lastAim;
    float lastSampleTime;
    bool hasSample;
    float hiddenSince = -1f;
    readonly List<Combatant> candidates = new List<Combatant>();
    float nextScan;

    void Awake() { me = GetComponent<Combatant>(); }

    void Update()
    {
        if (!Held || (me != null && !me.Alive)) { Target = null; hasSample = false; hiddenSince = -1f; return; }

        if (HasTarget)
        {
            if (!StillValid(Target)) Target = null;
        }
        if (!HasTarget && Time.time >= nextScan)
        {
            nextScan = Time.time + 0.1f;
            Target = Acquire();
            hasSample = false;
        }
        TrackVelocity();
    }

    void TrackVelocity()
    {
        if (!HasTarget) { TargetVelocity = Vector3.zero; hasSample = false; return; }
        Vector3 pos = Target.AimPoint.position;
        float dt = Time.time - lastSampleTime;
        if (hasSample && dt > 1e-4f)
        {
            Vector3 v = (pos - lastAim) / dt;
            TargetVelocity = Vector3.Lerp(v, TargetVelocity, velocitySmoothing);
        }
        else TargetVelocity = Vector3.zero;
        lastAim = pos;
        lastSampleTime = Time.time;
        hasSample = true;
    }

    Vector3 Eye => transform.position + Vector3.up * 1.5f;

    bool StillValid(Combatant c)
    {
        if (c == null || !c.Alive || !c.gameObject.activeInHierarchy) return false;
        if (Vector3.Distance(Eye, c.AimPoint.position) > maxRange * 1.15f) return false;
        if (HasLineOfSight(c)) { hiddenSince = -1f; return true; }
        if (hiddenSince < 0f) hiddenSince = Time.time;
        return Time.time - hiddenSince < lostLineOfSightGrace;
    }

    bool HasLineOfSight(Combatant c)
    {
        Vector3 from = Eye;
        Vector3 to = c.AimPoint.position;
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 0.1f) return true;
        var hits = Physics.RaycastAll(from, d / dist, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Collider first = null;
        foreach (var h in hits)
        {
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.gameObject.layer == 2) continue;
            if (h.distance < best) { best = h.distance; first = h.collider; }
        }
        return first == null || first.GetComponentInParent<Combatant>() == c;
    }

    Combatant Acquire()
    {
        var cam = Camera.main;
        Vector3 origin = cam != null ? cam.transform.position : Eye;
        Vector3 forward = cam != null ? cam.transform.forward : transform.forward;
        candidates.Clear();
        foreach (var c in Object.FindObjectsByType<Combatant>(FindObjectsInactive.Exclude))
            if (c != me && c.Alive) candidates.Add(c);
        Combatant best = null;
        float bestScore = float.MaxValue;
        foreach (var c in candidates)
        {
            Vector3 to = c.AimPoint.position - origin;
            float dist = to.magnitude;
            if (dist > maxRange || dist < 0.5f) continue;
            float angle = Vector3.Angle(forward, to);
            if (angle > acquireConeDegrees) continue;
            if (!HasLineOfSight(c)) continue;
            float score = angle + dist * 0.04f;
            if (score < bestScore) { bestScore = score; best = c; }
        }
        return best;
    }

    /// Launch direction for a shot from `muzzle`. Returns false when nothing is locked.
    public bool TryGetAim(Vector3 muzzle, bool projectile, float speed, float gravity, out Vector3 direction)
    {
        direction = Vector3.forward;
        if (!Held || !HasTarget) return false;
        Vector3 aim = Target.AimPoint.position;
        LockedShots++;
        if (!projectile)
        {
            direction = (aim - muzzle).normalized;
            LastShotWasLed = false;
            return true;
        }
        var solution = BallisticsHelper.SolveLead(muzzle, aim, leadProjectiles ? TargetVelocity : Vector3.zero, speed, gravity);
        LastSolution = solution;
        LastShotWasLed = true;
        LeadShots++;
        direction = solution.direction;
        return true;
    }
}
