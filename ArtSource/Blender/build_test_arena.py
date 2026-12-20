"""Build Production TestArena: tactical test map for Unity (TPP shooter).

Run headless:  blender -b --factory-startup --python ArtSource/Blender/build_test_arena.py
Writes ArtSource/Blender/TestArena.blend beside this script.

Architecture & Conventions (meters, Blender Z-up; X east, Y north -> Unity +Z):
- 36x36m walled tactical arena, rotationally symmetric (South Player A <-> North Bot B).
- INDESTRUCTIBLE STRUCTURE (`STRUCT_*`, `Marking_*`, `SpawnPad_*`):
    * Ground slab, exterior asphalt apron, center plaza, decals & spawn pads
    * Reinforced perimeter boundary walls, buttress pilasters, steel coping rails, corner bastions
    * Elevated SE/NW corner catwalk platforms, structural supports, stairs, breach doorframes,
      and 4 central load-bearing columns
    None of these receive DestructiblePart in Unity; all are static & impenetrable.
- DESTRUCTIBLE TACTICAL PROPS (`SM_*`), all closed manifold solids with clean box UVs:
    * Wood: SM_WoodCrate_* (framed slatted crates), SM_WoodPallet_* (wooden pallets),
      SM_PlywoodCover_* (framed plywood cover panels)
    * Brittle Drywall: SM_DrywallPanel_* (shoot-house gypsum cover partitions)
    * Brittle Glass: SM_GlassPanel_* (tempered translucent tactical dividers + SM_GlassFrame_*)
    * Thin Sheet Metal: SM_SheetMetal_* (corrugated ribbed sheet-metal barricades)
    * Steel Drums: SM_FuelDrum_* (red hazard pressurized fuel drums with hoops/bungs),
      SM_OilDrum_* (olive/rust industrial drums)
    * Concrete / Masonry: SM_Jersey_* (sloped jersey barriers), SM_Cinderblock_* (stacked CMU walls)
    * Sandbags: SM_Sandbag_* (multi-course staggered pillow sandbag emplacements)
- Contact convention: vertical contacts sink 1.5-4cm into supports; adjacent horizontal blocks
  keep a 6-12mm joint gap so zero coplanar faces exist (clean qa_check, zero z-fighting) while
  remaining within Unity TestArenaBuilder's 2.5cm support/adjacency graph margin.
"""
import bpy
import bmesh
import math
import os
from mathutils import Vector, Euler, Matrix

HERE = os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals() else os.getcwd()
OUT_BLEND = os.path.join(HERE, "TestArena.blend")

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = 'METRIC'
scene.unit_settings.scale_length = 1.0
scene.unit_settings.length_unit = 'METERS'
try:
    scene.render.engine = 'BLENDER_EEVEE_NEXT'
except Exception:
    scene.render.engine = 'BLENDER_EEVEE'
scene.render.resolution_x = 1280
scene.render.resolution_y = 720
scene.render.resolution_percentage = 100

# ---------- shared VRAM-friendly materials (7 PBR texture sets) ----------
def srgb(r, g, b):
    return tuple(v ** 2.2 for v in (r, g, b))


MATS = {}
TEX_DIR = os.path.join(HERE, "Textures")
TEX_REPEAT = {
    "Concrete": 1.0,
    "Asphalt": 1.0,
    "Wood": 1.0,
    "Metal": 1.0,
    "Masonry": 1.0,
    "Canvas": 1.0,
    "Drywall": 1.0,
}


_IMG_CACHE = {}


def _tex_image(fname, colorspace):
    key = (fname, colorspace)
    if key in _IMG_CACHE:
        return _IMG_CACHE[key]
    p = os.path.join(TEX_DIR, fname)
    if not os.path.exists(p):
        return None
    im = bpy.data.images.load(p, check_existing=True)
    im.colorspace_settings.name = colorspace
    im.filepath = f"//Textures/{fname}"
    _IMG_CACHE[key] = im
    return im


def mat(name, rgb, rough=0.88, metal=0.0, emit=0.0, texset=None, alpha=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*srgb(*rgb), 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if alpha < 0.99:
        bsdf.inputs["Alpha"].default_value = alpha
        if "Transmission Weight" in bsdf.inputs:
            bsdf.inputs["Transmission Weight"].default_value = 0.65
    if emit > 0:
        bsdf.inputs["Emission Color"].default_value = (*srgb(*rgb), 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit
    if texset:
        tc = nt.nodes.new("ShaderNodeTexCoord")
        mp = nt.nodes.new("ShaderNodeMapping")
        rep = TEX_REPEAT.get(texset, 1.0)
        mp.inputs["Scale"].default_value = (rep, rep, rep)
        nt.links.new(tc.outputs["UV"], mp.inputs["Vector"])

        def tex_node(suffix, colorspace):
            im = _tex_image(f"{texset}_{suffix}.png", colorspace)
            if im is None:
                return None
            tn = nt.nodes.new("ShaderNodeTexImage")
            tn.image = im
            tn.extension = 'REPEAT'
            nt.links.new(mp.outputs["Vector"], tn.inputs["Vector"])
            return tn

        diff = tex_node("Diffuse", 'sRGB')
        if diff is not None:
            mix = nt.nodes.new("ShaderNodeMixRGB")
            mix.blend_type = 'MULTIPLY'
            mix.inputs[0].default_value = 1.0
            mix.inputs[1].default_value = (*srgb(*rgb), 1.0)
            nt.links.new(diff.outputs["Color"], mix.inputs[2])
            nt.links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
        rough_t = tex_node("Roughness", 'Non-Color')
        if rough_t is not None:
            nt.links.new(rough_t.outputs["Color"], bsdf.inputs["Roughness"])
        norm_t = tex_node("Normal", 'Non-Color')
        if norm_t is not None:
            nmap = nt.nodes.new("ShaderNodeNormalMap")
            nmap.inputs["Strength"].default_value = 0.75
            nt.links.new(norm_t.outputs["Color"], nmap.inputs["Color"])
            nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    MATS[name] = m
    return m


# Shared material palette (tinting the 7 shared PBR texture sets)
M_FLOOR       = mat("ConcreteFloor",   (0.45, 0.46, 0.48), 0.92, texset="Concrete")
M_FLOOR_D     = mat("ConcreteDark",    (0.32, 0.33, 0.36), 0.92, texset="Concrete")
M_WALL        = mat("ConcreteWall",    (0.54, 0.55, 0.57), 0.90, texset="Concrete")
M_COVER       = mat("CoverConcrete",   (0.62, 0.63, 0.64), 0.88, texset="Concrete")
M_MASONRY     = mat("MasonryBlock",    (0.56, 0.56, 0.55), 0.90, texset="Masonry")
M_ASPHALT     = mat("AsphaltDark",     (0.18, 0.19, 0.21), 0.96, texset="Asphalt")
M_METAL       = mat("DarkMetal",       (0.26, 0.28, 0.31), 0.42, 0.78, texset="Metal")
M_SHEET_METAL = mat("CorrugatedMetal", (0.44, 0.48, 0.52), 0.40, 0.72, texset="Metal")
M_CRATE       = mat("CrateWood",       (0.58, 0.44, 0.27), 0.82, texset="Wood")
M_CRATE_D     = mat("CrateDark",       (0.38, 0.29, 0.18), 0.85, texset="Wood")
M_PLYWOOD     = mat("PlywoodLight",    (0.68, 0.55, 0.37), 0.78, texset="Wood")
M_DRYWALL     = mat("DrywallPanel",    (0.76, 0.75, 0.71), 0.86, texset="Drywall")
M_GLASS       = mat("TemperedGlass",   (0.58, 0.78, 0.86), 0.08, 0.05, alpha=0.38)
M_BARREL      = mat("BarrelOlive",     (0.30, 0.36, 0.22), 0.52, 0.45, texset="Metal")
M_BARREL_R    = mat("BarrelRust",      (0.50, 0.31, 0.19), 0.68, 0.28, texset="Metal")
M_FUEL_RED    = mat("FuelDrumRed",     (0.66, 0.16, 0.14), 0.42, 0.52, texset="Metal")
M_SAND        = mat("SandbagOlive",    (0.54, 0.49, 0.36), 0.94, texset="Canvas")
M_MARK        = mat("MarkingWhite",    (0.84, 0.84, 0.81), 0.82)
M_ORANGE      = mat("AccentOrange",    (0.82, 0.42, 0.14), 0.76)
M_BLUE        = mat("SpawnBlue",       (0.18, 0.36, 0.66), 0.82, 0.0, 0.22)
M_RED         = mat("SpawnRed",        (0.64, 0.20, 0.16), 0.82, 0.0, 0.22)
M_YELLOW      = mat("HazardYellow",    (0.84, 0.66, 0.14), 0.78)
M_LIGHT_EMIT  = mat("CeilingLightEmissive", (0.94, 0.97, 1.00), 0.12, 0.0, 4.5)


# ---------- collections ----------
def collection(name, parent=None):
    c = bpy.data.collections.new(name)
    (parent or scene.collection).children.link(c)
    return c


ROOT      = collection("TestArena")
C_FLOOR   = collection("LEVEL_Floor", ROOT)
C_STRUCT  = collection("LEVEL_Indestructible", ROOT)
C_COVER   = collection("LEVEL_DestructibleCover", ROOT)
C_PROPS   = collection("LEVEL_DestructibleProps", ROOT)
C_SPAWN   = collection("SPAWNS", ROOT)
C_PREVIEW = collection("PreviewOnly", scene.collection)

counts = {}
_counter = {}


def uniq(prefix):
    _counter[prefix] = _counter.get(prefix, 0) + 1
    return f"{prefix}_{_counter[prefix]:02d}"


def record_count(name):
    key = "_".join(name.split("_")[:2]) if "_" in name else name
    counts[key] = counts.get(key, 0) + 1


def apply_box_uv(me, uv_scale=0.5):
    """Assign clean box-projected UVs in mesh local space (no degenerate faces)."""
    if not me.uv_layers:
        uv_layer = me.uv_layers.new(name="UVMap")
    else:
        uv_layer = me.uv_layers.active
    for poly in me.polygons:
        n = poly.normal
        nx, ny, nz = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if nz >= nx and nz >= ny:
                u, w = v.x * uv_scale, v.y * uv_scale
            elif nx >= ny:
                u, w = v.y * uv_scale, v.z * uv_scale
            else:
                u, w = v.x * uv_scale, v.z * uv_scale
            uv_layer.data[li].uv = (u, w)


def triangulate_ngons(bm):
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons)


def make_mesh_obj(name, col, bm, material, loc=(0, 0, 0), rotz=0.0, sink=0.0, uv_scale=0.5, smooth_angle=None):
    triangulate_ngons(bm)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    me = bpy.data.meshes.new(name + "Mesh")
    bm.to_mesh(me)
    bm.free()
    me.update()
    apply_box_uv(me, uv_scale=uv_scale)
    if smooth_angle is not None:
        # Smooth only faces sharing dihedral angle below threshold; otherwise keep crisp shading
        for poly in me.polygons:
            poly.use_smooth = True
    me.materials.append(material)
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.location = (loc[0], loc[1], loc[2] - sink)
    obj.rotation_euler = (0.0, 0.0, rotz)
    record_count(name)
    return obj


def box(name, col, loc, dims, material, rotz=0.0, bevel=0.025, segments=2, sink=0.0, uv_scale=0.5):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=dims, verts=bm.verts)
    bw = min(bevel, min(dims) * 0.36) if (bevel > 0 and min(dims) > 0.03) else 0.0
    if bw > 0.002:
        bmesh.ops.bevel(
            bm,
            geom=list(bm.edges),
            offset=bw,
            segments=segments,
            profile=0.5,
            affect='EDGES',
            clamp_overlap=True,
        )
    return make_mesh_obj(name, col, bm, material, loc, rotz, sink=sink, uv_scale=uv_scale)


