using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections.Generic;
using System.Linq;

/// Builds the Interior map: a 7x7 room maze from the Backrooms modular kit, plus player rig.
public static class MapBuilder
{
    const string Kit = "Assets/LoafbrrAssets/BackroomsLikeAssetRe/prefab/";
    const string Out = "Assets/Scenes/Interiors.unity";

    static readonly string[] WallChoices =
    {
        "Wall/BR_Wall_A_3x3.prefab",
        "Wall/BR_Wall_A_3x3_Door_B.prefab",
        "Wall/BR_Wall_A_3x3_Window_A.prefab",
    };

    const int W = 6, H = 6;
    const float Cell = 3f;
    static System.Random rng;

    public static string Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        rng = new System.Random(20261204);

        // ---- environment ----
        var level = new GameObject("Level");
        var floorPrefab = Load("Floor/BR_Floor_3x3.prefab") ?? Load("Floor/BR_Floor_1x1.prefab");
        var wallPrefabs = WallChoices.Select(w => Load(w)).Where(w => w != null).ToArray();
        if (floorPrefab == null || wallPrefabs.Length == 0) return "MISSING KIT PREFABS";

        const int B = 5;
        float block = Cell * 2f;

        // DFS maze: cells[index] = visited, walls between cells
        var visited = new bool[B, B];
        var openRight = new bool[B, B];
        var openUp = new bool [B, B];
        var stack = new Stack<Vector2Int>();
        stack.Push(Vector2Int.zero);
        visited[0, 0] = true;
        while (stack.Count > 0)
        {
            var c = stack.Peek();
            var nbrs = new List<Vector2Int>();
            foreach (var d in new[] { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down })
            {
                var n = c + d;
                if (n.x < 0 || n.y < 0 || n.x >= B || n.y >= B || visited[n.x, n.y]) continue;
                nbrs.Add(n);
            }
            if (nbrs.Count == 0) { stack.Pop(); continue; }

            var pick = nbrs[rng.Next(nbrs.Count)];
            var dir = pick - c;
            if (dir == Vector2Int.right) openRight[c.x, c.y] = true;
            else if (dir == Vector2Int.left) openRight[pick.x, pick.y] = true;
            else if (dir == Vector2Int.up) openUp[c.x, c.y] = true;
            else openUp[pick.x, pick.y] = true;

            visited[pick.x, pick.y] = true;
            stack.Push(pick);
        }
        // punch a few extra openings so the map loops instead of a pure tree
        for (int i = 0; i < 6; i++)
        {
            int x = rng.Next(B - 1), y = rng.Next(B - 1);
            if (rng.Next(2) == 0) openRight[x, y] = true; else openUp[x, y] = true;
        }

        // 2x2 kit cells per maze block -> 6 m corridors, comfortable for a 2 m character

        for (int bx = 0; bx < B; bx++)
        {
            for (int by = 0; by < B; by++)
            {
                float cx = bx * block + Cell * 0.5f;
                float cz = by * block + Cell * 0.5f;

                // floors: the four kit cells of this block
                for (int ix = 0; ix < 2; ix++)
                    for (int iz = 0; iz < 2; iz++)
                    {
                        var f = (GameObject)PrefabUtility.InstantiatePrefab(floorPrefab, level.transform);
                        f.transform.position = new Vector3(cx + (ix - 0.5f) * Cell, 0f, cz + (iz - 0.5f) * Cell);
                    }

                // block edges are 6 m: two 3 m wall segments each
                if (bx == 0) WallEdge(level, wallPrefabs, new Vector3(cx - Cell, 0f, cz), 90f);
                if (by == 0) WallEdge(level, wallPrefabs, new Vector3(cx, 0f, cz - Cell), 0f);
                if (!openRight[bx, by]) WallEdge(level, wallPrefabs, new Vector3(cx + Cell, 0f, cz), 90f);
                if (!openUp[bx, by]) WallEdge(level, wallPrefabs, new Vector3(cx, 0f, cz + Cell), 0f);
            }
        }
        // outer boundary
        for (int by = 0; by < B; by++) WallEdge(level, wallPrefabs, new Vector3(B * block - Cell * 0.5f, 0f, by * block + Cell * 0.5f), 90f);
        for (int bx = 0; bx < B; bx++) WallEdge(level, wallPrefabs, new Vector3(bx * block + Cell * 0.5f, 0f, B * block - Cell * 0.5f), 0f);

