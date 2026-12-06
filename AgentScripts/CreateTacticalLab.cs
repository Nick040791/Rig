using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public static class CreateTacticalLab
{
    public static string Run()
    {
        var old = SceneManager.GetActiveScene();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var root = new GameObject("LAB_ROOT");

        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor"; floor.transform.SetParent(root.transform);
        floor.transform.position = new Vector3(0, -0.25f, 0);
        floor.transform.localScale = new Vector3(16f, 0.5f, 16f);
        var floorMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.22f, 0.24f, 0.26f) };
        floor.GetComponent<Renderer>().sharedMaterial = floorMat;

        var key = new GameObject("Key Light").AddComponent<Light>();
        key.transform.SetParent(root.transform); key.type = LightType.Directional;
        key.intensity = 2.4f; key.transform.rotation = Quaternion.Euler(45, -30, 0); key.shadows = LightShadows.Soft;
        var fill = new GameObject("Fill Light").AddComponent<Light>();
        fill.transform.SetParent(root.transform); fill.type = LightType.Directional;
        fill.intensity = 0.8f; fill.transform.rotation = Quaternion.Euler(20, 140, 0);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.35f, 0.37f, 0.42f);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
        var player = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        player.name = "Player"; player.transform.position = new Vector3(0, 0.05f, 0); player.transform.rotation = Quaternion.identity;
        player.transform.SetParent(root.transform);

        var camGo = new GameObject("Main Camera");
        camGo.transform.SetParent(root.transform);
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.025f; cam.farClipPlane = 80f; cam.fieldOfView = 55f;
        camGo.AddComponent<AudioListener>();
        var ots = camGo.AddComponent<OverShoulderCamera>();
        ots.target = player.transform;
        ots.distance = 2.20f; ots.height = 1.5f; ots.shoulder = 0.75f; ots.distanceAim = 1.35f; ots.heightAim = 1.52f; ots.shoulderAim = 0.85f; ots.fov = 55f;
        camGo.transform.position = new Vector3(0.6f, 1.6f, -2.6f);

        EditorSceneManager.SaveScene(scene, "Assets/Scenes/TacticalCharacterLab.unity");
        EditorSceneManager.CloseScene(scene, false);
        SceneManager.SetActiveScene(old);
        return "saved lab, player=" + (player != null);
    }
}
