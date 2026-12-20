using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Rig (Prototype-2 style) traversal for the player.
///
/// * Explicit state machine: Jog, Sprint, AutoVault, ChargedJump, WallRun, WallClimb, Glide, AirDash (+ Fall as the
///   neutral airborne state). Simulated in FixedUpdate at the project's 60 Hz fixed step with a CharacterController;
///   input is sampled in Update and latched so no press is lost between fixed ticks.
/// * Velocity-preserving transitions (spec 4.1 #2): Sprint->ChargedJump, Sprint->WallRun, Glide<->AirDash never zero the
///   horizontal velocity, and a dash just before touching down snaps horizontal speed to MaxSprintSpeed.
/// * Single velocity owner: either this component (Owner == Rig) or PlayerMotor's tactical movement (Owner == Tactical),
///   never both. Tactical is for cover, crouching and the explicit stealth stance. Fire and aim are independent.
///   Jump, air dash, glide and wall run always work: an ability input while Tactical hands velocity to the Rig for the
///   duration of the manoeuvre and hands it back after landing if the tactical intent still holds.
/// * Tuning lives in RigLocomotionTuning + RigMultipliers. The MSPRigUpgradeProfile (Upgrades) pushes its multipliers
///   through SetMultipliers(); with every blueprint locked they are the identity and Milestone 1 plays unchanged.
/// * Milestone 2: RecoilFlip is the one deliberate exception to velocity preservation (spec 2.2, a heavy launcher fired
///   airborne cancels forward momentum and forces a landing). RigCombat limits movement during shield use and locks it for stripping.
///
/// Controls (gamepad / keyboard): sprint, wall-run, glide = L3 / Left Shift; jump + charge, air dash = A / Space;
/// H or D-pad Down toggles a tactical-pace stance. Aim (LT / RMB), cover, crouch, lean stay with PlayerMotor.
[DefaultExecutionOrder(-30)]
[RequireComponent(typeof(CharacterController))]
public class RigLocomotion : MonoBehaviour, ILaunchable
{
    public RigLocomotionTuning tuning = new RigLocomotionTuning();
    public RigMultipliers multipliers = RigMultipliers.Identity;

    [Header("MSP Rig upgrades")]
    [Tooltip("Optional override. When empty the runtime clone of Resources/MSPRigUpgradeProfile is used.")]
    public MSPRigUpgradeProfile upgradeProfileOverride;
    [Tooltip("Debug key that toggles every MSP Rig upgrade on / off.")]
    public bool debugUpgradeKey = true;

    [Header("Profile")]
    public LocomotionProfileMode profileMode = LocomotionProfileMode.Auto;
    public bool WeaponRaised => (motor != null && motor.Aiming) || (combat != null && combat.SecondsSinceLastShot < 0.38f);
    public bool GroundDash => state == RigState.AirDash && groundDash;
    public Vector3 DashDirection => dashDir;
    public float DashProgress => state == RigState.AirDash ? Mathf.Clamp01(1f - dashTimer / DashDuration) : 0f;
    float DashDuration => Mathf.Max(0.05f, tuning.airDashDuration);
    [Tooltip("Rig-owned speed above this blocks the handover to tactical pacing; the Rig brakes to it first (m/s).")]
    public float tacticalHandoverSpeed = 5.2f;
    [Tooltip("While tactical intent is active and the Rig still owns velocity, ground speed is capped to this (m/s).")]
    public float tacticalBrakeTargetSpeed = 3.0f;

    [Header("Feel")]
    [Tooltip("Interpolate the visual position between 60 Hz fixed steps so high refresh rates stay smooth.")]
    public bool interpolateVisual = true;
    public bool autoWallClimb = true;
    public float wallClimbHoldTime = 0.22f;
    public float coyoteTime = 0.09f;
    [Header("Test hooks")]
    public bool useDebugInput;
    public Vector2 debugMove;
    public bool debugSprintHeld;
    public bool debugJumpHeld;
    public bool debugAimWorldYawOverride;
    public float debugWorldYaw;

    // ---- telemetry ---------------------------------------------------------------------------------------------
    public RigState State => state;
    public LocomotionProfile Owner => owner;
    public bool OwnsVelocity => owner == LocomotionProfile.Rig;
    public bool Grounded => grounded;
    public Vector3 PlanarVelocity => new Vector3(vel.x, 0f, vel.z);
    public float VerticalVelocity => vel.y;
    public Vector3 Velocity => vel;
    /// True while the Rig skids out of a sprint (see RigLocomotionTuning.slideMinSpeed).
    public bool IsSliding => sliding;
    /// 0 at the start of the slide, 1 when the Rig has shed its entry speed.
    public float SlideProgress => sliding ? Mathf.Clamp01(1f - PlanarSpeed / Mathf.Max(1f, slideEntrySpeed)) : 0f;
    public float SlideEntrySpeed => slideEntrySpeed;
    public float SlideStartTime => slideStart;
    public int SlideCount { get; private set; }
    /// Stick magnitude and world heading wanted this tick (animation reads it for lean and foot-plant decisions).
    public float WishMagnitude { get; private set; }
    public Vector3 WishDirection { get; private set; }
    public float PlanarSpeed => new Vector2(vel.x, vel.z).magnitude;
    public float SpeedMph => PlanarSpeed * 2.23694f;
    public float MaxSprintSpeed => tuning.maxSprintSpeed * Mul.topSpeed;
    public float Charge01 => state == RigState.ChargedJump && charging ? Mathf.Clamp01(chargeTimer / Mathf.Max(0.01f, tuning.maxChargeTime)) : 0f;
    public bool Charging => state == RigState.ChargedJump && charging;
    public int AirDashesUsed => dashesUsed;
    public int AirDashesAllowed => Mathf.Clamp(tuning.baseAirDashCount + Mul.extraAirDashCount, 0, Mathf.Clamp(tuning.maxAirDashCount, 0, 3));
    public bool IsSprintLike => state == RigState.Sprint || state == RigState.WallRun || state == RigState.AutoVault;
    public bool IsAbilityState => state != RigState.Jog && state != RigState.Sprint;
    public bool OnWall => state == RigState.WallRun || state == RigState.WallClimb;
    public Vector3 WallNormal => wallNormal;
    public int LaunchCount { get; private set; }
    public string DebugWallExit = "";
    public float RecoilFlipProgress => state == RigState.RecoilFlip
        ? Mathf.Clamp01((Time.time - recoilStartTime) / Mathf.Max(0.05f, recoilFlipDuration)) : 0f;
    public float RecoilFlipDuration => recoilFlipDuration;
    float recoilFlipDuration = 0.6f;
    public int RecoilFlips { get; private set; }

    // ---- dodge (spec 2.1) ----
    /// Seconds before a telegraphed hit lands in which a jump press becomes a dodge (base window x Predictive Threat LiDAR).
    public float DodgeWindow => tuning.dodgeWindow * Upgrades.DodgeWindowMultiplier;
    public float DodgeProgress => state == RigState.Dodge ? Mathf.Clamp01((Time.time - dodgeStart) / Mathf.Max(0.05f, tuning.dodgeDuration)) : 0f;
    /// Timed dodges performed.
    public int Dodges { get; private set; }
    /// True when the last dodge reappeared behind the attacker (false: side-stepped or stayed put under i-frames).
    public bool LastDodgeCounter { get; private set; }
    public Combatant CounterTarget { get; private set; }
    public bool CounterReady => CounterTarget != null && CounterTarget.Alive && Time.time < counterUntil;
    /// (attacker, position the Rig ended up at)
    public event Action<Combatant, Vector3> Dodged;
    float dodgeStart = -10f, dodgeCooldownUntil, counterUntil;
    bool dodgeBlinked, dodgeHasDest, dodgeSkipInterp, dodgeFacing;
    float dodgeFaceUntil;
    Vector3 dodgeDest, dodgeAttackerPos;
    /// The live upgrade profile (a runtime clone of the asset, or the explicit override).
    public MSPRigUpgradeProfile Upgrades
    {
        get
        {
            if (upgrades == null) BindUpgrades(UpgradeSource());
            return upgrades;
        }
    }
    MSPRigUpgradeProfile UpgradeSource() => upgradeProfileOverride != null ? upgradeProfileOverride : MSPRigUpgradeProfile.CreateRuntime();
    public bool FacingValid { get; private set; }
    public float DesiredYaw { get; private set; }
    public bool TacticalIntent { get; private set; }
    public float TimeInState => Time.time - stateEnterTime;
    public RigMultipliers Mul => multipliers.Sanitized();
    public float StoryHeight => tuning.storyHeight;
    /// Planned max-charge jump apex (m) for the current multipliers.
    public float MaxJumpHeight => tuning.maxJumpHeight * Mul.jump;

    public event Action<RigState, RigState> StateChanged;
    /// (charge01, launchPosition, launchHeightMetres)
    public event Action<float, Vector3, float> SuperJumpLaunched;
    /// (impactSpeed, isHeavy, position)
    public event Action<float, bool, Vector3> Landed;
    public event Action<Vector3, Vector3> WallJumped;
    /// (dashIndex 1-based, direction, snappedToSprint)
    public event Action<int, Vector3, bool> AirDashed;
    public event Action<float> AutoVaulted;
    /// Raised when a heavy launcher fired in the air starts the recoil backflip.
    public event Action RecoilFlipped;

    // ---- internals ---------------------------------------------------------------------------------------------
    CharacterController cc;
    ArenaDuelist rival;
    PlayerMotor motor;
    PlayerCombat combat;
    RigCombat combatHub;
    MSPRigUpgradeProfile upgrades;
    float recoilStartTime = -10f;
    Combatant combatant;
    TacticalCharacterAnimation characterAnim;

