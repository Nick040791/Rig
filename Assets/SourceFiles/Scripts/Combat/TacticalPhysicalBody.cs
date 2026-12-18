using System.Collections.Generic;
using UnityEngine;

/// AAA Tactical Hybrid Physical Animation, Gravity/Fall Momentum & 13-Bone Articulated Ragdoll Engine.
/// - While ALIVE: drives second-order physical spring hit reactions on the exact struck bone chain,
///   gravity/airborne fall anticipation + impact-scaled landing compression (and fall damage on hard drops),
///   and subtle mass/momentum inertia while keeping aiming & locomotion 100% crisp.
/// - On DEATH: seamlessly hands off live velocity + directional ballistic impact impulse to a
///   13-bone articulated gravity ragdoll with anatomical joint limits AND drops a physical Rigidbody weapon.
[DefaultExecutionOrder(9)]
public class TacticalPhysicalBody : MonoBehaviour
{
    [Header("Physical Hit Springs (Alive)")]
    [Tooltip("Strength of directional physical bone-chain recoil when shot while alive.")]
    public float aliveHitSpringStrength = 1.0f;
    [Tooltip("Subtle inertial head/torso mass lag during abrupt stops, starts & landings.")]
    public float momentumInertiaStrength = 0.65f;

    [Header("Gravity & Fall Physics")]
    [Tooltip("Downward speed (m/s) above which landing triggers hard impact compression & fall damage.")]
    public float fallDamageThresholdSpeed = 10.5f;
    [Tooltip("Fall damage per m/s above threshold.")]
    public float fallDamagePerMeterPerSec = 9.5f;

    [Header("Ragdoll & Weapon Drop (Death)")]
    [Tooltip("Switch to full articulated gravity ragdoll on fatal hits.")]
    public bool enableRagdollOnDeath = true;
    [Tooltip("Ballistic impulse (N*s) applied to the struck bone on death.")]
    public float deathBallisticImpulse = 34f;
    [Tooltip("Spawn a physical Rigidbody clone of the held weapon when dying.")]
    public bool dropPhysicalWeaponOnDeath = true;
    [Tooltip("How long a dropped weapon remains before cleanup (seconds).")]
    public float droppedWeaponLifetime = 25f;

    struct RagdollLimb
    {
        public HumanBodyBones humanBone;
        public Transform bone;
        public Rigidbody rb;
        public Collider col;
        public CharacterJoint joint;
    }

    readonly List<RagdollLimb> limbs = new List<RagdollLimb>();
    readonly Dictionary<HumanBodyBones, RagdollLimb> limbByBone = new Dictionary<HumanBodyBones, RagdollLimb>();
    readonly List<Collider> allRagdollColliders = new List<Collider>();

    Animator anim;
    TacticalCharacterAnimation tacAnim;
    PlayerMotor motor;
    PlayerCombat combat;
    Combatant combatant;
    CharacterController cc;

    Transform hips, spine, chest, upperChest, neck, head;
    Transform leftUpperArm, rightUpperArm, leftUpperLeg, rightUpperLeg, leftLowerLeg, rightLowerLeg;

    bool ragdollBuilt;
    bool ragdollActive;
    GameObject droppedWeaponInstance;
    Vector3 lastWorldPos;
    Vector3 estimatedVelocity;
    float airTime;
    float peakFallSpeed;
    bool wasGrounded = true;

    // Second-order physical angular springs (world-space Euler vector impulses) for alive physical animation
    Vector3 headSpringPos, headSpringVel;
    Vector3 torsoSpringPos, torsoSpringVel;
    Vector3 leftArmSpringPos, leftArmSpringVel;
    Vector3 rightArmSpringPos, rightArmSpringVel;
    float kneeBucklePos, kneeBuckleVel;
    float fallSpreadBlend;

    // Inertia spring tracking planar deceleration/acceleration
    Vector3 lastVelocity;
    Vector3 inertiaPos, inertiaVel;

    public bool IsRagdolled => ragdollActive;
    public int RagdollBoneCount => limbs.Count;

    void Awake()
    {
        ResolveReferences();
        BuildRagdollSkeleton();
        lastWorldPos = transform.position;
    }

