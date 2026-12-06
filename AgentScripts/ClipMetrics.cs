using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Linq;
using System.Text;

public static class ClipMetrics
{
    const string R="Assets/Kevin Iglesias/Human Animations/";
    public static string Run()
    {
        var temp=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive); SceneManager.SetActiveScene(temp);
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(R+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierGunM.prefab");
        var sb=new StringBuilder();
        var clips=new[]{
         "Animations/Male/Combat/Gun/HumanM@Gun_Aim01.fbx",
         "Animations/Male/Combat/Gun/HumanM@Gun_Aim02.fbx",
         "Animations/Male/Combat/Gun/HumanM@Gun_Aim01_Shoot01.fbx",
         "Animations/Male/Combat/Gun/HumanM@Gun_Aim02_Shoot01.fbx",
         "Animations/Male/Combat/Gun/HumanM@Gun_Reload01.fbx",
         "Animations/Male/Combat/Gun/HumanM@Gun_Reload02.fbx",
         "Animations/Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx",
         "Animations/Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01_Shoot01.fbx",
         "Animations/Male/Combat/AssaultRifle/HumanM@AssaultRifle_Reload01.fbx",
         "Animations/Masked Poses/HumanM@WeaponHold_AssaultRifle01.fbx",
         "Animations/Male/Idles/HumanM@MilitaryIdle01.fbx",
         "Animations/Male/Idles/HumanM@Idle01.fbx",
         "Animations/Male/Movement/Walk/HumanM@Walk01_Forward.fbx",
         "Animations/Male/Movement/Run/HumanM@Run01_Forward.fbx",
        };
        foreach(var cp in clips){
            var clip=AssetDatabase.LoadAllAssetsAtPath(R+cp).OfType<AnimationClip>().FirstOrDefault(c=>!c.name.StartsWith("__preview__"));
            if(clip==null){sb.AppendLine("MISSING "+cp);continue;}
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var a=go.GetComponentInChildren<Animator>(); clip.SampleAnimation(a.gameObject,Mathf.Min(0.6f,clip.length*0.5f));
            var head=a.GetBoneTransform(HumanBodyBones.Head); var rh=a.GetBoneTransform(HumanBodyBones.RightHand); var lh=a.GetBoneTransform(HumanBodyBones.LeftHand);
            var re=a.GetBoneTransform(HumanBodyBones.RightLowerArm); var le=a.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Vector3 P(Transform t)=>go.transform.InverseTransformPoint(t.position);
            var gun=go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="HumanM_GunR");
            var rifle=go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="HumanM_AssaultRifle");
            sb.AppendLine($"{cp.Replace("Animations/Male/","").Replace("Animations/Masked Poses/","")} len={clip.length:F2} head={P(head):F2} RE={P(re):F2} RH={P(rh):F2} LE={P(le):F2} LH={P(lh):F2} gun={P(gun):F2} rifle={P(rifle):F2}");
            Object.DestroyImmediate(go);
        }
        EditorSceneManager.CloseScene(temp,true);
        return sb.ToString();
    }
}
