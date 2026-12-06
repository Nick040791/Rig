using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using System.Linq;

public static class LightingLookProbe
{
    const string Path = "Assets/Scenes/Backrooms_TacticalProfile.asset";

    public static string Apply(int variant)
    {
        var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Path);
        var wb = p.components.OfType<WhiteBalance>().First();
        var ca = p.components.OfType<ColorAdjustments>().First();
        var tm = p.components.OfType<Tonemapping>().First();
        var bloom = p.components.OfType<Bloom>().First();
        var grain = p.components.OfType<FilmGrain>().First();
        var caBer = p.components.OfType<ChromaticAberration>().First();
        wb.tint.overrideState = true;
        ca.postExposure.overrideState = true;
        ca.contrast.overrideState = true;
        ca.colorFilter.overrideState = true;
        ca.saturation.overrideState = true;
        tm.mode.overrideState = true;
        bloom.intensity.overrideState = true;
        grain.intensity.overrideState = true;
        caBer.intensity.overrideState = true;

        tm.mode.value = TonemappingMode.ACES;
        bloom.intensity.value = 0.35f;
        grain.intensity.value = 0.06f;
        caBer.intensity.value = 0f;
        ca.postExposure.value = 0f;
        ca.contrast.value = 10f;
        ca.saturation.value = -12f;
        wb.tint.value = 10f;

        if (variant == 0)
        {
            ca.colorFilter.value = new Color(1f, 0.90f, 0.95f);
        }
        else if (variant == 1)
        {
            ca.colorFilter.value = new Color(1f, 0.85f, 0.90f);
            ca.postExposure.value = 0.10f;
        }
        else if (variant == 2)
        {
            ca.colorFilter.value = new Color(1f, 0.92f, 0.96f);
            ca.saturation.value = -22f;
        }
        else if (variant == 3)
        {
            tm.mode.value = TonemappingMode.Neutral;
            ca.colorFilter.value = new Color(1f, 0.93f, 0.97f);
            ca.contrast.value = 6f;
            ca.saturation.value = -10f;
        }
        else if (variant == 4)
        {
            tm.mode.value = TonemappingMode.Neutral;
            ca.colorFilter.value = new Color(1f, 0.88f, 0.93f);
            ca.contrast.value = 8f;
            ca.saturation.value = -12f;
            ca.postExposure.value = 0.10f;
        }
        else if (variant >= 5)
        {
            // Natural neutral grade plus a less flat, less green environment.
            tm.mode.value = TonemappingMode.Neutral;
            ca.colorFilter.value = new Color(1f, 0.93f, 0.97f);
            ca.contrast.value = 6f;
            ca.saturation.value = -10f;
            ca.postExposure.value = 0f;
            var light = Object.FindObjectsByType<Light>(FindObjectsInactive.Include).FirstOrDefault(l => l.name == "OverheadShadowLight");
            if (light != null)
            {
                light.useColorTemperature = true;
                light.colorTemperature = 5200f;
                light.color = new Color(1f, 0.98f, 0.94f);
                light.intensity = variant == 5 ? 0.55f : (variant == 6 ? 0.75f : 0.45f);
            }
            RenderSettings.ambientIntensity = variant == 5 ? 0.85f : (variant == 6 ? 0.75f : 1.0f);
            RenderSettings.fogDensity = variant == 5 ? 0.015f : (variant == 6 ? 0.012f : 0.018f);
            RenderSettings.fogColor = new Color(0.075f, 0.078f, 0.070f);
        }
        return "variant=" + variant;
    }

    public static string Restore()
    {
        var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Path);
        var wb = p.components.OfType<WhiteBalance>().First();
        var ca = p.components.OfType<ColorAdjustments>().First();
        var tm = p.components.OfType<Tonemapping>().First();
        var bloom = p.components.OfType<Bloom>().First();
        var grain = p.components.OfType<FilmGrain>().First();
        var caBer = p.components.OfType<ChromaticAberration>().First();
        tm.mode.value = TonemappingMode.ACES;
        wb.tint.value = -3f;
        ca.postExposure.value = 0.16f;
        ca.contrast.value = 13f;
        ca.colorFilter.value = new Color(1f, 0.99f, 0.95f);
        ca.saturation.value = -14f;
        bloom.intensity.value = 0.56f;
        grain.intensity.value = 0.13f;
        caBer.intensity.value = 0.03f;
        var light = Object.FindObjectsByType<Light>(FindObjectsInactive.Include).FirstOrDefault(l => l.name == "OverheadShadowLight");
        if (light != null)
        {
            light.useColorTemperature = true;
            light.colorTemperature = 4200f;
            light.color = new Color(1f, 0.99f, 0.94f);
            light.intensity = 0.26f;
        }
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.fogDensity = 0.02f;
        RenderSettings.fogColor = new Color(0.08f, 0.085f, 0.068f);
        return "restored";
    }
}