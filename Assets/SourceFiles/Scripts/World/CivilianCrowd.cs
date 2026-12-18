using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// A Near cell's civilians, stored as lightweight spawn records (no skinned hierarchies in the scene file, so the cell loads
/// fast). When the cell streams in, civilians are taken from CivilianPool a couple per frame, nearest to the camera first, and
/// returned to the pool when the cell unloads.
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
    [Min(1)] public int perBatch = 2;
    public int framesBetweenBatches = 1;
    public static int Pending { get; private set; }

    readonly List<CivilianAgent> active = new();
    int remaining;

    public static Vector3[] Route(Vector3 c, float o) => new[]
    {
        new Vector3(c.x - o, c.y, c.z - o), new Vector3(c.x - o, c.y, c.z + o),
        new Vector3(c.x + o, c.y, c.z + o), new Vector3(c.x + o, c.y, c.z - o),
    };

    IEnumerator Start()
    {
        if (spawns == null || prefabs == null) yield break;
        var order = spawns.ToList();
        var cam = Camera.main;
        if (cam != null)
            order = order.OrderBy(s => (Route(s.centre, s.offset)[s.edge] - cam.transform.position).sqrMagnitude).ToList();
        remaining = order.Count; Pending += remaining;
        for (int i = 0; i < order.Count; i++)
        {
            var s = order[i];
            var prefab = s.prefab >= 0 && s.prefab < prefabs.Length ? prefabs[s.prefab] : null;
            if (prefab != null)
            {
                var agent = CivilianPool.Get(prefab);
                var route = Route(s.centre, s.offset);
                var pos = Vector3.Lerp(route[s.edge], route[(s.edge + 1) % 4], s.t);
                agent.owner = this;
                agent.route = route; agent.routeDir = s.dir; agent.loiter = s.loiter; agent.walkSpeed = s.speed;
                agent.routeIndex = s.dir > 0 ? (s.edge + 1) % 4 : s.edge;
                var tgt = route[agent.routeIndex];
                var rot = s.loiter ? Quaternion.Euler(0f, s.yaw, 0f)
                    : Quaternion.LookRotation(new Vector3(tgt.x - pos.x, 0f, tgt.z - pos.z).normalized + Vector3.forward * 0.0001f, Vector3.up);
                agent.Respawn(pos, rot);
                active.Add(agent);
            }
            remaining--; Pending--;
            if ((i + 1) % perBatch == 0)
                for (int f = 0; f < framesBetweenBatches; f++) yield return null;
        }
    }

    void OnDestroy()
    {
        Pending -= remaining; remaining = 0;
        foreach (var a in active) if (a != null && a.owner == this) CivilianPool.Release(a);   // expired corpses were already released (and may be in use elsewhere)
        active.Clear();
    }
}
