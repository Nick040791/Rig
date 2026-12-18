using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// Modular tactical character visual effects controller:
/// - Ensures per-object motion vectors are enabled across character & weapon renderers (for URP CameraAndObjects Motion Blur).
/// - Drives smooth dynamic sprint/speed visual feel (subtle motion-blur & vignette boost while sprinting).
/// - Provides distance-attenuated explosion shockwave & player damage feedback (camera shake + transient vignette/chromatic pulse)
///   using an isolated runtime Volume overlay so the saved scene VolumeProfile asset is never mutated.
public class TacticalCharacterFx : MonoBehaviour
{
    static TacticalCharacterFx activePlayerFx;

    [Header("Dynamic Sprint Feel")]
    public float baseMotionBlur = 0.34f;
    public float sprintMotionBlurAdd = 0.16f;
    public float baseVignette = 0.24f;
    public float sprintVignetteAdd = 0.07f;
    public float baseChromaticAberration = 0.04f;

    [Header("Shockwave & Damage Impulse")]
    public float explosionChromaticPeak = 0.38f;
    public float explosionVignettePeak = 0.24f;
    public float damageChromaticPeak = 0.30f;
    public float damageVignettePeak = 0.28f;

    PlayerMotor motor;
    RigLocomotion rig;
    float traversalBlur;
    Camera mainCam;
    Volume dynamicVolume;
    VolumeProfile runtimeProfile;
    MotionBlur motionBlurOverride;
    Vignette vignetteOverride;
    ChromaticAberration chromaticOverride;

    float sprintBlend;
    float shockwavePulse;
    float damagePulse;
    float blurJolt;

