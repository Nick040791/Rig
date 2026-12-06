using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Linq;

public static class ApplyTacticalLighting
{
    const string ProfilePath = "Assets/Scenes/Backrooms_TacticalProfile.asset";

    public static string Run()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null) return "missing profile";

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Tactical lighting and camera grade");
        int group = Undo.GetCurrentGroup();

        Undo.RegisterCompleteObjectUndo(profile, "Tactical lighting grade");
        foreach (var c in profile.components) Undo.RegisterCompleteObjectUndo(c, "Tactical lighting grade");

        var tm = profile.components.OfType<Tonemapping>().First();
        var wb = profile.components.OfType<WhiteBalance>().First();
        var ca = profile.components.OfType<ColorAdjustments>().First();
        var bloom = profile.components.OfType<Bloom>().First();
        var grain = profile.components.OfType<FilmGrain>().First();
        var chroma = profile.components.OfType<ChromaticAberration>().First();

        tm.mode.overrideState = true;
        tm.mode.value = TonemappingMode.Neutral;
        wb.tint.overrideState = true;
        wb.tint.value = 10f;
        ca.postExposure.overrideState = true;
        ca.postExposure.value = 0f;
        ca.contrast.overrideState = true;
        ca.contrast.value = 6f;
        ca.colorFilter.overrideState = true;
        ca.colorFilter.value = new Color(1f, 0.93f, 0.97f);
        ca.saturation.overrideState = true;
        ca.saturation.value = -10f;
        bloom.intensity.overrideState = true;
        bloom.intensity.value = 0.35f;
        grain.intensity.overrideState = true;
        grain.intensity.value = 0.06f;
        chroma.intensity.overrideState = true;
        chroma.intensity.value = 0f;
        EditorUtility.SetDirty(profile);
        foreach (var c in profile.components) EditorUtility.SetDirty(c);

        var light = Object.FindObjectsByType<Light>(FindObjectsInactive.Include).FirstOrDefault(l => l.name == "OverheadShadowLight");
        if (light != null)
        {
            Undo.RecordObject(light, "Tactical key light");
            light.useColorTemperature = true;
            light.colorTemperature = 5200f;
            light.color = new Color(1f, 0.98f, 0.94f);
            light.intensity = 0.55f;
            EditorUtility.SetDirty(light);
        }

        var settingsMethod = typeof(RenderSettings).GetMethod("GetRenderSettings", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        var settings = settingsMethod != null ? settingsMethod.Invoke(null, null) as Object : null;
        if (settings != null) Undo.RecordObject(settings, "Tactical environment");
        RenderSettings.ambientIntensity = 0.85f;
        RenderSettings.fogDensity = 0.015f;
        RenderSettings.fogColor = new Color(0.075f, 0.078f, 0.070f);
        if (settings != null) EditorUtility.SetDirty(settings);

        Undo.FlushUndoRecordObjects();
        Undo.CollapseUndoOperations(group);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        return "applied neutral tactical lighting | key=" + (light != null ? light.intensity.ToString("F2") : "missing") + " undo=" + Undo.GetCurrentGroupName();
    }
}