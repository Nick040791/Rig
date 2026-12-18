using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Original key poses for Nicholas. Bake into ordinary skeletal clips so no
// procedural target chasing or two-bone solving runs during a strike.
public sealed class RigStrikeBaker
{
    const string Folder = "Assets/Resources/Fighting";
    const int Rate = 60;

    // Pelvis in cm from the player's feet. Chest and hips use absolute angles.
    // Wrists are measured from the shoulder midpoint in character space (cm).
    // Feet are keyed at the ball of the foot to keep the toes planted on pivots.
    readonly struct Key
    {
        public readonly int frame;
        public readonly Vector3 pelvis, hips, chest, left, right, front, back;
        public readonly float hook;
        public Key(int frame, Vector3 pelvis, Vector3 hips, Vector3 chest, Vector3 left, Vector3 right,
            Vector3 front, Vector3 back, float hook = 0)
        {
            this.frame = frame;
            this.pelvis = pelvis;
            this.hips = hips;
            this.chest = chest;
            this.left = left;
            this.right = right;
            this.front = front;
            this.back = back;
            this.hook = hook;
        }
    }

    // Feet: forward displacement, lift (cm), heel rise (degrees).
    static Key Guard(int frame) => new(frame, new(0,85,0), new(5,22,0), new(11,31,2),
        new(-16,4,34), new(16,5,19), new(31,0,0), new(-10,0,6));

    static readonly Key[] Cross = {
        Guard(0),
        new(5, new(6,78,-6),new(9,32,-5),new(18,50,-10), new(-12,6,34),new(24,-9,5), new(33,6,2),new(-10,0,2)),
        new(8, new(1,80,3),new(8,-4,2),new(16,21,-3), new(-18,8,25),new(23,-5,27), new(45,2,5),new(-10,0,13)),
        new(10,new(-4,82,10),new(8,-20,3),new(14,-21,8), new(-21,4,14),new(12,1,49), new(47,0,0),new(-10,0,29)),
        new(12,new(-6,81,16),new(9,-27,4),new(18,-54,12), new(-18,5,11),new(1,7,72), new(47,0,0),new(-10,0,42)),
        new(14,new(-6,80,17),new(10,-29,4),new(20,-58,13), new(-17,4,11),new(-3,6,72), new(47,0,0),new(-10,0,44)),
        new(17,new(-6,78,14),new(9,-15,1),new(21,-39,8), new(-18,6,14),new(-4,1,53), new(47,0,0),new(-10,0,36)),
        new(22,new(-2,81,6),new(6,13,0),new(16,8,3), new(-17,5,26),new(13,1,27), new(45,3,5),new(-10,0,12)),
        new(26,new(1,84,1),new(6,23,0),new(12,28,2), new(-16,3,33),new(17,5,19), new(34,3,2),new(-10,0,6)),
        Guard(30)
    };

    static readonly Key[] Hook = {
        Guard(0),
        new(5, new(-8,76,8),new(12,-9,6),new(21,-25,14), new(-25,-6,16),new(14,6,29), new(31,0,2),new(-10,0,21),.3f),
        new(9, new(-5,77,9),new(10,21,1),new(15,-4,6), new(-43,0,34),new(17,7,25), new(31,0,14),new(-10,0,11),.85f),
        new(11,new(0,81,7),new(7,40,-3),new(12,29,-5), new(-27,5,52),new(19,6,15), new(31,0,22),new(-10,0,4),1),
        new(13,new(5,83,5),new(6,53,-5),new(9,65,-10), new(3,6,53),new(18,5,11), new(31,0,29),new(-10,0,1),1),
        new(15,new(6,83,4),new(6,55,-6),new(10,72,-12), new(14,5,48),new(17,4,9), new(31,0,30),new(-10,0,0),1),
        new(19,new(7,80,0),new(8,49,-4),new(15,78,-9), new(27,-2,33),new(16,0,5), new(31,0,22),new(-10,0,1),.8f),
        new(24,new(4,80,-3),new(8,28,-1),new(18,46,-3), new(-6,-6,32),new(19,2,12), new(31,0,7),new(-10,0,2),.35f),
        Guard(31)
    };

