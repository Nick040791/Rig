using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// Deterministically authors Nicholas's tactical Humanoid .anim suite under Assets/Animations/Tactical/:
/// - Anatomically calibrated two-handed weapon holds, ADS, sprint & recoil clips (eliminating -1.64/-2.27 clavicle over-rotation)
/// - Athletic Crouch Idle + 8-directional foot-planted Crouch Walk cycles
/// - Low Cover & High Cover left/right stances + cover wall-strafe clips
public static class TacticalAnimationAuthoring
{
    public const string OutDir = "Assets/Animations/Tactical";
    const string RigPath = "Assets/Characters/NicholasTactical/Nicholas_Tactical_Rigged.fbx";
    const string K = "Assets/Kevin Iglesias/Human Animations/Animations/";

    // Calibrated weapon pocket geometry (within comfortable 82-86% cross-chest reach for both arms)
    public static readonly Vector3 P90HipOffset3P = new Vector3(0.115f, 0.065f, 0.225f);
    public static readonly Vector3 P90AdsOffset3P = new Vector3(0.105f, 0.225f, 0.215f);
    public static readonly Vector3 M1911HipOffset3P = new Vector3(0.065f, 0.065f, 0.255f);
    public static readonly Vector3 M1911AdsOffset3P = new Vector3(0.055f, 0.225f, 0.315f);

