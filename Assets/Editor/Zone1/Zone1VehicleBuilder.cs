using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// Wraps the imported car and military vehicle prefabs into drivable Zone 1 vehicles (rigidbody, colliders, ballistic surface,
/// wheel arrays, weapons) under Assets/Levels/Zone1/Vehicles, and removes the packs' demo scenes and stray pipeline assets.
public static class Zone1VehicleBuilder
{
    public const string OutDir = "Assets/Levels/Zone1/Vehicles";
    const string CarsDir = "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars";
    const string MilDir = "Assets/ithappy/Military_Free/Prefabs/Vehicles";

    static readonly string[] CarNames =
    {
        "Classic Car_9", "Hatchback Car_15", "N Van_10", "N_Muscle Car_10", "Pick Up_11", "Police Car N_4", "Sport Car_39", "Monster Truck_12",
    };

    [MenuItem("Tools/Nicholas/Zone 1/Build Vehicles")]
    public static string Run()
    {
        Directory.CreateDirectory(OutDir);
        RemoveDemoContent();
        int n = 0;
        foreach (var c in CarNames) if (BuildCar(c)) n++;
        if (BuildHummer()) n++;
        if (BuildTank()) n++;
        if (BuildTruck()) n++;
        if (BuildHelis()) n += 3;
        if (BuildSoldier()) n++;
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        return $"Vehicles built: {n}";
    }

    public static string CarPath(string src) => $"{OutDir}/Z1_Car_{src.Replace(' ', '_')}.prefab";
    public const string HummerPath = OutDir + "/Z1_Hummer.prefab", TankPath = OutDir + "/Z1_Tank.prefab", TruckPath = OutDir + "/Z1_Truck.prefab";

    static void RemoveDemoContent()
    {
        foreach (var p in new[]
        {
            CarsDir + "/Scene", CarsDir + "/Urp", "Assets/ithappy/Military_Free/Scenes", "Assets/ithappy/Military_Free/Render_Pipeline_Convert", "Assets/ithappy/Military_Free/Skyboxes",
        })
            if (AssetDatabase.IsValidFolder(p)) AssetDatabase.DeleteAsset(p);
    }