    static readonly Key[] Slam = {
        Guard(0),
        new(5, new(5,72,-7),new(14,19,-3),new(28,27,-8), new(-26,-20,31),new(27,-24,19), new(31,0,0),new(-10,0,0)),
        new(10,new(3,85,-4),new(1,9,-3),new(1,14,-7), new(-19,19,43),new(21,16,40), new(36,6,9),new(-10,0,10)),
        new(14,new(1,94,1),new(-6,3,-1),new(-21,6,-2), new(-7,49,7),new(8,48,6), new(47,12,26),new(-10,0,34)),
        new(17,new(0,92,6),new(-2,0,1),new(-24,0,0), new(-6,42,-21),new(6,42,-21), new(54,7,14),new(-10,0,38)),
        new(19,new(-2,83,9),new(19,0,0),new(9,0,0), new(-7,49,4),new(7,49,4), new(55,0,0),new(-10,0,30)),
        new(21,new(-4,64,10),new(35,0,1),new(59,0,0), new(-8,1,48),new(8,1,48), new(55,0,0),new(-10,0,26)),
        new(23,new(-4,45,8),new(51,0,1),new(94,0,0), new(-9,-51,9),new(9,-51,9), new(55,0,0),new(-10,0,31)),
        new(26,new(-4,42,7),new(53,0,1),new(96,0,0), new(-9,-51,5),new(9,-51,5), new(55,0,0),new(-10,0,34)),
        new(31,new(-4,48,6),new(43,0,2),new(88,-3,3), new(-11,-48,3),new(13,-46,4), new(55,0,0),new(-10,0,27)),
        new(39,new(-6,58,4),new(28,6,4),new(62,-7,7), new(-22,-37,13),new(29,-43,3), new(55,0,0),new(-10,0,16)),
        new(47,new(-1,78,2),new(13,17,1),new(28,16,3), new(-22,-8,36),new(24,-19,19), new(45,6,4),new(-10,0,7)),
        Guard(55)
    };

    static readonly string[] shoulders = { "clavicle_l", "clavicle_r" };
    readonly Transform model;
    readonly Dictionary<string, Transform> bones;
    readonly Dictionary<string, Quaternion> rest;

    RigStrikeBaker(Transform model)
    {
        this.model = model;
        bones = model.Find("Armature/root/pelvis").GetComponentsInChildren<Transform>().ToDictionary(b => b.name);
        rest = bones.ToDictionary(p => p.Key, p => p.Value.rotation);
    }

