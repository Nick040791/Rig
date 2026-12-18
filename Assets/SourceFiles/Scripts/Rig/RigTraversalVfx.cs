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
    public float landingMinImpact = 20f;
    public float landingScaleMin = 1.2f;
    public float landingScaleMax = 2.6f;
    public float landingBlastImpact = 28f;
    [Header("Air Dash")]
    public float dashScale = 1.5f;
    public float dashBackOffset = 0.35f;

    [Header("Cinematic effects")]
    [Range(0f, 1f)] public float distortionOpacity = 0.68f;
    [Range(0f, 0.25f)] public float zoomStrength = 0.115f;

    // Telemetry for verification tooling
    public static int LaunchShockwaves { get; private set; }
    public static int LandingShockwaves { get; private set; }
    public static int DashShockwaves { get; private set; }
    public static int SkippedMissingPrefab { get; private set; }
    public static void ResetTelemetry() { LaunchShockwaves = LandingShockwaves = DashShockwaves = SkippedMissingPrefab = 0; }

    static readonly int TravelId = Shader.PropertyToID("_Travel");
    Material trailMaterial;
    Mesh trailQuad;
    static readonly int StrengthId = Shader.PropertyToID("_Strength");
    Material zoomMaterial;
    float zoomPulse;
    Light booster;
    float thrust;
    SkinnedMeshRenderer body;
    public float MotionTrailStrength { get; private set; }

    void Start()
    {
        body = GetComponentInChildren<SkinnedMeshRenderer>();
        var animator = GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman)
        {
            var torso = animator.GetBoneTransform(HumanBodyBones.UpperChest)
                ?? animator.GetBoneTransform(HumanBodyBones.Chest);
            if (torso != null)
            {
                var socket = torso.Find("holster_back");
                booster = new GameObject("Backpack booster").AddComponent<Light>();
                booster.transform.SetParent(socket != null ? socket : torso, false);
                booster.transform.localPosition = socket != null ? new Vector3(0f, 0f, -0.095f) : new Vector3(0f, 0f, -0.25f);
                booster.range = 0.68f;
                booster.color = new Color(1f, 0.94f, 0.83f);
                booster.enabled = false;
            }
        }
        var zoom = Resources.Load<Shader>("RigZoom");
        if (zoom != null && zoom.isSupported) zoomMaterial = new Material(zoom);
        var shader = Resources.Load<Shader>("RigTrail");
        if (shader != null && shader.isSupported) trailMaterial = new Material(shader) { name = "Rig motion exposure" };
        trailQuad = new Mesh { name = "Rig motion bounds" };
        trailQuad.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1, 1, 0) };
        trailQuad.triangles = new[] { 0, 1, 2, 2, 1, 3 };
        trailQuad.bounds = new Bounds(Vector3.zero, Vector3.one * 8f);
    }

    void DrawZoom()
    {
        if (zoomPulse <= 0f) return;
        var cam = Camera.main;
        float intensity = zoomPulse * zoomStrength * (locomotion.WeaponRaised ? 0.35f : 1f);
        zoomPulse = Mathf.MoveTowards(zoomPulse, 0f, Time.deltaTime * 4.8f);
        if (cam == null || zoomMaterial == null || intensity < 0.002f) return;
        zoomMaterial.SetFloat(StrengthId, intensity);
        var draw = new RenderParams(zoomMaterial) { camera = cam, shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off };
        Graphics.RenderMesh(draw, trailQuad, 0, Matrix4x4.Translate(cam.transform.position + cam.transform.forward * 2f));
    }

    void LateUpdate()
    {
        if (booster != null)
        {
            float charge = locomotion.Charging ? locomotion.Charge01 : 0f;
            float power = Mathf.Max(thrust, charge * charge);
            booster.enabled = body != null && body.enabled && power > 0.02f;
            booster.intensity = power * 0.8f;
            thrust = Mathf.MoveTowards(thrust, 0f, Time.deltaTime * 4.5f);
        }
        DrawZoom();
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
        if (booster != null) Destroy(booster.gameObject);
        if (zoomMaterial != null) Destroy(zoomMaterial);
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
        if (booster != null) booster.enabled = false;
        thrust = zoomPulse = 0f;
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
        // These one-metre, one-second particles need to expand before the player
        // clears the launch point or the chase camera passes through a dash.
        return BallisticVfxPool.SpawnShockwave(kind, pos, rot, scale * 3.6f, distortionOpacity, 2.4f);
    }

    public void StrikeWave(Vector3 point, bool heavy)
    {
        Fire(heavy ? ShockwaveVfxKind.MirzaBlastPrimary : ShockwaveVfxKind.MirzaBlastSecondary,
            point, Quaternion.identity, heavy ? 3.9f : 2.2f);
    }

    void OnWallJump(Vector3 pos, Vector3 normal)
    {
        Vector3 center = pos + Vector3.up - normal * 0.25f;
        thrust = zoomPulse = 0.45f;
        if (Fire(ShockwaveVfxKind.MirzaBlastSecondary, center, Quaternion.LookRotation(normal), launchScaleMin))
            LaunchShockwaves++;
    }

    void OnLaunch(float charge01, Vector3 pos, float height)
    {
        float s = Mathf.Lerp(launchScaleMin, launchScaleMax, charge01);
        thrust = Mathf.Max(0.35f, charge01);
        if (charge01 >= launchMinCharge) zoomPulse = Mathf.Lerp(0.35f, 1f, charge01);
        BallisticVfxPool.TraversalDust(pos, s);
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
        BallisticVfxPool.TraversalDust(pos, s);
        bool a = Fire(ShockwaveVfxKind.MirzaHeavyCover, pos + Vector3.up * 0.2f, Quaternion.identity, s);
        if (impact >= landingBlastImpact) Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos + Vector3.up * 0.3f, Quaternion.identity, s * 0.9f);
        if (a) LandingShockwaves++;
    }

    void OnDash(int index, Vector3 dir, bool snapped)
    {
        if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
        Vector3 pos = transform.position + Vector3.up * 1.05f - dir.normalized * dashBackOffset;
        Quaternion rot = Quaternion.LookRotation(-dir.normalized, Vector3.up);
        thrust = zoomPulse = 1f;
        bool a = Fire(ShockwaveVfxKind.MirzaBlastSecondary, pos, rot, dashScale * (snapped ? 1.25f : 1f));
        if (a) DashShockwaves++;
    }
}
