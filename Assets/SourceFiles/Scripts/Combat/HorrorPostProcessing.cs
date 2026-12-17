using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// Horror post-processing controller.
/// Adjusts vignette, film grain, chromatic aberration, and color grading
/// for a tense horror atmosphere. Reacts to flashlight state — darker and
/// grainier when the light is off, cleaner when it's on.
public class HorrorPostProcessing : MonoBehaviour
{
    [Header("Volume")]
    [Tooltip("Post-process volume to tune. If null, searches the scene for one.")]
    public Volume volume;

    [Header("Horror Tone")]
    [Tooltip("Vignette intensity when flashlight is off (0-1).")]
    [Range(0f, 1f)] public float vignetteDark = 0.45f;
    [Tooltip("Vignette intensity when flashlight is on (0-1).")]
    [Range(0f, 1f)] public float vignetteLight = 0.15f;
    [Tooltip("Film grain intensity when flashlight is off (0-1).")]
    [Range(0f, 1f)] public float grainDark = 0.35f;
    [Tooltip("Film grain intensity when flashlight is on (0-1).")]
    [Range(0f, 1f)] public float grainLight = 0.10f;
    [Tooltip("Chromatic aberration intensity (subtle lens distortion for unease).")]
    [Range(0f, 1f)] public float chromaticAberration = 0.12f;
    [Tooltip("Color temperature shift — negative = colder/bluer (horror feel).")]
    public float colorTemperature = -8f;
    [Tooltip("Saturation reduction — desaturates for a grim, washed-out look.")]
    [Range(0f, 1f)] public float saturationReduction = 0.25f;
    [Tooltip("Contrast boost for deep shadows.")]
    public float contrastBoost = 12f;

    [Header("Flashlight Reaction")]
    [Tooltip("How quickly post-processing adapts to flashlight state changes.")]
    public float adaptSpeed = 4f;

    Vignette vignetteVol;
    FilmGrain grainVol;
    ChromaticAberration chromaticVol;
    ColorAdjustments colorVol;
    bool hasVignette, hasGrain, hasChromatic, hasColor;
    float targetVignette, targetGrain;
    float currentVignette, currentGrain;

    void Awake()
    {
        if (volume == null)
            volume = FindAnyObjectByType<Volume>();
        if (volume == null)
        {
            Debug.LogWarning("[HorrorPostProcessing] No Volume found in scene — post-processing will not be tuned.");
            return;
        }

        CacheVolumeComponents();
    }

    void CacheVolumeComponents()
    {
        if (volume.profile == null) return;

        // Vignette
        if (volume.profile.TryGet(out Vignette v))
        {
            vignetteVol = v;
            hasVignette = true;
        }
        // Film Grain
        if (volume.profile.TryGet(out FilmGrain g))
        {
            grainVol = g;
            hasGrain = true;
        }
        // Chromatic Aberration
        if (volume.profile.TryGet(out ChromaticAberration c))
        {
            chromaticVol = c;
            hasChromatic = true;
        }
        // Color Adjustments
        if (volume.profile.TryGet(out ColorAdjustments col))
        {
            colorVol = col;
            hasColor = true;
            ApplyColorGrading();
        }
    }

    void ApplyColorGrading()
    {
        if (!hasColor || colorVol == null) return;
        colorVol.postExposure.overrideState = true;
        colorVol.postExposure.value = -0.15f; // slightly darker overall
        colorVol.contrast.overrideState = true;
        colorVol.contrast.value = contrastBoost;
        colorVol.colorFilter.overrideState = true;
        colorVol.colorFilter.value = new Color(1f, 0.95f, 0.9f, 1f); // slight warm tint for flashlight
        colorVol.hueShift.overrideState = true;
        colorVol.hueShift.value = 0f;
        colorVol.saturation.overrideState = true;
        colorVol.saturation.value = -saturationReduction;
    }

    void Start()
    {
        // Ensure the flashlight starts with "light on" post-processing
        var combat = GetComponent<PlayerCombat>();
        if (combat != null)
        {
            targetVignette = combat.FlashlightOn ? vignetteLight : vignetteDark;
            targetGrain = combat.FlashlightOn ? grainLight : grainDark;
        }
        else
        {
            targetVignette = vignetteLight;
            targetGrain = grainLight;
        }
        currentVignette = targetVignette;
        currentGrain = targetGrain;
        ApplyValues();
    }

    void Update()
    {
        var combat = GetComponent<PlayerCombat>();
        bool lightOn = combat != null ? combat.FlashlightOn : true;

        targetVignette = lightOn ? vignetteLight : vignetteDark;
        targetGrain = lightOn ? grainLight : grainDark;

        currentVignette = Mathf.Lerp(currentVignette, targetVignette, adaptSpeed * Time.deltaTime);
        currentGrain = Mathf.Lerp(currentGrain, targetGrain, adaptSpeed * Time.deltaTime);

        ApplyValues();
    }

    void ApplyValues()
    {
        if (hasVignette && vignetteVol != null)
        {
            vignetteVol.intensity.overrideState = true;
            vignetteVol.intensity.value = currentVignette;
        }
        if (hasGrain && grainVol != null)
        {
            grainVol.intensity.overrideState = true;
            grainVol.intensity.value = currentGrain;
        }
        if (hasChromatic && chromaticVol != null)
        {
            chromaticVol.intensity.overrideState = true;
            chromaticVol.intensity.value = chromaticAberration;
        }
    }
}