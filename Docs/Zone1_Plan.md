# Zone 1 Base Map — Plan & Implementation Record

Zone 1 is the greybox base map (buildings and streets only; no vehicles or AI crowds)
for **Rig**, built on the same breakable-object pipeline as `TestArena`.
Source spec: `rig-unity6-blender-spec.md` §5 (GPU Resident Drawer, GPU Occlusion,
Addressables streaming, Titanium-style fog masking). Unity 6000.6.12f1, URP 17.6.0.

## 1. Audit (before this work)

| Item | Finding |
|---|---|
| Active pipeline | `Assets/SourceFiles/Settings/PC_RPAsset.asset` (Quality "PC") -> `PC_Renderer.asset` |
| Addressables | Not installed |
| Scenes | Single scene `Assets/Scenes/TestArena.unity` |
| Forward+ | On (`m_RenderingMode: 2`) |
| SRP Batcher | On |
| GPU Resident Drawer | Off (`m_GPUResidentDrawerMode: 0`) |
| GPU Occlusion Culling | Off |
| Render Graph | Active (no compatibility-mode toggle in URP Global Settings) |
| Fog | TestArena exp^2 density 0.0045: far too thick for 1 km |

Risks carried into the design:

1. `URP_PSXLit.shader` has no `DOTS_INSTANCING_ON` variant, so it cannot use GPU Resident
   Drawer. Zone 1 uses URP Lit.
2. TestArena has ~564 chunks in 36 m and `DestructiblePart` keeps a global static registry
   that is walked on every break. A fully chunked city is not viable. Zone 1 uses tiered
   destruction and per-structure support graphs.
3. `DestructiblePart.Detach` sets `MeshCollider.convex = true` at runtime. With Read/Write
   disabled this fails in player builds. Zone 1 chunks use `BoxCollider`.
4. TestArena marks everything with all static flags (static batching). Static batching
   conflicts with GPU Resident Drawer and with chunks that detach. Zone 1 does not use
   static batching.

## 2. Layout

| Quantity | Value |
|---|---|
| Block | 70 m x 70 m |
| Street | 20 m wide (90 m pitch) |
| Cell | 3 x 3 blocks = 270 m pitch (250 m of blocks + 20 m street) |
| Zone | 3 x 3 cells = 810 m, centred on the origin (WorldData) |
| Buildings | 3-12+ floors at 4 m = 12-48+ m, 12 archetypes (floors 3..14) |

Assumption: the "3x3 additive scene grid" is the 9 cells of the zone. Each cell is
resident in one of three states (Active / Near / Distant) so that only the player's
neighbourhood pays for colliders and breakables.

## 3. Folders and scripts

```
Assets/Levels/Zone1/
  Models/Zone1Kit.fbx  Zone1Kit.json     (Blender output)
  Materials/ Textures/ Prefabs/{Buildings,Props,Windows}/ Civilians/ Data/
  Scenes/WorldData.unity  MapData.unity
  Scenes/Cells/Cell_X_Y_Near.unity  Cell_X_Y_Distant.unity
Assets/SourceFiles/Scripts/World/
  Zone1Layout.cs  CellData.cs  ZoneStreamingManager.cs  ZoneFogController.cs
  DestructibleGroup.cs  CivilianAgent.cs
Assets/Editor/Zone1/
  Zone1RendererSetup.cs  Zone1AddressablesSetup.cs  Zone1ModelPostprocessor.cs
  Zone1KitBuilder.cs  Zone1CivilianBuilder.cs  Zone1MapBuilder.cs  DistantCellBuilder.cs  Zone1Scenes.cs  Zone1BuildAll.cs
ArtSource/Blender/build_zone1.py  generate_zone1_textures.py
AgentScripts/VerifyZone1.cs
```

## 4. Steps

1. **Renderer / project settings** (`Zone1RendererSetup`, idempotent): GPU Resident Drawer
   = Instanced Drawing, GPU Occlusion on, BatchRendererGroup Variants = Keep All, static
   batching off, small-mesh culling off.
2. **Addressables**: install `com.unity.addressables`; group `Zone1_BaseMap`
   (LocalBuildPath / LocalLoadPath, Uncompressed, Pack Separately, Cannot Change Post
   Release); labels `zone1`, `zone1-near`, `zone1-distant`, `zone1-cell-X-Y`; scenes are
   Addressable only (not in Build Settings).
3. **Greybox kit** (`build_zone1.py` -> FBX + JSON -> `Zone1ModelPostprocessor`): block
   slab, street/intersection tiles and 12 building archetypes. Import: Read/Write off, no
   generated colliders, URP Lit materials.
4. **Tiered breakables**
   - Tier 0 (indestructible): ground, streets and **every building** (solid bases and
     upper floors; buildings never break).
   - Tier 1 (chunked): street props (barrels, crates, dumpsters, jersey barriers, sandbags,
     brick walls, bus shelters) - BoxCollider chunks, `DestructiblePart`, `BallisticSurface`,
     grouped by `DestructibleGroup` (per-structure support graph).
   - Tier 2 (windows): about 15% of buildings get one row of breakable glass panes on a
     street-facing facade (`Prefabs/Windows`); a minority by design.
