using System.Collections.Generic;
using UnityEngine;

/// Registry of telegraphed attacks (spec 2.1 Dodge). An attacker announces "my hit lands on this victim in T seconds"
/// and the victim's dodge asks whether a press right now falls inside the dodge window before that impact.
/// Attacks that never announce (area damage, bots shooting bots) are simply not dodgeable.
public static class RigThreat
{
    public struct Incoming
    {
        public Combatant attacker, victim;
        public float announcedAt, impactTime;
        /// Where the attacker stood and faced when the attack was telegraphed.
        public Vector3 attackerPosition, attackerForward;
        public bool dodged;
    }

    /// Dodge window before impact with no upgrade (seconds). Predictive Threat LiDAR widens it by DodgeWindowMultiplier.
    public const float BaseDodgeWindow = 0.25f;
    const float KeepAfterImpact = 0.6f;

    static readonly List<Incoming> threats = new List<Incoming>(16);

    public static int Count => threats.Count;
    public static int Announced { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { threats.Clear(); Announced = 0; }

    public static void Announce(Combatant attacker, Combatant victim, float timeToImpact)
    {
        if (attacker == null || victim == null) return;
        Prune();
        var t = new Incoming
        {
            attacker = attacker, victim = victim,
            announcedAt = Time.time, impactTime = Time.time + Mathf.Max(0f, timeToImpact),
            attackerPosition = attacker.transform.position,
            attackerForward = Vector3.ProjectOnPlane(attacker.transform.forward, Vector3.up).normalized,
        };
        threats.Add(t);
        Announced++;
    }

    /// Earliest not-yet-dodged threat against the victim that lands within `window` seconds from now.
    public static bool TryGetImminent(Combatant victim, float window, out Incoming threat)
    {
        Prune();
        float now = Time.time;
        int best = -1;
        for (int i = 0; i < threats.Count; i++)
        {
            var t = threats[i];
            if (t.victim != victim || t.dodged || t.attacker == null || !t.attacker.Alive) continue;
            float remaining = t.impactTime - now;
            if (remaining < 0f || remaining > window) continue;
            if (best < 0 || t.impactTime < threats[best].impactTime) best = i;
        }
        threat = best >= 0 ? threats[best] : default;
        return best >= 0;
    }

    /// Time until the next live threat against the victim lands, or -1.
    public static float NextImpactIn(Combatant victim)
    {
        float now = Time.time, best = -1f;
        for (int i = 0; i < threats.Count; i++)
        {
            var t = threats[i];
            if (t.victim != victim || t.dodged) continue;
            float r = t.impactTime - now;
            if (r >= 0f && (best < 0f || r < best)) best = r;
        }
        return best;
    }

    public static void MarkDodged(Combatant attacker, Combatant victim, float impactTime)
    {
        for (int i = 0; i < threats.Count; i++)
        {
            var t = threats[i];
            if (t.attacker == attacker && t.victim == victim && Mathf.Approximately(t.impactTime, impactTime))
            {
                t.dodged = true;
                threats[i] = t;
                return;
            }
        }
    }

    /// The attacker abandoned the attack (lost sight, died, switched target): it can no longer be dodged and no hit is coming.
    public static void Retract(Combatant attacker, Combatant victim, float impactTime)
    {
        for (int i = threats.Count - 1; i >= 0; i--)
        {
            var t = threats[i];
            if (t.attacker == attacker && t.victim == victim && Mathf.Approximately(t.impactTime, impactTime)) threats.RemoveAt(i);
        }
    }

    public static void Clear() => threats.Clear();

    static void Prune()
    {
        float cutoff = Time.time - KeepAfterImpact;
        for (int i = threats.Count - 1; i >= 0; i--)
            if (threats[i].impactTime < cutoff || threats[i].attacker == null || threats[i].victim == null) threats.RemoveAt(i);
    }
}
