using UnityEngine;
using UnityEngine.Rendering.Universal;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Tactical 1P / 3P camera controller with crouch height tracking,
/// dynamic left/right shoulder swap for cover corners & Q/E aim-lean,
/// and close-wall parallax protection.
[DefaultExecutionOrder(-25)]
public class OverShoulderCamera : MonoBehaviour
{
    readonly PhysicsHitBuffer casts = new();

    public Transform target;
    public float distance = 1.72f;
    public float height = 1.60f;
    public float shoulder = 0.56f;
    public float fov = 56f;
    public float mouseSensitivity = 2.4f;
    public float gamepadYawSpeed = 165f;
    public float gamepadPitchSpeed = 118f;

    [Header("Pitch clamps")]
    public float minPitch3P = -48f;
    public float maxPitch3P = 58f;
    public float minPitch1P = -70f;
    public float maxPitch1P = 74f;

    [Header("Aim framing (3P)")]
    public float distanceAim = 1.12f;
    public float heightAim = 1.63f;
    public float shoulderAim = 0.45f;
    public float fovAim = 42f;

    [Header("First person")]
    public bool firstPerson;
    public float eyeHeight = 1.79f;
    [Tooltip("Forward offset from the animated head bone, in metres.")]
    public float eyeForward = 0.10f;
    public float fovFirstPerson = 76f;
    public float fovFirstPersonAim = 52f;

    [Header("Cinematic third-person (AAA OTS)")]
    public bool cinematic = true;
    public float cinematicDistance = 1.72f;
    public float cinematicHeight = 1.60f;
    public float cinematicShoulder = 0.56f;
    public float cinematicFov = 56f;
    public float cinematicAimDistance = 1.12f;
    public float cinematicAimShoulder = 0.45f;
    public float cinematicRoll = 0.0f;

    [Header("AAA Dynamic OTS Feel")]
    [Tooltip("Extra boom pullback when sprinting for wide tactical awareness.")]
    public float sprintDistanceBoost = 0.34f;
    [Tooltip("Extra FOV kick when sprinting for speed sensation.")]
    public float sprintFovBoost = 7.0f;
    [Tooltip("Slight pivot drop when sprinting to match forward athletic lean.")]
    public float sprintHeightDrop = 0.06f;
    [Tooltip("Tighter boom pull when crouched for stealthy tactical framing.")]
    public float crouchDistancePull = -0.14f;
    [Tooltip("Subtle horizontal follow-lag behind capsule movement (tightens to 0 in ADS).")]
    public float followLagStrength = 0.095f;
    [Tooltip("Subtle camera lead & bank when strafing left/right.")]
    public float strafeLeadOffset = 0.075f;
    public float strafeBankDegrees = 1.05f;
    [Tooltip("Subtle handheld footstep/breathing cadence in 3P (damped 85% in ADS).")]
    public float handheldBobStrength = 0.0085f;
    [Tooltip("Extra outward clearance at mid-arc during left/right shoulder swap so camera glides cleanly around the head.")]
    public float shoulderSwapArcOut = 0.10f;
    [Tooltip("Smooth collision recovery speed (fast snap-in, silky ease-out around corners).")]
    public float collisionSnapInSpeed = 28f;
    public float collisionEaseOutSpeed = 7.5f;

    [Header("Tactical framing")]
    [Tooltip("Keep the character at the same screen position when ADS changes boom length and FOV.")]
    public bool preserveAimFraming = false;
    [Tooltip("How far the 3P camera travels sideways with a full lean, in metres.")]
    public float leanCameraLateral = 0.32f;
    [Tooltip("How far the 3P pivot drops at full lean, in metres.")]
    public float leanCameraDrop = 0.040f;
    [Tooltip("How far the 3P camera pivot lowers when crouched, in metres.")]
    public float crouchPivotDrop = 0.46f;

