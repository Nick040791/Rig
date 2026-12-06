using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Tactical camera-relative locomotion + wall-safe leaning (Q/E & Gamepad) + aim-walk turn footwork.
/// WASD / Left Stick moves forward/backward & strafes left/right in both 1P and 3P.
[DefaultExecutionOrder(-20)]
[RequireComponent(typeof(CharacterController))]
public class PlayerMotor : MonoBehaviour
{
    [Header("Speed (m/s)")]
    public float walkSpeed = 1.80f;
    public float sprintSpeed = 3.80f;
    public float aimSpeed = 1.25f;
    public float leanSpeedMultiplier = 0.70f;

    [Header("Fluidity & Feel")]
    public float accelSharpness = 8.0f;
    public float decelSharpness = 10.0f;
    public float airControl = 0.30f;
    public float jumpHeight = 0.90f;
    public float gravity = -24f;
    [Tooltip("How far the camera may sit off the body before the idle feet turn to catch up.")]
    public float idleTurnDeadzone = 4f;
    public float turnSmoothTimeIdle = 0.10f;
    public float turnSmoothTimeAim = 0.06f;
    public float maxRootTurnSpeed = 720f;
    public Transform cameraTransform;

    [Header("Tactical Lean")]
    public float maxLeanCheckDistance = 0.50f;
    public float leanBlendSpeed = 10f;

    CharacterController cc;
    TacticalCharacterAnimation characterAnim;
    OverShoulderCamera ots;
    Combatant combatant;
    Vector3 planarVelocity;
    Vector3 previousPlanarVelocity;
    float verticalVelocity;
    float groundedGraceTimer = 0.15f;
    bool wasGrounded = true;

    // Smooth tactical pelvis tracking + turn-in-place velocity (deg/s) for aim-walk stepping
    float rootYaw;
    float rootYawVel;
    bool yawInitialized;

    // Hybrid hold + quick-tap toggle lean state
    int leanToggle;
    float qDownTime = -10f;
    float eDownTime = -10f;
    const float TapThreshold = 0.22f;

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
    public float AimPitch => ots != null ? ots.Pitch : 0f;
    public float AimYaw => ots != null ? ots.Yaw : transform.eulerAngles.y;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        combatant = GetComponent<Combatant>();
        characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        rootYaw = transform.eulerAngles.y;
        yawInitialized = true;
        ResolveCamera();
    }

    void ResolveCamera()
    {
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

    void OnDisable()
    {
        Aiming = Sprinting = false;
        PlanarSpeed = 0f;
        MoveDirection = Vector2.zero;
        RawMoveInput = Vector2.zero;
        LeanAmount = 0f;
        LeanTarget = 0;
        leanToggle = 0;
        WallProximity = 0f;
        RootTurnSpeed = 0f;
        planarVelocity = Vector3.zero;
        previousPlanarVelocity = Vector3.zero;
        LocalAcceleration = Vector3.zero;
    }

    void Update()
    {
        if (cc == null) return;
        ResolveCamera();
        if (characterAnim == null) characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (!yawInitialized) { rootYaw = transform.eulerAngles.y; yawInitialized = true; }

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);
        bool blockedUI = GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);
        bool alive = combatant == null || combatant.Alive;

        Vector2 move = Vector2.zero;
        bool sprintInput = false, jump = false, aimInput = false;
        int holdLean = 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        var mouse = Mouse.current;

        if (!blockedUI && alive)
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

                if (pad.dpad.left.wasPressedThisFrame || (aimInput && pad.leftStickButton.wasPressedThisFrame))
                    leanToggle = (leanToggle == -1) ? 0 : -1;
                if (pad.dpad.right.wasPressedThisFrame || (aimInput && pad.rightStickButton.wasPressedThisFrame))
                    leanToggle = (leanToggle == 1) ? 0 : 1;

                if (!aimInput && pad.leftStickButton.isPressed)
                    sprintInput = true;

                jump |= pad.buttonSouth.wasPressedThisFrame;
            }
        }
#else
        if (!blockedUI && alive)
        {
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            if (move.sqrMagnitude > 1f) move.Normalize();
            sprintInput = Input.GetKey(KeyCode.LeftShift);
            jump = Input.GetKeyDown(KeyCode.Space);
            aimInput = Input.GetMouseButton(1);
            if (Input.GetKey(KeyCode.Q)) holdLean = -1;
            else if (Input.GetKey(KeyCode.E)) holdLean = 1;
        }
