using System.Linq; using System.Text; using System.Threading.Tasks; using UnityEngine;
/// Play Mode frame-time probe for Zone 1: steady state at spawn, then a walk across the zone that forces cell streaming swaps.
///   unity command script run --file AgentScripts/Zone1Perf.cs --entry Zone1Perf.Run --timeout 200
public static class Zone1Perf
{
    static async Task<float[]> Sample(float seconds)
    {
        var l = new System.Collections.Generic.List<float>(); float t = 0;
        var ft = new FrameTiming[1]; cpuMs.Clear(); gpuMs.Clear();
        while (t < seconds)
        {
            await Task.Yield(); l.Add(Time.unscaledDeltaTime * 1000f); t += Time.unscaledDeltaTime;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, ft) > 0) { cpuMs.Add((float)ft[0].cpuMainThreadFrameTime); gpuMs.Add((float)ft[0].gpuFrameTime); }
        }
        return l.ToArray();
    }
    static readonly System.Collections.Generic.List<float> cpuMs = new(), gpuMs = new();
    static string Fmt(string n, float[] f)
    {
        var s = f.OrderBy(x => x).ToArray();
        return $"{n}: frames={f.Length} avg={f.Average():F1}ms p95={s[(int)(s.Length * .95f)]:F1} p99={s[(int)(s.Length * .99f)]:F1} max={s.Last():F1} over33ms={f.Count(x => x > 33.3f)} over50ms={f.Count(x => x > 50f)} | cpuMain avg={(cpuMs.Count > 0 ? cpuMs.Average() : 0):F1} max={(cpuMs.Count > 0 ? cpuMs.Max() : 0):F1} gpu avg={(gpuMs.Count > 0 ? gpuMs.Average() : 0):F1} max={(gpuMs.Count > 0 ? gpuMs.Max() : 0):F1}";
    }
    /// Passive: samples whatever is happening now for 8 s without moving anything (safe while someone is playing).
    public static async Task<string> Steady()
    {
        var f = await Sample(8f);
        return Fmt("passive", f) + $" | civilians={CivilianAgent.All.Count} soldiers={SoldierAgent.All.Count} helis={HelicopterAgent.All.Count} cars={VehicleBody.All.Count}";
    }

    public static async Task<string> Run()
    {
        var sb = new StringBuilder();
        var agents = Object.FindObjectsByType<CivilianAgent>();
        sb.AppendLine("civilians resident: " + agents.Length);
        QualitySettings.vSyncCount = 0; Application.targetFrameRate = 0;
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
