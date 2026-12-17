using UnityEngine;

/// Material classification driving bullet penetration, impact VFX, physics debris, and audio.
public enum BallisticMaterialType
{
    ReinforcedConcrete = 0, // Indestructible arena perimeter walls, floors, pillars, decks (thick/impenetrable)
    Asphalt,                // Indestructible ground apron (thick/impenetrable)
    HeavySteel,             // Indestructible structural I-beams, wall rails, corner caps (thick/impenetrable)
    Concrete,               // Destructible concrete jersey barriers (thick/impenetrable)
    Masonry,                // Destructible stacked cinderblock walls (thick/impenetrable)
    Sandbag,                // Destructible stacked sandbag emplacements (thick/impenetrable, slumps on break)
    Wood,                   // Destructible slatted crates, pallets, plywood covers (light/penetrable)
    Drywall,                // Destructible gypsum/plaster cover panels (light/penetrable, brittle)
    Glass,                  // Destructible tempered glass/acrylic panels (light/penetrable, brittle shatter)
    ThinMetal,              // Destructible corrugated sheet metal & oil drums (light/penetrable, sparks)
    FuelDrum                // Destructible pressurized fuel drums (light/penetrable, fiery rupture blast)
}

public enum DebrisShapeKind
{
    ConcreteChunk = 0,
    WoodPlank,
    MetalPanel,
    SandClump,
    DrywallSlab,
    GlassShard
}

public struct BallisticProfile
{
    public BallisticMaterialType type;
    public bool penetrable;
    public float penetrationCost;      // Power consumed passing through one layer (weapon starts ~1.0)
    public float damageRetention;      // Multiplier applied to remaining bullet damage after exit
    public float exitSpreadDeg;        // Minor angular deflection after penetrating
    public DebrisShapeKind debrisShape;
    public int minFragments;
    public int maxFragments;
    public float debrisMassScale;
    public float debrisBounce;
    public float debrisDynamicFriction;
    public float debrisStaticFriction;
    public float debrisLinearDamping;
    public float debrisAngularDamping;
    public float debrisSpeedScale;
    public float debrisSpinScale;
    public float debrisLifetime;
    public Color vfxPrimaryColor;
    public Color vfxSecondaryColor;
    public SurfaceType audioSurface;
}

/// Data-driven lookup table for all ballistic material profiles.
public static class BallisticProfiles
{
    public static BallisticProfile Get(BallisticMaterialType type)
    {
        switch (type)
        {
            case BallisticMaterialType.ReinforcedConcrete:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.ConcreteChunk, minFragments = 6, maxFragments = 9,
                    debrisMassScale = 1.6f, debrisBounce = 0.08f, debrisDynamicFriction = 0.88f, debrisStaticFriction = 0.92f,
                    debrisLinearDamping = 0.25f, debrisAngularDamping = 0.6f, debrisSpeedScale = 0.8f, debrisSpinScale = 3.0f,
                    debrisLifetime = 4.5f,
                    vfxPrimaryColor = new Color(0.72f, 0.72f, 0.70f, 0.90f),
                    vfxSecondaryColor = new Color(0.48f, 0.48f, 0.46f, 0.85f),
                    audioSurface = SurfaceType.Concrete
                };

            case BallisticMaterialType.Asphalt:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.ConcreteChunk, minFragments = 5, maxFragments = 8,
                    debrisMassScale = 1.5f, debrisBounce = 0.08f, debrisDynamicFriction = 0.90f, debrisStaticFriction = 0.94f,
                    debrisLinearDamping = 0.25f, debrisAngularDamping = 0.6f, debrisSpeedScale = 0.8f, debrisSpinScale = 3.0f,
                    debrisLifetime = 4.0f,
                    vfxPrimaryColor = new Color(0.35f, 0.36f, 0.38f, 0.90f),
                    vfxSecondaryColor = new Color(0.62f, 0.62f, 0.60f, 0.80f),
                    audioSurface = SurfaceType.Concrete
                };

