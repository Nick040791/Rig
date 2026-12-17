using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// Automated Play Mode verification & visual capture harness for TestArena (upgraded).
/// Run via: unity command script run --file AgentScripts/VerifyTestArena.cs --entry VerifyTestArena.RunAll
public static class VerifyTestArena
{
    public static async Task<string> RunAll()
    {
        if (!Application.isPlaying)
            return "ERROR: Must be run in Play Mode on Assets/Scenes/TestArena.unity";

        // Freeze bot combat interference immediately before warmup frames so no stray decals land during pre-audit
        foreach (var b in UnityEngine.Object.FindObjectsByType<BotBrain>())
            if (b != null) b.enabled = false;

        BallisticVfxPool.WarmUp();
        await WaitFrames(12);

        // Force realtime OnAwake ReflectionProbes to render once cleanly before screenshots
        foreach (var rp in UnityEngine.Object.FindObjectsByType<ReflectionProbe>())
        {
            if (rp != null && rp.mode == ReflectionProbeMode.Realtime)
                rp.RenderProbe();
        }
        await WaitFrames(4);

        BallisticVfxPool.ResetTelemetry();
        var log = new List<string>();
        int passed = 0, failed = 0;

        void Check(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            log.Add($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}");
        }

        var arenaRoot = GameObject.Find("TEST_ARENA_ROOT");
        var level = arenaRoot != null ? (arenaRoot.transform.Find("TestArena")?.gameObject ?? arenaRoot) : GameObject.Find("TestArena");
        if (level == null)
            return "ERROR: TestArena root not found in active scene";

        // =====================================================================
        // 0. MEASURE CLEAN PRE-DESTRUCTION VRAM, TRIANGLES & INSTANCING HYGIENE
        // =====================================================================
        var uniqueMats = new HashSet<Material>();
        var uniqueTex = new HashSet<Texture>();
        var countedMeshes = new HashSet<Mesh>();
        int instancedMats = 0;
        long totalTris = 0, totalVerts = 0;
        int totalRenderers = 0;
        foreach (var r in level.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.gameObject.name.StartsWith("PooledDecal_")) continue;
            totalRenderers++;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var mesh = mf.sharedMesh;
                bool isCombined = mesh.name.StartsWith("Combined Mesh");
                if (!isCombined || countedMeshes.Add(mesh))
                {
                    for (int s = 0; s < mesh.subMeshCount; s++)
                        totalTris += (long)(mesh.GetIndexCount(s) / 3);
                    totalVerts += mesh.vertexCount;
                }
            }
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || !uniqueMats.Add(m)) continue;
                if (m.enableInstancing) instancedMats++;
                foreach (var prop in new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap" })
                {
                    if (m.HasProperty(prop))
                    {
                        var t = m.GetTexture(prop);
                        if (t != null) uniqueTex.Add(t);
                    }
                }
            }
        }
        long totalTexBytes = 0;
        int mipmappedCount = 0;
        foreach (var t in uniqueTex)
        {
            totalTexBytes += Profiler.GetRuntimeMemorySizeLong(t);
            if (t is Texture2D t2 && t2.mipmapCount > 1) mipmappedCount++;
        }
        float texVramMb = totalTexBytes / (1024f * 1024f);
        float vfxVramMb = BallisticVfxPool.VfxTextureVramBytes / (1024f * 1024f);
        float assetStoreVfxVramMb = BallisticVfxPool.AssetStoreVfxTextureVramBytes / (1024f * 1024f);
        var atmoPre = UnityEngine.Object.FindAnyObjectByType<TestArenaAtmosphere>();
        float dustVramMb = atmoPre != null ? atmoPre.FloatingDustVramBytes / (1024f * 1024f) : 0f;
        float combinedVramMb = texVramMb + vfxVramMb + assetStoreVfxVramMb + dustVramMb;
        Check("VramAndInstancingHygiene",
            uniqueTex.Count == 21 && combinedVramMb < 25f && instancedMats == uniqueMats.Count && mipmappedCount == uniqueTex.Count,
            $"arenaTextures={uniqueTex.Count} (mipmapped={mipmappedCount}, {texVramMb:F2}MB) procVfxTex={BallisticVfxPool.VfxTextureCount} ({vfxVramMb:F2}MB) assetStoreVfxTex={BallisticVfxPool.AssetStoreVfxTextureCount} ({assetStoreVfxVramMb:F2}MB) dustVram={dustVramMb:F2}MB totalTexVRAM={combinedVramMb:F2}MB materials={uniqueMats.Count} (gpuInstanced={instancedMats}) renderers={totalRenderers} tris={totalTris} verts={totalVerts}");

        // =====================================================================
        // 1. DEDICATED HDR + POST-PROCESSING CAPTURE CAMERA
        // =====================================================================
        var capGo = new GameObject("TestArenaVerifyCam");
        var capCam = capGo.AddComponent<Camera>();
        capCam.nearClipPlane = 0.05f;
        capCam.farClipPlane = 160f;
        capCam.clearFlags = CameraClearFlags.Skybox;
        capCam.allowHDR = true;
        capCam.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        var capUrp = capGo.AddComponent<UniversalAdditionalCameraData>();
        capUrp.renderPostProcessing = true;
        capUrp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        capUrp.antialiasingQuality = AntialiasingQuality.High;
        capUrp.volumeLayerMask = ~0;
        capCam.enabled = false;

        // Screenshot 1 (Required): PSX Arena Overview (PSX Shader Kit look, enclosed ceiling/skylight lighting & Floating Dust)
        capCam.transform.position = new Vector3(14.8f, 6.2f, -15.4f);
        capCam.transform.LookAt(new Vector3(-2.0f, 3.0f, 2.5f));
        capCam.fieldOfView = 62f;
        await PrimeCameraFrames(capCam, 1600, 900);
        CaptureCameraToFile(capCam, "Screenshots/testarena_psx_overview.png", 1600, 900);
        CaptureCameraToFile(capCam, "Screenshots/testarena_lit_ceiling_overview.png", 1600, 900);

        // Screenshot 3 (Required): Floating Dust & PSX Surface Shading Close-Up looking through angled skylight shafts
        capCam.transform.position = new Vector3(-4.2f, 1.55f, -9.8f);
        capCam.transform.LookAt(new Vector3(1.6f, 2.85f, -1.2f));
        capCam.fieldOfView = 56f;
        await PrimeCameraFrames(capCam, 1600, 900);
        CaptureCameraToFile(capCam, "Screenshots/testarena_floating_dust_closeup.png", 1600, 900);

        // =====================================================================
        // 2. LIGHTING, PROBES, ATMOSPHERE, SSAO & URP POST-PROCESSING CHECKS
        // =====================================================================
        var allLights = UnityEngine.Object.FindObjectsByType<Light>();
        var dirLights = allLights.Where(l => l != null && l.type == LightType.Directional && l.enabled).ToList();
        var highBayLights = allLights.Where(l => l != null && l.name.StartsWith("HighBayLight_")).ToList();
        var reflProbes = UnityEngine.Object.FindObjectsByType<ReflectionProbe>()
            .Where(rp => rp != null && rp.boxProjection).ToList();
        var lightProbes = UnityEngine.Object.FindObjectsByType<LightProbeGroup>();
        var atmo = UnityEngine.Object.FindAnyObjectByType<TestArenaAtmosphere>();

        bool ssaoActive = false;
        bool psxFeatureActive = false;
        var urpAsset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urpAsset != null)
        {
            var rdField = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic);
            var rdList = rdField?.GetValue(urpAsset) as ScriptableRendererData[];
            if (rdList != null)
            {
                foreach (var rd in rdList)
                {
                    if (rd == null) continue;
                    foreach (var feat in rd.rendererFeatures)
                    {
                        if (feat != null && feat.GetType().Name.Contains("ScreenSpaceAmbientOcclusion") && feat.isActive)
                            ssaoActive = true;
                        if (feat is PSXUrpRendererFeature && feat.isActive)
                            psxFeatureActive = true;
                    }
                }
            }
        }
        Check("LightingProbesAtmosphereSSAO",
            dirLights.Count == 1 && dirLights[0].shadows == LightShadows.Soft &&
            highBayLights.Count >= 12 && reflProbes.Count >= 1 &&
            lightProbes.Length >= 1 && atmo != null && atmo.ShaftQuadCount >= 12 &&
            atmo.DustSystem != null && atmo.DustBigSystem != null && atmo.UsingAssetStoreFloatingDust && ssaoActive,
            $"dirLights={dirLights.Count} (softShadows={dirLights.FirstOrDefault()?.shadows}) highBay={highBayLights.Count} boxReflProbes={reflProbes.Count} lightProbeGroups={lightProbes.Length} lightShaftQuads={atmo?.ShaftQuadCount ?? 0} gdurrellDust={atmo?.UsingAssetStoreFloatingDust ?? false} (small={atmo?.DustSystem != null}, big={atmo?.DustBigSystem != null}) ssaoActive={ssaoActive}");

        // Explicit Asset Store GDurrell Floating Dust check (valid URP shaders, 5x5 sprite sheet on big dust, bounded particles)
        bool dustShadersOk = false;
        bool dustBigSheetOk = false;
        int dustActiveCount = atmo != null ? atmo.ActiveCombinedDustCount : 0;
        int dustCap = atmo != null ? atmo.MaxCombinedDustCap : 0;
        if (atmo != null && atmo.DustSystem != null && atmo.DustBigSystem != null)
        {
            var rSmall = atmo.DustSystem.GetComponent<ParticleSystemRenderer>();
            var rBig = atmo.DustBigSystem.GetComponent<ParticleSystemRenderer>();
            bool sOk = rSmall != null && rSmall.sharedMaterial != null && rSmall.sharedMaterial.shader != null &&
                       rSmall.sharedMaterial.shader.isSupported && !rSmall.sharedMaterial.shader.name.Contains("Error");
            bool bOk = rBig != null && rBig.sharedMaterial != null && rBig.sharedMaterial.shader != null &&
                       rBig.sharedMaterial.shader.isSupported && !rBig.sharedMaterial.shader.name.Contains("Error");
            dustShadersOk = sOk && bOk;
            var tsa = atmo.DustBigSystem.textureSheetAnimation;
            dustBigSheetOk = tsa.enabled && tsa.numTilesX == 5 && tsa.numTilesY == 5;
        }
        Check("AssetStoreFloatingDust",
            atmo != null && atmo.UsingAssetStoreFloatingDust && dustShadersOk && dustBigSheetOk &&
            dustCap > 0 && dustCap <= 360 && dustActiveCount > 0 && dustActiveCount <= dustCap,
            $"gdurrellTextures={atmo?.UsingAssetStoreFloatingDust ?? false} urpShadersOk={dustShadersOk} bigSheet5x5={dustBigSheetOk} activeParticles={dustActiveCount}/{dustCap} vram={dustVramMb:F2}MB");

        // PSX Shader Kit URP Integration check (URP PSX Lit on arena materials, transparent glass preserved,
        // PSXUrpRendererFeature on PC_Renderer, PSXPostProcessVolume active, PSXShaderManager + TestArenaPsxController live)
        var psxMgrInScene = UnityEngine.Object.FindAnyObjectByType<PSXShaderKit.PSXShaderManager>();
        var psxCtrlInScene = UnityEngine.Object.FindAnyObjectByType<TestArenaPsxController>();
        var sceneVolCheck = UnityEngine.Object.FindObjectsByType<Volume>()
            .FirstOrDefault(v => v != null && v.isGlobal && v.sharedProfile != null && v.sharedProfile.name.Contains("TestArenaProfile"));
        bool hasPsxVol = sceneVolCheck != null && sceneVolCheck.sharedProfile != null &&
                         sceneVolCheck.sharedProfile.TryGet<PSXPostProcessVolume>(out var psxVolComp) &&
                         psxVolComp.IsActive();
        int psxLitMats = 0, arenaShaderErrors = 0;
        bool glassTransparentOk = false;
        foreach (var m in uniqueMats)
        {
            if (m == null || m.shader == null || !m.shader.isSupported || m.shader.name.Contains("Error"))
            {
                arenaShaderErrors++;
                continue;
            }
            if (m.shader.name == "TestArena/URP PSX Lit") psxLitMats++;
            if (m.name == "TemperedGlass" && m.renderQueue >= (int)RenderQueue.Transparent && m.GetFloat("_Surface") > 0.5f)
                glassTransparentOk = true;
        }
        Check("PsxShaderKitUrpIntegration",
            psxFeatureActive && hasPsxVol && psxMgrInScene != null && psxCtrlInScene != null &&
            psxLitMats >= 20 && arenaShaderErrors == 0 && glassTransparentOk,
            $"psxLitMats={psxLitMats}/{uniqueMats.Count} arenaShaderErrors={arenaShaderErrors} glassTransparentOk={glassTransparentOk} psxRenderGraphFeature={psxFeatureActive} psxVolumeActive={hasPsxVol} psxShaderManager={psxMgrInScene != null} psxController={psxCtrlInScene != null}");

        // URP Volume & Main Camera check
        var mainCam = Camera.main;
        UniversalAdditionalCameraData mainCamUrp = null;
        if (mainCam != null) mainCam.TryGetComponent(out mainCamUrp);
        var sceneVol = UnityEngine.Object.FindObjectsByType<Volume>()
            .FirstOrDefault(v => v != null && v.isGlobal && v.sharedProfile != null && v.sharedProfile.name.Contains("TestArenaProfile"));
        bool hasAces = false, hasBloom = false, hasMb = false, hasVig = false, hasCa = false, hasGrain = false, hasChroma = false;
        if (sceneVol != null && sceneVol.sharedProfile != null)
        {
            var prof = sceneVol.sharedProfile;
            hasAces = prof.TryGet<Tonemapping>(out var tm) && tm.active && tm.mode.overrideState && tm.mode.value == TonemappingMode.ACES;
            hasBloom = prof.TryGet<Bloom>(out var bl) && bl.active && bl.intensity.overrideState && bl.intensity.value > 0f;
            hasMb = prof.TryGet<MotionBlur>(out var mb) && mb.active && mb.mode.overrideState && mb.mode.value == MotionBlurMode.CameraAndObjects && mb.intensity.value > 0f;
            hasVig = prof.TryGet<Vignette>(out var vg) && vg.active && vg.intensity.overrideState && vg.intensity.value > 0f;
            hasCa = prof.TryGet<ColorAdjustments>(out var ca) && ca.active && ca.contrast.overrideState;
            hasGrain = prof.TryGet<FilmGrain>(out var fg) && fg.active && fg.intensity.overrideState;
            hasChroma = prof.TryGet<ChromaticAberration>(out var ch) && ch.active && ch.intensity.overrideState;
        }
        bool camReady = mainCam != null && mainCam.allowHDR && mainCamUrp != null && mainCamUrp.renderPostProcessing &&
                        (mainCam.depthTextureMode & DepthTextureMode.MotionVectors) != 0;
        Check("UrpPostProcessingAndMotionBlur",
            hasAces && hasBloom && hasMb && hasVig && hasCa && hasGrain && hasChroma && camReady,
            $"ACES={hasAces} Bloom={hasBloom} MotionBlur(Cam+Obj)={hasMb} Vignette={hasVig} ColorAdj={hasCa} Grain={hasGrain} Chroma={hasChroma} camHDR+PP+MV={camReady}");

        // =====================================================================
        // 3. INDESTRUCTIBLE STRUCTURE + CEILING UPWARD BLOCKING VERIFICATION
        // =====================================================================
        var structNames = new[]
        {
            "STRUCT_PerimeterNorth", "STRUCT_PerimeterSouth", "STRUCT_PerimeterEast", "STRUCT_PerimeterWest",
            "STRUCT_ArenaSlab", "STRUCT_PlatformDeck_01",
            "STRUCT_CeilingDeck_SouthMid", "STRUCT_CeilingTrussBottom_03", "STRUCT_CeilingSkylightGlass_Center"
        };
        int structChecked = 0, structNoDestr = 0, structHasCol = 0, structIndestrFlag = 0, structBlocksBullets = 0;
        int vfxBeforeStruct = BallisticVfxPool.TotalVfxEmitted;

        foreach (var sn in structNames)
        {
            var go = GameObject.Find(sn);
            if (go == null) continue;
            structChecked++;
            if (go.GetComponent<DestructiblePart>() == null) structNoDestr++;
            var col = go.GetComponent<Collider>();
            if (col != null) structHasCol++;
            var surf = go.GetComponent<BallisticSurface>();
            if (surf != null && surf.isIndestructible && !surf.CanPenetrate) structIndestrFlag++;

            if (col != null)
            {
                Vector3 targetPt = col.bounds.center;
                Vector3 dir, origin;
                if (sn == "STRUCT_ArenaSlab")
                {
                    dir = Vector3.down;
                    origin = new Vector3(0f, 2.0f, -14.0f);
                }
                else if (sn.StartsWith("STRUCT_Ceiling"))
                {
                    dir = Vector3.up;
                    origin = new Vector3(targetPt.x, Mathf.Max(1.6f, col.bounds.min.y - 3.0f), targetPt.z);
                }
                else
                {
                    dir = (targetPt - Vector3.up * 1.4f);
                    dir.y = 0f;
                    dir.Normalize();
                    origin = targetPt - dir * 3.0f;
                    origin.y = 1.4f;
                }

                Vector3 behindPos = targetPt + dir * 2.5f;
                var backDummy = CreateTestReceiver("StructBackDummy", behindPos);
                float hpBefore = backDummy.health;
                bool allBlocked = true;
                for (int s = 0; s < 5; s++)
                {
                    var res = BallisticsHelper.FireBullet(origin, dir, 15f, 145f, 1.5f, ~0, null, 0.4f, 10f, false);
                    if (!res.hitAnything || res.penetrationCount > 0 || !res.stoppedByThickCover) allBlocked = false;
                }
                bool intact = (go != null) && (backDummy.health == hpBefore);
                if (allBlocked && intact) structBlocksBullets++;
                UnityEngine.Object.DestroyImmediate(backDummy.gameObject);
            }
        }
        int structVfxDelta = BallisticVfxPool.TotalVfxEmitted - vfxBeforeStruct;
        Check("IndestructibleStructureAndCeiling",
            structChecked == structNames.Length && structNoDestr == structChecked && structHasCol == structChecked &&
            structIndestrFlag == structChecked && structBlocksBullets == structChecked && structVfxDelta > 0,
            $"checked={structChecked}/{structNames.Length} noDestr={structNoDestr} colliders={structHasCol} indestrFlag={structIndestrFlag} blocked={structBlocksBullets} vfxEmitted={structVfxDelta}");

        // =====================================================================
        // 4. CHARACTER MOTION BLUR, WEAPON FX, FOOTSTEPS & SCREENSHOT 2
        // =====================================================================
        var playerCombat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
        var playerFx = playerCombat != null ? playerCombat.GetComponent<TacticalCharacterFx>() : null;
        var playerFootsteps = playerCombat != null ? playerCombat.GetComponentInChildren<FootstepReceiver>(true) : null;

        bool skinnedMvOk = false;
        if (playerCombat != null)
        {
            var smr = playerCombat.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && smr.motionVectorGenerationMode == MotionVectorGenerationMode.Object &&
                smr.sharedMaterial != null && smr.sharedMaterial.GetShaderPassEnabled("MotionVectors"))
            {
                skinnedMvOk = true;
            }

            // Trigger surface-aware footstep dust + landing dust
            playerFootsteps?.TriggerStep(0.35f, running: true);
            playerFootsteps?.TriggerLand(0.55f);

            // Frame Shot 2: Hero third-person angle of player in the sunlit South lane firing toward plywood/glass cover
            // showing character PBR shading, metallic armor reflections, HDR muzzle flash, bullet tracer, shell & dust!
            var cc = playerCombat.GetComponent<CharacterController>();
            Vector3 savedPlayerPos = playerCombat.transform.position;
            Quaternion savedPlayerRot = playerCombat.transform.rotation;
            if (cc != null) cc.enabled = false;
            playerCombat.transform.position = new Vector3(-0.9f, 0.08f, -12.6f);
            playerCombat.transform.rotation = Quaternion.LookRotation(new Vector3(-0.42f, 0f, 1f).normalized, Vector3.up);
            if (cc != null) cc.enabled = true;
            await WaitFrames(2);

            Vector3 pPos = playerCombat.transform.position;
            Vector3 pFwd = playerCombat.transform.forward;
            Vector3 pRight = playerCombat.transform.right;

            // Place camera on a crisp sunlit 3P over-the-shoulder angle with clear sightline to character + lane + ceiling
            Vector3 shot2CamPos = pPos - pFwd * 2.10f + Vector3.up * 1.60f + pRight * 0.92f;
            Vector3 shot2LookAt = pPos + pFwd * 6.0f + Vector3.up * 1.25f;

            // Prime camera motion-vector history with subtle 1-frame lateral strafe delta so Motion Blur looks cinematic & sharp
            capCam.fieldOfView = 55f;
            capCam.transform.position = shot2CamPos - pRight * 0.045f;
            capCam.transform.LookAt(shot2LookAt);
            await PrimeCameraFrames(capCam, 1600, 900);

            // Fire a real shot via PlayerCombat.Shoot aimed horizontally through the South-West plywood/crate lane
            var shootMethod = typeof(PlayerCombat).GetMethod("Shoot", BindingFlags.Instance | BindingFlags.NonPublic);
            if (shootMethod != null)
            {
                if (mainCam != null)
                {
                    mainCam.transform.position = shot2CamPos;
                    mainCam.transform.LookAt(pPos + pFwd * 9.0f + Vector3.up * 1.18f);
                }
                shootMethod.Invoke(playerCombat, null);
                playerFootsteps?.TriggerStep(0.45f, running: true);
                await WaitFrames(1);
                shootMethod.Invoke(playerCombat, null);
            }

            capCam.transform.position = shot2CamPos;
            capCam.transform.LookAt(shot2LookAt);
            CaptureCameraToFile(capCam, "Screenshots/testarena_character_fx.png", 1600, 900);

            // Capture required third-person combat view with muzzle flash, tracer, AND live downrange Asset Store Impact + Shockwave VFX
            // Prime camera smoothly at exact combat look-at first so Motion Blur stays crisp & cinematic (no 1-frame snap smear!)
            Vector3 combatImpactPt = pPos + pFwd * 5.2f + pRight * 0.45f + Vector3.up * 1.05f;
            Vector3 combatBlastPt = pPos + pFwd * 8.4f + pRight * 0.85f + Vector3.up * 0.55f;
            Vector3 combatCamPos = pPos - pFwd * 2.05f + Vector3.up * 1.56f + pRight * 1.12f;
            Vector3 combatLookAt = Vector3.Lerp(shot2LookAt, combatBlastPt, 0.25f);
            capCam.transform.position = combatCamPos;
            capCam.transform.LookAt(combatLookAt);
            await PrimeCameraFrames(capCam, 1600, 900);

            BallisticVfxPool.SpawnDestructionBurst(combatBlastPt, pFwd, BallisticMaterialType.FuelDrum, 0.75f);
            await WaitFrames(10);
            BallisticVfxPool.SpawnImpact(combatImpactPt, -pFwd, BallisticMaterialType.ThinMetal, false);
            BallisticVfxPool.SpawnImpact(combatImpactPt + pRight * -0.95f, -pFwd, BallisticMaterialType.Wood, true);
            if (shootMethod != null)
            {
                if (mainCam != null)
                {
                    mainCam.transform.position = combatCamPos;
                    mainCam.transform.LookAt(combatImpactPt);
                }
                shootMethod.Invoke(playerCombat, null);
                await WaitFrames(1);
                shootMethod.Invoke(playerCombat, null);
            }
            capCam.transform.position = combatCamPos;
            capCam.transform.LookAt(combatLookAt);
            CaptureCameraToFile(capCam, "Screenshots/testarena_psx_combat_view.png", 1600, 900);
            CaptureCameraToFile(capCam, "Screenshots/testarena_vfx_combat_view.png", 1600, 900);

            if (cc != null) cc.enabled = false;
            playerCombat.transform.SetPositionAndRotation(savedPlayerPos, savedPlayerRot);
            if (cc != null) cc.enabled = true;
        }

        // Verify Combatant Impact VFX spawns cleanly on combatant hits
        BallisticVfxPool.SpawnCombatantImpact(new Vector3(0f, 1.35f, 8f), Vector3.back, isHeadshot: true);

        TacticalCharacterFx.NotifyPlayerDamage(25f);
        bool charFxOk = playerFx != null && skinnedMvOk && playerFx.DynamicVolumeReady &&
                        BallisticVfxPool.TotalMuzzleFlashes >= 1 &&
                        BallisticVfxPool.TotalTracersSpawned >= 1 &&
                        BallisticVfxPool.TotalShellsEjected >= 1 &&
                        BallisticVfxPool.TotalFootstepPuffs >= 2 &&
                        playerFx.CurrentDamagePulse > 0.1f;
        Check("CharacterFxWeaponAndLocomotion", charFxOk,
            $"skinnedMV={skinnedMvOk} mvRenderers={playerFx?.MotionVectorRendererCount ?? 0} dynVol={playerFx?.DynamicVolumeReady ?? false} muzzleFlashes={BallisticVfxPool.TotalMuzzleFlashes} tracers={BallisticVfxPool.TotalTracersSpawned} shells={BallisticVfxPool.TotalShellsEjected} footDust={BallisticVfxPool.TotalFootstepPuffs} dmgPulse={playerFx?.CurrentDamagePulse ?? 0f:F2}");

        // =====================================================================
        // 5. LIGHT MATERIAL PENETRATION (5/5: PLYWOOD, CRATE, DRYWALL, GLASS, METAL)
        // =====================================================================
        var lightTargets = new (string label, string prefix)[]
        {
            ("Plywood",    "SM_PlywoodCover_"),
            ("WoodCrate",  "SM_WoodCrate_"),
            ("Drywall",    "SM_DrywallPanel_"),
            ("Glass",      "SM_GlassPanel_"),
            ("SheetMetal", "SM_SheetMetal_")
        };

        int lightPassed = 0;
        var lightDetails = new List<string>();
        foreach (var (label, prefix) in lightTargets)
        {
            var obj = FindBestPenetrationSample(level, prefix);
            if (obj == null) { lightDetails.Add($"{label}=MISSING"); continue; }
            var col = obj.GetComponent<Collider>();
            var part = obj.GetComponent<DestructiblePart>();
            if (part != null) part.health = part.maxHealth = 500f;

            Vector3 c = col.bounds.center;
            Vector3 dir = col.bounds.size.x < col.bounds.size.z ? Vector3.right : Vector3.forward;
            float halfSpan = Mathf.Max(col.bounds.extents.x, col.bounds.extents.z) + 0.85f;
            Vector3 origin = c - dir * halfSpan;
            Vector3 backPos = c + dir * halfSpan;

            foreach (var p in level.GetComponentsInChildren<DestructiblePart>(false))
            {
                if (p != null && Vector3.Distance(p.transform.position, c) < 1.2f)
                    p.health = p.maxHealth = 500f;
            }

            var backDummy = CreateTestReceiver("LightBackTarget_" + label, backPos);
            float baseDmg = 100f;
            float hpBefore = backDummy.health;
            int vfxBefore = BallisticVfxPool.TotalVfxEmitted;

            var res = BallisticsHelper.FireBullet(origin, dir, halfSpan * 2.5f + 2f, baseDmg, 1.15f, ~0, null, 1.0f, 8f, false);
            float dealt = hpBefore - backDummy.health;
            int vfxDelta = BallisticVfxPool.TotalVfxEmitted - vfxBefore;
            bool ok = res.penetrationCount >= 1 && dealt > 5f && dealt < baseDmg && vfxDelta >= 2;
            if (ok) lightPassed++;
            lightDetails.Add($"{label}(pen={res.penetrationCount},dmg={dealt:F1}/{baseDmg:F0},vfx={vfxDelta})");
            UnityEngine.Object.DestroyImmediate(backDummy.gameObject);
        }
        Check("LightMaterialPenetration", lightPassed == lightTargets.Length,
            $"{lightPassed}/{lightTargets.Length} passed: " + string.Join(", ", lightDetails));

        // =====================================================================
        // 6. THICK MATERIAL BLOCKING (3/3: CONCRETE JERSEY, CINDERBLOCK, SANDBAG)
        // =====================================================================
        var thickTargets = new (string label, string prefix)[]
        {
            ("ConcreteJersey", "SM_Jersey_"),
            ("Cinderblock",    "SM_Cinderblock_"),
            ("Sandbag",        "SM_Sandbag_")
        };

        int thickPassed = 0;
        var thickDetails = new List<string>();
        foreach (var (label, prefix) in thickTargets)
        {
            var obj = FindBestPenetrationSample(level, prefix);
            if (obj == null) { thickDetails.Add($"{label}=MISSING"); continue; }
            var col = obj.GetComponent<Collider>();
            var part = obj.GetComponent<DestructiblePart>();
            if (part != null) part.health = part.maxHealth = 500f;

            Vector3 c = col.bounds.center;
            Vector3 dir = col.bounds.size.x < col.bounds.size.z ? Vector3.right : Vector3.forward;
            float halfSpan = Mathf.Max(col.bounds.extents.x, col.bounds.extents.z) + 0.75f;
            Vector3 origin = c - dir * halfSpan;
            Vector3 backPos = c + dir * halfSpan;

            var backDummy = CreateTestReceiver("ThickBackTarget_" + label, backPos);
            float hpBefore = backDummy.health;
            var res = BallisticsHelper.FireBullet(origin, dir, halfSpan * 2.5f + 2f, 145f, 1.5f, ~0, null, 0.4f, 8f, false);
            float dealt = hpBefore - backDummy.health;
            bool ok = res.penetrationCount == 0 && res.stoppedByThickCover && dealt == 0f;
            if (ok) thickPassed++;
            thickDetails.Add($"{label}(pen={res.penetrationCount},stopped={res.stoppedByThickCover},backDmg={dealt:F1})");
            UnityEngine.Object.DestroyImmediate(backDummy.gameObject);
        }
        Check("ThickMaterialBlocking", thickPassed == thickTargets.Length,
            $"{thickPassed}/{thickTargets.Length} passed: " + string.Join(", ", thickDetails));

        // =====================================================================
        // 7. SCREENSHOT 4: SHADING, SSAO, REFLECTIONS & BULLET DECALS CLOSEUP
        //    (captured BEFORE destroying all props so cover & decals look razor-sharp)
        // =====================================================================
        // Place clean visible bullet impacts & decals on sunlit South lane jersey barrier, glass, wood, cinderblock & fuel drum
        var jerseyVis = FindByPrefix(level, "SM_Jersey_");
        if (jerseyVis != null)
        {
            var b = jerseyVis.GetComponent<Renderer>().bounds;
            Vector3 hitPt = new Vector3(b.center.x, b.center.y + 0.08f, b.min.z);
            BallisticVfxPool.SpawnImpact(hitPt, Vector3.back, BallisticMaterialType.Concrete, false, jerseyVis.transform);
            BallisticVfxPool.SpawnImpact(hitPt + new Vector3(0.28f, -0.10f, 0f), Vector3.back, BallisticMaterialType.Concrete, false, jerseyVis.transform);
        }
        var plyVis = FindByPrefix(level, "SM_PlywoodCover_");
        if (plyVis != null)
        {
            var b = plyVis.GetComponent<Renderer>().bounds;
            BallisticVfxPool.SpawnImpact(new Vector3(b.center.x, b.center.y, b.min.z), Vector3.back, BallisticMaterialType.Wood, false, plyVis.transform);
            BallisticVfxPool.SpawnImpact(new Vector3(b.center.x - 0.22f, b.center.y + 0.14f, b.min.z), Vector3.back, BallisticMaterialType.Wood, false, plyVis.transform);
        }
        var cinderVis = FindByPrefix(level, "SM_Cinderblock_");
        if (cinderVis != null)
        {
            var b = cinderVis.GetComponent<Renderer>().bounds;
            BallisticVfxPool.SpawnImpact(new Vector3(b.center.x, b.center.y, b.min.z), Vector3.back, BallisticMaterialType.Masonry, false, cinderVis.transform);
        }
        // Frame close-up showing sunlit concrete jersey with bullet craters, tempered glass reflection, cinderblocks, glossy red fuel drum & SSAO contact shadows
        var drumVis = FindByPrefix(level, "SM_FuelDrum_");
        if (drumVis != null)
        {
            var b = drumVis.GetComponent<Renderer>().bounds;
            BallisticVfxPool.SpawnImpact(new Vector3(b.center.x, b.center.y, b.min.z), Vector3.back, BallisticMaterialType.ThinMetal, false, drumVis.transform);
        }
        capCam.transform.position = new Vector3(1.15f, 1.48f, -13.3f);
        capCam.transform.LookAt(new Vector3(3.15f, 0.72f, -9.8f));
        capCam.fieldOfView = 52f;
        await PrimeCameraFrames(capCam, 1600, 900);
        CaptureCameraToFile(capCam, "Screenshots/testarena_shading_closeup.png", 1600, 900);

        // =====================================================================
        // 7B. REQUIRED SCREENSHOT 1: MULTI-SURFACE ASSET STORE IMPACT VFX
        //     Concrete Jersey, Wood Crate, Tempered Glass, and Steel Frame/Metal active simultaneously!
        // =====================================================================
        var impConcreteObj = GameObject.Find("SM_Jersey_03") ?? jerseyVis;
        var impWoodObj = GameObject.Find("SM_WoodCrate_33") ?? plyVis;
        var impGlassObj = GameObject.Find("SM_GlassPanel_02") ?? FindByPrefix(level, "SM_GlassPanel_");
        var impMetalObj = GameObject.Find("SM_GlassFrame_02") ?? GameObject.Find("SM_SheetMetal_08") ?? drumVis;

        Vector3 impCamPos = new Vector3(0.45f, 1.72f, -13.6f);
        Vector3 impLookAt = new Vector3(1.15f, 0.85f, -9.0f);
        capCam.transform.position = impCamPos;
        capCam.transform.LookAt(impLookAt);
        capCam.fieldOfView = 55f;
        await PrimeCameraFrames(capCam, 1600, 900);

        Vector3 impConcretePt = impConcreteObj != null
            ? new Vector3(impConcreteObj.GetComponent<Renderer>().bounds.center.x, impConcreteObj.GetComponent<Renderer>().bounds.center.y + 0.12f, impConcreteObj.GetComponent<Renderer>().bounds.min.z - 0.02f)
            : new Vector3(2.38f, 0.62f, -11.15f);
        Vector3 impWoodPt = impWoodObj != null
            ? new Vector3(impWoodObj.GetComponent<Renderer>().bounds.center.x, impWoodObj.GetComponent<Renderer>().bounds.center.y + 0.14f, impWoodObj.GetComponent<Renderer>().bounds.min.z - 0.02f)
            : new Vector3(2.92f, 0.62f, -9.05f);
        Vector3 impGlassPt = impGlassObj != null
            ? new Vector3(impGlassObj.GetComponent<Renderer>().bounds.center.x, impGlassObj.GetComponent<Renderer>().bounds.center.y + 0.08f, impGlassObj.GetComponent<Renderer>().bounds.min.z - 0.02f)
            : new Vector3(-1.05f, 0.90f, -7.24f);
        Vector3 impMetalPt = impMetalObj != null
            ? new Vector3(impMetalObj.GetComponent<Renderer>().bounds.max.x - 0.04f, impMetalObj.GetComponent<Renderer>().bounds.center.y + 0.12f, impMetalObj.GetComponent<Renderer>().bounds.min.z - 0.02f)
            : new Vector3(-0.55f, 0.95f, -7.24f);

        // Trigger fresh multi-surface Asset Store impacts directly on the 4 real prop faces
        BallisticVfxPool.SpawnImpact(impConcretePt, (impCamPos - impConcretePt).normalized, BallisticMaterialType.Concrete, false, impConcreteObj?.transform);
        BallisticVfxPool.SpawnImpact(impWoodPt, (impCamPos - impWoodPt).normalized, BallisticMaterialType.Wood, false, impWoodObj?.transform);
        BallisticVfxPool.SpawnImpact(impGlassPt, (impCamPos - impGlassPt).normalized, BallisticMaterialType.Glass, false, impGlassObj?.transform);
        BallisticVfxPool.SpawnImpact(impMetalPt, (impCamPos - impMetalPt).normalized, BallisticMaterialType.ThinMetal, false, impMetalObj?.transform);
        await WaitFrames(2);
        BallisticVfxPool.SpawnImpact(impConcretePt + Vector3.right * 0.22f, (impCamPos - impConcretePt).normalized, BallisticMaterialType.Concrete, false, impConcreteObj?.transform);
        BallisticVfxPool.SpawnImpact(impWoodPt + Vector3.right * 0.16f, (impCamPos - impWoodPt).normalized, BallisticMaterialType.Wood, true, impWoodObj?.transform);
        BallisticVfxPool.SpawnImpact(impGlassPt + Vector3.up * 0.16f, (impCamPos - impGlassPt).normalized, BallisticMaterialType.Glass, false, impGlassObj?.transform);
        BallisticVfxPool.SpawnImpact(impMetalPt + Vector3.up * 0.14f, (impCamPos - impMetalPt).normalized, BallisticMaterialType.ThinMetal, false, impMetalObj?.transform);
        await WaitFrames(1);
        CaptureCameraToFile(capCam, "Screenshots/testarena_assetstore_impacts.png", 1600, 900);

        // Also exercise Drywall & Sandbag impacts explicitly + trigger concrete ring-buffer recycle (>8 hits)
        for (int ri = 0; ri < 10; ri++)
            BallisticVfxPool.SpawnImpact(impConcretePt + new Vector3(0.03f * ri, 0f, 0f), Vector3.back, BallisticMaterialType.Concrete, false);
        BallisticVfxPool.SpawnImpact(new Vector3(-4f, 1.0f, -8f), Vector3.back, BallisticMaterialType.Drywall, false);
        BallisticVfxPool.SpawnImpact(new Vector3(4f, 0.7f, -8f), Vector3.back, BallisticMaterialType.Sandbag, false);

        // =====================================================================
        // 8. VARIED MATERIAL-DRIVEN DESTRUCTION MODES (8 ARCHETYPES)
        // =====================================================================
        var destructArchetypes = new (string label, string prefix, DebrisShapeKind expectedShape, BallisticMaterialType expectedMat)[]
        {
            ("Wood",       "SM_WoodCrate_",    DebrisShapeKind.WoodPlank,     BallisticMaterialType.Wood),
            ("FuelDrum",   "SM_FuelDrum_",     DebrisShapeKind.MetalPanel,    BallisticMaterialType.FuelDrum),
            ("SheetMetal", "SM_SheetMetal_",   DebrisShapeKind.MetalPanel,    BallisticMaterialType.ThinMetal),
            ("Concrete",   "SM_Jersey_",       DebrisShapeKind.ConcreteChunk, BallisticMaterialType.Concrete),
            ("Masonry",    "SM_Cinderblock_",  DebrisShapeKind.ConcreteChunk, BallisticMaterialType.Masonry),
            ("Sandbag",    "SM_Sandbag_",      DebrisShapeKind.SandClump,     BallisticMaterialType.Sandbag),
            ("Drywall",    "SM_DrywallPanel_", DebrisShapeKind.DrywallSlab,   BallisticMaterialType.Drywall),
            ("Glass",      "SM_GlassPanel_",   DebrisShapeKind.GlassShard,    BallisticMaterialType.Glass)
        };

        int archPassed = 0;
        var archDetails = new List<string>();
        var distinctShapesSeen = new HashSet<DebrisShapeKind>();

        foreach (var (label, prefix, expShape, expMat) in destructArchetypes)
        {
            var part = FindDestructibleByPrefix(level, prefix);
            if (part == null) { archDetails.Add($"{label}=MISSING"); continue; }
            int vfxBefore = BallisticVfxPool.TotalVfxEmitted;
            Vector3 pt = part.GetComponent<Renderer>().bounds.center;
            part.TakeDamage(9999f, pt, Vector3.forward);
            await WaitFrames(1);

            var frags = UnityEngine.Object.FindObjectsByType<DebrisFragment>()
                .Where(f => f != null && f.materialType == expMat && f.shapeKind == expShape).ToList();
            int vfxDelta = BallisticVfxPool.TotalVfxEmitted - vfxBefore;
            float avgBounce = frags.Count > 0 && frags[0].GetComponent<Collider>()?.sharedMaterial != null
                ? frags[0].GetComponent<Collider>().sharedMaterial.bounciness : -1f;
            bool ok = frags.Count >= 3 && vfxDelta > 0;
            if (ok)
            {
                archPassed++;
                distinctShapesSeen.Add(expShape);
            }
            archDetails.Add($"{label}(shape={expShape},frags={frags.Count},bounce={avgBounce:F2},vfx={vfxDelta})");
        }
        Check("VariedDestructionModes",
            archPassed == destructArchetypes.Length && distinctShapesSeen.Count == 6 && BallisticVfxPool.TotalFuelBlasts >= 1,
            $"{archPassed}/{destructArchetypes.Length} archetypes, {distinctShapesSeen.Count}/6 distinct debris meshes, fuelBlasts={BallisticVfxPool.TotalFuelBlasts}: " +
            string.Join(", ", archDetails));

        // =====================================================================
        // 9. SUPPORT-GRAPH COLLAPSE (DESTROY BASE OF STACKED DOUBLE-CRATE)
        // =====================================================================
        var allLive = level.GetComponentsInChildren<DestructiblePart>(false);
        var stackedTop = allLive.FirstOrDefault(p =>
            p != null && !p.Detached && !p.isGrounded && p.name.StartsWith("SM_WoodCrate_") && p.transform.position.y > 1.1f);
        int baseDestroyed = 0;
        bool collapsedOk = false;
        if (stackedTop != null)
        {
            Vector3 topPos = stackedTop.transform.position;
            var baseBlocks = allLive.Where(p =>
                p != null && !p.Detached && p.isGrounded && p.name.StartsWith("SM_WoodCrate_") &&
                Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z), new Vector2(topPos.x, topPos.z)) < 1.1f).ToList();
            foreach (var b in baseBlocks)
            {
                if (b != null && !b.Detached)
                {
                    b.TakeDamage(9999f, b.transform.position, Vector3.forward);
                    baseDestroyed++;
                }
            }
            await WaitFrames(2);
            collapsedOk = stackedTop == null || stackedTop.Detached;
        }
        Check("SupportGraphCollapse", collapsedOk,
            $"baseBlocksDestroyed={baseDestroyed} upperCrateDetached={collapsedOk}");

        // =====================================================================
        // 10. REQUIRED SCREENSHOT 2: MID-DETONATION FUEL DRUM HQ EXPLOSION + MIRZA SHOCKWAVE
        //     Open Center Plaza: HQ Explosions 8x8 flipbook fireball + Mirza Distortion Shockwaves + Vefects 3D Blast Ring!
        // =====================================================================
        var centerDrum = level.GetComponentsInChildren<DestructiblePart>(false)
            .Where(p => p != null && !p.Detached && p.name.StartsWith("SM_FuelDrum_"))
            .OrderBy(p => Vector3.Distance(p.transform.position, new Vector3(0f, 0.7f, 0f)))
            .FirstOrDefault();
        Vector3 blastPt = centerDrum != null && Vector3.Distance(centerDrum.transform.position, Vector3.zero) < 5.5f
            ? centerDrum.GetComponent<Renderer>().bounds.center
            : new Vector3(-0.35f, 0.72f, -0.55f);
        Vector3 shockCamPos = blastPt + new Vector3(-3.8f, 2.05f, -4.6f);
        capCam.transform.position = shockCamPos;
        capCam.transform.LookAt(blastPt + Vector3.up * 0.95f);
        capCam.fieldOfView = 56f;
        await PrimeCameraFrames(capCam, 1600, 900);

        if (centerDrum != null && !centerDrum.Detached && Vector3.Distance(centerDrum.transform.position, blastPt) < 1.5f)
            centerDrum.TakeDamage(9999f, blastPt, (blastPt - shockCamPos).normalized);
        else
            BallisticVfxPool.SpawnDestructionBurst(blastPt, Vector3.up, BallisticMaterialType.FuelDrum, 0.85f);

        // Wait exact simulation time (~0.17s) so HQ Explosion flipbook fireball + radial shrapnel streaks +
        // Mirza spherical refraction wave + Vefects 3D floor blast ring are ALL blazing at peak visual impact!
        float blastT0 = Time.time;
        while (Time.time - blastT0 < 0.17f)
            await Task.Delay(16);
        CaptureCameraToFile(capCam, "Screenshots/testarena_hq_explosion.png", 1600, 900);
        CaptureCameraToFile(capCam, "Screenshots/testarena_assetstore_shockwave.png", 1600, 900);

        // Also capture the full multi-layered arena showcase shot
        capCam.transform.position = new Vector3(-4.6f, 2.95f, -6.2f);
        capCam.transform.LookAt(new Vector3(0.4f, 1.45f, 0.3f));
        capCam.fieldOfView = 58f;
        await PrimeCameraFrames(capCam, 1600, 900);

        var centerParts = level.GetComponentsInChildren<DestructiblePart>(false)
            .Where(p => p != null && !p.Detached && Vector3.Distance(p.transform.position, new Vector3(0f, 1f, 0f)) < 5.5f)
            .OrderBy(p => p.MaterialType == BallisticMaterialType.FuelDrum ? 0 : 1)
            .Take(8).ToList();
        foreach (var np in centerParts)
        {
            if (np != null && !np.Detached)
                np.TakeDamage(9999f, np.transform.position, (np.transform.position - capCam.transform.position).normalized);
        }
        BallisticVfxPool.SpawnImpact(new Vector3(-1.4f, 0.9f, -2.2f), (capCam.transform.position - new Vector3(-1.4f, 0.9f, -2.2f)).normalized, BallisticMaterialType.ThinMetal, false);
        await WaitFrames(4);
        CaptureCameraToFile(capCam, "Screenshots/testarena_vfx_showcase.png", 1600, 900);

        UnityEngine.Object.Destroy(capGo);

        // =====================================================================
        // 10C. ASSET STORE IMPACT VFX & SHOCKWAVE VFX VERIFICATION CHECKS
        // =====================================================================
        var vfxLib = BallisticVfxPool.ActiveVfxLibrary;
        BallisticVfxPool.AuditAssetStoreShaders(out int asRenderers, out int asValidShaders, out int asErrorShaders, out string asShaderSummary);

        bool allImpactsWired = vfxLib != null &&
            vfxLib.concreteImpactPrefab != null &&
            vfxLib.woodImpactPrefab != null &&
            vfxLib.metalImpactPrefab != null &&
            vfxLib.glassImpactPrefab != null &&
            vfxLib.drywallImpactPrefab != null &&
            vfxLib.sandbagImpactPrefab != null &&
            vfxLib.combatantImpactPrefab != null;
        bool allImpactCatsSpawned =
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Concrete) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Wood) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Metal) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Glass) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Drywall) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Sandbag) > 0 &&
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Combatant) > 0;
        Check("AssetStoreImpactVfxPool",
            allImpactsWired &&
            BallisticVfxPool.AssetStoreImpactPoolCount == BallisticVfxPool.MaxAssetStoreImpactPoolSlots &&
            asErrorShaders == 0 && asValidShaders == asRenderers && asRenderers > 0 &&
            allImpactCatsSpawned && BallisticVfxPool.TotalAssetStoreImpactRecycles > 0,
            $"wired7={allImpactsWired} poolSlots={BallisticVfxPool.AssetStoreImpactPoolCount}/{BallisticVfxPool.MaxAssetStoreImpactPoolSlots} shaders={asValidShaders}/{asRenderers} (errors={asErrorShaders}:{asShaderSummary}) spawned={BallisticVfxPool.TotalAssetStoreImpactsSpawned} recycles={BallisticVfxPool.TotalAssetStoreImpactRecycles} cats[C={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Concrete)},W={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Wood)},M={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Metal)},G={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Glass)},D={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Drywall)},S={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Sandbag)},H={BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Combatant)}]");

        bool allShockwavesWired = vfxLib != null &&
            vfxLib.mirzaBlastPrimaryPrefab != null &&
            vfxLib.mirzaBlastSecondaryPrefab != null &&
            vfxLib.mirzaHeavyCoverPrefab != null &&
            vfxLib.vefectsFuelBlastShockwavePrefab != null &&
            vfxLib.vefectsHeavyCoverShockwavePrefab != null;
        bool urpDistortionReady = urpAsset != null && urpAsset.supportsCameraOpaqueTexture && urpAsset.supportsCameraDepthTexture;
        bool allShockKindsSpawned =
            BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaBlastPrimary) > 0 &&
            BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaBlastSecondary) > 0 &&
            BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaHeavyCover) > 0 &&
            BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.VefectsFuelBlast) > 0 &&
            BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.VefectsHeavyCover) > 0;
        Check("AssetStoreShockwaveVfxPool",
            allShockwavesWired &&
            BallisticVfxPool.AssetStoreShockwavePoolCount == BallisticVfxPool.MaxAssetStoreShockwavePoolSlots &&
            urpDistortionReady && asErrorShaders == 0 && allShockKindsSpawned,
            $"wired5={allShockwavesWired} poolSlots={BallisticVfxPool.AssetStoreShockwavePoolCount}/{BallisticVfxPool.MaxAssetStoreShockwavePoolSlots} urpOpaque={urpAsset?.supportsCameraOpaqueTexture} urpDepth={urpAsset?.supportsCameraDepthTexture} spawned={BallisticVfxPool.TotalAssetStoreShockwavesSpawned} recycles={BallisticVfxPool.TotalAssetStoreShockwaveRecycles} kinds[M3={BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaBlastPrimary)},M2={BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaBlastSecondary)},M1={BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.MirzaHeavyCover)},VF={BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.VefectsFuelBlast)},VC={BallisticVfxPool.GetAssetStoreShockwaveSpawns(ShockwaveVfxKind.VefectsHeavyCover)}]");

        bool hqExpWired = vfxLib != null && vfxLib.hqExplosionPrimaryPrefab != null && vfxLib.hqExplosionSecondaryPrefab != null;
        Check("AssetStoreHqExplosionsPool",
            hqExpWired &&
            BallisticVfxPool.AssetStoreHqExplosionPoolCount == BallisticVfxPool.MaxAssetStoreHqExplosionPoolSlots &&
            asErrorShaders == 0 &&
            BallisticVfxPool.TotalAssetStoreHqExplosionsSpawned >= 3,
            $"wired2={hqExpWired} poolSlots={BallisticVfxPool.AssetStoreHqExplosionPoolCount}/{BallisticVfxPool.MaxAssetStoreHqExplosionPoolSlots} spawned={BallisticVfxPool.TotalAssetStoreHqExplosionsSpawned} recycles={BallisticVfxPool.TotalAssetStoreHqExplosionRecycles} shaderErrors={asErrorShaders}");

        // =====================================================================
        // 11. STRESS-TEST DEBRIS & DECAL RING-BUFFER CAPS + AUTOMATIC DESPAWN
        // =====================================================================
        var stressParts = level.GetComponentsInChildren<DestructiblePart>(false)
            .Where(p => p != null && !p.Detached).Take(16).ToList();
        foreach (var sp in stressParts)
        {
            if (sp != null && !sp.Detached)
                sp.TakeDamage(9999f, sp.transform.position, Vector3.forward);
        }
        await WaitFrames(2);
        int peakDebris = BallisticVfxPool.PeakActiveDebris;
        int curDebris = BallisticVfxPool.ActiveDebrisCount;
        int curDecals = BallisticVfxPool.ActiveDecalCount;
        bool capHeld = peakDebris <= BallisticVfxPool.MaxActiveDebrisCap &&
                       curDebris <= BallisticVfxPool.MaxActiveDebrisCap &&
                       curDecals <= BallisticVfxPool.MaxDecalCap &&
                       BallisticVfxPool.TotalDecalsSpawned > 0;
        Check("DebrisAndDecalHardCaps", capHeld,
            $"debrisActive={curDebris} peak={peakDebris}/{BallisticVfxPool.MaxActiveDebrisCap} decalsActive={curDecals}/{BallisticVfxPool.MaxDecalCap} totalDecals={BallisticVfxPool.TotalDecalsSpawned} totalDebris={BallisticVfxPool.TotalDebrisSpawned} totalVfx={BallisticVfxPool.TotalVfxEmitted}");

        int debrisBeforeWait = BallisticVfxPool.ActiveDebrisCount;
        float waitStart = Time.time;
        while (Time.time - waitStart < 5.5f)
            await Task.Delay(100);
        int debrisAfterWait = BallisticVfxPool.ActiveDebrisCount;
        Check("DebrisCleanupDespawn", debrisAfterWait < debrisBeforeWait,
            $"beforeWait={debrisBeforeWait} after5.5s={debrisAfterWait} (cleaned {debrisBeforeWait - debrisAfterWait} fragments)");

        return $"SUMMARY: passed={passed} failed={failed}\n" + string.Join("\n", log);
    }

    static DestructiblePart CreateTestReceiver(string name, Vector3 pos)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.position = pos;
        go.transform.localScale = new Vector3(1.1f, 1.5f, 0.5f);
        var surf = go.AddComponent<BallisticSurface>();
        surf.materialType = BallisticMaterialType.Concrete;
        var part = go.AddComponent<DestructiblePart>();
        part.maxHealth = 1000f;
        part.health = 1000f;
        Physics.SyncTransforms();
        return part;
    }

    static GameObject FindBestPenetrationSample(GameObject root, string prefix)
    {
        GameObject fallback = null;
        foreach (var t in root.GetComponentsInChildren<Transform>(false))
        {
            if (t == null || !t.name.StartsWith(prefix)) continue;
            var col = t.GetComponent<Collider>();
            if (col == null) continue;
            if (fallback == null) fallback = t.gameObject;
            if (col.bounds.min.y > 0.5f) continue;
            Vector3 c = col.bounds.center;
            Vector3 dir = col.bounds.size.x < col.bounds.size.z ? Vector3.right : Vector3.forward;
            float halfSpan = Mathf.Max(col.bounds.extents.x, col.bounds.extents.z) + 0.85f;
            if (!Physics.CheckSphere(c + dir * halfSpan, 0.20f))
                return t.gameObject;
        }
        return fallback;
    }

    static GameObject FindByPrefix(GameObject root, string prefix)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(false))
        {
            if (t != null && t.name.StartsWith(prefix) && t.GetComponent<Collider>() != null)
                return t.gameObject;
        }
        return null;
    }

    static DestructiblePart FindDestructibleByPrefix(GameObject root, string prefix)
    {
        foreach (var p in root.GetComponentsInChildren<DestructiblePart>(false))
        {
            if (p != null && !p.Detached && p.name.StartsWith(prefix))
                return p;
        }
        return null;
    }

    static async Task WaitFrames(int count)
    {
        int target = Time.frameCount + count;
        while (Time.frameCount < target)
            await Task.Delay(16);
    }

    static async Task PrimeCameraFrames(Camera cam, int w, int h)
    {
        var desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 24) { sRGB = true };
        var rt = new RenderTexture(desc);
        var prev = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = prev;
        await WaitFrames(1);
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = prev;
        await WaitFrames(1);
        rt.Release();
        UnityEngine.Object.DestroyImmediate(rt);
    }

    static void CaptureCameraToFile(Camera cam, string relativePath, int w, int h)
    {
        var desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 24) { sRGB = true };
        var rt = new RenderTexture(desc);
        var prev = cam.targetTexture;
        var prevActive = RenderTexture.active;
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        cam.targetTexture = prev;
        RenderTexture.active = prevActive;
        rt.Release();
        UnityEngine.Object.DestroyImmediate(rt);

        string fullPath = System.IO.Path.GetFullPath(relativePath);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath));
        System.IO.File.WriteAllBytes(fullPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }
}
