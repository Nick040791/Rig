using System.Collections.Generic;
using UnityEngine;

/// Which strike clip a module slot plays.
public enum RigMeleeMove { Combo = 0, Cross = 1, Hook = 2, Slam = 3 }

/// Body language of the unarmed dash strikes (posed procedurally in TacticalCharacterAnimation).
public enum RigDashStyle
{
    None = 0, Punch = 1, Kick = 2, Uppercut = 3, Slam = 4,
    Jab = 5, Hook = 6, Elbow = 7, Knee = 8, FrontKick = 9, SpinKick = 10, AxeKick = 11, Sweep = 12
}

/// Which limb throws a dash strike.
public enum StrikeLimb { RightArm, LeftArm, RightLeg, LeftLeg }

// PlayerCombat advances contact after the animated fists have moved; RigCombat decides which move to start from the
// two Rig module slots (tap = light, hold = charged heavy).
public sealed class RigMelee
{
    const float GuardDuration = .36f;
    const float BlendIn = .08f;
    RigStrikeSet moves;
    RigStrikeSet.Strike current;
    PlayerCombat player;
    PlayerMotor motor;
    RigLocomotion rig;
    RigStrikeSet.Strike opening, returning, overhead, rush, aerial;
    RigStrikeSet.Strike gun, sprintPunch, dashKick, dashUppercut, dashSlam;
    readonly Dictionary<RigDashStyle, RigStrikeSet.Strike> styleStrikes = new();
    readonly Dictionary<RigStrikeSet.Strike, RigDashStyle> strikeStyles = new();
    RigDashStyle curStyle;
    /// Which melee button threw this strike: 0 = primary (X), 1 = secondary (Y). Set by the caller before Begin.
    public int Button;
    bool impactFx, rushFound;
    RigStrikeSet.Strike lastStrike;
    float lastEnd;
    const float ChainWindow = .75f;
    public const float RushRange = 9f;
    public bool GunStrike => Active && current == gun;
    /// Unarmed-style dash strike in progress (punch, kick, uppercut or slam). The other hand keeps any weapon.
    public bool SprintPunch => Active && Style != RigDashStyle.None;
    public RigDashStyle Style => current == null ? RigDashStyle.None : curStyle;
    public StrikeLimb Limb => LimbOf(curStyle);
    public static StrikeLimb LimbOf(RigDashStyle s) => s switch
    {
        RigDashStyle.Jab or RigDashStyle.Hook => StrikeLimb.LeftArm,
        RigDashStyle.Kick or RigDashStyle.FrontKick or RigDashStyle.SpinKick or RigDashStyle.AxeKick => StrikeLimb.RightLeg,
        RigDashStyle.Knee or RigDashStyle.Sweep => StrikeLimb.LeftLeg,
        _ => StrikeLimb.RightArm
    };
    /// Every melee strike dashes at the nearest opponent and gets the full force and impact effects.
    public bool Massive => current != null;
    /// The strike swings the left hand (the unarmed hook), for trails and effects.
    public bool LeftHanded => Limb == StrikeLimb.LeftArm && current != null && curStyle != RigDashStyle.None;
    /// An aerial dash strike: the dash homes in 3D and gravity is suspended until contact.
    public bool Homing { get; private set; }
    /// Vertical velocity the aerial dash wants this step (valid while Homing).
    public float StepVertical { get; private set; }
    /// True when this strike was started in the air.
    public bool AirStrike => Active && airStrike;
    public float Reach => reach;
    /// Inside the window where this strike can meet another and clash.
    public bool Committed => Active && SampleTime >= Contact * .4f && SampleTime <= Contact + .14f;
    /// From the press until just past contact: close enough in time for a clash with another fighter's strike.
    public bool Engaged => Active && SampleTime <= Contact + .12f;
    /// Consecutive strikes chained so far (0 = opener).
    public int ChainCount { get; private set; }
    /// 1 right after a clash, decaying to 0: drives the recoil pose.
    public float ClashRecoil => Mathf.Clamp01(1f - (Time.unscaledTime - clashAt) / .45f);
    float clashAt = -10f;