    [MenuItem("Tools/Rig/Bake Nicholas strikes")]
    public static void Bake()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Resources", "Fighting");
        var player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab"));
        try
        {
            var baker = new RigStrikeBaker(player.transform.Find("Model"));
            const string path = Folder + "/Unarmed.asset";
            var set = AssetDatabase.LoadAssetAtPath<RigStrikeSet>(path);
            if (!set) AssetDatabase.CreateAsset(set = ScriptableObject.CreateInstance<RigStrikeSet>(), path);
            set.cross = baker.Clip("Cross", Cross, 12, "ImpactPunchBag01/SFX_impactpunchbag02");
            set.hook = baker.Clip("Hook", Hook, 13, "ImpactPunchBag01/SFX_impactpunchbag04");
            set.slam = baker.Clip("HammerSlam", Slam, 23, "ImpactBigHeavy01/SFX_impactbigheavy03");
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
        }
        finally { Object.DestroyImmediate(player); }
    }

    RigStrikeSet.Strike Clip(string name, Key[] poses, int contact, string sound)
    {
        var path = Folder + "/" + name + ".anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (!clip) AssetDatabase.CreateAsset(clip = new AnimationClip(), path);
        clip.ClearCurves();
        clip.frameRate = Rate;
        var channels = new Dictionary<EditorCurveBinding, AnimationCurve>();
        var rotations = new Dictionary<Transform, Quaternion>();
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
            var a = poses[i-1];
            var b = poses[i];
            var before = poses[Mathf.Max(0,i-2)];
            var after = poses[Mathf.Min(i+1, poses.Length-1)];
            float span = b.frame - a.frame;
            float t = (frame - a.frame) / span;
            Vector3 Sample(System.Func<Key,Vector3> get)
            {
                // Nonuniform Hermite interpolation keeps the arc continuous across breakdowns.
                var v0 = (get(b) - get(before)) * (span / (b.frame - before.frame));
                var v1 = (get(after) - get(a)) * (span / (after.frame - a.frame));
                return Vector3.Lerp(get(a),get(b),t*t*(3-2*t)) + t*(1-t)*((1-t)*v0 - t*v1);
            }
            var hips = bones["pelvis"];
            hips.position = Sample(k => k.pelvis) * .01f;
            var hip = Sample(k => k.hips);
            var chest = Sample(k => k.chest);
            Rotate("pelvis", hip);
            Rotate("spine_01", Vector3.Lerp(hip,chest,.33f));
            Rotate("spine_02", Vector3.Lerp(hip,chest,.69f));
            Rotate("spine_03", chest);
            Rotate("neck_01", chest * .66f);
            Rotate("head", new Vector3(chest.x*.42f+4, chest.y*.09f, chest.z*.25f));

            // Begin each solve from the bind clavicles so adjacent clips match at guard.
            foreach (var shoulder in shoulders)
                Set(shoulder, bones["spine_03"].rotation * Quaternion.Inverse(rest["spine_03"]));
            var center = (bones["upperarm_l"].position + bones["upperarm_r"].position) * .5f;
            Arm("_l", -1, center, Sample(k => k.left), poses == Slam, Mathf.Lerp(a.hook,b.hook,t));
            Arm("_r", 1, center, Sample(k => k.right), poses == Slam, 0);
            Leg("_l", -1, Sample(k => k.front));
            Leg("_r", 1, Sample(k => k.back));
            Record(hips,"m_LocalPosition.x",hips.localPosition.x);
            Record(hips,"m_LocalPosition.y",hips.localPosition.y);
            Record(hips,"m_LocalPosition.z",hips.localPosition.z);
            foreach (var bone in animated)
            {
                var q = bone.localRotation;
                if (rotations.TryGetValue(bone, out var last) && Quaternion.Dot(q,last)<0)
                    q = new Quaternion(-q.x,-q.y,-q.z,-q.w);
                rotations[bone] = q;
                Record(bone,"m_LocalRotation.x",q.x);
                Record(bone,"m_LocalRotation.y",q.y);
                Record(bone,"m_LocalRotation.z",q.z);
                Record(bone,"m_LocalRotation.w",q.w);
            }
        }
        AnimationUtility.SetEditorCurves(clip, channels.Keys.ToArray(), channels.Values.ToArray());
        clip.EnsureQuaternionContinuity();
        EditorUtility.SetDirty(clip);
        return new RigStrikeSet.Strike { clip=clip, contactFrame=contact, radius=poses==Slam ? 7 : 4,
            power=poses==Slam ? 420 : 240, impact=AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/RegularImpactsSFX/"+sound+".wav") };
    }

    readonly HashSet<Transform> animated = new();
    void Rotate(string bone, Vector3 angles) => Set(bone, Quaternion.Euler(angles));
    void Set(string bone, Quaternion swing)
    {
        bones[bone].rotation = swing * rest[bone];
        animated.Add(bones[bone]);
    }

    void Arm(string suffix, int side, Vector3 center, Vector3 wrist, bool slam, float hook)
    {
        var target = center + wrist * .01f;
        float reach = Mathf.InverseLerp(.4f,.65f,Vector3.Distance(bones["upperarm"+suffix].position,target));
        var shrug = Quaternion.Euler(0,-side*reach*13,side*(reach*8+Mathf.Max(0,wrist.y)*.42f));
        Set("clavicle"+suffix, shrug * bones["spine_03"].rotation * Quaternion.Inverse(rest["spine_03"]));
        var pole = Vector3.Lerp(new Vector3(side*.65f,-1,-.65f),new Vector3(-1,-.12f,-.25f),hook);
        // Roll the elbow plane with the overhead arc to avoid a flip as
        // the wrists cross the vertical above the shoulders.
        if (slam)
            pole = Vector3.Lerp(pole, new Vector3(side,-wrist.z*.02f,wrist.y*.02f), Mathf.InverseLerp(20,9,Mathf.Abs(wrist.x)));
        var lower = Limb("upperarm"+suffix,"lowerarm"+suffix,"hand"+suffix,target,pole,Vector3.right*side,Vector3.back);
        Set("hand"+suffix,lower);
    }

    void Leg(string suffix, int side, Vector3 step)
    {
        string foot = "foot"+suffix;
        float yaw = side < 0 ? -10f + step.z * 1.65f : 38f - step.z;
        var pivot = Quaternion.Euler(step.z,yaw,0);
        var toe = new Vector3(side*.215f,.012f + Mathf.Max(0,step.y)*.01f,step.x*.01f);
        var ankle = toe + pivot * new Vector3(0,.078f,-.123f);
        Limb("thigh"+suffix,"calf"+suffix,foot,ankle,new Vector3(side*.45f,0,1),Vector3.down,Vector3.forward);
        Set(foot,pivot);
        Rotate("ball"+suffix,new Vector3(0,yaw,0));
    }

    Quaternion Limb(string upper, string lower, string end, Vector3 target, Vector3 pole, Vector3 axis, Vector3 bend)
    {
        Vector3 a = bones[upper].position, b = bones[lower].position, c = bones[end].position;
        float u = Vector3.Distance(a,b), v = Vector3.Distance(b,c);
        var dir = (target-a).normalized;
        float d = Mathf.Clamp((target-a).magnitude,Mathf.Abs(u-v)+.01f,(u+v)*.994f);
        float x = (u*u+d*d-v*v)/(2*d);
        var hint = Vector3.ProjectOnPlane(pole,dir).normalized;
        var elbow = dir*x + hint*Mathf.Sqrt(Mathf.Max(0,u*u-x*x));
        var from = Quaternion.Inverse(Quaternion.LookRotation(axis,bend));
        Set(upper,Quaternion.LookRotation(elbow,hint)*from);
        var swing = Quaternion.LookRotation(dir*d-elbow,hint)*from;
        Set(lower,swing);
        return swing;
    }
}
