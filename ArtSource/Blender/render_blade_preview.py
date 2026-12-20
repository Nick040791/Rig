"""Render VibrationBlade previews at materialize frames 12/30/45.
Run: blender -b VibrationBlade.blend --python render_blade_preview.py
"""
import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals() else os.getcwd()
scene = bpy.context.scene

cam_data = bpy.data.cameras.new("PreviewCam")
cam_data.lens = 50
cam = bpy.data.objects.new("PreviewCam", cam_data)
scene.collection.objects.link(cam)
cam.location = (1.35, -1.55, 0.75)
target = Vector((0, 0.55, 0))
cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()

sun_data = bpy.data.lights.new("PreviewSun", 'SUN')
sun_data.energy = 3.0
sun = bpy.data.objects.new("PreviewSun", sun_data)
scene.collection.objects.link(sun)
sun.location = (2, -1, 3)
sun.rotation_euler = (math.radians(50), 0, math.radians(35))

world = bpy.data.worlds.new("BladePreviewWorld")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs[0].default_value = (0.05, 0.06, 0.08, 1.0)
bg.inputs[1].default_value = 0.7

scene.camera = cam
for f in (12, 30, 45):
    scene.frame_set(f)
    scene.render.filepath = os.path.join(HERE, f"Blade_Preview_f{f}.png")
    bpy.ops.render.render(write_still=True)
    print("rendered:", scene.render.filepath)
