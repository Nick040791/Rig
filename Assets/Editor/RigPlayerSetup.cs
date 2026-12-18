using UnityEditor;
using UnityEngine;

/// Idempotent wiring of the Rig traversal components onto the tactical player. Called from TestArenaBuilder and
/// PlayerPrefabBuilder so that regenerating either the prefab or the scene never drops RigLocomotion / RigTraversalVfx.
public static class RigPlayerSetup
{
    public const string PlayerPrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";

    public static void EnsureOnInstance(GameObject player)
    {
        if (player == null) return;
        if (player.GetComponent<RigLocomotion>() == null) player.AddComponent<RigLocomotion>();
        if (player.GetComponent<RigTraversalVfx>() == null) player.AddComponent<RigTraversalVfx>();
        if (player.GetComponent<RigCombat>() == null) player.AddComponent<RigCombat>();   // Milestone 2 combat layer
    }

    /// Adds the components to the saved prefab asset (no-op if already there). Returns true if the asset was modified.
    public static bool EnsureOnPrefab()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath) == null) return false;
        var contents = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        bool changed = false;
        try
        {
            if (contents.GetComponent<RigLocomotion>() == null) { contents.AddComponent<RigLocomotion>(); changed = true; }
            if (contents.GetComponent<RigTraversalVfx>() == null) { contents.AddComponent<RigTraversalVfx>(); changed = true; }
            if (contents.GetComponent<RigCombat>() == null) { contents.AddComponent<RigCombat>(); changed = true; }
            if (contents.GetComponent<RigKineticShield>() == null) { contents.AddComponent<RigKineticShield>(); changed = true; }
            if (contents.GetComponent<RigLockOn>() == null) { contents.AddComponent<RigLockOn>(); changed = true; }
            if (changed) PrefabUtility.SaveAsPrefabAsset(contents, PlayerPrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
        return changed;
    }
}
