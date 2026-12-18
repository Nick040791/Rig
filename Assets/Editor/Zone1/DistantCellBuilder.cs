using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// Distant-cell stripping workflow: copies each Cell_X_Y_Near scene and strips it to MeshFilter + MeshRenderer only
/// (shadows off, no probes, no motion vectors). Props, cores, colliders, rigidbodies and every gameplay component
/// are removed; meshes and materials stay shared with the Near variant so there is no extra memory.
public static class DistantCellBuilder
{
    public class Result { public int renderers, removedComponents, removedObjects; public bool ok; public string error; }

    static bool Allowed(Component c) => c is Transform || c is MeshFilter || c is MeshRenderer;

    public static Result Build(int cx, int cy)
    {
        var res = new Result();
        string near = Zone1MapBuilder.NearPath(cx, cy), dist = Zone1MapBuilder.DistantPath(cx, cy);
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(near) == null) { res.error = "missing " + near; return res; }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(dist) != null) AssetDatabase.DeleteAsset(dist);
        if (!AssetDatabase.CopyAsset(near, dist)) { res.error = "copy failed"; return res; }
        AssetDatabase.Refresh();

        var scene = EditorSceneManager.OpenScene(dist, OpenSceneMode.Single);
        try
        {
            var roots = scene.GetRootGameObjects();
            // 1. unpack prefab instances so components can be removed
            foreach (var r in roots)
                foreach (var t in r.GetComponentsInChildren<Transform>(true).ToArray())
                    if (t != null && PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
                        PrefabUtility.UnpackPrefabInstance(t.gameObject, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            // 2. drop breakable props and window rows
            foreach (var r in roots)
                foreach (var t in r.GetComponentsInChildren<Transform>(true).ToArray())
                    if (t != null && (t.name == "Props" || t.name == "Windows" || t.name == "Civilians" || t.name == "Core")) { Object.DestroyImmediate(t.gameObject); res.removedObjects++; }

            // 3. strip components
            foreach (var r in roots)
                foreach (var t in r.GetComponentsInChildren<Transform>(true))
                {
                    for (int pass = 0; pass < 3; pass++)
                        foreach (var c in t.GetComponents<Component>())
                            if (c != null && !Allowed(c)) { Object.DestroyImmediate(c); res.removedComponents++; }
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr != null)
                    {
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                        mr.lightProbeUsage = LightProbeUsage.Off;
                        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                        mr.enabled = true;
                        res.renderers++;
                    }
                }

            // 4. remove empty leaves (no renderer, no children) and rename the root
            foreach (var r in roots)
                foreach (var t in r.GetComponentsInChildren<Transform>(true).Reverse().ToArray())
                    if (t != null && t.parent != null && t.childCount == 0 && t.GetComponent<MeshRenderer>() == null) { Object.DestroyImmediate(t.gameObject); res.removedObjects++; }
            roots[0].name = Zone1Grid.CellName(cx, cy) + "_Distant";
            res.ok = EditorSceneManager.SaveScene(scene, dist);
        }
        catch (System.Exception e) { res.error = e.ToString(); }
        return res;
    }

    [MenuItem("Tools/Nicholas/Zone 1/4 Build Distant Cells (strip)")]
    public static string BuildAll()
    {
        string beginErr = Zone1Scenes.Begin();
        if (beginErr != null) return beginErr;
        try { return BuildAllInner(); } finally { Zone1Scenes.End(); }
    }

    static string BuildAllInner()
    {
        var sb = new System.Text.StringBuilder();
        for (int cy = 0; cy < 3; cy++)
            for (int cx = 0; cx < 3; cx++)
            {
                var r = Build(cx, cy);
                sb.AppendLine($"{Zone1Grid.CellName(cx, cy)}_Distant ok={r.ok} renderers={r.renderers} removedComponents={r.removedComponents} removedObjects={r.removedObjects} {r.error}");
            }
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        Debug.Log("[Zone1] Distant cells\n" + sb);
        return sb.ToString();
    }
}
