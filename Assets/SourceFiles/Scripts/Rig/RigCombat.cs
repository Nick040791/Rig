using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Milestone 2 combat layer on top of PlayerCombat (spec 2 / 4.1 / 4.2). One component per player owns
///   * the weapon mode rules (WeaponModeState lives on PlayerCombat; B / Circle decisions live here),
///   * the two Rig melee slots (X / Square, Y / Triangle): tap = light, hold = charged heavy,
///   * the Power Wheel that assigns Rig modules to those slots (LB / L1 or Tab),
///   * the Kinetic Shield (RB / R1 or G), lock-on (LT / L2 or aim) and the timed B / Circle strip.
///
/// Controls
///   Gamepad:   B / Circle  draw, pick up, strip or drop       X / Square  slot 1 melee, Fire when armed
///              Y / Triangle slot 2 melee                      LB / L1 hold  Power Wheel (D-Pad L/R hover, X / Y assign)
///              RB / R1 hold  Kinetic Shield                    LT / L2 hold  aim + lock-on        D-Pad Down  drop weapon
///   Keyboard / mouse: B  as B / Circle    LMB  X / Square    RMB  Y / Triangle (and aim + lock-on when armed)
///              Tab hold  Power Wheel (Left / Right arrows hover, LMB / RMB assign)    G hold  Kinetic Shield
///              Mouse wheel  weapon switch (unchanged)    F10  toggle every MSP Rig upgrade
[DefaultExecutionOrder(-20)]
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
    public bool MovementLocked => (Me == null || Me.Alive) && ((Shield != null && Shield.Active) || Stripping);

    /// Pad Y is slot 2 while the hands are empty; OverShoulderCamera reads this so Y does not also swap the view.
    public static bool PadNorthIsSlot { get; private set; }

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
    bool inputBlocked, wheelHeld, shieldHeld, aimHeld;
    int hoverDelta;

    void Awake()
    {
        Combat = GetComponent<PlayerCombat>();
        Rig = GetComponent<RigLocomotion>();
        Motor = GetComponent<PlayerMotor>();
        Me = GetComponent<Combatant>();
        Shield = GetComponent<RigKineticShield>() ?? gameObject.AddComponent<RigKineticShield>();
        LockOn = GetComponent<RigLockOn>() ?? gameObject.AddComponent<RigLockOn>();
    }

    void OnDisable()
    {
        PadNorthIsSlot = false;
        CancelStrip();
        foreach (var s in slotInput) { s.active = s.charging = s.down = s.prevDown = false; }
    }

    void Update()
    {
        if (Combat == null) Combat = GetComponent<PlayerCombat>();
        bool alive = Me == null || Me.Alive;
        inputBlocked = !alive || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);
        SampleInput();

        var mode = Combat != null ? Combat.Mode : WeaponModeState.InfantryFirearm;
        PadNorthIsSlot = alive && mode == WeaponModeState.DualRigMelee;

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
        LockOn.Held = !inputBlocked && mode != WeaponModeState.DualRigMelee && aimHeld;

        TickSlots(mode);
        TickStrip(mode);
        NearbyInteractable = (!inputBlocked && mode == WeaponModeState.DualRigMelee && !Stripping)
            ? RigStripTarget.FindNearest(transform, Shield.Facing) : null;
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
                wheelHeld |= pad.leftShoulder.isPressed;
                shieldHeld |= pad.rightShoulder.isPressed;
                slotInput[0].down |= pad.buttonWest.isPressed;
                slotInput[1].down |= pad.buttonNorth.isPressed;
                aimHeld |= pad.leftTrigger.ReadValue() > 0.30f;
                assignX |= pad.buttonWest.wasPressedThisFrame;
                assignY |= pad.buttonNorth.wasPressedThisFrame;
                if (pad.dpad.right.wasPressedThisFrame) hover++;
                if (pad.dpad.left.wasPressedThisFrame) hover--;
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
        bool allowed = mode == WeaponModeState.DualRigMelee && !WheelOpen && !Shield.Active && !Stripping && !inputBlocked;
        for (int i = 0; i < 2; i++)
        {
            var s = slotInput[i];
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
        Combat.Melee.Begin(move, power, reach);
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
    // B / Circle
    // =============================================================================================================
    /// B / Circle (called by PlayerCombat). Armed: drop the weapon. Stripping: cancel. Near a prop: pick up / start a
    /// strip. Otherwise draw the weapon selected on the mouse wheel.
    public void OnBPressed()
    {
        if (Me != null && !Me.Alive) return;
        if (Stripping) { CancelStrip(); return; }
        if (Combat.IsArmed) { Combat.DropToMelee("B / Circle"); return; }
        var target = RigStripTarget.FindNearest(transform, Shield != null ? Shield.Facing : transform.forward);
        if (target != null && BeginInteract(target)) return;
        Combat.ToggleHolster("B draw");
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
