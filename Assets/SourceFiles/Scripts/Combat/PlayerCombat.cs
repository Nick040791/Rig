using System.Collections;
using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum PlayerWeaponKind { Hitscan, Rocket, Grenade, Smoke, Flash }

/// Player tactical weapons, cinematic dual-beam flashlight (F / T / D-pad Up),
/// dedicated muzzle/impact FX (never attached to Player root!), and imported weapon-pack audio.
[DefaultExecutionOrder(11)]
public class PlayerCombat : MonoBehaviour
{
    public class WeaponSpec
    {
        public string name, model;
        /// Key into WeaponAudioLibrary when the weapon borrows another model's sounds (stripped turret weapons).
        public string audioName;
        public string AudioKey => string.IsNullOrEmpty(audioName) ? name : audioName;
        public float damage, interval, reload, spread;
        public int mag;
        /// Rounds carried beyond the magazine. -1 = default (3 spare magazines, 2 for projectiles).
        public int reserve = -1;
        public int ReserveAmmo => reserve >= 0 ? reserve : (kind == PlayerWeaponKind.Hitscan ? mag * 3 : mag * 2);
        /// Impact-detonating launcher with a flat trajectory that does not kick the shooter back (the M32 MGL, spec 2.2).
        public bool grenadeLauncher;
        /// Missile-class launcher: firing it airborne triggers the recoil backflip that cancels forward momentum (spec 2.2).
        public bool heavyLauncher => kind == PlayerWeaponKind.Rocket && !grenadeLauncher;
        /// A loose infantry weapon picked up with keyboard B or gamepad X that is not part of the wheel loadout (InfantryFirearm mode).
        public bool infantryPickup;
        /// Rounds per minute implied by the fire interval (reporting only).
        public float RoundsPerMinute => interval > 0.0001f ? 60f / interval : 0f;
        public Vector3 mountEuler, muzzlePos;
        public PlayerWeaponKind kind = PlayerWeaponKind.Hitscan;
        public bool automatic = true;
        public bool oneHanded;
        public int pellets = 1;
        public float maxRange = 120f;
        public float penetration = 1f;
        public float propImpulse = 9.5f;
        public float cameraShake = 0.20f;
        public float recoilKick = 22f;
        public float recoilAmount = 0.64f;
        public float fireAnimationInterval = 0.12f;
        public bool ejectShells = true;
        public bool p90Shell;
        public Vector3 ejectionPort = new Vector3(0.032f, 0.055f, 0.015f);
        public Vector3 ejectionDirection = new Vector3(0.90f, 0.72f, -0.20f);
        public Vector2 ejectionSpeed = new Vector2(2.4f, 3.6f);
        public string projectileModel;
        public float projectileSpeed = 12f;
        public float projectileGravity = 9.81f;
        public float fuse = 3f;
        public float blastRadius = 5f;
        public float effectDuration = 12f;
        public Vector3 dropSize = new Vector3(0.07f, 0.18f, 0.75f);
        public float dropMass = 3.2f;
        public int AnimationIndex => oneHanded ? 1 : 0;

        public Vector3 sightCanonical;
        public float eyeRelief1P;
        public Vector3 hipOffset1P;
        public Vector3 hipOffset3P;
        public Vector3 adsOffset3P;

        public Vector3 gripInHand, gripCanonical, gripEulerOffset;
        public Vector3 supportInHand, supportCanonical, supportEulerOffset;
        public float adsLift;

        // Legacy fields preserved for editor/tuner compatibility
        public Vector3 mountPos, gripHip, gripAim, supportHip, supportAim, viewPos, viewEuler;
        public float hipTilt, handRoll, supportRoll;
        public Vector3 wristFix, supportWristFix;

        internal WeaponSpec() { }

        public WeaponSpec(
            string name, string model, float damage, float interval, int mag, float reload, float spread,
            Vector3 mountEuler, Vector3 muzzlePos,
            Vector3 sightCanonical, float eyeRelief1P,
            Vector3 hipOffset1P, Vector3 hipOffset3P, Vector3 adsOffset3P,
            Vector3 gripInHand, Vector3 gripCanonical, Vector3 gripEulerOffset,
            Vector3 supportInHand, Vector3 supportCanonical, Vector3 supportEulerOffset,
            float adsLift)
        {
            this.name = name; this.model = model; this.damage = damage; this.interval = interval;
            this.mag = mag; this.reload = reload; this.spread = spread;
            this.mountEuler = mountEuler; this.muzzlePos = muzzlePos;
            this.sightCanonical = sightCanonical; this.eyeRelief1P = eyeRelief1P;
            this.hipOffset1P = hipOffset1P; this.hipOffset3P = hipOffset3P; this.adsOffset3P = adsOffset3P;
            this.gripInHand = gripInHand; this.gripCanonical = gripCanonical; this.gripEulerOffset = gripEulerOffset;
            this.supportInHand = supportInHand; this.supportCanonical = supportCanonical; this.supportEulerOffset = supportEulerOffset;
            this.adsLift = adsLift;
        }
    }

    static WeaponSpec Pack(
        string name, float damage, float interval, int mag, float reload, float spread,
        Vector3 muzzle, Vector3 grip, Vector3 sight, float eyeRelief = 0.24f, bool oneHanded = false)
    {
        return new WeaponSpec(
            name, "Weapons/Bravo/" + name, damage, interval, mag, reload, spread,
            Vector3.zero, muzzle, sight, eyeRelief,
            oneHanded ? new Vector3(0.115f, -0.052f, 0.285f) : new Vector3(0.115f, -0.042f, 0.315f),
            oneHanded ? new Vector3(0.165f, 0.095f, 0.365f) : new Vector3(0.178f, 0.082f, 0.310f),
            oneHanded ? new Vector3(0.155f, 0.195f, 0.405f) : new Vector3(0.172f, 0.205f, 0.310f),
            oneHanded ? new Vector3(-0.022f, 0.024f, 0.046f) : new Vector3(-0.016f, 0.022f, 0.068f),
            grip,
            oneHanded ? new Vector3(18f, 0f, -2f) : new Vector3(16f, 0f, -4f),
            oneHanded ? new Vector3(0.014f, 0.016f, 0.064f) : new Vector3(0.016f, 0.018f, 0.064f),
            grip + new Vector3(-0.006f, 0.025f, 0.22f),
            oneHanded ? new Vector3(16f, 24f, -12f) : new Vector3(20f, 18f, -14f),
            oneHanded ? 0.12f : 0.17f)
        {
            oneHanded = oneHanded,
            automatic = !oneHanded,
            penetration = oneHanded ? 1.15f : 1.0f,
            propImpulse = oneHanded ? 14f : 9.5f,
            dropSize = oneHanded ? new Vector3(0.04f, 0.15f, 0.26f) : new Vector3(0.08f, 0.20f, 0.85f),
            dropMass = oneHanded ? 1.15f : 3.2f,
        };
    }

    /// The classic Low Poly Weapons pack (models face -Z, mounted turned 180 degrees). The Bravo set is the player loadout;
    /// this pack still supplies the machine gun and the stripped vehicle / turret weapons.
    static WeaponSpec LowPolyPack(
        string name, float damage, float interval, int mag, float reload, float spread,
        Vector3 muzzle, Vector3 grip, Vector3 sight, float eyeRelief = 0.24f, bool oneHanded = false)
    {
        var spec = Pack(name, damage, interval, mag, reload, spread, muzzle, grip, sight, eyeRelief, oneHanded);
        spec.model = "Weapons/LowPoly/" + name;
        spec.mountEuler = new Vector3(0f, 180f, 0f);
        return spec;
    }

    static WeaponSpec Tune(WeaponSpec spec, System.Action<WeaponSpec> configure)
    {
        configure(spec);
        return spec;
    }

