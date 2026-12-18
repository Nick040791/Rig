using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Bakes original 60 FPS full-body pickup, overhead carry, and throw animations for large objects
// directly from Nicholas's skeleton so no runtime arm IK drift occurs while hoisting heavy vehicles.
public sealed class RigHeavyObjectBaker
{
    const string Folder = "Assets/Resources/HeavyLift";
    const int Rate = 60;

    // Pelvis in cm from the player's feet. Hips and chest use absolute Euler angles (deg).
    // Wrists are measured from the shoulder midpoint in character space (cm).
    // Feet: forward displacement (cm), lift (cm), heel rise (deg).
    readonly struct Key
    {
        public readonly int frame;
        public readonly Vector3 pelvis, hips, chest, left, right, front, back;
        public readonly float overhead; // 0 = low/front grab pole, 1 = overhead press/throw pole
        public Key(int frame, Vector3 pelvis, Vector3 hips, Vector3 chest, Vector3 left, Vector3 right,
            Vector3 front, Vector3 back, float overhead)
        {
            this.frame = frame;
            this.pelvis = pelvis;
            this.hips = hips;
            this.chest = chest;
            this.left = left;
            this.right = right;
            this.front = front;
            this.back = back;
            this.overhead = overhead;
        }
    }

    // Shared overhead carry boundary pose so Pickup -> Carry -> Throw transition seamlessly.
    static Key OverheadHold(int frame) => new(
        frame,
        new(0, 88, 0),
        new(3, 0, 0),
        new(-6, 0, 0),
        new(-25, 56, 5),
        new(25, 56, 5),
        new(20, 0, 0),
        new(-12, 0, 4),
        1f);

    static Key NeutralStand(int frame) => new(
        frame,
        new(0, 86, 0),
        new(3, 0, 0),
        new(6, 0, 0),
        new(-22, -24, 14),
        new(22, -24, 14),
        new(14, 0, 0),
        new(-8, 0, 2),
        0f);

    // 0.60 s (36 frames): squat wide, grip underside at frame 10, clean-and-press overhead, settle.
    static readonly Key[] PickupKeys = {
        NeutralStand(0),
        new(4,  new(0, 62, -4), new(22, 0, 0),  new(46, 0, 0),  new(-33, -24, 30), new(33, -24, 30), new(26, 0, 0), new(-14, 0, 6),  0.00f),
        new(8,  new(0, 50, -6), new(30, 0, 0),  new(58, 0, 0),  new(-36, -34, 32), new(36, -34, 32), new(28, 0, 0), new(-14, 0, 10), 0.00f),
        new(10, new(0, 49, -5), new(31, 0, 0),  new(60, 0, 0),  new(-36, -35, 32), new(36, -35, 32), new(28, 0, 0), new(-14, 0, 11), 0.00f),
        new(15, new(0, 66, -1), new(16, 0, 0),  new(28, 0, 0),  new(-32, -4,  30), new(32, -4,  30), new(26, 0, 0), new(-14, 0, 8),  0.35f),
        new(20, new(0, 84,  2), new(3,  0, 0),  new(2,  0, 0),  new(-29, 28,  20), new(29, 28,  20), new(23, 0, 0), new(-13, 0, 5),  0.78f),
        new(26, new(0, 93,  1), new(-4, 0, 0),  new(-12, 0, 0), new(-24, 59,  4),  new(24, 59,  4),  new(20, 0, 0), new(-12, 0, 2),  1.00f),
        new(31, new(0, 90,  0), new(1,  0, 0),  new(-8, 0, 0),  new(-25, 57,  5),  new(25, 57,  5),  new(20, 0, 0), new(-12, 0, 3),  1.00f),
        OverheadHold(36)
    };