    public static TacticalCharacterFx ActivePlayer => activePlayerFx;
    public int MotionVectorRendererCount { get; private set; }
    public bool DynamicVolumeReady => dynamicVolume != null && runtimeProfile != null && motionBlurOverride != null;
    public float CurrentMotionBlur => motionBlurOverride != null ? motionBlurOverride.intensity.value : 0f;
    public float CurrentShockwavePulse => shockwavePulse;
    public float CurrentDamagePulse => damagePulse;
    public float LastExplosionPulseTime { get; private set; } = -10f;
    public float LastDamagePulseTime { get; private set; } = -10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        activePlayerFx = null;
    }

    void Awake()
    {
        motor = GetComponent<PlayerMotor>();
        rig = GetComponent<RigLocomotion>();
        RefreshRenderers();
    }

    void OnEnable()
    {
        var combatant = GetComponent<Combatant>();
        if (combatant == null || combatant.isPlayer || activePlayerFx == null)
            activePlayerFx = this;
    }

    void Start()
    {
        var combatant = GetComponent<Combatant>();
        if (combatant == null || combatant.isPlayer)
        {
            activePlayerFx = this;
            SetupDynamicVolume();
        }
        RefreshRenderers();
    }

    void OnDestroy()
    {
        if (activePlayerFx == this) activePlayerFx = null;
        if (dynamicVolume != null) Destroy(dynamicVolume.gameObject);
        if (runtimeProfile != null) Destroy(runtimeProfile);
    }

    /// Ensures all character skinned meshes and equipped weapon renderers emit per-object motion vectors.
    public void RefreshRenderers()
    {
        int count = 0;
        var renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;

            r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            count++;

            var mats = r.sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                if (mats[m] != null)
                    mats[m].SetShaderPassEnabled("MotionVectors", true);
            }
        }
        MotionVectorRendererCount = count;

        EnsureCameraMotionVectors();
    }

    void EnsureCameraMotionVectors()
    {
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;
        mainCam.allowHDR = true;
        mainCam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
    }

    void SetupDynamicVolume()
    {
        if (dynamicVolume != null) return;

        // Sample baseline values from any existing Global Volume in the scene so our overlay matches cleanly
        var volumes = Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude);
        for (int i = 0; i < volumes.Length; i++)
        {
            var v = volumes[i];
            if (v == null || !v.isGlobal || v.sharedProfile == null) continue;
            if (v.sharedProfile.TryGet<MotionBlur>(out var mb) && mb.intensity.overrideState)
                baseMotionBlur = mb.intensity.value;
            if (v.sharedProfile.TryGet<Vignette>(out var vig) && vig.intensity.overrideState)
                baseVignette = vig.intensity.value;
            if (v.sharedProfile.TryGet<ChromaticAberration>(out var ca) && ca.intensity.overrideState)
                baseChromaticAberration = ca.intensity.value;
            break;
        }

        var go = new GameObject("TacticalCharacterDynamicVolume");
        dynamicVolume = go.AddComponent<Volume>();
        dynamicVolume.isGlobal = true;
        dynamicVolume.priority = 25f;
        dynamicVolume.weight = 1f;

        runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        runtimeProfile.name = "TacticalCharacterRuntimeProfile";

        motionBlurOverride = runtimeProfile.Add<MotionBlur>(true);
        motionBlurOverride.mode.Override(MotionBlurMode.CameraAndObjects);
        motionBlurOverride.quality.Override(MotionBlurQuality.Medium);
        motionBlurOverride.intensity.Override(baseMotionBlur);
        motionBlurOverride.clamp.Override(0.018f);

        vignetteOverride = runtimeProfile.Add<Vignette>(true);
        vignetteOverride.intensity.Override(baseVignette);
        vignetteOverride.smoothness.Override(0.48f);
        vignetteOverride.color.Override(new Color(0.04f, 0.05f, 0.07f, 1f));

        chromaticOverride = runtimeProfile.Add<ChromaticAberration>(true);
        chromaticOverride.intensity.Override(baseChromaticAberration);

        dynamicVolume.profile = runtimeProfile;
    }

    void Update()
    {
        if (dynamicVolume == null || runtimeProfile == null) return;

        float dt = Time.deltaTime;
        float speedNorm = motor != null ? Mathf.Clamp01(motor.PlanarSpeed / Mathf.Max(motor.sprintSpeed, 0.1f)) : 0f;
        bool sprinting = motor != null && motor.Sprinting && speedNorm > 0.45f;
        bool aiming = motor != null && motor.Aiming;

        float targetSprint = sprinting ? 1f : (aiming ? 0f : speedNorm * 0.25f);
        sprintBlend = Mathf.Lerp(sprintBlend, targetSprint, 1f - Mathf.Exp(-8f * dt));

        shockwavePulse = Mathf.MoveTowards(shockwavePulse, 0f, dt * 2.1f);
        damagePulse = Mathf.MoveTowards(damagePulse, 0f, dt * 2.4f);
        blurJolt = Mathf.MoveTowards(blurJolt, 0f, dt * 3.8f);

        bool shooting = aiming || (rig != null && rig.WeaponRaised);
        float targetBlur = Mathf.Min(.18f, baseMotionBlur * .32f + sprintBlend * sprintMotionBlurAdd * .4f);
        if (motor != null && motor.OwnedByRig && rig != null)
        {
            float speed = Mathf.InverseLerp(7f, rig.MaxSprintSpeed, rig.Velocity.magnitude);
            float boost = rig.State == RigState.AirDash ? 1f : 0f;
            traversalBlur = Mathf.Lerp(traversalBlur, boost, 1f - Mathf.Exp(-22f * dt));
            targetBlur = Mathf.Lerp(.055f + .115f * speed, .59f, traversalBlur);
        }
        else traversalBlur = 0f;
        // Apply the cap last so sprint and impact pulses cannot wash out the sight picture.
        motionBlurOverride.intensity.value = shooting ? Mathf.Min(.045f, targetBlur) : targetBlur + blurJolt * .09f;
        motionBlurOverride.clamp.value = shooting ? .008f : .018f + .024f * traversalBlur;

        float pulseVig = Mathf.Max(shockwavePulse * explosionVignettePeak, damagePulse * damageVignettePeak);
        vignetteOverride.intensity.value = Mathf.Clamp01(baseVignette + sprintBlend * sprintVignetteAdd + pulseVig);

        Color baseVigCol = new Color(0.04f, 0.05f, 0.07f, 1f);
        Color dmgVigCol = new Color(0.32f, 0.04f, 0.03f, 1f);
        Color blastVigCol = new Color(0.18f, 0.09f, 0.04f, 1f);
        Color targetCol = Color.Lerp(baseVigCol, blastVigCol, shockwavePulse);
        targetCol = Color.Lerp(targetCol, dmgVigCol, damagePulse);
        vignetteOverride.color.value = targetCol;

        float pulseCA = Mathf.Max(shockwavePulse * explosionChromaticPeak, damagePulse * damageChromaticPeak);
        chromaticOverride.intensity.value = Mathf.Clamp01(baseChromaticAberration + sprintBlend * 0.035f + pulseCA);
    }

    public static void NotifyExplosion(Vector3 origin, float radius = 16f, float strength = 1f)
    {
        var cam = Camera.main;
        Vector3 listenerPos = activePlayerFx != null
            ? activePlayerFx.transform.position + Vector3.up * 1.4f
            : (cam != null ? cam.transform.position : origin);

        float dist = Vector3.Distance(origin, listenerPos);
        float falloff = Mathf.Clamp01(1f - dist / Mathf.Max(radius, 1f));
        float shaped = Mathf.Pow(falloff, 1.35f) * Mathf.Clamp(strength, 0.2f, 1.5f);
        if (shaped <= 0.02f) return;

        if (cam != null)
        {
            var ots = cam.GetComponent<OverShoulderCamera>();
            ots?.AddShake(Mathf.Clamp(0.28f + shaped * 0.72f, 0f, 0.95f));
        }

        if (activePlayerFx != null)
        {
            activePlayerFx.shockwavePulse = Mathf.Clamp01(Mathf.Max(activePlayerFx.shockwavePulse, shaped));
            activePlayerFx.blurJolt = Mathf.Clamp01(Mathf.Max(activePlayerFx.blurJolt, shaped * 0.9f));
            activePlayerFx.LastExplosionPulseTime = Time.time;
        }
    }

    public static void NotifyPlayerDamage(float damage)
    {
        float norm = Mathf.Clamp01(damage / 45f);
        if (activePlayerFx != null)
        {
            activePlayerFx.damagePulse = Mathf.Clamp01(Mathf.Max(activePlayerFx.damagePulse, 0.45f + norm * 0.55f));
            activePlayerFx.blurJolt = Mathf.Clamp01(Mathf.Max(activePlayerFx.blurJolt, 0.35f + norm * 0.45f));
            activePlayerFx.LastDamagePulseTime = Time.time;
        }
    }
}