    RigState state = RigState.Jog;
    LocomotionProfile owner = LocomotionProfile.Rig;
    float stateEnterTime;
    Vector3 vel;                 // world velocity, m/s
    bool grounded = true;
    bool wasGrounded = true;
    float coyoteTimer;

    // input (sampled in Update, consumed in FixedUpdate)
    Vector2 moveInput;
    bool sprintHeld, jumpHeld;
    bool sliding;
    float slideEntrySpeed, slideStart;
    bool jumpPressLatch, jumpReleaseLatch;
    bool tacticalToggled;
    public bool TacticalPace => tacticalToggled;
    const float DoubleTapSeconds = .23f;
    float secondTapUntil = -1;
    bool padJump, dashRequested, groundDash;
    bool inputBlocked;

    // charged jump
    bool charging;
    float chargeTimer;
    float chargeEntrySpeed;
    float launchTime = -10f;

    // air dash
    int dashesUsed;
    float dashTimer;
    float dashCooldownTimer;
    Vector3 dashDir;
    const float DashRamp = 0.25f;
    float dashPeakSpeed, dashEntrySpeed;
    float dashExitSpeed;

    // vault
    float vaultTimer;

    // wall
    Vector3 wallNormal = Vector3.back;
    float wallPushTimer;
    float wallSpeed;
    float wallRunElapsed;
    Vector3 wallRunDir = Vector3.up;

    // fall bookkeeping
    float airTime;
    float lastVy;
    float launchGraceTimer;

    // visual interpolation
    Vector3 simPos, prevSimPos;
    Vector3 appliedVisualPos;
    bool visualApplied;
    bool hasSimPos;

    static readonly RaycastHit[] hitBuf = new RaycastHit[24];

    void Awake()
    {
        rival = GetComponent<ArenaDuelist>();
        cc = GetComponent<CharacterController>();
        motor = GetComponent<PlayerMotor>();
        combat = GetComponent<PlayerCombat>();
        combatant = GetComponent<Combatant>();
        characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        simPos = prevSimPos = transform.position;
        // Milestone 2: the combat layer rides on the same player. Older scenes / prefabs without it still work.
        combatHub = GetComponent<RigCombat>();
        if (combatHub == null) combatHub = gameObject.AddComponent<RigCombat>();
        BindUpgrades(UpgradeSource());
    }

    void BindUpgrades(MSPRigUpgradeProfile profile)
    {
        if (upgrades != null) upgrades.Changed -= PushUpgrades;
        upgrades = profile;
        if (upgrades != null)
        {
            upgrades.Changed += PushUpgrades;
            PushUpgrades();
        }
    }

    void PushUpgrades()
    {
        if (upgrades != null) SetMultipliers(upgrades.ToRigMultipliers());
    }

    void OnDestroy()
    {
        if (upgrades != null) upgrades.Changed -= PushUpgrades;
    }

    void OnEnable()
    {
        vel = Vector3.zero;
        SetState(RigState.Jog);
        owner = LocomotionProfile.Rig;
        simPos = prevSimPos = transform.position;
        hasSimPos = true;
    }

    void OnDisable()
    {
        RestoreVisualPosition();
    }

    /// Milestone 2 hook: the MSPRigUpgradeProfile pushes its multipliers here.
    public void SetMultipliers(RigMultipliers m) { multipliers = m.Sanitized(); }

    /// Called by PlayerMotor when it consumes a jump press (stand up from crouch / leave cover) so the Rig doesn't also jump.
    public void ConsumeJumpLatch()
    {
        jumpPressLatch = jumpReleaseLatch = dashRequested = padJump = false;
        secondTapUntil = -1;
    }

    public void ResetMotion()
    {
        vel = Vector3.zero;
        ConsumeJumpLatch();
        groundDash = false;
        charging = false; chargeTimer = 0f;
        dashesUsed = 0; dashTimer = 0f;
        SetState(RigState.Jog);
        simPos = prevSimPos = transform.position;
        visualApplied = false;
    }

    // =============================================================================================================
    // Input (Update)
    // =============================================================================================================
    void Update()
    {
        if (RigGamepad.Paused) return;
        if (cc == null || !cc.enabled) return;
        if (motor == null) motor = GetComponent<PlayerMotor>();
        if (combat == null) combat = GetComponent<PlayerCombat>();
        if (characterAnim == null) characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);

        bool alive = combatant == null || combatant.Alive;
        inputBlocked = !alive || (!rival && RigGamepad.Captured) || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);

        Vector2 move = Vector2.zero;
        bool sprint = false, jump = false;
#if ENABLE_INPUT_SYSTEM
        if (inputBlocked || Gamepad.current == null) secondTapUntil = -1;
#endif
        bool jumpPressed = false, jumpReleased = false;

#if ENABLE_INPUT_SYSTEM
        // Debug upgrade toggle works in every input mode (the verification harness drives movement with debug input).
        if (!rival && debugUpgradeKey && Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame) ToggleAllUpgrades();
#endif

        if (rival || useDebugInput)
        {
            move = rival ? rival.Move : debugMove;
            sprint = rival ? rival.Sprint : debugSprintHeld;
            jump = rival ? rival.Jump : debugJumpHeld;
            jumpPressed = jump && !jumpHeld;
            jumpReleased = !jump && jumpHeld;
        }
        else if (!inputBlocked)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed) move.y += 1f;
                if (kb.sKey.isPressed) move.y -= 1f;
                if (kb.dKey.isPressed) move.x += 1f;
                if (kb.aKey.isPressed) move.x -= 1f;
                if (move.sqrMagnitude > 1f) move.Normalize();
                sprint |= kb.leftShiftKey.isPressed;
                jump |= kb.spaceKey.isPressed;
                jumpPressed |= kb.spaceKey.wasPressedThisFrame;
                jumpReleased |= kb.spaceKey.wasReleasedThisFrame;
                // Double-tap any movement key to dash that way (W forward, A left, S back, D right, diagonals by holding two).
                if (keyboardDoubleTapDash &&
                    (DoubleTapped(kb.wKey, 0) | DoubleTapped(kb.aKey, 1) | DoubleTapped(kb.sKey, 2) | DoubleTapped(kb.dKey, 3)))
                {
                    padJump = true;
                    jumpPressed = true;
                    dashRequested = true;
                }
                if (kb.hKey.wasPressedThisFrame) tacticalToggled = !tacticalToggled;
                if (kb.f9Key.wasPressedThisFrame) TeleportToCourse();
            }
            if (pad != null)
            {
                Vector2 stick = pad.leftStick.ReadValue();
                float mag = stick.magnitude;
                if (mag > 0.15f)
                {
                    float scaled = Mathf.Clamp01((mag - 0.15f) / 0.85f);
                    move = stick.normalized * scaled;
                }
                if (pad.dpad.down.wasPressedThisFrame) tacticalToggled = !tacticalToggled;
                if (pad.leftStickButton.wasPressedThisFrame) tacticalToggled = false;
                sprint |= combatHub && combatHub.Pad && combatHub.Pad.Sprint;
                jump |= pad.buttonSouth.isPressed;
                if (pad.buttonSouth.wasPressedThisFrame)
                {
                    padJump = true;
                    jumpPressed = true;
                    dashRequested = Time.unscaledTime <= secondTapUntil;
                    secondTapUntil = dashRequested ? -1 : Time.unscaledTime + DoubleTapSeconds;
                }
                jumpReleased |= pad.buttonSouth.wasReleasedThisFrame;
            }
#else
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            if (move.sqrMagnitude > 1f) move.Normalize();
            sprint = Input.GetKey(KeyCode.LeftShift);
            jump = Input.GetKey(KeyCode.Space);
            jumpPressed = Input.GetKeyDown(KeyCode.Space);
            jumpReleased = Input.GetKeyUp(KeyCode.Space);
            if (Input.GetKeyDown(KeyCode.H)) tacticalToggled = !tacticalToggled;
