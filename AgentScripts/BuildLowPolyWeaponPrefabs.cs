using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildLowPolyWeaponPrefabs
{
    const string SourceRoot = "Assets/Low Poly Weapons VOL.1/Prefabs/";
    const string OutputRoot = "Assets/Resources/Weapons/LowPoly/";
    static readonly string[] Weapons =
    {
        "AK74", "Bennelli_M4", "Flash", "M107", "M1911", "M2_50cal",
        "M249", "M4_8", "RGD-5", "RPG7", "Smoke", "Uzi"
    };

    const string MaterialPath = "Assets/Materials/Weapons/LowPoly_Gun.mat";

    // The pack ships a built-in-pipeline Standard material, which renders magenta under URP.
    static Material EnsureUrpMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "LowPoly_Gun" };
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Low Poly Weapons VOL.1/Textures_Guns.png");
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Metallic", 0.15f);
        mat.SetFloat("_Smoothness", 0.28f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    public static int Build()
    {
        Directory.CreateDirectory(OutputRoot);
        var gunMaterial = EnsureUrpMaterial();
        foreach (string weapon in Weapons)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourceRoot + weapon + ".prefab");
            if (source == null) throw new FileNotFoundException("Missing Low Poly weapon prefab", weapon);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = weapon;
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;
            StripRuntimeComponents(instance);
            ApplyMaterial(instance, gunMaterial);

            if (weapon == "M2_50cal")
            {
                var gun = instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Gun");
                if (gun == null) throw new MissingComponentException("M2_50cal has no Gun child");
                gun.SetParent(instance.transform, true);
                foreach (var child in instance.transform.Cast<Transform>().Where(c => c != gun).ToArray())
                    Object.DestroyImmediate(child.gameObject);
            }

            PrefabUtility.SaveAsPrefabAsset(instance, OutputRoot + weapon + ".prefab");
            Object.DestroyImmediate(instance);
        }

        var rpg = AssetDatabase.LoadAssetAtPath<GameObject>(SourceRoot + "RPG7.prefab");
        var rpgInstance = (GameObject)PrefabUtility.InstantiatePrefab(rpg);
        PrefabUtility.UnpackPrefabInstance(rpgInstance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        rpgInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        rpgInstance.transform.localScale = Vector3.one;
        var rocket = rpgInstance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Rocket");
        if (rocket == null) throw new MissingComponentException("RPG7 has no Rocket child");
        rocket.SetParent(null, true);
        rocket.name = "RPG7_Rocket";
        StripRuntimeComponents(rocket.gameObject);
        ApplyMaterial(rocket.gameObject, gunMaterial);
        PrefabUtility.SaveAsPrefabAsset(rocket.gameObject, OutputRoot + "RPG7_Rocket.prefab");
        Object.DestroyImmediate(rocket.gameObject);
        Object.DestroyImmediate(rpgInstance);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Built Low Poly loadout prefabs: " + string.Join(", ", Weapons) + ", plus RPG7_Rocket.");
        return 0;
    }

    static void ApplyMaterial(GameObject root, Material material)
    {
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = material;
            renderer.sharedMaterials = mats;
        }
    }

    static void StripRuntimeComponents(GameObject root)
    {
        foreach (var col in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
        foreach (var body in root.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
        foreach (var audio in root.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(audio);
        foreach (var animator in root.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(animator);
    }
}