    public static readonly WeaponSpec[] Loadout =
    {
        // CASTLE BRAVO models face +Z. Grip, sights and muzzle use model metres.
        Tune(Pack("AR_W", 110f, .0706f, 30, 2.10f, .75f,
            new Vector3(0,.081f,.731f), new Vector3(0,-.045f,-.044f),
            new Vector3(0,.192f,-.010f), .39f), w =>
        {
            w.supportCanonical = new Vector3(-.009f,.049f,.245f);
            w.ejectionPort = new Vector3(.035f,.066f,.104f);
        }),

        Pack("Pistol_R", 145f, .190f, 8, 1.60f, .60f,
            new Vector3(0,.034f,.302f), new Vector3(0,-.040f,-.037f),
            new Vector3(0,.090f,-.057f), .30f, true),

        Tune(Pack("AR_X", 120f, .100f, 30, 2.25f, .90f,
            new Vector3(0,.050f,.852f), new Vector3(0,-.052f,-.037f),
            new Vector3(0,.107f,.015f), .39f), w =>
        {
            w.supportCanonical = new Vector3(-.006f,.020f,.235f);
        }),

        Tune(Pack("ShotGun_P", 34f, .850f, 8, 2.80f, 4.80f,
            new Vector3(0,.044f,.775f), new Vector3(0,-.045f,-.050f),
            new Vector3(0,.086f,.085f), .46f), w =>
        {
            w.supportCanonical = new Vector3(-.006f,.002f,.238f);
            w.automatic = false;
            w.pellets = 9;
            w.maxRange = 55f;
            w.penetration = .55f;
            w.cameraShake = .48f;
            w.recoilKick = 36f;
            w.recoilAmount = .95f;
            w.fireAnimationInterval = .32f;
        }),

        Tune(Pack("Launcher_G", 420f, 1f, 1, 3.40f, .15f,
            new Vector3(0,.067f,.877f), new Vector3(0,-.046f,-.041f),
            new Vector3(0,.125f,0), .39f), w =>
        {
            w.kind = PlayerWeaponKind.Rocket;
            w.automatic = false;
            w.interval = 2.0f;      // ~30 RPM launcher class (spec 2.2)
            w.reserve = 6;          // 1 loaded + 6 = up to 7 rockets
            w.maxRange = 250f;
            w.projectileModel = "Weapons/Bravo/Grenade_E";
            w.projectileSpeed = 34f;
            w.projectileGravity = 0f;
            w.fuse = 8f;
            w.blastRadius = 7f;
            w.cameraShake = .65f;
            w.recoilKick = 42f;
            w.recoilAmount = .90f;
            w.ejectShells = false;
            w.supportCanonical = new Vector3(-.008f,.025f,.238f);
            w.dropMass = 6.5f;
            w.dropSize = new Vector3(.18f,.25f,1.28f);
        }),

        Tune(Pack("Frag", 220f, 0.750f, 1, 0.85f, 0f,
            new Vector3(0f, 0.040f, 0.060f), new Vector3(0f, -0.015f, 0f),
            new Vector3(0f, 0.070f, -0.015f), 0.30f, true), w =>
        {
            w.kind = PlayerWeaponKind.Grenade;
            w.reserve = 4;
            w.projectileSpeed = 13f;
            w.fuse = 3.5f;
            w.blastRadius = 5f;
            w.ejectShells = false;
            w.dropSize = new Vector3(0.08f, 0.16f, 0.09f);
            w.dropMass = 0.31f;
        }),

        Tune(Pack("Smoke", 0f, 0.750f, 1, 0.85f, 0f,
            new Vector3(0f, 0.040f, 0.060f), new Vector3(0f, -0.015f, 0f),
            new Vector3(0f, 0.065f, -0.015f), 0.30f, true), w =>
        {
            w.kind = PlayerWeaponKind.Smoke;
            w.reserve = 2;
            w.projectileSpeed = 11f;
            w.fuse = 2.5f;
            w.effectDuration = 12f;
            w.ejectShells = false;
            w.dropSize = new Vector3(0.08f, 0.16f, 0.09f);
            w.dropMass = 0.50f;
        }),

        Tune(Pack("Flash", 0f, 0.750f, 1, 0.85f, 0f,
            new Vector3(0f, 0.040f, 0.060f), new Vector3(0f, -0.015f, 0f),
            new Vector3(0f, 0.045f, -0.010f), 0.30f, true), w =>
        {
            w.kind = PlayerWeaponKind.Flash;
            w.reserve = 2;
            w.projectileSpeed = 12f;
            w.fuse = 2f;
            w.blastRadius = 9f;
            w.effectDuration = 0.35f;
            w.ejectShells = false;
            w.dropSize = new Vector3(0.05f, 0.13f, 0.06f);
            w.dropMass = 0.40f;
        }),

    };

    /// Weapons torn off vehicles and turrets with keyboard B or gamepad X (spec 2.2). They are not in the mouse wheel loadout;
    /// they borrow the Low Poly Weapons models and sounds (no new art) and carry their own handling numbers.
    public static readonly WeaponSpec[] TurretLoadout =
    {
        TurretVariant(LowPolyPack("RPG7", 650f, 1.40f, 1, 3.0f, 0.1f,
            new Vector3(0f, 0.003f, 0.750f), new Vector3(0f, -0.070f, 0.145f),
            new Vector3(-0.024f, 0.110f, -0.200f), 0.28f), "APC TOW", w =>
        {
            w.reserve = 3; w.projectileSpeed = 70f; w.blastRadius = 8f; w.fuse = 6f; w.cameraShake = 0.8f;
        }),
        TurretVariant(LowPolyPack("RPG7", 160f, 0.12f, 14, 3.5f, 1.2f,
            new Vector3(0f, 0.003f, 0.750f), new Vector3(0f, -0.070f, 0.145f),
            new Vector3(-0.024f, 0.110f, -0.200f), 0.28f), "Heli Rocket Pod", w =>
        {
            w.reserve = 14; w.automatic = true; w.projectileSpeed = 55f; w.blastRadius = 4.5f; w.cameraShake = 0.35f; w.recoilKick = 20f;
        }),
        TurretVariant(LowPolyPack("M2_50cal", 95f, 0.033f, 200, 5.0f, 1.8f,
            new Vector3(0f, 0.430f, 0.960f), new Vector3(0f, 0.425f, -0.530f),
            new Vector3(0f, 0.555f, -0.450f), 0.32f), "Tank Gatling", w =>
        {
            w.reserve = 0; w.maxRange = 300f; w.penetration = 3f; w.cameraShake = 0.28f; w.recoilKick = 14f; w.recoilAmount = 0.35f;
            w.supportCanonical = new Vector3(0f, 0.43f, 0.30f);
        }),
        TurretVariant(LowPolyPack("RPG7", 520f, 0.90f, 1, 3.2f, 0.1f,
            new Vector3(0f, 0.003f, 0.750f), new Vector3(0f, -0.070f, 0.145f),
            new Vector3(-0.024f, 0.110f, -0.200f), 0.28f), "Heli Missile", w =>
        {
            w.reserve = 5; w.projectileSpeed = 48f; w.blastRadius = 9f; w.fuse = 7f; w.cameraShake = 0.7f;
        }),
    };

    /// Loose infantry weapons that exist only as keyboard B or gamepad X pickups, outside the exact Bravo wheel loadout. They still run in
    /// InfantryFirearm mode. The machine gun class (spec 2.2: 750-1000 RPM, deep ammo pool) lives here because the Bravo pack has no LMG.
    public static readonly WeaponSpec[] PickupLoadout =
    {
        PickupVariant(LowPolyPack("M249", 105f, 0.075f, 100, 4.20f, 1.25f,
            new Vector3(0f, 0.055f, 0.440f), new Vector3(0f, -0.035f, -0.109f),
            new Vector3(0f, 0.108f, -0.260f), 0.25f), w =>
        {
            w.supportCanonical = new Vector3(0f, 0.015f, 0.23f);
            w.cameraShake = 0.20f;
            w.dropMass = 7.5f;
            w.dropSize = new Vector3(0.15f, 0.25f, 0.90f);
        }),

        // Grenade launcher class (spec 2.2, M32 MGL): 3 rounds per second, 6-round drum with 25 in reserve, about 250 ft/s (76 m/s)
        // on a flat line, detonating on impact. It borrows the Bravo launcher model and sounds; no new art. The wheel launcher
        // (Launcher_G) stays the 30 RPM, 7-rocket missile class.
        PickupVariant(Pack("Launcher_G", 210f, 1f / 3f, 6, 3.2f, .15f,
            new Vector3(0,.067f,.877f), new Vector3(0,-.046f,-.041f),
            new Vector3(0,.125f,0), .39f), w =>
        {
            w.name = "M32 MGL";
            w.audioName = "Launcher_G";
            w.kind = PlayerWeaponKind.Rocket;
            w.grenadeLauncher = true;
            w.automatic = true;
            w.reserve = 25;
            w.maxRange = 250f;
            w.projectileModel = "Weapons/Bravo/Grenade_E";
            w.projectileSpeed = 76.2f;
            w.projectileGravity = 0f;
            w.fuse = 4f;
            w.blastRadius = 4.5f;
            w.cameraShake = .40f;
            w.recoilKick = 26f;
            w.recoilAmount = .60f;
            w.ejectShells = false;
            w.supportCanonical = new Vector3(-.008f,.025f,.238f);
            w.dropMass = 5.2f;
            w.dropSize = new Vector3(.18f,.25f,1.28f);
        }),
    };

