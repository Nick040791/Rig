using System.Collections.Generic;
using UnityEngine;

/// Melee clashes (Zone of the Enders: The 2nd Runner style). When two fighters' committed strikes meet, both are
/// cancelled with no damage, a huge flash / shockwave / freeze-frame plays, and both are thrown back. For a short
/// window afterwards each fighter who taps melee launches the next strike of their chain straight back in. If both
/// do, the strikes meet and clash again, escalating each time; if only one does, that strike lands as a counter.
/// Works between any melee: unarmed, blade, or weapon-in-hand dash strikes.
[DefaultExecutionOrder(10)]
public sealed class RigClash : MonoBehaviour
{
    /// Seconds after a clash during which a melee press continues the exchange.
    public const float WindowSeconds = .7f;

    static RigClash instance;
    static readonly Dictionary<Combatant, float> window = new();
    static float lastClashTime = -10f;

    /// Clashes in the current exchange (resets after a quiet second and a half).
    public static int Count { get; private set; }
    public static int TotalClashes { get; private set; }

    public static bool InWindow(Combatant c) => c != null && window.TryGetValue(c, out var until) && Time.unscaledTime < until;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; window.Clear(); lastClashTime = -10f; Count = TotalClashes = 0; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("RigClash");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<RigClash>();
    }

    PlayerCombat[] fighters = new PlayerCombat[0];
    float nextScan;
    readonly Dictionary<PlayerCombat, int> clashedStrike = new();

    void LateUpdate()
    {
        if (RigGamepad.Paused) return;
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + .4f;
            fighters = FindObjectsByType<PlayerCombat>(FindObjectsInactive.Exclude);
        }
        for (int i = 0; i < fighters.Length; i++)
        {
            var a = fighters[i];
            if (!Eligible(a)) continue;
            for (int j = i + 1; j < fighters.Length; j++)
            {
                var b = fighters[j];
                if (!Eligible(b)) continue;
                if (Meets(a, b)) { Clash(a, b); break; }
            }
        }
    }

    bool Eligible(PlayerCombat pc)
    {
        if (pc == null || !pc.isActiveAndEnabled || !pc.Melee.Engaged) return false;
        var c = pc.GetComponent<Combatant>();
        return c != null && c.Alive && (!clashedStrike.TryGetValue(pc, out int s) || s != pc.Melee.Started);
    }

    static bool Meets(PlayerCombat a, PlayerCombat b)
    {
        Vector3 d = b.transform.position - a.transform.position;
        bool air = a.Melee.AirStrike || b.Melee.AirStrike;
        if (Mathf.Abs(d.y) > (air ? 5f : 1.8f)) return false;
        d.y = 0f;
        // A strike that has only just begun already counts: the moment the other fighter reaches for melee the two
        // dashes close on each other and meet.
        float reach = a.Melee.Reach + b.Melee.Reach + 2.6f;
        if (d.magnitude > reach) return false;
        Vector3 dir = d.sqrMagnitude > .01f ? d.normalized : a.transform.forward;
        return Vector3.Dot(a.Melee.Heading, dir) > .1f && Vector3.Dot(b.Melee.Heading, -dir) > .1f;
    }

    void Clash(PlayerCombat a, PlayerCombat b)
    {
        var ca = a.GetComponent<Combatant>();
        var cb = b.GetComponent<Combatant>();
        Count = Time.unscaledTime - lastClashTime < 1.5f ? Count + 1 : 1;
        lastClashTime = Time.unscaledTime;
        TotalClashes++;
        clashedStrike[a] = a.Melee.Started;
        clashedStrike[b] = b.Melee.Started;

        Vector3 dir = b.transform.position - a.transform.position;
        dir.y = 0f;
        dir = dir.sqrMagnitude > .01f ? dir.normalized : a.transform.forward;
        Vector3 mid = (ca.AimPoint.position + cb.AimPoint.position) * .5f;

        a.Melee.Clash();
        b.Melee.Clash();
        float push = 7f + 1.5f * Mathf.Min(Count, 3);
        Shove(a, -dir * push);
        Shove(b, dir * push);
        float until = Time.unscaledTime + WindowSeconds;
        window[ca] = until;
        window[cb] = until;
        RigStrikeFx.Clash(mid, dir, Count, ca, cb);
    }

    static void Shove(PlayerCombat pc, Vector3 velocity)
    {
        if (pc.TryGetComponent(out RigLocomotion loco)) loco.Launch(velocity, 2.4f);
        else pc.GetComponent<ILaunchable>()?.Launch(velocity + Vector3.up * 2.4f);
    }
}
