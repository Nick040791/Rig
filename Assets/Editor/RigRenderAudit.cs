using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

/// Milestone 4 render budget audit (spec section 5.2 and the Antigravity checklist row 6). Edit mode, no scene needed:
///   Unity -batchmode -nographics -quit -projectPath . -executeMethod RigRenderAudit.RunBatch
/// Writes Screenshots/rig-m4/render_audit.txt and exits non-zero when a gate fails. The SRP Batcher gates need a graphics device:
/// under -nographics they are reported as [SKIP] (not a pass); RIG_VERIFY_ONLY=M4 runs them in the live scenario. Tools/Rig/Run Render Audit prints it.
///
/// Gates: Forward+, SRP Batcher, GPU Resident Drawer (Instanced Drawing), GPU Occlusion, Render Graph (no compatibility mode),
/// BatchRendererGroup Variants = Keep All, static batching off; every shader a TestArena or Zone 1 scene material uses is
/// SRP Batcher compatible (the PSX Shader Kit included) unless it is a particle / post-process / UI shader that is exempt by
/// design; project-owned static meshes are not Read/Write, project-owned character and clip imports use animation compression,
/// project-owned textures are power-of-two and compressed; shader variant stripping and loading chunks are configured.
public static class RigRenderAudit
{
    public const string ReportPath = "Screenshots/rig-m4/render_audit.txt";
    const string PcRpAsset = "Assets/SourceFiles/Settings/PC_RPAsset.asset";
    const string PcRenderer = "Assets/SourceFiles/Settings/PC_Renderer.asset";

    const string CellsDir = "Assets/Levels/Zone1/Scenes/Cells";

    static readonly string[] BaseScenes =
    {
        "Assets/Scenes/TestArena.unity",
        "Assets/Levels/Zone1/Scenes/WorldData.unity",
        "Assets/Levels/Zone1/Scenes/MapData.unity",
    };

    /// The Zone 1 cell scenes are only reachable through the Addressables group (WorldData does not reference them), so they
    /// are listed explicitly.
    static IEnumerable<string> AuditedScenes =>
        BaseScenes.Concat(Directory.Exists(CellsDir) ? Directory.GetFiles(CellsDir, "*.unity").Select(p => p.Replace('\\', '/')).OrderBy(p => p) : Enumerable.Empty<string>());

    static string SceneLabel(string scene) => scene.StartsWith(CellsDir) ? "Zone1 cells" : Path.GetFileName(scene);

    /// Roots whose assets we author (asset-store packs are audited for information only).
    static readonly string[] OwnedRoots = { "Assets/Levels", "Assets/Characters", "Assets/Models", "Assets/VFX/TestArena" };

    /// Shaders that cannot or need not use the SRP Batcher: particles (instanced billboards), full-screen post-process, skybox, UI, gizmos.
    static bool Exempt(string shaderName)
    {
        string n = shaderName.ToLowerInvariant();
        return n.Contains("particle") || n.Contains("postprocess") || n.Contains("post-process") || n.StartsWith("hidden/")
            || n.Contains("skybox") || n.StartsWith("ui/") || n.Contains("sprites") || n.Contains("text") || n.Contains("flipbook")
            || n.Contains("shockwave") || n.Contains("distortion") || n.Contains("zap") || n.Contains("billboard") || n.Contains("blur")
            || n.Contains("impact frame") || n.Contains("rigtrail") || n.Contains("rigzoom") || n.Contains("decal");
    }

    /// `skipped` rows could not run in this session (no graphics device): reported as [SKIP], never as a pass.
    public struct Row { public string name; public bool pass; public bool skipped; public string detail; }
    static readonly List<Row> rows = new List<Row>();
    public static IReadOnlyList<Row> LastRows => rows;
    static readonly StringBuilder info = new StringBuilder();

    static void Check(string name, bool pass, string detail) => rows.Add(new Row { name = name, pass = pass, detail = detail });
    static void Skip(string name, string reason) => rows.Add(new Row { name = name, pass = false, skipped = true, detail = reason });
    static void Info(string s) => info.AppendLine(s);

    /// Shader Variant Loading Settings (spec 5.2 item 4): variants are loaded in 16 MB chunks and at most 8 stay decompressed, so the
    /// shader memory cap is about 128 MB however many variants the zones use. Idempotent.
    [MenuItem("Tools/Rig/Apply Render Budget Settings")]
    public static void ApplyBudgetSettings()
    {
        PlayerSettings.SetDefaultShaderChunkSizeInMB(16);
        PlayerSettings.SetDefaultShaderChunkCount(8);
        AssetDatabase.SaveAssets();
        Debug.Log("[RigRenderAudit] shader chunks: " + PlayerSettings.GetDefaultShaderChunkSizeInMB() + " MB x " + PlayerSettings.GetDefaultShaderChunkCount());
    }

