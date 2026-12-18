"""Zone 1 greybox building kit (procedural, source of truth).

Run:  blender -b --factory-startup --python ArtSource/Blender/build_zone1.py
Out:  Assets/Levels/Zone1/Models/Zone1Kit.fbx  +  Zone1Kit.json  +  ArtSource/Blender/Zone1Kit.blend

12 building archetypes, each exported as two meshes with the origin at footprint centre / ground level:
  Bldg_<id>_Base   0..6 m ground-floor band (swapped for chunks when shot, see BreakableShell)
  Bldg_<id>_Upper  6 m .. roof, floor ledges every 4 m, setback crown on tall towers
Footprint classes (all fit inside a 70 m block): L 56x56, W 66x31, M 28x28.  Floor height 4 m.
"""
import bpy, bmesh, json, os, sys
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "Levels", "Zone1", "Models")
FLOOR_H = 4.0
BASE_H = 6.0
LEDGE = 0.30
LEDGE_H = 0.35

CLASSES = {"L": (56.0, 56.0), "W": (66.0, 31.0), "M": (28.0, 28.0)}
ARCHETYPES = [("L", 8), ("L", 10), ("L", 12), ("L", 14),
              ("W", 4), ("W", 6), ("W", 8), ("W", 10),
              ("M", 3), ("M", 5), ("M", 7), ("M", 9)]


TILE = 4.0   # metres per texture tile (one floor bay)


def add_box(bm, cx, cy, z0, sx, sy, sz, slot=0):
    n0 = len(bm.faces)
    res = bmesh.ops.create_cube(bm, size=1.0, calc_uvs=True)
    for v in res["verts"]:
        v.co.x = cx + v.co.x * sx
        v.co.y = cy + v.co.y * sy
        v.co.z = z0 + (v.co.z + 0.5) * sz
    bm.faces.ensure_lookup_table()
    for f in bm.faces[n0:]:
        f.material_index = slot


def metric_uvs(bm, v0, vh, tops_slot=None):
    """Box-project UVs in metres: walls u=horizontal/TILE, v=(z-v0)/vh; tops u=x/TILE, v=y/TILE (slot 1 = roof/trim)."""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    uv = bm.loops.layers.uv.verify()
    for f in bm.faces:
        n = f.normal
        if abs(n.z) > 0.7:
            if n.z > 0 and tops_slot is not None:
                f.material_index = tops_slot
            for l in f.loops:
                l[uv].uv = (l.vert.co.x / TILE, l.vert.co.y / TILE)
        elif abs(n.x) > abs(n.y):
            for l in f.loops:
                l[uv].uv = (l.vert.co.y / TILE, (l.vert.co.z - v0) / vh)
        else:
            for l in f.loops:
                l[uv].uv = (l.vert.co.x / TILE, (l.vert.co.z - v0) / vh)


def metric_uvs_upper(bm):
    # ledge / cap boxes were tagged slot 1 explicitly in add_box (kept); upward faces also go to slot 1 (roof/trim)
    metric_uvs(bm, BASE_H, FLOOR_H, tops_slot=1)


def make_mat(name, color):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.diffuse_color = color
    return m


def make_obj(name, bm, mat, loc, mat2=None):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    if mat2 is not None:
        me.materials.append(mat2)
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    return ob


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    coll = bpy.data.collections.new("Zone1Kit")
    bpy.context.scene.collection.children.link(coll)
    m_base = make_mat("Z1_Base", (0.45, 0.45, 0.47, 1))
    m_fac = make_mat("Z1_Facade", (0.62, 0.62, 0.64, 1))
    m_roof = make_mat("Z1_Roof", (0.30, 0.31, 0.32, 1))

    meta = []
    for i, (cls, floors) in enumerate(ARCHETYPES):
        w, d = CLASSES[cls]
        name = f"{cls}{floors}"
        height = BASE_H + (floors - 1) * FLOOR_H
        loc = Vector((i * 80.0, 0.0, 0.0))

        bm = bmesh.new()
        add_box(bm, 0, 0, 0, w, d, BASE_H)
        metric_uvs(bm, 0.0, BASE_H)
        base = make_obj(f"Bldg_{name}_Base", bm, m_base, loc)

        bm = bmesh.new()
        crown = floors >= 10
        main_top = height - (2 * FLOOR_H if crown else 0.0)
        add_box(bm, 0, 0, BASE_H, w, d, main_top - BASE_H)
        if crown:
            add_box(bm, 0, 0, main_top, w - 8.0, d - 8.0, height - main_top)
        z = BASE_H + FLOOR_H
        while z < main_top - 0.1:
            add_box(bm, 0, 0, z - LEDGE_H * 0.5, w + 2 * LEDGE, d + 2 * LEDGE, LEDGE_H, slot=1)
            z += FLOOR_H
        cw, cd = (w - 8.0, d - 8.0) if crown else (w, d)
        add_box(bm, 0, 0, height, cw + 0.6, cd + 0.6, 0.6, slot=1)   # roof parapet cap (matches the top tier)
        metric_uvs_upper(bm)
        upper = make_obj(f"Bldg_{name}_Upper", bm, m_fac, loc, m_roof)

        coll.objects.link(base)
        coll.objects.link(upper)
        meta.append({"name": name, "class": cls, "floors": floors, "w": w, "d": d,
                     "height": height + 0.6, "baseHeight": BASE_H, "crown": crown})

    # Unit primitives (Read/Write disabled on import) used for slabs, props and chunks instead of Unity's built-ins.
    bm = bmesh.new()
    add_box(bm, 0, 0, -0.5, 1.0, 1.0, 1.0)
    cube = make_obj("Zone1_UnitCube", bm, m_base, Vector(((len(ARCHETYPES) + 1) * 80.0, 0.0, 0.0)))
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=24, radius1=0.5, radius2=0.5, depth=2.0, calc_uvs=True)
    cyl = make_obj("Zone1_UnitCylinder", bm, m_base, Vector(((len(ARCHETYPES) + 2) * 80.0, 0.0, 0.0)))
    coll.objects.link(cube)
    coll.objects.link(cyl)

    os.makedirs(OUT_DIR, exist_ok=True)
    blend = os.path.join(ROOT, "ArtSource", "Blender", "Zone1Kit.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in coll.objects:
        ob.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT_DIR, "Zone1Kit.fbx"), use_selection=True,
                             object_types={'MESH'}, apply_unit_scale=True,
                             apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
                             bake_space_transform=True, mesh_smooth_type='FACE', add_leaf_bones=False)
    with open(os.path.join(OUT_DIR, "Zone1Kit.json"), "w") as f:
        json.dump({"floorHeight": FLOOR_H, "archetypes": meta}, f, indent=2)
    tris = sum(len(o.data.polygons) for o in coll.objects)
    print(f"ZONE1 KIT: {len(meta)} archetypes, {len(coll.objects)} meshes, {tris} faces")


main()
