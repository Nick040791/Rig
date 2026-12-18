using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// Adds the Rig traversal parameters (see TacticalCharacterAnimation.RigParameterNames) to an AnimatorController.
/// Idempotent. No clips or transitions are added: TacticalCharacterAnimation guards every write with HasParam and maps
/// the new states onto the existing clips until dedicated vault / wall-run / glide / dash clips exist.
public static class RigAnimatorParameters
{
    public const string ControllerPath = "Assets/Animations/NicholasTactical.controller";

    public static void Ensure(AnimatorController c)
    {
        if (c == null) return;
        Add(c, "RigState", AnimatorControllerParameterType.Int);
        Add(c, "RigSpeed", AnimatorControllerParameterType.Float);
        Add(c, "RigSpeedNorm", AnimatorControllerParameterType.Float);
        Add(c, "VerticalSpeed", AnimatorControllerParameterType.Float);
        Add(c, "ChargeAmount", AnimatorControllerParameterType.Float);
        Add(c, "AirDashCount", AnimatorControllerParameterType.Int);
        Add(c, "Charging", AnimatorControllerParameterType.Bool);
        Add(c, "WallRun", AnimatorControllerParameterType.Bool);
        Add(c, "WallClimb", AnimatorControllerParameterType.Bool);
        Add(c, "Gliding", AnimatorControllerParameterType.Bool);
        Add(c, "AirDashing", AnimatorControllerParameterType.Bool);
        Add(c, "Vaulting", AnimatorControllerParameterType.Bool);
        Add(c, "SuperJump", AnimatorControllerParameterType.Trigger);
        Add(c, "AirDash", AnimatorControllerParameterType.Trigger);
        Add(c, "Vault", AnimatorControllerParameterType.Trigger);
        // Milestone 2: recoil backflip override state and the upper-body Firearm Override layer weight.
        Add(c, "RecoilFlip", AnimatorControllerParameterType.Bool);
        Add(c, "RecoilBackflip", AnimatorControllerParameterType.Trigger);
        Add(c, "FirearmOverride", AnimatorControllerParameterType.Float);
        EditorUtility.SetDirty(c);
    }

    public static bool EnsureOnDefaultController()
    {
        var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (c == null) return false;
        Ensure(c);
        AssetDatabase.SaveAssets();
        return true;
    }

    static void Add(AnimatorController c, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in c.parameters)
            if (p.name == name) return;
        c.AddParameter(name, type);
    }
}