    void ResolveReferences()
    {
        if (anim == null) anim = GetComponentInChildren<Animator>(true);
        if (tacAnim == null) tacAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (motor == null) motor = GetComponent<PlayerMotor>();
        if (combat == null) combat = GetComponent<PlayerCombat>();
        if (combatant == null) combatant = GetComponent<Combatant>();
        if (cc == null) cc = GetComponent<CharacterController>();

        if (anim != null && anim.avatar != null && anim.isHuman)
        {
            hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            upperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            head = anim.GetBoneTransform(HumanBodyBones.Head);
            leftUpperArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            rightUpperArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            leftUpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightUpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            leftLowerLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            rightLowerLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        }
    }

    /// Procedurally constructs a clean 13-bone articulated physics ragdoll with anatomical joint limits
    /// and zero self-collision so any Humanoid character (Player or Bot) gains real gravity & ragdoll physics.
    public void BuildRagdollSkeleton()
    {
        if (ragdollBuilt) return;
        ResolveReferences();
        if (anim == null || !anim.isHuman || hips == null) return;

        limbs.Clear();
        limbByBone.Clear();
        allRagdollColliders.Clear();

        var torsoParent = chest != null ? chest : spine;
        var torsoBoneEnum = chest != null ? HumanBodyBones.Chest : HumanBodyBones.Spine;

        // 1. Hips (Root of ragdoll)
        AddLimb(HumanBodyBones.Hips, hips, null, mass: 16f, radius: 0.145f, length: 0.22f, isSphere: false,
            lowTwist: 0f, highTwist: 0f, swing1: 0f, swing2: 0f);

        // 2. Torso / Chest
        if (torsoParent != null)
            AddLimb(torsoBoneEnum, torsoParent, hips, mass: 18f, radius: 0.155f, length: 0.34f, isSphere: false,
                lowTwist: -22f, highTwist: 26f, swing1: 22f, swing2: 20f);

        // 3. Head
        if (head != null)
            AddLimb(HumanBodyBones.Head, head, torsoParent != null ? torsoParent : hips, mass: 5.5f, radius: 0.115f, length: 0.22f, isSphere: true,
                lowTwist: -32f, highTwist: 32f, swing1: 28f, swing2: 26f);

        // 4. Arms (Upper + Lower)
        var armParent = torsoParent != null ? torsoParent : hips;
        var lLowerArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var rLowerArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);

        if (leftUpperArm != null)
            AddLimb(HumanBodyBones.LeftUpperArm, leftUpperArm, armParent, mass: 3.2f, radius: 0.068f, length: 0.27f, isSphere: false,
                lowTwist: -55f, highTwist: 45f, swing1: 68f, swing2: 45f);
        if (lLowerArm != null && leftUpperArm != null)
            AddLimb(HumanBodyBones.LeftLowerArm, lLowerArm, leftUpperArm, mass: 2.2f, radius: 0.056f, length: 0.25f, isSphere: false,
                lowTwist: -75f, highTwist: 5f, swing1: 18f, swing2: 14f);

        if (rightUpperArm != null)
            AddLimb(HumanBodyBones.RightUpperArm, rightUpperArm, armParent, mass: 3.2f, radius: 0.068f, length: 0.27f, isSphere: false,
                lowTwist: -55f, highTwist: 45f, swing1: 68f, swing2: 45f);
        if (rLowerArm != null && rightUpperArm != null)
            AddLimb(HumanBodyBones.RightLowerArm, rLowerArm, rightUpperArm, mass: 2.2f, radius: 0.056f, length: 0.25f, isSphere: false,
                lowTwist: -75f, highTwist: 5f, swing1: 18f, swing2: 14f);

        // 5. Legs (Upper + Lower)
        if (leftUpperLeg != null)
            AddLimb(HumanBodyBones.LeftUpperLeg, leftUpperLeg, hips, mass: 9.0f, radius: 0.095f, length: 0.40f, isSphere: false,
                lowTwist: -25f, highTwist: 65f, swing1: 42f, swing2: 28f);
        if (leftLowerLeg != null && leftUpperLeg != null)
            AddLimb(HumanBodyBones.LeftLowerLeg, leftLowerLeg, leftUpperLeg, mass: 5.5f, radius: 0.072f, length: 0.40f, isSphere: false,
                lowTwist: -85f, highTwist: 4f, swing1: 12f, swing2: 10f);

