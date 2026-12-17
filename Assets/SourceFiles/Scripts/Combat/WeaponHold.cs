using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Two-handed weapon hold + aim pose, driven by rotating the arm bones after the animation
/// has posed the body. Unity's humanoid IK pass does not land on this rig, so the arms are
/// solved directly: upper arm points at the target, then the forearm follows.
public class WeaponHold : MonoBehaviour
{
    public float blendSpeed = 9f;
    public float aimBlendSpeed = 10f;
    public float solveSharpness = 18f;      // higher = snappier arm correction

    Animator anim;
    PlayerCombat combat;
    Transform root;

    Transform upArmR, loArmR, handR, upArmL, loArmL, handL;
    Quaternion wristRestR = Quaternion.identity, wristRestL = Quaternion.identity;

    float aim;
    float weight;

    public float AimBlend => aim;

    void Awake()
    {
        anim = GetComponent<Animator>();
        if (anim == null) anim = GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        combat = GetComponentInParent<PlayerCombat>() ?? GetComponent<PlayerCombat>();
        root = combat != null ? combat.transform : transform;
    }

    void ResolveBones()
    {
        if (anim == null) return;
        upArmR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        loArmR = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        handR = anim.GetBoneTransform(HumanBodyBones.RightHand);
        upArmL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        if (upArmR != null && handR != null) wristRestR = Quaternion.Inverse(loArmR.rotation) * handR.rotation;
        if (loArmL != null && handL != null) wristRestL = Quaternion.Inverse(loArmL.rotation) * handL.rotation;
        loArmL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
    }

    void ResolveOwner()
    {
        // the model can Awake before it is parented to the player, so never cache a null here
        if (combat == null) combat = GetComponentInParent<PlayerCombat>() ?? GetComponent<PlayerCombat>();
        if (anim == null) anim = GetComponent<Animator>() ?? GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        if (combat != null && root == null) root = combat.transform;
    }

    void Update()
    {
        ResolveOwner();
        bool aimInput = false;
#if ENABLE_INPUT_SYSTEM
        var m = Mouse.current;
        var pad = Gamepad.current;
        if (m != null && m.rightButton.isPressed) aimInput = true;
        if (pad != null && pad.leftTrigger.isPressed) aimInput = true;
#else
        aimInput = Input.GetMouseButton(1);
#endif
        var me = combat != null ? combat.GetComponent<Combatant>() : null;
        bool alive = me == null || me.Alive;

        aim = Mathf.MoveTowards(aim, aimInput && alive ? 1f : 0f, aimBlendSpeed * Time.deltaTime);
        weight = Mathf.MoveTowards(weight, alive && combat != null && combat.HeldTransform != null ? 1f : 0f, blendSpeed * Time.deltaTime);
        // field of view lives in OverShoulderCamera so 1P/3P and aim do not fight
    }

    void LateUpdate()
    {
        ResolveOwner();
        if (combat == null || weight <= 0.02f) return;

        var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
        if (cam != null && cam.firstPerson) return;      // first person uses the camera viewmodel

        if (upArmR == null) ResolveBones();
        if (upArmR == null || handR == null) return;

        var spec = combat.Current;
        Vector3 grip = root.TransformPoint(Vector3.Lerp(spec.gripHip, spec.gripAim, aim));
        Vector3 support = root.TransformPoint(Vector3.Lerp(spec.supportHip, spec.supportAim, aim));

        // full correction every frame: the animator re-poses before LateUpdate, so this is stable
        // (a partial correction against a moving base is what made the arms twitch)
        float k = weight;

        SolveArm(upArmR, loArmR, handR, grip, k);
        // the support hand only joins the weapon while aiming; hip fire is one-handed.
        // For pistols (one-handed), keep the support hand weight low unless aiming.
        float supportK = k * aim;
        if (spec.name == "M1911")
            supportK *= Mathf.Lerp(0.25f, 1f, aim); // pistol: left hand mostly tucked at hip
        SolveArm(upArmL, loArmL, handL, support, supportK);

        // Hand first, weapon last: rotating the hand would otherwise drag the weapon with it,
        // which is why the pistol ended up pointing at the floor.
        var fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;

        if (handR != null && loArmR != null)
        {
            // straight wrist: the hand continues the forearm, only a roll about its own axis.
            // Using a captured rest offset was folding the wrist down.
            var wantR = loArmR.rotation * Quaternion.Euler(spec.wristFix) * Quaternion.Euler(0f, 0f, spec.handRoll);
            handR.rotation = Quaternion.Slerp(handR.rotation, wantR, k);
        }
        if (handL != null && loArmL != null && aim > 0.01f)
        {
            var wantL = loArmL.rotation * Quaternion.Euler(spec.supportWristFix) * Quaternion.Euler(0f, 0f, spec.supportRoll);
            handL.rotation = Quaternion.Slerp(handL.rotation, wantL, k * aim);
        }

        var weapon = combat.HeldTransform;
        if (weapon != null)
        {
            weapon.localPosition = spec.mountPos;   // mount sliders must move it live, not only at equip
            var wantWeapon = Quaternion.LookRotation(fwd, Vector3.up)
                             * Quaternion.Euler(Mathf.Lerp(spec.hipTilt, 0f, aim), 0f, 0f)
                             * Quaternion.Euler(spec.mountEuler);
            weapon.rotation = Quaternion.Slerp(weapon.rotation, wantWeapon, k);
        }
    }

    void SolveArm(Transform upper, Transform lower, Transform hand, Vector3 target, float k)
    {
        if (upper == null || lower == null || hand == null || k <= 0f) return;

        // upper arm: swing so the arm points at the target
        var haveUpper = (hand.position - upper.position).normalized;
        var wantUpper = (target - upper.position).normalized;
        if (haveUpper.sqrMagnitude > 0.001f && wantUpper.sqrMagnitude > 0.001f)
        {
            var delta = Quaternion.FromToRotation(haveUpper, wantUpper);
            upper.rotation = Quaternion.Slerp(upper.rotation, delta * upper.rotation, k);
        }

        // forearm: point the hand at the target from the elbow's new spot
        var haveLower = (hand.position - lower.position).normalized;
        var wantLower = (target - lower.position).normalized;
        if (haveLower.sqrMagnitude > 0.001f && wantLower.sqrMagnitude > 0.001f)
        {
            var delta2 = Quaternion.FromToRotation(haveLower, wantLower);
            lower.rotation = Quaternion.Slerp(lower.rotation, delta2 * lower.rotation, k);
        }
    }
}
