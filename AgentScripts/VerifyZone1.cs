using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// Zone 1 verification.
///   Edit mode : unity command script run --file AgentScripts/VerifyZone1.cs --entry VerifyZone1.AuditAssets
///   Play mode : open Assets/Levels/Zone1/Scenes/WorldData.unity, press Play, then
///               unity command script run --file AgentScripts/VerifyZone1.cs --entry VerifyZone1.RunAll --timeout 240
public static class VerifyZone1
{
    static readonly StringBuilder log = new StringBuilder();
    static int passed, failed;
    static void Check(string name, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}");
    }

    // ------------------------------------------------------------------ edit-mode audit
    public static string AuditAssets()
    {
        log.Clear(); passed = failed = 0;
        var fbx = (ModelImporter)AssetImporter.GetAtPath(Zone1KitBuilder.FbxPath);
        Check("FBX Read/Write disabled", fbx != null && !fbx.isReadable, "isReadable=" + (fbx != null ? fbx.isReadable.ToString() : "n/a"));
        Check("FBX no generated colliders", fbx != null && !fbx.addCollider, "addCollider=" + (fbx != null ? fbx.addCollider.ToString() : "n/a"));
        var meshes = AssetDatabase.LoadAllAssetsAtPath(Zone1KitBuilder.FbxPath).OfType<Mesh>().ToArray();
        Check("Kit meshes not readable", meshes.Length == 26 && meshes.All(m => !m.isReadable), "meshes=" + meshes.Length);

        var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(Zone1RendererSetup.PcRpAsset);
        var so = new SerializedObject(rp);
        Check("SRP Batcher on", so.FindProperty("m_UseSRPBatcher").intValue == 1, "");
        Check("GPU Resident Drawer = Instanced Drawing", so.FindProperty("m_GPUResidentDrawerMode").intValue == 1, "mode=" + so.FindProperty("m_GPUResidentDrawerMode").intValue);
        Check("GPU Occlusion in cameras", so.FindProperty("m_GPUResidentDrawerEnableOcclusionCullingInCameras").intValue == 1, "");
        Check("BatchRendererGroup variants = KeepAll", EditorGraphicsSettings.batchRendererGroupShaderStrippingMode == BatchRendererGroupStrippingMode.KeepAll, EditorGraphicsSettings.batchRendererGroupShaderStrippingMode.ToString());
        var rd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Zone1RendererSetup.PcRenderer);
        Check("Forward+ renderer", new SerializedObject(rd).FindProperty("m_RenderingMode").intValue == 2, "");

        var ps = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
        var arr = ps.FindProperty("m_BuildTargetBatching");
        bool staticOff = false;
        for (int i = 0; i < arr.arraySize; i++)
        {
            var e = arr.GetArrayElementAtIndex(i);
            if (e.FindPropertyRelative("m_BuildTarget").stringValue == "Standalone") staticOff = !e.FindPropertyRelative("m_StaticBatching").boolValue;
        }
        Check("Static batching off (Standalone)", staticOff, "");

        var settings = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.GetSettings(false);
        var group = settings != null ? settings.FindGroup(Zone1AddressablesSetup.GroupName) : null;
        Check("Addressables group Zone1_BaseMap", group != null, group != null ? group.entries.Count + " entries" : "missing");
        if (group != null)
        {
            var bs = group.GetSchema<UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema>();
            Check("Group compression Uncompressed", bs.Compression == UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema.BundleCompressionMode.Uncompressed, bs.Compression.ToString());
            Check("Group local build/load paths", bs.BuildPath.GetName(settings) == "Local.BuildPath" && bs.LoadPath.GetName(settings) == "Local.LoadPath", bs.BuildPath.GetName(settings) + " / " + bs.LoadPath.GetName(settings));
            int matCount = System.IO.Directory.GetFiles(Zone1KitBuilder.MatDir, "*.mat").Length;
            Check("Entries: MapData + 18 cells + materials + kit FBX + civilian prefabs", group.entries.Count == 19 + matCount + 1 + Zone1CivilianBuilder.SharedAssets().Count(), $"entries={group.entries.Count} materials={matCount}");
        }
        var build = EditorBuildSettings.scenes.Select(s => s.path).ToArray();
        Check("Only WorldData (+TestArena) in Build Settings", build.All(p => !p.Contains("/Zone1/") || p == Zone1MapBuilder.WorldPath), string.Join(", ", build));

        int batchingStatic = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Zone1KitBuilder.BuildingDir, Zone1KitBuilder.PropDir, Zone1KitBuilder.WindowDir }))
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject).HasFlag(StaticEditorFlags.BatchingStatic)) batchingStatic++;
        }
        Check("No BatchingStatic on Zone 1 prefabs", batchingStatic == 0, "count=" + batchingStatic);
        // buildings are solid: no breakable components on any building prefab
        int breakableInBuildings = 0, bldgCount = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Zone1KitBuilder.BuildingDir }))
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)); bldgCount++;
            breakableInBuildings += go.GetComponentsInChildren<DestructiblePart>(true).Length;
            foreach (var bs in go.GetComponentsInChildren<BallisticSurface>(true)) if (!bs.isIndestructible) breakableInBuildings++;
        }
        Check("Buildings are solid (no breakable parts)", bldgCount == 12 && breakableInBuildings == 0, $"buildings={bldgCount} breakable={breakableInBuildings}");
        Check("Window row prefabs (glass only)", System.IO.Directory.GetFiles(Zone1KitBuilder.WindowDir, "*.prefab").Length >= 3, "rows=" + System.IO.Directory.GetFiles(Zone1KitBuilder.WindowDir, "*.prefab").Length);
        Check("Legacy chunk-ring prefabs removed", !AssetDatabase.IsValidFolder(Zone1KitBuilder.ChunkDir), "");
        int missingTex = 0, texMats = 0;
        foreach (var f in System.IO.Directory.GetFiles(Zone1KitBuilder.MatDir, "Z1_*.mat"))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(f.Replace('\\', '/'));
            if (m.name == "Z1_Line" || m.name == "Z1_Glass" || m.name == "Z1_Crate" || m.name == "Z1_Drum" || m.name == "Z1_Jersey" || m.name == "Z1_Sandbag" || m.name == "Z1_Dumpster" || m.name == "Z1_Brick" || m.name == "Z1_Steel") continue;
            texMats++;
            if (m.GetTexture("_BaseMap") == null || m.GetTexture("_BumpMap") == null || m.GetTexture("_MetallicGlossMap") == null) missingTex++;
        }
        Check("Facade/ground materials carry Diffuse+Normal+MetSmoothAO", texMats >= 13 && missingTex == 0, $"textured={texMats} missing={missingTex}");
        var up = AssetDatabase.LoadAssetAtPath<GameObject>(Zone1KitBuilder.BuildingPrefabPath("L12")).transform.Find("Upper");
        Check("Upper mesh has 2 submeshes (facade + roof/trim) and 2 materials", up.GetComponent<MeshFilter>().sharedMesh.subMeshCount == 2 && up.GetComponent<MeshRenderer>().sharedMaterials.Length == 2, "");
        var nrm = (TextureImporter)AssetImporter.GetAtPath(Zone1KitBuilder.TexDir + "/Office_A_Normal.png");
        Check("Texture import: normal map, mipmaps, Read/Write off", nrm != null && nrm.textureType == TextureImporterType.NormalMap && nrm.mipmapEnabled && !nrm.isReadable, "");

        // collider tops must match the visible roof (a 0.6 m parapet cap once left players standing inside the roof)
        int roofBad = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Zone1KitBuilder.BuildingDir }))
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            var upT = go.transform.Find("Upper");
            float vis = upT.GetComponent<MeshFilter>().sharedMesh.bounds.max.y;
            float col = upT.GetComponents<BoxCollider>().Max(c => c.center.y + c.size.y * 0.5f);
            if (Mathf.Abs(vis - col) > 0.05f) roofBad++;
        }
        Check("Roof colliders match visible roof height", roofBad == 0, "mismatched=" + roofBad);
        log.AppendLine($"== {passed} passed, {failed} failed ==");
        return log.ToString();
    }

    // ------------------------------------------------------------------ play-mode run
    static async Task WaitFrames(int n)
    {
        int target = Time.frameCount + n;
        while (Time.frameCount < target) await Task.Delay(16);
    }

    static IEnumerable<Scene> LoadedScenes()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++) yield return SceneManager.GetSceneAt(i);
    }

    static async Task<bool> WaitFor(Func<bool> cond, float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) { if (cond()) return true; await Task.Delay(50); }
        return cond();
    }

    static string Stats() =>
        $"drawCalls={UnityStats.drawCalls} setPass={UnityStats.setPassCalls} tris={UnityStats.triangles} shadowCasters={UnityStats.shadowCasters}";

    public static async Task<string> RunAll()
    {
        log.Clear(); passed = failed = 0;
        if (!Application.isPlaying) return "ERROR: open WorldData.unity and enter Play Mode first";
        var mgr = UnityEngine.Object.FindAnyObjectByType<ZoneStreamingManager>();
        if (mgr == null) return "ERROR: no ZoneStreamingManager in the scene";

        bool ready = await WaitFor(() => mgr.Ready, 90f);
        Check("Streaming ready (all 9 cells resident, player activated)", ready, $"near={mgr.NearCount} distant={mgr.DistantCount}");
        var player = UnityEngine.Object.FindObjectsByType<Combatant>().FirstOrDefault(c => c.isPlayer);
        Check("Player spawned after streaming", player != null && player.gameObject.activeInHierarchy, player != null ? player.transform.position.ToString() : "none");
        await WaitFrames(30);

        // ---- fog / camera
        var cam = Camera.main;
        Check("Linear horizon fog", RenderSettings.fog && RenderSettings.fogMode == FogMode.Linear && RenderSettings.fogEndDistance >= 900f, $"start={RenderSettings.fogStartDistance} end={RenderSettings.fogEndDistance}");
        Check("Camera far clip just past fog end", cam != null && cam.farClipPlane >= RenderSettings.fogEndDistance && cam.farClipPlane <= RenderSettings.fogEndDistance + 300f, "far=" + (cam != null ? cam.farClipPlane : 0));

        // ---- GPU stack at runtime
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        Check("Active URP asset has GPU Resident Drawer", urp != null && urp.gpuResidentDrawerMode == GPUResidentDrawerMode.InstancedDrawing, urp != null ? urp.gpuResidentDrawerMode.ToString() : "no URP asset");

        // ---- Distant / Near audits
        var distant = LoadedScenes().Where(s => s.name.EndsWith("_Distant")).ToList();
        var near = LoadedScenes().Where(s => s.name.EndsWith("_Near")).ToList();
        Check("Cell scenes resident = 9", distant.Count + near.Count == 9, $"near={near.Count} distant={distant.Count}");
        int badComp = 0, badShadow = 0, distRenderers = 0, colliders = 0, nonReadable = 0, readable = 0;
        foreach (var s in distant)
            foreach (var r in s.GetRootGameObjects())
                foreach (var c in r.GetComponentsInChildren<Component>(true))
                {
                    if (c is Transform || c is MeshFilter) { if (c is MeshFilter mf && mf.sharedMesh != null) { if (mf.sharedMesh.isReadable) readable++; else nonReadable++; } continue; }
                    if (c is MeshRenderer mr) { distRenderers++; if (mr.shadowCastingMode != ShadowCastingMode.Off) badShadow++; continue; }
                    badComp++;
                    if (c is Collider) colliders++;
                }
        Check("Distant cells: only MeshFilter + MeshRenderer", distant.Count > 0 && badComp == 0, $"extraComponents={badComp} colliders={colliders} renderers={distRenderers}");
        Check("Distant cells: shadows disabled", distant.Count > 0 && badShadow == 0, "shadowCasters=" + badShadow);
        Check("Distant cells: meshes Read/Write disabled", readable == 0, $"readable={readable} nonReadable={nonReadable}");
        var budget = mgr.layout != null ? mgr.layout.chunkBudgetPerCell : 1500;
        foreach (var s in near)
        {
            int parts = s.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<DestructiblePart>(true).Length);
            Check("Near cell chunk budget " + s.name, parts <= budget && parts > 0, $"{parts} <= {budget}");
        }

        // ---- streaming transition: move the target to a corner cell, watch coverage
        var dummy = new GameObject("VerifyTarget");
        dummy.transform.position = player != null ? player.transform.position : new Vector3(45, 0, 45);
        var originalTarget = mgr.target;
        mgr.target = dummy.transform;
        dummy.transform.position = Zone1Grid.CellCenter(2, 2);
        bool coverageOk = true;
        float end = Time.realtimeSinceStartup + 25f;
        while (Time.realtimeSinceStartup < end)
        {
            await Task.Delay(40);
            for (int cy = 0; cy < 3; cy++)
                for (int cx = 0; cx < 3; cx++)
                {
                    string prefix = Zone1Grid.CellName(cx, cy) + "_";
                    int n = LoadedScenes().Count(s => s.isLoaded && s.name.StartsWith(prefix));
                    if (n < 1) coverageOk = false;
                }
            if (mgr.GetState(2, 2) == ZoneStreamingManager.CellState.Near && !mgr.AnyBusy) break;
        }
        Check("Corner cell (2,2) became Near", mgr.GetState(2, 2) == ZoneStreamingManager.CellState.Near, "state=" + mgr.GetState(2, 2));
        Check("Centre cell (1,1) returned to Distant", await WaitFor(() => mgr.GetState(1, 1) == ZoneStreamingManager.CellState.Distant && !mgr.AnyBusy, 20f), "state=" + mgr.GetState(1, 1));
        Check("No coverage hole during cell swaps (every cell always has a scene loaded)", coverageOk, "");

        // return to spawn
        dummy.transform.position = new Vector3(45f, 0f, 45f);
        await WaitFor(() => mgr.GetState(1, 1) == ZoneStreamingManager.CellState.Near && !mgr.AnyBusy, 25f);
        await WaitFrames(40);
        Check("Centre cell Near again at spawn", mgr.GetState(1, 1) == ZoneStreamingManager.CellState.Near, "");

        // ---- buildings are solid: bullets must NOT find anything destructible on a building
        var bases = UnityEngine.Object.FindObjectsByType<BallisticSurface>().Where(b => b.name == "Base" && b.GetComponent<Collider>() != null)
            .OrderBy(b => (b.transform.position - new Vector3(45, 0, 45)).sqrMagnitude).ToList();
        Check("Building bases present in Near cells", bases.Count > 0, "count=" + bases.Count);
        int solid = 0, tested = 0;
        foreach (var bb in bases.Take(30))
        {
            var col = bb.GetComponent<Collider>(); Vector3 c = col.bounds.center; c.y = col.bounds.min.y + 1.6f;
            foreach (var d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                Vector3 o = c + d * 36f;
                if (Physics.Raycast(o, -d, out var h2, 80f, ~0, QueryTriggerInteraction.Ignore) && h2.collider == col)
                {
                    tested++;
                    BallisticsHelper.FireBullet(o, -d, 90f, 400f, 1.5f, ~0, null, 1.0f, 10f, false);
                    if (h2.collider.GetComponentInParent<IDestructible>() == null && col.enabled && bb.isIndestructible) solid++;
                    break;
                }
            }
        }
        Check("Shooting building walls never breaks them", tested > 0 && solid == tested, $"tested={tested} solid={solid}");
        Check("No DestructiblePart anywhere under a building", bases.All(b => b.transform.parent.GetComponentsInChildren<DestructiblePart>(true).Length == 0), "");

        // ---- breakable storefront windows (a minority of buildings only)
        var panes = UnityEngine.Object.FindObjectsByType<DestructiblePart>().Where(p => p.name.StartsWith("Window_")).ToList();
        int nearBuildings = bases.Count;
        int rows = panes.Select(p => p.group).Distinct().Count();
        Check("Windows exist but are a minority", panes.Count > 0 && rows <= Mathf.CeilToInt(nearBuildings * 0.30f), $"paneRows={rows} panes={panes.Count} buildings={nearBuildings} (<=30% of buildings)");
        var pane = panes.OrderBy(p => (p.transform.position - new Vector3(45, 0, 45)).sqrMagnitude).FirstOrDefault();
        if (pane != null)
        {
            var grp = pane.group; int before = grp.LiveCount;
            Vector3 n = pane.transform.parent.forward;
            Vector3 po = pane.transform.position + n * 5f;
            BallisticsHelper.FireBullet(po, -n, 30f, 145f, 1.5f, ~0, null, 0.4f, 10f, false);
            await WaitFrames(3);
            Check("A bullet breaks a window pane", grp.LiveCount < before, $"live {before} -> {grp.LiveCount}");
        }

        // ---- civilians (Low Poly Character Pack): a real crowd, one shared material, animated, cheap, shootable, launchable by melee
        await WaitFor(() => CivilianCrowd.Pending == 0 && CivilianAgent.All.Count >= 60, 25f);
        var civs = CivilianAgent.All.ToList();
        Check("Civilians spawned in Near cells (staggered reveal finished)", civs.Count >= 60 && civs.Count <= CivilianCrowd.LiveCap + 6, "count=" + civs.Count + " pending=" + CivilianCrowd.Pending);
        Check("Civilians use humanoid animators with valid avatars", civs.All(c => c.animator != null && c.animator.avatar != null && c.animator.avatar.isHuman && c.animator.isHuman), "");
        Check("Civilians have a Combatant + hit capsule", civs.All(c => c.GetComponent<Combatant>() != null && c.hitCapsule != null && c.hitCapsule.enabled), "");
        // sidewalks only: every route point lies inside a block slab (|local| < 35 m from its centre, blocks sit on a 90 m pitch) at slab height
        int offWalk = 0; float worstInset = 99f;
        foreach (var c in civs)
            foreach (var rp in c.route)
            {
                float lx = rp.x - Mathf.Round(rp.x / 90f) * 90f, lz = rp.z - Mathf.Round(rp.z / 90f) * 90f;
                float inset = 35f - Mathf.Max(Mathf.Abs(lx), Mathf.Abs(lz));
                worstInset = Mathf.Min(worstInset, inset);
                if (inset < 0.5f || Mathf.Abs(rp.y - 0.15f) > 0.02f) offWalk++;
            }
        Check("Civilians walk on the sidewalk, never in the road", offWalk == 0, $"offSidewalkPoints={offWalk} closestToKerb={worstInset:F2} m");
        int standingInRoad = civs.Count(c => c.Current != CivilianAgent.State.Flying && Mathf.Abs(c.transform.position.y - 0.15f) > 0.3f && c.Current != CivilianAgent.State.Down);
        Check("No civilian is standing at road level", standingInRoad == 0, "count=" + standingInRoad);
        Check("Civilians are pooled and reused across cell swaps", CivilianPool.Reused > 0, $"created={CivilianPool.Created} reused={CivilianPool.Reused}");
        var sharedMat = civs[0].GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial;
        Check("Every civilian renders with ONE shared single-submesh material", civs.All(c => { var r = c.GetComponentInChildren<SkinnedMeshRenderer>(); return r.sharedMaterials.Length == 1 && r.sharedMaterial == sharedMat && r.sharedMesh.subMeshCount == 1; }), "material=" + sharedMat.name);
        // the walker with the most neighbours within the panic radius, so the panic check is meaningful
        var walker = civs.Where(c => !c.loiter && c.Current == CivilianAgent.State.Walk)
            .OrderByDescending(c => civs.Count(o => o != c && (o.transform.position - c.transform.position).sqrMagnitude < 25f * 25f)).FirstOrDefault();
        if (walker != null)
        {
            Vector3 p0 = walker.transform.position; await WaitFrames(60);
            float moved = (walker.transform.position - p0).magnitude;
            Check("A civilian walks", moved > 0.2f || walker.Current == CivilianAgent.State.Pause, $"moved={moved:F2} m in 60 frames");
            var smr = walker.GetComponentInChildren<SkinnedMeshRenderer>();
            float h = smr.bounds.size.y;
            Check("Civilian is a plausible adult height (1.5-2.1 m)", h > 1.5f && h < 2.1f, $"skinned bounds height={h:F2}");
            var cb = walker.GetComponent<Combatant>(); float hp0 = cb.health;
            Vector3 aim = walker.transform.position + Vector3.up * 1.2f; Vector3 dir = new Vector3(0.7f, 0f, 0.7f).normalized;
            int decals0 = BloodSplatter.TotalSpawned;
            BallisticsHelper.FireBullet(aim - dir * 6f, dir, 20f, 30f, 1.5f, ~0, null, 0.4f, 10f, false);
            await WaitFrames(3);
            Check("Bullet damages a civilian (Combatant path)", cb.health < hp0, $"hp {hp0} -> {cb.health}");
            Check("A hit splatters blood decals on nearby surfaces", BloodSplatter.TotalSpawned > decals0, $"decals {decals0} -> {BloodSplatter.TotalSpawned}");
            int others = civs.Count(c => c != walker && c.Current == CivilianAgent.State.Panic);
            Check("Nearby civilians panic when one is hit", others > 0, "panicking=" + others);
            BallisticsHelper.FireBullet(aim - dir * 6f, dir, 20f, 400f, 1.5f, ~0, null, 0.4f, 10f, false);
            await WaitFrames(40);
            Check("Killed civilian falls over", !cb.Alive && walker.Current == CivilianAgent.State.Down && walker.animator.enabled == false, "");
        }
        // melee launch: thrown several metres through the air, then lies down
        var victim = civs.Where(c => c.Current != CivilianAgent.State.Down && c.gameObject.activeInHierarchy && c.GetComponent<Combatant>().Alive)
            .OrderBy(c => (c.transform.position - new Vector3(45, 0, 45)).sqrMagnitude).Skip(4).FirstOrDefault();
        if (victim != null)
        {
            Vector3 start = victim.transform.position; float peak = start.y; int dec1 = BloodSplatter.TotalSpawned;
            Vector3 best = Vector3.forward; float bestFree = -1f;
            for (int a = 0; a < 8; a++)
            {
                var d = Quaternion.Euler(0, a * 45f, 0) * Vector3.forward;
                float free = Physics.Raycast(start + Vector3.up, d, out var fh, 40f, ~(1 << 2), QueryTriggerInteraction.Ignore) ? fh.distance : 40f;
                if (free > bestFree) { bestFree = free; best = d; }
            }
            victim.GetComponent<Combatant>().TakeDamage(240f, null, start + Vector3.up, Vector3.forward);
            ((ILaunchable)victim).Launch(best * 21f + Vector3.up * 9f);
            for (int f = 0; f < 90; f++) { await Task.Yield(); peak = Mathf.Max(peak, victim.transform.position.y); }
            float far = Vector3.Distance(new Vector3(start.x, 0, start.z), new Vector3(victim.transform.position.x, 0, victim.transform.position.z));
            Check("Melee launches a civilian through the air", peak > start.y + 1.5f && far > Mathf.Min(10f, bestFree - 2f), $"peak={peak - start.y:F1} m up, travelled {far:F1} m (free run {bestFree:F0} m)");
            await WaitFor(() => victim.Current == CivilianAgent.State.Down, 5f);
            Check("Launched civilian lands and lies down", victim.Current == CivilianAgent.State.Down, "state=" + victim.Current);
            Check("Launch sprays blood", BloodSplatter.TotalSpawned > dec1, $"decals {dec1} -> {BloodSplatter.TotalSpawned}");
        }

        // ---- tier-1 prop
        var crate = UnityEngine.Object.FindObjectsByType<DestructiblePart>().Where(p => p.name.StartsWith("Crate_") && p.group != null)
            .OrderBy(p => (p.transform.position - new Vector3(45, 0, 45)).sqrMagnitude).FirstOrDefault();
        Check("Tier-1 prop chunk has per-structure group", crate != null && crate.group != null, crate != null ? crate.name : "none");
        if (crate != null)
        {
            var g = crate.group; int before = g.LiveCount;
            crate.TakeDamage(500f, crate.transform.position, Vector3.forward);
            await WaitFrames(3);
            Check("Prop chunk breaks and sheds debris", g.LiveCount < before, $"live {before} -> {g.LiveCount}");
        }

        // ---- rendering stats + screenshots
        {
            var ots = cam != null ? cam.GetComponent<OverShoulderCamera>() : null;
            if (ots != null) ots.enabled = false;
            if (player != null) player.gameObject.SetActive(false);
            var rig = UnityEngine.Object.FindAnyObjectByType<ZoneFogController>();

            void Shot(string file, Vector3 pos, Vector3 look)
            {
                cam.transform.position = pos; cam.transform.rotation = Quaternion.LookRotation((look - pos).normalized, Vector3.up);
                var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { };
                var prev = cam.targetTexture; cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                cam.targetTexture = prev; RenderTexture.active = null; rt.Release();
                var full = System.IO.Path.GetFullPath("Screenshots/zone1/" + file);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
                System.IO.File.WriteAllBytes(full, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex); UnityEngine.Object.Destroy(rt);
            }

            // ground view down the street
            dummy.transform.position = new Vector3(45f, 1.6f, 45f);
            Vector3 eye = new Vector3(45f, 1.7f, -60f);
            if (cam != null) { cam.transform.position = eye; cam.transform.rotation = Quaternion.LookRotation(Vector3.forward); }
            await WaitFrames(20);
            string ground = Stats(); long groundSetPass = UnityStats.setPassCalls;
            if (cam != null) Shot("ground_street.png", eye, new Vector3(45f, 8f, 300f));
            Check("Ground-view SRP-Batcher SetPass calls < 200", groundSetPass > 0 && groundSetPass < 200, ground);

            // 150 m glide altitude: skyline of Distant cells masked by fog
            Vector3 high = new Vector3(45f, 150f, -330f);
            if (cam != null) { cam.transform.position = high; cam.transform.rotation = Quaternion.LookRotation((new Vector3(45f, 20f, 400f) - high).normalized); }
            await WaitFrames(20);
            string glide = Stats(); long glideSetPass = UnityStats.setPassCalls;
            if (cam != null) Shot("glide_150m_skyline.png", high, new Vector3(45f, 20f, 400f));
            if (cam != null) Shot("glide_150m_overview.png", new Vector3(-500f, 150f, -500f), new Vector3(0f, 20f, 0f));
            Check("Glide-altitude SRP-Batcher SetPass calls < 200", glideSetPass > 0 && glideSetPass < 200, glide);

            // GRD: only meaningful on APIs with the raw-buffer path (Vulkan / D3D); OpenGL Core cannot run it.
            bool grdCapable = SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLCore && SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3;
            log.AppendLine($"[INFO] graphics API = {SystemInfo.graphicsDeviceType}; GPU Resident Drawer capable = {grdCapable}");
            if (urp != null && grdCapable)
            {
                var before = urp.gpuResidentDrawerMode;
                urp.gpuResidentDrawerMode = GPUResidentDrawerMode.Disabled;
                await WaitFrames(40);
                string off = Stats(); long offDc = UnityStats.drawCalls;
                urp.gpuResidentDrawerMode = before;
                await WaitFrames(40);
                string on = Stats(); long onDc = UnityStats.drawCalls;
                log.AppendLine($"[INFO] glide altitude GRD off: {off}");
                log.AppendLine($"[INFO] glide altitude GRD on : {on}");
                Check("GPU Resident Drawer reduces draw calls", onDc < offDc, $"on={onDc} off={offDc}");
            }
            else log.AppendLine("[SKIP] GRD on/off comparison: run the Editor with -force-vulkan (OpenGL Core has no raw-buffer path; SRP Batcher fallback measured above)");
            if (ots != null) ots.enabled = true;
            if (player != null) player.gameObject.SetActive(true);
        }
        mgr.target = originalTarget != null ? originalTarget : (player != null ? player.transform : null);
        UnityEngine.Object.Destroy(dummy);

        log.AppendLine($"== {passed} passed, {failed} failed ==");
        System.IO.Directory.CreateDirectory("Screenshots/zone1");
        System.IO.File.WriteAllText("Screenshots/zone1/verification.txt", log.ToString());
        return log.ToString();
    }
}
