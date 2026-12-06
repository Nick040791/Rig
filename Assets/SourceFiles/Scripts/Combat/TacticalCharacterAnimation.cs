using UnityEngine;
using System.Linq;

/// Drives Nicholas's tactical upper-body kinematics, leaning, aim-walk turn footwork,
/// parallax-safe 1P/3P sight alignment (never twists sideways/backward at walls),
/// second-order spring recoil, and calibrated two-bone arm + finger grips.
[DefaultExecutionOrder(10)]
public class TacticalCharacterAnimation : MonoBehaviour
{
    public static readonly Quaternion HandMountFix = Quaternion.LookRotation(Vector3.up, Vector3.right);
    public static readonly Quaternion LeftHandFromCanonical = Quaternion.LookRotation(Vector3.left, Vector3.forward);

    [Header("Blending & Spring Recoil")]
    public float aimBlendSpeed = 8.0f;
    public float recoilPitch = 2.2f;
    public float recoilBack = 0.020f;

    [Header("Upper-Body Biomechanics")]
    public float maxLeanSpineAngle = 18f;
    public float swayStrength = 0.004f;
    public float maxSwayDegrees = 1.2f;
    public float max3PParallaxDegrees = 4.0f;
    [Tooltip("Natural hip yaw left uncorrected before the upper body is stabilized.")]
    public float hipTwistDeadzone = 2f;
    [Tooltip("How strongly ADS and first person cancel directional hip twist from strafe clips.")]
    public float hipTwistStabilization = 1f;
    [Tooltip("Hip-fire amount of pelvis stabilization; keeps the torso from following strafe clips.")]
    public float hipFireStabilization = 1.0f;

    [Header("Third-Person Prototype")]
    [Tooltip("Use the authored right-hand weapon pose for hip fire instead of forcing the weapon into a camera-relative position.")]
    public bool animationDrivenHip = true;
    [Range(0f, 1f)] public float hipSupportIk = 1.0f;

    [Header("Turn In Place")]
    public float turnFootSpeedMax = 0.85f;
    public float turnFootBlend = 0.75f;
    public float turnFootForward = 0.05f;
    public float turnCadence = 4.6f;

    [Header("Procedural Motion")]
    public float accelerationLean = 0.35f;
    public float accelerationHipShift = 0.002f;
    public float weaponSwitchTime = 0.25f;
    public float weaponSwitchDip = 0.18f;

    Animator anim;
    PlayerCombat combat;
    PlayerMotor motor;
    OverShoulderCamera ots;
    FootstepReceiver footsteps;

    Transform hips, spine, chest, upperChest, neck, head;
    Transform rightUpper, rightLower, rightHand;
    Transform leftUpper, leftLower, leftHand;
    Transform rightThumb1, rightThumb2, leftThumb1, leftThumb2;
    SkinnedMeshRenderer firstPersonArms;
    bool armsSetupAttempted;

    float aim;
    float recoil, recoilVel;
    float ikWeight = 1f;
    float sprintBlend;
    float gaitPhase;
    float nextStepPhase = Mathf.PI;
    float swayYaw, swayPitch;
    bool dead;
    Vector3 hitDirection = Vector3.forward;
    float hitFlinch;
    HitZone hitZone;
    Vector3 deathDirection = Vector3.forward;
    HitZone deathZone;
    float deathImpulse;
    int lastWeapon = -1;
    float weaponSwitch = 1f;
    float nextFireAnim;

    public float AimBlend => aim;
    public float Recoil => recoil;
    public bool Dead => dead;
    public Transform Head => head;

    void Awake()
    {
        anim = GetComponent<Animator>();
        combat = GetComponentInParent<PlayerCombat>();
        motor = GetComponentInParent<PlayerMotor>();
        footsteps = GetComponent<FootstepReceiver>();
        ResolveBones();
        EnsureFirstPersonArms();
    }

    void EnsureFirstPersonArms()
    {
        if (firstPersonArms != null || armsSetupAttempted) return;
        var body = GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
        if (body == null)
        {
            armsSetupAttempted = true;
            return;
        }
        var mesh = Resources.Load<Mesh>("Nicholas_Arms");
        if (mesh == null) return;
        armsSetupAttempted = true;

        var existing = body.transform.parent != null ? body.transform.parent.Find("Nicholas_Arms_FP") : null;
        if (existing != null)
        {
            firstPersonArms = existing.GetComponent<SkinnedMeshRenderer>();
            if (firstPersonArms != null) return;
        }

        var go = new GameObject("Nicholas_Arms_FP");
        go.transform.SetParent(body.transform.parent, false);
        go.transform.localPosition = body.transform.localPosition;
        go.transform.localRotation = body.transform.localRotation;
        go.transform.localScale = body.transform.localScale;
        firstPersonArms = go.AddComponent<SkinnedMeshRenderer>();
        firstPersonArms.sharedMesh = mesh;
        firstPersonArms.bones = body.bones;
        firstPersonArms.rootBone = body.rootBone;
        firstPersonArms.sharedMaterials = body.sharedMaterials;
        firstPersonArms.quality = body.quality;
        firstPersonArms.updateWhenOffscreen = body.updateWhenOffscreen;
        firstPersonArms.skinnedMotionVectors = body.skinnedMotionVectors;
        firstPersonArms.localBounds = body.localBounds;
        firstPersonArms.shadowCastingMode = body.shadowCastingMode;
        firstPersonArms.receiveShadows = body.receiveShadows;
        firstPersonArms.enabled = false;
    }

