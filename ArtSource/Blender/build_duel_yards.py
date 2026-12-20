"""blender -b --factory-startup -P ArtSource/Blender/build_duel_yards.py

Export just the two extensions. Reuse the hall's bevels, metric UVs and
fracture pieces without changing any of the original FBX object IDs.
"""
import os
import sys
import bpy

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_test_arena as kit

hall = set(bpy.data.objects)
# The original monolithic walls are disabled on the Unity scene instance.
# Split walls leave two routes from each spawn and exits off the cross aisle.
for side in (-1, 1):
    def block(label, x, y, z, w, d, h, mat=kit.M_WALL, angle=0):
        prefix = "Marking_" if label == "Paint" else "STRUCT_"
        return kit.box(kit.uniq(prefix + "Yard" + label), kit.C_STRUCT,
                       (side*x, side*y, z), (w, d, h), mat, angle,
                       bevel=.018, segments=1, uv_scale=.4 if mat == kit.M_METAL else .24)

    steel, dark = kit.M_METAL, kit.M_FLOOR_D
    color = kit.M_BLUE if side < 0 else kit.M_RED
    block("Slab", 28.4, 0, -.25, 20, 36.8, .5, kit.M_ASPHALT)
    for x, thickness, height in [(11.4, .48, 2.86), (18.15, .7, 3.56)]:
        for s in (-1, 1):
            block("Wall", x, s*14.3, height/2-.02, thickness, 6.9, height+.04)
            block("Wall", x, s*5.35, height/2-.02, thickness, 2.5, height+.04)
            block("Lintel", x, s*8.725, height-.12, thickness+.12, 4.35, .26, steel)
            block("Light", x, s*8.725, height-.265, .22, 2.8, .04, kit.M_LIGHT_EMIT)
            for jamb in (6.6, 10.85):
                block("Jamb", x, s*jamb, 1.32, thickness+.13, .18, 2.68, steel)
                block("Guard", x, s*jamb, .53, thickness+.16, .22, 1.08, kit.M_YELLOW)
        if x > 15:
            block("Wall", x, 0, 1.76, thickness, 2.4, 3.6)
            block("Lintel", x, 0, 3.35, .76, 8.4, .48, steel)
            block("Stripe", x, 0, 3.18, .8, 8.32, .09, color)

    # Open-air loading court, ribbed retaining walls and two shuttered bays.
    block("Outer", 38.05, 0, 3.15, .7, 36.8, 6.4)
    block("Cap", 38.04, 0, 6.39, .92, 37, .18, steel)
    for y in range(-15, 16, 6):
        block("Pier", 37.6, y, 3.14, .5, .56, 6.32, dark)
        block("Band", 37.3, y, 2.4, .15, .58, 4.8, color)
    for s in (-1, 1):
        block("Return", 28.25, s*18.06, 2.72, 19.9, .66, 5.55)
        block("Cap", 28.25, s*18.06, 5.55, 20, .84, .2, steel)
        block("Shutter", 27.2, s*17.68, 2, 6, .22, 4, kit.M_SHEET_METAL)
        for row in range(12):
            block("Slat", 27.2, s*17.55, row*.32+.23, 6, .06, .065, steel)
        for x in (24, 30.4):
            block("Frame", x, s*17.54, 2, .44, .55, 4.12, steel)
            block("Bollard", x, s*16.63, .56, .27, .27, 1.13, kit.M_YELLOW)
            block("Band", x, s*16.63, .85, .29, .29, .16, steel)
        block("Hood", 27.2, s*17.16, 4.18, 7, 1.6, .24, steel)
        block("Light", 27.2, s*16.54, 4.04, 4, .25, .06, kit.M_LIGHT_EMIT)
        for x in (23.25, 31.15):
            block("Paint", x, s*11.7, .006, .13, 10, .012, kit.M_YELLOW)
        for i in range(6):
            block("Paint", 20.35, s*(2.3+i*2.6), .007, .14, 1.34, .014, kit.M_MARK)

    # Twin ramps lead to an overlook. Clear passage underneath for a third lane.
    block("Overlook", 32, 0, 2.85, 7, 6, .3, dark)
    for s in (-1, 1):
        for x in (29, 35):
            block("Column", x, s*2.54, 1.36, .62, .62, 2.78, dark)
            block("Boot", x, s*2.54, .37, .78, .78, .76, steel)
        block("Beam", 32, s*2.54, 2.61, 7.14, .36, .26, steel)
        block("Light", 32, s*2.54, 2.46, 3, .18, .05, kit.M_LIGHT_EMIT)
        ramp = block("Ramp", 32, s*7, 1.36, 3, 8.65, .3, dark)
        ramp.rotation_euler.x = -side*s*kit.math.atan(3/8)
        for x in (30.51, 33.49):
            trim = block("Rail", x, s*7, 1.42, .11, 8.64, .36, kit.M_YELLOW)
            trim.rotation_euler.x = ramp.rotation_euler.x
    block("Fascia", 28.44, 0, 2.84, .16, 6.1, .34, steel)
    block("Stripe", 28.33, 0, 2.84, .08, 5.8, .14, color)
    kit.wood_crate(side*30, side*1.45, 3, 8)
    kit.wood_crate(side*30, side*1.45, 4, -5, .86)
    kit.wood_crate(side*34, -side*1.3, 3, 13)

    # Offset clusters leave a sprint line outside the doors and under the deck.
    kit.sandbags(side*24, side*4.8, 76)
    kit.sheet_metal_barricade(side*26, side*-5, -16)
    kit.cinderblock_wall(side*25.5, side*10, length=3.8, rotz_deg=20)
    kit.glass_divider(side*24, side*-10, rotz_deg=78, width=3)
    kit.jersey(side*26, 0, 0)
    kit.wood_crate(side*22, side*13.8, 0, -12)
    kit.wood_crate(side*22, side*13.8, 1, 4, .94)
    kit.wood_pallet(side*27, side*-13, 0, 7)
    kit.wood_crate(side*27, side*-13, .16, 7, .94)
    for x, y in [(23, -3), (28, 12.8), (35.5, -9)]:
        kit.steel_drum(side*x, side*y, fuel=True)
        kit.steel_drum(side*(x+.8), side*(y+.3), rusted=True)
    kit.drywall_partition(side*35.4, side*8, 12)
    kit.jersey(side*33, side*-14, 90)

bpy.context.view_layer.update()
for obj in bpy.data.objects:
    obj.select_set(obj not in hall)
# Resolve the kit's blend-relative image links before writing FBX-relative paths.
for image in bpy.data.images:
    if image.filepath.startswith("//Textures/"):
        image.filepath = os.path.join(kit.TEX_DIR, os.path.basename(image.filepath))
out = os.path.abspath(os.path.join(kit.HERE, "../../Assets/Levels/TestArena/Models/DuelYards.fbx"))
bpy.ops.export_scene.fbx(filepath=out, use_selection=True, path_mode='RELATIVE', object_types={'MESH'},
    apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
    bake_space_transform=True, mesh_smooth_type='FACE', use_triangles=True, bake_anim=False)
print("Exported", len(bpy.context.selected_objects), "objects to", out)
