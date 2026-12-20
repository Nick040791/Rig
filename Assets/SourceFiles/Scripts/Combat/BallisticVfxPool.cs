using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

/// World-class VRAM-friendly pooled VFX, decal, tracer, muzzle-flash, shell-casing,
/// and hard-capped debris manager for URP tactical combat.
public class BallisticVfxPool : MonoBehaviour
{
    public const int MaxActiveDebrisCap = 96;
    public const int MaxVfxPoolSize = 48;
    public const int MaxDecalCap = 64;
    public const int MaxTracerPoolSize = 16;
    public const int MaxShellPoolSize = 32;
    public const int MaxAssetStoreImpactPoolSlots = 48;
    public const int MaxAssetStoreShockwavePoolSlots = 24;
    public const int MaxAssetStoreHqExplosionPoolSlots = 6;

    [Header("Asset Store VFX Library (Vefects Impact + Mirza/Vefects Shockwaves)")]
    public TestArenaVfxLibrary vfxLibrary;

    static BallisticVfxPool instance;
    bool initialized;

    // Telemetry for Play Mode QA & performance verification
    public static int ActiveDebrisCount => activeDebris.Count;
    public static int PeakActiveDebris { get; private set; }
    public static int TotalDebrisSpawned { get; private set; }
    public static int TotalVfxEmitted { get; private set; }
    public static int TotalFuelBlasts { get; private set; }
    public static int ActiveDecalCount => instance != null ? instance.CountActiveDecals() : 0;
    public static int TotalDecalsSpawned { get; private set; }
    public static int TotalTracersSpawned { get; private set; }
    public static int TotalMuzzleFlashes { get; private set; }
    public static int TotalShellsEjected { get; private set; }
    public static int TotalFootstepPuffs { get; private set; }
    public static int TotalAssetStoreImpactsSpawned { get; private set; }
    public static int TotalAssetStoreShockwavesSpawned { get; private set; }
    public static int TotalAssetStoreImpactRecycles { get; private set; }
    public static int TotalAssetStoreShockwaveRecycles { get; private set; }
    public static int TotalAssetStoreHqExplosionsSpawned { get; private set; }
    public static int TotalAssetStoreHqExplosionRecycles { get; private set; }
    public static int AssetStoreImpactPoolCount => instance != null ? instance.totalImpactPoolSlots : 0;
    public static int AssetStoreShockwavePoolCount => instance != null ? instance.totalShockwavePoolSlots : 0;
    public static int AssetStoreHqExplosionPoolCount => instance != null ? instance.totalHqExplosionPoolSlots : 0;
    public static TestArenaVfxLibrary ActiveVfxLibrary => instance != null ? instance.vfxLibrary : TestArenaVfxLibrary.LoadDefault();
    public static int VfxTextureCount => vfxTextures != null ? vfxTextures.Length : 0;
    public static long VfxTextureVramBytes
    {
        get
        {
            if (vfxTextures == null) return 0;
            long total = 0;
            for (int i = 0; i < vfxTextures.Length; i++)
                if (vfxTextures[i] != null) total += Profiler.GetRuntimeMemorySizeLong(vfxTextures[i]);
            return total;
        }
    }
    public static int AssetStoreVfxTextureCount => instance != null && instance.assetStoreTextures != null ? instance.assetStoreTextures.Length : 0;
    public static long AssetStoreVfxTextureVramBytes
    {
        get
        {
            if (instance == null || instance.assetStoreTextures == null) return 0;
            long total = 0;
            for (int i = 0; i < instance.assetStoreTextures.Length; i++)
                if (instance.assetStoreTextures[i] != null) total += Profiler.GetRuntimeMemorySizeLong(instance.assetStoreTextures[i]);
            return total;
        }
    }

    static readonly int[] impactSpawnsByCategory = new int[7];
    static readonly int[] shockwaveSpawnsByKind = new int[5];

    public static int GetAssetStoreImpactSpawns(ImpactVfxCategory cat) => impactSpawnsByCategory[(int)cat];
    public static int GetAssetStoreShockwaveSpawns(ShockwaveVfxKind kind) => shockwaveSpawnsByKind[(int)kind];

    static readonly LinkedList<DebrisFragment> activeDebris = new LinkedList<DebrisFragment>();
    static readonly Dictionary<DebrisShapeKind, Mesh> meshCache = new Dictionary<DebrisShapeKind, Mesh>();
    static readonly Dictionary<BallisticMaterialType, PhysicsMaterial> physMatCache = new Dictionary<BallisticMaterialType, PhysicsMaterial>();

    // Shared compact procedural VFX textures (256x256 RGBA32, mipmapped, generated once)
    static Texture2D texSmoke;
    static Texture2D texSpark;
    static Texture2D texFlash;
    static Texture2D texRing;
    static Texture2D texFlame;
    static Texture2D texBulletDecal;
    static Texture2D texScorchDecal;
    static Texture2D[] vfxTextures;

    // Shared URP materials
    static Material matSmokeAlpha;
    static Material matGritAlpha;
    static Material matSparkAdd;
    static Material matFlashAdd;
    static Material matRingAdd;
    static Material matFlameAdd;
    static Material matBulletDecal;
    static Material matScorchDecal;
    static Material matTracerAdd;
    static Material matMuzzleAdd;
    static Material matBrassShell;
    static PhysicsMaterial physMatBrass;
    static Mesh quadMesh;
    static Mesh cylinderMesh;

    enum VfxLayerKind { Smoke, Grit, Spark, Flash, Ring, Flame }

    ParticleSystem[] vfxPool;
    int vfxCursor;

    // Pooled dynamic point light for fuel drum explosions
    Light blastFlashLight;
    float blastFlashIntensity;

    // Pooled bullet-hole & scorch decals (strict ring buffer)
    struct DecalEntry
    {
        public GameObject go;
        public MeshRenderer renderer;
        public MaterialPropertyBlock mpb;
        public Color baseColor;
        public float expireAt;
    }
    static readonly RaycastHit[] scorchHitBuf = new RaycastHit[16];
    DecalEntry[] decalPool;
    int decalCursor;
    Transform decalContainer;

    // Pooled high-speed multi-segment HDR tracers
    struct TracerEntry
    {
        public LineRenderer lr;
        public Vector3[] path;
        public float[] cumDist;
        public int pointCount;
        public float totalDist;
        public float headDist;
        public float speed;
        public float tailLen;
        public float age;
        public float maxLife;
        public bool active;
    }
    TracerEntry[] tracerPool;
    int tracerCursor;

    // Pooled spinning brass shell casings
    struct ShellEntry
    {
        public GameObject go;
        public Rigidbody rb;
        public Collider col;
        public float hideAt;
        public bool active;
    }
    ShellEntry[] shellPool;
    int shellCursor;

    // Layered crossed star + cone muzzle flash rig
    GameObject muzzleRig;
    Transform muzzleFlashRoot;
    float muzzleHideAt;

    // Bounded ring-buffer pools for Asset Store Impact VFX (Vefects) & Shockwave VFX (Mirza + Vefects)
    struct PooledPrefabSlot
    {
        public GameObject go;
        public ParticleSystem[] systems;
        public TrailRenderer[] trails;
        public Vector3 baseScale;
        public float maxDuration;
        public float expireAt;
        public bool active;
        public int playCount;
    }

    class PrefabRingPool
    {
        public PooledPrefabSlot[] slots;
        public int cursor;
    }

