using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public static class ApplyP90ToMain
{
    const string ScenePath = "Assets/Scenes/Backrooms_TPose.unity";
    const string PrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";

    public static string Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var player = GameObject.Find("Player");
        if (player == null)
        {
            var motor = Object.FindAnyObjectByType<PlayerMotor>(FindObjectsInactive.Include);
            player = motor != null ? motor.gameObject : null;
        }
        var camera = Camera.main != null ? Camera.main : Object.FindAnyObjectByType<Camera>(FindObjectsInactive.Include);
        if (player == null || camera == null) return "missing player or camera in main scene";

        TunePlayer(player);
        TuneCamera(camera.GetComponent<OverShoulderCamera>());
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null) return "main scene tuned, prefab missing";
        var prefabMotor = root.GetComponentInChildren<PlayerMotor>(true);
        var prefabAnim = root.GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (prefabMotor != null) TuneMotor(prefabMotor);
        if (prefabAnim != null) TuneAnimation(prefabAnim);
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        return "main scene and player prefab tuned for P90 prototype";
    }

    static void TunePlayer(GameObject player)
    {
        var motor = player.GetComponent<PlayerMotor>();
        var anim = player.GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (motor != null) TuneMotor(motor);
        if (anim != null) TuneAnimation(anim);
    }

    static void TuneMotor(PlayerMotor motor)
    {
        Undo.RecordObject(motor, "Apply P90 prototype locomotion");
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
    }

    static void TuneAnimation(TacticalCharacterAnimation anim)
    {
        Undo.RecordObject(anim, "Apply P90 prototype animation");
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
    }

    static void TuneCamera(OverShoulderCamera ots)
    {
        if (ots == null) return;
        Undo.RecordObject(ots, "Apply P90 prototype camera");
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
    }
}