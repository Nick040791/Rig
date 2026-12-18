using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// Builds the Zone 1 scenes: MapData (zone-wide ground + street lines), nine Cell_X_Y_Near scenes (blocks, buildings,
/// breakable props), and WorldData (lighting, fog, volume, camera, player, streaming manager).
public static class Zone1MapBuilder
{
    public const string ScenesDir = Zone1KitBuilder.Root + "/Scenes";
    public const string CellsDir = ScenesDir + "/Cells";
    public const string LayoutPath = Zone1KitBuilder.Root + "/Data/Zone1Layout.asset";
    public const string WorldPath = ScenesDir + "/WorldData.unity";
    public const string MapPath = ScenesDir + "/MapData.unity";
    public static string NearPath(int cx, int cy) => CellsDir + "/" + Zone1Grid.CellName(cx, cy) + "_Near.unity";
    public static string DistantPath(int cx, int cy) => CellsDir + "/" + Zone1Grid.CellName(cx, cy) + "_Distant.unity";

    static readonly string[][] ClassArchetypes =
    {
        new[] { "L8", "L10", "L12", "L14" },
        new[] { "W4", "W6", "W8", "W10" },
        new[] { "M3", "M5", "M7", "M9" },
    };

    public static Zone1Layout EnsureLayout()
    {
        Zone1KitBuilder.EnsureFolder(Zone1KitBuilder.Root + "/Data");
        var l = AssetDatabase.LoadAssetAtPath<Zone1Layout>(LayoutPath);
        if (l == null) { l = ScriptableObject.CreateInstance<Zone1Layout>(); AssetDatabase.CreateAsset(l, LayoutPath); }
        return l;
    }

    static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

    // ------------------------------------------------------------------ helpers
    static GameObject Slab(Transform parent, string name, Vector3 center, Vector3 size, Material mat, BallisticMaterialType type, bool collider = true)
    {
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = Zone1KitBuilder.Cube;
        go.AddComponent<MeshRenderer>();
        go.transform.SetParent(parent, false);
        go.transform.position = center;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        if (collider)
        {
            go.AddComponent<BoxCollider>();
            var bs = go.AddComponent<BallisticSurface>();
            bs.materialType = type; bs.isIndestructible = true; bs.thicknessMeters = Mathf.Min(size.x, size.y, size.z);
        }
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
        return go;
    }

    static Scene NewAdditive() => Zone1Scenes.New();

    static GameObject Place(string prefabPath, Transform parent, Vector3 pos, float yaw)
    {
        var prefab = Load<GameObject>(prefabPath);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        return go;
    }

    // ------------------------------------------------------------------ MapData
    static string BuildMapData(Dictionary<string, Material> mats)
    {
        var scene = NewAdditive();
        var root = new GameObject("MapData");
        var ground = Slab(root.transform, "Ground_Asphalt", new Vector3(0f, -0.5f, 0f), new Vector3(2400f, 1f, 2400f), mats["Z1_Asphalt"], BallisticMaterialType.Asphalt);
        var lines = new GameObject("StreetLines");
        lines.transform.SetParent(root.transform, false);
        for (int i = 0; i < 10; i++)
        {
            float c = -405f + i * 90f;
            Slab(lines.transform, "Line_X_" + i, new Vector3(c, 0.01f, 0f), new Vector3(0.25f, 0.02f, 810f), mats["Z1_Line"], BallisticMaterialType.Asphalt, collider: false);
            Slab(lines.transform, "Line_Z_" + i, new Vector3(0f, 0.012f, c), new Vector3(810f, 0.02f, 0.25f), mats["Z1_Line"], BallisticMaterialType.Asphalt, collider: false);
        }
        bool ok = EditorSceneManager.SaveScene(scene, MapPath);
        return ok ? null : "SAVE FAILED " + MapPath;
    }

    // ------------------------------------------------------------------ cells
    public class CellStats { public int buildings, props, parts, windowRows, civilians; public int tallest; }

    /// Clear sidewalk width between the block edge and the nearest building wall, keyed by block centre (used for civilian lanes).
    static readonly Dictionary<Vector3, float> BlockMargin = new();

