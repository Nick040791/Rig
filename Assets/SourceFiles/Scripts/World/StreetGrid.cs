using System.Collections.Generic;
using UnityEngine;

/// The Zone 1 street network as a graph: 8 x 8 intersections on a 90 m pitch (streets run along x = -315 + 90 i and
/// z = -315 + 90 j). Vehicles follow it with right-hand traffic; headings are unit grid steps (+-1, 0) / (0, +-1).
public static class StreetGrid
{
    public const int N = 8;
    public const float Pitch = 90f;
    public const float Origin = -315f;
    public static readonly Vector2Int[] Dirs = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };

    public static bool Valid(Vector2Int n) => n.x >= 0 && n.y >= 0 && n.x < N && n.y < N;
    public static Vector3 NodePos(Vector2Int n) => new Vector3(Origin + n.x * Pitch, 0f, Origin + n.y * Pitch);
    public static Vector3 Dir(Vector2Int h) => new Vector3(h.x, 0f, h.y);
    /// Right-hand side of a heading (+x heading -> -z).
    public static Vector3 Right(Vector2Int h) => new Vector3(h.y, 0f, -h.x);

    public static Vector2Int NearestNode(Vector3 p) => new Vector2Int(
        Mathf.Clamp(Mathf.RoundToInt((p.x - Origin) / Pitch), 0, N - 1),
        Mathf.Clamp(Mathf.RoundToInt((p.z - Origin) / Pitch), 0, N - 1));

    /// First step of the shortest route from `from` to `to` (4-neighbour BFS), never reversing `heading` unless forced.
    public static Vector2Int StepToward(Vector2Int from, Vector2Int to, Vector2Int heading)
    {
        if (from == to) return Vector2Int.zero;
        var prev = new Dictionary<Vector2Int, Vector2Int>();
        var q = new Queue<Vector2Int>();
        prev[from] = from; q.Enqueue(from);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (c == to) break;
            foreach (var d in Dirs)
            {
                var n = c + d;
                if (!Valid(n) || prev.ContainsKey(n)) continue;
                if (c == from && d == -heading) continue;       // no U-turn on the first step
                prev[n] = c; q.Enqueue(n);
            }
        }
        if (!prev.ContainsKey(to)) return Vector2Int.zero;
        var step = to;
        while (prev[step] != from) step = prev[step];
        return step - from;
    }

    /// Random patrol heading: mostly straight, sometimes a turn, never a U-turn unless it is the only way.
    public static Vector2Int RandomHeading(Vector2Int node, Vector2Int heading)
    {
        var straight = node + heading;
        float r = Random.value;
        var options = new List<Vector2Int>(3);
        if (Valid(straight) && r < 0.6f) return heading;
        foreach (var d in Dirs) if (d != -heading && Valid(node + d)) options.Add(d);
        if (options.Count == 0) return -heading;
        return options[Random.Range(0, options.Count)];
    }

    /// The intersection a vehicle at `p` travelling along grid heading `h` reaches next.
    public static Vector2Int NextNode(Vector3 p, Vector2Int h)
    {
        float fx = (p.x - Origin) / Pitch, fz = (p.z - Origin) / Pitch;
        var n = new Vector2Int(Mathf.RoundToInt(fx), Mathf.RoundToInt(fz));
        if (h.x > 0) n.x = Mathf.CeilToInt(fx - 0.05f); else if (h.x < 0) n.x = Mathf.FloorToInt(fx + 0.05f);
        if (h.y > 0) n.y = Mathf.CeilToInt(fz - 0.05f); else if (h.y < 0) n.y = Mathf.FloorToInt(fz + 0.05f);
        return new Vector2Int(Mathf.Clamp(n.x, 0, N - 1), Mathf.Clamp(n.y, 0, N - 1));
    }

    /// The grid heading closest to a world direction.
    public static Vector2Int NearestHeading(Vector3 dir)
    {
        return Mathf.Abs(dir.x) > Mathf.Abs(dir.z) ? new Vector2Int(dir.x > 0 ? 1 : -1, 0) : new Vector2Int(0, dir.z > 0 ? 1 : -1);
    }

    /// A random point on a street edge between `min` and `max` metres from `focus` (spawn helper). False if none found.
    public static bool RandomEdgePoint(Vector3 focus, float min, float max, out Vector2Int node, out Vector2Int heading, out float along, int tries = 10)
    {
        for (int i = 0; i < tries; i++)
        {
            node = new Vector2Int(Random.Range(0, N), Random.Range(0, N));
            heading = Dirs[Random.Range(0, 4)];
            along = Random.Range(15f, 70f);
            if (!Valid(node + heading)) continue;
            float d = Vector3.Distance(NodePos(node) + Dir(heading) * along, focus);
            if (d >= min && d <= max) return true;
        }
        node = default; heading = default; along = 0f;
        return false;
    }
}
