using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Free-for-all deathmatch: spawns the bots, tracks scores, respawns the dead, ends at the limit.
public class MatchManager : MonoBehaviour
{
    public static MatchManager I { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { I = null; }

    public int scoreLimit = 25;
    public float respawnDelay = 3f;
    public GameObject botPrefab;
    public bool duelMode;
    public int duelScoreLimit = 5;
    public Transform duelPlayerSpawn;
    public Transform duelBotSpawn;
    public ArenaDuelist arenaRival;

    // TestArena keeps both live prefab instances and its hand-tuned camera.
    void Awake()
    {
        if (!arenaRival) return;
        I = this;
        PlayerCombatant = arenaRival.target;
        Combatants.Add(PlayerCombatant);
        Combatants.Add(arenaRival.GetComponent<Combatant>());
        foreach (var fighter in Combatants) fighter.match = this;
        spawnPoints.Add(duelPlayerSpawn.position + Vector3.up * .15f);
        spawnPoints.Add(duelBotSpawn.position + Vector3.up * .15f);
        hud = gameObject.AddComponent<MatchHud>();
        hud.Build(this);
    }

    public readonly List<Combatant> Combatants = new List<Combatant>();
    public bool MatchOver { get; private set; }
    public Combatant Winner { get; private set; }
    public Combatant PlayerCombatant { get; private set; }

    readonly List<Vector3> spawnPoints = new List<Vector3>();
    readonly List<Combatant> pendingRespawn = new List<Combatant>();
    readonly List<KeyValuePair<string, float>> killFeed = new List<KeyValuePair<string, float>>();
    MatchHud hud;

    public IReadOnlyList<KeyValuePair<string, float>> KillFeed => killFeed;

    public void Setup(Transform player, GameObject bot, int botCount)
    {
        I = this;
        botPrefab = bot;
        scoreLimit = duelMode ? duelScoreLimit : SessionConfig.ScoreLimit;
        BuildSpawnPoints(player);
        if (duelMode)
        {
            spawnPoints.Clear();
            if (duelPlayerSpawn != null) spawnPoints.Add(duelPlayerSpawn.position);
            if (duelBotSpawn != null) spawnPoints.Add(duelBotSpawn.position);
        }

        {
            // the rig in the scene is only a spawn marker now; the match spawns the real character
            Vector3 startPos = duelMode && duelPlayerSpawn != null
                ? duelPlayerSpawn.position
                : (player != null ? player.position : new Vector3(0f, 0.15f, 0f));
            if (player != null) player.gameObject.SetActive(false);

            var playerPrefab = Resources.Load<GameObject>("NicholasTacticalPlayer") ?? Resources.Load<GameObject>("InsurgentPlayer");
            if (playerPrefab != null)
            {
                var pgo = Instantiate(playerPrefab, startPos + Vector3.up * 0.15f, Quaternion.identity);
                pgo.name = "Player";

                var pc = pgo.GetComponent<Combatant>();
                pc.isPlayer = true;
                pc.displayName = "YOU";
                pc.match = this;
                PlayerCombatant = pc;
                Combatants.Add(pc);

                var motor = pgo.GetComponent<PlayerMotor>();
                var mainCam = Object.FindAnyObjectByType<Camera>();
                if (motor != null) motor.cameraTransform = mainCam != null ? mainCam.transform : null;

                // not every map ships an over-the-shoulder camera — attach one if it is missing
                OverShoulderCamera ots = mainCam != null ? mainCam.GetComponent<OverShoulderCamera>() : null;
                if (ots == null && mainCam != null) ots = mainCam.gameObject.AddComponent<OverShoulderCamera>();
                if (ots != null)
                {
                    ots.target = pgo.transform;
                    ots.SnapYawToTarget();
                    if (mainCam != null) mainCam.transform.position = startPos + Vector3.up * 1.54f - pgo.transform.forward * 1.95f;
                }
            }
        }

        for (int i = 0; i < botCount; i++)
        {
            var pos = duelMode && duelBotSpawn != null ? duelBotSpawn.position + Vector3.up * 0.15f : PickSpawn();
            Quaternion spawnRot = duelMode && duelPlayerSpawn != null && duelBotSpawn != null
                ? Quaternion.LookRotation((duelPlayerSpawn.position - duelBotSpawn.position).normalized, Vector3.up)
                : Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            var go = Instantiate(botPrefab, pos, spawnRot);
            go.name = "Bot_" + (i + 1);
            var c = go.GetComponent<Combatant>();
            c.displayName = duelMode ? "NICHOLAS-" + (i + 1) : "INSURGENT-" + (i + 1);
            c.match = this;
            c.spawnPos = pos;
            Combatants.Add(c);

            var brain = go.GetComponent<BotBrain>();
            if (brain != null) { brain.ApplyDifficulty(); brain.sightMask = ~0; }
        }

        hud = gameObject.AddComponent<MatchHud>();
        hud.Build(this);
    }

    // ---------- spawns ----------
    void BuildSpawnPoints(Transform player)
    {
        Vector3 origin = player != null ? player.position : Vector3.zero;

        // ring sampling around the player: always on real floor, never out in the void
        for (int i = 0; i < 160 && spawnPoints.Count < 48; i++)
        {
            float ang = Random.value * Mathf.PI * 2f;
            float rad = Random.Range(3f, 16f);
            var probe = origin + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);

            if (!Physics.Raycast(new Vector3(probe.x, origin.y + 1.4f, probe.z), Vector3.down, out var hit, 5f)) continue;
            if (hit.normal.y < 0.7f) continue;
            if (hit.point.y > origin.y + 1.2f) continue;

            var feet = hit.point + Vector3.up * 0.12f;
            if (Physics.CheckCapsule(feet + Vector3.up * 0.5f, feet + Vector3.up * 1.6f, 0.35f)) continue;
            if (spawnPoints.Exists(p => Vector3.Distance(p, feet) < 1.5f)) continue;
            spawnPoints.Add(feet);
        }

        if (player != null) spawnPoints.Add(player.position + Vector3.up * 0.15f);
        if (spawnPoints.Count < 4)
        {
            spawnPoints.Clear();
            for (int i = 0; i < 12; i++)
                spawnPoints.Add(origin + new Vector3(Random.Range(-4f, 4f), 0.15f, Random.Range(-4f, 4f)));
        }
    }

