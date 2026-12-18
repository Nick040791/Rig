using UnityEngine;
using UnityEditor;
using System.Linq;

/// Builds a 1v1 NPC version of Nicholas using the same rig and tactical controller.
public static class NicholasBotBuilder
{
    const string PlayerPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string BotPath = "Assets/Resources/NicholasBot.prefab";

    [MenuItem("Tools/Nicholas/Build Duel NPC")]
    public static string Run()
    {
        var root = PrefabUtility.LoadPrefabContents(PlayerPath);
        if (root == null) return "missing Nicholas player prefab";
        try
        {
            foreach (var c in root.GetComponentsInChildren<PlayerCombat>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<PlayerMotor>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<MatchHud>(true)) Object.DestroyImmediate(c);

            var combatant = root.GetComponent<Combatant>();
            if (combatant == null) combatant = root.AddComponent<Combatant>();
            combatant.isPlayer = false;
            combatant.displayName = "NICHOLAS-1";
            combatant.maxHealth = 100f;
            combatant.health = 100f;

            var brain = root.GetComponent<BotBrain>();
            if (brain == null) brain = root.AddComponent<BotBrain>();
            brain.walkSpeed = 2.0f;
            brain.sprintSpeed = 3.8f;
            brain.preferredRange = 10f;
            brain.turnSpeed = 7f;
            brain.viewRange = 40f;
            brain.sightMask = ~0;

            var anim = root.GetComponentInChildren<Animator>(true);
            if (anim == null) return "missing Animator";
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Animations/NicholasTactical.controller");
            if (controller != null) anim.runtimeAnimatorController = controller;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (anim.GetComponent<FootstepReceiver>() == null) anim.gameObject.AddComponent<FootstepReceiver>();
            if (anim.GetComponent<TacticalCharacterAnimation>() == null) anim.gameObject.AddComponent<TacticalCharacterAnimation>();

            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return "missing right hand";
            var socket = hand.Find("WeaponSocket");
            if (socket == null)
            {
                var socketGo = new GameObject("WeaponSocket");
                socket = socketGo.transform;
                socket.SetParent(hand, false);
            }
            socket.localPosition = Vector3.zero;
            socket.localRotation = Quaternion.identity;
            BravoWeaponBuilder.EquipBot(socket, brain, true);

            PrefabUtility.SaveAsPrefabAsset(root, BotPath);
            return "saved " + BotPath + " muzzle=" + (brain.weaponMuzzle != null);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
