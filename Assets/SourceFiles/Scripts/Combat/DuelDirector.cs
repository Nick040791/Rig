using UnityEngine;

/// Starts a fixed-spawn 1v1 between the player and a Nicholas NPC.
public class DuelDirector : MonoBehaviour
{
    public GameObject botPrefab;
    public Transform playerSpawn;
    public Transform botSpawn;
    public int scoreLimit = 5;
    public float respawnDelay = 2.5f;

    void Start()
    {
        SessionConfig.Clear();
        if (botPrefab == null) botPrefab = Resources.Load<GameObject>("NicholasBot");
        if (botPrefab == null)
        {
            Debug.LogError("DuelDirector: NicholasBot prefab missing — run NicholasBotBuilder.Run()");
            return;
        }

        var existing = Object.FindAnyObjectByType<MatchManager>();
        if (existing != null && existing.gameObject != gameObject) Destroy(existing.gameObject);

        var mm = GetComponent<MatchManager>();
        if (mm == null) mm = gameObject.AddComponent<MatchManager>();
        mm.duelMode = true;
        mm.duelScoreLimit = scoreLimit;
        mm.duelPlayerSpawn = playerSpawn;
        mm.duelBotSpawn = botSpawn;
        mm.respawnDelay = respawnDelay;

        var marker = GameObject.Find("Player");
        mm.Setup(marker != null ? marker.transform : playerSpawn, botPrefab, 1);
        foreach (var c in mm.Combatants)
        {
            if (c == null || c.isPlayer) continue;
            var brain = c.GetComponent<BotBrain>();
            if (brain == null) continue;
            brain.ConfigureDuel(20f, 14f, 1.15f, 0.50f, 1.7f);
        }
    }
}