    [MenuItem("Tools/Nicholas/Author Tactical Animations")]
    public static string Run()
    {
        EnsureFolder("Assets", "Animations");
        EnsureFolder("Assets/Animations", "Tactical");

        var idleSrc = LoadClip(K + "Male/Idles/HumanM@MilitaryIdle01.fbx");
        var walkFwdSrc = LoadClip(K + "Male/Movement/Walk/HumanM@Walk01_Forward.fbx");
        var runFwdSrc = LoadClip(K + "Male/Movement/Run/HumanM@Run01_Forward.fbx");
        var gripSrc = LoadClip(K + "Masked Poses/Human@ObjectGripHands01.fbx")
                      ?? LoadClip(K + "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx");

        if (idleSrc == null || walkFwdSrc == null || runFwdSrc == null)
            return "ERROR: Missing source HumanM clips";

        var tempScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        var prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(tempScene);

        int authored = 0;
        try
        {
            var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, tempScene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var anim = go.GetComponentInChildren<Animator>(true);
            anim.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            using var hph = new HumanPoseHandler(anim.avatar, anim.transform);

            // Capture closed-hand grip finger muscles (indices 55..94)
            float[] gripFingers = new float[40];
            if (gripSrc != null)
            {
                gripSrc.SampleAnimation(anim.gameObject, 0f);
                var gPose = new HumanPose();
                hph.GetHumanPose(ref gPose);
                for (int i = 0; i < 40; i++)
                    gripFingers[i] = Mathf.Clamp(gPose.muscles[55 + i], -1.2f, 1.0f);
            }

            // 1. Author Two-Handed Weapon Ready, ADS, Fire & Sprint Clips
            var p90Spec = BuildP90Spec();
            var m1911Spec = BuildM1911Spec();

            AuthorWeaponPoseClip(OutDir + "/P90_Ready.anim", idleSrc, anim, hph, gripFingers, p90Spec, P90HipOffset3P, false, 2.5f, 0f, 0f); authored++;
            AuthorWeaponPoseClip(OutDir + "/P90_Aim.anim", idleSrc, anim, hph, gripFingers, p90Spec, P90AdsOffset3P, true, 0f, 0f, 0f); authored++;
            AuthorWeaponFireClip(OutDir + "/P90_Fire.anim", idleSrc, anim, hph, gripFingers, p90Spec, P90AdsOffset3P, 0.18f, 0.022f, 3.2f); authored++;

            AuthorWeaponPoseClip(OutDir + "/M1911_Ready.anim", idleSrc, anim, hph, gripFingers, m1911Spec, M1911HipOffset3P, false, 3.0f, 0f, 0f); authored++;
            AuthorWeaponPoseClip(OutDir + "/M1911_Aim.anim", idleSrc, anim, hph, gripFingers, m1911Spec, M1911AdsOffset3P, true, 0f, 0f, 0f); authored++;
            AuthorWeaponFireClip(OutDir + "/M1911_Fire.anim", idleSrc, anim, hph, gripFingers, m1911Spec, M1911AdsOffset3P, 0.22f, 0.028f, 6.2f); authored++;

            AuthorSprintWeaponClip(OutDir + "/Weapon_Sprint.anim", runFwdSrc, anim, hph, gripFingers, p90Spec); authored++;

            // 2. Author Athletic Crouch Idle
            AuthorCrouchIdleClip(OutDir + "/Crouch_Idle.anim", idleSrc, anim, hph, gripFingers, -0.32f, 14f, 10f, 10f); authored++;

            // 3. Author 8-Directional Foot-Planted Crouch Walk Clips
            string[] dirs = {
                "Forward", "Backward", "Left", "Right",
                "ForwardLeft", "ForwardRight", "BackwardLeft", "BackwardRight"
            };
            foreach (var d in dirs)
            {
                var wClip = LoadClip(K + $"Male/Movement/Walk/HumanM@Walk01_{d}.fbx");
                if (wClip != null)
                {
                    AuthorCrouchWalkClip(OutDir + $"/CrouchWalk_{d}.anim", wClip, anim, hph, gripFingers, -0.30f, 0.74f, 13f, 9f, 0f);
                    authored++;
                }
            }

            // 4. Author Low Cover & High Cover Stances + Wall-Strafe Clips
            AuthorCoverIdleClip(OutDir + "/CoverLow_Left.anim", idleSrc, anim, hph, gripFingers, lowCover: true, faceRight: false); authored++;
            AuthorCoverIdleClip(OutDir + "/CoverLow_Right.anim", idleSrc, anim, hph, gripFingers, lowCover: true, faceRight: true); authored++;
            AuthorCoverIdleClip(OutDir + "/CoverHigh_Left.anim", idleSrc, anim, hph, gripFingers, lowCover: false, faceRight: false); authored++;
            AuthorCoverIdleClip(OutDir + "/CoverHigh_Right.anim", idleSrc, anim, hph, gripFingers, lowCover: false, faceRight: true); authored++;

            var walkLeft = LoadClip(K + "Male/Movement/Walk/HumanM@Walk01_Left.fbx");
            var walkRight = LoadClip(K + "Male/Movement/Walk/HumanM@Walk01_Right.fbx");
            if (walkLeft != null && walkRight != null)
            {
                AuthorCrouchWalkClip(OutDir + "/CoverLow_MoveLeft.anim", walkLeft, anim, hph, gripFingers, -0.33f, 0.68f, 15f, 11f, -24f); authored++;
                AuthorCrouchWalkClip(OutDir + "/CoverLow_MoveRight.anim", walkRight, anim, hph, gripFingers, -0.33f, 0.68f, 15f, 11f, 24f); authored++;
                AuthorCrouchWalkClip(OutDir + "/CoverHigh_MoveLeft.anim", walkLeft, anim, hph, gripFingers, -0.08f, 0.78f, 6f, 5f, -26f); authored++;
                AuthorCrouchWalkClip(OutDir + "/CoverHigh_MoveRight.anim", walkRight, anim, hph, gripFingers, -0.08f, 0.78f, 6f, 5f, 26f); authored++;
            }
        }
        finally
        {
            if (prevActive.IsValid()) SceneManager.SetActiveScene(prevActive);
            EditorSceneManager.CloseScene(tempScene, true);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return $"Authored {authored} tactical humanoid .anim clips in {OutDir}";
    }

    struct SpecData
    {
        public Vector3 sightCanonical, gripInHand, gripCanonical, gripEulerOffset;
        public Vector3 supportInHand, supportCanonical, supportEulerOffset;
        public bool isPistol;
    }

    static SpecData BuildP90Spec() => new SpecData
    {
        sightCanonical = new Vector3(-0.0019f, 0.1640f, 0.0149f),
        gripInHand = new Vector3(-0.018f, 0.024f, 0.068f),
        gripCanonical = new Vector3(-0.001f, -0.024f, -0.032f),
        gripEulerOffset = new Vector3(12f, 0f, 0f),
        supportInHand = new Vector3(0.014f, 0.020f, 0.062f),
        supportCanonical = new Vector3(-0.006f, -0.028f, 0.062f),
        supportEulerOffset = new Vector3(14f, 12f, -8f),
        isPistol = false
    };

    static SpecData BuildM1911Spec() => new SpecData
    {
        sightCanonical = new Vector3(0.0087f, 0.0952f, -0.0341f),
        gripInHand = new Vector3(-0.018f, 0.020f, 0.068f),
        gripCanonical = new Vector3(0.0087f, -0.004f, -0.036f),
        gripEulerOffset = new Vector3(14f, 0f, 0f),
        supportInHand = new Vector3(0.018f, 0.018f, 0.064f),
        supportCanonical = new Vector3(-0.004f, -0.010f, -0.020f),
        supportEulerOffset = new Vector3(14f, 22f, -10f),
        isPistol = true
    };

    static void AuthorWeaponPoseClip(
        string outPath, AnimationClip template, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, SpecData spec, Vector3 offsetFromUpperChest, bool isAds,
        float muzzleDownDeg, float extraYawDeg, float extraRollDeg)
    {
        float duration = 2.0f;
        int samples = 41;
        var frames = new FramePose[samples];

        var upperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
        var lShoulder = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
        var rShoulder = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
        var lUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var lLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var rUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var rLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            float tTemplate = u * template.length;
            template.SampleAnimation(anim.gameObject, tTemplate);

            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);

            // Clean anatomical torso & clavicle baseline (never exceeding [-0.55, +0.20])
            float breath = Mathf.Sin(u * Mathf.PI * 2f) * (isAds ? 0.003f : 0.006f);
            SetMuscle(hp.muscles, "Spine Front-Back", isAds ? -0.16f : -0.12f);
            SetMuscle(hp.muscles, "Spine Left-Right", 0f);
            SetMuscle(hp.muscles, "Spine Twist Left-Right", spec.isPistol ? 0.03f : 0.08f);
            SetMuscle(hp.muscles, "Chest Front-Back", isAds ? -0.16f : -0.12f);
            SetMuscle(hp.muscles, "Chest Left-Right", 0.02f);
            SetMuscle(hp.muscles, "Chest Twist Left-Right", spec.isPistol ? 0.05f : 0.14f);
            SetMuscle(hp.muscles, "UpperChest Front-Back", -0.04f);
            SetMuscle(hp.muscles, "UpperChest Twist Left-Right", spec.isPistol ? 0.02f : 0.06f);

            // Anatomically balanced scapulohumeral protraction (eliminates the -1.40 / -1.64 / -2.27 bug!)
            SetMuscle(hp.muscles, "Left Shoulder Down-Up", isAds ? -0.08f : -0.14f);
            SetMuscle(hp.muscles, "Left Shoulder Front-Back", isAds ? -0.46f : -0.36f);
            SetMuscle(hp.muscles, "Right Shoulder Down-Up", isAds ? -0.08f : -0.12f);
            SetMuscle(hp.muscles, "Right Shoulder Front-Back", isAds ? -0.44f : -0.36f);

            // Relaxed starting arm seed before analytical two-bone IK
            SetMuscle(hp.muscles, "Left Arm Down-Up", isAds ? 0.05f : -0.15f);
            SetMuscle(hp.muscles, "Left Arm Front-Back", 0.35f);
            SetMuscle(hp.muscles, "Left Arm Twist In-Out", 0.08f);
            SetMuscle(hp.muscles, "Right Arm Down-Up", isAds ? 0.02f : -0.18f);
            SetMuscle(hp.muscles, "Right Arm Front-Back", 0.25f);
            SetMuscle(hp.muscles, "Right Arm Twist In-Out", 0.05f);

            ApplyFingers(hp.muscles, gripFingers);
            hph.SetHumanPose(ref hp);

            Quaternion canonRot = Quaternion.Euler(muzzleDownDeg, extraYawDeg, extraRollDeg);
            Vector3 anchor = upperChest.position + new Vector3(offsetFromUpperChest.x, offsetFromUpperChest.y + breath, offsetFromUpperChest.z);
            Vector3 weaponRoot = isAds
                ? anchor - canonRot * spec.sightCanonical
                : anchor - canonRot * spec.gripCanonical;

            SolveTwoHandedWeaponOnRig(spec, weaponRoot, canonRot, lShoulder, rShoulder, lUpper, lLower, lHand, rUpper, rLower, rHand);

            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        WriteHumanoidClip(outPath, template, frames, loop: true);
    }

