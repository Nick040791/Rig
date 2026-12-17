using System;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class InspectLowPolyPack
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var paths = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Low Poly Weapons VOL.1/Prefabs" })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p);
        foreach (var path in paths)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            var points = go.GetComponentsInChildren<MeshFilter>(true)
                .Where(mf => mf.sharedMesh != null)
                .SelectMany(mf => mf.sharedMesh.vertices.Select(v => mf.transform.TransformPoint(v))).ToArray();
            var min = points.Aggregate(Vector3.positiveInfinity, Vector3.Min);
            var max = points.Aggregate(Vector3.negativeInfinity, Vector3.Max);
            sb.AppendLine($"=== {go.name} | min {min:F4} max {max:F4} size {(max-min):F4}");
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t == go.transform) continue;
                var mf = t.GetComponent<MeshFilter>();
                sb.AppendLine($"{GetPath(go.transform,t)} pos={t.localPosition:F4} rot={t.localEulerAngles:F1} scale={t.localScale:F3}" +
                    (mf != null && mf.sharedMesh != null ? $" meshCenter={mf.sharedMesh.bounds.center:F4} meshSize={mf.sharedMesh.bounds.size:F4}" : ""));
            }
            UnityEngine.Object.DestroyImmediate(go);
        }
        return sb.ToString();
    }

    static string GetPath(Transform root, Transform t)
    {
        var path = t.name;
        while (t.parent != null && t.parent != root) { t = t.parent; path = t.name + "/" + path; }
        return path;
    }
}