    [Header("Anti-Clipping")]
    [Tooltip("Extra margin to keep clear of walls when clamping the camera.")]
    public float cameraWallMargin = 0.03f;
    [Tooltip("How far from the player body to start the body-to-camera wall check (prevents body clipping into walls when camera is pushed close).")]
    public float bodyToCameraCheckStart = 0.35f;
    [Tooltip("In first-person, fade arms out when the camera is this close to a wall (0 = disabled).")]
    public float firstPersonWallFadeStart = 0.25f;

    float yaw;
    float pitch = 4f;
    float smoothedShoulder;
    float shoulderSideSign = 1f;     // +1 right shoulder, -1 left shoulder
    int manualShoulderSide = 1;
    float smoothedPivotY;
    Vector3 smoothedTargetXZ;
    bool pivotInitialized;
    float currentFov = 56f;
    [Header("Rig traversal framing")]
    public float rigJogDistance = 3.65f;
    public float rigTravelDistance = 5.25f;
    public float rigTravelFov = 71f;
    RigLocomotion rig;
    float rigBlend, travelBlend;
    float smoothedSprint;
    float smoothedStrafeX;
    float smoothedCollisionDist = -1f;
    float bobPhase;
    float yawVel, pitchVel;
    float trauma;

    TacticalCharacterAnimation characterAnim;
    PlayerMotor motor;
    Camera cam;

    public float Yaw => yaw;
    public float Pitch => pitch;
    public float YawVelocity => yawVel;
    public float PitchVelocity => pitchVel;
    public float Trauma => trauma;
    public float ShoulderSide => shoulderSideSign;

    public void AddShake(float amount)
    {
        trauma = Mathf.Clamp01(trauma + Mathf.Max(0f, amount));
    }

    public void SetFirstPerson(bool on)
    {
        firstPerson = on;
        float minP = firstPerson ? minPitch1P : minPitch3P;
        float maxP = firstPerson ? maxPitch1P : maxPitch3P;
        pitch = Mathf.Clamp(pitch, minP, maxP);
        ApplyBodyVisibility();
    }

