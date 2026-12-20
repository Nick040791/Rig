"""blender -b --factory-startup -P ArtSource/Blender/build_flight_decks.py

Open training grounds around the original indoor range and loading bays.
The two halves are rotated copies so the same jumps work from either spawn.
"""
import os
import sys
import math
import bpy

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_test_arena as kit

hall = set(bpy.data.objects)
steel, dark, yellow = kit.M_METAL, kit.M_FLOOR_D, kit.M_YELLOW


def block(label, x, y, z, w, d, h, mat=kit.M_WALL, angle=0):
    prefix = "Marking_" if label == "Paint" else "STRUCT_"
    return kit.box(kit.uniq(prefix + "Field" + label), kit.C_STRUCT,
                   (side*x, side*y, z), (w, d, h), mat, angle,
                   bevel=.024, segments=1, uv_scale=.42 if mat == steel else .21)


def deck(x, y, height, width, depth, run, exits):
    # A clear underpass, hazard trim at the ramp edges and illuminated crossbeams.
    block("Deck", x, y, height-.24, width, depth, .48, kit.M_FLOOR)
    for s in (-1, 1):
        edge = x + s*width/2
        block("Girder", edge, y, height-.4, .26, depth+.12, .76, steel)
        block("Flash", edge+s*.14, y, height-.32, .06, depth-.24, .32, color)
        block("Paint", edge-s*.45, y, height+.008, .14, depth-.5, .016, yellow)
        for end in (-1, 1):
            px, py = edge-s, y + end*(depth/2-1)
            block("Leg", px, py, height/2-.24, .82, .82, height-.42, dark)
            block("Boot", px, py, .58, 1.02, 1.02, 1.2, steel)
            block("Band", px, py, 1.08, 1.04, 1.04, .22, yellow)
        py = y+s*(depth/2-1)
        block("Crossbeam", x, py, height-.72, width, .5, .52, steel)
        block("Lamp", x, py, height-1, width*.46, .21, .055, kit.M_LIGHT_EMIT)
        block("Lip", x, y+s*depth/2, height-.33, width, .12, .56, dark)
    for end in exits:
        ry = y + end*(depth+run)/2
        slope = math.atan(height/run)
        length = math.hypot(run, height)
        for dx, w, h, mat in [(0, 5, .36, dark), (-2.5, .16, .46, yellow), (2.5, .16, .46, yellow)]:
            ramp = block("Ramp", x+dx, ry, height/2-.18/math.cos(slope), w, length+.24, h, mat)
            ramp.rotation_euler.x = -side*end*slope
        for dx in (-2, 2):
            block("Brace", x+dx, ry, height/4-.15, .44, .44, height/2-.24, steel)
    kit.wood_crate(side*(x-width/2+1.6), side*(y+2), height, 8)
    kit.wood_crate(side*(x-width/2+1.6), side*(y+2), height+1, -7, .9)
    kit.wood_crate(side*(x+width/2-1.5), side*(y-2), height, -10, 1.22)