    static WeaponSpec PickupVariant(WeaponSpec spec, System.Action<WeaponSpec> configure)
    {
        spec.infantryPickup = true;
        configure(spec);
        return spec;
    }

    public static WeaponSpec FindPickupSpec(string name)
    {
        foreach (var t in PickupLoadout) if (t.name == name) return t;
        return null;
    }

    public static int FindLoadoutIndex(string name)
    {
        for (int i = 0; i < Loadout.Length; i++) if (Loadout[i].name == name) return i;
        return -1;
    }

    /// Turn a Low Poly pack spec into a stripped-turret weapon: same model and audio, own name and numbers.
    static WeaponSpec TurretVariant(WeaponSpec spec, string name, System.Action<WeaponSpec> configure)
    {
        spec.audioName = spec.name;
        spec.name = name;
        bool launcher = spec.model.EndsWith("RPG7");
        if (launcher)
        {
            spec.kind = PlayerWeaponKind.Rocket;
            spec.automatic = false;
            spec.projectileModel = "Weapons/LowPoly/RPG7_Rocket";
            spec.projectileGravity = 0f;
            spec.maxRange = 300f;
            spec.ejectShells = false;
            spec.supportCanonical = new Vector3(0f, -0.02f, -0.25f);
        }
        configure(spec);
        return spec;
    }

    public static WeaponSpec FindTurretSpec(string name)
    {
        foreach (var t in TurretLoadout) if (t.name == name) return t;
        return null;
    }

    public float range = 120f;
    public LayerMask hitMask = ~0;
    public Transform muzzle;

    public int Index { get; private set; }
    WeaponSpec turretSpec;
    public WeaponSpec Current => turretSpec ?? Loadout[Index];
    /// Bumps whenever a different weapon is drawn (loadout switch or turret strip) so the animator can refresh.
    public int EquipSerial { get; private set; }
    public int Ammo => ammo;
    public int Reserve => reserve;
    public int TotalAmmo => ammo + reserve;
    public int Magazine => Current.mag;
    /// Combat layer that owns RT (spec 4.1 #4).
    public WeaponModeState Mode => !IsArmed ? WeaponModeState.DualRigMelee
        : (turretSpec != null && !turretSpec.infantryPickup ? WeaponModeState.HeavyTurret : WeaponModeState.InfantryFirearm);
    public event System.Action<WeaponModeState, WeaponModeState, string> ModeChanged;
    public string LastModeReason { get; private set; } = "";
    public int AmmoDepletedDrops { get; private set; }
    WeaponModeState reportedMode = WeaponModeState.InfantryFirearm;
    int ammoLoadout = -1, reserveLoadout;
    RigCombat rigCombat;
    RigCombat Hub => rigCombat != null ? rigCombat : (rigCombat = GetComponent<RigCombat>());
    float ForceMultiplier => Hub != null ? Hub.CombatForce : 1f;
    public int ShotSequence { get; private set; }
    public bool Reloading => reloadAt > 0f && Time.time < reloadAt;
    // Keep the selected slot and its magazine intact while the hands are empty.
    public RigMelee Melee { get; } = new RigMelee();
    bool holstered;
    bool externalHolster;
    public bool IsArmed => !holstered && !externalHolster && held != null;
    public string HeldName => IsArmed ? heldWeapon : "Unarmed";
    public Transform HeldTransform => IsArmed ? held.transform : null;
    public bool BladeDrawn => IsArmed && Current.name == "VibrationBlade";
    public float ReloadProgress => Reloading ? 1f - Mathf.Clamp01((reloadAt - Time.time) / Current.reload) : 0f;
    public bool FlashlightOn => IsArmed && flashlightRig && tacticalLightOn;
    public VibrationBladeMaterialize Blade { get; private set; }
    public float LastHitMarkerTime { get; private set; } = -10f;
    public bool LastHitWasKill { get; private set; }
    public bool LastHitWasHeadshot { get; private set; }
    /// Seconds since the last shot left the barrel (large when never fired).
    public float SecondsSinceLastShot => Time.time - lastShotTime;

    int ammo, reserve;
    readonly bool[] weaponAvailability = Loadout.Select(_ => true).ToArray();
    float nextShot, reloadAt = -1f, nextSwitchAt;
    float lastShotTime = -10f;
    bool shotPending;

    // Dedicated detached FX objects (NEVER attached directly to Player root transform!)
    GameObject fxContainer;
    Light muzzleFlashLight;
    Light impactFlashLight;
    LineRenderer tracer;
    ParticleSystem impactBurst;
    float tracerOffAt;

    // Cinematic dual-beam tactical flashlight + subtle volumetric haze cone
    GameObject flashlightRig;
    Light spotHotspot;
    Light spotSpill;
    Transform beamConeTransform;
    Renderer bezelGlowRenderer;
    bool tacticalLightOn;
    public RigLockOn Focus => Hub ? Hub.LockOn : null;

    public void ResetFlashlight()
    {
        tacticalLightOn = false;
        ApplyFlashlightState();
    }

    static Mesh cachedBeamMesh;
    static Material cachedBeamMat;
    static Material cachedBezelMat;
    static Material cachedBrassMat;
    static PhysicsMaterial cachedBrassPhysMat;

    // Imported weapon pack audio, with synthesized clips as a fallback
    AudioSource weaponAudio;
    AudioSource weaponTailAudio;
    AudioSource weaponGearAudio;
    Coroutine reloadAudioRoutine;
    static WeaponAudioLibrary weaponAudioLibrary;
    static bool weaponAudioLibraryLoaded;
    static AudioClip sfxP90Shot, sfxPistolShot, sfxFlashlightClick, sfxReload, sfxHitTick, sfxKill;

    GameObject held;
    string heldWeapon;
    Transform socket;
    TacticalCharacterAnimation characterAnim;
    PlayerMotor motor;
    TacticalCharacterFx characterFx;

    ArenaDuelist rival;

