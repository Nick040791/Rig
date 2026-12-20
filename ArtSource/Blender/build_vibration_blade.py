"""Build VibrationBlade: long black/silver tech vibration blade + materialize anim.

Run headless:  blender -b --factory-startup --python build_vibration_blade.py
Writes VibrationBlade.blend beside this script (collection "VibrationBlade").
Layout (meters, Blender Z-up): grip origin at 0, blade extends +Y from the
emitter at y=0.14 to tip y=1.24. Action "Blade_Materialize" (30 fps, frames
1-60): hilt pops in (scale), blade extends out of the emitter with a small
vibration overshoot, glow strips shimmer. Unity export is a separate step
(blender-export-pipelines `export_asset` --preset unity, keep animation on).
"""
import bpy
import bmesh
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals() else os.getcwd()
OUT_BLEND = os.path.join(HERE, "VibrationBlade.blend")

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = 'METRIC'
scene.unit_settings.scale_length = 1.0
scene.unit_settings.length_unit = 'METERS'
scene.render.fps = 30
scene.frame_start = 1
scene.frame_end = 60
try:
    scene.render.engine = 'BLENDER_EEVEE_NEXT'
except Exception:
    scene.render.engine = 'BLENDER_EEVEE'
scene.render.resolution_x = 1280
scene.render.resolution_y = 720
scene.render.resolution_percentage = 100

# ---------- materials ----------
def srgb(r, g, b):
    return tuple(v ** 2.2 for v in (r, g, b))

def mat(name, rgb, rough=0.9, metal=0.0, emit=0.0, emit_rgb=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*srgb(*rgb), 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if emit > 0:
        c = emit_rgb or rgb
        bsdf.inputs["Emission Color"].default_value = (*srgb(*c), 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit
    return m

M_BLACK  = mat("BladeBlack",  (0.05, 0.055, 0.06), 0.32, 0.9)   # blade flats
M_SILVER = mat("BladeSilver", (0.75, 0.78, 0.82), 0.22, 1.0)    # blade edges / guard
M_HILT   = mat("HiltDark",    (0.08, 0.08, 0.09), 0.5, 0.6)     # tech housing
M_GRIP   = mat("GripBlack",   (0.04, 0.04, 0.045), 0.85, 0.1)   # grip
M_GLOW   = mat("GlowCyan",    (0.02, 0.05, 0.06), 0.4, 0.0, emit=3.0, emit_rgb=(0.1, 0.9, 1.0))

# ---------- collection ----------
ROOT = bpy.data.collections.new("VibrationBlade")
scene.collection.children.link(ROOT)

def link(obj):
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    ROOT.objects.link(obj)
    return obj

def empty(name, loc=(0, 0, 0), parent=None):
    o = bpy.data.objects.new(name, None)
    o.empty_display_type = 'PLAIN_AXES'
    o.empty_display_size = 0.05
    o.location = loc
    ROOT.objects.link(o)
    if parent is not None:
        o.parent = parent
    return o

def box(name, loc, dims, material, bevel=0.004, parent=None):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
    o = bpy.context.active_object
    o.name = name
    o.scale = dims
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.data.materials.append(material)
    if bevel > 0:
        mod = o.modifiers.new("bev", 'BEVEL')
        mod.width = min(bevel, min(dims) * 0.4)
        mod.segments = 2
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.ops.object.select_all(action='DESELECT')
    link(o)
    if parent is not None:
        o.parent = parent
    return o

def cyl_y(name, loc, radius, length, material, parent=None):
    """Cylinder with its axis along Y (grip direction)."""
    bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=radius, depth=length,
                                        location=loc, rotation=(math.radians(90), 0, 0))
    o = bpy.context.active_object
    o.name = name
    o.data.materials.append(material)
    bpy.ops.object.select_all(action='DESELECT')
    link(o)
    if parent is not None:
        o.parent = parent
    return o

# ---------- hierarchy ----------
blade_root = empty("BladeRoot")
hilt_group = empty("HiltGroup", parent=blade_root)

# grip + rings + pommel (axis along Y, grip centre near origin)
cyl_y("Grip", (0, -0.02, 0), 0.016, 0.24, M_GRIP, parent=hilt_group)
for i, ry in enumerate((-0.10, -0.02, 0.06)):
    cyl_y(f"GripRing_{i+1:02d}", (0, ry, 0), 0.0185, 0.012, M_HILT, parent=hilt_group)
cyl_y("Pommel", (0, -0.155, 0), 0.022, 0.03, M_SILVER, parent=hilt_group)
box("PommelGlow", (0, -0.172, 0), (0.02, 0.008, 0.02), M_GLOW, bevel=0.002, parent=hilt_group)
# emitter guard + glow slit
box("Guard", (0, 0.125, 0), (0.09, 0.045, 0.06), M_SILVER, bevel=0.006, parent=hilt_group)
box("EmitterHousing", (0, 0.105, 0), (0.055, 0.05, 0.045), M_HILT, bevel=0.005, parent=hilt_group)
box("EmitterSlit", (0, 0.152, 0), (0.05, 0.014, 0.064), M_GLOW, bevel=0.002, parent=hilt_group)

# ---------- blade (diamond section, origin at emitter base, extends +Y) ----------
rings = [  # (local_y, half_width_x, half_thickness_z) - wide enough to read edge-on
    (0.00, 0.042, 0.013),
    (0.71, 0.039, 0.012),
    (0.96, 0.026, 0.008),
    (1.10, 0.0, 0.0018),
]
verts = []
for (y, w, t) in rings:
    verts += [(0, y, t), (w, y, 0), (0, y, -t), (-w, y, 0)]
faces = []
face_mats = []  # 0=black flats (+-Z), 1=silver edges (+-X)
for r in range(len(rings) - 1):
    a, b = r * 4, (r + 1) * 4
    for s in range(4):
        s2 = (s + 1) % 4
        faces.append((a + s, b + s, b + s2, a + s2))
        face_mats.append(0 if s % 2 == 0 else 1)
faces.append(tuple(range(3, -1, -1)))  # base cap
face_mats.append(0)

blade_me = bpy.data.meshes.new("BladeMesh")
blade_me.from_pydata(verts, [], faces)
blade_me.update()
bm = bmesh.new()
bm.from_mesh(blade_me)
bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
bm.to_mesh(blade_me)
bm.free()
blade_me.materials.append(M_BLACK)
blade_me.materials.append(M_SILVER)
for poly, mi in zip(blade_me.polygons, face_mats):
    poly.material_index = mi
uv = blade_me.uv_layers.new(name="UVMap")
for poly in blade_me.polygons:
    nx, ny, nz = abs(poly.normal.x), abs(poly.normal.y), abs(poly.normal.z)
    for li in poly.loop_indices:
        v = blade_me.vertices[blade_me.loops[li].vertex_index].co
        if nz >= nx and nz >= ny:
            uv.data[li].uv = (v.x * 2, v.y * 0.5)
        elif nx >= ny:
            uv.data[li].uv = (v.z * 2, v.y * 0.5)
        else:
            uv.data[li].uv = (v.x * 2, v.z * 2)

blade = bpy.data.objects.new("Blade_Main", blade_me)
ROOT.objects.link(blade)
blade.location = (0, 0.14, 0)
blade.parent = blade_root

# Protruding glow core + tip, parented so they extend with the blade. The core
# sticks out of both flat faces, so the glow reads from flat-on AND edge-on
# angles instead of disappearing like flat strips did.
strips = []
for nm, loc, dims in (("GlowCore", (0, 0.42, 0), (0.052, 0.80, 0.027)),
                      ("GlowTip", (0, 1.0, 0), (0.022, 0.16, 0.020))):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0, 0, 0))
    o = bpy.context.active_object
    o.name = nm
    o.scale = dims
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bpy.ops.object.select_all(action='DESELECT')
    o.data.materials.append(M_GLOW)
    link(o)
    o.parent = blade
    o.location = loc
    strips.append(o)

