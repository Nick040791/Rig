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

    public const string MergedDir = Dir + "/Merged";
    public const string PalettePath = MergedDir + "/Civilian_Palette.png";
    public const string PaletteMatPath = MergedDir + "/Civilian_Palette.mat";
    public static string MergedMeshPath(string model) => MergedDir + "/" + model + "_Merged.asset";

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
            yield return MergedMeshPath(m);
        }
        yield return ControllerPath;
        yield return PaletteMatPath;
        yield return PalettePath;
        yield return ClipDir + "Stand--Idle.anim.fbx";
        yield return ClipDir + "Locomotion--Walk_N.anim.fbx";
        yield return ClipDir + "Locomotion--Run_N.anim.fbx";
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
            if (!mi.isReadable) { mi.isReadable = true; dirty = true; }   // needed once to bake the merged palette mesh
            if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
            if (dirty) mi.SaveAndReimport();
        }

        // 1b. One merged mesh per model: its 11 colour materials are baked into a shared palette texture, so every civilian is a
        // single submesh with ONE shared material (1 draw per civilian instead of 11) and all nine variants batch together.
        var palette = BakePalette(out var mergedMeshes);
        if (palette == null) return "palette bake failed";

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
                smr.sharedMesh = mergedMeshes[m];
                smr.sharedMaterials = new[] { palette };
                smr.updateWhenOffscreen = false;
                smr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                smr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }

            // Hit volume (world-space 1.8 m x 0.6 m); bullets resolve it through Combatant (blood VFX, head/limb zones).
            var cap = go.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, 0.9f, 0f); cap.radius = 0.3f; cap.height = 1.8f;
            var rb = go.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;

            var cb = go.AddComponent<Combatant>();
            cb.displayName = "CIVILIAN"; cb.maxHealth = 60f; cb.health = 60f; cb.isPlayer = false; cb.tintOnDamage = false; cb.splatterBlood = true;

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

    const int Cols = 12, CellPx = 4;

    static Material BakePalette(out Dictionary<string, Mesh> merged)
    {
        merged = new Dictionary<string, Mesh>();
        Zone1KitBuilder.EnsureFolder(MergedDir);
        int W = Cols * CellPx, H = Models.Length * CellPx;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        var px = new Color32[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(128, 128, 128, 255);
        var meshes = new List<(string m, Mesh mesh, Material[] mats, int row)>();
        for (int row = 0; row < Models.Length; row++)
        {
            string m = Models[row];
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "/" + m + ".prefab");
            var smr = src != null ? src.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (smr == null || smr.sharedMesh == null) return null;
            var mats = smr.sharedMaterials;
            for (int c = 0; c < mats.Length && c < Cols; c++)
            {
                Color col = mats[c] != null ? (mats[c].HasProperty("_BaseColor") ? mats[c].GetColor("_BaseColor") : mats[c].color) : Color.magenta;
                for (int y = 0; y < CellPx; y++) for (int x = 0; x < CellPx; x++) px[(row * CellPx + y) * W + c * CellPx + x] = col;
            }
            meshes.Add((m, smr.sharedMesh, mats, row));
        }
        tex.SetPixels32(px); tex.Apply();
        File.WriteAllBytes(PalettePath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(PalettePath, ImportAssetOptions.ForceUpdate);
        var ti = (TextureImporter)AssetImporter.GetAtPath(PalettePath);
        ti.sRGBTexture = true; ti.mipmapEnabled = false; ti.filterMode = FilterMode.Point; ti.wrapMode = TextureWrapMode.Clamp;
        ti.textureCompression = TextureImporterCompression.Uncompressed; ti.maxTextureSize = 64;
        ti.SaveAndReimport();
        var palTex = AssetDatabase.LoadAssetAtPath<Texture2D>(PalettePath);

        var mat = AssetDatabase.LoadAssetAtPath<Material>(PaletteMatPath);
        if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, PaletteMatPath); }
        mat.SetTexture("_BaseMap", palTex); mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Smoothness", 0.18f); mat.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(mat);

        foreach (var (m, src, mats, row) in meshes)
        {
            var V = new List<Vector3>(); var N = new List<Vector3>(); var UV = new List<Vector2>(); var BW = new List<BoneWeight>(); var T = new List<int>();
            var sv = src.vertices; var sn = src.normals; var sw = src.boneWeights;
            for (int sub = 0; sub < src.subMeshCount; sub++)
            {
                var remap = new Dictionary<int, int>();
                var uv = new Vector2((Mathf.Min(sub, Cols - 1) * CellPx + CellPx * 0.5f) / W, (row * CellPx + CellPx * 0.5f) / H);
                foreach (int idx in src.GetTriangles(sub))
                {
                    if (!remap.TryGetValue(idx, out int ni))
                    {
                        ni = V.Count; remap[idx] = ni;
                        V.Add(sv[idx]); N.Add(sn[idx]); UV.Add(uv); BW.Add(sw[idx]);
                    }
                    T.Add(ni);
                }
            }
            var mesh = new Mesh { name = m + "_Merged" };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetUVs(0, UV); mesh.boneWeights = BW.ToArray(); mesh.bindposes = src.bindposes;
            mesh.SetTriangles(T, 0); mesh.bounds = src.bounds;
            string mp = MergedMeshPath(m);
            AssetDatabase.DeleteAsset(mp);
            AssetDatabase.CreateAsset(mesh, mp);
            merged[m] = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
        }
        AssetDatabase.SaveAssets();
        return mat;
    }

    static AnimationClip LoadClip(string file, string clipName) =>
        AssetDatabase.LoadAllAssetsAtPath(ClipDir + file).OfType<AnimationClip>().FirstOrDefault(c => c.name == clipName && !c.name.StartsWith("__preview"));
}
