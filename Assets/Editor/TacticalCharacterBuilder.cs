using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Linq;

/// Builds Nicholas's authored animation controller and updates the playable
/// prefab. Menu: Tools/Nicholas/Build Tactical Character.
public static class TacticalCharacterBuilder
{
    const string AnimDir = "Assets/Animations";
    const string ControllerPath = AnimDir + "/NicholasTactical.controller";
    const string UpperMaskPath = AnimDir + "/NicholasUpperBody.mask";
    const string PlayerPrefab = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string K = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
    const string Starter = "Assets/SourceFiles/StarterAssets/ThirdPersonController/Character/Animations/";

    [MenuItem("Tools/Nicholas/Build Tactical Character")]
    public static string Run()
    {
        if (!AssetDatabase.IsValidFolder(AnimDir))
            AssetDatabase.CreateFolder("Assets", "Animations");

        var upper = BuildMask(UpperMaskPath, false);
        var ctrl = BuildController(upper);
        var prefabResult = UpdatePlayerPrefab(ctrl);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return "controller=" + (ctrl != null) + " " + prefabResult;
    }

    static AvatarMask BuildMask(string path, bool armsOnly)
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, path);
        }
        mask.name = System.IO.Path.GetFileNameWithoutExtension(path);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, !armsOnly);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, !armsOnly);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
        EditorUtility.SetDirty(mask);
        return mask;
    }

    static AnimatorController BuildController(AvatarMask upperMask)
    {
        if (AssetDatabase.LoadAssetAtPath<Object>(ControllerPath) != null)
            AssetDatabase.DeleteAsset(ControllerPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        AddParameters(ctrl);
        BuildBaseLayer(ctrl);
        BuildUpperBodyLayer(ctrl, upperMask);
        BuildHitLayer(ctrl, upperMask);
        return ctrl;
    }

    static void AddParameters(AnimatorController c)
    {
        c.AddParameter("Speed", AnimatorControllerParameterType.Float);
        c.AddParameter("MoveX", AnimatorControllerParameterType.Float);
        c.AddParameter("MoveY", AnimatorControllerParameterType.Float);
        c.AddParameter("WalkPlay", AnimatorControllerParameterType.Float);
        c.AddParameter("RunPlay", AnimatorControllerParameterType.Float);
        c.AddParameter("Aim", AnimatorControllerParameterType.Float);
        c.AddParameter("Weapon", AnimatorControllerParameterType.Int);
        c.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
        c.AddParameter("Sprint", AnimatorControllerParameterType.Bool);
        c.AddParameter("Dead", AnimatorControllerParameterType.Bool);
        c.AddParameter("DeathVariant", AnimatorControllerParameterType.Int);
        c.AddParameter("HitVariant", AnimatorControllerParameterType.Int);
        c.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Land", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Fire", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Reload", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Damage", AnimatorControllerParameterType.Trigger);
        foreach (var p in c.parameters)
        {
            if (p.name == "Grounded") p.defaultBool = true;
            if (p.name == "WalkPlay" || p.name == "RunPlay") p.defaultFloat = 1f;
        }
    }

    static void BuildBaseLayer(AnimatorController ctrl)
    {
        var sm = ctrl.layers[0].stateMachine;
        sm.name = "Locomotion";
        foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);

        var idle = sm.AddState("Idle");
        idle.motion = Clip(K + "Idles/HumanM@MilitaryIdle01.fbx") ?? Clip(K + "Idles/HumanM@Idle01.fbx");

        var walk = sm.AddState("Walk");
        walk.motion = Directional("Walk", "WalkPlay", K + "Movement/Walk/", "HumanM@Walk01_");
        walk.speedParameterActive = true;
        walk.speedParameter = "WalkPlay";

        var run = sm.AddState("Run");
        run.motion = Directional("Run", "RunPlay", K + "Movement/Run/", "HumanM@Run01_");
        run.speedParameterActive = true;
        run.speedParameter = "RunPlay";

        sm.defaultState = idle;
        Transition(idle, walk, 0.16f, (AnimatorConditionMode.Greater, 0.15f, "Speed"));
        Transition(walk, idle, 0.18f, (AnimatorConditionMode.Less, 0.10f, "Speed"));
        Transition(walk, run, 0.18f, (AnimatorConditionMode.Greater, 2.8f, "Speed"));
        Transition(run, walk, 0.18f, (AnimatorConditionMode.Less, 2.6f, "Speed"));

        var jump = sm.AddState("JumpStart");
        jump.motion = Clip(Starter + "Jump--Jump.anim.fbx");
        var air = sm.AddState("InAir");
        air.motion = Clip(Starter + "Jump--InAir.anim.fbx");
        var land = sm.AddState("Land");
        land.motion = Clip(Starter + "Locomotion--Walk_N_Land.anim.fbx");
        Transition(jump, air, 0.12f, null, true, 0.72f);
        Transition(air, land, 0.08f, (AnimatorConditionMode.If, 0f, "Grounded"));
        Transition(land, idle, 0.15f, null, true, 0.82f);
        foreach (var from in new[] { idle, walk, run })
            Transition(from, air, 0.12f, (AnimatorConditionMode.IfNot, 0f, "Grounded"));

        var anyToJump = sm.AddAnyStateTransition(jump);
        anyToJump.hasExitTime = false; anyToJump.duration = 0.06f;
        anyToJump.AddCondition(AnimatorConditionMode.If, 0, "Jump");
        anyToJump.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
        anyToJump.canTransitionToSelf = false;

        var d1 = sm.AddState("Death01"); d1.motion = Clip(K + "Combat/HumanM@Death01.fbx");
        var d2 = sm.AddState("Death02"); d2.motion = Clip(K + "Combat/HumanM@Death02.fbx");
        var d3 = sm.AddState("Death03"); d3.motion = Clip(K + "Combat/HumanM@Death03.fbx");
        AddDeath(sm, d1, 0);
        AddDeath(sm, d2, 1);
        AddDeath(sm, d3, 2);
        foreach (var d in new[] { d1, d2, d3 })
            Transition(d, idle, 0.15f, (AnimatorConditionMode.IfNot, 0f, "Dead"));
    }

    static void BuildUpperBodyLayer(AnimatorController ctrl, AvatarMask mask)
    {
        ctrl.AddLayer("Upper Body");
        var layers = ctrl.layers;
        layers[1].avatarMask = mask;
        layers[1].defaultWeight = 1f;
        layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
        ctrl.layers = layers;
        var sm = ctrl.layers[1].stateMachine;
        foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);

        var p90 = sm.AddState("P90_Move");
        p90.motion = AimTree("P90_Aim", "Aim",
            Clip(K + "Masked Poses/HumanM@WeaponHold_AssaultRifle01.fbx"),
            Clip(K + "Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx"));
        var pistol = sm.AddState("M1911_Move");
        pistol.motion = AimTree("M1911_Aim", "Aim",
            Clip(K + "Combat/Gun/HumanM@Gun_Aim01.fbx"),
            Clip(K + "Combat/Gun/HumanM@Gun_Aim02.fbx"));
        sm.defaultState = p90;
        Transition(p90, pistol, 0.18f, (AnimatorConditionMode.Equals, 1f, "Weapon"));
        Transition(pistol, p90, 0.18f, (AnimatorConditionMode.Equals, 0f, "Weapon"));

        var p90Sprint = sm.AddState("P90_Sprint");
        p90Sprint.motion = Clip(K + "Masked Poses/HumanM@WeaponHold_AssaultRifle01.fbx");
        Transition(p90, p90Sprint, 0.18f,
            (AnimatorConditionMode.If, 0f, "Sprint"),
            (AnimatorConditionMode.Less, 0.1f, "Aim"));
        Transition(p90Sprint, p90, 0.16f,
            (AnimatorConditionMode.IfNot, 0f, "Sprint"));
        Transition(p90Sprint, p90, 0.16f,
            (AnimatorConditionMode.Greater, 0.1f, "Aim"));
        Transition(p90Sprint, pistol, 0.18f,
            (AnimatorConditionMode.Equals, 1f, "Weapon"));

        var pistolSprint = sm.AddState("M1911_Sprint");
        pistolSprint.motion = Clip(K + "Combat/Gun/HumanM@Gun_Aim01.fbx");
        Transition(pistol, pistolSprint, 0.18f,
            (AnimatorConditionMode.If, 0f, "Sprint"),
            (AnimatorConditionMode.Less, 0.1f, "Aim"));
        Transition(pistolSprint, pistol, 0.16f,
            (AnimatorConditionMode.IfNot, 0f, "Sprint"));
        Transition(pistolSprint, pistol, 0.16f,
            (AnimatorConditionMode.Greater, 0.1f, "Aim"));
        Transition(pistolSprint, p90, 0.18f,
            (AnimatorConditionMode.Equals, 0f, "Weapon"));

        var p90Fire = sm.AddState("P90_Fire");
        p90Fire.motion = AimTree("P90_FireTree", "Aim",
            Clip(K + "Combat/AssaultRifle/HumanM@AssaultRifle_Aim01_Shoot01.fbx"),
            Clip(K + "Combat/AssaultRifle/HumanM@AssaultRifle_Aim01_Shoot01.fbx"));
        p90Fire.speed = 1.35f;
        AddAction(sm, p90Fire, "Fire", 0, 0.03f, 0.82f);

        var pistolFire = sm.AddState("M1911_Fire");
        pistolFire.motion = AimTree("M1911_FireTree", "Aim",
            Clip(K + "Combat/Gun/HumanM@Gun_Aim01_Shoot01.fbx"),
            Clip(K + "Combat/Gun/HumanM@Gun_Aim02_Shoot01.fbx"));
        pistolFire.speed = 1.15f;
        AddAction(sm, pistolFire, "Fire", 1, 0.03f, 0.86f);

        var p90Reload = sm.AddState("P90_Reload");
        p90Reload.motion = Clip(K + "Combat/AssaultRifle/HumanM@AssaultRifle_Reload01.fbx");
        AddAction(sm, p90Reload, "Reload", 0, 0.08f, 0.95f);

        var pistolReload = sm.AddState("M1911_Reload");
        pistolReload.motion = Clip(K + "Combat/Gun/HumanM@Gun_Reload01.fbx");
        AddAction(sm, pistolReload, "Reload", 1, 0.08f, 0.95f);
    }

    static void BuildHitLayer(AnimatorController ctrl, AvatarMask mask)
    {
        ctrl.AddLayer("Hit Reactions");
        var layers = ctrl.layers;
        layers[2].avatarMask = mask;
        layers[2].defaultWeight = 0.42f;
        layers[2].blendingMode = AnimatorLayerBlendingMode.Override;
        ctrl.layers = layers;
        var sm = ctrl.layers[2].stateMachine;
        foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);
        var empty = sm.AddState("Empty");
        sm.defaultState = empty;

        var d1 = sm.AddState("Damage01"); d1.motion = Clip(K + "Combat/HumanM@Damage01.fbx");
        var d2 = sm.AddState("Damage02"); d2.motion = Clip(K + "Combat/HumanM@Damage02.fbx");
        AddHit(sm, d1, 0);
        AddHit(sm, d2, 1);
        Transition(d1, empty, 0.12f, null, true, 0.88f);
        Transition(d2, empty, 0.12f, null, true, 0.88f);
    }

    static BlendTree Directional(string name, string speedParam, string folder, string prefix)
    {
        var tree = new BlendTree
        {
            name = name,
            blendType = BlendTreeType.FreeformCartesian2D,
            blendParameter = "MoveX",
            blendParameterY = "MoveY",
            useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(tree, ControllerPath);
        var entries = new[] {
            ("Forward", new Vector2(0, 1)), ("Backward", new Vector2(0, -1)),
            ("Left", new Vector2(-1, 0)), ("Right", new Vector2(1, 0)),
            ("ForwardLeft", new Vector2(-1, 1)), ("ForwardRight", new Vector2(1, 1)),
            ("BackwardLeft", new Vector2(-1, -1)), ("BackwardRight", new Vector2(1, -1))
        };
        foreach (var (suffix, pos) in entries)
            tree.AddChild(Clip(folder + prefix + suffix + ".fbx"), pos);
        return tree;
    }

    static BlendTree AimTree(string name, string parameter, AnimationClip hip, AnimationClip ads)
    {
        var tree = new BlendTree
        {
            name = name,
            blendType = BlendTreeType.Simple1D,
            blendParameter = parameter,
            useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(tree, ControllerPath);
        tree.AddChild(hip, 0f);
        tree.AddChild(ads, 1f);
        return tree;
    }

    static AnimationClip Clip(string path)
    {
        var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (clip == null) Debug.LogWarning("Missing animation clip: " + path);
        return clip;
    }

    static void Transition(AnimatorState from, AnimatorState to, float duration,
        (AnimatorConditionMode mode, float threshold, string parameter)[] conditions = null,
        bool hasExitTime = false, float exitTime = 0.9f)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = hasExitTime;
        t.exitTime = exitTime;
        t.duration = duration;
        t.hasFixedDuration = true;
        if (conditions != null)
            foreach (var c in conditions) t.AddCondition(c.mode, c.threshold, c.parameter);
    }

    static void Transition(AnimatorState from, AnimatorState to, float duration,
        params (AnimatorConditionMode mode, float threshold, string parameter)[] conditions)
        => Transition(from, to, duration, conditions, false, 0.9f);

    static void Transition(AnimatorState from, AnimatorState to, float duration,
        (AnimatorConditionMode mode, float threshold, string parameter) condition)
        => Transition(from, to, duration, new[] { condition }, false, 0.9f);

    static void AddAction(AnimatorStateMachine sm, AnimatorState state, string trigger, int weapon, float duration, float exit)
    {
        var t = sm.AddAnyStateTransition(state);
        t.hasExitTime = false;
        t.duration = duration;
        t.canTransitionToSelf = false;
        t.AddCondition(AnimatorConditionMode.If, 0, trigger);
        t.AddCondition(AnimatorConditionMode.Equals, weapon, "Weapon");
        t.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
        var backP90 = state.AddTransition(sm.states.First(s => s.state.name == (weapon == 1 ? "M1911_Move" : "P90_Move")).state);
        backP90.hasExitTime = true;
        backP90.exitTime = exit;
        backP90.duration = 0.1f;
        backP90.hasFixedDuration = true;
    }

    static void AddDeath(AnimatorStateMachine sm, AnimatorState state, int variant)
    {
        var t = sm.AddAnyStateTransition(state);
        t.hasExitTime = false;
        t.duration = 0.1f;
        t.canTransitionToSelf = false;
        t.AddCondition(AnimatorConditionMode.If, 0, "Dead");
        t.AddCondition(AnimatorConditionMode.Equals, variant, "DeathVariant");
    }

    static void AddHit(AnimatorStateMachine sm, AnimatorState state, int variant)
    {
        var t = sm.AddAnyStateTransition(state);
        t.hasExitTime = false;
        t.duration = 0.05f;
        t.canTransitionToSelf = false;
        t.AddCondition(AnimatorConditionMode.If, 0, "Damage");
        t.AddCondition(AnimatorConditionMode.Equals, variant, "HitVariant");
    }

    static string UpdatePlayerPrefab(AnimatorController ctrl)
    {
        var root = PrefabUtility.LoadPrefabContents(PlayerPrefab);
        if (root == null) return "MISSING PLAYER PREFAB";
        var anim = root.GetComponentsInChildren<Animator>(true).FirstOrDefault();
        if (anim == null) return "MISSING ANIMATOR";
        var avatar = anim.avatar;
        var model = anim.gameObject;
        // The source FBX's Animator serializes m_Controller as a variant
        // override that Unity drops on load. Replace it with a real component.
        Object.DestroyImmediate(anim, true);
        anim = model.AddComponent<Animator>();
        anim.avatar = avatar;
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        if (anim.GetComponent<TacticalCharacterAnimation>() == null)
            anim.gameObject.AddComponent<TacticalCharacterAnimation>();
        var fr = anim.GetComponent<FootstepReceiver>();
        if (fr == null) fr = anim.gameObject.AddComponent<FootstepReceiver>();
        fr.steps = Enumerable.Range(1, 10)
            .Select(i => AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/SourceFiles/TimmyRobot/Sfx/Player_Footstep_{i:00}.wav"))
            .Where(c => c != null)
            .ToArray();
        fr.landClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SourceFiles/TimmyRobot/Sfx/Player_Land.wav");

        var strayLight = root.GetComponent<Light>();
        if (strayLight != null) Object.DestroyImmediate(strayLight, true);
        foreach (var old in root.GetComponentsInChildren<WeaponHold>(true))
            Object.DestroyImmediate(old);
        foreach (var old in root.GetComponentsInChildren<GripTuner>(true))
            Object.DestroyImmediate(old);

        var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
        if (hand != null)
        {
            var socket = hand.Find("WeaponSocket");
            if (socket == null)
            {
                var go = new GameObject("WeaponSocket");
                socket = go.transform;
                socket.SetParent(hand, false);
            }
            socket.localPosition = Vector3.zero;
            socket.localRotation = Quaternion.identity;
        }
        PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefab);
        bool avatarOk = anim.avatar != null;
        bool handOk = hand != null;
        PrefabUtility.UnloadPrefabContents(root);
        return "avatar=" + avatarOk + " hand=" + handOk;
    }
}