5. **Cell scenes** (`Zone1MapBuilder`, `Tools/Nicholas/Build Zone 1 Base Map`): WorldData
   (lighting, fog, volume, camera, player, streaming manager), MapData (zone-wide ground
   and landmarks), and `Cell_X_Y_Near` scenes.
6. **Distant stripping** (`DistantCellBuilder`): copy each Near cell, keep only
   `MeshFilter` + `MeshRenderer`, shadows off. Props, windows and civilians are removed.
7. **Streaming** (`ZoneStreamingManager`): Addressables additive scene loads with hysteresis;
   the new state loads before the old one unloads.
8. **Fog / horizon** (`ZoneFogController`): linear fog 300-1000 m matched to the sky
   horizon, far clip just past fog end, GPU occlusion for hidden geometry.
9. **Verification** (`VerifyZone1.cs`): batch/draw-call stats, stripping and Read/Write
   audits, chunk budget per cell, Addressables build and load test, ground and glide
   altitude screenshots.

## 5. Budgets / acceptance

- A few hundred batches in the Frame Debugger, not thousands.
- No skyline gap during a 150 m glide; fog fully masks the horizon.
- <= ~1,500 live `DestructiblePart` per Active cell.
- Cell swap with no visible pop.
- Destruction in an Active cell behaves like TestArena (HP tint, shards, collapse).

## 6. Implementation record (completed)

Rebuild everything: `Tools/Nicholas/Zone 1/Build Everything` (menus 1-5 run the steps individually),
after `blender -b --factory-startup --python ArtSource/Blender/build_zone1.py` if the kit changes.
Verify: `unity command script run --file AgentScripts/VerifyZone1.cs --entry VerifyZone1.AuditAssets`
(edit mode, 22 checks) then open `Assets/Levels/Zone1/Scenes/WorldData.unity`, Play, and run
`--entry VerifyZone1.RunAll --timeout 240` (33 checks, writes `Screenshots/zone1/`).

Result: 22/22 asset audit and 33/33 play-mode checks pass (Asset Database play mode script, Vulkan Editor).

