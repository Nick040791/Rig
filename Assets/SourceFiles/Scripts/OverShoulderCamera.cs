using UnityEngine;
using UnityEngine.Rendering.Universal;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Tactical 1P / 3P camera controller.
/// Keeps Nicholas comfortably framed in 3P (never pushed off-screen) and prevents close-wall parallax flips.
[DefaultExecutionOrder(-25)]
public class OverShoulderCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 1.70f;
    public float height = 1.56f;
    public float shoulder = 0.56f;
    public float fov = 55f;
    public float mouseSensitivity = 2.4f;
    public float gamepadYawSpeed = 165f;
    public float gamepadPitchSpeed = 118f;

    [Header("Pitch clamps")]
    public float minPitch3P = -40f;
    public float maxPitch3P = 55f;
    public float minPitch1P = -70f;
    public float maxPitch1P = 74f;

    [Header("Aim framing (3P)")]
    public float distanceAim = 1.22f;
    public float heightAim = 1.60f;
    public float shoulderAim = 0.48f;
    public float fovAim = 45f;

    [Header("First person")]
    public bool firstPerson;
    public float eyeHeight = 1.79f;
    [Tooltip("Forward offset from the animated head bone, in metres.")]
    public float eyeForward = 0.10f;
    public float fovFirstPerson = 76f;
    public float fovFirstPersonAim = 52f;

    [Header("Cinematic third-person")]
    public bool cinematic = true;
    public float cinematicDistance = 2.20f;
    public float cinematicHeight = 1.30f;
    public float cinematicShoulder = 0.84f;
    public float cinematicFov = 50f;
    public float cinematicAimDistance = 1.45f;
    public float cinematicAimShoulder = 0.62f;
    public float cinematicRoll = 0.9f;

    [Header("Tactical framing")]
    [Tooltip("Keep the character at the same screen position when ADS changes boom length and FOV.")]
    public bool preserveAimFraming = true;
    [Tooltip("How far the 3P camera travels sideways with a full lean, in metres.")]
    public float leanCameraLateral = 0.24f;
    [Tooltip("How far the 3P pivot drops at full lean, in metres.")]
    public float leanCameraDrop = 0.030f;

    float yaw;
    float pitch = 2f;
    float smoothedShoulder;
    float smoothedPivotY;
    bool pivotInitialized;
    float currentFov = 60f;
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
            smoothedPivotY = target.position.y + height;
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
            smoothedPivotY = target.position.y + height;
            pivotInitialized = true;
        }
        smoothedShoulder = shoulder;
        currentFov = firstPerson ? fovFirstPerson : fov;
        mouseSensitivity = PlayerPrefs.GetFloat("set.sensitivity", mouseSensitivity);

        if (cam != null)
        {
            cam.fieldOfView = currentFov;
            cam.nearClipPlane = 0.02f;
            if (!cam.TryGetComponent<UniversalAdditionalCameraData>(out var uacd))
                uacd = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            uacd.renderPostProcessing = true;
            if (uacd.antialiasing == AntialiasingMode.None)
                uacd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        ApplyBodyVisibility();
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
            if (changed) ApplyBodyVisibility();
        }
    }

    void Update()
    {
        ResolveTarget();
        if (target == null) return;

        bool blockedUI = GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver);

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if (!blockedUI && ((kb != null && kb.vKey.wasPressedThisFrame) || (pad != null && pad.buttonNorth.wasPressedThisFrame)))
            SetFirstPerson(!firstPerson);
