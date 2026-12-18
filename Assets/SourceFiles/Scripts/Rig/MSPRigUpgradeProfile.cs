using System;
using UnityEngine;

/// The ten workbench upgrades of the MSP Rig (spec 1.2). One bit per upgrade; unlockMask on the profile
/// is the single source of truth for "which blueprints are crafted".
[Flags]
public enum MSPRigUpgrade
{
    None = 0,
    HighOutputLegServos = 1 << 0,       // God Speed: top sprint speed +50%
    CapacitorLaunchBoosters = 1 << 1,   // Cheetah: acceleration x4
    HydraulicLaunchPistons = 1 << 2,    // Jumpy: jump distance +25%
    VectorThrusterNozzles = 1 << 3,     // Dashing: air dash distance +25%
    AuxiliaryThrusterCell = 1 << 4,     // Extra Dashing: +1 air dash (3 total)
    DeployableAeroFoilWings = 1 << 5,   // Jet Propulsion: glide distance +25%
    PredictiveThreatLidar = 1 << 6,     // Personal Space: dodge window 25% earlier
    KineticRiotBuckler = 1 << 7,        // Shields Up / Impaler: block window +50%, counter damage +25%
    PneumaticBreachClamps = 1 << 8,     // Submission Specialist: strip / hijack 75% faster
    ModularRigFirmware = 1 << 9,        // Force scaling: melee reach, melee/aerial/firearm damage, throws +10%

    All = (1 << 10) - 1
}

/// MSP Rig workbench multipliers (spec 1.2 / 4.2). Every multiplier reads as its base value (1, or 0 extra dashes)
/// until the matching blueprint is unlocked, so a default asset plays exactly like Milestone 1.
///
/// The asset in Assets/Resources is the authored default (all locked). Runtime code works on a clone obtained from
/// MSPRigUpgradeProfile.CreateRuntime() so toggling upgrades in play mode never rewrites the asset.
[CreateAssetMenu(menuName = "Rig/MSP Rig Upgrade Profile", fileName = "MSPRigUpgradeProfile")]
public sealed class MSPRigUpgradeProfile : ScriptableObject
{
    public const string ResourcePath = "MSPRigUpgradeProfile";

    [Header("Unlocked blueprints (inspector toggles)")]
    public bool highOutputLegServos;
    public bool capacitorLaunchBoosters;
    public bool hydraulicLaunchPistons;
    public bool vectorThrusterNozzles;
    public bool auxiliaryThrusterCell;
    public bool deployableAeroFoilWings;
    public bool predictiveThreatLidar;
    public bool kineticRiotBuckler;
    public bool pneumaticBreachClamps;
    public bool modularRigFirmware;

    [Header("Value when unlocked (spec 1.2)")]
    public float topSpeedUnlocked = 1.5f;
    public float accelerationUnlocked = 4f;
    public float jumpDistanceUnlocked = 1.25f;
    public float airDashDistanceUnlocked = 1.25f;
    [Range(0, 1)] public int extraAirDashUnlocked = 1;
    public float glideDistanceUnlocked = 1.25f;
    [Tooltip("Dodge counter trigger window, 1.25 = 25% earlier.")]
    public float dodgeWindowUnlocked = 1.25f;
    public float blockWindowUnlocked = 1.5f;
    public float blockCounterDamageUnlocked = 1.25f;
    [Tooltip("Strip speed, 1.75 = 75% faster (strip time divides by this).")]
    public float hijackStripSpeedUnlocked = 1.75f;
    public float combatForceUnlocked = 1.10f;

    /// Raised after any toggle so listeners (RigLocomotion) can re-push their multipliers.
    public event Action Changed;

    // ---- unlock mask ----------------------------------------------------------------------------------------
    public MSPRigUpgrade UnlockMask
    {
        get
        {
            var m = MSPRigUpgrade.None;
            if (highOutputLegServos) m |= MSPRigUpgrade.HighOutputLegServos;
            if (capacitorLaunchBoosters) m |= MSPRigUpgrade.CapacitorLaunchBoosters;
            if (hydraulicLaunchPistons) m |= MSPRigUpgrade.HydraulicLaunchPistons;
            if (vectorThrusterNozzles) m |= MSPRigUpgrade.VectorThrusterNozzles;
            if (auxiliaryThrusterCell) m |= MSPRigUpgrade.AuxiliaryThrusterCell;
            if (deployableAeroFoilWings) m |= MSPRigUpgrade.DeployableAeroFoilWings;
            if (predictiveThreatLidar) m |= MSPRigUpgrade.PredictiveThreatLidar;
            if (kineticRiotBuckler) m |= MSPRigUpgrade.KineticRiotBuckler;
            if (pneumaticBreachClamps) m |= MSPRigUpgrade.PneumaticBreachClamps;
            if (modularRigFirmware) m |= MSPRigUpgrade.ModularRigFirmware;
            return m;
        }
        set
        {
            highOutputLegServos = (value & MSPRigUpgrade.HighOutputLegServos) != 0;
            capacitorLaunchBoosters = (value & MSPRigUpgrade.CapacitorLaunchBoosters) != 0;
            hydraulicLaunchPistons = (value & MSPRigUpgrade.HydraulicLaunchPistons) != 0;
            vectorThrusterNozzles = (value & MSPRigUpgrade.VectorThrusterNozzles) != 0;
            auxiliaryThrusterCell = (value & MSPRigUpgrade.AuxiliaryThrusterCell) != 0;
            deployableAeroFoilWings = (value & MSPRigUpgrade.DeployableAeroFoilWings) != 0;
            predictiveThreatLidar = (value & MSPRigUpgrade.PredictiveThreatLidar) != 0;
            kineticRiotBuckler = (value & MSPRigUpgrade.KineticRiotBuckler) != 0;
            pneumaticBreachClamps = (value & MSPRigUpgrade.PneumaticBreachClamps) != 0;
            modularRigFirmware = (value & MSPRigUpgrade.ModularRigFirmware) != 0;
            Changed?.Invoke();
        }
    }

