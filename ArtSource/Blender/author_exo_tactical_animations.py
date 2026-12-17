import argparse
import json
import math
import os
import sys

import bpy
from bpy_extras import anim_utils
from mathutils import Matrix, Quaternion, Vector

SKILL_SCRIPTS = "/home/mrnicholas/.orca/bots/blender/skills/blender-animation/scripts"
if SKILL_SCRIPTS not in sys.path:
    sys.path.insert(0, SKILL_SCRIPTS)
import retarget

SOURCE_ROOT = "/home/mrnicholas/Sh!t/Assets/Kevin Iglesias/Human Animations/Animations"
DIRECTIONS = (
    "Forward", "Backward", "Left", "Right",
    "ForwardLeft", "ForwardRight", "BackwardLeft", "BackwardRight",
)


def clip_specs():
    specs = [
        {"name": "P90_Ready", "source": "Male/Idles/HumanM@MilitaryIdle01.fbx", "loop": True},
        {"name": "P90_Aim", "source": "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx", "loop": True},
        {"name": "P90_Fire", "source": "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01_Shoot01.fbx", "loop": False},
        {"name": "M1911_Ready", "source": "Male/Combat/Gun/HumanM@Gun_Aim01.fbx", "loop": True},
        {"name": "M1911_Aim", "source": "Male/Combat/Gun/HumanM@Gun_Aim02.fbx", "loop": True},
        {"name": "M1911_Fire", "source": "Male/Combat/Gun/HumanM@Gun_Aim02_Shoot01.fbx", "loop": False},
        {"name": "Weapon_Sprint", "source": "Male/Movement/Run/HumanM@Run01_Forward.fbx", "loop": True},
        {
            "name": "Crouch_Idle", "source": "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx",
            "loop": True, "drop": 0.255, "pitch": 8.0,
        },
    ]
    for direction in DIRECTIONS:
        specs.append({
            "name": f"CrouchWalk_{direction}",
            "source": f"Male/Movement/Walk/HumanM@Walk01_{direction}.fbx",
            "loop": True, "drop": 0.245, "pitch": 9.0,
        })
    for level, drop, pitch in (("Low", 0.285, 12.0), ("High", 0.085, 4.0)):
        for side, sign in (("Left", -1.0), ("Right", 1.0)):
            specs.append({
                "name": f"Cover{level}_{side}",
                "source": "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx",
                "loop": True, "drop": drop, "pitch": pitch, "yaw": sign * (18.0 if level == "Low" else 14.0),
            })
        for side, direction, sign in (("MoveLeft", "Left", -1.0), ("MoveRight", "Right", 1.0)):
            specs.append({
                "name": f"Cover{level}_{side}",
                "source": f"Male/Movement/Walk/HumanM@Walk01_{direction}.fbx",
                "loop": True, "drop": drop, "pitch": pitch, "yaw": sign * 20.0,
            })
    return specs


def build_bone_map():
    result = {
        "root": "B-root",
        "pelvis": "B-hips",
        "spine_01": "B-spine",
        "spine_03": "B-chest",
        "neck_01": "B-neck",
        "head": "B-head",
    }
    for target_side, source_side in (("l", "L"), ("r", "R")):
        result.update({
            f"clavicle_{target_side}": f"B-shoulder.{source_side}",
            f"upperarm_{target_side}": f"B-upperArm.{source_side}",
            f"lowerarm_{target_side}": f"B-forearm.{source_side}",
            f"hand_{target_side}": f"B-hand.{source_side}",
            f"thigh_{target_side}": f"B-thigh.{source_side}",
            f"calf_{target_side}": f"B-shin.{source_side}",
            f"foot_{target_side}": f"B-foot.{source_side}",
            f"ball_{target_side}": f"B-toe.{source_side}",
        })
        for finger, source_finger in (
            ("index", "indexFinger"), ("middle", "middleFinger"),
            ("ring", "ringFinger"), ("pinky", "pinky"), ("thumb", "thumb"),
        ):
            for segment in (1, 2, 3):
                result[f"{finger}_{segment:02d}_{target_side}"] = f"B-{source_finger}{segment:02d}.{source_side}"
    return result