    static void PlaceBlock(Transform blockRoot, Vector3 bc, System.Random rng, int cx, int cy, CellStats stats, Dictionary<string, Material> mats)
    {
        float dist = new Vector2(bc.x, bc.z).magnitude;
        double r = rng.NextDouble();
        int pattern = r < 0.25 ? 0 : (r < 0.65 ? 1 : 2);
        if (dist < 220f && rng.NextDouble() < 0.5) pattern = 0;     // downtown towers near the centre
        float tier = Mathf.Clamp01(1f - dist / 520f);
        BlockMargin[bc] = pattern == 0 ? 7f : (pattern == 1 ? 3.5f : 2f);   // L 56 / four M 28 / pair of W 66x31

        string Pick(int cls)
        {
            int idx = Mathf.Clamp(Mathf.RoundToInt(tier * 3f + (rng.Next(-1, 2)) * 0.7f), 0, 3);
            return ClassArchetypes[cls][idx];
        }
        var bparent = new GameObject("Buildings").transform; bparent.SetParent(blockRoot, false);
        var wparent = new GameObject("Windows").transform; wparent.SetParent(blockRoot, false);
        void AddB(string id, Vector3 off, float yaw)
        {
            var go = Place(Zone1KitBuilder.BuildingPrefabPath(id), bparent, bc + off + Vector3.up * 0.15f, yaw);
            var upper = go.transform.Find("Upper");
            var facade = mats[Zone1KitBuilder.FacadeMats[rng.Next(Zone1KitBuilder.FacadeMats.Length)]];
            if (upper != null) upper.GetComponent<MeshRenderer>().sharedMaterials = new[] { facade, mats["Z1_Roof"] };
            var bse = go.transform.Find("Base");
            if (bse != null) bse.GetComponent<MeshRenderer>().sharedMaterial = mats[Zone1KitBuilder.BaseMats[rng.Next(Zone1KitBuilder.BaseMats.Length)]];
            stats.buildings++;
            stats.tallest = Mathf.Max(stats.tallest, int.Parse(new string(id.Where(char.IsDigit).ToArray())));

            // A minority of buildings (~15%) get one row of breakable storefront glass on a street-facing facade.
            if (rng.NextDouble() < 0.15)
            {
                Vector2 fp = Zone1KitBuilder.Footprint(id);
                bool swap = Mathf.Abs(Mathf.Round(yaw / 90f)) % 2 == 1;
                float ex = swap ? fp.y : fp.x, ez = swap ? fp.x : fp.y;       // world-space footprint extents
                Vector3 dir;
                bool offX = Mathf.Abs(off.x) > 0.1f, offZ = Mathf.Abs(off.z) > 0.1f;
                if (offX && offZ) dir = rng.Next(2) == 0 ? new Vector3(Mathf.Sign(off.x), 0, 0) : new Vector3(0, 0, Mathf.Sign(off.z));
                else if (offX) dir = new Vector3(Mathf.Sign(off.x), 0, 0);
                else if (offZ) dir = new Vector3(0, 0, Mathf.Sign(off.z));
                else { int f = rng.Next(4); dir = f == 0 ? Vector3.forward : f == 1 ? Vector3.back : f == 2 ? Vector3.right : Vector3.left; }
                bool alongZ = Mathf.Abs(dir.z) > 0.5f;
                int length = Mathf.RoundToInt(alongZ ? ex : ez);
                float halfDepth = (alongZ ? ez : ex) * 0.5f;
                string wp = Zone1KitBuilder.WindowPrefabPath(length);
                if (AssetDatabase.LoadAssetAtPath<GameObject>(wp) != null)
                {
                    Place(wp, wparent, bc + off + dir * halfDepth + Vector3.up * 0.15f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg);
                    stats.windowRows++;
                }
            }
        }
        if (pattern == 0) AddB(Pick(0), Vector3.zero, rng.Next(4) * 90f);
        else if (pattern == 1)
        {
            foreach (var o in new[] { new Vector3(-17.5f, 0, -17.5f), new Vector3(17.5f, 0, -17.5f), new Vector3(-17.5f, 0, 17.5f), new Vector3(17.5f, 0, 17.5f) })
                AddB(Pick(2), o, rng.Next(4) * 90f);
        }
        else
        {
            bool rot = rng.Next(2) == 0;
            if (!rot) { AddB(Pick(1), new Vector3(0, 0, -17.5f), 0f); AddB(Pick(1), new Vector3(0, 0, 17.5f), 180f); }
            else { AddB(Pick(1), new Vector3(-17.5f, 0, 0), 90f); AddB(Pick(1), new Vector3(17.5f, 0, 0), -90f); }
        }

        // Tier-1 breakable props along the sidewalk ring (inset 0.8 m from the block edge)
        var pparent = new GameObject("Props").transform; pparent.SetParent(blockRoot, false);
        var used = new List<(int e, float u, float half)>();
        float totalW = Zone1KitBuilder.Props.Sum(p => p.weight);
        int want = 5;
        for (int n = 0; n < want; n++)
        {
            double w = rng.NextDouble() * totalW; Zone1KitBuilder.PropInfo pi = Zone1KitBuilder.Props[0];
            foreach (var p in Zone1KitBuilder.Props) { w -= p.weight; if (w <= 0) { pi = p; break; } }
            for (int attempt = 0; attempt < 12; attempt++)
            {
                int e = rng.Next(4);
                float half = pi.length * 0.5f;
                float u = Mathf.Lerp(-33f + half, 33f - half, (float)rng.NextDouble());
                if (used.Any(x => x.e == e && Mathf.Abs(x.u - u) < x.half + half + 0.5f)) continue;
                used.Add((e, u, half));
                float off = 35f - 0.6f - pi.depth * 0.5f;
                Vector3 local; float yaw;
                switch (e)
                {
                    case 0: local = new Vector3(u, 0, -off); yaw = 0f; break;
                    case 1: local = new Vector3(off, 0, u); yaw = 90f; break;
                    case 2: local = new Vector3(u, 0, off); yaw = 180f; break;
                    default: local = new Vector3(-off, 0, u); yaw = 270f; break;
                }
                Place(Zone1KitBuilder.PropDir + "/" + pi.prefab + ".prefab", pparent, bc + local + Vector3.up * 0.15f, yaw);
                stats.props++;
                break;
            }
        }
    }

