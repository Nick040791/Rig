using System.Collections.Generic;
using UnityEngine;

/// Which strike clip a module slot plays.
public enum RigMeleeMove { Combo = 0, Cross = 1, Hook = 2, Slam = 3 }

// PlayerCombat advances contact after the animated fists have moved; RigCombat decides which move to start from the
// two Rig module slots (tap = light, hold = charged heavy).
public sealed class RigMelee
{
    const float GuardDuration = .36f;
    const float BlendIn = .08f;
    RigStrikeSet moves;
    RigStrikeSet.Strike current;
    public bool Heavy => current != null && current == moves.slam;
    public bool Right => current != null && current == moves.cross;
    public AnimationClip Clip => current?.clip;
    float Elapsed => Time.time - started;
    public bool Active => current != null && (pending || Elapsed < Clip.length);
    // Always present the exact impact frame once, even when a slow frame straddles it.
    public float SampleTime => pending ? Mathf.Min(Elapsed, current.ContactTime) : Mathf.Min(Elapsed, Clip.length);
    public float GuardWeight => current == null ? 0f : Mathf.SmoothStep(0, 1, (Time.time - entered) / BlendIn)
        * (1 - Mathf.SmoothStep(0, 1, (Elapsed - Clip.length - GuardDuration) / .32f));
    float started, entered;
    bool pending;
    struct Queued { public RigMeleeMove move; public float power, radius; }
    Queued? followUp;
    float powerScale = 1f, radiusScale = 1f;
    /// Effective numbers of the most recent resolved strike (after module, charge and CombatForce scaling).
    public float LastStrikePower { get; private set; }
    public float LastStrikeRadius { get; private set; }
    public int StrikesResolved { get; private set; }
    /// Strikes that actually began (buffered presses do not count until they start).
    public int Started { get; private set; }
    readonly HashSet<Combatant> victims = new();
    readonly HashSet<IDestructible> parts = new();
    readonly HashSet<Rigidbody> bodies = new();
    readonly RaycastHit[] obstacles = new RaycastHit[24];

    public void Load()
    {
        moves = Resources.Load<RigStrikeSet>("Fighting/Unarmed");
        if (!moves) Debug.LogError("Missing strike set. Bake Nicholas strikes from Tools/Rig.");
    }

    /// Legacy entry point: false = light combo, true = slam.
    public void Begin(bool heavy) => Begin(heavy ? RigMeleeMove.Slam : RigMeleeMove.Combo, 1f, 1f);

    public void Begin(RigMeleeMove move, float power, float radius)
    {
        if (!moves) return;
        if (Active)
        {
            // One buffered press in recovery. Every clip starts and ends in the same guard.
            if (Elapsed >= current.ContactTime - .05f && Clip.length - Elapsed <= .36f)
                followUp = new Queued { move = move, power = power, radius = radius };
            return;
        }
        bool hook = Right && Elapsed < Clip.length + GuardDuration;
        RigStrikeSet.Strike next;
        switch (move)
        {
            case RigMeleeMove.Slam: next = moves.slam; break;
            case RigMeleeMove.Hook: next = moves.hook; break;
            case RigMeleeMove.Cross: next = moves.cross; break;
            default: next = hook ? moves.hook : moves.cross; break;
        }
        if (next?.clip == null) return;
        entered = Time.time - BlendIn * GuardWeight;
        current = next;
        powerScale = power;
        radiusScale = radius;
        started = Time.time;
        pending = true;
        followUp = null;
        Started++;
    }

    public void Advance()
    {
        if (!Active && followUp.HasValue)
        {
            var q = followUp.Value;
            followUp = null;
            Begin(q.move, q.power, q.radius);
        }
    }

    public void Cancel()
    {
        current = null;
        followUp = null;
        pending = false;
    }