    Vector3 PickSpawn()
    {
        Vector3 best = spawnPoints[Random.Range(0, spawnPoints.Count)];
        float bestScore = -1f;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            var p = spawnPoints[Random.Range(0, spawnPoints.Count)];
            float nearest = float.MaxValue;
            foreach (var c in Combatants)
                if (c != null && c.Alive) nearest = Mathf.Min(nearest, Vector3.Distance(p, c.transform.position));
            if (nearest == float.MaxValue) return p;
            if (nearest > bestScore) { bestScore = nearest; best = p; }
            if (nearest > 10f) break;
        }
        return best;
    }

    // ---------- scoring ----------
    public void OnKilled(Combatant victim, Combatant killer)
    {
        killFeed.Insert(0, new KeyValuePair<string, float>(
            (killer != null && killer != victim ? killer.displayName : "WORLD") + "  →  " + victim.displayName,
            Time.time));
        if (killFeed.Count > 5) killFeed.RemoveAt(killFeed.Count - 1);

        if (MatchOver) return;

        if (victim.isPlayer || arenaRival)
        {
            // Keep the body visible for the authored death animation. The camera
            // stays at the death spot; respawn re-enables control below.
            var motor = victim.GetComponent<PlayerMotor>();
            if (motor != null) motor.enabled = false;
            var pc = victim.GetComponent<PlayerCombat>();
            if (pc != null) pc.enabled = false;
        }
        victim.gameObject.SetActive(true);
        StartCoroutine(RespawnRoutine(victim));

        if (!arenaRival && killer != null && killer.kills >= scoreLimit) EndMatch(killer);
    }

    IEnumerator RespawnRoutine(Combatant c)
    {
        pendingRespawn.Add(c);
        if (!c.isPlayer && !arenaRival) c.gameObject.SetActive(false);

        yield return new WaitForSeconds(respawnDelay);

        pendingRespawn.Remove(c);
        if (MatchOver) yield break;

        if (arenaRival)
        {
            var opponent = c.isPlayer ? arenaRival.transform : PlayerCombatant.transform;
            var posA = spawnPoints[0];
            var posB = spawnPoints[1];
            bool south = (opponent.position - posA).sqrMagnitude > (opponent.position - posB).sqrMagnitude;
            var pad = south ? duelPlayerSpawn : duelBotSpawn;
            var feet = south ? posA : posB;
            c.ResetState(feet);
            c.GetComponent<RigLocomotion>().TeleportTo(feet, pad.rotation);
            c.GetComponentInChildren<TacticalCharacterAnimation>(true)?.ResetAfterDeath();
            var motor = c.GetComponent<PlayerMotor>();
            motor.enabled = true;
            var weapon = c.GetComponent<PlayerCombat>();
            weapon.enabled = true;
            weapon.ResetArenaLoadout();
            c.GrantInvulnerability(1f);
            if (c.isPlayer) Camera.main?.GetComponent<OverShoulderCamera>()?.SnapYawToTarget();
            else arenaRival.ResetTactics();
            yield break;
        }

        var pos = PickSpawn();
        if (!c.isPlayer) c.gameObject.SetActive(true);
        c.ResetState(pos);
        c.GetComponentInChildren<TacticalCharacterAnimation>(true)?.ResetAfterDeath();
        var brain = c.GetComponent<BotBrain>();
        if (brain != null) brain.enabled = true;

        if (c.isPlayer)
        {
            foreach (var r in c.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
            var motor = c.GetComponent<PlayerMotor>();
            if (motor != null) motor.enabled = true;
            var pc = c.GetComponent<PlayerCombat>();
            if (pc != null) pc.enabled = true;
            var cam = Camera.main;
            if (cam != null)
            {
                cam.transform.position = pos + Vector3.up * 1.54f - cam.transform.forward * 1.95f;
                cam.GetComponent<OverShoulderCamera>()?.SnapYawToTarget();
            }
        }
    }

    void EndMatch(Combatant winner)
    {
        MatchOver = true;
        Winner = winner;
        foreach (var c in Combatants)
        {
            if (c == null || c.isPlayer) continue;
            var brain = c.GetComponent<BotBrain>();
            if (brain != null) brain.enabled = false;
        }
        if (hud != null) hud.ShowEnd();
    }

    public void LeaveToMenu()
    {
        SessionConfig.Clear();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 1f;
        if (Application.CanStreamedLevelBeLoaded("MainMenu"))
            SceneManager.LoadScene("MainMenu");
        else
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    // safety net: anything that slips through the map comes back instead of falling forever
    void KillPlaneCheck()
    {
        for (int i = Combatants.Count - 1; i >= 0; i--)
        {
            var c = Combatants[i];
            if (c == null) { Combatants.RemoveAt(i); continue; }
            if (c.Alive && c.transform.position.y < -40f) c.TakeDamage(999f, null);
        }
    }

    void Update()
    {
        if (RigGamepad.Captured) return;
        KillPlaneCheck();
        if (arenaRival) return;

        bool back = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) back = true;
        if (MatchOver && pad != null && pad.startButton.wasPressedThisFrame) back = true;
#endif
        if (back) LeaveToMenu();
    }

    public List<Combatant> Standings()
    {
        var list = new List<Combatant>(Combatants);
        list.Sort((a, b) => b.kills.CompareTo(a.kills));
        return list;
    }
}