        if (rightUpperLeg != null)
            AddLimb(HumanBodyBones.RightUpperLeg, rightUpperLeg, hips, mass: 9.0f, radius: 0.095f, length: 0.40f, isSphere: false,
                lowTwist: -25f, highTwist: 65f, swing1: 42f, swing2: 28f);
        if (rightLowerLeg != null && rightUpperLeg != null)
            AddLimb(HumanBodyBones.RightLowerLeg, rightLowerLeg, rightUpperLeg, mass: 5.5f, radius: 0.072f, length: 0.40f, isSphere: false,
                lowTwist: -85f, highTwist: 4f, swing1: 12f, swing2: 10f);

        // Disable all self-collisions between limbs and against the CharacterController
        for (int i = 0; i < allRagdollColliders.Count; i++)
        {
            if (cc != null) Physics.IgnoreCollision(allRagdollColliders[i], cc, true);
            for (int j = i + 1; j < allRagdollColliders.Count; j++)
                Physics.IgnoreCollision(allRagdollColliders[i], allRagdollColliders[j], true);
        }

        SetRagdollPhysicsEnabled(false);
        ragdollBuilt = true;
    }

    void AddLimb(
        HumanBodyBones hBone, Transform tr, Transform parentTr,
        float mass, float radius, float length, bool isSphere,
        float lowTwist, float highTwist, float swing1, float swing2)
    {
        if (tr == null) return;

        var rb = tr.GetComponent<Rigidbody>();
        if (rb == null) rb = tr.gameObject.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearDamping = 0.25f;
        rb.angularDamping = 0.65f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = (hBone == HumanBodyBones.Hips || hBone == HumanBodyBones.Chest || hBone == HumanBodyBones.Head)
            ? CollisionDetectionMode.ContinuousDynamic
            : CollisionDetectionMode.Discrete;

        Collider col = tr.GetComponent<Collider>();
        if (col == null)
        {
            if (isSphere)
            {
                var sc = tr.gameObject.AddComponent<SphereCollider>();
                sc.radius = radius;
                sc.center = new Vector3(0f, radius * 0.55f, 0f);
                col = sc;
            }
            else
            {
                var cap = tr.gameObject.AddComponent<CapsuleCollider>();
                cap.radius = radius;
                cap.height = Mathf.Max(radius * 2.1f, length);
                cap.direction = 1; // Blender/Unity bone length axis is local +Y
                cap.center = new Vector3(0f, length * 0.45f, 0f);
                col = cap;
            }
        }

        CharacterJoint joint = null;
        if (parentTr != null)
        {
            var parentRb = parentTr.GetComponent<Rigidbody>();
            if (parentRb != null)
            {
                joint = tr.GetComponent<CharacterJoint>();
                if (joint == null) joint = tr.gameObject.AddComponent<CharacterJoint>();
                joint.connectedBody = parentRb;
                joint.axis = Vector3.right;
                joint.swingAxis = Vector3.forward;
                joint.lowTwistLimit = new SoftJointLimit { limit = lowTwist };
                joint.highTwistLimit = new SoftJointLimit { limit = highTwist };
                joint.swing1Limit = new SoftJointLimit { limit = swing1 };
                joint.swing2Limit = new SoftJointLimit { limit = swing2 };
                joint.enableProjection = true;
                joint.projectionDistance = 0.04f;
                joint.projectionAngle = 12f;
                joint.enablePreprocessing = false;
            }
        }

        var entry = new RagdollLimb { humanBone = hBone, bone = tr, rb = rb, col = col, joint = joint };
        limbs.Add(entry);
        limbByBone[hBone] = entry;
        allRagdollColliders.Add(col);
    }

    void SetRagdollPhysicsEnabled(bool active)
    {
        ragdollActive = active;
        for (int i = 0; i < limbs.Count; i++)
        {
            var l = limbs[i];
            if (l.rb != null)
            {
                // Unity warns when velocity is written on a kinematic body, so clear it while still dynamic.
                if (!active && !l.rb.isKinematic)
                {
                    l.rb.linearVelocity = Vector3.zero;
                    l.rb.angularVelocity = Vector3.zero;
                }
                l.rb.isKinematic = !active;
                l.rb.useGravity = active;
            }
            if (l.col != null)
                l.col.enabled = active;
        }
    }

    /// Triggers realistic directional second-order physical spring reactions on the exact struck limb/zone while alive.
    public void ApplyAliveHitImpulse(Vector3 hitPoint, Vector3 hitDir, HitZone zone, float damage)
    {
        if (ragdollActive || aliveHitSpringStrength <= 0.001f) return;
        Vector3 dir = hitDir.sqrMagnitude > 0.001f ? hitDir.normalized : transform.forward;
        Vector3 localDir = transform.InverseTransformDirection(dir);
        float intensity = Mathf.Clamp(damage / 45f, 0.55f, 2.0f) * aliveHitSpringStrength;

        // Convert bullet direction into anatomical Euler impulse (x=pitch, y=yaw, z=roll)
        Vector3 pitchRollYaw = new Vector3(-localDir.z * 260f, -localDir.x * 240f, -localDir.x * 160f) * intensity;

        if (zone == HitZone.Head)
        {
            headSpringVel += pitchRollYaw * 1.65f;
            torsoSpringVel += pitchRollYaw * 0.45f;
        }
        else if (zone == HitZone.Limb)
        {
            // Determine whether left or right side / upper or lower limb was struck
            Vector3 localPt = transform.InverseTransformPoint(hitPoint);
            if (localPt.y < 0.95f)
            {
                kneeBuckleVel += 220f * intensity;
                torsoSpringVel += pitchRollYaw * 0.55f;
            }
            else if (localPt.x < 0f)
            {
                leftArmSpringVel += new Vector3(-localDir.z * 320f, -210f, 180f) * intensity;
                torsoSpringVel += new Vector3(pitchRollYaw.x * 0.5f, 190f * intensity, pitchRollYaw.z * 0.5f);
            }
            else
            {
                rightArmSpringVel += new Vector3(-localDir.z * 320f, 210f, -180f) * intensity;
                torsoSpringVel += new Vector3(pitchRollYaw.x * 0.5f, -190f * intensity, pitchRollYaw.z * 0.5f);
            }
        }
        else
        {
            torsoSpringVel += pitchRollYaw * 0.95f;
            headSpringVel += pitchRollYaw * 0.55f;
        }
    }

    /// Seamlessly transitions the character into a full gravity-driven 13-bone ragdoll, inheriting live
    /// movement velocity, applying ballistic impact force to the exact struck bone, and dropping the held weapon.
    public void ActivateRagdoll(Vector3 hitPoint, Vector3 hitDir, HitZone zone, float damage)
    {
        if (!enableRagdollOnDeath) return;
        if (!ragdollBuilt) BuildRagdollSkeleton();
        if (limbs.Count == 0) return;

        // Spawn physical weapon drop BEFORE disabling visuals/sockets
        if (dropPhysicalWeaponOnDeath)
            DropHeldWeaponPhysically(hitDir);

        if (anim != null) anim.enabled = false;
        if (cc != null) cc.enabled = false;

        SetRagdollPhysicsEnabled(true);

        // Inherit live world velocity across all limbs so running/jumping deaths carry authentic momentum!
        Vector3 inheritVel = Vector3.ClampMagnitude(estimatedVelocity, 9f);
        for (int i = 0; i < limbs.Count; i++)
        {
            if (limbs[i].rb != null && !limbs[i].rb.isKinematic)
                limbs[i].rb.linearVelocity = inheritVel;
        }

        // Apply concentrated ballistic impulse right to the nearest struck limb!
        Vector3 dir = hitDir.sqrMagnitude > 0.001f ? hitDir.normalized : transform.forward;
        RagdollLimb targetLimb = FindNearestLimb(hitPoint, zone);
        float impulseMag = deathBallisticImpulse * Mathf.Clamp(damage / 80f, 0.75f, 1.85f);
        Vector3 impulseVec = (dir + Vector3.up * 0.14f).normalized * impulseMag;
        if (targetLimb.rb != null)
        {
            Vector3 applyPt = hitPoint.sqrMagnitude > 0.001f ? hitPoint : targetLimb.bone.position;
            targetLimb.rb.AddForceAtPosition(impulseVec, applyPt, ForceMode.Impulse);
        }
        // Subtle secondary push on hips/chest so body collapses away from shot naturally
        if (limbByBone.TryGetValue(HumanBodyBones.Hips, out var hipLimb) && hipLimb.rb != null && hipLimb.rb != targetLimb.rb)
        {
            hipLimb.rb.AddForce(impulseVec * 0.35f, ForceMode.Impulse);
        }
    }

    /// Applies a live physics kick to a dead ragdolled body when shot again.
    public void ApplyPostMortemBulletForce(Vector3 hitPoint, Vector3 hitDir, float force = 22f)
    {
        if (!ragdollActive || limbs.Count == 0) return;
        var limb = FindNearestLimb(hitPoint, HitZone.Body);
        if (limb.rb != null)
            limb.rb.AddForceAtPosition(hitDir.normalized * force, hitPoint, ForceMode.Impulse);
    }

    /// Cleanly restores the character from ragdoll back to live animation on respawn.
    public void ResetFromRagdoll()
    {
        SetRagdollPhysicsEnabled(false);
        if (droppedWeaponInstance != null)
        {
            Destroy(droppedWeaponInstance);
            droppedWeaponInstance = null;
        }
        if (combat != null && combat.HeldTransform != null)
            combat.HeldTransform.gameObject.SetActive(true);
        if (cc != null) cc.enabled = true;
        if (anim != null)
        {
            anim.enabled = true;
            anim.Rebind();
        }
        headSpringPos = headSpringVel = Vector3.zero;
        torsoSpringPos = torsoSpringVel = Vector3.zero;
        leftArmSpringPos = leftArmSpringVel = Vector3.zero;
        rightArmSpringPos = rightArmSpringVel = Vector3.zero;
        kneeBucklePos = kneeBuckleVel = 0f;
        inertiaPos = inertiaVel = Vector3.zero;
        airTime = peakFallSpeed = 0f;
        lastWorldPos = transform.position;
    }

    RagdollLimb FindNearestLimb(Vector3 hitPoint, HitZone zone)
    {
        if (zone == HitZone.Head && limbByBone.TryGetValue(HumanBodyBones.Head, out var hd))
            return hd;
        if (hitPoint.sqrMagnitude > 0.001f)
        {
            float bestDist = float.MaxValue;
            RagdollLimb best = limbs[0];
            for (int i = 0; i < limbs.Count; i++)
            {
                if (limbs[i].bone == null) continue;
                float d = (limbs[i].bone.position - hitPoint).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = limbs[i];
                }
            }
            return best;
        }
        if (limbByBone.TryGetValue(HumanBodyBones.Chest, out var ch)) return ch;
        return limbs[0];
    }

    void DropHeldWeaponPhysically(Vector3 hitDir)
    {
        if (combat == null || combat.HeldTransform == null) return;
        var held = combat.HeldTransform;
        if (!held.gameObject.activeInHierarchy) return;

        var clone = Instantiate(held.gameObject, held.position, held.rotation);
        clone.name = held.name + "_DroppedPhysics";
        // Cleanly remove the whole flashlight sub-rig GameObject (avoids URP UniversalAdditionalLightData dependency warning!)
        foreach (var l in clone.GetComponentsInChildren<Light>(true))
        {
            if (l != null && l.gameObject != clone)
                Destroy(l.gameObject);
            else if (l != null)
                l.enabled = false;
        }
        foreach (var col in clone.GetComponentsInChildren<Collider>(true)) Destroy(col);

        var box = clone.AddComponent<BoxCollider>();
        box.size = combat.Current.dropSize;
        var rb = clone.AddComponent<Rigidbody>();
        rb.mass = combat.Current.dropMass;
        rb.useGravity = true;
        rb.linearDamping = 0.2f;
        rb.angularDamping = 0.4f;
        rb.linearVelocity = Vector3.ClampMagnitude(estimatedVelocity, 6f)
                          + Vector3.up * 0.85f
                          + (hitDir.sqrMagnitude > 0.001f ? hitDir.normalized * 1.1f : transform.right * 0.7f);
        rb.angularVelocity = new Vector3(Random.Range(-6f, 6f), Random.Range(-5f, 5f), Random.Range(-7f, 7f));

        // Ignore collision with dying character's ragdoll for first moment so it ejects cleanly
        for (int i = 0; i < allRagdollColliders.Count; i++)
            Physics.IgnoreCollision(box, allRagdollColliders[i], true);

        held.gameObject.SetActive(false);
        droppedWeaponInstance = clone;
        Destroy(clone, droppedWeaponLifetime);
    }

    RigLocomotion rigLoc;

    void LateUpdate()
    {
        float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.03f);
        Vector3 curPos = transform.position;
        Vector3 instVel = (curPos - lastWorldPos) / dt;
        estimatedVelocity = Vector3.Lerp(estimatedVelocity, instVel, 1f - Mathf.Exp(-14f * dt));
        lastWorldPos = curPos;

        if (ragdollActive) return;

        bool grounded = motor != null ? motor.Grounded : (cc == null || cc.isGrounded);
        if (!grounded)
        {
            airTime += dt;
            if (estimatedVelocity.y < 0f)
                peakFallSpeed = Mathf.Max(peakFallSpeed, -estimatedVelocity.y);
        }
        else
        {
            if (!wasGrounded && peakFallSpeed > 3.2f)
            {
                // Real gravity impact compression spring on landing!
                float impactNorm = Mathf.Clamp01((peakFallSpeed - 3.0f) / 8.5f);
                kneeBuckleVel += Mathf.Lerp(95f, 340f, impactNorm);
                torsoSpringVel += new Vector3(Mathf.Lerp(70f, 240f, impactNorm), 0f, 0f);
                headSpringVel += new Vector3(Mathf.Lerp(50f, 180f, impactNorm), 0f, 0f);

                // Hard-drop fall damage + camera thud
                // The Rig's exo-actuators absorb traversal impacts (super-jump landings are survivable by design).
                if (rigLoc == null) rigLoc = GetComponent<RigLocomotion>();
                bool rigAbsorbs = rigLoc != null && rigLoc.isActiveAndEnabled && rigLoc.tuning.negateFallDamage
                    && (motor != null ? motor.LastLandingInRig : rigLoc.OwnsVelocity);
                if (!rigAbsorbs && peakFallSpeed >= fallDamageThresholdSpeed && combatant != null && combatant.Alive)
                {
                    float dmg = (peakFallSpeed - fallDamageThresholdSpeed) * fallDamagePerMeterPerSec;
                    combatant.TakeDamage(dmg, combatant, transform.position + Vector3.up * 0.35f, Vector3.down);
                }
                if (combatant != null && combatant.isPlayer)
                {
                    var cam = Camera.main;
                    cam?.GetComponent<OverShoulderCamera>()?.AddShake(Mathf.Lerp(0.10f, 0.55f, impactNorm));
                }
            }
            airTime = 0f;
            peakFallSpeed = 0f;
        }
        wasGrounded = grounded;

        // Airborne gravity anticipation blend
        float wantFallSpread = (!grounded && airTime > 0.14f) ? Mathf.Clamp01((airTime - 0.14f) / 0.30f) : 0f;
        fallSpreadBlend = Mathf.Lerp(fallSpreadBlend, wantFallSpread, 1f - Mathf.Exp(-10f * dt));

        // Update all second-order physical springs
        StepSpring(ref headSpringPos, ref headSpringVel, 185f, 19f, 28f, dt);
        StepSpring(ref torsoSpringPos, ref torsoSpringVel, 155f, 18f, 22f, dt);
        StepSpring(ref leftArmSpringPos, ref leftArmSpringVel, 175f, 18f, 32f, dt);
        StepSpring(ref rightArmSpringPos, ref rightArmSpringVel, 175f, 18f, 32f, dt);
        StepScalarSpring(ref kneeBucklePos, ref kneeBuckleVel, 160f, 18f, 24f, dt);

        // Planar deceleration/acceleration inertial mass lag
        Vector3 localAccel = transform.InverseTransformDirection((estimatedVelocity - lastVelocity) / dt);
        lastVelocity = estimatedVelocity;
        float aimDamp = tacAnim != null ? Mathf.Lerp(1f, 0.25f, tacAnim.AimBlend) : 1f;
        Vector3 targetInertia = new Vector3(
            Mathf.Clamp(-localAccel.z * 0.32f, -4.5f, 4.5f),
            0f,
            Mathf.Clamp(localAccel.x * 0.28f, -3.5f, 3.5f)) * (momentumInertiaStrength * aimDamp);
        inertiaVel += ((targetInertia - inertiaPos) * 120f - inertiaVel * 18f) * dt;
        inertiaPos += inertiaVel * dt;

        // Apply additive physical spring deflections cleanly onto the animated bones
        Quaternion yawBasis = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Vector3 rRight = yawBasis * Vector3.right;
        Vector3 rFwd = yawBasis * Vector3.forward;

        Vector3 totalTorso = torsoSpringPos + inertiaPos;
        if (totalTorso.sqrMagnitude > 0.001f)
        {
            ApplyDelta(spine, totalTorso * 0.35f, rRight, Vector3.up, rFwd);
            ApplyDelta(chest, totalTorso * 0.40f, rRight, Vector3.up, rFwd);
            ApplyDelta(upperChest, totalTorso * 0.25f, rRight, Vector3.up, rFwd);
        }

        Vector3 totalHead = headSpringPos + inertiaPos * 0.45f;
        if (totalHead.sqrMagnitude > 0.001f)
        {
            ApplyDelta(neck, totalHead * 0.42f, rRight, Vector3.up, rFwd);
            ApplyDelta(head, totalHead * 0.58f, rRight, Vector3.up, rFwd);
        }

        if (leftArmSpringPos.sqrMagnitude > 0.001f)
            ApplyDelta(leftUpperArm, leftArmSpringPos, rRight, Vector3.up, rFwd);
        if (rightArmSpringPos.sqrMagnitude > 0.001f)
            ApplyDelta(rightUpperArm, rightArmSpringPos, rRight, Vector3.up, rFwd);

        // Gravity landing knee-buckle compression & airborne knee tuck
        float kneeFlex = Mathf.Clamp(kneeBucklePos + fallSpreadBlend * 14f, 0f, 32f);
        if (kneeFlex > 0.05f)
        {
            if (hips != null && kneeBucklePos > 0.1f)
                hips.position -= Vector3.up * Mathf.Clamp(kneeBucklePos * 0.0032f, 0f, 0.09f);
            ApplyDelta(leftUpperLeg, new Vector3(-kneeFlex * 0.75f, 0f, -fallSpreadBlend * 4f), rRight, Vector3.up, rFwd);
            ApplyDelta(rightUpperLeg, new Vector3(-kneeFlex * 0.75f, 0f, fallSpreadBlend * 4f), rRight, Vector3.up, rFwd);
            ApplyDelta(leftLowerLeg, new Vector3(kneeFlex * 1.45f, 0f, 0f), rRight, Vector3.up, rFwd);
            ApplyDelta(rightLowerLeg, new Vector3(kneeFlex * 1.45f, 0f, 0f), rRight, Vector3.up, rFwd);
        }
    }

    static void StepSpring(ref Vector3 pos, ref Vector3 vel, float k, float damp, float maxDeg, float dt)
    {
        vel += (-k * pos - damp * vel) * dt;
        pos += vel * dt;
        if (pos.sqrMagnitude > maxDeg * maxDeg)
            pos = pos.normalized * maxDeg;
        if (pos.sqrMagnitude < 0.0004f && vel.sqrMagnitude < 0.004f)
        {
            pos = Vector3.zero;
            vel = Vector3.zero;
        }
    }

    static void StepScalarSpring(ref float pos, ref float vel, float k, float damp, float maxVal, float dt)
    {
        vel += (-k * pos - damp * vel) * dt;
        pos = Mathf.Clamp(pos + vel * dt, -maxVal, maxVal);
        if (Mathf.Abs(pos) < 0.005f && Mathf.Abs(vel) < 0.05f) { pos = 0f; vel = 0f; }
    }

    static void ApplyDelta(Transform bone, Vector3 eulerDeg, Vector3 rightAx, Vector3 upAx, Vector3 fwdAx)
    {
        if (bone == null) return;
        Quaternion q = Quaternion.AngleAxis(eulerDeg.z, fwdAx)
                     * Quaternion.AngleAxis(eulerDeg.x, rightAx)
                     * Quaternion.AngleAxis(eulerDeg.y, upAx);
        bone.rotation = q * bone.rotation;
    }
}
