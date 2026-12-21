using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum CoverHeight { None = 0, Low = 1, High = 2 }

/// Tactical camera-relative locomotion + Crouch & 8-way Crouch Walk (C / Left Ctrl / Gamepad B)
/// + Tactical Snap Cover System (X / Square) with Low-Cover Pop-Up & High/Low Corner Peek
/// + Wall-safe leaning (Q/E) + aim-walk turn footwork.
[DefaultExecutionOrder(-20)]
[RequireComponent(typeof(CharacterController))]
public class PlayerMotor : MonoBehaviour
{
    readonly PhysicsHitBuffer casts = new();

    [Header("Speed (m/s)")]
    public float walkSpeed = 2.35f;
    public float sprintSpeed = 4.45f;
    public float aimSpeed = 1.48f;
    public float crouchSpeed = 1.45f;
    public float crouchAimSpeed = 1.12f;
    public float coverStrafeSpeed = 1.40f;
    public float leanSpeedMultiplier = 0.78f;

    [Header("Capsule & Crouch")]
    public float standingHeight = 1.80f;
    public float crouchHeight = 1.22f;
    public float crouchBlendSpeed = 8.5f;

    [Header("Tactical Cover")]
    public float coverSnapRange = 1.35f;
    public float coverWallOffset = 0.14f;
    public float coverEdgeProbeOffset = 0.42f;
    public float coverCornerStepMax = 0.28f;

    [Header("Fluidity & Feel")]
    public float accelSharpness = 13.5f;
    public float decelSharpness = 16.5f;
    public float airControl = 0.30f;
    public float jumpHeight = 0.90f;
    public float gravity = -24f;
    [Tooltip("How far the camera may sit off the body before the idle feet turn to catch up.")]
    public float idleTurnDeadzone = 34f;
    public float aimTurnDeadzone = 18f;
    public float turnSmoothTimeIdle = 0.12f;
    public float turnSmoothTimeAim = 0.07f;
    public float maxRootTurnSpeed = 720f;
    public Transform cameraTransform;

    [Header("Tactical Lean")]
    public float maxLeanCheckDistance = 0.52f;
    public float leanBlendSpeed = 10.5f;

    CharacterController cc;
    RigLocomotion rig;
    PlayerCombat weapons;
    CarGrabber grabber;
    TacticalCharacterAnimation characterAnim;
    OverShoulderCamera ots;
    Combatant combatant;
    Vector3 planarVelocity;
    Vector3 previousPlanarVelocity;
    float verticalVelocity;
    float groundedGraceTimer = 0.15f;
    bool wasGrounded = true;
    // Retain the owner at contact even if another fixed tick hands movement back
    // to Tactical before TacticalPhysicalBody reads the impact in LateUpdate.
    public bool LastLandingInRig { get; private set; }

    // Smooth tactical pelvis tracking + turn-in-place velocity (deg/s) for aim-walk stepping
    float rootYaw;
    float rootYawVel;
    bool yawInitialized;

    // Hybrid hold + quick-tap toggle lean state (kept field names compatible with runtime audit)
    int leanToggle;
    float qDownTime = -10f;
    float eDownTime = -10f;
    const float TapThreshold = 0.22f;

    // Sprint lockout after canceling sprint to fire — prevents immediate resprint
    float sprintLockoutUntil = -10f;

    // Hybrid toggle + hold crouch state
    bool crouchToggled;
    float ctrlDownTime = -10f;

    // Cover state
    Collider coverCollider;
    Vector3 coverWallPoint;
    float coverPullBackTimer;
    float appliedCornerStep;
    CoverHit candidateCover;

    struct CoverHit
    {
        public bool valid;
        public Collider collider;
        public Vector3 point;
        public Vector3 normal; // Planar unit vector pointing AWAY from wall toward player
        public CoverHeight height;
        public float distance;
    }

    public bool Aiming { get; private set; }
    public bool Sprinting { get; private set; }
    public bool Grounded { get; private set; } = true;
    public float PlanarSpeed { get; private set; }
    public Vector2 MoveDirection { get; private set; }
    public Vector2 RawMoveInput { get; private set; }
    public float LeanAmount { get; private set; }
    public int LeanTarget { get; private set; }
    public float WallProximity { get; private set; }
    public float RootTurnSpeed { get; private set; }
    public Vector3 LocalAcceleration { get; private set; }
    bool Focused => weapons && weapons.Focus && weapons.Focus.HasTarget && weapons.Focus.Held;
    Vector3 FocusDirection => weapons.Focus.TargetAimPoint - (transform.position + Vector3.up * 1.42f);
    public ArenaDuelist Rival { get; private set; }
    public float AimPitch => Rival ? Rival.Pitch : Focused ? Mathf.Clamp(-Mathf.Asin(FocusDirection.normalized.y) * Mathf.Rad2Deg, -55f, 55f)
        : ots != null ? ots.Pitch : 0f;
    public float AimYaw => Rival ? Rival.Yaw : Focused ? Mathf.Atan2(FocusDirection.x, FocusDirection.z) * Mathf.Rad2Deg
        : ots != null ? ots.Yaw : transform.eulerAngles.y;

