using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Linq;
using System.Text;

public static class SampleTest
{
    const string Root="Assets/Kevin Iglesias/Human Animations/";
    public static string Run()
    {
        var temp=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive); SceneManager.SetActiveScene(temp);
        var clip=AssetDatabase.LoadAllAssetsAtPath(Root+"Animations/Male/Combat/Gun/HumanM@Gun_Aim01.fbx").OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview__"));
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierGunM.prefab");
        var sb=new StringBuilder(); sb.AppendLine("clip="+clip.name+" len="+clip.length+" empty="+clip.empty+" curves="+AnimationUtility.GetCurveBindings(clip).Length);
        for(int mode=0;mode<3;mode++){
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab); go.transform.position=new Vector3(mode*2,0,0);
            var a=go.GetComponentInChildren<Animator>();
            if(mode==0){ clip.SampleAnimation(go,0.6f); }
            if(mode==1){ AnimationMode.StartAnimationMode(); AnimationMode.BeginSampling(); AnimationMode.SampleAnimationClip(go,clip,0.6f); AnimationMode.EndSampling(); AnimationMode.StopAnimationMode(); }
            if(mode==2){
                var cp="Assets/Animations/SampleTest.controller";
                var c=AssetDatabase.LoadAssetAtPath<AnimatorController>(cp); if(c==null)c=AnimatorController.CreateAnimatorControllerAtPath(cp);
                c.layers=new AnimatorControllerLayer[0]; c.AddLayer("Base"); var sm=c.layers[0].stateMachine; var st=sm.AddState("test"); st.motion=clip; sm.defaultState=st;
                a.runtimeAnimatorController=c; a.Play("test",0,0.25f); a.Update(0.6f);
            }
            var rh=a.GetBoneTransform(HumanBodyBones.RightHand); var lh=a.GetBoneTransform(HumanBodyBones.LeftHand);
            sb.AppendLine("mode="+mode+" right="+(rh?go.transform.InverseTransformPoint(rh.position).ToString("F3"):"null")+" left="+(lh?go.transform.InverseTransformPoint(lh.position).ToString("F3"):"null")+" animTime="+a.GetCurrentAnimatorStateInfo(0).normalizedTime);
        }
        EditorSceneManager.CloseScene(temp,true);
        return sb.ToString();
    }
}