#else
        if (!blockedUI && Input.GetKeyDown(KeyCode.V))
            SetFirstPerson(!firstPerson);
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
        float lean = motor != null ? motor.LeanAmount : 0f;
        float recoilPitch = characterAnim != null ? characterAnim.Recoil * 1.10f : 0f;
        float shake = trauma * trauma;
        float shakeTime = Time.time * 31.7f;
        float shakePitch = (Mathf.PerlinNoise(shakeTime, 0.13f) - 0.5f) * 2f * shake;
        float shakeYaw = (Mathf.PerlinNoise(0.71f, shakeTime) - 0.5f) * 2f * shake;
        float shakeRoll = (Mathf.PerlinNoise(shakeTime, shakeTime) - 0.5f) * 2f * shake;

        float fov3P = cinematic ? Mathf.Lerp(cinematicFov, fovAim, aim) : Mathf.Lerp(fov, fovAim, aim);
        float wantFov = firstPerson
            ? Mathf.Lerp(fovFirstPerson, fovFirstPersonAim, aim)
            : fov3P;
        currentFov = Mathf.Lerp(currentFov, wantFov, 1f - Mathf.Exp(-14f * dt));

        if (cam != null)
        {
            cam.nearClipPlane = 0.02f;
            cam.fieldOfView = currentFov;
        }

        if (firstPerson)
        {
            float roll1P = -lean * 4.5f;
            Quaternion rot1P = Quaternion.Euler(pitch - recoilPitch + shakePitch * 0.7f, yaw + shakeYaw * 0.7f, roll1P + shakeRoll * 0.7f);

            Vector3 centerOrigin = target.position + Vector3.up * eyeHeight;
            Vector3 desiredEye = characterAnim != null
                ? characterAnim.GetStabilizedEyePosition(centerOrigin, yaw, pitch, lean, eyeForward)
                : centerOrigin + Quaternion.Euler(0f, yaw, 0f) * new Vector3(lean * leanCameraLateral, -Mathf.Abs(lean) * 0.04f, eyeForward);

            desiredEye = ClampSegmentCollision(centerOrigin, desiredEye, 0.07f);
            transform.SetPositionAndRotation(desiredEye, rot1P);
            return;
        }

        // 3P: one boom from a lean-aware pivot. Keeping the shoulder on the same
        // pivot-to-camera line during wall pull-in preserves the character's framing.
        float d = cinematic
            ? Mathf.Lerp(cinematicDistance, cinematicAimDistance, aim)
            : Mathf.Lerp(distance, distanceAim, aim);
        float baseShoulder = cinematic
            ? Mathf.Lerp(cinematicShoulder, cinematicAimShoulder, aim)
            : Mathf.Lerp(shoulder, shoulderAim, aim);
        float framingScale = 1f;
        if (preserveAimFraming)
        {
            float refDistance = cinematic ? cinematicDistance : distance;
            float refFov = cinematic ? cinematicFov : fov;
            float reference = Mathf.Max(0.01f, refDistance * Mathf.Tan(refFov * 0.5f * Mathf.Deg2Rad));
            float current = Mathf.Max(0.01f, d * Mathf.Tan(wantFov * 0.5f * Mathf.Deg2Rad));
            framingScale = current / reference;
        }
        float targetShoulder = baseShoulder * framingScale;
        smoothedShoulder = Mathf.Lerp(smoothedShoulder, targetShoulder, 1f - Mathf.Exp(-12f * dt));

        float baseHeight = cinematic ? Mathf.Lerp(cinematicHeight, heightAim, aim) : Mathf.Lerp(height, heightAim, aim);
        float wantH = target.position.y + baseHeight - Mathf.Abs(lean) * leanCameraDrop;
        if (!pivotInitialized || Mathf.Abs(wantH - smoothedPivotY) > 1.5f)
        {
            smoothedPivotY = wantH;
            pivotInitialized = true;
        }
        else
        {
            smoothedPivotY = Mathf.Lerp(smoothedPivotY, wantH, 1f - Mathf.Exp(-18f * dt));
        }

        Quaternion yawOnly = Quaternion.Euler(0f, yaw, 0f);
        Vector3 pivot = new Vector3(target.position.x, smoothedPivotY, target.position.z)
                      + yawOnly * Vector3.right * (lean * leanCameraLateral);
        float cinematicRollNow = cinematic ? cinematicRoll * (1f - aim * 0.85f) : 0f;
        float roll3P = -lean * 2.2f + cinematicRollNow + shakeRoll * 0.8f;
        Quaternion lookRot = Quaternion.Euler(pitch - recoilPitch * 0.5f + shakePitch * 0.8f, yaw + shakeYaw * 0.8f, roll3P);

        Vector3 desiredOffset = lookRot * new Vector3(smoothedShoulder, 0f, -d);
        Vector3 desired = ClampSegmentCollision(pivot, pivot + desiredOffset, 0.14f);
        desired += transform.right * (shakeYaw * 0.010f) + transform.up * (shakePitch * 0.008f);
        transform.SetPositionAndRotation(desired, lookRot);
    }

    Vector3 ClampSegmentCollision(Vector3 from, Vector3 to, float radius)
    {
        Vector3 delta = to - from;
        float dist = delta.magnitude;
        if (dist < 0.001f) return to;
        Vector3 dir = delta / dist;

        var hits = Physics.SphereCastAll(from, radius, dir, dist, ~0, QueryTriggerInteraction.Ignore);
        float closest = dist;
        bool hitAny = false;
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (target != null && h.collider.transform.root == target.root) continue;
            if (h.distance < closest)
            {
                closest = h.distance;
                hitAny = true;
            }
        }
        return hitAny ? from + dir * Mathf.Max(0.02f, closest - 0.03f) : to;
    }

    /// Computes a forward-safe world aim point under the centre of the screen.
    /// In 3P, starts the raycast ahead of Nicholas's torso plane. Weapon posing can
    /// additionally enforce a minimum convergence distance so close walls never
    /// twist the gun sideways; ballistics must pass clampClose:false so close
    /// targets are returned exactly.
    public Vector3 GetWorldAimPoint(float maxRange = 120f, LayerMask mask = default, bool clampClose = true)
    {
        if (mask.value == 0) mask = ~0;
        Vector3 camOrigin = transform.position;
        Vector3 dir = transform.forward;

        float startOffset = 0f;
        float minForwardFromPlayer = 2.6f;
        if (!firstPerson && target != null)
        {
            Vector3 playerChest = target.position + Vector3.up * 1.50f;
            float proj = Vector3.Dot(playerChest - camOrigin, dir);
            startOffset = Mathf.Max(0f, proj + 0.45f);
            minForwardFromPlayer = 8.0f;
        }

        Vector3 rayStart = camOrigin + dir * startOffset;
        float minTotalDist = startOffset + minForwardFromPlayer;

        var hits = Physics.RaycastAll(rayStart, dir, Mathf.Max(1f, maxRange - startOffset), mask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (target != null && h.collider.transform.root == target.root) continue;
            if (!clampClose) return h.point;
            float totalDist = startOffset + h.distance;
            return totalDist < minTotalDist ? camOrigin + dir * minTotalDist : h.point;
        }
        return camOrigin + dir * maxRange;
    }
}