#endif
        }

        moveInput = move;
        sprintHeld = sprint;
        jumpHeld = jump;
        if (jumpPressed) jumpPressLatch = true;
        if (inputBlocked) ConsumeJumpLatch();
        if (jumpReleased) jumpReleaseLatch = true;
    }

    /// Debug key (F10): every MSP Rig upgrade on, or all off when they already are.
    public bool ToggleAllUpgrades()
    {
        bool on = Upgrades.ToggleAll();
        Debug.Log("[Rig] MSP Rig upgrades " + (on ? "ALL UNLOCKED" : "ALL LOCKED"));
        return on;
    }

    // Fallback used when the RigCourseStart marker is missing (matches TestArenaBuilder.RigCourseStartPos).
    static readonly Vector3 FallbackCourseStart = new Vector3(100f, 0.05f, -30f);

    void TeleportToCourse()
    {
        var start = GameObject.Find("RigCourseStart");
        if (start != null)
        {
            Debug.Log("[Rig] F9: teleporting to RigCourseStart " + start.transform.position);
            TeleportTo(start.transform.position, start.transform.rotation);
        }
        else
        {
            Debug.LogWarning("[Rig] F9: no RigCourseStart marker in the scene (regenerate TestArena); using fallback position " + FallbackCourseStart);
            TeleportTo(FallbackCourseStart, Quaternion.LookRotation(Vector3.forward, Vector3.up));
        }
    }

    public void TeleportTo(Vector3 position, Quaternion rotation)
    {
        RestoreVisualPosition();
        bool was = cc.enabled;
        cc.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        cc.enabled = was;
        Physics.SyncTransforms();
        ResetMotion();
        motor?.AdoptVelocity(Vector3.zero, 0f);
    }

    /// Sends the player flying from an explosive blast or heavy knockback without killing them.
    public void Launch(Vector3 velocity) => Launch(velocity, 9f);

    /// `minUp` is the least upward speed: a clash shove uses a small hop, a melee launch the full 9 m/s.
    public void Launch(Vector3 velocity, float minUp)
    {
        if (!enabled) return;
        RestoreVisualPosition();
        if (motor != null && motor.InCover) motor.ExitCover();
        if (owner != LocomotionProfile.Rig) HandoverToRig();
        charging = false;
        dashTimer = 0f;
        vaultTimer = 0f;
        vel = new Vector3(vel.x * 0.35f + velocity.x, Mathf.Max(velocity.y, minUp), vel.z * 0.35f + velocity.z);
        grounded = false;
        wasGrounded = false;
        coyoteTimer = 0f;
        airTime = 0f;
        lastVy = vel.y;
        launchGraceTimer = 0.12f;
        SetState(RigState.Fall);
        motor?.AdoptVelocity(PlanarVelocity, vel.y);
        if (cc != null && cc.enabled) cc.Move(Vector3.up * 0.12f);
        simPos = prevSimPos = transform.position;
        hasSimPos = true;
    }

    // =============================================================================================================
    // Simulation (FixedUpdate, 60 Hz)
    // =============================================================================================================
    void FixedUpdate()
    {
        if (cc == null || !cc.enabled) return;
        if (motor == null) motor = GetComponent<PlayerMotor>();
        float dt = Time.fixedDeltaTime;

        // Undo the visual interpolation offset; if someone else moved us meanwhile treat it as a teleport.
        if (visualApplied)
        {
            if ((transform.position - appliedVisualPos).sqrMagnitude > 1e-5f)
            {
                visualApplied = false;
                simPos = prevSimPos = transform.position;
                if (owner == LocomotionProfile.Rig && vel.sqrMagnitude > 0f) { vel = Vector3.zero; SetState(RigState.Jog); }
            }
            else RestoreVisualPosition();
        }
        else if (hasSimPos && (transform.position - simPos).sqrMagnitude > 2.25f && owner == LocomotionProfile.Rig)
        {
            // Teleported by respawn / scripts: drop stale velocity.
            vel = Vector3.zero; charging = false; dashesUsed = 0; SetState(RigState.Jog);
            simPos = prevSimPos = transform.position;
        }

        bool alive = combatant == null || combatant.Alive;
        TacticalIntent = ComputeTacticalIntent();

        UpdateOwner();

        if (owner == LocomotionProfile.Tactical)
        {
            // PlayerMotor integrates; we only keep bookkeeping and watch for ability requests.
            grounded = motor == null || motor.Grounded;
            wasGrounded = grounded;
            vel = motor != null ? motor.PlanarVelocity + Vector3.up * motor.VerticalVelocity : Vector3.zero;
            jumpPressLatch = false; jumpReleaseLatch = false;
            FacingValid = false;
            RecordSim(transform.position);
            return;
        }

        if (!alive) { moveInput = Vector2.zero; sprintHeld = false; jumpHeld = false; jumpPressLatch = false; }
        if (combatHub != null && combatHub.MovementLocked)
        {
            // Stationary strip interaction.
            moveInput = Vector2.zero; sprintHeld = false; jumpHeld = false;
            jumpPressLatch = false; jumpReleaseLatch = false; charging = false;
            if (grounded && (state == RigState.Jog || state == RigState.Sprint))
            {
                vel.x = 0f; vel.z = 0f;
                if (state != RigState.Jog) SetState(RigState.Jog);
            }
        }

        if (combatHub && combatHub.Shield && combatHub.Shield.Active)
        {
            // Mobile cover: a brisk jog in any direction and jumps stay available; sprint and charged jumps do not.
            moveInput = Vector2.ClampMagnitude(moveInput, combatHub.Shield.rigMoveInput);
            sprintHeld = charging = false;
            Vector3 horizontal = Vector3.ClampMagnitude(PlanarVelocity, combatHub.Shield.rigMaxSpeed);
            vel.x = horizontal.x;
            vel.z = horizontal.z;
        }
        Vector3 prev = transform.position;
        dodgeSkipInterp = false;
        Simulate(dt);
        RecordSim(dodgeSkipInterp ? transform.position : prev, transform.position);
    }

    // PlayerMotor runs after the Rig on each fixed tick. Share its actual
    // displacement with the same visual interpolation used during traversal.
    internal void RecordTacticalStep(Vector3 before, Vector3 after) => RecordSim(before, after);

    void RecordSim(Vector3 now) { prevSimPos = simPos = now; hasSimPos = true; }
    void RecordSim(Vector3 before, Vector3 after) { prevSimPos = before; simPos = after; hasSimPos = true; }

    void RestoreVisualPosition()
    {
        if (!visualApplied) return;
        transform.position = simPos;
        Physics.SyncTransforms();
        visualApplied = false;
    }

    void LateUpdate()
    {
        // Runs before the camera (order -30): present a position interpolated between the last two fixed steps.
        if (!interpolateVisual || !hasSimPos || cc == null || !cc.enabled) return;
        if (visualApplied && (transform.position - appliedVisualPos).sqrMagnitude > 1e-6f) return;
        if (!visualApplied && (transform.position - simPos).sqrMagnitude > 1e-6f) return; // moved by someone else this frame
        float a = Mathf.Clamp01((Time.time - Time.fixedTime) / Mathf.Max(1e-4f, Time.fixedDeltaTime));
        appliedVisualPos = Vector3.Lerp(prevSimPos, simPos, a);
        transform.position = appliedVisualPos;
        visualApplied = true;
    }

    // ---- profile ownership --------------------------------------------------------------------------------------
    bool ComputeTacticalIntent()
    {
        if (profileMode == LocomotionProfileMode.ForceRig) return false;
        if (profileMode == LocomotionProfileMode.ForceTactical) return true;
        return tacticalToggled || (motor != null && (motor.InCover || motor.IsCrouching));
    }

    void UpdateOwner()
    {
        if (motor == null) { owner = LocomotionProfile.Rig; return; }

        if (owner == LocomotionProfile.Tactical)
        {
            bool abilityRequest = jumpPressLatch && !motor.InCover && !motor.IsCrouching
                                  || (!motor.Grounded && (sprintHeld || jumpPressLatch));
            if (!TacticalIntent || abilityRequest)
                HandoverToRig();
        }
        else if (TacticalIntent && CanHandOverToTactical())
        {
            HandoverToTactical();
        }
    }

    bool CanHandOverToTactical()
    {
        if (!grounded) return false;
        if (state != RigState.Jog && state != RigState.Sprint) return false;
        if (charging || jumpPressLatch) return false;
        return PlanarSpeed <= tacticalHandoverSpeed;
    }

    void HandoverToTactical()
    {
        owner = LocomotionProfile.Tactical;
        Vector3 planar = PlanarVelocity;
        motor.AdoptVelocity(planar, vel.y);
        charging = false;
        SetState(RigState.Jog);
    }

    void HandoverToRig()
    {
        owner = LocomotionProfile.Rig;
        vel = motor != null ? motor.PlanarVelocity + Vector3.up * motor.VerticalVelocity : vel;
        grounded = motor == null || motor.Grounded;
        wasGrounded = grounded;
        coyoteTimer = grounded ? coyoteTime : 0f;
        airTime = 0f;
        dashesUsed = 0;
        SetState(grounded ? (PlanarSpeed > tuning.sprintEnterSpeed ? RigState.Sprint : RigState.Jog) : RigState.Fall);
    }

    [Tooltip("Double-tap W / A / S / D to dash in that direction (gamepad: double-tap A with the stick held).")]
    public bool keyboardDoubleTapDash = true;
    readonly float[] keyTapAt = { -10f, -10f, -10f, -10f };

#if ENABLE_INPUT_SYSTEM
    bool DoubleTapped(UnityEngine.InputSystem.Controls.KeyControl key, int i)
    {
        if (!key.wasPressedThisFrame) return false;
        bool dbl = Time.unscaledTime - keyTapAt[i] <= DoubleTapSeconds;
        keyTapAt[i] = dbl ? -10f : Time.unscaledTime;
        return dbl;
    }