#endif

        RawMoveInput = move;
        Aiming = aimInput;

        bool wantsSprint = sprintInput && !Aiming && move.y > 0.25f && move.sqrMagnitude > 0.12f;
        if (wantsSprint)
        {
            leanToggle = 0;
            holdLean = 0;
        }
        Sprinting = wantsSprint;

        LeanTarget = holdLean != 0 ? holdLean : leanToggle;

        Quaternion yawRot = Quaternion.Euler(0f, AimYaw, 0f);
        Vector3 forward = yawRot * Vector3.forward;
        Vector3 right = yawRot * Vector3.right;

        float targetLeanFloat = ComputeSafeLean(LeanTarget, right);
        LeanAmount = Mathf.Lerp(LeanAmount, targetLeanFloat, 1f - Mathf.Exp(-leanBlendSpeed * 1.3f * dt));
        if (Mathf.Abs(targetLeanFloat) < 0.001f && Mathf.Abs(LeanAmount) < 0.005f) LeanAmount = 0f;

        WallProximity = ComputeForwardWallProximity(forward);

        Vector3 wish = forward * move.y + right * move.x;
        float wishMag = Mathf.Clamp01(wish.magnitude);
        Vector3 wishDir = wishMag > 0.001f ? wish / wishMag : Vector3.zero;

        float baseSpeed = Aiming ? aimSpeed : (Sprinting ? sprintSpeed : walkSpeed);
        if (Mathf.Abs(LeanAmount) > 0.05f && !Sprinting)
            baseSpeed *= Mathf.Lerp(1f, leanSpeedMultiplier, Mathf.Abs(LeanAmount));

        Vector3 targetVelocity = wishDir * (baseSpeed * wishMag);
        float sharpness = targetVelocity.sqrMagnitude > planarVelocity.sqrMagnitude ? accelSharpness : decelSharpness;
        if (!Grounded) sharpness *= airControl;
        planarVelocity = Vector3.Lerp(planarVelocity, targetVelocity, 1f - Mathf.Exp(-sharpness * dt));
        if (targetVelocity.sqrMagnitude < 0.0001f && planarVelocity.sqrMagnitude < 0.0004f)
            planarVelocity = Vector3.zero;
        Vector3 planarAcceleration = (planarVelocity - previousPlanarVelocity) / dt;
        previousPlanarVelocity = planarVelocity;

        if (cc.isGrounded)
        {
            groundedGraceTimer = 0.14f;
            if (verticalVelocity < 0f) verticalVelocity = -3.5f; // firm floor snap prevents micro-hop InAir flickers
        }
        else
        {
            groundedGraceTimer = Mathf.Max(0f, groundedGraceTimer - dt);
        }

        if (jump && groundedGraceTimer > 0.01f)
        {
            groundedGraceTimer = 0f;
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            characterAnim?.Jump();
        }
        verticalVelocity += gravity * dt;

        cc.Move((planarVelocity + Vector3.up * verticalVelocity) * dt);

        bool rawGrounded = cc.isGrounded;
        if (rawGrounded) groundedGraceTimer = 0.14f;
        Grounded = rawGrounded || groundedGraceTimer > 0f;

        if (!wasGrounded && rawGrounded && verticalVelocity < -4.5f)
            characterAnim?.Land();
        wasGrounded = rawGrounded;

        PlanarSpeed = new Vector2(planarVelocity.x, planarVelocity.z).magnitude;

        // Tactical pelvis rotation + turn-in-place speed for aim-walk footwork
        bool firstPerson = ots != null && ots.firstPerson;
        float prevRootYaw = rootYaw;

        if (firstPerson)
        {
            rootYaw = AimYaw;
            rootYawVel = 0f;
            RootTurnSpeed = ots != null ? ots.YawVelocity : 0f;
        }
        else
        {
            float wantYaw = AimYaw;
            if (Sprinting && wishDir.sqrMagnitude > 0.01f)
            {
                float sprintAngle = Mathf.Clamp(Vector3.SignedAngle(forward, wishDir, Vector3.up), -22f, 22f);
                wantYaw = AimYaw + sprintAngle * 0.5f;
            }
            else if (PlanarSpeed < 0.12f && !Aiming)
            {
                // Small natural deadband when relaxed standing; once past it, feet turn to catch up.
                float diff = Mathf.DeltaAngle(rootYaw, AimYaw);
                if (Mathf.Abs(diff) < idleTurnDeadzone)
                    wantYaw = rootYaw;
            }

            float smoothTime = Aiming ? turnSmoothTimeAim : (PlanarSpeed > 0.15f ? 0.085f : turnSmoothTimeIdle);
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
            planarVelocity = Vector3.zero;
            previousPlanarVelocity = Vector3.zero;
            LocalAcceleration = Vector3.zero;
            verticalVelocity = 0f;
        }
    }

    float ComputeSafeLean(int targetLean, Vector3 right)
    {
        if (targetLean == 0) return 0f;
        Vector3 dir = right * Mathf.Sign(targetLean);
        float allowed = 1f;
        // Check both torso and head height: a clear shoulder does not mean the
        // eye/camera can lean past the same cover.
        foreach (float h in new[] { 1.15f, 1.55f })
        {
            Vector3 origin = transform.position + Vector3.up * h;
            var hits = Physics.SphereCastAll(origin, 0.15f, dir, maxLeanCheckDistance, ~0, QueryTriggerInteraction.Ignore);
            float nearest = maxLeanCheckDistance;
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.root == transform.root) continue;
                if (hit.distance < nearest) nearest = hit.distance;
            }
            float atHeight = Mathf.Clamp01((nearest - 0.08f) / Mathf.Max(0.05f, maxLeanCheckDistance - 0.08f));
            allowed = Mathf.Min(allowed, atHeight);
        }
        return Mathf.Sign(targetLean) * allowed;
    }

    float ComputeForwardWallProximity(Vector3 forward)
    {
        Quaternion aimYaw = Quaternion.Euler(0f, AimYaw, 0f);
        Vector3 origin = transform.position + Vector3.up * 1.45f + aimYaw * Vector3.right * (LeanAmount * 0.20f);
        var hits = Physics.SphereCastAll(origin, 0.10f, forward, 0.55f, ~0, QueryTriggerInteraction.Ignore);
        float nearest = 0.55f;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.root == transform.root) continue;
            if (h.distance < nearest) nearest = h.distance;
        }
        return 1f - Mathf.Clamp01((nearest - 0.18f) / 0.37f);
    }
}
