using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

public static class RigDeformationAudit
{
    const string NicholasPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string ReferencePath = "Assets/Kevin Iglesias/Human Animations/Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierAssaultRifleM.prefab";
    const string ClipRoot = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";

    static readonly (string label, string path, float normalizedTime)[] Clips = {
        ("idle", "Idles/HumanM@MilitaryIdle01.fbx", 0.35f),
        ("walk_forward", "Movement/Walk/HumanM@Walk01_Forward.fbx", 0.35f),
        ("walk_left", "Movement/Walk/HumanM@Walk01_Left.fbx", 0.35f),
        ("walk_right", "Movement/Walk/HumanM@Walk01_Right.fbx", 0.35f),
        ("run_forward", "Movement/Run/HumanM@Run01_Forward.fbx", 0.35f),
        ("rifle_aim", "Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx", 0.35f),
        ("pistol_aim", "Combat/Gun/HumanM@Gun_Aim01.fbx", 0.35f),
        ("rifle_reload", "Combat/AssaultRifle/HumanM@AssaultRifle_Reload01.fbx", 0.45f),
    };

    public static string Audit()
    {
        var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(temp);
        var sb = new StringBuilder();
        try
        {
            var nick = Instantiate(NicholasPath, Vector3.zero);
            var reference = Instantiate(ReferencePath, new Vector3(3, 0, 0));
            var nickModel = new ModelData(nick);
            var refModel = new ModelData(reference);
            ReportModel(sb, "NICHOLAS", nick, nickModel);
            ReportModel(sb, "REFERENCE", reference, refModel);
            sb.AppendLine("Edge-length ratios are measured against each model's own idle pose; lower is better, and the reference model is the control.");
            foreach (var c in Clips)
            {
                var clip = LoadClip(c.path);
                if (clip == null) { sb.AppendLine(c.label + ": missing clip"); continue; }
                Sample(nick, clip, c.normalizedTime);
                Sample(reference, clip, c.normalizedTime);
                sb.AppendLine($"{c.label}: Nicholas {nickModel.Measure()} | Reference {refModel.Measure()}");
            }
            return sb.ToString();
        }
        finally
        {
            EditorSceneManager.CloseScene(temp, true);
        }
    }

