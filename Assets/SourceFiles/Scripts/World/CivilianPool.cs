using System.Collections.Generic;
using UnityEngine;

/// Reuses civilian GameObjects across cell streaming so unloading and reloading a cell never destroys and rebuilds
/// skinned characters (the expensive part of a cell swap). Pooled civilians live under a DontDestroyOnLoad root.
public static class CivilianPool
{
    static readonly Dictionary<GameObject, Stack<CivilianAgent>> free = new();
    static Transform root;
    public static int Created { get; private set; }
    public static int Reused { get; private set; }

    static Transform Root
    {
        get
        {
            if (root == null)
            {
                var go = new GameObject("CivilianPool");
                Object.DontDestroyOnLoad(go);
                root = go.transform;
            }
            return root;
        }
    }

    public static CivilianAgent Get(GameObject prefab)
    {
        if (free.TryGetValue(prefab, out var stack))
            while (stack.Count > 0)
            {
                var a = stack.Pop();
                if (a != null) { Reused++; return a; }
            }
        // Spawn inactive so OnEnable only runs once the crowd has configured the civilian.
        var inst = Object.Instantiate(prefab, Root);
        inst.SetActive(false);
        var agent = inst.GetComponent<CivilianAgent>();
        agent.sourcePrefab = prefab;
        agent.Init();
        Created++;
        return agent;
    }

    public static void Release(CivilianAgent a)
    {
        if (a == null) return;
        a.owner = null;
        a.gameObject.SetActive(false);
        a.transform.SetParent(Root, false);
        if (a.sourcePrefab == null) { Object.Destroy(a.gameObject); return; }
        if (!free.TryGetValue(a.sourcePrefab, out var stack)) free[a.sourcePrefab] = stack = new Stack<CivilianAgent>();
        if (!stack.Contains(a)) stack.Push(a);
    }

    /// Destroys idle pooled civilians beyond `maxIdle` so the memory of a past crowd peak is given back.
    public static void Trim(int maxIdle)
    {
        int idle = 0;
        foreach (var st in free.Values) idle += st.Count;
        if (idle <= maxIdle) return;
        foreach (var st in free.Values)
            while (idle > maxIdle && st.Count > 0)
            {
                var a = st.Pop();
                if (a != null) Object.Destroy(a.gameObject);
                idle--;
            }
    }
}
