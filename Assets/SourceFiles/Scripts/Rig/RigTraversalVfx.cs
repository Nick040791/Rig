using UnityEngine;

/// Fires the existing Mirza Distortion shockwaves (through TestArenaVfxLibrary / BallisticVfxPool) from RigLocomotion events:
///   * super-jump launch  -> primary spherical distortion + secondary ripple at the feet, scaled by charge
///   * heavy landing      -> heavy-cover refraction ring (+ secondary blast for the very heavy ones) at the feet
///   * each air dash      -> trailing secondary ripple behind the player, oriented against the dash direction
/// Nothing here creates assets; if the library or a prefab is missing the call is skipped (and counted as such).
[DefaultExecutionOrder(-25)]
public class RigTraversalVfx : MonoBehaviour
{
    public TestArenaVfxLibrary library;
    public RigLocomotion locomotion;

    [Header("Launch")]
    public float launchMinCharge = 0.25f;
    public float launchScaleMin = 1.5f;
    public float launchScaleMax = 3.2f;
    [Header("Landing")]
    public float landingMinImpact = 14f;
    public float landingScaleMin = 1.2f;
    public float landingScaleMax = 2.6f;
    public float landingBlastImpact = 28f;
    [Header("Air Dash")]
    public float dashScale = 1.5f;
    public float dashBackOffset = 0.35f;

    // Telemetry for verification tooling
    public static int LaunchShockwaves { get; private set; }
    public static int LandingShockwaves { get; private set; }
    public static int DashShockwaves { get; private set; }
    public static int SkippedMissingPrefab { get; private set; }
    public static void ResetTelemetry() { LaunchShockwaves = LandingShockwaves = DashShockwaves = SkippedMissingPrefab = 0; }

    void OnEnable()
    {
        if (locomotion == null) locomotion = GetComponentInParent<RigLocomotion>();
        if (locomotion == null) { enabled = false; return; }
        locomotion.SuperJumpLaunched += OnLaunch;
        locomotion.Landed += OnLanded;
        locomotion.AirDashed += OnDash;
    }

    void OnDisable()
    {
        if (locomotion == null) return;
        locomotion.SuperJumpLaunched -= OnLaunch;
        locomotion.Landed -= OnLanded;
        locomotion.AirDashed -= OnDash;
    }

    bool Fire(ShockwaveVfxKind kind, Vector3 pos, Quaternion rot, float scale)
    {
        if (library == null) library = BallisticVfxPool.ActiveVfxLibrary;
        if (library == null || library.GetShockwavePrefab(kind) == null) { SkippedMissingPrefab++; return false; }
        return BallisticVfxPool.SpawnShockwave(kind, pos, rot, scale);
    }

    void OnLaunch(float charge01, Vector3 pos, float height)
    {
        if (charge01 < launchMinCharge) return;
        float s = Mathf.Lerp(launchScaleMin, launchScaleMax, charge01);
        bool a = Fire(ShockwaveVfxKind.MirzaBlastPrimary, pos + Vector3.up * 0.35f, Quaternion.identity, s);
        bool b = Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos + Vector3.up * 0.20f, Quaternion.identity, s * 0.8f);
        if (a || b) LaunchShockwaves++;
    }

    void OnLanded(float impact, bool heavy, Vector3 pos)
    {
        if (!heavy && impact < landingMinImpact) return;
        float t = Mathf.InverseLerp(landingMinImpact, landingBlastImpact, impact);
        float s = Mathf.Lerp(landingScaleMin, landingScaleMax, t);
        bool a = Fire(ShockwaveVfxKind.MirzaHeavyCover, pos + Vector3.up * 0.2f, Quaternion.identity, s);
        if (impact >= landingBlastImpact) Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos + Vector3.up * 0.3f, Quaternion.identity, s * 0.9f);
        if (a) LandingShockwaves++;
    }

    void OnDash(int index, Vector3 dir, bool snapped)
    {
        if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
        Vector3 pos = transform.position + Vector3.up * 1.05f - dir.normalized * dashBackOffset;
        Quaternion rot = Quaternion.LookRotation(-dir.normalized, Vector3.up);
        bool a = Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos, rot, dashScale * (snapped ? 1.25f : 1f));
        if (a) DashShockwaves++;
    }
}
