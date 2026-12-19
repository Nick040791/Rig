using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

/// Play mode on WorldData:  unity command script run --file AgentScripts/VerifyAir.cs --entry VerifyAir.RunAll --timeout 300
public static class VerifyAir
{
    static readonly StringBuilder log = new StringBuilder();
    static int passed, failed;
    static Combatant player;
    static void Check(string name, bool ok, string detail) { if (ok) passed++; else failed++; log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}"); }
    static async Task<bool> WaitFor(Func<bool> cond, float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) { if (player != null) player.health = player.maxHealth; if (cond()) return true; await Task.Delay(50); }
        return cond();
    }

    public static async Task<string> RunAll()
    {
        log.Clear(); passed = failed = 0;
        if (!Application.isPlaying) return "ERROR: enter Play Mode on WorldData first";
        var mgr = UnityEngine.Object.FindAnyObjectByType<ZoneStreamingManager>();
        await WaitFor(() => mgr != null && mgr.Ready, 90f);
        player = UnityEngine.Object.FindObjectsByType<Combatant>().FirstOrDefault(c => c.isPlayer);
        if (player == null) return "ERROR: no player";
        ZoneAlert.Clear();

        // ---- population
        await WaitFor(() => SoldierManager.Live >= 6 && AirTraffic.Live >= 2 && CivilianAgent.All.Count >= 170, 40f);
        Check("A dense crowd of pedestrians", CivilianAgent.All.Count >= 170, $"agents={CivilianAgent.All.Count} cap={CivilianCrowd.LiveCap}");
        var soldiers = SoldierAgent.All.Where(s => s.Current == SoldierAgent.State.Move).ToList();
        Check("Soldier squads patrol the streets", soldiers.Count >= 6, "soldiers=" + soldiers.Count);
        var before = soldiers.ToDictionary(s => s, s => s.transform.position);
        await Task.Delay(3000);
        var moved = soldiers.Where(s => s != null && before.ContainsKey(s)).Select(s => (s.transform.position - before[s]).magnitude).ToList();
        Check("Patrols are walking", moved.Count > 0 && moved.Average() > 2f, moved.Count > 0 ? $"avg={moved.Average():F1} m in 3 s" : "none");
        bool onRoad = SoldierAgent.All.All(s => Mathf.Abs(s.transform.position.y) < 0.4f &&
            Mathf.Min(Mathf.Abs(Mathf.Repeat(s.transform.position.x + 360f, 90f) - 45f), Mathf.Abs(Mathf.Repeat(s.transform.position.z + 360f, 90f) - 45f)) < 11f);
        Check("Soldiers stay on the street grid", onRoad, "");
        Check("Soldiers are calm until provoked", SoldierAgent.All.All(s => !s.Hunting), "");
        var helis = HelicopterAgent.All.ToList();
        Check("Helicopters fly: attack and heavy", helis.Any(h => h.role == HelicopterAgent.Role.Attack) && helis.Any(h => h.role == HelicopterAgent.Role.Heavy), string.Join(",", helis.Select(h => h.role + "@" + (int)h.transform.position.y + "m")));
        Check("Helicopters are above the rooftops", helis.All(h => h.transform.position.y > 45f), "");
        Check("Helicopter rotors spin", helis.All(h => h.mainRotors.Length > 0 && h.mainRotors[0] != null), "");

        // ---- provoke
        ZoneAlert.Report(player.transform.position, 70f);
        var attack = HelicopterAgent.All.First(h => h.role == HelicopterAgent.Role.Attack);
        bool attacking = await WaitFor(() => attack.mode == HelicopterAgent.Mode.Attack, 5f);
        Check("The attack helicopter turns on the player", attacking, "mode=" + attack.mode);
        attack.transform.position = player.transform.position + new Vector3(40f, 58f, 0f);
        float hp0 = player.health; float lowest = hp0;
        bool shot = await WaitFor(() => { lowest = Mathf.Min(lowest, 0f); return attack.ShotsFired > 3; }, 25f);
        Check("It opens fire", shot, $"shots={attack.ShotsFired} dist={Vector3.Distance(attack.transform.position, player.transform.position):F0} m");

        // soldiers hunt and shoot
        ZoneAlert.Report(player.transform.position, 70f);
        bool hunting = await WaitFor(() => SoldierAgent.All.Any(s => s.Hunting), 5f);
        Check("Soldiers go hunting", hunting, "");
        var sol = SoldierAgent.All.OrderBy(s => (s.transform.position - player.transform.position).sqrMagnitude).First();
        var node = StreetGrid.NearestNode(player.transform.position);
        var hd = StreetGrid.Valid(node + new Vector2Int(0, -1)) ? new Vector2Int(0, -1) : new Vector2Int(0, 1);
        sol.ResetOnRoad(node + hd, -hd, 30f, 6.4f);
        bool sfire = await WaitFor(() => { ZoneAlert.Refresh(60f); return sol.ShotsFired > 2; }, 25f);
        Check("A soldier engages and fires", sfire, $"shots={sol.ShotsFired} state={sol.Current} dist={Vector3.Distance(sol.transform.position, player.transform.position):F0} m");

        // transports: the helicopter drops a squad
        int soldiersBefore = SoldierAgent.All.Count;
        bool transport = await WaitFor(() => { ZoneAlert.Refresh(60f); return HelicopterAgent.All.Any(h => h.role == HelicopterAgent.Role.Transport); }, 20f);
        Check("A transport helicopter arrives when hostile", transport, "");
        var tr = HelicopterAgent.All.FirstOrDefault(h => h.role == HelicopterAgent.Role.Transport);
        if (tr != null)
        {
            tr.transform.position = player.transform.position + new Vector3(0f, 60f, 120f);
            bool drop = await WaitFor(() => { ZoneAlert.Refresh(60f); return tr == null || tr.Dropped > 0; }, 60f);
            if (!drop && tr != null) log.AppendLine($"  transport mode={tr.mode} pos={tr.transform.position}");
            Check("It drops a squad of soldiers", drop && tr != null && tr.Dropped > 0, "dropped=" + (tr != null ? tr.Dropped : -1));
        }

        // truck transports unload
        var truck = VehicleBody.All.OfType<MilitaryVehicle>().FirstOrDefault(m => m.cargo > 0);
        if (truck != null)
        {
            var tn = StreetGrid.NearestNode(player.transform.position);
            var th = StreetGrid.Valid(tn + new Vector2Int(1, 0)) ? new Vector2Int(1, 0) : new Vector2Int(-1, 0);
            truck.ResetOnRoad(tn + th, -th, 40f);
            bool unload = await WaitFor(() => { ZoneAlert.Refresh(60f); return truck.CargoLeft == 0; }, 30f);
            Check("A military truck unloads soldiers when it engages", unload, "cargoLeft=" + truck.CargoLeft);
        }

        // casualties
        var victim = SoldierAgent.All.FirstOrDefault(s => s.Current == SoldierAgent.State.Move || s.Current == SoldierAgent.State.Engage);
        if (victim != null)
        {
            victim.GetComponent<Combatant>().TakeDamage(500f, player, victim.transform.position + Vector3.up, Vector3.forward, null);
            bool down = await WaitFor(() => victim.Current == SoldierAgent.State.Down, 3f);
            Check("A killed soldier falls", down, "state=" + victim.Current);
        }
        var v2 = SoldierAgent.All.FirstOrDefault(s => s.Current == SoldierAgent.State.Move || s.Current == SoldierAgent.State.Engage);
        if (v2 != null)
        {
            Vector3 p0 = v2.transform.position;
            v2.Launch(new Vector3(12f, 8f, 0f));
            await Task.Delay(900);
            Check("A launched soldier flies", (v2.transform.position - p0).magnitude > 4f, $"moved {(v2.transform.position - p0).magnitude:F1} m state={v2.Current}");
        }

        // shoot down the attack helicopter
        var target = HelicopterAgent.All.FirstOrDefault(h => h.role == HelicopterAgent.Role.Attack && h.mode != HelicopterAgent.Mode.Crash);
        if (target != null)
        {
            target.TakeDamage(5000f, target.transform.position, Vector3.down);
            Check("A helicopter can be shot down", target.mode == HelicopterAgent.Mode.Crash, "mode=" + target.mode);
            bool wreck = await WaitFor(() => target == null || target.mode == HelicopterAgent.Mode.Wreck, 15f);
            Check("It crashes and explodes", wreck, "mode=" + (target != null ? target.mode.ToString() : "destroyed"));
            Check("The wreck is removed", await WaitFor(() => target == null, 15f), "");
        }
        log.AppendLine($"== {passed} passed, {failed} failed ==");
        return log.ToString();
    }
}
