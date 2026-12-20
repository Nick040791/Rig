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

    enum JointKind { Ball, Hinge }
    enum SwingRef { Right, Forward }

    /// One physics limb plus the recipe used to build its joint at the moment of death.
    sealed class RagdollLimb
    {
        public HumanBodyBones humanBone;
        public Transform bone;
        public Transform parent;
        public Transform child;
        public Rigidbody rb;
        public Collider col;
        public CharacterJoint joint;
        public JointKind kind;
        public SwingRef swingRef;
        public float twistLow, twistHigh, swing1, swing2;
        public float hingeMax;
        // Per-limb motion sampled from the animated pose, so the ragdoll inherits real limb momentum.
        public Vector3 prevPos, vel, angVel;
        public Quaternion prevRot;
        public bool sampled;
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

    /// Builds the articulated ragdoll bodies (rigidbodies + colliders) for any Humanoid character. Joints are
    /// NOT created here: they are created at the moment of death around the pose the body died in, so the
    /// hand-off from animation never pops against joint limits that were authored for a different pose.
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
        Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);

        // Hips: pelvis blob covering the hip sockets. Root of the ragdoll (no joint).
        AddLimb(HumanBodyBones.Hips, hips, null, null, mass: 16f, radius: 0.145f, extend: 0f, isSphere: false,
            JointKind.Ball, SwingRef.Right, 0f, 0f, 0f, 0f, 0f, capCenter: new Vector3(0f, 0.09f, 0f), capHeight: 0.34f);

        // Torso: one body spanning lumbar to neck.
        if (torsoParent != null)
            AddLimb(torsoBoneEnum, torsoParent, hips, B(HumanBodyBones.Neck), mass: 18f, radius: 0.15f, extend: 0f, isSphere: false,
                JointKind.Ball, SwingRef.Right, -24f, 24f, 32f, 24f, 0f, capCenter: new Vector3(0f, 0.08f, 0f), capHeight: 0.56f);

        var torsoOrHips = torsoParent != null ? torsoParent : hips;
        if (head != null)
            AddLimb(HumanBodyBones.Head, head, torsoOrHips, null, mass: 5.5f, radius: 0.115f, extend: 0f, isSphere: true,
                JointKind.Ball, SwingRef.Right, -40f, 40f, 38f, 30f, 0f);

        // Arms
        AddArm(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, torsoOrHips);
        AddArm(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, torsoOrHips);

        // Legs
        AddLeg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
        AddLeg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes);

        // Self collisions off (jitter-free), and never against the character controller.
        for (int i = 0; i < allRagdollColliders.Count; i++)
        {
            if (cc != null) Physics.IgnoreCollision(allRagdollColliders[i], cc, true);
            for (int j = i + 1; j < allRagdollColliders.Count; j++)
                Physics.IgnoreCollision(allRagdollColliders[i], allRagdollColliders[j], true);
        }

        SetRagdollPhysicsEnabled(false);
        ragdollBuilt = true;
    }

    void AddArm(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand, HumanBodyBones finger, Transform parent)
    {
        var u = anim.GetBoneTransform(upper);
        var l = anim.GetBoneTransform(lower);
        var h = anim.GetBoneTransform(hand);
        if (u == null || l == null) return;
        AddLimb(upper, u, parent, l, mass: 3.2f, radius: 0.066f, extend: 0f, isSphere: false,
            JointKind.Ball, SwingRef.Forward, -58f, 58f, 88f, 72f, 0f);
        AddLimb(lower, l, u, h, mass: 2.2f, radius: 0.054f, extend: 0f, isSphere: false,
            JointKind.Hinge, SwingRef.Right, 0f, 0f, 10f, 8f, hingeMax: 148f);
        if (h != null)
            AddLimb(hand, h, l, anim.GetBoneTransform(finger), mass: 0.7f, radius: 0.045f, extend: 0.02f, isSphere: false,
                JointKind.Ball, SwingRef.Right, -28f, 28f, 48f, 34f, 0f);
    }

    void AddLeg(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot, HumanBodyBones toes)
    {
        var u = anim.GetBoneTransform(upper);
        var l = anim.GetBoneTransform(lower);
        var f = anim.GetBoneTransform(foot);
        if (u == null || l == null) return;
        AddLimb(upper, u, hips, l, mass: 9f, radius: 0.092f, extend: 0f, isSphere: false,
            JointKind.Ball, SwingRef.Right, -32f, 32f, 78f, 36f, 0f);
        AddLimb(lower, l, u, f, mass: 5.5f, radius: 0.07f, extend: 0f, isSphere: false,
            JointKind.Hinge, SwingRef.Right, 0f, 0f, 8f, 6f, hingeMax: 142f);
        if (f != null)
            AddLimb(foot, f, l, anim.GetBoneTransform(toes), mass: 1.1f, radius: 0.05f, extend: 0.08f, isSphere: false,
                JointKind.Ball, SwingRef.Right, -18f, 18f, 38f, 22f, 0f);
    }

    static PhysicsMaterial ragdollMaterial;

    static PhysicsMaterial RagdollMaterial()
    {
        if (ragdollMaterial != null) return ragdollMaterial;
        ragdollMaterial = new PhysicsMaterial("RagdollFlesh")
        {
            dynamicFriction = 0.5f,
            staticFriction = 0.6f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Average,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        return ragdollMaterial;
    }

    void AddLimb(
        HumanBodyBones hBone, Transform tr, Transform parentTr, Transform childTr,
        float mass, float radius, float extend, bool isSphere,
        JointKind kind, SwingRef swingRef,
        float twistLow, float twistHigh, float swing1, float swing2, float hingeMax,
        Vector3? capCenter = null, float capHeight = 0f)
    {
        if (tr == null) return;

        var rb = tr.GetComponent<Rigidbody>();
        if (rb == null) rb = tr.gameObject.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearDamping = 0.25f;
        rb.angularDamping = 1.0f;
        rb.maxAngularVelocity = 9f;
        rb.maxDepenetrationVelocity = 2.5f;
        rb.solverIterations = 14;
        rb.solverVelocityIterations = 6;
        rb.sleepThreshold = 0.1f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = (hBone == HumanBodyBones.Hips || hBone == HumanBodyBones.Chest || hBone == HumanBodyBones.Spine || hBone == HumanBodyBones.Head)
            ? CollisionDetectionMode.ContinuousDynamic
            : CollisionDetectionMode.Discrete;

        Collider col = tr.GetComponent<Collider>();
        if (col == null)
        {
            if (isSphere)
            {
                var sc = tr.gameObject.AddComponent<SphereCollider>();
                sc.radius = radius;
                sc.center = new Vector3(0f, radius * 0.7f, 0f);
                col = sc;
            }
            else
            {
                // Bones in this rig run along local +Y towards their child, so a Y-aligned capsule that spans
                // bone->child follows the real limb length instead of a hard-coded guess.
                float len = childTr != null ? tr.InverseTransformPoint(childTr.position).magnitude : 0.2f;
                len += extend;
                var cap = tr.gameObject.AddComponent<CapsuleCollider>();
                cap.direction = 1;
                cap.radius = radius;
                if (capCenter.HasValue)
                {
                    cap.center = capCenter.Value;
                    cap.height = Mathf.Max(radius * 2.1f, capHeight);
                }
                else
                {
                    cap.center = new Vector3(0f, len * 0.5f, 0f);
                    cap.height = Mathf.Max(radius * 2.1f, len + radius * 0.9f);
                }
                col = cap;
            }
        }
        col.sharedMaterial = RagdollMaterial();

        var entry = new RagdollLimb
        {
            humanBone = hBone, bone = tr, parent = parentTr, child = childTr, rb = rb, col = col,
            kind = kind, swingRef = swingRef,
            twistLow = twistLow, twistHigh = twistHigh, swing1 = swing1, swing2 = swing2, hingeMax = hingeMax
        };
        limbs.Add(entry);
        limbByBone[hBone] = entry;
        allRagdollColliders.Add(col);
    }

    static Vector3 Perp(Vector3 preferred, Vector3 axis, Vector3 fallback)
    {
        Vector3 v = preferred - axis * Vector3.Dot(preferred, axis);
        if (v.sqrMagnitude < 0.02f) v = fallback - axis * Vector3.Dot(fallback, axis);
        return v.normalized;
    }

    /// Creates the joint for one limb around the CURRENT pose (joint zero == pose at death). Knees and elbows
    /// are true hinges whose axis comes from the actual limb geometry, with a one-sided flexion range.
    void CreateJoint(RagdollLimb l)
    {
        if (l.parent == null || l.bone == null) return;
        var parentRb = l.parent.GetComponent<Rigidbody>();
        if (parentRb == null) return;

        var old = l.bone.GetComponent<CharacterJoint>();
        if (old != null) DestroyImmediate(old);

        Vector3 right = transform.right;
        Vector3 fwd = transform.forward;
        Vector3 boneDir = l.child != null ? (l.child.position - l.bone.position) : l.bone.up;
        if (boneDir.sqrMagnitude < 1e-6f) boneDir = l.bone.up;
        boneDir.Normalize();

        Vector3 axisW, swingW;
        float lowT = l.twistLow, highT = l.twistHigh;
        if (l.kind == JointKind.Hinge)
        {
            Vector3 upperDir = (l.bone.position - l.parent.position).normalized;
            float flex = Vector3.Angle(upperDir, boneDir);
            Vector3 cr = Vector3.Cross(upperDir, boneDir);
            bool isLeg = l.humanBone == HumanBodyBones.LeftLowerLeg || l.humanBone == HumanBodyBones.RightLowerLeg;
            if (flex > 12f && cr.sqrMagnitude > 1e-4f)
                axisW = cr.normalized;
            else if (isLeg)
                axisW = right;
            else
                axisW = Mathf.Abs(Vector3.Dot(boneDir, right)) > 0.7f ? Vector3.Cross(boneDir, fwd).normalized : -right;
            axisW = Perp(axisW, boneDir, right);
            swingW = boneDir;
            lowT = -Mathf.Min(flex + 6f, 170f);
            highT = Mathf.Max(l.hingeMax - flex, 6f);
        }
        else
        {
            axisW = boneDir;
            Vector3 pref = l.swingRef == SwingRef.Forward ? fwd : right;
            Vector3 alt = l.swingRef == SwingRef.Forward ? Vector3.up : fwd;
            swingW = Perp(pref, boneDir, alt);
        }

        var j = l.bone.gameObject.AddComponent<CharacterJoint>();
        j.connectedBody = parentRb;
        j.enableCollision = false;
        j.axis = l.bone.InverseTransformDirection(axisW).normalized;
        j.swingAxis = l.bone.InverseTransformDirection(swingW).normalized;
        j.lowTwistLimit = new SoftJointLimit { limit = lowT };
        j.highTwistLimit = new SoftJointLimit { limit = highT };
        j.swing1Limit = new SoftJointLimit { limit = l.swing1 };
        j.swing2Limit = new SoftJointLimit { limit = l.swing2 };
        j.enableProjection = true;
        j.projectionDistance = 0.05f;
        j.projectionAngle = 15f;
        j.enablePreprocessing = false;
        l.joint = j;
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
            if (!active && l.joint != null)
            {
                DestroyImmediate(l.joint);
                l.joint = null;
            }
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

    /// Hands the character to the physics ragdoll: each limb inherits its own animated momentum, joints are built
    /// around the pose the body died in, and the hit impulse is spread over the body (struck limb, hips, torso)
    /// instead of whipping one limb. Muscle "brace" damping collapses the body, then a settle ramp calms it.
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
        for (int i = 0; i < limbs.Count; i++) CreateJoint(limbs[i]);

        // Per-limb velocity hand-off: root momentum plus each limb's own swing, so a sprinting death
        // pitches forward and a punch-recoil death rocks back instead of every limb getting one velocity.
        Vector3 rootVel = Vector3.ClampMagnitude(estimatedVelocity, 14f);
        for (int i = 0; i < limbs.Count; i++)
        {
            var l = limbs[i];
            if (l.rb == null || l.rb.isKinematic) continue;
            Vector3 local = l.sampled ? Vector3.ClampMagnitude(l.vel - estimatedVelocity, 5f) * 0.8f : Vector3.zero;
            l.rb.linearVelocity = rootVel + local;
            bool trunk = l.humanBone == HumanBodyBones.Hips || l.humanBone == HumanBodyBones.Chest || l.humanBone == HumanBodyBones.Spine;
            l.rb.angularVelocity = l.sampled ? Vector3.ClampMagnitude(l.angVel, 7f) * (trunk ? 0.2f : 0.45f) : Vector3.zero;
        }

        Vector3 dir = hitDir.sqrMagnitude > 0.001f ? hitDir.normalized : transform.forward;
        RagdollLimb target = FindNearestLimb(hitPoint, zone);
        float impulseMag = deathBallisticImpulse * Mathf.Clamp(damage / 80f, 0.75f, 1.6f);
        Vector3 impulseVec = (dir + Vector3.up * 0.12f).normalized * impulseMag;

        // Struck limb takes a point impulse (a little spin, capped to a believable speed change).
        if (target != null && target.rb != null)
        {
            Vector3 applyPt = hitPoint.sqrMagnitude > 0.001f ? hitPoint : target.bone.position;
            Vector3 jLimb = Vector3.ClampMagnitude(impulseVec * 0.28f, target.rb.mass * 4f);
            target.rb.AddForceAtPosition(jLimb, applyPt, ForceMode.Impulse);
        }
        // The rest rides through the trunk so the whole body is shoved, not just one limb.
        for (int pass = 0; pass < 2; pass++)
        {
            var bone = pass == 0 ? HumanBodyBones.Hips : (chest != null ? HumanBodyBones.Chest : HumanBodyBones.Spine);
            if (limbByBone.TryGetValue(bone, out var trunk) && trunk.rb != null)
                trunk.rb.AddForce(Vector3.ClampMagnitude(impulseVec * 0.26f, trunk.rb.mass * 2.2f), ForceMode.Impulse);
        }

        ragdollTime = 0f;
        ApplyRagdollDamping();
    }

    /// Applies a live physics kick to a dead ragdolled body when shot again.
    public void ApplyPostMortemBulletForce(Vector3 hitPoint, Vector3 hitDir, float force = 22f)
    {
        if (!ragdollActive || limbs.Count == 0) return;
        var limb = FindNearestLimb(hitPoint, HitZone.Body);
        if (limb != null && limb.rb != null)
        {
            limb.rb.WakeUp();
            limb.rb.AddForceAtPosition(Vector3.ClampMagnitude(hitDir.normalized * force, limb.rb.mass * 6f), hitPoint, ForceMode.Impulse);
            ragdollTime = Mathf.Min(ragdollTime, 1.2f); // a fresh hit re-excites a body that was settling
        }
    }

    float ragdollTime;

    /// Brace (first 0.45 s of high angular damping so limbs fold rather than whip), then a settle ramp that
    /// bleeds off residual jitter so the body comes to rest instead of twitching forever.
    void ApplyRagdollDamping()
    {
        float brace = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(ragdollTime / 0.45f));
        float settle = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((ragdollTime - 1.8f) / 2.2f));
        float ang = 1.0f + brace * 2.2f + settle * 3.2f;
        float lin = 0.25f + settle * 1.4f;
        for (int i = 0; i < limbs.Count; i++)
        {
            var rb = limbs[i].rb;
            if (rb == null || rb.isKinematic) continue;
            rb.angularDamping = ang;
            rb.linearDamping = lin;
        }
    }

    void FixedUpdate()
    {
        if (!ragdollActive) return;
        ragdollTime += Time.fixedDeltaTime;
        ApplyRagdollDamping();
    }

    void SampleLimbMotion(float dt)
    {
        float k = 1f - Mathf.Exp(-16f * dt);
        for (int i = 0; i < limbs.Count; i++)
        {
            var l = limbs[i];
            if (l.bone == null) continue;
            Vector3 p = l.bone.position;
            Quaternion r = l.bone.rotation;
            if (l.sampled)
            {
                l.vel = Vector3.Lerp(l.vel, (p - l.prevPos) / dt, k);
                Quaternion d = r * Quaternion.Inverse(l.prevRot);
                d.ToAngleAxis(out float ang, out Vector3 ax);
                if (ang > 180f) ang -= 360f;
                if (!float.IsNaN(ax.x) && !float.IsInfinity(ax.x))
                    l.angVel = Vector3.Lerp(l.angVel, ax * (ang * Mathf.Deg2Rad / dt), k);
            }
            l.prevPos = p;
            l.prevRot = r;
            l.sampled = true;
        }
    }

    /// Cleanly restores the character from ragdoll back to live animation on respawn.
    public void ResetFromRagdoll()
    {
        SetRagdollPhysicsEnabled(false);
        for (int i = 0; i < limbs.Count; i++) limbs[i].sampled = false;
        ragdollTime = 0f;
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
        if (ragdollBuilt) SampleLimbMotion(dt);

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
