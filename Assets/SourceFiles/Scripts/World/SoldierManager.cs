using System.Collections.Generic;
using UnityEngine;

/// Keeps squads of soldiers patrolling the streets near the camera, reinforces when the alert is hostile, and offers
/// SpawnSquad for transports (trucks and helicopters) that unload troops. Pooled; memory is bounded by maxSoldiers.
public class SoldierManager : MonoBehaviour
{
    public SoldierAgent[] prefabs;
    public int patrolSquads = 3, squadSize = 3, maxSoldiers = 28;
    public float spawnMin = 90f, spawnMax = 190f, despawnDistance = 300f;
    public float reinforceInterval = 9f;

    static SoldierManager instance;
    static readonly Dictionary<GameObject, Stack<SoldierAgent>> free = new();
    static Transform root;
    public static int Live { get; private set; }
    float tick, nextReinforce;
    readonly HashSet<Squad> squadsSeen = new();

    void Awake() { instance = this; }
    void OnDestroy() { if (instance == this) instance = null; free.Clear(); }

    static Transform Root { get { if (root == null) root = new GameObject("SoldierPool").transform; return root; } }

    public static void Release(SoldierAgent s)
    {
        if (s == null) return;
        s.gameObject.SetActive(false);
        s.transform.SetParent(Root, false);
        if (s.sourcePrefab == null) { Destroy(s.gameObject); return; }
        if (!free.TryGetValue(s.sourcePrefab, out var st)) free[s.sourcePrefab] = st = new Stack<SoldierAgent>();
        if (st.Count >= 12) { Destroy(s.gameObject); return; }
        st.Push(s);
    }

    SoldierAgent Get()
    {
        var prefab = prefabs[Random.Range(0, prefabs.Length)];
        if (free.TryGetValue(prefab.gameObject, out var st))
            while (st.Count > 0) { var a = st.Pop(); if (a != null) return a; }
        var go = Instantiate(prefab.gameObject, Root);
        go.SetActive(false);
        var inst = go.GetComponent<SoldierAgent>();
        inst.sourcePrefab = prefab.gameObject;
        inst.Init();
        return inst;
    }

    /// A squad on the street edge starting at `along` metres past `from` heading `h`.
    public static void SpawnSquad(Vector2Int from, Vector2Int h, float along, int size)
    {
        if (instance == null || instance.prefabs == null || instance.prefabs.Length == 0) return;
        var squad = new Squad();
        for (int i = 0; i < size; i++)
        {
            var s = instance.Get();
            s.squad = squad;
            s.transform.SetParent(null, false);
            s.ResetOnRoad(from, h, Mathf.Max(2f, along - i * 2.4f), i % 2 == 0 ? 6.4f : 8.3f);
        }
    }

    /// A squad dropped at a world position on a street (truck rear, helicopter drop point).
    public static void SpawnSquadAt(Vector3 pos, Vector3 facing, int size)
    {
        if (instance == null || instance.prefabs == null || instance.prefabs.Length == 0) return;
        var h = StreetGrid.NearestHeading(facing);
        var next = StreetGrid.NextNode(pos, h);
        var squad = new Squad();
        for (int i = 0; i < size; i++)
        {
            var s = instance.Get();
            s.squad = squad;
            s.transform.SetParent(null, false);
            s.ResetAt(pos - StreetGrid.Dir(h) * (i * 2.2f), next, h, i % 2 == 0 ? 6.4f : 8.3f);
        }
    }

    void Update()
    {
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = 0.5f;
        var cam = Camera.main;
        if (cam == null || prefabs == null || prefabs.Length == 0) return;
        Vector3 focus = cam.transform.position; focus.y = 0f;
        bool hostile = ZoneAlert.Hostile;

        int live = 0; squadsSeen.Clear();
        var all = SoldierAgent.All;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var s = all[i];
            if (s == null) continue;
            Vector3 p = s.transform.position; p.y = 0f;
            float d = Vector3.Distance(p, focus);
            if (s.Current != SoldierAgent.State.Down && s.Current != SoldierAgent.State.Flying && d > (hostile ? despawnDistance * 2f : despawnDistance)) { Release(s); continue; }
            if (s.Current == SoldierAgent.State.Down) continue;
            live++;
            if (s.squad != null) squadsSeen.Add(s.squad);
        }
        Live = live;

        if (live + squadSize <= maxSoldiers && squadsSeen.Count < patrolSquads)
            if (StreetGrid.RandomEdgePoint(focus, spawnMin, spawnMax, out var node, out var h, out var along))
                SpawnSquad(node, h, along, squadSize);

        if (hostile && live + 4 <= maxSoldiers && Time.time >= nextReinforce)
            if (StreetGrid.RandomEdgePoint(focus, spawnMax * 0.7f, spawnMax * 1.1f, out var n2, out var h2, out var a2))
            { SpawnSquad(n2, h2, a2, 4); nextReinforce = Time.time + reinforceInterval; }
    }
}
