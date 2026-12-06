using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.IO;
using System.Linq;

public static class AnimationPreview
{
    const string Root = "Assets/Kevin Iglesias/Human Animations/";
    const string OutDir = "Screenshots/verify";

    public static string Reference() => Build(
        new[] { (Root+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierGunM.prefab", Root+"Animations/Male/Combat/Gun/HumanM@Gun_Aim01.fbx", "m1911_ref", new Vector3(-0.65f,0,0)),
                (Root+"Unity Demo Scenes/Human Soldier Animations/Prefabs/SoldierAssaultRifleM.prefab", Root+"Animations/Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx", "p90_ref", new Vector3(0.65f,0,0)) },
        true);

    public static string Build((string prefab, string clip, string name, Vector3 pos)[] items, bool close)
    {
        Directory.CreateDirectory(OutDir);
        var oldScene = SceneManager.GetActiveScene();
        var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(temp);
        var made = new GameObject("PREVIEW_ROOT");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor"; floor.transform.SetParent(made.transform); floor.transform.localScale = new Vector3(0.4f,1,0.4f);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        floor.GetComponent<Renderer>().sharedMaterial = new Material(shader) { color = new Color(0.18f,0.19f,0.2f) };
        var dl = new GameObject("Key").AddComponent<Light>();
        dl.transform.SetParent(made.transform); dl.type = LightType.Directional; dl.intensity = 2.2f;
        dl.transform.rotation = Quaternion.Euler(42,-28,0); dl.shadows = LightShadows.Soft;
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(made.transform); fill.type = LightType.Directional; fill.intensity = 0.8f;
        fill.transform.rotation = Quaternion.Euler(15,145,0);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.32f,0.34f,0.38f);

        foreach (var it in items)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(it.prefab);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = it.name; go.transform.SetParent(made.transform); go.transform.position = it.pos; go.transform.rotation = Quaternion.identity;
            var clip = AssetDatabase.LoadAllAssetsAtPath(it.clip).OfType<AnimationClip>().FirstOrDefault(c=>!c.name.StartsWith("__preview__"));
            if (clip != null)
            {
                var anim=go.GetComponentInChildren<Animator>(true); clip.SampleAnimation(anim != null ? anim.gameObject : go, Mathf.Min(0.6f, clip.length*0.35f));
            }
            // The demo prefabs contain every weapon under the hand prop; keep only this reference gun.
            string keep = it.name.Contains("m1911") ? "HumanM_GunR" : "HumanM_AssaultRifle";
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("HumanM_") && (t.name.Contains("Gun") || t.name.Contains("Rifle") || t.name.Contains("Bazooka")))
                    t.gameObject.SetActive(t.name == keep);
        }

        var camGo = new GameObject("PreviewCamera"); camGo.transform.SetParent(made.transform);
        var cam = camGo.AddComponent<Camera>(); cam.fieldOfView = 32; cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.07f,0.08f,0.1f); cam.nearClipPlane = 0.02f; cam.farClipPlane = 30f;
        var target = new Vector3(0,1.05f,0.12f);
        Render(cam, target + new Vector3(0,0.18f,3.2f), target, "reference_front.png", 1000, 1000);
        Render(cam, target + new Vector3(0,0.18f,-3.2f), target, "reference_back.png", 1000, 1000);
        Render(cam, target + new Vector3(3.2f,0.18f,0), target, "reference_right.png", 1000, 1000);
        Render(cam, target + new Vector3(-3.2f,0.18f,0), target, "reference_left.png", 1000, 1000);
        // close views of each gun and its hands, from the character's front-right
        var mGun = FindChild(made.transform, "HumanM_GunR");
        var rGun = FindChild(made.transform, "HumanM_AssaultRifle");
        if (mGun != null) { var t = mGun.position + mGun.forward*0.08f; Render(cam, t + new Vector3(0.45f,0.10f,0.65f), t, "m1911_ref_hands.png", 1000, 800); }
        if (rGun != null) { var t = rGun.position + rGun.forward*0.08f; Render(cam, t + new Vector3(0.45f,0.10f,0.65f), t, "p90_ref_hands.png", 1000, 800); }

        if (close)
        {
            EditorSceneManager.CloseScene(temp, true);
            SceneManager.SetActiveScene(oldScene);
        }
        else EditorSceneManager.SaveScene(temp, "Assets/Scenes/AnimationReferenceLab.unity");
        return "rendered";
    }

    static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    static void Render(Camera cam, Vector3 pos, Vector3 look, string file, int w, int h)
    {
        cam.transform.position = pos; cam.transform.rotation = Quaternion.LookRotation(look-pos, Vector3.up);
        var rt = new RenderTexture(w,h,24,RenderTextureFormat.ARGB32); cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active; RenderTexture.active = rt;
        var tex = new Texture2D(w,h,TextureFormat.RGB24,false); tex.ReadPixels(new Rect(0,0,w,h),0,0); tex.Apply();
        File.WriteAllBytes(Path.Combine(OutDir,file), tex.EncodeToPNG());
        RenderTexture.active = prev; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
    }
}