    static void AuthorWeaponFireClip(
        string outPath, AnimationClip template, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, SpecData spec, Vector3 adsOffset,
        float duration, float kickBack, float kickPitchDeg)
    {
        int samples = 15;
        var frames = new FramePose[samples];

        var upperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
        var lShoulder = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
        var rShoulder = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
        var lUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var lLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var rUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var rLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        template.SampleAnimation(anim.gameObject, 0f);
        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            // Fast impulse peaking at u = 0.18, critically damped return to 0 at u = 1
            float env = u < 0.18f
                ? Mathf.Sin((u / 0.18f) * Mathf.PI * 0.5f)
                : Mathf.Pow(1f - (u - 0.18f) / 0.82f, 2.1f);

            var hp = new HumanPose();
            template.SampleAnimation(anim.gameObject, 0f);
            hph.GetHumanPose(ref hp);

            SetMuscle(hp.muscles, "Spine Front-Back", -0.16f + env * 0.04f);
            SetMuscle(hp.muscles, "Chest Front-Back", -0.16f + env * 0.06f);
            SetMuscle(hp.muscles, "Chest Twist Left-Right", (spec.isPistol ? 0.05f : 0.14f) - env * 0.04f);
            SetMuscle(hp.muscles, "Left Shoulder Down-Up", -0.08f);
            SetMuscle(hp.muscles, "Left Shoulder Front-Back", -0.46f + env * 0.06f);
            SetMuscle(hp.muscles, "Right Shoulder Down-Up", -0.08f);
            SetMuscle(hp.muscles, "Right Shoulder Front-Back", -0.44f + env * 0.10f);
            SetMuscle(hp.muscles, "Left Arm Down-Up", 0.05f);
            SetMuscle(hp.muscles, "Left Arm Front-Back", 0.35f);
            SetMuscle(hp.muscles, "Right Arm Down-Up", 0.02f);
            SetMuscle(hp.muscles, "Right Arm Front-Back", 0.25f);
            ApplyFingers(hp.muscles, gripFingers);
            hph.SetHumanPose(ref hp);

            Quaternion canonRot = Quaternion.Euler(-kickPitchDeg * env, 0f, 0f);
            Vector3 anchor = upperChest.position + adsOffset + new Vector3(0f, 0.004f * env, -kickBack * env);
            Vector3 weaponRoot = anchor - canonRot * spec.sightCanonical;

            SolveTwoHandedWeaponOnRig(spec, weaponRoot, canonRot, lShoulder, rShoulder, lUpper, lLower, lHand, rUpper, rLower, rHand);

            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        WriteHumanoidClip(outPath, template, frames, loop: false);
    }

