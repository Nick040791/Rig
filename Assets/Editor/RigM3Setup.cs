using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// One-shot, idempotent Milestone 3 setup. Run from Tools/Rig/Apply Milestone 3 Setup, or in batch mode:
///   Unity -batchmode -nographics -quit -projectPath . -executeMethod RigM3Setup.ApplyBatch
/// It gives the Nicholas controller the spec layer names and weights (see RigAnimatorLayers) without rebuilding it.
/// TacticalCharacterBuilder builds new controllers with the same names, so a rebuild matches this result.
public static class RigM3Setup
{
    const string MaskPath = "Assets/Animations/NicholasUpperBody.mask";

    [MenuItem("Tools/Rig/Apply Milestone 3 Setup")]
    public static void Apply()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(RigAnimatorParameters.ControllerPath);
        if (controller == null) { Debug.LogError("[RigM3Setup] controller missing: " + RigAnimatorParameters.ControllerPath); return; }
        bool changed = EnsureLayers(controller);
        RigAnimatorParameters.Ensure(controller);
        if (changed) EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log("[RigM3Setup] done, layers: " + string.Join(", ", Array.ConvertAll(controller.layers, l => l.name + "@" + l.defaultWeight)));
    }

    public static void ApplyBatch()
    {
        try { Apply(); }
        catch (Exception e) { Debug.LogError("[RigM3Setup] " + e); EditorApplication.Exit(1); return; }
        EditorApplication.Exit(0);
    }

    /// Renames the legacy layers, makes sure the firearm layer has the upper-body mask and starts at weight 0.
    public static bool EnsureLayers(AnimatorController controller)
    {
        var layers = controller.layers;
        bool changed = false;
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
        for (int i = 0; i < layers.Length; i++)
        {
            string name = layers[i].name;
            if (name == RigAnimatorLayers.LegacyBaseLocomotion) { Rename(layers[i], RigAnimatorLayers.BaseLocomotion); changed = true; }
            else if (name == RigAnimatorLayers.LegacyFirearmOverride) { Rename(layers[i], RigAnimatorLayers.FirearmOverride); changed = true; }
        }
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i].name != RigAnimatorLayers.FirearmOverride) continue;
            if (layers[i].avatarMask == null && mask != null) { layers[i].avatarMask = mask; changed = true; }
            if (layers[i].defaultWeight != 0f) { layers[i].defaultWeight = 0f; changed = true; }
            if (layers[i].blendingMode != AnimatorLayerBlendingMode.Override) { layers[i].blendingMode = AnimatorLayerBlendingMode.Override; changed = true; }
        }
        if (changed) controller.layers = layers;
        return changed;
    }

    static void Rename(AnimatorControllerLayer layer, string name)
    {
        layer.name = name;
        if (layer.stateMachine != null) layer.stateMachine.name = name;
    }
}
