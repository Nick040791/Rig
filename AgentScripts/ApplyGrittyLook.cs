using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using System.Linq;

public static class ApplyGrittyLook
{
    const string ProfilePath = "Assets/Scenes/Backrooms_TacticalProfile.asset";

    public static string Run()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null) return "missing profile";

        var tone = Get<Tonemapping>(profile);
        tone.mode.overrideState = true;
        tone.mode.value = TonemappingMode.Neutral;

        var color = Get<ColorAdjustments>(profile);
        color.postExposure.overrideState = true;
        color.postExposure.value = -0.30f;
        color.contrast.overrideState = true;
        color.contrast.value = 18f;
        color.saturation.overrideState = true;
        color.saturation.value = -20f;
        color.colorFilter.overrideState = true;
        color.colorFilter.value = new Color(0.96f, 0.97f, 0.92f, 1f);

        var white = Get<WhiteBalance>(profile);
        white.temperature.overrideState = true;
        white.temperature.value = -5f;
        white.tint.overrideState = true;
        white.tint.value = 3f;

        var smh = Get<ShadowsMidtonesHighlights>(profile);
        smh.shadows.overrideState = true;
        smh.shadows.value = new Vector4(0.97f, 0.99f, 1.04f, -0.05f);
        smh.midtones.overrideState = true;
        smh.midtones.value = new Vector4(1.00f, 0.99f, 0.96f, -0.02f);
        smh.highlights.overrideState = true;
        smh.highlights.value = new Vector4(1.02f, 0.99f, 0.92f, -0.02f);

        var lift = Get<LiftGammaGain>(profile);
        lift.lift.overrideState = true;
        lift.lift.value = new Vector4(1f, 1f, 1f, -0.02f);
        lift.gamma.overrideState = true;
        lift.gamma.value = new Vector4(1f, 1f, 1f, -0.03f);
        lift.gain.overrideState = true;
        lift.gain.value = new Vector4(1f, 1f, 1f, 0f);

        var bloom = Get<Bloom>(profile);
        bloom.threshold.overrideState = true;
        bloom.threshold.value = 0.85f;
        bloom.intensity.overrideState = true;
        bloom.intensity.value = 0.18f;
        bloom.scatter.overrideState = true;
        bloom.scatter.value = 0.55f;
        bloom.tint.overrideState = true;
        bloom.tint.value = new Color(1f, 0.97f, 0.90f, 1f);

        var grain = Get<FilmGrain>(profile);
        grain.intensity.overrideState = true;
        grain.intensity.value = 0.12f;
        grain.response.overrideState = true;
        grain.response.value = 0.8f;

        var vignette = Get<Vignette>(profile);
        vignette.intensity.overrideState = true;
        vignette.intensity.value = 0.38f;
        vignette.smoothness.overrideState = true;
        vignette.smoothness.value = 0.48f;

        var ca = Get<ChromaticAberration>(profile);
        ca.intensity.overrideState = true;
        ca.intensity.value = 0f;

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return "gritty look applied: exposure -0.30, contrast 18, saturation -20, grain 0.12, vignette 0.38";
    }

    static T Get<T>(VolumeProfile profile) where T : VolumeComponent
    {
        var component = profile.components.OfType<T>().FirstOrDefault();
        if (component != null) return component;
        return profile.Add<T>();
    }
}
