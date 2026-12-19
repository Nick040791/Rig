using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Tunable runtime & Editor scene controller for PSX Shader Kit in TestArena.
/// Exposes all PSX surface shader parameters (optional vertex snapping, affine texture mapping,
/// retro surface quantization) and URP Render Graph post-process parameters (resolution-independent
/// virtual PSX pixel grid, 4x4 PS1 Bayer dithering, color depth, scanlines).
/// Press F8 in Play Mode to cycle: Tactical PSX (default, rock-solid non-swimming textures) -> Classic PS1 -> Off.
[ExecuteAlways]
public class TestArenaPsxController : MonoBehaviour
{
    public enum PsxPreset
    {
        TacticalPsx = 0,
        ClassicPs1 = 1,
        Off = 2
    }

    [Header("Active Preset (F8 cycles in Play Mode)")]
    public PsxPreset activePreset = PsxPreset.TacticalPsx;

    [Header("Surface Shader Parameters (URP PSX Lit + PSXShaderManager)")]
    [Range(0f, 1f)] public float psxMasterIntensity = 0.88f;
    [Tooltip("Fixed-point vertex snapping grid resolution (0 = rock-solid off in Tactical PSX, 120 = classic PS1 wobble).")]
    [Range(0f, 400f)] public float vertexGridResolution = 0f;
    [Tooltip("Affine texture warping strength (0 = perspective-correct no camera-swim in Tactical PSX, 0.35 = Classic PS1).")]
    [Range(0f, 1f)] public float affineTextureWarping = 0f;
    [Tooltip("Retro surface albedo quantization blend (world-locked, never swims with camera).")]
    [Range(0f, 1f)] public float retroSurfaceShading = 0.55f;

    [Header("URP Post-Process Parameters (PSXUrpRendererFeature + TestArenaProfile)")]
    [Range(8f, 256f)] public float colorDepth = 32f;
    [Range(8f, 128f)] public float ditherDepth = 20f;
    [Range(0.25f, 2f)] public float ditherScale = 1.0f;
    [Range(0f, 1f)] public float pixelation = 0.55f;
    [Range(0f, 0.35f)] public float scanlineStrength = 0.11f;

    [Header("References")]
    public Volume targetVolume;

    static readonly int RetroShadingId = Shader.PropertyToID("_PSX_RetroShadingStrength");
    static readonly int GridSizeId = Shader.PropertyToID("_PSX_GridSize");
    static readonly int WarpFactorId = Shader.PropertyToID("_PSX_TextureWarpingFactor");

    float toastUntil = -10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureInPlayMode()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureControllerForActiveScene();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureControllerForActiveScene();

    static void EnsureControllerForActiveScene()
    {
        if (Object.FindAnyObjectByType<TestArenaPsxController>() != null) return;
        var vols = Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude);
        for (int i = 0; i < vols.Length; i++)
        {
            var v = vols[i];
            if (v != null && v.isGlobal && v.sharedProfile != null && v.sharedProfile.TryGet<PSXPostProcessVolume>(out _))
            {
                var go = new GameObject("PSXController");
                var ctrl = go.AddComponent<TestArenaPsxController>();
                ctrl.targetVolume = v;
                ctrl.ApplySettings();
                return;
            }
        }
    }

    void OnEnable()
    {
        ApplySettings();
    }

    void Start()
    {
        ApplySettings();
    }

    void OnValidate()
    {
        ApplySettings();
    }

    void Update()
    {
        if (!Application.isPlaying) return;
        bool toggle = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.f8Key.wasPressedThisFrame) toggle = true;
#else
        if (Input.GetKeyDown(KeyCode.F8)) toggle = true;
#endif
        if (toggle)
        {
            activePreset = (PsxPreset)(((int)activePreset + 1) % 3);
            ApplyPreset(activePreset);
            toastUntil = Time.unscaledTime + 1.6f;
        }
    }

    void OnGUI()
    {
        if (!Application.isPlaying || Time.unscaledTime > toastUntil) return;
        string label = activePreset == PsxPreset.TacticalPsx ? "PSX: Tactical PSX"
                     : activePreset == PsxPreset.ClassicPs1  ? "PSX: Classic PS1"
                                                             : "PSX: Off";
        var style = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.UpperRight, fontStyle = FontStyle.Bold };
        var r = new Rect(Screen.width - 240f, 20f, 220f, 30f);
        style.normal.textColor = Color.black; GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), label, style);
        style.normal.textColor = Color.white; GUI.Label(r, label, style);
    }

    public void ApplyPreset(PsxPreset preset)
    {
        activePreset = preset;
        switch (preset)
        {
            case PsxPreset.TacticalPsx:
                psxMasterIntensity = 0.88f;
                vertexGridResolution = 0f;   // Keep architectural walls/floors rock-solid (no camera-swim)
                affineTextureWarping = 0f;   // Keep large floor/wall quads perspective-correct (no diagonal seam bending)
                retroSurfaceShading = 0.55f;
                colorDepth = 32f;
                ditherDepth = 20f;
                ditherScale = 1.0f;
                pixelation = 0.55f;          // ~456p resolution-independent virtual PSX pixel grid
                scanlineStrength = 0.11f;
                break;

            case PsxPreset.ClassicPs1:
                psxMasterIntensity = 1.0f;
                vertexGridResolution = 120f; // Authentic PS1 vertex wobble
                affineTextureWarping = 0.35f; // Classic PS1 affine UV warping
                retroSurfaceShading = 0.80f;
                colorDepth = 24f;
                ditherDepth = 16f;
                ditherScale = 1.0f;
                pixelation = 1.0f;           // Authentic 240p PS1 resolution
                scanlineStrength = 0.16f;
                break;

            case PsxPreset.Off:
                psxMasterIntensity = 0f;
                vertexGridResolution = 0f;
                affineTextureWarping = 0f;
                retroSurfaceShading = 0f;
                pixelation = 0f;
                scanlineStrength = 0f;
                break;
        }
        ApplySettings();
    }

    public void ApplySettings()
    {
        float effectiveGrid = psxMasterIntensity > 0.001f ? vertexGridResolution : 0f;
        float effectiveWarp = psxMasterIntensity > 0.001f ? affineTextureWarping : 0f;
        float effectiveRetro = psxMasterIntensity > 0.001f ? retroSurfaceShading : 0f;

        Shader.SetGlobalFloat(GridSizeId, effectiveGrid);
        Shader.SetGlobalFloat(WarpFactorId, effectiveWarp);
        Shader.SetGlobalFloat(RetroShadingId, effectiveRetro);

        if (targetVolume == null)
        {
            var vols = Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude);
            for (int i = 0; i < vols.Length; i++)
            {
                if (vols[i] != null && vols[i].isGlobal && vols[i].sharedProfile != null &&
                    vols[i].sharedProfile.TryGet<PSXPostProcessVolume>(out _))
                {
                    targetVolume = vols[i];
                    break;
                }
            }
        }

        var activeProfile = targetVolume != null
            ? (Application.isPlaying ? targetVolume.profile : targetVolume.sharedProfile)
            : null;
        if (activeProfile != null && activeProfile.TryGet<PSXPostProcessVolume>(out var psxVol))
        {
            psxVol.intensity.Override(psxMasterIntensity);
            psxVol.colorDepth.Override(colorDepth);
            psxVol.ditherDepth.Override(ditherDepth);
            psxVol.ditherScale.Override(ditherScale);
            psxVol.pixelation.Override(pixelation);
            psxVol.scanlineStrength.Override(scanlineStrength);
        }
    }
}
