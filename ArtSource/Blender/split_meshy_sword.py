"""Split the Meshy tactical vibro sword at the guard into Blade + Hilt parts.

Source: Meshy FBX (length along Blender +Z, origin at blade tip, z 0..1.43).
Blade part  : z <= CUT (1.01, the narrow neck just below the guard flare),
              origin moved to the cut so scale.z extends it toward the tip.
Hilt part   : z >= CUT (guard + grip + pommel),
              origin moved to the grip centre (z 1.27) so the pop-in scale
              grows from the fist.
UVs and the single material are preserved (bmesh bisect, delete by centroid).
Saves ArtSource/Blender/MeshyVibroSword_split.blend next to this script.
Export afterwards with blender-skills export_asset --preset unity.
"""
import bpy, bmesh, os
from mathutils import Vector

SRC = "/home/mrnicholas/Downloads/Meshy_AI_tactical_vibro_sword_game_ready_20261219_texture_remesh_tri_fbx/Meshy_AI_tactical_vibro_sword_game_ready_20261219_texture_remesh_tri.fbx"
CUT = 1.01
GRIP_Z = 1.27

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC)
src = next(o for o in bpy.context.scene.objects if o.type == 'MESH')

def split_copy(name, keep_above):
    obj = src.copy()
    obj.data = src.data.copy()
    obj.name = name
    bpy.context.collection.objects.link(obj)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:],
                           plane_co=Vector((0, 0, CUT)), plane_no=Vector((0, 0, 1)),
                           clear_outer=False, clear_inner=False)
    bm.faces.ensure_lookup_table()
    # keep_above=True -> delete faces below cut; False -> delete faces above cut
    kill = [f for f in bm.faces if (f.calc_center_median().z < CUT) == keep_above]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bm.verts.ensure_lookup_table()
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(obj.data)
    bm.free()
    return obj

blade = split_copy("Blade", keep_above=False)
hilt = split_copy("Hilt", keep_above=True)
for o in (blade, hilt):
    if o.material_slots and o.material_slots[0].material:
        o.material_slots[0].material.name = "MeshySwordMat"
bpy.data.objects.remove(src, do_unlink=True)

def set_origin(obj, z):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.context.scene.cursor.location = (0, 0, z)
    bpy.ops.object.origin_set(type='ORIGIN_CURSOR', center='MEDIAN')
    obj.select_set(False)

set_origin(blade, CUT)
set_origin(hilt, GRIP_Z)

for o in (blade, hilt):
    zs = [ (o.matrix_world @ v.co).z for v in o.data.vertices ]
    tris = sum(len(p.vertices) - 2 for p in o.data.polygons)
    print(f"PART {o.name} verts={len(o.data.vertices)} polys={len(o.data.polygons)} tris~{tris} "
          f"origin={tuple(round(v,3) for v in o.location)} world_z=({min(zs):.3f}..{max(zs):.3f})")

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "MeshyVibroSword_split.blend")
bpy.ops.wm.save_as_mainfile(filepath=out, copy=True)
print("SAVED", out)