    // ---- clash bouts: two fighters trade blows and blocks instead of just bouncing apart (driven by RigClash) ----
    float boutUntil, blockStart = -10f, blockLen, joltAt = -10f;
    bool bout, pendingBout, boutContact, boutHover;
    Vector3 boutPoint, boutHeading, boutPlanar;
    float boutVertical;
    RigDashStyle boutStyle;
    int boutBlade;
    /// In a clash bout: no normal strikes; presses extend the exchange.
    public bool Dueling => Time.time < boutUntil;
    /// A blocked clash-bout blow is playing (poses and trail, but no dash burst).
    public bool InBoutStrike => bout && Active;
    public int BoutPresses { get; private set; }
    public int BlockKind { get; private set; }
    /// 0..1 guard envelope while blocking.
    public float BlockWeight
    {
        get
        {
            float t = Time.time - blockStart;
            if (t < 0f || t > blockLen) return 0f;
            return Mathf.SmoothStep(0, 1, t / .07f) * (1f - Mathf.SmoothStep(0, 1, (t - (blockLen - .16f)) / .16f));
        }
    }
    /// 1 at the instant a blow lands on the guard, easing out: the recoil of the block.
    public float BlockJolt => Mathf.Exp(-(Time.time - joltAt) * 9f);

    public void EnterBout(float seconds)
    {
        boutStyle = current != null ? StyleOf(current) : RigDashStyle.None;
        boutUntil = Time.time + seconds;
        BoutPresses = 0;
        boutBlade = 0;
        Cancel(keepChain: true);
        blockLen = 0f;
    }

    public void EndBout()
    {
        boutUntil = 0f;
        blockLen = 0f;
        Cancel(keepChain: true);
        if (styleStrikes.TryGetValue(boutStyle, out var last)) { lastStrike = last; lastEnd = Time.time; }
    }

    public void ExtendBout(float seconds) => boutUntil = Mathf.Max(boutUntil, Time.time + seconds);

    public void SetBoutMotion(Vector3 planar, float vertical, bool hover, Vector3 facing)
    {
        boutPlanar = planar;
        boutVertical = vertical;
        boutHover = hover;
        if (facing.sqrMagnitude > .01f) Heading = facing.normalized;
    }

    public void BeginBlock(int kind, float length)
    {
        BlockKind = kind;
        blockStart = Time.time;
        blockLen = length;
    }

    public void Jolt() => joltAt = Time.time;

    public bool ConsumeBoutContact(out Vector3 point)
    {
        point = boutPoint;
        bool hit = boutContact;
        boutContact = false;
        return hit;
    }

    /// Throw a non-damaging strike at the opponent: the next move of this fighter's own chain, in the air as well.
    public bool BoutStrike(Vector3 heading, bool air, int button)
    {
        if (!moves) return false;
        RigStrikeSet.Strike st;
        if (player.BladeDrawn)
        {
            if (!player.Blade || !player.Blade.Ready) return false;
            st = air ? aerial : (boutBlade++ % 2 == 0 ? opening : returning);
        }
        else
        {
            var pick = boutStyle == RigDashStyle.None ? (air ? RigDashStyle.Kick : button == 0 ? RigDashStyle.Punch : RigDashStyle.Kick) : NextStyle(boutStyle, button);
            if (air && (pick == RigDashStyle.Sweep || pick == RigDashStyle.Slam || pick == RigDashStyle.Uppercut || pick == RigDashStyle.SpinKick))
                pick = button == 0 ? RigDashStyle.Knee : RigDashStyle.Kick;
            if (player.IsArmed && pick == RigDashStyle.Jab) pick = RigDashStyle.Punch;
            if (player.IsArmed && pick == RigDashStyle.Hook) pick = RigDashStyle.Elbow;
            boutStyle = pick;
            if (!styleStrikes.TryGetValue(pick, out st)) return false;
        }
        boutHeading = heading;
        pendingBout = true;
        StartStrike(st, 0f, 1f, air);
        return true;
    }
    public bool Heavy => current != null && (current == moves.slam || current == overhead || curStyle == RigDashStyle.Slam || curStyle == RigDashStyle.AxeKick);
    public bool BladeStrike => current != null && (current == opening || current == returning || current == overhead || current == rush || current == aerial);
    public Vector3 Heading { get; private set; }
    public float Travel { get; private set; }
    float progress, reach;
    bool sprinting;
    int airStrikes;
    bool airStrike;
    float vertical;
    readonly PhysicsHitBuffer casts = new();
    Vector3 lastHeel, lastTip;
    bool sampled;
    public float Contact => current?.ContactTime ?? 0;
    public bool Cutting => Active && Mathf.Abs(SampleTime - Contact) <= .082f;
    public bool Right => current != null && (current == moves.cross || curStyle != RigDashStyle.None);
    public AnimationClip Clip => current?.clip;
    float Elapsed => Time.time - started;
    public bool Active => current != null && (pending || Elapsed < Clip.length);
    // Always present the exact impact frame once, even when a slow frame straddles it.
    public float SampleTime => current == null ? 0 : pending ? Mathf.Min(Elapsed, current.ContactTime) : Mathf.Min(Elapsed, Clip.length);
    public float GuardWeight => current == null ? 0f : Mathf.SmoothStep(0, 1, (Time.time - entered) / BlendIn)
        * (1 - Mathf.SmoothStep(0, 1, (Elapsed - Clip.length - GuardDuration) / .32f));
    float started, entered;
    bool pending;
    struct Queued { public RigMeleeMove move; public float power, radius; public bool heavy, gunKey; public int button; }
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