def beam_between(name, col, p0, p1, width_y, thick_z, material, uv_scale=0.5):
    """Build a solid rectangular structural strut/brace spanning from 3D point p0 to p1."""
    v0 = Vector(p0)
    v1 = Vector(p1)
    delta = v1 - v0
    length = delta.length
    if length < 0.01:
        return None
    mid = (v0 + v1) * 0.5
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=(length, width_y, thick_z), verts=bm.verts)
    bmesh.ops.bevel(
        bm,
        geom=list(bm.edges),
        offset=min(width_y, thick_z) * 0.15,
        segments=1,
        profile=0.5,
        affect='EDGES',
        clamp_overlap=True,
    )
    obj = make_mesh_obj(name, col, bm, material, mid, 0.0, sink=0.0, uv_scale=uv_scale)
    quat = delta.normalized().to_track_quat('X', 'Z')
    obj.rotation_euler = quat.to_euler()
    return obj


def prism(name, col, profile, length, material, loc, rotz=0.0, sink=0.0, uv_scale=0.5):
    """Extrude a closed 2D XZ profile along Y by `length` with triangulated caps."""
    n = len(profile)
    bm = bmesh.new()
    back_v = [bm.verts.new((x, -length * 0.5, z)) for (x, z) in profile]
    front_v = [bm.verts.new((x, length * 0.5, z)) for (x, z) in profile]
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((back_v[i], back_v[j], front_v[j], front_v[i]))
    bm.faces.new(list(reversed(back_v)))
    bm.faces.new(front_v)
    return make_mesh_obj(name, col, bm, material, loc, rotz, sink=sink, uv_scale=uv_scale)


def lathe_solid(name, col, rings, segs, material, loc, rotz=0.0, sink=0.0, uv_scale=0.8):
    """Build a closed manifold revolved solid from [(radius, z), ...] with triangulated end caps."""
    bm = bmesh.new()
    ring_verts = []
    for r, z in rings:
        rv = []
        for s in range(segs):
            ang = 2.0 * math.pi * s / segs
            rv.append(bm.verts.new((math.cos(ang) * r, math.sin(ang) * r, z)))
        ring_verts.append(rv)
    for ri in range(len(ring_verts) - 1):
        a = ring_verts[ri]
        b = ring_verts[ri + 1]
        for s in range(segs):
            sn = (s + 1) % segs
            bm.faces.new((a[s], a[sn], b[sn], b[s]))
    # Bottom and top center fan vertices -> pure triangles, zero n-gons
    bot_c = bm.verts.new((0.0, 0.0, rings[0][1]))
    top_c = bm.verts.new((0.0, 0.0, rings[-1][1]))
    for s in range(segs):
        sn = (s + 1) % segs
        bm.faces.new((bot_c, ring_verts[0][sn], ring_verts[0][s]))
        bm.faces.new((top_c, ring_verts[-1][s], ring_verts[-1][sn]))
    return make_mesh_obj(name, col, bm, material, loc, rotz, sink=sink, uv_scale=uv_scale)


# ---------- realistic prop builders ----------

def wood_crate(x, y, z_base, rotz_deg=0.0, size=1.0):
    """Realistic slatted cargo crate: 4 solid destructible quadrant modules with beveled batten frame detail."""
    r = math.radians(rotz_deg)
    sink = 0.030 if z_base > 0.1 else 0.020
    gap = 0.008
    qs = (size - gap) * 0.5
    off_d = (qs + gap) * 0.5
    for qi, (qx, qy) in enumerate([(-1, -1), (1, -1), (-1, 1), (1, 1)]):
        off = Vector((qx * off_d, qy * off_d, 0.0))
        off.rotate(Euler((0, 0, r)))
        m = M_CRATE if qi % 2 == 0 else M_CRATE_D
        # Build a recessed-panel crate quadrant using bmesh inset on outer faces
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        bmesh.ops.scale(bm, vec=(qs, qs, size), verts=bm.verts)
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=0.014, segments=1, affect='EDGES', clamp_overlap=True)
        # Inset the 2 exterior side faces + top face to form realistic crate batten framing
        bm.faces.ensure_lookup_table()
        outer_faces = []
        for f in bm.faces:
            if f.calc_area() < 0.08:
                continue
            n = f.normal
            if (n.x * qx > 0.85) or (n.y * qy > 0.85) or (n.z > 0.85):
                outer_faces.append(f)
        if outer_faces:
            res = bmesh.ops.inset_individual(bm, faces=outer_faces, thickness=0.055, depth=-0.018)
            _ = res
        make_mesh_obj(
            uniq("SM_WoodCrate"), C_PROPS, bm, m,
            (x + off.x, y + off.y, z_base + size * 0.5),
            r, sink=sink, uv_scale=0.85
        )


