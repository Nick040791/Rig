using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Linq;

/// Builds Assets/Resources/NicholasTacticalPlayer.prefab from the new tactical rig + Meshy textures.
public static class PlayerPrefabBuilder
{
    const string Fbx = "Assets/Characters/NicholasTactical/Nicholas_Tactical_Rigged.fbx";
    const string TexSrc = "/home/mrnicholas/Downloads/imports/Nicholas/";
    const string TexDst = "Assets/Characters/NicholasTactical/Textures";
    const string MatPath = "Assets/Characters/NicholasTactical/Nicholas_Tactical.mat";
    const string PrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string ControllerPath = "Assets/Animations/NicholasTactical.controller";

    public static string Run()
    {
        if (!AssetDatabase.IsValidFolder(TexDst))
            AssetDatabase.CreateFolder("Assets/Characters/NicholasTactical", "Textures");

        string baseMap = CopyTexture("Meshy_AI_Tactical_Guy_50k_Remesh_20261204_texture_remesh_tri.png", "N_Tactical_Base", false);
        string normalMap = CopyTexture("Meshy_AI_Tactical_Guy_50k_Remesh_20261204_texture_remesh_tri_normal.png", "N_Tactical_Normal", true);
        CopyTexture("Meshy_AI_Tactical_Guy_50k_Remesh_20261204_texture_remesh_tri_roughness.png", "N_Tactical_Roughness", false);
        CopyTexture("Meshy_AI_Tactical_Guy_50k_Remesh_20261204_texture_remesh_tri_metallic.png", "N_Tactical_Metallic", false);

        // ---- material ----
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.shader = Shader.Find("Universal Render Pipeline/Lit");
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(baseMap));
        mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalMap));
        mat.EnableKeyword("_NORMALMAP");
        mat.SetFloat("_BumpScale", 1f);
        mat.SetFloat("_Metallic", 0.05f);
        mat.SetFloat("_Smoothness", 0.38f);
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();

        // ---- prefab ----
        var root = new GameObject("NicholasTacticalPlayer");
        var cc = root.AddComponent<CharacterController>();
        cc.height = 1.70f; cc.radius = 0.24f; cc.center = new Vector3(0f, 0.85f, 0f); cc.stepOffset = 0.35f; cc.skinWidth = 0.02f;   // doorways are 0.74 m clear

        var c = root.AddComponent<Combatant>();
        c.maxHealth = 100f; c.health = 100f; c.displayName = "YOU"; c.isPlayer = true;

        root.AddComponent<PlayerMotor>();
        root.AddComponent<PlayerCombat>();
        RigPlayerSetup.EnsureOnInstance(root);   // RigLocomotion + RigTraversalVfx (Milestone 1 traversal)

        var aim = new GameObject("AimPoint");
        aim.transform.SetParent(root.transform, false);
        aim.transform.localPosition = new Vector3(0f, 1.55f, 0f);

        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        if (fbx == null) return "MISSING FBX";
        var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
        model.name = "Model";
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = new Vector3(0f, 0.08f, 0f);   // mesh hangs 8 cm below its origin
        model.transform.localRotation = Quaternion.identity;   // rig faces +Z, same as the controller

        foreach (var col in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var n = Mathf.Max(1, r.sharedMaterials.Length);
            var arr = new Material[n];
            for (int i = 0; i < n; i++) arr[i] = mat;
            r.sharedMaterials = arr;
        }

        if (model.GetComponent<FootstepReceiver>() == null) model.AddComponent<FootstepReceiver>();

        // the backrooms lights are green and flat; a small warm fill keeps skin and whites readable
        var fill = new GameObject("FillLight");
        fill.transform.SetParent(root.transform, false);
        fill.transform.localPosition = new Vector3(0f, 1.45f, -0.55f);   // behind the character: front fill blew out the weapons
        var fillL = fill.AddComponent<Light>();
        fillL.type = LightType.Point;
        fillL.color = new Color(1f, 0.95f, 0.88f);
        fillL.intensity = 0.55f;
        fillL.range = 3.2f;
        fillL.shadows = LightShadows.None;
        var anim = model.GetComponentInChildren<Animator>();
        if (anim == null) anim = model.AddComponent<Animator>();
        if (anim.GetComponent<TacticalCharacterAnimation>() == null) anim.gameObject.AddComponent<TacticalCharacterAnimation>();
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl != null) anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;

        if (anim.avatar == null)
            anim.avatar = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<Avatar>().FirstOrDefault();

        Transform hand = anim.avatar != null ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
        if (hand == null)
            hand = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLower().Contains("righthand"));
        if (hand != null)
        {
            var socket = new GameObject("WeaponSocket");
            socket.transform.SetParent(hand, false);
            socket.transform.localPosition = Vector3.zero;
            socket.transform.localRotation = Quaternion.identity;
        }

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        return "player=" + PrefabPath + " hand=" + (hand != null) + " controller=" + (ctrl != null)
             + " base=" + (mat.GetTexture("_BaseMap") != null) + " normal=" + (mat.GetTexture("_BumpMap") != null);
    }

    static string CopyTexture(string fileName, string targetName, bool normalMap)
    {
        var src = TexSrc + fileName;
        var dst = TexDst + "/" + targetName + ".png";
        if (!System.IO.File.Exists(src)) return dst;

        if (!System.IO.File.Exists(dst) || new System.IO.FileInfo(src).LastWriteTimeUtc > new System.IO.FileInfo(dst).LastWriteTimeUtc)
        {
            System.IO.File.Copy(src, dst, true);
            AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
        }

        var imp = AssetImporter.GetAtPath(dst) as TextureImporter;
        if (imp != null)
        {
            bool dirty = false;
            if (normalMap && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (!normalMap && imp.sRGBTexture != true) { imp.sRGBTexture = true; dirty = true; }
            if (imp.maxTextureSize < 2048) { imp.maxTextureSize = 2048; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }
        return dst;
    }
}
