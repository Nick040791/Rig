using UnityEditor;
using UnityEngine;

/// Test props for the Milestone 2 B / Circle interactions: four vehicle weapons from the spec (APC Tow, Heli Rocket Pod,
/// Tank Gatling, Heli Missile) a loose AR_X rifle pickup and the loose M249 machine gun and M32 grenade launcher pickups. Primitive meshes only, no new art. Called from
/// TestArenaBuilder.Run so regenerating the arena keeps them, and from RigM2Setup to add them to the saved scene.
///
/// Layout: a short "combat range" west of the traversal lane (x 82..96, z -22..2), clear of the Milestone 1 test runs.
public static class RigCombatPropsBuilder
{
    public const string RootName = "RigCombatRange";
    public static readonly Vector3 RangeOrigin = new Vector3(86f, 0f, -12f);

    public static GameObject Build(Transform parent)
    {
        var existing = GameObject.Find(RootName);
        if (existing != null) Object.DestroyImmediate(existing);

        var root = new GameObject(RootName);
        root.transform.SetParent(parent, false);

        var hull = Mat("RigCombat_Hull", new Color(0.26f, 0.30f, 0.24f));
        var dark = Mat("RigCombat_Dark", new Color(0.10f, 0.11f, 0.12f));
        var warn = Mat("RigCombat_Warn", new Color(0.92f, 0.70f, 0.10f), 0.35f);
        var crate = Mat("RigCombat_Crate", new Color(0.42f, 0.34f, 0.22f));

        // Turret props face +X (towards the traversal lane) so the player approaches from the front.
        Turret(root.transform, "APC_TowLauncher", "APC TOW", "APC TOW", new Vector3(0f, 0f, -10f), hull, dark, warn,
            weapon =>
            {
                Part(weapon, PrimitiveType.Cylinder, "TowTube", new Vector3(0.2f, 2.15f, 0f), new Vector3(0.28f, 0.9f, 0.28f), new Vector3(0f, 0f, 90f), dark);
                Part(weapon, PrimitiveType.Cube, "TowSight", new Vector3(0.6f, 2.45f, 0.35f), new Vector3(0.35f, 0.2f, 0.2f), Vector3.zero, warn);
            });
        Turret(root.transform, "HeliRocketPod", "Heli Rocket Pod", "Heli Rocket Pod", new Vector3(0f, 0f, -4f), hull, dark, warn,
            weapon =>
            {
                Part(weapon, PrimitiveType.Cube, "PodBody", new Vector3(0.2f, 2.0f, 0f), new Vector3(1.5f, 0.7f, 0.9f), Vector3.zero, dark);
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 2; j++)
                        Part(weapon, PrimitiveType.Cylinder, "Tube" + i + j, new Vector3(1.0f, 1.82f + j * 0.34f, -0.28f + i * 0.28f), new Vector3(0.2f, 0.12f, 0.2f), new Vector3(0f, 0f, 90f), warn);
            });
        Turret(root.transform, "TankGatling", "Tank Gatling", "Tank Gatling", new Vector3(0f, 0f, 2f), hull, dark, warn,
            weapon =>
            {
                for (int i = 0; i < 6; i++)
                {
                    float a = i * Mathf.PI / 3f;
                    Part(weapon, PrimitiveType.Cylinder, "Barrel" + i, new Vector3(0.9f, 2.1f + Mathf.Sin(a) * 0.16f, Mathf.Cos(a) * 0.16f), new Vector3(0.08f, 0.8f, 0.08f), new Vector3(0f, 0f, 90f), dark);
                }
                Part(weapon, PrimitiveType.Cylinder, "Housing", new Vector3(0f, 2.1f, 0f), new Vector3(0.5f, 0.35f, 0.5f), new Vector3(0f, 0f, 90f), warn);
            });
        Turret(root.transform, "HeliMissile", "Heli Missile", "Heli Missile", new Vector3(0f, 0f, 8f), hull, dark, warn,
            weapon =>
            {
                Part(weapon, PrimitiveType.Cylinder, "MissileL", new Vector3(0.5f, 2.05f, -0.4f), new Vector3(0.22f, 1.1f, 0.22f), new Vector3(0f, 0f, 90f), warn);
                Part(weapon, PrimitiveType.Cylinder, "MissileR", new Vector3(0.5f, 2.05f, 0.4f), new Vector3(0.22f, 1.1f, 0.22f), new Vector3(0f, 0f, 90f), warn);
            });

