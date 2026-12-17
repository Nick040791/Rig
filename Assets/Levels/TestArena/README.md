# TestArena — tactical arena test level (Unity)

Small symmetric arena for the TPP shooter, built in Blender and exported to Unity.
Open `Assets/Scenes/TestArena.unity` and press Play: `DuelDirector` spawns the
player and bot at opposite ends (29.6 m apart), score limit 5 — same wiring as
`TacticalDuel`, so it plays as a 1v1 duel immediately.

## Layout (36 x 36 m, rotationally symmetric)

- **Spawn yards** (blue south / red north pads): sandbag lines, low walls and crates
  shield each spawn; single centre gate in the yard wall.
- **Centre ring:** centre block, pinwheel low walls, diagonal jersey barriers and
  pillars — close-quarters mid fight.
- **Breach doorways:** gaps with lintels in the east/west divider walls (x = ±11.5).
- **Flank corridors** along both side walls with alternating low cover.
- **Corner platforms** (SE + NW): 2.4 m raised decks with stairs, top-edge cover
  and a crate — vertical sightlines over the yard walls.
- **Cover types:** 1.15 m low walls (crouch/stand cover), jersey barriers, crate
  stacks, barrels, sandbag lines, 2.6 m pillars.

## Files

| File | What |
|---|---|
| `ArtSource/Blender/TestArena.blend` | Editable Blender source |
| `ArtSource/Blender/build_test_arena.py` | Procedural build script (source of truth) |
| `ArtSource/Blender/render_test_arena_previews.py` | Preview renderer |
| `ArtSource/Blender/TestArena_Preview_Top.png` / `_Hero.png` / `_PlayerView.png` | Layout previews |
| `ArtSource/Blender/Exports/TestArena.glb` | GLB export (viewers/web) |
| `Assets/Levels/TestArena/Models/TestArena.fbx` | Unity FBX (157 meshes) |
| `Assets/Levels/TestArena/Materials/*.mat` | URP Lit materials (15) |
| `Assets/Editor/TestArenaBuilder.cs` | Menu **Tools/Nicholas/Build Test Arena (Blender FBX)** — rebuilds the scene |
| `Assets/Scenes/TestArena.unity` | Playable scene (472 destructible chunks with colliders; ground/decals indestructible) |
| `Assets/SourceFiles/Scripts/Combat/DestructiblePart.cs` | Runtime chunk health/break-off/collapse logic (played by `PlayerCombat` + `BotBrain` hits) |

Stats: 13,372 tris, 7,000 verts, 15 materials, 0 textures. Static flags set for
batching. Model bounds are 60 x 60 m including the outside apron.

## Destructibles

Every destructible is built in Blender from **closed solid blocks**
(`build_test_arena.py`): two-wythe walls with staggered joints, crate
quadrants, pillar/tower drums, barrel rings, platform columns + trim tiles,
jersey sections. Each block is one chunk in Unity (`TestArenaBuilder` attaches
a `DestructiblePart` per block) — blow off an outer block and the solid block
behind it is exposed and itself destructible, so you demolish inward layer by
layer. The ground slab, apron, plaza, markings and spawn pads stay whole.
Each block has HP by type —
crates 34, barrels 26, sandbags 65, jerseys 130, cover walls ~150-160, wall
segments ~300, platform chunks 380 — and weapon hits apply at 0.4x weapon
damage (P90 ≈ 42/hit). A shot hits one specific chunk, so damage opens
specific holes/segments rather than destroying whole objects.

- Hits chip the chunk (debris flecks, darkening tint in 3 stages).
- At 0 HP the chunk **shatters into solid box shards** (10-20 smaller tumbling
  pieces scaled to the chunk, closed geometry) and the chunk itself is
  destroyed, so nothing whole remains. Shards spawn clamped above the slab,
  and a rescue script puts any piece that tunnels under the slab back on top;
  pieces vanish after ~4 s.
- Neighbouring blocks of a blown-out chunk get a darkened exposed face
  (scorch/dust) and stay fully destructible.
- **Stability is connectivity to the ground.** Chunks are nodes in a touching
  graph (1,280 adjacency edges at build); grounded chunks touch the slab/
  indestructible meshes. A chunk holds while any path through touching chunks
  reaches a grounded chunk — so bridged pieces hold: a breach lintel hangs
  from its intact half when the wall chunk under the other half is shot out.
  When a component loses its last path to the ground (e.g. the lower crate
  fully destroyed), it is disconnected and **gravity** takes over: every
  chunk in the component becomes a rigidbody and falls. While connected,
  chunks are static and gravity does not act on them.
- Blocks are solid throughout (no hollow interiors). Collapsed blocks keep
  their shape as rubble and shrink away after 20 s.
- Block sizes are tunable in `build_test_arena.py` (segment lengths in
  `seg_wall`/`crate`/`pillar`/`platform`); 564 chunks at current settings.
  Falling chunks switch to convex colliders.

Known limits: barrels don't explode (yet), no per-chunk crack textures (subtle
tint stages only), and rubble eventually shrinks/despawns to keep physics cheap.

## Rebuild

```bash
blender -b --factory-startup --python ArtSource/Blender/build_test_arena.py
blender -b ArtSource/Blender/TestArena.blend \
  --python ArtSource/Blender/render_test_arena_previews.py
# FBX/GLB exports and QA via blender-skills (blender-core runner):
python3 ~/.orca/bots/blender/skills/blender-core/scripts/run_in_blender.py \
  --blend ArtSource/Blender/TestArena.blend --tool qa_check --require-pass
python3 ~/.orca/bots/blender/skills/blender-core/scripts/run_in_blender.py \
  --blend ArtSource/Blender/TestArena.blend --tool export_asset \
  -- --preset unity --collection TestArena --no-anim \
     --out "$PWD/Assets/Levels/TestArena/Models/TestArena.fbx"
```

Then in Unity: **Tools/Nicholas/Build Test Arena (Blender FBX)** (imports the FBX,
swaps in URP materials, chunks every `SM_*` mesh into destructible parts with
colliders + support graph, places duel spawns on the pads, saves the scene and
reopens your previous scene).

## Known notes

- Axis: Blender +Y (north) imports as Unity +Z; spawns are placed from the actual
  pad bounds, so player/bot ends are correct either way.
- QA warnings (non-blocking): jersey-barrier UV overlap and cylinder-cap n-gons —
  irrelevant for flat-colour materials; revisit only if texture-baking this level.
- No NavMesh bake needed: `BotBrain` does not use NavMeshAgent.
