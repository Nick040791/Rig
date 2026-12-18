using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// Civilians for Zone 1 built from the Floreswa "Low Poly Character Pack" (9 male variants, Rigify-style generic rigs).
/// 1. Re-imports the pack FBXs as Humanoid so the project's humanoid Starter-Assets clips (Idle/Walk/Run) retarget onto them.
/// 2. Builds Civilian.controller (Idle / Walk / Run states, driven by CivilianAgent via CrossFade).
/// 3. Builds one Civilian_* prefab variant per model (Animator + CivilianAgent + kinematic capsule for bullets).
public static class Zone1CivilianBuilder
{
    public const string PackModels = "Assets/Floreswa/Models";
    public const string PackPrefabs = "Assets/Floreswa/Prefabs";
    public const string Dir = Zone1KitBuilder.Root + "/Civilians";
    public const string ControllerPath = Dir + "/Civilian.controller";
    public const string ClipDir = "Assets/SourceFiles/StarterAssets/ThirdPersonController/Character/Animations/";
    public static readonly string[] Models =
        { "male01_1", "male01_2", "male01_3", "male02_1", "male02_2", "male02_3", "male03_1", "male03_2", "male03_3" };
    /// The pack characters are ~2.6 m tall at import scale (Rigify rig); scale to a 1.8 m adult.
    public const float Scale = 0.69f;

    public static string PrefabPath(string model) => Dir + "/Civilian_" + model + ".prefab";

    /// Every asset the Near cells depend on. Registered as shared Addressables entries so the pack meshes, materials and
    /// humanoid clips live in ONE bundle instead of being duplicated into each of the nine Near-cell bundles.
    public static IEnumerable<string> SharedAssets()
    {
        foreach (var m in Models)
        {
            yield return PrefabPath(m);
            yield return PackPrefabs + "/" + m + ".prefab";
            yield return PackModels + "/" + m + ".fbx";
        }
        yield return ControllerPath;
        yield return ClipDir + "Stand--Idle.anim.fbx";
        yield return ClipDir + "Locomotion--Walk_N.anim.fbx";
        yield return ClipDir + "Locomotion--Run_N.anim.fbx";
        foreach (var f in Directory.GetFiles("Assets/Floreswa/Materials", "*.mat")) yield return f.Replace('\\', '/');
    }

    [MenuItem("Tools/Nicholas/Zone 1/6 Build Civilians")]
    public static string Run()
    {
        Zone1KitBuilder.EnsureFolder(Dir);
        var report = new List<string>();

        // 1. Humanoid import
        foreach (var m in Models)
        {
            string p = PackModels + "/" + m + ".fbx";
            var mi = AssetImporter.GetAtPath(p) as ModelImporter;
            if (mi == null) { report.Add("missing " + p); continue; }
            bool dirty = false;
            if (mi.animationType != ModelImporterAnimationType.Human) { mi.animationType = ModelImporterAnimationType.Human; dirty = true; }
            if (mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel) { mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; dirty = true; }
            if (mi.isReadable) { mi.isReadable = false; dirty = true; }
            if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }

        // 2. Controller
        var idle = LoadClip("Stand--Idle.anim.fbx", "Idle");
        var walk = LoadClip("Locomotion--Walk_N.anim.fbx", "Walk_N");
        var run = LoadClip("Locomotion--Run_N.anim.fbx", "Run_N");
        if (idle == null || walk == null || run == null) return "missing Starter Assets clips: idle=" + (idle != null) + " walk=" + (walk != null) + " run=" + (run != null);
        AssetDatabase.DeleteAsset(ControllerPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        var sm = ctrl.layers[0].stateMachine;
        var sIdle = sm.AddState("Idle"); sIdle.motion = idle;
        var sWalk = sm.AddState("Walk"); sWalk.motion = walk;
        var sRun = sm.AddState("Run"); sRun.motion = run;
        sm.defaultState = sIdle;
        EditorUtility.SetDirty(ctrl);

        // 3. Prefabs
        int ok = 0;
        foreach (var m in Models)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "/" + m + ".prefab");
            var avatar = AssetDatabase.LoadAllAssetsAtPath(PackModels + "/" + m + ".fbx").OfType<Avatar>().FirstOrDefault();
            if (src == null) { report.Add("missing prefab " + m); continue; }
            if (avatar == null || !avatar.isValid || !avatar.isHuman) { report.Add($"{m}: humanoid avatar invalid (valid={(avatar != null && avatar.isValid)} human={(avatar != null && avatar.isHuman)})"); continue; }

            // Wrapper root stays unscaled (Combatant measures hit zones against a 1.8 m body); the model child carries the scale.
            var go = new GameObject("Civilian_" + m);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(src, go.transform);
            model.transform.localPosition = Vector3.zero; model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * Scale;
            foreach (var old in model.GetComponents<Animator>()) Object.DestroyImmediate(old);
            var anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.avatar = avatar;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.updateWhenOffscreen = false;
                smr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                smr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }

            // Hit volume (world-space 1.8 m x 0.6 m); bullets resolve it through Combatant (blood VFX, head/limb zones).
            var cap = go.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, 0.9f, 0f); cap.radius = 0.3f; cap.height = 1.8f;
            var rb = go.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;

            var cb = go.AddComponent<Combatant>();
            cb.displayName = "CIVILIAN"; cb.maxHealth = 60f; cb.health = 60f; cb.isPlayer = false;

            var agent = go.AddComponent<CivilianAgent>();
            agent.animator = anim;
            agent.hitCapsule = cap;

            PrefabUtility.SaveAsPrefabAsset(go, PrefabPath(m));
            Object.DestroyImmediate(go);
            ok++;
        }
        AssetDatabase.SaveAssets();
        string msg = $"Zone1 civilians: {ok}/{Models.Length} prefabs. " + string.Join("; ", report);
        Debug.Log("[Zone1] " + msg);
        return msg;
    }

    static AnimationClip LoadClip(string file, string clipName) =>
        AssetDatabase.LoadAllAssetsAtPath(ClipDir + file).OfType<AnimationClip>().FirstOrDefault(c => c.name == clipName && !c.name.StartsWith("__preview"));
}
