# Rig spec status (`rig-unity6-blender-spec.md`)

Branch `rig/milestones-integration` (Milestones 1 and 2, `zone1-base-map` including its traffic, military, soldiers, helicopters and heavy-lift work, and the work below). Unity 6000.6.12f1, URP 17.6.
This file maps every row of the spec to what exists, the evidence for it, and where the implementation deviates from the spec.
Nothing here is claimed without a check that was run; the "Not done" section lists what was skipped.

## How it was verified

| Run | Command / entry | Result |
|---|---|---|
| Full live regression (S0-S10 traversal incl. heavy-object lift, M2 combat, M2D dodge, M3 animator, M4 render), **merged tree** (milestones + `zone1-base-map` e3a897b) | `RIG_VERIFY_GAME_VIEW=1 Unity -projectPath <copy> -force-glcore -executeMethod RigVerification.RunBatch` | **293 passed, 0 failed, 0 console errors, 0 warnings.** `Screenshots/rig-integration/integration-live/verification.txt`. (The pre-merge tree passed 282 / 0; the extra 11 checks are the Zone 1 heavy-object scenario S10. A first run of the merged tree showed 7 failures and 60 `clipRoot` exceptions; its log shows a script recompile and domain reload forced in the middle of play, which is consistent with runtime-created state (the sampler object, the HUD texture) being lost. A clean re-run after a fresh compile did not reproduce it, and S0-S8 / S8 / S9+S10 all passed in isolation as well.) |
| M2D dodge + M2R recoil + M4 render on Vulkan (GPU Resident Drawer is silently off under OpenGL Core) | `RIG_VERIFY_ONLY=M2D,M2R,M4 ... -force-vulkan` | **57 passed, 0 failed** (re-run on the merged tree), GPU Resident Drawer active, SRP Batcher audit passed over 21 scenes (TestArena, WorldData, MapData, 18 Zone 1 cells). `Screenshots/rig-integration/vulkan-m2d-m2r-m4/`, `Screenshots/rig-m4/render_audit.txt` |
| Zone 1 asset audit (`AgentScripts/VerifyZone1.cs` `AuditAssets`), merged tree | batch | **22 / 22**. `Screenshots/rig-integration/zone1-merged/audit.txt` |
| Zone 1 play checks (`RunAll`) on the merged tree, Vulkan | `VerifyZone1.RunAll` | **42 passed, 0 failed** (streaming, civilians, destruction, draw calls; glide altitude 3,647 draw calls with the drawer off, 732 on). `Screenshots/rig-integration/zone1-merged/play.txt` |
| Render audit, edit mode | `Unity -batchmode -nographics -executeMethod RigRenderAudit.RunBatch` | 15 passed, 0 failed, **2 skipped** (merged tree): the two SRP Batcher gates need a graphics device, are reported as `[SKIP]` (never as a pass), and run in the live scenario above |
| Blender armature audit | `blender -b --factory-startup --python ArtSource/Blender/audit_rig_armature.py -- <out> --fbx Assets/Characters/NicholasTactical/Nicholas_Tactical_Production.fbx` | 13 pass, 0 fail, 1 warn (`Screenshots/rig-m3/blender_armature_audit.txt`) |

The harness needs a real display (`DISPLAY=:0`, no `-batchmode`). The project has `runInBackground: 0`, which throttles an unfocused
Editor to about 1 fps; with `Time.captureFramerate = 60` that makes a run take hours, so `RigVerification.Run` now sets
`Application.runInBackground = true` for the run.

An independent read-only review of the milestone diff found two real bugs in the first Dodge commit, both fixed and now covered by checks:
a bot that cancelled or lost its telegraph (line of sight lost, target changed, bot killed) left its threat in `RigThreat`, so a plain
jump press became a dodge against a hit that was never coming (`RigThreat.Retract`); and a bot killed mid-telegraph fired its stale locked
shot, unannounced, on respawn (`BotBrain.OnDisable` now cancels the telegraph). It also found that the render audit never looked at the
18 Zone 1 cell scenes (they are only reachable through Addressables) and could not flag a default-imported static FBX with Read/Write on;
both are fixed. Two smaller dodge issues are fixed too (a heavy launcher fired in the first 0.12 s of an air dodge no longer cancels the
blink; touching down mid-dodge still raises the landing effects and resets the air dashes).

## Section 1: locomotion

