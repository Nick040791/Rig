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

    public static bool InWindow(Combatant c)
    {
        if (c == null) return false;
        if (c.TryGetComponent(out PlayerCombat pc) && pc.Melee.Dueling) return true;
        return window.TryGetValue(c, out var until) && Time.unscaledTime < until;
    }

    // ---- bouts: after the strikes meet, the two fighters trade blows and blocks, on the ground or hovering in the air ----
    sealed class Bout
    {
        public PlayerCombat a, b;
        public Combatant ca, cb;
        public int beats = 3, beat = -1, consumed;
        public float beatStart, beatLen, midY;
        public bool air, contactDone;
        public Vector3 knockA, knockB;
    }
    readonly List<Bout> bouts = new();
    const float Separation = 1.9f;
    const int MaxBeats = 9;

    static bool InBout(PlayerCombat pc) => pc != null && pc.Melee.Dueling;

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
        TickBouts();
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
        if (pc == null || !pc.isActiveAndEnabled || !pc.Melee.Engaged || pc.Melee.Dueling || pc.Melee.InBoutStrike) return false;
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

    // The strikes met: freeze-frame burst, then the exchange begins.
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
        RigStrikeFx.Clash(mid, dir, Count, ca, cb);

        bool air = !a.GetComponent<PlayerMotor>().Grounded || !b.GetComponent<PlayerMotor>().Grounded;
        a.Melee.EnterBout(1f);
        b.Melee.EnterBout(1f);
        bouts.Add(new Bout
        {
            a = a, b = b, ca = ca, cb = cb, air = air,
            midY = (a.transform.position.y + b.transform.position.y) * .5f + (air ? .35f : 0f),
            beats = Mathf.Min(MaxBeats, 3 + Mathf.Min(Count - 1, 3)),
            beatStart = Time.time + .12f
        });
    }

    void TickBouts()
    {
        for (int n = bouts.Count - 1; n >= 0; n--)
        {
            var bt = bouts[n];
            if (!BoutValid(bt)) { Finish(bt, true); bouts.RemoveAt(n); continue; }
            if (TickBout(bt)) { Finish(bt, false); bouts.RemoveAt(n); }
        }
    }

    static bool BoutValid(Bout bt)
    {
        if (!bt.a || !bt.b || !bt.a.isActiveAndEnabled || !bt.b.isActiveAndEnabled || !bt.ca || !bt.cb) return false;
        if (!bt.ca.Alive || !bt.cb.Alive) return false;
        return (bt.b.transform.position - bt.a.transform.position).sqrMagnitude < 14f * 14f;
    }

    // Returns true when the exchange is over.
    bool TickBout(Bout bt)
    {
        var pa = bt.a.transform.position;
        var pb = bt.b.transform.position;
        Vector3 flat = pb - pa;
        flat.y = 0f;
        float dist = flat.magnitude;
        Vector3 dir = dist > .01f ? flat / dist : bt.a.transform.forward;
        bt.a.Melee.ExtendBout(1f);
        bt.b.Melee.ExtendBout(1f);

        // Beat scheduler: one fighter strikes, the other blocks; the roles swap each beat.
        if (Time.time >= bt.beatStart + (bt.beat < 0 ? 0f : bt.beatLen))
        {
            int pressed = bt.a.Melee.BoutPresses + bt.b.Melee.BoutPresses;
            if (bt.beat + 1 >= bt.beats)
            {
                // Every extra press from either fighter buys another beat.
                if (pressed > bt.consumed && bt.beats < MaxBeats) { bt.consumed++; bt.beats++; }
                else return true;
            }
            bt.beat++;
            bool aAttacks = bt.beat % 2 == 0;
            var atk = aAttacks ? bt.a : bt.b;
            var def = aAttacks ? bt.b : bt.a;
            Vector3 toDef = aAttacks ? dir : -dir;
            if (atk.Melee.BoutStrike(toDef, bt.air, Random.value < .5f ? 0 : 1))
            {
                bt.beatLen = Mathf.Clamp(atk.Melee.Clip.length * .78f, .3f, .5f);
                var style = atk.Melee.Style;
                bool low = style == RigDashStyle.Sweep || style == RigDashStyle.Knee;
                bool head = style == RigDashStyle.Kick || style == RigDashStyle.SpinKick || style == RigDashStyle.AxeKick;
                def.Melee.BeginBlock(low ? 2 : head ? 0 : (Random.value < .5f ? 0 : 1), bt.beatLen + .16f);
            }
            else bt.beatLen = .3f;
            bt.beatStart = Time.time;
            bt.contactDone = false;
        }

        // Contact: the blow slams into the guard.
        var attacker = bt.beat % 2 == 0 ? bt.a : bt.b;
        var defender = attacker == bt.a ? bt.b : bt.a;
        if (!bt.contactDone && attacker.Melee.ConsumeBoutContact(out var point))
        {
            bt.contactDone = true;
            defender.Melee.Jolt();
            Vector3 away = attacker == bt.a ? dir : -dir;
            if (defender == bt.b) bt.knockB = away * 4.5f; else bt.knockA = away * 4.5f;
            var cd = defender.GetComponent<Combatant>();
            RigStrikeFx.BlockHit(point, away, 1f + Count * .1f, attacker.GetComponent<Combatant>().isPlayer || cd.isPlayer, attacker.gameObject);
        }

        // Hold the pair together at fighting distance; in the air both hover at the same height.
        bt.knockA = Vector3.MoveTowards(bt.knockA, Vector3.zero, Time.deltaTime * 14f);
        bt.knockB = Vector3.MoveTowards(bt.knockB, Vector3.zero, Time.deltaTime * 14f);
        float close = Mathf.Clamp((dist - Separation) * 5f, -6f, 6f);
        bool hoverA = !bt.a.GetComponent<PlayerMotor>().Grounded;
        bool hoverB = !bt.b.GetComponent<PlayerMotor>().Grounded;
        float vA = Mathf.Clamp((bt.midY - pa.y) * 6f, -7f, 7f);
        float vB = Mathf.Clamp((bt.midY - pb.y) * 6f, -7f, 7f);
        bt.a.Melee.SetBoutMotion(dir * close * .5f + bt.knockA, vA, hoverA, dir);
        bt.b.Melee.SetBoutMotion(-dir * close * .5f + bt.knockB, vB, hoverB, -dir);
        return false;
    }

    void Finish(Bout bt, bool aborted)
    {
        if (bt.a) bt.a.Melee.EndBout();
        if (bt.b) bt.b.Melee.EndBout();
        if (aborted || !bt.a || !bt.b) return;
        // The harder masher wins the exchange: the loser is blown back and staggered, the winner may press on.
        int pa = bt.a.Melee.BoutPresses, pb = bt.b.Melee.BoutPresses;
        var ca = bt.ca; var cb = bt.cb;
        Vector3 dir = bt.b.transform.position - bt.a.transform.position;
        dir.y = 0f;
        dir = dir.sqrMagnitude > .01f ? dir.normalized : bt.a.transform.forward;
        Vector3 mid = (ca.AimPoint.position + cb.AimPoint.position) * .5f;
        RigStrikeFx.Clash(mid, dir, Count, ca, cb);
        float until = Time.unscaledTime + WindowSeconds;
        bool aWins = pa > pb, bWins = pb > pa;
        float push = 7f + 1.5f * Mathf.Min(Count, 3);
        Shove(bt.a, -dir * (bWins ? push * 1.5f : aWins ? push * .5f : push));
        Shove(bt.b, dir * (aWins ? push * 1.5f : bWins ? push * .5f : push));
        if (!aWins) bt.a.Melee.Clash();
        if (!bWins) bt.b.Melee.Clash();
        if (!bWins) window[ca] = until;
        if (!aWins) window[cb] = until;
    }

    static void Shove(PlayerCombat pc, Vector3 velocity)
    {
        if (pc.TryGetComponent(out RigLocomotion loco)) loco.Launch(velocity, 2.4f);
        else pc.GetComponent<ILaunchable>()?.Launch(velocity + Vector3.up * 2.4f);
    }
}
