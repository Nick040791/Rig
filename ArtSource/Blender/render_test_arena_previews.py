"""Render TestArena previews. Run after build_test_arena.py:
blender -b TestArena.blend --python render_test_arena_previews.py
Writes TestArena_Preview_Top.png (1200x1200), _Hero.png and _PlayerView.png
(1280x720) beside this script.
"""
import bpy
import os

HERE = os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals() else os.getcwd()
scene = bpy.context.scene

SHOTS = [
    ("Preview_Top", "TestArena_Preview_Top.png", 1200, 1200),
    ("Preview_Hero", "TestArena_Preview_Hero.png", 1280, 720),
    ("Preview_PlayerView", "TestArena_Preview_PlayerView.png", 1280, 720),
]

for cam_name, out_name, res_x, res_y in SHOTS:
    cam = bpy.data.objects.get(cam_name)
    if cam is None:
        print("missing camera:", cam_name)
        continue
    if cam_name == "Preview_Top":
        cam.rotation_euler = (0, 0, 0)  # camera -Z looks straight down, +Y up = north up
    scene.camera = cam
    scene.render.resolution_x = res_x
    scene.render.resolution_y = res_y
    scene.render.resolution_percentage = 100
    scene.render.filepath = os.path.join(HERE, out_name)
    bpy.ops.render.render(write_still=True)
    print("rendered:", scene.render.filepath)
