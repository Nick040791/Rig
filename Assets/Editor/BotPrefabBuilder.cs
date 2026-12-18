using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.Linq;

/// Builds the Insurgent bot + player prefabs and stages every weapon under Resources.
public static class BotPrefabBuilder
{
    const string InsurgentPath = "Assets/ArtStore3D/Insurgent Lite(LITE)/Prefab/Insurgent_Lite.prefab";
    const string AnimRoot = "Assets/SourceFiles/StarterAssets/ThirdPersonController/Character/Animations/";
    const string ControllerPath = "Assets/Animations/BotLocomotion.controller";
    const string BotPath = "Assets/Resources/InsurgentBot.prefab";
    const string PlayerPath = "Assets/Resources/InsurgentPlayer.prefab";
    const string WeaponDir = "Assets/Resources/Weapons";

    public static string Run()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(WeaponDir)) AssetDatabase.CreateFolder("Assets/Resources", "Weapons");

        var ctrl = BuildController();
        if (ctrl == null) return "MISSING CLIPS";

        BravoWeaponBuilder.Build();
        var weapons = string.Join(", ", PlayerCombat.Loadout.Select(w => w.name));
        var skin = BuildInsurgentMaterial();
        var bot = BuildCharacter(ctrl, "InsurgentBot", true, false, BotPath);
        var player = BuildCharacter(ctrl, "InsurgentPlayer", false, true, PlayerPath);

        return "bot(" + bot + ") player(" + player + ") weapons=" + weapons + " skin=" + skin;
    }

    // ---------------- animator ----------------
    static AnimatorController BuildController()
    {
        var idle = LoadClip(AnimRoot + "Stand--Idle.anim.fbx", "Idle");
        var walk = LoadClip(AnimRoot + "Locomotion--Walk_N.anim.fbx", "Walk_N");
        var run = LoadClip(AnimRoot + "Locomotion--Run_N.anim.fbx", "Run_N");
        if (idle == null || walk == null || run == null) return null;

        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        var layers = ctrl.layers;
        layers[0].iKPass = true;
        ctrl.layers = layers;
        var sm = ctrl.layers[0].stateMachine;
        var sIdle = sm.AddState("Idle"); sIdle.motion = idle;
        var sWalk = sm.AddState("Walk"); sWalk.motion = walk;
        var sRun = sm.AddState("Run"); sRun.motion = run;
        sm.defaultState = sIdle;
        AddTransition(sIdle, sWalk, AnimatorConditionMode.Greater, 0.15f);
        AddTransition(sWalk, sIdle, AnimatorConditionMode.Less, 0.12f);
        AddTransition(sWalk, sRun, AnimatorConditionMode.Greater, 3.3f);
        AddTransition(sRun, sWalk, AnimatorConditionMode.Less, 3.1f);
        return ctrl;
    }

    static string BuildCharacter(AnimatorController ctrl, string name, bool isBot, bool isPlayer, string savePath)
    {
        var root = new GameObject(name);
        var cc = root.AddComponent<CharacterController>();
        cc.height = 1.70f; cc.radius = 0.24f; cc.center = new Vector3(0f, 0.85f, 0f); cc.stepOffset = 0.35f; cc.skinWidth = 0.02f;

        var combatant = root.AddComponent<Combatant>();
        combatant.maxHealth = 100f; combatant.health = 100f;
        combatant.displayName = isPlayer ? "YOU" : "INSURGENT";
        combatant.isPlayer = isPlayer;

        var aim = new GameObject("AimPoint");
        aim.transform.SetParent(root.transform, false);
        aim.transform.localPosition = new Vector3(0f, 1.5f, 0f);

        BotBrain brain = null;
        if (isBot) brain = root.AddComponent<BotBrain>();
        if (isPlayer)
        {
            root.AddComponent<PlayerMotor>();
            root.AddComponent<PlayerCombat>();
        }

        var modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(InsurgentPath);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
        model.name = "Model";
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;

        foreach (var col in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = InsurgentSkin;
            r.sharedMaterials = mats;
        }
        var anim = model.GetComponentInChildren<Animator>();
        if (anim == null) anim = model.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;
        if (anim.avatar == null) anim.avatar = LoadAvatar();
        if (anim.GetComponent<FootstepReceiver>() == null) anim.gameObject.AddComponent<FootstepReceiver>();

        Transform hand = anim.avatar != null ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
        if (hand == null)
            hand = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLower().Contains("righthand"));

        string diag = "hand=" + (hand != null) + ",anim=" + (anim != null && anim.avatar != null);

        if (hand != null)
        {
            var socket = new GameObject("WeaponSocket");
            socket.transform.SetParent(hand, false);

            if (isBot) BravoWeaponBuilder.EquipBot(socket.transform, brain, false);
        }

        PrefabUtility.SaveAsPrefabAsset(root, savePath);
        Object.DestroyImmediate(root);
        return diag;
    }

    static Material InsurgentSkin;

    internal static Material BuildInsurgentMaterial()
    {
        const string TexDir = "Assets/ArtStore3D/Insurgent Lite(LITE)/Texture/";
        const string MatPath = "Assets/Characters/Insurgent/Insurgent_Lite.mat";

        // the pack ships Standard-shader materials, which URP renders magenta
        EnsureNormalMap(TexDir + "Insurgent_Lite_Normal.png");
        if (!AssetDatabase.IsValidFolder("Assets/Characters")) AssetDatabase.CreateFolder("Assets", "Characters");
        if (!AssetDatabase.IsValidFolder("Assets/Characters/Insurgent")) AssetDatabase.CreateFolder("Assets/Characters", "Insurgent");

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.shader = shader;
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "Insurgent_Lite_Albedo.png"));
        mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "Insurgent_Lite_Normal.png"));
        mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "Insurgent_Lite_MetallicSmoothness.png"));
        mat.SetFloat("_Smoothness", 0.35f);
        mat.EnableKeyword("_NORMALMAP");
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_Metallic", 1f);
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();

        InsurgentSkin = mat;
        return mat;
    }


    static void EnsureNormalMap(string path)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null && imp.textureType != TextureImporterType.NormalMap)
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.SaveAndReimport();
        }
    }

    static void AddTransition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float value)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.duration = 0.12f;
        t.AddCondition(mode, value, "Speed");
    }

    static AnimationClip LoadClip(string path, string clipName)
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>();
        return assets.FirstOrDefault(c => c.name == clipName)
               ?? assets.FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }

    static Avatar LoadAvatar()
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ArtStore3D/Insurgent Lite(LITE)/Model/Insurgent_Lite.fbx");
        if (fbx == null) return null;
        return AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(fbx)).OfType<Avatar>().FirstOrDefault();
    }
}
