using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Text;
using System.IO;

public static class WeaponGeometry
{
    public static string Run()
    {
        Directory.CreateDirectory("/home/mrnicholas/.hermes/cache/scratch/weapons");
        var sb=new StringBuilder();
        foreach(var (path,name,euler) in new[]{
            ("Assets/Resources/Weapons/P90.prefab","P90",Vector3.zero),
            ("Assets/Resources/Weapons/M1911.prefab","M1911",new Vector3(0,-90,0))}){
            var go=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            go.transform.position=Vector3.zero; go.transform.rotation=Quaternion.Euler(euler); go.transform.localScale=Vector3.one;
            var all=new System.Collections.Generic.List<Vector3>();
            foreach(var mf in go.GetComponentsInChildren<MeshFilter>(true)){
                var m=mf.sharedMesh; if(m==null)continue;
                sb.AppendLine($"{name} MF {mf.name} meshBounds={m.bounds.size:F4} lossy={mf.transform.lossyScale:F3} worldRenderer={mf.GetComponent<Renderer>().bounds.size:F4}");
                foreach(var v in m.vertices) all.Add(go.transform.worldToLocalMatrix.MultiplyPoint3x4(mf.transform.TransformPoint(v)));
            }
            foreach(var sr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
                var m=sr.sharedMesh; if(m==null)continue;
                sb.AppendLine($"{name} SR {sr.name} meshBounds={m.bounds.size:F4} lossy={sr.transform.lossyScale:F3} worldRenderer={sr.bounds.size:F4}");
                foreach(var v in m.vertices) all.Add(go.transform.worldToLocalMatrix.MultiplyPoint3x4(sr.transform.TransformPoint(v)));
            }
            var min=all.Aggregate(Vector3.positiveInfinity,(a,b)=>Vector3.Min(a,b));
            var max=all.Aggregate(Vector3.negativeInfinity,(a,b)=>Vector3.Max(a,b));
            sb.AppendLine($"{name} verts={all.Count} canonical min={min:F4} max={max:F4} size={max-min:F4}");
            File.WriteAllLines($"/home/mrnicholas/.hermes/cache/scratch/weapons/{name}.csv",all.Select(v=>$"{v.x:F6},{v.y:F6},{v.z:F6}"));
            Object.DestroyImmediate(go);
        }
        return sb.ToString();
    }
}