    // 1.00 s (60 frames): looping overhead heavy carry with braced breathing & weight-bearing effort.
    static readonly Key[] CarryKeys = {
        OverheadHold(0),
        new(15, new(0, 87,  0), new(4,  0, 1),  new(-5, 0, 1),  new(-25, 55, 6),  new(25, 55, 6),  new(20, 0, 0), new(-12, 0, 4), 1f),
        new(30, new(0, 89,  0), new(2,  0, 0),  new(-8, 0, 0),  new(-25, 57, 4),  new(25, 57, 4),  new(20, 0, 0), new(-12, 0, 3), 1f),
        new(45, new(0, 87,  0), new(4,  0, -1), new(-5, 0, -1), new(-25, 55, 6),  new(25, 55, 6),  new(20, 0, 0), new(-12, 0, 4), 1f),
        OverheadHold(60)
    };

    // 0.65 s (39 frames): cock far back behind head, stomp forward and launch at frame 17, follow through & recover.
    static readonly Key[] ThrowKeys = {
        OverheadHold(0),
        new(5,  new(0, 81, -5),  new(-4, 0, 0),  new(-16, 0, 0), new(-26, 51, -12), new(26, 51, -12), new(22, 4,  6), new(-16, 0, 4),  1.00f),
        new(10, new(0, 76, -9),  new(-10, 0, 0), new(-25, 0, 0), new(-27, 45, -24), new(27, 45, -24), new(26, 7, 10), new(-18, 0, 2),  1.00f),
        new(14, new(0, 81,  4),  new(8,  0, 0),  new(2,  0, 0),  new(-26, 50, 16),  new(26, 50, 16),  new(42, 2,  3), new(-18, 0, 18), 0.90f),
        new(17, new(0, 82, 13),  new(16, 0, 0),  new(24, 0, 0),  new(-25, 35, 44),  new(25, 35, 44),  new(48, 0,  0), new(-18, 0, 30), 0.55f),
        new(21, new(0, 78, 15),  new(22, 0, 0),  new(38, 0, 0),  new(-27, 2,  48),  new(27, 2,  48),  new(48, 0,  0), new(-18, 0, 36), 0.15f),
        new(26, new(0, 80, 10),  new(16, 0, 0),  new(28, 0, 0),  new(-26, -12, 36), new(26, -12, 36), new(42, 0,  0), new(-16, 0, 24), 0.00f),
        new(33, new(0, 84,  3),  new(7,  0, 0),  new(12, 0, 0),  new(-23, -20, 20), new(23, -20, 20), new(24, 2,  2), new(-11, 0, 8),  0.00f),
        NeutralStand(39)
    };

    static readonly string[] shoulders = { "clavicle_l", "clavicle_r" };
    readonly Transform model;
    readonly Dictionary<string, Transform> bones;
    readonly Dictionary<string, Quaternion> rest;
    readonly HashSet<Transform> animated = new();

    RigHeavyObjectBaker(Transform model)
    {
        this.model = model;
        bones = model.Find("Armature/root/pelvis").GetComponentsInChildren<Transform>().ToDictionary(b => b.name);
        rest = bones.ToDictionary(p => p.Key, p => p.Value.rotation);
    }