| Step | Done |
|---|---|
| 1 Renderer | `PC_RPAsset`: GPU Resident Drawer = Instanced Drawing, GPU Occlusion in cameras on, small-mesh culling 0; BatchRendererGroup Variants = Keep All; static batching off (Standalone); Linux player prefers Vulkan. Forward+, SRP Batcher and Render Graph were already on. |
| 2 Addressables | `com.unity.addressables` 5.0.0; group `Zone1_BaseMap` (Local build/load, Uncompressed, Pack Together By Label, Cannot Change Post Release), 86 entries: MapData, 9 Near + 9 Distant scenes, 22 materials + kit FBX, and the civilian prefabs, pack meshes/materials and humanoid clips (all `zone1-shared` so each is in one bundle, not duplicated per cell; the Near scene bundles are ~0.4 MB each). Built content ~32 MB, mostly the pack and Starter Assets clip FBXs. Only WorldData is in Build Settings. |
| 3 Kit | `build_zone1.py`: 12 building archetypes (L8-14 56x56, W4-10 66x31, M3-9 28x28; 14-58 m) + unit cube/cylinder, all Read/Write off. |
| 4 Breakables | Tier 1: 7 prop prefabs (crate, fuel drum, jersey barrier, sandbags, dumpster, brick wall, bus shelter) built from BoxCollider chunks with per-structure `DestructibleGroup`. Buildings are solid and indestructible. Tier 2: 4 window-row prefabs (3.0 x 2.8 m glass panes, HP 18) placed on 34 of 217 buildings. Bullets/explosions now resolve `IDestructible` (small change in `BallisticsHelper` / `PlayerCombatProjectile`). TestArena behaviour unchanged (groupless parts still use the global registry). |
| 5 Scenes | MapData (2.4 km asphalt + street lines), 9 `Cell_X_Y_Near` (217 buildings, 34 window rows, 405 props, ~2,030 breakable parts total, 176-286 per cell vs budget 1,500, 82 civilians), WorldData. |
| 6 Distant | `DistantCellBuilder`: prefab instances unpacked, props and cores removed, everything except Transform/MeshFilter/MeshRenderer removed, shadows off, probes off. 372 renderers, 0 colliders. |
| 7 Streaming | `ZoneStreamingManager`: Near radius 110 m (+40 m hysteresis); load-before-unload; player is spawned only after the first wave is resident. |
| Textures | `generate_zone1_textures.py` makes 39 PNGs (`_Diffuse`, `_Normal`, `_MetSmoothAO`, 4 m tiles): 8 facade styles (office, brick, curtain wall, apartment x A/B), 2 storefront bases, roof, asphalt, sidewalk. Kit UVs are metric (box projected); Upper has two submeshes (facade + roof/ledge trim). Each building picks a facade and storefront per instance. |
| Civilians | Floreswa Low Poly Character Pack (9 male variants), re-imported as Humanoid so the project's Starter Assets Idle/Walk/Run clips retarget. `Zone1CivilianBuilder` makes `Civilian_*` prefabs (unscaled wrapper + 0.69-scaled model, kinematic capsule, `Combatant` for blood/hit zones, `CivilianAgent`). `CivilianAgent` walks a rectangular loop in the street around its block, pauses, runs away when a civilian nearby is hit, falls over when killed, and disables its skinned mesh beyond 90 m (shadows beyond 35 m). 30-38 per block (up to 380 records per Near cell) stored as spawn records on a `CivilianCrowd`; one director tick spawns pooled characters only within 125 m of the camera, nearest first, 3-5 per tick, never more than 230 alive, and returns them beyond 152 m (a record's position comes from the clock, so respawns look continuous; killed ones stay down for 120 s; the pool trims idle characters to ~40); removed from Distant cells. They walk the sidewalk (block slab, lane width from each block's clear margin), never the road, which is reserved for vehicles. Nine character meshes are baked into one palette material (1 draw each). Animation LOD: full under 38 m, 12 Hz manual to 120 m, off beyond. Melee throws them (`ILaunchable`), hits spray `BloodSplatter` decals and droplets. |
| Traffic and military | `StreetGrid` (8x8 intersection graph), `LaneDriver` (right-hand lanes, Bezier turns), `VehicleBody` (health, wheel spin, pick-up/throw, wreck), `TrafficManager` (pooled; 22 civilian cars and 2+ military patrols kept 110-220 m from the camera, reinforcements when hostile). Wrappers built by `Zone1VehicleBuilder` from the Mobile Optimize low-poly cars and the Military FREE pack (Hummer, Tank) plus the Awbme military truck. `ZoneAlert`: any player shot, any damage the player deals to someone, a grabbed or thrown vehicle or an explosion raises a 0-100 alert that decays at 1.4/s; above 25 military vehicles go hostile, route toward the player along the streets, keep hunting while they have line of sight and the player is within 380 m, and fire (Hummer/truck MG bursts, tank cannon with a blast). `CarGrabber` (Z): pick up any car or the Hummer (not the tank or truck), carry overhead, throw; a thrown vehicle explodes on impact (`Blast`, 350+ damage, launches people). Checks: `AgentScripts/VerifyVehicles.cs`. |
| Soldiers and helicopters | `SoldierAgent` (Low Poly Soldiers demo: generic rig with the idle/run/shoot clips; walks the street grid with `LaneDriver` at the road edge, squads share one route via `Squad`; hostile: runs toward the player, stops with line of sight, fires 3-5 round bursts, killable/launchable, pooled by `SoldierManager`: 3 patrol squads, 28 cap, reinforcement squads every 9 s while hostile). Transports: military trucks carry 4 soldiers and unload when they engage; the transport helicopter hovers over a street ~75 m from the player and drops a squad. `HelicopterAgent` + `AirTraffic` (Low Poly Helicopters pack, URP palette material): Attack (Heli_3; patrols at 75 m, when hostile orbits the player at 58 m with MG bursts and rockets), Transport (Heli_2), Heavy (Heli_1 skycrane, ambient at ~140 m). All can be shot down: they spiral, explode (`Blast`), burn out and are removed; replaced after 40-60 s. Checks: `AgentScripts/VerifyAir.cs`. |
| 8 Fog | Linear 300-1000 m, colour matched to the SkyDay horizon, far clip 1150 m. |

Deviations from the original plan:
- Two streaming states (Near / Distant) instead of three; Near is the full-fidelity state.
- No `Zone1Bootstrap`; its job lives in `ZoneStreamingManager`.
- Buildings are solid (no chunked bases, no `BreakableShell`) per the user's direction; only some windows and the street props break.
- Civilians were out of scope in the original spec ("no AI crowds yet") and were added on request.
- Pack Together By Label instead of Pack Separately (see Step 2).

Known limits / follow-ups:
- GPU Resident Drawer needs Vulkan/D3D; on an OpenGL Core Editor it is silently off. On Vulkan the verifier measured
  3,603 -> 681 draw calls at 150 m altitude (GRD off -> on).
- Civilians are skinned (no GPU Resident Drawer) but one draw each; the live cap is 230.
- Frame times (Editor, Vulkan, 160 civilians): CPU main 1.8 ms, GPU 5 ms steady; worst cell-swap frame 19 ms (was ~60 ms before spawn records, pooling and one-at-a-time cell swaps). Probe: `AgentScripts/Zone1Perf.cs`. They only use the 9 male models and have no weapons or AI beyond walking/panicking.
- Shadow distance stays at 50 m (shared with TestArena); Distant cells cast no shadows.
- Building ledges are visual only (no colliders). Roof colliders include the 0.6 m parapet cap (a mismatch here once
  left players standing inside the roof).
- `URP_PSXLit.shader` has no DOTS instancing variant, so Zone 1 uses URP Lit.