        // ---- ceiling so it reads as an interior, not an open-air box ----
        var ceilingMesh = new Mesh { name = "CeilingQuad" };
        float cw = B * block, ch = B * block;
        ceilingMesh.vertices = new[]
        {
            new Vector3(-cw / 2f, 0f, -ch / 2f), new Vector3(cw / 2f, 0f, -ch / 2f),
            new Vector3(cw / 2f, 0f, ch / 2f),   new Vector3(-cw / 2f, 0f, ch / 2f)
        };
        ceilingMesh.normals = new[] { Vector3.down, Vector3.down, Vector3.down, Vector3.down };
        ceilingMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        ceilingMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        ceilingMesh.RecalculateBounds();

        var ceilMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.62f, 0.60f, 0.52f) };
        ceilMat.SetFloat("_Cull", 0f);                 // visible from below
        ceilMat.doubleSidedGI = true;
        AssetDatabase.CreateAsset(ceilMat, "Assets/Materials/InteriorCeiling.mat");
        var ceilGo = new GameObject("Ceiling", typeof(MeshFilter), typeof(MeshRenderer));
        ceilGo.GetComponent<MeshFilter>().sharedMesh = ceilingMesh;
        ceilGo.GetComponent<MeshRenderer>().sharedMaterial = ceilMat;
        ceilGo.transform.position = new Vector3(B * block * 0.5f - Cell * 0.5f, 3f, B * block * 0.5f - Cell * 0.5f);

        // ---- lighting ----
        var lightGo = new GameObject("Directional Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.75f;
        light.color = new Color(1f, 0.96f, 0.86f);
        lightGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.32f, 0.32f, 0.34f);
        RenderSettings.fog = false;

        // ---- player rig copied from the backrooms scene so weapons/camera match ----
        var src = EditorSceneManager.OpenScene("Assets/Scenes/Backrooms_TPose.unity", OpenSceneMode.Additive);
        foreach (var name in new[] { "Player", "OTS Camera" })
        {
            var found = src.GetRootGameObjects().FirstOrDefault(g => g.name == name);
            if (found == null) continue;
            var copy = Object.Instantiate(found);
            SceneManager.MoveGameObjectToScene(copy, scene);
            copy.name = name;
        }
        // the new scene always needs a camera to play through
        if (!scene.GetRootGameObjects().Any(g => g.GetComponentInChildren<Camera>(true) != null))
        {
            var cam = src.GetRootGameObjects().FirstOrDefault(g => g.GetComponentInChildren<Camera>(true) != null);
            if (cam != null)
            {
                var copy = Object.Instantiate(cam);
                SceneManager.MoveGameObjectToScene(copy, scene);
                copy.name = "GameCamera";
                var cc2 = copy.GetComponent<OverShoulderCamera>();
                if (cc2 != null) cc2.target = null;   // resolves "Player" at Start
                if (copy.GetComponent<AudioListener>() == null) copy.AddComponent<AudioListener>();
            }
        }
        EditorSceneManager.CloseScene(src, true);

        // the match spawns its own character; this marker only anchors the spawn point
        var player = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Player");
        if (player == null)
        {
            player = new GameObject("Player");
            SceneManager.MoveGameObjectToScene(player, scene);
        }
        if (player != null) player.transform.position = new Vector3(Cell * 0.5f, 0.1f, Cell * 0.5f);   // centre of the first block
        var camRoot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "OTS Camera" || g.GetComponentInChildren<Camera>() != null);
        if (camRoot != null) camRoot.transform.position = new Vector3(0f, 1.6f, -2.2f);

        EditorSceneManager.SaveScene(scene, Out);
        return "interiors built | cells=" + (W * H) + " walls=" + level.transform.childCount + " player=" + (player != null) + " camera=" + (camRoot != null) + " size=" + (B * block).ToString("F0") + "m";
    }

    static void WallEdge(GameObject parent, GameObject[] walls, Vector3 centre, float yaw)
    {
        var along = yaw > 45f ? Vector3.forward : Vector3.right;
        SpawnWall(parent, walls, centre - along * (Cell * 0.5f), yaw);
        SpawnWall(parent, walls, centre + along * (Cell * 0.5f), yaw);
    }

    static void SpawnWall(GameObject parent, GameObject[] walls, Vector3 pos, float yaw)
    {
        var prefab = walls[rng.Next(walls.Length)];
        var w = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.transform);
        w.transform.position = pos;
        w.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    static GameObject Load(string rel)
    {
        var p = Kit + rel;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(p) == null) return null;
        return AssetDatabase.LoadAssetAtPath<GameObject>(p);
    }
}
