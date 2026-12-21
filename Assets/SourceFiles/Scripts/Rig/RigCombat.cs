using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Combat slots, shield, lock-on and interaction. RigGamepad handles controller gestures.
[DefaultExecutionOrder(-22)]
public sealed partial class RigCombat : MonoBehaviour
{
    [Header("Melee slots")]
    [Tooltip("Press shorter than this = light attack on release; longer = charged heavy on release (s).")]
    public float holdThreshold = 0.20f;
    [Tooltip("Seconds of holding past the threshold to reach full charge.")]
    public float chargeSeconds = 0.8f;
    [Header("HUD")]
    public bool showHud = true;

    // ---- references -------------------------------------------------------------------------------------------
    public PlayerCombat Combat { get; private set; }
    public RigLocomotion Rig { get; private set; }
    public PlayerMotor Motor { get; private set; }
    public Combatant Me { get; private set; }
    public RigKineticShield Shield { get; private set; }
    public RigBodyShield BodyShield { get; private set; }
    public RigLockOn LockOn { get; private set; }

    MSPRigUpgradeProfile fallbackUpgrades;
    public MSPRigUpgradeProfile Upgrades
    {
        get
        {
            if (Rig != null) return Rig.Upgrades;
            if (fallbackUpgrades == null) fallbackUpgrades = MSPRigUpgradeProfile.CreateRuntime();
            return fallbackUpgrades;
        }
    }

    /// MSP Rig CombatForce: melee reach, melee / aerial / firearm damage, throw speed and damage.
    public float CombatForce => Upgrades.CombatForceMultiplier;
    public bool MovementLocked => (Me == null || Me.Alive) && Stripping;

    public RigGamepad Pad { get; private set; }

    // ---- slots -----------------------------------------------------------------------------------------------------
    readonly int[] slotModule = { 0, 1 };
    public RigMeleeModule SlotModule(RigSlot slot) => RigMeleeModule.All[slotModule[(int)slot]];
    public int SlotModuleIndex(RigSlot slot) => slotModule[(int)slot];

    /// Assigns a module to a slot. If the other slot already holds it the two swap, so both slots stay distinct.
    public void AssignSlot(RigSlot slot, int moduleIndex)
    {
        moduleIndex = Mathf.Clamp(moduleIndex, 0, RigMeleeModule.All.Length - 1);
        int s = (int)slot, o = 1 - s;
        if (slotModule[o] == moduleIndex) slotModule[o] = slotModule[s];
        slotModule[s] = moduleIndex;
        Assignments++;
    }

    public int Assignments { get; private set; }
    public bool WheelOpen { get; private set; }
    public int WheelHover { get; private set; }

    class SlotInput { public bool down, prevDown, active, charging; public float pressedAt, charge01; }
    readonly SlotInput[] slotInput = { new SlotInput(), new SlotInput() };
    public float SlotCharge01(RigSlot slot) => slotInput[(int)slot].charging ? slotInput[(int)slot].charge01 : 0f;
    public bool SlotCharging(RigSlot slot) => slotInput[(int)slot].charging;

    // Last melee attack requested through a slot (for the HUD and verification).
    public RigSlot LastAttackSlot { get; private set; }
    public bool LastAttackHeavy { get; private set; }
    public float LastAttackCharge { get; private set; }
    public RigMeleeModule LastAttackModule { get; private set; }
    public float LastAttackPowerScale { get; private set; }
    public float LastAttackReachScale { get; private set; }
    public bool LastAttackStarted { get; private set; }
    public int LightAttacks { get; private set; }
    public int HeavyAttacks { get; private set; }

    // ---- strip / pickup --------------------------------------------------------------------------------------------
    public bool Stripping { get; private set; }
    public RigStripTarget StripTarget { get; private set; }
    public float StripElapsed { get; private set; }
    public float StripDuration { get; private set; }
    public float StripProgress01 => Stripping && StripDuration > 0f ? Mathf.Clamp01(StripElapsed / StripDuration) : 0f;
    public float LastStripSeconds { get; private set; }
    public float LastStripPlannedSeconds { get; private set; }
    public int Strips { get; private set; }
    public int PickupsTaken { get; private set; }
    public RigStripTarget NearbyInteractable { get; private set; }
    float stripStartTime;