            case BallisticMaterialType.HeavySteel:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.MetalPanel, minFragments = 4, maxFragments = 6,
                    debrisMassScale = 1.8f, debrisBounce = 0.48f, debrisDynamicFriction = 0.35f, debrisStaticFriction = 0.40f,
                    debrisLinearDamping = 0.12f, debrisAngularDamping = 0.25f, debrisSpeedScale = 1.1f, debrisSpinScale = 6.0f,
                    debrisLifetime = 4.5f,
                    vfxPrimaryColor = new Color(1.00f, 0.78f, 0.30f, 1.00f),
                    vfxSecondaryColor = new Color(1.00f, 0.45f, 0.12f, 0.95f),
                    audioSurface = SurfaceType.Metal
                };

            case BallisticMaterialType.Concrete:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.ConcreteChunk, minFragments = 6, maxFragments = 10,
                    debrisMassScale = 1.45f, debrisBounce = 0.10f, debrisDynamicFriction = 0.85f, debrisStaticFriction = 0.90f,
                    debrisLinearDamping = 0.22f, debrisAngularDamping = 0.55f, debrisSpeedScale = 0.85f, debrisSpinScale = 3.8f,
                    debrisLifetime = 4.8f,
                    vfxPrimaryColor = new Color(0.76f, 0.76f, 0.74f, 0.88f),
                    vfxSecondaryColor = new Color(0.55f, 0.54f, 0.52f, 0.82f),
                    audioSurface = SurfaceType.Concrete
                };

            case BallisticMaterialType.Masonry:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.ConcreteChunk, minFragments = 7, maxFragments = 11,
                    debrisMassScale = 1.35f, debrisBounce = 0.09f, debrisDynamicFriction = 0.86f, debrisStaticFriction = 0.90f,
                    debrisLinearDamping = 0.24f, debrisAngularDamping = 0.58f, debrisSpeedScale = 0.90f, debrisSpinScale = 4.2f,
                    debrisLifetime = 4.8f,
                    vfxPrimaryColor = new Color(0.70f, 0.70f, 0.68f, 0.90f),
                    vfxSecondaryColor = new Color(0.46f, 0.46f, 0.45f, 0.85f),
                    audioSurface = SurfaceType.Concrete
                };

            case BallisticMaterialType.Sandbag:
                return new BallisticProfile
                {
                    type = type, penetrable = false, penetrationCost = 999f, damageRetention = 0f, exitSpreadDeg = 0f,
                    debrisShape = DebrisShapeKind.SandClump, minFragments = 4, maxFragments = 7,
                    debrisMassScale = 1.10f, debrisBounce = 0.02f, debrisDynamicFriction = 0.96f, debrisStaticFriction = 0.98f,
                    debrisLinearDamping = 0.55f, debrisAngularDamping = 1.15f, debrisSpeedScale = 0.42f, debrisSpinScale = 1.4f,
                    debrisLifetime = 4.5f,
                    vfxPrimaryColor = new Color(0.76f, 0.68f, 0.50f, 0.85f),
                    vfxSecondaryColor = new Color(0.58f, 0.52f, 0.38f, 0.78f),
                    audioSurface = SurfaceType.Sand
                };

            case BallisticMaterialType.Wood:
                return new BallisticProfile
                {
                    type = type, penetrable = true, penetrationCost = 0.36f, damageRetention = 0.74f, exitSpreadDeg = 1.1f,
                    debrisShape = DebrisShapeKind.WoodPlank, minFragments = 7, maxFragments = 11,
                    debrisMassScale = 0.45f, debrisBounce = 0.28f, debrisDynamicFriction = 0.55f, debrisStaticFriction = 0.60f,
                    debrisLinearDamping = 0.16f, debrisAngularDamping = 0.28f, debrisSpeedScale = 1.35f, debrisSpinScale = 7.5f,
                    debrisLifetime = 4.2f,
                    vfxPrimaryColor = new Color(0.72f, 0.55f, 0.34f, 0.92f),
                    vfxSecondaryColor = new Color(0.50f, 0.36f, 0.20f, 0.85f),
                    audioSurface = SurfaceType.Wood
                };

            case BallisticMaterialType.Drywall:
                return new BallisticProfile
                {
                    type = type, penetrable = true, penetrationCost = 0.22f, damageRetention = 0.82f, exitSpreadDeg = 0.7f,
                    debrisShape = DebrisShapeKind.DrywallSlab, minFragments = 7, maxFragments = 12,
                    debrisMassScale = 0.40f, debrisBounce = 0.07f, debrisDynamicFriction = 0.78f, debrisStaticFriction = 0.82f,
                    debrisLinearDamping = 0.28f, debrisAngularDamping = 0.45f, debrisSpeedScale = 1.15f, debrisSpinScale = 6.2f,
                    debrisLifetime = 3.8f,
                    vfxPrimaryColor = new Color(0.92f, 0.91f, 0.88f, 0.90f),
                    vfxSecondaryColor = new Color(0.78f, 0.77f, 0.74f, 0.82f),
                    audioSurface = SurfaceType.Drywall
                };

            case BallisticMaterialType.Glass:
                return new BallisticProfile
                {
                    type = type, penetrable = true, penetrationCost = 0.12f, damageRetention = 0.90f, exitSpreadDeg = 0.35f,
                    debrisShape = DebrisShapeKind.GlassShard, minFragments = 9, maxFragments = 14,
                    debrisMassScale = 0.22f, debrisBounce = 0.32f, debrisDynamicFriction = 0.25f, debrisStaticFriction = 0.30f,
                    debrisLinearDamping = 0.08f, debrisAngularDamping = 0.18f, debrisSpeedScale = 1.65f, debrisSpinScale = 10.0f,
                    debrisLifetime = 3.5f,
                    vfxPrimaryColor = new Color(0.84f, 0.95f, 1.00f, 0.95f),
                    vfxSecondaryColor = new Color(0.62f, 0.84f, 0.94f, 0.85f),
                    audioSurface = SurfaceType.Glass
                };

            case BallisticMaterialType.ThinMetal:
                return new BallisticProfile
                {
                    type = type, penetrable = true, penetrationCost = 0.48f, damageRetention = 0.60f, exitSpreadDeg = 1.6f,
                    debrisShape = DebrisShapeKind.MetalPanel, minFragments = 4, maxFragments = 7,
                    debrisMassScale = 0.72f, debrisBounce = 0.52f, debrisDynamicFriction = 0.32f, debrisStaticFriction = 0.36f,
                    debrisLinearDamping = 0.10f, debrisAngularDamping = 0.22f, debrisSpeedScale = 1.45f, debrisSpinScale = 8.5f,
                    debrisLifetime = 4.6f,
                    vfxPrimaryColor = new Color(1.00f, 0.80f, 0.32f, 1.00f),
                    vfxSecondaryColor = new Color(1.00f, 0.48f, 0.14f, 0.95f),
                    audioSurface = SurfaceType.Metal
                };

            case BallisticMaterialType.FuelDrum:
                return new BallisticProfile
                {
                    type = type, penetrable = true, penetrationCost = 0.45f, damageRetention = 0.62f, exitSpreadDeg = 1.5f,
                    debrisShape = DebrisShapeKind.MetalPanel, minFragments = 6, maxFragments = 9,
                    debrisMassScale = 0.78f, debrisBounce = 0.55f, debrisDynamicFriction = 0.30f, debrisStaticFriction = 0.34f,
                    debrisLinearDamping = 0.09f, debrisAngularDamping = 0.20f, debrisSpeedScale = 2.15f, debrisSpinScale = 11.0f,
                    debrisLifetime = 5.0f,
                    vfxPrimaryColor = new Color(1.00f, 0.62f, 0.14f, 1.00f),
                    vfxSecondaryColor = new Color(0.18f, 0.16f, 0.15f, 0.88f),
                    audioSurface = SurfaceType.Metal
                };

            default:
                return Get(BallisticMaterialType.Concrete);
        }
    }
}