    void ApplyBodyVisibility()
    {
        if (target == null) return;
        var combat = target.GetComponent<PlayerCombat>();
        Transform held = combat != null ? combat.HeldTransform : null;
        foreach (var r in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r == null || r.name == "Nicholas_Arms_FP") continue;
            if (held != null && r.transform.IsChildOf(held)) continue;
            r.enabled = !firstPerson;
        }
    }

    public void SnapYawToTarget()
    {
        if (target != null)
        {
            yaw = target.eulerAngles.y;
            smoothedPivotY = target.position.y + (cinematic ? cinematicHeight : height);
            smoothedTargetXZ = new Vector3(target.position.x, 0f, target.position.z);
            smoothedCollisionDist = -1f;
            pivotInitialized = true;
            yawVel = pitchVel = 0f;
        }
    }

    void Start()
    {
        cam = GetComponent<Camera>();
        ResolveTarget();
        if (target != null)
        {
            yaw = target.eulerAngles.y;
            smoothedPivotY = target.position.y + (cinematic ? cinematicHeight : height);
            smoothedTargetXZ = new Vector3(target.position.x, 0f, target.position.z);
            pivotInitialized = true;
        }
        smoothedShoulder = (cinematic ? cinematicShoulder : shoulder) * shoulderSideSign;
        currentFov = firstPerson ? fovFirstPerson : (cinematic ? cinematicFov : fov);
        mouseSensitivity = PlayerPrefs.GetFloat("set.sensitivity", mouseSensitivity);

        if (cam != null)
        {
            cam.fieldOfView = currentFov;
            cam.nearClipPlane = 0.02f;
            cam.allowHDR = true;
            cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            if (!cam.TryGetComponent<UniversalAdditionalCameraData>(out var uacd))
                uacd = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            uacd.renderPostProcessing = true;
            if (uacd.antialiasing == AntialiasingMode.None)
                uacd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            uacd.antialiasingQuality = AntialiasingQuality.High;
        }

        LockCursor();
        ApplyBodyVisibility();
    }

    static bool CursorBlocked => RigGamepad.Captured || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);

    static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && !CursorBlocked) LockCursor();
    }

    void ResolveTarget()
    {
        if (target == null || !target.gameObject.activeInHierarchy)
        {
            if (MatchManager.I != null && MatchManager.I.PlayerCombatant != null)
                target = MatchManager.I.PlayerCombatant.transform;
            else
            {
                var p = GameObject.Find("Player");
                if (p != null) target = p.transform;
            }
        }
        if (target != null)
        {
            bool changed = motor == null || motor.transform != target;
            if (characterAnim == null || characterAnim.transform.root != target)
                characterAnim = target.GetComponentInChildren<TacticalCharacterAnimation>(true);
            if (motor == null || motor.transform != target)
                motor = target.GetComponent<PlayerMotor>();
            if (changed)
            {
                rig = target.GetComponent<RigLocomotion>();
                ApplyBodyVisibility();
            }
        }
    }

    void Update()
    {
        ResolveTarget();
        if (target == null) return;

        bool blockedUI = CursorBlocked;
        if (!blockedUI && Application.isFocused &&
            (Cursor.lockState != CursorLockMode.Locked || Cursor.visible))
            LockCursor();

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        var mouse = Mouse.current;
        if (!blockedUI && ((kb != null && kb.vKey.wasPressedThisFrame) || (pad != null && pad.selectButton.wasPressedThisFrame)))
            SetFirstPerson(!firstPerson);
        if (!blockedUI && !firstPerson && ((kb != null && kb.leftAltKey.wasPressedThisFrame) || (mouse != null && mouse.middleButton.wasPressedThisFrame)))
            manualShoulderSide = -manualShoulderSide;
#else
        if (!blockedUI && Input.GetKeyDown(KeyCode.V))
            SetFirstPerson(!firstPerson);
        if (!blockedUI && !firstPerson && Input.GetKeyDown(KeyCode.LeftAlt))
            manualShoulderSide = -manualShoulderSide;
#endif

        if (blockedUI)
        {
            yawVel = Mathf.Lerp(yawVel, 0f, 1f - Mathf.Exp(-18f * Time.deltaTime));
            pitchVel = Mathf.Lerp(pitchVel, 0f, 1f - Mathf.Exp(-18f * Time.deltaTime));
            return;
        }

        mouseSensitivity = PlayerPrefs.GetFloat("set.sensitivity", mouseSensitivity);
        float aim = characterAnim != null ? characterAnim.AimBlend : (motor != null && motor.Aiming ? 1f : 0f);
        float adsSensScale = Mathf.Lerp(1f, 0.72f, aim);

        float deltaYaw = 0f;
        float deltaPitch = 0f;

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            Vector2 md = Mouse.current.delta.ReadValue() * 0.075f;
            deltaYaw += md.x * mouseSensitivity * adsSensScale;
            deltaPitch += md.y * mouseSensitivity * adsSensScale;
        }
        if (Gamepad.current != null)
        {
            Vector2 rs = Gamepad.current.rightStick.ReadValue();
            float mag = rs.magnitude;
            if (mag > 0.14f)
            {
                float curved = Mathf.Pow(Mathf.Clamp01((mag - 0.14f) / 0.86f), 1.45f);
                Vector2 stick = rs.normalized * curved;
                float sensRatio = Mathf.Clamp(mouseSensitivity / 2.4f, 0.35f, 3.0f);
                deltaYaw += stick.x * gamepadYawSpeed * sensRatio * adsSensScale * Time.deltaTime;
                deltaPitch += stick.y * gamepadPitchSpeed * sensRatio * adsSensScale * Time.deltaTime;
            }
        }
#else
        deltaYaw += Input.GetAxis("Mouse X") * 2.2f * mouseSensitivity * adsSensScale;
        deltaPitch += Input.GetAxis("Mouse Y") * 2.2f * mouseSensitivity * adsSensScale;