    // ---- shield feedback --------------------------------------------------------------------------------------------
    public string LastShieldEvent { get; private set; } = "";
    public float LastShieldEventTime { get; private set; } = -10f;
    public void OnShieldEvent(string what) { LastShieldEvent = what; LastShieldEventTime = Time.time; }

    // ---- input snapshot ----------------------------------------------------------------------------------------------
    ArenaDuelist rival;
    bool inputBlocked, wheelHeld, shieldHeld, aimHeld;
    int hoverDelta;

    void Awake()
    {
        Combat = GetComponent<PlayerCombat>();
        Rig = GetComponent<RigLocomotion>();
        Motor = GetComponent<PlayerMotor>();
        Me = GetComponent<Combatant>();
        rival = GetComponent<ArenaDuelist>();
        if (!rival) Pad = GetComponent<RigGamepad>() ?? gameObject.AddComponent<RigGamepad>();
        if (!rival && !GetComponent<RigIncoming>()) gameObject.AddComponent<RigIncoming>();
        Shield = GetComponent<RigKineticShield>() ?? gameObject.AddComponent<RigKineticShield>();
        BodyShield = GetComponent<RigBodyShield>() ?? gameObject.AddComponent<RigBodyShield>();
        LockOn = GetComponent<RigLockOn>() ?? gameObject.AddComponent<RigLockOn>();
        RigStrikeFx.For(gameObject);
    }

    void OnDisable()
    {
        CancelStrip();
        foreach (var s in slotInput) { s.active = s.charging = s.down = s.prevDown = false; }
    }

    void Update()
    {
        if (RigGamepad.Paused) return;
        if (Combat == null) Combat = GetComponent<PlayerCombat>();
        bool alive = Me == null || Me.Alive;
        inputBlocked = !alive || (!rival && RigGamepad.Captured) || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);
        var mode = Combat != null ? Combat.Mode : WeaponModeState.InfantryFirearm;
        if (rival)
        {
            Shield.Held = rival.Shield && !inputBlocked;
            LockOn.Held = rival.Aim && !inputBlocked;
            slotInput[0].down = rival.Primary;
            slotInput[1].down = rival.Secondary;
            TickSlots(mode);
            return;
        }
        SampleInput();

        if (!alive)
        {
            CancelStrip();
            WheelOpen = false;
            foreach (var s in slotInput) { s.active = s.charging = false; }
            Shield.Held = false;
            LockOn.Held = false;
            return;
        }

        // Power Wheel
        bool wasOpen = WheelOpen;
        WheelOpen = wheelHeld && !inputBlocked && mode == WeaponModeState.DualRigMelee && !Stripping;
        if (WheelOpen && !wasOpen) WheelHover = slotModule[0];
        if (WheelOpen && hoverDelta != 0)
        {
            int n = RigMeleeModule.All.Length;
            WheelHover = ((WheelHover + hoverDelta) % n + n) % n;
        }
        hoverDelta = 0;

        // Shield and lock-on hold states
        Shield.Held = shieldHeld && !inputBlocked && !WheelOpen;
        bool freeHands = mode == WeaponModeState.DualRigMelee;
        bool meleeAim = false;
#if ENABLE_INPUT_SYSTEM
        meleeAim = Gamepad.current?.leftTrigger.ReadValue() > .3f || Keyboard.current?.yKey.isPressed == true;
        LockOn.CycleRequested = Keyboard.current?.yKey.wasPressedThisFrame == true;
#else
        meleeAim = Input.GetKey(KeyCode.Y);
        LockOn.CycleRequested = Input.GetKeyDown(KeyCode.Y);
#endif
        LockOn.Held = !inputBlocked && !WheelOpen && !Stripping && (freeHands ? meleeAim : aimHeld);

