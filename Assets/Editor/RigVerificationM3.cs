using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Milestone 3 (Animator layer architecture) and Milestone 4 (render and VFX budgets) live checks. They run inside the
/// Milestone 2 harness (RunM2 creates the virtual input devices), so select them with RIG_VERIFY_ONLY="M2 M3" or "M2 M4".
///   M3  Base Locomotion / Firearm Override (upper-body mask, weight by WeaponModeState) / Hit Reactions layers, humanoid
///       avatar with root motion off, baked strike clips for the dual-slot melee sampler.
///   M4  render pipeline audit with a graphics device, then an explosion stress that must stay inside the pooled budgets.
public static partial class RigVerification
{
#if ENABLE_INPUT_SYSTEM
    // =================================================================================================================
    // M3  Animator layer architecture
    // =================================================================================================================
    static IEnumerator M3_Animator()
    {
        Log("\n== M3 Animator layers: Base Locomotion / Dual-Slot Rig Melee / Firearm Override ==");
        var anim = player.GetComponentInChildren<Animator>();
        Check("Player has an Animator with a controller", anim != null && anim.runtimeAnimatorController != null, anim != null ? anim.runtimeAnimatorController?.name : "none");
        if (anim == null || charAnim == null) yield break;

        var controller = anim.runtimeAnimatorController as AnimatorController;
        if (controller == null && anim.runtimeAnimatorController is AnimatorOverrideController ov) controller = ov.runtimeAnimatorController as AnimatorController;
        Check("Controller is editable in the Editor", controller != null, anim.runtimeAnimatorController.GetType().Name);
        if (controller != null)
        {
            var names = controller.layers.Select(l => l.name).ToArray();
            Log("controller layers: " + string.Join(" | ", names.Select((n, i) => i + ":" + n)));
            int baseIdx = Array.IndexOf(names, RigAnimatorLayers.BaseLocomotion);
            int fireIdx = Array.IndexOf(names, RigAnimatorLayers.FirearmOverride);
            int hitIdx = Array.IndexOf(names, RigAnimatorLayers.HitReactions);
            Check("Layers use the spec names (Base Locomotion, Firearm Override, Hit Reactions)", baseIdx == 0 && fireIdx > 0 && hitIdx > 0, string.Join(", ", names));
            if (baseIdx == 0 && fireIdx > 0)
            {
                var baseLayer = controller.layers[baseIdx];
                var fireLayer = controller.layers[fireIdx];
                Check("Base Locomotion is a full-body layer (no mask, runtime weight 1)", baseLayer.avatarMask == null && Mathf.Approximately(anim.GetLayerWeight(0), 1f),
                    "mask=" + (baseLayer.avatarMask != null ? baseLayer.avatarMask.name : "none") + " runtime weight=" + anim.GetLayerWeight(0));
                var mask = fireLayer.avatarMask;
                bool upperOnly = mask != null
                    && mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Body) && mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Head)
                    && mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm) && mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm)
                    && !mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg) && !mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg);
                Check("Firearm Override carries the upper-body Avatar Mask (body, head, arms on, legs off)", upperOnly, mask != null ? mask.name : "no mask");
                Check("Firearm Override overrides and starts at weight 0 (code drives it to 1.0 while armed)", fireLayer.blendingMode == AnimatorLayerBlendingMode.Override && Mathf.Approximately(fireLayer.defaultWeight, 0f),
                    fireLayer.blendingMode + " default weight " + fireLayer.defaultWeight);
            }
            int layerCount = anim.layerCount;
            Check("Runtime layer lookup resolves the three layers by name", charAnim.BaseLayerIndex == 0 && charAnim.FirearmLayerIndex == fireIdx && charAnim.HitLayerIndex == hitIdx,
                "base=" + charAnim.BaseLayerIndex + " firearm=" + charAnim.FirearmLayerIndex + " hit=" + charAnim.HitLayerIndex + " of " + layerCount);
        }

        // ---- Firearm Override weight follows the weapon mode (spec 4.1 #4) ----
        int layer = charAnim.FirearmLayerIndex;
        float W() => layer >= 0 ? anim.GetLayerWeight(layer) : -1f;
        combat.DropToMelee("M3 verify");
        yield return 0.8f;
        Check("DualRigMelee: Firearm Override weight is 0", combat.Mode == WeaponModeState.DualRigMelee && W() < 0.02f, "mode " + combat.Mode + " weight " + F(W()));
        combat.PickUp(0);
        yield return 0.8f;
        Check("InfantryFirearm: Firearm Override weight is 1.0", combat.Mode == WeaponModeState.InfantryFirearm && W() > 0.98f && Mathf.Abs(charAnim.FirearmOverrideWeight - W()) < 0.01f,
            "mode " + combat.Mode + " weight " + F(W()) + " parameter " + F(charAnim.FirearmOverrideWeight));
        Shot("m3_firearm_override_on");
        var turret = PlayerCombat.FindTurretSpec("APC TOW");
        combat.EquipTurret(turret);
        yield return 0.8f;
        Check("HeavyTurret: Firearm Override weight is 1.0", combat.Mode == WeaponModeState.HeavyTurret && W() > 0.98f, "mode " + combat.Mode + " weight " + F(W()));
        combat.DropToMelee("M3 verify");
        yield return 0.8f;
        Check("Back to DualRigMelee: weight returns to 0", combat.Mode == WeaponModeState.DualRigMelee && W() < 0.02f, "mode " + combat.Mode + " weight " + F(W()));
        Shot("m3_firearm_override_off");
        // blend is smooth, not a pop: 8 /s means about 0.125 s from 0 to 1
        combat.PickUp(0);
        yield return 0.03f;
        float early = W();
        yield return 0.5f;
        Check("The layer weight ramps (no single-frame pop)", early > 0f && early < 0.9f, "30 ms after the draw the weight is " + F(early));

        // ---- humanoid avatar, root motion optional (spec 3.2) ----
        Check("Humanoid avatar is valid", anim.avatar != null && anim.avatar.isValid && anim.avatar.isHuman, anim.avatar != null ? anim.avatar.name + " human=" + anim.avatar.isHuman : "none");
        Check("Root motion is off (clips are root-motion optional, the controller owns the position)", !anim.applyRootMotion, "applyRootMotion=" + anim.applyRootMotion);
        var missing = new List<string>();
        var have = new HashSet<string>(anim.parameters.Select(p => p.name));
        foreach (var n in TacticalCharacterAnimation.RigParameterNames) if (!have.Contains(n)) missing.Add(n);
        Check("Animator carries every Rig parameter (traversal, recoil flip, firearm override)", missing.Count == 0, missing.Count == 0 ? TacticalCharacterAnimation.RigParameterNames.Length + " parameters" : string.Join(",", missing));

        // ---- dual-slot melee: baked generic clips sampled over the Animator pose ----
        var strikes = Resources.Load<RigStrikeSet>("Fighting/Unarmed");
        var clips = strikes == null ? new List<AnimationClip>() : new[] { strikes.cross, strikes.hook, strikes.slam }.Where(s => s != null && s.clip != null).Select(s => s.clip).ToList();
        Check("Dual-slot melee strike clips are baked (cross, hook, hammer slam)", clips.Count == 3 && clips.All(c => c.length > 0.3f && !c.empty), clips.Count + " clips: " + string.Join(", ", clips.Select(c => c.name + " " + F(c.length) + " s")));
        Check("Strike clips are generic transform curves sampled by TacticalCharacterAnimation (not humanoid muscle clips)", clips.All(c => !c.isHumanMotion),
            "isHumanMotion=" + string.Join(",", clips.Select(c => c.isHumanMotion)));
        combat.DropToMelee("M3 verify");
        yield return 0.4f;
    }

    // =================================================================================================================
    // M4  render and VFX budgets
    // =================================================================================================================
    const int ParticleBudget = 6000;          // live particles across every system at the burst peak
    const long VfxTextureBudgetBytes = 48L << 20;

    static IEnumerator M4_RenderBudget()
    {
        Log("\n== M4 render pipeline audit and explosion stress ==");
        Log("graphics device: " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
        RigRenderAudit.Run();
        foreach (var r in RigRenderAudit.LastRows)
        {
            if (r.skipped) Log("[SKIP] [audit] " + r.name + ": " + r.detail);   // not a pass and not a failure
            else Check("[audit] " + r.name, r.pass, r.detail);
        }
        yield return 0.2f;

        bool grd = GpuResidentDrawerActive();
        Log("GPU Resident Drawer active at runtime: " + grd + (SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore ? " (OpenGL Core: the drawer needs Vulkan or D3D, so it is silently off)" : ""));
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11)
            Check("GPU Resident Drawer is active on a Vulkan / D3D device", grd, SystemInfo.graphicsDeviceType.ToString());

        // ---- explosion stress: far more blasts than the pools have slots ----
        Place(RigPos(0f), 0f);
        combat.DropToMelee("M4 stress");
        yield return 0.5f;
        // Game view frame stats at idle (informational: the benchmark in spec 5.2 used a 35k object scene, TestArena is far smaller)
        Log("render stats at idle (" + SystemInfo.graphicsDeviceType + ", GPU Resident Drawer " + (grd ? "on" : "off") + "): " + RenderStats());
        int hqSlots = BallisticVfxPool.AssetStoreHqExplosionPoolCount;
        int shockSlots = BallisticVfxPool.AssetStoreShockwavePoolCount;
        int hq0 = BallisticVfxPool.TotalAssetStoreHqExplosionsSpawned, hqRecycle0 = BallisticVfxPool.TotalAssetStoreHqExplosionRecycles;
        int shock0 = BallisticVfxPool.TotalAssetStoreShockwavesSpawned, shockRecycle0 = BallisticVfxPool.TotalAssetStoreShockwaveRecycles;
        int objects0 = FindObjectCount();
        long gc0 = GC.GetTotalMemory(false);

        const int blasts = 72;
        int peakParticles = 0, peakSystems = 0, peakDebris = 0, frames = 0;
        float worstFrame = 0f, sumFrame = 0f;
        float last = Time.realtimeSinceStartup;
        Vector3 center = player.transform.position + player.transform.forward * 14f;
        for (int i = 0; i < blasts; i++)
        {
            float a = i * 2.399963f;   // golden angle: spread the blasts over a ring around the centre
            var at = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (3f + (i % 9));
            BallisticVfxPool.SpawnDestructionBurst(at + Vector3.up * 0.5f, Vector3.up, BallisticMaterialType.FuelDrum, 0.9f);
            // two blasts per frame for 36 frames, then keep sampling while they play out
            if (i % 2 == 1) { yield return null; SampleBudget(ref peakParticles, ref peakSystems, ref peakDebris, ref frames, ref worstFrame, ref sumFrame, ref last); }
        }
        Shot("m4_explosion_stress_peak");
        for (int i = 0; i < 150; i++) { yield return null; SampleBudget(ref peakParticles, ref peakSystems, ref peakDebris, ref frames, ref worstFrame, ref sumFrame, ref last); }
        yield return 2.0f;

        int hqSpawned = BallisticVfxPool.TotalAssetStoreHqExplosionsSpawned - hq0, hqRecycled = BallisticVfxPool.TotalAssetStoreHqExplosionRecycles - hqRecycle0;
        int shockSpawned = BallisticVfxPool.TotalAssetStoreShockwavesSpawned - shock0, shockRecycled = BallisticVfxPool.TotalAssetStoreShockwaveRecycles - shockRecycle0;
        int objects1 = FindObjectCount();
        long vram = BallisticVfxPool.AssetStoreVfxTextureVramBytes + BallisticVfxPool.VfxTextureVramBytes;
        Log("stress: " + blasts + " fuel-drum blasts, HQ explosions spawned " + hqSpawned + " (recycled " + hqRecycled + ", pool slots " + hqSlots + "), shockwaves spawned " + shockSpawned +
            " (recycled " + shockRecycled + ", pool slots " + shockSlots + ")");
        Log("peak live particles " + peakParticles + " over " + peakSystems + " systems, peak debris " + peakDebris + ", frame ms avg " + F(sumFrame / Mathf.Max(1, frames) * 1000f) +
            " worst " + F(worstFrame * 1000f) + " (Editor, " + SystemInfo.graphicsDeviceType + "; informational)");
        Log("VFX texture memory " + F(vram / 1048576f) + " MB; GameObjects " + objects0 + " -> " + objects1 + "; managed heap delta " + F((GC.GetTotalMemory(false) - gc0) / 1048576f) + " MB");

        Check("HQ Explosions and shockwaves ran from fixed ring pools (slots never grew)",
            hqSlots > 0 && hqSlots <= 6 && shockSlots > 0 && shockSlots <= BallisticVfxPool.MaxAssetStoreShockwavePoolSlots && BallisticVfxPool.AssetStoreHqExplosionPoolCount == hqSlots && BallisticVfxPool.AssetStoreShockwavePoolCount == shockSlots,
            "HQ slots " + hqSlots + " (cap 6), shockwave slots " + shockSlots + " (cap " + BallisticVfxPool.MaxAssetStoreShockwavePoolSlots + ")");
        Check("More blasts than slots were absorbed by recycling the oldest slot", hqSpawned > hqSlots && hqRecycled > 0 && shockSpawned > shockSlots && shockRecycled > 0,
            "HQ " + hqSpawned + " spawns / " + hqRecycled + " recycles, shockwave " + shockSpawned + " / " + shockRecycled);
        Check("Live particles stayed under the budget at the burst peak", peakParticles <= ParticleBudget, peakParticles + " <= " + ParticleBudget);
        Check("Debris stayed under its cap", peakDebris <= BallisticVfxPool.MaxActiveDebrisCap, peakDebris + " <= " + BallisticVfxPool.MaxActiveDebrisCap);
        Check("VFX texture memory is under budget", vram <= VfxTextureBudgetBytes, F(vram / 1048576f) + " MB <= " + (VfxTextureBudgetBytes >> 20) + " MB");
        Check("No VFX objects leaked (scene object count settled near its start)", objects1 - objects0 <= 40, objects0 + " -> " + objects1);
    }

    static void SampleBudget(ref int peakParticles, ref int peakSystems, ref int peakDebris, ref int frames, ref float worstFrame, ref float sumFrame, ref float last)
    {
        float now = Time.realtimeSinceStartup;
        float dt = now - last; last = now;
        worstFrame = Mathf.Max(worstFrame, dt); sumFrame += dt; frames++;
        int particles = 0, systems = 0;
        foreach (var ps in UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude))
        {
            if (!ps.isPlaying) continue;
            systems++;
            particles += ps.particleCount;
        }
        peakParticles = Mathf.Max(peakParticles, particles);
        peakSystems = Mathf.Max(peakSystems, systems);
        peakDebris = Mathf.Max(peakDebris, BallisticVfxPool.PeakActiveDebris);
    }

    /// UnityStats counters by reflection (their names changed between editor versions).
    static string RenderStats()
    {
        var sb = new System.Text.StringBuilder();
        foreach (string n in new[] { "batches", "drawCalls", "setPassCalls", "triangles", "vertices" })
        {
            var pr = typeof(UnityEditor.UnityStats).GetProperty(n, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (pr != null) sb.Append(n).Append(' ').Append(pr.GetValue(null)).Append(", ");
        }
        return sb.Length > 0 ? sb.ToString().TrimEnd(',', ' ') : "UnityStats exposes no counters";
    }

    static int FindObjectCount() => UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).Length;

    /// GPUResidentDrawer lives in the Core RP package assembly, not in UnityEngine.CoreModule. IsInitialized() is true while
    /// the drawer instance exists, which only happens on Vulkan / D3D with the mode enabled in the RP asset.
    static bool GpuResidentDrawerActive()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType("UnityEngine.Rendering.GPUResidentDrawer", false);
                if (t == null) continue;
                var m = t.GetMethod("IsInitialized", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (m != null) return (bool)m.Invoke(null, null);
            }
        }
        catch (Exception) { }
        return false;
    }
#endif
}
