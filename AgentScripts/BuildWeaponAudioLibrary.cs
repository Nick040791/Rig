using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// One-shot builder for the imported Free Weapon Sound Effects library.
/// Run: unity command script run --file AgentScripts/BuildWeaponAudioLibrary.cs --entry BuildWeaponAudioLibrary.Build
public static class BuildWeaponAudioLibrary
{
    const string PackRoot = "Assets/FreeWeaponSFX_v1.1/";
    const string AssetPath = "Assets/Resources/WeaponAudioLibrary.asset";
    static readonly HashSet<string> configured = new HashSet<string>();

    public static int Build()
    {
        configured.Clear();
        var library = AssetDatabase.LoadAssetAtPath<WeaponAudioLibrary>(AssetPath);
        if (library == null)
        {
            library = ScriptableObject.CreateInstance<WeaponAudioLibrary>();
            AssetDatabase.CreateAsset(library, AssetPath);
        }

        library.p90 = Rifle("P90", new Vector2(0.97f, 1.03f), 0.80f, 0.35f, 2.20f);
        library.m1911 = new WeaponAudioLibrary.WeaponSet
        {
            weaponName = "M1911",
            shots = Clips(
                "Handgun/Gunshots/sfx_wpn_hgn_gunshot_01.wav",
                "Handgun/Gunshots/sfx_wpn_hgn_gunshot_02.wav",
                "Handgun/Gunshots/sfx_wpn_hgn_gunshot_03.wav"),
            tails = Clips(
                "Handgun/Gunshots/sfx_wpn_hgn_tail_01.wav",
                "Handgun/Gunshots/sfx_wpn_hgn_tail_02.wav"),
            reloadStages = Clips(
                "Handgun/Reload/sfx_wpn_hgn_reload_01_slideLock.wav",
                "Handgun/Reload/sfx_wpn_hgn_reload_02_magOut.wav",
                "Handgun/Reload/sfx_wpn_hgn_reload_03_magDraw.wav",
                "Handgun/Reload/sfx_wpn_hgn_reload_04_magIn.wav",
                "Handgun/Reload/sfx_wpn_hgn_reload_05_charge.wav"),
            equip = Clips(
                "Handgun/Foley/sfx_wpn_hgn_foley_equip_01.wav",
                "Handgun/Foley/sfx_wpn_hgn_foley_equip_02.wav"),
            shotVolume = 0.85f,
            tailVolume = 0.90f,
            tailChance = 0.80f,
            shotPitch = new Vector2(0.98f, 1.02f),
            reloadVolume = 1.10f,
            equipVolume = 1.80f,
        };

        var additional = new List<WeaponAudioLibrary.WeaponSet>
        {
            Rifle("Uzi", new Vector2(1.07f, 1.13f), 0.66f, 0.22f, 1.80f),
            Rifle("M4_8", new Vector2(0.96f, 1.03f), 0.80f, 0.35f, 2.00f),
            Rifle("AK74", new Vector2(0.87f, 0.94f), 0.86f, 0.45f, 2.00f),
            Rifle("M249", new Vector2(0.82f, 0.90f), 0.86f, 0.42f, 2.00f),
            Shotgun(),
            Rifle("M107", new Vector2(0.74f, 0.80f), 0.98f, 0.90f, 2.20f),
            Rifle("M2_50cal", new Vector2(0.77f, 0.84f), 0.94f, 0.72f, 2.20f),
            Launcher(),
            Throwable("RGD-5"),
            Throwable("Smoke"),
            Throwable("Flash"),
        };
        library.additional = additional.ToArray();
        library.explosion = Clip("GrenadeLauncher/sfx_wpn_gl_explosion.wav");
        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        int missing = 0;
        foreach (var spec in PlayerCombat.Loadout)
        {
            var set = library.For(spec.name);
            if (set == null)
            {
                Debug.LogError("No audio set for " + spec.name);
                missing++;
                continue;
            }
            if (spec.kind == PlayerWeaponKind.Hitscan || spec.kind == PlayerWeaponKind.Rocket)
            {
                if (set.shots == null || set.shots.Length == 0 || set.shots.Any(c => c == null)) missing++;
                if (set.tails != null && set.tails.Any(c => c == null)) missing++;
            }
            if (set.reloadStages == null || set.reloadStages.Length == 0 || set.reloadStages.Any(c => c == null)) missing++;
            if (set.equip == null || set.equip.Length == 0 || set.equip.Any(c => c == null)) missing++;
        }
        if (library.explosion == null) missing++;
        if (missing > 0) throw new InvalidDataException("Weapon audio validation failed for " + missing + " clip groups");
        Debug.Log("WeaponAudioLibrary built and validated for all " + PlayerCombat.Loadout.Length + " loadout entries.");
        return 0;
    }