| Spec | Implementation | Evidence |
|---|---|---|
| 60 Hz tick (1, 4.1.1, 6.2 row 1) | `TimeManager.asset` Fixed Timestep 0.0166667; `RigLocomotion` simulates in `FixedUpdate` with visual interpolation in `LateUpdate` | check "60 Hz fixed timestep" (`fixedDeltaTime=0.016667`) |
| Sprint past 40 mph, auto vault (1) | `MaxSprintSpeed` 18.5 m/s; raycast auto-vault keeps speed | S1: 41.38 mph, vault 3 keeps speed 18.50 -> 18.50 m/s |
| Charged super jump, ~10 stories, auto-release (1.1.1, 4.1.3) | `ChargedJump` state, releases at `maxChargeTime` | full-charge apex 28.00 m locked, 35.00 m upgraded (`storyHeight` 3.5 m: 8 stories at base, 10 stories with the +25% Jumpy upgrade) |
| 3 air dashes, glide reset, snap to max sprint before landing (1.1.2, 4.1.2) | `AirDash`/`Glide` chaining, ground-proximity snap | 2 dashes by default, 3 with the upgrade ("capped at 3 per jump: 4 presses"); touch-down after snap dash 18.50 = MaxSprintSpeed |
| Wall run / wall climb (1.1.3) | `WallRun`, `WallClimb` states | S5 / S6 scenarios |
| Glide, thrusters (1.1.4) | `Glide` with sink-rate multiplier | S3 / S7 |
| Velocity-preserving transitions (4.1.2) | momentum kept across states | S3 / S4 / S5 + the dodge momentum check (18.50 -> 18.50 m/s) |
| Workbench upgrades table (1.2, 6.2 row 3) | `MSPRigUpgradeProfile` ScriptableObject, 10 blueprints, every multiplier named in 4.2 | M2U: 1.5x speed (18.50 -> 27.75 m/s), 4x acceleration measured 3.79x on the mean (time to 90% 0.72 -> 0.28 s), 1.25x jump (28 -> 35 m), +1 dash, 1.25x dash / glide, dodge window 1.25x, block 1.5x / 1.25x, strip 1.75x, force 1.10x |

## Section 2: combat

| Spec | Implementation | Evidence |
|---|---|---|
| `WeaponModeState` DualRigMelee / InfantryFirearm / HeavyTurret, `B` pickup, `D-Pad Down` / `B` drop, auto-drop at 0 ammo (2.2, 4.1.4) | `PlayerCombat`, `RigCombat` | M2M mode log: every transition, including "ammo depleted" |
| Dual melee slots X / Y, tap light and hold heavy (2.1) | `RigMelee`, `RigStrikeSet`, `RigStrikeBaker` clips | M2S |
| Shield (`RB`): deflects rockets, locks movement, timed-block counter (2.1) | `RigKineticShield` | M2H: moved 0.00 m over 1 s while locked, rocket deflect and parry shots |
| **Dodge (`A/X` shared with jump; timed dodge counter-positions behind the enemy)** (2.1, 1.2 Personal Space) | `RigThreat` registry + `BotBrain` telegraph, `RigState.Dodge`, i-frames in `Combatant`, `RigLocomotion.TryBeginDodge` | M2D below |
| Rifle 850 RPM | Bravo `AR_W`, interval 0.0706 s | 849.86 RPM measured |
| LMG 750-1000 RPM, big ammo pool, rifle-like | M249 (Low Poly pack), loose pickup | 800 RPM, ammo 100 + 300 |
| Grenade launcher 3 rounds/s, 6-round drum / 25 reserve, ~250 ft/s flat, impact detonation | M32 MGL, loose pickup (`PickupLoadout`) | 3 rounds in 1.0 s, ammo 6 + 25; speed 76.2 m/s (250 ft/s), gravity 0, impact fuse |
| Missile launcher ~30 RPM, 7 rockets, lock-on, mid-air recoil backflip | Bravo `Launcher_G`, interval 2.0 s, lead solver, `RecoilFlip` state | 30.00 RPM, 7 rockets; backflip: planar speed cancelled, forced landing, airborne rifle / grounded launcher / airborne M32 do not flip |
| Lock-on with automatic lead (4.1.4) | `BallisticsHelper.SolveLead` / `SolveArc` | M2L: estimated velocity equals actual for rocket, grenade, M32 with lead on and off |
| Vehicle weaponization: APC Tow, Heli Rocket Pod, Tank Gatling, Heli Missile, 75% faster strip (2.2) | `RigStripTarget` props, `EquipTurret` | strip 3.02 s base, 1.72 s with Submission Specialist (1.76x vs 1.75x); `m2_heavy_turret_*` shots |

### Dodge (new in this branch)

