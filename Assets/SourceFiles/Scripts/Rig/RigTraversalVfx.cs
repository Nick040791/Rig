using UnityEngine;

/// Fires the existing Mirza Distortion shockwaves (through TestArenaVfxLibrary / BallisticVfxPool) from RigLocomotion events:
///   * super-jump launch  -> primary spherical distortion + secondary ripple at the feet, scaled by charge
///   * heavy landing      -> heavy-cover refraction ring (+ secondary blast for the very heavy ones) at the feet
///   * each air dash      -> trailing secondary ripple behind the player, oriented against the dash direction
/// Trails and impact particles remain visible on surfaces with little detail to refract.
[DefaultExecutionOrder(12)]
public class RigTraversalVfx : MonoBehaviour
{
    public TestArenaVfxLibrary library;
    public RigLocomotion locomotion;

    [Header("Launch")]
    [Tooltip("Charge required for the extra full-size launch wave. Tap jumps still emit a ripple.")]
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

    static readonly int TravelId = Shader.PropertyToID("_Travel");
    Material trailMaterial;
    Mesh trailQuad;
    Light chargeLight;
    SkinnedMeshRenderer body;
    public float MotionTrailStrength { get; private set; }

    void Start()
    {
        body = GetComponentInChildren<SkinnedMeshRenderer>();
        var source = new GameObject("Rig charge");
        source.transform.SetParent(transform, false);
        source.transform.localPosition = new Vector3(0f, 0.55f, -0.32f);
        chargeLight = source.AddComponent<Light>();
        chargeLight.type = LightType.Point;
        chargeLight.color = new Color(0.18f, 0.74f, 1f);
        chargeLight.range = 2.4f;
        chargeLight.enabled = false;

        var shader = Resources.Load<Shader>("RigTrail");
        if (shader == null || !shader.isSupported) return;
        trailMaterial = new Material(shader) { name = "Rig motion exposure" };
        trailQuad = new Mesh { name = "Rig motion bounds" };
        trailQuad.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1, 1, 0) };
        trailQuad.triangles = new[] { 0, 1, 2, 2, 1, 3 };
        trailQuad.bounds = new Bounds(Vector3.zero, Vector3.one * 8f);
    }

    void LateUpdate()
    {
        chargeLight.enabled = locomotion.OwnsVelocity && locomotion.Charging;
        chargeLight.intensity = 4f * Mathf.Pow(locomotion.Charge01, 2f);
        MotionTrailStrength = 0f;
        if (!locomotion.OwnsVelocity || trailMaterial == null || body == null || !body.enabled) return;
        bool dash = locomotion.State == RigState.AirDash;
        bool powered = locomotion.IsSprintLike || dash || locomotion.State == RigState.Glide
                    || (locomotion.State == RigState.ChargedJump && !locomotion.Charging);
        if (!powered) return;

        Vector3 velocity = locomotion.Grounded ? locomotion.PlanarVelocity : locomotion.Velocity;
        float speed = Mathf.InverseLerp(9f, locomotion.MaxSprintSpeed, velocity.magnitude);
        if (speed <= 0f) return;
        Vector3 exposure = Vector3.ClampMagnitude(velocity * 0.06f, dash ? 2.45f : 1.65f);
        MotionTrailStrength = speed * (dash ? 0.88f : 0.48f);
        trailMaterial.SetVector(TravelId, new Vector4(exposure.x, exposure.y, exposure.z, MotionTrailStrength));
        var draw = new RenderParams(trailMaterial) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off };
        Graphics.RenderMesh(draw, trailQuad, 0, Matrix4x4.Translate(transform.position + Vector3.up * 1.05f));
    }

    void OnDestroy()
    {
        if (chargeLight != null) Destroy(chargeLight.gameObject);
        if (trailMaterial != null) Destroy(trailMaterial);
        if (trailQuad != null) Destroy(trailQuad);
    }

    void OnEnable()
    {
        if (locomotion == null) locomotion = GetComponentInParent<RigLocomotion>();
        if (locomotion == null) { enabled = false; return; }
        locomotion.SuperJumpLaunched += OnLaunch;
        locomotion.WallJumped += OnWallJump;
        locomotion.Landed += OnLanded;
        locomotion.AirDashed += OnDash;
    }

    void OnDisable()
    {
        if (chargeLight != null) chargeLight.enabled = false;
        MotionTrailStrength = 0f;
        if (locomotion == null) return;
        locomotion.SuperJumpLaunched -= OnLaunch;
        locomotion.WallJumped -= OnWallJump;
        locomotion.Landed -= OnLanded;
        locomotion.AirDashed -= OnDash;
    }

    bool Fire(ShockwaveVfxKind kind, Vector3 pos, Quaternion rot, float scale)
    {
        if (library == null) library = BallisticVfxPool.ActiveVfxLibrary;
        if (library == null || library.GetShockwavePrefab(kind) == null) { SkippedMissingPrefab++; return false; }
        return BallisticVfxPool.SpawnShockwave(kind, pos, rot, scale);
    }

    void OnWallJump(Vector3 pos, Vector3 normal)
    {
        Vector3 center = pos + Vector3.up - normal * 0.25f;
        BallisticVfxPool.TraversalBurst(center, normal, launchScaleMin, false);
        if (Fire(ShockwaveVfxKind.MirzaBlastSecondary, center, Quaternion.LookRotation(normal), launchScaleMin))
            LaunchShockwaves++;
    }

    void OnLaunch(float charge01, Vector3 pos, float height)
    {
        float s = Mathf.Lerp(launchScaleMin, launchScaleMax, charge01);
        BallisticVfxPool.TraversalBurst(pos, Vector3.up, s, true);
        bool a = charge01 >= launchMinCharge && Fire(ShockwaveVfxKind.MirzaBlastPrimary, pos + Vector3.up * 0.35f, Quaternion.identity, s);
        bool b = Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos + Vector3.up * 0.20f, Quaternion.identity, s * 0.8f);
        if (a || b) LaunchShockwaves++;
    }

    void OnLanded(float impact, bool heavy, Vector3 pos)
    {
        if (impact > 3.8f)
        {
            bool found = locomotion.TryLandingSurface(out var hit);
            BallisticVfxPool.SpawnLandingImpact(found ? hit.point : pos, found ? hit.normal : Vector3.up,
                found ? BallisticSurface.InferMaterial(hit.collider) : BallisticMaterialType.Concrete, impact);
        }
        if (!heavy && impact < landingMinImpact) return;
        float t = Mathf.InverseLerp(landingMinImpact, landingBlastImpact, impact);
        float s = Mathf.Lerp(landingScaleMin, landingScaleMax, t);
        BallisticVfxPool.TraversalBurst(pos, Vector3.up, s, true);
        bool a = Fire(ShockwaveVfxKind.MirzaHeavyCover, pos + Vector3.up * 0.2f, Quaternion.identity, s);
        if (impact >= landingBlastImpact) Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos + Vector3.up * 0.3f, Quaternion.identity, s * 0.9f);
        if (a) LandingShockwaves++;
    }

    void OnDash(int index, Vector3 dir, bool snapped)
    {
        if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
        Vector3 pos = transform.position + Vector3.up * 1.05f - dir.normalized * dashBackOffset;
        Quaternion rot = Quaternion.LookRotation(-dir.normalized, Vector3.up);
        BallisticVfxPool.TraversalBurst(pos, -dir.normalized, dashScale, false);
        bool a = Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos, rot, dashScale * (snapped ? 1.25f : 1f));
        if (a) DashShockwaves++;
    }
}
