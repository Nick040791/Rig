using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Text;
public static class WeaponBounds
{
 public static string Run(){
  var sb=new StringBuilder();
  foreach(var(path,name,euler) in new[]{("Assets/Resources/Weapons/P90.prefab","P90",Vector3.zero),("Assets/Resources/Weapons/M1911.prefab","M1911",new Vector3(0,-90,0))}){
   var go=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
   go.transform.position=Vector3.zero;go.transform.rotation=Quaternion.Euler(euler);go.transform.localScale=Vector3.one;
   sb.AppendLine("=== "+name+" root lossy="+go.transform.lossyScale);
   foreach(var r in go.GetComponentsInChildren<Renderer>(true)){
    var c=go.transform.worldToLocalMatrix.MultiplyPoint3x4(r.bounds.center);
    var size=go.transform.worldToLocalMatrix.MultiplyVector(r.bounds.size);
    sb.AppendLine($" {r.name} type={r.GetType().Name} boundsCenterLocal={c:F4} sizeLocal={size:F4} worldSize={r.bounds.size:F4}");
    if(r is SkinnedMeshRenderer sr){var b=new Mesh();sr.BakeMesh(b,false);sb.AppendLine($"  baked bounds center={b.bounds.center:F4} size={b.bounds.size:F4} verts={b.vertexCount}");Object.DestroyImmediate(b);}
   }
   Object.DestroyImmediate(go);
  }
  return sb.ToString();
 }
}