        TickSlots(mode);
        TickStrip(mode);
        NearbyInteractable = (!inputBlocked && (!Motor || Motor.Grounded) && !Combat.Melee.Active && !Stripping)
            ? RigStripTarget.FindNearest(transform, Shield.Facing) : null;
        if (!freeHands && NearbyInteractable && !NearbyInteractable.arenaPickup) NearbyInteractable = null;
    }

    // =============================================================================================================
    // Input
    // =============================================================================================================
    void SampleInput()
    {
        wheelHeld = shieldHeld = aimHeld = false;
        slotInput[0].down = slotInput[1].down = false;
        int hover = 0;
        bool assignX = false, assignY = false;
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            var mouse = Mouse.current;
            if (kb != null)
            {
                wheelHeld |= kb.tabKey.isPressed;
                shieldHeld |= kb.gKey.isPressed;
                if (kb.rightArrowKey.wasPressedThisFrame) hover++;
                if (kb.leftArrowKey.wasPressedThisFrame) hover--;
            }
            if (mouse != null)
            {
                slotInput[0].down |= mouse.leftButton.isPressed;
                slotInput[1].down |= mouse.rightButton.isPressed;
                aimHeld |= mouse.rightButton.isPressed;
                assignX |= mouse.leftButton.wasPressedThisFrame;
                assignY |= mouse.rightButton.wasPressedThisFrame;
            }
            if (pad != null)
            {
                shieldHeld |= Pad && Pad.Blocking;
                slotInput[0].down |= pad.rightTrigger.isPressed;
                slotInput[1].down |= pad.rightStickButton.isPressed;
                aimHeld |= pad.leftTrigger.ReadValue() > .30f;
            }
#else
            wheelHeld = Input.GetKey(KeyCode.Tab);
            shieldHeld = Input.GetKey(KeyCode.G);
            slotInput[0].down = Input.GetMouseButton(0);
            slotInput[1].down = Input.GetMouseButton(1);
            aimHeld = Input.GetMouseButton(1);
            assignX = Input.GetMouseButtonDown(0);
            assignY = Input.GetMouseButtonDown(1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) hover++;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) hover--;
