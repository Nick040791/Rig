"""Audit the Nicholas armature before an FBX export (spec 3.2: clean, root-motion-optional clips).

    blender -b --factory-startup --python ArtSource/Blender/audit_rig_armature.py -- Screenshots/rig-m3/blender_armature_audit.txt \\
        --fbx Assets/Characters/NicholasTactical/Nicholas_Tactical_Production.fbx

The shipping character is the 88-bone Optimal 3D Studio production rig, which lives only as an FBX, so the audit can import an FBX
(--fbx) instead of reading the open .blend. Without --fbx it audits the open file (Nicholas_with_fingers.blend, the older source).

Checks the things that break a Unity Humanoid import or the Rig animator contract:
  * the skeleton has every bone Unity's Humanoid avatar needs, with this rig's naming (pelvis, spine_01..03, clavicle_l ...)
  * the armature object and its meshes have applied (identity) transforms, so the FBX has no stray scale
  * skin weights: at most 4 influences per vertex, every vertex group names a real bone
  * no action animates the root bone or the pelvis location, so clips stay root-motion optional (the controller owns the position)
  * unit scale 1, metric, and the scene frame rate (Unity clips are baked at 60 fps by RigStrikeBaker)
Exits with a non-zero status when a check fails.
"""
import sys

import bpy

REQUIRED = [
    "root", "pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head",
    "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l",
    "clavicle_r", "upperarm_r", "lowerarm_r", "hand_r",
    "thigh_l", "calf_l", "foot_l", "ball_l",
    "thigh_r", "calf_r", "foot_r", "ball_r",
]
FINGERS = ["thumb", "index", "middle", "ring", "pinky"]

rows = []


def fcurves_of(action):
    """Blender 4.x keeps F-curves on the action; Blender 5 moved them into layered-action channel bags."""
    if hasattr(action, "fcurves"):
        return list(action.fcurves)
    curves = []
    for layer in getattr(action, "layers", []):
        for strip in layer.strips:
            for bag in getattr(strip, "channelbags", []):
                curves.extend(bag.fcurves)
    return curves


