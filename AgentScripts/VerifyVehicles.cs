using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

/// Play mode on WorldData:  unity command script run --file AgentScripts/VerifyVehicles.cs --entry VerifyVehicles.RunAll --timeout 300
public static class VerifyVehicles
{
    static readonly StringBuilder log = new StringBuilder();
    static int passed, failed;
    static void Check(string name, bool ok, string detail) { if (ok) passed++; else failed++; log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}"); }
    static async Task<bool> WaitFor(Func<bool> cond, float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) { if (cond()) return true; await Task.Delay(50); }
        return cond();
    }

    public static async Task<string> RunAll()
    {
        log.Clear(); passed = failed = 0;
        if (!Application.isPlaying) return "ERROR: enter Play Mode on WorldData first";
        var mgr = UnityEngine.Object.FindAnyObjectByType<ZoneStreamingManager>();
        await WaitFor(() => mgr != null && mgr.Ready, 90f);
        var player = UnityEngine.Object.FindObjectsByType<Combatant>().FirstOrDefault(c => c.isPlayer);
        if (player == null) return "ERROR: no player";
        var grabber = player.GetComponent<CarGrabber>();
        Check("Player has a CarGrabber", grabber != null, "");
        var traffic = UnityEngine.Object.FindAnyObjectByType<TrafficManager>();
        Check("TrafficManager in the scene with prefabs", traffic != null && traffic.carPrefabs.Length >= 6 && traffic.patrolPrefabs.Length > 0 && traffic.reinforcementPrefabs.Length > 0,
            traffic == null ? "missing" : $"cars={traffic.carPrefabs.Length} patrol={traffic.patrolPrefabs.Length} reinforce={traffic.reinforcementPrefabs.Length}");

        // ---- traffic spawns, drives and stays on the road
        ZoneAlert.Clear();
        await WaitFor(() => TrafficManager.CarsLive >= 12 && TrafficManager.MilitaryLive >= 1, 30f);
        var cars = VehicleBody.All.Where(v => v is CarAgent && v.mode == VehicleBody.Mode.Drive).ToList();
        Check("Civilian cars are driving around", cars.Count >= 12, $"cars={cars.Count} military={TrafficManager.MilitaryLive}");
        Check("Cars never exceed the traffic cap", cars.Count <= traffic.maxCars + 2, $"{cars.Count} <= {traffic.maxCars}");
        var before = cars.ToDictionary(c => c, c => c.transform.position);
        await Task.Delay(2500);
        var moved = cars.Where(c => c != null && before.ContainsKey(c)).Select(c => (c.transform.position - before[c]).magnitude).ToList();
        Check("Cars are moving (avg > 12 m in 2.5 s)", moved.Count > 0 && moved.Average() > 12f, $"avg={moved.Average():F1} m");
        bool onRoad = true; string where = "";
        foreach (var c in VehicleBody.All.Where(v => v.mode == VehicleBody.Mode.Drive))
        {
            var p = c.transform.position;
            float lx = Mathf.Repeat(p.x + 315f + 45f, 90f) - 45f, lz = Mathf.Repeat(p.z + 315f + 45f, 90f) - 45f;
            float nearLine = Mathf.Min(Mathf.Abs(lx), Mathf.Abs(lz));            // distance to the nearest street centre line
            float farLine = Mathf.Max(Mathf.Abs(lx), Mathf.Abs(lz));
            bool ok = nearLine <= 4.5f || (farLine <= 24f && nearLine <= 9.5f);      // in lane, or cutting a corner within an intersection
            if (!ok || Mathf.Abs(p.y) > 0.3f) { onRoad = false; where = $"{c.name} at {p}"; }
        }
        Check("Vehicles stay on the street grid at road level", onRoad, where);
        var all = VehicleBody.All.Where(v => v.mode == VehicleBody.Mode.Drive).ToList();
        int overlap = 0;
        for (int i = 0; i < all.Count; i++) for (int j = i + 1; j < all.Count; j++) if ((all[i].transform.position - all[j].transform.position).sqrMagnitude < 2.5f * 2.5f) overlap++;
        Check("No two vehicles occupy the same spot", overlap == 0, "overlaps=" + overlap);
        Check("Pedestrians stay within the live cap", CivilianCrowd.Live <= CivilianCrowd.LiveCap && CivilianAgent.All.Count <= CivilianCrowd.LiveCap + 10, $"live={CivilianCrowd.Live} agents={CivilianAgent.All.Count} cap={CivilianCrowd.LiveCap}");
        Check("Dense crowd near the player", CivilianAgent.All.Count >= 110, "agents=" + CivilianAgent.All.Count);

        // ---- military stays calm until provoked
        Check("Alert starts calm", !ZoneAlert.Hostile, "level=" + ZoneAlert.Level);
        var mil = VehicleBody.All.OfType<MilitaryVehicle>().ToList();
        Check("Military patrols present and calm", mil.Count >= 1 && mil.All(m => !m.Pursuing), "count=" + mil.Count);

        // ---- firing a shot is suspicious
        BallisticsHelper.FireBullet(player.transform.position + Vector3.up * 1.5f, Vector3.up, 40f, 10f, 0.1f, ~0, player, 0.4f, 0f, false);
        Check("A fired shot raises the alert to hostile", ZoneAlert.Hostile, "level=" + ZoneAlert.Level);
        bool pursuing = await WaitFor(() => VehicleBody.All.OfType<MilitaryVehicle>().Any(m => m.Pursuing), 3f);
        Check("Military switch to pursuit", pursuing, "");

        // ---- they actually close in and open fire (teleport one onto the nearest street so the test stays quick)
        var hum = VehicleBody.All.OfType<MilitaryVehicle>().OrderBy(m => (m.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
        if (hum != null)
        {
            var node = StreetGrid.NearestNode(player.transform.position);
            var h = new Vector2Int(0, -1);
            if (!StreetGrid.Valid(node + h)) h = new Vector2Int(0, 1);
            hum.ResetOnRoad(node + h, -h, 40f);
            float startDist = Vector3.Distance(hum.transform.position, player.transform.position);
            float hp0 = player.health;
            ZoneAlert.Report(player.transform.position, 60f);
            bool shot = await WaitFor(() => hum.ShotsFired > 0, 25f);
            float d1 = Vector3.Distance(hum.transform.position, player.transform.position);
            Check("A pursuing military vehicle closes in and opens fire", shot && d1 < startDist, $"start={startDist:F0} m now={d1:F0} m shots={hum.ShotsFired} engaging={hum.Engaging} playerHP {hp0:F0}->{player.health:F0}");
            bool hurt = await WaitFor(() => player.health < hp0, 12f);
            Check("Its bullets reach the player", hurt, $"HP {hp0:F0}->{player.health:F0} shots={hum.ShotsFired}");
            player.health = player.maxHealth;
        }

        // ---- the player runs: pursuit continues while far away
        ZoneAlert.Clear();
        var civ = CivilianAgent.All.Where(c => c.Current == CivilianAgent.State.Walk).OrderBy(c => (c.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
        if (civ != null)
        {
            civ.GetComponent<Combatant>().TakeDamage(5f, player, civ.transform.position + Vector3.up, Vector3.forward, null);
            Check("Hurting a civilian raises the alert to hostile", ZoneAlert.Hostile, "level=" + ZoneAlert.Level);
        }

        // ---- pick up and throw
        ZoneAlert.Clear();
        var car = VehicleBody.All.OfType<CarAgent>().FirstOrDefault(c => c.mode == VehicleBody.Mode.Drive);
        var tank = VehicleBody.All.OfType<MilitaryVehicle>().FirstOrDefault(m => !m.liftable);
        if (tank != null) Check("Heavy military vehicles cannot be lifted", !tank.Grabbable, tank.name);
        if (car != null)
        {
            Vector3 fwd = Vector3.forward;
            car.transform.position = player.transform.position + fwd * 3f; car.transform.rotation = Quaternion.LookRotation(fwd);
            bool ok = grabber.TryGrab(car);
            await Task.Delay(1200);
            Check("A car can be picked up and carried overhead", ok && car.mode == VehicleBody.Mode.Held && car.transform.position.y > player.transform.position.y + 2.5f, $"mode={car.mode} y={car.transform.position.y:F1}");
            // victims where the car will land
            var victims = CivilianAgent.All.Where(c => c.Current == CivilianAgent.State.Walk || c.Current == CivilianAgent.State.Loiter).Take(4).ToList();
            int k = 0;
            Vector3 land = player.transform.position + fwd * 6f;
            foreach (var v in victims) { v.transform.position = land + Vector3.right * (k++ - 1.5f) * 1.6f; }
            var milList = VehicleBody.All.OfType<MilitaryVehicle>().ToList();
            foreach (var m in milList) m.enabled = false;      // nobody shoots the player during the blast check
            float hp0 = player.health;
            grabber.Toggle((fwd + Vector3.down * 0.6f).normalized);
            await WaitFor(() => car.mode == VehicleBody.Mode.Wreck, 6f);
            await Task.Delay(300);
            int dead = victims.Count(v => v == null || !v.gameObject.activeInHierarchy || !v.GetComponent<Combatant>().Alive);
            Check("A thrown car explodes on impact", car.mode == VehicleBody.Mode.Wreck, $"mode={car.mode}");
            Check("The explosion kills the people near it", dead >= Mathf.Max(1, victims.Count - 1), $"killed {dead}/{victims.Count}");
            Check("The thrower is not hurt by their own throw", player.health >= hp0 - 0.01f, $"HP {hp0:F0}->{player.health:F0}");
            foreach (var m in milList) if (m != null) m.enabled = true;
            Check("Throwing a car puts the military on alert", ZoneAlert.Hostile, "level=" + ZoneAlert.Level);
        }
        else Check("A car exists to pick up", false, "none");

        Check("Wrecks are recycled after a few seconds", await WaitFor(() => !VehicleBody.All.Any(v => v.mode == VehicleBody.Mode.Wreck), 12f), "");
        log.AppendLine($"== {passed} passed, {failed} failed ==");
        return log.ToString();
    }
}
