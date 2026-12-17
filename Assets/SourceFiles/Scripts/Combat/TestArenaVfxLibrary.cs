using System.Collections.Generic;
using UnityEngine;

public enum ImpactVfxCategory
{
    Concrete = 0,
    Wood = 1,
    Metal = 2,
    Glass = 3,
    Drywall = 4,
    Sandbag = 5,
    Combatant = 6
}

public enum ShockwaveVfxKind
{
    MirzaBlastPrimary = 0,     // Mirza Particle Shockwave 3 (fuel drum primary spherical distortion)
    MirzaBlastSecondary = 1,   // Mirza Particle Shockwave 2 (fuel drum secondary trailing ripple)
    MirzaHeavyCover = 2,       // Mirza Particle Shockwave 1 (heavy cover / blast impulse refraction)
    VefectsFuelBlast = 3,      // Vefects 3D floor blast ring + floor distortion + flare + radial pulse
    VefectsHeavyCover = 4      // Vefects 3D floor dust/shock impulse ring for heavy cover / collapse
}

/// Persistent ScriptableObject holding Asset Store Impact VFX (Vefects) and Shockwave VFX (Mirza + Vefects)
/// prefab references for TestArena. Persisted at Assets/Resources/TestArenaVfxLibrary.asset by TestArenaBuilder.
public class TestArenaVfxLibrary : ScriptableObject
{
    [Header("Asset Store Impact VFX Prefabs (Vefects URP)")]
    public GameObject concreteImpactPrefab;
    public GameObject woodImpactPrefab;
    public GameObject metalImpactPrefab;
    public GameObject glassImpactPrefab;
    public GameObject drywallImpactPrefab;
    public GameObject sandbagImpactPrefab;
    public GameObject combatantImpactPrefab;

    [Header("Asset Store Shockwave VFX Prefabs (Mirza Distortion + Vefects 3D Shockwave)")]
    public GameObject mirzaBlastPrimaryPrefab;
    public GameObject mirzaBlastSecondaryPrefab;
    public GameObject mirzaHeavyCoverPrefab;
    public GameObject vefectsFuelBlastShockwavePrefab;
    public GameObject vefectsHeavyCoverShockwavePrefab;

    [Header("Asset Store HQ Explosion VFX Prefabs (HQ Explosions Pack URP)")]
    public GameObject hqExplosionPrimaryPrefab;
    public GameObject hqExplosionSecondaryPrefab;

    public GameObject GetImpactPrefab(ImpactVfxCategory category)
    {
        switch (category)
        {
            case ImpactVfxCategory.Concrete:  return concreteImpactPrefab;
            case ImpactVfxCategory.Wood:      return woodImpactPrefab;
            case ImpactVfxCategory.Metal:     return metalImpactPrefab;
            case ImpactVfxCategory.Glass:     return glassImpactPrefab;
            case ImpactVfxCategory.Drywall:   return drywallImpactPrefab;
            case ImpactVfxCategory.Sandbag:   return sandbagImpactPrefab;
            case ImpactVfxCategory.Combatant: return combatantImpactPrefab;
            default:                          return concreteImpactPrefab;
        }
    }

    public GameObject GetShockwavePrefab(ShockwaveVfxKind kind)
    {
        switch (kind)
        {
            case ShockwaveVfxKind.MirzaBlastPrimary:   return mirzaBlastPrimaryPrefab;
            case ShockwaveVfxKind.MirzaBlastSecondary: return mirzaBlastSecondaryPrefab;
            case ShockwaveVfxKind.MirzaHeavyCover:     return mirzaHeavyCoverPrefab;
            case ShockwaveVfxKind.VefectsFuelBlast:    return vefectsFuelBlastShockwavePrefab;
            case ShockwaveVfxKind.VefectsHeavyCover:   return vefectsHeavyCoverShockwavePrefab;
            default:                                   return mirzaHeavyCoverPrefab;
        }
    }

    public IEnumerable<(string key, GameObject prefab)> EnumerateAllPrefabs()
    {
        yield return ("Impact_Concrete", concreteImpactPrefab);
        yield return ("Impact_Wood", woodImpactPrefab);
        yield return ("Impact_Metal", metalImpactPrefab);
        yield return ("Impact_Glass", glassImpactPrefab);
        yield return ("Impact_Drywall", drywallImpactPrefab);
        yield return ("Impact_Sandbag", sandbagImpactPrefab);
        yield return ("Impact_Combatant", combatantImpactPrefab);
        yield return ("Shockwave_MirzaBlastPrimary", mirzaBlastPrimaryPrefab);
        yield return ("Shockwave_MirzaBlastSecondary", mirzaBlastSecondaryPrefab);
        yield return ("Shockwave_MirzaHeavyCover", mirzaHeavyCoverPrefab);
        yield return ("Shockwave_VefectsFuelBlast", vefectsFuelBlastShockwavePrefab);
        yield return ("Shockwave_VefectsHeavyCover", vefectsHeavyCoverShockwavePrefab);
        yield return ("HQExplosion_Primary", hqExplosionPrimaryPrefab);
        yield return ("HQExplosion_Secondary", hqExplosionSecondaryPrefab);
    }

    public static TestArenaVfxLibrary LoadDefault()
    {
        return Resources.Load<TestArenaVfxLibrary>("TestArenaVfxLibrary");
    }
}