def run_retarget(source, target, bone_map, name):
    retarget.bx.object_mode()
    src = bpy.data.objects[source]
    tgt = bpy.data.objects[target]
    hips = retarget.auto_map(src, tgt)[1]
    scale_only = Matrix.Diagonal((*src.matrix_world.to_scale(), 1.0))
    action_source = src.animation_data.action
    frame_start, frame_end = (int(round(value)) for value in action_source.frame_range)
    target_world_rotation = retarget._rot(tgt.matrix_world)
    order = sorted(tgt.data.bones, key=lambda bone: len(bone.parent_recursive))
    rest_relative = {
        bone.name: (bone.parent.matrix_local.inverted() @ bone.matrix_local if bone.parent else bone.matrix_local.copy())
        for bone in order
    }
    target_rest_world = {
        bone: retarget._rot(tgt.matrix_world @ tgt.data.bones[bone].matrix_local)
        for bone in bone_map
    }
    source_rest_world = {
        bone: retarget._rot(scale_only @ src.data.bones[bone].matrix_local)
        for bone in bone_map.values()
    }
    source_hips_rest = src.data.bones[bone_map[hips]].head_local
    target_hips_rest = tgt.matrix_world @ tgt.data.bones[hips].head_local
    source_height = source_hips_rest.z
    ratio = target_hips_rest.z / source_height if abs(source_height) > 1e-6 else 1.0
    keys = {bone: [] for bone in bone_map}
    locations = []
    scene = bpy.context.scene
    scene.frame_set(frame_start)
    max_error = 0.0

    for frame in range(frame_start, frame_end + 1):
        scene.frame_set(frame)
        pose = {}
        for bone in order:
            parent_pose = pose.get(bone.parent.name, Matrix.Identity(4)) if bone.parent else Matrix.Identity(4)
            base = parent_pose @ rest_relative[bone.name]
            if bone.name not in bone_map:
                pose[bone.name] = base
                continue
            source_name = bone_map[bone.name]
            source_world = retarget._rot(src.matrix_world @ src.pose.bones[source_name].matrix)
            desired_world = source_world @ source_rest_world[source_name].inverted() @ target_rest_world[bone.name]
            desired_armature = target_world_rotation.inverted() @ desired_world
            local_rotation = retarget._rot(base).inverted() @ desired_armature
            previous = keys[bone.name][-1][1] if keys[bone.name] else None
            if previous is not None and local_rotation.dot(previous) < 0.0:
                local_rotation.negate()
            location = Vector()
            if bone.name == hips:
                source_delta = source_rest_world[source_name] @ src.pose.bones[source_name].location * ratio
                wanted_armature = tgt.data.bones[hips].head_local + target_world_rotation.inverted() @ source_delta
                location = base.to_3x3().inverted() @ (wanted_armature - base.translation)
                locations.append((frame, location.copy()))
            pose[bone.name] = base @ Matrix.Translation(location) @ local_rotation.to_matrix().to_4x4()
            keys[bone.name].append((frame, local_rotation))
            measured = target_world_rotation @ retarget._rot(pose[bone.name])
            angle = (measured @ target_rest_world[bone.name].inverted()).rotation_difference(
                source_world @ source_rest_world[source_name].inverted()
            ).angle
            max_error = max(max_error, math.degrees(min(angle, 2.0 * math.pi - angle)))

    action = bpy.data.actions.new(f"{tgt.name}|{name}")
    action.use_fake_user = True
    tgt.animation_data_create()
    tgt.animation_data.action = action
    slot = tgt.animation_data.action_slot or action.slots.new(id_type="OBJECT", name=tgt.name)
    tgt.animation_data.action_slot = slot
    bag = anim_utils.action_ensure_channelbag_for_slot(action, slot)

    def write(path, index, group, points):
        curve = bag.fcurves.ensure(path, index=index, group_name=group)
        curve.keyframe_points.add(len(points))
        curve.keyframe_points.foreach_set("co", [value for point in points for value in point])
        curve.keyframe_points.foreach_set(
            "interpolation",
            [bpy.types.Keyframe.bl_rna.properties["interpolation"].enum_items["LINEAR"].value] * len(points),
        )
        curve.update()

    identity_frames = [(frame_start, 0.0), (frame_end, 0.0)]
    for bone in tgt.pose.bones:
        bone.rotation_mode = "QUATERNION"
        if bone.name not in bone_map:
            for index, value in enumerate((1.0, 0.0, 0.0, 0.0)):
                write(f'pose.bones["{bone.name}"].rotation_quaternion', index, bone.name,
                      [(frame_start, value), (frame_end, value)])
            for index in range(3):
                write(f'pose.bones["{bone.name}"].location', index, bone.name, identity_frames)
        for index in range(3):
            write(f'pose.bones["{bone.name}"].scale', index, bone.name,
                  [(frame_start, 1.0), (frame_end, 1.0)])
    for bone, samples in keys.items():
        for index in range(4):
            write(f'pose.bones["{bone}"].rotation_quaternion', index, bone, [(f, q[index]) for f, q in samples])
    for index in range(3):
        write(f'pose.bones["{hips}"].location', index, hips, [(f, value[index]) for f, value in locations])
    scene.frame_set(frame_start)
    return {"mapped": len(bone_map), "max_error_deg": round(max_error, 3), "source_height": source_height, "ratio": ratio, "source_scale": list(src.matrix_world.to_scale()), "source_hips_rest": list(source_hips_rest)}