    static WeaponAudioLibrary.WeaponSet Rifle(string name, Vector2 pitch, float volume, float tailChance, float equipVolume)
    {
        return new WeaponAudioLibrary.WeaponSet
        {
            weaponName = name,
            shots = Clips(
                "AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_01.wav",
                "AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_02.wav",
                "AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_03.wav"),
            tails = Clips(
                "AssaultRifle/Gunshots/sfx_wpn_ar_tail_01.wav",
                "AssaultRifle/Gunshots/sfx_wpn_ar_tail_02.wav"),
            reloadStages = Clips(
                "AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav",
                "AssaultRifle/Reload/sfx_wpn_ar_reload_02_magDraw.wav",
                "AssaultRifle/Reload/sfx_wpn_ar_reload_03_magIn.wav",
                "AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav"),
            equip = Clips(
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav",
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_02.wav"),
            shotVolume = volume,
            tailVolume = 0.90f,
            tailChance = tailChance,
            shotPitch = pitch,
            reloadVolume = 1.10f,
            equipVolume = equipVolume,
        };
    }

    static WeaponAudioLibrary.WeaponSet Shotgun()
    {
        return new WeaponAudioLibrary.WeaponSet
        {
            weaponName = "Bennelli_M4",
            shots = Clips(
                "Shotgun/Gunshots/sfx_wpn_sgn_gunshot_01.wav",
                "Shotgun/Gunshots/sfx_wpn_sgn_gunshot_02.wav",
                "Shotgun/Gunshots/sfx_wpn_sgn_gunshot_03.wav"),
            tails = Clips(
                "Shotgun/Gunshots/sfx_wpn_sgn_tail_01.wav",
                "Shotgun/Gunshots/sfx_wpn_sgn_tail_02.wav"),
            reloadStages = Clips(
                "Shotgun/Reload/sfx_wpn_sgn_reload_01_charge.wav",
                "Shotgun/Reload/sfx_wpn_sgn_reload_02_pumpBack.wav",
                "Shotgun/Reload/sfx_wpn_sgn_reload_03_shellDraw.wav",
                "Shotgun/Reload/sfx_wpn_sgn_reload_04_chambering.wav",
                "Shotgun/Reload/sfx_wpn_sgn_reload_05_pumpForward.wav"),
            equip = Clips(
                "Shotgun/Foley/sfx_wpn_sgn_foley_equip_01.wav",
                "Shotgun/Foley/sfx_wpn_sgn_foley_equip_02.wav"),
            shotVolume = 0.92f,
            tailVolume = 0.90f,
            tailChance = 0.75f,
            shotPitch = new Vector2(0.96f, 1.02f),
            reloadVolume = 1.10f,
            equipVolume = 1.80f,
        };
    }

    static WeaponAudioLibrary.WeaponSet Launcher()
    {
        return new WeaponAudioLibrary.WeaponSet
        {
            weaponName = "RPG7",
            shots = Clips("GrenadeLauncher/sfx_wpn_gl_fire.wav"),
            reloadStages = Clips(
                "GrenadeLauncher/sfx_wpn_gl_reload_01_breechOpen.wav",
                "GrenadeLauncher/sfx_wpn_gl_reload_02_casingExtract.wav",
                "GrenadeLauncher/sfx_wpn_gl_reload_03_projectileInsert.wav",
                "GrenadeLauncher/sfx_wpn_gl_reload_04_breechClose.wav"),
            equip = Clips(
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav",
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_02.wav"),
            shotVolume = 0.92f,
            tailChance = 0f,
            shotPitch = new Vector2(0.82f, 0.88f),
            reloadVolume = 1.10f,
            equipVolume = 2f,
        };
    }

    static WeaponAudioLibrary.WeaponSet Throwable(string name)
    {
        return new WeaponAudioLibrary.WeaponSet
        {
            weaponName = name,
            shots = new AudioClip[0],
            tails = new AudioClip[0],
            reloadStages = Clips(
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav",
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_02.wav"),
            equip = Clips(
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav",
                "AssaultRifle/Foley/sfx_wpn_ar_foley_equip_02.wav"),
            tailChance = 0f,
            reloadVolume = 0.75f,
            equipVolume = 1.2f,
        };
    }

    static AudioClip[] Clips(params string[] paths) => paths.Select(Clip).ToArray();

    static AudioClip Clip(string relativePath)
    {
        string path = PackRoot + relativePath;
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) throw new FileNotFoundException("Missing weapon audio clip: " + path);
        ConfigureImport(path);
        return clip;
    }

    static void ConfigureImport(string path)
    {
        if (!configured.Add(path)) return;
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
