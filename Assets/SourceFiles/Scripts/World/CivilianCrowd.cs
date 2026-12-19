using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// A Near cell's civilians, stored as lightweight spawn records (no skinned hierarchies in the scene file, so the cell loads
/// fast). The records of every loaded cell are driven by one director tick: civilians are taken from CivilianPool only for
/// records near the camera (nearest first, a few per tick, never more than LiveCap alive) and handed back when the camera
/// moves away, so the crowd can be dense without paying for characters nobody can see. A record's position is derived from
/// the clock, so a pedestrian that is respawned appears exactly where the loop would have carried them.
public class CivilianCrowd : MonoBehaviour
{
    [System.Serializable]
    public struct Spawn
    {
        public int prefab;
        public Vector3 centre;     // block centre (y = sidewalk height)
        public float offset;       // half-size of the rectangular sidewalk loop around the block
        public int edge;           // starting edge 0-3
        public float t;            // position along that edge
        public int dir;            // +1 / -1 loop direction
        public bool loiter;
        public float speed;
        public float yaw;          // facing for loiterers
    }

    public GameObject[] prefabs;
    public Spawn[] spawns;

    public const int LiveCap = 230;
    public const float SpawnRadius = 125f, DespawnRadius = 152f;
    const float TickSeconds = 0.12f, DeadSeconds = 120f;

    /// Records inside SpawnRadius still waiting for a civilian (0 once the crowd has settled).
    public static int Pending { get; private set; }
    public static int Live { get; private set; }
    public static readonly List<CivilianCrowd> Crowds = new();

    CivilianAgent[] agents;
    float[] deadUntil;
    static float nextTick, nextTrim;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { nextTick = nextTrim = 0f; Pending = Live = 0; Crowds.Clear(); }

    public static Vector3[] Route(Vector3 c, float o) => new[]
    {
        new Vector3(c.x - o, c.y, c.z - o), new Vector3(c.x - o, c.y, c.z + o),
        new Vector3(c.x + o, c.y, c.z + o), new Vector3(c.x + o, c.y, c.z - o),
    };

    /// Where the record's pedestrian is at `time`, and which corner they are walking toward.
    public static Vector3 PositionAt(in Spawn s, Vector3[] route, float time, out int nextCorner, out Vector3 heading)
    {
        float edgeLen = s.offset * 2f, perim = edgeLen * 4f;
        float p = s.loiter ? s.t * perim : Mathf.Repeat(s.edge * edgeLen + s.t * edgeLen + s.dir * s.speed * 0.8f * time, perim);
        int e = Mathf.Min(3, (int)(p / edgeLen));
        float t = (p - e * edgeLen) / edgeLen;
        Vector3 a = route[e], b = route[(e + 1) % 4];
        nextCorner = s.dir > 0 ? (e + 1) % 4 : e;
        Vector3 tgt = route[nextCorner];
        var pos = Vector3.Lerp(a, b, t);
        heading = new Vector3(tgt.x - pos.x, 0f, tgt.z - pos.z);
        return pos;
    }

    void OnEnable()
    {
        if (spawns == null) return;
        agents = new CivilianAgent[spawns.Length];
        deadUntil = new float[spawns.Length];
        Crowds.Add(this);
    }

    void OnDisable()
    {
        Crowds.Remove(this);
        if (agents != null)
            for (int i = 0; i < agents.Length; i++) Detach(i, false);
        if (Crowds.Count == 0) { Pending = 0; Live = 0; }
    }

    void Update()
    {
        if (Crowds.Count == 0 || Crowds[0] != this || Time.time < nextTick) return;   // the first crowd drives all of them
        nextTick = Time.time + TickSeconds;
        Direct();
    }

    void Detach(int i, bool markDead)
    {
        var a = agents[i];
        if (a == null) return;
        agents[i] = null;
        if (markDead) deadUntil[i] = Time.time + DeadSeconds;
        if (a.owner == (Object)this) { Live--; CivilianPool.Release(a); }
    }

