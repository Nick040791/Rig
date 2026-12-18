using UnityEngine;
using UnityEngine.Rendering;

/// Applies Zone 1's horizon fog (linear) and keeps the main camera's far clip just past the fog end,
/// so Distant cells fade out cleanly instead of popping at the clip plane.
public class ZoneFogController : MonoBehaviour
{
    public Zone1Layout layout;
    public Camera targetCamera;

    void Start() { Apply(); }

    public void Apply()
    {
        if (layout == null) return;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = layout.fogColor;
        RenderSettings.fogStartDistance = layout.fogStart;
        RenderSettings.fogEndDistance = layout.fogEnd;
        var cam = targetCamera != null ? targetCamera : Camera.main;
        if (cam != null) cam.farClipPlane = layout.farClip;
    }

    void LateUpdate()
    {
        if (!Application.isPlaying) return;
        if (targetCamera == null && Camera.main != null && Camera.main.farClipPlane != layout.farClip) Apply();
    }
}