    void Awake()
    {
        rival = GetComponent<ArenaDuelist>();
        ResetFlashlight();
        Melee.Load(this);
        // Safety cleanup: if an older prefab/scene attached a Light directly to Player root, remove it!
        var strayRootLight = GetComponent<Light>();
        if (strayRootLight != null) Destroy(strayRootLight);

        characterFx = GetComponent<TacticalCharacterFx>();
        if (characterFx == null) characterFx = gameObject.AddComponent<TacticalCharacterFx>();

        fxContainer = new GameObject("PlayerCombatFX");

        var mfGo = new GameObject("MuzzleFlashLight");
        mfGo.transform.SetParent(fxContainer.transform, false);
        muzzleFlashLight = mfGo.AddComponent<Light>();
        muzzleFlashLight.type = LightType.Point;
        muzzleFlashLight.range = 8.5f;
        muzzleFlashLight.intensity = 0f;
        muzzleFlashLight.color = new Color(1f, 0.78f, 0.40f);
        muzzleFlashLight.shadows = LightShadows.None;

        var impGo = new GameObject("ImpactFlashLight");
        impGo.transform.SetParent(fxContainer.transform, false);
        impactFlashLight = impGo.AddComponent<Light>();
        impactFlashLight.type = LightType.Point;
        impactFlashLight.range = 3.0f;
        impactFlashLight.intensity = 0f;
        impactFlashLight.color = new Color(1f, 0.88f, 0.62f);
        impactFlashLight.shadows = LightShadows.None;

        var t = new GameObject("BallisticTracer");
        t.transform.SetParent(fxContainer.transform, false);
        tracer = t.AddComponent<LineRenderer>();
        tracer.positionCount = 2;
        tracer.startWidth = 0.012f;
        tracer.endWidth = 0.005f;
        tracer.material = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.90f, 0.58f, 0.85f) };
        tracer.enabled = false;

        impactBurst = CreateImpactBurst(fxContainer.transform);

        weaponAudio = gameObject.GetComponent<AudioSource>();
        if (weaponAudio == null) weaponAudio = gameObject.AddComponent<AudioSource>();
        weaponAudio.spatialBlend = rival ? 1f : 0.15f;
        weaponAudio.playOnAwake = false;
        weaponTailAudio = AddWeaponAudioSource();
        weaponGearAudio = AddWeaponAudioSource();
        EnsureTacticalAudioClips();
        LoadWeaponAudioLibrary();
    }

    void OnDestroy()
    {
        if (fxContainer != null) Destroy(fxContainer);
    }

    void Start()
    {
        motor = GetComponent<PlayerMotor>();
        characterAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        var model = GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null)
                    ?? GetComponentInChildren<Animator>(true);
        if (model != null && model.avatar != null)
        {
            var hand = model.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand != null)
            {
                var s = hand.Find("WeaponSocket");
                if (s == null)
                {
                    var go = new GameObject("WeaponSocket");
                    go.transform.SetParent(hand, false);
                    s = go.transform;
                }
                socket = s;
            }
        }

        BallisticVfxPool.WarmUp();
        if (MatchManager.I && MatchManager.I.arenaRival) ResetArenaLoadout();
        else Equip(0, true);
        reportedMode = Mode;

        // Ensure tactical HUD + crosshair + flashlight status appear even when pressing Play directly in Backrooms_TPose
        if (!rival && MatchManager.I == null && Object.FindAnyObjectByType<MatchHud>() == null)
        {
            var me = GetComponent<Combatant>();
            if (me != null) gameObject.AddComponent<MatchHud>().BuildStandalone(me);
        }
    }

    public const int PistolIndex = 1;
    public bool ArenaLoadout { get; private set; }
    readonly (int magazine, int reserve)[] carried = new (int, int)[Loadout.Length];

    public void ResetArenaLoadout()
    {
        ArenaLoadout = true;
        Frags = 0;
        nextFrag = 0;
        System.Array.Clear(weaponAvailability, 0, weaponAvailability.Length);
        weaponAvailability[PistolIndex] = true;
        Equip(PistolIndex, true);
    }

    public int Frags { get; private set; } = 3;
    float nextFrag;
    public void CollectFrag() => Frags = Mathf.Min(3, Frags + 1);

    // Quick throws keep the current weapon and magazine. Arena racks supply the belt.
    void ThrowFrag(Combatant owner)
    {
        if (Frags == 0 || Time.time < nextFrag || Reloading || Melee.Active || !Camera.main) return;
        var spec = Loadout[FindLoadoutIndex("Frag")];
        var cam = Camera.main;
        var origin = transform.position + Vector3.up * 1.3f;
        var point = cam.TryGetComponent(out OverShoulderCamera view)
            ? view.GetWorldAimPoint(spec.maxRange, hitMask, false)
            : cam.transform.position + cam.transform.forward * spec.maxRange;
        Vector3 direction = (point - origin).normalized;
        if (Focus && Focus.TryGetAim(origin, true, spec.projectileSpeed * ForceMultiplier,
            spec.projectileGravity, direction, out var locked)) direction = locked;
        PlayerCombatProjectile.Launch(spec, origin, direction, owner, hitMask, ForceMultiplier, ForceMultiplier);
        Frags--;
        nextFrag = Time.time + spec.interval;
        lastShotTime = Time.time;
        characterAnim?.Fire();
    }

    public void SelectSlot(int index)
    {
        if (externalHolster || Melee.Active) return;
        if (index < 0)
        {
            if (IsArmed) DropToMelee("weapon wheel");
            return;
        }
        if (!IsAvailable(index)) return;
        if (index == Index && turretSpec == null)
        {
            if (holstered) ToggleHolster("weapon wheel");
            return;
        }
        Equip(index);
        if (Index == index) PlayEquip();
    }

    public bool IsAvailable(int index)
    {
        return index >= 0 && index < Loadout.Length && weaponAvailability[index];
    }

    public void SetAvailable(int index, bool available)
    {
        if (index < 0 || index >= Loadout.Length) return;
        weaponAvailability[index] = available;
        if (!available && index == Index) Cycle(1);
    }

    public bool Cycle(int direction)
    {
        if (direction == 0 || Loadout.Length == 0 || Time.time < nextSwitchAt) return false;
        int step = direction > 0 ? 1 : -1;
        for (int i = 1; i < Loadout.Length; i++)
        {
            int candidate = ((Index + step * i) % Loadout.Length + Loadout.Length) % Loadout.Length;
            if (!IsAvailable(candidate)) continue;
            Equip(candidate);
            return true;
        }
        return false;
    }

    /// Temporarily stows the active weapon (e.g. while lifting/carrying a large object) without changing the player's holster toggle.
    public void SetExternalHolster(bool locked)
    {
        if (externalHolster == locked) return;
        externalHolster = locked;
        if (locked)
        {
            Melee.Cancel();
            CancelReload();
            shotPending = false;
            lastShotTime = -10f;
            if (held != null) held.SetActive(false);
        }
        else if (held != null && !holstered)
        {
            held.SetActive(true);
            characterAnim?.WeaponSwitched();
        }
    }

    public void ToggleHolster() => ToggleHolster(holstered ? "B draw" : "holster");

    public void ToggleHolster(string reason)
    {
        if (held == null || (holstered && !IsAvailable(Index))) return;
        Melee.Cancel();
        holstered = !holstered;
        if (holstered)
        {
            CancelReload();
            shotPending = false;
            lastShotTime = -10f;
        }
        else if (turretSpec == null && TotalAmmo <= 0 && (!ArenaLoadout || Index == PistolIndex))
        {
            // The sidearm remains usable after the last magazine. Field weapons require a new pickup.
            ammo = Current.mag;
            reserve = Current.ReserveAmmo;
        }
        if (Blade)
        {
            held.SetActive(true);
            if (holstered) Blade.DeselectBlade();
            else Blade.SelectBlade();
        }
        else held.SetActive(!holstered);
        if (!holstered)
        {
            characterAnim?.WeaponSwitched();
            PlayEquip();
        }
        NotifyMode(reason);
    }

    /// keyboard B or gamepad X on a loose weapon by name: a wheel loadout weapon is drawn, a loose pickup weapon replaces whatever is in hand.
    public bool PickUp(string weaponName)
    {
        int index = FindLoadoutIndex(weaponName);
        if (index >= 0) { PickUp(index); return true; }
        var spec = FindPickupSpec(weaponName);
        if (spec == null) return false;
        EquipTurret(spec);
        return true;
    }

    /// keyboard B or gamepad X on a loose weapon: it goes straight into the hand (InfantryFirearm) with a fresh load.
    public void PickUp(int index)
    {
        index = Mathf.Clamp(index, 0, Loadout.Length - 1);
        weaponAvailability[index] = true;
        Equip(index, true);
        characterAnim?.WeaponSwitched();
        PlayEquip();
        NotifyMode("pickup " + Current.name);
    }

    /// Reverts to DualRigMelee (hands empty). Used for ammo depletion, holstering or selecting empty hands.
    public bool DropToMelee(string reason)
    {
        if (!IsArmed) return false;
        if (turretSpec != null)
        {
            // The stripped weapon is gone; the loadout gun comes back holstered with the ammo it had.
            turretSpec = null;
            RebuildHeld(preserveLoadoutAmmo: true);
            holstered = true;
            if (held != null) held.SetActive(false);
            CancelReload();
            shotPending = false;
            lastShotTime = -10f;
            Melee.Cancel();
            NotifyMode(reason);
            return true;
        }
        ToggleHolster(reason);
        return !IsArmed;
    }

    /// Tears a heavy weapon off a vehicle / turret. Replaces whatever is in hand.
    public void EquipTurret(WeaponSpec spec)
    {
        if (spec == null) return;
        if (turretSpec == null)
        {
            ammoLoadout = ammo;
            reserveLoadout = reserve;
        }
        Melee.Cancel();
        holstered = false;
        turretSpec = spec;
        nextSwitchAt = Time.time + 0.28f;
        RebuildHeld(preserveLoadoutAmmo: false);
        characterAnim?.WeaponSwitched();
        PlayEquip();
        NotifyMode((spec.infantryPickup ? "pickup " : "strip ") + spec.name);
    }

    void NotifyMode(string reason)
    {
        var now = Mode;
        LastModeReason = reason;
        if (now == reportedMode) return;
        var was = reportedMode;
        reportedMode = now;
        ModeChanged?.Invoke(was, now, reason);
    }

    void CancelReload()
    {
        reloadAt = -1f;
        if (reloadAudioRoutine != null) { StopCoroutine(reloadAudioRoutine); reloadAudioRoutine = null; }
    }

    public void Equip(int index, bool force = false)
    {
        if (!force && Time.time < nextSwitchAt) return;
        index = Mathf.Clamp(index, 0, Loadout.Length - 1);
        if ((!force || ArenaLoadout) && !IsAvailable(index)) return;
        if (ArenaLoadout && held && IsAvailable(Index))
            carried[Index] = turretSpec == null ? (ammo, reserve) : (ammoLoadout, reserveLoadout);
        if (!force && index == Index && holstered)
        {
            ToggleHolster();
            return;
        }
        Melee.Cancel();
        holstered = false;
        Index = index;
        turretSpec = null;
        nextSwitchAt = Time.time + 0.28f;
        RebuildHeld(preserveLoadoutAmmo: false);
        if (ArenaLoadout && !force) (ammo, reserve) = carried[Index];
        if (!force) characterAnim?.WeaponSwitched();
        NotifyMode(force ? "equip " + Current.name : "wheel " + Current.name);
    }

    /// Instantiates the weapon currently selected by Index / turretSpec into the hand socket.
    void RebuildHeld(bool preserveLoadoutAmmo)
    {
        if (held && Blade && Blade.IsSelected)
        {
            held.name = "RetractingBlade";
            Blade.Retire();
            Destroy(held, .88f);
        }
        else if (held) Destroy(held);
        Blade = null;
        shotPending = false;
        EquipSerial++;
        if (preserveLoadoutAmmo && ammoLoadout >= 0) { ammo = ammoLoadout; reserve = reserveLoadout; ammoLoadout = -1; }
        else { ammo = Current.mag; reserve = Current.ReserveAmmo; if (turretSpec == null) ammoLoadout = -1; }
        CancelReload();
        heldWeapon = Current.name;

        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t == transform) continue;
            bool isWeaponRoot = t.name.StartsWith("HeldWeapon_") || Loadout.Any(w => w.name == t.name);
            if (!isWeaponRoot) continue;
            if (held != null && t.gameObject == held) continue;
            Destroy(t.gameObject);
        }

        var prefab = Resources.Load<GameObject>(Current.model);
        if (prefab == null) { Debug.LogWarning("missing weapon prefab " + Current.model); return; }

        held = Instantiate(prefab, socket != null ? socket : transform, false);
        held.name = "HeldWeapon_" + Current.name;
        Blade = held.GetComponent<VibrationBladeMaterialize>();
        held.transform.localPosition = Vector3.zero;
        held.transform.localRotation = Quaternion.identity;
        foreach (var c in held.GetComponentsInChildren<Collider>(true)) Destroy(c);
        foreach (var r in held.GetComponentsInChildren<Renderer>(true))
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        var m = new GameObject("Muzzle");
        m.transform.SetParent(held.transform, false);
        m.transform.localPosition = Quaternion.Inverse(Quaternion.Euler(Current.mountEuler)) * Current.muzzlePos;
        m.transform.localRotation = Quaternion.Inverse(Quaternion.Euler(Current.mountEuler));
        muzzle = m.transform;

        if (Current.kind == PlayerWeaponKind.Hitscan || Current.kind == PlayerWeaponKind.Rocket)
            BuildCinematicFlashlight(m.transform, !Current.oneHanded);
        else
            flashlightRig = null;
        characterFx?.RefreshRenderers();
    }

    void BuildCinematicFlashlight(Transform muzzleParent, bool sideRail)
    {
        flashlightRig = new GameObject("CinematicFlashlight");
        flashlightRig.transform.SetParent(muzzleParent, false);
        // Long guns use the side rail, pistols use the under-barrel mount.
        flashlightRig.transform.localPosition = sideRail
            ? new Vector3(0.024f, 0.012f, -0.045f)
            : new Vector3(0.0f, -0.022f, -0.032f);
        flashlightRig.transform.localRotation = Quaternion.identity;

        // 1. High-candela tactical LED core throw hotspot (5400K crisp white-cool beam, soft shadows)
        var coreGo = new GameObject("CoreThrowSpot");
        coreGo.transform.SetParent(flashlightRig.transform, false);
        spotHotspot = coreGo.AddComponent<Light>();
        spotHotspot.type = LightType.Spot;
        spotHotspot.spotAngle = 38f;
        spotHotspot.innerSpotAngle = 12f;
        spotHotspot.range = 28f;
        spotHotspot.intensity = 15.5f;
        spotHotspot.color = new Color(0.93f, 0.97f, 1.0f);
        spotHotspot.shadows = LightShadows.Hard;
        spotHotspot.shadowCustomResolution = 512;
        spotHotspot.shadowStrength = 0.90f;
        spotHotspot.shadowNearPlane = 0.06f;

        // 2. Wide peripheral tactical lens spill (fills dark Backrooms alcoves naturally without harsh cutoff)
        var spillGo = new GameObject("WideSpillSpot");
        spillGo.transform.SetParent(flashlightRig.transform, false);
        spotSpill = spillGo.AddComponent<Light>();
        spotSpill.type = LightType.Spot;
        spotSpill.spotAngle = 86f;
        spotSpill.innerSpotAngle = 36f;
        spotSpill.range = 11.5f;
        spotSpill.intensity = 2.4f;
        spotSpill.color = new Color(0.90f, 0.95f, 1.0f);
        spotSpill.shadows = LightShadows.None;

        // 3. Subtle volumetric dust-haze beam cone + glowing emitter lens
        EnsureFlashlightVisualAssets();

        var bezelGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bezelGo.name = "FlashlightBezelLens";
        var bezelCol = bezelGo.GetComponent<Collider>();
        if (bezelCol != null) DestroyImmediate(bezelCol);
        bezelGo.transform.SetParent(flashlightRig.transform, false);
        bezelGo.transform.localPosition = new Vector3(0f, 0f, 0.005f);
        bezelGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        bezelGo.transform.localScale = Vector3.one * 0.018f;
        bezelGlowRenderer = bezelGo.GetComponent<Renderer>();
        bezelGlowRenderer.sharedMaterial = cachedBezelMat;
        bezelGlowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var coneGo = new GameObject("VolumetricBeamHaze", typeof(MeshFilter), typeof(MeshRenderer));
        coneGo.transform.SetParent(flashlightRig.transform, false);
        coneGo.transform.localPosition = new Vector3(0f, 0f, 0.015f);
        coneGo.transform.localRotation = Quaternion.identity;
        coneGo.GetComponent<MeshFilter>().sharedMesh = cachedBeamMesh;
        var cr = coneGo.GetComponent<MeshRenderer>();
        cr.sharedMaterial = cachedBeamMat;
        cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cr.receiveShadows = false;
        beamConeTransform = coneGo.transform;

        ApplyFlashlightState();
    }

    void ApplyFlashlightState()
    {
        if (flashlightRig != null)
            flashlightRig.SetActive(tacticalLightOn);
    }

    void Update()
    {
        if (RigGamepad.Paused || (!rival && RigGamepad.Captured)) return;
        float dt = Time.deltaTime;
        if (muzzleFlashLight != null && muzzleFlashLight.intensity > 0f)
            muzzleFlashLight.intensity = Mathf.Max(0f, muzzleFlashLight.intensity - dt * 55f);
        if (impactFlashLight != null && impactFlashLight.intensity > 0f)
            impactFlashLight.intensity = Mathf.Max(0f, impactFlashLight.intensity - dt * 45f);
        if (tracer != null && tracer.enabled && Time.time > tracerOffAt)
            tracer.enabled = false;

        var me = GetComponent<Combatant>();
        if (me != null && !me.Alive)
        {
            Melee.Cancel();
            if (flashlightRig != null && flashlightRig.activeSelf) flashlightRig.SetActive(false);
            return;
        }
        if (flashlightRig != null && flashlightRig.activeSelf != tacticalLightOn)
            flashlightRig.SetActive(tacticalLightOn);

        // Dynamically clip volumetric beam length against close walls so haze never pokes through geometry
        if (FlashlightOn && beamConeTransform != null && flashlightRig != null)
        {
            float maxConeLen = 3.1f;
            Vector3 origin = flashlightRig.transform.position;
            Vector3 dir = flashlightRig.transform.forward;
            if (Physics.Raycast(origin, dir, out var hit, maxConeLen, hitMask, QueryTriggerInteraction.Ignore)
                && hit.collider.transform.root != transform.root)
            {
                float ratio = Mathf.Clamp(hit.distance / maxConeLen, 0.08f, 1f);
                beamConeTransform.localScale = new Vector3(ratio, ratio, ratio);
            }
            else
            {
                beamConeTransform.localScale = Vector3.one;
            }
        }

        bool fire = false, firePressed = false, reload = false, toggleLight = false, toggleHolster = false;
        bool bPressed = false, secondary = false, gunStrike = false;
        int switchTo = -1, cycleDirection = 0;
        if (rival)
        {
            fire = firePressed = rival.Fire;
            switchTo = rival.SwitchTo;
            toggleHolster = rival.ToggleWeapon;
            reload = rival.Reload;
            gunStrike = rival.GunStrike;
            bPressed = rival.CollectWeapon;
        }
        else
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            var mouse = Mouse.current;
            if (mouse != null)
            {
                fire = mouse.leftButton.isPressed;
                firePressed = mouse.leftButton.wasPressedThisFrame;
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.1f) cycleDirection = scroll > 0 ? 1 : -1;
            }
            if (kb != null)
            {
                bPressed = kb.bKey.wasPressedThisFrame;
                gunStrike = kb.gKey.wasPressedThisFrame;
                if (kb.rKey.wasPressedThisFrame) reload = true;
                if (kb.fKey.wasPressedThisFrame || kb.tKey.wasPressedThisFrame) toggleLight = true;
                if (kb.digit1Key.wasPressedThisFrame) switchTo = 0;
                if (kb.digit2Key.wasPressedThisFrame) switchTo = 1;
            }
            if (pad != null)
            {
                fire |= pad.rightTrigger.isPressed;
                firePressed |= pad.rightTrigger.wasPressedThisFrame;
                gunStrike |= pad.rightStickButton.wasPressedThisFrame;
                secondary = pad.rightShoulder.wasPressedThisFrame;
                reload |= Hub && Hub.Pad && Hub.Pad.ReloadPressed;
                if (pad.dpad.up.wasPressedThisFrame) toggleLight = true;
            }
