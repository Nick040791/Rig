using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// One-shot, idempotent Milestone 2 asset setup. Run from Tools/Rig/Apply Milestone 2 Setup, or in batch mode:
///   Unity -batchmode -nographics -quit -projectPath . -executeMethod RigM2Setup.ApplyBatch
/// It (1) creates the default MSPRigUpgradeProfile asset (everything locked), (2) adds the Rig combat Animator parameters,
/// (3) puts RigCombat / RigKineticShield / RigLockOn on the player prefab, and (4) adds the combat range props to the
/// saved TestArena scene without regenerating it. TestArenaBuilder.Run does the same for a regenerated arena.
public static class RigM2Setup
{
    public const string ProfilePath = "Assets/Resources/MSPRigUpgradeProfile.asset";
    const string ScenePath = "Assets/Scenes/TestArena.unity";

    [MenuItem("Tools/Rig/Apply Milestone 2 Setup")]
    public static void Apply()
    {
        EnsureProfileAsset();
        RigAnimatorParameters.EnsureOnDefaultController();
        RigPlayerSetup.EnsureOnPrefab();
        EnsureSceneProps();
        AssetDatabase.SaveAssets();
        Debug.Log("[RigM2Setup] done");
    }

    public static void ApplyBatch()
    {
        try { Apply(); }
        catch (Exception e) { Debug.LogError("[RigM2Setup] " + e); EditorApplication.Exit(1); return; }
        EditorApplication.Exit(0);
    }

    public static MSPRigUpgradeProfile EnsureProfileAsset()
    {
        var profile = AssetDatabase.LoadAssetAtPath<MSPRigUpgradeProfile>(ProfilePath);
        if (profile != null) return profile;
        profile = ScriptableObject.CreateInstance<MSPRigUpgradeProfile>();   // field defaults: every upgrade locked
        AssetDatabase.CreateAsset(profile, ProfilePath);
        AssetDatabase.SaveAssets();
        return profile;
    }

    static bool HasPickup(GameObject range, string weaponName)
    {
        foreach (var t in range.GetComponentsInChildren<RigStripTarget>(true))
            if (t.kind == RigStripTarget.TargetKind.Pickup && t.pickupWeaponName == weaponName) return true;
        return false;
    }

    /// Adds the combat range to the saved TestArena scene when it is missing, and wires the player instance.
    public static void EnsureSceneProps()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool changed = false;
        // The combat range is generated, so rebuild it whenever its pickups no longer match the current loadout
        // (older scenes carry an AK74 pickup keyed by loadout index, and no loose M249 machine gun).
        var existingRange = GameObject.Find(RigCombatPropsBuilder.RootName);
        bool stale = existingRange != null && !(HasPickup(existingRange, "M249") && HasPickup(existingRange, "M32 MGL"));
        if (stale) UnityEngine.Object.DestroyImmediate(existingRange);
        if (existingRange == null || stale)
        {
            var arenaRoot = GameObject.Find("TEST_ARENA_ROOT");
            RigCombatPropsBuilder.Build(arenaRoot != null ? arenaRoot.transform : null);
            changed = true;
        }
        var player = GameObject.Find("Player");
        if (player != null)
        {
            int before = player.GetComponents<Component>().Length;
            RigPlayerSetup.EnsureOnInstance(player);
            if (player.GetComponent<RigKineticShield>() == null) player.AddComponent<RigKineticShield>();
            if (player.GetComponent<RigLockOn>() == null) player.AddComponent<RigLockOn>();
            changed |= player.GetComponents<Component>().Length != before;
        }
        if (changed)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
