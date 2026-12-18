using System.Linq; using System.Text; using System.Threading.Tasks; using UnityEngine;
/// Play Mode frame-time probe for Zone 1: steady state at spawn, then a walk across the zone that forces cell streaming swaps.
///   unity command script run --file AgentScripts/Zone1Perf.cs --entry Zone1Perf.Run --timeout 200
public static class Zone1Perf
{
    static async Task<float[]> Sample(float seconds)
    {
        var l = new System.Collections.Generic.List<float>(); float t = 0;
        while (t < seconds) { await Task.Yield(); l.Add(Time.unscaledDeltaTime * 1000f); t += Time.unscaledDeltaTime; }
        return l.ToArray();
    }
    static string Fmt(string n, float[] f)
    {
        var s = f.OrderBy(x => x).ToArray();
        return $"{n}: frames={f.Length} avg={f.Average():F1}ms p95={s[(int)(s.Length * .95f)]:F1} p99={s[(int)(s.Length * .99f)]:F1} max={s.Last():F1} over33ms={f.Count(x => x > 33.3f)} over50ms={f.Count(x => x > 50f)}";
    }
    public static async Task<string> Run()
    {
        var sb = new StringBuilder();
        var agents = Object.FindObjectsByType<CivilianAgent>();
        sb.AppendLine("civilians resident: " + agents.Length);
        await Task.Delay(1500);
        sb.AppendLine(Fmt("steady@spawn", await Sample(5f)));
        var mgr = Object.FindAnyObjectByType<ZoneStreamingManager>();
        var probe = new GameObject("PerfProbe").transform;
        var origTarget = mgr.target;
        var path = new[] { new Vector3(-300, 1, -300), new Vector3(300, 1, 300), new Vector3(300, 1, -300), new Vector3(-300, 1, 300), new Vector3(45, 1, 45) };
        float worst = 0; int bad = 0, total = 0;
        foreach (var p in path)
        {
            probe.position = p; mgr.target = probe;
            var f = await Sample(6f);
            worst = Mathf.Max(worst, f.Max()); bad += f.Count(x => x > 50f); total += f.Length;
            sb.AppendLine(Fmt("streaming to " + p, f));
        }
        mgr.target = origTarget; Object.Destroy(probe.gameObject);
        sb.AppendLine($"streaming total: frames={total} worst={worst:F1}ms over50ms={bad}");
        sb.AppendLine("civilians now: " + Object.FindObjectsByType<CivilianAgent>().Length);
        return sb.ToString();
    }
}
