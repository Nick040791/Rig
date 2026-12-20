using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections.Generic;
using System.Linq;

/// Builds Assets/Scenes/TestArena.unity from the Blender-exported arena FBX
/// (ArtSource/Blender/build_test_arena.py -> Assets/Levels/TestArena/Models/TestArena.fbx).
///
/// Production features:
/// - Canonical URP Lit materials bound to 7 compact 512x512 seamless PBR texture sets
///   in Assets/Levels/TestArena/Textures/ (21 textures total: Diffuse + Normal + packed
///   MetSmoothAO, compressed with mipmaps, GPU instancing enabled on all materials).
/// - Indestructible critical structure (`STRUCT_*`, perimeter walls, floor slab, apron,
///   platforms, stairs, structural pillars): static MeshColliders + BallisticSurface
///   (isIndestructible=true), NO DestructiblePart.
/// - Destructible tactical props (`SM_*`): per-material BallisticSurface (light penetrable
///   vs thick impenetrable), DestructiblePart with material-tuned HP/mass, and support graph.
public static class TestArenaBuilder
{
    const string ModelPath = "Assets/Levels/TestArena/Models/TestArena.fbx";
    const string ScenePath = "Assets/Scenes/TestArena.unity";
    const string MatDir = "Assets/Levels/TestArena/Materials";
    const string TexDir = "Assets/Levels/TestArena/Textures";

    struct MatSpec
    {
        public string name;
        public Color color;
        public string texSet;
        public float metallic;
        public float smoothness;
        public float bumpScale;
        public float occlusionStrength;
        public bool transparent;
        public float emissionScale;
    }