    static void Direct()
    {
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 cp = cam.transform.position;
        bool aloft = cp.y > 45f;                                   // nobody walks for a camera in the sky
        float now = Time.time, spawnSq = SpawnRadius * SpawnRadius, despawnSq = DespawnRadius * DespawnRadius;

        int live = 0;
        foreach (var crowd in Crowds)
        {
            var sp = crowd.spawns;
            for (int i = 0; i < sp.Length; i++)
            {
                var a = crowd.agents[i];
                if (a == null) continue;
                // released by its own corpse timer, or taken by someone else
                if (!a.gameObject.activeInHierarchy || a.owner != (Object)crowd) { crowd.agents[i] = null; crowd.deadUntil[i] = now + DeadSeconds; continue; }
                var st = a.Current;
                if (st == CivilianAgent.State.Down || st == CivilianAgent.State.Flying) { crowd.deadUntil[i] = now + DeadSeconds; }
                Vector3 d = a.transform.position - cp;
                if (d.sqrMagnitude > despawnSq && st != CivilianAgent.State.Down && st != CivilianAgent.State.Flying) { crowd.Detach(i, false); continue; }
                live++;
            }
        }
        Live = live;

        // pick the nearest unspawned records
        int want = live < 40 ? 5 : 3, pending = 0;
        var pick = Picks; for (int k = 0; k < want; k++) { pick[k].crowd = null; pick[k].d = float.MaxValue; }
        if (!aloft)
            foreach (var crowd in Crowds)
            {
                var sp = crowd.spawns;
                for (int i = 0; i < sp.Length; i++)
                {
                    if (crowd.agents[i] != null || crowd.deadUntil[i] > now) continue;
                    var s = sp[i];
                    float dx = s.centre.x - cp.x, dz = s.centre.z - cp.z;
                    float coarse = dx * dx + dz * dz;
                    float reach = SpawnRadius + s.offset * 1.5f;
                    if (coarse > reach * reach) continue;
                    var route = crowd.RouteFor(i);
                    var pos = PositionAt(s, route, now, out _, out _);
                    float sq = (pos.x - cp.x) * (pos.x - cp.x) + (pos.z - cp.z) * (pos.z - cp.z);
                    if (sq > spawnSq) continue;
                    pending++;
                    for (int k = 0; k < want; k++)
                        if (sq < pick[k].d)
                        {
                            for (int m = want - 1; m > k; m--) pick[m] = pick[m - 1];
                            pick[k].crowd = crowd; pick[k].index = i; pick[k].d = sq; break;
                        }
                }
            }
        for (int k = 0; k < want && live < LiveCap; k++)
        {
            if (pick[k].crowd == null) break;
            pick[k].crowd.SpawnRecord(pick[k].index, now);
            live++; pending--;
        }
        Live = live; Pending = Mathf.Max(0, pending);
        if (now > nextTrim) { nextTrim = now + 8f; CivilianPool.Trim(Mathf.Max(24, 40)); }
    }

    struct Pick { public CivilianCrowd crowd; public int index; public float d; }
    static readonly Pick[] Picks = new Pick[8];
    Vector3[][] routes;

    Vector3[] RouteFor(int i)
    {
        routes ??= new Vector3[spawns.Length][];
        return routes[i] ??= Route(spawns[i].centre, spawns[i].offset);
    }

    void SpawnRecord(int i, float now)
    {
        var s = spawns[i];
        var prefab = s.prefab >= 0 && s.prefab < prefabs.Length ? prefabs[s.prefab] : null;
        if (prefab == null) { deadUntil[i] = now + DeadSeconds; return; }
        var route = RouteFor(i);
        var pos = PositionAt(s, route, now, out int next, out Vector3 heading);
        var agent = CivilianPool.Get(prefab);
        agent.owner = this;
        agent.route = route; agent.routeDir = s.dir; agent.loiter = s.loiter; agent.walkSpeed = s.speed;
        agent.routeIndex = next;
        var rot = s.loiter ? Quaternion.Euler(0f, s.yaw, 0f)
            : Quaternion.LookRotation(heading.sqrMagnitude > 0.0001f ? heading.normalized : Vector3.forward, Vector3.up);
        agent.Respawn(pos, rot);
        agents[i] = agent;
    }

    void OnDestroy() { Crowds.Remove(this); }
}
