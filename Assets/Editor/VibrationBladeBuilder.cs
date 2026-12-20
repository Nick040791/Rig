using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections.Generic;
using System.Linq;

/// Builds the vibration blade prefab from the Meshy tactical vibro sword:
/// imports Assets/Weapons/VibrationBlade/Models/VibrationBlade.fbx (Blender
/// split of the Meshy export into Blade + Hilt parts, origins at the guard
/// cut and the grip centre), builds ONE URP Lit material from the Meshy
/// texture set (BaseColor / Normal / packed MetallicGloss / cyan Emission),
/// authors the materialize AnimationClip (hilt pop -> blade extends from the
/// guard with overshoot and a decaying vibration jitter -> settle, 1.6 s),
/// saves Assets/Resources/Weapons/VibrationBlade.prefab (root = hand socket,
/// blade hidden until VibrationBladeMaterialize.SelectBlade()), and a variant
/// of NicholasTacticalPlayer with the blade attached at the right hand
/// (Assets/Resources/NicholasTacticalPlayer_Blade.prefab).
/// The original player prefab and shared combat/rig code are not modified.
public static class VibrationBladeBuilder
{
    const string ModelPath = "Assets/Weapons/VibrationBlade/Models/VibrationBlade.fbx";
    const string MatDir = "Assets/Weapons/VibrationBlade/Materials";
    const string TexDir = "Assets/Weapons/VibrationBlade/Textures";
    const string ClipPath = "Assets/Weapons/VibrationBlade/Animations/BladeMaterialize.anim";
    const string PrefabPath = "Assets/Resources/Weapons/VibrationBlade.prefab";
    const string PlayerPrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string VariantPath = "Assets/Resources/NicholasTacticalPlayer_Blade.prefab";
    const string MatPath = MatDir + "/MeshySwordMat.mat";

    // Orientation is baked into the prefab's Contents node because the held
    // root rotation is driven by WeaponHold from the socket/grip data.
    // In model space the sword length runs along +Y with the tip at y=0
    // (Blade origin at the guard cut y=1.01, Hilt origin at the grip y=1.27).
    // ContentsEuler was tuned live in Play Mode on the spawned player's
    // hand_r/WeaponSocket: it maps model -Y (tip direction) to world up and
    // model +Z (blade flat normal) to player forward at the rest pose, so
    // the blade points UP from the right fist, flat facing forward.
    // (Verified: Screenshots/DiagMeshySword_c_full.png.)
    static readonly Vector3 ContentsEuler = new Vector3(352.3f, 358.8f, 180.1f);
    // Grip centre in model space (Hilt origin y). The model instance is
    // offset by -GripOffset so the grip sits at the contents/socket origin.
    static readonly Vector3 GripOffset = new Vector3(0f, 1.27f, 0f);
    static readonly Vector3 SocketEuler = Vector3.zero;
    static readonly Vector3 SocketPos = Vector3.zero;

    [MenuItem("Tools/Nicholas/Build Vibration Blade")]
    public static string Run()
    {
        EnsureFolder("Assets/Weapons");
        EnsureFolder("Assets/Weapons/VibrationBlade");
        EnsureFolder("Assets/Weapons/VibrationBlade/Models");
        EnsureFolder(MatDir);
        EnsureFolder(TexDir);
        EnsureFolder("Assets/Weapons/VibrationBlade/Animations");

        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (imp != null && imp.importAnimation)
        {
            imp.importAnimation = false; // we author one clean clip below
            imp.SaveAndReimport();
        }
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null) return "MISSING MODEL " + ModelPath;

        SetupTexture(TexDir + "/MeshySword_BaseColor.png", TextureImporterType.Default, true, 4096);
        SetupTexture(TexDir + "/MeshySword_Normal.png", TextureImporterType.NormalMap, false, 4096);
        SetupTexture(TexDir + "/MeshySword_MetallicGloss.png", TextureImporterType.Default, false, 2048);
        SetupTexture(TexDir + "/MeshySword_Emission.png", TextureImporterType.Default, true, 4096);
        var swordMat = BuildMaterial();