    [MenuItem("Tools/Rig/Bake Nicholas heavy object animations")]
    public static void Bake()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Resources", "HeavyLift");
        var player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab"));
        try
        {
            var baker = new RigHeavyObjectBaker(player.transform.Find("Model"));
            const string path = Folder + "/LargeObject.asset";
            var set = AssetDatabase.LoadAssetAtPath<RigHeavyObjectSet>(path);
            if (!set) AssetDatabase.CreateAsset(set = ScriptableObject.CreateInstance<RigHeavyObjectSet>(), path);
            set.pickup = baker.BakeClip("HeavyPickup", PickupKeys, loop: false);
            set.carry = baker.BakeClip("HeavyCarry", CarryKeys, loop: true);
            set.throwClip = baker.BakeClip("HeavyThrow", ThrowKeys, loop: false);
            set.grabFrame = 10;
            set.releaseFrame = 17;
            set.liftSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/RegularImpactsSFX/ImpactBigHeavy01/SFX_impactbigheavy01.wav");
            set.throwSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/RegularImpactsSFX/ImpactBigHeavy01/SFX_impactbigheavy03.wav");
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
        }
        finally { Object.DestroyImmediate(player); }
    }

    AnimationClip BakeClip(string name, Key[] poses, bool loop)
    {
        var path = Folder + "/" + name + ".anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (!clip) AssetDatabase.CreateAsset(clip = new AnimationClip(), path);
        clip.ClearCurves();
        clip.frameRate = Rate;
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        var channels = new Dictionary<EditorCurveBinding, AnimationCurve>();
        var rotations = new Dictionary<Transform, Quaternion>();
        animated.Clear();

        for (int frame = 0; frame <= poses[^1].frame; frame++)
        {
            void Record(Transform bone, string property, float value)
            {
                string relative = AnimationUtility.CalculateTransformPath(bone, model);
                var binding = EditorCurveBinding.FloatCurve(relative, typeof(Transform), property);
                if (!channels.TryGetValue(binding, out var curve)) channels.Add(binding, curve = new AnimationCurve());
                curve.AddKey(frame / (float)Rate, value);
            }

            int i = System.Array.FindIndex(poses, k => k.frame > frame);
            if (i < 0) i = poses.Length - 1;
            var a = poses[i - 1];
            var b = poses[i];
            var before = poses[Mathf.Max(0, i - 2)];
            var after = poses[Mathf.Min(i + 1, poses.Length - 1)];
            float span = b.frame - a.frame;
            float t = (frame - a.frame) / span;
            Vector3 Sample(System.Func<Key, Vector3> get)
            {
                var v0 = (get(b) - get(before)) * (span / (b.frame - before.frame));
                var v1 = (get(after) - get(a)) * (span / (after.frame - a.frame));
                return Vector3.Lerp(get(a), get(b), t * t * (3f - 2f * t)) + t * (1f - t) * ((1f - t) * v0 - t * v1);
            }

            float overhead = Mathf.SmoothStep(a.overhead, b.overhead, t);
            var hips = bones["pelvis"];
            hips.position = Sample(k => k.pelvis) * 0.01f;
            var hip = Sample(k => k.hips);
            var chest = Sample(k => k.chest);
            Rotate("pelvis", hip);
            Rotate("spine_01", Vector3.Lerp(hip, chest, 0.34f));
            Rotate("spine_02", Vector3.Lerp(hip, chest, 0.70f));
            Rotate("spine_03", chest);
            Rotate("neck_01", new Vector3(chest.x * 0.45f, chest.y * 0.5f, chest.z * 0.45f));
            // Keep eyes looking forward toward the object / throw target during squat & back-arch.
            Rotate("head", new Vector3(Mathf.Clamp(chest.x * 0.22f, -12f, 12f), 0f, chest.z * 0.20f));

            foreach (var shoulder in shoulders)
                Set(shoulder, bones["spine_03"].rotation * Quaternion.Inverse(rest["spine_03"]));
            var center = (bones["upperarm_l"].position + bones["upperarm_r"].position) * 0.5f;
            Arm("_l", -1, center, Sample(k => k.left), overhead);
            Arm("_r", 1, center, Sample(k => k.right), overhead);
            Leg("_l", -1, Sample(k => k.front));
            Leg("_r", 1, Sample(k => k.back));

            Record(hips, "m_LocalPosition.x", hips.localPosition.x);
            Record(hips, "m_LocalPosition.y", hips.localPosition.y);
            Record(hips, "m_LocalPosition.z", hips.localPosition.z);
            foreach (var bone in animated)
            {
                var q = bone.localRotation;
                if (rotations.TryGetValue(bone, out var last) && Quaternion.Dot(q, last) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                rotations[bone] = q;
                Record(bone, "m_LocalRotation.x", q.x);
                Record(bone, "m_LocalRotation.y", q.y);
                Record(bone, "m_LocalRotation.z", q.z);
                Record(bone, "m_LocalRotation.w", q.w);
            }
        }

        AnimationUtility.SetEditorCurves(clip, channels.Keys.ToArray(), channels.Values.ToArray());
        clip.EnsureQuaternionContinuity();
        EditorUtility.SetDirty(clip);
        return clip;
    }

    void Rotate(string bone, Vector3 angles) => Set(bone, Quaternion.Euler(angles));
    void Set(string bone, Quaternion swing)
    {
        bones[bone].rotation = swing * rest[bone];
        animated.Add(bones[bone]);
    }

    void Arm(string suffix, int side, Vector3 center, Vector3 wrist, float overhead)
    {
        var target = center + wrist * 0.01f;
        float reach = Mathf.InverseLerp(0.38f, 0.62f, Vector3.Distance(bones["upperarm" + suffix].position, target));
        var shrug = Quaternion.Euler(0f, -side * reach * 12f, side * (reach * 9f + Mathf.Max(0f, wrist.y) * 0.48f));
        Set("clavicle" + suffix, shrug * bones["spine_03"].rotation * Quaternion.Inverse(rest["spine_03"]));

        // Smoothly rotate elbow pole from wide/back (squat grab) to wide/forward (overhead press & throw)
        // so the arms never flip when transitioning past shoulder height.
        Vector3 lowPole = new Vector3(side * 0.85f, -0.55f, -0.55f);
        Vector3 highPole = new Vector3(side * 0.82f, -0.30f, 0.68f);
        Vector3 pole = Vector3.Slerp(lowPole.normalized, highPole.normalized, overhead);
        var lower = Limb("upperarm" + suffix, "lowerarm" + suffix, "hand" + suffix, target, pole, Vector3.right * side, Vector3.back);

        // Angle palms flat upward when pressing overhead to support the underside of the vehicle/object.
        Quaternion palmUp = Quaternion.AngleAxis(side * -82f * overhead, Vector3.forward);
        Set("hand" + suffix, palmUp * lower);
    }

    void Leg(string suffix, int side, Vector3 step)
    {
        string foot = "foot" + suffix;
        float yaw = side * 12f;
        var pivot = Quaternion.Euler(step.z, yaw, 0f);
        var toe = new Vector3(side * 0.24f, 0.012f + Mathf.Max(0f, step.y) * 0.01f, step.x * 0.01f);
        var ankle = toe + pivot * new Vector3(0f, 0.078f, -0.123f);
        Limb("thigh" + suffix, "calf" + suffix, foot, ankle, new Vector3(side * 0.55f, 0f, 1f), Vector3.down, Vector3.forward);
        Set(foot, pivot);
        Rotate("ball" + suffix, new Vector3(0f, yaw, 0f));
    }

    Quaternion Limb(string upper, string lower, string end, Vector3 target, Vector3 pole, Vector3 axis, Vector3 bend)
    {
        Vector3 a = bones[upper].position, b = bones[lower].position, c = bones[end].position;
        float u = Vector3.Distance(a, b), v = Vector3.Distance(b, c);
        var dir = (target - a).normalized;
        float d = Mathf.Clamp((target - a).magnitude, Mathf.Abs(u - v) + 0.01f, (u + v) * 0.992f);
        float x = (u * u + d * d - v * v) / (2f * d);
        var hint = Vector3.ProjectOnPlane(pole, dir).normalized;
        var elbow = dir * x + hint * Mathf.Sqrt(Mathf.Max(0f, u * u - x * x));
        var from = Quaternion.Inverse(Quaternion.LookRotation(axis, bend));
        Set(upper, Quaternion.LookRotation(elbow, hint) * from);
        var swing = Quaternion.LookRotation(dir * d - elbow, hint) * from;
        Set(lower, swing);
        return swing;
    }
}