    static void AuthorSprintWeaponClip(
        string outPath, AnimationClip runSrc, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, SpecData spec)
    {
        float duration = runSrc.length;
        int samples = Mathf.Max(21, Mathf.RoundToInt(duration * 30f) + 1);
        var frames = new FramePose[samples];

        var upperChest = anim.GetBoneTransform(HumanBodyBones.UpperChest);
        var lShoulder = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
        var rShoulder = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
        var lUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var lLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var rUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var rLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            runSrc.SampleAnimation(anim.gameObject, u * duration);
            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);

            float phase = u * Mathf.PI * 2f;
            SetMuscle(hp.muscles, "Left Shoulder Down-Up", -0.16f);
            SetMuscle(hp.muscles, "Left Shoulder Front-Back", -0.34f + Mathf.Sin(phase) * 0.08f);
            SetMuscle(hp.muscles, "Right Shoulder Down-Up", -0.14f);
            SetMuscle(hp.muscles, "Right Shoulder Front-Back", -0.32f - Mathf.Sin(phase) * 0.08f);
            ApplyFingers(hp.muscles, gripFingers);
            hph.SetHumanPose(ref hp);

            Vector3 sway = new Vector3(Mathf.Cos(phase) * 0.022f, -Mathf.Abs(Mathf.Sin(phase)) * 0.024f, 0f);
            Quaternion canonRot = Quaternion.Euler(16f + Mathf.Sin(phase * 2f) * 3.5f, -28f + Mathf.Cos(phase) * 5f, 12f);
            Vector3 anchor = upperChest.position + new Vector3(0.085f, 0.020f, 0.205f) + sway;
            Vector3 weaponRoot = anchor - canonRot * spec.gripCanonical;

