using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

/// Step 2: Addressables group Zone1_BaseMap (uncompressed local bundles for desktop, Pack Together By Label: scenes stay one bundle per cell, shared materials/kit mesh/shader live in a single 'zone1-shared' bundle) holding MapData, every Near/Distant
/// cell scene and the shared materials/kit mesh. Idempotent. Scenes are Addressable only (not in Build Settings,
/// except WorldData which is the entry scene).
public static class Zone1AddressablesSetup
{
    public const string GroupName = "Zone1_BaseMap";
    public static readonly string[] Labels = { "zone1", "zone1-near", "zone1-distant", "zone1-shared" };

    [MenuItem("Tools/Nicholas/Zone 1/5 Setup Addressables")]
    public static string Run()
    {
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        if (settings == null) return "Addressables settings unavailable";

        var group = settings.FindGroup(GroupName);
        if (group == null)
            group = settings.CreateGroup(GroupName, false, false, false, null, typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        var bundled = group.GetSchema<BundledAssetGroupSchema>() ?? group.AddSchema<BundledAssetGroupSchema>();
        bundled.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
        bundled.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
        bundled.Compression = BundledAssetGroupSchema.BundleCompressionMode.Uncompressed;
        bundled.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogetherByLabel;
        bundled.IncludeInBuild = true;
        var cu = group.GetSchema<ContentUpdateGroupSchema>() ?? group.AddSchema<ContentUpdateGroupSchema>();
        cu.StaticContent = true;     // "Cannot Change Post Release": desktop local content

        foreach (var l in Labels) settings.AddLabel(l);
        for (int cy = 0; cy < 3; cy++) for (int cx = 0; cx < 3; cx++) settings.AddLabel("zone1-cell-" + cx + "-" + cy);

        int n = 0;
        var wanted = new System.Collections.Generic.HashSet<string>();
        void Entry(string path, string address, params string[] labels)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) { Debug.LogWarning("[Zone1] missing asset for addressable: " + path); return; }
            wanted.Add(guid);
            var e = settings.CreateOrMoveEntry(guid, group, false, false);
            e.address = address;
            foreach (var l in labels) e.SetLabel(l, true, true, false);
            n++;
        }

        // remove entries whose asset no longer exists (e.g. the old chunked-base prefabs)
        foreach (var e in group.entries.ToList())
            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(e.guid))) { settings.RemoveAssetEntry(e.guid, false); }

        Entry(Zone1MapBuilder.MapPath, Zone1Grid.MapDataAddress, "zone1");
        for (int cy = 0; cy < 3; cy++)
            for (int cx = 0; cx < 3; cx++)
            {
                Entry(Zone1MapBuilder.NearPath(cx, cy), Zone1Grid.NearAddress(cx, cy), "zone1", "zone1-near", "zone1-cell-" + cx + "-" + cy);
                Entry(Zone1MapBuilder.DistantPath(cx, cy), Zone1Grid.DistantAddress(cx, cy), "zone1", "zone1-distant", "zone1-cell-" + cx + "-" + cy);
            }
        // Shared dependencies as explicit entries so URP Lit and the kit meshes live in ONE bundle each instead of being
        // duplicated into every cell/prefab bundle (Analyze: "Check Duplicate Bundle Dependencies").
        foreach (var f in Directory.GetFiles(Zone1KitBuilder.MatDir, "*.mat"))
            Entry(f.Replace('\\', '/'), "Zone1/Shared/" + Path.GetFileNameWithoutExtension(f), "zone1-shared");
        Entry(Zone1KitBuilder.FbxPath, "Zone1/Shared/Zone1Kit", "zone1-shared");
        foreach (var cp in Zone1CivilianBuilder.SharedAssets())
            Entry(cp, "Zone1/Shared/Civilians/" + Path.GetFileName(cp), "zone1-shared");

        // drop entries this setup no longer asks for (e.g. unmerged civilian pack materials)
        foreach (var e in group.entries.ToList())
            if (!wanted.Contains(e.guid)) settings.RemoveAssetEntry(e.guid, false);

        // WorldData is the entry scene: Build Settings only (plus TestArena, untouched).
        var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!scenes.Exists(s => s.path == Zone1MapBuilder.WorldPath)) scenes.Add(new EditorBuildSettingsScene(Zone1MapBuilder.WorldPath, true));
        EditorBuildSettings.scenes = scenes.ToArray();

        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        string msg = $"Zone1 addressables: group={GroupName} entries={n} compression={bundled.Compression} bundleMode={bundled.BundleMode}";
        Debug.Log("[Zone1] " + msg);
        return msg;
    }
}