for side in (-1, 1):
    color = kit.M_BLUE if side < 0 else kit.M_RED
    block("Slab", 0, 57.2, -.25, 136, 77.6, .5, kit.M_FLOOR)
    block("Slab", 53.2, 0, -.25, 29.6, 36.8, .5, kit.M_ASPHALT)
    # Break up the long perimeter into buttressed blast walls and recessed service bays.
    block("Retaining", 0, 95.5, 6, 136, 1, 12.1)
    block("Retaining", 67.5, 0, 6, 1, 190, 12.1)
    block("Coping", 0, 95.4, 12, 136, 1.4, .4, steel)
    block("Coping", 67.4, 0, 12, 1.4, 190, .4, steel)
    for i in range(-6, 7):
        block("Rib", i*10, 94.6, 6.2, 1.1, 1, 12.5, dark)
        block("Flash", i*10, 94, 7, .85, .24, 7, color)
    for i in range(-9, 10):
        block("Rib", 66.55, i*10, 6.2, 1, 1.1, 12.5, dark)
        block("Flash", 65.96, i*10, 7, .24, .85, 7, yellow)
        if i % 3 == 0:
            block("Tower", 68, i*10, 11, 3, 6, 22, dark)
            block("Vent", 66.4, i*10, 17, .25, 5.6, 6, kit.M_SHEET_METAL)
            block("Beacon", 66.2, i*10, 20, .22, 4, .32, kit.M_LIGHT_EMIT)
    for s in (-1, 1):
        # Retain the shutter and give it a solid backing, with routes on either side.
        block("Portal", s*27.2, 18.12, 2.7, 7.8, .62, 5.56)
        block("Lintel", s*28.25, 18.1, 5.15, 20, .65, .65, steel)
        block("Gate", s*15, 18.15, 1.8, 6, .7, 3.6)
        for px in (6, 12):
            block("Jamb", s*px, 18.15, 1.8, .76, .75, 3.6, dark)
        block("Paint", s*6, 53, .008, .16, 68, .016, kit.M_MARK)
        block("Paint", s*39, 55, .008, .17, 72, .016, yellow)
        block("Paint", s*61, 0, .008, .16, 182, .016, kit.M_MARK)
        block("Paint", s*3.4, 78, .01, .26, 6, .02, yellow)
        for py in range(23, 90, 6):
            block("Paint", s*41, py, .008, .24, 2.8, .016, kit.M_MARK)
        for py in (33, 64, 86):
            kit.jersey(s*side*35, side*py, 72)
            kit.steel_drum(s*side*33.5, side*(py+1), fuel=True)
            kit.steel_drum(s*side*33, side*py, rusted=True)
        deck(s*48, 66, 8, 14, 14, 22, [-1])
        kit.cinderblock_wall(s*side*53, side*46, 4.6, s*24)
        kit.sheet_metal_barricade(s*side*13, side*58, s*16)
        kit.sandbags(s*side*9, side*25, s*10)
        kit.glass_divider(s*side*28, side*28, s*48, 3.6)
        for x, y in [(10, 70), (30, 49), (58, 31), (56, 82), (18, 85)]:
            kit.wood_crate(s*side*x, side*y, 0, -8, 1.4)
            kit.wood_crate(s*side*x, side*y, 1.4, 7, 1.1)
            kit.wood_crate(s*side*(x+1.7), side*(y+.3), 0, 4, 1.22)
    block("Jamb", 0, 18.15, 1.8, .76, .75, 3.6, dark)
    block("Paint", 0, 78, .006, 6.4, 6, .012, color)
    for py in range(26, 74, 5):
        block("Paint", 0, py, .008, .18, 2.4, .016, kit.M_MARK)
    for py in (42, 63):
        kit.cinderblock_wall(side*2, side*py, 4.8, 14)
        kit.steel_drum(-side*3, side*(py-2), fuel=True)
    deck(21, 49, 4, 12, 10, 12, [-1, 1])
    deck(-21, 49, 6, 12, 10, 16, [-1, 1])
    deck(50, 0, 12, 16, 14, 28, [-1, 1])

bpy.context.view_layer.update()
for obj in bpy.data.objects:
    obj.select_set(obj not in hall)
# Resolve the kit's blend-relative image links before writing FBX-relative paths.
for image in bpy.data.images:
    if image.filepath.startswith("//Textures/"):
        image.filepath = os.path.join(kit.TEX_DIR, os.path.basename(image.filepath))
out = os.path.abspath(os.path.join(kit.HERE, "../../Assets/Levels/TestArena/Models/FlightDecks.fbx"))
bpy.ops.export_scene.fbx(filepath=out, use_selection=True, path_mode='RELATIVE', object_types={'MESH'},
    apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    bake_space_transform=True, mesh_smooth_type='FACE', use_triangles=True, bake_anim=False)
print("Exported", len(bpy.context.selected_objects), "objects to", out)