            SolveTwoHandedWeaponOnRig(spec, weaponRoot, canonRot, lShoulder, rShoulder, lUpper, lLower, lHand, rUpper, rLower, rHand);

            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        WriteHumanoidClip(outPath, runSrc, frames, loop: true);
    }

    static void AuthorCrouchIdleClip(
        string outPath, AnimationClip idleSrc, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, float pelvisDrop, float spinePitch, float chestPitch, float stanceYaw)
    {
        float duration = 2.4f;
        int samples = 49;
        var frames = new FramePose[samples];

        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
        var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
        var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var lUpLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var lLoLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        var rUpLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        var rLoLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        var rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

        idleSrc.SampleAnimation(anim.gameObject, 0f);
        float baseLeftFootY = lFoot.position.y;
        float baseRightFootY = rFoot.position.y;

        // Balanced staggered tactical crouch base: left foot slightly forward, right foot back
        Vector3 leftFootTarget = new Vector3(-0.135f, baseLeftFootY, 0.135f);
        Vector3 rightFootTarget = new Vector3(0.145f, baseRightFootY, -0.145f);
        Quaternion leftFootRot = Quaternion.Euler(0f, -6f, 0f) * lFoot.rotation;
        Quaternion rightFootRot = Quaternion.Euler(0f, 18f, 0f) * rFoot.rotation;

        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            idleSrc.SampleAnimation(anim.gameObject, (u * idleSrc.length) % idleSrc.length);

            float breath = Mathf.Sin(u * Mathf.PI * 2f) * 0.008f;
            hips.position += new Vector3(0.01f, pelvisDrop + breath, -0.035f);
            hips.rotation = Quaternion.Euler(0f, stanceYaw, 0f) * hips.rotation;

            RotateWorldPitchYaw(spine, spinePitch, -stanceYaw * 0.35f);
            RotateWorldPitchYaw(chest, chestPitch, -stanceYaw * 0.45f);
            RotateWorldPitchYaw(neck, -(spinePitch + chestPitch) * 0.45f, -stanceYaw * 0.10f);
            RotateWorldPitchYaw(head, -(spinePitch + chestPitch) * 0.45f, -stanceYaw * 0.10f);

            Vector3 kneePoleL = (Vector3.forward + Vector3.left * 0.22f).normalized;
            Vector3 kneePoleR = (Vector3.forward + Vector3.right * 0.30f + Vector3.down * 0.15f).normalized;
            SolveLegTwoBone(lUpLeg, lLoLeg, lFoot, leftFootTarget, kneePoleL);
            SolveLegTwoBone(rUpLeg, rLoLeg, rFoot, rightFootTarget, kneePoleR);
            lFoot.rotation = leftFootRot;
            rFoot.rotation = rightFootRot;

            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        WriteHumanoidClip(outPath, idleSrc, frames, loop: true);
    }

    static void AuthorCrouchWalkClip(
        string outPath, AnimationClip walkSrc, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, float pelvisDrop, float strideScale,
        float spinePitch, float chestPitch, float extraTorsoYaw)
    {
        float duration = walkSrc.length;
        int samples = Mathf.Max(25, Mathf.RoundToInt(duration * 30f) + 1);
        var frames = new FramePose[samples];

        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
        var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
        var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var lUpLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var lLoLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        var rUpLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        var rLoLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        var rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

        // Pre-scan minimum ankle height across cycle so stance phase plants cleanly on floor
        float minFootY = float.PositiveInfinity;
        float sumHipsY = 0f;
        for (int s = 0; s < samples; s++)
        {
            walkSrc.SampleAnimation(anim.gameObject, ((float)s / (samples - 1)) * duration);
            minFootY = Mathf.Min(minFootY, Mathf.Min(lFoot.position.y, rFoot.position.y));
            sumHipsY += hips.position.y;
        }
        float meanHipsY = sumHipsY / samples;

        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            walkSrc.SampleAnimation(anim.gameObject, u * duration);

            // Tame excessive strafe spine corkscrew before solving legs
            var preHp = new HumanPose();
            hph.GetHumanPose(ref preHp);
            int spineTwistIdx = MuscleIdx("Spine Twist Left-Right");
            if (spineTwistIdx >= 0)
                preHp.muscles[spineTwistIdx] = Mathf.Clamp(preHp.muscles[spineTwistIdx] * 0.45f, -0.50f, 0.50f);
            ClampShoulderMuscles(preHp.muscles);
            hph.SetHumanPose(ref preHp);

            Vector3 srcLFoot = lFoot.position;
            Vector3 srcRFoot = rFoot.position;
            Quaternion srcLRot = lFoot.rotation;
            Quaternion srcRRot = rFoot.rotation;

            // Compress XZ foot stride around character center & keep stance feet glued to floor
            float lClearance = Mathf.Max(0f, srcLFoot.y - minFootY) * 0.62f;
            float rClearance = Mathf.Max(0f, srcRFoot.y - minFootY) * 0.62f;
            Vector3 wantLFoot = new Vector3(Mathf.Min(-0.085f, srcLFoot.x * 0.92f), minFootY + lClearance, srcLFoot.z * strideScale);
            Vector3 wantRFoot = new Vector3(Mathf.Max(0.085f, srcRFoot.x * 0.92f), minFootY + rClearance, srcRFoot.z * strideScale);

            // Smooth low stealth glide: dampen vertical pelvis bounce to 45% + drop by pelvisDrop
            float hipBounce = (hips.position.y - meanHipsY) * 0.45f;
            hips.position = new Vector3(hips.position.x * 0.80f, meanHipsY + hipBounce + pelvisDrop, hips.position.z * 0.75f - 0.025f);

            RotateWorldPitchYaw(spine, spinePitch, extraTorsoYaw * 0.45f);
            RotateWorldPitchYaw(chest, chestPitch, extraTorsoYaw * 0.55f);
            RotateWorldPitchYaw(neck, -(spinePitch + chestPitch) * 0.45f, -extraTorsoYaw * 0.35f);
            RotateWorldPitchYaw(head, -(spinePitch + chestPitch) * 0.45f, -extraTorsoYaw * 0.35f);

            Vector3 kneePoleL = (Vector3.forward + Vector3.left * 0.24f).normalized;
            Vector3 kneePoleR = (Vector3.forward + Vector3.right * 0.24f).normalized;
            SolveLegTwoBone(lUpLeg, lLoLeg, lFoot, wantLFoot, kneePoleL);
            SolveLegTwoBone(rUpLeg, rLoLeg, rFoot, wantRFoot, kneePoleR);
            lFoot.rotation = Quaternion.Slerp(srcLRot, Quaternion.Euler(0f, srcLRot.eulerAngles.y, 0f) * Quaternion.Inverse(Quaternion.Euler(0f, srcLRot.eulerAngles.y, 0f)) * srcLRot, 1f);
            rFoot.rotation = srcRRot;

            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        // Enforce exact first/last frame equality for zero-pop seamless cycle
        frames[samples - 1] = frames[0].AtTime(duration);
        WriteHumanoidClip(outPath, walkSrc, frames, loop: true);
    }

    static void AuthorCoverIdleClip(
        string outPath, AnimationClip idleSrc, Animator anim, HumanPoseHandler hph,
        float[] gripFingers, bool lowCover, bool faceRight)
    {
        float duration = 2.4f;
        int samples = 49;
        var frames = new FramePose[samples];

        float sgn = faceRight ? 1f : -1f; // +1 = facing right along cover wall, -1 = facing left
        float pelvisDrop = lowCover ? -0.35f : -0.07f;
        float bodyYaw = sgn * (lowCover ? 32f : 36f);
        float spinePitch = lowCover ? 15f : 5f;
        float chestPitch = lowCover ? 11f : 4f;

        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
        var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
        var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var lUpLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var lLoLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        var rUpLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        var rLoLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        var rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

        idleSrc.SampleAnimation(anim.gameObject, 0f);
        float baseLFootY = lFoot.position.y;
        float baseRFootY = rFoot.position.y;

        Quaternion yawRot = Quaternion.Euler(0f, bodyYaw, 0f);
        Vector3 leftFootPos = yawRot * new Vector3(-0.14f, 0f, faceRight ? 0.11f : -0.08f) + Vector3.up * baseLFootY;
        Vector3 rightFootPos = yawRot * new Vector3(0.14f, 0f, faceRight ? -0.08f : 0.11f) + Vector3.up * baseRFootY;
        Quaternion baseLRot = yawRot * lFoot.rotation;
        Quaternion baseRRot = yawRot * rFoot.rotation;

        for (int s = 0; s < samples; s++)
        {
            float u = (float)s / (samples - 1);
            idleSrc.SampleAnimation(anim.gameObject, (u * idleSrc.length) % idleSrc.length);

            float breath = Mathf.Sin(u * Mathf.PI * 2f) * 0.006f;
            hips.position += new Vector3(sgn * 0.03f, pelvisDrop + breath, -0.04f);
            hips.rotation = yawRot * hips.rotation;

            RotateWorldPitchYaw(spine, spinePitch, sgn * 4f);
            RotateWorldPitchYaw(chest, chestPitch, sgn * 6f);
            RotateWorldPitchYaw(neck, -(spinePitch + chestPitch) * 0.45f, -sgn * 14f);
            RotateWorldPitchYaw(head, -(spinePitch + chestPitch) * 0.45f, -sgn * 16f);

            Vector3 poleFwd = yawRot * Vector3.forward;
            Vector3 poleRight = yawRot * Vector3.right;
            SolveLegTwoBone(lUpLeg, lLoLeg, lFoot, leftFootPos, (poleFwd - poleRight * 0.25f).normalized);
            SolveLegTwoBone(rUpLeg, rLoLeg, rFoot, rightFootPos, (poleFwd + poleRight * 0.25f).normalized);
            lFoot.rotation = baseLRot;
            rFoot.rotation = baseRRot;

            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);
            ApplyFingers(hp.muscles, gripFingers);
            ClampShoulderMuscles(hp.muscles);
            frames[s] = FramePose.From(u * duration, hp);
        }

        frames[samples - 1] = frames[0].AtTime(duration);
        WriteHumanoidClip(outPath, idleSrc, frames, loop: true);
    }

    static void SolveTwoHandedWeaponOnRig(
        SpecData spec, Vector3 weaponRootPos, Quaternion canonRot,
        Transform lShoulder, Transform rShoulder,
        Transform lUpper, Transform lLower, Transform lHand,
        Transform rUpper, Transform rLower, Transform rHand)
    {
        Quaternion rightGripFrame = canonRot * Quaternion.Euler(spec.gripEulerOffset);
        Quaternion wantRightHandRot = rightGripFrame * Quaternion.Inverse(TacticalCharacterAnimation.HandMountFix);
        Vector3 gripWorld = weaponRootPos + canonRot * spec.gripCanonical;
        Vector3 wantRightHandPos = gripWorld - rightGripFrame * spec.gripInHand;

        Quaternion leftSupportFrame = canonRot * Quaternion.Euler(spec.supportEulerOffset);
        Quaternion wantLeftHandRot = leftSupportFrame * TacticalCharacterAnimation.LeftHandFromCanonical;
        Vector3 supportWorld = weaponRootPos + canonRot * spec.supportCanonical;
        Vector3 wantLeftHandPos = supportWorld - leftSupportFrame * spec.supportInHand;

        // Scapulohumeral clavicle steering (~18% of arm reach angle, clamped to 16 deg)
        SteerClavicle(rShoulder, rUpper, wantRightHandPos, 0.16f, 14f);
        SteerClavicle(lShoulder, lUpper, wantLeftHandPos, 0.22f, 16f);

        Vector3 rPole = (Vector3.right * 0.48f + Vector3.down * 1.0f - Vector3.forward * 0.28f).normalized;
        Vector3 lPole = (Vector3.left * 0.42f + Vector3.down * 1.0f - Vector3.forward * 0.22f).normalized;

        SolveArmTwistSafe(rUpper, rLower, rHand, wantRightHandPos, rPole, isLeft: false);
        rHand.rotation = wantRightHandRot;

        SolveArmTwistSafe(lUpper, lLower, lHand, wantLeftHandPos, lPole, isLeft: true);
        lHand.rotation = wantLeftHandRot;
    }

    static void SteerClavicle(Transform shoulder, Transform upperArm, Vector3 handTarget, float gain, float maxDeg)
    {
        if (shoulder == null || upperArm == null) return;
        Vector3 curDir = (upperArm.position - shoulder.position).normalized;
        Vector3 toHand = (handTarget - shoulder.position);
        if (toHand.sqrMagnitude < 0.001f) return;
        // Blend slightly toward the hand direction, mostly horizontal protraction + slight depression
        Vector3 goalDir = Vector3.Slerp(curDir, toHand.normalized, gain);
        goalDir.y = Mathf.Min(goalDir.y, curDir.y + 0.03f); // prevent upward shoulder shrug into hood!
        goalDir.Normalize();
        Quaternion delta = Quaternion.FromToRotation(curDir, goalDir);
        delta.ToAngleAxis(out float ang, out Vector3 axis);
        if (ang > 180f) ang -= 360f;
        ang = Mathf.Clamp(ang, -maxDeg, maxDeg);
        shoulder.rotation = Quaternion.AngleAxis(ang, axis) * shoulder.rotation;
    }

    /// Analytical two-bone arm IK that explicitly constructs bone frames from the elbow bend plane
    /// instead of raw FromToRotation from arbitrary posed axes (prevents humerus candy-wrapper roll).
    static void SolveArmTwistSafe(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 poleHint, bool isLeft)
    {
        Vector3 a = upper.position;
        Vector3 b = lower.position;
        Vector3 c = hand.position;
        float l1 = Vector3.Distance(a, b);
        float l2 = Vector3.Distance(b, c);
        if (l1 < 0.001f || l2 < 0.001f) return;

        Vector3 toTarget = target - a;
        float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(l1 - l2) + 0.01f, (l1 + l2) * 0.985f);
        Vector3 dir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : Vector3.forward;

        Vector3 pole = Vector3.ProjectOnPlane(poleHint, dir);
        if (pole.sqrMagnitude < 0.0001f) pole = Vector3.ProjectOnPlane(Vector3.down, dir);
        pole.Normalize();

        float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
        Vector3 elbowPos = a + (dir * cosA + pole * sinA) * l1;
        Vector3 endPos = a + dir * dist;

        Vector3 wantUpperAxis = (elbowPos - a).normalized;
        Vector3 curUpperAxis = (b - a).normalized;
        Quaternion swingU = Quaternion.FromToRotation(curUpperAxis, wantUpperAxis);
        upper.rotation = swingU * upper.rotation;

        // Align humerus dorsal (+Z on Nicholas rig points Up in T-pose) smoothly away from elbow pole to prevent axial twist
        Vector3 curUpZ = upper.forward;
        Vector3 wantUpZ = Vector3.ProjectOnPlane(-pole + Vector3.up * 0.65f, wantUpperAxis);
        if (wantUpZ.sqrMagnitude > 0.001f)
        {
            wantUpZ.Normalize();
            Vector3 projCur = Vector3.ProjectOnPlane(curUpZ, wantUpperAxis);
            if (projCur.sqrMagnitude > 0.001f)
            {
                float twistErr = Vector3.SignedAngle(projCur.normalized, wantUpZ, wantUpperAxis);
                twistErr = Mathf.Clamp(twistErr, -35f, 35f);
                upper.rotation = Quaternion.AngleAxis(twistErr * 0.65f, wantUpperAxis) * upper.rotation;
            }
        }

        Vector3 bNew = lower.position;
        Vector3 cNew = hand.position;
        Vector3 curLowerAxis = (cNew - bNew).normalized;
        Vector3 wantLowerAxis = (endPos - bNew).normalized;
        if (curLowerAxis.sqrMagnitude > 0.0001f && wantLowerAxis.sqrMagnitude > 0.0001f)
        {
            Quaternion swingL = Quaternion.FromToRotation(curLowerAxis, wantLowerAxis);
            lower.rotation = swingL * lower.rotation;
        }
    }

    static void SolveLegTwoBone(Transform upperLeg, Transform lowerLeg, Transform foot, Vector3 targetPos, Vector3 kneePoleDir)
    {
        Vector3 a = upperLeg.position;
        Vector3 b = lowerLeg.position;
        Vector3 c = foot.position;
        float l1 = Vector3.Distance(a, b);
        float l2 = Vector3.Distance(b, c);
        if (l1 < 0.001f || l2 < 0.001f) return;

        Vector3 toTarget = targetPos - a;
        float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.992f);
        Vector3 dir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : Vector3.down;

        Vector3 pole = Vector3.ProjectOnPlane(kneePoleDir, dir);
        if (pole.sqrMagnitude < 0.0001f) pole = Vector3.ProjectOnPlane(Vector3.forward, dir);
        pole.Normalize();

        float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
        Vector3 kneePos = a + (dir * cosA + pole * sinA) * l1;
        Vector3 anklePos = a + dir * dist;

        Quaternion footSaved = foot.rotation;
        Quaternion uDelta = Quaternion.FromToRotation((b - a).normalized, (kneePos - a).normalized);
        upperLeg.rotation = uDelta * upperLeg.rotation;

        Vector3 bNew = lowerLeg.position;
        Vector3 cNew = foot.position;
        Quaternion lDelta = Quaternion.FromToRotation((cNew - bNew).normalized, (anklePos - bNew).normalized);
        lowerLeg.rotation = lDelta * lowerLeg.rotation;
        foot.rotation = footSaved;
    }

    static void RotateWorldPitchYaw(Transform bone, float pitchDeg, float yawDeg)
    {
        if (bone == null) return;
        Quaternion delta = Quaternion.AngleAxis(pitchDeg, Vector3.right) * Quaternion.AngleAxis(yawDeg, Vector3.up);
        bone.rotation = delta * bone.rotation;
    }

    static void ApplyFingers(float[] muscles, float[] gripFingers)
    {
        if (gripFingers == null || gripFingers.Length < 40) return;
        for (int i = 0; i < 40; i++)
            muscles[55 + i] = gripFingers[i];
    }

    static void ClampShoulderMuscles(float[] muscles)
    {
        ClampMuscle(muscles, "Left Shoulder Down-Up", -0.32f, 0.22f);
        ClampMuscle(muscles, "Left Shoulder Front-Back", -0.62f, 0.28f);
        ClampMuscle(muscles, "Right Shoulder Down-Up", -0.32f, 0.22f);
        ClampMuscle(muscles, "Right Shoulder Front-Back", -0.62f, 0.28f);
        ClampMuscle(muscles, "Left Arm Twist In-Out", -0.55f, 0.55f);
        ClampMuscle(muscles, "Right Arm Twist In-Out", -0.55f, 0.55f);
    }

    static int MuscleIdx(string name) => Array.IndexOf(HumanTrait.MuscleName, name);

    static void SetMuscle(float[] muscles, string name, float val)
    {
        int idx = MuscleIdx(name);
        if (idx >= 0) muscles[idx] = val;
    }

    static void ClampMuscle(float[] muscles, string name, float min, float max)
    {
        int idx = MuscleIdx(name);
        if (idx >= 0) muscles[idx] = Mathf.Clamp(muscles[idx], min, max);
    }

    struct FramePose
    {
        public float time;
        public Vector3 bodyPos;
        public Quaternion bodyRot;
        public float[] muscles;

        public static FramePose From(float t, HumanPose hp)
        {
            var copy = new float[hp.muscles.Length];
            Array.Copy(hp.muscles, copy, copy.Length);
            return new FramePose
            {
                time = t,
                bodyPos = hp.bodyPosition,
                bodyRot = hp.bodyRotation,
                muscles = copy
            };
        }

        public FramePose AtTime(float t)
        {
            var copy = new float[muscles.Length];
            Array.Copy(muscles, copy, copy.Length);
            return new FramePose { time = t, bodyPos = bodyPos, bodyRot = bodyRot, muscles = copy };
        }
    }

    static string GetMuscleBindingName(int i)
    {
        string raw = HumanTrait.MuscleName[i];
        if (i < 55) return raw;
        var parts = raw.Split(' ');
        if (parts.Length == 4) return $"{parts[0]}Hand.{parts[1]}.{parts[2]} {parts[3]}";
        if (parts.Length == 3) return $"{parts[0]}Hand.{parts[1]}.{parts[2]}";
        return raw;
    }

    static void WriteHumanoidClip(string outPath, AnimationClip template, FramePose[] frames, bool loop)
    {
        var clip = UnityEngine.Object.Instantiate(template);
        clip.name = System.IO.Path.GetFileNameWithoutExtension(outPath);

        // Clear all existing curves on the cloned Humanoid clip
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
            AnimationUtility.SetEditorCurve(clip, b, null);

        // Ensure quaternion sign continuity across frames
        for (int i = 1; i < frames.Length; i++)
        {
            if (Quaternion.Dot(frames[i - 1].bodyRot, frames[i].bodyRot) < 0f)
            {
                var q = frames[i].bodyRot;
                frames[i].bodyRot = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            }
        }

        SetFloatCurve(clip, "RootT.x", frames, f => f.bodyPos.x, loop);
        SetFloatCurve(clip, "RootT.y", frames, f => f.bodyPos.y, loop);
        SetFloatCurve(clip, "RootT.z", frames, f => f.bodyPos.z, loop);
        SetFloatCurve(clip, "RootQ.x", frames, f => f.bodyRot.x, loop);
        SetFloatCurve(clip, "RootQ.y", frames, f => f.bodyRot.y, loop);
        SetFloatCurve(clip, "RootQ.z", frames, f => f.bodyRot.z, loop);
        SetFloatCurve(clip, "RootQ.w", frames, f => f.bodyRot.w, loop);

        for (int m = 0; m < HumanTrait.MuscleCount; m++)
        {
            int idx = m;
            string prop = GetMuscleBindingName(idx);
            SetFloatCurve(clip, prop, frames, f => f.muscles[idx], loop);
        }

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        settings.loopBlend = loop;
        settings.loopBlendOrientation = true;
        settings.loopBlendPositionY = true;
        settings.loopBlendPositionXZ = true;
        settings.keepOriginalOrientation = true;
        settings.keepOriginalPositionY = true;
        settings.keepOriginalPositionXZ = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(clip, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(clip);
        }
        else
        {
            AssetDatabase.CreateAsset(clip, outPath);
        }
    }

    static void SetFloatCurve(AnimationClip clip, string prop, FramePose[] frames, Func<FramePose, float> selector, bool loop)
    {
        var keys = new Keyframe[frames.Length];
        for (int i = 0; i < frames.Length; i++)
            keys[i] = new Keyframe(frames[i].time, selector(frames[i]));

        var curve = new AnimationCurve(keys);
        for (int i = 0; i < curve.length; i++)
            AnimationUtility.SetKeyBroken(curve, i, false);
        for (int i = 0; i < curve.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
        }
        if (loop && curve.length >= 3)
        {
            float slope = (curve[1].value - curve[curve.length - 2].value) /
                          Mathf.Max(0.001f, curve[1].time + (curve[curve.length - 1].time - curve[curve.length - 2].time));
            var k0 = curve[0]; k0.inTangent = slope; k0.outTangent = slope; curve.MoveKey(0, k0);
            var kN = curve[curve.length - 1]; kN.inTangent = slope; kN.outTangent = slope; curve.MoveKey(curve.length - 1, kN);
        }

        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), prop), curve);
    }

    static AnimationClip LoadClip(string path)
    {
        return AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }

    static void EnsureFolder(string parent, string child)
    {
        string full = parent + "/" + child;
        if (!AssetDatabase.IsValidFolder(full))
            AssetDatabase.CreateFolder(parent, child);
    }
}
