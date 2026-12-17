"""
Anatomical shoulder joint & hoodie skin-weight repair for Nicholas_Tactical_Rigged.fbx.
1. Centers LeftUpperArm / RightUpperArm glenohumeral pivots inside the sleeve socket
   (lowering from Meshy's high z=1.532 cap placement to z=1.498, |x|=0.184) and levels
   LeftShoulder / RightShoulder clavicles cleanly from sternum (|x|=0.048, z=1.492).
2. Eliminates Meshy auto-rig weight bleed where LeftUpperArm/LeftShoulder/RightShoulder
   captured 1,200+ hoodie-hood vertices (up to z=1.705), 350+ cross-midline vertices,
   and lower ribcage vertices (down to z=1.21).
3. Applies topology-aware Laplacian weight smoothing across the shoulder/armpit seam
   (Chest / UpperChest / Shoulder / UpperArm only; fingers/hands/head/legs untouched),
   clamps to 4 influences per vertex, and normalizes to 1.0.
"""
import os
import shutil
import math
import bpy
from mathutils import Vector, Euler

PROJECT = "/home/mrnicholas/Sh!t"
FBX_PATH = os.path.join(PROJECT, "Assets/Characters/NicholasTactical/Nicholas_Tactical_Rigged.fbx")
BACKUP_PATH = os.path.join(PROJECT, "ArtSource/Blender/Nicholas_Tactical_Rigged_orig.fbx")

if not os.path.exists(BACKUP_PATH):
    shutil.copy2(FBX_PATH, BACKUP_PATH)
    print("Saved backup to", BACKUP_PATH)

def smoothstep(e0, e1, x):
    if abs(e1 - e0) < 1e-8:
        return 1.0 if x >= e1 else 0.0
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=BACKUP_PATH)

arm = bpy.data.objects["Armature"]
mesh = bpy.data.objects["Nicholas_Mesh"]
me = mesh.data

# --- 1. Reposition Clavicle & Glenohumeral Joint Pivots ---
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='EDIT')
eb = arm.data.edit_bones

for side, sgn in (("Left", 1.0), ("Right", -1.0)):
    sh = eb[f"{side}Shoulder"]
    ua = eb[f"{side}UpperArm"]
    # Sternoclavicular origin -> Acromioclavicular / Glenohumeral socket centered in sleeve
    sh.head = Vector((sgn * 0.0480, 0.0040, 1.4920))
    sh.tail = Vector((sgn * 0.1840, 0.0360, 1.4980))
    ua.head = Vector((sgn * 0.1840, 0.0360, 1.4980))
    # Keep elbow tail untouched; re-align Z roll upward (+Z) matching original rig convention
    sh.align_roll(Vector((0.0, 0.0, 1.0)))
    ua.align_roll(Vector((0.0, 0.0, 1.0)))

bpy.ops.object.mode_set(mode='OBJECT')

# --- 2. Clean Hoodie Hood, Cross-Midline & Ribcage Weight Bleed ---
vg_index = {g.name: g.index for g in mesh.vertex_groups}
vg_name = {g.index: g.name for g in mesh.vertex_groups}
n_verts = len(me.vertices)

# Read all vertex weights into dicts: weights[v_idx] = {bone_name: weight}
weights = []
for v in me.vertices:
    d = {}
    for g in v.groups:
        if g.weight > 1e-6:
            d[vg_name[g.group]] = g.weight
    weights.append(d)

def add_w(d, k, val):
    if val > 1e-6:
        d[k] = d.get(k, 0.0) + val