/// Attached to arena props and structures to define penetration, indestructibility, and destruction physics/VFX.
public class BallisticSurface : MonoBehaviour
{
    public BallisticMaterialType materialType = BallisticMaterialType.Concrete;
    public bool isIndestructible;
    public bool overridePenetrable;
    public bool penetrableOverride;
    public float thicknessMeters = 0.25f;

    public BallisticProfile Profile => BallisticProfiles.Get(materialType);

    public bool CanPenetrate => !isIndestructible && (overridePenetrable ? penetrableOverride : Profile.penetrable);

    public static BallisticSurface Resolve(Collider collider)
    {
        if (collider == null) return null;
        return collider.GetComponent<BallisticSurface>() ?? collider.GetComponentInParent<BallisticSurface>();
    }

    public static BallisticMaterialType InferMaterial(Collider collider)
    {
        var surf = Resolve(collider);
        if (surf != null) return surf.materialType;

        if (collider == null) return BallisticMaterialType.Concrete;
        string n = collider.name.ToLowerInvariant();
        if (n.Contains("fueldrum")) return BallisticMaterialType.FuelDrum;
        if (n.Contains("oildrum") || n.Contains("barrel") || n.Contains("sheetmetal") || n.Contains("metalstrut") || n.Contains("glassframe") || n.Contains("plywoodstand") || n.Contains("drywalltrack"))
            return BallisticMaterialType.ThinMetal;
        if (n.Contains("glass")) return BallisticMaterialType.Glass;
        if (n.Contains("drywall") || n.Contains("plaster")) return BallisticMaterialType.Drywall;
        if (n.Contains("wood") || n.Contains("crate") || n.Contains("pallet") || n.Contains("plywood"))
            return BallisticMaterialType.Wood;
        if (n.Contains("sandbag")) return BallisticMaterialType.Sandbag;
        if (n.Contains("cinderblock") || n.Contains("masonry")) return BallisticMaterialType.Masonry;
        if (n.Contains("jersey")) return BallisticMaterialType.Concrete;
        if (n.Contains("struct_") || n.Contains("perimeter") || n.Contains("slab"))
            return BallisticMaterialType.ReinforcedConcrete;

        switch (SurfaceAudio.Classify(collider))
        {
            case SurfaceType.Wood: return BallisticMaterialType.Wood;
            case SurfaceType.Drywall: return BallisticMaterialType.Drywall;
            case SurfaceType.Glass: return BallisticMaterialType.Glass;
            case SurfaceType.Metal: return BallisticMaterialType.ThinMetal;
            case SurfaceType.Sand: return BallisticMaterialType.Sandbag;
            default: return BallisticMaterialType.Concrete;
        }
    }
}