    public void Load(PlayerCombat pc)
    {
        player = pc;
        motor = pc.GetComponent<PlayerMotor>();
        rig = pc.GetComponent<RigLocomotion>();
        moves = Resources.Load<RigStrikeSet>("Fighting/Unarmed");
        if (moves)
        {
            RigStrikeSet.Strike Blade(string name, int contact, float power) => new()
            {
                clip = Resources.Load<AnimationClip>("Fighting/Operator/" + name),
                contactFrame = contact, radius = .13f, power = power, impact = moves.hook.impact
            };
            // The cross supplies the clock and impact sound. Armed hands follow the weapon IK.
            gun = new RigStrikeSet.Strike {
                clip = moves.cross.clip, contactFrame = Mathf.RoundToInt(.30f * moves.cross.clip.frameRate),
                power = 240, impact = moves.cross.impact
            };
            // The cross supplies the clock and impact sound; the arm and torso are posed procedurally (RigStrikePose).
            sprintPunch = new RigStrikeSet.Strike {
                clip = moves.cross.clip, contactFrame = moves.cross.contactFrame, radius = .3f,
                power = Mathf.Max(moves.cross.power, moves.hook.power) * 2.4f, impact = moves.hook.impact
            };
            dashKick = new RigStrikeSet.Strike {
                clip = moves.hook.clip, contactFrame = moves.hook.contactFrame, radius = .3f,
                power = moves.hook.power * 2.1f, impact = moves.hook.impact
            };
            dashUppercut = new RigStrikeSet.Strike {
                clip = moves.cross.clip, contactFrame = moves.cross.contactFrame, radius = .3f,
                power = moves.cross.power * 2.2f, impact = moves.cross.impact
            };
            dashSlam = new RigStrikeSet.Strike {
                clip = moves.slam.clip, contactFrame = moves.slam.contactFrame, radius = .3f,
                power = moves.slam.power * 1.5f, impact = moves.slam.impact
            };
            // Procedural strikes carry only a clock: a silent clip of the right length and a contact frame at 60 fps.
            RigStrikeSet.Strike Timed(RigDashStyle st, float len, float contact, float power) => new()
            {
                clip = Clock(st.ToString(), len), contactFrame = Mathf.RoundToInt(contact * 60f), radius = .3f,
                power = power, impact = moves.hook.impact
            };
            float basePower = Mathf.Max(moves.cross.power, moves.hook.power);
            styleStrikes[RigDashStyle.Punch] = sprintPunch;
            styleStrikes[RigDashStyle.Kick] = dashKick;
            styleStrikes[RigDashStyle.Uppercut] = dashUppercut;
            styleStrikes[RigDashStyle.Slam] = dashSlam;
            styleStrikes[RigDashStyle.Jab] = Timed(RigDashStyle.Jab, .36f, .10f, basePower * 1.1f);
            styleStrikes[RigDashStyle.Hook] = Timed(RigDashStyle.Hook, .46f, .15f, basePower * 1.9f);
            styleStrikes[RigDashStyle.Elbow] = Timed(RigDashStyle.Elbow, .44f, .14f, basePower * 1.8f);
            styleStrikes[RigDashStyle.Knee] = Timed(RigDashStyle.Knee, .44f, .15f, basePower * 1.9f);
            styleStrikes[RigDashStyle.FrontKick] = Timed(RigDashStyle.FrontKick, .46f, .16f, basePower * 1.7f);
            styleStrikes[RigDashStyle.SpinKick] = Timed(RigDashStyle.SpinKick, .66f, .27f, basePower * 2.7f);
            styleStrikes[RigDashStyle.AxeKick] = Timed(RigDashStyle.AxeKick, .6f, .25f, basePower * 2.3f);
            styleStrikes[RigDashStyle.Sweep] = Timed(RigDashStyle.Sweep, .52f, .19f, basePower * 1.6f);
            foreach (var kv in styleStrikes) strikeStyles[kv.Value] = kv.Key;
            opening = Blade("Opening",17,80);
            returning = Blade("ReturnCut",18,90);
            overhead = Blade("Overhead",31,140);
            rush = Blade("Rush",13,115);
            aerial = Blade("AirCut",16,125);
        }
        if (!moves) Debug.LogError("Missing strike set. Bake Nicholas strikes from Tools/Rig.");
    }