    public static void ApplyBatch()
    {
        try { ApplyBudgetSettings(); }
        catch (Exception e) { Debug.LogError("[RigRenderAudit] " + e); EditorApplication.Exit(1); return; }
        EditorApplication.Exit(0);
    }

    [MenuItem("Tools/Rig/Run Render Audit")]
    public static void Run()
    {
        rows.Clear(); info.Clear();
        AuditPipeline();
        AuditShaders();
        AuditImports();
        AuditShaderVariants();
        Write();
    }

    public static void RunBatch()
    {
        int code = 1;
        try { Run(); code = rows.All(r => r.pass || r.skipped) ? 0 : 1; }
        catch (Exception e) { Debug.LogError("[RigRenderAudit] " + e); code = 3; }
        EditorApplication.Exit(code);
    }

    static void Write()
    {
        var sb = new StringBuilder();
        int failed = rows.Count(r => !r.pass && !r.skipped), skipped = rows.Count(r => r.skipped), passed = rows.Count(r => r.pass);
        sb.AppendLine("Rig render budget audit (Milestone 4)  " + DateTime.Now.ToString("s"));
        sb.AppendLine("checks passed=" + passed + " failed=" + failed + " skipped=" + skipped);
        sb.AppendLine();
        foreach (var r in rows) sb.AppendLine((r.skipped ? "[SKIP] " : r.pass ? "[PASS] " : "[FAIL] ") + r.name + (string.IsNullOrEmpty(r.detail) ? "" : ": " + r.detail));
        sb.AppendLine();
        sb.Append(info);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, sb.ToString());
        Debug.Log("[RigRenderAudit] passed=" + passed + " failed=" + failed + " skipped=" + skipped + " -> " + ReportPath);
    }

    // ------------------------------------------------------------------------------------------------------------
    static int Int(SerializedObject so, string prop) { var p = so.FindProperty(prop); return p == null ? int.MinValue : p.intValue; }

    static void AuditPipeline()
    {
        var rp = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PcRpAsset);
        var rd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PcRenderer);
        Check("PC URP asset and renderer exist", rp != null && rd != null, PcRpAsset);
        if (rp == null || rd == null) return;
        var so = new SerializedObject(rp);
        var rso = new SerializedObject(rd);
        int mode = Int(rso, "m_RenderingMode");
        Check("Universal Renderer is Forward+", mode == 2, "m_RenderingMode=" + mode + " (2 = Forward+)");
        Check("SRP Batcher on", Int(so, "m_UseSRPBatcher") == 1, "m_UseSRPBatcher=" + Int(so, "m_UseSRPBatcher"));
        Check("GPU Resident Drawer = Instanced Drawing", Int(so, "m_GPUResidentDrawerMode") == 1, "m_GPUResidentDrawerMode=" + Int(so, "m_GPUResidentDrawerMode"));
        Check("GPU Occlusion Culling on", Int(so, "m_GPUResidentDrawerEnableOcclusionCullingInCameras") == 1,
            "m_GPUResidentDrawerEnableOcclusionCullingInCameras=" + Int(so, "m_GPUResidentDrawerEnableOcclusionCullingInCameras"));
        Check("BatchRendererGroup Variants = Keep All", EditorGraphicsSettings.batchRendererGroupShaderStrippingMode == BatchRendererGroupStrippingMode.KeepAll,
            EditorGraphicsSettings.batchRendererGroupShaderStrippingMode.ToString());
        var assigned = GraphicsSettings.defaultRenderPipeline;
        Check("The default render pipeline is the PC asset", assigned != null && AssetDatabase.GetAssetPath(assigned) == PcRpAsset, assigned != null ? AssetDatabase.GetAssetPath(assigned) : "none");
        string rgDetail = RenderGraphStatus(out bool rgActive);
        Check("Render Graph active (Compatibility Mode off)", rgActive, rgDetail);
        Check("Static batching off for Standalone", !StaticBatching(), "m_StaticBatching=" + StaticBatching());
        Info("PC_RPAsset  shadow distance=" + FloatProp(so, "m_ShadowDistance") + " m, MSAA=" + Int(so, "m_MSAA") + ", HDR=" + Int(so, "m_SupportsHDR"));
        Info("Linux player graphics APIs: " + string.Join(", ", PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneLinux64)) +
             " (GPU Resident Drawer needs Vulkan / D3D; with OpenGL Core it is silently off)");
    }

    static string FloatProp(SerializedObject so, string prop) { var p = so.FindProperty(prop); return p == null ? "?" : p.floatValue.ToString("0.#"); }

    /// URP 17.6 (Unity 6000.4 and later) removed Compatibility Mode: Render Graph is the only path and RenderGraphSettings is obsolete.
    /// Older versions still expose UnityEngine.Rendering.Universal.RenderGraphSettings.enableRenderCompatibilityMode.
    static string RenderGraphStatus(out bool active)
    {
        active = true;
        try
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEngine.Rendering.Universal.RenderGraphSettings")).FirstOrDefault(t => t != null);
            if (type == null) return "no compatibility-mode setting in this URP version: Render Graph is the only path";
            var get = typeof(GraphicsSettings).GetMethods().FirstOrDefault(m => m.Name == "GetRenderPipelineSettings" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            var settings = get?.MakeGenericMethod(type).Invoke(null, null);
            var prop = type.GetProperty("enableRenderCompatibilityMode");
            bool compat = settings != null && prop != null && (bool)prop.GetValue(settings);
            active = !compat;
            return "enableRenderCompatibilityMode=" + compat + (type.GetCustomAttribute<ObsoleteAttribute>() != null ? " (setting obsolete: Render Graph always on)" : "");
        }
        catch (Exception e) { active = false; return "could not read: " + e.Message; }
    }

    static bool StaticBatching()
    {
        var ps = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
        var arr = ps.FindProperty("m_BuildTargetBatching");
        for (int i = 0; i < arr.arraySize; i++)
        {
            var e = arr.GetArrayElementAtIndex(i);
            if (e.FindPropertyRelative("m_BuildTarget").stringValue == "Standalone") return e.FindPropertyRelative("m_StaticBatching").boolValue;
        }
        return true;   // Unity's default when there is no override
    }

    // ------------------------------------------------------------------------------------------------------------
    static MethodInfo compatCode, compatReason;

    /// ShaderUtil needs a compiled shader, which a null graphics device (-nographics) cannot produce.
    static bool CanQueryBatcher => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

    static string SrpBatcherIssue(Shader shader)
    {
        if (!CanQueryBatcher) return "unavailable";
        compatCode ??= typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(Shader), typeof(int) }, null);
        compatReason ??= typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityIssueReason", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(Shader), typeof(int), typeof(int) }, null);
        if (compatCode == null) return "unknown (ShaderUtil API not found)";
        int code = (int)compatCode.Invoke(null, new object[] { shader, 0 });
        if (code == 0) return null;
        string reason = compatReason != null ? (string)compatReason.Invoke(null, new object[] { shader, 0, -1 }) : "";
        return "code " + code + (string.IsNullOrEmpty(reason) ? "" : " - " + reason);
    }

    static readonly string[] ModelExtensions = { ".fbx", ".obj", ".blend", ".dae", ".3ds", ".gltf", ".glb" };

    /// Materials a scene can actually render: material assets reached through scenes, prefabs and other data assets, plus the
    /// renderer materials of every prefab on the way (which already include overrides). Model files are not descended into:
    /// their importer lists whatever material the FBX was remapped to, even when every prefab that uses the model overrides
    /// it, and that would flag assets that never render (the Low Poly Weapons pack's Standard-shader Gun_MAT).
    static IEnumerable<Material> RenderedMaterials(string root)
    {
        var seen = new HashSet<string> { root };
        var queue = new Queue<string>();
        queue.Enqueue(root);
        var found = new HashSet<Material>();
        while (queue.Count > 0)
        {
            string path = queue.Dequeue();
            if (path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) { found.Add(AssetDatabase.LoadAssetAtPath<Material>(path)); continue; }
            if (ModelExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null)
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials) if (m != null) found.Add(m);
            }
            foreach (var dep in AssetDatabase.GetDependencies(path, false))
                if (seen.Add(dep)) queue.Enqueue(dep);
        }
        return found;
    }

    static void AuditShaders()
    {
        var used = new Dictionary<Shader, HashSet<string>>();
        var standardUsers = new HashSet<string>();
        foreach (var scene in AuditedScenes)
        {
            if (!File.Exists(scene)) { Info("scene missing, skipped: " + scene); continue; }
            foreach (var mat in RenderedMaterials(scene))
            {
                if (mat == null || mat.shader == null) continue;
                if (!used.TryGetValue(mat.shader, out var set)) used[mat.shader] = set = new HashSet<string>();
                set.Add(SceneLabel(scene));
                if (mat.shader.name == "Standard") standardUsers.Add(AssetDatabase.GetAssetPath(mat) + " <" + SceneLabel(scene) + ">");
            }
        }
        Info("\nScenes audited: " + AuditedScenes.Count(File.Exists) + " (" + AuditedScenes.Count(sc => File.Exists(sc) && sc.StartsWith(CellsDir)) + " Zone 1 cell scenes)");
        Info("Shaders used by materials in the audited scenes (" + used.Count + "):");
        var bad = new List<string>();
        var exemptNotes = new List<string>();
        foreach (var kv in used.OrderBy(k => k.Key.name))
        {
            var shader = kv.Key;
            string path = AssetDatabase.GetAssetPath(shader);
            bool builtin = string.IsNullOrEmpty(path) || path.StartsWith("Resources/") || path.StartsWith("Library/");
            string issue = SrpBatcherIssue(shader);
            if (issue == "unavailable") { Info("  " + shader.name.PadRight(56) + "batcher status unavailable (null graphics device)"); continue; }
            string tag = issue == null ? "batcher OK" : "NOT batcher compatible: " + issue;
            if (issue != null && Exempt(shader.name)) { tag += " (exempt: particle / post-process / special)"; exemptNotes.Add(shader.name); }
            else if (issue != null && !builtin) bad.Add(shader.name + " [" + path + "] " + issue);
            Info("  " + shader.name.PadRight(56) + tag + "  <" + string.Join(",", kv.Value) + ">");
        }
        if (!CanQueryBatcher)
            Skip("Every non-exempt scene shader is SRP Batcher compatible", "needs a graphics device: run the live verification (RIG_VERIFY_ONLY=M4) or an Editor with graphics");
        else
            Check("Every non-exempt scene shader is SRP Batcher compatible", bad.Count == 0, bad.Count == 0 ? used.Count + " shaders (" + exemptNotes.Count + " exempt)" : string.Join("; ", bad));
        Check("No scene material uses the built-in Standard shader (it renders magenta under URP)", standardUsers.Count == 0,
            standardUsers.Count == 0 ? "ok" : string.Join(", ", standardUsers.Take(8)));

        // PSX Shader Kit and the project PSX / explosion shaders, audited directly even when no scene uses them.
        var psx = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/PSXShaderKit", "Assets/VFX/TestArena" })
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<Shader>).Where(s => s != null).ToList();
        Info("\nPSX Shader Kit and TestArena VFX shaders (" + psx.Count + "):");
        var psxBad = new List<string>();
        foreach (var shader in psx.OrderBy(s => s.name))
        {
            string issue = SrpBatcherIssue(shader);
            if (issue == "unavailable") continue;
            bool imageEffect = shader.name.Contains("ImageEffects") || shader.name.ToLowerInvariant().Contains("postprocess") || shader.name.Contains("Pixelation") ||
                               shader.name.Contains("Dithering") || shader.name.Contains("Interlacing");
            string tag = issue == null ? "batcher OK" : (imageEffect || Exempt(shader.name) ? "n/a (full-screen / particle): " + issue : "NOT compatible: " + issue);
            if (issue != null && !imageEffect && !Exempt(shader.name)) psxBad.Add(shader.name);
            Info("  " + shader.name.PadRight(56) + tag + "  [" + AssetDatabase.GetAssetPath(shader) + "]");
        }
        // The built-in-pipeline PSX Kit CG shaders do not run under URP at all; only report them, the project uses URP_PSXLit.
        var kit = psxBad.Where(n => n.StartsWith("PSX/") || n.StartsWith("PSX ")).ToList();
        var projectBad = psxBad.Except(kit).ToList();
        if (CanQueryBatcher)
            Check("Project URP shaders (URP_PSXLit and friends) are SRP Batcher compatible", projectBad.Count == 0, projectBad.Count == 0 ? "ok" : string.Join(", ", projectBad));
        else
            Skip("Project URP shaders (URP_PSXLit and friends) are SRP Batcher compatible", "needs a graphics device");
        if (kit.Count > 0) Info("Built-in-pipeline PSX Kit CG shaders, unused under URP and not batcher compatible: " + string.Join(", ", kit));
    }

    // ------------------------------------------------------------------------------------------------------------
    static bool IsPow2(int v) => v > 0 && (v & (v - 1)) == 0;

    static void AuditImports()
    {
        var meshReadable = new List<string>();
        var noAnimCompression = new List<string>();
        var npot = new List<string>();
        var uncompressed = new List<string>();
        int models = 0, textures = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Model", OwnedRoots.Where(AssetDatabase.IsValidFolder).ToArray()))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is not ModelImporter mi) continue;
            models++;
            // Judge by what the model contains, not by importer defaults: a plain prop FBX imports as Generic with animation on.
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            bool skinned = root != null && root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length > 0
                || AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Any(c => !c.name.StartsWith("__preview__"));
            if (!skinned && mi.isReadable) meshReadable.Add(path);
            if (mi.importAnimation && mi.animationCompression == ModelImporterAnimationCompression.Off) noAnimCompression.Add(path);
        }
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", OwnedRoots.Where(AssetDatabase.IsValidFolder).ToArray()))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is not TextureImporter ti) continue;
            if (ti.textureType == TextureImporterType.Sprite || ti.textureType == TextureImporterType.GUI || ti.textureType == TextureImporterType.Cursor) continue;
            textures++;
            ti.GetSourceTextureWidthAndHeight(out int w, out int h);
            if (ti.npotScale == TextureImporterNPOTScale.None && (!IsPow2(w) || !IsPow2(h))) npot.Add(path + " " + w + "x" + h);
            // Tiny flat-colour atlases (the 64 px civilian palette) stay uncompressed on purpose: block compression gains nothing.
            if (ti.textureCompression == TextureImporterCompression.Uncompressed && ti.textureType != TextureImporterType.Lightmap && Mathf.Max(w, h) > 64) uncompressed.Add(path);
        }
        Info("\nImport discipline over project-owned roots (" + string.Join(", ", OwnedRoots) + "): " + models + " models, " + textures + " textures");
        Check("Static meshes are not Read/Write enabled", meshReadable.Count == 0, meshReadable.Count == 0 ? models + " models checked" : meshReadable.Count + ": " + string.Join(", ", meshReadable.Take(8)));
        Check("Animation compression is on for imported clips", noAnimCompression.Count == 0, noAnimCompression.Count == 0 ? "ok" : noAnimCompression.Count + ": " + string.Join(", ", noAnimCompression.Take(8)));
        Check("Textures are power-of-two (or NPOT-scaled)", npot.Count == 0, npot.Count == 0 ? textures + " textures checked" : npot.Count + ": " + string.Join(", ", npot.Take(6)));
        Check("Textures use runtime compression", uncompressed.Count == 0, uncompressed.Count == 0 ? "ok" : uncompressed.Count + ": " + string.Join(", ", uncompressed.Take(6)));
    }

    // ------------------------------------------------------------------------------------------------------------
    static void AuditShaderVariants()
    {
        // URP's own stripping (debug variants, unused features and post-processing variants).
        var settings = AssetDatabase.FindAssets("t:ScriptableObject", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.EndsWith("UniversalRenderPipelineGlobalSettings.asset", StringComparison.OrdinalIgnoreCase)).ToList();
        if (settings.Count == 0) Info("URP Global Settings asset not found under Assets/ (it may live in the default location).");
        foreach (var path in settings)
        {
            var so = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>(path));
            Info("URP Global Settings " + path + " strip-related properties:");
            var it = so.GetIterator();
            while (it.NextVisible(true))
                if (it.name.IndexOf("strip", StringComparison.OrdinalIgnoreCase) >= 0 && it.propertyType == SerializedPropertyType.Boolean)
                    Info("  " + it.propertyPath + " = " + it.boolValue);
        }
        int chunkSize = PlayerSettings.GetDefaultShaderChunkSizeInMB();
        int chunkCount = PlayerSettings.GetDefaultShaderChunkCount();
        int standaloneCount = PlayerSettings.GetShaderChunkCountForPlatform(BuildTarget.StandaloneLinux64);
        int standaloneSize = PlayerSettings.GetShaderChunkSizeInMBForPlatform(BuildTarget.StandaloneLinux64);
        Info("Shader Variant Loading Settings: default chunk size " + chunkSize + " MB, default chunk count " + chunkCount + "; Linux override " + standaloneSize + " MB / " + standaloneCount);
        Check("Shader Variant Loading Settings are explicit (chunk size and chunk count set)", chunkSize > 0 && chunkSize <= 32 && chunkCount > 0,
            "size " + chunkSize + " MB, count " + chunkCount + " (Tools/Rig/Apply Render Budget Settings sets 16 MB / 8)");
    }
}
