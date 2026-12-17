using UnityEngine;

public enum SurfaceType
{
    Default = 0,
    DirtyGround,
    Grass,
    Gravel,
    Leaves,
    Metal,
    Mud,
    Rock,
    Sand,
    Snow,
    Tile,
    Water,
    Wood,
    Concrete,
    Drywall,
    Flesh,
    Glass,
    Plastic
}

/// Optional override for objects whose material/name cannot identify the surface.
public class SurfaceTag : MonoBehaviour
{
    public SurfaceType surface = SurfaceType.Default;
}

/// Shared surface classification for footsteps and bullet impacts.
public static class SurfaceAudio
{
    public static SurfaceType Classify(Collider collider)
    {
        if (collider == null) return SurfaceType.Default;

        var tag = collider.GetComponentInParent<SurfaceTag>();
        if (tag != null && tag.surface != SurfaceType.Default) return tag.surface;

        var ballistic = BallisticSurface.Resolve(collider);
        if (ballistic != null) return ballistic.Profile.audioSurface;

        var objectText = ObjectText(collider);
        var materialText = MaterialText(collider);

        // Dominant kit surface wins over trim submeshes on composite pieces.
        if (Has(materialText, "brf")) return SurfaceType.DirtyGround;
        if (Has(materialText, "brw") || Has(materialText, "brc")) return SurfaceType.Drywall;

        // The Backrooms door/window kit shares one trim material; use the object name to split them.
        if (Has(materialText, "dwtrim"))
        {
            if (Has(objectText, "wndw") || Has(objectText, "window")) return SurfaceType.Glass;
            if (Has(objectText, "door")) return SurfaceType.Wood;
        }

        var type = FromText(materialText);
        if (type != SurfaceType.Default) return type;

        return FromText(objectText);
    }

    static string MaterialText(Collider collider)
    {
        var renderer = collider.GetComponent<Renderer>();
        if (renderer == null) renderer = collider.GetComponentInParent<Renderer>();
        if (renderer == null) renderer = collider.GetComponentInChildren<Renderer>();
        if (renderer == null) return string.Empty;

        var text = new System.Text.StringBuilder();
        var materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            var material = materials[i];
            if (material == null) continue;

            text.Append(material.name).Append(' ');
            Texture texture = material.HasProperty("_BaseMap")
                ? material.GetTexture("_BaseMap")
                : (material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null);
            if (texture != null) text.Append(texture.name).Append(' ');
        }

        return text.ToString().ToLowerInvariant();
    }

    static string ObjectText(Collider collider)
    {
        var text = new System.Text.StringBuilder();
        Transform t = collider.transform;
        for (int i = 0; i < 3 && t != null; i++, t = t.parent)
            text.Append(t.name).Append(' ');
        return text.ToString().ToLowerInvariant();
    }

    static SurfaceType FromText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return SurfaceType.Default;

        // Backrooms kit: BRF floor, BRW wall, BRC ceiling, DWTrim door/window trim.
        if (Has(text, "brf") || Has(text, "carpet")) return SurfaceType.DirtyGround;
        if (Has(text, "brw") || Has(text, "brc") || Has(text, "drywall") || Has(text, "plaster"))
            return SurfaceType.Drywall;
        if (Has(text, "dwtrim")) return SurfaceType.Wood;

        if (Has(text, "concrete") || Has(text, "cement")) return SurfaceType.Concrete;
        if (Has(text, "tile") || Has(text, "ceramic") || Has(text, "marble")) return SurfaceType.Tile;
        if (Has(text, "metal") || Has(text, "steel")) return SurfaceType.Metal;
        if (Has(text, "wood") || Has(text, "timber")) return SurfaceType.Wood;
        if (Has(text, "glass")) return SurfaceType.Glass;
        if (Has(text, "plastic") || Has(text, "polymer") || Has(text, "rubber")) return SurfaceType.Plastic;
        if (Has(text, "water") || Has(text, "puddle")) return SurfaceType.Water;
        if (Has(text, "snow")) return SurfaceType.Snow;
        if (Has(text, "sand")) return SurfaceType.Sand;
        if (Has(text, "mud")) return SurfaceType.Mud;
        if (Has(text, "gravel")) return SurfaceType.Gravel;
        if (Has(text, "grass") || Has(text, "lawn")) return SurfaceType.Grass;
        if (Has(text, "leaf") || Has(text, "leaves") || Has(text, "foliage") || Has(text, "bush"))
            return SurfaceType.Leaves;
        if (Has(text, "rock") || Has(text, "stone")) return SurfaceType.Rock;
        if (Has(text, "flesh") || Has(text, "meat")) return SurfaceType.Flesh;

        if (Has(text, "ground") || Has(text, "dirt") || Has(text, "terrain")) return SurfaceType.DirtyGround;
        if (Has(text, "floor")) return SurfaceType.Tile;
        if (Has(text, "pillar") || Has(text, "cover") || Has(text, "wall") || Has(text, "ceiling"))
            return SurfaceType.Concrete;

        return SurfaceType.Default;
    }

    static bool Has(string text, string keyword) => text.Contains(keyword);
}