def set_pose_rotation(rig, name, rotation):
    pose_bone = rig.pose.bones[name]
    bone = pose_bone.bone
    if bone.parent:
        base = pose_bone.parent.matrix @ bone.parent.matrix_local.inverted() @ bone.matrix_local
    else:
        base = bone.matrix_local.copy()
    desired = Matrix.Translation(pose_bone.head) @ rotation.to_matrix().to_4x4()
    local = base.inverted() @ desired
    pose_bone.rotation_mode = "QUATERNION"
    pose_bone.rotation_quaternion = local.to_quaternion()


def key_rotation(pose_bone, frame, previous):
    rotation = pose_bone.rotation_quaternion.copy()
    if len(previous) == 4 and rotation.dot(previous) < 0.0:
        rotation.negate()
    pose_bone.rotation_quaternion = rotation
    pose_bone.keyframe_insert("rotation_quaternion", frame=frame, group=pose_bone.name)
    previous[:] = rotation


def solve_leg(rig, side, original, frame, previous):
    thigh = rig.pose.bones[f"thigh_{side}"]
    calf = rig.pose.bones[f"calf_{side}"]
    foot = rig.pose.bones[f"foot_{side}"]
    original_thigh = original[f"thigh_{side}"]
    original_calf = original[f"calf_{side}"]
    original_foot = original[f"foot_{side}"]
    upper_length = (original_calf.translation - original_thigh.translation).length
    lower_length = (original_foot.translation - original_calf.translation).length
    ankle_target = original_foot.translation.copy()
    hip = thigh.head.copy()
    to_target = ankle_target - hip
    distance = max(abs(upper_length - lower_length) + 0.006, min(to_target.length, (upper_length + lower_length) * 0.992))
    direction = to_target.normalized() if to_target.length > 1e-6 else Vector((0.0, 0.0, -1.0))
    pole = original_calf.translation - original_thigh.translation
    pole = pole - direction * pole.dot(direction)
    if pole.length < 1e-5:
        pole = Vector((0.0, -1.0, 0.0))
        pole = pole - direction * pole.dot(direction)
    pole.normalize()
    cos_angle = max(-1.0, min(1.0, (upper_length * upper_length + distance * distance - lower_length * lower_length) / (2.0 * upper_length * distance)))
    sin_angle = math.sqrt(max(0.0, 1.0 - cos_angle * cos_angle))
    knee = hip + (direction * cos_angle + pole * sin_angle) * upper_length
    ankle = hip + direction * distance

    current_direction = (calf.head - thigh.head).normalized()
    wanted_direction = (knee - hip).normalized()
    delta = current_direction.rotation_difference(wanted_direction)
    set_pose_rotation(rig, thigh.name, delta @ thigh.matrix.to_quaternion())
    bpy.context.view_layer.update()

    current_direction = (foot.head - calf.head).normalized()
    wanted_direction = (ankle - calf.head).normalized()
    delta = current_direction.rotation_difference(wanted_direction)
    set_pose_rotation(rig, calf.name, delta @ calf.matrix.to_quaternion())
    bpy.context.view_layer.update()
    set_pose_rotation(rig, foot.name, original_foot.to_quaternion())
    bpy.context.view_layer.update()

    for pose_bone in (thigh, calf, foot):
        key_rotation(pose_bone, frame, previous[pose_bone.name])


