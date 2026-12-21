using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Drives Nicholas's tactical biomechanics:
/// - Scapulohumeral clavicle solver (prevents left/right shoulder collapse, hood pinch & backward fold)
/// - Twist-regulated analytical two-bone arm + forearm pronation + finger grip IK
/// - Crouch, 8-way crouch walk, and Low/High Cover weapon tuck & corner/pop-up peek transitions
/// - Grounded foot/ankle IK, lean weight transfer, landing compression spring & multi-zone hit flinch
[DefaultExecutionOrder(10)]
public class TacticalCharacterAnimation : MonoBehaviour
{
    readonly PhysicsHitBuffer casts = new();

    public static readonly Quaternion HandMountFix = Quaternion.LookRotation(Vector3.up, Vector3.right);
    public static readonly Quaternion LeftHandFromCanonical = Quaternion.LookRotation(Vector3.left, Vector3.forward);

    [Header("Blending & Spring Recoil")]
    public float aimBlendSpeed = 9.0f;
    public float recoilPitch = 2.2f;
    public float recoilBack = 0.020f;

    [Header("Upper-Body Biomechanics")]
    public float maxLeanSpineAngle = 21f;
    public float swayStrength = 0.004f;
    public float maxSwayDegrees = 1.35f;
    public float max3PParallaxDegrees = 4.0f;
    [Tooltip("Natural hip yaw left uncorrected before the upper body is stabilized.")]
    public float hipTwistDeadzone = 2f;
    [Tooltip("How strongly ADS and first person cancel directional hip twist from strafe clips.")]
    public float hipTwistStabilization = 1f;
    [Tooltip("Hip-fire amount of pelvis stabilization; keeps the torso from following strafe clips.")]
    public float hipFireStabilization = 0.85f;

    [Header("AAA Spine Fluidity")]
    [Tooltip("Overall multiplier for subtle idle weight shift, thoracic breathing, and turn-lag inertia.")]
    [Range(0f, 1.5f)] public float spineFluidity = 0.85f;
    [Tooltip("How much the lumbar/thoracic spine counter-levels pelvis & clip side-to-side tilt so shoulders glide smoothly instead of swaying rigidly.")]
    [Range(0f, 1f)] public float torsoRollStabilization = 0.88f;
    [Tooltip("How much the lower/mid spine trails behind fast yaw turns before catching up.")]
    public float turnLagStrength = 0.045f;

    [Header("Aim-Run Spine Stabilization")]
    [Tooltip("When aiming and moving faster than this speed, torso wobble is damped so the upper body stays steady.")]
    public float aimRunStabilizeSpeed = 1.5f;
    [Range(0f, 1f)] public float aimRunStability = 0.35f;   // 1 = fully locked torso, 0 = no damping

    [Header("Third-Person Weapon Hold")]
    [Tooltip("Blend authored weapon ready pose with stabilized chest-pocket geometry at hip.")]
    public bool animationDrivenHip = false;
    [Range(0f, 1f)] public float hipSupportIk = 1.0f;

    [Header("Turn In Place")]
    public float turnFootSpeedMax = 0.85f;
    public float turnFootBlend = 0.75f;
    public float turnFootForward = 0.05f;
    public float turnCadence = 4.6f;

    [Header("Procedural Motion & Grounding")]
    public float accelerationLean = 0.42f;
    public float accelerationHipShift = 0.0025f;
    public float turnBankStrength = 0.018f;
    [Tooltip("Third-person weight transfer, banking and counter-rotation during Rig movement.")]
    [Range(0f, 1.5f)] public float traversalResponse = 1f;
    public float weaponSwitchTime = 0.25f;
    public float weaponSwitchDip = 0.18f;
    [Range(0f, 1f)] public float footIkWeight = 0.85f;

    Animator anim;
    PlayerCombat combat;
    PlayerMotor motor;
    CarGrabber grabber;
    OverShoulderCamera ots;
    FootstepReceiver footsteps;
    readonly HashSet<string> validParams = new HashSet<string>();

    Transform hips, spine, chest, upperChest, neck, head;
    Transform leftShoulder, rightShoulder;
    Transform rightUpper, rightLower, rightHand, rightLowerTwist;
    Transform leftUpper, leftLower, leftHand, leftLowerTwist;
    Transform leftUpperLeg, leftLowerLeg, leftFoot;
    Transform leftToes, rightToes;
    Transform rightUpperLeg, rightLowerLeg, rightFoot;
    Transform rightThumb1, rightThumb2, leftThumb1, leftThumb2;

    struct FingerBoneData
    {
        public Transform bone;
        public Quaternion restLocalRot;
        public Vector3 curlAxisLocal;
        public Vector3 splayAxisLocal;
    }

    // 5 fingers x 3 phalanges (0=Thumb, 1=Index, 2=Middle, 3=Ring, 4=Pinky; 0=Prox, 1=Inter, 2=Dist)
    readonly FingerBoneData[,] rightFingers = new FingerBoneData[5, 3];
    readonly FingerBoneData[,] leftFingers = new FingerBoneData[5, 3];
    readonly List<(Transform bone, Quaternion restLocalRot)> metacarpalLocks = new List<(Transform, Quaternion)>();
    bool fingerRigResolved;

    Quaternion activeHandMountFix = HandMountFix;
    Quaternion activeLeftHandFromCanonical = LeftHandFromCanonical;
    Vector3 hipsForwardLocal = Vector3.forward;
    Vector3 rightUpperDorsalLocal = Vector3.forward;
    Vector3 leftUpperDorsalLocal = Vector3.forward;
    Vector3 rightLowerDorsalLocal = Vector3.forward;
    Vector3 leftLowerDorsalLocal = Vector3.forward;
    Vector3 rightHandDorsalLocal = Vector3.forward;
    Vector3 leftHandDorsalLocal = Vector3.forward;
    bool handMountCalibrated;

    SkinnedMeshRenderer bodyMeshRenderer;
    int bsBlinkL = -1, bsBlinkR = -1, bsSquintL = -1, bsSquintR = -1;
    int bsBrowDownL = -1, bsBrowDownR = -1, bsBrowInnerUp = -1;
    int bsJawOpen = -1, bsFrownL = -1, bsFrownR = -1, bsPressL = -1, bsPressR = -1;
    bool faceActive;
    float nextBlinkAt = 2.4f;
    float blinkTimer = -1f;

    Quaternion leftShoulderRestInChest = Quaternion.identity;
    Quaternion rightShoulderRestInChest = Quaternion.identity;
    float leftShoulderRestY = 0.124f;
    float rightShoulderRestY = 0.124f;
    bool shoulderRestCaptured;

    SkinnedMeshRenderer firstPersonArms;
    const float firstPersonReachFraction = 0.93f;
    const float firstPersonMaxShoulderShift = 0.45f;
    bool armsSetupAttempted;

    float aim;
    float recoil, recoilVel;
    float ikWeight = 1f;
    float sprintBlend;
    float coverTuckBlend;
    float combatReadyTimer;
    float gaitPhase;
    float nextStepPhase = Mathf.PI;
    float swayYaw, swayPitch;
    float smoothTurnBank;
    float smoothYawLag;
    float smoothWalkBlend;
    float smoothPelvisCorr;
    float smoothTravelFace;

    // Landing compression second-order spring
    float landDisp, landVel;

    // Hit & death reaction springs
    bool dead;
    TacticalPhysicalBody physBody;
    Vector3 hitDirection = Vector3.forward;
    float hitFlinch, hitFlinchVel;
    HitZone hitZone;
    Vector3 deathDirection = Vector3.forward;
    HitZone deathZone;
    float deathImpulse;
    int lastWeapon = -1;
    float weaponSwitch = 1f;
    float nextFireAnim;

    [Header("Firing Reaction")]
    [Tooltip("Minimum seconds between body flinches from weapon discharge. Auto-fire only flinches on the first shot of a burst.")]
    public float flinchBurstCooldown = 0.15f;
    float lastFlinchTime = -10f;

    // Smoothed foot IK offsets
    float leftFootOffset, rightFootOffset;

    // Rig traversal -> Animator. The controller does not need clips for these yet: every parameter below is optional
    // (HasParam guards each write) and the existing clips are driven through their old parameters as the fallback.
    RigLocomotion rigLoc;
    public static readonly string[] RigParameterNames =
    {
        "RigState", "RigSpeed", "RigSpeedNorm", "VerticalSpeed", "ChargeAmount", "AirDashCount",
        "Charging", "WallRun", "WallClimb", "Gliding", "AirDashing", "Vaulting", "SuperJump", "AirDash", "Vault",
        // Milestone 2: launcher recoil backflip (full-body override state) and the firearm override layer weight.
        "RecoilFlip", "RecoilBackflip", "FirearmOverride"
    };

    /// Smoothed 0..1 weight of the upper-body Firearm Override layer (1 in InfantryFirearm / HeavyTurret mode).
    public float FirearmOverrideWeight => firearmOverride;
    float firearmOverride;
    int baseLayer = -1, firearmLayer = -2, hitLayer = -1;

    public float AimBlend => aim;
    public float Recoil => recoil;
    public bool Dead => dead;
    public Transform Head => head;
    public Transform RightHandBone => rightHand;
    public Transform LeftHandBone => leftHand;
    public Transform RightFootBone => rightFoot;
    public Transform LeftFootBone => leftFoot;
    public Transform RightElbowBone => rightLower;
    public Transform LeftKneeBone => leftLowerLeg;

    void Awake()
    {
        anim = GetComponent<Animator>();
        combat = GetComponentInParent<PlayerCombat>();
        motor = GetComponentInParent<PlayerMotor>();
        grabber = GetComponentInParent<CarGrabber>();
        footsteps = GetComponent<FootstepReceiver>();
        CacheAnimatorParameters();
        ResolveBones();
        EnsureFirstPersonArms();
    }

    void CacheAnimatorParameters()
    {
        validParams.Clear();
        if (anim == null || anim.runtimeAnimatorController == null) return;
        foreach (var p in anim.parameters)
            validParams.Add(p.name);
    }

    bool HasParam(string name)
    {
        if (validParams.Count == 0 && anim != null && anim.runtimeAnimatorController != null)
            CacheAnimatorParameters();
        return validParams.Contains(name);
    }