- `RigThreat` is a registry of telegraphed attacks: an attacker announces "my hit lands on this victim in T seconds".
  `BotBrain` now locks its aim, shows a faint red laser and fires `telegraphTime` (0.42 s) later when the target is a Rig player
  (bot-vs-bot fire is unchanged). Attacks that never announce (area damage) are not dodgeable.
- Pressing the jump button (`A` / `Space`) inside `DodgeWindow` of the next impact starts `RigState.Dodge` instead of a jump.
  `DodgeWindow` = 0.25 s x `MSPRigUpgradeProfile.DodgeWindowMultiplier` (0.3125 s with Predictive Threat LiDAR).
- The dodge lasts 0.32 s, keeps horizontal velocity untouched (gravity only), makes the player invulnerable through the impact plus
  0.12 s, and at 0.12 s slips the Rig to a counter-position 1.6 m behind the attacker's back (side-step fallback, then in-place
  invulnerability when there is no room). The body faces the attacker for the counter, and `CounterReady` / `CounterTarget` mark
  the opening for 1.5 s.
- Procedural forward-roll pose (`TacticalCharacterAnimation.DodgeRollAngle`) on top of the Base Locomotion layer.

M2D (all pass): window 0.25 s / 0.3125 s; a hit 0.28 s away is outside the base window and inside the widened one; press inside the
window dodges (no jump, no charge); invulnerability absorbs a late-dodge hit; the shot aimed at the original spot misses; ends
behind the attacker facing it (1.60 m behind, facing dot 0.99); press 0.9 s early is an ordinary jump; press after the impact is
not a dodge and takes 80 damage; momentum 18.50 -> 18.50 m/s through the dodge; works mid-air and still lands; the live `BotBrain`
telegraphs on a Rig player (telegraph to hit 0.43 s) and a timed dodge beats it (0 damage, player 1.60 m from the bot).

## Section 3: Blender and Animator

| Spec | Implementation | Status |
|---|---|---|
| 3 Animator layers: Base Locomotion, Dual-Slot Rig Melee, Firearm Override with upper-body mask (3.2, 4.2.3, 6.2 row 5) | `NicholasTactical.controller` layers **Base Locomotion** (full body), **Firearm Override** (upper-body Avatar Mask `NicholasUpperBody`, Override, weight 0 by default), **Hit Reactions**. `TacticalCharacterAnimation` is the single writer of layer weights: Firearm Override ramps to 1.0 while `WeaponModeState != DualRigMelee` and back to 0 | M3 scenario: names, mask, weights per mode, no single-frame pop, humanoid avatar valid, root motion off, 18 Rig parameters present |
| Dual-Slot Rig Melee layer | **Deviation.** The strike clips (Cross, Hook, HammerSlam) are generic-transform clips baked by `RigStrikeBaker` and sampled over the Animator pose in code. A generic clip cannot be played on a Humanoid Animator layer, so there is no `Dual-Slot Rig Melee` layer in the controller | M3 asserts the three clips exist and are not humanoid-motion clips |
| Full-body Mid-Air Launcher Recoil Backflip clip | **Deviation.** Procedural: hips rotate a full turn with the knees tucked (`RecoilFlipAngle`) | M2R: angle > 100 deg during the flip |
| Dodge (behind-enemy counter roll) clip | **Deviation.** Procedural forward roll (`DodgeRollAngle`, 360 deg) | M2D: 360 deg roll, `m2_dodge_roll.png` |
| Blender armature export, clean root-motion-optional clips | `ArtSource/Blender/audit_rig_armature.py` audits the production FBX armature (88 bones, 23 humanoid body + 30 finger bones, 0 of 35,234 vertices over 4 influences, 1.93 m, transforms applied) | 13 pass, 0 fail, 1 warn: 8 of 16 actions key the root / pelvis, harmless while Apply Root Motion is off |
| Authored Blender clips for charged jump, air dash, wall run, climb, vault, melee sets, throw, pickup, dodge | **Not done.** The production FBX carries 8 tactical actions (idle, walk, sprint, crouch, ADS fire, reload, cover peek, face). Traversal and combat poses are procedural on top of the Base layer | see "Not done" |

## Section 5: render budget

