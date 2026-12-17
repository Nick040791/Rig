using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// One-shot builder for surface-aware footstep and impact audio.
/// Run: unity command script run --file AgentScripts/BuildSurfaceAudioLibrary.cs --entry BuildSurfaceAudioLibrary.Build
public static class BuildSurfaceAudioLibrary
{
    const string FootRoot = "Assets/Footsteps - Essentials/";
    const string ImpactRoot = "Assets/RegularImpactsSFX/";
    const string AssetPath = "Assets/Resources/SurfaceAudioLibrary.asset";
    static readonly HashSet<string> configuredImpactClips = new HashSet<string>();

    public static int Build()
    {
        var sets = new List<SurfaceAudioLibrary.SurfaceSet>();

        var dirty = FootSet(SurfaceType.DirtyGround, "DirtyGround", 1.70f,
            Impacts("ImpactBigMuffled01"));
        var grass = FootSet(SurfaceType.Grass, "Grass", 2.00f,
            Impacts("ImpactBigSoft01", "ImpactBigMuffled01"));
        var gravel = FootSet(SurfaceType.Gravel, "Gravel", 1.00f,
            Impacts("ImpactStrongLight01", "ImpactRaw01"));
        var leaves = FootSet(SurfaceType.Leaves, "Leaves", 1.50f,
            Impacts("ImpactLightRaw01", "ImpactBigSoft01"));
        var metal = FootSet(SurfaceType.Metal, "Metal", 1.60f,
            Impacts("ImpactMetal01"));
        var mud = FootSet(SurfaceType.Mud, "Mud", 1.40f,
            Impacts("ImpactBigMuffled01"));
        var rock = FootSet(SurfaceType.Rock, "Rock", 1.10f,
            Impacts("ImpactStrong01", "ImpactHighDry01"));
        var sand = FootSet(SurfaceType.Sand, "Sand", 1.50f,
            Impacts("ImpactBigSoft01", "ImpactBigMuffled01"));
        var snow = FootSet(SurfaceType.Snow, "Snow", 1.40f,
            Impacts("ImpactBigSoft01", "ImpactBigMuffled01"));
        var tile = FootSet(SurfaceType.Tile, "Tile", 1.70f,
            Impacts("ImpactHighDry01", "ImpactSimple01", "ImpactRaw01"));
        var water = FootSet(SurfaceType.Water, "Water", 1.30f,
            Impacts("ImpactBigSoft01", "ImpactBigMuffled01"));
        var wood = FootSet(SurfaceType.Wood, "Wood", 1.20f,
            Impacts("ImpactWoodRaw01", "ImpactWoodMetal01"));

        var concrete = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Concrete,
            walk = tile.walk,
            run = tile.run,
            land = tile.land,
            jump = tile.jump,
            stepGain = 1.70f,
            landGain = 1.20f,
            impacts = Impacts("ImpactStrong01", "ImpactHighDry01", "ImpactRaw01"),
            impactVolume = 0.60f
        };