def refine_action(rig, spec):
    scene = bpy.context.scene
    action = rig.animation_data.action
    start, end = (int(round(value)) for value in action.frame_range)
    source_action = action.copy()
    source_action.name = f"{action.name}__Source"
    source_slot = source_action.slots[0]
    slot = action.slots[0]
    bag = anim_utils.action_ensure_channelbag_for_slot(action, slot)
    vertical_drop = rig.matrix_world.to_3x3().inverted() @ Vector((0.0, 0.0, -spec.get("drop", 0.0)))
    pitch = math.radians(spec.get("pitch", 0.0))
    yaw = math.radians(spec.get("yaw", 0.0))
    changed = (
        "spine_01", "spine_02", "spine_03", "neck_01", "head",
        "thigh_l", "calf_l", "foot_l", "thigh_r", "calf_r", "foot_r",
    )
    rotations = {name: [] for name in changed}
    locations = []
    previous = {}
    rest_relative = {
        bone.name: (bone.parent.matrix_local.inverted() @ bone.matrix_local if bone.parent else bone.matrix_local.copy())
        for bone in rig.data.bones
    }

    for frame in range(start, end + 1):
        activate_action(rig, source_action)
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        source = {bone.name: bone.matrix.copy() for bone in rig.pose.bones}
        desired = {name: matrix.copy() for name, matrix in source.items()}
        desired["pelvis"].translation += vertical_drop

        def base_matrix(name):
            bone = rig.data.bones[name]
            return desired[bone.parent.name] @ rest_relative[name] if bone.parent else rest_relative[name].copy()

        def rotate(name, delta):
            desired[name] = Matrix.Translation(base_matrix(name).translation) @ (
                delta @ source[name].to_quaternion()
            ).to_matrix().to_4x4()

        for name, pitch_share, yaw_share in (
            ("spine_01", 0.35, 0.20),
            ("spine_02", 0.25, 0.25),
            ("spine_03", 0.40, 0.55),
        ):
            delta = Quaternion((0.0, 0.0, 1.0), yaw * yaw_share) @ Quaternion((1.0, 0.0, 0.0), pitch * pitch_share)
            rotate(name, delta)
        for name, share in (("neck_01", 0.35), ("head", 0.45)):
            rotate(name, Quaternion((1.0, 0.0, 0.0), -pitch * share))

        for side in ("l", "r"):
            thigh_name, calf_name, foot_name = f"thigh_{side}", f"calf_{side}", f"foot_{side}"
            source_thigh, source_calf, source_foot = source[thigh_name], source[calf_name], source[foot_name]
            upper_length = (source_calf.translation - source_thigh.translation).length
            lower_length = (source_foot.translation - source_calf.translation).length
            hip = base_matrix(thigh_name).translation
            ankle_target = source_foot.translation.copy()
            to_target = ankle_target - hip
            distance = max(abs(upper_length - lower_length) + 0.006, min(to_target.length, (upper_length + lower_length) * 0.992))
            direction = to_target.normalized() if to_target.length > 1e-6 else Vector((0.0, 0.0, -1.0))
            pole = Vector((0.15 if side == "l" else -0.15, -1.0, 0.0))
            pole -= direction * pole.dot(direction)
            if pole.length < 1e-5:
                pole = source_calf.translation - source_thigh.translation
                pole -= direction * pole.dot(direction)
            pole.normalize()
            cos_angle = max(-1.0, min(1.0, (upper_length ** 2 + distance ** 2 - lower_length ** 2) / (2.0 * upper_length * distance)))
            knee = hip + (direction * cos_angle + pole * math.sqrt(max(0.0, 1.0 - cos_angle ** 2))) * upper_length
            ankle = hip + direction * distance

            thigh_base = base_matrix(thigh_name)
            delta = (source_calf.translation - source_thigh.translation).normalized().rotation_difference((knee - hip).normalized())
            desired[thigh_name] = Matrix.Translation(hip) @ (delta @ thigh_base.to_quaternion()).to_matrix().to_4x4()
            calf_base = base_matrix(calf_name)
            delta = (calf_base.to_3x3() @ (rig.data.bones[calf_name].matrix_local.inverted() @ rig.data.bones[foot_name].matrix_local).translation).normalized().rotation_difference((ankle - knee).normalized())
            desired[calf_name] = Matrix.Translation(knee) @ (delta @ calf_base.to_quaternion()).to_matrix().to_4x4()
            desired[foot_name] = Matrix.Translation(ankle) @ source_foot.to_quaternion().to_matrix().to_4x4()

        pelvis_local = base_matrix("pelvis").inverted() @ desired["pelvis"]
        locations.append((frame, pelvis_local.to_translation()))
        for name in changed:
            local = base_matrix(name).inverted() @ desired[name]
            rotation = local.to_quaternion()
            if name in previous and rotation.dot(previous[name]) < 0.0:
                rotation.negate()
            previous[name] = rotation.copy()
            rotations[name].append((frame, rotation))

    def write(curve, points):
        curve.keyframe_points.clear()
        curve.keyframe_points.add(len(points))
        curve.keyframe_points.foreach_set("co", [value for point in points for value in point])
        curve.keyframe_points.foreach_set(
            "interpolation",
            [bpy.types.Keyframe.bl_rna.properties["interpolation"].enum_items["LINEAR"].value] * len(points),
        )
        curve.update()

    for index in range(3):
        write(bag.fcurves.ensure('pose.bones["pelvis"].location', index=index, group_name="pelvis"),
              [(frame, location[index]) for frame, location in locations])
    for name, samples in rotations.items():
        for index in range(4):
            write(bag.fcurves.ensure(f'pose.bones["{name}"].rotation_quaternion', index=index, group_name=name),
                  [(frame, rotation[index]) for frame, rotation in samples])
    bpy.data.actions.remove(source_action)
    activate_action(rig, action)
    scene.frame_set(start)
    bpy.context.view_layer.update()