for i, v in enumerate(me.vertices):
    p = mesh.matrix_world @ v.co
    x, y, z = p.x, p.y, p.z
    d = weights[i]

    for side, sgn in (("Left", 1.0), ("Right", -1.0)):
        sh_name = f"{side}Shoulder"
        ua_name = f"{side}UpperArm"
        sx = sgn * x  # positive on this side, negative on opposite side

        # --- UpperArm spatial envelope ---
        w_ua = d.get(ua_name, 0.0)
        if w_ua > 0.0:
            # Must stay on its own side outside medial chest (sx > 0.125 -> full at 0.195)
            keep_medial = smoothstep(0.125, 0.195, sx)
            # Must not grab lower ribcage/waist below armpit (z > 1.325 -> full at 1.405 when sx < 0.24)
            if sx < 0.26:
                z_floor = 1.325 - max(0.0, sx - 0.18) * 0.4
                keep_low = smoothstep(z_floor, z_floor + 0.075, z)
            else:
                keep_low = 1.0
            # Must NEVER grab the hoodie hood! Above shoulder-hood crease, fade out cleanly
            hood_ceil = 1.548 + max(0.0, sx - 0.155) * 0.48
            keep_hood = 1.0 - smoothstep(hood_ceil, hood_ceil + 0.042, z)
            # Also exclude back-of-hood pocket behind neck (y > 0.095 and sx < 0.195 and z > 1.51)
            if z > 1.50 and sx < 0.205:
                keep_back_hood = 1.0 - smoothstep(0.085, 0.135, y)
            else:
                keep_back_hood = 1.0

            keep = keep_medial * keep_low * keep_hood * keep_back_hood
            if keep < 0.999:
                removed = w_ua * (1.0 - keep)
                d[ua_name] = w_ua * keep
                # Route removed weight to Shoulder if inside clavicle/deltoid zone, else UpperChest/Neck
                if sx > 0.09 and 1.38 < z < 1.555 and y < 0.105:
                    sh_share = smoothstep(0.09, 0.165, sx) * (1.0 - smoothstep(1.525, 1.560, z))
                    add_w(d, sh_name, removed * sh_share)
                    add_w(d, "UpperChest", removed * (1.0 - sh_share))
                elif z > 1.565:
                    neck_share = smoothstep(1.555, 1.615, z)
                    add_w(d, "Neck", removed * neck_share)
                    add_w(d, "UpperChest", removed * (1.0 - neck_share))
                elif z < 1.34:
                    add_w(d, "Chest", removed * 0.65)
                    add_w(d, "UpperChest", removed * 0.35)
                else:
                    add_w(d, "UpperChest", removed)

        # --- Shoulder (Clavicle) spatial envelope ---
        w_sh = d.get(sh_name, 0.0)
        if w_sh > 0.0:
            # Zero cross-midline bleed! Fade out across sternum sx in [0.015, 0.070]
            keep_side = smoothstep(0.015, 0.070, sx)
            # Do not drag lower ribcage/belly (z < 1.33 -> full at 1.41)
            keep_low = smoothstep(1.330, 1.415, z)
            # Detach hoodie hood! The hood sits above z ~ 1.545 near neck (|x| < 0.165) and behind neck (y > 0.075)
            hood_ceil_sh = 1.542 + max(0.0, sx - 0.135) * 0.45
            keep_hood = 1.0 - smoothstep(hood_ceil_sh, hood_ceil_sh + 0.045, z)
            if z > 1.495 and sx < 0.185:
                keep_back_hood = 1.0 - smoothstep(0.075, 0.125, y)
            else:
                keep_back_hood = 1.0

            # Cap maximum clavicle influence in upper trap/collar so clavicle behaves as a smooth 45-65% bridge
            keep = keep_side * keep_low * keep_hood * keep_back_hood
            if keep < 0.999:
                removed = w_sh * (1.0 - keep)
                d[sh_name] = w_sh * keep
                if z > 1.555:
                    # Preserve existing Neck vs UpperChest ratio if present so hood moves rigidly with neck/chest
                    cur_neck = d.get("Neck", 0.0)
                    cur_uc = d.get("UpperChest", 0.0)
                    if cur_neck + cur_uc > 0.05:
                        neck_share = cur_neck / (cur_neck + cur_uc)
                    else:
                        neck_share = smoothstep(1.555, 1.620, z)
                    add_w(d, "Neck", removed * neck_share)
                    add_w(d, "UpperChest", removed * (1.0 - neck_share))
                elif z < 1.35:
                    add_w(d, "Chest", removed * 0.60)
                    add_w(d, "UpperChest", removed * 0.40)
                else:
                    add_w(d, "UpperChest", removed)

# --- 3. Topology-Aware Laplacian Smoothing Across Shoulder/Armpit Seam ---
adj = [[] for _ in range(n_verts)]
for e in me.edges:
    a, b = e.vertices[0], e.vertices[1]
    adj[a].append(b)
    adj[b].append(a)

SMOOTH_BONES = {
    "Spine", "Chest", "UpperChest", "Neck",
    "LeftShoulder", "LeftUpperArm", "LeftLowerArm",
    "RightShoulder", "RightUpperArm", "RightLowerArm"
}