    void EnsureFirstPersonArms()
    {
        if ((motor && motor.Rival) || firstPersonArms != null || armsSetupAttempted) return;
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

    /// Sets the first-person arms fade weight (0 = fully visible, 1 = fully faded).
    /// Used when the camera is close to a wall to prevent arms from clipping into geometry.
    public void SetFirstPersonArmFade(float fadeWeight)
    {
        if (firstPersonArms == null) return;
        fadeWeight = Mathf.Clamp01(fadeWeight);
        var mats = firstPersonArms.materials;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] == null) continue;
            Color c = mats[i].color;
            c.a = 1f - fadeWeight;
            mats[i].color = c;
        }
        firstPersonArms.enabled = fadeWeight < 0.999f && !dead && (combat == null || combat.IsArmed || combat.Melee.Active || (grabber != null && grabber.AnimActive));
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

        leftShoulder = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
        rightShoulder = anim.GetBoneTransform(HumanBodyBones.RightShoulder);

        rightUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        leftUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);

        leftUpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        leftLowerLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        leftFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        leftToes = anim.GetBoneTransform(HumanBodyBones.LeftToes);
        rightToes = anim.GetBoneTransform(HumanBodyBones.RightToes);

        rightUpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rightLowerLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rightFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

        rightThumb1 = anim.GetBoneTransform(HumanBodyBones.RightThumbProximal);
        rightThumb2 = anim.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
        leftThumb1 = anim.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
        leftThumb2 = anim.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);

        // Resolve Optimal 3D Studio forearm twist bones if present (zero candy-wrapper wrist deformation)
        if (rightLower != null)
            rightLowerTwist = rightLower.Find("lowerarm_twist_r");
        if (leftLower != null)
            leftLowerTwist = leftLower.Find("lowerarm_twist_l");

        // Calibrate hand mount quaternions dynamically for Optimal 3D Studio's 88-bone rig (`hand_r`/`hand_l`)
        if (!handMountCalibrated && rightHand != null && leftHand != null)
        {
            if (hips != null)
                hipsForwardLocal = hips.InverseTransformDirection(transform.forward).normalized;
            if (rightHand.name == "hand_r")
            {
                Quaternion invRoot = Quaternion.Inverse(transform.rotation);
                Quaternion restR = invRoot * rightHand.rotation;
                Quaternion restL = invRoot * leftHand.rotation;
                Quaternion canonR = Quaternion.LookRotation(Vector3.right, Vector3.forward);
                Quaternion canonL = Quaternion.LookRotation(Vector3.left, Vector3.forward);
                activeHandMountFix = Quaternion.Inverse(restR) * canonR;
                activeLeftHandFromCanonical = Quaternion.Inverse(canonL) * restL;
                // Capture true T-pose dorsal (+Y up) local axes so humerus & forearm twist stays 0-error anatomical
                Vector3 upRef = transform.up;
                if (rightUpper != null) rightUpperDorsalLocal = rightUpper.InverseTransformDirection(upRef).normalized;
                if (leftUpper != null) leftUpperDorsalLocal = leftUpper.InverseTransformDirection(upRef).normalized;
                if (rightLower != null) rightLowerDorsalLocal = rightLower.InverseTransformDirection(upRef).normalized;
                if (leftLower != null) leftLowerDorsalLocal = leftLower.InverseTransformDirection(upRef).normalized;
                rightHandDorsalLocal = rightHand.InverseTransformDirection(upRef).normalized;
                leftHandDorsalLocal = leftHand.InverseTransformDirection(upRef).normalized;
            }
            else
            {
                activeHandMountFix = HandMountFix;
                activeLeftHandFromCanonical = LeftHandFromCanonical;
            }
            handMountCalibrated = true;
        }

        // Cache 52 Apple ARKit facial blendshape indices on Nicholas_Mesh
        bodyMeshRenderer = GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .FirstOrDefault(r => r.name == "Nicholas_Mesh" && r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0)
            ?? GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0);
        if (bodyMeshRenderer != null && bodyMeshRenderer.sharedMesh != null)
        {
            var m = bodyMeshRenderer.sharedMesh;
            bsBlinkL = m.GetBlendShapeIndex("eyeBlinkLeft");
            bsBlinkR = m.GetBlendShapeIndex("eyeBlinkRight");
            bsSquintL = m.GetBlendShapeIndex("eyeSquintLeft");
            bsSquintR = m.GetBlendShapeIndex("eyeSquintRight");
            bsBrowDownL = m.GetBlendShapeIndex("browDownLeft");
            bsBrowDownR = m.GetBlendShapeIndex("browDownRight");
            bsBrowInnerUp = m.GetBlendShapeIndex("browInnerUp");
            bsJawOpen = m.GetBlendShapeIndex("jawOpen");
            bsFrownL = m.GetBlendShapeIndex("mouthFrownLeft");
            bsFrownR = m.GetBlendShapeIndex("mouthFrownRight");
            bsPressL = m.GetBlendShapeIndex("mouthPressLeft");
            bsPressR = m.GetBlendShapeIndex("mouthPressRight");
            nextBlinkAt = Time.time + UnityEngine.Random.Range(1.8f, 4.2f);
        }

        if (!shoulderRestCaptured && upperChest != null && leftShoulder != null && rightShoulder != null)
        {
            leftShoulderRestInChest = Quaternion.Inverse(upperChest.rotation) * leftShoulder.rotation;
            rightShoulderRestInChest = Quaternion.Inverse(upperChest.rotation) * rightShoulder.rotation;
            if (leftUpper != null) leftShoulderRestY = upperChest.InverseTransformPoint(leftUpper.position).y;
            if (rightUpper != null) rightShoulderRestY = upperChest.InverseTransformPoint(rightUpper.position).y;
            shoulderRestCaptured = true;
        }

        if (!fingerRigResolved && rightHand != null && leftHand != null)
        {
            ResolveFingerRig();
            fingerRigResolved = true;
        }
    }

    void ResolveFingerRig()
    {
        metacarpalLocks.Clear();
        string[] metaNames = {
            "index_metacarpal_r", "middle_metacarpal_r", "ring_metacarpal_r", "pinky_metacarpal_r",
            "index_metacarpal_l", "middle_metacarpal_l", "ring_metacarpal_l", "pinky_metacarpal_l"
        };
        var bones = GetComponentsInChildren<Transform>(true);
        foreach (var tr in bones)
        {
            for (int m = 0; m < metaNames.Length; m++)
            {
                if (tr.name == metaNames[m])
                {
                    metacarpalLocks.Add((tr, tr.localRotation));
                    break;
                }
            }
        }

        HumanBodyBones[,] rMap = {
            { HumanBodyBones.RightThumbProximal,  HumanBodyBones.RightThumbIntermediate,  HumanBodyBones.RightThumbDistal },
            { HumanBodyBones.RightIndexProximal,  HumanBodyBones.RightIndexIntermediate,  HumanBodyBones.RightIndexDistal },
            { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
            { HumanBodyBones.RightRingProximal,   HumanBodyBones.RightRingIntermediate,   HumanBodyBones.RightRingDistal },
            { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
        };
        HumanBodyBones[,] lMap = {
            { HumanBodyBones.LeftThumbProximal,  HumanBodyBones.LeftThumbIntermediate,  HumanBodyBones.LeftThumbDistal },
            { HumanBodyBones.LeftIndexProximal,  HumanBodyBones.LeftIndexIntermediate,  HumanBodyBones.LeftIndexDistal },
            { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
            { HumanBodyBones.LeftRingProximal,   HumanBodyBones.LeftRingIntermediate,   HumanBodyBones.LeftRingDistal },
            { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal },
        };

        // Some avatars omit the optional humanoid finger mapping but retain the mesh bones.
        string[] digits = { "thumb", "index", "middle", "ring", "pinky" };
        void CaptureHand(HumanBodyBones[,] map, FingerBoneData[,] dst, Vector3 fallbackOutWorld)
        {
            string suffix = map == rMap ? "_r" : "_l";
            for (int f = 0; f < 5; f++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Transform b = anim.GetBoneTransform(map[f, j]);
                    if (b == null)
                    {
                        string name = digits[f] + "_0" + (j + 1) + suffix;
                        b = System.Array.Find(bones, tr => tr.name == name);
                    }
                    if (b == null) continue;
                    Transform next = b.childCount > 0 ? b.GetChild(0) : null;
                    Vector3 dirW = (next != null && (next.position - b.position).sqrMagnitude > 1e-6f)
                        ? (next.position - b.position).normalized
                        : fallbackOutWorld;
                    // In T-pose palm faces -transform.up, so Cross(dirW, -transform.up) gives exact positive palmar curl axis!
                    Vector3 palmDown = -transform.up;
                    Vector3 curlW = Vector3.Cross(dirW, palmDown);
                    if (curlW.sqrMagnitude < 1e-5f) curlW = transform.forward;
                    curlW.Normalize();
                    dst[f, j] = new FingerBoneData
                    {
                        bone = b,
                        restLocalRot = b.localRotation,
                        curlAxisLocal = b.InverseTransformDirection(curlW).normalized,
                        splayAxisLocal = b.InverseTransformDirection(palmDown).normalized,
                    };
                }
            }
        }

        CaptureHand(rMap, rightFingers, transform.right);
        CaptureHand(lMap, leftFingers, -transform.right);
    }

    public void Fire()
    {
        if (dead || anim == null) return;
        combatReadyTimer = 3.5f;
        if (motor != null && motor.OwnedByRig) sprintBlend = 0f;
        if (Time.time >= nextFireAnim)
        {
            if (HasParam("Fire")) anim.SetTrigger("Fire");
            nextFireAnim = Time.time + (combat != null ? combat.Current.fireAnimationInterval : 0.12f);
        }
        float crouchScale = motor != null ? Mathf.Lerp(1f, 0.78f, motor.CrouchBlend) : 1f;
        float kick = (combat != null ? combat.Current.recoilKick : 22f) * crouchScale;
        recoilVel = Mathf.Min(recoilVel + kick, 52f);
        recoil = Mathf.Clamp01(recoil + (combat != null ? combat.Current.recoilAmount : 0.64f) * crouchScale);
    }

    /// Body flinch from discharging the weapon. Gated by flinchBurstCooldown so
    /// automatic fire (P90) only flinches the torso on the first shot of a burst,
    /// while subsequent shots only kick the weapon and camera.
    public void Flinch(Vector3 shootDirection)
    {
        if (dead || anim == null) return;
        if (Time.time - lastFlinchTime < flinchBurstCooldown) return;
        lastFlinchTime = Time.time;

        combatReadyTimer = 4.0f;
        hitDirection = shootDirection.sqrMagnitude > 0.001f ? shootDirection.normalized : transform.root.forward;
        hitZone = HitZone.Body;
        hitFlinch = Mathf.Clamp01(hitFlinch + 0.35f);
        hitFlinchVel = 6.0f;
    }

    public void Reload()
    {
        combatReadyTimer = 3.5f;
        if (motor != null && motor.OwnedByRig) sprintBlend = 0f;
        if (!dead && anim != null && HasParam("Reload")) anim.SetTrigger("Reload");
    }

    public void Hit()
    {
        Hit(Vector3.forward, HitZone.Body);
    }

    public void Hit(Vector3 direction, HitZone zone)
    {
        if (dead || anim == null) return;
        combatReadyTimer = 4.0f;
        hitDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.root.forward;
        hitZone = zone;
        hitFlinch = Mathf.Clamp01(hitFlinch + 0.65f);
        hitFlinchVel = 8.5f;
        float dot = Vector3.Dot(transform.root.forward, hitDirection);
        if (HasParam("HitVariant")) anim.SetInteger("HitVariant", zone == HitZone.Head ? 0 : (dot < 0f ? 1 : 0));
        if (HasParam("Damage")) anim.SetTrigger("Damage");
    }

    /// Stronger head/neck snap on headshot — the head jerks back from the impact direction.
    public void HeadHit(Vector3 direction)
    {
        if (dead || anim == null || head == null || neck == null) return;
        combatReadyTimer = 5.0f;
        hitDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.root.forward;
        hitZone = HitZone.Head;
        // Headshot hits harder: bigger flinch with a quicker snap
        hitFlinch = Mathf.Clamp01(hitFlinch + 0.9f);
        hitFlinchVel = 12f;
        // Additional neck snap impulse
        float dot = Vector3.Dot(transform.root.forward, hitDirection);
        if (HasParam("HitVariant")) anim.SetInteger("HitVariant", 0);
        if (HasParam("Damage")) anim.SetTrigger("Damage");
        // Camera shake for headshot feel
        var cam = Camera.main;
        if (cam && !(motor && motor.Rival)) cam.GetComponent<OverShoulderCamera>()?.AddShake(0.55f);
    }

    /// Limb hit — leg or arm buckle from the impact. Different direction = different limb.
    public void LimbHit(Vector3 direction, HitZone zone)
    {
        if (dead || anim == null) return;
        combatReadyTimer = 3.5f;
        if (motor != null && motor.OwnedByRig) sprintBlend = 0f;
        hitDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.root.forward;
        hitZone = HitZone.Limb;
        // Limb hits cause a moderate flinch but with a dip toward the hit side
        hitFlinch = Mathf.Clamp01(hitFlinch + 0.45f);
        hitFlinchVel = 5.0f;
        float dot = Vector3.Dot(transform.root.forward, hitDirection);
        if (HasParam("HitVariant")) anim.SetInteger("HitVariant", dot < 0f ? 1 : 0);
        if (HasParam("Damage")) anim.SetTrigger("Damage");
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
        if (HasParam("DeathVariant")) anim.SetInteger("DeathVariant", zone == HitZone.Head ? 2 : (dot < 0f ? 1 : 0));
        if (HasParam("Dead")) anim.SetBool("Dead", true);
    }

    public void ResetAfterDeath()
    {
        dead = false;
        aim = recoil = recoilVel = sprintBlend = coverTuckBlend = 0f;
        ikWeight = 1f;
        hitFlinch = hitFlinchVel = 0f;
        landDisp = landVel = 0f;
        deathImpulse = 0f;
        smoothTravelFace = 0f;
        firingPose = chargePose = launchPose = dashPose = glidePose = vaultPose = sprintPose = fallPose = 0f;
        landingImpulse = landingCompression = strideTwist = 0f;
        bodyLean = leanVelocity = Vector2.zero;
        gait?.Reset();
        if (neck != null) neck.localScale = Vector3.one;
        if (head != null) head.localScale = Vector3.one;
        if (anim == null) return;
        if (HasParam("Dead")) anim.SetBool("Dead", false);
        if (anim.layerCount > 1)
            anim.Play(combat != null && combat.Current.AnimationIndex == 1 ? "M1911_Move" : "P90_Move", 1, 0f);
    }

    public void Jump()
    {
        if (!dead && anim != null && HasParam("Jump")) anim.SetTrigger("Jump");
        if (footsteps == null) footsteps = GetComponent<FootstepReceiver>();
        footsteps?.TriggerJump();
    }

    public void WeaponSwitched()
    {
        weaponSwitch = 0f;
        combatReadyTimer = 2.5f;
    }

    public void Land()
    {
        Land(5.5f);
    }

    public void Land(float impactSpeed)
    {
        if (!dead && anim != null && HasParam("Land")) anim.SetTrigger("Land");
        float norm = Mathf.Clamp01((impactSpeed - 3.0f) / 7.5f);
        if (motor != null && motor.OwnedByRig)
            landingImpulse = Mathf.Max(landingImpulse, Mathf.InverseLerp(6f, 42f, impactSpeed));
        landVel -= Mathf.Lerp(0.55f, 1.45f, norm);
        if (footsteps == null) footsteps = GetComponent<FootstepReceiver>();
        footsteps?.TriggerLand(Mathf.Lerp(0.38f, 0.72f, norm));
    }

    void Update()
    {
        if (anim == null) return;
        if (combat == null) combat = GetComponentInParent<PlayerCombat>();
        if (motor == null) motor = GetComponentInParent<PlayerMotor>();
        if (grabber == null) grabber = GetComponentInParent<CarGrabber>();
        if (rigLoc == null) rigLoc = GetComponentInParent<RigLocomotion>();
        if (footsteps == null) footsteps = GetComponent<FootstepReceiver>();

        float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.025f);
        if (float.IsNaN(hitFlinch) || float.IsNaN(hitFlinchVel)) { hitFlinch = 0f; hitFlinchVel = 0f; }
        if (float.IsNaN(landDisp) || float.IsNaN(landVel)) { landDisp = 0f; landVel = 0f; }
        if (float.IsNaN(recoil) || float.IsNaN(recoilVel)) { recoil = 0f; recoilVel = 0f; }
        if (combat != null && combat.EquipSerial != lastWeapon)
        {
            bool initial = lastWeapon < 0;
            lastWeapon = combat.EquipSerial;
            if (HasParam("Weapon")) anim.SetInteger("Weapon", combat.Current.AnimationIndex);
            if (!initial) weaponSwitch = 0f;
        }
        weaponSwitch = Mathf.MoveTowards(weaponSwitch, 1f, dt / Mathf.Max(0.05f, weaponSwitchTime));

        // Firearm override (spec 4.1 #4): upper-body layer weight 1.0 while a firearm / stripped weapon is drawn.
        // Without a PlayerCombat (bots) the weapon is always up, as before. The single writer of the layer weight.
        if (firearmLayer == -2) ResolveLayers();
        bool firearmDrawn = (combat == null || combat.IsArmed && !combat.BladeDrawn) && !dead;
        firearmOverride = Mathf.MoveTowards(firearmOverride, firearmDrawn ? 1f : 0f, dt * 8f);
        if (HasParam("FirearmOverride")) anim.SetFloat("FirearmOverride", firearmOverride);
        if (firearmLayer >= 0) anim.SetLayerWeight(firearmLayer, firearmOverride);

        // Second-order hit flinch spring
        hitFlinchVel += (-140f * hitFlinch - 20f * hitFlinchVel) * dt;
        hitFlinch = Mathf.Clamp(hitFlinch + hitFlinchVel * dt, 0f, 1.25f);
        if (Mathf.Abs(hitFlinch) < 0.001f && Mathf.Abs(hitFlinchVel) < 0.01f) { hitFlinch = 0f; hitFlinchVel = 0f; }

        // Second-order landing compression spring
        landVel += (-110f * landDisp - 18f * landVel) * dt;
        landDisp = Mathf.Clamp(landDisp + landVel * dt, -0.11f, 0.03f);
        if (Mathf.Abs(landDisp) < 0.0005f && Mathf.Abs(landVel) < 0.005f) { landDisp = 0f; landVel = 0f; }

        deathImpulse = Mathf.MoveTowards(deathImpulse, 0f, dt * 0.85f);

        bool reloading = combat != null && combat.Reloading;
        bool armed = combat == null || combat.IsArmed && !combat.BladeDrawn;
        bool peekingOrAiming = armed && motor != null && (motor.Aiming || motor.CoverPeeking) && !dead && !reloading;
        if (peekingOrAiming) combatReadyTimer = 3.0f;
        else combatReadyTimer = Mathf.Max(0f, combatReadyTimer - dt);

        float targetAim = peekingOrAiming ? 1f : 0f;
        aim = Mathf.MoveTowards(aim, targetAim, aimBlendSpeed * dt);

        bool inCoverTucked = motor != null && motor.InCover && !motor.CoverPeeking && !reloading && !dead;
        coverTuckBlend = Mathf.MoveTowards(coverTuckBlend, inCoverTucked ? 1f : 0f, 8.5f * dt);

        // Second-order critically damped recoil spring
        const float springK = 190f;
        const float springDamp = 26f;
        recoilVel += (-springK * recoil - springDamp * recoilVel) * dt;
        recoil = Mathf.Clamp(recoil + recoilVel * dt, 0f, 1.15f);
        if (recoil < 0.001f && Mathf.Abs(recoilVel) < 0.01f) { recoil = 0f; recoilVel = 0f; }

        float planarSpeed = motor != null ? motor.PlanarSpeed : 0f;
        Vector2 dir = motor != null ? motor.MoveDirection : Vector2.zero;
        bool grounded = motor == null || motor.Grounded;
        float crouchBlend = motor != null ? motor.CrouchBlend : 0f;
        bool crouching = motor != null && motor.IsCrouching && (!motor.InCover || motor.CoverPopUpBlend < 0.55f);

        // Keep the underlying stride through charge. The procedural bend follows the
        // actual charge level instead of jumping straight to the tactical crouch clip.
        bool rigOwns = rigLoc != null && rigLoc.isActiveAndEnabled && rigLoc.OwnsVelocity;
        bool rigOnWall = rigOwns && rigLoc.OnWall;
        if (rigOnWall) grounded = true;
        bool sprint = motor != null && motor.Sprinting && planarSpeed > 0.35f && !reloading && aim < 0.05f && crouchBlend < 0.2f;
        if (rigOnWall)
        {
            planarSpeed = rigLoc.Velocity.magnitude;
            dir = Vector2.up;
        }
        if (rigOwns && rigLoc.WeaponRaised) sprint = false;

        sprintBlend = Mathf.MoveTowards(sprintBlend, sprint ? 1f : 0f, 6.5f * dt);
        float targetIk = (dead || reloading) ? 0f : 1f;
        ikWeight = Mathf.MoveTowards(ikWeight, targetIk, 8.5f * dt);

        // Aim-walk turn footwork
        float turnDegPerSec = motor != null ? motor.RootTurnSpeed : 0f;
        float absTurn = Mathf.Abs(turnDegPerSec);
        float turnFootSpeed = 0f;
        Vector2 animDir = dir;

        if (grounded && planarSpeed < 0.20f && absTurn > 34f && !inCoverTucked)
        {
            turnFootSpeed = Mathf.Clamp01((absTurn - 34f) / 110f) * turnFootSpeedMax;
            animDir = new Vector2(Mathf.Sign(turnDegPerSec) * turnFootBlend, turnFootForward).normalized;
        }

        float effectiveAnimSpeed = Mathf.Max(planarSpeed, turnFootSpeed);

        if (grounded && effectiveAnimSpeed > 0.10f)
        {
            float baseCadence = crouching
                ? Mathf.Lerp(4.4f, 6.8f, Mathf.Clamp01(planarSpeed / 1.3f))
                : Mathf.Lerp(5.6f, 10.2f, Mathf.Clamp01((planarSpeed - 1.3f) / 2.8f));
            if (rigOwns && planarSpeed > 4.2f)
                baseCadence = Mathf.Lerp(9.6f, 11.8f, Mathf.InverseLerp(4.2f, rigLoc.MaxSprintSpeed, planarSpeed));
            float cadence = planarSpeed > 0.22f ? baseCadence : turnCadence;
            gaitPhase += dt * cadence;
            if (gaitPhase >= nextStepPhase)
            {
                nextStepPhase += Mathf.PI;
                // The gait solver announces its own foot strikes at the real touch-down.
                if (gait != null && gait.Weight > 0.5f) { }
                else if (planarSpeed > 0.22f || absTurn > 45f)
                {
                    float vol = sprint ? 0.50f : (crouching ? 0.14f : (aim > 0.5f ? 0.24f : 0.36f));
                    footsteps?.TriggerStep(vol, sprint || planarSpeed > 2.2f);
                }
            }
        }

        if (HasParam("Speed")) anim.SetFloat("Speed", effectiveAnimSpeed, 0.06f, dt);
        if (HasParam("MoveX")) anim.SetFloat("MoveX", animDir.x, 0.08f, dt);
        if (HasParam("MoveY")) anim.SetFloat("MoveY", animDir.y, 0.08f, dt);
        // Rig speed comes from powered strides. Do not time-scale the entire body with world speed.
        float runRate = rigOwns
            ? Mathf.Lerp(0.95f, 1.18f, Mathf.InverseLerp(rigLoc.tuning.jogSpeed, rigLoc.MaxSprintSpeed, planarSpeed))
            : Mathf.Clamp(planarSpeed / 3.13f, 0.65f, 1.80f);
        if (HasParam("WalkPlay")) anim.SetFloat("WalkPlay", Mathf.Clamp(effectiveAnimSpeed / 1.70f, 0.45f, rigOwns ? 1.12f : 1.60f));
        if (HasParam("RunPlay")) anim.SetFloat("RunPlay", runRate);
        if (HasParam("CrouchPlay")) anim.SetFloat("CrouchPlay", Mathf.Clamp(effectiveAnimSpeed / 1.18f, 0.50f, rigOwns ? 1f : 1.50f));
        if (HasParam("Aim")) anim.SetFloat("Aim", aim);
        if (HasParam("Crouch")) anim.SetFloat("Crouch", crouchBlend, 0.06f, dt);
        if (HasParam("Crouching")) anim.SetBool("Crouching", crouching);
        if (HasParam("Grounded")) anim.SetBool("Grounded", grounded);
        if (HasParam("Sprint")) anim.SetBool("Sprint", sprint);

        UpdateRigParameters(rigOwns, dt);

        if (HasParam("InCover")) anim.SetBool("InCover", inCoverTucked);
        if (HasParam("CoverHeight")) anim.SetInteger("CoverHeight", motor != null ? (int)motor.CurrentCoverHeight : 0);
        if (HasParam("CoverSide")) anim.SetFloat("CoverSide", motor != null ? motor.CoverFacingSide : 1f, 0.06f, dt);
        if (HasParam("CoverMove")) anim.SetFloat("CoverMove", motor != null ? Mathf.Abs(motor.CoverMoveAlong) : 0f, 0.06f, dt);

        if (hitLayer >= 0) anim.SetLayerWeight(hitLayer, dead ? 0f : 0.38f);
    }

    /// Looks the layers up by their spec names (RigAnimatorLayers), accepting controllers that still use the old names.
    void ResolveLayers()
    {
        baseLayer = RigAnimatorLayers.Find(anim, RigAnimatorLayers.BaseLocomotion, RigAnimatorLayers.LegacyBaseLocomotion, 0);
        firearmLayer = RigAnimatorLayers.Find(anim, RigAnimatorLayers.FirearmOverride, RigAnimatorLayers.LegacyFirearmOverride, 1);
        hitLayer = RigAnimatorLayers.Find(anim, RigAnimatorLayers.HitReactions, null, 2);
        // A single-layer controller (bots with a simple controller) has no override layers to drive.
        if (firearmLayer == baseLayer) firearmLayer = -1;
        if (hitLayer == baseLayer || hitLayer == firearmLayer) hitLayer = -1;
    }

    public int BaseLayerIndex { get { if (firearmLayer == -2) ResolveLayers(); return baseLayer; } }
    public int FirearmLayerIndex { get { if (firearmLayer == -2) ResolveLayers(); return firearmLayer; } }
    public int HitLayerIndex { get { if (firearmLayer == -2) ResolveLayers(); return hitLayer; } }

    RigState lastRigState = RigState.Jog;
    int lastLaunchCount;

    void UpdateRigParameters(bool rigOwns, float dt)
    {
        if (rigLoc == null) return;
        var st = rigLoc.State;
        float spd = rigLoc.PlanarSpeed;
        if (HasParam("RigState")) anim.SetInteger("RigState", rigOwns ? (int)st : (int)RigState.Jog);
        if (HasParam("RigSpeed")) anim.SetFloat("RigSpeed", spd, 0.05f, dt);
        if (HasParam("RigSpeedNorm")) anim.SetFloat("RigSpeedNorm", Mathf.Clamp01(spd / Mathf.Max(0.1f, rigLoc.MaxSprintSpeed)), 0.05f, dt);
        if (HasParam("VerticalSpeed")) anim.SetFloat("VerticalSpeed", rigLoc.VerticalVelocity, 0.04f, dt);
        if (HasParam("ChargeAmount")) anim.SetFloat("ChargeAmount", rigOwns ? rigLoc.Charge01 : 0f);
        if (HasParam("AirDashCount")) anim.SetInteger("AirDashCount", rigLoc.AirDashesUsed);
        if (HasParam("Charging")) anim.SetBool("Charging", rigOwns && rigLoc.Charging);
        if (HasParam("WallRun")) anim.SetBool("WallRun", rigOwns && st == RigState.WallRun);
        if (HasParam("WallClimb")) anim.SetBool("WallClimb", rigOwns && st == RigState.WallClimb);
        if (HasParam("Gliding")) anim.SetBool("Gliding", rigOwns && st == RigState.Glide);
        if (HasParam("AirDashing")) anim.SetBool("AirDashing", rigOwns && st == RigState.AirDash);
        if (HasParam("Vaulting")) anim.SetBool("Vaulting", rigOwns && st == RigState.AutoVault);
        if (HasParam("RecoilFlip")) anim.SetBool("RecoilFlip", rigOwns && st == RigState.RecoilFlip);

        if (st != lastRigState)
        {
            if (!dead)
            {
                if (st == RigState.AutoVault && HasParam("Vault")) anim.SetTrigger("Vault");
                if (st == RigState.AirDash && HasParam("AirDash")) anim.SetTrigger("AirDash");
                if (st == RigState.RecoilFlip && HasParam("RecoilBackflip")) anim.SetTrigger("RecoilBackflip");
            }
            lastRigState = st;
        }
        if (rigLoc.LaunchCount != lastLaunchCount)
        {
            lastLaunchCount = rigLoc.LaunchCount;
            if (!dead && HasParam("SuperJump")) anim.SetTrigger("SuperJump");
        }
    }

    public Vector3 GetStabilizedEyePosition(Vector3 fallbackOrigin, float camYaw, float camPitch, float lean, float eyeForward = 0.10f)
    {
        Transform root = motor != null ? motor.transform : transform.root;
        Quaternion yawRot = Quaternion.Euler(0f, camYaw, 0f);

        if (head != null)
            return head.position + Vector3.up * 0.08f + yawRot * new Vector3(0f, 0f, eyeForward);

        float crouch = motor != null ? motor.CrouchBlend : 0f;
        float leanRad = -lean * maxLeanSpineAngle * Mathf.Deg2Rad * 1.45f;
        float lateral = -Mathf.Sin(leanRad) * 0.58f;
        float drop = -(1f - Mathf.Cos(leanRad)) * 0.34f - crouch * 0.50f + landDisp * 0.6f;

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
        if (rightHand == null || leftShoulder == null) ResolveBones();

        var mainCam = Camera.main;
        if (motor && motor.Rival) ots = null;
        else if (mainCam != null && (ots == null || ots.gameObject != mainCam.gameObject))
            ots = mainCam.GetComponent<OverShoulderCamera>();

        bool firstPerson = ots != null && ots.firstPerson && motor != null;
        if (neck != null) neck.localScale = Vector3.one;
        if (head != null) head.localScale = Vector3.one;

        EnsureFirstPersonArms();
        if (firstPersonArms != null)
            firstPersonArms.enabled = firstPerson && !dead && (combat == null || combat.IsArmed || combat.Melee.Active || (grabber != null && grabber.AnimActive));

        if (dead)
        {
            // When the physics ragdoll owns the skeleton, never write bones: the kinematic death pose
            // (hip shove + spine rotation every frame) fights the rigidbodies and makes them flail.
            if (physBody == null) physBody = GetComponentInParent<TacticalPhysicalBody>();
            if (physBody == null || !physBody.IsRagdolled)
            {
                SanitizeClavicles(0.65f);
                ApplyDeathPose();
            }
            UpdateFacialBlendshapes(mainCam);
            ots?.UpdateCameraPose();
            return;
        }

        // 1. Upper-body torso twist, vertical look pitch, lean bend, banking, landing & hit impulses
        ApplyUpperBodyKinematics();
        if (!firstPerson && motor != null && motor.OwnedByRig) ApplyTraversalPose();
        else
        {
            firingPose = chargePose = launchPose = dashPose = glidePose = vaultPose = sprintPose = fallPose = 0f;
            landingImpulse = landingCompression = strideTwist = 0f;
            bodyLean = leanVelocity = Vector2.zero;
        }

        // 2. Always sanitize any extreme clip shoulder rotations (even during reload/hit/bot idle!)
        SanitizeClavicles(1f);

        // 3. Grounded foot & ankle IK (keeps feet planted during crouch, lean hip-shift, cover & slopes)
        if (grabber != null && grabber.AnimActive) ApplyHeavyObjectAnimation(grabber);
        else if (combat && motor && (!combat.IsArmed || combat.BladeDrawn)) ApplyCombatPose();
        ApplyShieldPose();
        ApplyRigGait(firstPerson);
        ApplyFightStance(firstPerson);
        ApplySprintPunch(firstPerson);
        ApplyClashRecoil(firstPerson);
        ApplyBlock(firstPerson);
        ApplyDashLean(firstPerson);
        ApplyLockedLook();
        ApplyGroundedFootIK();

        // 4. Place camera on this exact frame
        if (motor != null)
            ots?.UpdateCameraPose();

        // 5. Hide neck/collar & head in 1P so view is 100% clean
        if (firstPerson)
        {
            if (neck != null) neck.localScale = Vector3.one * 0.001f;
            else if (head != null) head.localScale = Vector3.one * 0.001f;
        }

        // 6. Solve scapulohumeral clavicles + parallax-safe sights + twist-safe two-bone arm & finger IK
        if (combat && combat.BladeDrawn && rightHand)
        {
            // Keep the calibrated hand socket, including the Meshy prefab's Contents rotation.
            var grip = rightHand.rotation * activeHandMountFix;
            combat.HeldTransform.SetPositionAndRotation(rightHand.position, grip);
            ApplyProceduralFingerGrip(grip, 1, 0, true);
        }
        else if (combat != null && combat.IsArmed) SolveWeaponAndArms(firstPerson, mainCam);

        // 7. Drive AAA living 52-ARKit facial micro-expressions (blinks, ADS focus squint, recoil & hit wince)
        UpdateFacialBlendshapes(mainCam);
    }

    float lookWeight;
    Vector3 lookPoint;

    // Measure residual error after the locomotion, bank and recoil layers. In this
    // skeleton both head and chest point along +Z at bind. Keep authored strikes intact.
    void ApplyLockedLook()
    {
        if (!motor || !combat || !head || !neck || !upperChest) return;
        var focus = combat.Focus;
        bool engaged = focus && focus.Held && focus.HasTarget && (!motor.InCover || motor.CoverPeeking);
        if (engaged) lookPoint = focus.TargetAimPoint;
        lookWeight = Mathf.MoveTowards(lookWeight, engaged ? 1 : 0, Time.deltaTime * 9f);
        if (lookWeight <= 0) return;
        Vector3 gaze = lookPoint - head.position;
        if (gaze.sqrMagnitude < .01f) return;
        gaze = Vector3.RotateTowards(motor.transform.forward, gaze.normalized, 1.17f, 0);
        if (!combat.Melee.Active && !combat.Reloading && (!shieldRig || !shieldRig.Active))
        {
            // A side-step clip can turn the animated pelvis almost 90 degrees even when
            // the controller faces forward. Preserve the stride axes and replant via foot IK.
            if (hips && leftUpperLeg && rightUpperLeg && motor.Grounded && !motor.InCover)
            {
                var l = leftUpperLeg.rotation;
                var r = rightUpperLeg.rotation;
                float residual = Vector3.SignedAngle(Vector3.ProjectOnPlane(hips.forward, Vector3.up),
                    Vector3.ProjectOnPlane(gaze, Vector3.up), Vector3.up);
                float excess = residual - Mathf.Clamp(residual, -28, 28);
                hips.rotation = Quaternion.AngleAxis(Mathf.Clamp(excess, -42, 42) * lookWeight, Vector3.up) * hips.rotation;
                leftUpperLeg.rotation = l;
                rightUpperLeg.rotation = r;
            }
            var twist = Quaternion.FromToRotation(upperChest.forward, gaze);
            twist = Quaternion.RotateTowards(Quaternion.identity, twist, 55f);
            if (spine) spine.rotation = Quaternion.Slerp(Quaternion.identity, twist, lookWeight * .29f) * spine.rotation;
            if (chest) chest.rotation = Quaternion.Slerp(Quaternion.identity, twist, lookWeight * .36f) * chest.rotation;
            upperChest.rotation = Quaternion.Slerp(Quaternion.identity, twist, lookWeight * .23f) * upperChest.rotation;
        }
        var correction = Quaternion.FromToRotation(head.forward, gaze);
        correction = Quaternion.RotateTowards(Quaternion.identity, correction, 58f);
        neck.rotation = Quaternion.Slerp(Quaternion.identity, correction, .42f * lookWeight) * neck.rotation;
        head.rotation = Quaternion.Slerp(Quaternion.identity, correction, .53f * lookWeight) * head.rotation;
    }

    void UpdateFacialBlendshapes(Camera view)
    {
        if (bodyMeshRenderer == null) return;

        // The face and body share a skinned mesh. Each active facial shape can
        // require a deformation pass over the body, even from behind the player.
        if (view != null && head != null)
        {
            Vector3 toCamera = view.transform.position - head.position;
            Vector3 forward = motor != null ? motor.transform.forward : transform.forward;
            float range = faceActive ? 4.5f : 4f;
            if (!bodyMeshRenderer.enabled || toCamera.sqrMagnitude > range * range ||
                Vector3.Dot(forward, toCamera) < (faceActive ? -.2f : -.1f))
            {
                // Leaving the previous weights in place would keep those passes active.
                if (faceActive)
                {
                    SetBS(bsBlinkL, 0); SetBS(bsBlinkR, 0);
                    SetBS(bsSquintL, 0); SetBS(bsSquintR, 0);
                    SetBS(bsBrowDownL, 0); SetBS(bsBrowDownR, 0);
                    SetBS(bsBrowInnerUp, 0); SetBS(bsJawOpen, 0);
                    SetBS(bsFrownL, 0); SetBS(bsFrownR, 0);
                    SetBS(bsPressL, 0); SetBS(bsPressR, 0);
                    faceActive = false;
                    blinkTimer = -1f;
                }
                return;
            }
        }
        faceActive = true;
        float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.05f);

        if (dead)
        {
            SetBS(bsBlinkL, 92f);
            SetBS(bsBlinkR, 92f);
            SetBS(bsSquintL, 0f);
            SetBS(bsSquintR, 0f);
            SetBS(bsBrowDownL, 0f);
            SetBS(bsBrowDownR, 0f);
            SetBS(bsJawOpen, 12f);
            return;
        }

        // Natural randomized eye blink (145ms cycle every 2.6 - 5.2s)
        float blinkVal = 0f;
        if (blinkTimer >= 0f)
        {
            blinkTimer += dt;
            const float blinkDur = 0.145f;
            if (blinkTimer >= blinkDur)
            {
                blinkTimer = -1f;
                nextBlinkAt = Time.time + UnityEngine.Random.Range(2.6f, 5.2f);
            }
            else
            {
                float u = blinkTimer / blinkDur;
                blinkVal = Mathf.Sin(u * Mathf.PI) * 95f;
            }
        }
        else if (Time.time >= nextBlinkAt)
        {
            blinkTimer = 0f;
        }

        // Tactical ADS focus squint + recoil micro-grimace + hit pain wince
        float focus = Mathf.Clamp01(aim * 0.85f + (combatReadyTimer > 0.1f ? 0.15f : 0f));
        float kick = Mathf.Clamp01(recoil);
        float pain = Mathf.Clamp01(hitFlinch);

        float squint = Mathf.Clamp(focus * 28f + kick * 36f + pain * 45f, 0f, 85f);
        float browDown = Mathf.Clamp(focus * 32f + kick * 28f + sprintBlend * 18f, 0f, 80f);
        float browInner = Mathf.Clamp(pain * 65f, 0f, 75f);
        float jaw = Mathf.Clamp(pain * 42f + sprintBlend * 10f, 0f, 60f);
        float frown = Mathf.Clamp(pain * 48f + kick * 22f, 0f, 65f);
        float press = Mathf.Clamp(focus * 24f + kick * 20f, 0f, 50f);

        SetBS(bsBlinkL, Mathf.Max(blinkVal, pain * 35f));
        SetBS(bsBlinkR, Mathf.Max(blinkVal, pain * 35f));
        SetBS(bsSquintL, squint);
        SetBS(bsSquintR, squint);
        SetBS(bsBrowDownL, browDown);
        SetBS(bsBrowDownR, browDown);
        SetBS(bsBrowInnerUp, browInner);
        SetBS(bsJawOpen, jaw);
        SetBS(bsFrownL, frown);
        SetBS(bsFrownR, frown);
        SetBS(bsPressL, press);
        SetBS(bsPressR, press);
    }

    void SetBS(int idx, float weight)
    {
        if (idx >= 0) bodyMeshRenderer.SetBlendShapeWeight(idx, weight);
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
        float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.025f);
        Transform root = motor != null ? motor.transform : transform.root;
        float lean = motor != null ? motor.LeanAmount : 0f;
        float crouch = motor != null ? motor.CrouchBlend : 0f;
        bool inCoverTucked = motor != null && motor.InCover && !motor.CoverPeeking;
        float pitch = (motor != null && !inCoverTucked) ? motor.AimPitch : 0f;
        float targetYaw = (motor != null && !inCoverTucked) ? motor.AimYaw : root.eulerAngles.y;

        float planarSpeed = motor != null ? motor.PlanarSpeed : 0f;
        // Aim-running: damp torso wobble so the upper body stays steady while the legs keep moving.
        bool aimRunning = aim > 0.5f && planarSpeed > aimRunStabilizeSpeed;
        float aimRunDamp = aimRunning ? aimRunStability : 0f;

        bool firstPerson = ots != null && ots.firstPerson;
        bool rigFree = !firstPerson && !inCoverTucked && motor != null && motor.OwnedByRig && rigLoc != null;
        float rigAimHold = rigFree ? Mathf.Clamp01(Mathf.Max(aim, rigLoc.WeaponRaised ? 1f : 0f)) : 1f;
        float wantTravelFace = rigFree && !(combat && combat.Focus && combat.Focus.HasTarget) && rigLoc.FacingValid && !rigLoc.WeaponRaised && aim < 0.05f ? 1f : 0f;
        smoothTravelFace = Mathf.Lerp(smoothTravelFace, wantTravelFace, 1f - Mathf.Exp(-(wantTravelFace > smoothTravelFace ? 14f : 24f) * dt));
        float freeBlend = rigFree ? (1f - rigAimHold) : 0f;

        float bodyWeight = Mathf.Lerp(0.40f, 1.0f, ikWeight) * (1f - coverTuckBlend * 0.72f);
        float pitchWeight = bodyWeight * Mathf.Lerp(0.82f, 1.0f, aim) * (1f - sprintBlend * 0.60f) * (1f - aimRunDamp);
        float motionWeight = (1f - sprintBlend * 0.45f) * Mathf.Lerp(1f, 0.55f, aim) * (1f - aimRunDamp);

        // Give third-person tactical movement visible acceleration & turn inertia when not aiming,
        // while keeping ADS and first-person rock steady.
        float tacFluid = (!firstPerson && !rigFree) ? Mathf.Lerp(1.55f, 1f, aim) : 1f;
        float accelPitch = motor != null ? Mathf.Clamp(motor.LocalAcceleration.z * accelerationLean * tacFluid, -6.5f, 6.5f) * motionWeight : 0f;
        float accelRoll = motor != null ? Mathf.Clamp(-motor.LocalAcceleration.x * accelerationLean * 0.42f * tacFluid, -4.5f, 4.5f) * motionWeight : 0f;

        float wantTurnBank = (motor != null && motor.PlanarSpeed > 0.6f)
            ? Mathf.Clamp(-motor.RootTurnSpeed * motor.PlanarSpeed * turnBankStrength * 0.65f * tacFluid, -5.2f, 5.2f)
            : 0f;
        smoothTurnBank = Mathf.Lerp(smoothTurnBank, wantTurnBank, 1f - Mathf.Exp(-10f * dt));

        // Multi-zone directional hit flinch
        float flinch = hitFlinch;
        Vector3 localHit = root.InverseTransformDirection(hitDirection);
        float zoneBodyScale = hitZone == HitZone.Head ? 0.55f : (hitZone == HitZone.Limb ? 0.45f : 1.0f);
        float zoneHeadScale = hitZone == HitZone.Head ? 1.85f : 0.65f;
        float hitPitch = -localHit.z * 9.5f * flinch * zoneBodyScale - landDisp * 45f; // landDisp < 0 pitches torso forward slightly on impact
        float hitYaw = -localHit.x * 11.5f * flinch * zoneBodyScale;
        float hitRoll = -localHit.x * 5.0f * flinch * zoneBodyScale;

        // Absorb pelvis deadband smoothly across Spine/Chest/UpperChest (using calibrated rest hips forward axis!)
        // When moving freely in Rig mode, let the torso face the direction of travel instead of twisting back toward the camera.
        float yawLead = Mathf.Clamp(Mathf.DeltaAngle(root.eulerAngles.y, targetYaw), -48f, 48f) * bodyWeight * (1f - smoothTravelFace);
        float stabilizeWeight = Mathf.Max(aim, firstPerson ? 1f : hipFireStabilization) * hipTwistStabilization * (1f - coverTuckBlend) * Mathf.Lerp(1f, 0.22f, freeBlend);
        float wantPelvisCorr = 0f;
        if (hips != null && stabilizeWeight > 0.001f && motor != null)
        {
            Vector3 hipForward = hips.TransformDirection(hipsForwardLocal);
            hipForward.y = 0f;
            if (hipForward.sqrMagnitude > 0.001f)
            {
                float hipYaw = Mathf.Atan2(hipForward.x, hipForward.z) * Mathf.Rad2Deg;
                float pelvisOffset = Mathf.DeltaAngle(root.eulerAngles.y, hipYaw);
                float excess = Mathf.Max(0f, Mathf.Abs(pelvisOffset) - hipTwistDeadzone);
                // Clamp counter-twist to anatomical lumbar+thoracic range so extreme 90deg strafe clips never pretzel the waist
                wantPelvisCorr = Mathf.Clamp(-Mathf.Sign(pelvisOffset) * excess * stabilizeWeight, -64f, 64f);
            }
        }
        smoothPelvisCorr = Mathf.Lerp(smoothPelvisCorr, wantPelvisCorr, 1f - Mathf.Exp(-14f * dt));
        float pelvisCorrection = smoothPelvisCorr;

        // AAA Organic Spine Fluidity: subtle breathing, idle weight shift & turn-lag inertia
        // (Let Layer 0 mocap drive real locomotion pelvis gait without out-of-phase procedural overrides!)
        float fluid = Mathf.Max(0f, spineFluidity) * (1f - coverTuckBlend * 0.70f);
        float adsCalm = Mathf.Lerp(1f, 0.28f, aim) * (1f - aimRunDamp * 0.55f);
        float walkTarget = Mathf.Clamp01(planarSpeed / 1.4f);
        smoothWalkBlend = Mathf.Lerp(smoothWalkBlend, walkTarget, 1f - Mathf.Exp(-9f * dt));
        float idleFactor = (1f - smoothWalkBlend) * (1f - crouch * 0.65f);

        // 1) Subtle sequential turn-lag spring (upper chest & head lead yaw turns; lower spine trails gently)
        float rawYawVel = ots != null ? ots.YawVelocity : (motor != null ? motor.RootTurnSpeed : 0f);
        float wantYawLag = Mathf.Clamp(-rawYawVel * turnLagStrength, -6.5f, 6.5f) * fluid * Mathf.Lerp(1f, 0.35f, aim);
        smoothYawLag = Mathf.Lerp(smoothYawLag, wantYawLag, 1f - Mathf.Exp(-12f * dt));

        // 2) Natural dual-frequency thoracic breathing + exertion scaling
        float breathRate = (combatReadyTimer > 0.1f || sprintBlend > 0.2f) ? 2.25f : 1.30f;
        float breathCycle = Mathf.Sin(Time.time * breathRate) + 0.18f * Mathf.Sin(Time.time * breathRate * 2f - 0.6f);
        float breathDeg = breathCycle * Mathf.Lerp(1.15f, 0.32f, aim) * (1f + sprintBlend * 0.35f) * fluid;

        // 3) Subtle idle postural weight shift (strictly zero while walking/running so it never fights mocap gait!)
        float idleSway = (Mathf.Sin(Time.time * 0.65f) * 0.65f + Mathf.Sin(Time.time * 1.11f + 1.2f) * 0.35f) * idleFactor * adsCalm * fluid;
        float idleShiftRoll = idleSway * 1.35f;
        float idleShiftYaw = Mathf.Sin(Time.time * 0.50f + 0.7f) * 1.25f * idleFactor * adsCalm * fluid;

        // 4) Gentle idle combat readiness curve (fades out during walk/run/sprint so authored locomotion clips aren't double-bent!)
        float athleticCurve = idleFactor * (1f - sprintBlend) * fluid;
        float leanRoll = -lean * maxLeanSpineAngle * Mathf.Max(bodyWeight, 0.75f);

        Vector3 rUp = Vector3.up;
        Quaternion aimYawBasis = Quaternion.Euler(0f, targetYaw, 0f);
        Vector3 aimRight = aimYawBasis * Vector3.right;
        Vector3 aimFwd = aimYawBasis * Vector3.forward;

        if (hips != null)
        {
            // Restore crouch & low-cover pelvis drop that UpperBody AvatarMask.Body overrides to standing height
            float extraLowCoverDrop = (inCoverTucked && motor != null && motor.CurrentCoverHeight == CoverHeight.Low) ? 0.055f * coverTuckBlend : 0f;
            float crouchHipDrop = crouch * 0.33f + extraLowCoverDrop;
            if (crouchHipDrop > 0.0005f)
                hips.position -= Vector3.up * crouchHipDrop;

            // Subtle idle weight transfer (zero during locomotion so mocap hips stay pure)
            if (idleFactor > 0.01f)
                hips.position += aimRight * (idleSway * 0.009f) - Vector3.up * (Mathf.Abs(idleSway) * 0.0025f);

            // Weight shift into the leaning leg + slight crouch compression at full lean + landing & limb-hit dip
            if (Mathf.Abs(lean) > 0.001f)
            {
                hips.position += aimRight * (lean * 0.065f) - Vector3.up * (Mathf.Abs(lean) * 0.032f);
            }
            float limbHitDip = hitZone == HitZone.Limb ? -0.035f * flinch : 0f;
            hips.position += Vector3.up * (landDisp + limbHitDip);

            if (motor != null)
            {
                // Dash onset can exceed 500 m/s². Keep inertia within the body's support area.
                Vector3 inertia = aimFwd * motor.LocalAcceleration.z + aimRight * motor.LocalAcceleration.x;
                hips.position -= Vector3.ClampMagnitude(inertia * accelerationHipShift, 0.045f);
            }
        }

        float upperYaw = yawLead + pelvisCorrection;
        float crouchForwardPitch = crouch * Mathf.Lerp(11f, 5f, aim);

        // Authentic tactical shooter bladed torso stance (left shoulder leads slightly forward, right shoulder pockets stock cleanly;
        // relaxes during free Rig traversal so running and turning stay athletic instead of locked sideways!)
        float bladeYaw = Mathf.Lerp(14f, 19f, aim) * (1f - sprintBlend) * (1f - coverTuckBlend) * (1f - freeBlend) * Mathf.Clamp01(ikWeight);

        // PASS 1: Apply smooth horizontal yaw stabilization + tactical blading first so the chest faces cleanly
        // before measuring residual lateral roll & pitch in the aim frame.
        ApplyTorsoBone(spine, (upperYaw + bladeYaw * 0.25f) * 0.22f + hitYaw * 0.20f + smoothYawLag * 0.50f + idleShiftYaw * 0.35f, 0f, 0f, rUp, aimRight, aimFwd);
        ApplyTorsoBone(chest, upperYaw * 0.38f + bladeYaw * 0.42f + hitYaw * 0.40f + smoothYawLag * 0.35f + idleShiftYaw * 0.40f, 0f, 0f, rUp, aimRight, aimFwd);
        ApplyTorsoBone(upperChest, upperYaw * 0.40f + bladeYaw * 0.52f + hitYaw * 0.40f - smoothYawLag * 0.15f - idleShiftYaw * 0.25f, 0f, 0f, rUp, aimRight, aimFwd);

        // PASS 2: AAA Gyroscopic Spine Suspension (Roll Counter-Leveling + Athletic Pitch Envelope)
        // Because Layer 1 (UpperBody Override) locks Spine/Chest/UpperChest to a fixed hold relative to Hips,
        // pelvis roll & strafe/sprint clip tilt otherwise tip the entire upper body side-to-side like a rigid plank.
        // Relax during free Rig traversal so natural stride sway and procedural weight-transfer aren't flattened.
        float rollCorr = 0f;
        float pitchEnvCorr = 0f;
        Transform torsoRef = upperChest != null ? upperChest : (chest != null ? chest : spine);
        float gyroWeight = (1f - coverTuckBlend * 0.72f) * Mathf.Lerp(0.75f, 1.0f, bodyWeight) * Mathf.Lerp(1f, 0.25f, freeBlend);
        if (torsoRef != null && gyroWeight > 0.01f)
        {
            Vector3 upRollProj = Vector3.ProjectOnPlane(torsoRef.up, aimFwd);
            if (upRollProj.sqrMagnitude > 0.001f)
            {
                float rawRoll = Vector3.SignedAngle(Vector3.up, upRollProj.normalized, aimFwd);
                float rollStab = Mathf.Lerp(torsoRollStabilization, 0.96f, aim) * gyroWeight;
                rollCorr = -rawRoll * rollStab;
            }

            Vector3 upPitchProj = Vector3.ProjectOnPlane(torsoRef.up, aimRight);
            if (upPitchProj.sqrMagnitude > 0.001f)
            {
                float rawPitch = Vector3.SignedAngle(Vector3.up, upPitchProj.normalized, aimRight);
                float minPitch = Mathf.Lerp(Mathf.Lerp(-1.5f, 1.0f, smoothWalkBlend), 4.5f, sprintBlend);
                float maxPitch = Mathf.Lerp(Mathf.Lerp(7.5f, 11.5f, smoothWalkBlend), 14.5f, sprintBlend);
                if (crouch > 0.1f) { minPitch = Mathf.Lerp(minPitch, 3.0f, crouch); maxPitch = Mathf.Lerp(maxPitch, 20.0f, crouch); }
                float excessPitch = rawPitch - Mathf.Clamp(rawPitch, minPitch, maxPitch);
                pitchEnvCorr = -excessPitch * 0.86f * gyroWeight;
            }
        }

        float totalRoll = leanRoll + accelRoll + smoothTurnBank + hitRoll;

        // PASS 3: Apply gyroscopic counter-leveling + intentional aim pitch, lean, breathing & subtle readiness
        // Spine (lumbar): primary lateral shock absorber (45% roll counter-bend)
        ApplyTorsoBone(
            spine,
            0f,
            pitch * pitchWeight * 0.20f + pitchEnvCorr * 0.35f + 1.0f * athleticCurve + crouchForwardPitch * 0.45f + accelPitch * 0.22f + hitPitch * 0.22f + breathDeg * 0.12f,
            rollCorr * 0.45f + totalRoll * 0.30f + idleShiftRoll * 0.60f,
            rUp, aimRight, aimFwd);

        // Chest (mid-thoracic): secondary roll absorption (35%) + breathing expansion
        ApplyTorsoBone(
            chest,
            0f,
            pitch * pitchWeight * 0.35f + pitchEnvCorr * 0.40f + 1.4f * athleticCurve + crouchForwardPitch * 0.45f + accelPitch * 0.34f + hitPitch * 0.40f - breathDeg * 0.52f,
            rollCorr * 0.35f + totalRoll * 0.40f - idleShiftRoll * 0.30f,
            rUp, aimRight, aimFwd);

        // UpperChest (upper-thoracic): fine shoulder-line horizon finish (20%) + breathing heave
        ApplyTorsoBone(
            upperChest,
            0f,
            pitch * pitchWeight * 0.28f + pitchEnvCorr * 0.25f - 0.8f * athleticCurve + accelPitch * 0.24f + hitPitch * 0.30f - breathDeg * 0.65f,
            rollCorr * 0.20f + totalRoll * 0.30f - idleShiftRoll * 0.30f,
            rUp, aimRight, aimFwd);

        // Cervical & vestibular horizon leveling + counter-turn against bladed torso + subtle ADS cheek-weld cant!
        float residualHeadRoll = 0f;
        if (head != null && gyroWeight > 0.01f)
        {
            Vector3 headRollProj = Vector3.ProjectOnPlane(head.up, aimFwd);
            if (headRollProj.sqrMagnitude > 0.001f)
            {
                // Preserve deliberate CQB lean cant + subtle right cheek-weld cant when ADSing
                float cheekWeldRoll = -5.0f * aim * (1f - sprintBlend) * (1f - coverTuckBlend);
                float targetHeadRoll = leanRoll * 0.55f + cheekWeldRoll;
                float curHeadRoll = Vector3.SignedAngle(Vector3.up, headRollProj.normalized, aimFwd);
                residualHeadRoll = (targetHeadRoll - curHeadRoll) * 0.72f * gyroWeight;
            }
        }
        float headHitPitch = -localHit.z * 11f * flinch * zoneHeadScale;
        float headHitYaw = -localHit.x * 12f * flinch * zoneHeadScale;
        float sCurvePitchTotal = 1.6f * athleticCurve;
        ApplyTorsoBone(
            neck,
            headHitYaw * 0.40f - bladeYaw * 0.44f - smoothYawLag * 0.35f - idleShiftYaw * 0.25f,
            pitch * pitchWeight * 0.09f - crouchForwardPitch * 0.42f - sCurvePitchTotal * 0.45f + breathDeg * 0.45f + headHitPitch * 0.40f,
            residualHeadRoll * 0.42f - idleShiftRoll * 0.15f,
            rUp, aimRight, aimFwd);
        ApplyTorsoBone(
            head,
            headHitYaw * 0.60f - bladeYaw * 0.56f - smoothYawLag * 0.45f - idleShiftYaw * 0.25f,
            pitch * pitchWeight * 0.08f - crouchForwardPitch * 0.48f - sCurvePitchTotal * 0.55f + breathDeg * 0.55f + headHitPitch * 0.60f,
            residualHeadRoll * 0.58f - idleShiftRoll * 0.20f,
            rUp, aimRight, aimFwd);

        // In cover while not peeking, turn head toward camera look direction up to natural neck limit so character looks alert!
        if (inCoverTucked && motor != null && head != null && neck != null)
        {
            float lookDelta = Mathf.Clamp(Mathf.DeltaAngle(root.eulerAngles.y, motor.AimYaw), -52f, 52f) * coverTuckBlend;
            ApplyTorsoBone(neck, lookDelta * 0.42f, Mathf.Clamp(motor.AimPitch, -20f, 20f) * 0.35f * coverTuckBlend, 0f, rUp, root.right, root.forward);
            ApplyTorsoBone(head, lookDelta * 0.58f, Mathf.Clamp(motor.AimPitch, -20f, 20f) * 0.45f * coverTuckBlend, 0f, rUp, root.right, root.forward);
        }
    }

    static void ApplyTorsoBone(Transform bone, float yawDeg, float pitchDeg, float rollDeg, Vector3 upAxis, Vector3 rightAxis, Vector3 fwdAxis)
    {
        if (bone == null) return;
        Quaternion delta = Quaternion.AngleAxis(rollDeg, fwdAxis)
                         * Quaternion.AngleAxis(pitchDeg, rightAxis)
                         * Quaternion.AngleAxis(yawDeg, upAxis);
        bone.rotation = delta * bone.rotation;
    }

    /// Clamps a hand target so it cannot penetrate the cover wall.
    /// Raycasts from origin toward the wall; if the target lies beyond the first hit,
    /// pulls it back to just in front of the surface.
    Vector3 ClampHandToCoverWall(Vector3 target, Vector3 origin, Vector3 wallDir, float margin)
    {
        var hits = casts.Ray(origin, wallDir, 0.6f, ~0);
        float nearest = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (h.distance < nearest) nearest = h.distance;
        }
        if (nearest < float.MaxValue)
        {
            float targetDist = Vector3.Distance(target, origin);
            if (targetDist > nearest + margin)
            {
                Vector3 hitPos = origin + wallDir * nearest;
                return Vector3.Lerp(target, hitPos + wallDir * margin, 1f);
            }
        }
        return target;
    }

    /// Clamps any extreme clip clavicle excursions relative to UpperChest rest pose
    /// so neither LeftShoulder nor RightShoulder can ever fold backward or shrug into the hood.
    void SanitizeClavicles(float strength)
    {
        if (upperChest == null || strength <= 0.001f) return;
        SanitizeSingleClavicle(leftShoulder, leftUpper, isLeft: true, strength);
        SanitizeSingleClavicle(rightShoulder, rightUpper, isLeft: false, strength);
    }

    void SanitizeSingleClavicle(Transform shoulder, Transform upperArm, bool isLeft, float strength)
    {
        if (shoulder == null || upperArm == null) return;
        Quaternion restWorld = upperChest.rotation * (isLeft ? leftShoulderRestInChest : rightShoulderRestInChest);
        Quaternion rel = Quaternion.Inverse(restWorld) * shoulder.rotation;
        rel.ToAngleAxis(out float ang, out Vector3 axis);
        if (ang > 180f) ang -= 360f;

        // Limit raw clip clavicle excursion to [-16, +18] deg and prevent upward shrug
        float clampedAng = Mathf.Clamp(ang, -16f, 18f);
        Quaternion safeRot = restWorld * Quaternion.AngleAxis(clampedAng, axis);

        // Also ensure shoulder tail (upperArm.position) never rises >1.6cm above its true calibrated rest socket in UpperChest space
        shoulder.rotation = Quaternion.Slerp(shoulder.rotation, safeRot, strength);
        Vector3 localArm = upperChest.InverseTransformPoint(upperArm.position);
        float maxArmY = (isLeft ? leftShoulderRestY : rightShoulderRestY) + 0.016f;
        if (localArm.y > maxArmY)
        {
            Vector3 wantLocal = new Vector3(localArm.x, maxArmY - 0.002f, localArm.z);
            Vector3 curDir = (upperArm.position - shoulder.position).normalized;
            Vector3 wantDir = (upperChest.TransformPoint(wantLocal) - shoulder.position).normalized;
            shoulder.rotation = Quaternion.FromToRotation(curDir, wantDir) * shoulder.rotation;
        }
    }

    /// Drives natural scapulohumeral protraction & slight depression toward the hand target.
    void ApplyScapulohumeralClavicle(Transform shoulder, Transform upperArm, Vector3 worldHandTarget, bool isLeft, float weight)
    {
        if (shoulder == null || upperArm == null || upperChest == null || weight <= 0.01f) return;

        Quaternion restWorld = upperChest.rotation * (isLeft ? leftShoulderRestInChest : rightShoulderRestInChest);
        // Start from clean anatomical clavicle rest so weapon IK is immune to underlying clip noise
        shoulder.rotation = Quaternion.Slerp(shoulder.rotation, restWorld, weight * 0.85f);

        Vector3 shoulderPos = shoulder.position;
        Vector3 curDir = (upperArm.position - shoulderPos).normalized;
        Vector3 toHandLocal = upperChest.InverseTransformPoint(worldHandTarget) - upperChest.InverseTransformPoint(shoulderPos);
        if (toHandLocal.sqrMagnitude < 0.001f) return;

        // How far forward (+Z) and across the midline the hand is reaching
        float sgn = isLeft ? -1f : 1f; // T-pose outward X sign in UpperChest (-X is Left, +X is Right)
        float crossAcross = Mathf.Clamp01((-sgn * toHandLocal.x + 0.05f) / 0.32f);
        float forwardReach = Mathf.Clamp01(toHandLocal.z / 0.36f);

        // Protract forward up to ~17 deg when reaching across chest, depress slightly (-3.5 deg) to keep traps smooth
        float protractDeg = Mathf.Lerp(4f, 17.5f, Mathf.Clamp01(forwardReach * 0.55f + crossAcross * 0.65f));
        float depressDeg = -Mathf.Lerp(1.5f, 4.5f, crossAcross);

        // Around UpperChest.up: LeftShoulder (-X) protracts forward (+Z) via -Y yaw? Check: Cross((0,1,0), (-1,0,0)) = (0,0,1) -> +Y yaw rotates -X to +Z!
        // RightShoulder (+X): Cross((0,1,0), (1,0,0)) = (0,0,-1) -> -Y yaw rotates +X to +Z!
        float yawSign = isLeft ? 1f : -1f;
        float rollSign = isLeft ? 1f : -1f; // depressing LeftShoulder (-X) downward (-Y): Cross((0,0,1), (-1,0,0)) = (0,-1,0) -> +Z roll!

        Quaternion protractDelta = Quaternion.AngleAxis(protractDeg * yawSign, upperChest.up)
                                 * Quaternion.AngleAxis(-depressDeg * rollSign, upperChest.forward);
        Vector3 goalDir = protractDelta * curDir;
        Quaternion swing = Quaternion.FromToRotation(curDir, goalDir.normalized);
        shoulder.rotation = Quaternion.Slerp(shoulder.rotation, swing * shoulder.rotation, weight);
    }

    float chargePose, launchPose, dashPose, glidePose, vaultPose, landingCompression, sprintPose, firingPose;
    /// Backflip rotation currently applied to the hips (degrees, backwards). Fallback pose until a clip exists.
    public float RecoilFlipAngle { get; private set; }
    float flipTuck;
    /// Forward-roll rotation applied to the hips during a Rig dodge (degrees). Procedural until a roll clip exists.
    public float DodgeRollAngle { get; private set; }
    float dodgeTuck;
    float landingImpulse, fallPose, strideTwist;
    Vector2 bodyLean, leanVelocity;

    // Use the actual turn and acceleration in the pelvis frame. A slightly underdamped
    // second-order spring lets weight surge into starts/cuts and settle organically on stops.
    void ApplyWeightTransfer(Transform root, float dt)
    {
        float stepDt = Mathf.Clamp(dt, 0.0005f, 0.025f);
        Vector3 right = root.right, forward = root.forward;
        Vector3 accel = motor.LocalAcceleration;
        float speed = Mathf.InverseLerp(0f, rigLoc.MaxSprintSpeed, rigLoc.PlanarSpeed);
        float turn = Mathf.Clamp(motor.RootTurnSpeed / 310f, -1f, 1f) * Mathf.Max(speed, 0.25f * Mathf.Clamp01(rigLoc.PlanarSpeed / 2.5f));
        float bank = Mathf.Clamp(accel.x * .20f + turn * 11.5f, -20f, 20f);
        float pitch = Mathf.Clamp(accel.z * .26f, -13f, 11f);
        if (rigLoc.OnWall)
        {
            // Lean away from a side wall. Give the shoulders clearance on a vertical run.
            bank = 21f * Vector3.Dot(rigLoc.WallNormal, right);
            pitch = 9f * Vector3.Dot(rigLoc.WallNormal, forward);
        }
        else if (!rigLoc.Grounded)
        {
            bank = Mathf.Clamp(turn * 12f + 11f * motor.MoveDirection.x, -20f, 20f);
            pitch = Mathf.Clamp(-rigLoc.VerticalVelocity * .16f, -6f, 6f);
        }
        float freedom = (1f - .82f * firingPose) * (1f - chargePose);
        if (motor.InCover || motor.IsCrouching || (combat != null && combat.Melee.Active)) freedom = 0f;
        else if (grabber != null && grabber.AnimActive) freedom *= grabber.FullBodyLock ? 0f : 0.35f;
        Vector2 target = new Vector2(bank, pitch) * (traversalResponse * freedom);
        if (float.IsNaN(bodyLean.x) || float.IsNaN(leanVelocity.x)) { bodyLean = Vector2.zero; leanVelocity = Vector2.zero; }
        int substeps = stepDt > 0.015f ? 2 : 1;
        float h = stepDt / substeps;
        for (int s = 0; s < substeps; s++)
        {
            Vector2 force = (target - bodyLean) * 115f - leanVelocity * 15.5f;
            leanVelocity += force * h;
            bodyLean = Vector2.ClampMagnitude(bodyLean + leanVelocity * h, 26f);
        }
        if (target.sqrMagnitude < 0.001f && bodyLean.sqrMagnitude < 0.002f && leanVelocity.sqrMagnitude < 0.02f)
        {
            bodyLean = Vector2.zero;
            leanVelocity = Vector2.zero;
        }

        // Follow the animated knee lead so the pelvis and shoulders counter-rotate
        // on every stride, including when the run clip changes cadence.
        float stride = 0f;
        if ((rigLoc.Grounded || rigLoc.OnWall) && leftLowerLeg != null && rightLowerLeg != null)
        {
            float lead = Vector3.Dot(leftLowerLeg.position - rightLowerLeg.position, forward);
            float effort = Mathf.InverseLerp(0.8f, 11f, rigLoc.Velocity.magnitude);
            stride = Mathf.Clamp(lead / .52f, -1f, 1f) * effort * freedom * traversalResponse;
        }
        strideTwist = Mathf.Lerp(strideTwist, stride, 1f - Mathf.Exp(-24f * stepDt));
        float roll = -bodyLean.x;
        hips.position += right * (bodyLean.x * .0042f)
            - Vector3.up * (.0024f * Mathf.Abs(roll) + .0055f * Mathf.Max(0f, -bodyLean.y));
        ApplyTorsoBone(hips, strideTwist * 4.5f, bodyLean.y * .15f, roll * .34f + strideTwist * 3.0f, Vector3.up, right, forward);
        float twist = -strideTwist * 11f + bodyLean.x * .40f;
        ApplyTorsoBone(spine, twist * .45f, bodyLean.y * .55f, roll * .40f - strideTwist * 1.4f, Vector3.up, right, forward);
        ApplyTorsoBone(chest, twist * .55f, bodyLean.y * .38f, roll * .28f - strideTwist * 1.6f, Vector3.up, right, forward);
        // Keep the head level with the horizon and look slightly ahead into turns and cuts.
        float lookAhead = Mathf.Clamp(turn * 16f + bodyLean.x * .45f, -18f, 18f) * freedom * traversalResponse;
        ApplyTorsoBone(neck, -twist * .55f + lookAhead * .42f, -bodyLean.y * .42f, -roll * .45f, Vector3.up, right, forward);
        ApplyTorsoBone(head, -twist * .25f + lookAhead * .58f, -bodyLean.y * .22f, -roll * .25f, Vector3.up, right, forward);
    }

    // Additive, in the player's coordinate frame. Leave arms to the weapon solver when armed and
    // feet to ground IK. None of these transforms move the capsule or camera.
    void ApplyTraversalPose()
    {
        if (hips == null || rigLoc == null || Time.deltaTime <= 0f) return;
        Transform root = motor.transform;
        float dt = Time.deltaTime;
        float blend = 1f - Mathf.Exp(-19f * dt);
        var state = rigLoc.State;
        float load = Mathf.SmoothStep(0f, 1f, rigLoc.Charge01);
        chargePose = Mathf.Lerp(chargePose, load, rigLoc.Charging ? blend : 1f - Mathf.Exp(-34f * dt));
        float rise = Mathf.InverseLerp(1f, 20f, rigLoc.VerticalVelocity);
        launchPose = Mathf.Lerp(launchPose, state == RigState.ChargedJump && !rigLoc.Charging ? rise : 0f, blend);
        float burst = state == RigState.AirDash ? Mathf.SmoothStep(0.55f, 1f, rigLoc.DashProgress * 2f) : 0f;
        dashPose = Mathf.Lerp(dashPose, burst, 1f - Mathf.Exp(-(burst > 0f ? 42f : 16f) * dt));
        glidePose = Mathf.Lerp(glidePose, state == RigState.Glide ? 1f : 0f, blend);
        vaultPose = Mathf.Lerp(vaultPose, state == RigState.AutoVault ? 1f : 0f, blend);
        sprintPose = Mathf.Lerp(sprintPose, state == RigState.Sprint ? 1f : 0f, blend);
        fallPose = Mathf.Lerp(fallPose, state == RigState.Fall ? Mathf.InverseLerp(1f, 28f, -rigLoc.VerticalVelocity) : 0f, blend);
        // Absorb a hard touchdown over several frames, then push back up.
        landingCompression = Mathf.Lerp(landingCompression, landingImpulse, 1f - Mathf.Exp(-27f * dt));
        landingImpulse = Mathf.MoveTowards(landingImpulse, 0f, dt * 3.2f);
        firingPose = Mathf.Lerp(firingPose, rigLoc.WeaponRaised ? 1f : aim, blend);
        ApplyWeightTransfer(root, dt);

        Vector3 right = root.right;
        float tuck = chargePose * 0.40f + landingCompression * 0.24f - launchPose * 0.06f;
        hips.position -= Vector3.up * tuck + root.forward * (0.21f * chargePose + .085f * landingCompression);
        float lean = 11f * sprintPose * (gait != null ? 1f - gait.Weight : 1f) + 37f * chargePose + 16f * landingCompression
                   + 10f * launchPose + 60f * dashPose + 29f * glidePose * (1f - dashPose) + 20f * vaultPose + 9f * fallPose;
        lean *= Mathf.Lerp(1f, 0.36f, firingPose);
        if (spine != null) spine.rotation = Quaternion.AngleAxis(lean * 0.62f, right) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.AngleAxis(lean * 0.38f - launchPose * 4f, right) * chest.rotation;
        if (neck != null) neck.rotation = Quaternion.AngleAxis(-lean * 0.55f, right) * neck.rotation;

        if ((grabber == null || !grabber.AnimActive) && (combat == null || (!combat.IsArmed && !combat.Melee.Active)))
            ApplyUnarmedTraversalArms(root);

        // Lead knee punches up on takeoff and folds into a hurdle, then both legs
        // stream behind the hips for the thrust stroke and ease apart into glide.
        float coil = state == RigState.AirDash ? 1f - Mathf.SmoothStep(0f, 1f, rigLoc.DashProgress / 0.42f) : 0f;
        // Recoil backflip fallback: the whole body pitches a full backward turn about the hips with the knees tucked.
        float flipP = state == RigState.RecoilFlip ? rigLoc.RecoilFlipProgress : 0f;
        RecoilFlipAngle = state == RigState.RecoilFlip ? 360f * Mathf.SmoothStep(0f, 1f, flipP) : 0f;
        flipTuck = Mathf.Lerp(flipTuck, state == RigState.RecoilFlip ? Mathf.Sin(Mathf.Clamp01(flipP) * Mathf.PI) : 0f, blend);
        if (state == RigState.RecoilFlip && hips != null)
            hips.rotation = Quaternion.AngleAxis(-RecoilFlipAngle, right) * hips.rotation;
        // Dodge: a quick forward tumble through the blink, then the body settles into the counter-position.
        float dodgeP = state == RigState.Dodge ? Mathf.Clamp01(rigLoc.DodgeProgress / 0.7f) : 0f;
        DodgeRollAngle = state == RigState.Dodge ? 360f * Mathf.SmoothStep(0f, 1f, dodgeP) : 0f;
        dodgeTuck = Mathf.Lerp(dodgeTuck, state == RigState.Dodge ? Mathf.Sin(dodgeP * Mathf.PI) : 0f, blend);
        if (state == RigState.Dodge && hips != null)
        {
            hips.position -= Vector3.up * (0.22f * dodgeTuck);
            hips.rotation = Quaternion.AngleAxis(DodgeRollAngle, right) * hips.rotation;
        }
        float lift = launchPose * 0.85f + vaultPose + coil + flipTuck + dodgeTuck + fallPose;        float trail = Mathf.Clamp01(glidePose + dashPose) * (1f - coil);
        float weight = Mathf.Clamp01(lift + trail);
        if (weight < 0.001f) return;
        float sweep = Mathf.Clamp01(trail / weight);
        float thrust = dashPose * sweep;
        // Reach down with the leading foot as downward speed builds. Let
        // the trailing legs follow the travel heading through a bank.
        float drift = Mathf.Clamp(motor.MoveDirection.x * 35f + bodyLean.x * .6f, -35f, 35f);
        Vector3 legAxis = Quaternion.AngleAxis(drift * sweep, Vector3.up) * right;
        PoseLeg(leftUpperLeg, leftLowerLeg, leftFoot, legAxis, Mathf.Lerp(68f - 43f * fallPose, -26f, sweep) - 28f * thrust,
            Mathf.Lerp(-36f + 24f * fallPose, -54f, sweep) - 22f * thrust, weight);
        PoseLeg(rightUpperLeg, rightLowerLeg, rightFoot, legAxis, Mathf.Lerp(-12f + 16f * fallPose, -42f, sweep) - 18f * thrust,
            Mathf.Lerp(-76f + 38f * fallPose, -58f, sweep) - 12f * thrust, weight);
    }

    // ---- procedural gait (RigGait) --------------------------------------------------------------------------------
    RigGait gait;
    AudioSource slideAudio;
    static AudioClip slideScrapeClip;

    /// 0..1 how much the procedural gait owns the legs right now.
    public float GaitWeight => gait != null ? gait.Weight : 0f;
    /// 0..1 how deep into the skid pose the body is.
    public float SlidePoseWeight => gait != null ? gait.SlideWeight : 0f;

    void EnsureGait()
    {
        if (gait != null || motor == null || hips == null) return;
        gait = new RigGait();
        gait.Bind(new RigGait.Bones
        {
            root = motor.transform, hips = hips, spine = spine, chest = chest, neck = neck, head = head,
            lUpLeg = leftUpperLeg, lLowLeg = leftLowerLeg, lFoot = leftFoot, lToes = leftToes,
            rUpLeg = rightUpperLeg, rLowLeg = rightLowerLeg, rFoot = rightFoot, rToes = rightToes,
            lUpArm = leftUpper, lLowArm = leftLower, lHand = leftHand,
            rUpArm = rightUpper, rLowArm = rightLower, rHand = rightHand
        });
        gait.FootStrike = (pos, spd) =>
        {
            if (footsteps == null) footsteps = GetComponent<FootstepReceiver>();
            footsteps?.TriggerStep(spd > 9f ? 0.55f : spd > 4.5f ? 0.45f : 0.34f, spd > 2.2f);
        };
        gait.SlideDust = (pos, spd, col) =>
        {
            Vector3 travel = rigLoc != null ? rigLoc.PlanarVelocity : transform.forward;
            var mat = col != null ? BallisticSurface.InferMaterial(col) : BallisticMaterialType.Concrete;
            BallisticVfxPool.SpawnSlideDust(pos, travel, mat, spd);
        };
    }

    void ApplyRigGait(bool firstPerson)
    {
        if (motor == null || rigLoc == null) return;
        EnsureGait();
        if (gait == null) return;
        bool rigOwns = motor.OwnedByRig && rigLoc.isActiveAndEnabled;
        var st = rigLoc.State;
        bool melee = combat != null && combat.Melee.Active;
        bool free = rigOwns && !firstPerson && !dead && (rigLoc.Grounded || rigLoc.GroundDash) && (st == RigState.Jog || st == RigState.Sprint || rigLoc.GroundDash)
                    && !motor.IsCrouching && !motor.InCover && !rigLoc.WeaponRaised && !rigLoc.Charging
                    && !(grabber != null && grabber.AnimActive)
                    && !(melee && motor.PlanarSpeed < 3f);
        bool shield = shieldRig != null && shieldRig.Deploy > 0.05f;
        bool unarmed = combat == null || (!combat.IsArmed && !combat.BladeDrawn);
        gait.Apply(new RigGait.Frame
        {
            dt = Time.deltaTime,
            active = free,
            driveArms = unarmed && !shield && !melee && !(combat != null && combat.Focus != null && combat.Focus.HasTarget && combat.Focus.Held) && !(grabber != null && grabber.AnimActive),
            planarVelocity = rigLoc.PlanarVelocity,
            facingLock = combat != null && combat.Focus != null && combat.Focus.HasTarget && combat.Focus.Held,
            sliding = rigLoc.IsSliding,
            slideProgress = rigLoc.SlideProgress,
            localAcceleration = motor.LocalAcceleration,
            turnRate = motor.RootTurnSpeed,
            maxSpeed = rigLoc.MaxSprintSpeed
        });
        UpdateSlideAudio();
    }

    void UpdateSlideAudio()
    {
        float w = gait != null ? gait.SlideWeight : 0f;
        if (slideAudio == null && w <= 0.01f) return;
        if (slideAudio == null)
        {
            var go = new GameObject("SlideScrape");
            go.transform.SetParent(transform, false);
            slideAudio = go.AddComponent<AudioSource>();
            slideAudio.loop = true; slideAudio.playOnAwake = false;
            slideAudio.spatialBlend = 0.6f; slideAudio.minDistance = 2f; slideAudio.maxDistance = 30f;
            if (slideScrapeClip == null)
            {
                const int rate = 22050;
                var data = new float[rate];
                var rng = new System.Random(5);
                float lp = 0f, lp2 = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    float n = (float)(rng.NextDouble() * 2 - 1);
                    lp = Mathf.Lerp(lp, n, 0.32f); lp2 = Mathf.Lerp(lp2, lp, 0.5f);
                    float am = 0.65f + 0.35f * Mathf.Sin(i / (float)rate * Mathf.PI * 2f * 7f);
                    data[i] = lp2 * am * 1.6f;
                }
                // Make the loop seamless.
                for (int i = 0; i < 800; i++) { float t = i / 800f; data[i] = Mathf.Lerp(data[data.Length - 800 + i], data[i], t); }
                slideScrapeClip = AudioClip.Create("SlideScrape", rate, 1, rate, false);
                slideScrapeClip.SetData(data, 0);
            }
            slideAudio.clip = slideScrapeClip;
        }
        float spd = rigLoc != null ? rigLoc.PlanarSpeed : 0f;
        float vol = w * Mathf.Clamp01(spd / 10f) * 0.5f;
        slideAudio.volume = vol;
        slideAudio.pitch = Mathf.Lerp(0.7f, 1.25f, Mathf.Clamp01(spd / 18f));
        if (vol > 0.01f && !slideAudio.isPlaying) slideAudio.Play();
        else if (vol <= 0.01f && slideAudio.isPlaying) slideAudio.Stop();
    }

    // Reactive arm silhouette during unarmed Rig movement: sweep back on dash/glide,
    // coil on charge, reach on launch/fall, and flare slightly into high-bank turns.
    void ApplyUnarmedTraversalArms(Transform root)
    {
        if (leftUpper == null || rightUpper == null) return;
        Vector3 right = root.right, forward = root.forward, up = root.up;
        float sweepBack = Mathf.Clamp01(dashPose * 1.15f + glidePose * 0.85f + chargePose * 0.72f);
        float flareOut = Mathf.Clamp01(glidePose * 0.55f + fallPose * 0.85f + landingCompression * 0.55f + Mathf.Abs(bodyLean.x) / 36f);
        float reachUp = launchPose * 0.85f;
        float bankAsym = Mathf.Clamp(bodyLean.x / 20f, -1f, 1f);
        float swing = strideTwist * 18f * (1f - sweepBack);

        float pitchL = -sweepBack * 42f + reachUp * 38f - swing;
        float pitchR = -sweepBack * 42f + reachUp * 38f + swing;
        float abductL = flareOut * 26f + Mathf.Max(0f, -bankAsym) * 14f + dashPose * 8f;
        float abductR = flareOut * 26f + Mathf.Max(0f, bankAsym) * 14f + dashPose * 8f;

        Quaternion deltaL = Quaternion.AngleAxis(abductL, forward) * Quaternion.AngleAxis(-pitchL, right);
        Quaternion deltaR = Quaternion.AngleAxis(-abductR, forward) * Quaternion.AngleAxis(-pitchR, right);
        leftUpper.rotation = deltaL * leftUpper.rotation;
        rightUpper.rotation = deltaR * rightUpper.rotation;

        if (leftLower != null && rightLower != null)
        {
            float elbowFold = chargePose * 32f + launchPose * 28f + landingCompression * 24f - dashPose * 18f;
            if (Mathf.Abs(elbowFold) > 0.5f)
            {
                leftLower.rotation = Quaternion.AngleAxis(-elbowFold, right) * leftLower.rotation;
                rightLower.rotation = Quaternion.AngleAxis(-elbowFold, right) * rightLower.rotation;
            }
        }
        if (leftUpper != null && rightUpper != null && Mathf.Abs(bankAsym) > 0.05f && (glidePose > 0.1f || dashPose > 0.1f))
        {
            float yawBank = bankAsym * 10f * Mathf.Max(glidePose, dashPose);
            leftUpper.rotation = Quaternion.AngleAxis(yawBank, up) * leftUpper.rotation;
            rightUpper.rotation = Quaternion.AngleAxis(yawBank, up) * rightUpper.rotation;
        }
    }

    static void PoseLeg(Transform thigh, Transform shin, Transform foot, Vector3 axis, float thighAngle, float shinAngle, float weight)
    {
        if (thigh == null || shin == null || foot == null) return;
        Vector3 upper = Quaternion.AngleAxis(-thighAngle, axis) * Vector3.down;
        Vector3 lower = Quaternion.AngleAxis(-shinAngle, axis) * Vector3.down;
        Quaternion turn = Quaternion.FromToRotation(shin.position - thigh.position, upper);
        thigh.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * thigh.rotation;
        turn = Quaternion.FromToRotation(foot.position - shin.position, lower);
        shin.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * shin.rotation;
    }

    void ApplyGroundedFootIK()
    {
        if (footIkWeight <= 0.01f || motor == null || !motor.Grounded) return;
        // Blend foot IK smoothly: strongest when standing/crouching/leaning/in-cover, lighter at full sprint
        float speedFade = 1f - Mathf.Clamp01((motor.PlanarSpeed - 2.2f) / 1.6f) * 0.65f;
        // While loading the legs, let the knees take the full pelvis drop even at sprint speed.
        float w = Mathf.Lerp(footIkWeight * speedFade, 1f, Mathf.Clamp01(6f * Mathf.Max(chargePose, landingCompression)));
        if (gait != null) w *= 1f - gait.Weight;      // the gait solver already plants the feet
        if (w <= 0.02f) return;

        float dt = Mathf.Max(Time.deltaTime, 0.0005f);
        Transform root = motor.transform;
        Vector3 rootFwd = root.forward;
        Vector3 rootRight = root.right;

        SolveFootGround(leftUpperLeg, leftLowerLeg, leftFoot, ref leftFootOffset, (rootFwd - rootRight * 0.22f).normalized, w, dt);
        SolveFootGround(rightUpperLeg, rightLowerLeg, rightFoot, ref rightFootOffset, (rootFwd + rootRight * 0.22f).normalized, w, dt);
    }

    void SolveFootGround(Transform upperLeg, Transform lowerLeg, Transform foot, ref float smoothedOffset, Vector3 kneePole, float weight, float dt)
    {
        if (upperLeg == null || lowerLeg == null || foot == null) return;
        Transform root = motor != null ? motor.transform : transform.root;
        float ankleHeight = 0.095f;
        float footLocalY = foot.position.y - root.position.y;

        // Shorten the animated stride as the hips descend. At full compression
        // both ankles must be under the body so a trailing knee cannot hit the floor.
        float plant = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.24f, 0.95f, Mathf.Max(chargePose, landingCompression)));
        float side = foot == leftFoot ? -1f : 1f;
        Vector3 brace = root.position + 0.05f * root.forward + side * (0.19f * root.right - 0.10f * root.forward);
        Vector3 targetPos = Vector3.Lerp(foot.position, brace, plant);
        float stanceFactor = Mathf.Max(plant, 1f - Mathf.Clamp01((footLocalY - 0.15f) / 0.14f));
        if (stanceFactor <= 0.01f)
        {
            smoothedOffset = Mathf.Lerp(smoothedOffset, 0f, 1f - Mathf.Exp(-12f * dt));
            return;
        }

        Vector3 rayOrigin = new Vector3(targetPos.x, root.position.y + 0.65f, targetPos.z);
        var hits = casts.Ray(rayOrigin, Vector3.down, 1.15f, ~0);
        float bestDist = float.MaxValue;
        RaycastHit groundHit = default;
        bool found = false;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.root == root.root) continue;
            if (h.normal.y < 0.55f) continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                groundHit = h;
                found = true;
            }
        }
        if (!found) return;

        float targetAnkleY = groundHit.point.y + ankleHeight;
        float rawOffset = Mathf.Clamp(targetAnkleY - foot.position.y, -0.12f, 0.16f) * stanceFactor;
        smoothedOffset = Mathf.Lerp(smoothedOffset, rawOffset, 1f - Mathf.Exp(-18f * dt));

        if (plant == 0f && Mathf.Abs(smoothedOffset) < 0.001f && foot.position.y >= groundHit.point.y + ankleHeight - 0.004f)
            return;

        targetPos.y = Mathf.Lerp(Mathf.Max(targetAnkleY, foot.position.y + smoothedOffset), targetAnkleY, plant);
        Quaternion savedFootRot = foot.rotation;
        Transform toes = foot == leftFoot ? leftToes : rightToes;
        if (plant > 0f && toes != null)
        {
            Vector3 toeDirection = root.forward + 0.16f * side * root.right - 0.32f * Vector3.up;
            Quaternion flat = Quaternion.FromToRotation(toes.position - foot.position, toeDirection);
            savedFootRot = Quaternion.Slerp(Quaternion.identity, flat, plant) * savedFootRot;
        }

        Vector3 a = upperLeg.position;
        Vector3 b = lowerLeg.position;
        Vector3 c = foot.position;
        float l1 = Vector3.Distance(a, b);
        float l2 = Vector3.Distance(b, c);
        if (l1 < 0.01f || l2 < 0.01f) return;

        Vector3 toT = targetPos - a;
        float dist = Mathf.Clamp(toT.magnitude, Mathf.Abs(l1 - l2) + 0.015f, (l1 + l2) * 0.992f);
        Vector3 dir = toT.sqrMagnitude > 0.0001f ? toT.normalized : Vector3.down;

        Vector3 pole = Vector3.ProjectOnPlane(kneePole, dir);
        if (pole.sqrMagnitude < 0.0001f) pole = Vector3.ProjectOnPlane(Vector3.forward, dir);
        pole.Normalize();

        float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
        Vector3 kneeTarget = a + (dir * cosA + pole * sinA) * l1;

        Quaternion uDelta = Quaternion.FromToRotation((b - a).normalized, (kneeTarget - a).normalized);
        upperLeg.rotation = Quaternion.Slerp(upperLeg.rotation, uDelta * upperLeg.rotation, weight);

        Vector3 bNew = lowerLeg.position;
        Vector3 cNew = foot.position;
        Quaternion lDelta = Quaternion.FromToRotation((cNew - bNew).normalized, ((a + dir * dist) - bNew).normalized);
        lowerLeg.rotation = Quaternion.Slerp(lowerLeg.rotation, lDelta * lowerLeg.rotation, weight);

        Quaternion slopeAlign = Quaternion.FromToRotation(Vector3.up, groundHit.normal);
        foot.rotation = Quaternion.Slerp(savedFootRot, slopeAlign * savedFootRot, weight * stanceFactor * 0.65f);
    }

    static void PoseFinger(FingerBoneData[,] hand, int fIdx, float c0, float c1, float c2, float splay0, float w)
    {
        if (w <= 0.01f) return;
        for (int j = 0; j < 3; j++)
        {
            var fd = hand[fIdx, j];
            if (fd.bone == null) continue;
            Quaternion target = fd.restLocalRot
                * Quaternion.AngleAxis(j == 0 ? c0 : j == 1 ? c1 : c2, fd.curlAxisLocal)
                * (j == 0 && Mathf.Abs(splay0) > 0.01f ? Quaternion.AngleAxis(splay0, fd.splayAxisLocal) : Quaternion.identity);
            fd.bone.localRotation = Quaternion.Slerp(fd.bone.localRotation, target, w);
        }
    }

    AnimationClip guard, stride, sprintCycle, bladeReady, brace;
    float gaitClock, readyWeight, runWeight;

    void ApplyCombatPose()
    {
        if (!guard)
        {
            guard = Resources.Load<AnimationClip>("Fighting/Operator/Guard");
            stride = Resources.Load<AnimationClip>("Fighting/Operator/Stride");
            sprintCycle = Resources.Load<AnimationClip>("Fighting/Operator/Sprint");
            bladeReady = Resources.Load<AnimationClip>("Fighting/Operator/BladeReady");
            brace = Resources.Load<AnimationClip>("Fighting/Operator/Brace");
        }
        if (!guard || !hips || !stride || !sprintCycle || !bladeReady) return;
        var strike = combat.Melee;
        bool sword = combat.BladeDrawn;
        float dt = Time.deltaTime;
        float speed = motor.PlanarSpeed;
        bool grounded = motor.Grounded && !motor.InCover && !motor.IsCrouching;
        bool free = grounded && !(rigLoc && rigLoc.IsAbilityState);
        float planted = free ? 1 - Mathf.InverseLerp(.15f, 2.7f, speed) : 0;
        readyWeight = Mathf.MoveTowards(readyWeight, free || sword ? 1 : 0, 8 * dt);
        runWeight = Mathf.MoveTowards(runWeight, Mathf.InverseLerp(4,10,speed), 5 * dt);
        gaitClock = Mathf.Repeat(gaitClock + dt * Mathf.Lerp(1.15f,2.25f,Mathf.InverseLerp(0,12,speed)),1);
        float weight = readyWeight;
        if (strike.Active && !sword) weight *= 1 - strike.GuardWeight;
        if (weight > 0 && !(strike.BladeStrike && strike.Active && strike.GuardWeight >= .999f))
        {
            var idle = sword ? bladeReady : guard;
            ApplyBakedClip(idle, Time.time % idle.length, weight, planted);
            if (!sword)
            {
                float move = Mathf.InverseLerp(.2f, 3, speed) * weight;
                if (move > 0)
                {
                    ApplyBakedClip(stride, gaitClock * stride.length, move, planted);
                    ApplyBakedClip(sprintCycle, gaitClock * sprintCycle.length, move * runWeight, planted);
                    float bank = Mathf.Clamp(-motor.LocalAcceleration.x * .14f, -11, 11);
                    float tilt = Mathf.Clamp(motor.LocalAcceleration.z * .2f,-9,11);
                    spine.rotation = motor.transform.rotation * Quaternion.Euler(tilt*move,0,bank*move)
                        * Quaternion.Inverse(motor.transform.rotation) * spine.rotation;
                }
            }
            for (int i = 0; i < 5; i++)
            {
                PoseFinger(leftFingers,i,42,57,39,0,weight);
                if (!sword) PoseFinger(rightFingers,i,44,61,42,0,weight);
            }
        }
        if (strike.BladeStrike && strike.Active)
            ApplyBakedClip(strike.Clip, strike.SampleTime, strike.GuardWeight, planted);
        else if (!sword) ApplyUnarmedStrike(strike);
    }

    // Shield clip provides the brace. The procedural beat follows actual collision timing.
    RigKineticShield shieldRig;

    void ApplyShieldPose()
    {
        if (shieldRig == null && motor != null) shieldRig = motor.GetComponent<RigKineticShield>();
        float want = shieldRig != null ? shieldRig.Deploy : 0f;
        float w = Mathf.SmoothStep(0f, 1f, want);
        if (w <= 0.01f || leftUpper == null || rightUpper == null || leftHand == null || rightHand == null) return;
        if (brace) ApplyBakedClip(brace, Time.time % brace.length, w, 1 - Mathf.InverseLerp(.15f,1.5f,motor.PlanarSpeed));
        Vector3 f = shieldRig.Facing;
        Vector3 r = Vector3.Cross(Vector3.up, f);
        float beat = shieldRig.ContactBeat;
        Vector3 chest = motor.transform.position + Vector3.up * (1.30f + .08f * beat) + f * (.17f * beat - .055f);
        if (spine) spine.rotation = Quaternion.AngleAxis((9 + beat * 12) * w, r) * spine.rotation;
        r *= .73f + .24f * beat;
        AimArm(rightUpper, rightLower, rightHand, chest + f * 0.50f + r * 0.30f + Vector3.up * 0.10f, w);
        AimArm(leftUpper, leftLower, leftHand, chest + f * 0.50f - r * 0.30f + Vector3.up * 0.10f, w);
    }

    static void AimArm(Transform upper, Transform lower, Transform hand, Vector3 target, float w)
    {
        if (upper == null || lower == null || hand == null) return;
        Vector3 have = (hand.position - upper.position).normalized;
        Vector3 want = (target - upper.position).normalized;
        if (have.sqrMagnitude > 0.001f && want.sqrMagnitude > 0.001f)
            upper.rotation = Quaternion.Slerp(upper.rotation, Quaternion.FromToRotation(have, want) * upper.rotation, w);
        have = (hand.position - lower.position).normalized;
        want = (target - lower.position).normalized;
        if (have.sqrMagnitude > 0.001f && want.sqrMagnitude > 0.001f)
            lower.rotation = Quaternion.Slerp(lower.rotation, Quaternion.FromToRotation(have, want) * lower.rotation, w);
    }

    public Vector3 StrikePoint
    {
        get
        {
            if (rightHand == null || leftHand == null) return transform.position + Vector3.up * 1.3f + transform.forward * 0.65f;
            var style = combat.Melee.Style;
            if (style != RigDashStyle.None)
            {
                Vector3 hd = combat.Melee.Heading;
                if (style == RigDashStyle.Slam && !combat.IsArmed) return (rightHand.position + leftHand.position) * .5f + Vector3.down * .09f;
                switch (combat.Melee.Limb)
                {
                    case StrikeLimb.RightLeg: if (rightFoot != null) return rightFoot.position + hd * .14f + Vector3.up * .04f; break;
                    case StrikeLimb.LeftLeg:
                        if (style == RigDashStyle.Knee && leftLowerLeg != null) return leftLowerLeg.position + hd * .16f;
                        if (leftFoot != null) return leftFoot.position + hd * .14f + Vector3.up * .04f;
                        break;
                    case StrikeLimb.LeftArm: return leftHand.position + hd * .085f;
                    default:
                        if (style == RigDashStyle.Elbow && rightLower != null) return rightLower.position + hd * .14f;
                        break;
                }
                return rightHand.position + hd * .085f;
            }
            Vector3 wrist = combat.Melee.Heavy ? (leftHand.position + rightHand.position) * 0.5f
                : combat.Melee.Right ? rightHand.position : leftHand.position;
            Vector3 axis = combat.Melee.Heavy ? Vector3.down : transform.forward;
            return wrist + axis * 0.085f;
        }
    }

    Transform[] strikeBones;
    Transform[] clipBones;
    GameObject clipRoot;
    float plantedWeight;
    int plantedFrame = -1;

    void EnsureClipSampler()
    {
        if (strikeBones != null && clipRoot && clipBones != null) return;
        strikeBones = new[] {
            hips, leftUpperLeg, leftLowerLeg, leftFoot, leftToes, rightUpperLeg, rightLowerLeg, rightFoot, rightToes,
            spine, chest, upperChest, neck, head, leftShoulder, leftUpper, leftLower, leftHand,
            rightShoulder, rightUpper, rightLower, rightHand
        };
        // Sample generic transform curves outside the humanoid Animator.
        // This hierarchy contains only the animated bones, no duplicate mesh.
        clipRoot = new GameObject("Clip sampler");
        clipRoot.transform.SetParent(motor.transform, false);
        var samples = new Dictionary<Transform, Transform> { [anim.transform] = clipRoot.transform };
        Transform Copy(Transform bone)
        {
            if (!bone) return null;
            if (samples.TryGetValue(bone, out var cached)) return cached;
            var node = new GameObject(bone.name).transform;
            node.SetParent(Copy(bone.parent), false);
            node.localPosition = bone.localPosition;
            node.localRotation = bone.localRotation;
            samples.Add(bone, node);
            return node;
        }
        clipBones = System.Array.ConvertAll(strikeBones, Copy);
    }

    void ApplyBakedClip(AnimationClip clip, float sampleTime, float weight, float planted)
    {
        EnsureClipSampler();
        if (weight <= .001f) return;
        if (plantedFrame != Time.frameCount)
        {
            plantedWeight = Mathf.MoveTowards(plantedWeight, planted, Time.deltaTime * 16f);
            plantedFrame = Time.frameCount;
        }
        clip.SampleAnimation(clipRoot, sampleTime);
        hips.localPosition = Vector3.Lerp(hips.localPosition, clipBones[0].localPosition, weight * plantedWeight);
        for (int i = 0; i < strikeBones.Length; ++i)
        {
            var bone = strikeBones[i];
            if (!bone) continue;
            var rotation = clipBones[i].localRotation;
            // Keep the authored shoulder/torso orientation when the run cycle owns the pelvis.
            if (bone == spine)
                rotation = Quaternion.Inverse(hips.localRotation) * clipBones[0].localRotation * rotation;
            const int lowerBodyBoneCount = 9; // pelvis, then thigh through toes on each side
            float mask = i < lowerBodyBoneCount ? plantedWeight : 1f;
            bone.localRotation = Quaternion.Slerp(bone.localRotation, rotation, weight * mask);
        }
    }

    // ---- dash strikes ---------------------------------------------------------------------------------------------
    // Boxing-form punch, roundhouse kick, rising uppercut and overhead slam, all thrown out of a dash. Legs keep
    // running underneath (RigGait). The off hand guards the chin, or keeps hold of the weapon (SolveWeaponAndArms).
    static float Sm(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    // One dash strike, authored as limb directions in the fighter's local frame (x = right, y = up, z = toward the
    // target) for a right-side limb; left-side strikes are mirrored. Torso angles are degrees: yaw + turns the right
    // shoulder back, lean + folds forward.
    struct StrikePose
    {
        public float yawCock, yawHit, yawFollow, leanCock, leanHit, roll, dip, spin, lift;
        public Vector3 cockU, cockL, hitU, hitL;
        public bool bothArms;
    }

    static StrikePose PoseFor(RigDashStyle style)
    {
        var p = new StrikePose();
        switch (style)
        {
            case RigDashStyle.Kick:   // roundhouse
                p.yawCock = -10; p.yawHit = 16; p.yawFollow = 8; p.leanCock = -8; p.leanHit = -16;
                p.cockU = new Vector3(.1f, .75f, .55f); p.cockL = new Vector3(0, -.95f, -.25f);
                p.hitU = new Vector3(.28f, .30f, .93f); p.hitL = new Vector3(.32f, .16f, .97f);
                break;
            case RigDashStyle.Uppercut:
                p.yawCock = -22; p.yawHit = 38; p.yawFollow = 22; p.leanCock = 22; p.leanHit = 2; p.roll = 14; p.dip = .16f;
                p.cockU = new Vector3(.3f, -.9f, -.2f); p.cockL = new Vector3(0, -.5f, .6f);
                p.hitU = new Vector3(.05f, .55f, .55f); p.hitL = new Vector3(0, .92f, .3f);
                break;
            case RigDashStyle.Slam:
                p.yawCock = 0; p.yawHit = 10; p.yawFollow = 6; p.leanCock = -12; p.leanHit = 32; p.bothArms = true;
                p.cockU = new Vector3(.2f, .8f, -.2f); p.cockL = new Vector3(0, .9f, .2f);
                p.hitU = new Vector3(0, -.65f, .7f); p.hitL = new Vector3(0, -.8f, .6f);
                break;
            case RigDashStyle.Jab:    // quick lead-hand snap (left arm)
                p.yawCock = 4; p.yawHit = -14; p.yawFollow = -8; p.leanCock = 4; p.leanHit = 12;
                p.cockU = new Vector3(.25f, -.75f, .25f); p.cockL = new Vector3(-.15f, .75f, .55f);
                p.hitU = new Vector3(.04f, .12f, 1f); p.hitL = new Vector3(.03f, .06f, 1f);
                break;
            case RigDashStyle.Hook:   // looping lead hook (left arm), elbow high
                p.yawCock = 30; p.yawHit = -42; p.yawFollow = -22; p.leanCock = 6; p.leanHit = 10; p.dip = .1f;
                p.cockU = new Vector3(.95f, .0f, -.3f); p.cockL = new Vector3(.2f, .05f, .95f);
                p.hitU = new Vector3(.55f, .02f, .82f); p.hitL = new Vector3(-.8f, .06f, .55f);
                break;
            case RigDashStyle.Elbow:  // rear elbow smash
                p.yawCock = 30; p.yawHit = -32; p.yawFollow = -16; p.leanCock = 8; p.leanHit = 18; p.dip = .08f;
                p.cockU = new Vector3(.75f, -.1f, -.65f); p.cockL = new Vector3(-.45f, .35f, .8f);
                p.hitU = new Vector3(.45f, -.02f, .88f); p.hitL = new Vector3(-.9f, .22f, -.25f);
                break;
            case RigDashStyle.Knee:   // driving knee (left leg)
                p.yawCock = 6; p.yawHit = -6; p.yawFollow = -3; p.leanCock = -6; p.leanHit = 14; p.lift = .06f;
                p.cockU = new Vector3(0, -.95f, -.3f); p.cockL = new Vector3(0, -.9f, -.4f);
                p.hitU = new Vector3(0f, .22f, .97f); p.hitL = new Vector3(0, -.95f, .15f);
                break;
            case RigDashStyle.FrontKick:   // pushing teep (right leg)
                p.yawCock = 4; p.yawHit = 8; p.yawFollow = 4; p.leanCock = 4; p.leanHit = -16;
                p.cockU = new Vector3(.05f, .78f, .6f); p.cockL = new Vector3(0, -.92f, -.2f);
                p.hitU = new Vector3(.04f, .46f, .88f); p.hitL = new Vector3(.03f, .42f, .9f);
                break;
            case RigDashStyle.SpinKick:    // full spin into a high roundhouse
                p.yawCock = 20; p.yawHit = 14; p.yawFollow = 8; p.leanCock = 6; p.leanHit = -10; p.spin = 360f;
                p.cockU = new Vector3(.2f, .4f, .3f); p.cockL = new Vector3(.1f, -.8f, 0f);
                p.hitU = new Vector3(.2f, .45f, .87f); p.hitL = new Vector3(.2f, .3f, .93f);
                break;
            case RigDashStyle.AxeKick:     // leg swung high then dropped heel-first
                p.yawCock = 0; p.yawHit = 4; p.yawFollow = 2; p.leanCock = -18; p.leanHit = 20;
                p.cockU = new Vector3(.05f, .96f, .25f); p.cockL = new Vector3(0f, .98f, .15f);
                p.hitU = new Vector3(.04f, -.2f, .98f); p.hitL = new Vector3(.03f, -.85f, .52f);
                break;
            case RigDashStyle.Sweep:       // low leg sweep from a crouch (left leg)
                p.yawCock = 14; p.yawHit = -14; p.yawFollow = -8; p.leanCock = 6; p.leanHit = 26; p.dip = .32f;
                p.cockU = new Vector3(.2f, -.75f, -.5f); p.cockL = new Vector3(.1f, -.85f, -.3f);
                p.hitU = new Vector3(.5f, -.5f, .72f); p.hitL = new Vector3(.62f, -.45f, .64f);
                break;
            default: // Punch: boxing-form right haymaker
                p.yawCock = -36; p.yawHit = 40; p.yawFollow = 24; p.leanCock = 6; p.leanHit = 22;
                p.cockU = new Vector3(.45f, -.75f, -.5f); p.cockL = new Vector3(.15f, .8f, .35f);
                p.hitU = new Vector3(-.12f, .16f, 1f); p.hitL = new Vector3(-.16f, .08f, 1f);
                break;
        }
        return p;
    }

    bool LimbBones(StrikeLimb limb, out Transform a, out Transform b, out Transform c)
    {
        switch (limb)
        {
            case StrikeLimb.LeftArm: a = leftUpper; b = leftLower; c = leftHand; break;
            case StrikeLimb.RightLeg: a = rightUpperLeg; b = rightLowerLeg; c = rightFoot; break;
            case StrikeLimb.LeftLeg: a = leftUpperLeg; b = leftLowerLeg; c = leftFoot; break;
            default: a = rightUpper; b = rightLower; c = rightHand; break;
        }
        return a != null && b != null && c != null;
    }

    void ApplySprintPunch(bool firstPerson)
    {
        if (firstPerson || combat == null || motor == null || spine == null) return;
        var strike = combat.Melee;
        var style = strike.Style;
        if (style == RigDashStyle.None || !strike.Active) return;
        float w = strike.GuardWeight;
        if (w <= 0.001f || rightUpper == null || rightLower == null || rightHand == null) return;

        float t = strike.SampleTime, c = Mathf.Max(.08f, strike.Contact), len = strike.Clip.length;
        float cockEnd = c * .45f;
        float cock = Sm(t / cockEnd);
        float drive = Mathf.Pow(Sm((t - cockEnd) / (c - cockEnd)), .8f);
        float follow = Sm((t - c) / .10f);
        float recover = Sm((t - (c + .14f)) / Mathf.Max(.08f, len - c - .14f));
        float arm = drive * (1f - recover);

        Vector3 H = strike.Heading.sqrMagnitude > .01f ? strike.Heading : motor.transform.forward;
        H.y = 0f; H.Normalize();
        Vector3 R = Vector3.Cross(Vector3.up, H);
        Vector3 U = Vector3.up;

        var pose = PoseFor(style);
        var limb = strike.Limb;
        bool left = limb == StrikeLimb.LeftArm || limb == StrikeLimb.LeftLeg;
        bool legStrike = limb == StrikeLimb.RightLeg || limb == StrikeLimb.LeftLeg;
        float mir = left ? -1f : 1f;
        Vector3 W(Vector3 v, float side = 1f) => (R * (v.x * side) + U * v.y + H * v.z).normalized;

        float yaw = t < cockEnd ? Mathf.Lerp(0f, pose.yawCock, cock) : Mathf.Lerp(pose.yawCock, pose.yawHit, drive);
        yaw = Mathf.Lerp(yaw, pose.yawFollow, follow) * (1f - recover);
        float lean = (pose.leanCock * cock + (pose.leanHit - pose.leanCock) * drive) * (1f - recover * .8f);

        // Torso first, so the shoulders carry the arm along.
        Quaternion twist = Quaternion.AngleAxis(yaw * w, Vector3.up) * Quaternion.AngleAxis(lean * w, R)
            * Quaternion.AngleAxis(pose.roll * cock * (1f - drive) * w, H);
        spine.rotation = Quaternion.Slerp(Quaternion.identity, twist, chest != null ? .45f : 1f) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, twist, .55f) * chest.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(-yaw * .55f * w, Vector3.up) * head.rotation;
        if (hips != null)
        {
            if (pose.dip > 0f) hips.position -= Vector3.up * (pose.dip * Mathf.Max(cock * (1f - drive), Sm((t - c) / .06f) * (1f - recover)) * w);
            if (pose.lift > 0f) hips.position += Vector3.up * (pose.lift * arm * w);
            if (pose.spin > 0f)
            {
                // The whole body corkscrews: a full turn that ends facing the target again.
                float turn = Sm((t - cockEnd * .5f) / Mathf.Max(.1f, c + .12f - cockEnd * .5f));
                hips.rotation = Quaternion.AngleAxis(pose.spin * turn * w, Vector3.up) * hips.rotation;
            }
        }

        bool armed = combat.IsArmed;
        if (LimbBones(limb, out var ua, out var la, out var ha))
        {
            Vector3 nowU = (la.position - ua.position).normalized;
            Vector3 nowL = (ha.position - la.position).normalized;
            Vector3 dU = Vector3.Slerp(Vector3.Slerp(nowU, W(pose.cockU, mir), cock), W(pose.hitU, mir), arm);
            Vector3 dL = Vector3.Slerp(Vector3.Slerp(nowL, W(pose.cockL, mir), cock), W(pose.hitL, mir), arm);
            RigGait.PoseChain(ua, la, ha, dU, dL, w);
        }

        // Guards: the arm that is not striking stays up at the chin (or holds the weapon).
        Vector3 guardU(float side) => (R * (.25f * side) - U * .85f + H * (.3f - .25f * arm)).normalized;
        Vector3 guardL(float side) => (H * .5f + U * .75f + R * (.1f * side)).normalized;
        if (pose.bothArms)
        {
            if (!armed && leftUpper != null && leftLower != null && leftHand != null)
                RigGait.PoseChain(leftUpper, leftLower, leftHand,
                    Vector3.Slerp(W(pose.cockU, -1f), W(pose.hitU, -1f), arm), Vector3.Slerp(W(pose.cockL, -1f), W(pose.hitL, -1f), arm), w);
        }
        else
        {
            bool rightGuards = limb != StrikeLimb.RightArm;
            bool leftGuards = limb != StrikeLimb.LeftArm && !armed;
            if (rightGuards && rightUpper != null) RigGait.PoseChain(rightUpper, rightLower, rightHand, guardU(1f), guardL(1f), w);
            if (leftGuards && leftUpper != null && leftLower != null && leftHand != null)
                RigGait.PoseChain(leftUpper, leftLower, leftHand, guardU(-1f), guardL(-1f), w);
        }
        if (!armed)
        {
            for (int i = 0; i < 5; i++) PoseFinger(leftFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w);
            for (int i = 0; i < 5; i++) PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w);
        }
        else
            for (int i = 0; i < 5; i++) PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w);
    }

    // Clash: both fighters are thrown back, arms flung wide, torso reeling, for a beat.
    void ApplyClashRecoil(bool firstPerson)
    {
        if (firstPerson || combat == null || motor == null || spine == null) return;
        float r = combat.Melee.ClashRecoil;
        if (r <= 0.01f || combat.Melee.Active) return;
        Vector3 H = Vector3.ProjectOnPlane(motor.transform.forward, Vector3.up).normalized;
        Vector3 R = Vector3.Cross(Vector3.up, H);
        float k = r * r;
        Quaternion back = Quaternion.AngleAxis(-24f * k, R);
        spine.rotation = Quaternion.Slerp(Quaternion.identity, back, .45f) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, back, .55f) * chest.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(10f * k, R) * head.rotation;
        if (rightUpper != null && rightLower != null && rightHand != null)
            RigGait.PoseChain(rightUpper, rightLower, rightHand, (R * .8f - Vector3.up * .5f - H * .3f).normalized,
                (R * .7f - Vector3.up * .4f - H * .5f).normalized, k * .85f);
        if (!combat.IsArmed && leftUpper != null && leftLower != null && leftHand != null)
            RigGait.PoseChain(leftUpper, leftLower, leftHand, (-R * .8f - Vector3.up * .5f - H * .3f).normalized,
                (-R * .7f - Vector3.up * .4f - H * .5f).normalized, k * .85f);
    }

    // ---- locked-on fighting stance --------------------------------------------------------------------------------
    float stanceWeight, stanceSide, stanceLean, stanceHipYaw;

    // While locked on and unarmed: a bladed boxer's stance with the hands up, hips that follow the travel direction while the
    // chest stays squared to the target, and a lean into the strafe so circling reads as footwork rather than skating.
    void ApplyFightStance(bool firstPerson)
    {
        if (combat == null || motor == null || rigLoc == null || spine == null || hips == null) return;
        bool locked = combat.Focus != null && combat.Focus.HasTarget && combat.Focus.Held;
        bool want = locked && !firstPerson && !dead && rigLoc.Grounded && !combat.IsArmed && !combat.BladeDrawn
            && !combat.Melee.Active && !combat.Melee.Dueling && !rigLoc.IsSliding && !rigLoc.GroundDash && !motor.IsCrouching
            && !motor.InCover && (rigLoc.State == RigState.Jog || rigLoc.State == RigState.Sprint)
            && !(shieldRig != null && shieldRig.Deploy > .05f) && !(grabber != null && grabber.AnimActive);
        float dt = Mathf.Max(Time.deltaTime, .0005f);
        stanceWeight = Mathf.MoveTowards(stanceWeight, want ? 1f : 0f, dt * (want ? 5f : 7f));
        if (stanceWeight <= .002f) { stanceSide = stanceLean = stanceHipYaw = 0f; return; }
        float w = Sm(stanceWeight);

        Vector3 F = Vector3.ProjectOnPlane(motor.transform.forward, Vector3.up).normalized;
        Vector3 R = Vector3.Cross(Vector3.up, F);
        Vector3 vel = rigLoc.PlanarVelocity;
        float speed = vel.magnitude;
        float lf = speed > .3f ? Vector3.Dot(vel, F) : 0f;          // m/s toward the target (+) or away (-)
        float ls = speed > .3f ? Vector3.Dot(vel, R) : 0f;          // m/s to the fighter's right (+)
        float k = 1f - Mathf.Exp(-9f * dt);
        stanceSide = Mathf.Lerp(stanceSide, Mathf.Clamp(ls / 6f, -1f, 1f), k);
        stanceLean = Mathf.Lerp(stanceLean, Mathf.Clamp(lf / 6f, -1f, 1f), k);
        float travelYaw = speed > .6f ? Mathf.Clamp(Vector3.SignedAngle(F, vel.normalized, Vector3.up), -90f, 90f) : 0f;
        stanceHipYaw = Mathf.Lerp(stanceHipYaw, travelYaw * .3f, k);

        // Bladed stance: lead (left) shoulder toward the target, with a light bounce when standing and a dip while circling.
        float bounce = Mathf.Sin(Time.time * 6.2f) * .014f * (1f - Mathf.Clamp01(speed / 2f));
        hips.position += Vector3.up * ((bounce - .035f) * w);
        Quaternion hipTurn = Quaternion.AngleAxis((stanceHipYaw + 8f) * w, Vector3.up);
        hips.rotation = hipTurn * hips.rotation;
        // Chest and head stay square to the target regardless of the hips.
        float counter = -(stanceHipYaw + 8f) * w;
        Quaternion chestTurn = Quaternion.AngleAxis(counter * .55f + 14f * w, Vector3.up)
            * Quaternion.AngleAxis((stanceLean * 6f + 3f) * w, R) * Quaternion.AngleAxis(-stanceSide * 7f * w, F);
        spine.rotation = Quaternion.Slerp(Quaternion.identity, chestTurn, .5f) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, chestTurn, .6f) * chest.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(-(14f * w + counter * .55f) * .8f, Vector3.up) * head.rotation;

        // Guard: rear fist at the chin, lead hand out a little, elbows tucked.
        Vector3 U = Vector3.up;
        if (rightUpper != null && rightLower != null && rightHand != null)
            RigGait.PoseChain(rightUpper, rightLower, rightHand, (R * .22f - U * .85f + F * .28f).normalized, (F * .5f + U * .8f - R * .05f).normalized, w * .92f);
        if (leftUpper != null && leftLower != null && leftHand != null)
            RigGait.PoseChain(leftUpper, leftLower, leftHand, (-R * .25f - U * .8f + F * .42f).normalized, (F * .75f + U * .6f + R * .12f).normalized, w * .92f);
        for (int i = 0; i < 5; i++)
        {
            PoseFinger(leftFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w);
            PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w);
        }
    }

    // Clash bout defence: high guard, outward parry or low block, rocking back as each blow lands.
    void ApplyBlock(bool firstPerson)
    {
        if (firstPerson || combat == null || motor == null || spine == null) return;
        var m = combat.Melee;
        float bw = m.BlockWeight;
        if (bw <= .01f) return;
        float jolt = m.BlockJolt * bw;
        Vector3 H = m.Heading.sqrMagnitude > .01f ? m.Heading : motor.transform.forward;
        H.y = 0f; H.Normalize();
        Vector3 R = Vector3.Cross(Vector3.up, H);
        Vector3 U = Vector3.up;
        int kind = m.BlockKind;
        Quaternion q = Quaternion.AngleAxis(-(7f * bw + 15f * jolt), R) * Quaternion.AngleAxis((kind == 1 ? 18f : 6f) * bw, Vector3.up);
        if (kind == 2) q = Quaternion.AngleAxis(10f * bw - 8f * jolt, R) * q;
        spine.rotation = Quaternion.Slerp(Quaternion.identity, q, .45f) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, q, .55f) * chest.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(-4f * bw, R) * head.rotation;
        if (hips != null) hips.position -= U * (.07f * bw + .06f * jolt + (kind == 2 ? .1f * bw : 0f));
        if (combat.BladeDrawn) return;   // the blade hand is held by the weapon solve

        Vector3 W(float x, float y, float z) => (R * x + U * y + H * (z - .45f * jolt)).normalized;
        float w = bw;
        Vector3 ru, rl, lu, ll;
        switch (kind)
        {
            case 1:   // parry: lead hand sweeps the blow wide, the other hand covers
                ru = W(.85f, -.25f, .45f); rl = W(.55f, .15f, .8f);
                lu = W(-.3f, -.7f, .45f);  ll = W(.1f, .85f, .5f);
                break;
            case 2:   // low block: forearms crossed down in front of the stomach
                ru = W(.15f, -.85f, .45f); rl = W(-.45f, -.4f, .8f);
                lu = W(-.15f, -.85f, .45f); ll = W(.45f, -.4f, .8f);
                break;
            default:  // high guard: forearms up in front of the face
                ru = W(.3f, -.5f, .75f); rl = W(-.2f, .95f, .25f);
                lu = W(-.3f, -.5f, .75f); ll = W(.2f, .95f, .25f);
                break;
        }
        if (rightUpper != null && rightLower != null && rightHand != null) RigGait.PoseChain(rightUpper, rightLower, rightHand, ru, rl, w);
        if (!combat.IsArmed && leftUpper != null && leftLower != null && leftHand != null) RigGait.PoseChain(leftUpper, leftLower, leftHand, lu, ll, w);
        if (!combat.IsArmed)
            for (int i = 0; i < 5; i++) { PoseFinger(leftFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w); PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, w); }
    }

    // Dash in any direction: the whole body leans into it, peaking mid-burst.
    void ApplyDashLean(bool firstPerson)
    {
        if (firstPerson || rigLoc == null || spine == null || !rigLoc.GroundDash || combat != null && combat.Melee.Active) return;
        Vector3 dir = rigLoc.DashDirection;
        if (dir.sqrMagnitude < .01f) return;
        float amount = Mathf.Sin(Mathf.PI * rigLoc.DashProgress);
        Quaternion lean = Quaternion.AngleAxis(20f * amount, Vector3.Cross(Vector3.up, dir.normalized));
        spine.rotation = Quaternion.Slerp(Quaternion.identity, lean, .5f) * spine.rotation;
        if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, lean, .5f) * chest.rotation;
    }

    void ApplyUnarmedStrike(RigMelee strike)
    {
        float weight = strike.GuardWeight;
        if (weight <= 0f || hips == null || motor == null || strike.Clip == null) return;
        if (strike.SprintPunch) return;   // posed procedurally in ApplySprintPunch

        // Preserve traversal underneath the clip. Strides and flight keep their
        // lower body, while a planted attack takes the full pelvis and footwork.
        float planted = motor.Grounded && !motor.IsCrouching && !motor.InCover && !(rigLoc != null && rigLoc.Charging)
            ? 1f - Mathf.InverseLerp(.4f, 3f, motor.PlanarSpeed) : 0f;
        ApplyBakedClip(strike.Clip, strike.SampleTime, weight, planted);

        for (int i = 0; i < 5; i++)
        {
            PoseFinger(leftFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, weight);
            PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, weight);
        }
    }

    void ApplyHeavyObjectAnimation(CarGrabber grab)
    {
        float weight = grab.PoseWeight;
        if (weight <= 0f || hips == null || motor == null || grab.CurrentClip == null) return;

        // Full-body squat/heave/lunge when grounded and slow; running/jumping with a vehicle
        // keeps locomotion legs underneath the overhead heavy carry.
        bool grounded = motor.Grounded && !motor.IsCrouching && !motor.InCover && !(rigLoc != null && rigLoc.Charging);
        float planted = grounded
            ? (grab.FullBodyLock
                ? 1f - Mathf.InverseLerp(0.8f, 4.5f, motor.PlanarSpeed)
                : 1f - Mathf.InverseLerp(0.35f, 2.2f, motor.PlanarSpeed))
            : 0f;
        ApplyBakedClip(grab.CurrentClip, grab.SampleTime, weight, planted);

        // Lock metacarpals and open hands into a wide load-bearing grip against the object underside.
        for (int i = 0; i < metacarpalLocks.Count; i++)
        {
            var ml = metacarpalLocks[i];
            if (ml.bone != null) ml.bone.localRotation = ml.restLocalRot;
        }
        float grip = grab.CurrentPhase == CarGrabber.Phase.PickingUp ? 1.1f : 0.60f;
        for (int i = 0; i < 5; i++)
        {
            float splay = i == 0 ? -20f : (i - 2) * 6f;
            float c0 = (i == 0 ? 14f : 16f) * grip;
            float c1 = (i == 0 ? 14f : 24f) * grip;
            float c2 = (i == 0 ? 10f : 18f) * grip;
            PoseFinger(leftFingers, i, c0, c1, c2, -splay, weight);
            PoseFinger(rightFingers, i, c0, c1, c2, splay, weight);
        }
    }

    void SolveWeaponAndArms(bool firstPerson, Camera cam)
    {
        var spec = combat.Current;
        var weapon = combat.HeldTransform;
        if (rightHand == null || weapon == null) return;

        float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.025f);

        Quaternion animFrame = rightHand.rotation * activeHandMountFix;
        Vector3 animGripWorld = rightHand.position + animFrame * spec.gripInHand;
        Vector3 animWeaponPos = animGripWorld - animFrame * spec.gripCanonical;
        Quaternion animWeaponRot = animFrame * Quaternion.Euler(spec.mountEuler);

        if (ikWeight <= 0.001f || cam == null)
        {
            weapon.SetPositionAndRotation(animWeaponPos, animWeaponRot);
            ApplyReloadGrip(animFrame, spec.oneHanded);
            return;
        }

        // Smooth rotational weapon inertia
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
        float bobY = Mathf.Abs(Mathf.Sin(gaitPhase)) * bobAmp * -1.1f + landDisp * 0.32f;

        float lean = motor != null ? motor.LeanAmount : 0f;
        float wallProx = motor != null ? motor.WallProximity : 0f;
        float tAim = aim * aim * (3f - 2f * aim);

        Vector3 worldAimPoint = motor && motor.Rival ? motor.Rival.AimPoint : combat.Focus && combat.Focus.HasTarget ? combat.Focus.TargetAimPoint : ots != null
            ? ots.GetWorldAimPoint(combat.Current.maxRange, combat.hitMask)
            : cam.transform.position + cam.transform.forward * 60f;

        Vector3 weaponRootPos;
        Quaternion canonRot;

        if (firstPerson)
        {
            Vector3 camPos = cam.transform.position;
            Quaternion camRot = cam.transform.rotation;
            Vector3 camFwd = camRot * Vector3.forward;

            // 1P ADS: Sight anchor locked dead-center on camera ray with authentic CQB lean cant
            float cantAds = -lean * 11.0f;
            Quaternion rotAds = camRot * Quaternion.Euler(-recoilPitch * recoil + swayPitch * 0.30f, swayYaw * 0.30f, cantAds);
            Vector3 sightWorldAds = camPos + camRot * new Vector3(bobX * 0.2f, bobY * 0.2f, spec.eyeRelief1P - recoilBack * recoil - wallProx * 0.035f);
            Vector3 posAds = sightWorldAds - rotAds * spec.sightCanonical;

            // 1P Tactical Ready
            Vector3 hipLocal = spec.hipOffset1P + new Vector3(
                bobX - Mathf.Max(0f, -lean) * 0.025f,
                bobY,
                -recoilBack * recoil * 1.2f - wallProx * 0.065f);
            Vector3 sprintLocal = new Vector3(0.055f, -0.175f, 0.225f);
            Vector3 readyPivot = camPos + camRot * Vector3.Lerp(hipLocal, sprintLocal, sprintBlend);

            Vector3 rawDir = worldAimPoint - readyPivot;
            rawDir = rawDir.sqrMagnitude > 0.01f ? rawDir.normalized : camFwd;
            Vector3 clampedDir = Vector3.RotateTowards(camFwd, rawDir, 6f * Mathf.Deg2Rad, 0f);
            Vector3 cantedUp = camRot * Quaternion.Euler(0f, 0f, -lean * 13f) * Vector3.up;

            Quaternion rotReady = Quaternion.LookRotation(clampedDir, cantedUp)
                                * Quaternion.Euler(1.5f - recoilPitch * recoil + swayPitch, swayYaw, 0f);
            Quaternion rotSprint = camRot * Quaternion.Euler(14f + bobY * 260f, -26f + bobX * 240f, 12f);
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
            float rootYaw = motor != null ? motor.transform.eulerAngles.y : transform.root.eulerAngles.y;
            if (combat.Focus && combat.Focus.HasTarget)
                aimYaw = rootYaw + Mathf.Clamp(Mathf.DeltaAngle(rootYaw, aimYaw), -56, 56);

            // During free Rig traversal (not aiming/firing), let the lowered weapon follow the body's
            // travel heading, bank, stride pump, and traversal lean instead of locking to the camera yaw.
            float freeTravel = (motor != null && motor.OwnedByRig) ? (1f - firingPose) * (1f - coverTuckBlend) : 0f;
            float travelPose = Mathf.Clamp01(sprintBlend + dashPose + glidePose + chargePose + vaultPose + (rigLoc != null && rigLoc.OnWall ? 1f : 0f));
            float carryFollow = smoothTravelFace * Mathf.Max(travelPose, combatReadyTimer <= 0.01f ? 0.85f : 0f);
            float carryYaw = Mathf.LerpAngle(aimYaw, rootYaw, carryFollow);
            float carryRoll = -lean * 15f - bodyLean.x * 0.65f * freeTravel;
            float carryPitch = (bodyLean.y * 0.55f + chargePose * 14f + dashPose * 22f + glidePose * 10f + landingCompression * 12f) * freeTravel;

            // When leaning left, pull lateral weapon pocket slightly inward so left-corner sightline clears cleanly
            float leanInwardX = lean < 0f ? lean * 0.045f : lean * 0.015f;
            Quaternion flatYaw = Quaternion.Euler(0f, aimYaw, -lean * 15f);
            Quaternion lookBasis = Quaternion.Euler(aimPitch, aimYaw, -lean * 13.5f);
            Quaternion carryBasis = Quaternion.Euler(carryPitch * 0.45f, carryYaw, carryRoll);
            Vector3 lookFwd = lookBasis * Vector3.forward;
            float maxParallaxRad = max3PParallaxDegrees * Mathf.Deg2Rad;

            // 3P ADS: Cheek-weld sight line clamped cleanly within 4 deg of lookFwd
            Vector3 sightAnchorAds = chestRef.position
                                   + flatYaw * new Vector3(spec.adsOffset3P.x + leanInwardX, spec.adsOffset3P.y, 0f)
                                   + lookBasis * new Vector3(0f, 0f, spec.adsOffset3P.z - recoilBack * recoil - wallProx * 0.045f);
            Vector3 rawDirAds = worldAimPoint - sightAnchorAds;
            rawDirAds = rawDirAds.sqrMagnitude > 0.01f ? rawDirAds.normalized : lookFwd;
            Vector3 safeDirAds = Vector3.RotateTowards(lookFwd, rawDirAds, maxParallaxRad, 0f);
            if (combat.Focus && combat.Focus.HasTarget && spec.kind != PlayerWeaponKind.Hitscan)
            {
                float scale = spec.kind == PlayerWeaponKind.Rocket || !rigLoc ? 1f : rigLoc.Upgrades.CombatForceMultiplier;
                var lead = combat.Focus.Preview(sightAnchorAds, spec.projectileSpeed * scale, spec.projectileGravity);
                if (lead.valid) safeDirAds = Vector3.RotateTowards(safeDirAds, lead.direction, .52f, 0);
            }

            Quaternion rotAds3 = Quaternion.LookRotation(safeDirAds, lookBasis * Vector3.up)
                               * Quaternion.Euler(-recoilPitch * recoil, 0f, 0f);
            Vector3 posAds3 = sightAnchorAds - rotAds3 * spec.sightCanonical;

            // 3P Tactical High-Ready / Low-Ready relaxation
            float lowReadyBlend = (combatReadyTimer <= 0.01f && aim < 0.05f) ? 1f : 0f;
            float idleRelaxPitch = lowReadyBlend * (spec.oneHanded ? 9f : 6.5f);
            float pumpZ = strideTwist * 0.032f * freeTravel;
            float pumpY = -landingCompression * 0.055f * freeTravel - Mathf.Abs(strideTwist) * 0.014f * freeTravel;
            Quaternion hipPosBasis = Quaternion.Slerp(flatYaw, carryBasis, carryFollow);
            Quaternion hipLookBasis = Quaternion.Slerp(lookBasis, carryBasis, carryFollow);
            Vector3 gripAnchorHip = chestRef.position
                                  + hipPosBasis * new Vector3(spec.hipOffset3P.x + leanInwardX, spec.hipOffset3P.y - lowReadyBlend * 0.025f + pumpY, 0f)
                                  + hipLookBasis * new Vector3(bobX * 0.65f, bobY * 0.65f, spec.hipOffset3P.z - recoilBack * recoil - wallProx * 0.055f + pumpZ);
            if (spec.oneHanded && rightUpper != null)
            {
                // Hold a pistol out from the firing shoulder with a soft elbow, including on the move.
                float reach = Mathf.Lerp(0.53f, 0.34f, sprintBlend) - wallProx * 0.14f;
                gripAnchorHip = rightUpper.position + hipLookBasis * new Vector3(-0.055f,
                    -0.045f - lowReadyBlend * 0.055f + bobY + pumpY, reach - recoilBack * recoil + pumpZ);
                sightAnchorAds = rightUpper.position + lookBasis * new Vector3(-0.105f, 0.1f,
                    0.62f - wallProx * 0.12f - recoilBack * recoil);
                posAds3 = sightAnchorAds - rotAds3 * spec.sightCanonical;
            }
            Vector3 rawDirHip = worldAimPoint - gripAnchorHip;
            rawDirHip = rawDirHip.sqrMagnitude > 0.01f ? rawDirHip.normalized : lookFwd;
            Vector3 safeDirHip = Vector3.RotateTowards(lookFwd, rawDirHip, maxParallaxRad, 0f);

            Quaternion rotReady3 = Quaternion.LookRotation(safeDirHip, lookBasis * Vector3.up)
                                 * Quaternion.Euler(3.0f + idleRelaxPitch - recoilPitch * recoil + swayPitch * 0.5f, swayYaw * 0.5f, 0f);
            Quaternion rotTravelCarry = carryBasis * Quaternion.Euler(
                14f + carryPitch + bobY * 140f,
                (spec.oneHanded ? -10f : -26f) + strideTwist * 8.5f * freeTravel,
                10f + strideTwist * 5.0f * freeTravel);
            float carryRotBlend = Mathf.Clamp01(Mathf.Max(sprintBlend, freeTravel * Mathf.Max(travelPose * 0.85f, carryFollow * 0.70f)));
            Quaternion rotHip3 = Quaternion.Slerp(rotReady3, rotTravelCarry, carryRotBlend);
            Vector3 posHip3 = gripAnchorHip - rotHip3 * spec.gripCanonical;

            // Cover weapon tuck: keeps barrel parallel to cover wall & close to chest so muzzle never clips through walls
            if (coverTuckBlend > 0.001f && motor != null)
            {
                float cSide = motor.CoverFacingSide;
                Vector3 wallAlong = motor.CoverRight * cSide;
                if (wallAlong.sqrMagnitude < 0.01f) wallAlong = transform.root.right * cSide;
                bool highCov = motor.CurrentCoverHeight == CoverHeight.High && !motor.IsCrouching;
                Vector3 coverDir = (wallAlong * 0.82f + (highCov ? Vector3.up * 0.52f : Vector3.down * 0.25f) + motor.CoverNormal * 0.20f).normalized;
                Quaternion rotCover = Quaternion.LookRotation(coverDir, Vector3.up) * Quaternion.Euler(0f, 0f, -cSide * 18f);
                Vector3 coverGripPos = chestRef.position
                                     + motor.CoverNormal * 0.22f
                                     + wallAlong * 0.10f
                                     + Vector3.up * (highCov ? 0.08f : 0.04f);
                Vector3 posCover = coverGripPos - rotCover * spec.gripCanonical;
                rotHip3 = Quaternion.Slerp(rotHip3, rotCover, coverTuckBlend);
                posHip3 = Vector3.Lerp(posHip3, posCover, coverTuckBlend);
            }

            if (animationDrivenHip && !spec.oneHanded && coverTuckBlend < 0.01f)
            {
                Quaternion hipCanon = Quaternion.Slerp(animFrame, rotTravelCarry, carryRotBlend);
                Vector3 hipWeaponPos = Vector3.Lerp(animWeaponPos, posHip3, carryRotBlend);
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
            var view = motor && motor.Rival ? motor.transform : cam.transform;
            weaponRootPos += view.up * (-weaponSwitchDip * dip) - view.forward * (0.04f * dip);
            canonRot = canonRot * Quaternion.Euler(18f * dip, 0f, 8f * dip);
        }

        // Draw back across the shoulder, then drive the gun into the committed line.
        var strike = combat.Melee;
        if (strike.GunStrike)
        {
            float t = strike.SampleTime;
            float drive = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.10f, strike.Contact, t));
            float weight = Mathf.SmoothStep(0, 1, t / .10f) *
                (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(strike.Contact + .04f, strike.Clip.length, t)));
            Quaternion line = Quaternion.LookRotation(strike.Heading);
            Quaternion thrust = line * Quaternion.Euler(-18 + 22 * drive, 32 - 37 * drive, -28 + 16 * drive);
            Vector3 grip = rightUpper.position + line * Vector3.Lerp(new Vector3(.1f, .05f, .20f),
                new Vector3(-.12f, -.08f, spec.oneHanded ? .62f : .48f), drive);
            weaponRootPos = Vector3.Lerp(weaponRootPos, grip - thrust * spec.gripCanonical, weight);
            canonRot = Quaternion.Slerp(canonRot, thrust, weight);
        }

        // Sprint punch: the weapon rides in the LEFT hand, tucked out front of the left shoulder, while the right
        // fist throws the haymaker (posed in ApplySprintPunch).
        float punchW = strike.SprintPunch && !firstPerson && leftUpper != null ? strike.GuardWeight : 0f;
        if (punchW > 0.001f)
        {
            Vector3 H = strike.Heading.sqrMagnitude > .01f ? strike.Heading : transform.forward;
            H.y = 0f; H.Normalize();
            Vector3 R = Vector3.Cross(Vector3.up, H);
            Quaternion holdRot = Quaternion.LookRotation(H) * Quaternion.Euler(-14f, -10f, 0f);
            Vector3 handGoal = leftUpper.position + H * .30f + Vector3.down * .20f - R * .04f;
            Quaternion holdSupport = holdRot * Quaternion.Euler(spec.supportEulerOffset);
            Vector3 holdPos = handGoal + holdSupport * spec.supportInHand - holdRot * spec.supportCanonical;
            canonRot = Quaternion.Slerp(canonRot, holdRot, punchW);
            weaponRootPos = Vector3.Lerp(weaponRootPos, holdPos, punchW);
        }

        // Compute both hand targets
        Quaternion rightGripFrame = canonRot * Quaternion.Euler(spec.gripEulerOffset);
        Quaternion wantRightHandRot = rightGripFrame * Quaternion.Inverse(activeHandMountFix);
        Vector3 gripWorld = weaponRootPos + canonRot * spec.gripCanonical;
        Vector3 wantRightHandPos = gripWorld - rightGripFrame * spec.gripInHand;

        Quaternion leftSupportFrame = canonRot * Quaternion.Euler(spec.supportEulerOffset);
        Quaternion wantLeftHandRot = leftSupportFrame * activeLeftHandFromCanonical;
        Vector3 supportWorld = weaponRootPos + canonRot * spec.supportCanonical;
        Vector3 wantLeftHandPos = supportWorld - leftSupportFrame * spec.supportInHand;

        float rightArmW = ikWeight;
        float supportW = ikWeight * (spec.oneHanded ? Mathf.Lerp(1f, 0.55f, sprintBlend) : 1f);
        if (!strike.GunStrike && animationDrivenHip && !spec.oneHanded && !firstPerson && coverTuckBlend < 0.01f)
        {
            rightArmW = ikWeight * Mathf.Max(tAim, sprintBlend);
            supportW = ikWeight * Mathf.Lerp(hipSupportIk, 1f, tAim);
        }

        if (punchW > 0.001f)
        {
            rightArmW *= 1f - punchW;
            supportW = Mathf.Lerp(supportW, ikWeight, punchW);
        }
        bool leftHolds = !spec.oneHanded || punchW > 0.01f;

        // Keep the off hand free, bent and counterbalancing the firing arm.
        bool isPistol = spec.oneHanded;
        if (isPistol && punchW < 0.5f)
        {
            supportW = 0f;
            if (!firstPerson && leftUpper != null && leftLower != null && leftHand != null && ikWeight > 0.01f)
            {
                Transform root = motor != null ? motor.transform : transform;
                float swing = Mathf.Sin(gaitPhase) * Mathf.Clamp01(speed / 3f);
                Vector3 guard = leftUpper.position + root.rotation * new Vector3(0.095f, -0.24f + swing * 0.04f, 0.205f + swing * 0.07f);
                Quaternion wrist = root.rotation * Quaternion.Euler(-15f, 36f, -20f) * activeLeftHandFromCanonical;
                SolveArmTwistSafe(leftUpper, leftLower, leftLowerTwist, leftHand, leftUpperDorsalLocal, leftLowerDorsalLocal,
                    leftHandDorsalLocal, guard, wrist, -root.right * 0.55f - root.forward * 0.45f + Vector3.down, ikWeight);
            }
        }

        // Cover-wall clamping: keep hand targets from penetrating the cover wall.
        // Arms smashed into the chest happen when the reach target is inside the wall;
        // clamp to the wall plane + margin so shoulders stay outside cover geometry.
        if (coverTuckBlend > 0.001f && motor != null)
        {
            var chestRef = upperChest != null ? upperChest : (chest != null ? chest : transform);
            Vector3 wallDir = -motor.CoverNormal;
            float wallMargin = 0.08f;
            wantRightHandPos = ClampHandToCoverWall(wantRightHandPos, chestRef.position, wallDir, wallMargin);
            wantLeftHandPos = ClampHandToCoverWall(wantLeftHandPos, chestRef.position, wallDir, wallMargin);
        }

        // 1. Scapulohumeral Clavicle Solver FIRST so LeftUpperArm & RightUpperArm sockets protract cleanly into reach!
        ApplyScapulohumeralClavicle(rightShoulder, rightUpper, wantRightHandPos, isLeft: false, rightArmW);
        if (leftHolds)
            ApplyScapulohumeralClavicle(leftShoulder, leftUpper, wantLeftHandPos, isLeft: true, supportW);

        // 2. Compute compact CQB elbow poles in upper-body reference frame (no chicken-winging!)
        Vector3 uRight = upperChest != null ? upperChest.right : transform.root.right;
        Vector3 uFwd = upperChest != null ? upperChest.forward : transform.root.forward;
        Vector3 rightPoleDir = (uRight * 0.42f + Vector3.down * 1.0f - uFwd * 0.42f).normalized;
        if (isPistol) rightPoleDir = (transform.right * 0.48f + Vector3.down - transform.forward * 0.15f).normalized;
        Vector3 leftPoleDir = (-uRight * 0.34f + Vector3.down * 1.0f - uFwd * 0.24f).normalized;

        // 2b. First person viewmodel reach: the arm rig is short and the camera sits ahead of the shoulders, so grips of
        // long guns lie beyond reach. Translate the shoulder girdle toward the target (the shoulders are never on
        // screen in 1P) instead of letting the weapon drift off the sight line.
        if (firstPerson)
        {
            if (rightArmW > 0.001f) ExtendShoulderReach(rightShoulder, rightUpper, rightLower, rightHand, wantRightHandPos, rightArmW);
            if (leftHolds && supportW > 0.01f) ExtendShoulderReach(leftShoulder, leftUpper, leftLower, leftHand, wantLeftHandPos, supportW);
        }

        // 3. Twist-Safe Analytical Two-Bone Arm + Forearm Pronation Share (utilizing lowerarm_twist_l/r + exact T-pose dorsal axes)
        if (rightUpper != null && rightLower != null && rightHand != null && rightArmW > 0.001f)
        {
            SolveArmTwistSafe(rightUpper, rightLower, rightLowerTwist, rightHand, rightUpperDorsalLocal, rightLowerDorsalLocal, rightHandDorsalLocal, wantRightHandPos, wantRightHandRot, rightPoleDir, rightArmW);
        }

        if (leftHolds && leftUpper != null && leftLower != null && leftHand != null && supportW > 0.01f)
        {
            SolveArmTwistSafe(leftUpper, leftLower, leftLowerTwist, leftHand, leftUpperDorsalLocal, leftLowerDorsalLocal, leftHandDorsalLocal, wantLeftHandPos, wantLeftHandRot, leftPoleDir, supportW);
        }

        // 4. Weld weapon directly to the ACTUAL solved RightHand position so the weapon can NEVER drift
        // or float independently of the hand (even near max arm reach or during rapid movement/recoil!)
        Vector3 weldedWeaponPos = weaponRootPos;
        if (rightHand != null && rightArmW > 0.001f)
        {
            Vector3 actualGripWorld = rightHand.position + rightGripFrame * spec.gripInHand;
            Vector3 handLockedPos = actualGripWorld - canonRot * spec.gripCanonical;
            weldedWeaponPos = Vector3.Lerp(weaponRootPos, handLockedPos, rightArmW);
        }

        Vector3 finalPos = Vector3.Lerp(animWeaponPos, weldedWeaponPos, ikWeight);
        Quaternion finalRot = Quaternion.Slerp(animWeaponRot, canonRot * Quaternion.Euler(spec.mountEuler), ikWeight);
        weapon.SetPositionAndRotation(finalPos, finalRot);

        ApplyReloadGrip(canonRot, isPistol);

        if (punchW > 0.001f)
        {
            // Left hand wraps the weapon; right hand is a fist.
            ApplyProceduralFingerGrip(canonRot, 0f, punchW, isPistol);
            for (int i = 0; i < 5; i++)
                PoseFinger(rightFingers, i, i == 0 ? 38f : 78f, i == 0 ? 30f : 89f, i == 0 ? 22f : 62f, 0f, punchW);
        }
    }

    void ApplyReloadGrip(Quaternion frame, bool pistol)
    {
        // Arm IK fades out to play reload clips. Keep the palm and fingers independent of
        // IK weight, including the first frame after an interrupted transfer.
        float t = combat.ReloadProgress;
        float release = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.09f,.23f,t))
            * (1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(.68f,.87f,t)));
        ApplyProceduralFingerGrip(frame, 1, pistol ? 0 : 1 - release, pistol);
        if (release > 0)
            for (int i = 0; i < 5; i++) PoseFinger(leftFingers,i,28,36,23,0,release);
    }

    /// Full 30-bone anatomical weapon grip solver + metacarpal palm lock.
    /// Wraps every phalanx cleanly around the P90 thumbhole/foregrip or M1911 grip with live trigger discipline!
    void ApplyProceduralFingerGrip(Quaternion canonRot, float rightW, float leftW, bool isPistol)
    {
        // 1. Lock all 8 metacarpals strictly to T-pose bind pose so the palm never crushes or folds
        for (int i = 0; i < metacarpalLocks.Count; i++)
        {
            var ml = metacarpalLocks[i];
            if (ml.bone != null) ml.bone.localRotation = ml.restLocalRot;
        }

        float triggerReady = Mathf.Clamp01(aim * 1.2f + (combatReadyTimer > 0.1f ? 0.85f : 0f)) * (1f - sprintBlend);

        if (rightW > 0.01f)
        {
            // Right firing hand: smooth natural trigger curl (avoids interdigital glove web stretching!)
            float idx0 = Mathf.Lerp(24f, isPistol ? 32f : 28f, triggerReady);
            float idx1 = Mathf.Lerp(30f, isPistol ? 46f : 42f, triggerReady);
            float idx2 = Mathf.Lerp(18f, isPistol ? 28f : 26f, triggerReady);
            PoseFinger(rightFingers, 1, idx0, idx1, idx2, 0f, rightW);

            if (isPistol)
            {
                // Tight, smooth M1911 grip wrap around the frontstrap & left grip panel
                PoseFinger(rightFingers, 2, 66f, 76f, 48f, 0f, rightW);
                PoseFinger(rightFingers, 3, 70f, 78f, 50f, 1f, rightW);
                PoseFinger(rightFingers, 4, 74f, 80f, 52f, 2f, rightW);
                // High thumb pressing forward along the left frame/safety
                PoseFinger(rightFingers, 0, 18f, 12f, 8f, -12f, rightW);
            }
            else
            {
                // P90 rear thumbhole grip
                PoseFinger(rightFingers, 2, 68f, 78f, 48f, 0f, rightW);
                PoseFinger(rightFingers, 3, 74f, 82f, 50f, 3f, rightW);
                PoseFinger(rightFingers, 4, 78f, 84f, 54f, 6f, rightW);
                PoseFinger(rightFingers, 0, 32f, 26f, 18f, -22f, rightW);
            }
        }

        if (leftW > 0.01f)
        {
            if (isPistol)
            {
                // Modern thumbs-forward tactical pistol support wrap over right knuckles
                PoseFinger(leftFingers, 1, 66f, 76f, 46f, 2f, leftW);
                PoseFinger(leftFingers, 2, 70f, 78f, 48f, 0f, leftW);
                PoseFinger(leftFingers, 3, 74f, 80f, 50f, -2f, leftW);
                PoseFinger(leftFingers, 4, 78f, 82f, 52f, -4f, leftW);
                PoseFinger(leftFingers, 0, 14f, 8f, 6f, 14f, leftW);
            }
            else
            {
                // P90 curved front foregrip tight wrap
                PoseFinger(leftFingers, 1, 68f, 78f, 48f, 2f, leftW);
                PoseFinger(leftFingers, 2, 74f, 82f, 52f, 0f, leftW);
                PoseFinger(leftFingers, 3, 78f, 86f, 54f, -2f, leftW);
                PoseFinger(leftFingers, 4, 82f, 88f, 56f, -4f, leftW);
                PoseFinger(leftFingers, 0, 22f, 16f, 10f, 12f, leftW);
            }
        }
        else if (isPistol && ikWeight > 0.01f)
        {
            // One-handed pistol: natural relaxed curl on idle left hand
            PoseFinger(leftFingers, 1, 18f, 22f, 14f, 2f, ikWeight);
            PoseFinger(leftFingers, 2, 22f, 26f, 16f, 0f, ikWeight);
            PoseFinger(leftFingers, 3, 26f, 30f, 18f, -2f, ikWeight);
            PoseFinger(leftFingers, 4, 30f, 34f, 20f, -4f, ikWeight);
            PoseFinger(leftFingers, 0, 12f, 10f, 8f, 6f, ikWeight);
        }

        // Fine-tune thumbs smoothly along weapon axis so thumb sits cleanly on the frame/side (never poking through trigger guard!)
        Vector3 gunFwd = canonRot * Vector3.forward;
        Vector3 gunUp = canonRot * Vector3.up;
        Vector3 gunRight = canonRot * Vector3.right;
        if (rightThumb1 != null && rightW > 0.01f)
        {
            Vector3 wantDirR = isPistol
                ? (gunFwd * 0.90f + gunUp * 0.18f - gunRight * 0.25f).normalized
                : (gunFwd * 0.86f - gunUp * 0.10f - gunRight * 0.36f).normalized;
            SteerFingerBone(rightThumb1, rightThumb2, wantDirR, rightW * 0.55f);
        }
        if (leftThumb1 != null && leftW > 0.01f)
        {
            Vector3 wantDirL = isPistol
                ? (gunFwd * 0.96f + gunUp * 0.06f - gunRight * 0.14f).normalized
                : (gunFwd * 0.88f + gunUp * 0.08f - gunRight * 0.34f).normalized;
            SteerFingerBone(leftThumb1, leftThumb2, wantDirL, leftW * 0.65f);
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

    /// Analytical two-bone arm IK with humerus dorsal-axis stabilization and forearm pronation sharing.
    /// Prevents shoulder deltoid candy-wrapper twist and elbow collapse across cross-body reaches.
    void ExtendShoulderReach(Transform shoulder, Transform upper, Transform lower, Transform hand, Vector3 wristTarget, float weight)
    {
        if (shoulder == null || upper == null || lower == null || hand == null) return;
        float reach = (Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position)) * firstPersonReachFraction;
        Vector3 toTarget = wristTarget - upper.position;
        float deficit = toTarget.magnitude - reach;
        if (deficit <= 0f) return;
        shoulder.position += toTarget.normalized * (Mathf.Min(deficit, firstPersonMaxShoulderShift) * weight);
    }

    void SolveArmTwistSafe(Transform upper, Transform lower, Transform lowerTwist, Transform hand, Vector3 upperDorsalLocal, Vector3 lowerDorsalLocal, Vector3 handDorsalLocal, Vector3 target, Quaternion wantHandRot, Vector3 fallbackPoleDir, float weight)
    {
        Vector3 a = upper.position;
        Vector3 b = lower.position;
        Vector3 c = hand.position;
        float l1 = Vector3.Distance(a, b);
        float l2 = Vector3.Distance(b, c);
        if (l1 < 0.001f || l2 < 0.001f) return;

        Quaternion origUpper = upper.rotation;
        Quaternion origLower = lower.rotation;
        Quaternion origHand = hand.rotation;

        Vector3 toTarget = target - a;
        // Keep a minimum 98.8% soft-elbow reserve so arms never snap to 180 deg singularity
        float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(l1 - l2) + 0.010f, (l1 + l2) * 0.988f);
        Vector3 dir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : upper.forward;

        Vector3 animElbowHint = (b - a).normalized;
        Vector3 blendedHint = Vector3.Slerp(animElbowHint, fallbackPoleDir, 0.78f);
        Vector3 pole = Vector3.ProjectOnPlane(blendedHint, dir);
        if (pole.sqrMagnitude < 0.0001f)
            pole = Vector3.ProjectOnPlane(fallbackPoleDir, dir);
        if (pole.sqrMagnitude < 0.0001f)
            pole = Vector3.ProjectOnPlane(Vector3.down, dir);
        pole.Normalize();

        float cosAngle = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinAngle = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAngle * cosAngle));
        Vector3 elbowTarget = a + (dir * cosAngle + pole * sinAngle) * l1;
        Vector3 wristTarget = a + dir * dist;

        Vector3 wantUpperAxis = (elbowTarget - a).normalized;
        Quaternion upperSwing = Quaternion.FromToRotation((b - a).normalized, wantUpperAxis);
        upper.rotation = upperSwing * upper.rotation;

        // Stabilize humerus roll using the rig's exact captured T-pose dorsal local axis (eliminates deltoid fold/twist!)
        Vector3 chestUp = upperChest != null ? upperChest.up : Vector3.up;
        Vector3 wantDorsal = Vector3.ProjectOnPlane(-pole * 0.65f + chestUp * 0.75f, wantUpperAxis);
        Vector3 curDorsal = Vector3.ProjectOnPlane(upper.TransformDirection(upperDorsalLocal), wantUpperAxis);
        if (wantDorsal.sqrMagnitude > 0.001f && curDorsal.sqrMagnitude > 0.001f)
        {
            float rollErr = Vector3.SignedAngle(curDorsal.normalized, wantDorsal.normalized, wantUpperAxis);
            rollErr = Mathf.Clamp(rollErr, -42f, 42f);
            upper.rotation = Quaternion.AngleAxis(rollErr * 0.75f, wantUpperAxis) * upper.rotation;
        }

        Vector3 bNew = lower.position;
        Vector3 cNew = hand.position;
        Vector3 haveLower = cNew - bNew;
        Vector3 wantLower = wristTarget - bNew;
        if (haveLower.sqrMagnitude > 0.00001f && wantLower.sqrMagnitude > 0.00001f)
        {
            Vector3 wantLowerAxis = wantLower.normalized;
            Quaternion lowerSwing = Quaternion.FromToRotation(haveLower.normalized, wantLowerAxis);
            lower.rotation = lowerSwing * lower.rotation;

            // Share wrist supination/pronation cleanly across lowerarm + dedicated lowerarm_twist bone so wrist skin never pinches
            Vector3 curForearmDorsal = Vector3.ProjectOnPlane(lower.TransformDirection(lowerDorsalLocal), wantLowerAxis);
            Vector3 handDorsal = Vector3.ProjectOnPlane(wantHandRot * handDorsalLocal, wantLowerAxis);
            if (curForearmDorsal.sqrMagnitude > 0.001f && handDorsal.sqrMagnitude > 0.001f)
            {
                float pronation = Vector3.SignedAngle(curForearmDorsal.normalized, handDorsal.normalized, wantLowerAxis);
                pronation = Mathf.Clamp(pronation, -65f, 65f);
                lower.rotation = Quaternion.AngleAxis(pronation * 0.30f, wantLowerAxis) * lower.rotation;
                if (lowerTwist != null)
                {
                    lowerTwist.rotation = Quaternion.AngleAxis(pronation * 0.45f, wantLowerAxis) * lower.rotation;
                }
            }
        }

        hand.rotation = wantHandRot;

        if (weight < 0.999f)
        {
            upper.rotation = Quaternion.Slerp(origUpper, upper.rotation, weight);
            lower.rotation = Quaternion.Slerp(origLower, lower.rotation, weight);
            hand.rotation = Quaternion.Slerp(origHand, hand.rotation, weight);
        }
    }
}
