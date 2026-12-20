using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// Builds Nicholas's authored animation controller (Standing, Crouch + 8-way Crouch Walk,
/// Low/High Tactical Cover, Two-Handed P90/M1911 Holds/ADS/Fire/Sprint, Hit & Death reactions)
/// and updates the playable prefab. Menu: Tools/Nicholas/Build Tactical Character.
public static class TacticalCharacterBuilder
{
    const string AnimDir = "Assets/Animations";
    const string TacDir = "Assets/Animations/Tactical/";
    const string ControllerPath = AnimDir + "/NicholasTactical.controller";
    const string UpperMaskPath = AnimDir + "/NicholasUpperBody.mask";
    const string PlayerPrefab = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string RigFbxPath = "Assets/Characters/NicholasTactical/Nicholas_Tactical_Production.fbx";
    const string K = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
    const string Starter = "Assets/SourceFiles/StarterAssets/ThirdPersonController/Character/Animations/";

    [MenuItem("Tools/Nicholas/Build Tactical Character")]
    public static string Run()
    {
        if (!AssetDatabase.IsValidFolder(AnimDir))
            AssetDatabase.CreateFolder("Assets", "Animations");

        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(TacDir + "P90_Ready.anim") == null)
            TacticalAnimationAuthoring.Run();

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
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, false);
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
        c.AddParameter("CrouchPlay", AnimatorControllerParameterType.Float);
        c.AddParameter("Aim", AnimatorControllerParameterType.Float);
        c.AddParameter("Crouch", AnimatorControllerParameterType.Float);
        c.AddParameter("Crouching", AnimatorControllerParameterType.Bool);
        c.AddParameter("InCover", AnimatorControllerParameterType.Bool);
        c.AddParameter("CoverHeight", AnimatorControllerParameterType.Int);
        c.AddParameter("CoverSide", AnimatorControllerParameterType.Float);
        c.AddParameter("CoverMove", AnimatorControllerParameterType.Float);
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
        RigAnimatorParameters.Ensure(c);

        var parameters = c.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name == "Grounded") parameters[i].defaultBool = true;
            if (parameters[i].name == "WalkPlay" || parameters[i].name == "RunPlay" || parameters[i].name == "CrouchPlay" || parameters[i].name == "CoverSide")
                parameters[i].defaultFloat = 1f;
        }
        c.parameters = parameters;
    }

    static AnimatorControllerLayer[] RenameLayer(AnimatorController ctrl, int index, string name)
    {
        var layers = ctrl.layers;
        layers[index].name = name;
        return layers;
    }

    static void BuildBaseLayer(AnimatorController ctrl)
    {
        var sm = ctrl.layers[0].stateMachine;
        ctrl.layers = RenameLayer(ctrl, 0, RigAnimatorLayers.BaseLocomotion);
        sm.name = RigAnimatorLayers.BaseLocomotion;
        foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);

        // Standing states
        var idle = sm.AddState("Idle");
        idle.motion = Clip(K + "Idles/HumanM@MilitaryIdle01.fbx") ?? Clip(K + "Idles/HumanM@Idle01.fbx");

        var walk = sm.AddState("Walk");
        walk.motion = Directional("Walk", K + "Movement/Walk/", "HumanM@Walk01_", ".fbx");
        walk.speedParameterActive = true;
        walk.speedParameter = "WalkPlay";

        var run = sm.AddState("Run");
        run.motion = Directional("Run", K + "Movement/Run/", "HumanM@Run01_", ".fbx");
        run.speedParameterActive = true;
        run.speedParameter = "RunPlay";

        // Crouch + 8-Way Crouch Walk states
        var crouchIdle = sm.AddState("CrouchIdle");
        crouchIdle.motion = DirectClip(TacDir + "Crouch_Idle.anim");

        var crouchWalk = sm.AddState("CrouchWalk");
        crouchWalk.motion = DirectionalDirect("CrouchWalk", TacDir, "CrouchWalk_");
        crouchWalk.speedParameterActive = true;
        crouchWalk.speedParameter = "CrouchPlay";

        // Low & High Tactical Cover states
        var coverLow = sm.AddState("CoverLow");
        coverLow.motion = CoverTree("CoverLowTree", lowCover: true);

        var coverHigh = sm.AddState("CoverHigh");
        coverHigh.motion = CoverTree("CoverHighTree", lowCover: false);

        sm.defaultState = idle;

        // Standing transitions
        Transition(idle, walk, 0.16f,
            (AnimatorConditionMode.Greater, 0.15f, "Speed"),
            (AnimatorConditionMode.IfNot, 0f, "Crouching"),
            (AnimatorConditionMode.IfNot, 0f, "InCover"));
        Transition(walk, idle, 0.18f,
            (AnimatorConditionMode.Less, 0.10f, "Speed"));
        Transition(walk, run, 0.18f,
            (AnimatorConditionMode.Greater, 2.8f, "Speed"),
            (AnimatorConditionMode.IfNot, 0f, "Crouching"));
        Transition(run, walk, 0.18f,
            (AnimatorConditionMode.Less, 2.6f, "Speed"));

        // Stand <-> Crouch transitions
        Transition(idle, crouchIdle, 0.16f,
            (AnimatorConditionMode.If, 0f, "Crouching"),
            (AnimatorConditionMode.IfNot, 0f, "InCover"));
        Transition(crouchIdle, idle, 0.16f,
            (AnimatorConditionMode.IfNot, 0f, "Crouching"),
            (AnimatorConditionMode.IfNot, 0f, "InCover"));

        Transition(walk, crouchWalk, 0.16f,
            (AnimatorConditionMode.If, 0f, "Crouching"),
            (AnimatorConditionMode.IfNot, 0f, "InCover"));
        Transition(run, crouchWalk, 0.18f,
            (AnimatorConditionMode.If, 0f, "Crouching"));
        Transition(crouchWalk, walk, 0.16f,
            (AnimatorConditionMode.IfNot, 0f, "Crouching"),
            (AnimatorConditionMode.Greater, 0.15f, "Speed"));
        Transition(crouchWalk, idle, 0.16f,
            (AnimatorConditionMode.IfNot, 0f, "Crouching"),
            (AnimatorConditionMode.Less, 0.15f, "Speed"));

        Transition(crouchIdle, crouchWalk, 0.15f,
            (AnimatorConditionMode.Greater, 0.12f, "Speed"),
            (AnimatorConditionMode.If, 0f, "Crouching"),
            (AnimatorConditionMode.IfNot, 0f, "InCover"));
        Transition(crouchWalk, crouchIdle, 0.16f,
            (AnimatorConditionMode.Less, 0.08f, "Speed"));

        // Cover transitions (enter from any grounded locomotion state)
        foreach (var src in new[] { idle, walk, run, crouchIdle, crouchWalk })
        {
            Transition(src, coverLow, 0.14f,
                (AnimatorConditionMode.If, 0f, "InCover"),
                (AnimatorConditionMode.Equals, 1f, "CoverHeight"));
            Transition(src, coverHigh, 0.14f,
                (AnimatorConditionMode.If, 0f, "InCover"),
                (AnimatorConditionMode.Equals, 2f, "CoverHeight"));
        }

        Transition(coverLow, coverHigh, 0.15f,
            (AnimatorConditionMode.If, 0f, "InCover"),
            (AnimatorConditionMode.Equals, 2f, "CoverHeight"));
        Transition(coverHigh, coverLow, 0.15f,
            (AnimatorConditionMode.If, 0f, "InCover"),
            (AnimatorConditionMode.Equals, 1f, "CoverHeight"));

        // Exit cover (pop-up peek, corner peek, or cover detach)
        Transition(coverLow, crouchIdle, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "InCover"),
            (AnimatorConditionMode.If, 0f, "Crouching"));
        Transition(coverLow, idle, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "InCover"),
            (AnimatorConditionMode.IfNot, 0f, "Crouching"));

        Transition(coverHigh, crouchIdle, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "InCover"),
            (AnimatorConditionMode.If, 0f, "Crouching"));
        Transition(coverHigh, idle, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "InCover"),
            (AnimatorConditionMode.IfNot, 0f, "Crouching"));

        // Jump & InAir states
        var jump = sm.AddState("JumpStart");
        jump.motion = Clip(Starter + "Jump--Jump.anim.fbx");
        var air = sm.AddState("InAir");
        air.motion = Clip(Starter + "Jump--InAir.anim.fbx");
        var land = sm.AddState("Land");
        land.motion = Clip(Starter + "Locomotion--Walk_N_Land.anim.fbx");
        Transition(jump, air, 0.12f, null, true, 0.72f);
        Transition(air, land, 0.08f, (AnimatorConditionMode.If, 0f, "Grounded"));
        Transition(land, crouchIdle, 0.14f, new[] { (AnimatorConditionMode.If, 0f, "Crouching") }, true, 0.75f);
        Transition(land, idle, 0.15f, null, true, 0.82f);
        foreach (var from in new[] { idle, walk, run, crouchIdle, crouchWalk })
            Transition(from, air, 0.12f, (AnimatorConditionMode.IfNot, 0f, "Grounded"));

        var anyToJump = sm.AddAnyStateTransition(jump);
        anyToJump.hasExitTime = false; anyToJump.duration = 0.06f;
        anyToJump.AddCondition(AnimatorConditionMode.If, 0, "Jump");
        anyToJump.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
        anyToJump.canTransitionToSelf = false;

        // Death states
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
        ctrl.AddLayer(RigAnimatorLayers.FirearmOverride);
        var layers = ctrl.layers;
        layers[1].avatarMask = mask;
        layers[1].defaultWeight = 0f;   // TacticalCharacterAnimation drives it: 1.0 while a firearm is drawn, 0 in DualRigMelee
        layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
        ctrl.layers = layers;
        var sm = ctrl.layers[1].stateMachine;
        foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);

        // Clean shoulder-calibrated two-handed weapon holds & ADS!
        var p90 = sm.AddState("P90_Move");
        p90.motion = AimTree("P90_Aim", "Aim",
            DirectClip(TacDir + "P90_Ready.anim"),
            DirectClip(TacDir + "P90_Aim.anim"));

        var pistol = sm.AddState("M1911_Move");
        pistol.motion = AimTree("M1911_Aim", "Aim",
            DirectClip(TacDir + "M1911_Ready.anim"),
            DirectClip(TacDir + "M1911_Aim.anim"));

        sm.defaultState = p90;
        Transition(p90, pistol, 0.18f, (AnimatorConditionMode.Equals, 1f, "Weapon"));
        Transition(pistol, p90, 0.18f, (AnimatorConditionMode.Equals, 0f, "Weapon"));

        var p90Sprint = sm.AddState("P90_Sprint");
        p90Sprint.motion = DirectClip(TacDir + "Weapon_Sprint.anim");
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
        pistolSprint.motion = DirectClip(TacDir + "Weapon_Sprint.anim");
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
        p90Fire.motion = DirectClip(TacDir + "P90_Fire.anim");
        AddAction(sm, p90Fire, "Fire", 0, 0.03f, 0.85f);

        var pistolFire = sm.AddState("M1911_Fire");
        pistolFire.motion = DirectClip(TacDir + "M1911_Fire.anim");
        AddAction(sm, pistolFire, "Fire", 1, 0.03f, 0.85f);

        var p90Reload = sm.AddState("P90_Reload");
        p90Reload.motion = Clip(K + "Combat/AssaultRifle/HumanM@AssaultRifle_Reload01.fbx");
        AddAction(sm, p90Reload, "Reload", 0, 0.08f, 0.95f);

        var pistolReload = sm.AddState("M1911_Reload");
        pistolReload.motion = Clip(K + "Combat/Gun/HumanM@Gun_Reload01.fbx");
        AddAction(sm, pistolReload, "Reload", 1, 0.08f, 0.95f);
    }

    static void BuildHitLayer(AnimatorController ctrl, AvatarMask mask)
    {
        ctrl.AddLayer(RigAnimatorLayers.HitReactions);
        var layers = ctrl.layers;
        layers[2].avatarMask = mask;
        layers[2].defaultWeight = 0.38f;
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

    static BlendTree Directional(string name, string folder, string prefix, string ext)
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
            tree.AddChild(Clip(folder + prefix + suffix + ext), pos);
        return tree;
    }

    static BlendTree DirectionalDirect(string name, string folder, string prefix)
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
            tree.AddChild(DirectClip(folder + prefix + suffix + ".anim"), pos);
        return tree;
    }

    static BlendTree CoverTree(string name, bool lowCover)
    {
        var tree = new BlendTree
        {
            name = name,
            blendType = BlendTreeType.FreeformCartesian2D,
            blendParameter = "CoverSide",
            blendParameterY = "CoverMove",
            useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(tree, ControllerPath);
        string tag = lowCover ? "CoverLow" : "CoverHigh";
        tree.AddChild(DirectClip($"{TacDir}{tag}_Left.anim"), new Vector2(-1f, 0f));
        tree.AddChild(DirectClip($"{TacDir}{tag}_Right.anim"), new Vector2(1f, 0f));
        tree.AddChild(DirectClip($"{TacDir}{tag}_MoveLeft.anim"), new Vector2(-1f, 1f));
        tree.AddChild(DirectClip($"{TacDir}{tag}_MoveRight.anim"), new Vector2(1f, 1f));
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

    static AnimationClip DirectClip(string path)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null) Debug.LogWarning("Missing authored tactical clip: " + path);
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
        var back = state.AddTransition(sm.states.First(s => s.state.name == (weapon == 1 ? "M1911_Move" : "P90_Move")).state);
        back.hasExitTime = true;
        back.exitTime = exit;
        back.duration = 0.08f;
        back.hasFixedDuration = true;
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

        var freshAvatar = AssetDatabase.LoadAllAssetsAtPath(RigFbxPath).OfType<Avatar>().FirstOrDefault() ?? anim.avatar;
        var model = anim.gameObject;
        Object.DestroyImmediate(anim, true);
        anim = model.AddComponent<Animator>();
        anim.avatar = freshAvatar;
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Also ensure SkinnedMeshRenderer points cleanly to the repaired Nicholas_Mesh
        var freshFbx = AssetDatabase.LoadAssetAtPath<GameObject>(RigFbxPath);
        var freshSmr = freshFbx != null ? freshFbx.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
        var bodySmr = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
        if (freshSmr != null && bodySmr != null)
        {
            bodySmr.sharedMesh = freshSmr.sharedMesh;
            var boneMap = model.GetComponentsInChildren<Transform>(true)
                .GroupBy(t => t.name)
                .ToDictionary(g => g.Key, g => g.First());
            bodySmr.bones = freshSmr.bones
                .Select(fb => fb != null && boneMap.TryGetValue(fb.name, out var dst) ? dst : null)
                .ToArray();
            if (freshSmr.rootBone != null && boneMap.TryGetValue(freshSmr.rootBone.name, out var rb))
                bodySmr.rootBone = rb;
            // Sync bone rest positions in prefab instance to match repaired shoulder pivots!
            foreach (var srcBone in freshFbx.GetComponentsInChildren<Transform>(true))
            {
                if (srcBone.name == "LeftShoulder" || srcBone.name == "LeftUpperArm" ||
                    srcBone.name == "RightShoulder" || srcBone.name == "RightUpperArm")
                {
                    var dstBone = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == srcBone.name);
                    if (dstBone != null)
                    {
                        dstBone.localPosition = srcBone.localPosition;
                        dstBone.localRotation = srcBone.localRotation;
                        dstBone.localScale = Vector3.one;
                    }
                }
            }
        }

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
        bool avatarOk = anim.avatar != null && anim.avatar.isValid;
        bool handOk = hand != null;
        PrefabUtility.UnloadPrefabContents(root);
        return "avatar=" + avatarOk + " hand=" + handOk;
    }
}