    [MenuItem("Tools/Nicholas/Build Test Arena (Blender FBX)")]
    public static string Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        RigAnimatorParameters.EnsureOnDefaultController();   // Rig traversal Animator parameters (no new clips)
        RigPlayerSetup.EnsureOnPrefab();                      // RigLocomotion + RigTraversalVfx on the player prefab
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceUpdate);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null) return "MISSING MODEL " + ModelPath;

        // Clean up any stale fallback Lit.mat from earlier FBX imports
        string staleLit = MatDir + "/Lit.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(staleLit) != null)
            AssetDatabase.DeleteAsset(staleLit);

        var activeBefore = SceneManager.GetActiveScene();
        bool reopenTarget = activeBefore.path == ScenePath || string.IsNullOrEmpty(activeBefore.path);
        var old = activeBefore;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        var root = new GameObject("TEST_ARENA_ROOT");
        var level = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
        level.name = "TestArena";
        level.transform.localPosition = Vector3.zero;
        level.transform.localRotation = Quaternion.identity;
        level.transform.localScale = Vector3.one;

        // Align Blender +Y (north) -> Unity +Z (north) so SpawnPad_A is at South (z < 0)
        // and the Player naturally spawns facing +Z straight into the arena & test lanes.
        Vector3 rawPadA = PadCenter(level, "SpawnPad_A_Decal", new Vector3(0f, 0.05f, -14.8f));
        if (rawPadA.z > 0f)
        {
            level.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }

        EnsureFolder("Assets/Levels");
        EnsureFolder("Assets/Levels/TestArena");
        EnsureFolder(MatDir);
        EnsureFolder(TexDir);

        string geometry = ConfigureGeometry(level);

        // Spawn marker + standalone Player placed on the oriented South pad (z~-14.8 facing +Z)
        Vector3 playerPos = PadCenter(level, "SpawnPad_A_Decal", new Vector3(0f, 0.05f, -14.8f));
        Vector3 botPos = PadCenter(level, "SpawnPad_B_Decal", new Vector3(0f, 0.05f, 14.8f));
        var playerSpawn = Marker("PlayerSpawn", playerPos, botPos);
        playerSpawn.SetParent(root.transform, true);

        // Rig traversal course (vault row, wall-run / climb tower, glide + dash gap) east of the arena apron
        BuildRigTraversalCourse(root.transform);
        // Milestone 2: B / Circle strip + pickup props (APC Tow, Heli Rocket Pod, Tank Gatling, Heli Missile, AR_X, M249 pickups)
        RigM2Setup.EnsureProfileAsset();
        RigCombatPropsBuilder.Build(root.transform);

        // =====================================================================
        // LIGHTING, REFLECTION PROBES, LIGHT PROBES, ATMOSPHERE & URP VOLUME
        // =====================================================================
        // 1. Environment first (indoor skylit industrial bounce + subtle cool haze)
        var sky = AssetDatabase.LoadAssetAtPath<Material>("Assets/Skyboxes/SkyDay.mat");
        if (sky != null) RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.42f, 0.48f, 0.58f);
        RenderSettings.ambientEquatorColor = new Color(0.32f, 0.35f, 0.40f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.23f, 0.22f);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = 0.90f;

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0045f;
        RenderSettings.fogColor = new Color(0.22f, 0.26f, 0.32f);

        // 2. Single Directional Key Light streaming cleanly through the recessed ceiling skylights
        var lightsRoot = new GameObject("LightingRig");
        lightsRoot.transform.SetParent(root.transform, false);

        var keyGo = new GameObject("Key Light (Skylight Sun)");
        keyGo.transform.SetParent(lightsRoot.transform, false);
        var key = keyGo.AddComponent<Light>();
        key.type = LightType.Directional;
        key.useColorTemperature = true;
        key.colorTemperature = 5400f;
        key.color = Color.white;
        key.intensity = 3.85f;
        key.transform.rotation = Quaternion.Euler(56f, -32f, 0f);
        key.shadows = LightShadows.Soft;
        key.shadowStrength = 0.84f;
        key.shadowBias = 0.03f;
        key.shadowNormalBias = 0.35f;
        key.shadowNearPlane = 0.2f;
        RenderSettings.sun = key;

        // 3. Practical Overhead High-Bay Industrial Fixture Lights (aligned directly beneath emissive ceiling strips)
        var highBayStrips = level.GetComponentsInChildren<Renderer>(true)
            .Where(r => r != null && r.gameObject.name.StartsWith("STRUCT_CeilingLightStrip"))
            .OrderBy(r => r.gameObject.name)
            .ToList();
        int highBayCount = 0;
        for (int i = 0; i < highBayStrips.Count; i++)
        {
            var strip = highBayStrips[i];
            Vector3 c = strip.bounds.center;
            bool innerBay = Mathf.Abs(c.z) < 7.5f;

            var fixGo = new GameObject($"HighBayLight_{i + 1:02d}");
            fixGo.transform.SetParent(lightsRoot.transform, false);
            fixGo.transform.position = new Vector3(c.x, strip.bounds.min.y - 0.12f, c.z);
            fixGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            var spot = fixGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.useColorTemperature = true;
            spot.colorTemperature = innerBay ? 4800f : 5600f;
            spot.color = Color.white;
            spot.spotAngle = 128f;
            spot.innerSpotAngle = 58f;
            spot.range = 19.0f;
            spot.intensity = innerBay ? 135f : 105f;
            spot.shadows = LightShadows.None;
            highBayCount++;
        }

        // Soft indirect truss-graze bounce lights so upper steel roof trusses show crisp metallic highlights
        Vector3[] bounceCoords =
        {
            new Vector3(-9f, 6.4f, -9f), new Vector3( 9f, 6.4f, -9f),
            new Vector3(-9f, 6.4f,  9f), new Vector3( 9f, 6.4f,  9f)
        };
        for (int bi = 0; bi < bounceCoords.Length; bi++)
            AddAccentPointLight(lightsRoot.transform, $"CeilingBounce_{bi + 1:02d}", bounceCoords[bi], new Color(0.76f, 0.84f, 0.96f), 32f, 18f);

        // Subtle spawn-zone practical tactical rim accents (cool blue South, warm amber-red North)
        AddAccentPointLight(lightsRoot.transform, "SpawnAccent_Blue", playerPos + Vector3.up * 2.6f, new Color(0.32f, 0.62f, 1.0f), 14f, 10.5f);
        AddAccentPointLight(lightsRoot.transform, "SpawnAccent_Red",  botPos + Vector3.up * 2.6f,    new Color(1.0f, 0.36f, 0.24f), 14f, 10.5f);

        // 4. Box-Projected Reflection Probes (master hall + localized South/North lane parallax probes)
        var probesRoot = new GameObject("ProbesRig");
        probesRoot.transform.SetParent(root.transform, false);
        CreateBoxReflectionProbe(probesRoot.transform, "ReflectionProbe_MasterArena",
            new Vector3(0f, 4.3f, 0f), new Vector3(37.5f, 9.4f, 37.5f), resolution: 256, importance: 1, intensity: 1.15f);
        CreateBoxReflectionProbe(probesRoot.transform, "ReflectionProbe_SouthLane",
            new Vector3(0f, 3.0f, -10.0f), new Vector3(26.0f, 8.6f, 15.0f), resolution: 128, importance: 2, intensity: 1.10f);
        CreateBoxReflectionProbe(probesRoot.transform, "ReflectionProbe_NorthLane",
            new Vector3(0f, 3.0f,  10.0f), new Vector3(26.0f, 8.6f, 15.0f), resolution: 128, importance: 2, intensity: 1.10f);

        // 5. Light Probe Group spanning the arena volume (LegacyLightProbes active on PC_RPAsset)
        var lpgGo = new GameObject("LightProbeGroup_Arena");
        lpgGo.transform.SetParent(probesRoot.transform, false);
        var lpg = lpgGo.AddComponent<LightProbeGroup>();
        var lpPositions = new List<Vector3>();
        float[] xs = { -14f, -7f, 0f, 7f, 14f };
        float[] ys = { 0.65f, 2.25f, 4.6f };
        float[] zs = { -14f, -7f, 0f, 7f, 14f };
        foreach (float x in xs)
            foreach (float y in ys)
                foreach (float z in zs)
                    lpPositions.Add(new Vector3(x, y, z));
        lpg.probePositions = lpPositions.ToArray();

        // 6. Volumetric-style Skylight Shafts & GDurrell Floating Dust Motes (T_DustSmall + T_DustBig 5x5 sheet)
        var atmoGo = new GameObject("TestArenaAtmosphere");
        atmoGo.transform.SetParent(root.transform, false);
        var atmo = atmoGo.AddComponent<TestArenaAtmosphere>();
        atmo.keyLight = key;
        atmo.floatingDustSmallTex = LoadVfxTex("Assets/GDurrell/GDurell_FloatingDustFX/Textures/T_DustSmall.png", 128);
        atmo.floatingDustBigTex = LoadVfxTex("Assets/GDurrell/GDurell_FloatingDustFX/Textures/T_DustBig.png", 256);

        // 7. Dedicated URP Post-Processing VolumeProfile (with PSX Shader Kit URP override) + PC_Renderer PSX Feature
        EnsurePsxRendererFeatureRegistered();
        var profile = BuildArenaProfile();
        Volume globalVolume = null;
        if (profile != null)
        {
            var volumeGo = new GameObject("Global Volume");
            volumeGo.transform.SetParent(root.transform, false);
            globalVolume = volumeGo.AddComponent<Volume>();
            globalVolume.isGlobal = true;
            globalVolume.priority = 10f;
            globalVolume.sharedProfile = profile;
        }

        // PSXShaderManager + tunable TestArenaPsxController (drives URP PSX Lit & URP PSX PostProcess cleanly)
        var psxMgrGo = new GameObject("PSXShaderManager");
        psxMgrGo.transform.SetParent(root.transform, false);
        var psxMgr = psxMgrGo.AddComponent<PSXShaderKit.PSXShaderManager>();
        var psxSo = new SerializedObject(psxMgr);
        psxSo.FindProperty("_TextureWarpingFactor").floatValue = 0f;
        psxSo.FindProperty("_VertexGridResolution").floatValue = 0f;
        psxSo.FindProperty("_UseRetroVertexLighting").boolValue = false;
        psxSo.ApplyModifiedPropertiesWithoutUndo();
        psxMgr.UpdateValues();

        var psxCtrl = psxMgrGo.AddComponent<TestArenaPsxController>();
        psxCtrl.targetVolume = globalVolume;
        psxCtrl.ApplyPreset(TestArenaPsxController.PsxPreset.TacticalPsx);

        // Camera behind player spawn, facing +Z down the arena (HDR + Motion Vectors + SMAA High + Post Processing)
        Vector3 fwd = (botPos - playerPos); fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(root.transform, false);
        camGo.transform.position = playerPos - fwd * 2.0f + Vector3.up * 1.55f + right * 0.55f;
        camGo.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.02f;
        cam.farClipPlane = 150f;
        cam.allowHDR = true;
        cam.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
        urpCam.renderPostProcessing = true;
        urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        urpCam.antialiasingQuality = AntialiasingQuality.High;
        urpCam.volumeLayerMask = ~0;
        camGo.AddComponent<AudioListener>();
        var ots = camGo.AddComponent<OverShoulderCamera>();
        ots.cinematic = true;

        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        if (playerPrefab != null)
        {
            var playerGo = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            playerGo.name = "Player";
            playerGo.transform.position = playerPos + Vector3.up * 0.15f;
            playerGo.transform.rotation = playerSpawn.rotation;

            var combatant = playerGo.GetComponent<Combatant>();
            if (combatant != null)
            {
                combatant.isPlayer = true;
                combatant.displayName = "YOU";
            }

            RigPlayerSetup.EnsureOnInstance(playerGo);   // survives prefab regeneration

            var motor = playerGo.GetComponent<PlayerMotor>();
            if (motor != null) motor.cameraTransform = camGo.transform;
            ots.target = playerGo.transform;
            AddDuel(root.transform, level, playerGo, playerSpawn);
        }

        // 8. Asset Store Impact VFX (Vefects) & Shockwave VFX (Mirza + Vefects) Library + Scene Pool
        var vfxLib = BuildAssetStoreVfxLibrary();
        var vfxPoolGo = new GameObject("BallisticVfxPool");
        vfxPoolGo.transform.SetParent(root.transform, false);
        var vfxPool = vfxPoolGo.AddComponent<BallisticVfxPool>();
        vfxPool.vfxLibrary = vfxLib;
        foreach (var rigVfx in Object.FindObjectsByType<RigTraversalVfx>(FindObjectsInactive.Include))
            rigVfx.library = vfxLib;

        EditorSceneManager.MarkSceneDirty(scene);
        bool savedOk = EditorSceneManager.SaveScene(scene, ScenePath);
        if (!savedOk) return "SAVE FAILED for " + ScenePath + " (see Console)";

        if (!reopenTarget && old.IsValid() && !string.IsNullOrEmpty(old.path) && old.path != ScenePath)
        {
            EditorSceneManager.OpenScene(old.path, OpenSceneMode.Single);
        }

        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();

        return $"saved {ScenePath}: {geometry} highBayLights={highBayCount} lightProbes={lpPositions.Count} playerSpawn={playerPos}";
    }

    // Also used to extend a saved hall without rebuilding its lighting, VFX, course or player overrides.
    public static void AddDuel(Transform root, GameObject level, GameObject player, Transform playerSpawn)
    {
        if (root.Find("DuelYards")) return;
        var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Levels/TestArena/Models/DuelYards.fbx");
        var camo = AssetDatabase.LoadAssetAtPath<Material>("Assets/Characters/ExoOperator/UrbanCamo.mat");
        var playerPrefab = PrefabUtility.GetCorrespondingObjectFromSource(player);
        if (!model || !camo || !playerPrefab) throw new System.InvalidOperationException("Missing duel assets");

        foreach (Transform wall in level.GetComponentsInChildren<Transform>())
            if (wall.name == "STRUCT_PerimeterWest" || wall.name == "STRUCT_PerimeterEast" || wall.name.StartsWith("STRUCT_BreachWall_"))
            {
                wall.gameObject.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(wall.gameObject);
            }

        var yards = (GameObject)PrefabUtility.InstantiatePrefab(model, root);
        yards.transform.localRotation = level.transform.localRotation;
        ConfigureGeometry(yards, true);
        foreach (int side in new[] { -1, 1 })
        {
            AddAccentPointLight(root, "Underpass", new Vector3(side * 32, 2.28f, 0), new Color(.7f, .86f, 1), 10, 7);
            foreach (int end in new[] { -1, 1 })
                AddAccentPointLight(root, "Loading bay", new Vector3(side * 27.2f, 3.74f, end * 16), new Color(1, .79f, .53f), 12, 8);
        }

        var pad = PadCenter(level, "SpawnPad_B_Decal", new Vector3(0, .05f, 14.8f));
        var spawn = Marker("RivalSpawn", pad, playerSpawn.position);
        spawn.SetParent(root, true);
        var rival = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        rival.name = "Urban Camo Rival";
        rival.transform.SetPositionAndRotation(pad + Vector3.up * .15f, spawn.rotation);
        var body = rival.GetComponentInChildren<SkinnedMeshRenderer>(true);
        body.sharedMaterial = camo;
        var fighter = rival.GetComponent<Combatant>();
        fighter.isPlayer = false;
        fighter.displayName = "GHOST";
        var hub = rival.GetComponent<RigCombat>();
        hub.showHud = false;
        foreach (var obj in new Object[] { rival, rival.transform, body, fighter, hub })
            PrefabUtility.RecordPrefabInstancePropertyModifications(obj);

        var brain = rival.AddComponent<ArenaDuelist>();
        brain.target = player.GetComponent<Combatant>();
        brain.hall = level;
        brain.yards = yards;
        var match = root.gameObject.AddComponent<MatchManager>();
        match.duelMode = true;
        match.duelPlayerSpawn = playerSpawn;
        match.duelBotSpawn = spawn;
        match.arenaRival = brain;
        AddField(match);
    }

    public static void AddField(MatchManager match)
    {
        var brain = match.arenaRival;
        if (brain.field) return;
        var root = match.transform;
        var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Levels/TestArena/Models/FlightDecks.fbx");
        var field = (GameObject)PrefabUtility.InstantiatePrefab(model, root);
        field.transform.localRotation = brain.hall.transform.localRotation;
        PrefabUtility.RecordPrefabInstancePropertyModifications(field.transform);
        ConfigureGeometry(field, true);
        brain.field = field;
        EditorUtility.SetDirty(brain);
        foreach (var wall in brain.hall.GetComponentsInChildren<Transform>()
                     .Concat(brain.yards.GetComponentsInChildren<Transform>()))
        {
            if (wall.name != "STRUCT_PerimeterNorth" && wall.name != "STRUCT_PerimeterSouth" &&
                !wall.name.StartsWith("STRUCT_YardReturn")) continue;
            wall.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(wall.gameObject);
        }

        var supplies = new GameObject("Field supplies").transform;
        supplies.SetParent(root, false);
        var cam = Camera.main;
        if (cam)
        {
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 280);
            cam.transform.position += Vector3.back * 63.2f;
        }
        foreach (int side in new[] { -1, 1 })
        {
            var pad = side < 0 ? match.duelPlayerSpawn : match.duelBotSpawn;
            var actor = side < 0 ? brain.target.transform : brain.transform;
            pad.position = new Vector3(0, .05f, side * 78);
            actor.SetPositionAndRotation(pad.position + Vector3.up * .15f, pad.rotation);
            PrefabUtility.RecordPrefabInstancePropertyModifications(actor);
            AddAccentPointLight(root, "Field spawn", pad.position + Vector3.up * 3,
                side < 0 ? new Color(.34f, .64f, 1) : new Color(1, .36f, .24f), 15, 12);

            // Keep boosted jumps inside the play area, clear of the adjacent F9 course.
            var limit = new GameObject("Air boundary");
            limit.transform.SetParent(root, false);
            var eastWest = limit.AddComponent<BoxCollider>();
            eastWest.center = new Vector3(67.5f * side, 58, 0);
            eastWest.size = new Vector3(1, 92, 192);
            var northSouth = limit.AddComponent<BoxCollider>();
            northSouth.center = new Vector3(0, 58, 95.5f * side);
            northSouth.size = new Vector3(136, 92, 1);

            void Rack(string weapon, string label, float x, float height, float z)
            {
                AddRack(supplies, weapon, label, new Vector3(side * x, height, side * z));
            }
            Rack("AR_W", "AR-W rifle", 3, 0, 68);
            Rack("ShotGun_P", "Shotgun", -4, 0, 32);
            Rack("AR_X", "AR-X rifle", 21, 4, 49);
            Rack("ShotGun_P", "Shotgun", -21, 6, 49);
            Rack("AR_X", "AR-X rifle", 48, 8, 66);
            Rack("AR_W", "AR-W rifle", -48, 8, 66);
            Rack("Launcher_G", "Rocket launcher", 50, 12, 0);
            Rack("ShotGun_P", "Shotgun", 32, 3, 0);
            Rack("AR_X", "AR-X rifle", 0, .02f, 14.8f);
        }
    }

    static void AddRack(Transform parent, string weapon, string label, Vector3 position)
    {
        var rack = new GameObject(label).AddComponent<RigStripTarget>();
        rack.transform.SetParent(parent, false);
        rack.transform.position = position;
        rack.kind = RigStripTarget.TargetKind.Pickup;
        rack.arenaPickup = true;
        rack.pickupWeaponName = weapon;
        rack.displayName = label;
        rack.respawnSeconds = 20;
        rack.interactRange = 3;
        var visual = new GameObject("Available").transform;
        visual.SetParent(rack.transform, false);
        rack.weaponVisual = visual;
        void Plate(Transform owner, string material, Vector3 center, Vector3 size)
        {
            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(plate.GetComponent<Collider>());
            plate.name = material;
            plate.transform.SetParent(owner, false);
            plate.transform.localPosition = center;
            plate.transform.localScale = size;
            plate.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/" + material + ".mat");
        }
        Plate(rack.transform, "DarkMetal", Vector3.up * .04f, new Vector3(2.4f, .08f, 1.3f));
        foreach (int side in new[] { -1, 1 })
        {
            Plate(rack.transform, "HazardYellow", new Vector3(side * 1.08f, .09f, 0), new Vector3(.13f, .03f, 1.2f));
            Plate(visual, "CeilingLightEmissive", new Vector3(0, .09f, side * .52f), new Vector3(1.86f, .04f, .09f));
        }
        var spec = PlayerCombat.Loadout[PlayerCombat.FindLoadoutIndex(weapon)];
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/" + spec.model + ".prefab");
        var gun = (GameObject)PrefabUtility.InstantiatePrefab(prefab, visual);
        gun.transform.localRotation = Quaternion.Euler(0, 90, 0);
        var bounds = gun.GetComponentsInChildren<Renderer>().Select(r => r.bounds)
            .Aggregate((a, b) => { a.Encapsulate(b); return a; });
        gun.transform.position += position + Vector3.up * 1.05f - bounds.center;
        PrefabUtility.RecordPrefabInstancePropertyModifications(gun.transform);
        AddAccentPointLight(visual, "Supply light", position + Vector3.up * .5f, new Color(.4f, .9f, 1), 5, 3);
    }

    static string ConfigureGeometry(GameObject level, bool useExistingMaterials = false)
    {
        var matMap = new Dictionary<string, Material>();
        var parts = new List<DestructiblePart>();
        var staticBounds = new List<Bounds>();
        int colliders = 0, indestructibleCount = 0, penetrableCount = 0, impenetrableCount = 0;
        var srcRenderers = level.GetComponentsInChildren<Renderer>(true).ToList();

        foreach (var r in srcRenderers)
        {
            if (r == null || r.gameObject == null) continue;
            var srcGo = r.gameObject;
            string srcName = srcGo.name;
            var mf = srcGo.GetComponent<MeshFilter>();

            bool isDecal = srcName.Contains("_Decal") || srcName.StartsWith("Marking_") || srcName.StartsWith("SpawnPad_");
            bool isIndestructible = isDecal || srcName.StartsWith("STRUCT_") || !srcName.StartsWith("SM_");
            bool destructible = !isIndestructible && mf != null && mf.sharedMesh != null;

            string srcMatName = r.sharedMaterial != null ? r.sharedMaterial.name : "";
            var spec = useExistingMaterials && !destructible
                ? new MatSpec { name = srcMatName }
                : ResolveMaterialSpec(srcName, srcMatName);

            if (!matMap.TryGetValue(spec.name, out var urp))
            {
                string p = MatDir + "/" + spec.name + ".mat";
                urp = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (useExistingMaterials && !urp) throw new System.InvalidOperationException("Missing arena material " + p);
                if (urp == null)
                {
                    urp = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = spec.name };
                    AssetDatabase.CreateAsset(urp, p);
                }
                if (!useExistingMaterials)
                {
                    ConfigureMaterial(urp, spec, destructible);
                    EditorUtility.SetDirty(urp);
                }
                matMap[spec.name] = urp;
            }
            r.sharedMaterial = urp;
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);

            // Skylight & clerestory architectural glazing lets directional sunlight pass cleanly while
            // keeping full indestructible MeshCollider + BallisticSurface blocking for upward bullets.
            bool isArchitecturalGlass = isIndestructible && spec.transparent;
            if (isArchitecturalGlass)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            if (destructible)
            {
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }

            BallisticMaterialType bMat = ClassifyMaterial(srcName, spec.name, isIndestructible);
            float thickness = Mathf.Max(0.04f, Mathf.Min(r.bounds.size.x, Mathf.Min(r.bounds.size.y, r.bounds.size.z)));

            if (!destructible)
            {
                var stray = srcGo.GetComponent<DestructiblePart>();
                if (stray != null) Object.DestroyImmediate(stray);

                if (!isDecal && mf != null && mf.sharedMesh != null)
                {
                    if (srcGo.GetComponent<Collider>() == null)
                    {
                        var mc = srcGo.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                        mc.convex = false;
                        colliders++;
                    }
                    var surf = srcGo.GetComponent<BallisticSurface>() ?? srcGo.AddComponent<BallisticSurface>();
                    surf.materialType = bMat;
                    surf.isIndestructible = true;
                    surf.thicknessMeters = thickness;
                    indestructibleCount++;
                    impenetrableCount++;
                    staticBounds.Add(r.bounds);
                }
                srcGo.isStatic = true;
                continue;
            }

            srcGo.isStatic = false;
            var mc0 = srcGo.GetComponent<MeshCollider>();
            if (mc0 == null)
            {
                mc0 = srcGo.AddComponent<MeshCollider>();
                mc0.sharedMesh = mf.sharedMesh;
                mc0.convex = false;
                colliders++;
            }

            var bSurf = srcGo.GetComponent<BallisticSurface>() ?? srcGo.AddComponent<BallisticSurface>();
            bSurf.materialType = bMat;
            bSurf.isIndestructible = false;
            bSurf.thicknessMeters = thickness;
            if (bSurf.CanPenetrate) penetrableCount++; else impenetrableCount++;

            var part = srcGo.GetComponent<DestructiblePart>() ?? srcGo.AddComponent<DestructiblePart>();
            part.sourceName = srcName;
            part.maxHealth = ChunkHP(srcName, bMat);
            part.health = part.maxHealth;
            var bsz = r.bounds.size;
            float vol = bsz.x * bsz.y * bsz.z;
            part.mass = Mathf.Clamp(vol * MassDensity(bMat), 0.35f, 85f);
            parts.Add(part);
        }

        // --- Support + touching-neighbour graph from world bounds ---
        var infos = parts.Select(p => new ChunkInfo { part = p, bounds = p.GetComponent<Renderer>().bounds }).ToList();
        int supportEdges = 0, groundedFallback = 0, adjacencyEdges = 0;
        foreach (var info in infos)
        {
            var mine = info.bounds;
            bool grounded = mine.min.y <= 0.10f || staticBounds.Any(sb => SupportedBy(mine, sb));
            var supporters = new List<DestructiblePart>();
            foreach (var other in infos)
            {
                if (other.part == info.part) continue;
                if (SupportedBy(mine, other.bounds)) supporters.Add(other.part);
            }
            info.part.isGrounded = grounded;
            info.part.supporters = supporters.ToArray();
            supportEdges += supporters.Count;
        }

        var neighbors = infos.ToDictionary(i => i.part, i => new List<DestructiblePart>());
        for (int i = 0; i < infos.Count; i++)
        {
            for (int j = i + 1; j < infos.Count; j++)
            {
                if (!BoundsTouch(infos[i].bounds, infos[j].bounds, 0.028f)) continue;
                neighbors[infos[i].part].Add(infos[j].part);
                neighbors[infos[j].part].Add(infos[i].part);
                adjacencyEdges++;
            }
        }
        foreach (var info in infos) info.part.neighbors = neighbors[info.part].ToArray();

        var reachable = new HashSet<DestructiblePart>();
        var stack = new Stack<DestructiblePart>();
        foreach (var info in infos)
        {
            if (info.part.isGrounded && reachable.Add(info.part)) stack.Push(info.part);
        }
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            foreach (var n in neighbors[c]) if (reachable.Add(n)) stack.Push(n);
        }
        foreach (var info in infos)
        {
            if (!reachable.Contains(info.part)) { info.part.isGrounded = true; groundedFallback++; }
        }

        return $"renderers={srcRenderers.Count} indestructible={indestructibleCount} " +
               $"destructible={parts.Count} (penetrable={penetrableCount}, impenetrable={impenetrableCount}) " +
               $"colliders={colliders} materials={matMap.Count} " +
               $"supportEdges={supportEdges} adjacencyEdges={adjacencyEdges} " +
               $"groundedFallback={groundedFallback}";
    }

    class ChunkInfo { public DestructiblePart part; public Bounds bounds; }

    /// Deterministic object-to-material mapping so Blender textured materials never fall back
    /// to flat Unity "Lit" when FBX strips Blender MixRGB node graphs.
    static MatSpec ResolveMaterialSpec(string objName, string srcMatName)
    {
        // Preserved explicit untextured/accent/emissive FBX material names first
        if (srcMatName == "CeilingLightEmissive" || objName.StartsWith("STRUCT_CeilingLightStrip"))
            return new MatSpec { name = "CeilingLightEmissive", color = new Color(0.95f, 0.98f, 1.00f), smoothness = 0.85f, emissionScale = 6.5f };
        if (srcMatName == "SpawnBlue" || objName == "SpawnPad_A_Decal")
            return new MatSpec { name = "SpawnBlue", color = new Color(0.16f, 0.38f, 0.72f), smoothness = 0.35f, emissionScale = 0.45f };
        if (srcMatName == "SpawnRed" || objName == "SpawnPad_B_Decal")
            return new MatSpec { name = "SpawnRed", color = new Color(0.70f, 0.20f, 0.16f), smoothness = 0.35f, emissionScale = 0.45f };
        if (srcMatName == "AccentOrange" || objName.Contains("Border") || objName.StartsWith("Marking_ThickLane"))
            return new MatSpec { name = "AccentOrange", color = new Color(0.86f, 0.44f, 0.12f), smoothness = 0.34f };
        if (srcMatName == "HazardYellow" || objName.StartsWith("Marking_LightLane") || objName.StartsWith("SM_FuelDrumBand"))
            return new MatSpec { name = "HazardYellow", color = new Color(0.88f, 0.68f, 0.14f), smoothness = 0.42f };
        if (srcMatName == "MarkingWhite" || objName.StartsWith("Marking_CenterDash"))
            return new MatSpec { name = "MarkingWhite", color = new Color(0.86f, 0.86f, 0.83f), smoothness = 0.28f };
        if (srcMatName == "TemperedGlass" || objName.StartsWith("SM_GlassPanel") ||
            objName.StartsWith("STRUCT_CeilingSkylightGlass") || objName.StartsWith("STRUCT_CeilingClerestoryGlass"))
            return new MatSpec { name = "TemperedGlass", color = new Color(0.52f, 0.78f, 0.88f, 0.28f), metallic = 0.14f, smoothness = 0.96f, transparent = true };

        // Structural indestructible surfaces (high roughness/normal separation between matte concrete and specular structural steel)
        if (objName.StartsWith("STRUCT_GroundApron"))
            return new MatSpec { name = "AsphaltDark", color = new Color(0.22f, 0.23f, 0.26f), texSet = "Asphalt", smoothness = 0.36f, bumpScale = 1.25f, occlusionStrength = 0.88f };
        if (objName.StartsWith("STRUCT_ArenaSlab"))
            return new MatSpec { name = "ConcreteFloor", color = new Color(0.48f, 0.50f, 0.53f), texSet = "Concrete", smoothness = 0.56f, bumpScale = 1.05f, occlusionStrength = 0.82f };
        if (objName.StartsWith("STRUCT_CenterPlaza") || objName.StartsWith("STRUCT_PerimeterPilaster") ||
            objName.StartsWith("STRUCT_CornerBastion_") || objName.StartsWith("STRUCT_BreachColumn") ||
            objName.StartsWith("STRUCT_CenterPillar_") || objName.StartsWith("STRUCT_PlatformDeck") ||
            objName.StartsWith("STRUCT_CeilingDeck_"))
            return new MatSpec { name = "ConcreteDark", color = new Color(0.32f, 0.34f, 0.38f), texSet = "Concrete", smoothness = 0.46f, bumpScale = 1.22f, occlusionStrength = 0.86f };
        if (objName.StartsWith("STRUCT_CeilingDeckRib"))
            return new MatSpec { name = "CorrugatedMetal", color = new Color(0.46f, 0.50f, 0.56f), texSet = "Metal", metallic = 0.84f, smoothness = 0.78f, bumpScale = 1.10f, occlusionStrength = 0.80f };
        if (objName.StartsWith("STRUCT_PerimeterRail") || objName.StartsWith("STRUCT_CornerBastionCap") ||
            objName.StartsWith("STRUCT_BreachLintel") || objName.StartsWith("STRUCT_CenterPillarBase") ||
            objName.StartsWith("STRUCT_CenterPillarCap") || objName.StartsWith("STRUCT_CatwalkBeam") ||
            objName.StartsWith("STRUCT_CeilingTruss") || objName.StartsWith("STRUCT_CeilingGirder") ||
            objName.StartsWith("STRUCT_CeilingCornice") || objName.StartsWith("STRUCT_CeilingWallColumn") ||
            objName.StartsWith("STRUCT_CeilingCornerRiser") || objName.StartsWith("STRUCT_CeilingCenter") ||
            objName.StartsWith("STRUCT_CeilingSkylightCurb") || objName.StartsWith("STRUCT_CeilingSkylightMullion") ||
            objName.StartsWith("STRUCT_CeilingClerestory") || objName.StartsWith("STRUCT_CeilingFixture"))
            return new MatSpec { name = "DarkMetal", color = new Color(0.28f, 0.31f, 0.36f), texSet = "Metal", metallic = 0.88f, smoothness = 0.78f, bumpScale = 1.05f, occlusionStrength = 0.84f };
        if (objName.StartsWith("STRUCT_PlatformStairs"))
            return new MatSpec { name = "CoverConcrete", color = new Color(0.62f, 0.63f, 0.65f), texSet = "Concrete", smoothness = 0.42f, bumpScale = 1.22f, occlusionStrength = 0.85f };
        if (objName.StartsWith("STRUCT_"))
            return new MatSpec { name = "ConcreteWall", color = new Color(0.52f, 0.54f, 0.57f), texSet = "Concrete", smoothness = 0.40f, bumpScale = 1.20f, occlusionStrength = 0.86f };

        // Destructible tactical props
        if (objName.StartsWith("SM_Cinderblock"))
            return new MatSpec { name = "MasonryBlock", color = new Color(0.62f, 0.62f, 0.60f), texSet = "Masonry", smoothness = 0.36f, bumpScale = 1.38f, occlusionStrength = 0.90f };
        if (objName.StartsWith("SM_Jersey"))
            return new MatSpec { name = "CoverConcrete", color = new Color(0.64f, 0.65f, 0.66f), texSet = "Concrete", smoothness = 0.42f, bumpScale = 1.24f, occlusionStrength = 0.86f };
        if (objName.StartsWith("SM_Sandbag"))
            return new MatSpec { name = "SandbagOlive", color = new Color(0.58f, 0.53f, 0.39f), texSet = "Canvas", smoothness = 0.24f, bumpScale = 1.36f, occlusionStrength = 0.92f };
        if (objName.StartsWith("SM_DrywallPanel"))
            return new MatSpec { name = "DrywallPanel", color = new Color(0.82f, 0.81f, 0.77f), texSet = "Drywall", smoothness = 0.30f, bumpScale = 0.95f, occlusionStrength = 0.82f };
        if (objName.StartsWith("SM_SheetMetal"))
            return new MatSpec { name = "CorrugatedMetal", color = new Color(0.48f, 0.52f, 0.58f), texSet = "Metal", metallic = 0.84f, smoothness = 0.78f, bumpScale = 1.12f, occlusionStrength = 0.80f };
        if (objName.StartsWith("SM_FuelDrumCap") || objName.StartsWith("SM_OilDrumCap") ||
            objName.StartsWith("SM_GlassFrame") || objName.StartsWith("SM_DrywallTrack") ||
            objName.StartsWith("SM_PlywoodStand") || objName.StartsWith("SM_MetalStrut"))
            return new MatSpec { name = "DarkMetal", color = new Color(0.28f, 0.31f, 0.36f), texSet = "Metal", metallic = 0.88f, smoothness = 0.78f, bumpScale = 1.05f, occlusionStrength = 0.84f };
        if (objName.StartsWith("SM_FuelDrum"))
            return new MatSpec { name = "FuelDrumRed", color = new Color(0.76f, 0.16f, 0.13f), texSet = "Metal", metallic = 0.62f, smoothness = 0.84f, bumpScale = 0.96f, occlusionStrength = 0.78f };
        if (objName.StartsWith("SM_OilDrum"))
        {
            int idx = ExtractIndex(objName);
            bool rust = ((idx - 1) / 2) % 2 == 1;
            return rust
                ? new MatSpec { name = "BarrelRust", color = new Color(0.54f, 0.33f, 0.19f), texSet = "Metal", metallic = 0.38f, smoothness = 0.48f, bumpScale = 1.25f, occlusionStrength = 0.86f }
                : new MatSpec { name = "BarrelOlive", color = new Color(0.32f, 0.40f, 0.24f), texSet = "Metal", metallic = 0.56f, smoothness = 0.72f, bumpScale = 1.05f, occlusionStrength = 0.80f };
        }
        if (objName.StartsWith("SM_PlywoodCover") || objName.StartsWith("SM_WoodPallet"))
            return new MatSpec { name = "PlywoodLight", color = new Color(0.72f, 0.58f, 0.38f), texSet = "Wood", smoothness = 0.48f, bumpScale = 1.15f, occlusionStrength = 0.84f };
        if (objName.StartsWith("SM_WoodCrate"))
        {
            int idx = ExtractIndex(objName);
            return (idx % 2 == 0)
                ? new MatSpec { name = "CrateDark", color = new Color(0.42f, 0.31f, 0.19f), texSet = "Wood", smoothness = 0.46f, bumpScale = 1.20f, occlusionStrength = 0.86f }
                : new MatSpec { name = "CrateWood", color = new Color(0.62f, 0.47f, 0.28f), texSet = "Wood", smoothness = 0.50f, bumpScale = 1.16f, occlusionStrength = 0.84f };
        }

        return new MatSpec { name = "ConcreteWall", color = new Color(0.52f, 0.54f, 0.57f), texSet = "Concrete", smoothness = 0.40f, bumpScale = 1.20f, occlusionStrength = 0.86f };
    }

    static int ExtractIndex(string name)
    {
        int us = name.LastIndexOf('_');
        if (us >= 0 && int.TryParse(name.Substring(us + 1), out int n)) return n;
        return 0;
    }

    static BallisticMaterialType ClassifyMaterial(string objName, string matName, bool isIndestructible)
    {
        string n = (objName + " " + matName).ToLowerInvariant();
        if (isIndestructible)
        {
            if (n.Contains("asphalt") || n.Contains("apron")) return BallisticMaterialType.Asphalt;
            if (n.Contains("metal") || n.Contains("rail") || n.Contains("beam") || n.Contains("cap") ||
                n.Contains("lintel") || n.Contains("base") || n.Contains("truss") || n.Contains("girder") ||
                n.Contains("cornice") || n.Contains("riser") || n.Contains("curb") || n.Contains("mullion") ||
                n.Contains("fixture") || n.Contains("rib") || n.Contains("lightstrip"))
                return BallisticMaterialType.HeavySteel;
            return BallisticMaterialType.ReinforcedConcrete;
        }
        if (n.Contains("fueldrum")) return BallisticMaterialType.FuelDrum;
        if (n.Contains("glasspanel") || n.Contains("temperedglass")) return BallisticMaterialType.Glass;
        if (n.Contains("drywallpanel")) return BallisticMaterialType.Drywall;
        if (n.Contains("woodcrate") || n.Contains("woodpallet") || n.Contains("plywoodcover") || n.Contains("crate") || n.Contains("plywood"))
            return BallisticMaterialType.Wood;
        if (n.Contains("sheetmetal") || n.Contains("oildrum") || n.Contains("barrel") || n.Contains("metalstrut") || n.Contains("glassframe") || n.Contains("drywalltrack") || n.Contains("plywoodstand"))
            return BallisticMaterialType.ThinMetal;
        if (n.Contains("sandbag")) return BallisticMaterialType.Sandbag;
        if (n.Contains("cinderblock") || n.Contains("masonry")) return BallisticMaterialType.Masonry;
        if (n.Contains("jersey")) return BallisticMaterialType.Concrete;
        return BallisticMaterialType.Concrete;
    }

    static float ChunkHP(string name, BallisticMaterialType mat)
    {
        switch (mat)
        {
            case BallisticMaterialType.Glass:      return 20f;
            case BallisticMaterialType.FuelDrum:   return 36f;
            case BallisticMaterialType.Drywall:    return 42f;
            case BallisticMaterialType.Wood:
                if (name.Contains("Plywood"))      return 45f;
                if (name.Contains("Pallet"))       return 52f;
                return 60f;
            case BallisticMaterialType.ThinMetal:
                if (name.Contains("OilDrum"))      return 48f;
                if (name.Contains("SheetMetal"))   return 76f;
                return 96f;
            case BallisticMaterialType.Sandbag:    return 86f;
            case BallisticMaterialType.Masonry:    return 135f;
            case BallisticMaterialType.Concrete:   return 165f;
            default:                               return 150f;
        }
    }

    static float MassDensity(BallisticMaterialType mat)
    {
        switch (mat)
        {
            case BallisticMaterialType.Glass:      return 40f;
            case BallisticMaterialType.Drywall:    return 50f;
            case BallisticMaterialType.Wood:       return 65f;
            case BallisticMaterialType.ThinMetal:  return 115f;
            case BallisticMaterialType.FuelDrum:   return 105f;
            case BallisticMaterialType.Sandbag:    return 150f;
            case BallisticMaterialType.Masonry:    return 185f;
            default:                               return 210f;
        }
    }

    static void ConfigureMaterial(Material urp, MatSpec spec, bool destructible)
    {
        Shader psxLitShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/VFX/TestArena/Shaders/URP_PSXLit.shader")
                              ?? Shader.Find("TestArena/URP PSX Lit");
        Shader stdLitShader = Shader.Find("Universal Render Pipeline/Lit");
        urp.shader = (!spec.transparent && psxLitShader != null && psxLitShader.isSupported) ? psxLitShader : stdLitShader;
        urp.enableInstancing = true;
        urp.SetShaderPassEnabled("MotionVectors", true);
        urp.SetFloat("_EnvironmentReflections", 1f);
        urp.SetFloat("_SpecularHighlights", 1f);

        if (spec.transparent)
        {
            urp.SetFloat("_Surface", 1f);
            urp.SetFloat("_Blend", 0f);
            urp.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            urp.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            urp.SetInt("_ZWrite", 0);
            urp.SetInt("_Cull", (int)CullMode.Off);
            urp.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            urp.renderQueue = (int)RenderQueue.Transparent;
            urp.SetColor("_BaseColor", spec.color);
            urp.SetFloat("_Metallic", spec.metallic);
            urp.SetFloat("_Smoothness", spec.smoothness);
            urp.SetTexture("_BaseMap", null);
            urp.SetTexture("_BumpMap", null);
            urp.SetTexture("_MetallicGlossMap", null);
            urp.SetTexture("_OcclusionMap", null);
            return;
        }

        urp.SetFloat("_Surface", 0f);
        urp.SetInt("_SrcBlend", (int)BlendMode.One);
        urp.SetInt("_DstBlend", (int)BlendMode.Zero);
        urp.SetInt("_ZWrite", 1);
        urp.SetInt("_Cull", destructible ? (int)CullMode.Off : (int)CullMode.Back);
        urp.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        urp.renderQueue = -1;
        urp.SetColor("_BaseColor", new Color(spec.color.r, spec.color.g, spec.color.b, 1f));

        if (spec.emissionScale > 0f)
        {
            urp.EnableKeyword("_EMISSION");
            urp.SetColor("_EmissionColor", spec.color * spec.emissionScale);
            urp.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            urp.DisableKeyword("_EMISSION");
            urp.SetColor("_EmissionColor", Color.black);
            urp.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }

        if (string.IsNullOrEmpty(spec.texSet))
        {
            urp.SetTexture("_BaseMap", null);
            urp.SetTexture("_BumpMap", null);
            urp.SetTexture("_MetallicGlossMap", null);
            urp.SetTexture("_OcclusionMap", null);
            urp.DisableKeyword("_NORMALMAP");
            urp.DisableKeyword("_METALLICSPECGLOSSMAP");
            urp.SetFloat("_Metallic", spec.metallic);
            urp.SetFloat("_Smoothness", spec.smoothness);
            return;
        }

        var diff = LoadTex($"{TexDir}/{spec.texSet}_Diffuse.png", TextureImporterType.Default, srgb: true);
        var norm = LoadTex($"{TexDir}/{spec.texSet}_Normal.png", TextureImporterType.NormalMap, srgb: false);
        var mask = LoadTex($"{TexDir}/{spec.texSet}_MetSmoothAO.png", TextureImporterType.Default, srgb: false);

        if (diff != null)
        {
            urp.SetTexture("_BaseMap", diff);
            urp.SetTextureScale("_BaseMap", Vector2.one);
        }
        if (norm != null)
        {
            urp.SetTexture("_BumpMap", norm);
            urp.SetFloat("_BumpScale", spec.bumpScale > 0.01f ? spec.bumpScale : 1.05f);
            urp.SetTextureScale("_BumpMap", Vector2.one);
            urp.EnableKeyword("_NORMALMAP");
        }
        if (mask != null)
        {
            urp.SetTexture("_MetallicGlossMap", mask);
            urp.SetTextureScale("_MetallicGlossMap", Vector2.one);
            urp.EnableKeyword("_METALLICSPECGLOSSMAP");
            urp.SetFloat("_Smoothness", spec.smoothness > 0.01f ? spec.smoothness : 0.65f);
            urp.SetFloat("_Metallic", spec.metallic);

            urp.SetTexture("_OcclusionMap", mask);
            urp.SetFloat("_OcclusionStrength", spec.occlusionStrength > 0.01f ? spec.occlusionStrength : 0.82f);
        }
        else
        {
            urp.SetFloat("_Metallic", spec.metallic);
            urp.SetFloat("_Smoothness", spec.smoothness);
        }
    }

    static Texture2D LoadTex(string path, TextureImporterType type, bool srgb)
    {
        if (!System.IO.File.Exists(path)) return null;
        var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (t == null)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            bool dirty = false;
            if (imp.textureType != type) { imp.textureType = type; dirty = true; }
            if (imp.wrapMode != TextureWrapMode.Repeat) { imp.wrapMode = TextureWrapMode.Repeat; dirty = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
            if (imp.maxTextureSize != 512) { imp.maxTextureSize = 512; dirty = true; }
            if (imp.textureCompression != TextureImporterCompression.Compressed)
            {
                imp.textureCompression = TextureImporterCompression.Compressed;
                dirty = true;
            }
            if (type == TextureImporterType.Default && imp.sRGBTexture != srgb)
            {
                imp.sRGBTexture = srgb;
                dirty = true;
            }
            if (!srgb && type == TextureImporterType.Default && imp.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                imp.alphaSource = TextureImporterAlphaSource.FromInput;
                dirty = true;
            }
            if (dirty)
            {
                imp.SaveAndReimport();
                t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
        }
        return t;
    }

    static float OverlapXZ(Bounds a, Bounds b)
    {
        float dx = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
        float dz = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
        return (dx > 0f && dz > 0f) ? dx * dz : 0f;
    }

    static bool SupportedBy(Bounds mine, Bounds other)
    {
        return other.max.y > mine.min.y - 0.15f && other.min.y < mine.min.y - 0.02f && OverlapXZ(mine, other) > 0.02f;
    }

    static bool BoundsTouch(Bounds a, Bounds b, float margin)
    {
        return a.min.x - margin <= b.max.x && b.min.x - margin <= a.max.x
            && a.min.y - margin <= b.max.y && b.min.y - margin <= a.max.y
            && a.min.z - margin <= b.max.z && b.min.z - margin <= a.max.z;
    }

    static void AddAccentPointLight(Transform parent, string name, Vector3 pos, Color col, float intensity, float range)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = col;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
    }

    static void CreateBoxReflectionProbe(Transform parent, string name, Vector3 pos, Vector3 size, int resolution, int importance, float intensity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var rp = go.AddComponent<ReflectionProbe>();
        rp.mode = ReflectionProbeMode.Realtime;
        rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
        rp.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        rp.boxProjection = true;
        rp.size = size;
        rp.center = Vector3.zero;
        rp.resolution = resolution;
        rp.hdr = true;
        rp.importance = importance;
        rp.intensity = intensity;
        rp.blendDistance = 2.0f;
        rp.nearClipPlane = 0.25f;
        rp.farClipPlane = 80f;
    }

    static VolumeProfile BuildArenaProfile()
    {
        const string path = "Assets/Levels/TestArena/TestArenaProfile.asset";
        if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(path) != null)
            AssetDatabase.DeleteAsset(path);

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "TestArenaProfile";
        AssetDatabase.CreateAsset(profile, path);

        T AddPersisted<T>() where T : VolumeComponent
        {
            var comp = profile.Add<T>(true);
            comp.active = true;
            comp.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(comp, profile);
            return comp;
        }

        // 1. ACES Filmic Tonemapping (prevents clipped highlights under HDR lighting & Bloom)
        var tm = AddPersisted<Tonemapping>();
        tm.mode.Override(TonemappingMode.ACES);

        // 2. Calibrated tactical Color Adjustments (balanced exposure, punchy readable contrast, zero crushed blacks)
        var ca = AddPersisted<ColorAdjustments>();
        ca.postExposure.Override(0.42f);
        ca.contrast.Override(15f);
        ca.saturation.Override(6f);
        ca.colorFilter.Override(new Color(0.99f, 0.99f, 1.00f));

        // 3. Subtle cool-industrial White Balance
        var wb = AddPersisted<WhiteBalance>();
        wb.temperature.Override(-3f);
        wb.tint.Override(1f);

        // 4. Clean HDR Bloom (emissive ceiling strips, muzzle flashes, explosions, sparks & specular glints)
        var bloom = AddPersisted<Bloom>();
        bloom.threshold.Override(1.00f);
        bloom.intensity.Override(0.42f);
        bloom.scatter.Override(0.70f);
        bloom.clamp.Override(65472f);
        bloom.highQualityFiltering.Override(true);

        // 5. Cinematic Camera + Per-Object Motion Blur (cleanly tuned so aiming stays crisp)
        var mb = AddPersisted<MotionBlur>();
        mb.mode.Override(MotionBlurMode.CameraAndObjects);
        mb.quality.Override(MotionBlurQuality.High);
        mb.intensity.Override(0.32f);
        mb.clamp.Override(0.040f);

        // 6. Subtle Vignette framing
        var vig = AddPersisted<Vignette>();
        vig.intensity.Override(0.22f);
        vig.smoothness.Override(0.48f);
        vig.color.Override(new Color(0.04f, 0.05f, 0.07f));
        vig.rounded.Override(false);

        // 7. Subtle Film Grain
        var grain = AddPersisted<FilmGrain>();
        grain.type.Override(FilmGrainLookup.Medium1);
        grain.intensity.Override(0.10f);
        grain.response.Override(0.80f);

        // 8. Restrained optical Chromatic Aberration (dynamically boosted on explosion/damage)
        var chroma = AddPersisted<ChromaticAberration>();
        chroma.intensity.Override(0.04f);

        // 9. Clean Shadows / Midtones / Highlights grade
        var smh = AddPersisted<ShadowsMidtonesHighlights>();
        smh.shadows.Override(new Vector4(0.96f, 0.98f, 1.03f, -0.02f));
        smh.midtones.Override(new Vector4(1.00f, 1.00f, 1.00f, 0.00f));
        smh.highlights.Override(new Vector4(1.02f, 1.00f, 0.96f, 0.01f));

        // 10. PSX Shader Kit (URP Render Graph) — resolution-independent virtual PSX pixel grid (~456p),
        // locked 4x4 PS1 Bayer dithering, 15-bit color quantization & CRT scanlines (unmistakable at 900p/1080p/1440p/4K;
        // F8 cycles Tactical PSX -> Classic PS1 -> Off via TestArenaPsxController)
        var psx = AddPersisted<PSXPostProcessVolume>();
        psx.intensity.Override(0.88f);
        psx.colorDepth.Override(32f);
        psx.ditherDepth.Override(20f);
        psx.ditherScale.Override(1.00f);
        psx.pixelation.Override(0.55f);
        psx.scanlineStrength.Override(0.11f);

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    static void EnsurePsxRendererFeatureRegistered()
    {
        const string rendererPath = "Assets/SourceFiles/Settings/PC_Renderer.asset";
        var rd = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
        if (rd == null) return;

        var psxShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/VFX/TestArena/Shaders/URP_PSXPostProcess.shader")
                        ?? Shader.Find("TestArena/URP PSX PostProcess");

        PSXUrpRendererFeature existing = null;
        foreach (var feat in rd.rendererFeatures)
        {
            if (feat is PSXUrpRendererFeature pf)
            {
                existing = pf;
                break;
            }
        }

        if (existing == null)
        {
            existing = ScriptableObject.CreateInstance<PSXUrpRendererFeature>();
            existing.name = "PSXUrpRendererFeature";
            AssetDatabase.AddObjectToAsset(existing, rd);

            var rdSo = new SerializedObject(rd);
            var listProp = rdSo.FindProperty("m_RendererFeatures");
            int idx = listProp.arraySize;
            listProp.InsertArrayElementAtIndex(idx);
            listProp.GetArrayElementAtIndex(idx).objectReferenceValue = existing;
            var mapProp = rdSo.FindProperty("m_RendererFeatureMap");
            if (mapProp != null && mapProp.isArray)
            {
                mapProp.InsertArrayElementAtIndex(idx);
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(existing, out _, out long localId))
                    mapProp.GetArrayElementAtIndex(idx).longValue = localId;
            }
            rdSo.ApplyModifiedPropertiesWithoutUndo();
        }

        existing.SetActive(true);
        if (psxShader != null)
        {
            var fSo = new SerializedObject(existing);
            var shProp = fSo.FindProperty("psxPostProcessShader");
            if (shProp != null) shProp.objectReferenceValue = psxShader;
            fSo.ApplyModifiedPropertiesWithoutUndo();
        }

        EditorUtility.SetDirty(existing);
        EditorUtility.SetDirty(rd);
        AssetDatabase.SaveAssets();
    }

    static Texture2D LoadVfxTex(string path, int maxSize)
    {
        if (!System.IO.File.Exists(path)) return null;
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            bool dirty = false;
            if (imp.maxTextureSize != maxSize) { imp.maxTextureSize = maxSize; dirty = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
            if (imp.textureCompression != TextureImporterCompression.Compressed)
            {
                imp.textureCompression = TextureImporterCompression.Compressed;
                dirty = true;
            }
            var standalone = imp.GetPlatformTextureSettings("Standalone");
            if (standalone.overridden && (standalone.maxTextureSize != maxSize || standalone.textureCompression != TextureImporterCompression.Compressed))
            {
                standalone.maxTextureSize = maxSize;
                standalone.textureCompression = TextureImporterCompression.Compressed;
                imp.SetPlatformTextureSettings(standalone);
                dirty = true;
            }
            if (dirty) imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // =========================================================================
    // ASSET STORE VFX INTEGRATION (VEFECTS EASY IMPACT FRAMES + MIRZA SHOCKWAVES)
    // =========================================================================
    const string VfxRootDir = "Assets/VFX/TestArena";
    const string VfxMatDir = "Assets/VFX/TestArena/Materials";
    const string VfxImpactDir = "Assets/VFX/TestArena/Impacts";
    const string VfxShockDir = "Assets/VFX/TestArena/Shockwaves";
    const string VfxExplosionDir = "Assets/VFX/TestArena/Explosions";
    const string VfxLibraryAssetPath = "Assets/Resources/TestArenaVfxLibrary.asset";

    [MenuItem("Tools/Nicholas/Build TestArena Asset Store VFX Library")]
    public static TestArenaVfxLibrary BuildAssetStoreVfxLibrary()
    {
        EnsureFolder("Assets/VFX");
        EnsureFolder(VfxRootDir);
        EnsureFolder(VfxMatDir);
        EnsureFolder(VfxImpactDir);
        EnsureFolder(VfxShockDir);
        EnsureFolder(VfxExplosionDir);
        EnsureFolder("Assets/Resources");

        // Ensure active URP pipeline asset has Opaque Texture & Depth Texture enabled for refraction/distortion shaders
        EnsureUrpDistortionTexturesEnabled();

        // Source Asset Store templates
        var vefectsMaster = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Vefects/Easy Impact Frames/Demo/Resources/Prefabs/_ VFX.prefab");
        var vefectsEyeCandy = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Particles/VFX_Extra_Eye_Candy_01.prefab");

        var mirza1 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mirza/Distortion Shockwaves VFX/Prefabs/Particle Shockwave 1.prefab");
        var mirza2 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mirza/Distortion Shockwaves VFX/Prefabs/Particle Shockwave 2.prefab");
        var mirza3 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mirza/Distortion Shockwaves VFX/Prefabs/Particle Shockwave 3.prefab");

        // Compact Asset Store textures (256x256 BC7 = 171KB each, LUTs = 6KB each — zero 8-10MB texture bloat!)
        var texFlare = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Textures/T_VFX_Flare_01.tga");
        var texLensFlare = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Vefects/Easy Impact Frames/VFX/Impact Frames/Textures/T_VFX_Lens_Flare_01.tga");
        var texPerlin = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Vefects/Easy Impact Frames/VFX/Impact Frames/Textures/T_VFX_Perlin_01.tga");
        var texZapOpti = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Textures/T_VFX_Zap_Lightning_01_H_Opti.tga");
        var lutWarm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Textures/T_VFX_Zap_LUT_01.tga");

        // Source Vefects URP materials to clone & tune cleanly for TestArena HDR/ACES Bloom
        var srcFlareAdd = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Materials/M_VFX_Flare_01_Add.mat");
        var srcScorch = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Materials/M_VFX_Scorch_01.mat");
        var srcZapAdd = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Materials/M_VFX_Zap_Lightning_01_LUT_Add.mat");
        var srcShockwave = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Materials/M_VFX_Shockwave_01.mat");
        var srcShockDist = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Easy Impact Frames/VFX/Extra/Materials/M_VFX_Shockwave_Distortion_01.mat");

        // --- Adapted URP Vefects Materials (HDR bloom calibrated, monochrome alpha textures so particle tints stay 100% true) ---
        var matFlareConcrete = CloneVefectsExtraMat("M_TA_Vefects_Flare_Concrete", srcFlareAdd, texFlare, additive: true, emissive: 2.4f);
        var matChipConcrete = CloneVefectsExtraMat("M_TA_Vefects_Chip_Concrete", srcFlareAdd, texFlare, additive: true, emissive: 2.0f);
        var matDustConcrete = CloneVefectsExtraMat("M_TA_Vefects_Dust_Concrete", srcScorch, texPerlin, additive: false, emissive: 0f);

        var matFlareMetal = CloneVefectsExtraMat("M_TA_Vefects_Flare_Metal", srcFlareAdd, texFlare, additive: true, emissive: 3.4f);
        var matGlintMetal = CloneVefectsExtraMat("M_TA_Vefects_LensGlint_Metal", srcFlareAdd, texLensFlare, additive: true, emissive: 2.9f);
        var matSparkMetal = CloneVefectsExtraMat("M_TA_Vefects_Spark_Metal", srcFlareAdd, texFlare, additive: true, emissive: 3.6f);
        var matZapMetal = CloneVefectsZapMat("M_TA_Vefects_Zap_Metal", srcZapAdd, texZapOpti, lutWarm, additive: true, emissive: 2.8f);

        var matFlareWood = CloneVefectsExtraMat("M_TA_Vefects_Flare_Wood", srcFlareAdd, texFlare, additive: true, emissive: 1.5f);
        var matSplinterWood = CloneVefectsExtraMat("M_TA_Vefects_Splinter_Wood", srcScorch, texFlare, additive: false, emissive: 0f);
        var matDustWood = CloneVefectsExtraMat("M_TA_Vefects_Dust_Wood", srcScorch, texPerlin, additive: false, emissive: 0f);

        var matGlintGlass = CloneVefectsExtraMat("M_TA_Vefects_LensGlint_Glass", srcFlareAdd, texLensFlare, additive: true, emissive: 3.2f);
        var matShardGlass = CloneVefectsExtraMat("M_TA_Vefects_Shard_Glass", srcFlareAdd, texFlare, additive: true, emissive: 2.8f);

        var matFlareDrywall = CloneVefectsExtraMat("M_TA_Vefects_Flare_Drywall", srcFlareAdd, texFlare, additive: true, emissive: 1.2f);
        var matDustDrywall = CloneVefectsExtraMat("M_TA_Vefects_Dust_Drywall", srcScorch, texPerlin, additive: false, emissive: 0f);

        var matDustSandbag = CloneVefectsExtraMat("M_TA_Vefects_Dust_Sandbag", srcScorch, texPerlin, additive: false, emissive: 0f);
        var matGrainSandbag = CloneVefectsExtraMat("M_TA_Vefects_Grain_Sandbag", srcScorch, texFlare, additive: false, emissive: 0f);

        var matFlareCombat = CloneVefectsExtraMat("M_TA_Vefects_Flare_Combatant", srcFlareAdd, texFlare, additive: true, emissive: 2.5f);
        var matStreakCombat = CloneVefectsExtraMat("M_TA_Vefects_Streak_Combatant", srcScorch, texFlare, additive: false, emissive: 0.4f);

        var matFlareBlast = CloneVefectsExtraMat("M_TA_Vefects_Flare_Blast", srcFlareAdd, texFlare, additive: true, emissive: 3.6f);
        var matShockBlast = CloneVefectsShockwaveMat("M_TA_Vefects_Shockwave_Blast", srcShockwave, opacityMult: 1.15f);
        var matShockCover = CloneVefectsShockwaveMat("M_TA_Vefects_Shockwave_Cover", srcShockwave, opacityMult: 0.78f);

        // Source child ParticleSystem templates from Vefects prefabs (preserves vertex streams + customData curves)
        var tplFlare = FindChildTemplate(vefectsEyeCandy, "Flare");
        var tplZap = FindChildTemplate(vefectsEyeCandy, "Zap LUT");
        var tplDust = FindChildTemplate(vefectsEyeCandy, "Scorch");
        var tplShockMesh = FindChildTemplate(vefectsMaster, "Shockwave");
        var tplShockDist = FindChildTemplate(vefectsMaster, "Shockwave Distortion");

        // --- Build 7 Surface-Specific Asset Store Impact VFX Prefabs (Tactical Realistic) ---
        var pConcrete = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Concrete.prefab", "VFX_Impact_Concrete",
            tplFlare, matFlareConcrete, new Color(1.0f, 0.88f, 0.65f, 0.95f), 0.28f, 0.44f, 0.09f,
            tplFlare, matChipConcrete, new Color(1.0f, 0.86f, 0.60f, 0.95f), 8, 13, 2.8f, 6.2f, 0.035f, 0.075f, 0.14f, 0.28f, 38f,
            tplDust, matDustConcrete, new Color(0.76f, 0.75f, 0.72f, 0.68f), 7, 11, 0.8f, 2.3f, 0.22f, 0.46f, 0.45f, 0.90f, 48f);

        var pMetal = BuildMetalImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Metal.prefab", "VFX_Impact_Metal",
            tplFlare, matFlareMetal, matGlintMetal, matSparkMetal,
            tplZap, matZapMetal);

        var pWood = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Wood.prefab", "VFX_Impact_Wood",
            tplFlare, matFlareWood, new Color(0.95f, 0.76f, 0.46f, 0.82f), 0.18f, 0.28f, 0.07f,
            tplFlare, matSplinterWood, new Color(0.68f, 0.48f, 0.26f, 0.95f), 11, 16, 2.4f, 5.8f, 0.04f, 0.085f, 0.18f, 0.36f, 36f,
            tplDust, matDustWood, new Color(0.78f, 0.64f, 0.44f, 0.60f), 8, 12, 0.7f, 2.1f, 0.20f, 0.40f, 0.45f, 0.88f, 46f);

        var pGlass = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Glass.prefab", "VFX_Impact_Glass",
            tplFlare, matGlintGlass, new Color(0.74f, 0.95f, 1.0f, 1.0f), 0.46f, 0.72f, 0.12f,
            tplFlare, matShardGlass, new Color(0.72f, 0.94f, 1.0f, 0.98f), 12, 18, 2.6f, 6.4f, 0.04f, 0.09f, 0.16f, 0.34f, 42f,
            tplDust, matDustDrywall, new Color(0.84f, 0.95f, 1.0f, 0.36f), 5, 7, 0.6f, 1.6f, 0.16f, 0.30f, 0.35f, 0.65f, 44f);

        var pDrywall = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Drywall.prefab", "VFX_Impact_Drywall",
            tplFlare, matFlareDrywall, new Color(0.96f, 0.95f, 0.92f, 0.78f), 0.16f, 0.24f, 0.07f,
            null, null, Color.white, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            tplDust, matDustDrywall, new Color(0.95f, 0.94f, 0.91f, 0.74f), 10, 14, 0.7f, 2.5f, 0.24f, 0.48f, 0.55f, 1.05f, 52f);

        var pSandbag = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Sandbag.prefab", "VFX_Impact_Sandbag",
            null, null, Color.white, 0, 0, 0,
            tplFlare, matGrainSandbag, new Color(0.74f, 0.64f, 0.44f, 0.92f), 9, 13, 1.6f, 3.8f, 0.035f, 0.075f, 0.20f, 0.38f, 44f,
            tplDust, matDustSandbag, new Color(0.78f, 0.70f, 0.52f, 0.68f), 10, 14, 0.7f, 2.3f, 0.24f, 0.48f, 0.55f, 1.08f, 54f);

        var pCombatant = BuildImpactPrefab(
            VfxImpactDir + "/VFX_Impact_Combatant.prefab", "VFX_Impact_Combatant",
            tplFlare, matFlareCombat, new Color(1.0f, 0.35f, 0.22f, 0.95f), 0.20f, 0.32f, 0.08f,
            tplFlare, matStreakCombat, new Color(0.75f, 0.08f, 0.06f, 0.95f), 9, 14, 2.2f, 5.2f, 0.035f, 0.075f, 0.14f, 0.28f, 36f,
            null, null, Color.white, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        // --- Build 2 Flat Ground-Hugging Vefects 3D Shockwave Prefabs (Fuel Blast + Heavy Cover Impulse) ---
        var pShockFuelBlast = BuildVefectsFuelBlastShockwavePrefab(
            VfxShockDir + "/VFX_Shockwave_FuelBlast.prefab",
            tplShockMesh, matShockBlast,
            tplShockDist, srcShockDist,
            tplFlare, matFlareBlast);

        var pShockHeavyCover = BuildVefectsHeavyCoverShockwavePrefab(
            VfxShockDir + "/VFX_Shockwave_HeavyCover.prefab",
            tplShockMesh, matShockCover);

        // --- Build 2 URP HQ Explosions Pack Prefabs (1024x1024 compressed DXT5 flipbooks, ~1.33MB GPU / ~2.67MB profiler each!) ---
        var hqExpShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/VFX/TestArena/Shaders/URP_HQExplosionFlipbook.shader")
                          ?? Shader.Find("TestArena/URP HQ Explosion Flipbook");
        var texHqExp03 = LoadVfxTex("Assets/HQ Explosions Pack FREE/Textures/Explosion03_Tex.png", 1024);
        var texHqExp04 = LoadVfxTex("Assets/HQ Explosions Pack FREE/Textures/Explosion04_Tex.png", 1024);
        var matHqExp01 = BuildHqExplosionMat("M_TA_HQExplosion_01", hqExpShader, texHqExp03, emissionBoost: 2.0f, startFrameOffset: 0.08f);
        var matHqExp02 = BuildHqExplosionMat("M_TA_HQExplosion_02", hqExpShader, texHqExp04, emissionBoost: 2.1f, startFrameOffset: 0.08f);
        var tplHqExp03 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/HQ Explosions Pack FREE/Prefabs/Explosion03.prefab");
        var tplHqExp04 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/HQ Explosions Pack FREE/Prefabs/Explosion04.prefab");
        var pHqExp01 = BuildHqExplosionPrefab(VfxExplosionDir + "/VFX_HQExplosion_01.prefab", "VFX_HQExplosion_01", tplHqExp03, matHqExp01, 5.4f, 6.4f);
        var pHqExp02 = BuildHqExplosionPrefab(VfxExplosionDir + "/VFX_HQExplosion_02.prefab", "VFX_HQExplosion_02", tplHqExp04, matHqExp02, 5.4f, 6.4f);

        // Persist TestArenaVfxLibrary ScriptableObject in Assets/Resources/
        var lib = AssetDatabase.LoadAssetAtPath<TestArenaVfxLibrary>(VfxLibraryAssetPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<TestArenaVfxLibrary>();
            AssetDatabase.CreateAsset(lib, VfxLibraryAssetPath);
        }

        lib.concreteImpactPrefab = pConcrete;
        lib.woodImpactPrefab = pWood;
        lib.metalImpactPrefab = pMetal;
        lib.glassImpactPrefab = pGlass;
        lib.drywallImpactPrefab = pDrywall;
        lib.sandbagImpactPrefab = pSandbag;
        lib.combatantImpactPrefab = pCombatant;

        lib.mirzaBlastPrimaryPrefab = mirza3;
        lib.mirzaBlastSecondaryPrefab = mirza2;
        lib.mirzaHeavyCoverPrefab = mirza1;
        lib.vefectsFuelBlastShockwavePrefab = pShockFuelBlast;
        lib.vefectsHeavyCoverShockwavePrefab = pShockHeavyCover;
        lib.hqExplosionPrimaryPrefab = pHqExp01;
        lib.hqExplosionSecondaryPrefab = pHqExp02;

        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        return lib;
    }

    static Material BuildHqExplosionMat(string matName, Shader shader, Texture2D flipbookTex, float emissionBoost, float startFrameOffset = 0.08f)
    {
        if (shader == null) return null;
        string path = $"{VfxMatDir}/{matName}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = matName };
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
            mat.name = matName;
        }
        if (flipbookTex != null && mat.HasProperty("_Explosion_Tex")) mat.SetTexture("_Explosion_Tex", flipbookTex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_EmissionBoost")) mat.SetFloat("_EmissionBoost", emissionBoost);
        if (mat.HasProperty("_SoftParticlesFade")) mat.SetFloat("_SoftParticlesFade", 0.55f);
        if (mat.HasProperty("_FlipbookCols")) mat.SetFloat("_FlipbookCols", 8f);
        if (mat.HasProperty("_FlipbookRows")) mat.SetFloat("_FlipbookRows", 8f);
        if (mat.HasProperty("_StartFrameOffset")) mat.SetFloat("_StartFrameOffset", startFrameOffset);
        mat.renderQueue = (int)RenderQueue.Transparent + 20;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static GameObject BuildHqExplosionPrefab(string prefabPath, string rootName, GameObject template, Material urpMat, float minSize, float maxSize)
    {
        if (template == null || urpMat == null) return null;
        var go = Object.Instantiate(template);
        go.name = rootName;
        try
        {
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var ps = go.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                var main = ps.main;
                main.duration = 1.45f;
                main.loop = false;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startLifetime = 1.38f;
                main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
                main.startColor = Color.white;
                main.maxParticles = 4;

                var psr = go.GetComponent<ParticleSystemRenderer>();
                if (psr != null)
                {
                    psr.sharedMaterial = urpMat;
                    psr.renderMode = ParticleSystemRenderMode.Billboard;
                    psr.shadowCastingMode = ShadowCastingMode.Off;
                    psr.receiveShadows = false;
                    psr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    psr.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
                    {
                        ParticleSystemVertexStream.Position,
                        ParticleSystemVertexStream.Normal,
                        ParticleSystemVertexStream.Color,
                        ParticleSystemVertexStream.UV,
                        ParticleSystemVertexStream.AgePercent
                    });
                }
            }

            return PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    static void EnsureUrpDistortionTexturesEnabled()
    {
        var rpAssets = new[]
        {
            AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/SourceFiles/Settings/PC_RPAsset.asset"),
            GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset
        };
        foreach (var rp in rpAssets)
        {
            if (rp == null) continue;
            bool dirty = false;
            if (!rp.supportsCameraOpaqueTexture) { rp.supportsCameraOpaqueTexture = true; dirty = true; }
            if (!rp.supportsCameraDepthTexture) { rp.supportsCameraDepthTexture = true; dirty = true; }
            if (dirty) EditorUtility.SetDirty(rp);
        }
    }

    static GameObject FindChildTemplate(GameObject root, string childName)
    {
        if (root == null) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == childName) return t.gameObject;
        return null;
    }

    static Material SaveOrUpdateMaterial(string assetPath, Material source)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (existing != null)
        {
            existing.shader = source.shader;
            existing.CopyPropertiesFromMaterial(source);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        var copy = new Material(source);
        AssetDatabase.CreateAsset(copy, assetPath);
        EditorUtility.SetDirty(copy);
        return copy;
    }

    static Material CloneVefectsExtraMat(string matName, Material src, Texture2D tex, bool additive, float emissive)
    {
        if (src == null) return null;
        var m = SaveOrUpdateMaterial($"{VfxMatDir}/{matName}.mat", src);
        m.name = matName;
        if (tex != null && m.HasProperty("_ParticleTexture")) m.SetTexture("_ParticleTexture", tex);
        if (m.HasProperty("_EmissiveIntensity")) m.SetFloat("_EmissiveIntensity", emissive);
        if (m.HasProperty("_Src")) m.SetFloat("_Src", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_Dst")) m.SetFloat("_Dst", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        m.renderQueue = (int)RenderQueue.Transparent + (additive ? 15 : 8);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material CloneVefectsZapMat(string matName, Material src, Texture2D zapTex, Texture2D lutTex, bool additive, float emissive)
    {
        if (src == null) return null;
        var m = SaveOrUpdateMaterial($"{VfxMatDir}/{matName}.mat", src);
        m.name = matName;
        if (zapTex != null && m.HasProperty("_ZapTexture")) m.SetTexture("_ZapTexture", zapTex);
        if (lutTex != null && m.HasProperty("_LUT")) m.SetTexture("_LUT", lutTex);
        if (m.HasProperty("_EmissiveIntensity")) m.SetFloat("_EmissiveIntensity", emissive);
        if (m.HasProperty("_Src")) m.SetFloat("_Src", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_Dst")) m.SetFloat("_Dst", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        m.renderQueue = (int)RenderQueue.Transparent + (additive ? 16 : 9);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material CloneVefectsShockwaveMat(string matName, Material src, float opacityMult)
    {
        if (src == null) return null;
        var m = SaveOrUpdateMaterial($"{VfxMatDir}/{matName}.mat", src);
        m.name = matName;
        if (m.HasProperty("_OpacityMultiply")) m.SetFloat("_OpacityMultiply", opacityMult);
        if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        m.renderQueue = (int)RenderQueue.Transparent + 12;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material CloneVefectsImpactCoreMat(string matName, Material src, Texture2D noise256, Texture2D lutColor, Texture2D lutCore)
    {
        if (src == null) return null;
        var m = SaveOrUpdateMaterial($"{VfxMatDir}/{matName}.mat", src);
        m.name = matName;
        if (noise256 != null && m.HasProperty("_NoiseTexture")) m.SetTexture("_NoiseTexture", noise256);
        if (lutColor != null && m.HasProperty("_LUTColor")) m.SetTexture("_LUTColor", lutColor);
        if (lutCore != null && m.HasProperty("_LUTCoreMask")) m.SetTexture("_LUTCoreMask", lutCore);
        if (m.HasProperty("_Boost")) m.SetFloat("_Boost", 2.0f);
        if (m.HasProperty("_MaskRadius")) m.SetFloat("_MaskRadius", 0.36f);
        if (m.HasProperty("_MaskHardness")) m.SetFloat("_MaskHardness", 0.35f);
        if (m.HasProperty("_Src")) m.SetFloat("_Src", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_Dst")) m.SetFloat("_Dst", (float)BlendMode.One);
        // Respect scene depth so blast core pulse never draws over foreground geometry or players
        if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        m.renderQueue = (int)RenderQueue.Transparent + 18;
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject BuildImpactPrefab(
        string prefabPath, string rootName,
        GameObject tplFlare, Material matFlare, Color flareCol, float flareMin, float flareMax, float flareLife,
        GameObject tplZap, Material matZap, Color zapCol, int zapMin, int zapMax, float zapSpdMin, float zapSpdMax, float zapSzMin, float zapSzMax, float zapLifeMin, float zapLifeMax, float zapCone,
        GameObject tplDust, Material matDust, Color dustCol, int dustMin, int dustMax, float dustSpdMin, float dustSpdMax, float dustSzMin, float dustSzMax, float dustLifeMin, float dustLifeMax, float dustCone)
    {
        var root = new GameObject(rootName);
        try
        {
            if (tplFlare != null && matFlare != null && flareMax > 0f)
                AddFlareLayer(root.transform, tplFlare, "VefectsFlare", matFlare, flareCol, flareMin, flareMax, flareLife);

            if (tplZap != null && matZap != null && zapMax > 0)
                AddZapBurstLayer(root.transform, tplZap, "VefectsStreaks", matZap, zapCol, zapMin, zapMax, zapSpdMin, zapSpdMax, zapSzMin, zapSzMax, zapLifeMin, zapLifeMax, zapCone);

            if (tplDust != null && matDust != null && dustMax > 0)
                AddDustBurstLayer(root.transform, tplDust, "VefectsPlume", matDust, dustCol, dustMin, dustMax, dustSpdMin, dustSpdMax, dustSzMin, dustSzMax, dustLifeMin, dustLifeMax, dustCone);

            return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static GameObject BuildMetalImpactPrefab(
        string prefabPath, string rootName,
        GameObject tplFlare, Material matFlareMetal, Material matGlintMetal, Material matSparkMetal,
        GameObject tplZap, Material matZapMetal)
    {
        var root = new GameObject(rootName);
        try
        {
            if (tplFlare != null && matFlareMetal != null)
                AddFlareLayer(root.transform, tplFlare, "VefectsMetalFlash", matFlareMetal, new Color(1.0f, 0.88f, 0.56f, 1f), 0.34f, 0.54f, 0.10f);
            if (tplFlare != null && matGlintMetal != null)
                AddFlareLayer(root.transform, tplFlare, "VefectsMetalGlint", matGlintMetal, new Color(1.0f, 0.92f, 0.70f, 0.96f), 0.52f, 0.78f, 0.09f);
            if (tplFlare != null && matSparkMetal != null)
                AddZapBurstLayer(root.transform, tplFlare, "VefectsMetalSparks", matSparkMetal, new Color(1.0f, 0.78f, 0.32f, 1f), 14, 20, 3.6f, 8.8f, 0.032f, 0.068f, 0.16f, 0.34f, 44f);
            if (tplZap != null && matZapMetal != null)
                AddZapBurstLayer(root.transform, tplZap, "VefectsMetalMicroArcs", matZapMetal, new Color(1.0f, 0.92f, 0.65f, 0.92f), 2, 4, 2.2f, 4.4f, 0.045f, 0.085f, 0.07f, 0.12f, 32f);

            return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static void AddFlareLayer(Transform parent, GameObject tpl, string childName, Material mat, Color col, float minSz, float maxSz, float life)
    {
        var go = Object.Instantiate(tpl, parent);
        go.name = childName;
        go.SetActive(true);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var ps = go.GetComponent<ParticleSystem>();
        var main = ps.main;
        main.duration = 0.2f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startDelay = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.8f, life * 1.15f);
        main.startSpeed = 0f;
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(minSz, maxSz);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = col;
        main.maxParticles = 4;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1, 2) });

        var shape = ps.shape;
        shape.enabled = false;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(col, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.35f), new GradientAlphaKey(0f, 1f) });
        colLife.color = g;

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = mat;
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.shadowCastingMode = ShadowCastingMode.Off;
        psr.receiveShadows = false;
    }

    static void AddZapBurstLayer(
        Transform parent, GameObject tpl, string childName, Material mat, Color col,
        int minCount, int maxCount, float minSpd, float maxSpd, float minSz, float maxSz, float minLife, float maxLife, float coneAngle)
    {
        var go = Object.Instantiate(tpl, parent);
        go.name = childName;
        go.SetActive(true);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var ps = go.GetComponent<ParticleSystem>();
        var main = ps.main;
        main.duration = 0.25f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startDelay = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpd, maxSpd);
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(minSz, maxSz);
        main.gravityModifier = 0.45f;
        main.startColor = col;
        main.maxParticles = 24;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)minCount, (short)maxCount) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = coneAngle;
        shape.radius = 0.025f;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(col, 0.5f), new GradientColorKey(col * 0.6f, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
        colLife.color = g;

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = mat;
        psr.renderMode = ParticleSystemRenderMode.Stretch;
        psr.velocityScale = 0.075f;
        psr.lengthScale = 2.6f;
        psr.shadowCastingMode = ShadowCastingMode.Off;
        psr.receiveShadows = false;
    }

    static void AddDustBurstLayer(
        Transform parent, GameObject tpl, string childName, Material mat, Color col,
        int minCount, int maxCount, float minSpd, float maxSpd, float minSz, float maxSz, float minLife, float maxLife, float coneAngle)
    {
        var go = Object.Instantiate(tpl, parent);
        go.name = childName;
        go.SetActive(true);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var ps = go.GetComponent<ParticleSystem>();
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startDelay = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpd, maxSpd);
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(minSz, maxSz);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.04f;
        main.startColor = col;
        main.maxParticles = 24;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)minCount, (short)maxCount) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = coneAngle;
        shape.radius = 0.045f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.4f, 1.35f),
            new Keyframe(1f, 2.0f)));

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.85f, 0.85f, 0.85f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.14f), new GradientAlphaKey(0.65f, 0.60f), new GradientAlphaKey(0f, 1f) });
        colLife.color = g;

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = mat;
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.shadowCastingMode = ShadowCastingMode.Off;
        psr.receiveShadows = false;
    }

    static GameObject BuildVefectsFuelBlastShockwavePrefab(
        string prefabPath,
        GameObject tplShockMesh, Material matShockBlast,
        GameObject tplShockDist, Material matShockDist,
        GameObject tplFlare, Material matFlareBlast)
    {
        var root = new GameObject("VFX_Shockwave_FuelBlast");
        try
        {
            if (tplShockMesh != null && matShockBlast != null)
            {
                var ring = Object.Instantiate(tplShockMesh, root.transform);
                ring.name = "VefectsFloorBlastRing";
                ring.SetActive(true);
                ring.transform.localPosition = Vector3.up * 0.07f;
                ring.transform.localRotation = Quaternion.identity;
                ring.transform.localScale = Vector3.one;
                var ps = ring.GetComponent<ParticleSystem>();
                var main = ps.main;
                main.duration = 0.75f;
                main.loop = false;
                main.playOnAwake = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startDelay = 0f;
                main.startLifetime = 0.65f;
                // Keep SM_VFX_Cyl_In_Out_Floor_01 flat parallel to the arena floor (zero 270deg upright tilt!)
                main.startRotation3D = false;
                main.startRotation = 0f;
                main.startSize3D = true;
                main.startSizeX = 1.65f;
                main.startSizeY = 0.45f;
                main.startSizeZ = 1.65f;
                main.startColor = new Color(2.4f, 0.88f, 0.20f, 0.92f);

                // Clean fiery amber-orange -> fading smoke gradient (no green tint!)
                var colLife = ps.colorOverLifetime;
                colLife.enabled = true;
                var fg = new Gradient();
                fg.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(1.0f, 0.85f, 0.50f), 0f),
                        new GradientColorKey(new Color(1.0f, 0.46f, 0.12f), 0.35f),
                        new GradientColorKey(new Color(0.55f, 0.22f, 0.08f), 0.75f),
                        new GradientColorKey(new Color(0.25f, 0.16f, 0.12f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0.95f, 0f),
                        new GradientAlphaKey(0.82f, 0.35f),
                        new GradientAlphaKey(0.30f, 0.72f),
                        new GradientAlphaKey(0f, 1f)
                    });
                colLife.color = fg;

                // Zero chromatic aberration stream (Custom1.w) so ring renders pure fiery orange instead of green-shifted
                var cd = ps.customData;
                if (cd.enabled)
                    cd.SetVector(ParticleSystemCustomData.Custom1, 3, new ParticleSystem.MinMaxCurve(0f));

                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.separateAxes = false;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.32f, 0f, 6.2f),
                    new Keyframe(0.45f, 2.35f),
                    new Keyframe(1f, 3.40f)));
                var psr = ring.GetComponent<ParticleSystemRenderer>();
                psr.sharedMaterial = matShockBlast;
                psr.alignment = ParticleSystemRenderSpace.Local;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            if (tplShockDist != null && matShockDist != null)
            {
                var dist = Object.Instantiate(tplShockDist, root.transform);
                dist.name = "VefectsFloorDistortionRing";
                dist.SetActive(true);
                dist.transform.localPosition = Vector3.up * 0.10f;
                dist.transform.localRotation = Quaternion.identity;
                dist.transform.localScale = Vector3.one;
                var ps = dist.GetComponent<ParticleSystem>();
                var main = ps.main;
                main.duration = 0.90f;
                main.loop = false;
                main.playOnAwake = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startDelay = 0f;
                main.startLifetime = 0.80f;
                main.startRotation3D = false;
                main.startRotation = 0f;
                main.startSize3D = true;
                main.startSizeX = 1.90f;
                main.startSizeY = 0.60f;
                main.startSizeZ = 1.90f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.separateAxes = false;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.35f, 0f, 6.0f),
                    new Keyframe(0.55f, 2.65f),
                    new Keyframe(1f, 3.70f)));
                var psr = dist.GetComponent<ParticleSystemRenderer>();
                psr.sharedMaterial = matShockDist;
                psr.alignment = ParticleSystemRenderSpace.Local;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            if (tplFlare != null && matFlareBlast != null)
            {
                AddFlareLayer(root.transform, tplFlare, "VefectsBlastFlare", matFlareBlast,
                    new Color(2.4f, 1.45f, 0.45f, 1.0f), 2.4f, 3.4f, 0.16f);
                root.transform.Find("VefectsBlastFlare").localPosition = Vector3.up * 0.65f;
            }

            return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static GameObject BuildVefectsHeavyCoverShockwavePrefab(string prefabPath, GameObject tplShockMesh, Material matShockCover)
    {
        var root = new GameObject("VFX_Shockwave_HeavyCover");
        try
        {
            if (tplShockMesh != null && matShockCover != null)
            {
                var ring = Object.Instantiate(tplShockMesh, root.transform);
                ring.name = "VefectsCoverShockRing";
                ring.SetActive(true);
                ring.transform.localPosition = Vector3.up * 0.05f;
                ring.transform.localRotation = Quaternion.identity;
                ring.transform.localScale = Vector3.one;
                var ps = ring.GetComponent<ParticleSystem>();
                var main = ps.main;
                main.duration = 0.55f;
                main.loop = false;
                main.playOnAwake = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startDelay = 0f;
                main.startLifetime = 0.48f;
                main.startRotation3D = false;
                main.startRotation = 0f;
                main.startSize3D = true;
                main.startSizeX = 0.95f;
                main.startSizeY = 0.25f;
                main.startSizeZ = 0.95f;
                main.startColor = new Color(0.88f, 0.84f, 0.78f, 0.66f);

                var colLife = ps.colorOverLifetime;
                colLife.enabled = true;
                var cg = new Gradient();
                cg.SetKeys(
                    new[] { new GradientColorKey(new Color(0.95f, 0.92f, 0.86f), 0f), new GradientColorKey(new Color(0.60f, 0.58f, 0.54f), 1f) },
                    new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.45f, 0.45f), new GradientAlphaKey(0f, 1f) });
                colLife.color = cg;

                var cd = ps.customData;
                if (cd.enabled)
                    cd.SetVector(ParticleSystemCustomData.Custom1, 3, new ParticleSystem.MinMaxCurve(0f));

                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.separateAxes = false;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.30f, 0f, 5.0f),
                    new Keyframe(0.55f, 1.75f),
                    new Keyframe(1f, 2.35f)));
                var psr = ring.GetComponent<ParticleSystemRenderer>();
                psr.sharedMaterial = matShockCover;
                psr.alignment = ParticleSystemRenderSpace.Local;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }


    // =====================================================================
    // RIG TRAVERSAL COURSE (Milestone 1)
    // A lane east of the arena apron (x 80..120, z -40..275), start marker "RigCourseStart" (F9 teleports there):
    //   z 30/60/90   three low vault obstacles (0.7 / 1.05 / 1.35 m) for sprint auto-vault
    //   z 140..170   30 m tower: sprint into the face = wall run (top-out onto the roof), jog into it = wall climb
    //   z 170..235   65 m open gap below the 30 m roof: glide, air dash chain, heavy landing from the roof
    //   z 235..275   4 m landing deck
    //   x 128 wall   16 m side wall for horizontal wall runs; x 84 pole = 10-story height gauge (3.5 m/story)
    // =====================================================================
    public static readonly Vector3 RigCourseStartPos = new Vector3(100f, 0.05f, -30f);

    static Material CourseMat(string name, Color color, float smoothness = 0.25f, float emission = 0f)
    {
        EnsureFolder(MatDir);
        string p = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            AssetDatabase.CreateAsset(m, p);
        }
        m.shader = Shader.Find("Universal Render Pipeline/Lit");
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0f);
        if (emission > 0f)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * emission);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static GameObject CourseBox(Transform parent, string name, Vector3 center, Vector3 size, Material mat, BallisticMaterialType surf = BallisticMaterialType.ReinforcedConcrete)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = center;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var bs = go.AddComponent<BallisticSurface>();
        bs.materialType = surf;
        bs.isIndestructible = true;
        bs.thicknessMeters = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
        GameObjectUtility.SetStaticEditorFlags(go, (StaticEditorFlags)(-1));
        return go;
    }

    static void BuildRigTraversalCourse(Transform parent)
    {
        var courseRoot = new GameObject("RigTraversalCourse");
        courseRoot.transform.SetParent(parent, false);
        var t = courseRoot.transform;

        var ground = CourseMat("RigCourse_Ground", new Color(0.20f, 0.21f, 0.22f), 0.18f);
        var pad = CourseMat("RigCourse_Start", new Color(0.16f, 0.38f, 0.72f), 0.3f, 0.4f);
        var vault = CourseMat("RigCourse_Vault", new Color(0.86f, 0.44f, 0.12f), 0.30f, 0.25f);
        var tower = CourseMat("RigCourse_Tower", new Color(0.50f, 0.54f, 0.60f), 0.22f);
        var roof = CourseMat("RigCourse_Roof", new Color(0.34f, 0.37f, 0.42f), 0.20f);
        var stripe = CourseMat("RigCourse_Stripe", new Color(0.88f, 0.68f, 0.14f), 0.40f, 0.35f);
        var deck = CourseMat("RigCourse_Deck", new Color(0.18f, 0.55f, 0.36f), 0.30f, 0.25f);
        var gauge = CourseMat("RigCourse_GaugeA", new Color(0.92f, 0.92f, 0.90f), 0.35f);

        CourseBox(t, "Course_Ground", new Vector3(100f, -0.5f, 120f), new Vector3(70f, 1f, 330f), ground, BallisticMaterialType.Asphalt);
        CourseBox(t, "Course_StartPad", new Vector3(100f, 0.02f, -30f), new Vector3(8f, 0.06f, 8f), pad);

        // lane distance stripes every 25 m so speed is readable on screen
        for (int z = -15; z <= 125; z += 25)
            CourseBox(t, "Course_Stripe_" + z, new Vector3(100f, 0.02f, z), new Vector3(40f, 0.04f, 0.6f), stripe);

        // vault row
        float[] vh = { 0.70f, 1.05f, 1.35f };
        float[] vz = { 30f, 60f, 90f };
        for (int i = 0; i < 3; i++)
            CourseBox(t, "Course_Vault_" + vh[i].ToString("0.00"), new Vector3(100f, vh[i] * 0.5f, vz[i]), new Vector3(18f, vh[i], 0.5f), vault, BallisticMaterialType.Concrete);

        // tower: wall run / climb face at z=140, roof at y=30
        CourseBox(t, "Course_Tower", new Vector3(100f, 15f, 155f), new Vector3(30f, 30f, 30f), tower);
        CourseBox(t, "Course_Roof_Trim", new Vector3(100f, 30.15f, 155f), new Vector3(30f, 0.3f, 30f), roof);   // flush with the tower: no overhang to catch a wall run

        // landing deck across the gap
        CourseBox(t, "Course_LandingDeck", new Vector3(100f, 2f, 255f), new Vector3(40f, 4f, 40f), deck);

        // side wall for horizontal wall runs
        CourseBox(t, "Course_SideWall", new Vector3(128f, 8f, 110f), new Vector3(1.5f, 16f, 50f), tower);

        // 10-story height gauge (3.5 m per story)
        for (int s = 0; s < 10; s++)
        {
            var band = CourseBox(t, "Course_Gauge_Story" + (s + 1), new Vector3(84f, 3.5f * s + 1.75f, 40f), new Vector3(0.5f, 3.5f, 0.5f), (s % 2 == 0) ? gauge : vault, BallisticMaterialType.HeavySteel);
            band.GetComponent<Collider>().enabled = true;
        }

        var start = Marker("RigCourseStart", RigCourseStartPos, RigCourseStartPos + Vector3.forward * 10f);
        start.SetParent(t, true);

        var lightsGo = new GameObject("CourseLights");
        lightsGo.transform.SetParent(t, false);
        AddAccentPointLight(lightsGo.transform, "Course_StartLight", RigCourseStartPos + Vector3.up * 4f, new Color(0.45f, 0.70f, 1f), 10f, 14f);
        AddAccentPointLight(lightsGo.transform, "Course_VaultLight", new Vector3(100f, 4f, 60f), new Color(1f, 0.62f, 0.30f), 12f, 26f);
        AddAccentPointLight(lightsGo.transform, "Course_TowerLight", new Vector3(100f, 6f, 132f), new Color(0.85f, 0.90f, 1f), 14f, 30f);
    }

    static Vector3 PadCenter(GameObject level, string padName, Vector3 fallback)
    {
        var t = level.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == padName);
        if (t == null) return fallback;
        var r = t.GetComponent<Renderer>();
        if (r == null) return fallback;
        var c = r.bounds.center;
        return new Vector3(c.x, 0.05f, c.z);
    }

    static Transform Marker(string name, Vector3 pos, Vector3 faceToward)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        Vector3 f = faceToward - pos; f.y = 0f;
        if (f.sqrMagnitude > 0.001f) go.transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
        return go.transform;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path;
        var parts = new List<string>();
        while (!AssetDatabase.IsValidFolder(parent))
        {
            parts.Add(parent);
            int i = parent.LastIndexOf('/');
            if (i < 0) break;
            parent = parent.Substring(0, i);
        }
        parts.Reverse();
        foreach (var p in parts)
        {
            int i = p.LastIndexOf('/');
            string folder = p.Substring(i + 1);
            AssetDatabase.CreateFolder(i >= 0 ? p.Substring(0, i) : "Assets", folder);
        }
    }
}