def close_loop(rig):
    action = rig.animation_data.action
    start, end = (int(round(value)) for value in action.frame_range)
    if end <= start:
        return
    bag = anim_utils.action_ensure_channelbag_for_slot(action, rig.animation_data.action_slot)
    for curve in bag.fcurves:
        value = curve.evaluate(start)
        curve.keyframe_points.insert(end, value, options={"REPLACE"})
        curve.update()


def remove_objects(objects):
    for obj in objects:
        bpy.data.objects.remove(obj, do_unlink=True)


def activate_action(rig, action):
    rig.animation_data_create()
    rig.animation_data.action = action
    if action.slots:
        rig.animation_data.action_slot = action.slots[0]


def add_preview_scene(rig, mesh):
    scene = bpy.context.scene
    bpy.ops.mesh.primitive_plane_add(size=200.0, location=(0.0, 0.0, -0.006))
    floor = bpy.context.object
    floor.name = "PreviewFloor"
    floor.color = (0.055, 0.065, 0.075, 1.0)
    mesh.color = (0.58, 0.64, 0.68, 1.0)
    rig.color = (0.25, 0.55, 0.85, 1.0)
    camera_data = bpy.data.cameras.new("TacticalPreviewCamera")
    camera = bpy.data.objects.new("TacticalPreviewCamera", camera_data)
    scene.collection.objects.link(camera)
    camera.location = (2.7, -4.2, 2.35)
    direction = Vector((0.0, 0.0, 0.92)) - camera.location
    camera.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 2.25
    scene.camera = camera
    scene.render.engine = "BLENDER_WORKBENCH"
    shading = scene.display.shading
    shading.light = "STUDIO"
    shading.color_type = "OBJECT"
    shading.show_shadows = True
    shading.show_cavity = True
    shading.cavity_type = "BOTH"
    shading.background_type = "WORLD"
    if scene.world is None:
        scene.world = bpy.data.worlds.new("TacticalPreviewWorld")
    scene.world.color = (0.035, 0.035, 0.035)
    scene.render.resolution_x = 540
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    return camera