| Spec | State | Evidence |
|---|---|---|
| Forward+ | on | `m_RenderingMode=2` |
| SRP Batcher | on | `m_UseSRPBatcher=1`; every non-exempt scene shader and the project shaders (`URP_PSXLit`, `URP_HQExplosionFlipbook`) report SRP Batcher compatible on a graphics device (9 shaders, 1 exempt: `Skybox/Cubemap`) |
| BatchRendererGroup Variants = Keep All | on | `KeepAll` |
| GPU Resident Drawer = Instanced Drawing | on, **active at runtime on Vulkan**; silently off under OpenGL Core | Vulkan: `GPUResidentDrawer.IsInitialized() = true`, "GPU Resident Drawer created with GPU Occlusion Culling" in the log; Zone 1 glide altitude draw calls 3,640 (drawer off) -> 718 (on); TestArena idle: 256 draw calls, 64 set-pass calls |
| GPU Occlusion Culling | on | `m_GPUResidentDrawerEnableOcclusionCullingInCameras=1` |
| Render Graph (no compatibility mode) | active (URP 17.6 / Unity 6000.4+ has no compatibility mode) | audit |
| Addressables streaming (`AssetReference`) | Zone 1: 84 entries in group `Zone1_BaseMap`, 9 cells in 3 resident states | Zone 1 audit 22 / 22, play checks 42 / 42 |
| Import discipline | static meshes not Read/Write, animation compression on, 72 textures POT, runtime-compressed; Shader Variant Loading chunk size 16 MB x 8 (`ProjectSettings.asset`, was 16 MB x 0) | audit |
| PSX / HQ Explosion budgets (6.2 row 6) | HQ explosion pool: 6 slots, shockwave pool: 24 slots, debris cap 96. 72 fuel-drum blasts: pools never grew, oldest slot recycled, peak 3,373-3,380 live particles over 76 systems (budget 6,000), VFX texture memory 12.7-16.1 MB (budget 48 MB), no object leak | M4 stress, both graphics APIs |
| `SkinnedMeshRenderer` crowd limits | Zone 1 civilians pooled and share ONE single-submesh material; budgeting only, no DOTS animation instancing | Zone 1 checks |

The Built-in-pipeline PSX Shader Kit CG shaders (`PSX/Lite/...`) are not SRP Batcher compatible and are not used under URP; the project's URP
ports (`TestArena/URP PSX Lit`, `TestArena/URP HQ Explosion Flipbook`) are, and those are what the scenes use.

## Section 6.2 checklist

| Row | Result |
|---|---|
| 1. 60 Hz lock | pass |
| 2. Locomotion state machine | pass (S0-S10 plus handover, impacts, heavy-object lift and fall damage, all in the 293-check regression) |
| 3. MSPRigUpgradeProfile | pass, every spec multiplier measured live |
| 4. Dual-mode weapon override | pass: `WeaponModeState`, X/Y slots, `B` override, lock-on lead, airborne recoil backflip |
| 5. 3-layer Animator + Blender rig | **partial**: Base Locomotion and Firearm Override are real layers with the upper-body mask; Dual-Slot Rig Melee is code-driven; no authored Blender traversal clips (see Section 3) |
| 6. URP / PSX / VRAM | pass, with GPU Resident Drawer verified on Vulkan |

## Not done / deviations to know about

- No authored Blender clips for traversal, dodge and melee sets, and no `Dual-Slot Rig Melee` Animator layer (reasons in Section 3).
  The procedural poses are driven from the 60 Hz state machine and are what the verification checks.
- M249 and M32 are loose pickups in the combat range (`PickupLoadout`), not wheel weapons. The player wheel keeps the Low Poly
  "Bravo" 8-weapon set because `AgentScripts/VerifyLowPolyLoadout.cs` asserts that exact inventory.
- M32 "18-21 RPM sustained" is not modelled: the launcher fires 3 rounds/s from a 6-round drum and reloads in 3.2 s.
- The three defensive blueprints in the 1.2 table (Ballistic Exo-Plating, Impact-Absorbing Subframe, Reinforced Rig Chassis) are not
  implemented; neither 4.2 nor checklist row 3 lists them. `MSPRigUpgradeProfile` holds the 10 blueprints those sections name.
- The dodge is only offered against telegraphed attacks (currently `BotBrain` shots). Enemy melee does not exist, so there is no
  melee telegraph, and area damage cannot be dodged (it is only absorbed by i-frames if it lands mid-dodge).
- A counter opening (`CounterReady`) is exposed but no combat code consumes it for bonus damage yet.
- Frame times in the M4 scenario are informational (Editor, not a build); only particle, pool, texture-memory and object-count budgets gate.
- `zone1-base-map` is merged up to e3a897b. Conflicts in `Combatant`, `PlayerCombat`, `TacticalCharacterAnimation` and `RigVerification` were resolved keeping both sides (shield / invulnerability and Zone 1 explosion damage, holster toggle and `SetExternalHolster`, unarmed strike and heavy-object animation).
- The GPU Resident Drawer only runs on Vulkan or D3D; the GL Core regression cannot exercise it, which is why the Vulkan rows exist.
