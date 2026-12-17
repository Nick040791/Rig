using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

/// Atmospheric dressing for TestArena:
/// - Soft angled volumetric-style skylight light shafts aligned with the directional sun
/// - Dual-layer GDurrell Floating Dust FX (T_DustSmall fine motes + T_DustBig 5x5 sprite-sheet bokeh flakes)
///   positioned to catch the angled skylight beams and overhead high-bay lighting without obscuring combat sightlines.
public class TestArenaAtmosphere : MonoBehaviour
{
    public Light keyLight;
    public Color shaftColor = new Color(1.0f, 0.94f, 0.80f, 0.115f);
    public Color dustColor = new Color(1.18f, 1.08f, 0.88f, 0.72f);
    public int maxDustParticles = 240;
    public int maxBigDustParticles = 90;

    [Header("Asset Store GDurrell Floating Dust Textures")]
    public Texture2D floatingDustSmallTex;
    public Texture2D floatingDustBigTex;

    static Texture2D shaftTex;
    static Texture2D fallbackDustTex;
    static Material shaftMat;
    static Material dustSmallMat;
    static Material dustBigMat;
    static Mesh quadMesh;

    public int ShaftQuadCount { get; private set; }
    public ParticleSystem DustSystem { get; private set; }
    public ParticleSystem DustBigSystem { get; private set; }
    public bool UsingAssetStoreFloatingDust => floatingDustSmallTex != null && floatingDustBigTex != null;
    public int MaxCombinedDustCap => maxDustParticles + maxBigDustParticles;
    public int ActiveCombinedDustCount =>
        (DustSystem != null ? DustSystem.particleCount : 0) +
        (DustBigSystem != null ? DustBigSystem.particleCount : 0);

    public long FloatingDustVramBytes
    {
        get
        {
            long total = 0;
            if (floatingDustSmallTex != null) total += Profiler.GetRuntimeMemorySizeLong(floatingDustSmallTex);
            if (floatingDustBigTex != null) total += Profiler.GetRuntimeMemorySizeLong(floatingDustBigTex);
            return total;
        }
    }

    void Start()
    {
        BuildAtmosphere();
    }