    static AnimationClip Clock(string name, float length)
    {
        var clip = new AnimationClip { name = "Strike " + name, frameRate = 60f };
        clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0f, length, 0f));
        return clip;
    }

    /// Legacy entry point: false = light combo, true = slam.
    public void Begin(bool heavy) => Begin(heavy ? RigMeleeMove.Slam : RigMeleeMove.Combo, 1f, 1f, heavy);

    public void Begin(RigMeleeMove move, float power, float radius, bool heavy = false)
    {
        if (!moves) return;
        if (Dueling) { BoutPresses++; return; }
        if (Active)
        {
            // One buffered press in recovery. Every clip starts and ends in the same guard.
            if (Elapsed >= current.ContactTime - .05f && Clip.length - Elapsed <= .36f)
                followUp = new Queued { move = move, power = power, radius = radius, heavy = heavy, button = Button };
            return;
        }
        bool hook = current == moves.cross && Elapsed < Clip.length + GuardDuration;
        RigStrikeSet.Strike next;
        switch (move)
        {
            case RigMeleeMove.Slam: next = moves.slam; break;
            case RigMeleeMove.Hook: next = moves.hook; break;
            case RigMeleeMove.Cross: next = moves.cross; break;
            default: next = hook ? moves.hook : moves.cross; break;
        }
        bool airborne = motor && !motor.Grounded;
        sprinting = !airborne && motor && motor.Sprinting && motor.PlanarSpeed > 5f;
        if (player.BladeDrawn)
        {
            if (!player.Blade || !player.Blade.Ready) return;
            next = airborne ? aerial : heavy ? overhead : sprinting ? rush
                : current == opening && Elapsed < Clip.length + .55f ? returning : opening;
        }
        next = ChainSelect(next, heavy, sprinting, airborne);
        if (next?.clip == null) return;
        StartStrike(next, power, radius, airborne);
    }

    public bool BeginGunStrike(float force)
    {
        if (gun == null || !player.IsArmed || player.Reloading || !motor || motor.InCover ||
            (rig && rig.IsAbilityState && motor.Grounded) ||
            (player.Current.kind != PlayerWeaponKind.Hitscan && player.Current.kind != PlayerWeaponKind.Rocket))
            return false;
        if (Dueling) { BoutPresses++; return true; }
        if (Active)
        {
            // One buffered press in recovery, like the unarmed slots.
            if (Elapsed >= current.ContactTime - .05f && Clip.length - Elapsed <= .36f)
                followUp = new Queued { move = RigMeleeMove.Combo, power = force, radius = 1f, gunKey = true, button = 0 };
            return true;
        }
        bool running = motor.Sprinting && motor.PlanarSpeed > 5f;
        sprinting = motor.Grounded;
        // Sprinting or mid-chain: the unarmed dash set with the weapon kept in the off hand. Otherwise the gun swing.
        bool air = !motor.Grounded;
        Button = 0;
        StartStrike(ChainSelect(gun, false, running, air), force, 1, air);
        return true;
    }

    // Press again inside the chain window and the next dash strike comes out. Armed blades chain their own set.
    RigStrikeSet.Strike ChainSelect(RigStrikeSet.Strike next, bool heavy, bool running, bool airborne)
    {
        var prev = current ?? lastStrike;
        float end = current != null ? started + Clip.length : lastEnd;
        bool chaining = prev != null && Time.time - end < ChainWindow;
        if (player.BladeDrawn)
        {
            if (airborne) return heavy && chaining ? overhead : aerial;
            if (!heavy && chaining)
            {
                if (prev == returning) return rush;
                if (prev == rush) return overhead;
            }
            return next;
        }
        if (sprintPunch?.clip == null) return next;
        bool armed = player.IsArmed;
        RigDashStyle prevStyle = chaining ? StyleOf(prev) : RigDashStyle.None;
        RigDashStyle pick;
        if (airborne)
        {
            // Aerial dash attacks: flying kick > flying knee > dash punch; secondary dives with an axe kick, heavy with a slam.
            if (heavy) pick = RigDashStyle.Slam;
            else if (Button == 1) pick = RigDashStyle.AxeKick;
            else pick = prevStyle == RigDashStyle.Kick ? RigDashStyle.Knee : prevStyle == RigDashStyle.Knee ? RigDashStyle.Punch : RigDashStyle.Kick;
        }
        else if (heavy) pick = Button == 1 ? RigDashStyle.AxeKick : RigDashStyle.Slam;
        else if (prevStyle != RigDashStyle.None) pick = NextStyle(prevStyle, Button);
        else if (chaining && prev == gun) pick = NextStyle(RigDashStyle.Punch, Button);
        else if (running) pick = Button == 1 ? RigDashStyle.SpinKick : RigDashStyle.Punch;
        else if (armed && next == gun && Button == 0) return next;   // the standing gun swing
        else pick = Button == 1 ? RigDashStyle.FrontKick : RigDashStyle.Jab;
        // The off hand is holding the weapon: no left-arm strikes.
        if (armed && pick == RigDashStyle.Jab) pick = RigDashStyle.Punch;
        if (armed && pick == RigDashStyle.Hook) pick = RigDashStyle.Elbow;
        return styleStrikes.TryGetValue(pick, out var strike) ? strike : next;
    }

    RigDashStyle StyleOf(RigStrikeSet.Strike s) => s != null && strikeStyles.TryGetValue(s, out var st) ? st : RigDashStyle.None;

    // The unarmed combo graph: every strike leads to two others, one per button.
    static RigDashStyle NextStyle(RigDashStyle prev, int button)
    {
        bool p = button == 0;
        switch (prev)
        {
            case RigDashStyle.Jab: return p ? RigDashStyle.Punch : RigDashStyle.Knee;
            case RigDashStyle.Punch: return p ? RigDashStyle.Hook : RigDashStyle.Kick;
            case RigDashStyle.Hook: return p ? RigDashStyle.Uppercut : RigDashStyle.Elbow;
            case RigDashStyle.Elbow: return p ? RigDashStyle.Punch : RigDashStyle.SpinKick;
            case RigDashStyle.Knee: return p ? RigDashStyle.Uppercut : RigDashStyle.Kick;
            case RigDashStyle.Kick: return p ? RigDashStyle.Elbow : RigDashStyle.SpinKick;
            case RigDashStyle.Uppercut: return p ? RigDashStyle.Slam : RigDashStyle.AxeKick;
            case RigDashStyle.SpinKick: return p ? RigDashStyle.Punch : RigDashStyle.Sweep;
            case RigDashStyle.AxeKick: return p ? RigDashStyle.Slam : RigDashStyle.Sweep;
            case RigDashStyle.Sweep: return p ? RigDashStyle.Jab : RigDashStyle.FrontKick;
            case RigDashStyle.FrontKick: return p ? RigDashStyle.Punch : RigDashStyle.Knee;
            default: return p ? RigDashStyle.Jab : RigDashStyle.FrontKick;   // Slam: back to the start
        }
    }

    void StartStrike(RigStrikeSet.Strike next, float power, float radius, bool airborne)
    {
        {
            var prev = current ?? lastStrike;
            float end = current != null ? started + Clip.length : lastEnd;
            ChainCount = prev != null && Time.time - end < ChainWindow ? ChainCount + 1 : 0;
            if (pendingBout) ChainCount = 0;
        }
        entered = Time.time - BlendIn * GuardWeight;
        current = next;
        curStyle = StyleOf(next);
        airStrike = airborne;
        Homing = false;
        powerScale = power;
        radiusScale = radius;
        started = Time.time;
        pending = true;
        followUp = null;
        Started++;
        sampled = false;
        impactFx = false;
        RigStrikeFx.For(player.gameObject);
        victims.Clear();
        parts.Clear();
        bodies.Clear();
        bout = pendingBout;
        pendingBout = false;
        if (bout)
        {
            Heading = boutHeading;
            Travel = 0f;
            progress = 0f;
            reach = .95f;
            return;
        }
        PrepareTravel(airborne);
        // Only announce committed, in-range duel attacks to the Rig dodge system.
        var owner = player.GetComponent<Combatant>();
        if (owner && owner.match && owner.match.arenaRival)
        {
            var defender = owner.match.Combatants[owner.isPlayer ? 1 : 0];
            var delta = defender.transform.position - owner.transform.position;
            if (delta.magnitude < Travel + reach + .6f && Vector3.Dot(Heading, delta.normalized) > .65f)
                RigThreat.Announce(owner, defender, Contact);
        }
    }

    public void Advance()
    {
        if (motor && motor.Grounded) airStrikes = 0;
        if (!Active && followUp.HasValue)
        {
            var q = followUp.Value;
            followUp = null;
            Button = q.button;
            if (q.gunKey) BeginGunStrike(q.power); else Begin(q.move, q.power, q.radius, q.heavy);
        }
    }

    /// Two strikes met: both are thrown off, nothing is damaged, and the pose recoils.
    public void Clash()
    {
        clashAt = Time.unscaledTime;
        lastStrike = current ?? lastStrike;
        lastEnd = Time.time;
        Cancel(keepChain: true);
    }

    public void Cancel() => Cancel(false);

    void Cancel(bool keepChain)
    {
        if (player && player.Blade) player.Blade.Trail(false);
        if (!keepChain && current != null) { lastStrike = current; lastEnd = Time.time; }
        current = null;
        followUp = null;
        pending = false;
        bout = false;
    }

    // Commit to the nearest opponent. Openers favour what the player is facing; follow-ups and aerial strikes search all
    // the way round (the fighter turns to attack again) and, in the air, in 3D. A miss is a short shove.
    float AimRush(bool air)
    {
        Heading = Quaternion.Euler(0, motor.AimYaw, 0) * Vector3.forward;
        vertical = 0f;
        var owner = player.GetComponent<Combatant>();
        if (!owner || !owner.match) return 1.6f;
        bool chain = ChainCount > 0;
        float range = chain || air ? 14f : RushRange;
        float maxDy = air ? 12f : 1.8f;
        float bestScore = float.MaxValue;
        Vector3 best = Heading;
        float bestDist = 0f, bestDy = 0f;
        bool found = false;
        foreach (var other in owner.match.Combatants)
        {
            if (!other || other == owner || !other.Alive) continue;
            var delta = other.transform.position - owner.transform.position;
            float dy = delta.y;
            if (Mathf.Abs(dy) > maxDy) continue;
            delta.y = 0;
            float dist = delta.magnitude;
            if (dist > range) continue;
            Vector3 dir = dist > .01f ? delta / dist : Heading;
            float facing = Vector3.Dot(Heading, dir);
            if (!chain && !air && facing < .1f) continue;
            // Nearest wins; what the player is facing breaks ties.
            float score = dist * (chain || air ? 1.2f - .2f * facing : 1.6f - .6f * facing);
            if (score >= bestScore) continue;
            bestScore = score;
            best = dir;
            bestDist = dist;
            bestDy = dy;
            found = true;
        }
        Heading = best;
        rushFound = found;
        vertical = found ? bestDy : 0f;
        return found ? bestDist : 1.6f;
    }

    void PrepareTravel(bool airborne)
    {
        var root = player.transform;
        var eye = root.position + Vector3.up * 1.2f;
        var focus = player.Focus;
        Vector3 aim = focus ? focus.FocusPoint(60, player.hitMask) : eye + root.forward;
        Heading = Vector3.ProjectOnPlane(aim - eye, Vector3.up).normalized;
        if (Heading.sqrMagnitude < .01f) Heading = root.forward;
        // Commit once. Keep sprint momentum but never turn a running attack back through the player.
        if (sprinting)
            Heading = Vector3.RotateTowards(motor.PlanarVelocity.normalized, Heading, .82f, 0);
        progress = 0;
        reach = (BladeStrike ? 1.48f : .76f) * Mathf.Clamp(radiusScale, 1, 1.14f);
        float max = airborne ? 3f : sprinting ? Mathf.Min(4.5f, motor.PlanarSpeed * Contact * .85f) : 1.05f;
        if (GunStrike)
        {
            max = AimRush(airborne);
            reach = player.Current.oneHanded ? .75f : 1f;
        }
        if (Massive)
        {
            // Commit to the nearest opponent ahead, otherwise a long dash.
            float r = AimRush(airborne);
            float open = Style switch
            {
                RigDashStyle.Kick => 3.8f, RigDashStyle.Uppercut => 3.3f, RigDashStyle.Slam => 4f, RigDashStyle.Punch => 4.6f,
                RigDashStyle.Jab => 2.8f, RigDashStyle.Hook => 3f, RigDashStyle.Elbow => 2.6f, RigDashStyle.Knee => 3.2f,
                RigDashStyle.FrontKick => 3.6f, RigDashStyle.SpinKick => 4f, RigDashStyle.AxeKick => 3.4f, RigDashStyle.Sweep => 3.2f,
                _ => current == rush ? 4.6f : 3.4f
            };
            max = rushFound ? Mathf.Min(r, ChainCount > 0 || airborne ? 9f : 6.5f) : open;
            if (!BladeStrike) reach = .95f * Mathf.Clamp(radiusScale, 1, 1.14f);
            if (airborne)
            {
                // Home in on the target's height; with nobody there, a flying kick stays level and a dive slam drops.
                vertical = rushFound ? vertical + (Style == RigDashStyle.Kick || Style == RigDashStyle.FrontKick || Style == RigDashStyle.Knee ? .55f : Style == RigDashStyle.Slam ? .25f : .35f)
                    : Style == RigDashStyle.Slam || Style == RigDashStyle.AxeKick ? -3.2f : 0f;
            }
        }
        Travel = max;
        bool found = false;
        foreach (var hit in casts.Sphere(eye, .27f, Heading, max + reach + .5f, player.hitMask))
        {
            if (hit.collider.transform.IsChildOf(root)) continue;
            found = true;
            Travel = Mathf.Min(Travel, Mathf.Max(0, hit.distance + .27f - reach));
        }
        if (!found && !sprinting) Travel *= .6f;
        if (motor && motor.InCover) Travel = 0;
        if (airborne)
        {
            // A few aerial dash strikes per airtime; after that the swing keeps its place in the air.
            if (airStrikes >= 3) { Travel = 0; vertical = 0f; }
            airStrikes++;
        }
    }

    // Called only by the active velocity owner. The controller retains all vertical motion.
    public bool Step(float dt, out Vector3 planar)
    {
        planar = default;
        StepVertical = 0f;
        Homing = false;
        if (Dueling)
        {
            planar = boutPlanar;
            Homing = boutHover;
            StepVertical = boutVertical;
            return true;
        }
        if (dt <= 0 || !Active || (!pending && Elapsed > Contact + .10f) || motor && motor.InCover) return false;
        float t = Mathf.Clamp01(Elapsed / Contact);
        // Constant entry speed, then a linear brake across the final 30 percent.
        float brake = Mathf.Max(0, t - .7f);
        float next = sprinting || Massive ? (t - brake * brake / .6f) / .85f : Mathf.SmoothStep(0, 1, t);
        float dp = Mathf.Max(0, next - progress);
        float distance = dp * Travel;
        progress = next;
        if (airStrike && !(motor && motor.Grounded))
        {
            Homing = true;
            StepVertical = Travel > 0f ? dp * vertical / dt : 0f;
        }
        var eye = player.transform.position + Vector3.up * 1.15f;
        foreach (var hit in casts.Sphere(eye, .25f, Heading, distance + reach, player.hitMask))
        {
            if (hit.collider.transform.IsChildOf(player.transform)) continue;
            distance = Mathf.Min(distance, Mathf.Max(0, hit.distance + .25f - reach));
        }
        planar = Heading * (distance / dt);
        return true;
    }

    public void Resolve(PlayerCombat pc, TacticalCharacterAnimation pose)
    {
        if (!player) Load(pc);
        if (player.Blade) player.Blade.Trail(BladeStrike && Cutting);
        if (!Active) return;
        var owner = player.GetComponent<Combatant>();
        if (!owner || !owner.Alive) { Cancel(); return; }
        if (bout)
        {
            // A clash-bout blow: it is blocked, so it only reports the moment of contact.
            if (pending && Elapsed >= Contact)
            {
                pending = false;
                boutContact = true;
                boutPoint = pose ? pose.StrikePoint : owner.AimPoint.position + Heading * .8f;
            }
            return;
        }
        bool blade = BladeStrike;
        if (blade && (!player.Blade || !player.Blade.Ready)) { Cancel(); return; }
        Vector3 tip = blade ? player.Blade.Tip : pose ? pose.StrikePoint : owner.AimPoint.position + Heading * .65f;
        Vector3 heel = blade ? player.Blade.Heel : tip;
        if (GunStrike)
        {
            heel = player.HeldTransform.position;
            tip = player.muzzle.position;
        }
        if (Cutting)
        {
            // Subdivide the swept ribbon, including low render rates. Use one victim set for the whole strike.
            float radius = (blade ? current.radius : .21f) * radiusScale * (Massive ? 1.55f : 1f);
            int steps = sampled ? Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(lastTip,tip) / radius),1,24) : 1;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                Sweep(owner, Vector3.Lerp(lastHeel,heel,t), Vector3.Lerp(lastTip,tip,t), radius);
            }
        }
        sampled = Cutting;
        lastTip = tip;
        lastHeel = heel;
        if (!pending || Elapsed < Contact) return;
        pending = false;
        LastStrikePower = current.power * powerScale;
        LastStrikeRadius = (blade ? current.radius : .21f) * radiusScale;
        StrikesResolved++;
        if (Massive && victims.Count == 0 && parts.Count == 0 && bodies.Count == 0)
        {
            player.GetComponent<RigTraversalVfx>()?.StrikeWave(tip, false);
            RigStrikeFx.For(player.gameObject).Whiff(tip, Heading);
        }
        if (Heavy && !blade)
        {
            player.GetComponent<RigTraversalVfx>()?.StrikeWave(tip, true);
            if (motor && motor.Grounded && Physics.Raycast(tip + Vector3.up * .25f, Vector3.down, out var floor,
                1.1f, player.hitMask, QueryTriggerInteraction.Ignore))
                BallisticVfxPool.SpawnLandingImpact(floor.point, floor.normal, BallisticSurface.InferMaterial(floor.collider), 34f);
        }
    }

    Collider[] overlaps = new Collider[12];
    void Sweep(Combatant owner, Vector3 heel, Vector3 tip, float radius)
    {
        int count;
        while ((count = Physics.OverlapCapsuleNonAlloc(heel, tip, radius, overlaps, player.hitMask,
            QueryTriggerInteraction.Ignore)) == overlaps.Length) overlaps = new Collider[count * 2];
        var root = player.transform;
        var origin = owner.AimPoint.position;
        for (int i = 0; i < count; i++)
        {
            var col = overlaps[i];
            if (!col || col.transform.IsChildOf(root)) continue;
            var victim = col.GetComponentInParent<Combatant>();
            var part = col.GetComponentInParent<IDestructible>();
            var body = col.attachedRigidbody;
            if (victim && (!victim.Alive || victims.Contains(victim)) || part != null && parts.Contains(part)) continue;
            if (!victim && part == null && (!body || body.isKinematic || bodies.Contains(body))) continue;
            Vector3 line = tip - heel;
            float u = Mathf.Clamp01(Vector3.Dot(col.bounds.center - heel, line) / Mathf.Max(.0001f,line.sqrMagnitude));
            Vector3 point = DestructiblePart.SafeClosestPoint(col, heel + line * u);
            Vector3 delta = point - origin;
            if (Vector3.Dot(Heading,delta) < -.05f) continue;
            bool blocked = false;
            foreach (var hit in casts.Ray(origin,delta.normalized,delta.magnitude,player.hitMask))
            {
                if (hit.collider == col || hit.collider.transform.IsChildOf(root)) continue;
                if (victim && hit.collider.transform.IsChildOf(victim.transform)) continue;
                if (part != null && hit.collider.GetComponentInParent<IDestructible>() == part) continue;
                blocked = true;
                break;
            }
            if (blocked) continue;
            float damage = current.power * powerScale;
            if (victim && victims.Add(victim))
            {
                float before = victim.health;
                victim.TakeMeleeDamage(damage,owner,point,Heading);
                BigHit(owner, point, damage, victim.isPlayer);
                if (victim.health >= before) continue;
                float flight = Mathf.Clamp(damage * .09f, 9, 26) * (Massive ? 1.05f : 1f);
                victim.GetComponent<ILaunchable>()?.Launch((Heading + Vector3.up * (Style == RigDashStyle.Uppercut ? 1.5f : Heavy || Massive ? .7f : .45f)) * flight);
            }
            else if (part != null && parts.Add(part)) { part.TakeDamage(damage,point,Heading); BigHit(owner, point, damage, false); }
            if (body && !body.isKinematic && bodies.Add(body)) body.AddForceAtPosition(Heading * damage * .8f, point, ForceMode.Impulse);
            player.GetComponent<RigTraversalVfx>()?.StrikeWave(point,Heavy || Massive);
            if (current.impact && player.TryGetComponent(out AudioSource audio)) audio.PlayOneShot(current.impact,.85f);
            if (owner.isPlayer && !Massive) Camera.main?.GetComponent<OverShoulderCamera>()?.AddShake(Heavy ? .34f : .17f);
        }
    }

    // One flash, ring, spark burst, thump, shake and hit-stop per sprint punch, however many things it tears through.
    void BigHit(Combatant owner, Vector3 point, float damage, bool victimIsPlayer)
    {
        if (!Massive || impactFx) return;
        impactFx = true;
        RigStrikeFx.For(player.gameObject).Impact(point, Heading, damage, owner.isPlayer || victimIsPlayer);
    }
}
