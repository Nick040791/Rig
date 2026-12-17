using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class TacticalAnimationAuthoring
{
    const string SourceRoot = "Assets/Kevin Iglesias/Human Animations/Animations/";
    const string DestinationRoot = "Assets/Animations/Tactical/";

    class Spec
    {
        public string Name;
        public string Source;
        public bool Loop = true;
        public float Drop;
        public float Hip;
        public float Knee;
        public float Ankle;
        public float Spine;
        public float Turn;

        public Spec(string name, string source)
        {
            Name = name;
            Source = source;
        }
    }

    static Spec Crouch(Spec spec, float drop, float hip, float knee, float ankle, float spine, float turn = 0f)
    {
        spec.Drop = drop;
        spec.Hip = hip;
        spec.Knee = knee;
        spec.Ankle = ankle;
        spec.Spine = spine;
        spec.Turn = turn;
        return spec;
    }

    static List<Spec> Specifications()
    {
        var specs = new List<Spec>
        {
            new Spec("P90_Ready", "Male/Idles/HumanM@MilitaryIdle01.fbx"),
            new Spec("P90_Aim", "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx"),
            new Spec("P90_Fire", "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01_Shoot01.fbx") { Loop = false },
            new Spec("M1911_Ready", "Male/Combat/Gun/HumanM@Gun_Aim01.fbx"),
            new Spec("M1911_Aim", "Male/Combat/Gun/HumanM@Gun_Aim02.fbx"),
            new Spec("M1911_Fire", "Male/Combat/Gun/HumanM@Gun_Aim02_Shoot01.fbx") { Loop = false },
            new Spec("Weapon_Sprint", "Male/Movement/Run/HumanM@Run01_Forward.fbx"),
            Crouch(new Spec("Crouch_Idle", "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx"), 0.20f, 0.25f, 0.65f, -0.30f, 0.05f),
        };
        var directions = new[] { "Forward", "Backward", "Left", "Right", "ForwardLeft", "ForwardRight", "BackwardLeft", "BackwardRight" };
        foreach (var direction in directions)
            specs.Add(Crouch(new Spec($"CrouchWalk_{direction}", $"Male/Movement/Walk/HumanM@Walk01_{direction}.fbx"), 0.14f, 0.12f, 0.42f, -0.20f, 0.04f));
        AddCover(specs, "Low", 0.22f, 0.32f, 0.72f, -0.34f, 0.07f, 0.055f);
        AddCover(specs, "High", 0.055f, 0.08f, 0.20f, -0.10f, 0.025f, 0.035f);
        return specs;
    }

    static void AddCover(List<Spec> specs, string level, float drop, float hip, float knee, float ankle, float spine, float turn)
    {
        foreach (var side in new[] { "Left", "Right" })
        {
            var sign = side == "Left" ? -1f : 1f;
            specs.Add(Crouch(new Spec($"Cover{level}_{side}", "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx"), drop, hip, knee, ankle, spine, sign * turn));
        }
        foreach (var direction in new[] { "Left", "Right" })
        {
            var sign = direction == "Left" ? -1f : 1f;
            specs.Add(Crouch(new Spec($"Cover{level}_Move{direction}", $"Male/Movement/Walk/HumanM@Walk01_{direction}.fbx"), drop, hip, knee, ankle, spine, sign * turn));
        }
    }

    static AnimationClip LoadSource(string relativePath)
    {
        var path = SourceRoot + relativePath;
        var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .Where(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
        if (clips.Length != 1)
            throw new InvalidOperationException($"Expected one animation in {path}, found {clips.Length}.");
        if (!clips[0].isHumanMotion || clips[0].length <= 0f)
            throw new InvalidOperationException($"Source is not valid Humanoid motion: {path}");
        return clips[0];
    }

    static void OffsetCurve(AnimationClip clip, string propertyName, float offset)
    {
        var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), propertyName);
        var curve = AnimationUtility.GetEditorCurve(clip, binding);
        if (curve == null)
            throw new InvalidOperationException($"Missing Humanoid curve {propertyName} in {clip.name}.");
        var keys = curve.keys;
        for (var i = 0; i < keys.Length; ++i)
            keys[i].value += offset;
        AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
    }

    static void ApplyPosture(AnimationClip clip, Spec spec)
    {
        if (spec.Drop == 0f)
            return;
        OffsetCurve(clip, "RootT.y", -spec.Drop);
        OffsetCurve(clip, "Spine Front-Back", spec.Spine);
        OffsetCurve(clip, "Spine Left-Right", spec.Turn);
        OffsetCurve(clip, "Head Nod Down-Up", -spec.Spine * 0.7f);
        foreach (var side in new[] { "Left", "Right" })
        {
            OffsetCurve(clip, $"{side} Upper Leg Front-Back", spec.Hip);
            OffsetCurve(clip, $"{side} Lower Leg Stretch", spec.Knee);
            OffsetCurve(clip, $"{side} Foot Up-Down", spec.Ankle);
        }
    }

    static object GroundClip(AnimationClip source, AnimationClip destination, Animator animator)
    {
        var leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        var rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        animator.runtimeAnimatorController = null;
        animator.enabled = false;
        var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
        var curve = AnimationUtility.GetEditorCurve(destination, binding);
        var times = curve.keys.Select(key => key.time).ToArray();
        foreach (var time in times)
        {
            source.SampleAnimation(animator.gameObject, time);
            var sourceGround = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            destination.SampleAnimation(animator.gameObject, time);
            var modifiedGround = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            var index = Array.FindIndex(curve.keys, key => Mathf.Approximately(key.time, time));
            var key = curve.keys[index];
            key.value = curve.Evaluate(time) + (sourceGround - modifiedGround) / animator.humanScale;
            curve.MoveKey(index, key);
        }
        AnimationUtility.SetEditorCurve(destination, binding, curve);
        var maximumError = 0f;
        foreach (var time in times)
        {
            source.SampleAnimation(animator.gameObject, time);
            var sourceGround = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            destination.SampleAnimation(animator.gameObject, time);
            var modifiedGround = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            maximumError = Mathf.Max(maximumError, Mathf.Abs(sourceGround - modifiedGround));
        }
        destination.SampleAnimation(animator.gameObject, destination.length * 0.35f);
        return new { maximumGroundError = maximumError, pelvisHeight = hips.position.y };
    }

    public static object Diagnose()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        var avatarObject = UnityEngine.Object.Instantiate(prefab);
        avatarObject.hideFlags = HideFlags.HideAndDontSave;
        var animator = avatarObject.GetComponentInChildren<Animator>(true);
        animator.runtimeAnimatorController = null;
        animator.enabled = false;
        var results = new List<object>();
        foreach (var name in new[] { "P90_Aim", "Crouch_Idle", "CoverLow_Right" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(DestinationRoot + name + ".anim");
            clip.SampleAnimation(animator.gameObject, clip.length * 0.35f);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
            results.Add(new
            {
                name,
                rootHeight = AnimationUtility.GetEditorCurve(clip, binding).Evaluate(clip.length * 0.35f),
                humanScale = animator.humanScale,
                hips = hips.position.ToString("F4"),
                leftFoot = leftFoot.position.ToString("F4"),
                rightFoot = rightFoot.position.ToString("F4"),
            });
        }
        UnityEngine.Object.DestroyImmediate(avatarObject);
        return results;
    }

    public static object Apply()
    {
        var report = new List<object>();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        var avatarObject = UnityEngine.Object.Instantiate(prefab);
        avatarObject.name = "TacticalAnimationAuthoringAvatar";
        avatarObject.hideFlags = HideFlags.HideAndDontSave;
        foreach (var behaviour in avatarObject.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;
        var animator = avatarObject.GetComponentInChildren<Animator>(true);
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.applyRootMotion = false;
        try
        {
            foreach (var spec in Specifications())
            {
                var source = LoadSource(spec.Source);
                var destinationPath = DestinationRoot + spec.Name + ".anim";
                var destination = AssetDatabase.LoadAssetAtPath<AnimationClip>(destinationPath);
                if (destination == null)
                    throw new InvalidOperationException($"Missing destination clip: {destinationPath}");
                EditorUtility.CopySerialized(source, destination);
                destination.name = spec.Name;
                ApplyPosture(destination, spec);
                object grounding = null;
                if (spec.Drop > 0f)
                    grounding = GroundClip(source, destination, animator);
                var settings = AnimationUtility.GetAnimationClipSettings(destination);
                settings.loopTime = spec.Loop;
                settings.loopBlend = false;
                settings.keepOriginalOrientation = true;
                settings.keepOriginalPositionY = true;
                settings.keepOriginalPositionXZ = true;
                settings.heightFromFeet = false;
                AnimationUtility.SetAnimationClipSettings(destination, settings);
                EditorUtility.SetDirty(destination);
                report.Add(new
                {
                    name = spec.Name,
                    source = spec.Source,
                    destinationPath,
                    guid = AssetDatabase.AssetPathToGUID(destinationPath),
                    length = destination.length,
                    humanMotion = destination.isHumanMotion,
                    loop = settings.loopTime,
                    curves = AnimationUtility.GetCurveBindings(destination).Length,
                    grounding,
                });
            }
            AssetDatabase.SaveAssets();
            return report.ToArray();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatarObject);
        }
    }
}
