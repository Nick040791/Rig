using System;
using System.Linq;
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
        return $"{player.name}|{animator.avatar.name}|valid={animator.avatar.isValid}|human={animator.avatar.isHuman}|removedRoots={transientRoots.Length}";
    }

    public static object Play(string state, string clipName, float normalizedTime)
    {
        var player = GameObject.Find("ExoOperator_TacticalPreview");
        var animator = player.GetComponentInChildren<Animator>(true);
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

    static string FormatVector(Vector3 value) => $"({value.x:F3},{value.y:F3},{value.z:F3})";
}