    public const int CiviliansPerCellMax = 44;
    public const float SidewalkY = 0.15f;   // top of the block slab; the street is at 0

    /// Ambient pedestrians (Low Poly Character Pack, one shared palette material). They stay on the SIDEWALK, the block slab
    /// between the kerb and the building walls, because vehicles will own the road: each walks a rectangular loop at its own
    /// lane inside the kerb, or loiters beside the buildings. Near cells only (DistantCellBuilder strips the "Civilians" root).
    /// Saved inactive; CivilianCrowd reveals them a couple per frame when the cell streams in.
    static void PlaceCivilians(Transform cellRoot, int cx, int cy, CellStats stats)
    {
        var prefabs = Zone1CivilianBuilder.Models.Select(m => Load<GameObject>(Zone1CivilianBuilder.PrefabPath(m))).Where(g => g != null).ToArray();
        if (prefabs.Length == 0) return;
        var parent = new GameObject("Civilians").transform; parent.SetParent(cellRoot, false);
        parent.gameObject.AddComponent<CivilianCrowd>();
        var rng = new System.Random(cx * 15485863 + cy * 32452843 + 99);
        float half = Zone1Grid.BlockSize * 0.5f;
        for (int by = 0; by < 3; by++)
            for (int bx = 0; bx < 3; bx++)
            {
                var bc = Zone1Grid.BlockCenter(cx, cy, bx, by);
                float margin = BlockMargin.TryGetValue(bc, out var mg) ? mg : 2f;
                int n = 3 + rng.Next(4);                       // 3-6 per block
                for (int k = 0; k < n && stats.civilians < CiviliansPerCellMax; k++)
                {
                    bool loiter = rng.NextDouble() < 0.25;
                    // distance in from the kerb: loiterers stand beside the wall, walkers use lanes across the free width
                    float inset;
                    if (loiter) inset = Mathf.Max(0.8f, margin - 0.9f - (float)rng.NextDouble() * 0.5f);
                    else
                    {
                        float lo = 0.8f, hi = Mathf.Max(lo + 0.2f, margin - 0.8f);
                        inset = Mathf.Lerp(lo, hi, (float)rng.NextDouble());
                    }
                    float o = half - inset;
                    float y = bc.y + SidewalkY;
                    var route = new[]
                    {
                        new Vector3(bc.x - o, y, bc.z - o), new Vector3(bc.x - o, y, bc.z + o),
                        new Vector3(bc.x + o, y, bc.z + o), new Vector3(bc.x + o, y, bc.z - o),
                    };
                    var prefab = prefabs[rng.Next(prefabs.Length)];
                    int edge = rng.Next(4); float t = (float)rng.NextDouble();
                    int dir = rng.Next(2) == 0 ? 1 : -1;
                    var pos = Vector3.Lerp(route[edge], route[(edge + 1) % 4], t);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                    go.name = $"Civilian_{bx}_{by}_{k}";
                    var ag = go.GetComponent<CivilianAgent>();
                    ag.route = route; ag.routeDir = dir; ag.loiter = loiter;
                    ag.walkSpeed = 1.05f + (float)rng.NextDouble() * 0.75f;
                    ag.routeIndex = dir > 0 ? (edge + 1) % 4 : edge;
                    var tgt = route[ag.routeIndex];
                    go.transform.position = pos;
                    go.transform.rotation = loiter
                        ? Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f)
                        : Quaternion.LookRotation(new Vector3(tgt.x - pos.x, 0f, tgt.z - pos.z).normalized + Vector3.forward * 0.0001f, Vector3.up);
                    go.SetActive(false);
                    stats.civilians++;
                }
            }
    }

    public static CellStats BuildNearCell(int cx, int cy, Dictionary<string, Material> mats)
    {
        var scene = NewAdditive();
        string name = Zone1Grid.CellName(cx, cy) + "_Near";
        var root = new GameObject(name);
        var stats = new CellStats();
        var blocks = new GameObject("Blocks"); blocks.transform.SetParent(root.transform, false);
        for (int by = 0; by < 3; by++)
            for (int bx = 0; bx < 3; bx++)
            {
                var bc = Zone1Grid.BlockCenter(cx, cy, bx, by);
                var blockRoot = new GameObject($"Block_{bx}_{by}").transform;
                blockRoot.SetParent(blocks.transform, false);
                Slab(blockRoot, "Slab", bc, new Vector3(Zone1Grid.BlockSize, 0.3f, Zone1Grid.BlockSize), mats["Z1_Sidewalk"], BallisticMaterialType.Concrete);
                var rng = new System.Random(cx * 7919 + cy * 104729 + bx * 31 + by * 17 + 1234);
                PlaceBlock(blockRoot, bc, rng, cx, cy, stats, mats);
            }
        stats.parts = root.GetComponentsInChildren<DestructiblePart>(true).Length;
        PlaceCivilians(root.transform, cx, cy, stats);
        var cd = root.AddComponent<CellData>();
        cd.cx = cx; cd.cy = cy; cd.distant = false;
        cd.buildingCount = stats.buildings; cd.propCount = stats.props; cd.chunkedPartCount = stats.parts; cd.windowRows = stats.windowRows; cd.civilianCount = stats.civilians;
        bool ok = EditorSceneManager.SaveScene(scene, NearPath(cx, cy));
        return ok ? stats : null;
    }

    // ------------------------------------------------------------------ WorldData
    static string BuildWorldData(Zone1Layout layout)
    {
        var scene = NewAdditive();
        var root = new GameObject("WORLD_DATA");

        // lighting
        var sky = Load<Material>("Assets/Skyboxes/SkyDay.mat");
        if (sky != null) RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.65f, 0.80f);
        RenderSettings.ambientEquatorColor = new Color(0.42f, 0.45f, 0.48f);
        RenderSettings.ambientGroundColor = new Color(0.25f, 0.24f, 0.23f);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = layout.fogColor;
        RenderSettings.fogStartDistance = layout.fogStart;
        RenderSettings.fogEndDistance = layout.fogEnd;

        var sunGo = new GameObject("Sun"); sunGo.transform.SetParent(root.transform, false);
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.useColorTemperature = true; sun.colorTemperature = 5800f; sun.intensity = 2.2f;
        sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.85f; sun.shadowBias = 0.03f; sun.shadowNormalBias = 0.4f;
        sunGo.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        RenderSettings.sun = sun;

        var profile = Load<VolumeProfile>("Assets/Levels/TestArena/TestArenaProfile.asset");
        if (profile != null)
        {
            var vg = new GameObject("Global Volume"); vg.transform.SetParent(root.transform, false);
            var vol = vg.AddComponent<Volume>(); vol.isGlobal = true; vol.priority = 10f; vol.sharedProfile = profile;
        }

        // spawn marker: street intersection NE of the centre block
        var spawn = new GameObject("PlayerSpawn"); spawn.transform.SetParent(root.transform, false);
        spawn.transform.position = new Vector3(45f, 0.1f, 45f);
        spawn.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera"; camGo.transform.SetParent(root.transform, false);
        camGo.transform.position = spawn.transform.position - Vector3.forward * 2f + Vector3.up * 1.55f + Vector3.right * 0.55f;
        camGo.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.05f; cam.farClipPlane = layout.farClip; cam.allowHDR = true;
        cam.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
        urpCam.renderPostProcessing = true; urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        urpCam.antialiasingQuality = AntialiasingQuality.High; urpCam.volumeLayerMask = ~0;
        camGo.AddComponent<AudioListener>();
        var ots = camGo.AddComponent<OverShoulderCamera>(); ots.cinematic = true;

        GameObject playerGo = null;
        var playerPrefab = Load<GameObject>(RigPlayerSetup.PlayerPrefabPath);
        if (playerPrefab != null)
        {
            RigAnimatorParameters.EnsureOnDefaultController();
            RigPlayerSetup.EnsureOnPrefab();
            playerGo = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab, root.transform);
            playerGo.name = "Player";
            playerGo.transform.position = spawn.transform.position + Vector3.up * 0.15f;
            playerGo.transform.rotation = spawn.transform.rotation;
            var combatant = playerGo.GetComponent<Combatant>();
            if (combatant != null) { combatant.isPlayer = true; combatant.displayName = "YOU"; }
            RigPlayerSetup.EnsureOnInstance(playerGo);
            var motor = playerGo.GetComponent<PlayerMotor>();
            if (motor != null) motor.cameraTransform = camGo.transform;
            ots.target = playerGo.transform;
            playerGo.SetActive(false);      // activated by ZoneStreamingManager once the first cells are resident
        }

        var vfxGo = new GameObject("BallisticVfxPool"); vfxGo.transform.SetParent(root.transform, false);
        var pool = vfxGo.AddComponent<BallisticVfxPool>();
        pool.vfxLibrary = Load<TestArenaVfxLibrary>("Assets/Resources/TestArenaVfxLibrary.asset");
        foreach (var rv in Object.FindObjectsByType<RigTraversalVfx>(FindObjectsInactive.Include)) rv.library = pool.vfxLibrary;

        var zm = new GameObject("Zone1Streaming"); zm.transform.SetParent(root.transform, false);
        var fog = zm.AddComponent<ZoneFogController>(); fog.layout = layout; fog.targetCamera = cam;
        var sm = zm.AddComponent<ZoneStreamingManager>();
        sm.layout = layout; sm.spawnPoint = spawn.transform; sm.deferredPlayer = playerGo;

        EditorSceneManager.MarkSceneDirty(scene);
        bool ok = EditorSceneManager.SaveScene(scene, WorldPath);
        return ok ? null : "SAVE FAILED " + WorldPath;
    }

    // ------------------------------------------------------------------ entry points
    [MenuItem("Tools/Nicholas/Zone 1/3 Build Scenes (MapData, Cells, WorldData)")]
    public static string BuildScenes()
    {
        string beginErr = Zone1Scenes.Begin();
        if (beginErr != null) return beginErr;
        try { return BuildScenesInner(); } finally { Zone1Scenes.End(); }
    }

    static string BuildScenesInner()
    {
        Zone1KitBuilder.EnsureFolder(CellsDir);
        var layout = EnsureLayout();
        var mats = Zone1KitBuilder.BuildMaterials();
        var log = new System.Text.StringBuilder();
        string err = BuildMapData(mats);
        if (err != null) return err;
        int bTotal = 0, pTotal = 0, partTotal = 0, wTotal = 0;
        for (int cy = 0; cy < 3; cy++)
            for (int cx = 0; cx < 3; cx++)
            {
                var st = BuildNearCell(cx, cy, mats);
                if (st == null) return "SAVE FAILED cell " + cx + "," + cy;
                bTotal += st.buildings; pTotal += st.props; partTotal += st.parts; wTotal += st.windowRows;
                log.AppendLine($"{Zone1Grid.CellName(cx, cy)}: buildings={st.buildings} windowRows={st.windowRows} props={st.props} breakableParts={st.parts} civilians={st.civilians}");
            }
        err = BuildWorldData(layout);
        if (err != null) return err;
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        string msg = $"Zone1 scenes: 9 Near cells, buildings={bTotal} windowRows={wTotal} props={pTotal} breakableParts={partTotal}\n{log}";
        Debug.Log("[Zone1] " + msg);
        return msg;
    }
}
