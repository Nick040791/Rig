using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

/// Streams Zone 1's 3x3 cell grid with Addressables. Every cell is always resident in exactly one variant:
///   Near    (Cell_X_Y_Near)    full colliders, props, breakable shells
///   Distant (Cell_X_Y_Distant) MeshFilter + MeshRenderer only, shadows off (keeps skyline visible for glides)
/// A cell becomes Near when the target is within layout.nearRadius of its footprint (hysteresis on the way back).
/// The incoming variant is loaded before the outgoing one is unloaded, so the skyline never has a hole.
/// MapData (zone-wide ground and streets) is loaded once and stays resident.
public class ZoneStreamingManager : MonoBehaviour
{
    public Zone1Layout layout;
    public Transform target;
    [Tooltip("Used as the streaming target until the initial cells are loaded.")]
    public Transform spawnPoint;
    [Tooltip("Inactive in the scene; activated once the initial cells are resident so the player never spawns over an empty world.")]
    public GameObject deferredPlayer;
    public float evaluateInterval = 0.2f;
    [Tooltip("Once the first wave is resident, at most this many cells swap at the same time (each swap activates ~1,000 objects; doing them one by one keeps frames smooth).")]
    [Min(1)] public int maxConcurrentSwaps = 1;

    public enum CellState { None, Distant, Near }

    class Cell
    {
        public int cx, cy;
        public CellState current = CellState.None;
        public CellState desired = CellState.Distant;
        public bool busy;
        public AsyncOperationHandle<SceneInstance> nearHandle, distantHandle;
        public bool nearLoaded, distantLoaded;
        public float dist;
    }

    readonly List<Cell> cells = new List<Cell>();
    AsyncOperationHandle<SceneInstance> mapHandle;
    bool mapLoaded;
    float nextEval;

    public bool Ready { get; private set; }
    public int NearCount { get { int n = 0; foreach (var c in cells) if (c.current == CellState.Near) n++; return n; } }
    public int DistantCount { get { int n = 0; foreach (var c in cells) if (c.current == CellState.Distant) n++; return n; } }
    public bool AnyBusy { get { foreach (var c in cells) if (c.busy) return true; return false; } }
    public CellState GetState(int cx, int cy) { foreach (var c in cells) if (c.cx == cx && c.cy == cy) return c.current; return CellState.None; }

    void Awake()
    {
        // Integrate loaded scenes in small slices instead of one long frame.
        Application.backgroundLoadingPriority = ThreadPriority.Low;
        for (int cy = 0; cy < Zone1Grid.CellsPerSide; cy++)
            for (int cx = 0; cx < Zone1Grid.CellsPerSide; cx++)
                cells.Add(new Cell { cx = cx, cy = cy });
    }

    IEnumerator Start()
    {
        mapHandle = Addressables.LoadSceneAsync(Zone1Grid.MapDataAddress, LoadSceneMode.Additive);
        yield return mapHandle;
        mapLoaded = mapHandle.Status == AsyncOperationStatus.Succeeded;
        if (!mapLoaded) Debug.LogError("[Zone1] MapData failed to load: " + mapHandle.OperationException);

        if (target == null && spawnPoint != null) target = spawnPoint;
        Evaluate();
        // Wait for the initial wave so the player never spawns into an empty world.
        while (AnyBusy || cells.Exists(c => c.current == CellState.None)) { Evaluate(); yield return null; }
        if (deferredPlayer != null)
        {
            deferredPlayer.SetActive(true);
            var combatant = deferredPlayer.GetComponent<Combatant>();
            target = combatant != null ? combatant.transform : deferredPlayer.transform;
        }
        Ready = true;
        BloodSplatter.Prewarm();     // build the blood pools now so the first hit does not hitch
    }

    void ResolveTarget()
    {
        if (target != null && (spawnPoint == null || target != spawnPoint)) return;
        if (!Ready && deferredPlayer != null) return;
        foreach (var c in FindObjectsByType<Combatant>())
            if (c != null && c.isPlayer) { target = c.transform; return; }
        if (Camera.main != null) target = Camera.main.transform;
    }

    void Update()
    {
        if (Time.unscaledTime < nextEval) return;
        nextEval = Time.unscaledTime + evaluateInterval;
        if (Ready) ResolveTarget();
        Evaluate();
    }

    readonly List<Cell> pending = new List<Cell>();

    void Evaluate()
    {
        if (layout == null) return;
        Vector3 p = target != null ? target.position : Vector3.zero;
        int active = 0;
        pending.Clear();
        foreach (var c in cells)
        {
            float d = Zone1Grid.DistanceToCell(p, c.cx, c.cy);
            float limit = c.current == CellState.Near ? layout.nearRadius + layout.nearHysteresis : layout.nearRadius;
            c.dist = d;
            c.desired = d <= limit ? CellState.Near : CellState.Distant;
            if (c.busy) active++;
            else if (c.current != c.desired) pending.Add(c);
        }
        if (Ready)
        {
            // Nearest cell that must become Near goes first; cells going back to Distant are the least urgent.
            pending.Sort((a, b) =>
            {
                int pa = a.desired == CellState.Near ? 0 : 1, pb = b.desired == CellState.Near ? 0 : 1;
                return pa != pb ? pa.CompareTo(pb) : a.dist.CompareTo(b.dist);
            });
        }
        foreach (var c in pending)
        {
            if (Ready && active >= maxConcurrentSwaps) break;
            StartCoroutine(Transition(c, c.desired));
            active++;
        }
    }

    IEnumerator Transition(Cell c, CellState to)
    {
        c.busy = true;
        if (to == CellState.Near)
        {
            c.nearHandle = Addressables.LoadSceneAsync(Zone1Grid.NearAddress(c.cx, c.cy), LoadSceneMode.Additive);
            yield return c.nearHandle;
            c.nearLoaded = c.nearHandle.Status == AsyncOperationStatus.Succeeded;
            if (c.distantLoaded)
            {
                var u = Addressables.UnloadSceneAsync(c.distantHandle);
                yield return u;
                c.distantLoaded = false;
            }
        }
        else
        {
            c.distantHandle = Addressables.LoadSceneAsync(Zone1Grid.DistantAddress(c.cx, c.cy), LoadSceneMode.Additive);
            yield return c.distantHandle;
            c.distantLoaded = c.distantHandle.Status == AsyncOperationStatus.Succeeded;
            if (c.nearLoaded)
            {
                var u = Addressables.UnloadSceneAsync(c.nearHandle);
                yield return u;
                c.nearLoaded = false;
            }
        }
        c.current = to;
        c.busy = false;
    }

    void OnDestroy()
    {
        // Scenes unload with the owning scene; handles are released by Addressables on scene teardown.
    }
}