    public void Resolve(PlayerCombat player, TacticalCharacterAnimation pose)
    {
        if (!pending || Elapsed < current.ContactTime) return;
        pending = false;
        var root = player.transform;
        var owner = player.GetComponent<Combatant>();
        if (owner == null || !owner.Alive) return;
        Vector3 origin = owner.AimPoint.position;
        Vector3 fist = pose != null ? pose.StrikePoint : origin + root.forward * 0.7f;
        // Stop the emission point on the near side of cover, even if the wrist clipped it.
        Vector3 delta = fist - origin;
        if (Physics.Raycast(origin, delta.normalized, out var wall, delta.magnitude, player.hitMask, QueryTriggerInteraction.Ignore)
            && !wall.transform.IsChildOf(root))
            fist = wall.point + wall.normal * 0.05f;

        float radius = current.radius * radiusScale;
        float power = current.power * powerScale;
        LastStrikePower = power;
        LastStrikeRadius = radius;
        StrikesResolved++;
        root.GetComponent<RigTraversalVfx>()?.StrikeWave(fist, Heavy);
        victims.Clear();
        parts.Clear();
        bodies.Clear();
        foreach (var col in Physics.OverlapSphere(fist, radius, player.hitMask, QueryTriggerInteraction.Ignore))
        {
            if (col == null || col.transform.IsChildOf(root)) continue;
            var victim = col.GetComponentInParent<Combatant>();
            var part = col.GetComponentInParent<IDestructible>();
            var body = col.attachedRigidbody;
            if (victim == null && part == null && (body == null || body.isKinematic)) continue;
            if (victim == owner || (victim != null && (!victim.Alive || victims.Contains(victim)))) continue;
            Vector3 point = victim != null ? victim.AimPoint.position : DestructiblePart.SafeClosestPoint(col, fist);
            Vector3 to = point - fist;
            float distance = to.magnitude;
            if (distance > radius || (!Heavy && Vector3.Dot(root.forward, point - origin) < 0f)) continue;
            Vector3 dir = distance > 0.001f ? to / distance : root.forward;
            // A radial strike can travel back past the player. Ignore their colliders
            // without letting them hide a wall behind them from the occlusion check.
            int count = Physics.RaycastNonAlloc(fist, dir, obstacles, distance, player.hitMask, QueryTriggerInteraction.Ignore);
            bool blocked = count == obstacles.Length;
            for (int i = 0; i < count && !blocked; i++)
            {
                var hit = obstacles[i];
                if (hit.collider == col || hit.transform.IsChildOf(root)) continue;
                if (victim != null && hit.transform.IsChildOf(victim.transform)) continue;
                if (part != null && hit.collider.GetComponentInParent<IDestructible>() == part) continue;
                blocked = true;
            }
            if (blocked) continue;

            float damage = power * (1f - Mathf.SmoothStep(0f, 1f, distance / radius));
            if (victim != null && victims.Add(victim))
            {
                victim.TakeDamage(damage, owner, point, dir);
                // Thrown by the blow: horizontal speed scales with strike power, with a lift so they fly in an arc.
                float flight = Mathf.Clamp(damage * 0.09f, 9f, 26f);
                Vector3 flat = new Vector3(dir.x, 0f, dir.z);
                flat = flat.sqrMagnitude > 0.001f ? flat.normalized : root.forward;
                victim.GetComponent<ILaunchable>()?.Launch(flat * flight + Vector3.up * flight * (Heavy ? 0.7f : 0.45f));
            }
            else if (part != null && parts.Add(part))
                part.TakeDamage(damage, point, dir);
            if (body != null && !body.isKinematic && bodies.Add(body))
                body.AddExplosionForce(power * 0.8f, fist, radius, 0.6f, ForceMode.Impulse);
        }

        bool groundedSlam = Heavy && player.TryGetComponent<PlayerMotor>(out var motor) && motor.Grounded;
        if (groundedSlam && Physics.Raycast(fist + Vector3.up * .25f, Vector3.down, out var floor, 1.1f,
            player.hitMask, QueryTriggerInteraction.Ignore) && !floor.transform.IsChildOf(root))
            BallisticVfxPool.SpawnLandingImpact(floor.point, floor.normal, BallisticSurface.InferMaterial(floor.collider), 34f);
        if (groundedSlam || victims.Count + parts.Count + bodies.Count > 0)
        {
            if (current.impact) player.GetComponent<AudioSource>().PlayOneShot(current.impact, .85f);
            Camera.main?.GetComponent<OverShoulderCamera>()?.AddShake(Heavy ? .34f : .17f);
        }
    }
}