    public static string Capture()
    {
        const string outDir = "Screenshots/rig_audit";
        Directory.CreateDirectory(outDir);
        var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(temp);
        try
        {
            var root = new GameObject("RIG_AUDIT_ROOT");
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(root.transform);
            floor.transform.localScale = new Vector3(0.3f, 1, 0.3f);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            floor.GetComponent<Renderer>().sharedMaterial = new Material(shader) { color = new Color(0.20f, 0.21f, 0.23f) };
            var key = new GameObject("Key").AddComponent<Light>();
            key.transform.SetParent(root.transform);
            key.type = LightType.Directional;
            key.intensity = 2.1f;
            key.transform.rotation = Quaternion.Euler(38, -30, 0);
            key.shadows = LightShadows.Soft;
            var fill = new GameObject("Fill").AddComponent<Light>();
            fill.transform.SetParent(root.transform);
            fill.type = LightType.Directional;
            fill.intensity = 0.75f;
            fill.transform.rotation = Quaternion.Euler(18, 145, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.34f, 0.38f);

            var character = Instantiate(NicholasPath, Vector3.zero);
            character.transform.SetParent(root.transform);
            character.transform.rotation = Quaternion.identity;
            var body = character.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.sharedMesh != null ? r.sharedMesh.vertexCount : 0).First();
            foreach (var r in character.GetComponentsInChildren<Renderer>(true)) r.enabled = r == body;

            var camGo = new GameObject("AuditCamera");
            camGo.transform.SetParent(root.transform);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 32;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 30;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.07f, 0.08f, 0.10f);
            var target = new Vector3(0, 0.92f, 0);
            foreach (var c in Clips)
            {
                var clip = LoadClip(c.path);
                if (clip == null) continue;
                Sample(character, clip, c.normalizedTime);
                Render(cam, target + new Vector3(0, 0.08f, 3.4f), target, Path.Combine(outDir, c.label + "_front.png"));
                Render(cam, target + new Vector3(3.4f, 0.08f, 0), target, Path.Combine(outDir, c.label + "_side.png"));
            }
            return $"captured {Clips.Length * 2} rig audit images to {outDir}";
        }
        finally
        {
            EditorSceneManager.CloseScene(temp, true);
        }
    }

    static GameObject Instantiate(string path, Vector3 position)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = position;
        go.transform.rotation = Quaternion.identity;
        var animator = go.GetComponentInChildren<Animator>(true);
        if (animator != null) animator.enabled = false;
        return go;
    }

    static AnimationClip LoadClip(string relative)
    {
        string path = ClipRoot + relative;
        return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }

    static void Sample(GameObject go, AnimationClip clip, float normalizedTime)
    {
        var animator = go.GetComponentInChildren<Animator>(true);
        clip.SampleAnimation(animator != null ? animator.gameObject : go, Mathf.Clamp01(normalizedTime) * clip.length);
    }

    static void ReportModel(StringBuilder sb, string label, GameObject go, ModelData model)
    {
        var animator = go.GetComponentInChildren<Animator>(true);
        sb.AppendLine($"=== {label} avatar={(animator != null && animator.avatar != null ? animator.avatar.name : "none")} valid={animator != null && animator.avatar != null && animator.avatar.isValid} human={animator != null && animator.avatar != null && animator.avatar.isHuman}");
        if (animator == null) return;
        var missing = new List<string>();
        foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
        {
            if (bone == HumanBodyBones.LastBone) continue;
            if (animator.GetBoneTransform(bone) == null) missing.Add(bone.ToString());
        }
        sb.AppendLine($"mappedBones={Enum.GetValues(typeof(HumanBodyBones)).Length - 1 - missing.Count}/{Enum.GetValues(typeof(HumanBodyBones)).Length - 1} missing={string.Join(",", missing)}");
        sb.AppendLine($"bodyMesh={model.Renderer.name} vertices={model.Mesh.vertexCount} bones={model.Renderer.bones.Length} bindPoses={model.Mesh.bindposes.Length} weightSets={model.Mesh.boneWeights.Length}");
        sb.AppendLine($"weightSum min={model.MinWeight:F4} max={model.MaxWeight:F4} unnormalized={model.UnnormalizedWeights} zero={model.ZeroWeights}");
        var leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        var rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        var leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var leftLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        var rightLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        float leftArm = Segment(leftUpperArm, leftLowerArm) + Segment(leftLowerArm, leftHand);
        float rightArm = Segment(rightUpperArm, rightLowerArm) + Segment(rightLowerArm, rightHand);
        float leftLeg = Segment(leftUpperLeg, leftLowerLeg);
        float rightLeg = Segment(rightUpperLeg, rightLowerLeg);
        sb.AppendLine($"boneLengths armL={leftArm:F3} armR={rightArm:F3} upperLegL={leftLeg:F3} upperLegR={rightLeg:F3} asymmetry arms={Mathf.Abs(leftArm - rightArm):F4} legs={Mathf.Abs(leftLeg - rightLeg):F4}");
        var badScales = go.GetComponentsInChildren<Transform>(true).Where(t => (t.localScale - Vector3.one).sqrMagnitude > 0.0001f).Take(12).Select(t => t.name + "=" + t.localScale.ToString("F3)"));
        sb.AppendLine("nonUnitScales=" + string.Join(",", badScales));
    }

    static float Segment(Transform a, Transform b) => a != null && b != null ? Vector3.Distance(a.position, b.position) : 0f;

    static void Render(Camera cam, Vector3 position, Vector3 target, string path)
    {
        cam.transform.position = position;
        cam.transform.rotation = Quaternion.LookRotation(target - position, Vector3.up);
        var rt = new RenderTexture(800, 800, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        cam.Render();
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
        RenderTexture.active = previous;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(texture);
    }

    sealed class ModelData
    {
        public readonly SkinnedMeshRenderer Renderer;
        public readonly Mesh Mesh;
        public readonly int[] EdgeA;
        public readonly int[] EdgeB;
        public readonly float[] RestLengths;
        public readonly float MinWeight;
        public readonly float MaxWeight;
        public readonly int UnnormalizedWeights;
        public readonly int ZeroWeights;
        readonly Mesh baked = new Mesh();

        public ModelData(GameObject root)
        {
            Renderer = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.sharedMesh != null ? r.sharedMesh.vertexCount : 0).First();
            Mesh = Renderer.sharedMesh;
            var tris = Mesh.triangles;
            EdgeA = new int[tris.Length];
            EdgeB = new int[tris.Length];
            for (int i = 0; i < tris.Length; i += 3)
            {
                EdgeA[i] = tris[i]; EdgeB[i] = tris[i + 1];
                EdgeA[i + 1] = tris[i + 1]; EdgeB[i + 1] = tris[i + 2];
                EdgeA[i + 2] = tris[i + 2]; EdgeB[i + 2] = tris[i];
            }
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            int unnormalized = 0, zero = 0;
            foreach (var w in Mesh.boneWeights)
            {
                float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                min = Mathf.Min(min, sum);
                max = Mathf.Max(max, sum);
                if (Mathf.Abs(sum - 1f) > 0.01f) unnormalized++;
                if (sum <= 0.0001f) zero++;
            }
            MinWeight = min; MaxWeight = max; UnnormalizedWeights = unnormalized; ZeroWeights = zero;
            Bake();
            var vertices = baked.vertices;
            RestLengths = new float[EdgeA.Length];
            for (int i = 0; i < EdgeA.Length; i++) RestLengths[i] = Vector3.Distance(vertices[EdgeA[i]], vertices[EdgeB[i]]);
        }

        void Bake()
        {
            baked.Clear();
            Renderer.BakeMesh(baked, false);
        }

        public string Measure()
        {
            Bake();
            var vertices = baked.vertices;
            var ratios = new List<float>(EdgeA.Length);
            int severe = 0;
            for (int i = 0; i < EdgeA.Length; i++)
            {
                float rest = RestLengths[i];
                if (rest < 0.00001f) continue;
                float ratio = Vector3.Distance(vertices[EdgeA[i]], vertices[EdgeB[i]]) / rest;
                ratios.Add(ratio);
                if (ratio < 0.5f || ratio > 2f) severe++;
            }
            ratios.Sort();
            float P(float p) => ratios[Mathf.Clamp((int)(p * (ratios.Count - 1)), 0, ratios.Count - 1)];
            return $"p95={P(0.95f):F2} p99={P(0.99f):F2} max={ratios[ratios.Count - 1]:F2} severe={100f * severe / ratios.Count:F2}%";
        }
    }
}