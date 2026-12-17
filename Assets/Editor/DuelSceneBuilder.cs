using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Linq;

/// Creates a self-contained 1v1 arena with distance, cover, and boundary walls.
public static class DuelSceneBuilder
{
    const string DuelScene = "Assets/Scenes/TacticalDuel.unity";

    [MenuItem("Tools/Nicholas/Build Duel Scene")]
    public static string Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("DUEL_ROOT");

        var floorMat = Material(new Color(0.20f, 0.22f, 0.24f));
        var coverMat = Material(new Color(0.32f, 0.34f, 0.36f));
        var wallMat = Material(new Color(0.25f, 0.27f, 0.29f));

        Block("Floor", root.transform, new Vector3(0f, -0.25f, 11f), new Vector3(40f, 0.5f, 40f), floorMat);
        Block("NorthWall", root.transform, new Vector3(0f, 1.5f, 31f), new Vector3(40f, 3f, 0.5f), wallMat);
        Block("SouthWall", root.transform, new Vector3(0f, 1.5f, -9f), new Vector3(40f, 3f, 0.5f), wallMat);
        Block("WestWall", root.transform, new Vector3(-20f, 1.5f, 11f), new Vector3(0.5f, 3f, 40f), wallMat);
        Block("EastWall", root.transform, new Vector3(20f, 1.5f, 11f), new Vector3(0.5f, 3f, 40f), wallMat);

        // Low waist-high cover + flanking High Cover tactical pillars for pop-up & corner-peek combat
        Block("Cover_Front", root.transform, new Vector3(0f, 0.63f, 5.5f), new Vector3(4.2f, 1.26f, 0.6f), coverMat);
        Block("Cover_PillarLeft", root.transform, new Vector3(-4.2f, 1.15f, 6.2f), new Vector3(1.6f, 2.30f, 0.8f), coverMat);
        Block("Cover_PillarRight", root.transform, new Vector3(4.2f, 1.15f, 6.2f), new Vector3(1.6f, 2.30f, 0.8f), coverMat);
        Block("Cover_Center", root.transform, new Vector3(0f, 0.63f, 11.5f), new Vector3(3.2f, 1.26f, 0.6f), coverMat);
        Block("Cover_Left", root.transform, new Vector3(-4.5f, 1.10f, 15.5f), new Vector3(2.0f, 2.20f, 1.0f), coverMat);
        Block("Cover_Right", root.transform, new Vector3(4.5f, 1.10f, 18.5f), new Vector3(2.0f, 2.20f, 1.0f), coverMat);
        Block("Cover_Back", root.transform, new Vector3(0f, 0.55f, 23f), new Vector3(4.0f, 1.10f, 0.6f), coverMat);

        var keyGo = new GameObject("Key Light");
        keyGo.transform.SetParent(root.transform);
        var key = keyGo.AddComponent<Light>();
        key.type = LightType.Directional;
        key.intensity = 1.1f;
        key.color = new Color(1f, 0.96f, 0.88f);
        key.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
        key.shadows = LightShadows.Soft;
        var fillGo = new GameObject("Fill Light");
        fillGo.transform.SetParent(root.transform);
        var fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 0.35f;
        fill.color = new Color(0.75f, 0.82f, 1f);
        fill.transform.rotation = Quaternion.Euler(20f, 140f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.26f, 0.28f, 0.32f);

        var volumeGo = new GameObject("Global Volume");
        volumeGo.transform.SetParent(root.transform);
        var volume = volumeGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Scenes/Backrooms_TacticalProfile.asset");

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(root.transform);
        camGo.transform.position = new Vector3(0f, 1.6f, -2f);
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.02f;
        cam.farClipPlane = 100f;
        camGo.AddComponent<AudioListener>();
        var ots = camGo.AddComponent<OverShoulderCamera>();
        ots.cinematic = true;

        var directorGo = new GameObject("DuelDirector");
        var director = directorGo.AddComponent<DuelDirector>();
        director.botPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasBot.prefab");
        director.playerSpawn = Marker("DuelPlayerSpawn", new Vector3(0f, 0.05f, 0f));
        director.botSpawn = Marker("DuelBotSpawn", new Vector3(0f, 0.05f, 28f));
        director.scoreLimit = 5;
        director.respawnDelay = 2.5f;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, DuelScene);

        var scenes = EditorBuildSettings.scenes.ToList();
        if (scenes.All(s => s.path != DuelScene)) scenes.Add(new EditorBuildSettingsScene(DuelScene, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        return "saved " + DuelScene + " with 28m spacing, cover, and boundary walls";
    }

    static Material Material(Color color)
    {
        return new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
    }

    static void Block(string name, Transform parent, Vector3 position, Vector3 scale, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
    }

    static Transform Marker(string name, Vector3 position)
    {
        var go = new GameObject(name);
        go.transform.position = position;
        return go.transform;
    }
}