    public bool IsUnlocked(MSPRigUpgrade upgrade) => (UnlockMask & upgrade) == upgrade && upgrade != MSPRigUpgrade.None;
    public bool AllUnlocked => UnlockMask == MSPRigUpgrade.All;
    public bool AnyUnlocked => UnlockMask != MSPRigUpgrade.None;

    public void SetUnlocked(MSPRigUpgrade upgrade, bool on)
        => UnlockMask = on ? (UnlockMask | upgrade) : (UnlockMask & ~upgrade);

    public void UnlockAll() => UnlockMask = MSPRigUpgrade.All;
    public void LockAll() => UnlockMask = MSPRigUpgrade.None;

    /// Debug key behaviour: everything on, or (if everything is already on) everything off.
    public bool ToggleAll()
    {
        bool turnOn = !AllUnlocked;
        UnlockMask = turnOn ? MSPRigUpgrade.All : MSPRigUpgrade.None;
        return turnOn;
    }

    // ---- effective multipliers (spec 4.2 names) -------------------------------------------------------------
    public float TopSpeedMultiplier => highOutputLegServos ? Mathf.Max(0.01f, topSpeedUnlocked) : 1f;
    public float AccelerationMultiplier => capacitorLaunchBoosters ? Mathf.Max(0.01f, accelerationUnlocked) : 1f;
    public float JumpDistanceMultiplier => hydraulicLaunchPistons ? Mathf.Max(0.01f, jumpDistanceUnlocked) : 1f;
    public float AirDashDistanceMultiplier => vectorThrusterNozzles ? Mathf.Max(0.01f, airDashDistanceUnlocked) : 1f;
    /// Extra air dashes granted on top of the base count (RigLocomotion caps the total at 3).
    public int ExtraAirDashCount => auxiliaryThrusterCell ? Mathf.Clamp(extraAirDashUnlocked, 0, 1) : 0;
    public float GlideDistanceMultiplier => deployableAeroFoilWings ? Mathf.Max(0.01f, glideDistanceUnlocked) : 1f;
    public float DodgeWindowMultiplier => predictiveThreatLidar ? Mathf.Max(0.01f, dodgeWindowUnlocked) : 1f;
    public float BlockWindowMultiplier => kineticRiotBuckler ? Mathf.Max(0.01f, blockWindowUnlocked) : 1f;
    public float BlockCounterDamageMultiplier => kineticRiotBuckler ? Mathf.Max(0.01f, blockCounterDamageUnlocked) : 1f;
    public float HijackStripSpeedMultiplier => pneumaticBreachClamps ? Mathf.Max(0.01f, hijackStripSpeedUnlocked) : 1f;
    /// +10% melee reach, melee/aerial/firearm damage, throw speed and damage.
    public float CombatForceMultiplier => modularRigFirmware ? Mathf.Max(0.01f, combatForceUnlocked) : 1f;

    /// The locomotion subset, in the struct RigLocomotion already consumes.
    public RigMultipliers ToRigMultipliers() => new RigMultipliers
    {
        topSpeed = TopSpeedMultiplier,
        acceleration = AccelerationMultiplier,
        jump = JumpDistanceMultiplier,
        airDashDistance = AirDashDistanceMultiplier,
        extraAirDashCount = ExtraAirDashCount,
        glideDistance = GlideDistanceMultiplier
    };

    // ---- loading ---------------------------------------------------------------------------------------------
    static MSPRigUpgradeProfile baseAsset;

    /// The authored asset (all locked by default). Falls back to an in-memory all-locked profile if it is missing.
    public static MSPRigUpgradeProfile LoadAsset()
    {
        if (baseAsset == null) baseAsset = Resources.Load<MSPRigUpgradeProfile>(ResourcePath);
        if (baseAsset == null)
        {
            baseAsset = CreateInstance<MSPRigUpgradeProfile>();
            baseAsset.name = "MSPRigUpgradeProfile (runtime default)";
        }
        return baseAsset;
    }

    /// A private copy so play-mode toggles never write back to the asset.
    public static MSPRigUpgradeProfile CreateRuntime()
    {
        var clone = Instantiate(LoadAsset());
        clone.name = "MSPRigUpgradeProfile (runtime)";
        return clone;
    }

#if UNITY_EDITOR
    void OnValidate() { Changed?.Invoke(); }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { baseAsset = null; }
}
