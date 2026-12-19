using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif

/// Milestone 2 live checks (Game view, real camera). Called from RigVerification.Run after the Milestone 1 scenarios.
/// Inputs go through virtual Keyboard / Mouse / Gamepad devices so the real PlayerCombat / RigCombat input paths run:
///   M2U upgrade profile on / off     M2M weapon mode transitions + X remap + wheel + pickup
///   M2S slot tap vs hold + wheel     M2H shield lock / deflect / parry
///   M2L lock-on lead error           M2T timed strip with and without the upgrade
///   M2R recoil backflip
public static partial class RigVerification
{
#if !ENABLE_INPUT_SYSTEM
    static IEnumerator RunM2(Func<string, bool> want) { Log("M2 needs the Input System package"); yield break; }
#else
    static Keyboard m2kb;
    static Mouse m2mouse;
    static Gamepad m2pad;
    static RigCombat hub;
    static TacticalCharacterAnimation charAnim;
    static readonly List<GameObject> m2Junk = new List<GameObject>();
    static readonly List<KeyValuePair<Transform, Vector3>> m2Movers = new List<KeyValuePair<Transform, Vector3>>();

    // ---- input helpers --------------------------------------------------------------------------------------------
    static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(m2kb, new KeyboardState(keys));
    static void Mouse(bool left, bool right, float scroll = 0f)
    {
        var ms = new MouseState();
        if (left) ms = ms.WithButton(MouseButton.Left, true);
        if (right) ms = ms.WithButton(MouseButton.Right, true);
        ms.scroll = new Vector2(0f, scroll);
        InputSystem.QueueStateEvent(m2mouse, ms);
    }
    static void Pad(params GamepadButton[] buttons)
    {
        var st = new GamepadState();
        foreach (var b in buttons) st = st.WithButton(b);
        InputSystem.QueueStateEvent(m2pad, st);
    }
    static void ReleaseAll() { Keys(); Mouse(false, false); Pad(); }
    static IEnumerator TapKey(Key k, float hold = 0.1f) { Keys(k); yield return hold; Keys(); yield return 0.08f; }
    static IEnumerator TapMouse(bool left, bool right, float hold) { Mouse(left, right); yield return hold; Mouse(false, false); }
    static IEnumerator TapPad(GamepadButton b, float hold = 0.1f) { Pad(b); yield return hold; Pad(); yield return 0.08f; }
    static IEnumerator Wheel(float dir) { Mouse(false, false, dir * 120f); yield return 0.1f; Mouse(false, false); yield return 0.2f; }

    static int WeaponIndex(string name) => Array.FindIndex(PlayerCombat.Loadout, w => w.name == name);
    /// Wheel loadout weapons are equipped by index; loose pickup weapons (M249, M32 MGL) come in through the same path B / Circle uses.
    static void EquipByName(string name)
    {
        if (PlayerCombat.FindPickupSpec(name) != null) combat.PickUp(name);
        else combat.Equip(WeaponIndex(name), true);
    }