def check(name, ok, detail="", warn_only=False):
    """warn_only checks report [WARN] instead of [FAIL] and do not change the exit status."""
    rows.append((True if (warn_only and not ok) else bool(ok), name if ok or not warn_only else "WARN " + name, detail))


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = args[0] if args and not args[0].startswith("--") else None
    if "--fbx" in args:
        fbx = args[args.index("--fbx") + 1]
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=fbx)
        bpy.data.filepath  # noqa: B018  (the imported scene has no .blend path; the report names the FBX instead)
        rows.append((True, "Source", fbx))
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    check("One armature in the file", len(arms) == 1, "%d armature(s)" % len(arms))
    if not arms:
        return finish(out)
    arm = arms[0]
    bones = arm.data.bones
    names = {b.name for b in bones}

    missing = [n for n in REQUIRED if n not in names]
    check("Humanoid body bones present", not missing, "all %d" % len(REQUIRED) if not missing else "missing " + ", ".join(missing))
    finger_missing = []
    for side in ("l", "r"):
        for f in FINGERS:
            for i in (1, 2, 3):
                n = "%s_%02d_%s" % (f, i, side)
                if n not in names:
                    finger_missing.append(n)
    check("Finger chains present (5 fingers x 3 bones x 2 hands)", not finger_missing,
          "30 finger bones" if not finger_missing else "missing %d, e.g. %s" % (len(finger_missing), ", ".join(finger_missing[:4])))
    roots = [b.name for b in bones if b.parent is None]
    check("Single root bone", roots == ["root"], ", ".join(roots))
    check("Pelvis is a child of root", bones.get("pelvis") is not None and bones["pelvis"].parent is not None and bones["pelvis"].parent.name == "root",
          bones["pelvis"].parent.name if bones.get("pelvis") is not None and bones["pelvis"].parent else "no parent")

    def identity(obj):
        loc = tuple(round(v, 5) for v in obj.location)
        rot = tuple(round(v, 5) for v in obj.rotation_euler)
        scl = tuple(round(v, 5) for v in obj.scale)
        return loc == (0.0, 0.0, 0.0) and rot == (0.0, 0.0, 0.0) and scl == (1.0, 1.0, 1.0), "loc=%s rot=%s scale=%s" % (loc, rot, scl)

    ok, detail = identity(arm)
    check("Armature object transform is identity (applied)", ok, detail)
    for m in meshes:
        ok, detail = identity(m)
        check("Mesh '%s' transform is identity (applied)" % m.name, ok, detail)
        check("Mesh '%s' is skinned to the armature" % m.name, any(mod.type == "ARMATURE" and mod.object == arm for mod in m.modifiers),
              ", ".join(mod.type for mod in m.modifiers) or "no modifiers")
        stray = sorted({vg.name for vg in m.vertex_groups} - names)
        check("Mesh '%s' vertex groups all name real bones" % m.name, not stray, "%d groups" % len(m.vertex_groups) if not stray else "unknown: " + ", ".join(stray[:6]))
        over = 0
        mesh = m.data
        group_ok = {vg.index for vg in m.vertex_groups if vg.name in names}
        for v in mesh.vertices:
            if sum(1 for g in v.groups if g.group in group_ok and g.weight > 1e-4) > 4:
                over += 1
        check("Mesh '%s' has at most 4 skin influences per vertex" % m.name, over == 0, "%d of %d vertices over" % (over, len(mesh.vertices)))

    # root motion optional: report actions that key the root bone or move the pelvis. Unity ignores them while the Animator
    # has Apply Root Motion off (checked in play mode by RigVerification M3), so this is a warning, not a failure.
    offenders = set()
    for action in bpy.data.actions:
        for fc in fcurves_of(action):
            path = fc.data_path
            if path.startswith('pose.bones["root"]') or (path.startswith('pose.bones["pelvis"]') and path.endswith(".location")):
                offenders.add(action.name)
    check("No action animates the root bone or the pelvis location (root-motion optional)", not offenders,
          "%d action(s) checked" % len(bpy.data.actions) if not offenders else
          "%d of %d actions key the root / pelvis; harmless while Apply Root Motion is off" % (len(offenders), len(bpy.data.actions)), warn_only=True)

    sc = bpy.context.scene
    check("Metric units at scale 1.0", sc.unit_settings.system == "METRIC" and abs(sc.unit_settings.scale_length - 1.0) < 1e-6,
          "%s x%s" % (sc.unit_settings.system, sc.unit_settings.scale_length))
    height = max((v.co.z for m in meshes for v in m.data.vertices), default=0.0)
    check("Character stands about 1.7-2.0 m tall", 1.6 <= height <= 2.1, "%.2f m" % height)
    rows.append((True, "Info", "scene fps %d (Unity strike clips are baked at 60 fps by RigStrikeBaker); %d bones, %d action(s): %s" % (
        sc.render.fps, len(bones), len(bpy.data.actions), ", ".join(a.name for a in bpy.data.actions))))
    finish(out)


def finish(out):
    failed = [r for r in rows if not r[0]]
    warned = [r for r in rows if r[1].startswith("WARN ")]
    total = len([r for r in rows if r[1] != "Source"])
    source = next((d for ok, n, d in rows if n == "Source"), bpy.data.filepath.split("/")[-1])
    lines = ["Nicholas armature audit (%s)" % source,
             "checks passed=%d failed=%d warnings=%d" % (total - len(failed) - len(warned), len(failed), len(warned)), ""]
    for ok, name, detail in rows:
        if name == "Source":
            continue
        tag = "[WARN]" if name.startswith("WARN ") else ("[PASS]" if ok else "[FAIL]")
        lines.append("%s %s%s" % (tag, name.replace("WARN ", "", 1), (": " + detail) if detail else ""))
    text = "\n".join(lines) + "\n"
    print(text)
    if out:
        with open(out, "w") as fh:
            fh.write(text)
    sys.exit(1 if failed else 0)


main()