def wood_pallet(x, y, z_base=0.0, rotz_deg=0.0, upright=False):
    """Wooden shipping pallet (either flat stackable deck or upright angled cover)."""
    r = math.radians(rotz_deg)
    sink = 0.020
    if not upright:
        # 2 destructible half-pallet modules side by side with slat ribs
        for side in (-0.31, 0.31):
            off = Vector((side, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            box(uniq("SM_WoodPallet"), C_PROPS, (x + off.x, y + off.y, z_base + 0.085),
                (0.60, 1.05, 0.17), M_PLYWOOD, r, bevel=0.012, segments=1, sink=sink, uv_scale=0.9)
    else:
        # Standing wooden pallet barricade (3 vertical slat panels + base feet)
        for idx, sx in enumerate((-0.44, 0.0, 0.44)):
            off = Vector((sx, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            box(uniq("SM_WoodPallet"), C_PROPS, (x + off.x, y + off.y, z_base + 0.58),
                (0.42, 0.14, 1.16), M_CRATE if idx != 1 else M_PLYWOOD, r,
                bevel=0.012, segments=1, sink=sink, uv_scale=0.9)


def plywood_cover(x, y, rotz_deg=0.0):
    """Framed thin tactical plywood cover panel (penetrable wood cover, 2x2 destructible panels + steel base feet)."""
    r = math.radians(rotz_deg)
    # Two heavy base anchor feet (metal)
    for fx in (-0.82, 0.82):
        off = Vector((fx, 0.0, 0.0))
        off.rotate(Euler((0, 0, r)))
        box(uniq("SM_PlywoodStand"), C_PROPS, (x + off.x, y + off.y, 0.055),
            (0.18, 0.58, 0.11), M_METAL, r, bevel=0.01, segments=1, sink=0.02)
    # 2x2 thin plywood panels (0.075m lower, 0.070m upper so overlap has zero coplanar faces)
    panel_w = 1.08
    panel_h = 0.64
    gap = 0.010
    for col_i, px in enumerate((-0.55, 0.55)):
        for row_i, pz in enumerate((0.40, 0.995)):
            off = Vector((px, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            sk = 0.025 if row_i == 0 else 0.015
            thick = 0.076 if row_i == 0 else 0.070
            box(uniq("SM_PlywoodCover"), C_COVER, (x + off.x, y + off.y, pz),
                (panel_w - gap, thick, panel_h), M_PLYWOOD if (col_i + row_i) % 2 == 0 else M_CRATE,
                r, bevel=0.008, segments=1, sink=sk, uv_scale=0.75)


def drywall_partition(x, y, rotz_deg=0.0, width=2.4, height=1.95):
    """Shoot-house framed drywall/plaster partition (3x2 brittle penetrable gypsum panels)."""
    r = math.radians(rotz_deg)
    # Steel base track (indestructible anchor feel or light metal stand)
    box(uniq("SM_DrywallTrack"), C_COVER, (x, y, 0.045),
        (width + 0.08, 0.24, 0.09), M_METAL, r, bevel=0.008, segments=1, sink=0.02)
    cols = 3
    rows = 2
    gap = 0.010
    pw = (width - gap * (cols - 1)) / cols
    ph = (height - 0.08) / rows
    for ci in range(cols):
        px = -width * 0.5 + pw * 0.5 + ci * (pw + gap)
        for ri in range(rows):
            pz = 0.08 + ph * 0.5 + ri * ph
            off = Vector((px, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            sk = 0.022 if ri == 0 else 0.032
            box(uniq("SM_DrywallPanel"), C_COVER, (x + off.x, y + off.y, pz),
                (pw, 0.11, ph), M_DRYWALL, r, bevel=0.008, segments=1, sink=sk, uv_scale=0.6)


def glass_divider(x, y, rotz_deg=0.0, width=1.9, height=1.65):
    """Metal-framed tempered glass/acrylic tactical observation divider (ultra-penetrable brittle glass)."""
    r = math.radians(rotz_deg)
    # Metal frame: base sill + 2 vertical posts + top lintel
    box(uniq("SM_GlassFrame"), C_COVER, (x, y, 0.06), (width + 0.12, 0.22, 0.12),
        M_METAL, r, bevel=0.01, segments=1, sink=0.02)
    for sx in (-1, 1):
        off = Vector((sx * (width * 0.5 + 0.04), 0.0, 0.0))
        off.rotate(Euler((0, 0, r)))
        box(uniq("SM_GlassFrame"), C_COVER, (x + off.x, y + off.y, height * 0.5 + 0.05),
            (0.08, 0.12, height), M_METAL, r, bevel=0.008, segments=1, sink=0.03)
    box(uniq("SM_GlassFrame"), C_COVER, (x, y, height + 0.08), (width + 0.16, 0.13, 0.08),
        M_METAL, r, bevel=0.008, segments=1, sink=0.04)
    # Two tempered glass panes inside the frame
    pane_w = (width - 0.03) * 0.5
    for sx in (-1, 1):
        off = Vector((sx * (pane_w * 0.5 + 0.010), 0.0, 0.0))
        off.rotate(Euler((0, 0, r)))
        box(uniq("SM_GlassPanel"), C_COVER, (x + off.x, y + off.y, height * 0.5 + 0.05),
            (pane_w, 0.042, height - 0.04), M_GLASS, r, bevel=0.004, segments=1, sink=0.025, uv_scale=0.5)


def corrugated_sheet_mesh(name, col, length, height, thickness, waves, amp, material, loc, rotz=0.0, sink=0.0):
    """Build a clean manifold corrugated sheet-metal panel with quad end caps (zero concave cap self-overlap)."""
    bm = bmesh.new()
    steps = waves * 2
    half_l = length * 0.5
    front_b, back_b, front_f, back_f = [], [], [], []
    for i in range(steps + 1):
        z = (i / steps) * height
        x_off = amp * (1.0 if i % 2 == 0 else -1.0)
        front_b.append(bm.verts.new((x_off + thickness * 0.5, -half_l, z)))
        back_b.append(bm.verts.new((x_off - thickness * 0.5, -half_l, z)))
        front_f.append(bm.verts.new((x_off + thickness * 0.5,  half_l, z)))
        back_f.append(bm.verts.new((x_off - thickness * 0.5,  half_l, z)))
    for i in range(steps):
        # Front ribbed face & back ribbed face
        bm.faces.new((front_b[i], front_f[i], front_f[i + 1], front_b[i + 1]))
        bm.faces.new((back_b[i], back_b[i + 1], back_f[i + 1], back_f[i]))
        # Clean convex quad end caps per strip (no concave n-gon!)
        bm.faces.new((back_b[i], front_b[i], front_b[i + 1], back_b[i + 1]))
        bm.faces.new((front_f[i], back_f[i], back_f[i + 1], front_f[i + 1]))
    # Bottom & top closure strips
    bm.faces.new((back_b[0], back_f[0], front_f[0], front_b[0]))
    bm.faces.new((front_b[-1], front_f[-1], back_f[-1], back_b[-1]))
    return make_mesh_obj(name, col, bm, material, loc, rotz, sink=sink, uv_scale=0.8)


def sheet_metal_barricade(x, y, rotz_deg=0.0):
    """Corrugated sheet-metal tactical barricade (2 ribbed sheet-metal panels + A-frame steel legs)."""
    r = math.radians(rotz_deg)
    panel_len = 1.04
    for sx in (-0.53, 0.53):
        off = Vector((sx, 0.0, 0.0))
        off.rotate(Euler((0, 0, r)))
        corrugated_sheet_mesh(
            uniq("SM_SheetMetal"), C_COVER, panel_len, 1.24, 0.052, 5, 0.022,
            M_SHEET_METAL, (x + off.x, y + off.y, 0.0), r + math.pi * 0.5, sink=0.025
        )
    # Supporting steel A-frame feet behind the barrier
    for sx in (-0.82, 0.82):
        off = Vector((sx, -0.22, 0.0))
        off.rotate(Euler((0, 0, r)))
        box(uniq("SM_MetalStrut"), C_COVER, (x + off.x, y + off.y, 0.06),
            (0.10, 0.52, 0.12), M_METAL, r, bevel=0.008, segments=1, sink=0.02)


def steel_drum(x, y, fuel=False, rusted=False):
    """Realistic 55-gallon steel oil/fuel drum with raised rolling hoops, chime rims & bung cap."""
    prefix = "SM_FuelDrum" if fuel else "SM_OilDrum"
    mat_body = M_FUEL_RED if fuel else (M_BARREL_R if rusted else M_BARREL)
    # Lower half of drum with bottom chime + lower rolling hoop (r=0.315)
    lower_rings = [
        (0.325, 0.00),
        (0.335, 0.03),
        (0.315, 0.06),
        (0.315, 0.30),
        (0.342, 0.325),
        (0.342, 0.365),
        (0.315, 0.39),
        (0.315, 0.49),
    ]
    lathe_solid(uniq(prefix), C_PROPS, lower_rings, 18, mat_body, (x, y, 0.0), sink=0.022, uv_scale=0.9)

    # Upper half of drum slightly stepped (r=0.310 vs 0.315) so seam overlap has zero coplanar faces
    upper_rings = [
        (0.310, 0.00),
        (0.310, 0.12),
        (0.339, 0.145),
        (0.339, 0.185),
        (0.310, 0.21),
        (0.310, 0.44),
        (0.334, 0.465),
        (0.334, 0.495),
        (0.302, 0.50),
    ]
    lathe_solid(uniq(prefix), C_PROPS, upper_rings, 18, mat_body, (x, y, 0.48), sink=0.035, uv_scale=0.9)

    # Hazard yellow band on fuel drums / dark steel top bung cap
    if fuel:
        band_rings = [(0.348, 0.0), (0.348, 0.095)]
        lathe_solid(uniq("SM_FuelDrumBand"), C_PROPS, band_rings, 18, M_YELLOW, (x, y, 0.46), sink=0.035, uv_scale=1.0)
    bung_rings = [(0.045, 0.0), (0.045, 0.045)]
    lathe_solid(uniq(prefix + "Cap"), C_PROPS, bung_rings, 10, M_METAL, (x + 0.13, y + 0.05, 0.945), sink=0.025, uv_scale=1.0)


JERSEY_PROFILE = [
    (-0.33, 0.00), (0.33, 0.00), (0.31, 0.16), (0.20, 0.46),
    (0.14, 0.86), (0.10, 1.04), (-0.10, 1.04), (-0.14, 0.86),
    (-0.20, 0.46), (-0.31, 0.16),
]


def jersey(x, y, rotz_deg, material=M_COVER):
    """Concrete New Jersey barrier: 3 solid prism sections with clean expansion joints."""
    r = math.radians(rotz_deg)
    for off in (-0.82, 0.0, 0.82):
        o = Vector((0.0, off, 0.0))
        o.rotate(Euler((0, 0, r)))
        prism(uniq("SM_Jersey"), C_COVER, JERSEY_PROFILE, 0.79, material,
              (x + o.x, y + o.y, 0.0), r, sink=0.030, uv_scale=0.55)


def cinderblock_wall(x, y, length=3.2, rotz_deg=0.0, height=1.18, courses=2):
    """Stacked CMU cinderblock low cover wall (staggered running-bond solid blocks, thick impenetrable masonry)."""
    r = math.radians(rotz_deg)
    seg = 0.80
    ch = height / courses
    gap = 0.010
    thick = 0.44
    for ci in range(courses):
        z_mid = ci * ch + ch * 0.5
        sink = 0.022 + ci * 0.018
        offset = seg * 0.5 if ci % 2 == 1 else 0.0
        pts = {-length * 0.5, length * 0.5}
        cur = -length * 0.5 + offset
        while cur < length * 0.5:
            if cur > -length * 0.5:
                pts.add(round(cur, 4))
            cur += seg
        pts = sorted(pts)
        for i in range(len(pts) - 1):
            a, b = pts[i], pts[i + 1]
            sl = (b - a) - gap
            if sl < 0.18:
                continue
            mid = (a + b) * 0.5
            off = Vector((mid, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            box(uniq("SM_Cinderblock"), C_COVER, (x + off.x, y + off.y, z_mid),
                (sl, thick, ch), M_MASONRY, r, bevel=0.016, segments=1, sink=sink, uv_scale=0.65)


def sandbag_pillow(name, col, loc, dims, rotz=0.0, sink=0.02):
    """Plump rounded pillow-shaped sandbag mesh (closed manifold, clean UVs)."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=dims, verts=bm.verts)
    bmesh.ops.bevel(
        bm,
        geom=list(bm.edges),
        offset=min(dims) * 0.34,
        segments=2,
        profile=0.55,
        affect='EDGES',
        clamp_overlap=True,
    )
    # Pinch outer ends slightly along X for authentic filled-sack silhouette
    half_x = dims[0] * 0.5
    for v in bm.verts:
        t = abs(v.co.x) / max(half_x, 0.001)
        pinch = 1.0 - 0.18 * (t * t)
        v.co.z *= pinch
        v.co.y *= (1.0 - 0.10 * (t * t))
    return make_mesh_obj(name, col, bm, M_SAND, loc, rotz, sink=sink, uv_scale=1.1)


def sandbags(x, y, rotz_deg):
    """Authentic 3-course staggered stacked sandbag emplacement (10 individual pillow bags)."""
    r = math.radians(rotz_deg)
    # Course 0 (bottom): 4 bags side-by-side
    # Course 1 (middle): 3 staggered bags
    # Course 2 (top):    3 bags slightly shifted
    layout = [
        # (course_z, sink, [x_offsets], bag_dims)
        (0.16, 0.020, [-0.99, -0.33, 0.33, 0.99], (0.64, 0.56, 0.32)),
        (0.45, 0.036, [-0.67, 0.00, 0.67],        (0.65, 0.52, 0.31)),
        (0.73, 0.048, [-0.62, 0.04, 0.70],        (0.62, 0.48, 0.30)),
    ]
    for zc, sk, xs, dims in layout:
        for bx in xs:
            off = Vector((bx, 0.0, 0.0))
            off.rotate(Euler((0, 0, r)))
            sandbag_pillow(uniq("SM_Sandbag"), C_COVER, (x + off.x, y + off.y, zc), dims, r, sink=sk)


# ==============================================================================
# 1. INDESTRUCTIBLE FLOOR, APRON & LANE MARKINGS (`STRUCT_*`, `Marking_*`, `SpawnPad_*`)
# ==============================================================================
box("STRUCT_ArenaSlab", C_FLOOR, (0, 0, -0.25), (36.8, 36.8, 0.5), M_FLOOR, 0, bevel=0.02, segments=1, uv_scale=0.22)
box("STRUCT_GroundApron_Decal", C_FLOOR, (0, 0, -0.74), (64.0, 64.0, 0.5), M_ASPHALT, 0, bevel=0.0, uv_scale=0.18)
box("STRUCT_CenterPlaza_Decal", C_FLOOR, (0, 0, -0.008), (10.8, 10.8, 0.04), M_FLOOR_D, 0, bevel=0.0, uv_scale=0.25)

for i, y in enumerate(range(-13, 14, 2)):
    if abs(y) < 3:
        continue
    box(f"Marking_CenterDash_{i:02d}", C_FLOOR, (0, y, 0.016), (0.18, 1.1, 0.03), M_MARK, 0, bevel=0.0)

# Spawn pads + borders
for nm, y, m in (("SpawnPad_A", -14.8, M_BLUE), ("SpawnPad_B", 14.8, M_RED)):
    box(nm + "_Decal", C_FLOOR, (0, y, 0.005), (5.0, 4.0, 0.03), m, 0, bevel=0.0)
    for side, yy in (("BorderN", y + 2.12), ("BorderS", y - 2.12)):
        for sxx in (-1.525, 1.525):
            box(nm + side, C_FLOOR, (sxx, yy, 0.013), (2.25, 0.18, 0.024), M_ORANGE, 0, bevel=0.0)

# Subtle ballistic test-lane ground stripes (West = Light Penetrable, East = Thick Impenetrable)
for sy in (-1, 1):
    # Yellow dashed strip leading toward light penetration lane
    box(uniq("Marking_LightLane"), C_FLOOR, (-4.2 * sy, -11.8 * sy, 0.012), (4.6, 0.14, 0.022), M_YELLOW, 0, bevel=0.0)
    # Orange strip leading toward thick blocking cover lane
    box(uniq("Marking_ThickLane"), C_FLOOR, (4.2 * sy, -11.8 * sy, 0.012), (4.6, 0.14, 0.022), M_ORANGE, 0, bevel=0.0)


# ==============================================================================
# 2. INDESTRUCTIBLE PERIMETER BOUNDARY WALLS & STRUCTURAL FRAMES (`STRUCT_*`)
# ==============================================================================
# Solid monolithic reinforced concrete perimeter boundary walls (3.6m tall, 0.70m thick)
box("STRUCT_PerimeterNorth", C_STRUCT, (0.0,  18.15, 1.80), (37.0, 0.70, 3.60), M_WALL, 0, bevel=0.03, segments=1, sink=0.04, uv_scale=0.25)
box("STRUCT_PerimeterSouth", C_STRUCT, (0.0, -18.15, 1.80), (37.0, 0.70, 3.60), M_WALL, 0, bevel=0.03, segments=1, sink=0.04, uv_scale=0.25)
box("STRUCT_PerimeterEast",  C_STRUCT, ( 18.15, 0.0, 1.80), (0.70, 35.6, 3.60), M_WALL, 0, bevel=0.03, segments=1, sink=0.06, uv_scale=0.25)
box("STRUCT_PerimeterWest",  C_STRUCT, (-18.15, 0.0, 1.80), (0.70, 35.6, 3.60), M_WALL, 0, bevel=0.03, segments=1, sink=0.06, uv_scale=0.25)

# Heavy steel top coping rails along perimeter walls
box("STRUCT_PerimeterRailNorth", C_STRUCT, (0.0,  18.15, 3.66), (37.2, 0.88, 0.22), M_METAL, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.4)
box("STRUCT_PerimeterRailSouth", C_STRUCT, (0.0, -18.15, 3.66), (37.2, 0.88, 0.22), M_METAL, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.4)
box("STRUCT_PerimeterRailEast",  C_STRUCT, ( 18.15, 0.0, 3.66), (0.88, 35.8, 0.22), M_METAL, 0, bevel=0.02, segments=1, sink=0.08, uv_scale=0.4)
box("STRUCT_PerimeterRailWest",  C_STRUCT, (-18.15, 0.0, 3.66), (0.88, 35.8, 0.22), M_METAL, 0, bevel=0.02, segments=1, sink=0.08, uv_scale=0.4)

# Architectural concrete pilasters along inner perimeter faces (realistic industrial concrete framing)
for pos in (-12.0, -6.0, 0.0, 6.0, 12.0):
    box(uniq("STRUCT_PerimeterPilaster"), C_STRUCT, (pos,  17.70, 1.78), (0.72, 0.42, 3.56), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.05, uv_scale=0.35)
    box(uniq("STRUCT_PerimeterPilaster"), C_STRUCT, (pos, -17.70, 1.78), (0.72, 0.42, 3.56), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.05, uv_scale=0.35)
    box(uniq("STRUCT_PerimeterPilaster"), C_STRUCT, ( 17.70, pos, 1.78), (0.42, 0.72, 3.56), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.07, uv_scale=0.35)
    box(uniq("STRUCT_PerimeterPilaster"), C_STRUCT, (-17.70, pos, 1.78), (0.42, 0.72, 3.56), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.07, uv_scale=0.35)

# Corner reinforced bastions (indestructible)
for sx in (-1, 1):
    for sy in (-1, 1):
        box(uniq("STRUCT_CornerBastion"), C_STRUCT, (sx * 17.65, sy * 17.65, 2.15),
            (1.35, 1.35, 4.30), M_FLOOR_D, 0, bevel=0.03, segments=1, sink=0.08, uv_scale=0.3)
        box(uniq("STRUCT_CornerBastionCap"), C_STRUCT, (sx * 17.65, sy * 17.65, 4.34),
            (1.55, 1.55, 0.22), M_METAL, 0, bevel=0.02, segments=1, sink=0.10, uv_scale=0.45)

# Structural reinforced-concrete divider frames & breach lintels (indestructible arena framing)
for sx in (-1, 1):
    x = sx * 11.4
    # Flanking structural concrete walls along east/west corridors
    box(uniq("STRUCT_BreachWall"), C_STRUCT, (x, -10.8, 1.45), (0.48, 13.4, 2.90), M_WALL, 0, bevel=0.025, segments=1, sink=0.04, uv_scale=0.3)
    box(uniq("STRUCT_BreachWall"), C_STRUCT, (x,  10.8, 1.45), (0.48, 13.4, 2.90), M_WALL, 0, bevel=0.025, segments=1, sink=0.04, uv_scale=0.3)
    # Heavy steel-trimmed doorway lintel spanning the 8.2m opening with a central structural column
    box(uniq("STRUCT_BreachLintel"), C_STRUCT, (x, 0.0, 2.66), (0.58, 8.6, 0.48), M_METAL, 0, bevel=0.02, segments=1, sink=0.04, uv_scale=0.4)
    box(uniq("STRUCT_BreachColumn"), C_STRUCT, (x, -4.1, 1.45), (0.64, 0.64, 2.90), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.35)
    box(uniq("STRUCT_BreachColumn"), C_STRUCT, (x,  4.1, 1.45), (0.64, 0.64, 2.90), M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.35)

# Central structural columns (4 indestructible concrete+steel columns defining mid-arena)
for sx in (-1, 1):
    for sy in (-1, 1):
        box(uniq("STRUCT_CenterPillar"), C_STRUCT, (sx * 5.8, sy * 5.8, 1.50), (0.76, 0.76, 3.00),
            M_FLOOR_D, 0, bevel=0.03, segments=1, sink=0.04, uv_scale=0.35)
        box(uniq("STRUCT_CenterPillarBase"), C_STRUCT, (sx * 5.8, sy * 5.8, 0.14), (0.94, 0.94, 0.28),
            M_METAL, 0, bevel=0.02, segments=1, sink=0.03, uv_scale=0.5)
        box(uniq("STRUCT_CenterPillarCap"), C_STRUCT, (sx * 5.8, sy * 5.8, 3.04), (0.98, 0.98, 0.20),
            M_METAL, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.5)

# Indestructible elevated corner catwalks/platforms (SE & NW) with destructible tactical cover on top
def structural_platform(cx, cy):
    sx = 1 if cx > 0 else -1
    sy = 1 if cy > 0 else -1
    # Heavy indestructible concrete core + top steel-trimmed deck slab (clear of BreachWall at x=±11.4)
    box(uniq("STRUCT_PlatformCore"), C_STRUCT, (cx, cy, 1.15), (5.4, 5.4, 2.30),
        M_WALL, 0, bevel=0.03, segments=1, sink=0.04, uv_scale=0.28)
    box(uniq("STRUCT_PlatformDeck"), C_STRUCT, (cx, cy, 2.38), (5.65, 5.65, 0.22),
        M_FLOOR_D, 0, bevel=0.02, segments=1, sink=0.06, uv_scale=0.30)
    # Steel catwalk edge trim beam (sits proudly outside deck edges, distinct height/sink -> zero coplanar faces)
    box(uniq("STRUCT_CatwalkBeam"), C_STRUCT, (cx - sx * 2.86, cy, 2.40), (0.16, 5.74, 0.28),
        M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.5)
    box(uniq("STRUCT_CatwalkBeam"), C_STRUCT, (cx, cy - sy * 2.86, 2.42), (5.54, 0.16, 0.28),
        M_METAL, 0, bevel=0.015, segments=1, sink=0.05, uv_scale=0.5)
    # Solid indestructible concrete stairs on the inner Y face
    y_face = cy - sy * 2.82
    stair_dir = -sy
    for k in range(1, 7):
        top_z = k * 0.40
        cy_step = y_face + stair_dir * ((6 - k) * 0.55 + 0.275)
        box(uniq("STRUCT_PlatformStairs"), C_STRUCT, (cx, cy_step, top_z * 0.5),
            (2.20, 0.56, top_z), M_COVER, 0, bevel=0.015, segments=1, sink=0.02 + k * 0.004, uv_scale=0.4)

    # Destructible cover ON TOP of the indestructible platform deck (z_base = 2.43)
    wood_crate(cx - sx * 1.4, cy - sy * 1.2, 2.43, 15 * sx, size=0.90)
    r_x = 0.0 if sy < 0 else 180.0
    box(uniq("SM_Cinderblock"), C_COVER, (cx + sx * 0.7, cy - sy * 2.30, 2.43 + 0.46),
        (1.6, 0.40, 0.92), M_MASONRY, math.radians(r_x), bevel=0.015, segments=1, sink=0.03, uv_scale=0.65)
    box(uniq("SM_SheetMetal"), C_COVER, (cx - sx * 2.30, cy + sy * 0.6, 2.43 + 0.52),
        (0.08, 1.75, 1.04), M_SHEET_METAL, 0, bevel=0.008, segments=1, sink=0.03, uv_scale=0.75)


structural_platform(14.7, -14.7)   # SE
structural_platform(-14.7, 14.7)   # NW (180 twin)


# ==============================================================================
# 2B. INDESTRUCTIBLE INDUSTRIAL FACILITY CEILING, TRUSSES & SKYLIGHTS (`STRUCT_Ceiling*`)
# ==============================================================================
# Upper perimeter concrete walls (Z = 3.60 .. 8.55m, slightly recessed thickness so zero coplanar faces)
box("STRUCT_CeilingWallNorth", C_STRUCT, (0.0,  18.18, 6.08), (36.8, 0.56, 4.92), M_WALL, 0, bevel=0.025, segments=1, sink=0.04, uv_scale=0.24)
box("STRUCT_CeilingWallSouth", C_STRUCT, (0.0, -18.18, 6.08), (36.8, 0.56, 4.92), M_WALL, 0, bevel=0.025, segments=1, sink=0.04, uv_scale=0.24)

# East & West upper walls with recessed industrial clerestory window bands (Z = 5.45 .. 7.05)
for sx, tag in ((1, "East"), (-1, "West")):
    wx = sx * 18.18
    # Lower concrete spandrel band (spans cleanly between corner risers, Y in [-17.2, +17.2])
    box(f"STRUCT_CeilingSpandrel{tag}", C_STRUCT, (wx, 0.0, 4.54), (0.56, 34.8, 1.88), M_WALL, 0, bevel=0.02, segments=1, sink=0.04, uv_scale=0.25)
    # Upper concrete header band
    box(f"STRUCT_CeilingHeader{tag}",   C_STRUCT, (wx, 0.0, 7.77), (0.56, 34.8, 1.44), M_WALL, 0, bevel=0.02, segments=1, sink=0.04, uv_scale=0.25)
    # Steel sill & lintel trim framing the clerestory band (centered on wx, proud on both faces)
    box(f"STRUCT_CeilingClerestorySill{tag}",   C_STRUCT, (wx, 0.0, 5.48), (0.72, 34.6, 0.14), M_METAL, 0, bevel=0.015, segments=1, uv_scale=0.45)
    box(f"STRUCT_CeilingClerestoryLintel{tag}", C_STRUCT, (wx, 0.0, 7.04), (0.72, 34.6, 0.14), M_METAL, 0, bevel=0.015, segments=1, uv_scale=0.45)
    # Indestructible clerestory glazing panes between structural wall columns
    for by in (-15.0, -9.0, -3.0, 3.0, 9.0, 15.0):
        box(uniq("STRUCT_CeilingClerestoryGlass"), C_STRUCT, (wx, by, 6.26), (0.08, 5.45, 1.48),
            M_GLASS, 0, bevel=0.004, segments=1, uv_scale=0.4)
        # Vertical clerestory steel mullion splitting each bay
        box(uniq("STRUCT_CeilingClerestoryMullion"), C_STRUCT, (wx, by, 6.26), (0.24, 0.12, 1.52),
            M_METAL, 0, bevel=0.01, segments=1, uv_scale=0.5)

# Upper perimeter steel ring-beam cornice (Z = 8.42)
box("STRUCT_CeilingCorniceNorth", C_STRUCT, (0.0,  18.15, 8.48), (37.6, 0.96, 0.34), M_METAL, 0, bevel=0.02, segments=1, uv_scale=0.4)
box("STRUCT_CeilingCorniceSouth", C_STRUCT, (0.0, -18.15, 8.48), (37.6, 0.96, 0.34), M_METAL, 0, bevel=0.02, segments=1, uv_scale=0.4)
box("STRUCT_CeilingCorniceEast",  C_STRUCT, ( 18.15, 0.0, 8.44), (0.96, 35.4, 0.30), M_METAL, 0, bevel=0.02, segments=1, uv_scale=0.4)
box("STRUCT_CeilingCorniceWest",  C_STRUCT, (-18.15, 0.0, 8.44), (0.96, 35.4, 0.30), M_METAL, 0, bevel=0.02, segments=1, uv_scale=0.4)

# Vertical steel wall columns rising from perimeter pilasters up to the roof ring-beam
for pos in (-12.0, -6.0, 0.0, 6.0, 12.0):
    box(uniq("STRUCT_CeilingWallColumn"), C_STRUCT, (pos,  17.64, 5.95), (0.48, 0.34, 4.92), M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.45)
    box(uniq("STRUCT_CeilingWallColumn"), C_STRUCT, (pos, -17.64, 5.95), (0.48, 0.34, 4.92), M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.45)
    box(uniq("STRUCT_CeilingWallColumn"), C_STRUCT, ( 17.64, pos, 5.95), (0.34, 0.48, 4.92), M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.45)
    box(uniq("STRUCT_CeilingWallColumn"), C_STRUCT, (-17.64, pos, 5.95), (0.34, 0.48, 4.92), M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.45)

# Corner structural steel towers connecting bastions to roof cornice
for sx in (-1, 1):
    for sy in (-1, 1):
        box(uniq("STRUCT_CeilingCornerRiser"), C_STRUCT, (sx * 17.65, sy * 17.65, 6.46),
            (0.96, 0.96, 4.44), M_METAL, 0, bevel=0.02, segments=1, sink=0.04, uv_scale=0.4)

# 4 Central steel riser columns connecting the mid-arena pillars to the roof truss grid
for sx in (-1, 1):
    for sy in (-1, 1):
        box(uniq("STRUCT_CeilingCenterRiser"), C_STRUCT, (sx * 5.8, sy * 5.8, 5.30),
            (0.42, 0.42, 4.62), M_METAL, 0, bevel=0.015, segments=1, sink=0.04, uv_scale=0.45)
        box(uniq("STRUCT_CeilingCenterBracket"), C_STRUCT, (sx * 5.8, sy * 5.8, 7.52),
            (0.68, 0.68, 0.24), M_METAL, 0, bevel=0.015, segments=1, sink=0.02, uv_scale=0.5)

# 5 Main East-West Structural Steel Roof Trusses (Y = -12, -6, 0, +6, +12)
TRUSS_YS = (-12.0, -6.0, 0.0, 6.0, 12.0)
for ty in TRUSS_YS:
    # Bottom chord web + wider lower flange for crisp industrial I-beam profile
    box(uniq("STRUCT_CeilingTrussBottom"), C_STRUCT, (0.0, ty, 7.56), (35.4, 0.26, 0.24), M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)
    box(uniq("STRUCT_CeilingTrussFlange"), C_STRUCT, (0.0, ty, 7.42), (35.2, 0.46, 0.09), M_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)
    # Top chord beam
    box(uniq("STRUCT_CeilingTrussTop"),    C_STRUCT, (0.0, ty, 8.30), (35.4, 0.30, 0.22), M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)
    # Vertical posts + diagonal Warren-truss web braces
    post_xs = [-15.0, -12.0, -9.0, -6.0, -3.0, 0.0, 3.0, 6.0, 9.0, 12.0, 15.0]
    for px in post_xs:
        box(uniq("STRUCT_CeilingTrussPost"), C_STRUCT, (px, ty, 7.93), (0.14, 0.16, 0.62), M_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)
    for bi in range(len(post_xs) - 1):
        x0, x1 = post_xs[bi], post_xs[bi + 1]
        if bi % 2 == 0:
            p0, p1 = (x0, ty, 7.60), (x1, ty, 8.26)
        else:
            p0, p1 = (x0, ty, 8.26), (x1, ty, 7.60)
        beam_between(uniq("STRUCT_CeilingTrussBrace"), C_STRUCT, p0, p1, 0.11, 0.11, M_METAL, uv_scale=0.5)

# 4 Longitudinal North-South Steel Roof Girders (aligned over breach walls ±11.4 and center columns ±5.8)
for gx in (-11.4, -5.8, 5.8, 11.4):
    box(uniq("STRUCT_CeilingGirder"), C_STRUCT, (gx, 0.0, 8.08), (0.24, 35.4, 0.32), M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)

# Ribbed Roof Deck Enclosing the Arena with 3 Recessed Architectural Skylight Bays
# Skylight openings: X in [-9.6, +9.6], Y in [-11.4, -6.6], [-2.6, +2.6], [+6.6, +11.4]
# Full-width transverse roof deck strips (thickness 0.28m, Z center 8.66)
DECK_BANDS = [
    ("SouthOuter", -15.0, 7.20),   # Y: -18.6 .. -11.4
    ("SouthMid",    -4.6, 4.00),   # Y:  -6.6 ..  -2.6
    ("NorthMid",     4.6, 4.00),   # Y:  +2.6 ..  +6.6
    ("NorthOuter",  15.0, 7.20),   # Y: +11.4 .. +18.6
]
for dtag, cy, dy in DECK_BANDS:
    box(f"STRUCT_CeilingDeck_{dtag}", C_STRUCT, (0.0, cy, 8.66), (37.2, dy, 0.28),
        M_FLOOR_D, 0, bevel=0.015, segments=1, uv_scale=0.22)
    # Underside steel acoustic/corrugated deck ribs for strong ceiling silhouette
    for rx in (-14.2, -8.6, -2.9, 2.9, 8.6, 14.2):
        box(uniq("STRUCT_CeilingDeckRib"), C_STRUCT, (rx, cy, 8.48), (0.20, dy - 0.16, 0.14),
            M_SHEET_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)

# Side roof deck wings closing X in [-18.6, -9.6] and [+9.6, +18.6] along the 3 skylight bay bands
SKYLIGHT_BAYS = [
    ("South",  -9.0, 4.80),   # Y: -11.4 .. -6.6
    ("Center",  0.0, 5.20),   # Y:  -2.6 .. +2.6
    ("North",   9.0, 4.80),   # Y:  +6.6 .. +11.4
]
for stag, sy, sdy in SKYLIGHT_BAYS:
    for sx, side_tag in ((-1, "West"), (1, "East")):
        # Slightly thinner (0.24m at Z=8.64) so abutting seams have zero coplanar faces
        box(f"STRUCT_CeilingDeck_{stag}{side_tag}", C_STRUCT, (sx * 14.1, sy, 8.64), (9.02, sdy + 0.04, 0.24),
            M_FLOOR_D, 0, bevel=0.012, segments=1, uv_scale=0.22)
        box(uniq("STRUCT_CeilingDeckRib"), C_STRUCT, (sx * 14.2, sy, 8.47), (0.20, sdy - 0.12, 0.14),
            M_SHEET_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)

    # Recessed skylight bay steel coaming curbs (sits slightly proud inside opening by 0.04m -> zero coplanar deck seams)
    curb_z = 8.86
    curb_h = 0.56
    box(f"STRUCT_CeilingSkylightCurb_{stag}N", C_STRUCT, (0.0, sy + sdy * 0.5 + 0.10, curb_z), (19.72, 0.28, curb_h),
        M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)
    box(f"STRUCT_CeilingSkylightCurb_{stag}S", C_STRUCT, (0.0, sy - sdy * 0.5 - 0.10, curb_z), (19.72, 0.28, curb_h),
        M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)
    box(f"STRUCT_CeilingSkylightCurb_{stag}W", C_STRUCT, (-9.70, sy, curb_z - 0.01), (0.28, sdy - 0.04, curb_h - 0.02),
        M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)
    box(f"STRUCT_CeilingSkylightCurb_{stag}E", C_STRUCT, ( 9.70, sy, curb_z - 0.01), (0.28, sdy - 0.04, curb_h - 0.02),
        M_METAL, 0, bevel=0.012, segments=1, uv_scale=0.45)

    # Skylight structural mullions casting crisp industrial light grid bars
    for mx in (-6.4, -3.2, 0.0, 3.2, 6.4):
        box(uniq("STRUCT_CeilingSkylightMullion"), C_STRUCT, (mx, sy, 8.94), (0.14, sdy - 0.04, 0.18),
            M_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)
    # Central spine purlin along skylight bay
    box(uniq("STRUCT_CeilingSkylightMullion"), C_STRUCT, (0.0, sy, 9.02), (19.16, 0.14, 0.14),
        M_METAL, 0, bevel=0.008, segments=1, uv_scale=0.5)

    # Indestructible skylight glazing panel sealing the opening against upward bullets
    box(f"STRUCT_CeilingSkylightGlass_{stag}", C_STRUCT, (0.0, sy, 9.10), (19.30, sdy + 0.04, 0.06),
        M_GLASS, 0, bevel=0.004, segments=1, uv_scale=0.35)

# Suspended Industrial High-Bay Light Fixtures (4 rows x 3 columns = 12 fixtures under solid deck bays)
for fy in (-14.4, -4.6, 4.6, 14.4):
    for fx in (-10.2, 0.0, 10.2):
        # Twin vertical steel drop-rods anchored into ceiling deck (Z = 7.02 .. 8.58)
        for rx_off in (-0.86, 0.86):
            box(uniq("STRUCT_CeilingFixtureRod"), C_STRUCT, (fx + rx_off, fy, 7.80), (0.06, 0.06, 1.56),
                M_METAL, 0, bevel=0.004, segments=1, uv_scale=0.5)
        # Beveled dark-steel high-bay reflector hood housing
        box(uniq("STRUCT_CeilingFixtureHood"), C_STRUCT, (fx, fy, 6.98), (2.40, 0.64, 0.16),
            M_METAL, 0, bevel=0.018, segments=1, uv_scale=0.5)
        # Bright HDR emissive LED strip diffuser (proud below hood -> zero coplanar overlap)
        box(uniq("STRUCT_CeilingLightStrip"), C_STRUCT, (fx, fy, 6.87), (2.14, 0.36, 0.07),
            M_LIGHT_EMIT, 0, bevel=0.006, segments=1, uv_scale=0.5)


# ==============================================================================
# 3. DESTRUCTIBLE BALLISTIC TEST LANES & TACTICAL COVER (Symmetric South <-> North)
# ==============================================================================
def place_symmetric(fn, x, y, rot_deg=0.0, *args, **kwargs):
    """Place prop in south half and its 180-degree twin in north half."""
    fn(x, y, rot_deg, *args, **kwargs)
    fn(-x, -y, rot_deg + 180.0, *args, **kwargs)


# --- A. LIGHT PENETRATION TEST LANE (South-West & mirrored North-East) ---
# Right in front-left of South Spawn (0, -14.8): immediately testable wood, plywood, drywall, glass, sheet metal!
# 1. Plywood cover panel at (-3.2, -10.8) with target wood crate behind it at (-3.2, -8.8)
place_symmetric(lambda x, y, r: plywood_cover(x, y, r), -3.2, -10.8, 0.0)
place_symmetric(lambda x, y, r: wood_crate(x, y, 0.0, r, size=0.95), -3.2, -8.6, 8.0)

# 2. Stacked slatted wood crate + wooden pallet at (-6.0, -10.8) with fuel/oil drum behind
place_symmetric(lambda x, y, r: (wood_crate(x, y, 0.0, r, 1.0), wood_crate(x, y, 1.0, r + 14.0, 0.88)), -6.0, -10.8, -6.0)
place_symmetric(lambda x, y, r: wood_pallet(x, y, 0.0, r, upright=True), -7.6, -10.8, 10.0)

# 3. Framed Drywall shoot-house partition at (-4.8, -7.2) (brittle drywall + plaster dust)
place_symmetric(lambda x, y, r: drywall_partition(x, y, r, width=2.4, height=1.85), -4.8, -7.2, 0.0)

# 4. Tempered Glass divider panel at (-1.5, -7.2) (ultra-penetrable brittle glass)
place_symmetric(lambda x, y, r: glass_divider(x, y, r, width=1.8, height=1.60), -1.5, -7.2, 0.0)

# 5. Corrugated sheet-metal barricade at (-8.5, -7.4) (thin metal, entry+exit sparks)
place_symmetric(lambda x, y, r: sheet_metal_barricade(x, y, r), -8.5, -7.4, 12.0)

# --- B. THICK COVER / BLOCKING TEST LANE (South-East & mirrored North-West) ---
# Right in front-right of South Spawn (0, -14.8): concrete jersey, cinderblock wall, sandbag bunker!
# 1. Concrete Jersey barrier at (+3.2, -10.8) with target crate behind at (+3.2, -8.6)
place_symmetric(lambda x, y, r: jersey(x, y, r + 90.0), 3.2, -10.8, 0.0)
place_symmetric(lambda x, y, r: wood_crate(x, y, 0.0, r, size=0.95), 3.2, -8.6, -10.0)

# 2. Stacked Cinderblock masonry wall at (+6.6, -10.5) (2 courses, support-graph collapse!)
place_symmetric(lambda x, y, r: cinderblock_wall(x, y, length=3.2, rotz_deg=r, height=1.18, courses=2), 6.6, -10.5, 0.0)

# 3. Stacked Sandbag emplacement at (+4.6, -13.6) (3 staggered courses of pillow sandbags)
place_symmetric(lambda x, y, r: sandbags(x, y, r), 4.6, -13.6, -10.0)
# Mirror sandbag on spawn west flank for balanced duel cover
place_symmetric(lambda x, y, r: sandbags(x, y, r), -5.0, -13.8, 12.0)

# 4. Pressurized Red Fuel Drums & Olive/Rust Oil Drums (clearly visible from spawn!)
place_symmetric(lambda x, y, r: steel_drum(x, y, fuel=True),   8.8, -11.4, 0.0)
place_symmetric(lambda x, y, r: steel_drum(x, y, fuel=False, rusted=False), 9.6, -11.9, 0.0)
place_symmetric(lambda x, y, r: steel_drum(x, y, fuel=False, rusted=True),  9.2, -10.5, 0.0)
place_symmetric(lambda x, y, r: steel_drum(x, y, fuel=True),  -9.2, -13.0, 0.0)

# --- C. CENTER RING TACTICAL COMBAT ZONE ---
# Central heavy masonry/concrete bunker hub (destructible cover walls + jersey barriers + drums + glass)
cinderblock_wall(0.0,  2.8, length=3.2, rotz_deg=0.0, height=1.18, courses=2)
cinderblock_wall(0.0, -2.8, length=3.2, rotz_deg=0.0, height=1.18, courses=2)
cinderblock_wall( 2.8, 0.0, length=3.2, rotz_deg=90.0, height=1.18, courses=2)
cinderblock_wall(-2.8, 0.0, length=3.2, rotz_deg=90.0, height=1.18, courses=2)

# Central stacked supply crates + hazard fuel drums inside the hub
wood_crate(0.0, 0.0, 0.0, 15.0, size=1.05)
wood_crate(0.0, 0.0, 1.05, 32.0, size=0.86)
steel_drum( 1.25,  1.15, fuel=True)
steel_drum(-1.25, -1.15, fuel=True)
steel_drum( 1.30, -1.20, fuel=False, rusted=True)
steel_drum(-1.30,  1.20, fuel=False, rusted=False)

# Diagonal jersey barriers + sheet-metal shields around center ring
for sx in (-1, 1):
    for sy in (-1, 1):
        jersey(sx * 4.5, sy * 4.5, 45.0 if sx * sy > 0 else -45.0)

# Corrugated sheet-metal & tempered glass tactical mid-flank dividers
place_symmetric(lambda x, y, r: sheet_metal_barricade(x, y, r), 8.2, -3.2, -18.0)
place_symmetric(lambda x, y, r: glass_divider(x, y, r, width=1.8, height=1.55), 8.0, 3.0, 90.0)

# --- D. EAST / WEST BREACH CORRIDORS & FLANK LANES ---
for sx in (-1, 1):
    # Destructible drywall breach infill + plywood cover near the breach doorways (x = ±11.4)
    drywall_partition(sx * 11.4,  2.2, 90.0, width=2.2, height=1.90)
    plywood_cover(sx * 11.4, -2.2, 90.0)
    # Flank corridor cover: pallets, crates, oil/fuel drums, sandbags
    wood_pallet(sx * 14.5,  5.0, 0.0, 0.0, upright=False)
    wood_crate(sx * 14.5,   5.0, 0.16, 12.0 * sx, size=0.92)
    steel_drum(sx * 13.4,  -1.8, fuel=True)
    steel_drum(sx * 13.5,   1.8, fuel=False, rusted=False)
    sandbags(sx * 14.8, -5.8, 90.0)
    cinderblock_wall(sx * 14.8, 0.0, length=2.4, rotz_deg=0.0, height=1.15, courses=2)


# ==============================================================================
# 4. SPAWN MARKERS & PREVIEW CAMERAS
# ==============================================================================
def spawn_marker(name, loc, rotz_deg):
    o = bpy.data.objects.new(name, None)
    o.empty_display_type = 'PLAIN_AXES'
    o.empty_display_size = 0.6
    o.location = loc
    o.rotation_euler = (0, 0, math.radians(rotz_deg))
    C_SPAWN.objects.link(o)
    return o


spawn_marker("Spawn_Player_A", (0, -14.8, 0.1), 0)
spawn_marker("Spawn_Bot_B",    (0,  14.8, 0.1), 180)
spawn_marker("Spawn_West",     (-14.5, 0, 0.1), 90)
spawn_marker("Spawn_East",     ( 14.5, 0, 0.1), -90)


def look_at(obj, target):
    d = Vector(target) - obj.location
    obj.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()


cam_top = bpy.data.objects.new("Preview_Top", bpy.data.cameras.new("Preview_Top"))
C_PREVIEW.objects.link(cam_top)
cam_top.location = (0, 0, 46)
cam_top.data.type = 'ORTHO'
cam_top.data.ortho_scale = 42
look_at(cam_top, (0, 0, 0))

cam_hero = bpy.data.objects.new("Preview_Hero", bpy.data.cameras.new("Preview_Hero"))
C_PREVIEW.objects.link(cam_hero)
cam_hero.location = (15.0, -15.5, 6.1)
cam_hero.data.type = 'PERSP'
cam_hero.data.lens = 26
look_at(cam_hero, (-2.0, 2.0, 2.6))

cam_spawn = bpy.data.objects.new("Preview_PlayerView", bpy.data.cameras.new("Preview_PlayerView"))
C_PREVIEW.objects.link(cam_spawn)
cam_spawn.location = (0.0, -15.4, 1.75)
cam_spawn.data.lens = 38
look_at(cam_spawn, (0, -4.0, 1.0))

sun_data = bpy.data.lights.new("PreviewSun", 'SUN')
sun_data.energy = 3.0
sun_data.angle = math.radians(8)
sun = bpy.data.objects.new("PreviewSun", sun_data)
C_PREVIEW.objects.link(sun)
sun.location = (18, -12, 30)
sun.rotation_euler = (math.radians(52), 0, math.radians(-32))

world = bpy.data.worlds.new("TestArenaWorld")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs[0].default_value = (0.04, 0.055, 0.075, 1.0)
bg.inputs[1].default_value = 0.7

scene.camera = cam_top

# ---------- report + save ----------
mesh_objs = [o for o in bpy.data.objects if o.type == 'MESH']
tris = 0
struct_count = 0
destr_count = 0
for o in mesh_objs:
    me = o.data
    me.calc_loop_triangles()
    tris += len(me.loop_triangles)
    if o.name.startswith("SM_"):
        destr_count += 1
    else:
        struct_count += 1
xs = [o.matrix_world.translation.x for o in mesh_objs]
ys = [o.matrix_world.translation.y for o in mesh_objs]
zs = [o.matrix_world.translation.z for o in mesh_objs]
print(f"TestArena built: meshes={len(mesh_objs)} (indestructible={struct_count}, destructible={destr_count}) tris={tris}")
print(f"materials={len(MATS)} object locations span X[{min(xs):.1f},{max(xs):.1f}] Y[{min(ys):.1f},{max(ys):.1f}] Z[{min(zs):.1f},{max(zs):.1f}]")
print("counts by prefix:", dict(sorted(counts.items())))
if __name__ == "__main__":
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("saved:", OUT_BLEND)
