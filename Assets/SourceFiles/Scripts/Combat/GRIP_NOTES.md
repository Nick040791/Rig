# Weapon grip & attachment notes

How a weapon is held, and what every number in `PlayerCombat.Loadout` means. Read this before
hand-authoring a hold pose or attaching a new weapon.

## The rig (Nicholas tactical, Meshy export)

- Humanoid avatar, 52 bones. The arms are driven by the Starter Assets locomotion clips
  (Idle / Walk / Run); the hands are overridden every frame by `WeaponHold`.
- **Hand bone local axes** (measured from the finger bones):
  - `+Y` runs from the wrist toward the fingers, ~10 cm to the middle-finger base.
  - `+X` is across the knuckles (index side positive).
  - `+Z` is the palm normal.
  - The bone origin is the **wrist**, not the palm — the palm centre is ~5 cm along `+Y`.
- **Wrist bind offset**: the hand bone is not aligned with the forearm. Feeding the hand the
  forearm's rotation directly folds the wrist ~90° down. The offset is applied as:

  ```
  hand.rotation = forearm.rotation * Euler(wristFix) * Euler(0, 0, handRoll)
  ```

  `wristFix` is the forearm→hand bind correction, `handRoll` twists around the bore so the
  fingers curl up around the grip. The support hand has its own pair
  (`supportWristFix`, `supportRoll`) — they are **not** mirrored.

## How the weapon attaches

```
Player (CharacterController)
└─ Model (Animator)
   └─ … Hips … RightHand                 ← animated by the clip
      └─ WeaponSocket                   ← created at runtime if missing
         └─ M1911 / P90                 ← WeaponHold drives this every frame
```

Per frame `WeaponHold.LateUpdate` does, in this order (order matters — rotating the hand after
placing the weapon drags the weapon with it):

1. Solve the arms so the hands reach the grip/support targets (two-bone rotation, not Unity IK —
   the humanoid IK pass fires but does not move this rig).
2. Set `hand.rotation` for each hand from the forearm + wrist fix + roll.
3. Set `weapon.localPosition = mountPos`.
4. Set `weapon.rotation = LookRotation(playerForward) * Euler(hipTilt) * Euler(mountEuler)`.

`mountPos` is in **hand-bone space** (not socket space): `Y` runs along the palm toward the
fingers, `Z` is the palm normal, `X` across the knuckles.

## What each field means

| Field | Meaning |
|---|---|
| `gripHip` / `gripAim` | right-hand target in player space, at rest / aiming (metres, y from the feet) |
| `supportHip` / `supportAim` | left-hand target in player space; support hand only engages while aiming |
| `wristFix` | forearm→hand bind offset for the shooting hand (degrees) |
| `supportWristFix` | same for the support hand |
| `handRoll` / `supportRoll` | roll about the bore axis so the palm/fingers face the right way |
| `hipTilt` | muzzle angle below level when not aiming (0 = level) |
| `mountPos` | where the weapon sits inside the hand (hand-bone space) |
| `mountEuler` | how the weapon is rotated inside the hand; must map the model's bore to +Z |
| `viewPos` / `viewEuler` | first-person viewmodel placement (weapon parented to the camera) |

## Adding a new weapon

1. Import, then measure the mesh's **local longest axis** — that is the barrel:
   `Renderer.bounds.size` in the prefab's local space. M1911 = X (0.216), P90 = Z (0.50).
2. Set `mountEuler` so that axis points along `+Z`: X → `(0, -90, 0)`, Y → `(90, 0, 0)`, Z → `(0,0,0)`.
3. Set `mountPos` so the **grip** lands at the palm: roughly `(0, 0.05, 0)` for a rifle grip,
   less for a pistol; tune with the G menu.
4. Tune `wristFix` first (gets the wrist pointing out instead of folded), then `handRoll`
   (fingers round the grip), then the support hand.
5. LOG / SAVE in the tuner, then paste the numbers into `PlayerCombat.Loadout`.

## M1911 — tuned values (the reference pistol hold)

```
gripHip        (0.19, 1.159, 0.428)
gripAim        (0.10, 1.617, 0.439)
supportHip     (0.14, 1.10, 0.40)
supportAim     (0.06, 1.671, 0.771)
wristFix       (7.527, 1.673, -88.655)
supportWristFix(-4.254, 29.164, 27.481)
handRoll       105.709      supportRoll  -93.582
hipTilt        30
mountPos       (-0.022, 0.091, -0.031)
mountEuler     (0, -90, 0)
```

Tuning camera that framed these: yaw 180.8, pitch 17.939, zoom 0.85.

## Editing visually

Play the map, press **G**. Main camera is swapped for a fixed inspection camera, the character
stops moving and the cursor unlocks. Every row has a slider for coarse work and a box you can
click, type into and press Enter for exact values. `Tab` switches weapon, `LOG VALUES` prints the
block, `SAVE NOW` persists (unsaved edits revert to the baked defaults on the next Play),
`RESET TO DEFAULTS` restores the baked numbers.