    public void BuildAtmosphere()
    {
        if (ShaftQuadCount > 0 && DustSystem != null) return;

        EnsureAssets();

        if (keyLight == null)
        {
            var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    keyLight = lights[i];
                    break;
                }
            }
        }

        Vector3 sunDir = keyLight != null ? keyLight.transform.forward.normalized : Quaternion.Euler(56f, -32f, 0f) * Vector3.forward;
        if (sunDir.y > -0.25f) sunDir = new Vector3(sunDir.x, -0.75f, sunDir.z).normalized;

        var shaftsRoot = new GameObject("SkylightShafts").transform;
        shaftsRoot.SetParent(transform, false);

        // 3 recessed skylight bays in Unity coords: Z = -9, 0, +9; X spanning [-8, +8]; ceiling at Y = 8.45
        float[] bayZs = { -9.0f, 0.0f, 9.0f };
        float[] bayXs = { -5.5f, 0.0f, 5.5f };
        int quads = 0;

        for (int bz = 0; bz < bayZs.Length; bz++)
        {
            for (int bx = 0; bx < bayXs.Length; bx++)
            {
                Vector3 topCenter = new Vector3(bayXs[bx], 8.55f, bayZs[bz]);
                float beamLen = 9.4f;
                Vector3 mid = topCenter + sunDir * (beamLen * 0.46f);
                float width = bz == 1 ? 5.6f : 4.8f;

                // Two gently crossed soft translucent beam planes per skylight section for 360-degree readability
                CreateShaftPlane(shaftsRoot, $"LightShaft_{bz}_{bx}_A", mid, sunDir, width, beamLen, 0f);
                CreateShaftPlane(shaftsRoot, $"LightShaft_{bz}_{bx}_B", mid, sunDir, width * 0.85f, beamLen, 62f);
                quads += 2;
            }
        }
        ShaftQuadCount = quads;

        // Layer 1: GDurrell Fine Floating Micro-Dust Motes (T_DustSmall) catching skylight beams & high-bay fixtures
        DustSystem = CreateFloatingDustLayer(
            "GDurrell_FloatingDust_Small",
            new Vector3(0f, 3.6f, 0f),
            new Vector3(24f, 6.2f, 26f),
            dustSmallMat,
            maxDustParticles,
            rate: 36f,
            minLife: 5.5f, maxLife: 10.5f,
            minSpeed: 0.04f, maxSpeed: 0.16f,
            minSize: 0.036f, maxSize: 0.082f,
            noiseStrength: 0.18f, noiseFreq: 0.36f,
            colA: dustColor,
            colB: new Color(0.95f, 0.96f, 1.05f, 0.48f),
            sheetTilesX: 1, sheetTilesY: 1);

        // Layer 2: GDurrell Organic Bokeh Floating Dust Flakes (T_DustBig 5x5 sprite sheet = 25 unique flakes)
        // concentrated through the illuminated skylight shaft corridor without cluttering combat sightlines
        DustBigSystem = CreateFloatingDustLayer(
            "GDurrell_FloatingDust_Big",
            new Vector3(0f, 3.1f, 0f),
            new Vector3(20f, 5.2f, 22f),
            dustBigMat,
            maxBigDustParticles,
            rate: 14f,
            minLife: 6.5f, maxLife: 12.0f,
            minSpeed: 0.025f, maxSpeed: 0.10f,
            minSize: 0.095f, maxSize: 0.21f,
            noiseStrength: 0.14f, noiseFreq: 0.24f,
            colA: new Color(1.15f, 1.02f, 0.80f, 0.44f),
            colB: new Color(0.94f, 0.97f, 1.05f, 0.28f),
            sheetTilesX: 5, sheetTilesY: 5);
    }

    ParticleSystem CreateFloatingDustLayer(
        string layerName, Vector3 centerPos, Vector3 boxSize, Material mat,
        int maxCount, float rate, float minLife, float maxLife,
        float minSpeed, float maxSpeed, float minSize, float maxSize,
        float noiseStrength, float noiseFreq, Color colA, Color colB,
        int sheetTilesX, int sheetTilesY)
    {
        var dustGo = new GameObject(layerName);
        dustGo.transform.SetParent(transform, false);
        dustGo.transform.position = centerPos;
        var ps = dustGo.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.prewarm = true;
        main.duration = 9f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);
        main.maxParticles = maxCount;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.004f;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = boxSize;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.92f, 0.18f),
                new GradientAlphaKey(0.88f, 0.80f),
                new GradientAlphaKey(0f, 1f)
            });
        colLife.color = grad;

        var rotLife = ps.rotationOverLifetime;
        rotLife.enabled = true;
        rotLife.z = new ParticleSystem.MinMaxCurve(-0.32f, 0.32f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = noiseStrength;
        noise.frequency = noiseFreq;
        noise.scrollSpeed = 0.14f;

        // Pick one random organic dust flake per particle from GDurrell's 5x5 T_DustBig sprite sheet
        if (sheetTilesX > 1 || sheetTilesY > 1)
        {
            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.mode = ParticleSystemAnimationMode.Grid;
            tsa.numTilesX = sheetTilesX;
            tsa.numTilesY = sheetTilesY;
            tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.cycleCount = 1;
            tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 1f);
        }

        var pr = ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;
        pr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

        ps.Play();
        return ps;
    }

    void CreateShaftPlane(Transform parent, string name, Vector3 pos, Vector3 beamDir, float width, float height, float twistDeg)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;

        // Align Quad local -Y along beamDir (top of beam at +Y, bottom fading out at -Y)
        Vector3 upAxis = -beamDir.normalized;
        Vector3 refRight = Vector3.Cross(Vector3.up, upAxis);
        if (refRight.sqrMagnitude < 0.001f) refRight = Vector3.right;
        refRight.Normalize();
        Vector3 fwdAxis = Vector3.Cross(refRight, upAxis).normalized;
        Quaternion baseRot = Quaternion.LookRotation(fwdAxis, upAxis);
        go.transform.rotation = baseRot * Quaternion.AngleAxis(twistDeg, Vector3.up);
        go.transform.localScale = new Vector3(width, height, 1f);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = quadMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = shaftMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    void EnsureAssets()
    {
        if (shaftTex == null) shaftTex = GenerateLightShaftTexture(128);
        if (fallbackDustTex == null) fallbackDustTex = GenerateDustMoteTexture(64);

        Texture2D smallTex = floatingDustSmallTex != null ? floatingDustSmallTex : fallbackDustTex;
        Texture2D bigTex = floatingDustBigTex != null ? floatingDustBigTex : smallTex;

        var partShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        if (shaftMat == null)
        {
            shaftMat = new Material(partShader) { name = "TestArenaLightShaftMat", enableInstancing = true };
            if (shaftMat.HasProperty("_BaseMap")) shaftMat.SetTexture("_BaseMap", shaftTex);
            if (shaftMat.HasProperty("_MainTex")) shaftMat.SetTexture("_MainTex", shaftTex);
            if (shaftMat.HasProperty("_BaseColor")) shaftMat.SetColor("_BaseColor", shaftColor);
            if (shaftMat.HasProperty("_Surface")) shaftMat.SetFloat("_Surface", 1f);
            if (shaftMat.HasProperty("_Blend")) shaftMat.SetFloat("_Blend", 2f); // Additive
            if (shaftMat.HasProperty("_SrcBlend")) shaftMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (shaftMat.HasProperty("_DstBlend")) shaftMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (shaftMat.HasProperty("_ZWrite")) shaftMat.SetFloat("_ZWrite", 0f);
            if (shaftMat.HasProperty("_Cull")) shaftMat.SetFloat("_Cull", (float)CullMode.Off);
            if (shaftMat.HasProperty("_SoftParticlesEnabled")) shaftMat.SetFloat("_SoftParticlesEnabled", 1f);
            if (shaftMat.HasProperty("_SoftParticlesFarFadeDistance")) shaftMat.SetFloat("_SoftParticlesFarFadeDistance", 1.2f);
            shaftMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            shaftMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            shaftMat.renderQueue = (int)RenderQueue.Transparent + 12;
        }
        else if (shaftMat.HasProperty("_BaseColor"))
        {
            shaftMat.SetColor("_BaseColor", shaftColor);
        }

        dustSmallMat = BuildDustMat(dustSmallMat, "GDurrellDustSmallMat", partShader, smallTex, farFade: 0.55f);
        dustBigMat = BuildDustMat(dustBigMat, "GDurrellDustBigMat", partShader, bigTex, farFade: 0.85f);

        if (quadMesh == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quadMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tmp);
        }
    }

    static Material BuildDustMat(Material existing, string matName, Shader partShader, Texture2D tex, float farFade)
    {
        var m = existing != null ? existing : new Material(partShader) { name = matName, enableInstancing = true };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_ColorMode")) m.SetFloat("_ColorMode", 0f); // Multiply with particle color
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f); // Additive sunlit mote catch
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 1f);
        if (m.HasProperty("_SoftParticlesFarFadeDistance")) m.SetFloat("_SoftParticlesFarFadeDistance", farFade);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent + 15;
        return m;
    }

    static Texture2D GenerateLightShaftTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "TestArenaLightShaft128", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float v = (float)y / (size - 1); // 0 = bottom (fades to 0), 1 = top (skylight entry)
            float vertFade = Mathf.SmoothStep(0f, 0.72f, v) * Mathf.SmoothStep(1.0f, 0.88f, v);
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / (size - 1);
                float edge = Mathf.Sin(u * Mathf.PI);
                float horiz = Mathf.Pow(Mathf.Clamp01(edge), 2.1f);
                // Subtle soft sunbeam striations
                float streaks = 0.78f + 0.22f * Mathf.PerlinNoise(u * 6.5f + 2.1f, v * 1.2f + 0.4f);
                float val = Mathf.Clamp01(vertFade * horiz * streaks);
                byte a = (byte)Mathf.RoundToInt(val * 255f);
                px[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D GenerateDustMoteTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "TestArenaDustMote64", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * a;
                byte ab = (byte)Mathf.RoundToInt(a * 255f);
                px[y * size + x] = new Color32(255, 255, 255, ab);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }
}
