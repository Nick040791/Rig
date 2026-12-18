using System.Collections.Generic;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

/// Scene session helper for the Zone 1 builders: refuses to run over unsaved work, builds each scene in a fresh
/// single-scene editor session (works in batch mode with an untitled scene), and reopens the user's scenes after.
public static class Zone1Scenes
{
    static int depth;
    static List<string> prior = new List<string>();

    public static string Begin()
    {
        if (depth == 0)
        {
            prior.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (string.IsNullOrEmpty(s.path)) continue;
                if (s.isDirty) return "Scene '" + s.path + "' has unsaved changes - save it first.";
                prior.Add(s.path);
            }
        }
        depth++;
        return null;
    }

    public static Scene New() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

    public static void End()
    {
        if (--depth > 0) return;
        depth = 0;
        if (prior.Count == 0) return;
        EditorSceneManager.OpenScene(prior[0], OpenSceneMode.Single);
        foreach (var p in prior.Skip(1)) EditorSceneManager.OpenScene(p, OpenSceneMode.Additive);
    }
}