#endif

    // ---- main step ------------------------------------------------------------------------------------------------
    void Simulate(float dt)
    {
        Vector3 wishDir = WishWorld(out float wishMag);
        grounded = cc.isGrounded;
        if (launchGraceTimer > 0f)
        {
            launchGraceTimer = Mathf.Max(0f, launchGraceTimer - dt);
            grounded = false;
        }
        if (grounded) coyoteTimer = coyoteTime; else coyoteTimer = Mathf.Max(0f, coyoteTimer - dt);
        dashCooldownTimer = Mathf.Max(0f, dashCooldownTimer - dt);

        bool tacticalBrake = TacticalIntent;       // Rig still owns velocity but tactical pace is wanted: slow down
        bool jumpPress = jumpPressLatch;
        bool jumpRelease = jumpReleaseLatch;
        jumpPressLatch = false; jumpReleaseLatch = false;

        // The pad reserves the counter for a second tap. Keyboard and AI keep their timed jump.
        bool doubleTap = jumpPress && dashRequested;
        bool controllerPress = jumpPress && padJump;
        dashRequested = padJump = false;
        if (doubleTap && charging)
        {
            charging = false;
            SetState(RigState.Jog);
        }
        if (jumpPress && (!controllerPress || doubleTap) && TryBeginDodge()) jumpPress = false;
        else if (doubleTap && grounded && (state == RigState.Jog || state == RigState.Sprint))
        {
            jumpPress = false;
            if (dashCooldownTimer <= 0 && (!combat || !combat.Melee.Active))
                BeginAirDash(wishDir, wishMag, true);
        }
        else if (controllerPress && !grounded && CanAirDash() &&
                 (state == RigState.Fall || state == RigState.Glide || state == RigState.ChargedJump))
        {
            BeginAirDash(wishDir, wishMag);
            jumpPress = false;
        }

        // Touch-down: this tick starts grounded while still in an airborne state (impact = last tick's vertical speed).
        if (grounded && !groundDash && IsAirborneState(state) && !(state == RigState.ChargedJump && charging))
            OnTouchDown(lastVy);

        if (combat && (state == RigState.Jog || state == RigState.Sprint || state == RigState.Fall
                || (!grounded && (state == RigState.AirDash || state == RigState.Glide || state == RigState.ChargedJump)))
            && combat.Melee.Step(dt, out Vector3 strike))
        {
            sliding = false;
            // Aerial dash strikes home in on the target's height; otherwise the controller keeps its own vertical motion.
            vel = strike + Vector3.up * (grounded ? -3.5f : combat.Melee.Homing ? combat.Melee.StepVertical : vel.y + tuning.gravity * dt);
            MoveCharacter(vel * dt);
            if (!grounded && state != RigState.Fall) SetState(RigState.Fall);
        }
        else switch (state)
        {
            case RigState.Jog:
            case RigState.Sprint:
                StepGround(dt, wishDir, wishMag, jumpPress, tacticalBrake);
                break;
            case RigState.ChargedJump:
                StepChargedJump(dt, wishDir, wishMag, jumpPress, jumpRelease);
                break;
            case RigState.AutoVault:
                StepVault(dt);
                break;
            case RigState.Fall:
                StepFall(dt, wishDir, wishMag, jumpPress);
                break;
            case RigState.Glide:
                StepGlide(dt, wishDir, wishMag, jumpPress);
                break;
            case RigState.AirDash:
                StepAirDash(dt);
                break;
            case RigState.WallRun:
                StepWallRun(dt, wishDir, wishMag, jumpPress);
                break;
            case RigState.WallClimb:
                StepWallClimb(dt, wishDir, wishMag, jumpPress);
                break;
            case RigState.RecoilFlip:
                StepRecoilFlip(dt);
                break;
            case RigState.Dodge:
                StepDodge(dt);
                break;
        }

        wasGrounded = grounded;
        lastVy = vel.y;
        UpdateFacing(wishDir, wishMag);
        if (grounded) airTime = 0f; else airTime += dt;

        // Kill plane: fell out of the world.
        if (transform.position.y < -40f)
        {
            bool was = cc.enabled;
            cc.enabled = false;
            transform.position = new Vector3(transform.position.x, 0.25f, transform.position.z);
            cc.enabled = was;
            ResetMotion();
        }
    }

    static bool IsAirborneState(RigState s)
    {
        return s == RigState.Fall || s == RigState.Glide || s == RigState.AirDash || s == RigState.ChargedJump || s == RigState.AutoVault
            || s == RigState.RecoilFlip;
    }

    Vector3 WishWorld(out float mag)
    {
        Vector2 m = moveInput;
        mag = Mathf.Clamp01(m.magnitude);
        if (mag < 0.01f) return Vector3.zero;
        float yaw = debugAimWorldYawOverride ? debugWorldYaw : (motor != null ? motor.AimYaw : transform.eulerAngles.y);
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        Vector3 w = q * new Vector3(m.x, 0f, m.y);
        w.y = 0f;
        return w.normalized;
    }

    // =============================================================================================================
    // States
    // =============================================================================================================
    void StepGround(float dt, Vector3 wishDir, float wishMag, bool jumpPress, bool tacticalBrake)
    {
        // walked off a ledge
        if (!grounded && coyoteTimer <= 0f)
        {
            SetState(RigState.Fall);
            StepFall(dt, wishDir, wishMag, jumpPress);
            return;
        }

        if (jumpPress && (grounded || coyoteTimer > 0f))
        {
            BeginCharge();
            StepChargedJump(dt, wishDir, wishMag, false, false);
            return;
        }

        bool sprintWanted = sprintHeld && wishMag > 0.25f && !tacticalBrake;

        // Auto-vault: low obstacle ahead while running
        if (grounded && wishMag > 0.3f && PlanarSpeed >= tuning.vaultMinSpeed && TryBeginVault())
        {
            StepVault(dt);
            return;
        }

        // Wall interactions from the ground
        if (grounded && wishMag > 0.3f && !tacticalBrake)
        {
            if (sprintHeld && PlanarSpeed >= tuning.wallRunMinSpeed * 0.8f && TryFindFrontWall(wishDir, out var wh) && IntentIntoWall(wishDir, wh.normal) > 0.35f)
            {
                BeginWallRun(wh.normal);
                StepWallRun(dt, wishDir, wishMag, false);
                return;
            }
            if (autoWallClimb && !sprintHeld && TryFindFrontWall(wishDir, out var ch) && IntentIntoWall(wishDir, ch.normal) > 0.6f)
            {
                wallPushTimer += dt;
                if (wallPushTimer >= wallClimbHoldTime)
                {
                    BeginWallClimb(ch.normal);
                    StepWallClimb(dt, wishDir, wishMag, false);
                    return;
                }
            }
            else wallPushTimer = 0f;
        }
        else wallPushTimer = 0f;

        // ground velocity
        Vector3 h = new Vector3(vel.x, 0f, vel.z);
        float topTarget = sprintWanted ? MaxSprintSpeed : tuning.jogSpeed;
        float target = wishMag > 0.05f ? topTarget * Mathf.Clamp01(wishMag) : 0f;
        if (tacticalBrake) target = Mathf.Min(target, tacticalBrakeTargetSpeed);
        WishMagnitude = wishMag; WishDirection = wishDir;
        UpdateSlide(h, wishDir, wishMag, sprintWanted, tacticalBrake);
        if (sliding)
            h = SlideStep(h, wishDir, wishMag, dt);
        else
            h = SteerAndAccelerate(h, wishDir, wishMag, target, tuning.groundAcceleration * Mul.acceleration, tuning.groundDeceleration,
                                   tuning.groundTurnRate, dt);

        vel.x = h.x; vel.z = h.z;
        vel.y = grounded ? -3.5f : vel.y + tuning.gravity * dt;

        MoveCharacter(vel * dt);
        SnapToGround();

        float sp = PlanarSpeed;
        RigState want = (sprintWanted && sp >= tuning.sprintEnterSpeed) || (sp > tuning.jogSpeed * 1.25f && sprintHeld && wishMag > 0.25f)
            ? RigState.Sprint : RigState.Jog;
        if (want != state) SetState(want);
    }

    // ---- sprint slide-out -----------------------------------------------------------------------------------------
    // Let go of the stick (or flip it) at speed and the Rig skids on its heels, shedding momentum over several metres.
    void UpdateSlide(Vector3 h, Vector3 wishDir, float wishMag, bool sprintWanted, bool tacticalBrake)
    {
        float sp = h.magnitude;
        if (!sliding)
        {
            if (!grounded || tacticalBrake || sp < tuning.slideMinSpeed) return;
            if (state != RigState.Sprint && sp < tuning.jogSpeed * 1.5f) return;
            bool released = wishMag < 0.15f;
            bool reversing = wishMag >= 0.15f && Vector3.Dot(h / sp, wishDir) < -0.6f;
            if (!released && !reversing) return;
            sliding = true;
            slideEntrySpeed = sp;
            slideStart = Time.time;
            SlideCount++;
            return;
        }
        // Leave the slide: speed gone, airborne, or the stick pushes along the slide heading to run out of it.
        bool rerun = wishMag > 0.5f && sp > 0.5f && Vector3.Dot(h / sp, wishDir) > 0.55f && Time.time - slideStart > 0.18f;
        // Held the stick the other way and the slide has bled enough speed: hand back to normal steering so it can turn around.
        bool turnAround = wishMag > 0.5f && sp < slideEntrySpeed * 0.4f;
        if (!grounded || sp < tuning.slideExitSpeed || rerun || turnAround || tacticalBrake) sliding = false;
    }

    Vector3 SlideStep(Vector3 h, Vector3 wishDir, float wishMag, float dt)
    {
        float sp = h.magnitude;
        if (sp < 0.01f) return Vector3.zero;
        float t = Mathf.Clamp01(1f - sp / Mathf.Max(1f, slideEntrySpeed));
        float decel = Mathf.Lerp(tuning.slideDecelStart, tuning.slideDecelEnd, t * t);
        Vector3 dir = h / sp;
        // A little steering so the slide can be aimed, never enough to carve a turn.
        if (wishMag > 0.3f)
            dir = Vector3.RotateTowards(dir, wishDir, tuning.slideSteerRate * Mathf.Deg2Rad * dt * wishMag, 0f);
        return dir * Mathf.Max(0f, sp - decel * dt);
    }

    void BeginCharge()
    {
        charging = true;
        chargeTimer = 0f;
        chargeEntrySpeed = PlanarSpeed;
        SetState(RigState.ChargedJump);
    }

    void StepChargedJump(float dt, Vector3 wishDir, float wishMag, bool jumpPress, bool jumpRelease)
    {
        if (charging)
        {
            // Waiting for a possible second tap must not increase jump height.
            if (jumpHeld || chargeTimer == 0) chargeTimer += dt;
            // Preserve momentum: horizontal speed bleeds toward chargeCarryAtFull of entry speed, never to zero.
            float f = Mathf.Clamp01(chargeTimer / Mathf.Max(0.01f, tuning.maxChargeTime));
            float carry = Mathf.Lerp(1f, Mathf.Clamp01(tuning.chargeCarryAtFull), f);
            float targetSpeed = Mathf.Max(chargeEntrySpeed * carry, Mathf.Min(chargeEntrySpeed, 0.5f));
            // Let a standing charge build a run-up and a moving charge steer into launch.
            Vector3 h = PlanarVelocity;
            float brake = chargeEntrySpeed * (1f - carry) / Mathf.Max(0.05f, tuning.maxChargeTime) + 2f;
            if (wishMag > 0.05f)
            {
                float runUp = (sprintHeld ? MaxSprintSpeed : tuning.jogSpeed) * carry * wishMag;
                h = SteerAndAccelerate(h, wishDir, wishMag, Mathf.Max(targetSpeed, runUp),
                    tuning.groundAcceleration * Mul.acceleration, brake, tuning.groundTurnRate, dt);
            }
            else if (h.magnitude > targetSpeed)
                h = Vector3.MoveTowards(h, h.normalized * targetSpeed, brake * dt);
            vel.x = h.x; vel.z = h.z;
            vel.y = grounded ? -3.5f : vel.y + tuning.gravity * dt;
            MoveCharacter(vel * dt);
            SnapToGround();

            bool release = (jumpRelease || !jumpHeld) && Time.unscaledTime > secondTapUntil;
            if (!grounded && coyoteTimer <= 0f) { charging = false; SetState(RigState.Fall); return; }   // slid off an edge
            if (release || chargeTimer >= tuning.maxChargeTime)    // auto-release at peak charge (spec 4.1 #3)
                LaunchSuperJump();
            return;
        }

        // ascent after launch: air control, abilities
        AirAbilities(dt, wishDir, wishMag, jumpPress);
    }

    void LaunchSuperJump()
    {
        float f = Mathf.Clamp01(chargeTimer / Mathf.Max(0.01f, tuning.maxChargeTime));
        // A quick tap clears a curb. Reserve most of the height for a deliberate wind-up.
        float power = Mathf.InverseLerp(0.08f, 1f, f);
        float height = Mathf.Lerp(tuning.minJumpHeight, tuning.maxJumpHeight, power * Mathf.Lerp(0.55f, 1f, power)) * Mul.jump;
        float g = -tuning.gravity * tuning.ascentGravityScale;
        vel.y = Mathf.Sqrt(2f * g * height) - 0.5f * g * Time.fixedDeltaTime;
        charging = false;
        launchTime = Time.time;
        LaunchCount++;
        dashesUsed = 0;
        airTime = 0f;
        grounded = false; coyoteTimer = 0f;
        characterAnim?.Jump();
        SuperJumpLaunched?.Invoke(f, transform.position, height);
        // first airborne move: keep horizontal velocity untouched (never zeroed)
        MoveCharacter(vel * Time.fixedDeltaTime);
    }

    void StepFall(float dt, Vector3 wishDir, float wishMag, bool jumpPress)
    {
        AirAbilities(dt, wishDir, wishMag, jumpPress);
    }

    /// Shared airborne logic for Fall + the ascent of ChargedJump.
    void AirAbilities(float dt, Vector3 wishDir, float wishMag, bool jumpPress)
    {
        bool ascending = state == RigState.ChargedJump;

        // Air dash: jump press in the air (A / Space)
        if (jumpPress && CanAirDash() && (!ascending || Time.time - launchTime > 0.12f))
        {
            BeginAirDash(wishDir, wishMag);
            StepAirDash(dt);
            return;
        }

        // Walls
        if (!grounded && sprintHeld && wishMag > 0.3f && PlanarSpeed >= tuning.wallRunMinSpeed * 0.75f)
        {
            if (TryFindFrontWall(wishDir, out var wh) && IntentIntoWall(wishDir, wh.normal) > 0.35f)
            { BeginWallRun(wh.normal); StepWallRun(dt, wishDir, wishMag, false); return; }
            if (TryFindSideWall(wishDir, out var sh))
            { BeginWallRun(sh.normal); StepWallRun(dt, wishDir, wishMag, false); return; }
        }
        if (!grounded && autoWallClimb && !sprintHeld && wishMag > 0.3f && vel.y < 2f && TryFindFrontWall(wishDir, out var ch) && IntentIntoWall(wishDir, ch.normal) > 0.6f)
        {
            BeginWallClimb(ch.normal);
            StepWallClimb(dt, wishDir, wishMag, false);
            return;
        }

        // Glide: sprint active, falling (or at apex)
        if (sprintHeld && (wishMag > 0.15f || PlanarSpeed > 4f) && airTime > 0.15f && vel.y <= tuning.glideEntryVerticalSpeed)
        {
            SetState(RigState.Glide);
            StepGlide(dt, wishDir, wishMag, false);
            return;
        }

        // Plain airborne motion
        Vector3 h = new Vector3(vel.x, 0f, vel.z);
        h = AirSteer(h, wishDir, wishMag, tuning.airTurnRate, dt, false);
        vel.x = h.x; vel.z = h.z;
        float gravityScale = vel.y > 0f ? tuning.ascentGravityScale : tuning.descentGravityScale;
        vel.y = Mathf.Max(tuning.terminalFallSpeed, vel.y + tuning.gravity * gravityScale * dt);
        MoveCharacter(vel * dt);

        if (state == RigState.ChargedJump && vel.y <= 0f) SetState(RigState.Fall);
    }

    void StepGlide(float dt, Vector3 wishDir, float wishMag, bool jumpPress)
    {
        if (grounded) return; // OnTouchDown already switched state next tick

        if (jumpPress && CanAirDash())
        {
            BeginAirDash(wishDir, wishMag);
            StepAirDash(dt);
            return;
        }
        if (!sprintHeld) { SetState(RigState.Fall); StepFall(dt, wishDir, wishMag, false); return; }

        if (wishMag > 0.3f && PlanarSpeed >= tuning.wallRunMinSpeed * 0.75f)
        {
            if (TryFindFrontWall(wishDir, out var wh) && IntentIntoWall(wishDir, wh.normal) > 0.35f)
            { BeginWallRun(wh.normal); StepWallRun(dt, wishDir, wishMag, false); return; }
            if (TryFindSideWall(wishDir, out var sh))
            { BeginWallRun(sh.normal); StepWallRun(dt, wishDir, wishMag, false); return; }
        }

        Vector3 h = new Vector3(vel.x, 0f, vel.z);
        h = AirSteer(h, wishDir, wishMag, tuning.glideTurnRate, dt, true);
        float sink = tuning.glideSinkSpeed / Mathf.Max(0.1f, Mul.glideDistance);
        vel.x = h.x; vel.z = h.z;
        vel.y = Mathf.MoveTowards(vel.y, -sink, tuning.glideVerticalResponse * dt);
        MoveCharacter(vel * dt);
    }

    bool CanAirDash()
    {
        return dashesUsed < AirDashesAllowed && dashCooldownTimer <= 0f && !grounded;
    }

    void BeginAirDash(Vector3 wishDir, float wishMag, bool onGround = false)
    {
        groundDash = onGround;
        Vector3 h = PlanarVelocity;
        float pre = h.magnitude;
        Vector3 dir = wishMag > 0.2f ? wishDir : (pre > 1f ? h / pre : Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized);
        dashDir = dir;

        // A dash just before touching down snaps to MaxSprintSpeed (spec 4.1 #2).
        bool snap = !onGround && vel.y < 0f && HeightAboveGround() <= tuning.landingSnapHeight;
        dashExitSpeed = snap ? MaxSprintSpeed : Mathf.Max(pre, Mathf.Min(tuning.airDashExitSpeed, MaxSprintSpeed));
        // Ramp in and out over a quarter of the burst. The trapezoid area is the
        // configured distance, even when entering at a different speed to the exit.
        dashEntrySpeed = pre;
        float mean = tuning.airDashDistance * Mul.airDashDistance / DashDuration;
        dashPeakSpeed = Mathf.Max(0f, (mean - DashRamp * 0.5f * (pre + dashExitSpeed)) / (1f - DashRamp));
        dashTimer = DashDuration;
        if (!onGround) dashesUsed++;
        vel.y = 0f; // Redirect upward thrust too, so an ascent dash cannot extend the jump by many stories.
        SetState(RigState.AirDash);
        AirDashed?.Invoke(dashesUsed, dir, snap);
    }

    float DashTravel(float t)
    {
        float rise = Mathf.Min(t, DashRamp);
        float fall = Mathf.Max(0f, t - (1f - DashRamp));
        float cruise = t - rise - fall;
        return DashDuration * (rise * Mathf.Lerp(dashEntrySpeed, dashPeakSpeed, rise / (2f * DashRamp))
            + cruise * dashPeakSpeed + fall * Mathf.Lerp(dashPeakSpeed, dashExitSpeed, fall / (2f * DashRamp)));
    }

    void StepAirDash(float dt)
    {
        if (grounded && !groundDash)
        {
            // touched down mid-dash: keep the dash heading at exit speed
            Vector3 hv = dashDir * dashExitSpeed;
            vel.x = hv.x; vel.z = hv.z;
            dashTimer = 0f;
            return; // OnTouchDown handles the state on the next tick via grounded flag
        }
        float t = DashProgress;
        dashTimer = Mathf.Max(0f, dashTimer - dt);
        float u = DashProgress;
        float speed = (DashTravel(u) - DashTravel(t)) / dt;
        Vector3 d = dashDir * speed;
        vel.x = d.x; vel.z = d.z;
        if (groundDash) vel.y = -3.5f;
        MoveCharacter(vel * dt);

        if (dashTimer <= 0.00001f)
        {
            Vector3 hv = dashDir * dashExitSpeed;
            vel.x = hv.x; vel.z = hv.z;
            dashCooldownTimer = tuning.airDashCooldown;
            if (groundDash)
                SetState(grounded ? RigState.Jog : RigState.Fall);
            else if (sprintHeld && vel.y <= tuning.glideEntryVerticalSpeed) SetState(RigState.Glide);
            else SetState(RigState.Fall);
        }
    }

    // ---- recoil backflip (spec 2.2) --------------------------------------------------------------------------------
    /// Heavy launcher fired while airborne: forward momentum is cancelled (velocity becomes a small drift opposite the
    /// aim), upward speed is capped and gravity is boosted so the character is forced to land. Air dash, glide and
    /// wall contact are locked out until touchdown. Returns false when it does not apply.
    public bool TryRecoilBackflip(Vector3 aimDirection)
    {
        if (cc == null || !cc.enabled || owner != LocomotionProfile.Rig) return false;
        if (grounded || state == RigState.RecoilFlip || state == RigState.Dodge || state == RigState.WallRun || state == RigState.WallClimb) return false;
        float height = HeightAboveGround();
        if (height < tuning.recoilMinHeight) return false;
        float fall = Mathf.Sqrt(2f * Mathf.Min(height, 60f) / Mathf.Max(1f, -tuning.gravity * tuning.recoilGravityScale));
        recoilFlipDuration = Mathf.Clamp(fall, tuning.recoilFlipDurationRange.x, tuning.recoilFlipDurationRange.y);
        Vector3 flat = Vector3.ProjectOnPlane(aimDirection, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        flat.Normalize();
        Vector3 back = -flat * tuning.recoilBackSpeed;
        vel = new Vector3(back.x, Mathf.Min(vel.y, tuning.recoilMaxUpSpeed), back.z);
        charging = false;
        dashTimer = 0f;
        recoilStartTime = Time.time;
        RecoilFlips++;
        SetState(RigState.RecoilFlip);
        RecoilFlipped?.Invoke();
        return true;
    }

    void StepRecoilFlip(float dt)
    {
        if (grounded) return;   // OnTouchDown on the next tick ends the state
        vel.y = Mathf.Max(tuning.terminalFallSpeed, vel.y + tuning.gravity * tuning.recoilGravityScale * dt);
        MoveCharacter(vel * dt);
    }

    // ---- dodge (spec 2.1) ------------------------------------------------------------------------------------------
    bool TryBeginDodge()
    {
        if (combatant == null || !combatant.Alive || Time.time < dodgeCooldownUntil || cc == null || !cc.enabled) return false;
        switch (state)
        {
            case RigState.Jog: case RigState.Sprint: case RigState.Fall: case RigState.Glide: case RigState.AirDash: break;
            case RigState.ChargedJump: if (charging) return false; break;     // the launch ascent counts as airborne, the ground charge does not
            default: return false;
        }
        if (combatHub != null && combatHub.MovementLocked) return false;
        if (!RigThreat.TryGetImminent(combatant, DodgeWindow, out var th)) return false;

        RigThreat.MarkDodged(th.attacker, th.victim, th.impactTime);
        Vector3 attackerPos = th.attacker.transform.position;
        dodgeAttackerPos = attackerPos;
        dodgeHasDest = FindCounterPosition(th, out dodgeDest, out bool behind);
        LastDodgeCounter = dodgeHasDest && behind;
        dodgeStart = Time.time;
        dodgeBlinked = false;
        dodgeCooldownUntil = Time.time + tuning.dodgeCooldown;
        charging = false; dashTimer = 0f;
        float iframes = Mathf.Max(tuning.dodgeDuration, th.impactTime - Time.time + tuning.dodgeIFrameTail);
        combatant.GrantInvulnerability(iframes);
        CounterTarget = th.attacker;
        counterUntil = Time.time + tuning.dodgeCounterWindow;
        Dodges++;
        SetState(RigState.Dodge);
        return true;
    }

    /// Picks where the Rig reappears: behind the attacker's back when there is room, otherwise a side-step clear of the
    /// incoming line. `behind` reports whether the position is the counter-position; the return value whether any
    /// destination was found.
    bool FindCounterPosition(in RigThreat.Incoming th, out Vector3 dest, out bool behind)
    {
        Vector3 a = th.attacker.transform.position;
        Vector3 fwd = Vector3.ProjectOnPlane(th.attacker.transform.forward, Vector3.up);
        if (fwd.sqrMagnitude < 0.01f) fwd = th.attackerForward;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(a - transform.position, Vector3.up);
        fwd.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, fwd);
        float d = tuning.dodgeCounterDistance;
        Vector3[] offsets = { -fwd * d, -fwd * d + side * d * 0.8f, -fwd * d - side * d * 0.8f, -fwd * d * 1.6f };
        foreach (var o in offsets)
            if (TryStandAt(a + o, out dest)) { behind = true; return true; }

        Vector3 toMe = Vector3.ProjectOnPlane(transform.position - a, Vector3.up);
        Vector3 perp = Vector3.Cross(Vector3.up, toMe.sqrMagnitude > 0.01f ? toMe.normalized : fwd);
        foreach (float sign in new[] { 1f, -1f })
            if (TryStandAt(transform.position + perp * sign * 2.4f, out dest)) { behind = false; return true; }
        dest = transform.position; behind = false;
        return false;
    }

    readonly Collider[] standBuf = new Collider[16];

    /// True when the capsule fits at the flat position (ground-snapped). Combatants and loose bodies do not block.
    bool TryStandAt(Vector3 flat, out Vector3 pos)
    {
        pos = flat;
        // Probe from chest height of the spot so a ceiling above a low room is never mistaken for the floor.
        if (!CastFiltered(new Vector3(flat.x, flat.y + 1.0f, flat.z), Vector3.down, 3f, 0.1f, out var ground) || ground.normal.y < 0.6f) return false;
        pos = new Vector3(flat.x, grounded ? ground.point.y : Mathf.Max(ground.point.y, transform.position.y), flat.z);
        float r = Mathf.Max(0.05f, cc.radius - 0.03f);
        float half = Mathf.Max(r, cc.height * 0.5f - 0.04f);
        Vector3 c = pos + cc.center + Vector3.up * 0.06f;
        int n = Physics.OverlapCapsuleNonAlloc(c + Vector3.up * (half - r), c - Vector3.up * (half - r), r, standBuf,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var col = standBuf[i];
            if (col == null || col.transform.IsChildOf(transform)) continue;
            if (col.GetComponentInParent<Combatant>() != null) continue;
            if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) continue;
            return false;
        }
        return true;
    }

    void StepDodge(float dt)
    {
        float t = Time.time - dodgeStart;
        if (!dodgeBlinked && t >= tuning.dodgeBlinkTime)
        {
            dodgeBlinked = true;
            if (dodgeHasDest)
            {
                bool was = cc.enabled;
                cc.enabled = false;
                transform.position = dodgeDest;
                cc.enabled = was;
                Physics.SyncTransforms();
                dodgeSkipInterp = true;
            }
            dodgeFacing = true;
            dodgeFaceUntil = dodgeStart + tuning.dodgeDuration + 0.25f;   // keep looking at the attacker for the counter
            Dodged?.Invoke(CounterTarget, transform.position);
        }
        // horizontal momentum is untouched (no steering, no drag); only gravity acts
        if (grounded && vel.y <= 0f) vel.y = -3.5f;
        else vel.y = Mathf.Max(tuning.terminalFallSpeed, vel.y + tuning.gravity * dt);
        MoveCharacter(vel * dt);
        if (grounded && !wasGrounded)
        {
            // Touched down mid-dodge (OnTouchDown is skipped because Dodge is not an airborne state): keep the landing effects
            // and the air-dash reset.
            float impact = Mathf.Max(0f, -lastVy);
            dashesUsed = 0;
            if (impact > 3.8f) characterAnim?.Land(impact);
            NotifyLanding(impact);
        }
        if (t < tuning.dodgeDuration) return;

        if (grounded)
        {
            dashesUsed = 0;
            bool sprintingOn = sprintHeld && PlanarSpeed > tuning.sprintEnterSpeed * 0.8f;
            SetState(sprintingOn || PlanarSpeed > tuning.jogSpeed * 1.25f ? RigState.Sprint : RigState.Jog);
        }
        else SetState(RigState.Fall);
    }

    // ---- vault ----------------------------------------------------------------------------------------------------
    bool TryBeginVault()
    {
        Vector3 h = PlanarVelocity;
        float sp = h.magnitude;
        if (sp < 0.1f) return false;
        Vector3 dir = h / sp;
        float feetY = transform.position.y;
        float lookahead = Mathf.Clamp(sp * 0.38f + cc.radius + 0.3f, 1.0f, 9f);
        float rayY = feetY + Mathf.Max(cc.stepOffset + 0.12f, 0.5f);
        Vector3 origin = new Vector3(transform.position.x, rayY, transform.position.z);

        if (!CastFiltered(origin, dir, lookahead, 0.12f, out var hit)) return false;
        if (Mathf.Abs(hit.normal.y) > 0.5f) return false;
        if (Vector3.Dot(-hit.normal, dir) < 0.35f) return false;

        // top of the obstacle
        Vector3 topOrigin = hit.point + dir * 0.18f + Vector3.up * (tuning.maxVaultHeight + 1.2f);
        if (!CastFiltered(topOrigin, Vector3.down, tuning.maxVaultHeight + 1.2f + 0.3f, 0f, out var top)) return false;
        float H = top.point.y - feetY;
        if (H <= cc.stepOffset + 0.04f || H > tuning.maxVaultHeight) return false;

        // headroom: nothing at body height above the obstacle ahead
        Vector3 headOrigin = new Vector3(transform.position.x, feetY + H + tuning.vaultClearance + 0.5f, transform.position.z);
        if (CastFiltered(headOrigin, dir, hit.distance + 0.4f, 0.15f, out _)) return false;

        float g = -tuning.gravity;
        float rise = H + tuning.vaultClearance;
        float vy0 = Mathf.Sqrt(2f * g * rise) * 1.04f;
        // time until feet are above the obstacle on the way up
        float need = H + 0.05f;
        float disc = Mathf.Max(0f, vy0 * vy0 - 2f * g * need);
        float tClear = (vy0 - Mathf.Sqrt(disc)) / g;
        float distToFace = hit.distance;
        // sphere-cast distance is measured from the axis minus the 0.12 probe radius; launch once the capsule edge is within reach
        if (distToFace + 0.12f - cc.radius > sp * tClear + 0.05f) return false; // not close enough yet

        vel.y = vy0;
        vaultTimer = 0f;
        grounded = false; coyoteTimer = 0f;
        SetState(RigState.AutoVault);
        characterAnim?.Jump();
        AutoVaulted?.Invoke(H);
        return true;
    }

    void StepVault(float dt)
    {
        vaultTimer += dt;
        // no steering, no drag: horizontal velocity is untouched (hurdle without speed loss)
        vel.y = Mathf.Max(tuning.terminalFallSpeed, vel.y + tuning.gravity * dt);
        MoveCharacter(vel * dt);
        if (vaultTimer > 1.5f) SetState(RigState.Fall);
    }

    // ---- walls ----------------------------------------------------------------------------------------------------
    float IntentIntoWall(Vector3 wishDir, Vector3 n)
    {
        Vector3 np = new Vector3(n.x, 0f, n.z);
        if (np.sqrMagnitude < 1e-4f) return 0f;
        return Vector3.Dot(wishDir, -np.normalized);
    }

    bool IsSheerWall(RaycastHit h)
    {
        return Mathf.Abs(h.normal.y) < 0.3f;
    }

    Vector3 ChestOrigin() { return transform.position + Vector3.up * Mathf.Max(0.9f, cc.height * 0.55f); }

    /// A tall vertical surface in the intended travel direction (not a low obstacle: also present at wallMinHeight).
    bool TryFindFrontWall(Vector3 wishDir, out RaycastHit hit)
    {
        hit = default;
        Vector3 dir = wishDir;
        if (dir.sqrMagnitude < 0.01f) return false;
        float reach = tuning.wallProbeDistance + cc.radius;
        if (!CastFiltered(ChestOrigin(), dir, reach, 0.1f, out hit)) return false;
        if (!IsSheerWall(hit)) return false;
        Vector3 high = transform.position + Vector3.up * tuning.wallMinHeight;
        return CastFiltered(high, -new Vector3(hit.normal.x, 0f, hit.normal.z).normalized, reach + 0.4f, 0.05f, out _);
    }

    /// Wall beside us while airborne for a horizontal run: velocity must run roughly along it.
    bool TryFindSideWall(Vector3 wishDir, out RaycastHit hit)
    {
        hit = default;
        Vector3 h = PlanarVelocity;
        if (h.sqrMagnitude < 1f) return false;
        Vector3 fwd = h.normalized;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float reach = tuning.wallProbeDistance + cc.radius;
        for (int s = -1; s <= 1; s += 2)
        {
            if (!CastFiltered(ChestOrigin(), right * s, reach, 0.1f, out var sh)) continue;
            if (!IsSheerWall(sh)) continue;
            if (Mathf.Abs(Vector3.Dot(fwd, sh.normal)) > 0.45f) continue;   // running into it head-on is the front-wall case
            // stick must not be pushing away from the wall
            if (wishDir.sqrMagnitude > 0.01f && Vector3.Dot(wishDir, sh.normal) > 0.55f) continue;
            hit = sh;
            return true;
        }
        return false;
    }

    void BeginWallRun(Vector3 normal)
    {
        wallNormal = new Vector3(normal.x, 0f, normal.z).normalized;
        wallSpeed = Mathf.Max(PlanarSpeed, tuning.wallRunMinSpeed);
        wallSpeed = Mathf.Min(wallSpeed, Mathf.Max(MaxSprintSpeed, PlanarSpeed));
        wallRunElapsed = 0f;
        wallRunDir = Vector3.up;
        dashesUsed = 0;              // wall contact refreshes air dashes
        charging = false;
        SetState(RigState.WallRun);
    }

    void StepWallRun(float dt, Vector3 wishDir, float wishMag, bool jumpPress)
    {
        wallRunElapsed += dt;

        // keep contact: re-probe toward the wall
        bool contact = CastFiltered(ChestOrigin(), -wallNormal, tuning.wallProbeDistance + cc.radius + 0.25f, 0.1f, out var wh) && IsSheerWall(wh);
        if (contact) wallNormal = new Vector3(wh.normal.x, 0f, wh.normal.z).normalized;

        if (jumpPress) { WallJump(); return; }

        // top-out: no wall at head height any more while climbing
        bool headContact = CastFiltered(transform.position + Vector3.up * (cc.height - 0.15f), -wallNormal, tuning.wallProbeDistance + cc.radius + 0.35f, 0.05f, out _);
        if (!sprintHeld || wallSpeed < tuning.wallRunMinSpeed * 0.6f || wallRunElapsed > tuning.wallRunMaxDuration)
        { ExitWall(false); return; }
        if (!contact || !headContact)
        { ExitWall(wallRunDir.y > 0.3f); return; }

        // direction on the wall plane from the stick: into the wall = up, along the wall = sideways
        Vector3 tangent = Vector3.Cross(Vector3.up, wallNormal).normalized;
        if (wishMag > 0.2f)
        {
            float a = Mathf.Clamp01(Vector3.Dot(wishDir, -wallNormal));
            float b = Vector3.Dot(wishDir, tangent);
            Vector3 v = Vector3.up * a + tangent * b;
            if (v.sqrMagnitude > 0.01f) wallRunDir = Vector3.Slerp(wallRunDir, v.normalized, 1f - Mathf.Exp(-14f * dt)).normalized;
        }
        wallSpeed = Mathf.Max(0f, wallSpeed - tuning.wallRunSpeedDecay * dt);

        Vector3 wv = wallRunDir * wallSpeed - wallNormal * 1.5f;
        vel = wv;
        MoveCharacter(vel * dt);

        // bumped a ceiling / overhang while running up: let go and fall rather than grinding against it
        if ((lastMoveFlags & CollisionFlags.Above) != 0 && wallRunDir.y > 0.3f) { ExitWall(false); vel.y = 0f; return; }

        if (grounded && wallRunDir.y < 0.2f)     // ran along a wall at ground level: it's just sprinting
        {
            Vector3 hv = new Vector3(vel.x, 0f, vel.z);
            vel.x = hv.x; vel.z = hv.z; vel.y = -3.5f;
            SetState(RigState.Sprint);
        }
    }

    void ExitWall(bool topOut)
    {
        if (topOut)
        {
            // pop over the lip carrying the run's momentum upward and a push onto the roof
            float up = Mathf.Max(wallSpeed * 0.55f, MantleUpSpeed());
            Vector3 fwd = -wallNormal * Mathf.Max(5f, wallSpeed * 0.3f);
            vel = new Vector3(fwd.x, up, fwd.z);
        }
        else
        {
            vel = wallRunDir * wallSpeed;   // keep the run's velocity (never zeroed)
        }
        SetState(RigState.Fall);
    }

    /// Upward speed that lifts the feet from head-height-below-the-lip to just above the ledge (cc.height + margin).
    float MantleUpSpeed()
    {
        return Mathf.Sqrt(2f * -tuning.gravity * (cc.height + 0.35f));
    }

    void WallJump()
    {
        Vector3 along = Vector3.ProjectOnPlane(wallRunDir * wallSpeed, wallNormal);
        Vector3 h = new Vector3(along.x, 0f, along.z) + wallNormal * tuning.wallJumpSpeed;
        vel = new Vector3(h.x, Mathf.Max(8f, along.y * 0.5f + 8f), h.z);
        dashesUsed = 0;
        launchTime = Time.time;
        WallJumped?.Invoke(transform.position, wallNormal);
        characterAnim?.Jump();
        SetState(RigState.Fall);
    }

    void BeginWallClimb(Vector3 normal)
    {
        wallNormal = new Vector3(normal.x, 0f, normal.z).normalized;
        dashesUsed = 0;
        charging = false;
        vel = Vector3.zero;       // precision climb: this one is meant to be slow
        SetState(RigState.WallClimb);
    }

    void StepWallClimb(float dt, Vector3 wishDir, float wishMag, bool jumpPress)
    {
        bool contact = CastFiltered(ChestOrigin(), -wallNormal, tuning.wallProbeDistance + cc.radius + 0.25f, 0.1f, out var wh) && IsSheerWall(wh);
        if (contact) wallNormal = new Vector3(wh.normal.x, 0f, wh.normal.z).normalized;

        if (jumpPress) { wallRunDir = Vector3.up; wallSpeed = 0f; WallJump(); return; }

        float into = wishMag > 0.2f ? Vector3.Dot(wishDir, -wallNormal) : 0f;
        if (!contact || into < 0.15f)
        {
            // let go: fall away from the wall
            DebugWallExit = "climb: contact=" + contact + " into=" + into.ToString("0.00") + " wishMag=" + wishMag.ToString("0.00") + " n=" + wallNormal;
            vel = wallNormal * 1.5f;
            SetState(RigState.Fall);
            return;
        }
        bool headContact = CastFiltered(transform.position + Vector3.up * (cc.height - 0.1f), -wallNormal, tuning.wallProbeDistance + cc.radius + 0.35f, 0.05f, out _);
        if (!headContact)
        {
            DebugWallExit = "climb: mantle at y=" + transform.position.y.ToString("0.00");
            // mantle over the lip
            vel = new Vector3(-wallNormal.x * 3.5f, MantleUpSpeed(), -wallNormal.z * 3.5f);
            SetState(RigState.Fall);
            return;
        }

        Vector3 tangent = Vector3.Cross(Vector3.up, wallNormal).normalized;
        float side = Vector3.Dot(wishDir, tangent) * wishMag;
        vel = Vector3.up * (tuning.wallClimbSpeed * Mathf.Clamp01(into)) + tangent * (side * tuning.wallClimbSideSpeed) - wallNormal * 1.0f;
        MoveCharacter(vel * dt);
        if ((lastMoveFlags & CollisionFlags.Above) != 0) { DebugWallExit = "climb: ceiling"; vel = wallNormal * 1.5f; SetState(RigState.Fall); return; }

        if (grounded && vel.y <= 0.01f) SetState(RigState.Jog);
    }

    // ---- landing --------------------------------------------------------------------------------------------------
    public void NotifyLanding(float speed)
    {
        Landed?.Invoke(speed, speed >= tuning.heavyLandingSpeed, transform.position);
    }

    public bool TryLandingSurface(out RaycastHit hit)
        => CastFiltered(transform.position + Vector3.up * 0.35f, Vector3.down, 0.8f, 0f, out hit);

    void OnTouchDown(float impactVy)
    {
        float impact = Mathf.Max(0f, -impactVy);
        dashesUsed = 0;
        charging = false;
        dashTimer = 0f;

        // horizontal momentum is kept. If a dash was snapped just before touch down, the exit speed is MaxSprintSpeed.
        if (state == RigState.AirDash)
        {
            Vector3 hv = dashDir * dashExitSpeed;
            vel.x = hv.x; vel.z = hv.z;
        }
        vel.y = -3.5f;
        if (impact > 3.8f) characterAnim?.Land(impact);
        NotifyLanding(impact);

        bool sprintingOn = sprintHeld && PlanarSpeed > tuning.sprintEnterSpeed * 0.8f;
        SetState(sprintingOn || PlanarSpeed > tuning.jogSpeed * 1.25f ? RigState.Sprint : RigState.Jog);
        // Sprint without sprint input decays naturally via ground deceleration (StepGround demotes to Jog).
    }

    // ---- movement helpers -----------------------------------------------------------------------------------------
    Vector3 SteerAndAccelerate(Vector3 h, Vector3 wishDir, float wishMag, float target, float accel, float decel, float turnRate, float dt)
    {
        float sp = h.magnitude;
        if (wishMag > 0.05f)
        {
            Vector3 dir = sp > 0.5f
                ? Vector3.RotateTowards(h / sp, wishDir, turnRate * Mathf.Deg2Rad * dt, 0f)
                : wishDir;
            sp = sp < target ? Mathf.Min(target, sp + accel * dt) : Mathf.Max(target, sp - decel * dt);
            return dir * sp;
        }
        if (sp > 0.001f)
        {
            float ns = Mathf.Max(0f, sp - decel * dt);
            return ns < 0.02f ? Vector3.zero : h / sp * ns;
        }
        return Vector3.zero;
    }

    Vector3 AirSteer(Vector3 h, Vector3 wishDir, float wishMag, float turnRate, float dt, bool gliding)
    {
        float sp = h.magnitude;
        if (wishMag > 0.05f)
        {
            Vector3 dir = sp > 0.5f ? Vector3.RotateTowards(h / sp, wishDir, turnRate * Mathf.Deg2Rad * dt, 0f) : wishDir;
            float floor = gliding ? tuning.glideMinSpeed * 0.6f : tuning.jogSpeed;
            if (sp < floor) sp = Mathf.Min(floor, sp + tuning.airAcceleration * Mul.acceleration * dt);
            h = dir * sp;
        }
        if (gliding && tuning.glideSpeedDecay > 0f && sp > tuning.glideMinSpeed)
        {
            sp = Mathf.Max(tuning.glideMinSpeed, sp - tuning.glideSpeedDecay * dt);
            if (h.sqrMagnitude > 1e-6f) h = h.normalized * sp;
        }
        return h;
    }

    CollisionFlags lastMoveFlags;

    void MoveCharacter(Vector3 delta)
    {
        var flags = cc.Move(delta);
        lastMoveFlags = flags;
        grounded = (flags & CollisionFlags.Below) != 0 || cc.isGrounded;
        if ((flags & CollisionFlags.Above) != 0 && vel.y > 0f) vel.y = 0f;
    }

    void SnapToGround()
    {
        if (grounded || vel.y > 0.1f) return;
        float probe = cc.stepOffset + 0.25f;
        Vector3 origin = transform.position + Vector3.up * 0.1f;
        if (CastFiltered(origin, Vector3.down, probe + 0.1f, 0.05f, out var h) && h.normal.y > 0.6f)
        {
            float drop = h.distance - 0.1f - 0.05f;
            if (drop > 0.001f) cc.Move(Vector3.down * drop);
            grounded = true;
        }
    }

    float HeightAboveGround()
    {
        Vector3 origin = transform.position + Vector3.up * 0.1f;
        if (CastFiltered(origin, Vector3.down, 400f, 0f, out var h)) return Mathf.Max(0f, h.distance - 0.1f);
        return 400f;
    }

    bool CastFiltered(Vector3 origin, Vector3 dir, float dist, float radius, out RaycastHit best)
    {
        int n = radius > 0.001f
            ? Physics.SphereCastNonAlloc(origin, radius, dir, hitBuf, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            : Physics.RaycastNonAlloc(origin, dir, hitBuf, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        best = default;
        float bd = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            var h = hitBuf[i];
            var col = h.collider;
            if (col == null || col.transform.IsChildOf(transform)) continue;
            if (h.distance <= 0f && radius > 0.001f) continue;          // started inside: ignore
            if (col.GetComponentInParent<Combatant>() != null) continue;
            if (h.rigidbody != null && !h.rigidbody.isKinematic) continue;
            if (h.distance < bd) { bd = h.distance; best = h; found = true; }
        }
        return found;
    }

    // ---- facing / state -------------------------------------------------------------------------------------------
    void UpdateFacing(Vector3 wishDir, float wishMag)
    {
        FacingValid = false;
        if (state == RigState.WallRun || state == RigState.WallClimb)
        {
            Vector3 face = -wallNormal;
            if (state == RigState.WallRun && Mathf.Abs(wallRunDir.y) < 0.5f)
            {
                Vector3 along = new Vector3(vel.x, 0f, vel.z);
                if (along.sqrMagnitude > 1f) face = along.normalized;
            }
            DesiredYaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
            FacingValid = true;
            return;
        }
        bool holdFacing = dodgeFacing && (state == RigState.Dodge
            || (Time.time < dodgeFaceUntil && (state == RigState.Jog || state == RigState.Sprint || state == RigState.Fall)));
        if (holdFacing)
        {
            Vector3 toAttacker = dodgeAttackerPos - transform.position;
            toAttacker.y = 0f;
            if (toAttacker.sqrMagnitude > 0.01f)
            {
                DesiredYaw = Mathf.Atan2(toAttacker.x, toAttacker.z) * Mathf.Rad2Deg;
                FacingValid = true;
                return;
            }
        }
        dodgeFacing = false;
        if (TacticalIntent || WeaponRaised || (combatHub && combatHub.Shield && combatHub.Shield.Active)) return;   // aim/cover pose: camera-facing logic in PlayerMotor
        Vector3 h = state == RigState.AirDash ? dashDir : new Vector3(vel.x, 0f, vel.z);
        if (h.sqrMagnitude > 1.0f)
        {
            DesiredYaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
            FacingValid = true;
        }
    }

    void SetState(RigState next)
    {
        if (state == next) return;
        var prev = state;
        state = next;
        if (next != RigState.AirDash) groundDash = false;
        if (next != RigState.Jog && next != RigState.Sprint) sliding = false;
        stateEnterTime = Time.time;
        if (next != RigState.ChargedJump) charging = false;
        if (next != RigState.WallRun && next != RigState.WallClimb) wallPushTimer = 0f;
        StateChanged?.Invoke(prev, next);
    }

    // ---- external adoption (PlayerMotor -> Rig) -------------------------------------------------------------------
    public void AdoptFromMotor(Vector3 planar, float vertical, bool groundedNow)
    {
        vel = planar + Vector3.up * vertical;
        grounded = groundedNow;
        wasGrounded = groundedNow;
    }
}