    // Crouch & Cover telemetry
    public bool IsCrouching { get; private set; }
    public float CrouchBlend { get; private set; }
    public bool InCover { get; private set; }
    public bool CanEnterCover => !InCover && candidateCover.valid;
    public CoverHeight CurrentCoverHeight { get; private set; }
    public CoverHeight CandidateCoverHeight => candidateCover.valid ? candidateCover.height : CoverHeight.None;
    public Vector3 CoverNormal { get; private set; } = Vector3.back;
    public int CoverFacingSide { get; private set; } = 1; // -1 = left along wall, +1 = right along wall
    public bool AtLeftCoverEdge { get; private set; }
    public bool AtRightCoverEdge { get; private set; }
    public bool CoverPeeking { get; private set; }
    public float CoverPopUpBlend { get; private set; }
    public float CoverCornerBlend { get; private set; }
    public float CoverMoveAlong { get; private set; }

    public Vector3 CoverRight => Vector3.Cross(Vector3.up, -CoverNormal).normalized;

    // ---- Rig handover -------------------------------------------------------------------------------------------
    // Exactly one component owns the player's velocity at a time. When a RigLocomotion is present and
    // rig.OwnsVelocity is true, this motor keeps doing input / stance / aim / cover / lean / yaw / telemetry but does
    // NOT integrate velocity or call CharacterController.Move. RigLocomotion hands over via AdoptVelocity().
    public Vector3 PlanarVelocity => planarVelocity;
    public float VerticalVelocity => verticalVelocity;
    public bool OwnedByRig => rig != null && rig.isActiveAndEnabled && rig.OwnsVelocity;

    /// Take over velocity ownership from the Rig, carrying its momentum so nothing snaps.
    public void AdoptVelocity(Vector3 planar, float vertical)
    {
        planarVelocity = new Vector3(planar.x, 0f, planar.z);
        previousPlanarVelocity = planarVelocity;
        verticalVelocity = vertical;
        if (cc != null && cc.isGrounded) groundedGraceTimer = 0.14f;
    }

    void Awake()
    {
        Rival = GetComponent<ArenaDuelist>();
        cc = GetComponent<CharacterController>();
        rig = GetComponent<RigLocomotion>();
        combatant = GetComponent<Combatant>();
        weapons = GetComponent<PlayerCombat>();
        grabber = GetComponent<CarGrabber>();
        characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        rootYaw = transform.eulerAngles.y;
        yawInitialized = true;
        ResolveCamera();
    }

    void ResolveCamera()
    {
        if (Rival) return;
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
        if (cameraTransform != null && ots == null)
            ots = cameraTransform.GetComponent<OverShoulderCamera>();
    }

    void OnEnable()
    {
        rootYaw = transform.eulerAngles.y;
        rootYawVel = 0f;
        groundedGraceTimer = 0.15f;
        Grounded = true;
    }

    // Held values are reused on catch-up ticks. Button edges survive short render
    // frames and are consumed exactly once by the next physics tick.
    bool sprintHeld, crouchHeld, jumpPending, coverPending;
    int leanHeld;
    Vector3 cornerReturn;

    void OnDisable()
    {
        ClearInput();
        cornerReturn = Vector3.zero;
        Aiming = Sprinting = IsCrouching = InCover = CoverPeeking = false;
        CurrentCoverHeight = CoverHeight.None;
        CrouchBlend = CoverPopUpBlend = CoverCornerBlend = CoverMoveAlong = 0f;
        appliedCornerStep = 0f;
        PlanarSpeed = 0f;
        MoveDirection = Vector2.zero;
        RawMoveInput = Vector2.zero;
        LeanAmount = 0f;
        LeanTarget = 0;
        leanToggle = 0;
        crouchToggled = false;
        WallProximity = 0f;
        RootTurnSpeed = 0f;
        planarVelocity = Vector3.zero;
        previousPlanarVelocity = Vector3.zero;
        LocalAcceleration = Vector3.zero;
        if (cc != null)
        {
            cc.height = standingHeight;
            cc.center = new Vector3(0f, standingHeight * 0.5f, 0f);
        }
    }

    public void SetCrouch(bool crouched)
    {
        if (!crouched && !CanStandUp()) return;
        crouchToggled = crouched;
    }

    /// Called by PlayerCombat when the player fires while sprinting.
    /// Breaks sprint and locks out resprint for the given duration so the
    /// weapon can come up to combat ready before the player can sprint again.
    public void CancelSprint(float lockoutSeconds = 0.4f)
    {
        Sprinting = false;
        sprintLockoutUntil = Time.time + lockoutSeconds;
    }

    public bool TryEnterCover()
    {
        if (InCover) return true;
        candidateCover = ProbeBestCover();
        if (!candidateCover.valid) return false;
        EnterCoverFromHit(candidateCover);
        return true;
    }

    public void ExitCover()
    {
        if (!InCover) return;
        // Undo any temporary corner step offset cleanly
        if (Mathf.Abs(appliedCornerStep) > 0.001f && cc != null && cc.enabled)
            cornerReturn -= CoverRight * appliedCornerStep;
        appliedCornerStep = 0f;
        InCover = false;
        CoverPeeking = false;
        CoverPopUpBlend = 0f;
        CoverCornerBlend = 0f;
        CoverMoveAlong = 0f;
        AtLeftCoverEdge = AtRightCoverEdge = false;
        if (CurrentCoverHeight == CoverHeight.Low)
            crouchToggled = true; // Stay safely crouched when detaching from low cover until player stands/sprints
        CurrentCoverHeight = CoverHeight.None;
        coverCollider = null;
    }