#else
            fire = Input.GetMouseButton(0);
            firePressed = Input.GetMouseButtonDown(0);
            bPressed = Input.GetKeyDown(KeyCode.B);
            gunStrike = Input.GetKeyDown(KeyCode.G);
            reload = Input.GetKeyDown(KeyCode.R);
            toggleLight = Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.T);
            if (Input.GetKeyDown(KeyCode.Alpha1)) switchTo = 0;
            if (Input.GetKeyDown(KeyCode.Alpha2)) switchTo = 1;
#endif
        }
        if (externalHolster || GripTuner.Open || (MatchManager.I != null && MatchManager.I.MatchOver))
        {
            Melee.Cancel();
            return;
        }

        if (Melee.GunStrike || (IsArmed && Melee.SprintPunch) || (!rival && Hub && ((Hub.Pad && Hub.Pad.Blocking) || Hub.Stripping && !bPressed))) return;
        if (gunStrike && Melee.BeginGunStrike(ForceMultiplier)) return;
        if (secondary)
        {
            if (IsArmed && Current.kind != PlayerWeaponKind.Hitscan)
                fire = firePressed = true;
            else
            {
                ThrowFrag(me);
                return;
            }
        }
        if (bPressed)
        {
            if (Hub != null) Hub.OnBPressed(); else ToggleHolster();
            return;
        }
        if (toggleHolster)
        {
            ToggleHolster();
            return;
        }

        if (IsArmed && !BladeDrawn && toggleLight)
        {
            tacticalLightOn = !tacticalLightOn;
            ApplyFlashlightState();
            PlayClip(sfxFlashlightClick, 0.55f, 1.0f);
        }

        if (cycleDirection != 0)
        {
            // Mouse wheel stays the weapon switch (also while a stripped turret weapon is in hand: it is dropped).
            if (Hub != null && Hub.Stripping) Hub.CancelStrip();
            if (Cycle(cycleDirection)) PlayEquip();
            return;
        }

        if (switchTo >= 0 && (switchTo != Index || holstered) && IsAvailable(switchTo))
        {
            if (switchTo == Index) ToggleHolster();
            else
            {
                Equip(switchTo);
                if (Index == switchTo) PlayEquip();
            }
            return;
        }

        if (!IsArmed)
        {
            // DualRigMelee: X / Y slots are driven by RigCombat (tap = light, hold = charged heavy).
            Melee.Advance();
            return;
        }
        if (BladeDrawn) { Melee.Advance(); return; }
        if (reload && !Reloading && ammo < Current.mag && reserve > 0) StartReload();
        if (reloadAt > 0f && Time.time >= reloadAt)
        {
            int take = Mathf.Min(Current.mag - ammo, reserve);
            ammo += take;
            reserve -= take;
            reloadAt = -1f;
        }

        bool wantsShot = Current.automatic ? fire : firePressed;
        if (wantsShot && !Reloading && Time.time >= nextShot)
        {
            if (ammo <= 0)
            {
                if (reserve > 0) StartReload(); else DropToMelee("ammo depleted");
                return;
            }
            nextShot = Time.time + Current.interval;
            ammo--;
            ShotSequence++;

            // If firing while sprinting, break sprint so the weapon comes up to combat ready
            if (motor != null && motor.Sprinting && !motor.OwnedByRig)
                motor.CancelSprint();

            characterAnim?.Fire();

            // Body flinch only on the first shot of a burst (gated by cooldown).
            // Subsequent auto-fire shots only kick the weapon and camera.
            var cam = Camera.main;
            if (cam != null && characterAnim != null && Time.time - lastShotTime > 0.15f)
                characterAnim.Flinch(rival ? transform.forward : cam.transform.forward);

            lastShotTime = Time.time;
            shotPending = true;
        }
    }

    void LateUpdate()
    {
        if (RigGamepad.Paused) return;
        if (holstered || BladeDrawn || Melee.GunStrike || Melee.SprintPunch) Melee.Resolve(this, characterAnim);
        if (!shotPending) return;
        shotPending = false;
        Shoot();
        // Spec 4.1 #4: the weapon is dropped the moment ammunition reaches zero.
        if (IsArmed && ammo <= 0 && reserve <= 0)
        {
            AmmoDepletedDrops++;
            if (ArenaLoadout && turretSpec == null && Index != PistolIndex)
            {
                weaponAvailability[Index] = false;
                nextSwitchAt = 0;
                Equip(PistolIndex);
                return;
            }
            DropToMelee("ammo depleted");
        }
    }

    void StartReload()
    {
        reloadAt = Time.time + Current.reload;
        characterAnim?.Reload();
        var set = LoadWeaponAudioLibrary()?.For(Current.AudioKey);
        if (set != null && set.reloadStages != null && set.reloadStages.Length > 0)
        {
            if (reloadAudioRoutine != null) StopCoroutine(reloadAudioRoutine);
            reloadAudioRoutine = StartCoroutine(PlayReloadSequence(set, Current.reload));
        }
        else
        {
            PlayClip(sfxReload, 0.45f, 1f);
        }
    }

    IEnumerator PlayReloadSequence(WeaponAudioLibrary.WeaponSet set, float duration)
    {
        int count = set.reloadStages.Length;
        float step = duration * 0.86f / Mathf.Max(1, count - 1);
        for (int i = 0; i < count; i++)
        {
            if (i > 0) yield return new WaitForSeconds(step);
            PlayGear(set.reloadStages[i], set.reloadVolume);
        }
        reloadAudioRoutine = null;
    }

    void OnDisable()
    {
        Melee.Cancel();
        shotPending = false;
        if (reloadAudioRoutine != null) { StopCoroutine(reloadAudioRoutine); reloadAudioRoutine = null; }
        if (tracer != null) tracer.enabled = false;
        if (muzzleFlashLight != null) muzzleFlashLight.intensity = 0f;
        if (impactFlashLight != null) impactFlashLight.intensity = 0f;
    }

    void Shoot()
    {
        var cam = Camera.main;
        if (cam == null) return;

        Vector3 muzzleWorld = muzzle != null
            ? muzzle.position
            : cam.transform.position + cam.transform.forward * 0.50f;
        bool launchesProjectile = Current.kind != PlayerWeaponKind.Hitscan;

        if (muzzleFlashLight != null)
        {
            muzzleFlashLight.transform.position = muzzleWorld;
            muzzleFlashLight.intensity = launchesProjectile && Current.kind != PlayerWeaponKind.Rocket
                ? 0f : Mathf.Lerp(7.5f, 13f, Mathf.Clamp01(Current.cameraShake));
        }

        var camOts = rival ? null : cam.GetComponent<OverShoulderCamera>();
        camOts?.AddShake(Current.cameraShake);
        PlayWeaponShot();
        EjectPhysicalShellCasing();
        LastHitWasKill = false;
        LastHitWasHeadshot = false;

        float aim = characterAnim != null ? characterAnim.AimBlend : (motor != null && motor.Aiming ? 1f : 0f);
        float movePenalty = motor != null ? Mathf.Clamp01(motor.PlanarSpeed / 4f) * 0.35f : 0f;
        float stanceFactor = motor != null ? Mathf.Lerp(1f, 0.72f, motor.CrouchBlend) * (motor.InCover && motor.CoverPeeking ? 0.85f : 1f) : 1f;
        float effSpread = Current.spread * Mathf.Lerp(1f, 0.28f, aim) * (1f + movePenalty) * stanceFactor;

        Vector3 baseDir = cam.transform.forward;
        if (rival)
            baseDir = (rival.AimPoint - muzzleWorld).normalized;
        else if (camOts != null)
        {
            Vector3 aimPoint = camOts.GetWorldAimPoint(Current.maxRange, hitMask, false);
            Vector3 toAim = aimPoint - muzzleWorld;
            if (toAim.sqrMagnitude > 0.001f) baseDir = toAim.normalized;
        }
        else
        {
            Vector3 aimPoint = cam.transform.position + cam.transform.forward * Current.maxRange;
            Vector3 toAim = aimPoint - muzzleWorld;
            if (toAim.sqrMagnitude > 0.001f) baseDir = toAim.normalized;
        }

        // MSP Rig CombatForce: firearm damage, throw speed and throw damage.
        float force = ForceMultiplier;
        bool thrown = Current.kind == PlayerWeaponKind.Grenade || Current.kind == PlayerWeaponKind.Smoke || Current.kind == PlayerWeaponKind.Flash;
        float launchSpeed = Current.projectileSpeed * (thrown ? force : 1f);

        // LT / L2 lock-on (spec 2.2): smart-link optics aim at the locked target and automatically lead non-homing
        // projectiles. Hitscan rounds are aimed straight at the target.
        var lockOn = Hub != null ? Hub.LockOn : null;
        if (lockOn != null && lockOn.TryGetAim(muzzleWorld, launchesProjectile, launchSpeed, Current.projectileGravity, baseDir, out Vector3 lockedDir))
            baseDir = lockedDir;

        if (Current.kind == PlayerWeaponKind.Hitscan || Current.kind == PlayerWeaponKind.Rocket)
            BallisticVfxPool.SpawnMuzzleFlash(muzzleWorld, baseDir, Current.p90Shell);

        if (launchesProjectile)
        {
            PlayerCombatProjectile.Launch(Current, muzzleWorld, baseDir, GetComponentInParent<Combatant>(), hitMask,
                force, thrown ? force : 1f);
            // Spec 2.2: a heavy launcher fired in the air kicks the Rig into a recoil backflip.
            if (Current.heavyLauncher) GetComponent<RigLocomotion>()?.TryRecoilBackflip(baseDir);
            return;
        }

        FireHitscan(muzzleWorld, baseDir, effSpread, GetComponentInParent<Combatant>(), camOts);
        if (tracer != null) tracer.enabled = false;
    }

    readonly System.Collections.Generic.List<BallisticHitRecord> pelletHits = new(5);

    void FireHitscan(Vector3 origin, Vector3 baseDir, float effSpread, Combatant self, OverShoulderCamera camOts)
    {
        bool anyHit = false, anyKill = false, anyHeadshot = false, anyFlesh = false;
        Vector3 lastEnd = origin, lastDir = baseDir;
        for (int i = 0; i < Mathf.Max(1, Current.pellets); i++)
        {
            Quaternion spreadRot = Quaternion.Euler(
                Random.Range(-effSpread, effSpread) * 0.5f,
                Random.Range(-effSpread, effSpread) * 0.5f, 0f);
            Vector3 dir = (Quaternion.LookRotation(baseDir) * spreadRot) * Vector3.forward;
            var shot = BallisticsHelper.FireBullet(
                origin, dir, Current.maxRange, Current.damage * ForceMultiplier, Current.penetration, hitMask, self,
                envDamageScale: 0.4f, propImpulse: Current.propImpulse, allowExitDeflection: true, scratchRecords: pelletHits);
            BallisticVfxPool.SpawnTracer(origin, shot);

            lastEnd = shot.endPoint;
            lastDir = dir;
            anyHit |= shot.hitCombatant;
            anyKill |= shot.hitWasKill;
            anyHeadshot |= shot.hitWasHeadshot;
            anyFlesh |= shot.hitFlesh;
            if (shot.hitAnything && impactFlashLight != null)
            {
                impactFlashLight.transform.position = shot.endPoint - dir * 0.08f;
                impactFlashLight.intensity = 3.2f;
            }
        }

        if (anyHit && !rival)
        {
            LastHitMarkerTime = Time.time;
            LastHitWasKill = anyKill;
            LastHitWasHeadshot = anyHeadshot;
            PlayClip(sfxHitTick, 0.55f, anyHeadshot ? 1.18f : 1.0f);
            if (anyKill)
            {
                PlayClip(sfxKill, 0.50f, 0.92f);
                camOts?.AddShake(0.35f);
            }
        }
        if (anyFlesh) EmitImpact(lastEnd, lastDir, true);
    }

    /// Ejects a pooled spinning casing from the configured port and direction.
    void EjectPhysicalShellCasing()
    {
        if (held == null || !Current.ejectShells) return;

        Transform w = held.transform;
        Quaternion canonRot = w.rotation * Quaternion.Inverse(Quaternion.Euler(Current.mountEuler));
        Vector3 portPos = w.position + canonRot * Current.ejectionPort;
        Vector3 localDirection = Current.ejectionDirection + new Vector3(
            Random.Range(-0.14f, 0.14f), Random.Range(-0.10f, 0.16f), Random.Range(-0.12f, 0.12f));
        Vector3 ejectDir = (canonRot * localDirection).normalized;
        float ejectSpeed = Random.Range(Current.ejectionSpeed.x, Current.ejectionSpeed.y);
        Vector3 angVel = new Vector3(Random.Range(-28f, 28f), Random.Range(-28f, 28f), Random.Range(-28f, 28f));

        BallisticVfxPool.SpawnShellCasing(
            portPos,
            canonRot * Quaternion.Euler(90f, 0f, 0f),
            ejectDir * ejectSpeed,
            angVel,
            Current.p90Shell,
            GetComponent<CharacterController>());
    }

    ParticleSystem CreateImpactBurst(Transform parent)
    {
        var go = new GameObject("ImpactBurst");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.30f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 4.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.035f);
        main.startColor = new Color(1f, 0.72f, 0.32f, 1f);
        main.maxParticles = 80;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.45f;
        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });
        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 28f;
        shape.radius = 0.025f;
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = new Material(Shader.Find("Sprites/Default"));
        ps.Stop();
        return ps;
    }

    void EmitImpact(Vector3 position, Vector3 direction, bool flesh)
    {
        if (impactBurst == null) return;
        impactBurst.transform.position = position;
        impactBurst.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
        var main = impactBurst.main;
        main.startColor = flesh ? new Color(0.55f, 0.07f, 0.045f, 1f) : new Color(1f, 0.72f, 0.32f, 1f);
        impactBurst.Emit(18);
    }

    /// Surface impact particles (dust/sparks/concrete chips) on wall/floor hits.
    void EmitSurfaceImpact(Vector3 position, Vector3 direction, Collider hitCollider)
    {
        var go = new GameObject("SurfaceImpact");
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.40f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.05f);
        main.startColor = new Color(0.85f, 0.78f, 0.7f, 1f);
        main.maxParticles = 10;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.8f;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 10) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 30f;
        shape.radius = 0.03f;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = new Material(Shader.Find("Sprites/Default"));
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        ps.Play();
        Destroy(go, 0.8f);
    }

    void PlayWeaponShot()
    {
        if (Current.kind == PlayerWeaponKind.Grenade || Current.kind == PlayerWeaponKind.Smoke || Current.kind == PlayerWeaponKind.Flash)
        {
            PlayEquip();
            return;
        }
        var set = LoadWeaponAudioLibrary()?.For(Current.AudioKey);
        if (set == null || set.shots == null || set.shots.Length == 0)
        {
            PlayClip(!Current.oneHanded ? sfxP90Shot : sfxPistolShot, 0.78f, Random.Range(0.96f, 1.04f));
            return;
        }

        float pitch = Random.Range(set.shotPitch.x, set.shotPitch.y);
        PlaySource(weaponAudio, set.shots[Random.Range(0, set.shots.Length)], set.shotVolume, pitch);
        if (set.tails != null && set.tails.Length > 0 && Random.value <= set.tailChance)
            PlaySource(weaponTailAudio, set.tails[Random.Range(0, set.tails.Length)], set.tailVolume, Random.Range(0.99f, 1.01f));
    }

    void PlayEquip()
    {
        var set = LoadWeaponAudioLibrary()?.For(Current.AudioKey);
        if (set == null || set.equip == null || set.equip.Length == 0)
        {
            PlayClip(sfxFlashlightClick, 0.35f, 0.82f);
            return;
        }

        PlayGear(set.equip[Random.Range(0, set.equip.Length)], set.equipVolume, Random.Range(0.98f, 1.02f));
    }

    void PlayGear(AudioClip clip, float volume, float pitch = 1f)
    {
        PlaySource(weaponGearAudio, clip, volume, pitch);
    }

    void PlayClip(AudioClip clip, float volume, float pitch)
    {
        PlaySource(weaponAudio, clip, volume, pitch);
    }

    static void PlaySource(AudioSource source, AudioClip clip, float volume, float pitch)
    {
        if (source == null || clip == null) return;
        source.pitch = pitch;
        source.PlayOneShot(clip, volume);
    }

    AudioSource AddWeaponAudioSource()
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.spatialBlend = rival ? 1f : 0.15f;
        source.playOnAwake = false;
        return source;
    }

    static WeaponAudioLibrary LoadWeaponAudioLibrary()
    {
        if (!weaponAudioLibraryLoaded)
        {
            weaponAudioLibraryLoaded = true;
            weaponAudioLibrary = Resources.Load<WeaponAudioLibrary>("WeaponAudioLibrary");
            if (weaponAudioLibrary == null)
                Debug.LogWarning("WeaponAudioLibrary not found under Resources; using synthesized fallback weapon audio.");
        }
        return weaponAudioLibrary;
    }

    static void EnsureFlashlightVisualAssets()
    {
        if (cachedBeamMesh == null)
        {
            const int segs = 20;
            const float len = 3.1f;
            const float r0 = 0.012f;
            const float r1 = 0.68f;

            var verts = new Vector3[(segs + 1) * 2];
            var cols = new Color[(segs + 1) * 2];
            var uvs = new Vector2[(segs + 1) * 2];
            var tris = new int[segs * 6];

            for (int i = 0; i <= segs; i++)
            {
                float u = (float)i / segs;
                float ang = u * Mathf.PI * 2f;
                float c = Mathf.Cos(ang), s = Mathf.Sin(ang);
                verts[i * 2] = new Vector3(c * r0, s * r0, 0f);
                verts[i * 2 + 1] = new Vector3(c * r1, s * r1, len);
                cols[i * 2] = new Color(0.88f, 0.95f, 1.0f, 0.055f);
                cols[i * 2 + 1] = new Color(0.88f, 0.95f, 1.0f, 0.0f);
                uvs[i * 2] = new Vector2(u, 0f);
                uvs[i * 2 + 1] = new Vector2(u, 1f);
            }
            for (int i = 0; i < segs; i++)
            {
                int b = i * 2;
                int ti = i * 6;
                tris[ti] = b; tris[ti + 1] = b + 1; tris[ti + 2] = b + 2;
                tris[ti + 3] = b + 2; tris[ti + 4] = b + 1; tris[ti + 5] = b + 3;
            }
            cachedBeamMesh = new Mesh { name = "FlashlightVolumetricCone" };
            cachedBeamMesh.vertices = verts;
            cachedBeamMesh.colors = cols;
            cachedBeamMesh.uv = uvs;
            cachedBeamMesh.triangles = tris;
            cachedBeamMesh.RecalculateNormals();
            cachedBeamMesh.RecalculateBounds();
        }

        if (cachedBeamMat == null)
        {
            // Sprites/Default multiplies vertex color & alpha cleanly in URP without depth-write artifacts
            var sh = Shader.Find("Sprites/Default");
            cachedBeamMat = new Material(sh) { name = "FlashlightBeamHazeMat" };
            cachedBeamMat.color = new Color(0.92f, 0.97f, 1.0f, 0.65f);
            cachedBeamMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            cachedBeamMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One); // Additive haze glow
            cachedBeamMat.SetInt("_ZWrite", 0);
            cachedBeamMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
        }

        if (cachedBezelMat == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            cachedBezelMat = new Material(sh) { name = "FlashlightBezelGlowMat" };
            if (cachedBezelMat.HasProperty("_BaseColor"))
                cachedBezelMat.SetColor("_BaseColor", new Color(2.4f, 2.5f, 2.8f, 1f));
            cachedBezelMat.color = new Color(2.4f, 2.5f, 2.8f, 1f);
        }
    }

    static void EnsureTacticalAudioClips()
    {
        if (sfxP90Shot != null) return;
        const int sr = 44100;

        // Crisp 5.7x28mm P90 crack + low punch
        sfxP90Shot = MakeClip("P90_Shot", sr, 0.11f, (t, rng) =>
        {
            float env = Mathf.Exp(-t * 42f);
            float punch = Mathf.Sin(2f * Mathf.PI * (145f * Mathf.Exp(-t * 18f)) * t) * Mathf.Exp(-t * 32f);
            float crack = ((float)rng.NextDouble() * 2f - 1f) * env;
            float bolt = t > 0.032f ? Mathf.Sin(2f * Mathf.PI * 1900f * t) * Mathf.Exp(-(t - 0.032f) * 140f) * 0.25f : 0f;
            return Mathf.Clamp(punch * 0.65f + crack * 0.60f + bolt, -1f, 1f);
        });

        // Heavy .45 ACP M1911 boom + slide ring
        sfxPistolShot = MakeClip("M1911_Shot", sr, 0.17f, (t, rng) =>
        {
            float env = Mathf.Exp(-t * 28f);
            float boom = Mathf.Sin(2f * Mathf.PI * (110f * Mathf.Exp(-t * 14f)) * t) * Mathf.Exp(-t * 22f);
            float blast = ((float)rng.NextDouble() * 2f - 1f) * env;
            return Mathf.Clamp(boom * 0.75f + blast * 0.65f, -1f, 1f);
        });

        // Tactile SureFire tailcap switch click
        sfxFlashlightClick = MakeClip("Light_Click", sr, 0.035f, (t, rng) =>
        {
            float click1 = Mathf.Sin(2f * Mathf.PI * 2400f * t) * Mathf.Exp(-t * 260f);
            float click2 = t > 0.012f ? Mathf.Sin(2f * Mathf.PI * 3200f * (t - 0.012f)) * Mathf.Exp(-(t - 0.012f) * 300f) : 0f;
            return Mathf.Clamp((click1 + click2 * 0.8f) * 0.7f, -1f, 1f);
        });

        // Mechanical mag release + bolt rack cue
        sfxReload = MakeClip("Weapon_ReloadCue", sr, 0.26f, (t, rng) =>
        {
            float m1 = t < 0.08f ? (((float)rng.NextDouble() * 2f - 1f) * 0.4f + Mathf.Sin(2f * Mathf.PI * 620f * t) * 0.5f) * Mathf.Exp(-t * 65f) : 0f;
            float m2 = t > 0.14f ? (((float)rng.NextDouble() * 2f - 1f) * 0.5f + Mathf.Sin(2f * Mathf.PI * 980f * (t - 0.14f)) * 0.5f) * Mathf.Exp(-(t - 0.14f) * 55f) : 0f;
            return Mathf.Clamp((m1 + m2) * 0.65f, -1f, 1f);
        });

        // Subtle tactical hit-confirm tick
        sfxHitTick = MakeClip("Hit_Tick", sr, 0.03f, (t, rng) =>
            Mathf.Clamp(Mathf.Sin(2f * Mathf.PI * 1650f * t) * Mathf.Exp(-t * 220f) * 0.6f, -1f, 1f));

        // Low, short kill-confirm thump
        sfxKill = MakeClip("Kill_Confirm", sr, 0.16f, (t, rng) =>
        {
            float body = Mathf.Sin(2f * Mathf.PI * 90f * t) * Mathf.Exp(-t * 24f) * 0.75f;
            float click = Mathf.Sin(2f * Mathf.PI * 1200f * t) * Mathf.Exp(-t * 70f) * 0.20f;
            return Mathf.Clamp(body + click, -1f, 1f);
        });
    }

    static AudioClip MakeClip(string name, int sampleRate, float duration, System.Func<float, System.Random, float> gen)
    {
        int n = Mathf.Max(64, Mathf.RoundToInt(sampleRate * duration));
        var data = new float[n];
        var rng = new System.Random(name.GetHashCode());
        for (int i = 0; i < n; i++)
            data[i] = gen((float)i / sampleRate, rng);
        var clip = AudioClip.Create(name, n, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
