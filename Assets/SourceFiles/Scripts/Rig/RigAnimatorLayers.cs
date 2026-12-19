using UnityEngine;

/// Names and lookup for the Nicholas Animator layers (spec 3.2 and the Antigravity prompt, item 3).
///
///   Base Locomotion        full body. Idle, walk, run, cover, jump / land and the Rig traversal parameters.
///   Firearm Override       upper-body Avatar Mask (NicholasUpperBody). Weight 1.0 while a firearm or stripped turret
///                          weapon is drawn, 0 in DualRigMelee. Holds, aim offsets and the weapon-specific aim trees.
///   Hit Reactions          upper-body flinches.
///
/// The Dual-Slot Rig Melee layer is not an Animator layer. Its strikes are generic-transform clips baked by
/// RigStrikeBaker and sampled over the Animator pose by TacticalCharacterAnimation (lower body kept while moving,
/// full body when planted). Generic curves cannot run inside a Humanoid Animator, and the sampler also gives the
/// per-bone traversal mask a controller layer could not. The full-body mid-air launcher recoil backflip is the same:
/// RigState.RecoilFlip rotates the hips and tucks the knees on top of the Base Locomotion pose until a clip exists.
public static class RigAnimatorLayers
{
    public const string BaseLocomotion = "Base Locomotion";
    public const string FirearmOverride = "Firearm Override";
    public const string HitReactions = "Hit Reactions";

    /// Names used before the spec naming. Controllers built by older versions of the builder still carry them.
    public const string LegacyBaseLocomotion = "Locomotion";
    public const string LegacyFirearmOverride = "Upper Body";

    /// Layer index by name, accepting the legacy name and falling back to the historical fixed index.
    public static int Find(Animator animator, string name, string legacyName, int legacyIndex)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return -1;
        int index = animator.GetLayerIndex(name);
        if (index < 0 && !string.IsNullOrEmpty(legacyName)) index = animator.GetLayerIndex(legacyName);
        if (index < 0 && legacyIndex >= 0 && legacyIndex < animator.layerCount) index = legacyIndex;
        return index;
    }
}