    // ------------------------------------------------------------------ helpers
    static Bounds LocalBounds(Transform root, Transform within = null)
    {
        within ??= root;
        bool any = false; Bounds b = default;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            var wb = r.bounds;
            // transform the 8 corners into `within` space
            for (int i = 0; i < 8; i++)
            {
                var corner = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var l = within.InverseTransformPoint(corner);
                if (!any) { b = new Bounds(l, Vector3.zero); any = true; } else b.Encapsulate(l);
            }
        }
        return b;
    }

    /// Instantiates `srcPath` under a new wrapper root, re-centred so the pivot is at ground level in the middle of the footprint.
    static GameObject Wrap(string name, string srcPath, out Transform model, out Bounds bounds)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
        if (src == null) { Debug.LogWarning("[Zone1] missing vehicle source " + srcPath); model = null; bounds = default; return null; }
        var root = new GameObject(name);
        model = ((GameObject)PrefabUtility.InstantiatePrefab(src, root.transform)).transform;
        model.localPosition = Vector3.zero; model.localRotation = Quaternion.identity;
        var b = LocalBounds(model, root.transform);
        model.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        bounds = new Bounds(new Vector3(0f, b.size.y * 0.5f, 0f), b.size);
        return root;
    }

    static void StripPhysics(GameObject root)
    {
        foreach (var rb in root.GetComponentsInChildren<Rigidbody>()) Object.DestroyImmediate(rb);
    }

    static BoxCollider EnsureBox(GameObject root, Bounds b, float shrink = 0.95f)
    {
        if (root.GetComponentInChildren<Collider>() != null) return null;
        var c = root.AddComponent<BoxCollider>();
        c.center = b.center; c.size = b.size * shrink;
        return c;
    }

    static Transform[] FindWheels(Transform model, System.Func<string, bool> match)
    {
        return model.GetComponentsInChildren<Transform>(true).Where(t => t != model && match(t.name.ToLowerInvariant())).ToArray();
    }

    static float WheelRadius(Transform[] wheels, float fallback)
    {
        foreach (var w in wheels)
        {
            var rs = w.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) continue;
            float r = rs.Select(x => x.bounds.extents.y).Max();
            if (r > 0.05f) return r;
        }
        return fallback;
    }

    static void Finish(GameObject root, string path, VehicleBody body, Bounds b, float mass, float hp, bool liftable, BallisticMaterialType mat, float laneOffset)
    {
        var rb = root.GetComponent<Rigidbody>() ?? root.AddComponent<Rigidbody>();
        rb.mass = mass; rb.isKinematic = true; rb.interpolation = RigidbodyInterpolation.None;
        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
        body.maxHealth = hp; body.health = hp; body.liftable = liftable; body.laneOffset = laneOffset;
        body.length = b.size.z; body.impactRadius = Mathf.Clamp(b.size.z * 1.1f, 5f, 9f);
        var surf = root.GetComponent<BallisticSurface>() ?? root.AddComponent<BallisticSurface>();
        surf.materialType = mat; surf.isIndestructible = false; surf.thicknessMeters = 0.12f;
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }

    // ------------------------------------------------------------------ civilian cars
    static bool BuildCar(string srcName)
    {
        var root = Wrap("Z1_Car_" + srcName.Replace(' ', '_'), $"{CarsDir}/Prefabs/{srcName}.prefab", out var model, out var b);
        if (root == null) return false;
        StripPhysics(root);
        EnsureBox(root, b);
        var car = root.AddComponent<CarAgent>();
        car.wheels = FindWheels(model, n => n.Contains("tire") || n.Contains("wheel"));
        car.wheelRadius = WheelRadius(car.wheels, 0.4f);
        car.wheelAxis = Vector3.right;
        float mass = Mathf.Clamp(b.size.x * b.size.y * b.size.z * 55f, 900f, 4000f);
        bool monster = srcName.StartsWith("Monster");
        Finish(root, CarPath(srcName), car, b, mass, monster ? 450f : 250f, true, BallisticMaterialType.ThinMetal, 3.2f);
        return true;
    }

    // ------------------------------------------------------------------ military
    static Transform AddGun(GameObject root, Transform model, Bounds b, Vector3 localPos, out Transform muzzle)
    {
        var gunSrc = AssetDatabase.LoadAssetAtPath<GameObject>(MilDir + "/Machine_gun_004.prefab");
        muzzle = null;
        if (gunSrc == null) return null;
        var pivot = new GameObject("RoofGun").transform;
        pivot.SetParent(root.transform, false); pivot.localPosition = localPos;
        var gun = ((GameObject)PrefabUtility.InstantiatePrefab(gunSrc, pivot)).transform;
        gun.localPosition = Vector3.zero; gun.localRotation = Quaternion.identity;
        var gb = LocalBounds(gun, pivot);
        gun.localPosition = new Vector3(-gb.center.x, -gb.min.y, -gb.center.z);       // sit on the roof, centred on the pivot
        var m = new GameObject("Muzzle").transform;
        m.SetParent(pivot, false);
        m.localPosition = new Vector3(0f, gb.size.y * 0.55f, gb.size.z * 0.5f);
        muzzle = m;
        foreach (var c in pivot.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        return pivot;
    }

    static bool BuildHummer()
    {
        var root = Wrap("Z1_Hummer", MilDir + "/Hummer_003.prefab", out var model, out var b);
        if (root == null) return false;
        StripPhysics(root);
        EnsureBox(root, b);
        var mv = root.AddComponent<MilitaryVehicle>();
        mv.weapon = MilitaryVehicle.Weapon.MachineGun;
        mv.wheels = FindWheels(model, n => n.StartsWith("wheel"));
        mv.wheelRadius = WheelRadius(mv.wheels, 0.43f); mv.wheelAxis = Vector3.right;
        mv.turret = AddGun(root, model, b, new Vector3(0f, b.size.y, -0.3f), out mv.muzzle);
        mv.patrolSpeed = 6f; mv.pursueSpeed = 14f; mv.engageRange = 60f; mv.holdDistance = 22f; mv.bulletDamage = 7f;
        Finish(root, HummerPath, mv, b, 2800f, 300f, true, BallisticMaterialType.HeavySteel, 2.8f);
        return true;
    }

    static bool BuildTank()
    {
        var root = Wrap("Z1_Tank", MilDir + "/Tank_006.prefab", out var model, out var b);
        if (root == null) return false;
        StripPhysics(root);
        var tower = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("Tank_tower"));
        var gun = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("Tank_gun"));
        // one box for the hull (the prefab ships without colliders, and tread/wheel parts must not each get one)
        var bc = root.AddComponent<BoxCollider>();
        bc.center = b.center; bc.size = new Vector3(b.size.x, b.size.y * 0.9f, b.size.z) * 0.95f;
        var mv = root.AddComponent<MilitaryVehicle>();
        mv.weapon = MilitaryVehicle.Weapon.Cannon;
        mv.turret = tower;
        if (gun != null)
        {
            var m = new GameObject("Muzzle").transform;
            m.SetParent(gun, false); m.localPosition = new Vector3(0f, 0f, 4.9f);
            mv.muzzle = m;
        }
        mv.patrolSpeed = 5f; mv.pursueSpeed = 9f; mv.engageRange = 85f; mv.holdDistance = 38f; mv.turretDegPerSec = 70f;
        mv.impactRadius = 9f;
        Finish(root, TankPath, mv, b, 40000f, 1200f, false, BallisticMaterialType.HeavySteel, 2.8f);
        return true;
    }

    static bool BuildTruck()
    {
        var root = Wrap("Z1_Truck", CarsDir + "/Prefabs/Military Vehicle_3.prefab", out var model, out var b);
        if (root == null) return false;
        StripPhysics(root);
        EnsureBox(root, b);
        var mv = root.AddComponent<MilitaryVehicle>();
        mv.weapon = MilitaryVehicle.Weapon.MachineGun;
        mv.wheels = FindWheels(model, n => n.Contains("tire") || n.Contains("wheel"));
        mv.wheelRadius = WheelRadius(mv.wheels, 0.55f); mv.wheelAxis = Vector3.right;
        mv.turret = AddGun(root, model, b, new Vector3(0f, b.size.y, 0.4f), out mv.muzzle);
        mv.patrolSpeed = 6f; mv.pursueSpeed = 11f; mv.engageRange = 55f; mv.holdDistance = 20f; mv.bulletDamage = 7f; mv.cargo = 4;
        Finish(root, TruckPath, mv, b, 9000f, 600f, false, BallisticMaterialType.HeavySteel, 2.8f);
        return true;
    }

    // ------------------------------------------------------------------ helicopters
    const string HeliDir = "Assets/Low Poly Helicopters Pack Free";
    public static string HeliPath(string role) => $"{OutDir}/Z1_Heli_{role}.prefab";
    public const string SoldierPath = OutDir + "/Z1_Soldier.prefab";

    static bool BuildHelis()
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(HeliDir + "/Models/Textures/PaletteTextureDiffuse.png");
        string matPath = OutDir + "/Z1_HeliPalette.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
        mat.SetTexture("_BaseMap", tex); mat.mainTexture = tex; mat.SetColor("_BaseColor", Color.white); mat.SetFloat("_Smoothness", 0.25f); mat.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(mat);
        bool ok = BuildHeli("Attack", "Heli_3", HelicopterAgent.Role.Attack, 350f, 24f, mat);
        ok &= BuildHeli("Transport", "Heli_2", HelicopterAgent.Role.Transport, 650f, 22f, mat);
        ok &= BuildHeli("Heavy", "Heli_1", HelicopterAgent.Role.Heavy, 1000f, 20f, mat);
        return ok;
    }

    static bool BuildHeli(string role, string srcName, HelicopterAgent.Role r, float hp, float speed, Material mat)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{HeliDir}/Prefabs/{srcName}.prefab");
        if (src == null) { Debug.LogWarning("[Zone1] missing helicopter " + srcName); return false; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
        PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        go.name = "Z1_Heli_" + role;
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        var rends = go.GetComponentsInChildren<Renderer>();
        foreach (var rd in rends) { rd.sharedMaterial = mat; rd.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; }

        var body = go.GetComponentsInChildren<Transform>().First(t => t.name == "Body");
        var bb = body.GetComponent<Renderer>().bounds;
        var box = go.AddComponent<BoxCollider>(); box.center = bb.center; box.size = bb.size * 0.92f;

        var mains = go.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Rotor") && !t.name.StartsWith("Rotor_Back")).ToArray();
        var tail = go.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name.StartsWith("Rotor_Back"));
        var muzzle = new GameObject("Muzzle").transform;
        muzzle.SetParent(go.transform, false); muzzle.localPosition = new Vector3(0f, bb.min.y + bb.size.y * 0.2f, bb.max.z - 0.4f);

        var h = go.AddComponent<HelicopterAgent>();
        h.role = r; h.maxHealth = hp; h.health = hp; h.cruiseSpeed = speed; h.attackSpeed = speed * 1.2f;
        h.mainRotors = mains;
        h.mainAxes = mains.Select(t => t.InverseTransformDirection(Vector3.up)).ToArray();
        h.tailRotor = tail; if (tail != null) h.tailAxis = tail.InverseTransformDirection(Vector3.right);
        h.muzzle = muzzle;
        h.orbitRadius = r == HelicopterAgent.Role.Attack ? 38f : 50f;

        var rb = go.GetComponent<Rigidbody>() ?? go.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; rb.mass = 4000f;
        var surf = go.AddComponent<BallisticSurface>(); surf.materialType = BallisticMaterialType.HeavySteel; surf.isIndestructible = false; surf.thicknessMeters = 0.1f;
        PrefabUtility.SaveAsPrefabAsset(go, HeliPath(role));
        Object.DestroyImmediate(go);
        return true;
    }

    // ------------------------------------------------------------------ soldier
    static bool BuildSoldier()
    {
        const string root = "Assets/LowPolySoldiers_demo";
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(root + "/Soldier_demo_Prefab.prefab");
        AnimationClip Clip(string f) => AssetDatabase.LoadAllAssetsAtPath($"{root}/animation/{f}.FBX").OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        var idle = Clip("demo_combat_idle"); var run = Clip("demo_combat_run"); var shoot = Clip("demo_combat_shoot");
        if (src == null || idle == null || run == null || shoot == null) { Debug.LogWarning("[Zone1] soldier assets missing"); return false; }

        string ctrlPath = OutDir + "/Soldier.controller";
        AssetDatabase.DeleteAsset(ctrlPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        var sm = ctrl.layers[0].stateMachine;
        var sIdle = sm.AddState("Idle"); sIdle.motion = idle;
        var sRun = sm.AddState("Run"); sRun.motion = run;
        var sShoot = sm.AddState("Shoot"); sShoot.motion = shoot;
        sm.defaultState = sIdle;
        EditorUtility.SetDirty(ctrl);

        var go = new GameObject("Z1_Soldier");
        var model = (GameObject)PrefabUtility.InstantiatePrefab(src, go.transform);
        model.transform.localPosition = Vector3.zero; model.transform.localRotation = Quaternion.identity;
        var smr = model.GetComponentInChildren<SkinnedMeshRenderer>();
        float h = smr != null ? smr.bounds.size.y : 1.8f;
        float scale = Mathf.Clamp(1.85f / Mathf.Max(0.5f, h), 0.3f, 1.5f);
        model.transform.localScale = Vector3.one * scale;
        var anim = model.GetComponent<Animator>() ?? model.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl; anim.applyRootMotion = false; anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        foreach (var s in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { s.updateWhenOffscreen = false; s.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion; s.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off; }

        var cap = go.AddComponent<CapsuleCollider>(); cap.center = new Vector3(0f, 0.9f, 0f); cap.radius = 0.3f; cap.height = 1.8f;
        var rb = go.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        var cb = go.AddComponent<Combatant>();
        cb.displayName = "SOLDIER"; cb.maxHealth = 100f; cb.health = 100f; cb.isPlayer = false; cb.tintOnDamage = false; cb.splatterBlood = true;
        var agent = go.AddComponent<SoldierAgent>(); agent.animator = anim; agent.hitCapsule = cap;
        PrefabUtility.SaveAsPrefabAsset(go, SoldierPath);
        Debug.Log($"[Zone1] soldier scale {scale:F3} (mesh height {h:F2})");
        Object.DestroyImmediate(go);
        return true;
    }
}
