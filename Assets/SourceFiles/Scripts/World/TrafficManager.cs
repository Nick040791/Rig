using System.Collections.Generic;
using UnityEngine;

/// Keeps a bounded amount of traffic alive around the camera: civilian cars doing laps of the street grid, military patrols
/// and, once the alert is hostile, reinforcements. Everything is pooled, spawned out of sight and recycled when far away, so
/// the whole zone costs a fixed handful of vehicles however big it is.
public class TrafficManager : MonoBehaviour
{
    public CarAgent[] carPrefabs;
    public MilitaryVehicle[] patrolPrefabs;       // light vehicles that patrol all the time
    public MilitaryVehicle[] reinforcementPrefabs; // heavy vehicles that arrive when the alert is hostile
    public int maxCars = 22;
    public int patrolCount = 2;
    public int maxMilitary = 6;
    public float spawnMin = 110f, spawnMax = 220f, despawnDistance = 270f;
    public float reinforceInterval = 10f;

    static TrafficManager instance;
    static readonly Dictionary<GameObject, Stack<VehicleBody>> free = new();
    static Transform root;
    public static int CarsLive { get; private set; }
    public static int MilitaryLive { get; private set; }
    public static int Spawned { get; private set; }
    float tick, nextReinforce;

    void Awake() { instance = this; }
    void OnDestroy() { if (instance == this) instance = null; free.Clear(); }

    static Transform Root
    {
        get
        {
            if (root == null) { var g = new GameObject("TrafficPool"); root = g.transform; }
            return root;
        }
    }

    public static void Release(VehicleBody v)
    {
        if (v == null) return;
        v.gameObject.SetActive(false);
        v.transform.SetParent(Root, false);
        if (v.sourcePrefab == null) { Destroy(v.gameObject); return; }
        if (!free.TryGetValue(v.sourcePrefab, out var st)) free[v.sourcePrefab] = st = new Stack<VehicleBody>();
        if (st.Count >= 8) { Destroy(v.gameObject); return; }
        st.Push(v);
    }

    T Get<T>(T prefab) where T : VehicleBody
    {
        if (free.TryGetValue(prefab.gameObject, out var st))
            while (st.Count > 0) { var v = st.Pop(); if (v != null) return (T)v; }
        var go = Instantiate(prefab.gameObject, Root);
        go.SetActive(false);
        var inst = go.GetComponent<T>();
        inst.sourcePrefab = prefab.gameObject;
        inst.Init();
        return inst;
    }

    void Update()
    {
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = 0.3f;
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 focus = cam.transform.position; focus.y = 0f;

        int cars = 0, mil = 0, patrols = 0;
        bool hostile = ZoneAlert.Hostile;
        var all = VehicleBody.All;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var v = all[i];
            if (v == null) continue;
            bool isMil = v is MilitaryVehicle;
            float d = Vector3.Distance(new Vector3(v.transform.position.x, 0f, v.transform.position.z), focus);
            bool keep = isMil && hostile ? d < despawnDistance * 2.5f : d < despawnDistance;
            if (v.mode == VehicleBody.Mode.Drive && !keep) { Release(v); continue; }
            if (v.mode == VehicleBody.Mode.Wreck) continue;
            if (isMil) { mil++; if (((MilitaryVehicle)v).weapon == MilitaryVehicle.Weapon.MachineGun) patrols++; } else cars++;
        }
        CarsLive = cars; MilitaryLive = mil;

        int budget = 2;
        if (cars < maxCars && carPrefabs != null && carPrefabs.Length > 0)
            for (int k = 0; k < budget && cars < maxCars; k++)
                if (TrySpawn(Get(carPrefabs[Random.Range(0, carPrefabs.Length)]), focus, cam)) cars++;

        if (patrolPrefabs != null && patrolPrefabs.Length > 0 && patrols < patrolCount && mil < maxMilitary)
            if (TrySpawn(Get(patrolPrefabs[Random.Range(0, patrolPrefabs.Length)]), focus, cam)) mil++;

        if (hostile && mil < maxMilitary && Time.time >= nextReinforce && reinforcementPrefabs != null && reinforcementPrefabs.Length > 0)
        {
            if (TrySpawn(Get(reinforcementPrefabs[Random.Range(0, reinforcementPrefabs.Length)]), focus, cam)) { mil++; nextReinforce = Time.time + reinforceInterval; }
        }
    }

    bool TrySpawn(VehicleBody v, Vector3 focus, Camera cam)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var node = new Vector2Int(Random.Range(0, StreetGrid.N), Random.Range(0, StreetGrid.N));
            var h = StreetGrid.Dirs[Random.Range(0, 4)];
            if (!StreetGrid.Valid(node + h)) continue;
            float along = Random.Range(15f, 70f);
            Vector3 pos = StreetGrid.NodePos(node) + StreetGrid.Dir(h) * along;
            float d = Vector3.Distance(pos, focus);
            if (d < spawnMin || d > spawnMax) continue;
            bool clear = true;
            foreach (var o in VehicleBody.All)
                if (o != null && o != v && (o.transform.position - pos).sqrMagnitude < 18f * 18f) { clear = false; break; }
            if (!clear) continue;
            v.transform.SetParent(null, false);
            v.ResetOnRoad(node, h, along);
            Spawned++;
            return true;
        }
        Release(v);
        return false;
    }
}