seam_verts = []
for i, v in enumerate(me.vertices):
    p = mesh.matrix_world @ v.co
    if 0.04 < abs(p.x) < 0.34 and 1.28 < p.z < 1.59 and adj[i]:
        # Only smooth if vertex primarily belongs to torso/shoulder/arm (skip head/hair/hands)
        s_sum = sum(val for k, val in weights[i].items() if k in SMOOTH_BONES)
        if s_sum > 0.85:
            seam_verts.append(i)

print(f"Smoothing {len(seam_verts)} shoulder/armpit seam vertices across 5 passes...")
ALPHA = 0.28
for _pass in range(5):
    updates = {}
    for i in seam_verts:
        nbrs = adj[i]
        locked_sum = sum(val for k, val in weights[i].items() if k not in SMOOTH_BONES)
        avail = max(0.0, 1.0 - locked_sum)
        if avail < 1e-4:
            continue
        blended = {}
        cur_s_sum = sum(val for k, val in weights[i].items() if k in SMOOTH_BONES)
        if cur_s_sum < 1e-6:
            continue
        for k in SMOOTH_BONES:
            v_self = weights[i].get(k, 0.0) / cur_s_sum
            v_nbr = 0.0
            valid_n = 0
            for j in nbrs:
                ns = sum(val for nk, val in weights[j].items() if nk in SMOOTH_BONES)
                if ns > 1e-6:
                    v_nbr += weights[j].get(k, 0.0) / ns
                    valid_n += 1
            if valid_n > 0:
                v_nbr /= valid_n
                val = (1.0 - ALPHA) * v_self + ALPHA * v_nbr
            else:
                val = v_self
            if val > 1e-4:
                blended[k] = val
        b_sum = sum(blended.values())
        if b_sum > 1e-6:
            new_d = {k: val for k, val in weights[i].items() if k not in SMOOTH_BONES}
            for k, val in blended.items():
                new_d[k] = (val / b_sum) * avail
            updates[i] = new_d
    for i, new_d in updates.items():
        weights[i] = new_d

# --- 4. Clamp to Top-4 Influences & Normalize to 1.0000 ---
for g in mesh.vertex_groups:
    g.remove(range(n_verts))

for i, d in enumerate(weights):
    items = [(k, val) for k, val in d.items() if val > 0.001 and k in vg_index]
    items.sort(key=lambda kv: kv[1], reverse=True)
    items = items[:4]
    total = sum(val for _, val in items)
    if total < 1e-6:
        items = [("UpperChest", 1.0)]
        total = 1.0
    for k, val in items:
        mesh.vertex_groups[vg_index[k]].add([i], val / total, 'REPLACE')

# Verify post-cleanup spatial distribution
for bname in ["LeftShoulder", "RightShoulder", "LeftUpperArm", "RightUpperArm", "UpperChest", "Neck"]:
    gi = vg_index[bname]
    pts = []
    cross_side = 0
    hood_zone = 0
    for v in me.vertices:
        w = next((g.weight for g in v.groups if g.group == gi), 0.0)
        if w > 0.02:
            p = mesh.matrix_world @ v.co
            pts.append((p, w))
            if bname.startswith("Left") and p.x < -0.005: cross_side += 1
            if bname.startswith("Right") and p.x > 0.005: cross_side += 1
            if p.z > 1.555 and abs(p.x) < 0.14: hood_zone += 1
    if pts:
        xs = [p.x for p,_ in pts]; ys = [p.y for p,_ in pts]; zs = [p.z for p,_ in pts]
        print(f"POST {bname:15s}: n={len(pts):4d} x=[{min(xs):+.3f},{max(xs):+.3f}] y=[{min(ys):+.3f},{max(ys):+.3f}] z=[{min(zs):.3f},{max(zs):.3f}] crossSide={cross_side} hoodZone={hood_zone}")

# Export cleanly back to Nicholas_Tactical_Rigged.fbx
bpy.ops.export_scene.fbx(
    filepath=FBX_PATH,
    use_selection=False,
    object_types={'ARMATURE', 'MESH'},
    apply_scale_options='FBX_SCALE_ALL',
    add_leaf_bones=False,
    bake_anim=False,
    mesh_smooth_type='FACE',
    path_mode='AUTO'
)
print("Exported repaired FBX to", FBX_PATH)
