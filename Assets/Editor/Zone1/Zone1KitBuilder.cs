using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// Materials + prefabs for Zone 1 (building kit, chunked building bases, breakable street props).
/// Tier 1 props and Tier 2 chunked bases are built from closed solid blocks, exactly like TestArena:
/// each block is a DestructiblePart with BoxCollider, BallisticSurface and a per-structure support graph.
public static class Zone1KitBuilder
{
    public const string Root = "Assets/Levels/Zone1";
    public const string FbxPath = Root + "/Models/Zone1Kit.fbx";
    public const string JsonPath = Root + "/Models/Zone1Kit.json";
    public const string MatDir = Root + "/Materials";
    public const string BuildingDir = Root + "/Prefabs/Buildings";
    public const string ChunkDir = Root + "/Prefabs/Chunked";          // legacy (buildings are solid now); deleted on build
    public const string WindowDir = Root + "/Prefabs/Windows";
    public const string TexDir = Root + "/Textures";
    public const string PropDir = Root + "/Prefabs/Props";

    public const float WallThickness = 1.2f;
    public const float BaseHeight = 6f;

    [System.Serializable] public class Archetype { public string name; public string @class; public int floors; public float w, d, height, baseHeight; public bool crown; }
    [System.Serializable] public class KitJson { public float floorHeight; public Archetype[] archetypes; }

    public static readonly string[] FacadeMats =
    {
        "Z1_Office_A", "Z1_Office_B", "Z1_Brick_A", "Z1_Brick_B", "Z1_Curtain_A", "Z1_Curtain_B", "Z1_Apartment_A", "Z1_Apartment_B"
    };
    public static readonly string[] BaseMats = { "Z1_Storefront_Stone", "Z1_Storefront_Brick" };

    // Unit cube / cylinder come from Zone1Kit.fbx so every Zone 1 mesh has Read/Write disabled (built-ins are readable).
    static Mesh cube, cylinder;
    public static Mesh Cube => cube != null ? cube : (cube = LoadKitMesh("Zone1_UnitCube"));
    public static Mesh Cylinder => cylinder != null ? cylinder : (cylinder = LoadKitMesh("Zone1_UnitCylinder"));
    static Mesh LoadKitMesh(string name) =>
        AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Mesh>().FirstOrDefault(m => m.name == name)
        ?? throw new System.Exception("Missing " + name + " in " + FbxPath + " (run ArtSource/Blender/build_zone1.py)");

