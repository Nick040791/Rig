using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Linq;

public static class ApplyGrittyPost
{
    const string ProfilePath = "Assets/Scenes/Backrooms_TacticalProfile.asset";
    const string ScenePath = "Assets/Scenes/Backrooms_TPose.unity";

    public static string Run()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null) return "missing profile";
        var ca = profile.components.OfType<ColorAdjustments>().FirstOrDefault();
        var wb = profile.components.OfType<WhiteBalance>().FirstOrDefault();
        var tm = profile.components.OfType<Tonemapping>().FirstOrDefault();
        var bloom = profile.components.OfType<Bloom>().FirstOrDefault();
        var grain = profile.components.OfType<FilmGrain>().FirstOrDefault();
        var vignette = profile.components.OfType<Vignette>().FirstOrDefault();
        var smh = profile.components.OfType<ShadowsMidtonesHighlights>().FirstOrDefault();
        if (ca != null)
        {
            ca.postExposure.Override(-0.40f);
            ca.contrast.Override(24f);
            ca.saturation.Override(-26f);
            ca.colorFilter.Override(new Color(0.95f, 0.96f, 0.90f));
        }
        if (wb != null) { wb.temperature.Override(-8f); wb.tint.Override(2f); }
        if (tm != null) tm.mode.Override(TonemappingMode.Neutral);
        if (bloom != null) { bloom.threshold.Override(1.0f); bloom.intensity.Override(0.12f); bloom.scatter.Override(0.55f); }
        if (grain != null) { grain.intensity.Override(0.18f); grain.response.Override(0.72f); }
        if (vignette != null) { vignette.intensity.Override(0.45f); vignette.smoothness.Override(0.52f); }
        if (smh != null)
        {
            smh.shadows.Override(new Vector4(0.95f, 0.97f, 1.02f, -0.10f));
            smh.midtones.Override(new Vector4(1.00f, 0.98f, 0.95f, -0.04f));
            smh.highlights.Override(new Vector4(1.01f, 0.98f, 0.90f, -0.02f));
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();

        var scene = EditorSceneManager.OpenScene(ScenePath);
        RenderSettings.ambientIntensity = 0.72f;
        RenderSettings.ambientSkyColor = new Color(0.28f, 0.29f, 0.24f);
        RenderSettings.ambientEquatorColor = new Color(0.17f, 0.17f, 0.14f);
        RenderSettings.ambientGroundColor = new Color(0.08f, 0.08f, 0.07f);
        RenderSettings.fogColor = new Color(0.045f, 0.050f, 0.043f);
        RenderSettings.fogDensity = 0.016f;
        var key = Object.FindObjectsByType<Light>(FindObjectsInactive.Include).FirstOrDefault(l => l.name == "OverheadShadowLight");
        if (key != null)
        {
            key.intensity = 0.55f;
            key.colorTemperature = 5200f;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return "applied gritty post: exposure=-0.40 contrast=24 saturation=-26 grain=0.18 vignette=0.45";
    }
}
