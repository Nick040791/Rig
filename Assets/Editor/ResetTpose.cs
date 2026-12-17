using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Linq;

/// Puts a fresh, un-posed character (bind T-pose) in the level with the rifle socketed to the
/// right hand. No Animator controller, no clips — manual bone posing is preserved.
public static class ResetTpose
{
    static string Fbx = "Assets/Characters/Nicholas/Nicholas_rigged_fingers.fbx";
    static string WeaponFbx = "Assets/Weapons/M4A1/M4A1_aligned.fbx";

    public static string Run(string scenePath)
    {
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        var ch = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx));
        ch.name = "Player";
        ch.transform.position = new Vector3(0f, 0.08f, 0f);   // feet on the carpet
        ch.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        Transform B(string n) => ch.GetComponentsInChildren<Transform>().First(t => t.name == n);
        var rHa = B("RightHand");
        var handFwd = (rHa.GetChild(0).position - rHa.position).normalized;
        var knuckles = (B("RightHandIndex1").position - B("RightHandPinky1").position).normalized;
        var palmNorm = Vector3.Cross(handFwd, knuckles).normalized;

        // rifle socketed in the bind pose: grip in the palm, bore along the knuckles
        var weaponRoot = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WeaponFbx));
        var rootT = weaponRoot.transform;
        var meshT = weaponRoot.GetComponentInChildren<MeshFilter>().transform;
        bool meshIsRoot = meshT == rootT;
        meshT.SetParent(rHa, true);
        if (!meshIsRoot) Object.DestroyImmediate(weaponRoot);
        meshT.name = "M4A1";
        meshT.rotation = Quaternion.LookRotation(knuckles, -palmNorm);
        meshT.position = rHa.position + handFwd * 0.045f;

        // no animation driving the rig: leave the bind pose alone
        var anim = ch.GetComponent<Animator>();
        if (anim != null) { anim.runtimeAnimatorController = null; anim.enabled = false; }

        var cc = ch.GetComponent<CharacterController>();
        if (cc == null) cc = ch.AddComponent<CharacterController>();
        cc.height = 1.78f; cc.radius = 0.30f; cc.center = new Vector3(0f, 0.89f, 0f);

        // camera: reuse the level's, reframed over the shoulder
        var cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
        GameObject camGo; Camera cam;
        if (cams.Length > 0)
        {
            cam = cams[0]; camGo = cam.gameObject;
            foreach (var extra in cams.Skip(1)) Object.DestroyImmediate(extra.gameObject);
            foreach (var mb in camGo.GetComponents<MonoBehaviour>()) Object.DestroyImmediate(mb);
        }
        else { camGo = new GameObject("Main Camera"); cam = camGo.AddComponent<Camera>(); }
        cam.fieldOfView = 45f; cam.nearClipPlane = 0.05f; cam.tag = "MainCamera";
        camGo.transform.position = new Vector3(0.82f, 1.50f, -1.10f);
        camGo.transform.LookAt(new Vector3(0.34f, 1.38f, 0.22f));

        var fillGo = new GameObject("PlayerFill");
        fillGo.transform.SetParent(ch.transform, false);
        fillGo.transform.localPosition = new Vector3(0f, 1.45f, 0.25f);
        var fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Point; fill.range = 6f; fill.intensity = 2.2f;
        fill.color = new Color(1f, 0.96f, 0.88f); fill.shadows = LightShadows.None;

        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Backrooms_TPose.unity");

        // report the bind pose state
        var upArm = B("RightUpperArm");
        return "T-pose scene saved | animator=" + (anim != null ? anim.enabled.ToString() : "none") +
               " | rightArm=" + upArm.position.ToString("F2") +
               " | hand=" + rHa.position.ToString("F2") +
               " | gunBore=" + meshT.forward.ToString("F2");
    }
}