        var drywall = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Drywall,
            walk = Array.Empty<AudioClip>(),
            run = Array.Empty<AudioClip>(),
            land = Array.Empty<AudioClip>(),
            jump = Array.Empty<AudioClip>(),
            stepGain = 1f,
            landGain = 1f,
            impacts = Impacts("ImpactHighDry01", "ImpactBigMuffled01"),
            impactVolume = 0.52f
        };

        var flesh = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Flesh,
            walk = Array.Empty<AudioClip>(),
            run = Array.Empty<AudioClip>(),
            land = Array.Empty<AudioClip>(),
            jump = Array.Empty<AudioClip>(),
            stepGain = 1f,
            landGain = 1f,
            impacts = Impacts("ImpactPunchBag01"),
            impactVolume = 0.62f
        };

        var glass = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Glass,
            walk = Array.Empty<AudioClip>(),
            run = Array.Empty<AudioClip>(),
            land = Array.Empty<AudioClip>(),
            jump = Array.Empty<AudioClip>(),
            stepGain = 1f,
            landGain = 1f,
            impacts = Impacts("ImpactBottles01", "ImpactJar01"),
            impactVolume = 0.58f
        };

        var plastic = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Plastic,
            walk = Array.Empty<AudioClip>(),
            run = Array.Empty<AudioClip>(),
            land = Array.Empty<AudioClip>(),
            jump = Array.Empty<AudioClip>(),
            stepGain = 1f,
            landGain = 1f,
            impacts = Impacts("ImpactPlasticRaw01"),
            impactVolume = 0.55f
        };

        var fallback = new SurfaceAudioLibrary.SurfaceSet
        {
            surface = SurfaceType.Default,
            walk = dirty.walk,
            run = dirty.run,
            land = dirty.land,
            jump = dirty.jump,
            stepGain = 1.60f,
            landGain = 1.20f,
            impacts = concrete.impacts,
            impactVolume = 0.58f
        };

        sets.Add(fallback);
        sets.Add(dirty);
        sets.Add(grass);
        sets.Add(gravel);
        sets.Add(leaves);
        sets.Add(metal);
        sets.Add(mud);
        sets.Add(rock);
        sets.Add(sand);
        sets.Add(snow);
        sets.Add(tile);
        sets.Add(water);
        sets.Add(wood);
        sets.Add(concrete);
        sets.Add(drywall);
        sets.Add(flesh);
        sets.Add(glass);
        sets.Add(plastic);

        var library = AssetDatabase.LoadAssetAtPath<SurfaceAudioLibrary>(AssetPath);
        if (library == null)
        {
            library = ScriptableObject.CreateInstance<SurfaceAudioLibrary>();
            AssetDatabase.CreateAsset(library, AssetPath);
        }

        library.surfaces = sets.ToArray();
        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("SurfaceAudioLibrary built: " + sets.Count + " surface sets, " +
                  sets.Sum(s => (s.walk?.Length ?? 0) + (s.run?.Length ?? 0) + (s.land?.Length ?? 0) +
                                (s.jump?.Length ?? 0) + (s.impacts?.Length ?? 0)) + " clip references.");
        return 0;
    }

    static SurfaceAudioLibrary.SurfaceSet FootSet(SurfaceType surface, string folderName, float stepGain, AudioClip[] impacts)
    {
        string surfaceFolder = FootRoot + "Footsteps_" + folderName + "/";
        string walk = surfaceFolder + "Footsteps_" + folderName + "_Walk";
        string run = surfaceFolder + "Footsteps_" + folderName + "_Run";
        string jump = folderName == "DirtyGround"
            ? surfaceFolder + "Footsteps_DirtyGround_Land"
            : surfaceFolder + "Footsteps_" + folderName + "_Jump";

        var land = Clips(jump, 3, "Land");
        var jumpStart = Clips(jump, 2, "Start");
        if (folderName == "Water")
        {
            land = Clips(jump, 3);
            jumpStart = Clips(jump, 2);
        }

        return new SurfaceAudioLibrary.SurfaceSet
        {
            surface = surface,
            walk = Clips(walk, 6),
            run = Clips(run, 6),
            land = land,
            jump = jumpStart,
            stepGain = stepGain,
            landGain = 1.20f,
            impacts = impacts,
            impactVolume = 0.60f
        };
    }

    static AudioClip[] Impacts(params string[] folders)
    {
        var clips = new List<AudioClip>();
        foreach (string folder in folders)
        {
            var all = Clips(ImpactRoot + folder, 12);
            var shortClips = all.Where(c => c.length <= 2.2f).Take(4).ToList();
            if (shortClips.Count == 0) shortClips = all.Take(4).ToList();
            clips.AddRange(shortClips);
        }

        foreach (var c in clips)
        {
            string path = AssetDatabase.GetAssetPath(c);
            if (configuredImpactClips.Add(path)) ConfigureImpactClip(path);
            c.LoadAudioData();
        }
        return clips.ToArray();
    }

    static void ConfigureImpactClip(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as AudioImporter;
        if (importer == null) return;

        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.preloadAudioData = true;
        importer.defaultSampleSettings = settings;
        importer.forceToMono = true;
        importer.loadInBackground = false;
        importer.SaveAndReimport();
    }

    static AudioClip[] Clips(string folder, int max, string nameFilter = null)
    {
        string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { folder });
        return guids
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            .Where(p => string.IsNullOrEmpty(nameFilter) ||
                        Path.GetFileName(p).IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(p => p, StringComparer.Ordinal)
            .Take(max)
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .Where(c => c != null)
            .ToArray();
    }
}
