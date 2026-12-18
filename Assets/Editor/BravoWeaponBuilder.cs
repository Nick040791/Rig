using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// Bake the static parts of each CASTLE BRAVO URP weapon into a single draw.
public static class BravoWeaponBuilder
{
    const string Source = "Assets/Low Poly Weapon Series V 1/Prefabs/";
    const string Output = "Assets/Resources/Weapons/Bravo";

    [MenuItem("Tools/Rig/Bake CASTLE BRAVO arsenal")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets/Resources/Weapons", "Bravo");
        foreach (string name in new[] { "AR_W", "AR_X", "Pistol_R", "ShotGun_P", "Launcher_G" })
            Bake("New/Weapons/" + name, name);
        Bake("New/Bullets/Grenade_E", "Grenade_E");
        Bake("Previous/Grenades/Frag_Grenade_A", "Frag");
        Bake("Previous/Grenades/Smoke Grenade_A", "Smoke");
        Bake("Previous/Grenades/Flash Grenade_A", "Flash");
        AssetDatabase.SaveAssets();
        UpdateBot("NicholasBot", true);
        UpdateBot("InsurgentBot", false);
    }

    static void Bake(string source, string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Source + source + ".prefab");
        var parts = prefab.GetComponentsInChildren<MeshRenderer>();
        var material = parts.Select(p => p.sharedMaterial).Distinct().Single();
        if (!material || parts.Any(p => p.sharedMaterials.Length != 1))
            throw new InvalidOperationException("Expected one shared atlas on " + source);
        var combine = parts.Select(p => new CombineInstance {
            mesh = p.GetComponent<MeshFilter>().sharedMesh,
            transform = prefab.transform.worldToLocalMatrix * p.localToWorldMatrix
        }).ToArray();
        string path = Output + "/" + name;
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path + ".asset");
        if (!mesh) AssetDatabase.CreateAsset(mesh = new Mesh { name = name }, path + ".asset");
        mesh.Clear();
        mesh.CombineMeshes(combine);
        if (mesh.vertexCount != combine.Sum(p => p.mesh.vertexCount))
            throw new InvalidOperationException("Missing geometry in " + source);
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        var root = new GameObject(name);
        try
        {
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterial = material;
            PrefabUtility.SaveAsPrefabAsset(root, path + ".prefab");
            Debug.Log($"Bravo {name} {parts.Length} parts, {mesh.vertexCount} vertices, bounds {mesh.bounds}");
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void UpdateBot(string name, bool nicholas)
    {
        string path = "Assets/Resources/" + name + ".prefab";
        if (!AssetDatabase.LoadAssetAtPath<GameObject>(path)) return;
        using var editing = new PrefabUtility.EditPrefabContentsScope(path);
        var root = editing.prefabContentsRoot;
        var socket = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "WeaponSocket");
        EquipBot(socket, root.GetComponent<BotBrain>(), nicholas);
    }

    public static void EquipBot(Transform socket, BotBrain brain, bool nicholas)
    {
        foreach (var old in socket.Cast<Transform>().ToArray()) Object.DestroyImmediate(old.gameObject);
        var spec = PlayerCombat.Loadout[nicholas ? 0 : 2];
        var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/" + spec.model + ".prefab");
        var gun = (GameObject)PrefabUtility.InstantiatePrefab(source, socket);
        Quaternion mount = nicholas ? TacticalCharacterAnimation.HandMountFix : Quaternion.Euler(0,90,0);
        gun.transform.localPosition = (nicholas ? mount * spec.gripInHand : new Vector3(.06f,.02f,.02f)) - mount * spec.gripCanonical;
        gun.transform.localRotation = mount * Quaternion.Euler(spec.mountEuler);
        var muzzle = new GameObject("Muzzle").transform;
        muzzle.SetParent(gun.transform, false);
        muzzle.localRotation = Quaternion.Inverse(Quaternion.Euler(spec.mountEuler));
        muzzle.localPosition = muzzle.localRotation * spec.muzzlePos;
        brain.weaponMuzzle = muzzle;
    }
}
