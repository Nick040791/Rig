using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public static class BuildP90Lab
{
    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/TacticalCharacterLab.unity")
            return "Open TacticalCharacterLab first, current=" + scene.path;

        var player = GameObject.Find("Player");
        var camera = Camera.main;
        if (player == null || camera == null) return "missing Player or MainCamera";
        var motor = player.GetComponent<PlayerMotor>();
        var anim = player.GetComponentInChildren<TacticalCharacterAnimation>(true);
        var ots = camera.GetComponent<OverShoulderCamera>();
        if (motor == null || anim == null || ots == null) return "missing required components";

        Undo.RecordObject(motor, "Tune P90 locomotion");
        motor.walkSpeed = 1.80f;
        motor.sprintSpeed = 3.80f;
        motor.aimSpeed = 1.25f;
        motor.accelSharpness = 8.0f;
        motor.decelSharpness = 10.0f;
        motor.leanSpeedMultiplier = 0.70f;
        motor.idleTurnDeadzone = 4.0f;
        motor.turnSmoothTimeIdle = 0.10f;
        motor.turnSmoothTimeAim = 0.06f;
        motor.maxRootTurnSpeed = 720f;

        Undo.RecordObject(anim, "Tune P90 animation");
        anim.animationDrivenHip = true;
        anim.hipSupportIk = 1.0f;
        anim.hipTwistDeadzone = 2f;
        anim.hipTwistStabilization = 1f;
        anim.swayStrength = 0.004f;
        anim.maxSwayDegrees = 1.2f;
        anim.maxLeanSpineAngle = 18f;
        anim.max3PParallaxDegrees = 4.0f;
        anim.aimBlendSpeed = 8.0f;
        anim.turnFootSpeedMax = 0.85f;
        anim.turnFootBlend = 0.75f;
        anim.turnFootForward = 0.05f;
        anim.turnCadence = 4.6f;

        Undo.RecordObject(ots, "Tune P90 camera");
        ots.firstPerson = false;
        ots.distance = 1.70f;
        ots.height = 1.56f;
        ots.shoulder = 0.56f;
        ots.fov = 55f;
        ots.distanceAim = 1.22f;
        ots.heightAim = 1.60f;
        ots.shoulderAim = 0.48f;
        ots.fovAim = 45f;
        ots.leanCameraLateral = 0.24f;
        ots.leanCameraDrop = 0.030f;
        ots.minPitch3P = -40f;
        ots.maxPitch3P = 55f;

        EnsureEnvironment();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return "P90 lab tuned: animated hip pose, closer OTS camera, heavier locomotion, cover range";
    }

    static void EnsureEnvironment()
    {
        EnsureBlock("P90_Cover_Left", new Vector3(-2.6f, 0.55f, 4.5f), new Vector3(2.2f, 1.1f, 0.35f), new Color(0.30f, 0.32f, 0.34f));
        EnsureBlock("P90_Cover_Right", new Vector3(2.8f, 0.75f, 6.5f), new Vector3(0.45f, 1.5f, 2.0f), new Color(0.30f, 0.32f, 0.34f));
        EnsureBlock("P90_Target", new Vector3(0f, 0.95f, 8.0f), new Vector3(0.55f, 1.7f, 0.30f), new Color(0.72f, 0.22f, 0.16f));
        for (int i = -7; i <= 7; i++)
        {
            if (i == 0) continue;
            EnsureBlock("P90_FloorMarker_" + i, new Vector3(i, 0.006f, 4f), new Vector3(0.025f, 0.012f, 8f), new Color(0.34f, 0.36f, 0.38f));
        }
    }

    static void EnsureBlock(string name, Vector3 position, Vector3 scale, Color color)
    {
        var go = GameObject.Find(name);
        if (go == null)
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
        }
        go.transform.position = position;
        go.transform.localScale = scale;
        var renderer = go.GetComponent<Renderer>();
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        renderer.sharedMaterial = new Material(shader) { color = color };
        if (go.GetComponent<Collider>() == null) go.AddComponent<BoxCollider>();
    }
}