#endif
        }
        if (inputBlocked) { wheelHeld = shieldHeld = aimHeld = false; slotInput[0].down = slotInput[1].down = false; assignX = assignY = false; hover = 0; }
        hoverDelta += hover;
        if (wheelHeld && !inputBlocked)
        {
            // While the wheel is open the slot buttons assign instead of attacking.
            if (assignX && WheelOpen) AssignSlot(RigSlot.X, WheelHover);
            if (assignY && WheelOpen) AssignSlot(RigSlot.Y, WheelHover);
        }
    }

    // =============================================================================================================
    // Melee slots: tap = light on release, hold = charged heavy on release
    // =============================================================================================================
    void TickSlots(WeaponModeState mode)
    {
        bool allowed = (mode == WeaponModeState.DualRigMelee || (Combat.BladeDrawn && Combat.Blade && Combat.Blade.Ready)) && !WheelOpen && !Shield.Held && !Shield.Active && !Stripping && !inputBlocked;
        for (int i = 0; i < 2; i++)
        {
            // The blade takes X / LMB. RMB and LT stay available for focus.
            var s = slotInput[i];
            if (Combat.BladeDrawn && i == 1) { s.active = s.charging = false; s.prevDown = s.down; continue; }
            bool down = s.down && !WheelOpen;
            if (!allowed)
            {
                // Swallow the press: it belongs to the wheel / shield / firearm, not a melee attack.
                s.active = s.charging = false;
                s.prevDown = s.down;
                continue;
            }
            if (down && !s.prevDown) { s.active = true; s.charging = false; s.charge01 = 0f; s.pressedAt = Time.time; }
            if (s.active && down)
            {
                float held = Time.time - s.pressedAt;
                if (held >= holdThreshold)
                {
                    s.charging = true;
                    s.charge01 = Mathf.Clamp01((held - holdThreshold) / Mathf.Max(0.05f, chargeSeconds));
                }
            }
            if (s.active && !down)
            {
                FireSlot((RigSlot)i, s.charging, s.charge01);
                s.active = s.charging = false;
                s.charge01 = 0f;
            }
            s.prevDown = s.down;
        }
    }

    void FireSlot(RigSlot slot, bool heavy, float charge01)
    {
        var module = SlotModule(slot);
        float force = CombatForce;
        float power, reach;
        RigMeleeMove move;
        if (heavy)
        {
            move = module.heavyMove;
            power = module.heavyPower * Mathf.Lerp(0.75f, 1f, charge01) * force;
            reach = module.heavyReach * force;
        }
        else
        {
            move = module.lightMove;
            power = module.lightPower * force;
            reach = module.lightReach * force;
        }
        int before = Combat.Melee.Started;
        Combat.Melee.Button = (int)slot;
        Combat.Melee.Begin(move, power, reach, heavy);
        LastAttackSlot = slot;
        LastAttackHeavy = heavy;
        LastAttackCharge = heavy ? charge01 : 0f;
        LastAttackModule = module;
        LastAttackPowerScale = power;
        LastAttackReachScale = reach;
        LastAttackStarted = Combat.Melee.Started != before;
        if (heavy) HeavyAttacks++; else LightAttacks++;
    }

    // =============================================================================================================
    // keyboard B
    // =============================================================================================================
    /// keyboard B prioritizes nearby arena weapons, even with a gun drawn. Otherwise drop / start a
    /// strip. Otherwise draw the weapon selected on the mouse wheel.
    public void OnBPressed()
    {
        if (Me != null && !Me.Alive) return;
        if (Stripping) { CancelStrip(); return; }
        var target = RigStripTarget.FindNearest(transform, Shield != null ? Shield.Facing : transform.forward);
        if (target && target.arenaPickup) { BeginInteract(target); return; }
        if (Combat.IsArmed) { Combat.DropToMelee("keyboard B"); return; }
        if (target != null && BeginInteract(target)) return;
        Combat.ToggleHolster("B draw");
    }

    public bool TryInteract()
    {
        if (Motor && !Motor.Grounded) return false;
        var target = RigStripTarget.FindNearest(transform, Shield.Facing);
        if (!target) return false;
        if (target.kind == RigStripTarget.TargetKind.Turret && Combat.IsArmed)
            Combat.DropToMelee("strip");
        return BeginInteract(target);
    }

    bool BeginInteract(RigStripTarget target)
    {
        if (Motor != null && !Motor.Grounded) return false;
        if (target.kind == RigStripTarget.TargetKind.Pickup)
        {
            if (!Combat.PickUp(target.pickupWeaponName))
            {
                Debug.LogWarning("[RigCombat] unknown pickup weapon " + target.pickupWeaponName);
                return false;
            }
            if (target.arenaPickup) Combat.CollectFrag();
            target.Take();
            PickupsTaken++;
            return true;
        }
        if (target.Spec == null) { Debug.LogWarning("[RigCombat] unknown turret spec " + target.turretSpecName); return false; }
        Stripping = true;
        StripTarget = target;
        StripElapsed = 0f;
        StripDuration = target.StripSeconds(Upgrades.HijackStripSpeedMultiplier);
        LastStripPlannedSeconds = StripDuration;
        stripStartTime = Time.time;
        Combat.Melee.Cancel();
        return true;
    }

    public void CancelStrip()
    {
        Stripping = false;
        StripTarget = null;
        StripElapsed = 0f;
    }

    void TickStrip(WeaponModeState mode)
    {
        if (!Stripping) return;
        bool ok = StripTarget != null && StripTarget.Available && mode == WeaponModeState.DualRigMelee
                  && (Motor == null || Motor.Grounded) && !inputBlocked
                  && Vector3.Distance(transform.position, StripTarget.Point) <= StripTarget.interactRange + 1.2f;
        if (!ok) { CancelStrip(); return; }
        StripElapsed += Time.deltaTime;
        if (StripElapsed < StripDuration) return;

        var spec = StripTarget.Spec;
        var target = StripTarget;
        LastStripSeconds = Time.time - stripStartTime;
        CancelStrip();
        target.Take();
        Strips++;
        Combat.EquipTurret(spec);
    }
}
