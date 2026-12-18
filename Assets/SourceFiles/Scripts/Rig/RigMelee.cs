using System.Collections.Generic;
using UnityEngine;

// PlayerCombat owns the input and advances contact after the animated fists have moved.
public sealed class RigMelee
{
    public const float Contact = 0.46f;
    public bool Heavy { get; private set; }
    public bool Right { get; private set; }
    public float Phase => Mathf.Clamp01((Time.time - started) / (Heavy ? 0.82f : 0.46f));
    public bool Active => Phase < 1f;
    float started = -10f;
    bool pending;
    readonly HashSet<Combatant> victims = new();
    readonly HashSet<IDestructible> parts = new();
    readonly HashSet<Rigidbody> bodies = new();
    readonly RaycastHit[] obstacles = new RaycastHit[24];

    public void Begin(bool heavy)
    {
        if (Active) return;
        Right = !Right;
        Heavy = heavy;
        started = Time.time;
        pending = true;
    }

    public void Cancel()
    {
        pending = false;
        started = -10f;
    }

    public void Resolve(PlayerCombat player, TacticalCharacterAnimation pose)
    {
        if (!pending || Phase < Contact) return;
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

        float radius = Heavy ? 7f : 4f;
        float power = Heavy ? 420f : 240f;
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
                victim.TakeDamage(damage, owner, point, dir);
            else if (part != null && parts.Add(part))
                part.TakeDamage(damage, point, dir);
            if (body != null && !body.isKinematic && bodies.Add(body))
                body.AddExplosionForce(power * 0.8f, fist, radius, 0.6f, ForceMode.Impulse);
        }
    }
}
