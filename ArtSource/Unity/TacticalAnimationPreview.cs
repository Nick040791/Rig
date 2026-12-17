using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class TacticalAnimationPreview
{
    public static string Setup()
    {
        var scene = SceneManager.CreateScene("TacticalAnimationPreview");
        SceneManager.SetActiveScene(scene);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.34f, 0.38f, 0.44f);
        var lightObject = new GameObject("PreviewLight");
        SceneManager.MoveGameObjectToScene(lightObject, scene);
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.35f;
        lightObject.transform.rotation = Quaternion.Euler(35f, -28f, 0f);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "PreviewFloor";
        floor.transform.position = new Vector3(0f, -0.015f, 0f);
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (shader != null)
        {
            var material = new Material(shader);
            material.color = new Color(0.075f, 0.09f, 0.11f);
            floor.GetComponent<Renderer>().sharedMaterial = material;
        }
        var cameraObject = new GameObject("PreviewCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.025f, 0.032f, 0.042f);
        camera.fieldOfView = 38f;
        camera.nearClipPlane = 0.04f;
        cameraObject.transform.position = new Vector3(2.5f, 1.75f, 3.6f);
        cameraObject.transform.LookAt(new Vector3(0f, 0.95f, 0f));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        var player = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        player.name = "ExoOperator_TacticalPreview";
        SceneManager.MoveGameObjectToScene(player, scene);
        foreach (var behaviour in player.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;
        foreach (var collider in player.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        var animator = player.GetComponentInChildren<Animator>(true);
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.speed = 0f;
        var transientRoots = UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include)
            .Where(item => item.transform.parent == null && item.scene != scene).ToArray();
        foreach (var item in transientRoots)
            UnityEngine.Object.DestroyImmediate(item);
        var combat = player.GetComponent<PlayerCombat>();
        typeof(PlayerCombat).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(combat, null);
        foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            canvas.enabled = false;
        return $"{player.name}|{animator.avatar.name}|valid={animator.avatar.isValid}|human={animator.avatar.isHuman}|removedRoots={transientRoots.Length}";
    }

    public static object Play(string state, string clipName, float normalizedTime)
    {
        var player = GameObject.Find("ExoOperator_TacticalPreview");
        var animator = player.GetComponentInChildren<Animator>(true);
        animator.SetInteger("Weapon", state.StartsWith("M1911_") ? 1 : 0);
        animator.SetFloat("MoveX", 0f);
        animator.SetFloat("MoveY", 0f);
        animator.SetFloat("Aim", state == "CrouchIdle" || state == "CrouchWalk" || state == "CoverLow" || state == "CoverHigh" ? 1f : 0f);
        if (state == "P90_Sprint" || state == "M1911_Sprint")
        {
            animator.SetFloat("MoveY", 1f);
            animator.Play("Run", 0, normalizedTime);
        }
        else if (state == "P90_Move" || state == "M1911_Move")
        {
            animator.Play("Idle", 0, normalizedTime);
        }
        if (state == "P90_Move" || state == "M1911_Move" || state == "CrouchIdle" || state == "CrouchWalk" || state == "CoverLow" || state == "CoverHigh")
            animator.SetFloat("Aim", clipName.EndsWith("_Aim") || state == "CrouchIdle" || state == "CrouchWalk" || state == "CoverLow" || state == "CoverHigh" ? 1f : 0f);
        if (state == "CrouchWalk")
        {
            animator.SetFloat("MoveX", clipName.Contains("Left") ? -1f : clipName.Contains("Right") ? 1f : 0f);
            animator.SetFloat("MoveY", clipName.Contains("Backward") ? -1f : clipName.Contains("Forward") ? 1f : 0f);
        }
        if (state == "CoverLow" || state == "CoverHigh")
        {
            animator.SetFloat("CoverSide", clipName.Contains("Left") ? -1f : 1f);
            animator.SetFloat("CoverMove", clipName.Contains("Move") ? 1f : 0f);
        }
        var layer = state.StartsWith("P90_") || state.StartsWith("M1911_") ? animator.GetLayerIndex("Upper Body") : 0;
        if (layer == 0 && state != "Idle")
            animator.Play("P90_Move", animator.GetLayerIndex("Upper Body"), normalizedTime);
        animator.speed = 1f;
        animator.Play(state, layer, normalizedTime);
        animator.Update(0.0001f);
        animator.speed = 0f;
        var boneNames = new[] { "Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot", "LeftLowerLeg", "RightLowerLeg" };
        return new
        {
            state,
            layer,
            requestedClip = clipName,
            normalizedTime,
            playing = animator.GetCurrentAnimatorStateInfo(layer).IsName(state),
            clips = animator.GetCurrentAnimatorClipInfo(layer).Select(info => $"{info.clip.name}:{info.weight:F3}").ToArray(),
            bones = boneNames.Select(name => $"{name}={FormatVector(animator.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), name)).position)}").ToArray(),
        };
    }

    public static object RuntimePose(string state, string clipName, float normalizedTime)
    {
        var player = GameObject.Find("ExoOperator_TacticalPreview");
        var motor = player.GetComponent<PlayerMotor>();
        var combat = player.GetComponent<PlayerCombat>();
        var characterAnimation = player.GetComponentInChildren<TacticalCharacterAnimation>(true);
        var weapon = state.StartsWith("M1911_") ? 1 : 0;
        if (combat.Index != weapon || combat.HeldTransform == null)
            combat.Equip(weapon, true);
        foreach (var transform in player.GetComponentsInChildren<Transform>(true).Where(item => item.name == "CinematicFlashlight"))
            transform.gameObject.SetActive(false);
        var crouching = state.StartsWith("Crouch") || state.StartsWith("Cover");
        var inCover = state.StartsWith("Cover");
        var moving = clipName.Contains("Walk") || clipName.Contains("Move") || state.EndsWith("Sprint");
        SetMotor(motor, "IsCrouching", crouching);
        SetMotor(motor, "CrouchBlend", crouching ? 1f : 0f);
        SetMotor(motor, "InCover", inCover);
        SetMotor(motor, "CurrentCoverHeight", state == "CoverHigh" ? CoverHeight.High : CoverHeight.Low);
        SetMotor(motor, "CoverPeeking", false);
        SetMotor(motor, "CoverFacingSide", clipName.Contains("Left") ? -1 : 1);
        SetMotor(motor, "CoverMoveAlong", clipName.Contains("Move") ? 1f : 0f);
        SetMotor(motor, "Grounded", true);
        SetMotor(motor, "Aiming", !state.EndsWith("Sprint"));
        SetMotor(motor, "Sprinting", state.EndsWith("Sprint"));
        SetMotor(motor, "PlanarSpeed", moving ? 1.1f : 0f);
        SetMotor(motor, "MoveDirection", new Vector2(clipName.Contains("Left") ? -1f : clipName.Contains("Right") ? 1f : 0f, clipName.Contains("Backward") ? -1f : clipName.Contains("Forward") || state.EndsWith("Sprint") ? 1f : 0f));
        characterAnimation.enabled = true;
        return Play(state, clipName, normalizedTime);
    }

    static void SetMotor(PlayerMotor motor, string name, object value)
    {
        motor.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(motor, value);
    }

    public static object AuditController()
    {
        var tests = new[]
        {
            new[] { "P90_Move", "P90_Ready" }, new[] { "P90_Move", "P90_Aim" },
            new[] { "P90_Fire", "P90_Fire" }, new[] { "M1911_Move", "M1911_Ready" },
            new[] { "M1911_Move", "M1911_Aim" }, new[] { "M1911_Fire", "M1911_Fire" },
            new[] { "P90_Sprint", "Weapon_Sprint" }, new[] { "M1911_Sprint", "Weapon_Sprint" },
            new[] { "CrouchIdle", "Crouch_Idle" },
            new[] { "CrouchWalk", "CrouchWalk_Forward" }, new[] { "CrouchWalk", "CrouchWalk_Backward" },
            new[] { "CrouchWalk", "CrouchWalk_Left" }, new[] { "CrouchWalk", "CrouchWalk_Right" },
            new[] { "CrouchWalk", "CrouchWalk_ForwardLeft" }, new[] { "CrouchWalk", "CrouchWalk_ForwardRight" },
            new[] { "CrouchWalk", "CrouchWalk_BackwardLeft" }, new[] { "CrouchWalk", "CrouchWalk_BackwardRight" },
            new[] { "CoverLow", "CoverLow_Left" }, new[] { "CoverLow", "CoverLow_Right" },
            new[] { "CoverLow", "CoverLow_MoveLeft" }, new[] { "CoverLow", "CoverLow_MoveRight" },
            new[] { "CoverHigh", "CoverHigh_Left" }, new[] { "CoverHigh", "CoverHigh_Right" },
            new[] { "CoverHigh", "CoverHigh_MoveLeft" }, new[] { "CoverHigh", "CoverHigh_MoveRight" },
        };
        return tests.Select(test =>
        {
            Play(test[0], test[1], 0.35f);
            var player = GameObject.Find("ExoOperator_TacticalPreview");
            var animator = player.GetComponentInChildren<Animator>(true);
            var layer = test[0].StartsWith("P90_") || test[0].StartsWith("M1911_") ? animator.GetLayerIndex("Upper Body") : 0;
            var clips = animator.GetCurrentAnimatorClipInfo(layer);
            var weight = clips.Where(info => info.clip.name == test[1]).Sum(info => info.weight);
            return new { state = test[0], clip = test[1], weight, passed = animator.GetCurrentAnimatorStateInfo(layer).IsName(test[0]) && weight > 0.999f };
        }).ToArray();
    }

    public static object AuditLoops()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        var avatarObject = UnityEngine.Object.Instantiate(prefab);
        avatarObject.hideFlags = HideFlags.HideAndDontSave;
        foreach (var behaviour in avatarObject.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;
        var animator = avatarObject.GetComponentInChildren<Animator>(true);
        animator.runtimeAnimatorController = null;
        animator.enabled = false;
        var boneIds = Enumerable.Range(0, (int)HumanBodyBones.LastBone).Select(index => (HumanBodyBones)index)
            .Where(bone => animator.GetBoneTransform(bone) != null).ToArray();
        var first = new Quaternion[boneIds.Length];
        var report = new System.Collections.Generic.List<object>();
        try
        {
            foreach (var path in System.IO.Directory.GetFiles("Assets/Animations/Tactical", "*.anim").OrderBy(path => path))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path.Replace('\\', '/'));
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                clip.SampleAnimation(animator.gameObject, 0f);
                for (var i = 0; i < boneIds.Length; ++i)
                    first[i] = animator.GetBoneTransform(boneIds[i]).rotation;
                clip.SampleAnimation(animator.gameObject, clip.length);
                var maximumAngle = 0f;
                var worstBone = HumanBodyBones.Hips;
                for (var i = 0; i < boneIds.Length; ++i)
                {
                    var transform = animator.GetBoneTransform(boneIds[i]);
                    var angle = Quaternion.Angle(first[i], transform.rotation);
                    if (angle > maximumAngle)
                    {
                        maximumAngle = angle;
                        worstBone = boneIds[i];
                    }
                }
                report.Add(new
                {
                    clip = clip.name,
                    length = clip.length,
                    humanMotion = clip.isHumanMotion,
                    loop = settings.loopTime,
                    maximumEndpointAngle = maximumAngle,
                    worstBone = worstBone.ToString(),
                    passed = clip.isHumanMotion && clip.length > 0f && (!settings.loopTime || maximumAngle < 8f),
                });
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatarObject);
        }
        return report;
    }

    static string FormatVector(Vector3 value) => $"({value.x:F3},{value.y:F3},{value.z:F3})";
}
