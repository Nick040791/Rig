# Vibration Blade (right hand) — Meshy tactical vibro sword

Meshy AI tactical vibro sword (game-ready remesh, tri): black blade with
silver serrated edges and a glowing cyan strip down the front flat, dark
tech guard/grip. Materializes in the right hand — the hilt pops in, the
blade extends from the guard with an overshoot and a decaying vibration
jitter/settle (1.6 s clip). Melee damage is **not** wired yet (visual only —
the Rig dual-mode melee slots are the integration point).

> The earlier procedural blade (`ArtSource/Blender/build_vibration_blade.py`,
> `VibrationBlade.blend`, `Exports/VibrationBlade.glb`) is archive only. The
> Unity model is now the Meshy export below; the old Unity-side FBX and
> materials (BladeBlack, BladeSilver, GlowCyan, GripBlack, HiltDark) were
> removed.

## Files

| File | What |
|---|---|
| Meshy source FBX + PNGs | `/home/mrnicholas/Downloads/Meshy_AI_tactical_vibro_sword_game_ready_20261219_texture_remesh_tri_fbx/` |
| `ArtSource/Blender/split_meshy_sword.py` | Blender split script (bisect at the guard neck) |
| `ArtSource/Blender/MeshyVibroSword_split.blend` | Editable split source (Blade + Hilt) |
| `Assets/Weapons/VibrationBlade/Models/VibrationBlade.fbx` | Unity model (10,188 tris, no textures embedded) |
| `Assets/Weapons/VibrationBlade/Textures/*.png` | BaseColor 4096, Normal 4096, MetallicGloss 2048 (packed), Emission 4096 (cyan mask) |
| `Assets/Weapons/VibrationBlade/Materials/MeshySwordMat.mat` | URP Lit material (builder-generated) + `SparkMat.mat` |
| `Assets/Weapons/VibrationBlade/Animations/BladeMaterialize.anim` | Materialize clip (1.6 s, builder-authored) |
| `Assets/Resources/Weapons/VibrationBlade.prefab` | Socket-ready prefab (hidden until `VibrationBladeMaterialize.SelectBlade()`) |
| `Assets/Resources/NicholasTacticalPlayer_Blade.prefab` | Player variant with blade attached at `hand_r` |
| `Assets/Editor/VibrationBladeBuilder.cs` | Menu **Tools/Nicholas/Build Vibration Blade** — textures, material, clip, prefab + variant |

## Part split (Blender)

One mesh (`Mesh_0`, 5,002 verts / 10,000 polys, bounds z 0..1.43 from the
tip). Split at z = 1.01 (narrow neck just below the guard flare):

- **Blade** — z 0..1.01, origin moved to the guard cut so `localScale.y`
  (length axis in Unity) extends it toward the tip. The open cut face sits
  inside the guard, invisible.
- **Hilt** — z 1.01..1.43 (guard + grip + pommel), origin at the grip
  centre (z = 1.27) so the pop-in scale grows from the fist.

Exported with blender-skills `export_asset --preset unity` (Forward -Z,
Up Y, apply transform, no embedded textures). In Unity the length runs
along +Y, tip at y = 0, guard at y = 1.01, grip centre at y = 1.27.

## Material mapping (`MeshySwordMat`, URP Lit)

- `_BaseMap` ← Meshy diffuse (sRGB, 4096)
- `_NormalMap` ← Meshy normal (OpenGL, NormalMap import, 4096)
- `_MetallicGlossMap` ← packed PNG: **R = metallic, A = smoothness**
  (1 − roughness). Source `*_metallic_roughness.png` channels measured:
  R = 255 const, G = roughness, B = metallic (exact match to the loose
  single-channel maps). `_Metallic`/`_Smoothness` = 1 (map-controlled).
- `_EmissionMap` ← generated cyan mask from the diffuse (soft mask where
  G,B high and R low), emission colour (0.35, 1.1, 1.25) — only the glow
  strip emits.

## Materialize effect (1.6 s, 30 fps legacy clip)

- 0.00–0.44 s: hilt pops in (scale 0.001 → 1.12 overshoot → 0.97 → 1.0),
  blade retracted (scale.y 0.02). Cyan flash (intensity 18) + spark burst
  at the guard emitter.
- 0.26–0.92 s: blade extends from the guard to full length.
- 0.92–1.41 s: overshoot (1.045) then decaying vibration jitter
  (scale.y 0.985 / 1.018 / 0.997, ±2.5 mm lateral `localPosition.x`) to
  settle. Smaller flash (7) + sparks at ~1.0 s when extension completes.
- Deselect: clip plays in reverse at −2.5× (existing behaviour), then hides.

## Socket orientation

Baked into the prefab's `Contents` node (`ContentsEuler` in the builder)
because the held root rotation is driven by the socket/grip data:

- `ContentsEuler = (352.3, 358.8, 180.1)` — tuned live in Play Mode on the
  spawned player's `hand_r`/`WeaponSocket`: model −Y (tip direction) maps
  to world up and model +Z (blade flat normal) to player forward at rest.
- `GripOffset = (0, 1.27, 0)` — the model instance is offset by −GripOffset
  so the grip centre sits at the socket origin. Socket euler/pos on the
  hand are zero.

## Rebuild

```bash
# 1. Split (only needed if the Meshy source changes):
blender -b --factory-startup --python ArtSource/Blender/split_meshy_sword.py
python skills/blender-core/scripts/run_in_blender.py \
  --blend ArtSource/Blender/MeshyVibroSword_split.blend --tool qa_check --require-pass -- \
  --objects Blade Hilt --profile game
python skills/blender-core/scripts/run_in_blender.py \
  --blend ArtSource/Blender/MeshyVibroSword_split.blend --tool export_asset -- \
  --preset unity --objects Blade Hilt --no-anim --set embed_textures=false \
  --out Assets/Weapons/VibrationBlade/Models/VibrationBlade.fbx
# 2. Textures are already in Assets/Weapons/VibrationBlade/Textures/
#    (packed MetallicGloss + Emission generated from the Meshy PNGs with PIL).
# 3. In Unity: Tools/Nicholas/Build Vibration Blade
```

## Selection

Entry #9 in the `PlayerCombat` loadout (`VibrationBlade`, index 8). The
blade spawns **hidden**; wheel/number-selecting it spawns
`HeldWeapon_VibrationBlade` into the WeaponSocket and
`VibrationBladeMaterialize` auto-materializes it; selecting anything else
removes it and the previous weapon returns. Firearm fire is guarded off
while the blade is selected (no swing/damage yet).

Verified in Play Mode (default spawn, mid-materialize, full blade up,
restored rifle):
`Screenshots/DiagMeshySword_a_default.png`,
`_b_midmaterialize.png` (+ `_b_mid_closeup.png`),
`_c_full.png` (+ `_c_blade_closeup.png`, `_c_grip_closeup.png`),
`_d_restored.png`.