    PrefabRingPool[] impactPrefabPools;
    PrefabRingPool[] shockwavePrefabPools;
    PrefabRingPool[] hqExplosionPrefabPools;
    int totalImpactPoolSlots;
    int totalShockwavePoolSlots;
    int totalHqExplosionPoolSlots;
    int hqExplosionVariantCursor;
    Texture[] assetStoreTextures;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        activeDebris.Clear();
        PeakActiveDebris = 0;
        TotalDebrisSpawned = 0;
        TotalVfxEmitted = 0;
        TotalFuelBlasts = 0;
        TotalDecalsSpawned = 0;
        TotalTracersSpawned = 0;
        TotalMuzzleFlashes = 0;
        TotalShellsEjected = 0;
        TotalFootstepPuffs = 0;
        TotalAssetStoreImpactsSpawned = 0;
        TotalAssetStoreShockwavesSpawned = 0;
        TotalAssetStoreImpactRecycles = 0;
        TotalAssetStoreShockwaveRecycles = 0;
        TotalAssetStoreHqExplosionsSpawned = 0;
        TotalAssetStoreHqExplosionRecycles = 0;
        System.Array.Clear(impactSpawnsByCategory, 0, impactSpawnsByCategory.Length);
        System.Array.Clear(shockwaveSpawnsByKind, 0, shockwaveSpawnsByKind.Length);
    }

    public static void ResetTelemetry()
    {
        PruneDeadDebris();
        PeakActiveDebris = activeDebris.Count;
        TotalDebrisSpawned = 0;
        TotalVfxEmitted = 0;
        TotalFuelBlasts = 0;
        TotalDecalsSpawned = 0;
        TotalTracersSpawned = 0;
        TotalMuzzleFlashes = 0;
        TotalShellsEjected = 0;
        TotalFootstepPuffs = 0;
        TotalAssetStoreImpactsSpawned = 0;
        TotalAssetStoreShockwavesSpawned = 0;
        TotalAssetStoreImpactRecycles = 0;
        TotalAssetStoreShockwaveRecycles = 0;
        TotalAssetStoreHqExplosionsSpawned = 0;
        TotalAssetStoreHqExplosionRecycles = 0;
        System.Array.Clear(impactSpawnsByCategory, 0, impactSpawnsByCategory.Length);
        System.Array.Clear(shockwaveSpawnsByKind, 0, shockwaveSpawnsByKind.Length);
    }

    void Awake()
    {
        if (instance == null)
        {
            instance = this;
            Init();
        }
        else if (instance != this)
        {
            if (instance.vfxLibrary == null && vfxLibrary != null)
            {
                instance.vfxLibrary = vfxLibrary;
                instance.InitAssetStorePools();
            }
            Destroy(gameObject);
        }
    }

    static BallisticVfxPool Ensure()
    {
        if (instance != null)
        {
            if (!instance.initialized || instance.shellPool == null)
            {
                instance.initialized = false;
                instance.Init();
            }
            return instance;
        }
        var existing = Object.FindAnyObjectByType<BallisticVfxPool>();
        if (existing != null)
        {
            instance = existing;
            if (instance.shellPool == null) instance.initialized = false;
            instance.Init();
            return instance;
        }
        var go = new GameObject("BallisticVfxPool");
        instance = go.AddComponent<BallisticVfxPool>();
        instance.Init();
        return instance;
    }

    public static void WarmUp()
    {
        Ensure();
    }

    void Init()
    {
        if (initialized) return;
        initialized = true;
        EnsureSharedAssets();

        // 1. Pooled ParticleSystems
        vfxPool = new ParticleSystem[MaxVfxPoolSize];
        for (int i = 0; i < MaxVfxPoolSize; i++)
        {
            var go = new GameObject("PooledVfx_" + i);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 64;

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;

            var rotLife = ps.rotationOverLifetime;
            rotLife.enabled = true;
            rotLife.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);

            var coll = ps.collision;
            coll.enabled = false;
            coll.type = ParticleSystemCollisionType.World;
            coll.mode = ParticleSystemCollisionMode.Collision3D;
            coll.dampen = 0.25f;
            coll.bounce = 0.52f;
            coll.lifetimeLoss = 0.12f;
            coll.maxCollisionShapes = 16;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = matSmokeAlpha;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            vfxPool[i] = ps;
        }

        // 2. Explosion flash light
        var flashGo = new GameObject("BlastFlashLight");
        flashGo.transform.SetParent(transform, false);
        blastFlashLight = flashGo.AddComponent<Light>();
        blastFlashLight.type = LightType.Point;
        blastFlashLight.color = new Color(1.0f, 0.58f, 0.16f);
        blastFlashLight.range = 16f;
        blastFlashLight.intensity = 0f;
        blastFlashLight.shadows = LightShadows.None;

        // 3. Decal pool (ring buffer)
        decalContainer = new GameObject("DecalPool").transform;
        decalContainer.SetParent(transform, false);
        decalPool = new DecalEntry[MaxDecalCap];
        for (int i = 0; i < MaxDecalCap; i++)
        {
            var go = new GameObject("PooledDecal_" + i);
            go.transform.SetParent(decalContainer, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = quadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matBulletDecal;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            go.SetActive(false);
            decalPool[i] = new DecalEntry { go = go, renderer = mr, mpb = new MaterialPropertyBlock(), expireAt = -1f };
        }

        // 4. High-speed tracer pool
        tracerPool = new TracerEntry[MaxTracerPoolSize];
        for (int i = 0; i < MaxTracerPoolSize; i++)
        {
            var go = new GameObject("PooledTracer_" + i);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = matTracerAdd;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 2;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.55f, 0.15f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.92f, 0.62f), 0.72f),
                    new GradientColorKey(new Color(1.0f, 1.0f, 0.92f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.0f, 0f),
                    new GradientAlphaKey(0.85f, 0.55f),
                    new GradientAlphaKey(1.0f, 1f)
                });
            lr.colorGradient = grad;
            lr.enabled = false;
            tracerPool[i] = new TracerEntry { lr = lr, path = new Vector3[12], cumDist = new float[12] };
        }

        // 5. Spinning brass shell pool (on Ignore Raycast layer so ejected shells never hit camera/aim/bullet casts!)
        int ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
        if (ignoreRaycastLayer < 0) ignoreRaycastLayer = 2;
        shellPool = new ShellEntry[MaxShellPoolSize];
        for (int i = 0; i < MaxShellPoolSize; i++)
        {
            var go = new GameObject("PooledBrassShell_" + i);
            go.layer = ignoreRaycastLayer;
            go.transform.SetParent(transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = cylinderMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matBrassShell;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            var col = go.AddComponent<CapsuleCollider>();
            col.radius = 0.5f;
            col.height = 2.0f;
            col.sharedMaterial = physMatBrass;
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.012f;
            rb.useGravity = true;
            rb.linearDamping = 0.04f;
            rb.angularDamping = 0.12f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            go.SetActive(false);
            shellPool[i] = new ShellEntry { go = go, rb = rb, col = col, active = false };
        }

        // 6. Crossed star + forward-cone HDR muzzle flash rig
        muzzleRig = new GameObject("MuzzleFlashRig");
        muzzleRig.transform.SetParent(transform, false);
        muzzleFlashRoot = muzzleRig.transform;
        AddMuzzlePlane("CoreStar", Vector3.forward * 0.02f, Quaternion.identity, new Vector3(0.24f, 0.24f, 1f));
        AddMuzzlePlane("ForwardConeA", Vector3.forward * 0.14f, Quaternion.Euler(0f, 90f, 0f), new Vector3(0.28f, 0.11f, 1f));
        AddMuzzlePlane("ForwardConeB", Vector3.forward * 0.14f, Quaternion.Euler(90f, 90f, 0f), new Vector3(0.28f, 0.11f, 1f));
        AddMuzzlePlane("SideVentL", new Vector3(-0.06f, 0f, 0.04f), Quaternion.Euler(0f, 15f, 0f), new Vector3(0.16f, 0.07f, 1f));
        AddMuzzlePlane("SideVentR", new Vector3(0.06f, 0f, 0.04f), Quaternion.Euler(0f, -15f, 0f), new Vector3(0.16f, 0.07f, 1f));
        muzzleRig.SetActive(false);

        // 7. Bounded Asset Store VFX prefab pools (Vefects Impacts + Mirza & Vefects Shockwaves)
        InitAssetStorePools();
    }

    void InitAssetStorePools()
    {
        if (vfxLibrary == null)
            vfxLibrary = TestArenaVfxLibrary.LoadDefault();
        if (vfxLibrary == null) return;

        var uniqueTex = new HashSet<Texture>();
        var impactRoot = new GameObject("AssetStoreImpactPools").transform;
        impactRoot.SetParent(transform, false);
        var shockRoot = new GameObject("AssetStoreShockwavePools").transform;
        shockRoot.SetParent(transform, false);

        int[] impactCapacities = { 8, 8, 8, 6, 6, 6, 6 }; // Concrete, Wood, Metal, Glass, Drywall, Sandbag, Combatant = 48
        impactPrefabPools = new PrefabRingPool[impactCapacities.Length];
        totalImpactPoolSlots = 0;
        for (int c = 0; c < impactCapacities.Length; c++)
        {
            var cat = (ImpactVfxCategory)c;
            var prefab = vfxLibrary.GetImpactPrefab(cat);
            if (prefab == null) continue;
            impactPrefabPools[c] = BuildRingPool(prefab, impactCapacities[c], impactRoot, "Impact_" + cat, uniqueTex);
            totalImpactPoolSlots += impactPrefabPools[c].slots.Length;
        }

        int[] shockCapacities = { 4, 4, 6, 4, 6 }; // MirzaPrimary, MirzaSecondary, MirzaHeavyCover, VefectsFuelBlast, VefectsHeavyCover = 24
        shockwavePrefabPools = new PrefabRingPool[shockCapacities.Length];
        totalShockwavePoolSlots = 0;
        for (int k = 0; k < shockCapacities.Length; k++)
        {
            var kind = (ShockwaveVfxKind)k;
            var prefab = vfxLibrary.GetShockwavePrefab(kind);
            if (prefab == null) continue;
            shockwavePrefabPools[k] = BuildRingPool(prefab, shockCapacities[k], shockRoot, "Shockwave_" + kind, uniqueTex);
            totalShockwavePoolSlots += shockwavePrefabPools[k].slots.Length;
        }

        var hqRoot = new GameObject("AssetStoreHqExplosionPools").transform;
        hqRoot.SetParent(transform, false);
        GameObject[] hqPrefabs = { vfxLibrary.hqExplosionPrimaryPrefab, vfxLibrary.hqExplosionSecondaryPrefab };
        hqExplosionPrefabPools = new PrefabRingPool[hqPrefabs.Length];
        totalHqExplosionPoolSlots = 0;
        for (int h = 0; h < hqPrefabs.Length; h++)
        {
            if (hqPrefabs[h] == null) continue;
            hqExplosionPrefabPools[h] = BuildRingPool(hqPrefabs[h], 3, hqRoot, $"HQExplosion_{h + 1:00}", uniqueTex);
            totalHqExplosionPoolSlots += hqExplosionPrefabPools[h].slots.Length;
        }

        assetStoreTextures = new Texture[uniqueTex.Count];
        uniqueTex.CopyTo(assetStoreTextures);
    }

    // Mirza derives refraction in tangent space. Its supplied particle prefabs
    // omit tangents, leaving a flat copy of the background on some renderers.
    // Keep Custom1.xy in TEXCOORD0.zw and Custom1.zw in TEXCOORD1.xy.
    static readonly List<ParticleSystemVertexStream> MirzaStreams = new()
    {
        ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal,
        ParticleSystemVertexStream.Tangent, ParticleSystemVertexStream.Color,
        ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XYZW,
        ParticleSystemVertexStream.StableRandomX
    };

    PrefabRingPool BuildRingPool(GameObject prefab, int count, Transform parent, string prefix, HashSet<Texture> uniqueTex)
    {
        var ring = new PrefabRingPool { slots = new PooledPrefabSlot[count], cursor = 0 };
        for (int i = 0; i < count; i++)
        {
            var go = Instantiate(prefab, parent);
            go.name = $"{prefix}_{i:00}";
            var systems = go.GetComponentsInChildren<ParticleSystem>(true);
            var trails = go.GetComponentsInChildren<TrailRenderer>(true);

            // Disable any embedded demo lights so dynamic blast lighting stays strictly pooled on blastFlashLight
            var embeddedLights = go.GetComponentsInChildren<Light>(true);
            for (int li = 0; li < embeddedLights.Length; li++)
                if (embeddedLights[li] != null) embeddedLights[li].enabled = false;

            float maxDur = 0.45f;
            for (int p = 0; p < systems.Length; p++)
            {
                var ps = systems[p];
                if (ps == null) continue;
                var main = ps.main;
                main.playOnAwake = false;
                main.loop = false;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                if (renderer != null && renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.shader.name == "Mirza Beig/Distortion Shockwave Particle")
                {
                    renderer.SetActiveVertexStreams(MirzaStreams);
                    // Keep refraction on the wavefront instead of blurring the whole disk.
                    var wave = new MaterialPropertyBlock();
                    wave.SetFloat("_OuterRadialDistortionMaskRemapMax", .27f);
                    wave.SetFloat("_InnerRadialDistortionMaskasAlpha", 1f);
                    wave.SetFloat("_InnerRadialDistortionMaskHardness", .85f);
                    wave.SetFloat("_InnerRadialDistortionMaskRadius", .77f);
                    wave.SetFloat("_RadialAlphaMaskFeather", .28f);
                    wave.SetFloat("_RadialAlphaMaskPower", 1f);
                    wave.SetFloat("_DistortionNormalStrength", 1.45f);
                    wave.SetFloat("_Distortion", .038f);
                    renderer.SetPropertyBlock(wave);
                }
                float est = main.duration + Mathf.Max(main.startLifetime.constantMax, main.startLifetime.constant);
                if (est > maxDur) maxDur = est;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            if (i == 0 && uniqueTex != null)
            {
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null) continue;
                    var mats = renderers[r].sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        var mat = mats[m];
                        if (mat == null) continue;
                        var propNames = mat.GetTexturePropertyNames();
                        for (int pn = 0; pn < propNames.Length; pn++)
                        {
                            var t = mat.GetTexture(propNames[pn]);
                            if (t != null) uniqueTex.Add(t);
                        }
                    }
                }
            }

            go.SetActive(false);
            ring.slots[i] = new PooledPrefabSlot
            {
                go = go,
                systems = systems,
                trails = trails,
                baseScale = prefab.transform.localScale,
                maxDuration = Mathf.Clamp(maxDur, 0.35f, 2.6f),
                expireAt = -1f,
                active = false,
                playCount = 0
            };
        }
        return ring;
    }

    static void ResetAndPlaySlot(ref PooledPrefabSlot slot, Vector3 pos, Quaternion rot, float scaleMult)
    {
        if (slot.go == null) return;
        slot.go.transform.SetPositionAndRotation(pos, rot);
        slot.go.transform.localScale = slot.baseScale * Mathf.Max(0.05f, scaleMult);
        slot.go.SetActive(true);

        if (slot.trails != null)
        {
            for (int t = 0; t < slot.trails.Length; t++)
                if (slot.trails[t] != null) slot.trails[t].Clear();
        }
        if (slot.systems != null)
        {
            for (int p = 0; p < slot.systems.Length; p++)
            {
                var ps = slot.systems[p];
                if (ps == null) continue;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Clear(true);
            }
            for (int p = 0; p < slot.systems.Length; p++)
            {
                var ps = slot.systems[p];
                if (ps == null || !ps.gameObject.activeInHierarchy) continue;
                ps.Play(true);
            }
        }

        slot.active = true;
        slot.expireAt = Time.time + slot.maxDuration;
        slot.playCount++;
    }

    static void TickRingPools(PrefabRingPool[] pools, float now)
    {
        if (pools == null) return;
        for (int p = 0; p < pools.Length; p++)
        {
            var ring = pools[p];
            if (ring == null || ring.slots == null) continue;
            for (int i = 0; i < ring.slots.Length; i++)
            {
                if (!ring.slots[i].active || now < ring.slots[i].expireAt) continue;
                var slot = ring.slots[i];
                if (slot.systems != null)
                {
                    for (int s = 0; s < slot.systems.Length; s++)
                        if (slot.systems[s] != null)
                            slot.systems[s].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                if (slot.go != null) slot.go.SetActive(false);
                slot.active = false;
                ring.slots[i] = slot;
            }
        }
    }

    void SpawnAssetStoreImpactInternal(ImpactVfxCategory category, Vector3 pos, Vector3 outDir, float scaleMult)
    {
        if (impactPrefabPools == null) return;
        int idx = (int)category;
        if (idx < 0 || idx >= impactPrefabPools.Length) return;
        var ring = impactPrefabPools[idx];
        if (ring == null || ring.slots == null || ring.slots.Length == 0) return;

        int slotIdx = ring.cursor;
        ring.cursor = (ring.cursor + 1) % ring.slots.Length;
        var slot = ring.slots[slotIdx];
        if (slot.playCount > 0) TotalAssetStoreImpactRecycles++;

        Vector3 dir = outDir.sqrMagnitude > 0.0001f ? outDir.normalized : Vector3.up;
        Vector3 upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.forward : Vector3.up;
        Quaternion rot = Quaternion.LookRotation(dir, upRef);
        ResetAndPlaySlot(ref slot, pos, rot, scaleMult);
        ring.slots[slotIdx] = slot;

        TotalAssetStoreImpactsSpawned++;
        impactSpawnsByCategory[idx]++;
    }

    void SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind kind, Vector3 pos, Quaternion rot, float scaleMult, float opacity = 1f, float simulationSpeed = 1f)
    {
        if (shockwavePrefabPools == null) return;
        int idx = (int)kind;
        if (idx < 0 || idx >= shockwavePrefabPools.Length) return;
        var ring = shockwavePrefabPools[idx];
        if (ring == null || ring.slots == null || ring.slots.Length == 0) return;

        int slotIdx = ring.cursor;
        ring.cursor = (ring.cursor + 1) % ring.slots.Length;
        var slot = ring.slots[slotIdx];
        if (slot.playCount > 0) TotalAssetStoreShockwaveRecycles++;

        // Mirza multiplies the refracted screen sample by vertex RGBA. Reset alpha
        // on every reuse so combat blasts never inherit a traversal override.
        if (kind == ShockwaveVfxKind.MirzaBlastPrimary || kind == ShockwaveVfxKind.MirzaBlastSecondary
            || kind == ShockwaveVfxKind.MirzaHeavyCover)
        {
            foreach (var particle in slot.systems)
            {
                var main = particle.main;
                main.simulationSpeed = simulationSpeed;
                main.startColor = new Color(1f, 1f, 1f, Mathf.Clamp01(opacity));
            }
        }
        ResetAndPlaySlot(ref slot, pos, rot, scaleMult);
        ring.slots[slotIdx] = slot;

        TotalAssetStoreShockwavesSpawned++;
        shockwaveSpawnsByKind[idx]++;
    }

    void SpawnAssetStoreHqExplosionInternal(Vector3 pos, float scaleMult)
    {
        if (hqExplosionPrefabPools == null || hqExplosionPrefabPools.Length == 0) return;
        int variant = hqExplosionVariantCursor % hqExplosionPrefabPools.Length;
        hqExplosionVariantCursor++;
        var ring = hqExplosionPrefabPools[variant] ?? hqExplosionPrefabPools[0];
        if (ring == null || ring.slots == null || ring.slots.Length == 0) return;

        int slotIdx = ring.cursor;
        ring.cursor = (ring.cursor + 1) % ring.slots.Length;
        var slot = ring.slots[slotIdx];
        if (slot.playCount > 0) TotalAssetStoreHqExplosionRecycles++;

        ResetAndPlaySlot(ref slot, pos, Quaternion.identity, scaleMult);
        ring.slots[slotIdx] = slot;
        TotalAssetStoreHqExplosionsSpawned++;
    }

    public static void AuditAssetStoreShaders(out int totalRenderers, out int validShaders, out int errorShaders, out string summary)
    {
        int tot = 0, val = 0, err = 0;
        var issues = new List<string>();
        var pool = Ensure();

        void CheckPools(PrefabRingPool[] pools)
        {
            if (pools == null) return;
            for (int p = 0; p < pools.Length; p++)
            {
                var ring = pools[p];
                if (ring == null || ring.slots == null || ring.slots.Length == 0) continue;
                var go = ring.slots[0].go;
                if (go == null) continue;
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    var rend = renderers[r];
                    if (rend == null || !rend.gameObject.activeSelf) continue;
                    if (rend is ParticleSystemRenderer psr && psr.renderMode == ParticleSystemRenderMode.None) continue;
                    tot++;
                    var mat = rend.sharedMaterial;
                    if (mat == null || mat.shader == null)
                    {
                        err++;
                        issues.Add($"{go.name}/{rend.name}:NULL_MAT_OR_SHADER");
                        continue;
                    }
                    string sn = mat.shader.name;
                    bool ok = mat.shader.isSupported &&
                              !sn.Contains("InternalErrorShader") &&
                              !sn.Contains("Error") &&
                              !sn.Equals("Standard") &&
                              !sn.StartsWith("Legacy Shaders/");
                    if (ok) val++;
                    else
                    {
                        err++;
                        issues.Add($"{go.name}/{rend.name}:{sn}(supported={mat.shader.isSupported})");
                    }
                }
            }
        }

        CheckPools(pool.impactPrefabPools);
        CheckPools(pool.shockwavePrefabPools);
        CheckPools(pool.hqExplosionPrefabPools);
        totalRenderers = tot;
        validShaders = val;
        errorShaders = err;
        summary = issues.Count == 0 ? "all_urp_ok" : string.Join("; ", issues);
    }

    void AddMuzzlePlane(string childName, Vector3 localPos, Quaternion localRot, Vector3 localScale)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(muzzleFlashRoot, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = localScale;
        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = quadMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = matMuzzleAdd;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        float now = Time.time;

        if (blastFlashLight != null && blastFlashIntensity > 0f)
        {
            blastFlashIntensity = Mathf.Lerp(blastFlashIntensity, 0f, 1f - Mathf.Exp(-14f * dt));
            if (blastFlashIntensity < 0.05f) blastFlashIntensity = 0f;
            blastFlashLight.intensity = blastFlashIntensity;
        }

        if (muzzleRig != null && muzzleRig.activeSelf && now >= muzzleHideAt)
            muzzleRig.SetActive(false);

        // Animate pooled tracers
        if (tracerPool != null)
        {
            for (int i = 0; i < tracerPool.Length; i++)
            {
                if (!tracerPool[i].active) continue;
                var tr = tracerPool[i];
                tr.age += dt;
                tr.headDist += tr.speed * dt;
                float tailDist = tr.headDist - tr.tailLen;

                if (tailDist >= tr.totalDist || tr.age >= tr.maxLife)
                {
                    tr.lr.enabled = false;
                    tr.active = false;
                    tracerPool[i] = tr;
                    continue;
                }

                float d0 = Mathf.Clamp(tailDist, 0f, tr.totalDist);
                float d1 = Mathf.Clamp(tr.headDist, 0f, tr.totalDist);
                if (d1 - d0 < 0.05f) d0 = Mathf.Max(0f, d1 - 0.15f);

                Vector3 p0 = SamplePolyline(tr.path, tr.cumDist, tr.pointCount, d0);
                Vector3 p1 = SamplePolyline(tr.path, tr.cumDist, tr.pointCount, d1);
                tr.lr.positionCount = 2;
                tr.lr.SetPosition(0, p0);
                tr.lr.SetPosition(1, p1);
                tracerPool[i] = tr;
            }
        }

        // Expire old shells cleanly back into the pool
        if (shellPool != null)
        {
            for (int i = 0; i < shellPool.Length; i++)
            {
                if (shellPool[i].active && now >= shellPool[i].hideAt)
                {
                    shellPool[i].go.SetActive(false);
                    shellPool[i].active = false;
                }
            }
        }

        // Expire old decals cleanly (fade out over final 3 s and reparent back to the pool container)
        if (decalPool != null)
        {
            for (int i = 0; i < decalPool.Length; i++)
            {
                var d = decalPool[i];
                if (d.go == null || !d.go.activeSelf || d.expireAt <= 0f) continue;
                float rem = d.expireAt - now;
                if (rem <= 0f)
                {
                    d.go.SetActive(false);
                    if (decalContainer != null && d.go.transform.parent != decalContainer)
                        d.go.transform.SetParent(decalContainer, false);
                    d.expireAt = -1f;
                    decalPool[i] = d;
                }
                else if (rem < 3f && d.renderer != null && d.mpb != null)
                {
                    Color c = d.baseColor;
                    c.a *= Mathf.Clamp01(rem / 3f);
                    d.mpb.SetColor("_BaseColor", c);
                    d.mpb.SetColor("_Color", c);
                    d.renderer.SetPropertyBlock(d.mpb);
                }
            }
        }

        // Deactivate finished pooled Asset Store impact, shockwave & HQ explosion instances
        TickRingPools(impactPrefabPools, now);
        TickRingPools(shockwavePrefabPools, now);
        TickRingPools(hqExplosionPrefabPools, now);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    int CountActiveDecals()
    {
        if (decalPool == null) return 0;
        int n = 0;
        for (int i = 0; i < decalPool.Length; i++)
            if (decalPool[i].go != null && decalPool[i].go.activeInHierarchy) n++;
        return n;
    }

    // =========================================================================
    // HARD-CAPPED ACTIVE DEBRIS RING BUFFER (96 CAP PRESERVED)
    // =========================================================================
    static void PruneDeadDebris()
    {
        var node = activeDebris.First;
        while (node != null)
        {
            var next = node.Next;
            if (node.Value == null) activeDebris.Remove(node);
            node = next;
        }
    }

    public static void RegisterDebris(DebrisFragment frag)
    {
        if (frag == null) return;
        PruneDeadDebris();
        while (activeDebris.Count >= MaxActiveDebrisCap)
        {
            var oldest = activeDebris.First.Value;
            activeDebris.RemoveFirst();
            if (oldest != null && oldest != frag)
                Object.Destroy(oldest.gameObject);
        }
        activeDebris.AddLast(frag);
        TotalDebrisSpawned++;
        if (activeDebris.Count > PeakActiveDebris)
            PeakActiveDebris = activeDebris.Count;
    }

    public static void UnregisterDebris(DebrisFragment frag)
    {
        if (frag == null) return;
        activeDebris.Remove(frag);
    }

    // =========================================================================
    // WEAPON FX: LAYERED MUZZLE FLASH, HIGH-SPEED TRACERS, POOLED BRASS SHELLS
    // =========================================================================
    public static void SpawnMuzzleFlash(Vector3 muzzlePos, Vector3 dir, bool isP90)
    {
        var pool = Ensure();
        Vector3 d = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;

        if (pool.muzzleRig != null)
        {
            pool.muzzleFlashRoot.position = muzzlePos;
            pool.muzzleFlashRoot.rotation = Quaternion.LookRotation(d, Vector3.up) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            float sc = isP90 ? Random.Range(0.88f, 1.18f) : Random.Range(1.05f, 1.38f);
            pool.muzzleFlashRoot.localScale = Vector3.one * sc;
            pool.muzzleRig.SetActive(true);
            pool.muzzleHideAt = Time.time + 0.045f;
        }

        // Layer 1: crisp hot flash core puff
        pool.EmitLayer(VfxLayerKind.Flash, muzzlePos + d * 0.05f, d, 3,
            0.3f, 1.1f, 0.07f, 0.14f, 0.035f, 0.065f, 0f, 18f, 0.015f,
            new Color(2.4f, 1.75f, 0.72f, 1f), new Color(1.8f, 0.85f, 0.25f, 0.9f),
            stretched: false, bounce: false, growCurve: false);

        // Layer 2: brief forward muzzle sparks
        pool.EmitLayer(VfxLayerKind.Spark, muzzlePos + d * 0.06f, d, isP90 ? 5 : 8,
            3.5f, 9.5f, 0.014f, 0.028f, 0.06f, 0.14f, 0.35f, 22f, 0.015f,
            new Color(2.6f, 1.9f, 0.75f, 1f), new Color(2.0f, 0.7f, 0.15f, 1f),
            stretched: true, bounce: false, growCurve: false);

        // Layer 3: thin rising gunsmoke wisp
        pool.EmitLayer(VfxLayerKind.Smoke, muzzlePos + d * 0.08f, (d * 0.6f + Vector3.up * 0.8f).normalized, 4,
            0.25f, 0.85f, 0.07f, 0.15f, 0.38f, 0.82f, -0.09f, 34f, 0.025f,
            new Color(0.76f, 0.78f, 0.82f, 0.28f), new Color(0.55f, 0.57f, 0.60f, 0.18f),
            stretched: false, bounce: false, growCurve: true);

        TotalMuzzleFlashes++;
    }

    public static void SpawnTracer(Vector3 muzzlePos, BallisticShotResult shot)
    {
        var pool = Ensure();
        // Each pooled tracer owns its points so pellets can reuse their hit records immediately.
        var tr = pool.tracerPool[pool.tracerCursor];
        int capacity = 2 + 2 * (shot.records?.Count ?? 0);
        if (capacity > tr.path.Length)
        {
            tr.path = new Vector3[capacity];
            tr.cumDist = new float[capacity];
        }
        var pts = tr.path;
        int count = 1;
        pts[0] = muzzlePos;
        if (shot.records != null)
        {
            foreach (var rec in shot.records)
            {
                if (Vector3.Distance(pts[count - 1], rec.entryPoint) > 0.05f)
                    pts[count++] = rec.entryPoint;
                if (rec.penetrated && Vector3.Distance(rec.entryPoint, rec.exitPoint) > 0.02f)
                    pts[count++] = rec.exitPoint;
            }
        }
        if (Vector3.Distance(pts[count - 1], shot.endPoint) > 0.05f)
            pts[count++] = shot.endPoint;
        float total = 0f;
        for (int i = 1; i < count; i++)
        {
            total += Vector3.Distance(pts[i - 1], pts[i]);
            tr.cumDist[i] = total;
        }
        if (total < .25f)
        {
            // An active entry at the wrap point has already had its path overwritten.
            if (tr.active) { tr.active = false; tr.lr.enabled = false; pool.tracerPool[pool.tracerCursor] = tr; }
            return;
        }
        pool.tracerCursor = (pool.tracerCursor + 1) % pool.tracerPool.Length;
        tr.pointCount = count;
        tr.totalDist = total;
        tr.tailLen = Mathf.Clamp(total * 0.42f, 1.4f, 6.2f);
        tr.headDist = Mathf.Min(tr.tailLen * 0.65f, total);
        tr.speed = Mathf.Clamp(total / 0.085f, 85f, 220f);
        tr.age = 0f;
        tr.maxLife = 0.22f;
        tr.active = true;

        bool penetrated = shot.penetrationCount > 0;
        tr.lr.startWidth = penetrated ? 0.012f : 0.010f;
        tr.lr.endWidth = penetrated ? 0.028f : 0.022f;
        tr.lr.positionCount = 2;
        tr.lr.SetPosition(0, pts[0]);
        tr.lr.SetPosition(1, SamplePolyline(tr.path, tr.cumDist, tr.pointCount, tr.headDist));
        tr.lr.enabled = true;

        pool.tracerPool[ (pool.tracerCursor + pool.tracerPool.Length - 1) % pool.tracerPool.Length ] = tr;
        TotalTracersSpawned++;
    }

    public static void SpawnShellCasing(Vector3 pos, Quaternion rot, Vector3 vel, Vector3 angVel, bool isP90, Collider ignoreCollider = null)
    {
        var pool = Ensure();
        int idx = pool.shellCursor;
        pool.shellCursor = (pool.shellCursor + 1) % pool.shellPool.Length;
        var sh = pool.shellPool[idx];
        if (sh.go == null) return;

        sh.go.transform.SetPositionAndRotation(pos, rot);
        sh.go.transform.localScale = isP90 ? new Vector3(0.007f, 0.015f, 0.007f) : new Vector3(0.010f, 0.013f, 0.010f);
        sh.go.SetActive(true);
        if (ignoreCollider != null && sh.col != null)
            Physics.IgnoreCollision(sh.col, ignoreCollider, true);
        sh.rb.linearVelocity = vel;
        sh.rb.angularVelocity = angVel;
        sh.hideAt = Time.time + 5.0f;
        sh.active = true;
        pool.shellPool[idx] = sh;
        TotalShellsEjected++;
    }

    // =========================================================================
    // MOVEMENT & SURFACE-AWARE LOCOMOTION FX (FOOTSTEP PUFFS & LANDING DUST)
    // =========================================================================
    /// Dust and grit thrown off a heel as the Rig skids out of a sprint. Streams backward along the travel direction.
    public static void SpawnSlideDust(Vector3 footPos, Vector3 travelDir, BallisticMaterialType surfaceMat, float speed)
    {
        var pool = Ensure();
        var prof = BallisticProfiles.Get(surfaceMat);
        float k = Mathf.Clamp01(speed / 16f);
        Color dustCol = Color.Lerp(prof.vfxPrimaryColor, new Color(0.68f, 0.66f, 0.62f, 1f), 0.45f);
        dustCol.a = Mathf.Lerp(0.26f, 0.5f, k);
        Color dustColB = new Color(dustCol.r * 0.8f, dustCol.g * 0.8f, dustCol.b * 0.8f, dustCol.a * 0.6f);
        Vector3 back = travelDir.sqrMagnitude > 1e-4f ? (-travelDir.normalized + Vector3.up * 0.35f).normalized : Vector3.up;
        pool.EmitLayer(VfxLayerKind.Smoke, footPos + Vector3.up * 0.05f, back, Mathf.RoundToInt(Mathf.Lerp(4f, 9f, k)),
            Mathf.Lerp(0.6f, 2.4f, k), Mathf.Lerp(1.2f, 4.2f, k), 0.14f, Mathf.Lerp(0.3f, 0.6f, k), 0.4f, 0.95f, -0.04f, 28f, 0.06f,
            dustCol, dustColB, stretched: false, bounce: false, growCurve: true);
        if (surfaceMat == BallisticMaterialType.ThinMetal || surfaceMat == BallisticMaterialType.HeavySteel)
        {
            pool.EmitLayer(VfxLayerKind.Spark, footPos + Vector3.up * 0.03f, back, Mathf.RoundToInt(Mathf.Lerp(3f, 9f, k)),
                Mathf.Lerp(1.5f, 5f, k), Mathf.Lerp(3f, 9f, k), 0.012f, 0.026f, 0.1f, 0.3f, 0.9f, 32f, 0.04f,
                new Color(1.8f, 1.35f, 0.5f, 1f), new Color(1.4f, 0.7f, 0.2f, 0.8f),
                stretched: true, bounce: true, growCurve: false);
        }
    }

    public static void SpawnFootstepPuff(Vector3 footPos, BallisticMaterialType surfaceMat, bool running)
    {
        var pool = Ensure();
        var prof = BallisticProfiles.Get(surfaceMat);
        int count = running ? 6 : 3;
        float speed = running ? 1.15f : 0.55f;
        float size = running ? 0.18f : 0.11f;
        Color dustCol = Color.Lerp(prof.vfxPrimaryColor, new Color(0.68f, 0.66f, 0.62f, 1f), 0.45f);
        dustCol.a = running ? 0.34f : 0.22f;
        Color dustColB = new Color(dustCol.r * 0.85f, dustCol.g * 0.85f, dustCol.b * 0.85f, dustCol.a * 0.7f);

        pool.EmitLayer(VfxLayerKind.Smoke, footPos + Vector3.up * 0.04f, Vector3.up, count,
            speed * 0.35f, speed, size * 0.65f, size * 1.35f, 0.32f, 0.68f, -0.05f, 65f, 0.08f,
            dustCol, dustColB, stretched: false, bounce: false, growCurve: true);

        if (running && (surfaceMat == BallisticMaterialType.ThinMetal || surfaceMat == BallisticMaterialType.HeavySteel))
        {
            pool.EmitLayer(VfxLayerKind.Spark, footPos + Vector3.up * 0.03f, Vector3.up, 3,
                0.8f, 2.2f, 0.012f, 0.022f, 0.08f, 0.18f, 0.8f, 65f, 0.05f,
                new Color(1.8f, 1.35f, 0.5f, 1f), new Color(1.4f, 0.7f, 0.2f, 0.8f),
                stretched: true, bounce: true, growCurve: false);
        }

        TotalFootstepPuffs++;
    }

    public static void SpawnLandingDust(Vector3 footPos, BallisticMaterialType surfaceMat, float impactStrength = 1f)
    {
        var pool = Ensure();
        var prof = BallisticProfiles.Get(surfaceMat);
        float s = Mathf.Clamp(impactStrength, 0.5f, 1.8f);
        Color dustA = Color.Lerp(prof.vfxPrimaryColor, new Color(0.72f, 0.70f, 0.66f, 1f), 0.4f);
        dustA.a = 0.42f;
        Color dustB = new Color(dustA.r * 0.78f, dustA.g * 0.78f, dustA.b * 0.78f, 0.28f);

        // Radial ground dust ring burst
        pool.EmitLayer(VfxLayerKind.Smoke, footPos + Vector3.up * 0.06f, Vector3.up, Mathf.RoundToInt(12 * s),
            0.7f * s, 2.1f * s, 0.16f, 0.36f, 0.45f, 0.95f, -0.04f, 82f, 0.16f,
            dustA, dustB, stretched: false, bounce: false, growCurve: true);

        // Small kicked-up grit flecks
        pool.EmitLayer(VfxLayerKind.Grit, footPos + Vector3.up * 0.05f, Vector3.up, Mathf.RoundToInt(10 * s),
            1.0f * s, 2.8f * s, 0.02f, 0.045f, 0.22f, 0.48f, 1.0f, 75f, 0.15f,
            prof.vfxSecondaryColor, prof.vfxPrimaryColor, stretched: false, bounce: true, growCurve: false);

        TotalFootstepPuffs++;
    }

    // =========================================================================
    // POOLED BULLET-HOLE & BLAST-SCORCH DECALS (64 RING BUFFER)
    // =========================================================================
    static bool IsCharacterOrTransient(Transform t)
    {
        if (t == null) return false;
        return t.GetComponentInParent<Combatant>() != null
            || t.GetComponentInParent<CharacterController>() != null
            || t.GetComponentInParent<PlayerCombatProjectile>() != null
            || t.GetComponentInParent<VehicleBody>() != null
            || t.GetComponentInParent<HelicopterAgent>() != null
            || t.GetComponentInParent<Rigidbody>() != null;
    }

    static bool CanSafelyParentDecal(Transform t)
    {
        if (t == null || t.gameObject.isStatic) return false;
        if (IsCharacterOrTransient(t)) return false;
        if (t.GetComponentInParent<DestructiblePart>() == null) return false;
        Vector3 s = t.lossyScale;
        float ax = Mathf.Abs(s.x), ay = Mathf.Abs(s.y), az = Mathf.Abs(s.z);
        float minS = Mathf.Min(ax, Mathf.Min(ay, az));
        float maxS = Mathf.Max(ax, Mathf.Max(ay, az));
        return minS > 0.05f && maxS / minS < 1.05f;
    }

    public static void SpawnBulletDecal(Vector3 point, Vector3 normal, BallisticMaterialType mat, Transform hitTransform = null)
    {
        if (mat == BallisticMaterialType.Glass || mat == BallisticMaterialType.Sandbag) return;
        if (hitTransform != null && (hitTransform.GetComponentInParent<Combatant>() != null || hitTransform.GetComponentInParent<CharacterController>() != null))
            return;
        var pool = Ensure();
        Vector3 n = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.up;

        float sz = 0.13f;
        Color tint = new Color(0.14f, 0.14f, 0.15f, 0.92f);
        switch (mat)
        {
            case BallisticMaterialType.Wood:
                sz = Random.Range(0.11f, 0.16f);
                tint = new Color(0.18f, 0.11f, 0.06f, 0.90f);
                break;
            case BallisticMaterialType.Drywall:
                sz = Random.Range(0.13f, 0.19f);
                tint = new Color(0.28f, 0.27f, 0.26f, 0.85f);
                break;
            case BallisticMaterialType.ThinMetal:
            case BallisticMaterialType.HeavySteel:
            case BallisticMaterialType.FuelDrum:
                sz = Random.Range(0.10f, 0.15f);
                tint = new Color(0.08f, 0.08f, 0.10f, 0.95f);
                break;
            default: // Concrete / Masonry / Asphalt
                sz = Random.Range(0.14f, 0.21f);
                tint = new Color(0.16f, 0.16f, 0.17f, 0.90f);
                break;
        }

        pool.PlaceDecal(point + n * 0.008f, n, sz, matBulletDecal, tint, hitTransform, 25f);
    }

    public static void SpawnScorchDecal(Vector3 center, float radius = 2.4f)
    {
        var pool = Ensure();
        Vector3 pos = new Vector3(center.x, 0.018f, center.z);
        Vector3 normal = Vector3.up;
        bool foundFloor = false;

        int hitCount = Physics.RaycastNonAlloc(center + Vector3.up * 0.6f, Vector3.down, scorchHitBuf, 4.0f, ~0, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            var h = scorchHitBuf[i];
            if (h.collider == null || h.distance >= bestDist) continue;
            if (h.normal.y < 0.75f) continue; // horizontal ground/sidewalk surfaces only
            if (IsCharacterOrTransient(h.collider.transform)) continue;
            if (h.collider.GetComponentInParent<DestructiblePart>() != null) continue;
            bestDist = h.distance;
            pos = h.point + h.normal * 0.015f;
            normal = h.normal;
            foundFloor = true;
        }

        if (!foundFloor && center.y > 3.5f) return;
        // Always keep floor scorch decals in world space (decalContainer, uniform 1x1x1 scale)
        // so non-uniformly scaled streamed slabs/roads can never shear them into diagonal streaks.
        pool.PlaceDecal(pos, normal, radius * 2.0f, matScorchDecal, new Color(0.06f, 0.055f, 0.05f, 0.92f), null, 14f);
    }

    void PlaceDecal(Vector3 pos, Vector3 normal, float size, Material mat, Color color, Transform hitParent, float lifetime = 25f)
    {
        if (decalPool == null || decalPool.Length == 0) return;
        int idx = decalCursor;
        decalCursor = (decalCursor + 1) % decalPool.Length;
        var entry = decalPool[idx];

        // If the previous parent destructible was destroyed, recreate this slot cleanly
        if (entry.go == null)
        {
            var go = new GameObject("PooledDecal_" + idx);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = quadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            entry = new DecalEntry { go = go, renderer = mr, mpb = new MaterialPropertyBlock() };
        }

        Transform targetParent = CanSafelyParentDecal(hitParent) ? hitParent : decalContainer;
        entry.go.transform.SetParent(targetParent, false);
        // Quad faces -Z in Unity primitive convention, so LookRotation(-normal) points its front face outward along +normal
        Quaternion rot = Quaternion.LookRotation(-normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up)
                         * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        entry.go.transform.SetPositionAndRotation(pos, rot);
        if (targetParent == decalContainer)
        {
            entry.go.transform.localScale = new Vector3(size, size, 1f);
        }
        else
        {
            Vector3 ps = targetParent.lossyScale;
            float inv = 1f / Mathf.Max(0.01f, Mathf.Abs(ps.x));
            entry.go.transform.localScale = new Vector3(size * inv, size * inv, 1f);
        }

        entry.renderer.sharedMaterial = mat;
        entry.baseColor = color;
        entry.mpb.SetColor("_BaseColor", color);
        entry.mpb.SetColor("_Color", color);
        entry.renderer.SetPropertyBlock(entry.mpb);
        entry.go.SetActive(true);
        entry.expireAt = Time.time + lifetime;
        decalPool[idx] = entry;
        TotalDecalsSpawned++;
    }

    // =========================================================================
    // WORLD-CLASS MULTI-LAYERED MATERIAL IMPACT & DESTRUCTION VFX
    // =========================================================================
    static ImpactVfxCategory ImpactCategory(BallisticMaterialType mat)
    {
        switch (mat)
        {
            case BallisticMaterialType.ThinMetal:
            case BallisticMaterialType.HeavySteel:
            case BallisticMaterialType.FuelDrum: return ImpactVfxCategory.Metal;
            case BallisticMaterialType.Glass: return ImpactVfxCategory.Glass;
            case BallisticMaterialType.Wood: return ImpactVfxCategory.Wood;
            case BallisticMaterialType.Drywall: return ImpactVfxCategory.Drywall;
            case BallisticMaterialType.Sandbag: return ImpactVfxCategory.Sandbag;
            default: return ImpactVfxCategory.Concrete;
        }
    }

    // Landing impacts share the Vefects surface presets without leaving bullet decals.
    public static void SpawnLandingImpact(Vector3 point, Vector3 normal, BallisticMaterialType material, float speed)
    {
        float scale = Mathf.Lerp(0.65f, 2.4f, Mathf.InverseLerp(4f, 40f, speed));
        Ensure().SpawnAssetStoreImpactInternal(ImpactCategory(material), point + normal * 0.05f, normal, scale);
    }

    public static void SpawnImpact(Vector3 point, Vector3 outDirection, BallisticMaterialType mat, bool isExit = false)
    {
        SpawnImpact(point, outDirection, mat, isExit, null);
    }

    public static void SpawnImpact(Vector3 point, Vector3 outDirection, BallisticMaterialType mat, bool isExit, Transform hitTransform)
    {
        var pool = Ensure();
        var prof = BallisticProfiles.Get(mat);
        Vector3 dir = outDirection.sqrMagnitude > 0.0001f ? outDirection.normalized : Vector3.up;

        // Place pooled surface decal on solid hits
        SpawnBulletDecal(point, dir, mat, hitTransform);

        // Trigger pooled Asset Store Impact VFX (Vefects URP) aligned cleanly to surface normal / exit vector
        float impactScale = isExit ? 0.80f : 1.0f;
        ImpactVfxCategory impactCat = ImpactCategory(mat);
        pool.SpawnAssetStoreImpactInternal(impactCat, point + dir * 0.025f, dir, impactScale);

        switch (mat)
        {
            case BallisticMaterialType.ThinMetal:
            case BallisticMaterialType.HeavySteel:
            case BallisticMaterialType.FuelDrum:
                // Layer 1: Blinding hot impact flash core (HDR for Bloom!)
                pool.EmitLayer(VfxLayerKind.Flash, point + dir * 0.02f, dir, 3,
                    0.2f, 0.8f, 0.07f, 0.15f, 0.04f, 0.09f, 0f, 25f, 0.015f,
                    new Color(2.8f, 2.0f, 0.85f, 1f), new Color(2.2f, 0.9f, 0.2f, 0.95f),
                    stretched: false, bounce: false, growCurve: false);
                // Layer 2: Stretched-billboard hot bouncing spark shower
                pool.EmitLayer(VfxLayerKind.Spark, point + dir * 0.02f, dir, isExit ? 14 : 20,
                    3.2f, 9.2f, 0.018f, 0.042f, 0.18f, 0.48f, 0.95f, isExit ? 26f : 42f, 0.02f,
                    new Color(2.6f, 1.95f, 0.72f, 1f), new Color(2.2f, 0.72f, 0.14f, 1f),
                    stretched: true, bounce: true, growCurve: false);
                // Layer 3: Wisp of hot scorch smoke
                pool.EmitLayer(VfxLayerKind.Smoke, point + dir * 0.03f, dir, 4,
                    0.3f, 1.1f, 0.09f, 0.20f, 0.35f, 0.75f, -0.08f, 38f, 0.03f,
                    new Color(0.28f, 0.27f, 0.26f, 0.48f), new Color(0.45f, 0.42f, 0.40f, 0.30f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Glass:
                // Layer 1: Sparkling specular crystal glint stars
                pool.EmitLayer(VfxLayerKind.Flash, point, dir, isExit ? 10 : 14,
                    1.8f, 5.4f, 0.025f, 0.065f, 0.14f, 0.38f, 0.75f, isExit ? 24f : 38f, 0.03f,
                    new Color(1.8f, 2.1f, 2.4f, 1f), new Color(0.8f, 1.3f, 1.6f, 0.9f),
                    stretched: false, bounce: true, growCurve: false);
                // Layer 2: Fast fine crystal shard spray
                pool.EmitLayer(VfxLayerKind.Grit, point, dir, isExit ? 12 : 16,
                    2.6f, 6.4f, 0.018f, 0.048f, 0.22f, 0.55f, 0.95f, isExit ? 22f : 35f, 0.03f,
                    new Color(0.86f, 0.96f, 1.0f, 0.9f), new Color(0.62f, 0.85f, 0.95f, 0.75f),
                    stretched: false, bounce: true, growCurve: false);
                // Layer 3: Fine translucent glass mist
                pool.EmitLayer(VfxLayerKind.Smoke, point, dir, 5,
                    0.4f, 1.4f, 0.10f, 0.24f, 0.35f, 0.75f, 0.04f, 45f, 0.04f,
                    new Color(0.88f, 0.96f, 1.0f, 0.32f), new Color(0.75f, 0.88f, 0.95f, 0.18f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Wood:
                // Layer 1: Directional angular wood chips & splinters
                pool.EmitLayer(VfxLayerKind.Grit, point + dir * 0.02f, dir, isExit ? 14 : 16,
                    2.0f, 5.8f, 0.025f, 0.068f, 0.24f, 0.58f, 0.90f, isExit ? 24f : 36f, 0.03f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: true, bounce: true, growCurve: false);
                // Layer 2: Warm hanging sawdust puff (entry AND exit!)
                pool.EmitLayer(VfxLayerKind.Smoke, point + dir * 0.03f, dir, isExit ? 7 : 9,
                    0.4f, 1.6f, 0.12f, 0.28f, 0.42f, 0.95f, -0.02f, isExit ? 34f : 50f, 0.05f,
                    new Color(0.78f, 0.64f, 0.44f, 0.55f), new Color(0.62f, 0.48f, 0.30f, 0.38f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Drywall:
                // Layer 1: Crisp billowing white chalk/plaster puff cloud
                pool.EmitLayer(VfxLayerKind.Smoke, point + dir * 0.03f, dir, isExit ? 11 : 14,
                    0.5f, 2.2f, 0.14f, 0.34f, 0.55f, 1.25f, 0.02f, isExit ? 32f : 52f, 0.05f,
                    new Color(0.95f, 0.94f, 0.91f, 0.68f), new Color(0.84f, 0.83f, 0.80f, 0.48f),
                    stretched: false, bounce: false, growCurve: true);
                // Layer 2: Falling white gypsum crumbs
                pool.EmitLayer(VfxLayerKind.Grit, point, dir, isExit ? 10 : 14,
                    1.4f, 4.2f, 0.022f, 0.055f, 0.28f, 0.65f, 0.95f, 38f, 0.04f,
                    new Color(0.92f, 0.91f, 0.88f, 0.92f), new Color(0.78f, 0.77f, 0.74f, 0.85f),
                    stretched: false, bounce: true, growCurve: false);
                break;

            case BallisticMaterialType.Sandbag:
                // Layer 1: Heavy directional sand-spray fountain
                pool.EmitLayer(VfxLayerKind.Grit, point + dir * 0.02f, (dir + Vector3.up * 0.35f).normalized, 18,
                    1.2f, 3.6f, 0.025f, 0.065f, 0.35f, 0.82f, 0.78f, 44f, 0.05f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: false, bounce: false, growCurve: false);
                // Layer 2: Lingering warm tan sand dust drift
                pool.EmitLayer(VfxLayerKind.Smoke, point + dir * 0.03f, dir, 10,
                    0.35f, 1.4f, 0.16f, 0.38f, 0.65f, 1.45f, 0.06f, 56f, 0.06f,
                    new Color(0.76f, 0.68f, 0.50f, 0.56f), new Color(0.60f, 0.53f, 0.38f, 0.36f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            default: // Concrete / ReinforcedConcrete / Masonry / Asphalt
                // Layer 1: Brief incandescent stone impact flash
                pool.EmitLayer(VfxLayerKind.Flash, point + dir * 0.02f, dir, 2,
                    0.15f, 0.6f, 0.06f, 0.12f, 0.035f, 0.075f, 0f, 20f, 0.015f,
                    new Color(2.2f, 1.8f, 1.15f, 0.95f), new Color(1.6f, 1.1f, 0.55f, 0.8f),
                    stretched: false, bounce: false, growCurve: false);
                // Layer 2: Fast angular concrete grit & chip spray
                pool.EmitLayer(VfxLayerKind.Grit, point + dir * 0.02f, dir, 16,
                    2.2f, 6.2f, 0.020f, 0.055f, 0.24f, 0.62f, 1.05f, 38f, 0.035f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: false, bounce: true, growCurve: false);
                // Layer 3: Lingering rising concrete dust plume
                pool.EmitLayer(VfxLayerKind.Smoke, point + dir * 0.04f, (dir + Vector3.up * 0.25f).normalized, 9,
                    0.45f, 1.7f, 0.14f, 0.34f, 0.55f, 1.25f, -0.06f, 52f, 0.05f,
                    new Color(prof.vfxPrimaryColor.r, prof.vfxPrimaryColor.g, prof.vfxPrimaryColor.b, 0.56f),
                    new Color(prof.vfxSecondaryColor.r, prof.vfxSecondaryColor.g, prof.vfxSecondaryColor.b, 0.36f),
                    stretched: false, bounce: false, growCurve: true);
                break;
        }
    }

    /// Pooled Asset Store combatant / tactical armor & flesh hit impact VFX.
    public static void SpawnCombatantImpact(Vector3 point, Vector3 normal, bool isHeadshot = false, bool heavy = false)
    {
        var pool = Ensure();
        Vector3 dir = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.up;
        float scale = (isHeadshot ? 1.25f : 0.95f) * (heavy ? 1.65f : 1f);
        pool.SpawnAssetStoreImpactInternal(ImpactVfxCategory.Combatant, point + dir * 0.02f, dir, scale);

        // Complement with fine directional crimson/armor impact mist
        pool.EmitLayer(VfxLayerKind.Grit, point + dir * 0.02f, dir, isHeadshot ? 14 : 9,
            1.6f, 4.8f, 0.018f, 0.044f, 0.16f, 0.38f, 0.85f, 34f, 0.025f,
            new Color(0.68f, 0.08f, 0.06f, 0.92f), new Color(0.35f, 0.04f, 0.04f, 0.80f),
            stretched: true, bounce: false, growCurve: false);
    }

    /// Fire one pooled Asset Store shockwave (Mirza distortion / Vefects ring) from the TestArenaVfxLibrary.
    /// Used by RigTraversalVfx for super-jump launch, heavy landing and air dash.
    public static bool SpawnShockwave(ShockwaveVfxKind kind, Vector3 position, Quaternion rotation, float scale, float opacity = 1f, float simulationSpeed = 1f)
    {
        var pool = Ensure();
        if (pool == null) return false;
        int before = TotalAssetStoreShockwavesSpawned;
        pool.SpawnAssetStoreShockwaveInternal(kind, position, rotation, scale, opacity, simulationSpeed);
        return TotalAssetStoreShockwavesSpawned > before;
    }

    /// Pooled Asset Store shockwave impulse for stacked cover / structural collapses.
    public static void SpawnCollapseShockwave(Vector3 center, float radius = 1.6f)
    {
        var pool = Ensure();
        float r = Mathf.Clamp(radius, 0.8f, 3.2f);
        Vector3 floorPos = new Vector3(center.x, Mathf.Max(0.05f, center.y - 0.35f), center.z);
        pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center + Vector3.up * 0.25f, Quaternion.identity, r * 1.45f);
        pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.VefectsHeavyCover, floorPos, Quaternion.identity, Mathf.Clamp(r * 0.42f, 0.45f, 1.15f));
    }

    public static void SpawnDestructionBurst(Vector3 center, Vector3 hitDir, BallisticMaterialType mat, float radius = 0.5f)
    {
        var pool = Ensure();
        var prof = BallisticProfiles.Get(mat);
        Vector3 dir = hitDir.sqrMagnitude > 0.0001f ? hitDir.normalized : Vector3.up;
        float r = Mathf.Clamp(radius, 0.2f, 1.2f);

        switch (mat)
        {
            case BallisticMaterialType.FuelDrum:
                TotalFuelBlasts++;
                // Stage 1: Blinding incandescent core flash (HDR for cinematic Bloom!)
                pool.EmitLayer(VfxLayerKind.Flash, center + Vector3.up * 0.25f, Vector3.up, 6,
                    0.4f, 1.8f, 0.95f, 1.85f, 0.12f, 0.24f, 0f, 180f, r * 0.25f,
                    new Color(3.6f, 2.8f, 1.4f, 1f), new Color(3.0f, 1.4f, 0.35f, 0.95f),
                    stretched: false, bounce: false, growCurve: true);

                // Stage 2: High-intensity dynamic orange-gold Point Light pulse
                if (pool.blastFlashLight != null)
                {
                    pool.blastFlashLight.transform.position = center + Vector3.up * 0.55f;
                    pool.blastFlashIntensity = 30f;
                    pool.blastFlashLight.intensity = 30f;
                }

                // Stage 3: Asset Store Shockwave VFX (Mirza Distortion Shockwaves + Vefects 3D Floor Blast Ring)
                // layered with crisp HDR pressure rings for multi-stage tactical overpressure refraction!
                Vector3 blastGround = new Vector3(center.x, Mathf.Max(0.06f, center.y - 0.42f), center.z);
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaBlastPrimary, center + Vector3.up * 0.55f, Quaternion.identity, 6.4f);
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaBlastSecondary, center + Vector3.up * 0.38f, Quaternion.identity, 4.9f);
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.VefectsFuelBlast, blastGround, Quaternion.identity, 1.0f);

                pool.EmitShockwaveRing(new Vector3(center.x, Mathf.Max(0.08f, center.y - 0.35f), center.z),
                    horizontal: true, startSize: 0.9f, endScale: 6.2f, life: 0.38f,
                    new Color(2.2f, 1.35f, 0.55f, 0.92f));
                pool.EmitShockwaveRing(center + Vector3.up * 0.35f,
                    horizontal: false, startSize: 0.7f, endScale: 4.8f, life: 0.32f,
                    new Color(1.9f, 1.15f, 0.45f, 0.75f));

                // Stage 4: Photorealistic HQ Explosions Pack 8x8 flipbook fireball (URP soft-particle shader)
                // layered with restrained warm core embers so the HQ flipbook fireball & smoke plume read crisply!
                pool.SpawnAssetStoreHqExplosionInternal(center + Vector3.up * 1.45f, 1.0f);
                pool.EmitLayer(VfxLayerKind.Flame, center + Vector3.up * 0.20f, Vector3.up, 10,
                    1.2f, 3.6f, 0.30f, 0.72f, 0.22f, 0.48f, -0.30f, 180f, r * 0.40f,
                    new Color(2.4f, 1.45f, 0.28f, 0.78f), new Color(1.9f, 0.40f, 0.06f, 0.72f),
                    stretched: false, bounce: false, growCurve: true);

                // Stage 5: Billowing dark rolling smoke column rising slowly
                pool.EmitLayer(VfxLayerKind.Smoke, center + Vector3.up * 0.35f, Vector3.up, 20,
                    0.8f, 2.8f, 0.48f, 1.20f, 1.45f, 3.10f, -0.26f, 80f, r * 0.70f,
                    new Color(0.14f, 0.13f, 0.12f, 0.78f), new Color(0.28f, 0.25f, 0.23f, 0.58f),
                    stretched: false, bounce: false, growCurve: true);

                // Stage 6: Bouncing high-velocity spark shower + lingering rising embers
                pool.EmitLayer(VfxLayerKind.Spark, center + Vector3.up * 0.25f, Vector3.up, 42,
                    5.5f, 13.5f, 0.024f, 0.062f, 0.42f, 1.05f, 1.05f, 180f, r * 0.35f,
                    new Color(3.0f, 2.2f, 0.75f, 1f), new Color(2.5f, 0.80f, 0.15f, 1f),
                    stretched: true, bounce: true, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Spark, center + Vector3.up * 0.2f, Vector3.up, 22,
                    0.8f, 2.6f, 0.025f, 0.055f, 1.1f, 2.4f, -0.18f, 75f, r * 0.8f,
                    new Color(2.6f, 1.25f, 0.25f, 1f), new Color(2.0f, 0.45f, 0.08f, 0.9f),
                    stretched: false, bounce: false, growCurve: false);

                // Stage 7: Floor blast scorch decal + shockwave camera shake / vignette / chromatic pulse
                SpawnScorchDecal(center, 2.35f);
                TacticalCharacterFx.NotifyExplosion(center, 18f, 1.0f);
                break;

            case BallisticMaterialType.ThinMetal:
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center, Quaternion.identity, Mathf.Lerp(1.6f, 2.4f, r));
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.VefectsHeavyCover, new Vector3(center.x, Mathf.Max(0.05f, center.y - 0.35f), center.z), Quaternion.identity, 0.55f);
                pool.EmitLayer(VfxLayerKind.Flash, center, dir, 4,
                    0.3f, 1.2f, 0.14f, 0.26f, 0.06f, 0.12f, 0f, 120f, r * 0.3f,
                    new Color(2.6f, 1.85f, 0.7f, 1f), new Color(2.0f, 0.8f, 0.2f, 0.9f),
                    stretched: false, bounce: false, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Spark, center, dir, 30,
                    3.6f, 9.4f, 0.022f, 0.055f, 0.25f, 0.65f, 0.95f, 80f, r * 0.4f,
                    new Color(2.5f, 1.9f, 0.65f, 1f), new Color(2.2f, 0.72f, 0.14f, 1f),
                    stretched: true, bounce: true, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Smoke, center, Vector3.up, 12,
                    0.6f, 2.0f, 0.18f, 0.42f, 0.55f, 1.15f, -0.10f, 120f, r * 0.4f,
                    new Color(0.32f, 0.33f, 0.36f, 0.58f), new Color(0.20f, 0.21f, 0.24f, 0.42f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Wood:
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center, Quaternion.identity, Mathf.Lerp(1.4f, 2.1f, r));
                pool.EmitLayer(VfxLayerKind.Grit, center, dir, 24,
                    2.2f, 6.2f, 0.035f, 0.095f, 0.32f, 0.75f, 0.88f, 70f, r * 0.45f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: true, bounce: true, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Smoke, center, Vector3.up, 16,
                    0.6f, 2.1f, 0.20f, 0.48f, 0.65f, 1.35f, -0.04f, 120f, r * 0.5f,
                    new Color(0.78f, 0.66f, 0.46f, 0.58f), new Color(0.62f, 0.50f, 0.34f, 0.40f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Sandbag:
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center, Quaternion.identity, Mathf.Lerp(1.5f, 2.3f, r));
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.VefectsHeavyCover, new Vector3(center.x, Mathf.Max(0.05f, center.y - 0.30f), center.z), Quaternion.identity, 0.58f);
                pool.EmitLayer(VfxLayerKind.Grit, center, Vector3.up, 28,
                    1.0f, 3.2f, 0.03f, 0.08f, 0.40f, 0.90f, 0.80f, 110f, r * 0.55f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: false, bounce: false, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Smoke, center, Vector3.up, 24,
                    0.7f, 2.4f, 0.28f, 0.72f, 0.90f, 1.95f, 0.14f, 110f, r * 0.6f,
                    new Color(0.76f, 0.68f, 0.50f, 0.68f), new Color(0.58f, 0.51f, 0.38f, 0.46f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            case BallisticMaterialType.Drywall:
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center, Quaternion.identity, Mathf.Lerp(1.3f, 1.9f, r));
                pool.EmitLayer(VfxLayerKind.Smoke, center, dir, 26,
                    0.9f, 3.2f, 0.24f, 0.66f, 0.85f, 1.85f, 0.03f, 95f, r * 0.55f,
                    new Color(0.95f, 0.94f, 0.91f, 0.74f), new Color(0.82f, 0.81f, 0.78f, 0.52f),
                    stretched: false, bounce: false, growCurve: true);
                pool.EmitLayer(VfxLayerKind.Grit, center, dir, 20,
                    1.6f, 4.6f, 0.03f, 0.075f, 0.30f, 0.72f, 0.95f, 80f, r * 0.45f,
                    prof.vfxPrimaryColor, prof.vfxSecondaryColor, stretched: false, bounce: true, growCurve: false);
                break;

            case BallisticMaterialType.Glass:
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center, Quaternion.identity, Mathf.Lerp(1.2f, 1.8f, r));
                pool.EmitLayer(VfxLayerKind.Flash, center, dir, 22,
                    2.4f, 6.8f, 0.035f, 0.085f, 0.20f, 0.52f, 0.82f, 75f, r * 0.45f,
                    new Color(1.9f, 2.2f, 2.5f, 1f), new Color(0.9f, 1.4f, 1.7f, 0.9f),
                    stretched: false, bounce: true, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Grit, center, dir, 28,
                    2.8f, 7.6f, 0.025f, 0.068f, 0.28f, 0.68f, 0.95f, 70f, r * 0.45f,
                    new Color(0.86f, 0.96f, 1.0f, 0.92f), new Color(0.64f, 0.85f, 0.95f, 0.80f),
                    stretched: false, bounce: true, growCurve: false);
                pool.EmitLayer(VfxLayerKind.Smoke, center, dir, 10,
                    0.5f, 1.8f, 0.16f, 0.38f, 0.45f, 0.95f, 0.04f, 85f, r * 0.4f,
                    new Color(0.88f, 0.96f, 1.0f, 0.32f), new Color(0.74f, 0.88f, 0.95f, 0.18f),
                    stretched: false, bounce: false, growCurve: true);
                break;

            default: // Concrete / Masonry heavy cover destruction
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.MirzaHeavyCover, center + Vector3.up * 0.15f, Quaternion.identity, Mathf.Lerp(2.2f, 3.2f, r));
                pool.SpawnAssetStoreShockwaveInternal(ShockwaveVfxKind.VefectsHeavyCover, new Vector3(center.x, Mathf.Max(0.05f, center.y - 0.35f), center.z), Quaternion.identity, Mathf.Lerp(0.68f, 0.95f, r));
                pool.EmitLayer(VfxLayerKind.Smoke, center, Vector3.up, 24,
                    0.8f, 2.8f, 0.28f, 0.74f, 0.90f, 1.90f, -0.06f, 120f, r * 0.6f,
                    new Color(prof.vfxPrimaryColor.r, prof.vfxPrimaryColor.g, prof.vfxPrimaryColor.b, 0.68f),
                    new Color(prof.vfxSecondaryColor.r, prof.vfxSecondaryColor.g, prof.vfxSecondaryColor.b, 0.46f),
                    stretched: false, bounce: false, growCurve: true);
                pool.EmitLayer(VfxLayerKind.Grit, center, dir, 22,
                    2.0f, 5.4f, 0.032f, 0.088f, 0.30f, 0.72f, 1.05f, 80f, r * 0.45f,
                    prof.vfxSecondaryColor, prof.vfxPrimaryColor, stretched: false, bounce: true, growCurve: false);
                break;
        }
    }

    // Only physical dust at the feet. The Mirza particle refracts the scene on its own.
    public static void TraversalDust(Vector3 position, float scale)
    {
        Ensure().EmitLayer(VfxLayerKind.Grit, position + Vector3.up * 0.09f, Vector3.up, 20,
            2f, 6f, 0.18f, 0.44f, 0.22f, 0.45f, 0.7f, 87f, scale * 0.36f,
            new Color(0.67f, 0.61f, 0.54f, 0.6f), new Color(0.3f, 0.32f, 0.36f, 0.35f),
            stretched: false, bounce: false, growCurve: true);
    }

    void EmitShockwaveRing(Vector3 pos, bool horizontal, float startSize, float endScale, float life, Color color)
    {
        if (vfxPool == null || vfxPool.Length == 0) return;
        var ps = vfxPool[vfxCursor];
        vfxCursor = (vfxCursor + 1) % vfxPool.Length;
        if (ps == null) return;

        ps.transform.position = pos;
        ps.transform.rotation = horizontal ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;

        var main = ps.main;
        main.startSpeed = 0f;
        main.startSize = startSize;
        main.startLifetime = life;
        main.gravityModifier = 0f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.01f;

        var coll = ps.collision;
        coll.enabled = false;

        var sizeLife = ps.sizeOverLifetime;
        sizeLife.enabled = true;
        sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.25f, 0f, 6f),
            new Keyframe(0.55f, endScale * 0.78f),
            new Keyframe(1f, endScale)));

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.72f, 0.4f), 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.45f, 0.45f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = matRingAdd;
        r.renderMode = horizontal ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;

        ps.Emit(1);
        TotalVfxEmitted++;
    }

    void EmitLayer(
        VfxLayerKind kind, Vector3 pos, Vector3 dir, int count,
        float minSpeed, float maxSpeed, float minSize, float maxSize,
        float minLife, float maxLife, float gravity, float coneAngle, float radius,
        Color colA, Color colB, bool stretched, bool bounce, bool growCurve)
    {
        if (vfxPool == null || vfxPool.Length == 0) return;
        var ps = vfxPool[vfxCursor];
        vfxCursor = (vfxCursor + 1) % vfxPool.Length;
        if (ps == null) return;

        ps.transform.position = pos;
        ps.transform.rotation = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir, Vector3.up) : Quaternion.identity;

        var main = ps.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.gravityModifier = gravity;
        main.startRotation = stretched ? new ParticleSystem.MinMaxCurve(0f) : new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);

        var shape = ps.shape;
        shape.shapeType = coneAngle >= 170f ? ParticleSystemShapeType.Sphere : ParticleSystemShapeType.Cone;
        shape.angle = Mathf.Min(coneAngle, 89f);
        shape.radius = radius;

        var coll = ps.collision;
        coll.enabled = bounce;

        var sizeLife = ps.sizeOverLifetime;
        sizeLife.enabled = true;
        if (growCurve)
        {
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.35f, 1.30f),
                new Keyframe(1f, 2.05f)));
        }
        else
        {
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(0.65f, 0.72f),
                new Keyframe(1f, 0.12f)));
        }

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        if (kind == VfxLayerKind.Flame)
        {
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.96f, 0.80f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.55f, 0.14f), 0.38f),
                    new GradientColorKey(new Color(0.55f, 0.12f, 0.04f), 0.82f),
                    new GradientColorKey(new Color(0.18f, 0.10f, 0.08f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.88f, 0.42f),
                    new GradientAlphaKey(0.0f, 1f)
                });
        }
        else
        {
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(kind == VfxLayerKind.Smoke ? 0.0f : 1.0f, 0f),
                    new GradientAlphaKey(1.0f, kind == VfxLayerKind.Smoke ? 0.14f : 0.25f),
                    new GradientAlphaKey(0.75f, 0.60f),
                    new GradientAlphaKey(0.0f, 1f)
                });
        }
        colLife.color = grad;

        var r = ps.GetComponent<ParticleSystemRenderer>();
        switch (kind)
        {
            case VfxLayerKind.Spark: r.sharedMaterial = matSparkAdd; break;
            case VfxLayerKind.Flash: r.sharedMaterial = matFlashAdd; break;
            case VfxLayerKind.Ring:  r.sharedMaterial = matRingAdd; break;
            case VfxLayerKind.Flame: r.sharedMaterial = matFlameAdd; break;
            case VfxLayerKind.Grit:  r.sharedMaterial = matGritAlpha; break;
            default:                 r.sharedMaterial = matSmokeAlpha; break;
        }

        r.renderMode = stretched ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (stretched)
        {
            r.velocityScale = kind == VfxLayerKind.Spark ? 0.065f : 0.032f;
            r.lengthScale = kind == VfxLayerKind.Spark ? 2.4f : 1.5f;
        }

        ps.Emit(count);
        TotalVfxEmitted++;
    }

    static Vector3 SamplePolyline(Vector3[] pts, float[] cumDist, int count, float dist)
    {
        if (pts == null || count == 0) return Vector3.zero;
        if (count == 1 || dist <= 0f) return pts[0];
        for (int i = 1; i < count; i++)
        {
            if (dist <= cumDist[i])
            {
                float seg = Mathf.Max(0.0001f, cumDist[i] - cumDist[i - 1]);
                float t = (dist - cumDist[i - 1]) / seg;
                return Vector3.Lerp(pts[i - 1], pts[i], t);
            }
        }
        return pts[count - 1];
    }

    // =========================================================================
    // SHARED LOW-POLY DEBRIS MESHES & PER-MATERIAL PHYSICS MATERIALS
    // =========================================================================
    public static Mesh GetDebrisMesh(DebrisShapeKind kind)
    {
        if (meshCache.TryGetValue(kind, out var existing) && existing != null) return existing;
        Mesh m;
        switch (kind)
        {
            case DebrisShapeKind.WoodPlank:     m = BuildWoodPlankMesh(); break;
            case DebrisShapeKind.MetalPanel:    m = BuildMetalPanelMesh(); break;
            case DebrisShapeKind.SandClump:     m = BuildSandClumpMesh(); break;
            case DebrisShapeKind.DrywallSlab:   m = BuildDrywallSlabMesh(); break;
            case DebrisShapeKind.GlassShard:    m = BuildGlassShardMesh(); break;
            default:                            m = BuildConcreteChunkMesh(); break;
        }
        meshCache[kind] = m;
        return m;
    }

    public static PhysicsMaterial GetPhysicsMaterial(BallisticMaterialType mat)
    {
        if (physMatCache.TryGetValue(mat, out var existing) && existing != null) return existing;
        var p = BallisticProfiles.Get(mat);
        var pm = new PhysicsMaterial("BallisticPhys_" + mat)
        {
            bounciness = p.debrisBounce,
            dynamicFriction = p.debrisDynamicFriction,
            staticFriction = p.debrisStaticFriction,
            bounceCombine = PhysicsMaterialCombine.Average,
            frictionCombine = PhysicsMaterialCombine.Average
        };
        physMatCache[mat] = pm;
        return pm;
    }

    // =========================================================================
    // PROCEDURAL COMPACT 256x256 VFX & DECAL TEXTURE GENERATOR (~1.8MB TOTAL VRAM)
    // =========================================================================
    static void EnsureSharedAssets()
    {
        if (texSmoke == null) texSmoke = GenerateSmokeTexture(256);
        if (texSpark == null) texSpark = GenerateSparkTexture(256);
        if (texFlash == null) texFlash = GenerateCoreFlashTexture(256);
        if (texRing == null) texRing = GenerateShockwaveRingTexture(256);
        if (texFlame == null) texFlame = GenerateFlameTexture(256);
        if (texBulletDecal == null) texBulletDecal = GenerateBulletDecalTexture(256);
        if (texScorchDecal == null) texScorchDecal = GenerateScorchDecalTexture(256);

        vfxTextures = new[] { texSmoke, texSpark, texFlash, texRing, texFlame, texBulletDecal, texScorchDecal };

        var partShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        var unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        var litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        if (matSmokeAlpha == null) matSmokeAlpha = MakeParticleMat("VfxSmokeAlpha", partShader, texSmoke, additive: false);
        if (matGritAlpha == null) matGritAlpha = MakeParticleMat("VfxGritAlpha", partShader, texSmoke, additive: false);
        if (matSparkAdd == null) matSparkAdd = MakeParticleMat("VfxSparkAdd", partShader, texSpark, additive: true);
        if (matFlashAdd == null) matFlashAdd = MakeParticleMat("VfxFlashAdd", partShader, texFlash, additive: true);
        if (matRingAdd == null) matRingAdd = MakeParticleMat("VfxRingAdd", partShader, texRing, additive: true);
        if (matFlameAdd == null) matFlameAdd = MakeParticleMat("VfxFlameAdd", partShader, texFlame, additive: true);
        if (matTracerAdd == null) matTracerAdd = MakeParticleMat("VfxTracerAdd", partShader, texSpark, additive: true);
        if (matMuzzleAdd == null)
        {
            matMuzzleAdd = MakeParticleMat("VfxMuzzleAdd", partShader, texFlash, additive: true);
            if (matMuzzleAdd.HasProperty("_BaseColor"))
                matMuzzleAdd.SetColor("_BaseColor", new Color(3.2f, 2.15f, 0.85f, 1f));
            if (matMuzzleAdd.HasProperty("_Cull")) matMuzzleAdd.SetFloat("_Cull", (float)CullMode.Off);
        }

        if (matBulletDecal == null) matBulletDecal = MakeDecalMat("VfxBulletDecalMat", unlitShader, texBulletDecal);
        if (matScorchDecal == null) matScorchDecal = MakeDecalMat("VfxScorchDecalMat", unlitShader, texScorchDecal);

        if (matBrassShell == null)
        {
            matBrassShell = new Material(litShader) { name = "VfxBrassShellMat", enableInstancing = true };
            if (matBrassShell.HasProperty("_BaseColor")) matBrassShell.SetColor("_BaseColor", new Color(0.88f, 0.70f, 0.28f, 1f));
            if (matBrassShell.HasProperty("_Metallic")) matBrassShell.SetFloat("_Metallic", 0.90f);
            if (matBrassShell.HasProperty("_Smoothness")) matBrassShell.SetFloat("_Smoothness", 0.78f);
            matBrassShell.SetShaderPassEnabled("MotionVectors", true);
        }

        if (physMatBrass == null)
        {
            physMatBrass = new PhysicsMaterial("VfxBrassShellPhys")
            {
                bounciness = 0.50f,
                dynamicFriction = 0.40f,
                staticFriction = 0.44f,
                bounceCombine = PhysicsMaterialCombine.Average
            };
        }

        if (quadMesh == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quadMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
        }
        if (cylinderMesh == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinderMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
        }
    }

    static Material MakeParticleMat(string name, Shader shader, Texture2D tex, bool additive)
    {
        var m = new Material(shader) { name = name, enableInstancing = true };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f);
        if (m.HasProperty("_SoftParticlesNearFadeDistance")) m.SetFloat("_SoftParticlesNearFadeDistance", 0.0f);
        if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", 0.45f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (additive) m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent + (additive ? 10 : 5);
        return m;
    }

    static Material MakeDecalMat(string name, Shader shader, Texture2D tex)
    {
        var m = new Material(shader) { name = name, enableInstancing = true };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)CullMode.Back);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent - 10;
        return m;
    }

    static float Fbm(float x, float y, float seed)
    {
        float v = 0f, amp = 0.5f, freq = 1f;
        for (int i = 0; i < 4; i++)
        {
            v += Mathf.PerlinNoise(x * freq + seed, y * freq + seed * 1.7f) * amp;
            freq *= 2.05f;
            amp *= 0.5f;
        }
        return v;
    }

    static Texture2D GenerateSmokeTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxSmokeCloud256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float n = Fbm(nx * 2.2f + 4.1f, ny * 2.2f + 2.7f, 11.3f);
                float warp = r + (n - 0.5f) * 0.36f;
                float mask = Mathf.Clamp01(1f - warp);
                mask = mask * mask * (3f - 2f * mask);
                float puff = Mathf.Lerp(0.65f, 1.0f, Fbm(nx * 3.4f + 7f, ny * 3.4f + 1f, 3.1f));
                byte lum = (byte)Mathf.RoundToInt(Mathf.Clamp01(puff) * 255f);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(mask * (0.65f + 0.55f * n)) * 255f);
                px[y * size + x] = new Color32(lum, lum, lum, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateSparkTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxSparkStreak256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                // Elongated needle-bright spark streak
                float core = Mathf.Exp(-(nx * nx * 18f + ny * ny * 3.2f));
                float halo = Mathf.Exp(-(nx * nx * 6.5f + ny * ny * 1.6f)) * 0.55f;
                float val = Mathf.Clamp01(core + halo);
                float edge = Mathf.Clamp01(1f - Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny)));
                val *= Mathf.SmoothStep(0f, 0.25f, edge);
                byte c = (byte)Mathf.RoundToInt(Mathf.Clamp01(val * 1.15f) * 255f);
                byte a = (byte)Mathf.RoundToInt(val * 255f);
                px[y * size + x] = new Color32(c, c, c, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateCoreFlashTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxCoreFlash256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float ang = Mathf.Atan2(ny, nx);
                float rays = 0.5f + 0.5f * Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 4f)), 6f)
                           + 0.35f * Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f + 0.7f)), 8f);
                float core = Mathf.Exp(-r * r * 14f);
                float star = Mathf.Exp(-r * 3.4f) * rays * 0.75f;
                float fade = Mathf.Clamp01(1f - r);
                float val = Mathf.Clamp01((core + star) * fade);
                byte a = (byte)Mathf.RoundToInt(val * 255f);
                px[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateShockwaveRingTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxShockwaveRing256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float n = Fbm(nx * 4.5f + 3f, ny * 4.5f + 5f, 19.2f);
                float distToRing = Mathf.Abs(r - 0.74f + (n - 0.5f) * 0.06f);
                float ring = Mathf.Exp(-(distToRing * distToRing) / 0.0085f);
                float innerTrail = r < 0.74f ? Mathf.Exp(-((0.74f - r) * (0.74f - r)) / 0.055f) * 0.35f * n : 0f;
                float outerFade = Mathf.Clamp01((1f - r) * 5f);
                float val = Mathf.Clamp01((ring + innerTrail) * outerFade);
                byte a = (byte)Mathf.RoundToInt(val * 255f);
                px[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateFlameTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxFlamePuff256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float turb = Fbm(nx * 3.1f + 2f, ny * 3.1f + 6f, 27.4f);
                float fine = Fbm(nx * 6.4f, ny * 6.4f, 41.1f);
                float warpedR = r + (turb - 0.48f) * 0.42f;
                float mask = Mathf.Clamp01(1f - warpedR);
                mask = Mathf.Pow(mask, 1.4f);
                float hot = Mathf.Clamp01(mask * (0.55f + 0.85f * fine));
                byte lum = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.7f + 0.3f * fine) * 255f);
                byte a = (byte)Mathf.RoundToInt(hot * 255f);
                px[y * size + x] = new Color32(lum, lum, lum, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateBulletDecalTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxBulletDecal256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float ang = Mathf.Atan2(ny, nx);
                float n = Fbm(nx * 5.2f + 2f, ny * 5.2f + 4f, 8.7f);

                // Dark pitted bullet crater center
                float craterR = 0.24f + (n - 0.5f) * 0.10f;
                float crater = Mathf.Clamp01((craterR - r) / 0.08f);

                // Radial hairline stress cracks
                float crackNoise = Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 5f + n * 2.4f)), 18f);
                float cracks = crackNoise * Mathf.Clamp01(1f - r / 0.86f) * Mathf.Clamp01((r - 0.14f) * 8f) * 0.72f;

                // Soft scorched / chipped halo rim
                float rim = Mathf.Exp(-((r - 0.36f) * (r - 0.36f)) / 0.045f) * (0.40f + 0.45f * n);
                float fade = Mathf.Clamp01((1f - r) * 3.5f);

                float alpha = Mathf.Clamp01((crater + cracks + rim) * fade);
                float shade = Mathf.Lerp(0.75f, 0.08f, Mathf.Clamp01(crater + cracks * 0.8f));
                byte c = (byte)Mathf.RoundToInt(shade * 255f);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                px[y * size + x] = new Color32(c, c, c, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateScorchDecalTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "VfxScorchDecal256", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float ang = Mathf.Atan2(ny, nx);
                float n = Fbm(nx * 3.6f + 1.4f, ny * 3.6f + 8.1f, 53.2f);
                float streaks = 0.65f + 0.35f * Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 7f + n * 3.2f)), 4f);
                float core = Mathf.Exp(-r * r * 3.6f);
                float soot = Mathf.Clamp01(1f - (r + (n - 0.5f) * 0.38f)) * streaks * 0.85f;
                float alpha = Mathf.Clamp01((core * 0.95f + soot * 0.65f) * Mathf.Clamp01((1f - r) * 3f));
                byte c = (byte)Mathf.RoundToInt(Mathf.Lerp(70f, 18f, core));
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                px[y * size + x] = new Color32(c, c, c, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    // --- Procedural low-poly distinct debris shapes (shared across all instances, 0 disk bloat) ---

    static Mesh BuildPrismMesh(string name, Vector2[] polyXZ, float halfH)
    {
        int n = polyXZ.Length;
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        int botStart = verts.Count;
        for (int i = 0; i < n; i++)
        {
            verts.Add(new Vector3(polyXZ[i].x, -halfH, polyXZ[i].y));
            uvs.Add(polyXZ[i] * 0.5f + Vector2.one * 0.5f);
        }
        for (int i = 1; i + 1 < n; i++)
        {
            tris.Add(botStart); tris.Add(botStart + i); tris.Add(botStart + i + 1);
        }

        int topStart = verts.Count;
        for (int i = 0; i < n; i++)
        {
            verts.Add(new Vector3(polyXZ[i].x, halfH, polyXZ[i].y));
            uvs.Add(polyXZ[i] * 0.5f + Vector2.one * 0.5f);
        }
        for (int i = 1; i + 1 < n; i++)
        {
            tris.Add(topStart); tris.Add(topStart + i + 1); tris.Add(topStart + i);
        }

        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            int s = verts.Count;
            verts.Add(new Vector3(polyXZ[i].x, -halfH, polyXZ[i].y));
            verts.Add(new Vector3(polyXZ[j].x, -halfH, polyXZ[j].y));
            verts.Add(new Vector3(polyXZ[j].x,  halfH, polyXZ[j].y));
            verts.Add(new Vector3(polyXZ[i].x,  halfH, polyXZ[i].y));
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(0f, 1f));
            tris.Add(s); tris.Add(s + 2); tris.Add(s + 1);
            tris.Add(s); tris.Add(s + 3); tris.Add(s + 2);
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildWoodPlankMesh()
    {
        var poly = new[]
        {
            new Vector2(-0.52f, -0.10f),
            new Vector2(-0.44f,  0.11f),
            new Vector2( 0.48f,  0.12f),
            new Vector2( 0.54f,  0.01f),
            new Vector2( 0.42f, -0.11f),
        };
        return BuildPrismMesh("Debris_WoodPlank", poly, 0.045f);
    }

    static Mesh BuildMetalPanelMesh()
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        Vector3[] spine =
        {
            new Vector3(-0.46f, 0.05f, -0.26f),
            new Vector3( 0.00f, -0.04f, -0.28f),
            new Vector3( 0.46f, 0.08f, -0.22f),
            new Vector3(-0.44f, 0.07f,  0.24f),
            new Vector3( 0.02f, -0.02f,  0.26f),
            new Vector3( 0.44f, 0.10f,  0.26f),
        };
        float t = 0.025f;
        void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int s = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0));
            uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            tris.Add(s); tris.Add(s + 1); tris.Add(s + 2);
            tris.Add(s); tris.Add(s + 2); tris.Add(s + 3);
        }
        Vector3 off = Vector3.up * t;
        AddQuad(spine[0] + off, spine[3] + off, spine[4] + off, spine[1] + off);
        AddQuad(spine[1] + off, spine[4] + off, spine[5] + off, spine[2] + off);
        AddQuad(spine[0] - off, spine[1] - off, spine[4] - off, spine[3] - off);
        AddQuad(spine[1] - off, spine[2] - off, spine[5] - off, spine[4] - off);
        int[] edgePairs = { 0, 1, 1, 2, 2, 5, 5, 4, 4, 3, 3, 0 };
        for (int e = 0; e < edgePairs.Length; e += 2)
        {
            Vector3 p0 = spine[edgePairs[e]], p1 = spine[edgePairs[e + 1]];
            AddQuad(p0 - off, p0 + off, p1 + off, p1 - off);
        }

        var mesh = new Mesh { name = "Debris_MetalPanel" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildConcreteChunkMesh()
    {
        Vector3[] pts =
        {
            new Vector3( 0.05f,  0.42f,  0.04f),
            new Vector3(-0.04f, -0.36f, -0.05f),
            new Vector3( 0.44f,  0.08f,  0.14f),
            new Vector3( 0.16f,  0.14f,  0.45f),
            new Vector3(-0.36f,  0.04f,  0.34f),
            new Vector3(-0.46f, -0.06f, -0.18f),
            new Vector3(-0.08f,  0.10f, -0.44f),
            new Vector3( 0.34f, -0.08f, -0.32f),
        };
        int[] ring = { 2, 3, 4, 5, 6, 7 };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        void AddTri(Vector3 a, Vector3 b, Vector3 c)
        {
            int s = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(a.x + 0.5f, a.z + 0.5f));
            uvs.Add(new Vector2(b.x + 0.5f, b.z + 0.5f));
            uvs.Add(new Vector2(c.x + 0.5f, c.z + 0.5f));
            tris.Add(s); tris.Add(s + 1); tris.Add(s + 2);
        }
        for (int i = 0; i < ring.Length; i++)
        {
            int a = ring[i], b = ring[(i + 1) % ring.Length];
            AddTri(pts[0], pts[b], pts[a]);
            AddTri(pts[1], pts[a], pts[b]);
        }
        var mesh = new Mesh { name = "Debris_ConcreteChunk" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildSandClumpMesh()
    {
        var poly = new[]
        {
            new Vector2(-0.48f, -0.22f),
            new Vector2(-0.24f,  0.36f),
            new Vector2( 0.28f,  0.34f),
            new Vector2( 0.50f, -0.08f),
            new Vector2( 0.30f, -0.36f),
            new Vector2(-0.26f, -0.38f),
        };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        Vector3 topCenter = new Vector3(0.02f, 0.24f, -0.02f);
        Vector3 botCenter = new Vector3(0f, -0.10f, 0f);
        void AddTri(Vector3 a, Vector3 b, Vector3 c)
        {
            int s = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(a.x + 0.5f, a.z + 0.5f));
            uvs.Add(new Vector2(b.x + 0.5f, b.z + 0.5f));
            uvs.Add(new Vector2(c.x + 0.5f, c.z + 0.5f));
            tris.Add(s); tris.Add(s + 1); tris.Add(s + 2);
        }
        for (int i = 0; i < poly.Length; i++)
        {
            int j = (i + 1) % poly.Length;
            Vector3 p0 = new Vector3(poly[i].x, -0.06f, poly[i].y);
            Vector3 p1 = new Vector3(poly[j].x, -0.06f, poly[j].y);
            Vector3 m0 = new Vector3(poly[i].x * 0.65f, 0.14f, poly[i].y * 0.65f);
            Vector3 m1 = new Vector3(poly[j].x * 0.65f, 0.14f, poly[j].y * 0.65f);
            AddTri(topCenter, m1, m0);
            AddTri(m0, m1, p1);
            AddTri(m0, p1, p0);
            AddTri(botCenter, p0, p1);
        }
        var mesh = new Mesh { name = "Debris_SandClump" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildDrywallSlabMesh()
    {
        var poly = new[]
        {
            new Vector2(-0.42f, -0.26f),
            new Vector2(-0.34f,  0.30f),
            new Vector2( 0.16f,  0.36f),
            new Vector2( 0.44f,  0.04f),
            new Vector2( 0.26f, -0.34f),
        };
        return BuildPrismMesh("Debris_DrywallSlab", poly, 0.04f);
    }

    static Mesh BuildGlassShardMesh()
    {
        var poly = new[]
        {
            new Vector2(-0.42f,  0.00f),
            new Vector2( 0.04f,  0.22f),
            new Vector2( 0.46f, -0.04f),
            new Vector2(-0.08f, -0.20f),
        };
        return BuildPrismMesh("Debris_GlassShard", poly, 0.018f);
    }
}