    static Combatant MakeDummy(string name, Vector3 pos, float hp = 100000f, Color? tint = null)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        var cap = go.AddComponent<CapsuleCollider>();
        cap.center = Vector3.up; cap.height = 2f; cap.radius = 0.32f;
        var c = go.AddComponent<Combatant>();
        c.health = c.maxHealth = hp;
        c.displayName = name.ToUpper();
        var vis = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        UnityEngine.Object.Destroy(vis.GetComponent<Collider>());
        vis.transform.SetParent(go.transform, false);
        vis.transform.localPosition = Vector3.up;
        vis.transform.localScale = new Vector3(0.62f, 1f, 0.62f);
        vis.GetComponent<Renderer>().material.color = tint ?? new Color(0.85f, 0.18f, 0.14f);
        m2Junk.Add(go);
        return c;
    }

    static void Cleanup()
    {
        foreach (var g in m2Junk) if (g != null) UnityEngine.Object.Destroy(g);
        m2Junk.Clear();
        m2Movers.Clear();
    }

    static void SetAmmo(int mag, int reserve)
    {
        var t = typeof(PlayerCombat);
        t.GetField("ammo", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(combat, mag);
        t.GetField("reserve", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(combat, reserve);
    }

    static void ShootAt(Combatant attacker, float damage)
    {
        Vector3 origin = attacker.transform.position + Vector3.up * 1.4f;
        Vector3 target = player.transform.position + Vector3.up * 1.2f;
        BallisticsHelper.FireBullet(origin, (target - origin).normalized, 80f, damage, 1f, ~0, attacker);
    }

    static float PlayerHealthLost(Combatant pc, float before) => before - pc.health;

    // =================================================================================================================
    static IEnumerator RunM2(Func<string, bool> want)
    {
        Log("\n================ MILESTONE 2 combat ================");
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        m2kb = InputSystem.AddDevice<Keyboard>("RigVerifyKeyboardM2");
        m2mouse = InputSystem.AddDevice<Mouse>("RigVerifyMouseM2");
        m2pad = InputSystem.AddDevice<Gamepad>("RigVerifyGamepadM2");
        void SelectTestDevices() { m2kb.MakeCurrent(); m2mouse.MakeCurrent(); m2pad.MakeCurrent(); }
        InputSystem.onAfterUpdate += SelectTestDevices;
        frameHook += MoveDummies;
        ReleaseAll();

        hub = player.GetComponent<RigCombat>();
        charAnim = player.GetComponentInChildren<TacticalCharacterAnimation>();
        Check("Player carries RigCombat, shield and lock-on", hub != null && hub.Shield != null && hub.LockOn != null, "hub=" + (hub != null));
        var pc = player.GetComponent<Combatant>();
        float savedHealth = pc.health, savedMax = pc.maxHealth;
        pc.maxHealth = pc.health = 1e7f;
        rig.useDebugInput = true; rig.debugAimWorldYawOverride = true; rig.debugWorldYaw = 0f;
        Drive(0f, false, false);
        rig.Upgrades.LockAll();
        foreach (var t in RigStripTarget.All) t.Rearm();
        Place(RigPos(2f), 0f);
        yield return 0.5f;
        if (!combat.IsArmed) combat.PickUp(0);
        yield return 0.4f;

        yield return OverviewShot("m2_combat_range_overview", new Vector3(112f, 7f, -28f), new Vector3(88f, 1.2f, -10f), 62f);
        if (want("M2U")) yield return M2_Upgrades(want);
        if (want("M2M")) yield return M2_Modes();
        if (want("M2S")) yield return M2_Slots();
        if (want("M2H")) yield return M2_Shield();
        if (want("M2L")) yield return M2_LockOnLead();
        if (want("M2T")) yield return M2_Strip();
        if (want("M2R")) yield return M2_RecoilBackflip();
        if (want("M2D")) yield return M2_Dodge();
        if (want("M3")) yield return M3_Animator();
        if (want("M4")) yield return M4_RenderBudget();

        // restore
        rig.Upgrades.LockAll();
        pc.maxHealth = savedMax; pc.health = Mathf.Min(savedHealth, savedMax);
        ReleaseAll();
        yield return 0.2f;
        frameHook -= MoveDummies;
        InputSystem.onAfterUpdate -= SelectTestDevices;
        InputSystem.RemoveDevice(m2kb); InputSystem.RemoveDevice(m2mouse); InputSystem.RemoveDevice(m2pad);
        Cleanup();
        foreach (var t in RigStripTarget.All) t.Rearm();
        Drive(0f, false, false);
    }

    static void MoveDummies()
    {
        if (m2Movers.Count == 0) return;
        float dt = Time.deltaTime;
        foreach (var kv in m2Movers)
            if (kv.Key != null) kv.Key.position += kv.Value * dt;
        Physics.SyncTransforms();
    }

    // =================================================================================================================
    // M2U  MSPRigUpgradeProfile
    // =================================================================================================================
    struct SpecRow { public MSPRigUpgrade flag; public string label; public Func<MSPRigUpgradeProfile, float> value; public float expected; }

    static IEnumerator M2_Upgrades(Func<string, bool> want)
    {
        Log("\n== M2U MSPRigUpgradeProfile on / off ==");
        var asset = Resources.Load<MSPRigUpgradeProfile>(MSPRigUpgradeProfile.ResourcePath);
        Check("Default profile asset in Assets/Resources, every upgrade locked", asset != null && asset.UnlockMask == MSPRigUpgrade.None, "mask=" + (asset != null ? asset.UnlockMask.ToString() : "missing"));
        var id = asset.ToRigMultipliers();
        bool neutral = Mathf.Approximately(id.topSpeed, 1f) && Mathf.Approximately(id.acceleration, 1f) && Mathf.Approximately(id.jump, 1f)
            && Mathf.Approximately(id.airDashDistance, 1f) && id.extraAirDashCount == 0 && Mathf.Approximately(id.glideDistance, 1f)
            && asset.DodgeWindowMultiplier == 1f && asset.BlockWindowMultiplier == 1f && asset.BlockCounterDamageMultiplier == 1f
            && asset.HijackStripSpeedMultiplier == 1f && asset.CombatForceMultiplier == 1f;
        Check("Locked profile reads as base values (identity)", neutral, "all multipliers 1, extra dashes 0");

        var rows = new[]
        {
            new SpecRow { flag = MSPRigUpgrade.HighOutputLegServos, label = "TopSpeedMultiplier", value = p => p.TopSpeedMultiplier, expected = 1.5f },
            new SpecRow { flag = MSPRigUpgrade.CapacitorLaunchBoosters, label = "AccelerationMultiplier", value = p => p.AccelerationMultiplier, expected = 4f },
            new SpecRow { flag = MSPRigUpgrade.HydraulicLaunchPistons, label = "JumpDistanceMultiplier", value = p => p.JumpDistanceMultiplier, expected = 1.25f },
            new SpecRow { flag = MSPRigUpgrade.VectorThrusterNozzles, label = "AirDashDistanceMultiplier", value = p => p.AirDashDistanceMultiplier, expected = 1.25f },
            new SpecRow { flag = MSPRigUpgrade.AuxiliaryThrusterCell, label = "ExtraAirDashCount", value = p => p.ExtraAirDashCount, expected = 1f },
            new SpecRow { flag = MSPRigUpgrade.DeployableAeroFoilWings, label = "GlideDistanceMultiplier", value = p => p.GlideDistanceMultiplier, expected = 1.25f },
            new SpecRow { flag = MSPRigUpgrade.PredictiveThreatLidar, label = "DodgeWindowMultiplier", value = p => p.DodgeWindowMultiplier, expected = 1.25f },
            new SpecRow { flag = MSPRigUpgrade.KineticRiotBuckler, label = "BlockWindowMultiplier", value = p => p.BlockWindowMultiplier, expected = 1.5f },
            new SpecRow { flag = MSPRigUpgrade.KineticRiotBuckler, label = "BlockCounterDamageMultiplier", value = p => p.BlockCounterDamageMultiplier, expected = 1.25f },
            new SpecRow { flag = MSPRigUpgrade.PneumaticBreachClamps, label = "HijackStripSpeedMultiplier", value = p => p.HijackStripSpeedMultiplier, expected = 1.75f },
            new SpecRow { flag = MSPRigUpgrade.ModularRigFirmware, label = "CombatForceMultiplier", value = p => p.CombatForceMultiplier, expected = 1.10f },
        };
        var clone = MSPRigUpgradeProfile.CreateRuntime();
        var failing = new List<string>();
        foreach (var r in rows)
        {
            clone.LockAll();
            float off = r.value(clone);
            clone.SetUnlocked(r.flag, true);
            float on = r.value(clone);
            float baseValue = r.label == "ExtraAirDashCount" ? 0f : 1f;
            if (Mathf.Abs(off - baseValue) > 1e-4f || Mathf.Abs(on - r.expected) > 1e-4f || clone.UnlockMask != r.flag) failing.Add(r.label + " off=" + off + " on=" + on);
            Log("  " + r.label.PadRight(30) + " locked " + F(off) + "  unlocked " + F(on) + "  (spec " + F(r.expected) + ")");
        }
        Check("Each upgrade toggles to its spec 1.2 value and back", failing.Count == 0, failing.Count == 0 ? "11 multipliers over 10 blueprints" : string.Join("; ", failing));
        clone.UnlockAll();
        var all = clone.ToRigMultipliers();
        Check("Unlock-all pushes the locomotion multipliers", Mathf.Abs(all.topSpeed - 1.5f) < 1e-4f && Mathf.Abs(all.acceleration - 4f) < 1e-4f && all.extraAirDashCount == 1
            && clone.AllUnlocked, "top " + F(all.topSpeed) + " accel " + F(all.acceleration) + " jump " + F(all.jump));
        Check("Runtime clone leaves the authored asset untouched", asset.UnlockMask == MSPRigUpgrade.None, "asset mask=" + asset.UnlockMask);

        // ---- live: F10 debug key through the real input path, measured on the course ----
        Place(RigPos(0f));
        yield return 0.5f;
        rig.Upgrades.LockAll();
        Check("Live rig starts at base values", Mathf.Abs(rig.MaxSprintSpeed - 18.5f) < 0.01f && rig.AirDashesAllowed == 2 && Mathf.Abs(rig.MaxJumpHeight - 28f) < 0.01f,
            "top " + F(rig.MaxSprintSpeed) + " m/s, dashes " + rig.AirDashesAllowed + ", max jump " + F(rig.MaxJumpHeight) + " m");
        yield return MeasureRun();
        float t90Off = runT90, vOff = runVmax, aOff = runAccel;
        yield return MeasureJump();
        float apexOff = jumpApex;
        Keys(Key.F10); yield return 0.12f; Keys(); yield return 0.2f;
        Check("F10 unlocks every upgrade", rig.Upgrades.AllUnlocked, "mask=" + rig.Upgrades.UnlockMask);
        Check("Live rig reads upgraded values", Mathf.Abs(rig.MaxSprintSpeed - 27.75f) < 0.01f && rig.AirDashesAllowed == 3 && Mathf.Abs(rig.MaxJumpHeight - 35f) < 0.01f,
            "top " + F(rig.MaxSprintSpeed) + " m/s, dashes " + rig.AirDashesAllowed + ", max jump " + F(rig.MaxJumpHeight) + " m");
        Shot("m2_upgrades_all_on");
        yield return MeasureRun();
        float t90On = runT90, vOn = runVmax, aOn = runAccel;
        yield return MeasureJump();
        float apexOn = jumpApex;
        Log("measured top speed " + F(vOff) + " -> " + F(vOn) + " m/s (" + F(vOn / vOff) + "x, expected 1.50x); time to 90% of top speed " + F(t90Off) + " -> " + F(t90On) + " s;" +
            " mean acceleration to 90% " + F(aOff) + " -> " + F(aOn) + " m/s^2 (" + F(aOn / Mathf.Max(0.01f, aOff)) + "x); full-charge apex " + F(apexOff) + " -> " + F(apexOn) + " m (" + F(apexOn / apexOff) + "x, expected 1.25x)");
        Check("Upgrades: top speed x1.5 measured", Mathf.Abs(vOn / vOff - 1.5f) < 0.04f && vOn > 27f, F(vOff) + " -> " + F(vOn) + " m/s");
        Check("Upgrades: acceleration x4 measured (time to 90% top speed)", aOn / aOff > 3.4f && aOn / aOff < 7.5f, F(aOff) + " -> " + F(aOn) + " m/s^2, " + F(t90Off) + " s -> " + F(t90On) + " s");
        Check("Upgrades: full-charge jump x1.25 measured", Mathf.Abs(apexOn / apexOff - 1.25f) < 0.06f, F(apexOff) + " -> " + F(apexOn) + " m");
        yield return DashSequence(3);   // Auxiliary Thruster Cell through the profile: three dashes per jump
        Keys(Key.F10); yield return 0.12f; Keys(); yield return 0.2f;
        Check("F10 again locks every upgrade", !rig.Upgrades.AnyUnlocked && Mathf.Abs(rig.MaxSprintSpeed - 18.5f) < 0.01f && rig.AirDashesAllowed == 2,
            "top " + F(rig.MaxSprintSpeed) + " m/s, dashes " + rig.AirDashesAllowed);
        Place(RigPos(0f));
        yield return 0.4f;
        if (!want("S3")) yield return DashSequence(2);   // base loadout is back to two (M1's own S3 covers it when the full suite runs)
    }

    static float runT90, runVmax, runAccel, jumpApex;

    static IEnumerator MeasureRun()
    {
        Place(RigPos(0f));
        Drive(0f, false, false);
        yield return 0.6f;
        float top = rig.MaxSprintSpeed;
        Drive(1f, true, false);
        float t0 = Time.time; runT90 = -1f; runVmax = 0f;
        while (Time.time - t0 < 2.0f)
        {
            float sp = rig.PlanarSpeed;
            runVmax = Mathf.Max(runVmax, sp);
            if (runT90 < 0f && sp >= 0.9f * top) runT90 = Time.time - t0;
            yield return null;
        }
        Drive(0f, false, false);
        runAccel = runT90 > 0f ? 0.9f * top / runT90 : 0f;
        Log("run: top " + F(runVmax) + " m/s, t90 " + F(runT90) + " s, mean accel " + F(runAccel) + " m/s^2");
        yield return 1.0f;
    }

    static IEnumerator MeasureJump()
    {
        Place(RigPos(14f));
        Drive(0f, false, false);
        yield return 0.6f;
        float floor = player.transform.position.y;
        int l0 = rig.LaunchCount;
        Drive(0f, false, true);
        yield return Until(() => rig.LaunchCount != l0, 3f);
        jumpApex = 0f;
        float deadline = Time.time + 12f;
        while (Time.time < deadline)
        {
            jumpApex = Mathf.Max(jumpApex, player.transform.position.y - floor);
            if (rig.VerticalVelocity < -1f) Drive(0f, false, false);
            if (Time.time > deadline - 11f && rig.Grounded && rig.State != RigState.ChargedJump) break;
            yield return null;
        }
        Drive(0f, false, false);
        Log("jump apex " + F(jumpApex) + " m (planned " + F(rig.MaxJumpHeight) + " m)");
        yield return 0.8f;
    }

    // =================================================================================================================
    // M2M  weapon mode state machine, X remap, mouse wheel, B pickup
    // =================================================================================================================
    static IEnumerator M2_Modes()
    {
        Log("\n== M2M WeaponModeState transitions ==");
        var log = new List<string>();
        Action<WeaponModeState, WeaponModeState, string> onMode = (a, b, why) => log.Add(a + ">" + b + " (" + why + ")");
        combat.ModeChanged += onMode;
        Place(new Vector3(100f, 0.05f, -26f), 0f);
        if (!combat.IsArmed) combat.PickUp(0);
        yield return 0.6f;
        var target = MakeDummy("Lock dummy", new Vector3(100f, 0f, -6f));

        Check("Mode starts as InfantryFirearm with the Firearm Override layer on", combat.Mode == WeaponModeState.InfantryFirearm && charAnim.FirearmOverrideWeight > 0.95f,
            combat.Mode + " override=" + F(charAnim.FirearmOverrideWeight));
        // Lock-on is part of the firearm override: aim (RMB) with a target in front.
        Mouse(false, true);
        yield return 0.45f;
        Check("Firearm mode: aim enables LT / L2 lock-on", hub.LockOn.Held && hub.LockOn.HasTarget && hub.LockOn.Target == target,
            "held=" + hub.LockOn.Held + " target=" + (hub.LockOn.HasTarget ? hub.LockOn.Target.displayName : "none"));
        Shot("m2_hud_firearm_lock_on");
        int shots = combat.ShotSequence;
        Mouse(true, true);
        yield return 0.25f;
        Mouse(false, false);
        Check("X / Square (LMB) is Fire in firearm mode", combat.ShotSequence > shots, "shots +" + (combat.ShotSequence - shots));

        yield return TapKey(Key.B);
        yield return 0.4f;
        Check("B drops to DualRigMelee, override layer off", combat.Mode == WeaponModeState.DualRigMelee && charAnim.FirearmOverrideWeight < 0.05f,
            combat.Mode + " override=" + F(charAnim.FirearmOverrideWeight));
        Mouse(false, true);
        yield return 0.3f;
        Check("Melee mode: lock-on disabled", !hub.LockOn.Held && !hub.LockOn.HasTarget, "held=" + hub.LockOn.Held);
        Mouse(false, false);
        yield return 2.2f;   // RMB is slot 2 in melee mode: let the charged slam it started finish
        shots = combat.ShotSequence;
        int started = combat.Melee.Started;
        yield return TapMouse(true, false, 0.06f);
        yield return 0.2f;
        Check("X / Square (LMB) is Rig slot 1 in melee mode: no shot, melee starts", combat.ShotSequence == shots && combat.Melee.Started == started + 1 && hub.LastAttackSlot == RigSlot.X,
            "shots +" + (combat.ShotSequence - shots) + ", melee +" + (combat.Melee.Started - started) + ", slot " + hub.LastAttackSlot);
        yield return 1.0f;

        yield return TapKey(Key.B);
        yield return 0.4f;
        Check("B draws the weapon again (InfantryFirearm)", combat.Mode == WeaponModeState.InfantryFirearm && combat.IsArmed, combat.Mode.ToString());

        // ---- gamepad: D-Pad Down drop, B / Circle draw, X / Square fire, X / Y slots ----
        yield return TapPad(GamepadButton.DpadDown);
        yield return 0.3f;
        Check("D-Pad Down reverts to DualRigMelee", combat.Mode == WeaponModeState.DualRigMelee, combat.Mode + " reason=" + combat.LastModeReason);
        yield return TapPad(GamepadButton.East);
        yield return 0.4f;
        Check("Circle / B draws a firearm", combat.Mode == WeaponModeState.InfantryFirearm, combat.Mode.ToString());
        shots = combat.ShotSequence;
        Pad(GamepadButton.West);
        yield return 0.3f;
        Pad();
        Check("Pad X / Square fires in firearm mode", combat.ShotSequence > shots, "shots +" + (combat.ShotSequence - shots));
        yield return TapPad(GamepadButton.East);
        yield return 0.4f;
        Check("Circle / B drops it", combat.Mode == WeaponModeState.DualRigMelee, combat.Mode.ToString() + " reason=" + combat.LastModeReason);
        started = combat.Melee.Started; shots = combat.ShotSequence;
        yield return TapPad(GamepadButton.West, 0.06f);
        yield return 0.25f;
        Check("Pad X / Square is slot 1 in melee mode", combat.Melee.Started == started + 1 && combat.ShotSequence == shots && hub.LastAttackSlot == RigSlot.X, "slot " + hub.LastAttackSlot);
        yield return 1.0f;
        yield return TapPad(GamepadButton.North, 0.06f);
        yield return 0.2f;
        Check("Pad Y / Triangle is slot 2 (hammer slam)", combat.Melee.Active && combat.Melee.Heavy && hub.LastAttackSlot == RigSlot.Y, "slot " + hub.LastAttackSlot);
        yield return 1.4f;

        // ---- mouse wheel switches weapons (also from melee mode) ----
        int index0 = combat.Index;
        yield return Wheel(1f);
        yield return 0.4f;
        Check("Mouse wheel switches weapon and arms from melee mode", combat.Index == (index0 + 1) % PlayerCombat.Loadout.Length && combat.Mode == WeaponModeState.InfantryFirearm,
            combat.HeldName + " mode " + combat.Mode);
        var rifleSpec = PlayerCombat.Loadout[WeaponIndex("AR_W")];
        var lmgSpec = PlayerCombat.FindPickupSpec("M249");
        var launcherSpec = PlayerCombat.Loadout[WeaponIndex("Launcher_G")];
        Check("Weapon spec: rifle ~850 RPM, LMG 750-1000, launcher ~30 RPM, up to 7 rockets",
            Mathf.Abs(rifleSpec.RoundsPerMinute - 850f) < 10f
            && lmgSpec != null && lmgSpec.RoundsPerMinute is >= 750f and <= 1000f
            && Mathf.Abs(launcherSpec.RoundsPerMinute - 30f) < 1f
            && launcherSpec.mag + launcherSpec.ReserveAmmo == 7,
            "AR_W " + F(rifleSpec.RoundsPerMinute) + " RPM, M249 pickup " + (lmgSpec != null ? F(lmgSpec.RoundsPerMinute) : "missing") +
            " RPM, Launcher_G " + F(launcherSpec.RoundsPerMinute) + " RPM, rockets " + (launcherSpec.mag + launcherSpec.ReserveAmmo));

        var gl = PlayerCombat.FindPickupSpec("M32 MGL");
        Check("Grenade launcher spec: 3 rounds/s, 6-round drum, 25 in reserve, ~250 ft/s (76 m/s) flat, impact detonation",
            gl != null && Mathf.Abs(gl.RoundsPerMinute - 180f) < 1f && gl.mag == 6 && gl.ReserveAmmo == 25 && Mathf.Abs(gl.projectileSpeed - 76.2f) < 0.5f
            && gl.projectileGravity == 0f && gl.kind == PlayerWeaponKind.Rocket && gl.grenadeLauncher && !gl.heavyLauncher,
            gl == null ? "missing" : F(gl.RoundsPerMinute / 60f) + " rounds/s, drum " + gl.mag + " + " + gl.ReserveAmmo + ", " + F(gl.projectileSpeed) + " m/s (" + F(gl.projectileSpeed * 3.28084f) + " ft/s), gravity " + gl.projectileGravity);

        // ---- reverting at 0 ammo ----
        combat.Equip(WeaponIndex("Pistol_R"), true);
        yield return 0.5f;
        SetAmmo(3, 0);
        int drops = combat.AmmoDepletedDrops;
        for (int i = 0; i < 6 && combat.Mode != WeaponModeState.DualRigMelee; i++) { yield return TapMouse(true, false, 0.06f); yield return 0.25f; }
        Check("Weapon drops to DualRigMelee when ammunition reaches zero", combat.Mode == WeaponModeState.DualRigMelee && combat.AmmoDepletedDrops == drops + 1 && combat.LastModeReason == "ammo depleted",
            combat.Mode + " reason=" + combat.LastModeReason);
        yield return 0.5f;

        // ---- B pickup must not break wheel switching ----
        var pickup = RigStripTarget.All.Find(t => t.displayName == "AR_X");
        Check("Test arena has the AR_X pickup prop", pickup != null, pickup != null ? pickup.Point.ToString() : "missing");
        if (pickup != null)
        {
            Place(pickup.Point + new Vector3(1.9f, 0.05f, 0f), 270f);
            yield return 0.6f;
            Check("Prompt targets the pickup", hub.NearbyInteractable == pickup, hub.NearbyInteractable != null ? hub.NearbyInteractable.displayName : "none");
            Shot("m2_pickup_prompt");
            yield return TapKey(Key.B);
            yield return 0.5f;
            Check("B picks the weapon up into InfantryFirearm", combat.Mode == WeaponModeState.InfantryFirearm && combat.Current.name == "AR_X" && !pickup.Available && hub.PickupsTaken == 1,
                combat.HeldName + " mode " + combat.Mode + " pickups " + hub.PickupsTaken);
            int after = combat.Index;
            yield return Wheel(1f);
            yield return 0.4f;
            bool wheelUp = combat.Index == (after + 1) % PlayerCombat.Loadout.Length;
            yield return Wheel(-1f);
            yield return 0.4f;
            Check("Mouse wheel still switches weapons after a B pickup", wheelUp && combat.Index == after && combat.Mode == WeaponModeState.InfantryFirearm,
                "AR_X -> " + PlayerCombat.Loadout[(after + 1) % PlayerCombat.Loadout.Length].name + " -> " + combat.HeldName);
            yield return TapKey(Key.B);
            yield return 0.3f;
        }

        // ---- loose grenade launcher pickup: live fire cadence ----
        var glPickup = RigStripTarget.All.Find(t => t.displayName == "M32 MGL");
        Check("Test arena has the M32 grenade launcher pickup prop", glPickup != null, glPickup != null ? glPickup.Point.ToString() : "missing");
        if (glPickup != null)
        {
            Place(glPickup.Point + new Vector3(1.9f, 0.05f, 0f), 270f);
            yield return 0.6f;
            yield return TapKey(Key.B);
            yield return 0.5f;
            Check("B picks up the M32 into InfantryFirearm with a full drum", combat.Mode == WeaponModeState.InfantryFirearm && combat.Current.name == "M32 MGL" && combat.Ammo == 6 && combat.Reserve == 25,
                combat.HeldName + " mode " + combat.Mode + " ammo " + combat.Ammo + "+" + combat.Reserve);
            Place(glPickup.Point + new Vector3(9f, 0.05f, 0f), 270f);
            yield return 0.4f;
            SetCameraYaw(270f);
            int shots0 = combat.ShotSequence, launched0 = PlayerCombatProjectile.TotalLaunched;
            Mouse(true, false);
            yield return 1.0f;
            Mouse(false, false);
            int fired = combat.ShotSequence - shots0;
            Check("M32 fires about 3 rounds per second while the trigger is held", fired >= 3 && fired <= 4 && PlayerCombatProjectile.TotalLaunched - launched0 == fired,
                fired + " rounds in 1.0 s, projectiles +" + (PlayerCombatProjectile.TotalLaunched - launched0));
            yield return 1.2f;
            yield return TapKey(Key.B);
            yield return 0.3f;
            foreach (var t in RigStripTarget.All) t.Rearm();
        }

        // ---- loose machine gun pickup (outside the exact Bravo wheel loadout) ----
        var lmgPickup = RigStripTarget.All.Find(t => t.displayName == "M249");
        Check("Test arena has the M249 machine gun pickup prop", lmgPickup != null, lmgPickup != null ? lmgPickup.Point.ToString() : "missing");
        if (lmgPickup != null)
        {
            Place(lmgPickup.Point + new Vector3(1.9f, 0.05f, 0f), 270f);
            yield return 0.6f;
            yield return TapKey(Key.B);
            yield return 0.5f;
            Check("B picks up the loose M249 into InfantryFirearm (not HeavyTurret)",
                combat.Mode == WeaponModeState.InfantryFirearm && combat.Current.name == "M249" && !lmgPickup.Available && combat.Ammo == 100 && combat.Reserve == 300,
                combat.HeldName + " mode " + combat.Mode + " ammo " + combat.Ammo + "+" + combat.Reserve);
            yield return Wheel(1f);
            yield return 0.4f;
            Check("Mouse wheel replaces the M249 with a wheel weapon", combat.Mode == WeaponModeState.InfantryFirearm && combat.Current.name != "M249",
                combat.HeldName + " mode " + combat.Mode);
            yield return TapKey(Key.B);
            yield return 0.3f;
        }
        Log("mode log: " + string.Join(" | ", log));
        combat.ModeChanged -= onMode;
        Check("Mode events fired for every transition", log.Count >= 9, log.Count + " transitions");
        UnityEngine.Object.Destroy(target.gameObject);
        yield return 0.2f;
    }

    // =================================================================================================================
    // M2S  melee slots: tap = light, hold = charged heavy, Power Wheel
    // =================================================================================================================
    static IEnumerator M2_Slots()
    {
        Log("\n== M2S dual-slot melee ==");
        Place(new Vector3(100f, 0.05f, -26f), 0f);
        if (combat.IsArmed) { yield return TapKey(Key.B); yield return 0.4f; }
        yield return 0.4f;
        Check("Slots default to Kinetic Blades (X) and Pneumatic Hammer (Y)", hub.SlotModule(RigSlot.X).name == "Kinetic Blades" && hub.SlotModule(RigSlot.Y).name == "Pneumatic Hammer",
            hub.SlotModule(RigSlot.X).name + " / " + hub.SlotModule(RigSlot.Y).name);
        var dummy = MakeDummy("Strike dummy", new Vector3(100f, 0f, -24.3f));
        Shot("m2_hud_melee_mode");

        float hp = dummy.health;
        yield return TapMouse(true, false, 0.06f);
        yield return 0.15f;
        Check("Slot X tap = light attack", !hub.LastAttackHeavy && hub.LastAttackSlot == RigSlot.X && hub.LastAttackStarted && hub.LastAttackModule.name == "Kinetic Blades",
            "heavy=" + hub.LastAttackHeavy + " module=" + hub.LastAttackModule.name);
        yield return 0.8f;
        float lightDamage = hp - dummy.health;
        float lightPower = combat.Melee.LastStrikePower;
        Check("Light strike lands at base power", Mathf.Abs(lightPower - 240f) < 0.5f && lightDamage > 50f, "power " + F(lightPower) + " damage " + F(lightDamage));
        yield return 0.8f;

        hp = dummy.health;
        Mouse(true, false);
        yield return 0.55f;
        float chargeMid = hub.SlotCharge01(RigSlot.X);
        bool charging = hub.SlotCharging(RigSlot.X);
        Shot("m2_slot_charge");
        yield return 0.2f;
        Mouse(false, false);
        yield return 0.15f;
        Check("Slot X hold = charged heavy (charge rises while held)", charging && chargeMid > 0.2f && hub.LastAttackHeavy && hub.LastAttackCharge > chargeMid,
            "charge at 0.55 s " + F(chargeMid) + ", released at " + F(hub.LastAttackCharge) + " heavy=" + hub.LastAttackHeavy);
        yield return 1.0f;
        float heavyDamage = hp - dummy.health;
        float expectedHeavy = 240f * 2.4f * Mathf.Lerp(0.75f, 1f, hub.LastAttackCharge);
        Check("Heavy strike power follows module x charge", Mathf.Abs(combat.Melee.LastStrikePower - expectedHeavy) < 3f && heavyDamage > lightDamage * 1.5f,
            "power " + F(combat.Melee.LastStrikePower) + " (expected " + F(expectedHeavy) + "), damage " + F(heavyDamage) + " vs light " + F(lightDamage));
        yield return 0.8f;

        hp = dummy.health;
        yield return TapMouse(false, true, 0.06f);
        yield return 0.15f;
        Check("Slot Y tap = light hammer slam", !hub.LastAttackHeavy && hub.LastAttackSlot == RigSlot.Y && combat.Melee.Heavy && hub.LastAttackModule.name == "Pneumatic Hammer",
            "module=" + hub.LastAttackModule.name + " slam clip=" + combat.Melee.Heavy);
        yield return 1.4f;
        float slamLight = hp - dummy.health;
        float slamLightPower = combat.Melee.LastStrikePower;
        hp = dummy.health;
        Mouse(false, true);
        yield return 0.8f;
        Mouse(false, false);
        yield return 0.15f;
        Check("Slot Y hold = charged heavy slam", hub.LastAttackHeavy && hub.LastAttackSlot == RigSlot.Y && hub.LastAttackCharge > 0.4f, "charge " + F(hub.LastAttackCharge));
        yield return 1.5f;
        float slamHeavy = hp - dummy.health;
        Check("Charged slam outhits the light slam", combat.Melee.LastStrikePower > slamLightPower * 1.3f && slamHeavy > slamLight,
            "power " + F(slamLightPower) + " -> " + F(combat.Melee.LastStrikePower) + ", damage " + F(slamLight) + " -> " + F(slamHeavy));

        // ---- CombatForce (Modular Rig Firmware): +10% reach and damage ----
        rig.Upgrades.SetUnlocked(MSPRigUpgrade.ModularRigFirmware, true);
        yield return TapMouse(true, false, 0.06f);
        yield return 0.9f;
        float forcePower = combat.Melee.LastStrikePower, forceRadius = combat.Melee.LastStrikeRadius;
        rig.Upgrades.SetUnlocked(MSPRigUpgrade.ModularRigFirmware, false);
        Check("CombatForce +10% on melee damage and reach", Mathf.Abs(forcePower - 264f) < 0.5f && Mathf.Abs(forceRadius - 4.4f) < 0.02f, "power " + F(forcePower) + " (base 240), radius " + F(forceRadius) + " (base 4.00)");
        yield return 0.8f;

        // ---- Power Wheel: Tab opens it, arrows hover, LMB / RMB assign X / Y ----
        int started = combat.Melee.Started;
        Keys(Key.Tab);
        yield return 0.2f;
        Check("Tab opens the Power Wheel", hub.WheelOpen, "open=" + hub.WheelOpen);
        Keys(Key.Tab, Key.RightArrow);
        yield return 0.1f;
        Keys(Key.Tab);
        yield return 0.1f;
        Shot("m2_power_wheel");
        Mouse(true, false);
        yield return 0.12f;
        Mouse(false, false);
        yield return 0.1f;
        Check("Wheel assigns the hovered module to X (and swaps Y)", hub.SlotModule(RigSlot.X).name == "Pneumatic Hammer" && hub.SlotModule(RigSlot.Y).name == "Kinetic Blades",
            hub.SlotModule(RigSlot.X).name + " / " + hub.SlotModule(RigSlot.Y).name);
        Keys(Key.Tab, Key.RightArrow);
        yield return 0.1f;
        Keys(Key.Tab);
        yield return 0.1f;
        Mouse(false, true);
        yield return 0.12f;
        Mouse(false, false);
        yield return 0.1f;
        Check("Wheel assigns the stub tether module to Y", hub.SlotModule(RigSlot.Y).name.StartsWith("Grapple Tether") && hub.SlotModule(RigSlot.X).name == "Pneumatic Hammer",
            hub.SlotModule(RigSlot.X).name + " / " + hub.SlotModule(RigSlot.Y).name);
        Check("Wheel clicks do not attack", combat.Melee.Started == started && hub.WheelOpen, "melee +" + (combat.Melee.Started - started));
        Keys();
        yield return 0.2f;
        Check("Releasing Tab closes the wheel", !hub.WheelOpen, "open=" + hub.WheelOpen);
        yield return TapMouse(true, false, 0.06f);
        yield return 0.15f;
        Check("Reassigned slot X now plays the hammer", combat.Melee.Heavy && hub.LastAttackModule.name == "Pneumatic Hammer", hub.LastAttackModule.name);
        yield return 1.4f;
        yield return TapMouse(false, true, 0.06f);
        yield return 0.9f;
        Check("Reassigned slot Y uses the tether's longer reach", Mathf.Abs(combat.Melee.LastStrikeRadius - 4f * 1.7f) < 0.05f && Mathf.Abs(combat.Melee.LastStrikePower - 240f * 0.8f) < 0.5f,
            "radius " + F(combat.Melee.LastStrikeRadius) + " power " + F(combat.Melee.LastStrikePower));
        hub.AssignSlot(RigSlot.X, 0); hub.AssignSlot(RigSlot.Y, 1);
        UnityEngine.Object.Destroy(dummy.gameObject);
        yield return 0.6f;
    }

    // =================================================================================================================
    // M2H  Kinetic Shield
    // =================================================================================================================
    static IEnumerator M2_Shield()
    {
        Log("\n== M2H Kinetic Shield ==");
        var pc = player.GetComponent<Combatant>();
        Place(new Vector3(100f, 0.05f, -28f), 0f);
        if (combat.IsArmed) { yield return TapKey(Key.B); yield return 0.4f; }
        rig.Upgrades.LockAll();
        yield return 0.4f;
        var attacker = MakeDummy("Attacker", new Vector3(100f, 0f, -20f), 100000f, new Color(0.9f, 0.5f, 0.1f));

        // control: no shield, the same hit hurts
        float h0 = pc.health;
        pc.TakeDamage(25f, attacker, Vector3.zero, Vector3.back);
        Check("Control: an unshielded frontal hit does damage", PlayerHealthLost(pc, h0) > 20f, "lost " + F(PlayerHealthLost(pc, h0)));

        // ---- movement lock ----
        Drive(1f, true, false);
        yield return 0.5f;
        Vector3 p0 = player.transform.position;
        float speedBefore = rig.PlanarSpeed;
        Keys(Key.G);
        yield return 0.25f;
        Vector3 pLock = player.transform.position;
        yield return 1.0f;
        float moved = Vector3.Distance(player.transform.position, pLock);
        int started = combat.Melee.Started;
        yield return TapMouse(true, false, 0.06f);
        Check("Shield locks movement in place (stick + sprint held)", hub.Shield.Active && hub.MovementLocked && moved < 0.05f && rig.PlanarSpeed < 0.1f && speedBefore > 10f && combat.Melee.Started == started,
            "was " + F(speedBefore) + " m/s, moved " + F(moved) + " m over 1 s, speed " + F(rig.PlanarSpeed) + ", melee blocked=" + (combat.Melee.Started == started));
        Shot("m2_shield_raised");
        Keys();
        yield return 0.5f;
        float after = Vector3.Distance(player.transform.position, pLock);
        Check("Releasing the shield restores movement", !hub.Shield.Active && after > 1.5f, "moved " + F(after) + " m in 0.5 s");
        Drive(0f, false, false);
        Place(new Vector3(100f, 0.05f, -28f), 0f);
        yield return 0.6f;

        // ---- deflect a rocket ----
        UnityEngine.Object.Destroy(attacker.gameObject);   // keep the rocket's flight path clear
        yield return null;
        var rpg = PlayerCombat.Loadout[WeaponIndex("Launcher_G")];
        Combatant shooter = MakeDummy("Rocket gunner", new Vector3(100f, 0f, -6f), 100000f, new Color(0.9f, 0.2f, 0.9f));
        Vector3 muzzle = shooter.transform.position + new Vector3(0f, 1.4f, -0.6f);
        Vector3 aimAt = player.transform.position + Vector3.up * 1.1f;
        // 1) unshielded rocket hurts
        h0 = pc.health;
        var control = PlayerCombatProjectile.Launch(rpg, muzzle, (aimAt - muzzle).normalized, shooter, ~0);
        yield return Until(() => control == null || control.Detonated, 2.5f);
        yield return 0.2f;
        Check("Control: an unshielded rocket hurts", PlayerHealthLost(pc, h0) > 50f, "lost " + F(PlayerHealthLost(pc, h0)) + ", detonated at " + PlayerCombatProjectile.LastDetonationPoint);
        yield return 0.6f;
        // 2) shielded rocket is deflected back
        Place(new Vector3(100f, 0.05f, -28f), 0f);
        yield return 0.3f;
        Keys(Key.G);
        yield return 0.7f;   // past the parry window: a plain deflect
        h0 = pc.health;
        float s0 = shooter.health;
        var rocket = PlayerCombatProjectile.Launch(rpg, muzzle, (aimAt - muzzle).normalized, shooter, ~0);
        yield return Until(() => rocket == null || rocket.DeflectCount > 0 || rocket.Detonated, 1.5f);
        bool deflected = rocket != null && rocket.Deflected;
        Vector3 back = deflected ? rocket.Velocity.normalized : Vector3.zero;
        Vector3 toShooter = (shooter.AimPoint.position - player.transform.position).normalized;
        bool owned = deflected && rocket.Shooter == pc;
        float aimDot = Vector3.Dot(back, toShooter);
        Shot("m2_shield_deflect");
        yield return Until(() => rocket == null || rocket.Detonated, 2.5f);
        yield return 0.3f;
        Check("Shield deflects the rocket back at its shooter", deflected && owned && aimDot > 0.9f && PlayerHealthLost(pc, h0) < 0.01f && shooter.health < s0,
            "deflected=" + deflected + " owner=player " + owned + " heading dot " + F(aimDot) + ", player lost " + F(PlayerHealthLost(pc, h0)) + ", shooter lost " + F(s0 - shooter.health));
        Keys();
        yield return 0.5f;

        // ---- timed parry + counter, base then Shields Up ----
        UnityEngine.Object.Destroy(shooter.gameObject);
        attacker = MakeDummy("Attacker", new Vector3(100f, 0f, -20f), 100000f, new Color(0.9f, 0.5f, 0.1f));
        Place(new Vector3(100f, 0.05f, -28f), 0f);
        foreach (bool upgraded in new[] { false, true })
        {
            rig.Upgrades.SetUnlocked(MSPRigUpgrade.KineticRiotBuckler, upgraded);
            yield return 0.4f;
            float window = hub.Shield.ParryWindow, counter = hub.Shield.CounterDamage;
            // early hit: inside the window at both settings
            float a0 = attacker.health; h0 = pc.health;
            Keys(Key.G);
            yield return Until(() => hub.Shield.Active && hub.Shield.RaisedFor >= 0.10f, 1f);
            float early = hub.Shield.RaisedFor;
            ShootAt(attacker, 25f);
            bool parried = hub.Shield.LastBlockWasParry;
            float counterDealt = a0 - attacker.health;
            if (upgraded) Shot("m2_shield_parry");
            Check("Shield " + (upgraded ? "+ Shields Up" : "base") + ": hit at " + F(early) + " s is parried, counter damage " + F(counter),
                parried && PlayerHealthLost(pc, h0) < 0.01f && Mathf.Abs(counterDealt - (upgraded ? 50f : 40f)) < 0.5f,
                "window " + F(window) + " s, counter dealt " + F(counterDealt) + ", player lost " + F(PlayerHealthLost(pc, h0)));
            // late hit: past the base window, inside the extended one
            yield return Until(() => hub.Shield.RaisedFor >= 0.38f, 1f);
            float late = hub.Shield.RaisedFor;
            a0 = attacker.health; h0 = pc.health;
            int blocks = hub.Shield.Blocks;
            ShootAt(attacker, 25f);
            bool lateParry = hub.Shield.LastBlockWasParry;
            float lateCounter = a0 - attacker.health;
            Check("Shield " + (upgraded ? "+ Shields Up" : "base") + ": hit at " + F(late) + " s is " + (upgraded ? "still a parry (+50% window)" : "only a block (window " + F(window) + " s)"),
                hub.Shield.Blocks == blocks + 1 && PlayerHealthLost(pc, h0) < 0.01f && (upgraded ? lateParry && Mathf.Abs(lateCounter - 50f) < 0.5f : !lateParry && lateCounter < 0.01f),
                "parry=" + lateParry + " counter " + F(lateCounter) + " player lost " + F(PlayerHealthLost(pc, h0)));
            Keys();
            yield return 0.5f;
        }
        rig.Upgrades.LockAll();

        // ---- exposed from behind ----
        attacker.transform.position = new Vector3(100f, 0f, -36f);
        Keys(Key.G);
        yield return 0.6f;
        h0 = pc.health;
        ShootAt(attacker, 25f);
        Check("Shield does not cover the back", PlayerHealthLost(pc, h0) > 20f, "lost " + F(PlayerHealthLost(pc, h0)));
        Keys();
        yield return 0.4f;
        UnityEngine.Object.Destroy(attacker.gameObject);
    }

    // =================================================================================================================
    // M2L  lock-on automatic lead
    // =================================================================================================================
    static IEnumerator M2_LockOnLead()
    {
        Log("\n== M2L lock-on projectile lead ==");
        yield return LeadTrial("Launcher_G", new Vector3(84f, 0f, 14f), new Vector3(6f, 0f, 0f), "rocket");
        yield return LeadTrial("Frag", new Vector3(92f, 0f, -16.5f), new Vector3(3f, 0f, 0f), "grenade");
        yield return LeadTrial("M32 MGL", new Vector3(84f, 0f, 14f), new Vector3(6f, 0f, 0f), "grenade launcher");
    }

    static IEnumerator LeadTrial(string weaponName, Vector3 start, Vector3 velocity, string tag)
    {
        Place(new Vector3(100f, 0.05f, -30f), 0f);
        yield return 0.4f;
        EquipByName(weaponName);
        yield return 0.5f;
        var errors = new Dictionary<bool, float>();
        var closest = new Dictionary<bool, float>();
        var flight = new Dictionary<bool, float>();
        foreach (bool lead in new[] { false, true })
        {
            EquipByName(weaponName);   // fresh load for each shot (the launcher holds one round)
            hub.LockOn.leadProjectiles = lead;
            var target = MakeDummy("Moving target", start, 100000f, new Color(0.95f, 0.2f, 0.2f));
            m2Movers.Clear();
            m2Movers.Add(new KeyValuePair<Transform, Vector3>(target.transform, velocity));
            Vector3 to = start - player.transform.position;
            SetCameraYaw(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            Mouse(false, true);   // LT / L2: aim + lock-on
            yield return Until(() => hub.LockOn.HasTarget && hub.LockOn.Target == target && (hub.LockOn.TargetVelocity - velocity).magnitude < 0.25f, 3f);
            yield return 0.15f;
            Check(tag + ": locked on and tracking target velocity" + (lead ? " (lead on)" : " (lead off)"), hub.LockOn.HasTarget && hub.LockOn.Target == target,
                "estimated " + hub.LockOn.TargetVelocity + " vs actual " + velocity);
            if (lead) Shot("m2_lock_on_lead");
            float minDist = float.MaxValue;
            int det0 = PlayerCombatProjectile.TotalDetonated;
            int launched = PlayerCombatProjectile.TotalLaunched;
            Mouse(true, true);
            yield return 0.1f;
            Mouse(false, true);
            float t0 = Time.time;
            float impactError = -1f;
            Vector3 interceptPlanned = hub.LockOn.LastSolution.intercept;
            float flightPlanned = hub.LockOn.LastSolution.flightTime;
            bool detonated = false;
            while (Time.time - t0 < 4f)
            {
                foreach (var p in PlayerCombatProjectile.Active)
                    if (p != null) minDist = Mathf.Min(minDist, Vector3.Distance(p.transform.position, target.AimPoint.position));
                if (PlayerCombatProjectile.TotalDetonated > det0 && !detonated)
                {
                    detonated = true;
                    impactError = Vector3.Distance(PlayerCombatProjectile.LastDetonationPoint, target.AimPoint.position);
                    break;
                }
                yield return null;
            }
            bool fired = PlayerCombatProjectile.TotalLaunched > launched;
            errors[lead] = impactError;
            closest[lead] = minDist;
            flight[lead] = flightPlanned;
            Log(tag + " lead=" + lead + ": fired=" + fired + " planned flight " + F(flightPlanned) + " s, planned intercept " + interceptPlanned + ", closest approach " + F(minDist) + " m, detonation error " + F(impactError) + " m, target damage " + F(100000f - target.health));
            Mouse(false, false);
            m2Movers.Clear();
            UnityEngine.Object.Destroy(target.gameObject);
            foreach (var p in new List<PlayerCombatProjectile>(PlayerCombatProjectile.Active)) if (p != null) UnityEngine.Object.Destroy(p.gameObject);
            yield return 1.5f;
        }
        hub.LockOn.leadProjectiles = true;
        float speed = velocity.magnitude;
        float expectedMiss = speed * flight[true];
        Check(tag + ": automatic lead lands within 1.5 m of a moving target", closest[true] < 1.5f,
            "closest approach with lead " + F(closest[true]) + " m" + (tag == "rocket" ? ", detonation error " + F(errors[true]) + " m" : " (grenades bounce and fuse, so only the closest approach is meaningful)"));
        Check(tag + ": without lead the same shot misses", closest[false] > 3f && closest[false] > closest[true] * 3f,
            "closest approach without lead " + F(closest[false]) + " m (target moved ~" + F(expectedMiss) + " m during flight)");
        Log("lead error summary [" + tag + "]: aimed at current position -> miss " + F(closest[false]) + " m; with automatic lead -> miss " + F(closest[true]) + " m");
    }

    // =================================================================================================================
    // M2T  B / Circle timed strip with and without Submission Specialist
    // =================================================================================================================
    static IEnumerator M2_Strip()
    {
        Log("\n== M2T turret / vehicle strip ==");
        foreach (var t in RigStripTarget.All) t.Rearm();
        rig.Upgrades.LockAll();
        if (combat.IsArmed) { yield return TapKey(Key.B); yield return 0.4f; }
        var apc = RigStripTarget.All.Find(t => t.displayName == "APC TOW");
        var gatling = RigStripTarget.All.Find(t => t.displayName == "Tank Gatling");
        Check("Test arena has the four vehicle weapon props", RigStripTarget.All.FindAll(t => t.kind == RigStripTarget.TargetKind.Turret).Count == 4 && apc != null && gatling != null,
            RigStripTarget.All.Count + " interactables");
        if (apc == null || gatling == null) yield break;

        var results = new Dictionary<string, float>();
        foreach (var run in new[] { (apc, false), (gatling, true) })
        {
            var prop = run.Item1;
            bool upgraded = run.Item2;
            rig.Upgrades.SetUnlocked(MSPRigUpgrade.PneumaticBreachClamps, upgraded);
            Place(prop.Point + new Vector3(0.4f, 0.05f, 0f), 270f);
            yield return 0.6f;
            Check("Prompt targets " + prop.displayName, hub.NearbyInteractable == prop, hub.NearbyInteractable != null ? hub.NearbyInteractable.displayName : "none");
            Drive(1f, true, false);   // stick forward: the strip clamp must hold the Rig in place
            Vector3 p0 = player.transform.position;
            Keys(Key.B);
            yield return null;
            Keys();
            float tPress = Time.time;
            yield return null;
            bool started = hub.Stripping;
            float planned = hub.StripDuration;
            yield return 0.9f;
            Shot("m2_strip_progress_" + (upgraded ? "upgraded" : "base"));
            float lockedMove = Vector3.Distance(player.transform.position, p0);
            yield return Until(() => combat.Mode == WeaponModeState.HeavyTurret, 6f);
            float elapsed = Time.time - tPress;
            Drive(0f, false, false);
            float expected = 3f / (upgraded ? 1.75f : 1f);
            results[upgraded ? "up" : "base"] = elapsed;
            Check("Strip " + prop.displayName + (upgraded ? " with Submission Specialist" : " at base speed") + " takes " + F(expected) + " s",
                started && combat.Mode == WeaponModeState.HeavyTurret && Mathf.Abs(elapsed - expected) < 0.08f && Mathf.Abs(planned - expected) < 0.01f && lockedMove < 0.1f,
                "planned " + F(planned) + " s, measured " + F(elapsed) + " s, moved " + F(lockedMove) + " m while stripping");
            Check("Stripped weapon becomes the HeavyTurret weapon", combat.Current.name == prop.displayName && !prop.Available && combat.TotalAmmo > 0,
                combat.HeldName + " ammo " + combat.Ammo + " + " + combat.Reserve);
            yield return 0.4f;
            int shots = combat.ShotSequence, launched = PlayerCombatProjectile.TotalLaunched;
            Mouse(true, false);
            yield return 0.55f;
            Mouse(false, false);
            Shot("m2_heavy_turret_" + prop.displayName.Replace(' ', '_').ToLower());
            Check(prop.displayName + " fires on X / Square", combat.ShotSequence > shots, "shots +" + (combat.ShotSequence - shots) + ", projectiles +" + (PlayerCombatProjectile.TotalLaunched - launched));
            if (upgraded)
                Log("Tank Gatling rate: " + F((combat.ShotSequence - shots) / 0.55f * 60f) + " RPM measured over 0.55 s (spec value " + F(combat.Current.RoundsPerMinute) + ")");
            yield return 0.5f;
            if (!upgraded)
            {
                yield return TapKey(Key.B);
                yield return 0.4f;
                Check("B drops the stripped weapon back to DualRigMelee", combat.Mode == WeaponModeState.DualRigMelee, combat.Mode + " reason=" + combat.LastModeReason);
            }
            else
            {
                SetAmmo(2, 0);
                Mouse(true, false);
                yield return Until(() => combat.Mode == WeaponModeState.DualRigMelee, 2f);
                Mouse(false, false);
                Check("HeavyTurret reverts to DualRigMelee at 0 ammo", combat.Mode == WeaponModeState.DualRigMelee && combat.LastModeReason == "ammo depleted", combat.Mode + " reason=" + combat.LastModeReason);
            }
            yield return 0.4f;
        }
        Log("strip timing: base " + F(results["base"]) + " s, Submission Specialist " + F(results["up"]) + " s (ratio " + F(results["base"] / results["up"]) + "x, expected 1.75x)");
        Check("Submission Specialist strips 75% faster", Mathf.Abs(results["base"] / results["up"] - 1.75f) < 0.1f, F(results["base"]) + " s -> " + F(results["up"]) + " s");
        rig.Upgrades.LockAll();

        // cancel and wheel behaviour
        foreach (var t in RigStripTarget.All) t.Rearm();
        var pod = RigStripTarget.All.Find(t => t.displayName == "Heli Rocket Pod");
        Place(pod.Point + new Vector3(0.4f, 0.05f, 0f), 270f);
        yield return 0.5f;
        yield return TapKey(Key.B);
        yield return 0.8f;
        bool mid = hub.Stripping;
        yield return TapKey(Key.B);
        yield return 0.2f;
        Check("B mid-strip cancels it", mid && !hub.Stripping && combat.Mode == WeaponModeState.DualRigMelee && pod.Available, "stripping=" + hub.Stripping);
        yield return TapKey(Key.B);
        yield return Until(() => combat.Mode == WeaponModeState.HeavyTurret, 5f);
        yield return 0.5f;
        int idx = combat.Index;
        yield return Wheel(1f);
        yield return 0.4f;
        Check("Mouse wheel while holding a turret weapon switches to the loadout", combat.Mode == WeaponModeState.InfantryFirearm && combat.Index == (idx + 1) % PlayerCombat.Loadout.Length,
            combat.HeldName + " mode " + combat.Mode);
        yield return TapKey(Key.B);
        yield return 0.4f;
        foreach (var t in RigStripTarget.All) t.Rearm();
    }

    // =================================================================================================================
    // M2R  airborne launcher recoil backflip
    // =================================================================================================================
    static IEnumerator M2_RecoilBackflip()
    {
        Log("\n== M2R recoil backflip ==");
        var animator = player.GetComponentInChildren<Animator>();
        Check("Animator has the RecoilFlip / RecoilBackflip parameters", Array.Exists(animator.parameters, p => p.name == "RecoilFlip") && Array.Exists(animator.parameters, p => p.name == "RecoilBackflip"), "controller parameters");
        float[] planarAt = new float[2];
        foreach (bool fire in new[] { false, true })
        {
            if (combat.Mode != WeaponModeState.DualRigMelee && combat.IsArmed) { yield return TapKey(Key.B); yield return 0.4f; }
            combat.Equip(WeaponIndex("Launcher_G"), true);
            Place(RigPos(0f), 0f);
            Drive(0f, false, false);
            yield return 0.6f;
            Drive(1f, true, false);
            yield return 1.6f;
            Drive(1f, true, true);
            int l0 = rig.LaunchCount;
            yield return Until(() => rig.LaunchCount != l0, 3f);
            Drive(1f, true, false);
            yield return Until(() => !rig.Grounded && player.transform.position.y > 5f, 3f);
            yield return 0.15f;
            float before = rig.PlanarSpeed;
            float yBefore = player.transform.position.y;
            Vector3 fwd = player.transform.forward;
            int flips = rig.RecoilFlips;
            int dashes = rig.AirDashesUsed;
            if (fire)
            {
                Mouse(true, false);
                yield return 0.12f;
                Mouse(false, false);
                float vAfter = rig.PlanarSpeed;
                Vector3 velAfter = rig.PlanarVelocity;
                float angleMid = 0f; bool shotMid = false;
                float tLand = Time.time;
                var states = new HashSet<RigState>();
                while (!rig.Grounded && Time.time - tLand < 4f)
                {
                    states.Add(rig.State);
                    angleMid = Mathf.Max(angleMid, charAnim.RecoilFlipAngle);
                    if (!shotMid && charAnim.RecoilFlipAngle > 100f) { Shot("m2_recoil_backflip"); shotMid = true; }
                    Drive(1f, true, true);   // try to dash / glide out of it: must stay locked out
                    yield return null;
                }
                float airTime = Time.time - tLand + 0.12f;
                bool animatorFlag = rig.RecoilFlips == flips + 1;
                Check("Heavy launcher fired airborne triggers the recoil backflip", rig.RecoilFlips == flips + 1 && states.Contains(RigState.RecoilFlip), "flips +" + (rig.RecoilFlips - flips) + ", states " + string.Join(",", states));
                Check("Recoil cancels forward momentum", before > 8f && vAfter < 3.6f && Vector3.Dot(velAfter, fwd) < 0f,
                    "planar " + F(before) + " -> " + F(vAfter) + " m/s, along heading " + F(Vector3.Dot(velAfter, fwd)) + " m/s");
                Check("Recoil forces a landing (no dash or glide)", rig.Grounded && rig.AirDashesUsed == dashes && !states.Contains(RigState.Glide) && !states.Contains(RigState.AirDash),
                    "landed after " + F(airTime) + " s from " + F(yBefore) + " m, states " + string.Join(",", states));
                Check("Fallback pose flips the body backwards", angleMid > 100f, "max hip rotation " + F(angleMid) + " deg, flip duration " + F(rig.RecoilFlipDuration) + " s");
                planarAt[1] = vAfter;
            }
            else
            {
                yield return 0.12f;
                planarAt[0] = rig.PlanarSpeed;
                Check("Control: without firing the jump keeps its forward momentum", rig.PlanarSpeed > 0.8f * before && rig.RecoilFlips == flips, "planar " + F(before) + " -> " + F(rig.PlanarSpeed) + " m/s");
                Drive(1f, false, false);
                yield return Until(() => rig.Grounded, 12f);
            }
            Drive(0f, false, false);
            yield return 1.0f;
        }
        Log("recoil backflip: planar speed 0.12 s after the shot " + F(planarAt[1]) + " m/s (control without firing " + F(planarAt[0]) + " m/s)");

        // negative cases: grounded launcher and airborne rifle must not flip
        int f0 = rig.RecoilFlips;
        Place(RigPos(0f), 0f);
        yield return 0.6f;
        combat.Equip(WeaponIndex("Launcher_G"), true);
        yield return 0.4f;
        Mouse(true, false); yield return 0.12f; Mouse(false, false);
        yield return 0.5f;
        Check("Grounded launcher fire does not flip", rig.RecoilFlips == f0 && rig.State != RigState.RecoilFlip, "flips +" + (rig.RecoilFlips - f0));
        Drive(1f, false, false);
        yield return 0.5f;
        combat.Equip(WeaponIndex("AR_W"), true);
        Drive(0f, false, true);
        yield return Until(() => !rig.Grounded && rig.VerticalVelocity > 4f, 3f);
        Drive(0f, false, false);
        Mouse(true, false); yield return 0.2f; Mouse(false, false);
        Check("Airborne rifle fire does not flip", rig.RecoilFlips == f0, "flips +" + (rig.RecoilFlips - f0));
        yield return Until(() => rig.Grounded, 12f);
        Drive(0f, false, false);
        yield return 0.8f;

        // the grenade launcher is not a missile launcher: it must not backflip when fired in the air
        combat.PickUp("M32 MGL");
        yield return 0.4f;
        Drive(0f, false, true);
        yield return Until(() => !rig.Grounded && rig.VerticalVelocity > 4f, 3f);
        Drive(0f, false, false);
        bool m32Equipped = combat.Mode == WeaponModeState.InfantryFirearm && combat.Current != null && combat.Current.name == "M32 MGL";
        bool m32Airborne = !rig.Grounded;
        int m32Launched = PlayerCombatProjectile.TotalLaunched;
        Mouse(true, false); yield return 0.2f; Mouse(false, false);
        Check("Airborne grenade launcher fire does not flip", m32Equipped && m32Airborne && PlayerCombatProjectile.TotalLaunched > m32Launched && rig.RecoilFlips == f0,
            "equipped=" + m32Equipped + ", airborne at the shot=" + m32Airborne + ", grenades +" + (PlayerCombatProjectile.TotalLaunched - m32Launched) + ", flips +" + (rig.RecoilFlips - f0));
        yield return Until(() => rig.Grounded, 12f);
        Drive(0f, false, false);
        combat.DropToMelee("M2R done");
        yield return 0.8f;
    }

    // =================================================================================================================
    // M2D  Dodge (spec 2.1): the jump button inside a telegraphed attack's window = invulnerable counter-position
    // =================================================================================================================
    static IEnumerator PressJump(float hold = 0.12f) { Drive(0f, false, true); yield return hold; Drive(0f, false, false); }

    static IEnumerator M2_Dodge()
    {
        Log("\n== M2D dodge ==");
        var pc = player.GetComponent<Combatant>();
        if (combat.IsArmed) { yield return TapKey(Key.B); yield return 0.4f; }
        rig.Upgrades.LockAll();
        RigThreat.Clear();

        // ---- window sizes (spec 1.2: Personal Space widens the dodge window 25%) ----
        float baseWindow = rig.DodgeWindow;
        rig.Upgrades.SetUnlocked(MSPRigUpgrade.PredictiveThreatLidar, true);
        float wide = rig.DodgeWindow;
        rig.Upgrades.SetUnlocked(MSPRigUpgrade.PredictiveThreatLidar, false);
        Check("Dodge window is 0.25 s base and 25% wider with Predictive Threat LiDAR", Mathf.Abs(baseWindow - 0.25f) < 1e-4f && Mathf.Abs(wide - 0.3125f) < 1e-4f && Mathf.Abs(wide / baseWindow - 1.25f) < 1e-4f,
            "base " + F(baseWindow) + " s, upgraded " + F(wide) + " s");

        Vector3 start = new Vector3(100f, 0.05f, -28f);
        Place(start, 0f);
        yield return 0.6f;
        var attacker = MakeDummy("Dodge attacker", new Vector3(100f, 0f, -20f), 100000f, new Color(0.9f, 0.5f, 0.1f));
        attacker.transform.rotation = Quaternion.LookRotation(Vector3.back);   // faces the player
        yield return 0.2f;

        // registry boundary at one instant: a hit 0.28 s away is outside the base window, inside the upgraded one
        RigThreat.Announce(attacker, pc, 0.28f);
        bool baseHit = RigThreat.TryGetImminent(pc, baseWindow, out _);
        bool wideHit = RigThreat.TryGetImminent(pc, wide, out _);
        Check("A hit 0.28 s away is outside the base window and inside the widened one", !baseHit && wideHit, "base " + baseHit + ", upgraded " + wideHit);
        RigThreat.Clear();
        RigThreat.Announce(attacker, pc, 0.2f);
        float cancelledImpact = Time.time + 0.2f;
        bool beforeRetract = RigThreat.TryGetImminent(pc, wide, out _);
        RigThreat.Retract(attacker, pc, cancelledImpact);
        bool afterRetract = RigThreat.TryGetImminent(pc, wide, out _);
        Check("A retracted telegraph is no longer dodgeable", beforeRetract && !afterRetract && RigThreat.NextImpactIn(pc) < 0f, "before " + beforeRetract + ", after " + afterRetract);
        RigThreat.Clear();

        // ---- 1) timed dodge ahead of a telegraphed hit ----
        int dodges = rig.Dodges, launches = rig.LaunchCount;
        float hp = pc.health; int avoidedBefore = pc.HitsAvoided;
        Vector3 lockedAim = pc.AimPoint.position;
        float tAnnounce = Time.time;
        RigThreat.Announce(attacker, pc, 0.25f);
        yield return 0.10f;
        float rollMax = 0f, faceDot = -1f; bool rolledShot = false; var seen = new HashSet<RigState>();
        yield return PressJump(0.1f);
        float tPress = Time.time;
        bool inDodge = rig.State == RigState.Dodge;
        float pressRemaining = 0.25f - (tPress - 0.1f - tAnnounce);
        bool invuln = pc.Invulnerable;
        float impactAt = tAnnounce + 0.25f;
        bool impactSent = false, invulnAtImpact = false;
        int avoidedAtImpact = pc.HitsAvoided;
        for (float t = 0f; t < 0.7f; t += Time.deltaTime)
        {
            if (!impactSent && Time.time >= impactAt)
            {
                impactSent = true;
                invulnAtImpact = pc.Invulnerable;
                pc.TakeDamage(60f, attacker, Vector3.zero, Vector3.back);   // an area hit that ignores aim: only the i-frames can stop it
            }
            seen.Add(rig.State);
            rollMax = Mathf.Max(rollMax, charAnim.RecoilFlipAngle + charAnim.DodgeRollAngle);
            if (rig.State == RigState.Dodge && rig.DodgeProgress > 0.85f)
            {
                Vector3 toMe = (player.transform.position - attacker.transform.position).normalized;
                faceDot = Mathf.Max(faceDot, Vector3.Dot(player.transform.forward, -toMe));
            }
            if (!rolledShot && rig.State == RigState.Dodge && rig.DodgeProgress > 0.2f && rig.DodgeProgress < 0.37f) { Shot("m2_dodge_roll"); rolledShot = true; }
            yield return null;
        }
        // the shot that was aimed at the original spot arrives at the impact time
        Vector3 muzzle = attacker.transform.position + Vector3.up * 1.4f;
        var miss = BallisticsHelper.FireBullet(muzzle, (lockedAim - muzzle).normalized, 80f, 60f, 1f, ~0, attacker);
        Vector3 rel = player.transform.position - attacker.transform.position;
        float behind = -Vector3.Dot(rel, attacker.transform.forward);
        Check("Press inside the window starts a dodge and not a jump", inDodge && seen.Contains(RigState.Dodge) && rig.Dodges == dodges + 1 && rig.LaunchCount == launches && !seen.Contains(RigState.ChargedJump),
            "state at press+0.1s " + rig.State + ", dodges +" + (rig.Dodges - dodges) + ", states " + string.Join(",", seen));
        Check("Dodge grants invulnerability through the impact", invuln && impactSent && invulnAtImpact && pc.HitsAvoided == avoidedAtImpact + 1 && pc.health >= hp - 0.01f,
            "invulnerable at press " + invuln + ", at the impact " + invulnAtImpact + ", hit absorbed +" + (pc.HitsAvoided - avoidedAtImpact) + ", health lost " + F(hp - pc.health));
        Check("Timed dodge ends behind the attacker, facing its back", rig.LastDodgeCounter && behind > 1.0f && rel.y < 1f && faceDot > 0.5f,
            "behind by " + F(behind) + " m at " + player.transform.position + ", facing the attacker (dot " + F(faceDot) + ") at the end of the dodge");
        Check("The shot aimed at the original spot misses", !miss.hitCombatant && pc.health >= hp - 0.01f, "hitCombatant=" + miss.hitCombatant + ", health lost " + F(hp - pc.health));
        Check("Counter opening is marked on the attacker", rig.CounterReady && rig.CounterTarget == attacker, "ready=" + rig.CounterReady);
        Check("Dodge fallback pose rolls the body", rollMax > 100f, "max roll " + F(rollMax) + " deg");
        Shot("m2_dodge_counter");

        // ---- 2) late dodge: the hit lands mid-dodge and the i-frames absorb it ----
        Place(start, 0f);
        yield return 0.7f;
        RigThreat.Clear();
        dodges = rig.Dodges; hp = pc.health; avoidedBefore = pc.HitsAvoided;
        RigThreat.Announce(attacker, pc, 0.20f);
        yield return 0.12f;
        yield return PressJump(0.06f);
        ShootAt(attacker, 80f);      // lands right now, before the Rig has slipped away
        Check("Late dodge: invulnerability absorbs the hit", rig.Dodges == dodges + 1 && pc.HitsAvoided > avoidedBefore && pc.health >= hp - 0.01f,
            "dodges +" + (rig.Dodges - dodges) + ", hits avoided +" + (pc.HitsAvoided - avoidedBefore) + ", health lost " + F(hp - pc.health));
        yield return 0.8f;

        // ---- 3) press too early: plain jump, then the hit lands ----
        Place(start, 0f);
        yield return 0.7f;
        RigThreat.Clear();
        dodges = rig.Dodges; hp = pc.health;
        RigThreat.Announce(attacker, pc, 0.9f);
        yield return PressJump(0.06f);
        bool notDodge = rig.State != RigState.Dodge && rig.Dodges == dodges;
        yield return 0.1f;
        bool jumped = rig.State == RigState.ChargedJump || !rig.Grounded || rig.LaunchCount > launches;
        yield return Until(() => rig.Grounded && rig.State != RigState.ChargedJump, 8f);
        Drive(0f, false, false);
        Check("Press well before the window is an ordinary jump", notDodge && jumped, "state " + rig.State + ", dodges +" + (rig.Dodges - dodges));
        RigThreat.Clear();

        // ---- 4) press after the impact: no dodge, the hit hurts ----
        Place(start, 0f);
        yield return 0.7f;
        dodges = rig.Dodges; hp = pc.health;
        RigThreat.Announce(attacker, pc, 0.08f);
        yield return 0.2f;
        ShootAt(attacker, 80f);
        yield return PressJump(0.06f);
        Check("Press after the impact is not a dodge and the hit lands", rig.Dodges == dodges && hp - pc.health > 50f, "dodges +" + (rig.Dodges - dodges) + ", health lost " + F(hp - pc.health));
        yield return Until(() => rig.Grounded && rig.State != RigState.ChargedJump, 8f);
        RigThreat.Clear();

        // ---- 5) keeps momentum ----
        Place(RigPos(0f), 0f);
        attacker.transform.position = new Vector3(97.4f, 0f, -17f);
        attacker.transform.rotation = Quaternion.LookRotation(Vector3.right);
        Physics.SyncTransforms();
        Drive(1f, true, false);
        yield return 1.0f;
        float v0 = rig.PlanarSpeed; Vector3 dir0 = rig.PlanarVelocity.normalized;
        dodges = rig.Dodges;
        RigThreat.Announce(attacker, pc, 0.2f);
        yield return 0.06f;
        Drive(1f, true, true);
        yield return Until(() => rig.State == RigState.Dodge, 0.4f);
        Drive(1f, true, false);
        float vMid = rig.PlanarSpeed;
        float vMin = vMid;
        float tEnd = Time.time + 0.6f;
        while (rig.State == RigState.Dodge && Time.time < tEnd) { vMin = Mathf.Min(vMin, rig.PlanarSpeed); yield return null; }
        yield return 0.1f;
        float vExit = rig.PlanarSpeed;
        Check("Dodge keeps horizontal momentum", rig.Dodges == dodges + 1 && v0 > 8f && vMin > 0.9f * v0 && vExit > 0.9f * v0 && Vector3.Dot(rig.PlanarVelocity.normalized, dir0) > 0.95f,
            "sprint " + F(v0) + " m/s, min during dodge " + F(vMin) + ", after " + F(vExit) + " (" + F(vExit * 2.23694f) + " mph)");
        Drive(0f, false, false);
        yield return 0.8f;
        RigThreat.Clear();

        // ---- 6) airborne dodge ----
        Place(RigPos(0f), 0f);
        attacker.transform.position = new Vector3(100f, 0f, -22f);
        attacker.transform.rotation = Quaternion.LookRotation(Vector3.back);
        Physics.SyncTransforms();
        yield return 0.6f;
        Drive(0f, false, true);
        yield return Until(() => !rig.Grounded && rig.VerticalVelocity > 2f, 3f);
        Drive(0f, false, false);
        yield return 0.1f;
        dodges = rig.Dodges; hp = pc.health;
        RigThreat.Announce(attacker, pc, 0.18f);
        yield return 0.04f;
        bool airborneAtPress = !rig.Grounded;
        yield return PressJump(0.06f);
        bool airDodge = rig.Dodges == dodges + 1 && airborneAtPress;
        yield return Until(() => rig.Grounded && rig.State != RigState.Dodge, 10f);
        Check("Dodge works in mid-air and the Rig still lands", airDodge && rig.Grounded && pc.health >= hp - 0.01f, "dodges +" + (rig.Dodges - dodges) + ", landed " + rig.Grounded + " state " + rig.State);
        Drive(0f, false, false);
        yield return 0.6f;
        RigThreat.Clear();

        // ---- 7) the real bot telegraphs and a timed dodge beats it ----
        UnityEngine.Object.Destroy(attacker.gameObject);
        yield return null;
        Place(start, 0f);
        yield return 0.6f;
        var botCombatant = MakeDummy("Dodge bot", new Vector3(100f, 0f, -20f), 100000f, new Color(0.9f, 0.1f, 0.1f));
        botCombatant.transform.rotation = Quaternion.LookRotation(Vector3.back);
        var botCc = botCombatant.gameObject.AddComponent<CharacterController>();
        botCc.height = 2f; botCc.radius = 0.3f; botCc.center = Vector3.up;
        botCombatant.GetComponent<CapsuleCollider>().enabled = false;
        var bot = botCombatant.gameObject.AddComponent<BotBrain>();
        var bt = typeof(BotBrain);
        bt.GetField("target", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, pc);
        bt.GetField("nextTargetAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, Time.time + 1000f);
        bt.GetField("accuracy", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, 1f);
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, Time.time + 1000f);   // hold fire
        bot.preferredRange = 8f; bot.walkSpeed = 0f; bot.sprintSpeed = 0f;
        yield return 0.4f;
        RigThreat.Clear();
        int announced = RigThreat.Announced;
        hp = pc.health;
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, 0f);
        yield return Until(() => RigThreat.Announced > announced, 3f);
        float tTelegraph = Time.time;
        bool telegraphed = RigThreat.Announced > announced;
        yield return Until(() => pc.health < hp - 1f, 2f);
        float delay = Time.time - tTelegraph;
        Check("Bot telegraphs its shot on a Rig player and the shot lands after the telegraph", telegraphed && hp - pc.health > 50f && delay > 0.3f && delay < 0.7f,
            "telegraph -> hit " + F(delay) + " s, health lost " + F(hp - pc.health) + " (telegraphTime " + F(bot.telegraphTime) + ")");
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, Time.time + 1000f);   // hold fire
        yield return 0.5f;
        RigThreat.Clear();
        Place(start, 0f);
        yield return 0.6f;
        hp = pc.health; dodges = rig.Dodges; announced = RigThreat.Announced;
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, 0f);
        yield return Until(() => RigThreat.Announced > announced, 3f);
        yield return Until(() => { float r = RigThreat.NextImpactIn(pc); return r >= 0f && r < 0.16f; }, 1f);
        yield return PressJump(0.06f);
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, Time.time + 1000f);
        yield return 0.7f;
        Vector3 relBot = player.transform.position - botCombatant.transform.position;
        Check("A timed dodge beats the bot's telegraphed shot", rig.Dodges == dodges + 1 && pc.health >= hp - 0.01f,
            "dodges +" + (rig.Dodges - dodges) + ", health lost " + F(hp - pc.health) + ", player " + F(relBot.magnitude) + " m from the bot");
        Shot("m2_dodge_vs_bot");

        // a bot that is disabled (killed) mid-telegraph takes its announcement back and does not fire a stale shot when it returns
        yield return 0.6f;
        RigThreat.Clear();
        Place(start, 0f);
        yield return 0.6f;
        hp = pc.health; announced = RigThreat.Announced;
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, 0f);
        yield return Until(() => RigThreat.Announced > announced, 3f);
        bool liveThreat = RigThreat.NextImpactIn(pc) >= 0f;
        bot.enabled = false;
        bool retracted = RigThreat.NextImpactIn(pc) < 0f;
        int announcedAfter = RigThreat.Announced;
        yield return 0.7f;                                        // well past the old impact time
        bt.GetField("nextShotAt", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(bot, Time.time + 1000f);
        bot.enabled = true;                                       // the respawn
        yield return 0.5f;
        Check("A bot disabled mid-telegraph retracts it and fires no stale shot on return", liveThreat && retracted && pc.health >= hp - 0.01f && RigThreat.Announced == announcedAfter,
            "threat live " + liveThreat + ", retracted on disable " + retracted + ", health lost " + F(hp - pc.health) + ", new announcements " + (RigThreat.Announced - announcedAfter));
        UnityEngine.Object.Destroy(botCombatant.gameObject);
        RigThreat.Clear();
        Drive(0f, false, false);
        yield return 0.5f;
    }
#endif
}
