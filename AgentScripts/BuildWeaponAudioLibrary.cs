using UnityEditor;
using UnityEngine;

/// One-shot builder for the imported Free Weapon Sound Effects library.
/// Run: unity command script run --file AgentScripts/BuildWeaponAudioLibrary.cs --entry BuildWeaponAudioLibrary.Build
public static class BuildWeaponAudioLibrary
{
    const string PackRoot = "Assets/FreeWeaponSFX_v1.1/";
    const string AssetPath = "Assets/Resources/WeaponAudioLibrary.asset";

    public static int Build()
    {
        var p90 = new WeaponAudioLibrary.WeaponSet
        {
            weaponName = "P90",
            shots = new[]
            {
                Clip("AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_01.wav"),
                Clip("AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_02.wav"),
                Clip("AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_03.wav"),
            },
            tails = new[]
            {
                Clip("AssaultRifle/Gunshots/sfx_wpn_ar_tail_01.wav"),
                Clip("AssaultRifle/Gunshots/sfx_wpn_ar_tail_02.wav"),
            },
            reloadStages = new[]
            {
                Clip("AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav"),
                Clip("AssaultRifle/Reload/sfx_wpn_ar_reload_02_magDraw.wav"),
                Clip("AssaultRifle/Reload/sfx_wpn_ar_reload_03_magIn.wav"),
                Clip("AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav"),
            },
            equip = new[]
            {
                Clip("AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav"),
                Clip("AssaultRifle/Foley/sfx_wpn_ar_foley_equip_02.wav"),
            },
            shotVolume = 0.80f,
            tailVolume = 0.90f,
            tailChance = 0.35f,
            shotPitch = new Vector2(0.97f, 1.03f),
            reloadVolume = 1.10f,
            equipVolume = 2.20f,
        };

        var m1911 = new WeaponAudioLibrary.WeaponSet
        {
            weaponName = "M1911",
            shots = new[]
            {
                Clip("Handgun/Gunshots/sfx_wpn_hgn_gunshot_01.wav"),
                Clip("Handgun/Gunshots/sfx_wpn_hgn_gunshot_02.wav"),
                Clip("Handgun/Gunshots/sfx_wpn_hgn_gunshot_03.wav"),
            },
            tails = new[]
            {
                Clip("Handgun/Gunshots/sfx_wpn_hgn_tail_01.wav"),
                Clip("Handgun/Gunshots/sfx_wpn_hgn_tail_02.wav"),
            },
            reloadStages = new[]
            {
                Clip("Handgun/Reload/sfx_wpn_hgn_reload_01_slideLock.wav"),
                Clip("Handgun/Reload/sfx_wpn_hgn_reload_02_magOut.wav"),
                Clip("Handgun/Reload/sfx_wpn_hgn_reload_03_magDraw.wav"),
                Clip("Handgun/Reload/sfx_wpn_hgn_reload_04_magIn.wav"),
                Clip("Handgun/Reload/sfx_wpn_hgn_reload_05_charge.wav"),
            },
            equip = new[]
            {
                Clip("Handgun/Foley/sfx_wpn_hgn_foley_equip_01.wav"),
                Clip("Handgun/Foley/sfx_wpn_hgn_foley_equip_02.wav"),
            },
            shotVolume = 0.85f,
            tailVolume = 0.90f,
            tailChance = 0.80f,
            shotPitch = new Vector2(0.98f, 1.02f),
            reloadVolume = 1.10f,
            equipVolume = 1.80f,
        };

        var library = AssetDatabase.LoadAssetAtPath<WeaponAudioLibrary>(AssetPath);
        if (library == null)
        {
            library = ScriptableObject.CreateInstance<WeaponAudioLibrary>();
            AssetDatabase.CreateAsset(library, AssetPath);
        }

        library.p90 = p90;
        library.m1911 = m1911;
        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("WeaponAudioLibrary built: P90 " + p90.shots.Length + " shots / " + p90.reloadStages.Length +
                  " reload stages; M1911 " + m1911.shots.Length + " shots / " + m1911.reloadStages.Length + " reload stages.");
        return 0;
    }

    static AudioClip Clip(string relativePath)
    {
        string path = PackRoot + relativePath;
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null)
            throw new System.IO.FileNotFoundException("Missing weapon audio clip: " + path);

        ConfigureImport(path);
        return clip;
    }

    static void ConfigureImport(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as AudioImporter;
        if (importer == null) return;

        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.preloadAudioData = true;
        importer.defaultSampleSettings = settings;
        importer.loadInBackground = false;
        importer.SaveAndReimport();
    }
}