        var oldScene = SceneManager.GetActiveScene();
        var buildScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(buildScene);
        var root = new GameObject("VibrationBlade");
        var contents = new GameObject("Contents");
        contents.transform.SetParent(root.transform, false);
        contents.transform.localRotation = Quaternion.Euler(ContentsEuler);
        var modelInst = (GameObject)PrefabUtility.InstantiatePrefab(model, contents.transform);
        modelInst.name = "MeshySword";
        modelInst.transform.localPosition = -GripOffset; // grip at socket origin
        modelInst.transform.localRotation = Quaternion.identity;

        Transform Find(string n) => modelInst.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(t => t.name == n);
        var blade = Find("Blade");
        var hilt = Find("Hilt");
        if (blade == null || hilt == null)
        {
            Object.DestroyImmediate(root);
            EditorSceneManager.CloseScene(buildScene, true);
            if (oldScene.IsValid() && oldScene.isLoaded) SceneManager.SetActiveScene(oldScene);
            return $"FAILED: Blade/Hilt parts not found in {ModelPath} (Blade={blade != null}, Hilt={hilt != null})";
        }
        int tris = 0;
        foreach (var r in modelInst.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterial = swordMat;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) tris += (int)mf.sharedMesh.triangles.Length / 3;
        }
        string bladeBounds = blade.GetComponent<Renderer>() != null
            ? blade.GetComponent<Renderer>().bounds.size.ToString("0.000") : "?";
        string hiltBounds = hilt.GetComponent<Renderer>() != null
            ? hilt.GetComponent<Renderer>().bounds.size.ToString("0.000") : "?";

        var clip = GetOrCreateMaterializeClip(contents, modelInst);
        var anim = contents.AddComponent<Animation>();
        anim.clip = clip;
        var player = root.AddComponent<VibrationBladeMaterialize>();
        player.anim = anim;
        player.bladeRoot = modelInst;
        modelInst.SetActive(false); // opt-in only: hidden until SelectBlade()

        // Materialize flash light + spark burst at the emitter (Blade origin = guard cut).
        var flashGo = new GameObject("MaterializeFlash");
        flashGo.transform.SetParent(blade, false);
        var fl = flashGo.AddComponent<Light>();
        fl.type = LightType.Point;
        fl.color = new Color(0.4f, 0.9f, 1f);
        fl.intensity = 0f;
        fl.range = 9f;
        fl.shadows = LightShadows.None;
        player.flashLight = fl;

        var sparkMat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/SparkMat.mat");
        if (sparkMat == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            sparkMat = new Material(sh) { name = "SparkMat", color = new Color(0.6f, 0.95f, 1f, 1f) };
            AssetDatabase.CreateAsset(sparkMat, MatDir + "/SparkMat.mat");
        }
        var sparkGo = new GameObject("MaterializeSparks");
        sparkGo.transform.SetParent(blade, false);
        sparkGo.transform.localRotation = Quaternion.Euler(180f, 0f, 0f); // cone along blade (-Y local)
        var ps = sparkGo.AddComponent<ParticleSystem>();
        var mm = ps.main;
        mm.duration = 0.45f;
        mm.loop = false;
        mm.playOnAwake = false;
        mm.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
        mm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
        mm.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
        mm.gravityModifier = 0.25f;
        mm.simulationSpace = ParticleSystemSimulationSpace.World;
        mm.startColor = new ParticleSystem.MinMaxGradient(new Color(0.6f, 0.95f, 1f, 1f));
        var em = ps.emission;
        em.rateOverTime = 0;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 40) });
        var shp = ps.shape;
        shp.shapeType = ParticleSystemShapeType.Cone;
        shp.angle = 14f;
        shp.radius = 0.015f;
        sparkGo.GetComponent<ParticleSystemRenderer>().material = sparkMat;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        player.sparks = ps;

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool okPrefab);
        Object.DestroyImmediate(root);
        EditorSceneManager.CloseScene(buildScene, true);
        if (oldScene.IsValid() && oldScene.isLoaded) SceneManager.SetActiveScene(oldScene);
        if (!okPrefab) return "FAILED to save prefab " + PrefabPath;

        // Variant of the player prefab with the blade on the right hand.
        var playerContents = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        var hand = playerContents.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(t => t.name == "RightHand" || t.name == "hand_r" || t.name.EndsWith("RightHand"));
        if (hand == null)
        {
            var names = string.Join(", ", playerContents.GetComponentsInChildren<Transform>(true)
                .Select(t => t.name).Where(n => n.ToLower().Contains("hand")).Distinct().Take(12));
            PrefabUtility.UnloadPrefabContents(playerContents);
            return $"saved {PrefabPath} but hand bone not found in player prefab (hand-like transforms: {names})";
        }
        var bladePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var bladeInst = (GameObject)PrefabUtility.InstantiatePrefab(bladePrefab, hand);
        bladeInst.name = "VibrationBlade_RHand";
        bladeInst.transform.localPosition = SocketPos;
        bladeInst.transform.localRotation = Quaternion.Euler(SocketEuler);
        bladeInst.transform.localScale = Vector3.one;
        PrefabUtility.SaveAsPrefabAsset(playerContents, VariantPath, out bool okVariant);
        string handPath = RelPath(playerContents.transform, hand);
        PrefabUtility.UnloadPrefabContents(playerContents);

        // Remove superseded procedural-blade materials (no longer referenced).
        foreach (var old in new[] { "BladeBlack", "BladeSilver", "GlowCyan", "GripBlack", "HiltDark" })
        {
            string p = MatDir + "/" + old + ".mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(p) != null) AssetDatabase.DeleteAsset(p);
        }
        AssetDatabase.SaveAssets();

        return $"saved {PrefabPath} + variant {VariantPath}: material={swordMat.name} clip={clip.name}({clip.length:0.00}s) " +
               $"tris={tris} bladeBounds={bladeBounds} hiltBounds={hiltBounds} gripOffset={GripOffset} " +
               $"contentsEuler={ContentsEuler} hand={handPath} socketEuler={SocketEuler} variantOk={okVariant}";
    }

    static void SetupTexture(string path, TextureImporterType type, bool srgb, int maxSize)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return;
        bool dirty = imp.textureType != type || imp.sRGBTexture != srgb || imp.maxTextureSize != maxSize;
        imp.textureType = type;
        imp.sRGBTexture = srgb;
        imp.maxTextureSize = maxSize;
        imp.textureCompression = TextureImporterCompression.Compressed;
        if (dirty) imp.SaveAndReimport();
    }

    static Material BuildMaterial()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (existing != null) AssetDatabase.DeleteAsset(MatPath);
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "MeshySwordMat" };
        var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/MeshySword_BaseColor.png");
        var normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/MeshySword_Normal.png");
        var metalGloss = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/MeshySword_MetallicGloss.png");
        var emissionMap = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/MeshySword_Emission.png");
        if (baseMap != null) mat.SetTexture("_BaseMap", baseMap);
        if (normalMap != null)
        {
            mat.SetTexture("_NormalMap", normalMap);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetFloat("_NormalScale", 1f);
        }
        if (metalGloss != null)
        {
            // URP packed map: R = metallic, A = smoothness (1 - roughness).
            mat.SetTexture("_MetallicGlossMap", metalGloss);
            mat.EnableKeyword("_METALLICGLOSSMAP");
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
        }
        if (emissionMap != null)
        {
            // Cyan glow strip only (emission map is black elsewhere).
            mat.SetTexture("_EmissionMap", emissionMap);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.35f, 1.1f, 1.25f, 1f));
        }
        mat.SetFloat("_OcclusionStrength", 0f);
        AssetDatabase.CreateAsset(mat, MatPath);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static string RelPath(Transform root, Transform t)
    {
        var parts = new List<string>();
        for (var c = t; c != null && c != root; c = c.parent) parts.Add(c.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    static AnimationClip GetOrCreateMaterializeClip(GameObject animRoot, GameObject modelRoot)
    {
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath) != null)
            AssetDatabase.DeleteAsset(ClipPath);
        var clip = new AnimationClip
        {
            name = "BladeMaterialize",
            frameRate = 30f,
            legacy = true,
        };

        Transform Find(string n) => modelRoot.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(t => t.name == n);
        var blade = Find("Blade");
        var hilt = Find("Hilt");

        void Curve(Transform target, string prop, params (float t, float v)[] keys)
        {
            if (target == null) return;
            string path = RelPath(animRoot.transform, target);
            var curve = new AnimationCurve(keys.Select(k => new Keyframe(k.t, k.v)).ToArray());
            clip.SetCurve(path, typeof(Transform), prop, curve);
        }

        // Total 1.6 s. Hilt (guard+grip) pops in from the grip centre with a
        // slight overshoot while the blade is still retracted inside it.
        foreach (var ax in new[] { "x", "y", "z" })
            Curve(hilt, "localScale." + ax,
                (0f, 0.001f), (0.16f, 1.12f), (0.30f, 0.97f), (0.44f, 1f), (1.6f, 1f));
        // Blade scales along its length axis (local Y; origin at the guard cut,
        // geometry toward the tip at -Y): hold, extend, overshoot, then a short
        // decaying vibration jitter while settling.
        Curve(blade, "localScale.y",
            (0f, 0.02f), (0.26f, 0.02f), (0.92f, 1f), (1.05f, 1.045f),
            (1.17f, 0.985f), (1.29f, 1.018f), (1.41f, 0.997f), (1.6f, 1f));
        foreach (var ax in new[] { "x", "z" })
            Curve(blade, "localScale." + ax,
                (0f, 1f), (0.92f, 1f), (1.05f, 1.06f), (1.29f, 0.99f), (1.6f, 1f));
        // Micro lateral vibration while settling (decaying, ~2.5 mm peak).
        // NOTE: legacy clips zero any localPosition axis with no curve, so
        // y/z must be keyed at the Blade's baseline local position (1.01, 0).
        Vector3 bladeBasePos = blade != null ? blade.localPosition : new Vector3(0f, 1.01f, 0f);
        Curve(blade, "localPosition.y", (0f, bladeBasePos.y), (1.6f, bladeBasePos.y));
        Curve(blade, "localPosition.z", (0f, bladeBasePos.z), (1.6f, bladeBasePos.z));
        Curve(blade, "localPosition.x",
            (0f, bladeBasePos.x), (0.92f, bladeBasePos.x), (1.05f, bladeBasePos.x + 0.0025f), (1.17f, bladeBasePos.x - 0.002f),
            (1.29f, bladeBasePos.x + 0.0012f), (1.41f, bladeBasePos.x - 0.0006f), (1.6f, bladeBasePos.x));

        AssetDatabase.CreateAsset(clip, ClipPath);
        return clip;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path;
        var parts = new List<string>();
        while (!AssetDatabase.IsValidFolder(parent))
        {
            parts.Add(parent);
            int i = parent.LastIndexOf('/');
            if (i < 0) break;
            parent = parent.Substring(0, i);
        }
        parts.Reverse();
        foreach (var p in parts)
        {
            int i = p.LastIndexOf('/');
            string folder = p.Substring(i + 1);
            AssetDatabase.CreateFolder(i >= 0 ? p.Substring(0, i) : "Assets", folder);
        }
    }
}