    void ResolveBones()
    {
        if (anim == null || anim.avatar == null) return;
        hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        spine = anim.GetBoneTransform(HumanBodyBones.Spine);
        chest = anim.GetBoneTransform(HumanBodyBones.Chest);
        upperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
        neck = anim.GetBoneTransform(HumanBodyBones.Neck);
        head = anim.GetBoneTransform(HumanBodyBones.Head);

        rightUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        leftUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);

        rightThumb1 = anim.GetBoneTransform(HumanBodyBones.RightThumbProximal);
        rightThumb2 = anim.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
        leftThumb1 = anim.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
        leftThumb2 = anim.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
    }

    public void Fire()
    {
        if (dead || anim == null) return;
        if (Time.time >= nextFireAnim)
        {
            anim.SetTrigger("Fire");
            nextFireAnim = Time.time + (combat != null && combat.Current.name == "P90" ? 0.20f : 0.12f);
        }
        float kick = combat != null && combat.Index == 1 ? 30f : 22f;
        recoilVel = Mathf.Min(recoilVel + kick, 32f);
        recoil = Mathf.Clamp01(recoil + 0.68f);
    }

    public void Reload()
    {
        if (!dead && anim != null) anim.SetTrigger("Reload");
    }

    public void Hit()
    {
        Hit(Vector3.forward, HitZone.Body);
    }

    public void Hit(Vector3 direction, HitZone zone)
    {
        if (dead || anim == null) return;
        hitDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.root.forward;
        hitZone = zone;
        hitFlinch = 1f;
        float dot = Vector3.Dot(transform.root.forward, hitDirection);
        anim.SetInteger("HitVariant", zone == HitZone.Head ? 0 : (dot < 0f ? 1 : 0));
        anim.SetTrigger("Damage");
    }

    public void Die()
    {
        Die(Vector3.forward, HitZone.Body);
    }

    public void Die(Vector3 direction, HitZone zone)
    {
        if (dead) return;
        dead = true;
        deathDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.root.forward;
        deathZone = zone;
        deathImpulse = 1f;
        if (anim == null) return;
        if (neck != null) neck.localScale = Vector3.one;
        if (head != null) head.localScale = Vector3.one;
        float dot = Vector3.Dot(transform.root.forward, deathDirection);
        anim.SetInteger("DeathVariant", zone == HitZone.Head ? 2 : (dot < 0f ? 1 : 0));
        anim.SetBool("Dead", true);
    }

    public void ResetAfterDeath()
    {
        dead = false;
        aim = recoil = recoilVel = sprintBlend = 0f;
        ikWeight = 1f;
        hitFlinch = 0f;
        deathImpulse = 0f;
        if (neck != null) neck.localScale = Vector3.one;
        if (head != null) head.localScale = Vector3.one;
        if (anim == null) return;
        anim.SetBool("Dead", false);
        anim.Play(combat != null && combat.Index == 1 ? "M1911_Move" : "P90_Move", 1, 0f);
    }

    public void Jump()
    {
        if (!dead && anim != null) anim.SetTrigger("Jump");
    }

    public void WeaponSwitched()
    {
        weaponSwitch = 0f;
    }

    public void Land()
    {
        if (!dead && anim != null) anim.SetTrigger("Land");
        footsteps?.TriggerLand();
    }

    void Update()
    {
        if (anim == null) return;
        if (combat == null) combat = GetComponentInParent<PlayerCombat>();
        if (motor == null) motor = GetComponentInParent<PlayerMotor>();
        if (footsteps == null) footsteps = GetComponent<FootstepReceiver>();

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);
        if (combat != null && combat.Index != lastWeapon)
        {
            bool initial = lastWeapon < 0;
            lastWeapon = combat.Index;
            anim.SetInteger("Weapon", lastWeapon);
            if (!initial) weaponSwitch = 0f;
        }
        weaponSwitch = Mathf.MoveTowards(weaponSwitch, 1f, dt / Mathf.Max(0.05f, weaponSwitchTime));
        hitFlinch = Mathf.MoveTowards(hitFlinch, 0f, dt * 2.4f);
        deathImpulse = Mathf.MoveTowards(deathImpulse, 0f, dt * 0.85f);

        bool reloading = combat != null && combat.Reloading;
        float targetAim = (motor != null && motor.Aiming && !dead && !reloading) ? 1f : 0f;
        aim = Mathf.MoveTowards(aim, targetAim, aimBlendSpeed * dt);

        // Second-order critically damped recoil spring (smooth kick & natural recovery)
        const float springK = 190f;
        const float springDamp = 26f;
        recoilVel += (-springK * recoil - springDamp * recoilVel) * dt;
        recoil = Mathf.Clamp(recoil + recoilVel * dt, 0f, 1.15f);
        if (recoil < 0.001f && Mathf.Abs(recoilVel) < 0.01f) { recoil = 0f; recoilVel = 0f; }

        float planarSpeed = motor != null ? motor.PlanarSpeed : 0f;
        Vector2 dir = motor != null ? motor.MoveDirection : Vector2.zero;
        bool grounded = motor == null || motor.Grounded;
        bool sprint = motor != null && motor.Sprinting && planarSpeed > 0.35f && !reloading && aim < 0.05f;

        sprintBlend = Mathf.MoveTowards(sprintBlend, sprint ? 1f : 0f, 6.5f * dt);
        float targetIk = (dead || reloading) ? 0f : 1f;
        ikWeight = Mathf.MoveTowards(ikWeight, targetIk, 8.0f * dt);

        // Aim-walk turn footwork: when turning in place (especially during ADS), feed lateral shuffle into locomotion!
        float turnDegPerSec = motor != null ? motor.RootTurnSpeed : 0f;
        float absTurn = Mathf.Abs(turnDegPerSec);
        float turnFootSpeed = 0f;
        Vector2 animDir = dir;

        if (grounded && planarSpeed < 0.22f && absTurn > 16f)
        {
            turnFootSpeed = Mathf.Clamp01((absTurn - 16f) / 95f) * turnFootSpeedMax;
            animDir = new Vector2(Mathf.Sign(turnDegPerSec) * turnFootBlend, turnFootForward).normalized;
        }

        float effectiveAnimSpeed = Mathf.Max(planarSpeed, turnFootSpeed);

        if (grounded && effectiveAnimSpeed > 0.10f)
        {
            float cadence = planarSpeed > 0.22f
                ? Mathf.Lerp(5.6f, 10.2f, Mathf.Clamp01((planarSpeed - 1.3f) / 2.8f))
                : turnCadence;
            gaitPhase += dt * cadence;
            if (gaitPhase >= nextStepPhase)
            {
                nextStepPhase += Mathf.PI;
                if (planarSpeed > 0.22f || absTurn > 45f)
                    footsteps?.TriggerStep(sprint ? 0.50f : (aim > 0.5f ? 0.24f : 0.36f));
            }
        }

        anim.SetFloat("Speed", effectiveAnimSpeed, 0.06f, dt);
        anim.SetFloat("MoveX", animDir.x, 0.08f, dt);
        anim.SetFloat("MoveY", animDir.y, 0.08f, dt);
        anim.SetFloat("WalkPlay", Mathf.Clamp(effectiveAnimSpeed / 1.70f, 0.45f, 1.60f));
        anim.SetFloat("RunPlay", Mathf.Clamp(planarSpeed / 3.13f, 0.65f, 1.80f));
        anim.SetFloat("Aim", aim);
        anim.SetBool("Grounded", grounded);
        anim.SetBool("Sprint", sprint);

        if (anim.layerCount > 1) anim.SetLayerWeight(1, dead ? 0f : 1f);
        if (anim.layerCount > 2) anim.SetLayerWeight(2, dead ? 0f : 0.42f);
    }

    public Vector3 GetStabilizedEyePosition(Vector3 fallbackOrigin, float camYaw, float camPitch, float lean, float eyeForward = 0.10f)
    {
        Transform root = motor != null ? motor.transform : transform.root;
        Quaternion yawRot = Quaternion.Euler(0f, camYaw, 0f);

        // Called before the 1P neck/head hide, so the animated head bone is still
        // in its true eye pose. Following it keeps the camera glued to the lean
        // instead of blending toward a separate, drifting approximation.
        if (head != null)
            return head.position + Vector3.up * 0.08f + yawRot * new Vector3(0f, 0f, eyeForward);

        float leanRad = -lean * maxLeanSpineAngle * Mathf.Deg2Rad * 1.45f;
        float lateral = -Mathf.Sin(leanRad) * 0.58f;
        float drop = -(1f - Mathf.Cos(leanRad)) * 0.34f;

        float speed = motor != null ? motor.PlanarSpeed : 0f;
        float walkAmp = Mathf.Clamp01(speed / 2.2f) * Mathf.Lerp(0.010f, 0.0025f, aim);
        float bobY = Mathf.Sin(gaitPhase * 2f) * walkAmp;
        float bobX = Mathf.Cos(gaitPhase) * walkAmp * 0.40f;

        return root.position + Vector3.up * (1.80f + drop + bobY)
                             + yawRot * new Vector3(lateral + bobX, 0f, eyeForward);
    }

    void LateUpdate()
    {
        if (anim == null) return;
        if (rightHand == null) ResolveBones();

        var mainCam = Camera.main;
        if (mainCam != null && (ots == null || ots.gameObject != mainCam.gameObject))
            ots = mainCam.GetComponent<OverShoulderCamera>();

        bool firstPerson = ots != null && ots.firstPerson;
        if (neck != null) neck.localScale = Vector3.one;
        if (head != null) head.localScale = Vector3.one;

        EnsureFirstPersonArms();
        if (firstPersonArms != null)
            firstPersonArms.enabled = firstPerson && !dead;

        if (dead)
        {
            ApplyDeathPose();
            ots?.UpdateCameraPose();
            return;
        }

        // 1. Upper-body torso twist, vertical look pitch, lean bend, and breathing
        ApplyUpperBodyKinematics();

        // 2. Place camera on this exact frame
        ots?.UpdateCameraPose();

        // 3. Hide neck/collar & head in 1P so view is 100% clean
        if (neck != null)
            neck.localScale = firstPerson ? Vector3.one * 0.001f : Vector3.one;
        else if (head != null)
            head.localScale = firstPerson ? Vector3.one * 0.001f : Vector3.one;

        if (combat == null || combat.HeldTransform == null) return;

        // 4. Solve parallax-clamped weapon sights & two-bone arm + finger IK
        SolveWeaponAndArms(firstPerson, mainCam);
    }

    void ApplyDeathPose()
    {
        float impulse = deathImpulse * deathImpulse;
        if (impulse <= 0.001f) return;
        Transform root = motor != null ? motor.transform : transform.root;
        Quaternion yaw = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
        Vector3 right = yaw * Vector3.right;
        Vector3 fwd = yaw * Vector3.forward;
        Vector3 local = root.InverseTransformDirection(deathDirection);
        if (hips != null) hips.position += deathDirection * (0.12f * impulse);
        ApplyTorsoBone(spine, -local.x * 5f * impulse, -local.z * 8f * impulse, 0f, Vector3.up, right, fwd);
        ApplyTorsoBone(chest, -local.x * 7f * impulse, -local.z * 10f * impulse, 0f, Vector3.up, right, fwd);
        if (deathZone == HitZone.Head)
            ApplyTorsoBone(head, 0f, -14f * impulse, 0f, Vector3.up, right, fwd);
    }

    void ApplyUpperBodyKinematics()
    {
        Transform root = motor != null ? motor.transform : transform.root;
        float lean = motor != null ? motor.LeanAmount : 0f;
        float pitch = motor != null ? motor.AimPitch : 0f;
        float targetYaw = motor != null ? motor.AimYaw : root.eulerAngles.y;

        float bodyWeight = Mathf.Lerp(0.35f, 1.0f, ikWeight);
        float pitchWeight = bodyWeight * Mathf.Lerp(0.85f, 1.0f, aim) * (1f - sprintBlend * 0.60f);
        float motionWeight = (1f - sprintBlend * 0.50f) * Mathf.Lerp(1f, 0.55f, aim);
        float accelPitch = motor != null ? Mathf.Clamp(motor.LocalAcceleration.z * accelerationLean, -5f, 5f) * motionWeight : 0f;
        float accelRoll = motor != null ? Mathf.Clamp(-motor.LocalAcceleration.x * accelerationLean * 0.5f, -3f, 3f) * motionWeight : 0f;
        float flinch = hitFlinch * hitFlinch;
        Vector3 localHit = root.InverseTransformDirection(hitDirection);
        float hitPitch = -localHit.z * 8f * flinch;
        float hitYaw = -localHit.x * 9f * flinch;
        float hitRoll = -localHit.x * 4f * flinch;

        // Absorb pelvis deadband smoothly across Spine/Chest/UpperChest so upper body always faces exact AimYaw
        float yawLead = Mathf.Clamp(Mathf.DeltaAngle(root.eulerAngles.y, targetYaw), -45f, 45f) * bodyWeight;
        float stabilizeWeight = Mathf.Max(aim, ots != null && ots.firstPerson ? 1f : hipFireStabilization) * hipTwistStabilization;
        float pelvisCorrection = 0f;
        if (hips != null && stabilizeWeight > 0.001f)
        {
            Vector3 hipForward = hips.rotation * Vector3.forward;
            hipForward.y = 0f;
            if (hipForward.sqrMagnitude > 0.001f)
            {
                float hipYaw = Mathf.Atan2(hipForward.x, hipForward.z) * Mathf.Rad2Deg;
                float pelvisOffset = Mathf.DeltaAngle(root.eulerAngles.y, hipYaw);
                float excess = Mathf.Max(0f, Mathf.Abs(pelvisOffset) - hipTwistDeadzone);
                pelvisCorrection = -Mathf.Sign(pelvisOffset) * excess * stabilizeWeight;
            }
        }
        float leanRoll = -lean * maxLeanSpineAngle * bodyWeight;
        float breath = Mathf.Sin(Time.time * 1.50f) * Mathf.Lerp(0.50f, 0.16f, aim) * bodyWeight;

        Vector3 rUp = Vector3.up;
        Quaternion aimYawBasis = Quaternion.Euler(0f, targetYaw, 0f);
        Vector3 aimRight = aimYawBasis * Vector3.right;
        Vector3 aimFwd = aimYawBasis * Vector3.forward;

        if (hips != null)
        {
            if (Mathf.Abs(lean) > 0.001f)
                hips.position -= aimRight * (lean * 0.060f * bodyWeight);
            if (motor != null)
                hips.position += aimFwd * (-motor.LocalAcceleration.z * accelerationHipShift)
                              + aimRight * (-motor.LocalAcceleration.x * accelerationHipShift);
        }

        float upperYaw = yawLead + pelvisCorrection;
        ApplyTorsoBone(spine, upperYaw * 0.28f + hitYaw * 0.15f, (pitch + breath) * pitchWeight * 0.22f + accelPitch * 0.22f + hitPitch * 0.15f, leanRoll * 0.35f + accelRoll * 0.35f + hitRoll * 0.15f, rUp, aimRight, aimFwd);
        ApplyTorsoBone(chest, upperYaw * 0.40f + hitYaw * 0.35f, (pitch + breath) * pitchWeight * 0.36f + accelPitch * 0.36f + hitPitch * 0.35f, leanRoll * 0.40f + accelRoll * 0.40f + hitRoll * 0.35f, rUp, aimRight, aimFwd);
        ApplyTorsoBone(upperChest, upperYaw * 0.32f + hitYaw * 0.30f, (pitch + breath) * pitchWeight * 0.27f + accelPitch * 0.27f + hitPitch * 0.30f, leanRoll * 0.25f + accelRoll * 0.25f + hitRoll * 0.25f, rUp, aimRight, aimFwd);

        ApplyTorsoBone(neck, hitYaw * 0.10f, pitch * pitchWeight * 0.08f + hitPitch * 0.10f, -leanRoll * 0.15f, rUp, aimRight, aimFwd);
        ApplyTorsoBone(head, hitYaw * 0.15f, pitch * pitchWeight * 0.07f + hitPitch * 0.20f, -leanRoll * 0.20f, rUp, aimRight, aimFwd);
    }

    static void ApplyTorsoBone(Transform bone, float yawDeg, float pitchDeg, float rollDeg, Vector3 upAxis, Vector3 rightAxis, Vector3 fwdAxis)
    {
        if (bone == null) return;
        Quaternion delta = Quaternion.AngleAxis(rollDeg, fwdAxis)
                         * Quaternion.AngleAxis(pitchDeg, rightAxis)
                         * Quaternion.AngleAxis(yawDeg, upAxis);
        bone.rotation = delta * bone.rotation;
    }

    void SolveWeaponAndArms(bool firstPerson, Camera cam)
    {
        var spec = combat.Current;
        var weapon = combat.HeldTransform;
        if (rightHand == null || weapon == null) return;

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);

        Quaternion animFrame = rightHand.rotation * HandMountFix;
        Vector3 animGripWorld = rightHand.position + animFrame * spec.gripInHand;
        Vector3 animWeaponPos = animGripWorld - animFrame * spec.gripCanonical;
        Quaternion animWeaponRot = animFrame * Quaternion.Euler(spec.mountEuler);

        if (ikWeight <= 0.001f || cam == null)
        {
            weapon.SetPositionAndRotation(animWeaponPos, animWeaponRot);
            return;
        }

        // Smooth rotational weapon inertia (never snaps or twists unexpectedly)
        float yawVel = ots != null ? ots.YawVelocity : 0f;
        float pitchVel = ots != null ? ots.PitchVelocity : 0f;
        float swayScale = Mathf.Lerp(1f, 0.22f, aim);
        float wantSwayYaw = Mathf.Clamp(-yawVel * swayStrength * swayScale, -maxSwayDegrees, maxSwayDegrees);
        float wantSwayPitch = Mathf.Clamp(pitchVel * swayStrength * swayScale, -maxSwayDegrees, maxSwayDegrees);
        float swaySmooth = 1f - Mathf.Exp(-14f * dt);
        swayYaw = Mathf.Lerp(swayYaw, wantSwayYaw, swaySmooth);
        swayPitch = Mathf.Lerp(swayPitch, wantSwayPitch, swaySmooth);

        float speed = motor != null ? motor.PlanarSpeed : 0f;
        float bobAmp = Mathf.Clamp01(speed / 2.4f) * Mathf.Lerp(0.0075f, 0.0015f, aim);
        float bobX = Mathf.Cos(gaitPhase) * bobAmp;
        float bobY = Mathf.Abs(Mathf.Sin(gaitPhase)) * bobAmp * -1.1f;

        float lean = motor != null ? motor.LeanAmount : 0f;
        float wallProx = motor != null ? motor.WallProximity : 0f;
        float tAim = aim * aim * (3f - 2f * aim);

        Vector3 worldAimPoint = ots != null
            ? ots.GetWorldAimPoint(combat.range, combat.hitMask)
            : cam.transform.position + cam.transform.forward * 60f;

        Vector3 weaponRootPos;
        Quaternion canonRot;

        if (firstPerson)
        {
            Vector3 camPos = cam.transform.position;
            Quaternion camRot = cam.transform.rotation;
            Vector3 camFwd = camRot * Vector3.forward;

            // 1P ADS: Sight anchor locked dead-center on camera ray
            float cantAds = -lean * 7.0f;
            Quaternion rotAds = camRot * Quaternion.Euler(-recoilPitch * recoil + swayPitch * 0.30f, swayYaw * 0.30f, cantAds);
            Vector3 sightWorldAds = camPos + camRot * new Vector3(bobX * 0.2f, bobY * 0.2f, spec.eyeRelief1P - recoilBack * recoil - wallProx * 0.035f);
            Vector3 posAds = sightWorldAds - rotAds * spec.sightCanonical;

            // 1P Tactical Ready: steady shoulder pocket (wall proximity retracts backward without twisting angle!)
            Vector3 hipLocal = spec.hipOffset1P + new Vector3(
                bobX - Mathf.Max(0f, -lean) * 0.025f,
                bobY,
                -recoilBack * recoil * 1.2f - wallProx * 0.065f);
            Vector3 sprintLocal = new Vector3(0.055f, -0.175f, 0.225f);
            Vector3 readyPivot = camPos + camRot * Vector3.Lerp(hipLocal, sprintLocal, sprintBlend);

            Vector3 rawDir = (worldAimPoint - readyPivot);
            rawDir = rawDir.sqrMagnitude > 0.01f ? rawDir.normalized : camFwd;
            Vector3 clampedDir = Vector3.RotateTowards(camFwd, rawDir, 6f * Mathf.Deg2Rad, 0f);
            Vector3 cantedUp = camRot * Quaternion.Euler(0f, 0f, -lean * 10f) * Vector3.up;

            Quaternion rotReady = Quaternion.LookRotation(clampedDir, cantedUp)
                                * Quaternion.Euler(1.5f - recoilPitch * recoil + swayPitch, swayYaw, 0f);
            Quaternion rotSprint = camRot * Quaternion.Euler(14f + bobY * 320f, -26f + bobX * 280f, 12f);
            Quaternion rotHip = Quaternion.Slerp(rotReady, rotSprint, sprintBlend);
            Vector3 posHip = readyPivot - rotHip * spec.sightCanonical;

            canonRot = Quaternion.Slerp(rotHip, rotAds, tAim);
            weaponRootPos = Vector3.Lerp(posHip, posAds, tAim);
        }
        else
        {
            Transform chestRef = upperChest != null ? upperChest : (chest != null ? chest : transform);
            float aimYaw = motor != null ? motor.AimYaw : transform.root.eulerAngles.y;
            float aimPitch = motor != null ? motor.AimPitch : 0f;

            Quaternion flatYaw = Quaternion.Euler(0f, aimYaw, -lean * 14f);
            Quaternion lookBasis = Quaternion.Euler(aimPitch, aimYaw, -lean * 10f);
            Vector3 lookFwd = lookBasis * Vector3.forward;
            float maxParallaxRad = max3PParallaxDegrees * Mathf.Deg2Rad;

            // 3P ADS: Cheek-weld sight line strictly clamped within 5.5 deg of lookFwd so walls NEVER twist the gun
            Vector3 sightAnchorAds = chestRef.position
                                   + flatYaw * new Vector3(spec.adsOffset3P.x, spec.adsOffset3P.y, 0f)
                                   + lookBasis * new Vector3(0f, 0f, spec.adsOffset3P.z - recoilBack * recoil - wallProx * 0.055f);
            Vector3 rawDirAds = worldAimPoint - sightAnchorAds;
            rawDirAds = rawDirAds.sqrMagnitude > 0.01f ? rawDirAds.normalized : lookFwd;
            Vector3 safeDirAds = Vector3.RotateTowards(lookFwd, rawDirAds, maxParallaxRad, 0f);

            Quaternion rotAds3 = Quaternion.LookRotation(safeDirAds, lookBasis * Vector3.up)
                               * Quaternion.Euler(-recoilPitch * recoil, 0f, 0f);
            Vector3 posAds3 = sightAnchorAds - rotAds3 * spec.sightCanonical;

            // 3P Tactical High-Ready: consistent steady orientation (no sudden pitch snaps; wall proximity retracts cleanly)
            Vector3 gripAnchorHip = chestRef.position
                                  + flatYaw * new Vector3(spec.hipOffset3P.x, spec.hipOffset3P.y, 0f)
                                  + lookBasis * new Vector3(bobX * 0.65f, bobY * 0.65f, spec.hipOffset3P.z - recoilBack * recoil - wallProx * 0.065f);
            Vector3 rawDirHip = worldAimPoint - gripAnchorHip;
            rawDirHip = rawDirHip.sqrMagnitude > 0.01f ? rawDirHip.normalized : lookFwd;
            Vector3 safeDirHip = Vector3.RotateTowards(lookFwd, rawDirHip, maxParallaxRad, 0f);

            Quaternion rotReady3 = Quaternion.LookRotation(safeDirHip, lookBasis * Vector3.up)
                                 * Quaternion.Euler(3.0f - recoilPitch * recoil + swayPitch * 0.5f, swayYaw * 0.5f, 0f);
            Quaternion rotSprint3 = flatYaw * Quaternion.Euler(18f, -30f, 12f);
            Quaternion rotHip3 = Quaternion.Slerp(rotReady3, rotSprint3, sprintBlend);
            Vector3 posHip3 = gripAnchorHip - rotHip3 * spec.gripCanonical;

            if (animationDrivenHip)
            {
                // Let the authored rifle pose carry the weapon and right arm at
                // the hip; blend into the camera-aligned ADS solve only when aiming.
                Quaternion hipCanon = Quaternion.Slerp(animFrame, rotSprint3, sprintBlend);
                Vector3 hipWeaponPos = Vector3.Lerp(animWeaponPos, posHip3, sprintBlend);
                canonRot = Quaternion.Slerp(hipCanon, rotAds3, tAim);
                weaponRootPos = Vector3.Lerp(hipWeaponPos, posAds3, tAim);
            }
            else
            {
                canonRot = Quaternion.Slerp(rotHip3, rotAds3, tAim);
                weaponRootPos = Vector3.Lerp(posHip3, posAds3, tAim);
            }
        }

        if (weaponSwitch < 0.999f)
        {
            float dip = 1f - Mathf.SmoothStep(0f, 1f, weaponSwitch);
            weaponRootPos += cam.transform.up * (-weaponSwitchDip * dip) - cam.transform.forward * (0.04f * dip);
            canonRot = canonRot * Quaternion.Euler(18f * dip, 0f, 8f * dip);
        }

        // Solve Right Arm & Right Hand onto weapon firing grip
        Quaternion rightGripFrame = canonRot * Quaternion.Euler(spec.gripEulerOffset);
        Quaternion wantRightHandRot = rightGripFrame * Quaternion.Inverse(HandMountFix);
        Vector3 gripWorld = weaponRootPos + canonRot * spec.gripCanonical;
        Vector3 wantRightHandPos = gripWorld - rightGripFrame * spec.gripInHand;

        float aimYawWorld = motor != null ? motor.AimYaw : transform.root.eulerAngles.y;
        Quaternion upperYawBasis = Quaternion.Euler(0f, aimYawWorld, 0f);
        Vector3 uRight = upperYawBasis * Vector3.right;
        Vector3 uFwd = upperYawBasis * Vector3.forward;

        Vector3 rightPoleDir = (uRight * 0.55f + Vector3.down * 1.0f - uFwd * 0.35f).normalized;
        Vector3 leftPoleDir = (-uRight * 0.48f + Vector3.down * 1.0f - uFwd * 0.30f).normalized;

        float rightArmW = ikWeight;
        float supportW = ikWeight * (spec.name == "M1911" ? Mathf.Lerp(1f, 0.40f, sprintBlend) : 1f);
        if (animationDrivenHip && !firstPerson)
        {
            rightArmW = ikWeight * Mathf.Max(tAim, sprintBlend);
            supportW = ikWeight * Mathf.Lerp(hipSupportIk, 1f, tAim);
        }
        if (rightUpper != null && rightLower != null && rightHand != null && rightArmW > 0.001f)
        {
            SolveArmTwoBone(rightUpper, rightLower, rightHand, wantRightHandPos, rightPoleDir, rightArmW);
            rightHand.rotation = Quaternion.Slerp(rightHand.rotation, wantRightHandRot, rightArmW);
        }

        if (leftUpper != null && leftLower != null && leftHand != null && supportW > 0.01f)
        {
            Quaternion leftSupportFrame = canonRot * Quaternion.Euler(spec.supportEulerOffset);
            Quaternion wantLeftHandRot = leftSupportFrame * LeftHandFromCanonical;
            Vector3 supportWorld = weaponRootPos + canonRot * spec.supportCanonical;
            Vector3 wantLeftHandPos = supportWorld - leftSupportFrame * spec.supportInHand;

            SolveArmTwoBone(leftUpper, leftLower, leftHand, wantLeftHandPos, leftPoleDir, supportW);
            leftHand.rotation = Quaternion.Slerp(leftHand.rotation, wantLeftHandRot, supportW);
        }

        Vector3 finalPos = Vector3.Lerp(animWeaponPos, weaponRootPos, ikWeight);
        Quaternion finalRot = Quaternion.Slerp(animWeaponRot, canonRot * Quaternion.Euler(spec.mountEuler), ikWeight);
        weapon.SetPositionAndRotation(finalPos, finalRot);

        ApplyTacticalThumbPose(canonRot, rightArmW, supportW, spec.name == "M1911");
    }

    void ApplyTacticalThumbPose(Quaternion canonRot, float rightW, float leftW, bool isPistol)
    {
        Vector3 gunFwd = canonRot * Vector3.forward;
        Vector3 gunUp = canonRot * Vector3.up;
        Vector3 gunRight = canonRot * Vector3.right;

        if (rightThumb1 != null && rightW > 0.01f)
        {
            Vector3 wantDirR = (gunFwd * 0.90f - gunUp * 0.22f - gunRight * (isPistol ? 0.35f : 0.20f)).normalized;
            SteerFingerBone(rightThumb1, rightThumb2, wantDirR, rightW * 0.88f);
        }

        if (leftThumb1 != null && leftW > 0.01f)
        {
            Vector3 wantDirL = (gunFwd * 0.94f - gunUp * (isPistol ? 0.18f : 0.10f) + gunRight * 0.18f).normalized;
            SteerFingerBone(leftThumb1, leftThumb2, wantDirL, leftW * 0.92f);
        }
    }

    static void SteerFingerBone(Transform proximal, Transform next, Vector3 wantWorldDir, float weight)
    {
        if (proximal == null || next == null) return;
        Vector3 cur = next.position - proximal.position;
        if (cur.sqrMagnitude < 0.00001f) return;
        Quaternion delta = Quaternion.FromToRotation(cur.normalized, wantWorldDir);
        proximal.rotation = Quaternion.Slerp(proximal.rotation, delta * proximal.rotation, weight);
    }

    static void SolveArmTwoBone(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 fallbackPoleDir, float weight)
    {
        Vector3 a = upper.position;
        Vector3 b = lower.position;
        Vector3 c = hand.position;
        float l1 = Vector3.Distance(a, b);
        float l2 = Vector3.Distance(b, c);
        if (l1 < 0.001f || l2 < 0.001f) return;

        Vector3 toTarget = target - a;
        float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(l1 - l2) + 0.005f, l1 + l2 - 0.003f);
        Vector3 dir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : upper.forward;

        Vector3 animElbowHint = (b - a).normalized;
        Vector3 blendedHint = Vector3.Slerp(animElbowHint, fallbackPoleDir, 0.65f);
        Vector3 pole = Vector3.ProjectOnPlane(blendedHint, dir);
        if (pole.sqrMagnitude < 0.0001f)
            pole = Vector3.ProjectOnPlane(fallbackPoleDir, dir);
        if (pole.sqrMagnitude < 0.0001f)
            pole = Vector3.ProjectOnPlane(Vector3.down, dir);
        pole.Normalize();

        float cosAngle = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinAngle = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAngle * cosAngle));
        Vector3 elbowTarget = a + (dir * cosAngle + pole * sinAngle) * l1;

        Quaternion handSaved = hand.rotation;
        Quaternion upperDelta = Quaternion.FromToRotation((b - a).normalized, (elbowTarget - a).normalized);
        upper.rotation = Quaternion.Slerp(upper.rotation, upperDelta * upper.rotation, weight);

        Vector3 bNew = lower.position;
        Vector3 cNew = hand.position;
        Vector3 haveLower = cNew - bNew;
        Vector3 wantLower = (a + dir * dist) - bNew;
        if (haveLower.sqrMagnitude > 0.00001f && wantLower.sqrMagnitude > 0.00001f)
        {
            Quaternion lowerDelta = Quaternion.FromToRotation(haveLower.normalized, wantLower.normalized);
            lower.rotation = Quaternion.Slerp(lower.rotation, lowerDelta * lower.rotation, weight);
        }
        hand.rotation = handSaved;
    }
}
