using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Convert Blender world-space deltas onto the exact Unity rest axes (including FBX pre-rotations).
public static class OperatorCombatImporter
{
    [System.Serializable] class Library { public Take[] takes = null; }
    [System.Serializable] class Take { public string name = null; public string[] bones = null; public float[] data = null; }

    [MenuItem("Tools/Rig/Import operator combat")]
    public static void Import()
    {
        const string folder = "Assets/Resources/Fighting/Operator";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Resources/Fighting", "Operator");
        var library = JsonUtility.FromJson<Library>(File.ReadAllText("ArtSource/Blender/Exports/OperatorCombat.json"));
        var prefab = Resources.Load<GameObject>("NicholasTacticalPlayer");
        foreach (var take in library.takes)
        {
            var player = Object.Instantiate(prefab);
            try
            {
                var model = player.transform.Find("Model");
                var map = model.Find("Armature/root/pelvis").GetComponentsInChildren<Transform>().ToDictionary(b => b.name);
                var bones = take.bones.Select(n => map[n]).ToArray();
                var bind = bones.Select(b => b.rotation).ToArray();
                var path = folder + "/" + take.name + ".anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (!clip) AssetDatabase.CreateAsset(clip = new AnimationClip(), path);
                clip.ClearCurves();
                clip.frameRate = 60;
                var curves = new Dictionary<EditorCurveBinding,AnimationCurve>();
                var last = new Quaternion[bones.Length];
                int cursor = 0;
                float Next() => take.data[cursor++];
                for (int frame = 0; cursor < take.data.Length; frame++)
                {
                    bones[0].position = new Vector3(Next(), Next(), Next());
                    for (int i = 0; i < bones.Length; i++)
                    {
                        var bone = bones[i];
                        bone.rotation = new Quaternion(Next(), Next(), Next(), Next()) * bind[i];
                        var q = bone.localRotation;
                        if (Quaternion.Dot(last[i],q)<0) q = new Quaternion(-q.x,-q.y,-q.z,-q.w);
                        last[i] = q;
                        var relative = AnimationUtility.CalculateTransformPath(bone, model);
                        void Key(string property, float value)
                        {
                            var binding = EditorCurveBinding.FloatCurve(relative,typeof(Transform),property);
                            if (!curves.TryGetValue(binding, out var curve)) curves.Add(binding, curve = new AnimationCurve());
                            curve.AddKey(frame / 60f, value);
                        }
                        for (int j = 0; j < 4; j++) Key("m_LocalRotation." + "xyzw"[j], q[j]);
                        if (i == 0)
                            for (int j = 0; j < 3; j++) Key("m_LocalPosition." + "xyz"[j], bone.localPosition[j]);
                    }
                }
                AnimationUtility.SetEditorCurves(clip,curves.Keys.ToArray(),curves.Values.ToArray());
                clip.EnsureQuaternionContinuity();
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = take.name is "Guard" or "Stride" or "Sprint" or "Brace" or "BladeReady";
                AnimationUtility.SetAnimationClipSettings(clip,settings);
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssetIfDirty(clip);
            }
            finally { Object.DestroyImmediate(player); }
        }
    }
}