#endif

        float prevYaw = yaw;
        float prevPitch = pitch;

        yaw = Mathf.Repeat(yaw + deltaYaw + 180f, 360f) - 180f;
        float minP = firstPerson ? minPitch1P : minPitch3P;
        float maxP = firstPerson ? maxPitch1P : maxPitch3P;
        pitch = Mathf.Clamp(pitch - deltaPitch, minP, maxP);

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);
        trauma = Mathf.Max(0f, trauma - dt * 1.45f);
        float instYawVel = Mathf.Clamp(Mathf.DeltaAngle(prevYaw, yaw) / dt, -720f, 720f);
        float instPitchVel = Mathf.Clamp((pitch - prevPitch) / dt, -720f, 720f);
        float smooth = 1f - Mathf.Exp(-18f * dt);
        yawVel = Mathf.Lerp(yawVel, instYawVel, smooth);
        pitchVel = Mathf.Lerp(pitchVel, instPitchVel, smooth);
    }

    public void FollowLock(Transform owner, Vector3 point)
    {
        if (target != owner || CursorBlocked) return;
        Vector3 delta = point - transform.position;
        if (delta.sqrMagnitude < .04f) return;
        var angles = Quaternion.LookRotation(delta).eulerAngles;
        float blend = 1f - Mathf.Exp(-11f * Time.deltaTime);
        yaw = Mathf.LerpAngle(yaw, angles.y, blend);
        pitch = Mathf.Clamp(Mathf.LerpAngle(pitch, angles.x, blend),
            firstPerson ? minPitch1P : minPitch3P, firstPerson ? maxPitch1P : maxPitch3P);
    }

    void LateUpdate()
    {
        if (characterAnim != null && characterAnim.isActiveAndEnabled && !characterAnim.Dead)
            return;
        UpdateCameraPose();
    }

    public void UpdateCameraPose()
    {
        ResolveTarget();
        if (target == null) return;
        if (cam == null) cam = GetComponent<Camera>();

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);
        float aim = characterAnim != null ? characterAnim.AimBlend : 0f;
        float tAim = aim * aim * (3f - 2f * aim); // Smooth-step ADS curve for crisp AAA zoom feel
        float lean = motor != null ? motor.LeanAmount : 0f;
        float crouch = motor != null ? motor.CrouchBlend : 0f;
        bool inCover = motor != null && motor.InCover;
        float planarSpeed = motor != null ? motor.PlanarSpeed : 0f;
        bool traversing = motor != null && motor.OwnedByRig && rig != null && !inCover;
        float travel = traversing ? Mathf.InverseLerp(rig.tuning.jogSpeed, rig.MaxSprintSpeed, planarSpeed) : 0f;
        if (traversing && rig.IsAbilityState)
            travel = rig.Charging ? Mathf.Max(travel, rig.Charge01) : 1f;
        rigBlend = Mathf.Lerp(rigBlend, traversing ? 1f : 0f, 1f - Mathf.Exp(-9f * dt));
        travelBlend = Mathf.Lerp(travelBlend, travel, 1f - Mathf.Exp(-(travel > travelBlend ? 10f : 4f) * dt));
        bool sprinting = motor != null && motor.Sprinting && planarSpeed > 0.35f && aim < 0.05f && crouch < 0.2f;
        smoothedSprint = Mathf.Lerp(smoothedSprint, sprinting ? 1f : 0f, 1f - Mathf.Exp(-7.5f * dt));
        float wantStrafe = (motor != null && planarSpeed > 0.25f) ? Mathf.Clamp(motor.MoveDirection.x, -1f, 1f) : 0f;
        smoothedStrafeX = Mathf.Lerp(smoothedStrafeX, wantStrafe, 1f - Mathf.Exp(-8.5f * dt));

        float recoilPitch = characterAnim != null ? characterAnim.Recoil * 1.10f : 0f;
        float shake = trauma * trauma;
        float shakeTime = Time.time * 31.7f;
        float shakePitch = (Mathf.PerlinNoise(shakeTime, 0.13f) - 0.5f) * 2f * shake;
        float shakeYaw = (Mathf.PerlinNoise(0.71f, shakeTime) - 0.5f) * 2f * shake;
        float shakeRoll = (Mathf.PerlinNoise(shakeTime, shakeTime) - 0.5f) * 2f * shake;

        float baseFov3P = (cinematic ? cinematicFov : fov) + smoothedSprint * sprintFovBoost;
        float fov3P = Mathf.Lerp(baseFov3P, fovAim, tAim);
        float travelFov = Mathf.Lerp(61f, rigTravelFov, travelBlend);
        fov3P = Mathf.Lerp(fov3P, Mathf.Lerp(travelFov, 48f + 7f * travelBlend, tAim), rigBlend);
        float wantFov = firstPerson
            ? Mathf.Lerp(fovFirstPerson, fovFirstPersonAim, tAim)
            : fov3P;
        currentFov = Mathf.Lerp(currentFov, wantFov, 1f - Mathf.Exp(-14f * dt));

        if (cam != null)
        {
            cam.nearClipPlane = 0.02f;
            cam.fieldOfView = currentFov;
        }

        if (firstPerson)
        {
            float roll1P = -lean * 5.2f;
            Quaternion rot1P = Quaternion.Euler(pitch - recoilPitch + shakePitch * 0.7f, yaw + shakeYaw * 0.7f, roll1P + shakeRoll * 0.7f);

            float effEyeH = eyeHeight - crouch * 0.50f;
            Vector3 centerOrigin = target.position + Vector3.up * effEyeH;
            Vector3 desiredEye = characterAnim != null
                ? characterAnim.GetStabilizedEyePosition(centerOrigin, yaw, pitch, lean, eyeForward)
                : centerOrigin + Quaternion.Euler(0f, yaw, 0f) * new Vector3(lean * leanCameraLateral, -Mathf.Abs(lean) * 0.04f, eyeForward);

            desiredEye = ClampSegmentCollision(centerOrigin, desiredEye, 0.07f);
            transform.SetPositionAndRotation(desiredEye, rot1P);

            // First-person wall-proximity culling: fade arms when close to a wall
            // so they don't clip into geometry when looking at a wall up close.
            if (firstPersonWallFadeStart > 0.001f && characterAnim != null)
            {
                Vector3 camFwd = transform.forward;
                var wallHits = casts.Sphere(desiredEye, 0.05f, camFwd, firstPersonWallFadeStart, ~0);
                float nearestWall = firstPersonWallFadeStart;
                bool wallHit = false;
                foreach (var h in wallHits)
                {
                    if (ShouldIgnoreCameraCollider(h.collider)) continue;
                    if (h.distance < nearestWall)
                    {
                        nearestWall = h.distance;
                        wallHit = true;
                    }
                }
                float fade = wallHit ? Mathf.Clamp01((firstPersonWallFadeStart - nearestWall) / firstPersonWallFadeStart) : 0f;
                characterAnim.SetFirstPersonArmFade(fade);
            }

            return;
        }

        // Dynamic tactical shoulder side: swaps cleanly over left shoulder when leaning left (Q)
        // or facing/peeking a left cover edge so cover walls never block the reticle!
        float wantShoulderSign = manualShoulderSide;
        if (motor != null)
        {
            if (motor.LeanTarget < 0 || lean < -0.25f)
                wantShoulderSign = -1f;
            else if (motor.LeanTarget > 0 || lean > 0.25f)
                wantShoulderSign = 1f;
            else if (inCover)
                wantShoulderSign = motor.CoverFacingSide < 0 ? -1f : 1f;
        }
        shoulderSideSign = Mathf.Lerp(shoulderSideSign, wantShoulderSign, 1f - Mathf.Exp(-10.5f * dt));
        // Mid-swap arc clearance (peaks when shoulderSideSign crosses 0) so camera glides around head instead of through hair
        float swapArc = Mathf.Clamp01(1f - Mathf.Abs(shoulderSideSign));

        // Pitch-adaptive boom framing:
        // - Looking UP (pitch < -8): pull slightly closer & drop pivot slightly so ground doesn't clip and sightline clears shoulder
        // - Looking DOWN (pitch > 15): lift pivot slightly & widen shoulder slightly so we look down over the shoulder instead of at top of skull
        float lookUpT = Mathf.Clamp01((-pitch - 8f) / 36f);
        float lookDownT = Mathf.Clamp01((pitch - 15f) / 38f);

        float hipDist = (cinematic ? cinematicDistance : distance)
                      + smoothedSprint * sprintDistanceBoost
                      + crouch * crouchDistancePull;
        float aimDist = cinematic ? cinematicAimDistance : distanceAim;
        float d = Mathf.Lerp(hipDist, aimDist, tAim);
        float travelDistance = Mathf.Lerp(rigJogDistance, rigTravelDistance, travelBlend);
        d = Mathf.Lerp(d, Mathf.Lerp(travelDistance, 1.55f + 2.65f * travelBlend, tAim), rigBlend);
        d += swapArc * shoulderSwapArcOut - lookUpT * 0.24f + lookDownT * 0.14f;
        if (inCover && !motor.CoverPeeking)
            d *= 0.90f; // Intimate tactical cover framing

        float baseShoulder = cinematic
            ? Mathf.Lerp(cinematicShoulder, cinematicAimShoulder, tAim)
            : Mathf.Lerp(shoulder, shoulderAim, tAim);
        baseShoulder += lookDownT * 0.08f;
        float framingScale = 1f;
        if (preserveAimFraming)
        {
            float refDistance = cinematic ? cinematicDistance : distance;
            float refFov = cinematic ? cinematicFov : fov;
            float reference = Mathf.Max(0.01f, refDistance * Mathf.Tan(refFov * 0.5f * Mathf.Deg2Rad));
            float current = Mathf.Max(0.01f, d * Mathf.Tan(wantFov * 0.5f * Mathf.Deg2Rad));
            framingScale = current / reference;
        }
        float strafeOffset = smoothedStrafeX * strafeLeadOffset * (1f - tAim * 0.75f);
        float targetShoulder = baseShoulder * framingScale * shoulderSideSign + strafeOffset;
        smoothedShoulder = Mathf.Lerp(smoothedShoulder, targetShoulder, 1f - Mathf.Exp(-12f * dt));

        float baseHeight = cinematic
            ? Mathf.Lerp(cinematicHeight, heightAim, tAim)
            : Mathf.Lerp(height, heightAim, tAim);
        baseHeight += -smoothedSprint * sprintHeightDrop - lookUpT * 0.07f + lookDownT * 0.10f;
        baseHeight = Mathf.Lerp(baseHeight, Mathf.Lerp(1.28f, 1.58f, tAim), rigBlend);
        float wantH = target.position.y + baseHeight - crouch * crouchPivotDrop - Mathf.Abs(lean) * leanCameraDrop;
        Vector3 curXZ = new Vector3(target.position.x, 0f, target.position.z);
        if (!pivotInitialized || Mathf.Abs(wantH - smoothedPivotY) > 10f || (curXZ - smoothedTargetXZ).sqrMagnitude > 100f)
        {
            smoothedPivotY = wantH;
            smoothedTargetXZ = curXZ;
            pivotInitialized = true;
        }
        else
        {
            smoothedPivotY = Mathf.Lerp(smoothedPivotY, wantH, 1f - Mathf.Exp(-16f * dt));
            // Bound vertical framing error continuously, even when launch speed exceeds 40 m/s.
            float maxDrop = Mathf.Lerp(0.4f, 0.17f, rigBlend);
            smoothedPivotY = Mathf.Clamp(smoothedPivotY, wantH - maxDrop, wantH + maxDrop);
            // Critically damped horizontal camera lag (gives AAA grounded weight during movement, tightens to 0 in ADS)
            float lagStiffness = Mathf.Lerp(15f, 45f, tAim);
            smoothedTargetXZ = Vector3.Lerp(smoothedTargetXZ, curXZ, 1f - Mathf.Exp(-lagStiffness * dt));
            Vector3 lagDelta = smoothedTargetXZ - curXZ;
            float maxLag = followLagStrength * (1f - tAim * 0.90f);
            if (lagDelta.magnitude > maxLag)
                smoothedTargetXZ = curXZ + lagDelta.normalized * maxLag;
        }

        // Subtle tactical handheld locomotion & breathing cadence (damped 85% during ADS)
        float speedNorm = Mathf.Clamp01(planarSpeed / 3.4f);
        float bobFreq = Mathf.Lerp(1.4f, Mathf.Lerp(6.2f, 9.6f, smoothedSprint), speedNorm);
        bobPhase += dt * bobFreq;
        float bobScale = handheldBobStrength * Mathf.Lerp(1f, 0.15f, tAim) * Mathf.Lerp(0.28f, 1.0f + smoothedSprint * 0.45f, speedNorm);
        bobScale *= 1f - travelBlend;
        float bobY = Mathf.Sin(bobPhase * 2f) * bobScale;
        float bobX = Mathf.Cos(bobPhase) * bobScale * 0.60f;

        Quaternion yawOnly = Quaternion.Euler(0f, yaw, 0f);
        float coverPeekLat = (inCover && motor != null && motor.CoverPeeking) ? shoulderSideSign * 0.18f : 0f;
        Vector3 pivot = new Vector3(smoothedTargetXZ.x, smoothedPivotY + bobY, smoothedTargetXZ.z)
                      + yawOnly * Vector3.right * (lean * leanCameraLateral + coverPeekLat + bobX);

        float cinematicRollNow = cinematic ? cinematicRoll * shoulderSideSign * (1f - tAim * 0.85f) : 0f;
        float strafeRollNow = -smoothedStrafeX * strafeBankDegrees * (1f - tAim * 0.80f);
        float roll3P = -lean * 3.1f + strafeRollNow + cinematicRollNow + shakeRoll * 0.8f;
        Quaternion lookRot = Quaternion.Euler(pitch - recoilPitch * 0.5f + shakePitch * 0.8f, yaw + shakeYaw * 0.8f, roll3P);

        Vector3 desiredOffset = lookRot * new Vector3(smoothedShoulder, 0f, -d);
        Vector3 rawTargetPos = pivot + desiredOffset;
        Vector3 clampedPos = ClampSegmentCollision(pivot, rawTargetPos, 0.15f);

        // Smooth collision boom: snap in fast around walls, ease out smoothly once clear!
        float rawDist = (rawTargetPos - pivot).magnitude;
        float clampedDist = (clampedPos - pivot).magnitude;
        if (smoothedCollisionDist < 0f || clampedDist < smoothedCollisionDist)
            smoothedCollisionDist = smoothedCollisionDist < 0f
                ? clampedDist
                : Mathf.Lerp(smoothedCollisionDist, clampedDist, 1f - Mathf.Exp(-collisionSnapInSpeed * dt));
        else
            smoothedCollisionDist = Mathf.Lerp(smoothedCollisionDist, Mathf.Min(clampedDist, rawDist), 1f - Mathf.Exp(-collisionEaseOutSpeed * dt));

        Vector3 desired = rawDist > 0.001f
            ? pivot + (rawTargetPos - pivot).normalized * Mathf.Min(clampedDist, smoothedCollisionDist)
            : clampedPos;

        // Body-to-camera anti-clipping: cast from upper chest/shoulder height (NEVER target.position at the feet!)
        // and clamp along the shoulder-height boom so low obstacles, curbs, shells, or debris can NEVER pull the
        // camera downward into the character's legs.
        if (target != null && motor != null && !firstPerson)
        {
            Vector3 chestOrigin = new Vector3(target.position.x, smoothedPivotY - 0.14f, target.position.z);
            Vector3 toCam = desired - chestOrigin;
            float camDist = toCam.magnitude;
            if (camDist > bodyToCameraCheckStart)
            {
                Vector3 dirToCam = toCam / camDist;
                float checkLen = camDist - bodyToCameraCheckStart;
                var bodyHits = casts.Sphere(
                    chestOrigin + dirToCam * bodyToCameraCheckStart,
                    0.12f,
                    dirToCam,
                    checkLen,
                    ~0);
                float closestBody = checkLen;
                bool bodyHitAny = false;
                foreach (var h in bodyHits)
                {
                    if (ShouldIgnoreCameraCollider(h.collider)) continue;
                    if (h.distance < closestBody)
                    {
                        closestBody = h.distance;
                        bodyHitAny = true;
                    }
                }
                if (bodyHitAny)
                {
                    float bodyClampDist = Mathf.Max(0.28f, bodyToCameraCheckStart + closestBody - cameraWallMargin);
                    desired = chestOrigin + dirToCam * Mathf.Min(camDist, bodyClampDist);
                }
            }
        }

        desired += transform.right * (shakeYaw * 0.010f) + transform.up * (shakePitch * 0.008f);
        transform.SetPositionAndRotation(desired, lookRot);
    }

    bool ShouldIgnoreCameraCollider(Collider col)
    {
        if (col == null || col.isTrigger) return true;
        if (col.gameObject.layer == 2) return true; // Ignore Raycast (brass shells, debris, VFX)
        if (target != null && col.transform.IsChildOf(target)) return true;
        if (col.GetComponentInParent<BallisticVfxPool>() != null) return true;
        if (col.GetComponentInParent<DebrisFragment>() != null) return true;
        if (col.GetComponentInParent<Combatant>() != null) return true;
        var rb = col.attachedRigidbody;
        if (rb != null && !rb.isKinematic && col.bounds.size.magnitude < 0.65f) return true;
        return false;
    }

    Vector3 ClampSegmentCollision(Vector3 from, Vector3 to, float radius)
    {
        Vector3 delta = to - from;
        float dist = delta.magnitude;
        if (dist < 0.001f) return to;
        Vector3 dir = delta / dist;

        var hits = casts.Sphere(from, radius, dir, dist, ~0);
        float closest = dist;
        bool hitAny = false;
        foreach (var h in hits)
        {
            if (ShouldIgnoreCameraCollider(h.collider)) continue;
            if (h.distance < closest)
            {
                closest = h.distance;
                hitAny = true;
            }
        }
        return hitAny ? from + dir * Mathf.Max(0.22f, closest - cameraWallMargin) : to;
    }

    public Vector3 GetWorldAimPoint(float maxRange = 120f, LayerMask mask = default, bool clampClose = true)
    {
        if (mask.value == 0) mask = ~0;
        Vector3 camOrigin = transform.position;
        Vector3 dir = transform.forward;

        float startOffset = 0f;
        float minForwardFromPlayer = 2.6f;
        if (!firstPerson && target != null)
        {
            float chestY = motor != null ? Mathf.Lerp(1.48f, 0.98f, motor.CrouchBlend) : 1.48f;
            Vector3 playerChest = target.position + Vector3.up * chestY;
            float proj = Vector3.Dot(playerChest - camOrigin, dir);
            startOffset = Mathf.Max(0f, proj + 0.40f);
            minForwardFromPlayer = 8.0f;
        }

        Vector3 rayStart = camOrigin + dir * startOffset;
        float minTotalDist = startOffset + minForwardFromPlayer;

        var hits = casts.Ray(rayStart, dir, Mathf.Max(1f, maxRange - startOffset), mask);
        float nearest = float.PositiveInfinity;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.isTrigger) continue;
            if (h.collider.gameObject.layer == 2) continue; // Ignore Raycast (brass shells, debris)
            if (target != null && h.collider.transform.IsChildOf(target)) continue;
            if (h.collider.GetComponentInParent<BallisticVfxPool>() != null) continue;
            nearest = Mathf.Min(nearest, h.distance);
        }
        if (float.IsPositiveInfinity(nearest)) return camOrigin + dir * maxRange;
        float totalDist = startOffset + nearest;
        return camOrigin + dir * (clampClose ? Mathf.Max(minTotalDist, totalDist) : totalDist);
    }
}
