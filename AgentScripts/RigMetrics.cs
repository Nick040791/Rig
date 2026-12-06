using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Linq;
using System.Text;

public static class RigMetrics
{
    const string Root = "Assets/Kevin Iglesias/Human Animations/";
    public static string Run()
    {
        var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(temp);
        var sb = new StringBuilder();
        var rg = Make(Root+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierGunM.prefab", Root+"Animations/Male/Combat/Gun/HumanM@Gun_Aim01.fbx", new Vector3(0,0,0));
        var rr = Make(Root+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierAssaultRifleM.prefab", Root+"Animations/Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx", new Vector3(2,0,0));
        var nick = Make("Assets/Resources/NicholasTacticalPlayer.prefab", Root+"Animations/Male/Combat/Gun/HumanM@Gun_Aim01.fbx", new Vector3(4,0,0));
        Report(sb, "REF_GUN", rg, "HumanM_GunR");
        Report(sb, "REF_RIFLE", rr, "HumanM_AssaultRifle");
        Report(sb, "NICHOLAS", nick, null);
        EditorSceneManager.CloseScene(temp, true);
        return sb.ToString();
    }

    static GameObject Make(string prefabPath, string clipPath, Vector3 pos)
    {
        var go=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
        go.transform.position=pos;
        var clip=AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>().FirstOrDefault(c=>!c.name.StartsWith("__preview__"));
        var anim=go.GetComponentInChildren<Animator>(true); clip.SampleAnimation(anim != null ? anim.gameObject : go,0.6f);
        return go;
    }

    static void Report(StringBuilder sb, string label, GameObject go, string gunName)
    {
        var a=go.GetComponentInChildren<Animator>(true);
        sb.AppendLine("=== "+label+" root="+go.name+" anim="+(a?a.name:"none")+" avatar="+(a&&a.avatar?a.avatar.name:"none"));
        if(a==null)return;
        var rh=a.GetBoneTransform(HumanBodyBones.RightHand); var lh=a.GetBoneTransform(HumanBodyBones.LeftHand);
        var ru=a.GetBoneTransform(HumanBodyBones.RightUpperArm); var rl=a.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var lu=a.GetBoneTransform(HumanBodyBones.LeftUpperArm); var ll=a.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var head=a.GetBoneTransform(HumanBodyBones.Head);
        Vector3 P(Transform t)=>go.transform.InverseTransformPoint(t.position);
        sb.AppendLine(" head="+P(head)+" rightShoulder="+P(ru)+" rightElbow="+P(rl)+" rightHand="+P(rh));
        sb.AppendLine(" leftShoulder="+P(lu)+" leftElbow="+P(ll)+" leftHand="+P(lh));
        if(rh!=null){
            foreach(var n in new[]{HumanBodyBones.RightIndexProximal,HumanBodyBones.RightMiddleProximal,HumanBodyBones.RightRingProximal,HumanBodyBones.RightLittleProximal,HumanBodyBones.RightThumbProximal}){
                var t=a.GetBoneTransform(n); if(t!=null)sb.AppendLine(" "+n+" inHand="+rh.InverseTransformPoint(t.position).ToString("F4"));
            }
            sb.AppendLine(" hand axes +X="+rh.TransformDirection(Vector3.right)+" +Y="+rh.TransformDirection(Vector3.up)+" +Z="+rh.TransformDirection(Vector3.forward));
        }
        if(gunName!=null){
            var gun=go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name==gunName);
            if(gun!=null){
                sb.AppendLine(" gun name="+gun.name+" parent="+gun.parent.name+" pos="+P(gun)+" localP="+gun.localPosition.ToString("F4")+" localR="+gun.localRotation.eulerAngles.ToString("F2"));
                sb.AppendLine(" gun in hand pos="+rh.InverseTransformPoint(gun.position).ToString("F4")+" rot="+(Quaternion.Inverse(rh.rotation)*gun.rotation).eulerAngles.ToString("F2"));
                var rends=gun.GetComponentsInChildren<Renderer>(true); var b=rends[0].bounds; foreach(var r in rends.Skip(1))b.Encapsulate(r.bounds);
                sb.AppendLine(" gun world bounds center="+go.transform.InverseTransformPoint(b.center)+" size="+b.size.ToString("F4")+" forward="+gun.forward+" up="+gun.up);
            }
        }
    }
}
