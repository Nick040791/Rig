using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

/// Step 1 of the Zone 1 plan: GPU-driven rendering stack on the active PC URP asset. Idempotent.
/// Forward+ and SRP Batcher are already on; this turns on GPU Resident Drawer (Instanced Drawing) and
/// GPU Occlusion Culling, keeps all BatchRendererGroup variants, disables static batching and small-mesh culling.
public static class Zone1RendererSetup
{
    public const string PcRpAsset = "Assets/SourceFiles/Settings/PC_RPAsset.asset";
    public const string PcRenderer = "Assets/SourceFiles/Settings/PC_Renderer.asset";

    [MenuItem("Tools/Nicholas/Zone 1/1 Configure Renderer (GRD + Occlusion)")]
    public static string Run()
    {
        var log = new System.Text.StringBuilder();
        var rp = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PcRpAsset);
        if (rp == null) return "MISSING " + PcRpAsset;
        var so = new SerializedObject(rp);
        Set(so, "m_UseSRPBatcher", 1, log);
        Set(so, "m_GPUResidentDrawerMode", 1, log);                       // InstancedDrawing
        Set(so, "m_SmallMeshScreenPercentage", 0f, log);                  // never cull tall thin towers by size
        Set(so, "m_GPUResidentDrawerEnableOcclusionCullingInCameras", 1, log);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rp);

        var rd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PcRenderer);
        if (rd != null)
        {
            var rso = new SerializedObject(rd);
            var mode = rso.FindProperty("m_RenderingMode");
            log.AppendLine("renderer.m_RenderingMode = " + (mode != null ? mode.intValue.ToString() : "?") + " (2 = Forward+)");
        }

        // BatchRendererGroup Variants = Keep All
        try
        {
            if (EditorGraphicsSettings.batchRendererGroupShaderStrippingMode != BatchRendererGroupStrippingMode.KeepAll)
            {
                var gs = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("GraphicsSettings"));
                var p = gs.FindProperty("m_BrgStripping");
                for (int v = 0; v < 4 && EditorGraphicsSettings.batchRendererGroupShaderStrippingMode != BatchRendererGroupStrippingMode.KeepAll; v++)
                {
                    p.intValue = v;
                    gs.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            log.AppendLine("BatchRendererGroup variants = " + EditorGraphicsSettings.batchRendererGroupShaderStrippingMode);
        }
        catch (System.Exception e) { log.AppendLine("BRG variants: " + e.Message); }

        // Static batching off (conflicts with GRD and with chunks that detach)
        try
        {
            var ps = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
            var arr = ps.FindProperty("m_BuildTargetBatching");
            SerializedProperty std = null;
            for (int i = 0; i < arr.arraySize; i++)
            {
                var e = arr.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("m_BuildTarget").stringValue == "Standalone") { std = e; break; }
            }
            if (std == null)
            {
                arr.InsertArrayElementAtIndex(arr.arraySize);
                std = arr.GetArrayElementAtIndex(arr.arraySize - 1);
                std.FindPropertyRelative("m_BuildTarget").stringValue = "Standalone";
                std.FindPropertyRelative("m_DynamicBatching").boolValue = false;
            }
            std.FindPropertyRelative("m_StaticBatching").boolValue = false;
            ps.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("static batching off (Standalone)");
        }
        catch (System.Exception e) { log.AppendLine("static batching: " + e.Message); }

        // GPU Resident Drawer needs the raw-buffer path: Vulkan or D3D11/12, never OpenGL Core. Make Vulkan the preferred Linux player API.
        try
        {
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneLinux64);
            if (PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64) || apis.Length == 0 || apis[0] != GraphicsDeviceType.Vulkan)
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore });
                log.AppendLine("Linux player graphics APIs: Vulkan, OpenGLCore");
            }
        }
        catch (System.Exception e) { log.AppendLine("graphics APIs: " + e.Message); }

        AssetDatabase.SaveAssets();
        log.AppendLine("GRD mode=" + Read(rp, "m_GPUResidentDrawerMode") + " occlusion=" + Read(rp, "m_GPUResidentDrawerEnableOcclusionCullingInCameras"));
        Debug.Log("[Zone1] Renderer setup\n" + log);
        return log.ToString();
    }

    static string Read(ScriptableObject o, string prop)
    {
        var p = new SerializedObject(o).FindProperty(prop);
        return p == null ? "?" : (p.propertyType == SerializedPropertyType.Float ? p.floatValue.ToString() : p.intValue.ToString());
    }

    static void Set(SerializedObject so, string name, int v, System.Text.StringBuilder log)
    {
        var p = so.FindProperty(name);
        if (p == null) { log.AppendLine("missing property " + name); return; }
        if (p.intValue != v) { log.AppendLine(name + ": " + p.intValue + " -> " + v); p.intValue = v; }
    }

    static void Set(SerializedObject so, string name, float v, System.Text.StringBuilder log)
    {
        var p = so.FindProperty(name);
        if (p == null) { log.AppendLine("missing property " + name); return; }
        if (!Mathf.Approximately(p.floatValue, v)) { log.AppendLine(name + ": " + p.floatValue + " -> " + v); p.floatValue = v; }
    }
}