# ---------- materialize animation (30 fps, frames 1-60) ----------
def key_scale(obj, frame, scale):
    obj.scale = scale
    obj.keyframe_insert(data_path="scale", frame=frame)

# hilt pops in
for f, s in [(1, 0.001), (5, 1.15), (9, 1.0), (60, 1.0)]:
    key_scale(hilt_group, f, (s, s, s))
# blade extends from emitter, vibration overshoot, settle
for f, sy in [(1, 0.02), (10, 0.02), (30, 1.0), (36, 1.03), (44, 1.0), (60, 1.0)]:
    key_scale(blade, f, (1.0, sy, 1.0))
# glow shimmer while extending
for strip in strips:
    base = strip.scale.copy()
    for f, zm in [(10, 1.0), (18, 1.6), (26, 1.15), (40, 1.0), (60, 1.0)]:
        strip.scale = (base.x, base.y, base.z * zm)
        strip.keyframe_insert(data_path="scale", frame=f)
# emitter glow flickers up as blade forms (Blender-side; Unity uses steady glow)
try:
    bsdf = M_GLOW.node_tree.nodes["Principled BSDF"]
    sock = bsdf.inputs["Emission Strength"]
    for f, v in [(1, 0.0), (8, 0.0), (12, 4.0), (20, 2.5), (34, 3.2), (60, 3.0)]:
        sock.default_value = v
        sock.keyframe_insert(data_path="default_value", frame=f)
except Exception as e:
    print("emission keyframe skipped:", e)

scene.frame_set(60)  # save settled (all animated scales exactly 1.0) for QA
mesh_objs = [o for o in ROOT.all_objects if o.type == 'MESH']
tris = 0
for o in mesh_objs:
    o.data.calc_loop_triangles()
    tris += len(o.data.loop_triangles)
print(f"VibrationBlade built: meshes={len(mesh_objs)} tris={tris} objects={[o.name for o in ROOT.all_objects]}")
print("actions:", [a.name for a in bpy.data.actions])
bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
print("saved:", OUT_BLEND)