    void EnterCoverFromHit(CoverHit hit)
    {
        InCover = true;
        coverCollider = hit.collider;
        CoverNormal = hit.normal;
        coverWallPoint = hit.point;
        CurrentCoverHeight = hit.height;
        coverPullBackTimer = 0f;
        appliedCornerStep = 0f;
        leanToggle = 0;

        // Pick initial cover facing direction from camera yaw relative to wall tangent
        Quaternion aimRot = Quaternion.Euler(0f, AimYaw, 0f);
        float sideDot = Vector3.Dot(aimRot * Vector3.forward, CoverRight);
        if (Mathf.Abs(sideDot) > 0.08f)
            CoverFacingSide = sideDot >= 0f ? 1 : -1;
        else if (CoverFacingSide == 0)
            CoverFacingSide = 1;

        if (hit.height == CoverHeight.Low)
            crouchToggled = true;
    }

    void ClearInput()
    {
        RawMoveInput = Vector2.zero;
        Aiming = sprintHeld = crouchHeld = jumpPending = coverPending = false;
        leanHeld = 0;
    }

    RigCombat rigCombat;

    void Update()
    {
        if (cc == null || !cc.enabled) { ClearInput(); return; }
        if (rig == null) rig = GetComponent<RigLocomotion>();
        ResolveCamera();
        if (characterAnim == null) characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (!yawInitialized) { rootYaw = transform.eulerAngles.y; yawInitialized = true; }

        if (RigGamepad.Paused) return;
        if (!rigCombat) rigCombat = GetComponent<RigCombat>();
        bool blockedUI = (!Rival && RigGamepad.Captured) || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);
        bool alive = combatant == null || combatant.Alive;
        if (!alive || blockedUI) ClearInput();

        Vector2 move = Vector2.zero;
        bool sprintInput = false, jump = false, aimInput = false, coverPressed = false;
        bool holdCrouch = false;
        int holdLean = 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        var mouse = Mouse.current;

        if (!Rival && !blockedUI && alive)
        {
            if (kb != null)
            {
                if (kb.wKey.isPressed) move.y += 1f;
                if (kb.sKey.isPressed) move.y -= 1f;
                if (kb.dKey.isPressed) move.x += 1f;
                if (kb.aKey.isPressed) move.x -= 1f;
                if (move.sqrMagnitude > 1f) move.Normalize();

                sprintInput = kb.leftShiftKey.isPressed;
                jump = kb.spaceKey.wasPressedThisFrame;
                coverPressed = kb.xKey.wasPressedThisFrame;

                // Crouch: C toggles; Left Ctrl taps to toggle or holds to crouch
                if (kb.cKey.wasPressedThisFrame)
                    crouchToggled = !crouchToggled;
                if (kb.leftCtrlKey.wasPressedThisFrame)
                    ctrlDownTime = Time.unscaledTime;
                if (kb.leftCtrlKey.wasReleasedThisFrame && ctrlDownTime > 0f)
                {
                    if (Time.unscaledTime - ctrlDownTime <= TapThreshold)
                        crouchToggled = !crouchToggled;
                    ctrlDownTime = -10f;
                }
                if (kb.leftCtrlKey.isPressed && (Time.unscaledTime - ctrlDownTime) > TapThreshold)
                    holdCrouch = true;

                // Lean: Q / E hybrid tap-toggle + hold
                if (kb.qKey.wasPressedThisFrame)
                {
                    qDownTime = Time.unscaledTime;
                    if (leanToggle == -1) { leanToggle = 0; qDownTime = -10f; }
                    else if (leanToggle == 1) leanToggle = 0;
                }
                if (kb.qKey.wasReleasedThisFrame && qDownTime > 0f)
                {
                    if (Time.unscaledTime - qDownTime <= TapThreshold)
                        leanToggle = -1;
                }

                if (kb.eKey.wasPressedThisFrame)
                {
                    eDownTime = Time.unscaledTime;
                    if (leanToggle == 1) { leanToggle = 0; eDownTime = -10f; }
                    else if (leanToggle == -1) leanToggle = 0;
                }
                if (kb.eKey.wasReleasedThisFrame && eDownTime > 0f)
                {
                    if (Time.unscaledTime - eDownTime <= TapThreshold)
                        leanToggle = 1;
                }

                if (kb.qKey.isPressed && !kb.eKey.isPressed) holdLean = -1;
                else if (kb.eKey.isPressed && !kb.qKey.isPressed) holdLean = 1;
            }

            if (mouse != null && mouse.rightButton.isPressed)
                aimInput = true;

            if (pad != null)
            {
                Vector2 stick = pad.leftStick.ReadValue();
                float mag = stick.magnitude;
                if (mag > 0.15f)
                {
                    float scaled = Mathf.Clamp01((mag - 0.15f) / 0.85f);
                    move = stick.normalized * scaled;
                }

                if (pad.leftTrigger.ReadValue() > 0.30f)
                    aimInput = true;

                if (pad.buttonEast.wasPressedThisFrame) crouchToggled = !crouchToggled;
                if (rigCombat && rigCombat.Pad)
                {
                    sprintInput |= rigCombat.Pad.Sprint;
                    coverPressed |= rigCombat.Pad.CoverPressed;
                }
                if (pad.dpad.left.wasPressedThisFrame) leanToggle = leanToggle == -1 ? 0 : -1;
                if (pad.dpad.right.wasPressedThisFrame) leanToggle = leanToggle == 1 ? 0 : 1;
                jump |= pad.buttonSouth.wasPressedThisFrame;
            }
        }
#else
        if (!Rival && !blockedUI && alive)
        {
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            if (move.sqrMagnitude > 1f) move.Normalize();
            sprintInput = Input.GetKey(KeyCode.LeftShift);
            jump = Input.GetKeyDown(KeyCode.Space);
            aimInput = Input.GetMouseButton(1);
            coverPressed = Input.GetKeyDown(KeyCode.X);
            if (Input.GetKeyDown(KeyCode.C)) crouchToggled = !crouchToggled;
            holdCrouch = Input.GetKey(KeyCode.LeftControl);
            if (Input.GetKey(KeyCode.Q)) holdLean = -1;
            else if (Input.GetKey(KeyCode.E)) holdLean = 1;
        }
#endif