def render_previews(rig, preview_dir):
    os.makedirs(preview_dir, exist_ok=True)
    scene = bpy.context.scene
    for name in (
        "P90_Ready", "P90_Aim", "P90_Fire", "M1911_Ready", "M1911_Aim", "M1911_Fire",
        "Weapon_Sprint", "Crouch_Idle", "CrouchWalk_Forward", "CoverLow_Right", "CoverHigh_Left",
    ):
        action = bpy.data.actions.get(name)
        if action is None:
            continue
        activate_action(rig, action)
        start, end = (int(round(value)) for value in action.frame_range)
        fraction = 0.18 if name.endswith("Fire") else 0.33
        frame = round(start + (end - start) * fraction)
        scene.frame_set(frame)
        scene.render.filepath = os.path.join(preview_dir, f"{name}.png")
        bpy.ops.render.render(write_still=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--target", required=True)
    parser.add_argument("--out-blend", required=True)
    parser.add_argument("--out-fbx", required=True)
    parser.add_argument("--preview-dir")
    parser.add_argument("--only", nargs="*")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=args.target)
    rig = next(obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE")
    mesh = next(obj for obj in bpy.context.scene.objects if obj.type == "MESH")
    rig.name = "ExoOperator"
    rig.animation_data_clear()
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    rig.data.edit_bones["pelvis"].use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    for pose_bone in rig.pose.bones:
        pose_bone.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    scene = bpy.context.scene
    scene.render.fps = 30
    scene.render.fps_base = 1.0
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    bone_map = build_bone_map()
    map_path = os.path.join(os.path.dirname(args.out_blend), "ExoOperator_Tactical_BoneMap.json")
    os.makedirs(os.path.dirname(args.out_blend), exist_ok=True)
    with open(map_path, "w", encoding="utf-8") as handle:
        json.dump(bone_map, handle, indent=2)

    report = []
    target_actions = []
    for spec in clip_specs():
        if args.only and spec["name"] not in args.only:
            continue
        before = set(bpy.data.objects)
        source_path = os.path.join(SOURCE_ROOT, spec["source"])
        bpy.ops.import_scene.fbx(filepath=source_path)
        imported = [obj for obj in bpy.context.scene.objects if obj not in before]
        source = next(obj for obj in imported if obj.type == "ARMATURE")
        result = run_retarget(source.name, rig.name, bone_map, spec["name"])
        action = rig.animation_data.action
        action.name = spec["name"]
        action.use_fake_user = True
        if spec.get("drop", 0.0) > 0.0:
            refine_action(rig, spec)
        if spec.get("loop"):
            close_loop(rig)
        action["loop"] = bool(spec.get("loop"))
        action["source_take"] = spec["source"]
        target_actions.append(action)
        report.append({
            "name": spec["name"], "source": spec["source"], "frames": list(action.frame_range),
            "loop": bool(spec.get("loop")), "mapped": result["mapped"],
            "max_error_deg": result["max_error_deg"], "drop": spec.get("drop", 0.0),
            "source_height": result["source_height"], "ratio": result["ratio"], "source_scale": result["source_scale"],
            "pitch": spec.get("pitch", 0.0), "yaw": spec.get("yaw", 0.0),
        })
        remove_objects(imported)
        for other_action in list(bpy.data.actions):
            if other_action not in target_actions:
                bpy.data.actions.remove(other_action)
        activate_action(rig, action)

    for action in list(bpy.data.actions):
        if action not in target_actions and action.users == 0:
            bpy.data.actions.remove(action)
    activate_action(rig, target_actions[0])
    scene.frame_start = 1
    scene.frame_end = max(int(round(action.frame_range[1])) for action in target_actions)
    scene.frame_set(1)
    if args.preview_dir:
        add_preview_scene(rig, mesh)
        render_previews(rig, args.preview_dir)
        activate_action(rig, bpy.data.actions["P90_Aim"] if "P90_Aim" in bpy.data.actions else target_actions[0])
        scene.frame_set(12)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.wm.save_as_mainfile(filepath=args.out_blend)

    os.makedirs(os.path.dirname(args.out_fbx), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=args.out_fbx,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=True,
        use_armature_deform_only=False,
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=False,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        path_mode="AUTO",
    )

    print("@@JSON@@" + json.dumps({
        "ok": True, "target": args.target, "blend": args.out_blend, "fbx": args.out_fbx,
        "bone_map": map_path, "clip_count": len(report), "clips": report,
        "preview_dir": args.preview_dir,
    }))


if __name__ == "__main__":
    main()