    public static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // ---------------------------------------------------------------- materials
    public static Material Mat(string name, Color c, float smoothness = 0.12f, float metallic = 0f)
    {
        EnsureFolder(MatDir);
        string p = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name }; AssetDatabase.CreateAsset(m, p); }
        m.shader = Shader.Find("Universal Render Pipeline/Lit");
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        m.enableInstancing = true;          // SRP-Batcher + GPU Resident Drawer friendly
        EditorUtility.SetDirty(m);
        return m;
    }

    static Texture2D Tex(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + n + ".png");

    /// Textured URP Lit (Diffuse / Normal / MetSmoothAO: R metallic, G occlusion, A smoothness). `tiling` is in UV repeats.
    public static Material TexMat(string name, string tex, Vector2 tiling, Color tint)
    {
        var m = Mat(name, tint, 1f, 1f);
        var d = Tex(tex + "_Diffuse"); var n = Tex(tex + "_Normal"); var ms = Tex(tex + "_MetSmoothAO");
        m.SetTexture("_BaseMap", d); m.SetTextureScale("_BaseMap", tiling); m.SetTextureOffset("_BaseMap", Vector2.zero);
        m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetTexture("_OcclusionMap", ms); m.SetFloat("_OcclusionStrength", 1f); m.EnableKeyword("_OCCLUSIONMAP");
        m.SetFloat("_Metallic", 1f); m.SetFloat("_Smoothness", 1f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material GlassMat()
    {
        var m = Mat("Z1_Glass", new Color(0.55f, 0.75f, 0.85f, 0.28f), 0.95f);
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.SetOverrideTag("RenderType", "Transparent");
        EditorUtility.SetDirty(m);
        return m;
    }

    public static Dictionary<string, Material> BuildMaterials()
    {
        // drop materials from the flat-colour first pass
        foreach (var old in new[] { "Z1_Facade_A", "Z1_Facade_B", "Z1_Facade_C", "Z1_Facade_D", "Z1_Base", "Z1_Core" })
            if (AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/" + old + ".mat") != null) AssetDatabase.DeleteAsset(MatDir + "/" + old + ".mat");

        var one = Vector2.one;
        var d = new Dictionary<string, Material>
        {
            ["Z1_Asphalt"] = TexMat("Z1_Asphalt", "Asphalt", new Vector2(600f, 600f), Color.white),       // 2400 m / 4 m tile
            ["Z1_Sidewalk"] = TexMat("Z1_Sidewalk", "Sidewalk", new Vector2(17.5f, 17.5f), Color.white),  // 70 m / 4 m tile
            ["Z1_Line"] = Mat("Z1_Line", new Color(0.86f, 0.70f, 0.18f), 0.2f),
            ["Z1_Roof"] = TexMat("Z1_Roof", "Roof", one, Color.white),
            ["Z1_Office_A"] = TexMat("Z1_Office_A", "Office_A", one, Color.white),
            ["Z1_Office_B"] = TexMat("Z1_Office_B", "Office_B", one, Color.white),
            ["Z1_Brick_A"] = TexMat("Z1_Brick_A", "Brick_A", one, Color.white),
            ["Z1_Brick_B"] = TexMat("Z1_Brick_B", "Brick_B", one, Color.white),
            ["Z1_Curtain_A"] = TexMat("Z1_Curtain_A", "Curtain_A", one, Color.white),
            ["Z1_Curtain_B"] = TexMat("Z1_Curtain_B", "Curtain_B", one, Color.white),
            ["Z1_Apartment_A"] = TexMat("Z1_Apartment_A", "Apartment_A", one, Color.white),
            ["Z1_Apartment_B"] = TexMat("Z1_Apartment_B", "Apartment_B", one, Color.white),
            ["Z1_Storefront_Stone"] = TexMat("Z1_Storefront_Stone", "Storefront_Stone", one, Color.white),
            ["Z1_Storefront_Brick"] = TexMat("Z1_Storefront_Brick", "Storefront_Brick", one, Color.white),
            ["Z1_Crate"] = Mat("Z1_Crate", new Color(0.55f, 0.38f, 0.20f), 0.05f),
            ["Z1_Drum"] = Mat("Z1_Drum", new Color(0.70f, 0.16f, 0.12f), 0.35f, 0.2f),
            ["Z1_Jersey"] = Mat("Z1_Jersey", new Color(0.62f, 0.62f, 0.60f), 0.06f),
            ["Z1_Sandbag"] = Mat("Z1_Sandbag", new Color(0.50f, 0.46f, 0.30f), 0.02f),
            ["Z1_Dumpster"] = Mat("Z1_Dumpster", new Color(0.14f, 0.34f, 0.22f), 0.30f, 0.3f),
            ["Z1_Brick"] = Mat("Z1_Brick", new Color(0.55f, 0.28f, 0.22f), 0.05f),
            ["Z1_Steel"] = Mat("Z1_Steel", new Color(0.30f, 0.32f, 0.35f), 0.5f, 0.6f),
            ["Z1_Glass"] = GlassMat(),
        };
        AssetDatabase.SaveAssets();
        return d;
    }

    // ---------------------------------------------------------------- chunk helpers
    public static DestructiblePart AddChunk(Transform parent, string name, Mesh mesh, Vector3 center, Vector3 size, Material mat,
        BallisticMaterialType type, float hp, float massPerM3, Collider colliderOverride = null, Quaternion? rot = null)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = center;
        go.transform.localRotation = rot ?? Quaternion.identity;
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
        if (mesh == Cylinder) { var cc = go.AddComponent<CapsuleCollider>(); cc.direction = 1; cc.radius = 0.5f; cc.height = 2f; }
        else go.AddComponent<BoxCollider>();
        var bs = go.AddComponent<BallisticSurface>();
        bs.materialType = type;
        bs.isIndestructible = false;
        bs.thicknessMeters = Mathf.Max(0.04f, Mathf.Min(size.x, Mathf.Min(size.y, size.z)));
        var part = go.AddComponent<DestructiblePart>();
        part.sourceName = name;
        part.maxHealth = hp;
        part.health = hp;
        part.mass = Mathf.Clamp(size.x * size.y * size.z * massPerM3, 0.35f, 85f);
        return part;
    }

    public static GameObject AddFixed(Transform parent, string name, Mesh mesh, Vector3 center, Vector3 size, Material mat, BallisticMaterialType type)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = center;
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        go.AddComponent<BoxCollider>();
        var bs = go.AddComponent<BallisticSurface>();
        bs.materialType = type;
        bs.isIndestructible = true;
        bs.thicknessMeters = Mathf.Max(0.04f, Mathf.Min(size.x, Mathf.Min(size.y, size.z)));
        return go;
    }

    /// Per-structure support graph (touching neighbours + ground roots), written into a DestructibleGroup on the root.
    public static void BuildGroup(GameObject root)
    {
        var parts = root.GetComponentsInChildren<DestructiblePart>(true);
        var group = root.GetComponent<DestructibleGroup>() ?? root.AddComponent<DestructibleGroup>();
        group.parts = parts;
        var fixedBounds = new List<Bounds>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            if (r.GetComponent<DestructiblePart>() == null && r.GetComponent<Collider>() != null) fixedBounds.Add(r.bounds);
        var bounds = parts.Select(p => p.GetComponent<Renderer>().bounds).ToArray();
        const float tol = 0.03f;
        for (int i = 0; i < parts.Length; i++)
        {
            var b = bounds[i];
            parts[i].group = group;
            var be = b; be.Expand(tol * 2f);
            parts[i].isGrounded = b.min.y <= 0.12f || fixedBounds.Any(f => { var fe = f; fe.Expand(tol * 2f); return fe.Intersects(b) && f.max.y > b.min.y - 0.05f && f.center.y < b.center.y + 0.01f; });
            var nb = new List<DestructiblePart>();
            for (int j = 0; j < parts.Length; j++)
            {
                if (i == j) continue;
                if (be.Intersects(bounds[j])) nb.Add(parts[j]);
            }
            parts[i].neighbors = nb.ToArray();
            parts[i].supporters = new DestructiblePart[0];
        }
        // any component with no path to ground becomes a grounded root so intact structures never self-collapse
        var reach = new HashSet<DestructiblePart>();
        var st = new Stack<DestructiblePart>();
        foreach (var p in parts) if (p.isGrounded && reach.Add(p)) st.Push(p);
        while (st.Count > 0) { var c = st.Pop(); foreach (var n in c.neighbors) if (reach.Add(n)) st.Push(n); }
        foreach (var p in parts) if (!reach.Contains(p)) p.isGrounded = true;
    }

    static string SavePrefab(GameObject root, string path)
    {
        EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return AssetDatabase.AssetPathToGUID(path);
    }

    // ---------------------------------------------------------------- buildings
    public static string BuildingPrefabPath(string id) => BuildingDir + "/Bldg_" + id + ".prefab";

    public static KitJson LoadKit()
    {
        return JsonUtility.FromJson<KitJson>(File.ReadAllText(JsonPath));
    }

    /// Footprint (x,z) of a building prefab, read from its base collider.
    public static Vector2 Footprint(string id)
    {
        var p = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPrefabPath(id));
        var c = p.transform.Find("Base").GetComponent<BoxCollider>();
        return new Vector2(c.size.x, c.size.z);
    }

    static void BuildBuildingPrefab(Archetype a, float fw, float fd, Dictionary<string, Material> mats, Mesh baseMesh, Mesh upperMesh)
    {
        // Buildings are solid and indestructible; only props and storefront window panes break.
        var root = new GameObject("Bldg_" + a.name);
        const StaticEditorFlags flags = StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic;

        var bgo = new GameObject("Base");
        bgo.transform.SetParent(root.transform, false);
        bgo.AddComponent<MeshFilter>().sharedMesh = baseMesh;
        bgo.AddComponent<MeshRenderer>().sharedMaterial = mats["Z1_Storefront_Stone"];
        var bcol = bgo.AddComponent<BoxCollider>();
        bcol.center = new Vector3(0f, BaseHeight * 0.5f, 0f);
        bcol.size = new Vector3(fw, BaseHeight, fd);
        var bsurf = bgo.AddComponent<BallisticSurface>();
        bsurf.materialType = BallisticMaterialType.Concrete;
        bsurf.isIndestructible = true;
        bsurf.thicknessMeters = 2f;

        var ugo = new GameObject("Upper");
        ugo.transform.SetParent(root.transform, false);
        ugo.AddComponent<MeshFilter>().sharedMesh = upperMesh;
        ugo.AddComponent<MeshRenderer>().sharedMaterials = new[] { mats["Z1_Office_A"], mats["Z1_Roof"] };
        float roof = a.height;                 // includes the 0.6 m parapet cap so the collider matches the visible roof
        float mainTop = a.crown ? roof - 0.6f - 8f : roof;
        var c1 = ugo.AddComponent<BoxCollider>();
        c1.center = new Vector3(0f, BaseHeight + (mainTop - BaseHeight) * 0.5f, 0f);
        c1.size = new Vector3(fw + (a.crown ? 0f : 0.6f), mainTop - BaseHeight, fd + (a.crown ? 0f : 0.6f));
        if (a.crown)
        {
            var c2 = ugo.AddComponent<BoxCollider>();
            c2.center = new Vector3(0f, mainTop + (roof - mainTop) * 0.5f, 0f);
            c2.size = new Vector3(fw - 8f + 0.6f, roof - mainTop, fd - 8f + 0.6f);
        }
        var us = ugo.AddComponent<BallisticSurface>();
        us.materialType = BallisticMaterialType.ReinforcedConcrete;
        us.isIndestructible = true;
        us.thicknessMeters = 2f;

        GameObjectUtility.SetStaticEditorFlags(bgo, flags);
        GameObjectUtility.SetStaticEditorFlags(ugo, flags);
        SavePrefab(root, BuildingPrefabPath(a.name));
    }

    // ---------------------------------------------------------------- breakable storefront windows
    public const float PaneWidth = 3.0f, PaneHeight = 2.8f, PaneY = 2.5f;
    public static string WindowPrefabPath(int length) => WindowDir + "/Windows_" + length + ".prefab";

    /// A row of glass panes that sits on a facade (row +Z = outward normal). Panes line up with the 4 m window bays of the
    /// Storefront textures (centres at 4k+2 m) so breaking one leaves the dark window behind it. Not too many: one row per facade.
    static void BuildWindowRow(int length, Material glass)
    {
        var root = new GameObject("Windows_" + length);
        int i = 0;
        for (int k = -20; k <= 20; k++)
        {
            float c = 4f * k + 2f;
            if (Mathf.Abs(c) + PaneWidth * 0.5f + 0.35f > length * 0.5f) continue;
            var p = AddChunk(root.transform, "Window_" + (i++), Cube, new Vector3(c, PaneY, 0.04f), new Vector3(PaneWidth, PaneHeight, 0.05f),
                glass, BallisticMaterialType.Glass, 18f, 10f);
            p.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        BuildGroup(root);
        SavePrefab(root, WindowPrefabPath(length));
    }

    // ---------------------------------------------------------------- props
    public class PropInfo { public string prefab; public float length; public float depth; public float weight; }
    public static readonly List<PropInfo> Props = new List<PropInfo>
    {
        new PropInfo { prefab = "Prop_Crate",         length = 1.0f, depth = 1.0f, weight = 3f },
        new PropInfo { prefab = "Prop_FuelDrum",      length = 0.6f, depth = 0.6f, weight = 3f },
        new PropInfo { prefab = "Prop_JerseyBarrier", length = 6.0f, depth = 0.6f, weight = 2f },
        new PropInfo { prefab = "Prop_Sandbags",      length = 3.0f, depth = 0.5f, weight = 2f },
        new PropInfo { prefab = "Prop_Dumpster",      length = 2.0f, depth = 1.0f, weight = 2f },
        new PropInfo { prefab = "Prop_BrickWall",     length = 8.0f, depth = 0.4f, weight = 1f },
        new PropInfo { prefab = "Prop_BusShelter",    length = 3.2f, depth = 1.3f, weight = 1f },
    };

    static void BuildProps(Dictionary<string, Material> m)
    {
        GameObject Mk(string n) => new GameObject(n);

        // Crate: 1 m cube as 2x2x2 chunks (wood)
        var crate = Mk("Prop_Crate");
        for (int x = 0; x < 2; x++) for (int y = 0; y < 2; y++) for (int z = 0; z < 2; z++)
            AddChunk(crate.transform, $"Crate_{x}{y}{z}", Cube, new Vector3(-0.25f + x * 0.5f, 0.25f + y * 0.5f, -0.25f + z * 0.5f), Vector3.one * 0.5f, m["Z1_Crate"], BallisticMaterialType.Wood, 34f, 40f);
        BuildGroup(crate); SavePrefab(crate, PropDir + "/Prop_Crate.prefab");

        // Fuel drum: single pressurised chunk (explodes via DestructiblePart FuelDrum blast)
        var drum = Mk("Prop_FuelDrum");
        AddChunk(drum.transform, "FuelDrum", Cylinder, new Vector3(0f, 0.45f, 0f), new Vector3(0.6f, 0.45f, 0.6f), m["Z1_Drum"], BallisticMaterialType.FuelDrum, 26f, 200f);
        BuildGroup(drum); SavePrefab(drum, PropDir + "/Prop_FuelDrum.prefab");

        // Jersey barrier: 3 sections
        var jersey = Mk("Prop_JerseyBarrier");
        for (int i = 0; i < 3; i++)
            AddChunk(jersey.transform, "Jersey_" + i, Cube, new Vector3(-2f + i * 2f, 0.4f, 0f), new Vector3(2f, 0.8f, 0.6f), m["Z1_Jersey"], BallisticMaterialType.Concrete, 130f, 40f);
        BuildGroup(jersey); SavePrefab(jersey, PropDir + "/Prop_JerseyBarrier.prefab");

        // Sandbag line: 3 x 2 bags
        var sand = Mk("Prop_Sandbags");
        for (int r = 0; r < 2; r++) for (int i = 0; i < 3; i++)
            AddChunk(sand.transform, $"Sandbag_{r}_{i}", Cube, new Vector3(-1f + i * 1f + (r % 2) * 0.25f, 0.25f + r * 0.5f, 0f), new Vector3(1f, 0.5f, 0.5f), m["Z1_Sandbag"], BallisticMaterialType.Sandbag, 65f, 60f);
        BuildGroup(sand); SavePrefab(sand, PropDir + "/Prop_Sandbags.prefab");

        // Dumpster: single thin-metal chunk
        var dump = Mk("Prop_Dumpster");
        AddChunk(dump.transform, "Dumpster", Cube, new Vector3(0f, 0.65f, 0f), new Vector3(2f, 1.3f, 1f), m["Z1_Dumpster"], BallisticMaterialType.ThinMetal, 90f, 25f);
        BuildGroup(dump); SavePrefab(dump, PropDir + "/Prop_Dumpster.prefab");

        // Low brick wall: 2 rows x 6 bricks
        var wall = Mk("Prop_BrickWall");
        for (int r = 0; r < 2; r++) for (int i = 0; i < 6; i++)
            AddChunk(wall.transform, $"Brick_{r}_{i}", Cube, new Vector3(-3.333f + i * 1.3333f + (r % 2) * 0.4f, 0.3f + r * 0.6f, 0f), new Vector3(1.3333f, 0.6f, 0.4f), m["Z1_Brick"], BallisticMaterialType.Masonry, 150f, 30f);
        BuildGroup(wall); SavePrefab(wall, PropDir + "/Prop_BrickWall.prefab");

        // Bus shelter: steel posts (indestructible), glass panels + roof (breakable)
        var shelter = Mk("Prop_BusShelter");
        AddFixed(shelter.transform, "Post_L", Cube, new Vector3(-1.5f, 1.2f, -0.5f), new Vector3(0.12f, 2.4f, 0.12f), m["Z1_Steel"], BallisticMaterialType.ReinforcedConcrete);
        AddFixed(shelter.transform, "Post_R", Cube, new Vector3(1.5f, 1.2f, -0.5f), new Vector3(0.12f, 2.4f, 0.12f), m["Z1_Steel"], BallisticMaterialType.ReinforcedConcrete);
        AddChunk(shelter.transform, "Roof_SheetMetal", Cube, new Vector3(0f, 2.45f, 0f), new Vector3(3.2f, 0.1f, 1.3f), m["Z1_Steel"], BallisticMaterialType.ThinMetal, 60f, 20f);
        AddChunk(shelter.transform, "Glass_L", Cube, new Vector3(-0.75f, 1.2f, -0.5f), new Vector3(1.4f, 2.2f, 0.06f), m["Z1_Glass"], BallisticMaterialType.Glass, 18f, 10f);
        AddChunk(shelter.transform, "Glass_R", Cube, new Vector3(0.75f, 1.2f, -0.5f), new Vector3(1.4f, 2.2f, 0.06f), m["Z1_Glass"], BallisticMaterialType.Glass, 18f, 10f);
        BuildGroup(shelter); SavePrefab(shelter, PropDir + "/Prop_BusShelter.prefab");
    }

    // ---------------------------------------------------------------- entry
    [MenuItem("Tools/Nicholas/Zone 1/2 Build Kit Prefabs")]
    public static string BuildKit()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);
        cube = null; cylinder = null;
        if (!File.Exists(JsonPath)) return "MISSING " + JsonPath + " (run ArtSource/Blender/build_zone1.py)";
        var kit = LoadKit();
        var meshes = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Mesh>().ToDictionary(m => m.name, m => m, System.StringComparer.Ordinal);
        var mats = BuildMaterials();
        EnsureFolder(BuildingDir); EnsureFolder(PropDir);

        if (AssetDatabase.IsValidFolder(ChunkDir)) AssetDatabase.DeleteAsset(ChunkDir);   // buildings no longer swap to chunks
        var dims = new Dictionary<string, Vector2>();
        foreach (var a in kit.archetypes)
        {
            if (!meshes.TryGetValue("Bldg_" + a.name + "_Base", out var bm) || !meshes.TryGetValue("Bldg_" + a.name + "_Upper", out var um))
                return "MISSING MESH for " + a.name + " (have: " + string.Join(",", meshes.Keys.Take(8)) + ")";
            var sz = bm.bounds.size;
            dims[a.name] = new Vector2(Mathf.Round(sz.x * 10f) / 10f, Mathf.Round(sz.z * 10f) / 10f);   // footprint as imported (axis-safe)
        }
        foreach (var a in kit.archetypes)
        {
            var d = dims[a.name];
            BuildBuildingPrefab(a, d.x, d.y, mats, meshes["Bldg_" + a.name + "_Base"], meshes["Bldg_" + a.name + "_Upper"]);
        }
        EnsureFolder(WindowDir);
        foreach (int len in dims.Values.SelectMany(v => new[] { Mathf.RoundToInt(v.x), Mathf.RoundToInt(v.y) }).Distinct())
            BuildWindowRow(len, mats["Z1_Glass"]);
        BuildProps(mats);
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        string msg = $"Zone1 kit: {kit.archetypes.Length} solid building prefabs, {Props.Count} prop prefabs, window rows for lengths [{string.Join(",", Directory.GetFiles(WindowDir, "*.prefab").Select(Path.GetFileNameWithoutExtension))}], {mats.Count} materials. footprints: " +
                     string.Join(" ", dims.Select(kv => kv.Key + "=" + kv.Value.x + "x" + kv.Value.y));
        Debug.Log("[Zone1] " + msg);
        return msg;
    }
}