        if (Rival && !blockedUI && alive)
        {
            move = Rival.Move;
            sprintInput = Rival.Sprint;
            aimInput = Rival.Aim;
            jump = Rival.Jump;
        }
        if (rigCombat != null && rigCombat.MovementLocked)
        {
            // Stripping requires stationary contact.
            move = Vector2.zero; sprintInput = false; jump = false; holdLean = 0;
        }

        if (rigCombat && rigCombat.Shield && rigCombat.Shield.Active)
        {
            move = Vector2.ClampMagnitude(move, rigCombat.Shield.tacticalMoveInput);
            sprintInput = false;
        }
        RawMoveInput = move;
        Aiming = aimInput && (weapons == null || weapons.IsArmed);
        sprintHeld = sprintInput;
        crouchHeld = holdCrouch;
        leanHeld = holdLean;
        coverPending |= coverPressed;
        jumpPending |= jump;
        // RigLocomotion runs first on the next tick. Reserve a stand/exit press here.
        if (jump && Grounded && (InCover || ((crouchToggled || CrouchBlend > .4f) && CanStandUp())))
            rig?.ConsumeJumpLatch();
    }

    void FixedUpdate()
    {
        if (cc == null || !cc.enabled) { ClearInput(); return; }
        if (combatant != null && !combatant.Alive) { ClearInput(); ExitCover(); }

        float dt = Time.fixedDeltaTime;
        Vector3 start = transform.position;
        Vector2 move = RawMoveInput;
        bool sprintInput = sprintHeld, holdCrouch = crouchHeld;
        int holdLean = leanHeld;
        bool jump = jumpPending, coverPressed = coverPending;
        jumpPending = coverPending = false;

        Quaternion yawRot = Quaternion.Euler(0f, AimYaw, 0f);
        Vector3 forward = yawRot * Vector3.forward;
        Vector3 right = yawRot * Vector3.right;

        // Refresh cover availability & handle cover toggle
        candidateCover = InCover ? default : ProbeBestCover();
        if (coverPressed && Grounded)
        {
            if (InCover) ExitCover();
            else if (candidateCover.valid) EnterCoverFromHit(candidateCover);
        }

        bool wantsSprint = sprintInput && !Aiming && move.y > 0.25f && move.sqrMagnitude > 0.12f && Time.time > sprintLockoutUntil;
        if (wantsSprint && CanStandUp())
        {
            if (InCover) ExitCover();
            crouchToggled = false;
            leanToggle = 0;
            holdLean = 0;
        }
        else if (wantsSprint && !CanStandUp())
        {
            wantsSprint = false;
        }
        Sprinting = wantsSprint;

        if (jump && Grounded)
        {
            if (InCover)
            {
                ExitCover();
                jump = false;
            }
            else if ((crouchToggled || CrouchBlend > 0.4f) && CanStandUp())
            {
                crouchToggled = false;
                jump = false; // Stand up crisply from crouch on Space if crouched
            }
        }
        // With a RigLocomotion present it owns jump / charge / air abilities in both profiles.
        if (rig != null && rig.isActiveAndEnabled) jump = false;

        Vector3 targetVelocity = Vector3.zero;
        int requestedLean = holdLean != 0 ? holdLean : leanToggle;

        if (InCover)
        {
            UpdateCoverMovementAndPeek(dt, move, forward, right, requestedLean, out targetVelocity);
        }
        else
        {
            CoverPeeking = false;
            CoverPopUpBlend = Mathf.MoveTowards(CoverPopUpBlend, 0f, 10f * dt);
            CoverCornerBlend = Mathf.MoveTowards(CoverCornerBlend, 0f, 10f * dt);
            CoverMoveAlong = 0f;

            bool wantCrouch = crouchToggled || holdCrouch;
            if (!wantCrouch && CrouchBlend > 0.15f && !CanStandUp())
                wantCrouch = true;
            IsCrouching = wantCrouch;

            LeanTarget = requestedLean;
            float targetLeanFloat = ComputeSafeLean(LeanTarget, right);
            LeanAmount = Mathf.Lerp(LeanAmount, targetLeanFloat, 1f - Mathf.Exp(-leanBlendSpeed * 1.3f * dt));
            if (Mathf.Abs(targetLeanFloat) < 0.001f && Mathf.Abs(LeanAmount) < 0.005f) LeanAmount = 0f;

            Vector3 wish = forward * move.y + right * move.x;
            float wishMag = Mathf.Clamp01(wish.magnitude);
            Vector3 wishDir = wishMag > 0.001f ? wish / wishMag : Vector3.zero;

            float baseSpeed;
            if (IsCrouching)
                baseSpeed = Aiming ? crouchAimSpeed : crouchSpeed;
            else
                baseSpeed = Aiming ? aimSpeed : (Sprinting ? sprintSpeed : walkSpeed);

            // Grounded tactical directional pacing: forward 100%, strafe 90%, backpedal 78%
            if (!Sprinting && wishMag > 0.01f)
            {
                float backFactor = Mathf.Clamp01(-move.y);
                float strafeFactor = Mathf.Abs(move.x) * (1f - backFactor);
                baseSpeed *= (1f - backFactor * 0.22f - strafeFactor * 0.10f);
            }

            if (Mathf.Abs(LeanAmount) > 0.05f && !Sprinting)
                baseSpeed *= Mathf.Lerp(1f, leanSpeedMultiplier, Mathf.Abs(LeanAmount));

            targetVelocity = wishDir * (baseSpeed * wishMag);
        }

        // Smooth crouch blend & CharacterController capsule resize
        float targetCrouchBlend = IsCrouching
            ? (InCover && CoverPopUpBlend > 0.01f ? Mathf.Lerp(1f, 0.08f, CoverPopUpBlend) : 1f)
            : 0f;
        CrouchBlend = Mathf.MoveTowards(CrouchBlend, targetCrouchBlend, crouchBlendSpeed * dt);
        float desiredCapsuleH = Mathf.Lerp(standingHeight, crouchHeight, CrouchBlend);
        if (!Mathf.Approximately(cc.height, desiredCapsuleH))
        {
            cc.height = desiredCapsuleH;
            cc.center = new Vector3(0f, desiredCapsuleH * 0.5f, 0f);
        }

        WallProximity = ComputeForwardWallProximity(forward);

        bool rigOwns = OwnedByRig;
        Vector3 planarAcceleration;
        if (rigOwns)
        {
            // RigLocomotion integrates velocity (FixedUpdate @ 60 Hz). Mirror its state for animation, camera and combat.
            planarVelocity = rig.PlanarVelocity;
            verticalVelocity = rig.VerticalVelocity;
            planarAcceleration = (planarVelocity - previousPlanarVelocity) / dt;
            previousPlanarVelocity = planarVelocity;
            Grounded = rig.Grounded;
            if (Grounded && !wasGrounded) LastLandingInRig = true;
            wasGrounded = rig.Grounded;
            groundedGraceTimer = rig.Grounded ? 0.14f : 0f;
            Sprinting = rig.IsSprintLike;
            PlanarSpeed = new Vector2(planarVelocity.x, planarVelocity.z).magnitude;
        }
        else
        {
            float sharpness = targetVelocity.sqrMagnitude > planarVelocity.sqrMagnitude ? accelSharpness : decelSharpness;
            if (!Grounded) sharpness *= airControl;
            if (weapons && weapons.Melee.Step(dt, out var strike)) planarVelocity = strike;
            else planarVelocity = Vector3.Lerp(planarVelocity, targetVelocity, 1f - Mathf.Exp(-sharpness * dt));
            if (targetVelocity.sqrMagnitude < 0.0001f && planarVelocity.sqrMagnitude < 0.0004f)
                planarVelocity = Vector3.zero;
            planarAcceleration = (planarVelocity - previousPlanarVelocity) / dt;
            previousPlanarVelocity = planarVelocity;

            if (cc.isGrounded)
            {
                groundedGraceTimer = 0.14f;
                if (verticalVelocity < 0f) verticalVelocity = -3.5f;
            }
            else
            {
                groundedGraceTimer = Mathf.Max(0f, groundedGraceTimer - dt);
            }

            if (jump && groundedGraceTimer > 0.01f && !IsCrouching && !InCover)
            {
                groundedGraceTimer = 0f;
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                characterAnim?.Jump();
            }
            float preMoveVertVel = verticalVelocity;
            verticalVelocity += gravity * dt;

            cc.Move((planarVelocity + Vector3.up * verticalVelocity) * dt + cornerReturn);
            cornerReturn = Vector3.zero;
            if (rig != null && rig.isActiveAndEnabled) rig.RecordTacticalStep(start, transform.position);

            bool rawGrounded = cc.isGrounded;
            if (rawGrounded) groundedGraceTimer = 0.14f;
            Grounded = rawGrounded || groundedGraceTimer > 0f;

            if (!wasGrounded && rawGrounded) LastLandingInRig = false;
            if (!wasGrounded && rawGrounded && preMoveVertVel < -3.8f)
            {
                characterAnim?.Land(-preMoveVertVel);
                rig?.NotifyLanding(-preMoveVertVel);
            }
            wasGrounded = rawGrounded;

            PlanarSpeed = new Vector2(planarVelocity.x, planarVelocity.z).magnitude;
        }

        // Tactical pelvis rotation + turn-in-place speed
        bool firstPerson = ots != null && ots.firstPerson;
        float prevRootYaw = rootYaw;

        if (grabber == null) grabber = GetComponent<CarGrabber>();
        if (firstPerson)
        {
            rootYaw = AimYaw;
            rootYawVel = 0f;
            RootTurnSpeed = ots != null ? ots.YawVelocity : 0f;
        }
        else if (grabber != null && grabber.DrivesFacing && !InCover)
        {
            rootYaw = Mathf.SmoothDampAngle(rootYaw, grabber.FacingYaw, ref rootYawVel, 0.055f, maxRootTurnSpeed * 2f, dt);
            RootTurnSpeed = Mathf.Clamp(Mathf.DeltaAngle(prevRootYaw, rootYaw) / dt, -maxRootTurnSpeed, maxRootTurnSpeed);
        }
        else if (weapons != null && (weapons.Melee.Active || weapons.Melee.Dueling) && !InCover)
        {
            rootYaw = Mathf.SmoothDampAngle(rootYaw, Quaternion.LookRotation(weapons.Melee.Heading).eulerAngles.y, ref rootYawVel, 0.045f, maxRootTurnSpeed * 2f, dt);
            RootTurnSpeed = Mathf.DeltaAngle(prevRootYaw, rootYaw) / dt;
        }
        else if (rigOwns && rig.FacingValid && !Focused)
        {
            // Rig traversal: face the direction of travel (or into the wall while wall running)
            float rigSmooth = rig.OnWall ? 0.05f : (rig.Grounded ? 0.07f : 0.10f);
            rootYaw = Mathf.SmoothDampAngle(rootYaw, rig.DesiredYaw, ref rootYawVel, rigSmooth, maxRootTurnSpeed * 2f, dt);
            RootTurnSpeed = Mathf.Clamp(Mathf.DeltaAngle(prevRootYaw, rootYaw) / dt, -maxRootTurnSpeed, maxRootTurnSpeed);
        }
        else if (InCover && !CoverPeeking)
        {
            // Face along the cover wall (shoulder tucked into cover)
            float wallFaceYaw = Quaternion.LookRotation(-CoverNormal, Vector3.up).eulerAngles.y;
            float coverIdleYaw = wallFaceYaw + CoverFacingSide * 14f;
            rootYaw = Mathf.SmoothDampAngle(rootYaw, coverIdleYaw, ref rootYawVel, 0.09f, maxRootTurnSpeed, dt);
            RootTurnSpeed = Mathf.Clamp(Mathf.DeltaAngle(prevRootYaw, rootYaw) / dt, -maxRootTurnSpeed, maxRootTurnSpeed);
        }
        else
        {
            float wantYaw = AimYaw;
            Vector3 flatVel = new Vector3(planarVelocity.x, 0f, planarVelocity.z);
            bool stationary = PlanarSpeed < 0.14f && RawMoveInput.sqrMagnitude < 0.01f;

            if (Sprinting && !rigOwns && flatVel.sqrMagnitude > 0.05f)
            {
                float sprintAngle = Mathf.Clamp(Vector3.SignedAngle(forward, flatVel.normalized, Vector3.up), -20f, 20f);
                wantYaw = AimYaw + sprintAngle * 0.45f;
            }
            else if (stationary && !CoverPeeking)
            {
                // True AAA tactical aim-offset deadzone: feet stay planted while upper body tracks aim
                // up to ±34deg (hip) / ±18deg (ADS); only pivot hips cleanly once turned past the deadzone!
                float dz = Aiming ? aimTurnDeadzone : idleTurnDeadzone;
                float yawDelta = Mathf.DeltaAngle(rootYaw, AimYaw);
                if (Mathf.Abs(yawDelta) <= dz)
                    wantYaw = rootYaw;
                else
                    wantYaw = AimYaw - Mathf.Sign(yawDelta) * (dz * 0.45f);
            }

            float smoothTime = (Aiming || CoverPeeking)
                ? turnSmoothTimeAim
                : (stationary ? turnSmoothTimeIdle : 0.080f);
            rootYaw = Mathf.SmoothDampAngle(rootYaw, wantYaw, ref rootYawVel, smoothTime, maxRootTurnSpeed, dt);
            RootTurnSpeed = Mathf.Clamp(Mathf.DeltaAngle(prevRootYaw, rootYaw) / dt, -maxRootTurnSpeed, maxRootTurnSpeed);
        }

        transform.rotation = Quaternion.Euler(0f, rootYaw, 0f);

        Vector3 localAcceleration = transform.InverseTransformDirection(planarAcceleration);
        LocalAcceleration = Vector3.Lerp(LocalAcceleration, localAcceleration, 1f - Mathf.Exp(-12f * dt));

        Vector3 local = transform.InverseTransformDirection(planarVelocity);
        Vector2 localDir = new Vector2(local.x, local.z);
        MoveDirection = localDir.sqrMagnitude > 0.0005f ? localDir.normalized : Vector2.zero;

        if (transform.position.y < -30f)
        {
            cc.enabled = false;
            transform.position = new Vector3(transform.position.x, 0.25f, transform.position.z);
            cc.enabled = true;
            rig?.ResetMotion();
            planarVelocity = Vector3.zero;
            previousPlanarVelocity = Vector3.zero;
            LocalAcceleration = Vector3.zero;
            verticalVelocity = 0f;
        }
    }

    void UpdateCoverMovementAndPeek(float dt, Vector2 move, Vector3 camForward, Vector3 camRight, int requestedLean, out Vector3 targetVelocity)
    {
        targetVelocity = Vector3.zero;

        // Re-verify cover wall directly in front of cover normal (-CoverNormal)
        Vector3 basePos = transform.position - CoverRight * appliedCornerStep;
        if (!SampleCoverAt(basePos, -CoverNormal, 1.15f, out var liveHit))
        {
            ExitCover();
            return;
        }

        CoverNormal = Vector3.Slerp(CoverNormal, liveHit.normal, 1f - Mathf.Exp(-14f * dt)).normalized;
        coverWallPoint = liveHit.point;
        CurrentCoverHeight = liveHit.height;

        // Low cover forces crouch; high cover allows optional crouch toggle via C
        if (CurrentCoverHeight == CoverHeight.Low)
            IsCrouching = true;
        else
            IsCrouching = crouchToggled;

        Vector3 cRight = CoverRight;

        // Pull away from wall for >0.20s exits cover naturally
        Vector3 worldWish = camForward * move.y + camRight * move.x;
        float awayDot = Vector3.Dot(worldWish, CoverNormal);
        if (awayDot > 0.55f && !Aiming)
        {
            coverPullBackTimer += dt;
            if (coverPullBackTimer >= 0.20f)
            {
                ExitCover();
                targetVelocity = worldWish * walkSpeed;
                return;
            }
        }
        else
        {
            coverPullBackTimer = 0f;
        }

        // Detect left and right cover edges
        AtLeftCoverEdge = !SampleCoverAt(basePos - cRight * coverEdgeProbeOffset, -CoverNormal, 1.05f, out _);
        AtRightCoverEdge = !SampleCoverAt(basePos + cRight * coverEdgeProbeOffset, -CoverNormal, 1.05f, out _);

        // Determine peek mode (Pop-Up over Low Cover vs Corner Step-Out at Left/Right Edge)
        int cornerSign = 0;
        if (requestedLean < 0 && AtLeftCoverEdge) cornerSign = -1;
        else if (requestedLean > 0 && AtRightCoverEdge) cornerSign = 1;
        else if (Aiming)
        {
            if (CurrentCoverHeight == CoverHeight.High)
            {
                if (AtLeftCoverEdge && (CoverFacingSide < 0 || !AtRightCoverEdge)) cornerSign = -1;
                else if (AtRightCoverEdge && (CoverFacingSide > 0 || !AtLeftCoverEdge)) cornerSign = 1;
            }
            else if (CurrentCoverHeight == CoverHeight.Low && requestedLean != 0)
            {
                if (requestedLean < 0 && AtLeftCoverEdge) cornerSign = -1;
                else if (requestedLean > 0 && AtRightCoverEdge) cornerSign = 1;
            }
        }

        bool wantPopUp = Aiming && CurrentCoverHeight == CoverHeight.Low && cornerSign == 0;
        bool wantCornerPeek = cornerSign != 0 && (Aiming || requestedLean != 0);
        CoverPeeking = wantPopUp || wantCornerPeek || (Aiming && CurrentCoverHeight == CoverHeight.Low);

        CoverPopUpBlend = Mathf.MoveTowards(CoverPopUpBlend, wantPopUp ? 1f : 0f, 9.5f * dt);
        CoverCornerBlend = Mathf.MoveTowards(CoverCornerBlend, wantCornerPeek ? cornerSign : 0f, 9.0f * dt);

        // Apply physical corner step-out displacement cleanly via CharacterController
        float desiredStep = CoverCornerBlend * coverCornerStepMax;
        float stepDelta = desiredStep - appliedCornerStep;
        if (!OwnedByRig && Mathf.Abs(stepDelta) > 0.0005f)
        {
            cc.Move(cRight * stepDelta);
            appliedCornerStep = desiredStep;
        }

        // Lean during cover peek or open lean
        int effLeanTarget = wantCornerPeek ? cornerSign : (Aiming ? requestedLean : 0);
        LeanTarget = effLeanTarget;
        float safeLean = ComputeSafeLean(effLeanTarget, camRight);
        LeanAmount = Mathf.Lerp(LeanAmount, safeLean, 1f - Mathf.Exp(-leanBlendSpeed * 1.35f * dt));

        // Strafe along cover wall when not actively corner-peeking
        float alongInput = Vector3.Dot(worldWish, cRight);
        if (Mathf.Abs(move.x) > 0.1f && Vector3.Dot(camRight, cRight) > 0f)
            alongInput = move.x;

        if (wantCornerPeek || wantPopUp)
            alongInput *= 0.25f;

        if (alongInput < -0.08f)
        {
            CoverFacingSide = -1;
            if (AtLeftCoverEdge) alongInput = 0f; // Stop crisply at cover edge
        }
        else if (alongInput > 0.08f)
        {
            CoverFacingSide = 1;
            if (AtRightCoverEdge) alongInput = 0f;
        }

        float spd = IsCrouching ? coverStrafeSpeed * 0.88f : coverStrafeSpeed;
        Vector3 wallHugPoint = coverWallPoint + CoverNormal * (cc.radius + coverWallOffset) + cRight * appliedCornerStep;
        Vector3 toHug = wallHugPoint - transform.position;
        float normalError = Vector3.Dot(toHug, CoverNormal);
        Vector3 hugVel = CoverNormal * Mathf.Clamp(normalError * 8f, -1.8f, 1.8f);

        CoverMoveAlong = Mathf.Lerp(CoverMoveAlong, Mathf.Clamp(alongInput, -1f, 1f), 1f - Mathf.Exp(-12f * dt));
        targetVelocity = cRight * (alongInput * spd) + hugVel;
    }

    CoverHit ProbeBestCover()
    {
        Quaternion aimRot = Quaternion.Euler(0f, AimYaw, 0f);
        Vector3 fwd = aimRot * Vector3.forward;
        Vector3[] dirs =
        {
            fwd,
            Quaternion.Euler(0f, -28f, 0f) * fwd,
            Quaternion.Euler(0f, 28f, 0f) * fwd,
            transform.forward
        };

        CoverHit best = default;
        float bestScore = float.MaxValue;
        foreach (var d in dirs)
        {
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude < 0.01f) continue;
            flat.Normalize();
            if (SampleCoverAt(transform.position, flat, coverSnapRange, out var hit))
            {
                float anglePenalty = (1f - Mathf.Max(0f, Vector3.Dot(fwd, -hit.normal))) * 0.35f;
                float score = hit.distance + anglePenalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = hit;
                }
            }
        }
        return best;
    }

    bool SampleCoverAt(Vector3 baseOrigin, Vector3 castDir, float maxDist, out CoverHit result)
    {
        result = default;
        Vector3 lowOrigin = baseOrigin + Vector3.up * 0.52f - castDir * 0.12f;
        var lowHits = casts.Sphere(lowOrigin, 0.14f, castDir, maxDist + 0.12f, ~0);
        RaycastHit bestLow = default;
        float bestDist = float.MaxValue;
        bool foundLow = false;

        foreach (var h in lowHits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.GetComponentInParent<Combatant>() != null) continue;
            if (Mathf.Abs(h.normal.y) > 0.35f) continue; // Must be a vertical wall/barrier
            if (h.boundsSafe() < 0.72f) continue;       // Ignore tiny curbs/steps
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                bestLow = h;
                foundLow = true;
            }
        }
        if (!foundLow) return false;

        Vector3 wallNormal = new Vector3(bestLow.normal.x, 0f, bestLow.normal.z);
        if (wallNormal.sqrMagnitude < 0.01f) return false;
        wallNormal.Normalize();

        // Check high cover at chest/shoulder height (y = 1.48m)
        Vector3 highOrigin = baseOrigin + Vector3.up * 1.48f - castDir * 0.12f;
        var highHits = casts.Ray(highOrigin, -wallNormal, bestDist + 0.40f, ~0);
        bool hasHigh = false;
        foreach (var hh in highHits)
        {
            if (hh.collider == null || hh.collider.transform.IsChildOf(transform)) continue;
            if (hh.collider.GetComponentInParent<Combatant>() != null) continue;
            if (Mathf.Abs(hh.normal.y) > 0.40f) continue;
            hasHigh = true;
            break;
        }

        result = new CoverHit
        {
            valid = true,
            collider = bestLow.collider,
            point = bestLow.point,
            normal = wallNormal,
            height = hasHigh ? CoverHeight.High : CoverHeight.Low,
            distance = Mathf.Max(0f, bestDist - 0.12f)
        };
        return true;
    }

    public bool CanStandUp()
    {
        float rad = cc != null ? Mathf.Max(0.12f, cc.radius * 0.82f) : 0.22f;
        Vector3 origin = transform.position + Vector3.up * 0.65f;
        float castDist = Mathf.Max(0.2f, standingHeight - 0.65f - rad + 0.04f);
        var hits = casts.Sphere(origin, rad, Vector3.up, castDist, ~0);
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            return false;
        }
        return true;
    }

    float ComputeSafeLean(int targetLean, Vector3 right)
    {
        if (targetLean == 0) return 0f;
        Vector3 dir = right * Mathf.Sign(targetLean);
        float allowed = 1f;
        float hChest = Mathf.Lerp(1.15f, 0.78f, CrouchBlend);
        float hHead = Mathf.Lerp(1.55f, 1.06f, CrouchBlend);
        for (int i = 0; i < 2; i++)
        {
            float h = i == 0 ? hChest : hHead;
            Vector3 origin = transform.position + Vector3.up * h;
            var hits = casts.Sphere(origin, 0.14f, dir, maxLeanCheckDistance, ~0);
            float nearest = maxLeanCheckDistance;
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.distance < nearest) nearest = hit.distance;
            }
            float atHeight = Mathf.Clamp01((nearest - 0.08f) / Mathf.Max(0.05f, maxLeanCheckDistance - 0.08f));
            allowed = Mathf.Min(allowed, atHeight);
        }
        return Mathf.Sign(targetLean) * allowed;
    }

    float ComputeForwardWallProximity(Vector3 forward)
    {
        if (InCover && !CoverPeeking) return 0f; // Cover pose already tucks weapon cleanly
        Quaternion aimYaw = Quaternion.Euler(0f, AimYaw, 0f);
        float checkH = Mathf.Lerp(1.42f, 0.96f, CrouchBlend);
        Vector3 origin = transform.position + Vector3.up * checkH + aimYaw * Vector3.right * (LeanAmount * 0.20f);
        var hits = casts.Sphere(origin, 0.10f, forward, 0.55f, ~0);
        float nearest = 0.55f;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance < nearest) nearest = h.distance;
        }
        return 1f - Mathf.Clamp01((nearest - 0.18f) / 0.37f);
    }
}

static class RaycastHitCoverExt
{
    public static float boundsSafe(this RaycastHit h)
    {
        return h.collider != null ? h.collider.bounds.max.y - h.collider.bounds.min.y : 0f;
    }
}