        // A wheel-loadout rifle (instant draw) and the loose machine gun that exists only as a pickup (spec 2.2).
        Pickup(root.transform, "AR_X_Pickup", "AR_X", "Assets/Resources/Weapons/Bravo/AR_X.prefab", 90f, new Vector3(7.5f, 0f, -4f), crate);
        Pickup(root.transform, "M249_Pickup", "M249", "Assets/Resources/Weapons/LowPoly/M249.prefab", 90f, new Vector3(7.5f, 0f, -6.4f), crate);
        Pickup(root.transform, "M32_Pickup", "M32 MGL", "Assets/Resources/Weapons/Bravo/Launcher_G.prefab", 90f, new Vector3(7.5f, 0f, -8.8f), crate);
        return root;
    }

    static Vector3 World(Vector3 local) => RangeOrigin + local;

    static void Turret(Transform parent, string objName, string display, string specName, Vector3 local,
        Material hull, Material dark, Material warn, System.Action<Transform> weaponParts)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        go.transform.position = World(local);
        // Armoured hull and a rotating turret ring.
        Part(go.transform, PrimitiveType.Cube, "Hull", new Vector3(0f, 0.85f, 0f), new Vector3(4.2f, 1.7f, 2.4f), Vector3.zero, hull, collider: true);
        Part(go.transform, PrimitiveType.Cylinder, "TurretRing", new Vector3(0f, 1.8f, 0f), new Vector3(1.4f, 0.12f, 1.4f), Vector3.zero, dark);
        var weapon = new GameObject("StrippableWeapon").transform;
        weapon.SetParent(go.transform, false);
        weaponParts(weapon);

        var stand = new GameObject("InteractPoint").transform;
        stand.SetParent(go.transform, false);
        stand.localPosition = new Vector3(3.0f, 0f, 0f);

        var target = go.AddComponent<RigStripTarget>();
        target.kind = RigStripTarget.TargetKind.Turret;
        target.displayName = display;
        target.turretSpecName = specName;
        target.baseStripSeconds = 3f;
        target.interactRange = 3.6f;
        target.respawnSeconds = 15f;
        target.weaponVisual = weapon;
        target.interactPoint = stand;

        Label(go.transform, display + "\n[B] STRIP", new Vector3(2.9f, 2.9f, 0f));
    }

    static void Pickup(Transform parent, string objName, string weaponName, string prefabPath, float modelYaw, Vector3 local, Material crate)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        go.transform.position = World(local);
        Part(go.transform, PrimitiveType.Cube, "Crate", new Vector3(0f, 0.4f, 0f), new Vector3(1.1f, 0.8f, 0.7f), Vector3.zero, crate, collider: true);

        var weapon = new GameObject("StrippableWeapon").transform;
        weapon.SetParent(go.transform, false);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab != null)
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, weapon);
            model.transform.localPosition = new Vector3(0f, 0.95f, 0f);
            model.transform.localRotation = Quaternion.Euler(0f, modelYaw, 0f);
            foreach (var c in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        }
        var target = go.AddComponent<RigStripTarget>();
        target.kind = RigStripTarget.TargetKind.Pickup;
        target.displayName = weaponName;
        target.pickupWeaponName = weaponName;
        target.interactRange = 2.6f;
        target.respawnSeconds = 10f;
        target.weaponVisual = weapon;
        Label(go.transform, weaponName + "\n[B] PICK UP", new Vector3(0f, 1.9f, 0f));
    }

    static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 scale, Vector3 euler,
        Material mat, bool collider = false)
    {
        var p = GameObject.CreatePrimitive(type);
        p.name = name;
        p.transform.SetParent(parent, false);
        p.transform.localPosition = localPos;
        p.transform.localEulerAngles = euler;
        p.transform.localScale = scale;
        p.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var col = p.GetComponent<Collider>();
        if (!collider) Object.DestroyImmediate(col);
        else
        {
            var bs = p.AddComponent<BallisticSurface>();
            bs.materialType = BallisticMaterialType.HeavySteel;
            bs.isIndestructible = true;
            bs.thicknessMeters = 0.5f;
        }
        return p;
    }

    static void Label(Transform parent, string text, Vector3 local)
    {
        var go = new GameObject("Label");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);   // reads from the +X approach side
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.characterSize = 0.12f;
        tm.fontSize = 48;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(1f, 0.85f, 0.35f);
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font != null)
        {
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }
    }

    static Material Mat(string name, Color color, float smoothness = 0.25f)
    {
        const string dir = "Assets/Levels/TestArena/Materials";
        string path = dir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = Shader.Find("Universal Render Pipeline/Lit");
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0.2f);
        EditorUtility.SetDirty(m);
        return m;
    }
}
