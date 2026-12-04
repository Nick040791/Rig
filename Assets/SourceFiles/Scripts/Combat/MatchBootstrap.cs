using UnityEngine;
using UnityEngine.SceneManagement;

/// Turns any map scene into a running free-for-all match when the menu asked for one.
public class MatchBootstrap : MonoBehaviour
{
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!SessionConfig.Active) return;
        if (scene.name == "MainMenu") return;
        if (Object.FindFirstObjectByType<MatchManager>() != null) return;

        var botPrefab = Resources.Load<GameObject>("InsurgentBot");
        if (botPrefab == null)
        {
            Debug.LogError("MatchBootstrap: Resources/InsurgentBot.prefab missing — run BotPrefabBuilder.Run()");
            return;
        }

        var go = new GameObject("MatchManager");
        var mm = go.AddComponent<MatchManager>();
        var player = GameObject.Find("Player");
        mm.Setup(player != null ? player.transform : null, botPrefab, SessionConfig.BotCount);
    }
}
