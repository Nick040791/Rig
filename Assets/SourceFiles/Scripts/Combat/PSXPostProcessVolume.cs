using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// URP Volume override exposing PSXShaderKit's 4x4 PS1 Bayer dithering, color quantization,
/// resolution-independent PSX pixelation, and CRT scanlines inside URP VolumeProfiles.
/// Must reside in its own file matching the class name so Unity serializes its ScriptableObject GUID cleanly.
[Serializable, VolumeComponentMenu("Post-processing/PSX Shader Kit (URP)")]
public sealed class PSXPostProcessVolume : VolumeComponent, IPostProcessComponent
{
    [Tooltip("Overall blend of the PSX Shader Kit post-processing pass (0 = off, 0.88 = Tactical PSX, 1.0 = Classic PS1).")]
    public ClampedFloatParameter intensity = new ClampedFloatParameter(0f, 0f, 1f);

    [Tooltip("Color quantization levels per channel before dithering (256 = 24-bit, 32 = 15-bit PS1, 24 = heavy retro banding).")]
    public ClampedFloatParameter colorDepth = new ClampedFloatParameter(32f, 8f, 256f);

    [Tooltip("Ordered 4x4 PS1 Bayer dither levels per channel (20 = crisp visible PS1 Bayer grain, 16 = heavy retro dither).")]
    public ClampedFloatParameter ditherDepth = new ClampedFloatParameter(20f, 8f, 128f);

    [Tooltip("Scale of the 4x4 PS1 Bayer dither grid relative to virtual PSX pixels (1.0 = 1:1 locked to PSX pixels).")]
    public ClampedFloatParameter ditherScale = new ClampedFloatParameter(1.0f, 0.25f, 2.0f);

    [Tooltip("Resolution-independent PSX virtual resolution (0 = native, 0.55 = ~456p Tactical PSX, 1.0 = 240p Classic PS1).")]
    public ClampedFloatParameter pixelation = new ClampedFloatParameter(0.55f, 0f, 1f);

    [Tooltip("Subtle horizontal CRT/PS1 scanline contrast locked to the virtual PSX pixel grid.")]
    public ClampedFloatParameter scanlineStrength = new ClampedFloatParameter(0.11f, 0f, 0.35f);

    public bool IsActive() => active && intensity.value > 0.001f;
}
