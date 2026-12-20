using UnityEngine;

/// Halo-style regenerating body shield. Damage drains the shield first, from any direction; once it is gone the
/// remainder (and everything after) lands on health. A hit ripples across a hex lattice that hugs the body; at low
/// charge it flickers amber and chirps; when it breaks the lattice overloads, shatters into tumbling hex fragments
/// with a shockwave and sparks, and after a delay it climbs back up the body and snaps online.
/// Combatant.TakeDamageInternal calls Absorb after the frontal Kinetic Shield (RigKineticShield) has had its say.
[DefaultExecutionOrder(5)]
public sealed class RigBodyShield : MonoBehaviour
{
    public enum ShieldState { Charged, Recharging, Broken }

    [Header("Capacity")]
    public float maxShield = 150f;
    [Tooltip("Seconds without taking damage before the shield starts to refill.")]
    public float rechargeDelay = 3.5f;
    [Tooltip("Longer wait after the shield has broken.")]
    public float brokenRechargeDelay = 5.5f;
    [Tooltip("Seconds to refill from empty to full.")]
    public float rechargeTime = 2.6f;
    [Range(0.05f, 0.6f)] public float lowThreshold = 0.28f;

    [Header("Look")]
    public Color shieldColor = new Color(0.28f, 0.86f, 1f, 1f);
    public Color lowColor = new Color(1f, 0.55f, 0.18f, 1f);

    public float Shield { get; private set; }
    public float Normalized => maxShield > 0f ? Mathf.Clamp01(Shield / maxShield) : 0f;
    public ShieldState State { get; private set; } = ShieldState.Charged;
    public bool IsLow => State == ShieldState.Charged && Shield > 0f && Normalized <= lowThreshold;
    public bool Broken => State == ShieldState.Broken;
    public int Breaks { get; private set; }
    public float LastBreakTime { get; private set; } = -99f;
    public float LastHitTime { get; private set; } = -99f;
    public float TimeSinceDamage => Time.time - LastHitTime;

    Combatant me;
    CharacterController cc;
    Transform bubble, pulse;
    Material bubbleMat, pulseMat;
    MeshRenderer bubbleRenderer, pulseRenderer;
    RigShieldFx.Ripples ripples = new RigShieldFx.Ripples();
    ParticleSystem shards, sparks;
    Light flashLight;
    float hitGlow, onlineFlash, breakStart = -99f, nextChirp, nextHum;
    float heightScale = 1f;
    Vector3 breakDir = Vector3.forward;

    const float BaseRadius = 0.62f, BaseHalfHeight = 1.15f;

    void Awake()
    {
        me = GetComponent<Combatant>();
        cc = GetComponent<CharacterController>();
        Shield = maxShield;
        BuildVisual();
    }

    void OnDestroy()
    {
        if (bubbleMat) Destroy(bubbleMat);
        if (pulseMat) Destroy(pulseMat);
    }

    void OnDisable()
    {
        // Pooled actors are disabled on death; do not leave a half-played break behind.
        if (bubbleRenderer) bubbleRenderer.enabled = false;
        if (pulseRenderer) pulseRenderer.enabled = false;
    }

    /// Full shield, clean visuals. Called on respawn.
    public void ResetShield()
    {
        Shield = maxShield;
        State = ShieldState.Charged;
        LastHitTime = -99f; breakStart = -99f; hitGlow = onlineFlash = 0f;
        ripples.Clear();
        if (shards) shards.Clear(true);
        if (sparks) sparks.Clear(true);
        if (flashLight) flashLight.enabled = false;
        if (bubbleRenderer) bubbleRenderer.enabled = false;
        if (pulseRenderer) pulseRenderer.enabled = false;
    }

    // ---- damage ------------------------------------------------------------------------------------------------------
    /// Soak up to Shield points of the hit. Returns the damage that gets past (0 when fully absorbed).
    public float Absorb(float amount, Vector3 hitPoint, Vector3 hitDirection, Combatant from)
    {
        if (amount <= 0f || (me != null && !me.Alive)) return amount;
        if (Shield <= 0f) { LastHitTime = Time.time; return amount; }   // already down: getting shot keeps the refill waiting

        Vector3 centre = BubbleCentre();
        Vector3 travel = hitDirection.sqrMagnitude > 1e-4f ? hitDirection.normalized
            : (from != null ? (centre - from.transform.position).normalized : transform.forward);
        Vector3 world = hitPoint.sqrMagnitude > 1e-4f ? hitPoint : centre - travel * BaseRadius;

        float soaked = Mathf.Min(amount, Shield);
        Shield -= soaked;
        LastHitTime = Time.time;
        State = Shield > 0f ? ShieldState.Charged : State;
        hitGlow = 1f;
        onlineFlash = 0f;

        AddRipple(world, Mathf.Clamp(soaked / 45f, 0.45f, 1.5f));
        RigShieldFx.PlayAt(RigShieldFx.HitClip(), world, Mathf.Lerp(.35f, .8f, soaked / 80f), Random.Range(.9f, 1.15f));
        if (me != null && me.isPlayer) ShakeCamera(Mathf.Clamp(soaked / 250f, .08f, .3f));

        if (Shield <= 0f)
        {
            Shield = 0f;
            Break(world, travel);
        }
        return amount - soaked;
    }

    void AddRipple(Vector3 worldPoint, float strength)
    {
        if (bubble == null) return;
        // Snap the contact onto the bubble surface so the ripple always sits on the lattice.
        Vector3 local = bubble.InverseTransformPoint(worldPoint);
        var d = new Vector3(local.x / BaseRadius, local.y / BaseHalfHeight, local.z / BaseRadius);
        if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
        d.Normalize();
        ripples.Add(new Vector3(d.x * BaseRadius, d.y * BaseHalfHeight, d.z * BaseRadius), strength);
    }

    // ---- break -------------------------------------------------------------------------------------------------------
    void Break(Vector3 worldPoint, Vector3 travel)
    {
        State = ShieldState.Broken;
        Breaks++;
        LastBreakTime = Time.time;
        breakStart = Time.time;
        breakDir = travel.sqrMagnitude > 1e-4f ? travel.normalized : transform.forward;

        Vector3 centre = BubbleCentre();
        if (shards)
        {
            shards.transform.position = centre;
            var f = shards.forceOverLifetime;
            f.enabled = true; f.space = ParticleSystemSimulationSpace.World;
            f.x = breakDir.x * 3.2f; f.y = breakDir.y * 3.2f; f.z = breakDir.z * 3.2f;
            shards.Emit(34);
        }
        if (sparks)
        {
            sparks.transform.position = centre;
            sparks.Emit(46);
        }
        if (flashLight)
        {
            flashLight.transform.position = centre;
            flashLight.enabled = true;
        }
        RigShieldFx.PlayAt(RigShieldFx.BreakClip(), centre, 1f, Random.Range(.95f, 1.05f));

        if (me != null && me.isPlayer) ShakeCamera(.55f);
        // The overload shoves the wearer: a flinch away from the blow that did it.
        GetComponentInChildren<TacticalCharacterAnimation>(true)?.Hit(breakDir, HitZone.Body);
        GetComponent<TacticalPhysicalBody>()?.ApplyAliveHitImpulse(worldPoint, breakDir, HitZone.Body, 38f);
    }

    static void ShakeCamera(float amount)
    {
        var cam = Camera.main;
        if (cam != null) cam.GetComponent<OverShoulderCamera>()?.AddShake(amount);
    }

    // ---- tick --------------------------------------------------------------------------------------------------------
    void Update()
    {
        if (RigGamepad.Paused) return;
        if (me != null && !me.Alive) return;
        float dt = Time.deltaTime;

        switch (State)
        {
            case ShieldState.Charged:
                if (Shield < maxShield && TimeSinceDamage >= rechargeDelay) State = ShieldState.Recharging;
                break;
            case ShieldState.Broken:
                if (TimeSinceDamage >= brokenRechargeDelay)
                {
                    State = ShieldState.Recharging;
                    nextHum = 0f;
                }
                break;
        }

        if (State == ShieldState.Recharging)
        {
            if (Shield <= 0f && nextHum <= 0f)
            {
                RigShieldFx.PlayAt(RigShieldFx.RechargeClip(), BubbleCentre(), .45f);
                nextHum = 1f;
            }
            Shield = Mathf.Min(maxShield, Shield + maxShield / Mathf.Max(.2f, rechargeTime) * dt);
            if (Shield >= maxShield)
            {
                Shield = maxShield;
                State = ShieldState.Charged;
                onlineFlash = 1f;
                RigShieldFx.PlayAt(RigShieldFx.OnlineClip(), BubbleCentre(), .6f);
                AddRipple(BubbleCentre() + Vector3.up * BaseHalfHeight, .7f);
            }
        }

        hitGlow = Mathf.MoveTowards(hitGlow, 0f, dt / 1.3f);
        onlineFlash = Mathf.MoveTowards(onlineFlash, 0f, dt / .55f);

        if (me != null && me.isPlayer && IsLow && Time.time >= nextChirp)
        {
            nextChirp = Time.time + Mathf.Lerp(.35f, .85f, Normalized / lowThreshold);
            RigShieldFx.PlayAt(RigShieldFx.LowClip(), transform.position, .3f);
        }
    }

    void LateUpdate()
    {
        UpdateVisual();
    }

    // ---- visuals -----------------------------------------------------------------------------------------------------
    Vector3 BubbleCentre()
    {
        if (cc != null && cc.enabled) return cc.bounds.center;
        return transform.position + Vector3.up * 0.95f;
    }

    void BuildVisual()
    {
        var mesh = RigShieldFx.BuildEllipsoid(BaseRadius, BaseHalfHeight, BaseRadius);
        bubbleMat = RigShieldFx.NewShieldMaterial(shieldColor, "Body shield");
        bubbleMat.SetVector("_HexScale", new Vector4(25f, 15f, 0f, 0f));
        bubbleMat.SetFloat("_Base", 0.02f);
        bubbleMat.SetFloat("_Rim", 0.9f);
        bubbleMat.SetFloat("_RimPower", 2.8f);
        bubbleMat.SetFloat("_HexAlpha", 0.5f);

        bubble = MakeRenderer("BodyShield", mesh, bubbleMat, out bubbleRenderer);

        pulseMat = RigShieldFx.NewShieldMaterial(shieldColor, "Body shield shockwave");
        pulseMat.SetVector("_HexScale", new Vector4(25f, 15f, 0f, 0f));
        pulseMat.SetFloat("_Base", 0f);
        pulseMat.SetFloat("_Rim", 2.2f);
        pulseMat.SetFloat("_RimPower", 1.6f);
        pulseMat.SetFloat("_HexAlpha", 0.9f);
        pulse = MakeRenderer("BodyShieldShockwave", mesh, pulseMat, out pulseRenderer);

        BuildParticles();
        var lightGo = new GameObject("BodyShieldFlash");
        lightGo.transform.SetParent(transform, false);
        flashLight = lightGo.AddComponent<Light>();
        flashLight.type = LightType.Point;
        flashLight.color = shieldColor;
        flashLight.range = 6f;
        flashLight.intensity = 0f;
        flashLight.shadows = LightShadows.None;
        flashLight.enabled = false;
    }

    Transform MakeRenderer(string name, Mesh mesh, Material mat, out MeshRenderer renderer)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        renderer.enabled = false;
        return go.transform;
    }

    void BuildParticles()
    {
        shards = MakeParticles("BodyShieldShards", RigShieldFx.NewShardMaterial(false), ParticleSystemRenderMode.Mesh);
        shards.GetComponent<ParticleSystemRenderer>().mesh = RigShieldFx.HexShard();
        shards.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.World;
        var main = shards.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.9f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 4.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(.14f, .3f);
        main.gravityModifier = .55f;
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var shape = shards.shape;
        shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = BaseRadius; shape.radiusThickness = 0f; shape.scale = new Vector3(1f, BaseHalfHeight / BaseRadius, 1f);
        var rot = shards.rotationOverLifetime;
        rot.enabled = true; rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-9f, 9f);
        rot.y = new ParticleSystem.MinMaxCurve(-9f, 9f);
        rot.z = new ParticleSystem.MinMaxCurve(-9f, 9f);
        var drag = shards.limitVelocityOverLifetime;
        drag.enabled = true; drag.dampen = .08f; drag.drag = 1.1f; drag.limit = 100f;
        var col = shards.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(new Color(.9f, 1f, 1f), 0f), new GradientColorKey(shieldColor, .4f), new GradientColorKey(shieldColor, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.85f, .45f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var size = shards.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(.7f, .9f), new Keyframe(1f, .2f)));

        sparks = MakeParticles("BodyShieldSparks", RigShieldFx.NewShardMaterial(true), ParticleSystemRenderMode.Stretch);
        var sr = sparks.GetComponent<ParticleSystemRenderer>();
        sr.lengthScale = 3.2f; sr.velocityScale = .06f;
        var sm = sparks.main;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(.25f, .65f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(3f, 9f);
        sm.startSize = new ParticleSystem.MinMaxCurve(.04f, .1f);
        sm.gravityModifier = 1.3f;
        sm.startColor = new Color(.85f, 1f, 1f, 1f);
        var ss = sparks.shape;
        ss.enabled = true; ss.shapeType = ParticleSystemShapeType.Sphere; ss.radius = BaseRadius; ss.radiusThickness = 0f;
        ss.scale = new Vector3(1f, BaseHalfHeight / BaseRadius, 1f);
        var sc = sparks.colorOverLifetime;
        sc.enabled = true;
        var sg = new Gradient();
        sg.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(shieldColor, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        sc.color = sg;
    }

    ParticleSystem MakeParticles(string name, Material mat, ParticleSystemRenderMode mode)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true; main.duration = 1f; main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 128;
        var em = ps.emission; em.enabled = false;
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = mode;
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();   // stays armed; emission is by Emit()
        return ps;
    }

    void UpdateVisual()
    {
        if (bubble == null) return;
        bool alive = me == null || me.Alive;
        bool bodyReady = cc != null ? cc.enabled : true;
        float sinceBreak = Time.time - breakStart;
        bool breaking = State == ShieldState.Broken && sinceBreak < 1.0f;
        bool recharging = State == ShieldState.Recharging && Shield < maxShield;
        bool low = IsLow;
        bool show = alive && bodyReady && (hitGlow > .01f || onlineFlash > .01f || recharging || low || breaking);

        if (bubbleRenderer.enabled != show) bubbleRenderer.enabled = show;
        bool pulsing = alive && sinceBreak >= 0f && sinceBreak < .5f && Breaks > 0;
        if (pulseRenderer.enabled != pulsing) pulseRenderer.enabled = pulsing;

        Vector3 centre = BubbleCentre();
        float targetScale = cc != null && cc.enabled ? Mathf.Clamp((cc.height + .35f) / (BaseHalfHeight * 2f), .55f, 1.25f) : 1f;
        heightScale = Mathf.Lerp(heightScale, targetScale, Time.deltaTime * 10f);
        bubble.position = centre;
        bubble.rotation = transform.rotation;
        bubble.localScale = new Vector3(1f, heightScale, 1f);

        if (flashLight != null && flashLight.enabled)
        {
            float k = Mathf.Clamp01(1f - sinceBreak / .38f);
            flashLight.intensity = 5f * k * k;
            flashLight.transform.position = centre;
            if (k <= 0f) flashLight.enabled = false;
        }

        if (pulsing)
        {
            float k = sinceBreak / .5f;
            pulse.position = centre;
            pulse.rotation = transform.rotation;
            float s = Mathf.Lerp(1.02f, 2.2f, 1f - (1f - k) * (1f - k));
            pulse.localScale = new Vector3(s, heightScale * s, s);
            pulseMat.SetFloat("_Fade", (1f - k) * (1f - k));
            pulseMat.SetColor("_Color", shieldColor);
        }

        if (!show) return;

        // Colour slides to amber as the charge runs out.
        float lowK = Mathf.Clamp01(Normalized / lowThreshold);
        Color tint = State == ShieldState.Charged ? Color.Lerp(lowColor, shieldColor, Mathf.SmoothStep(0f, 1f, lowK)) : shieldColor;
        if (breaking) tint = Color.Lerp(Color.white, shieldColor, Mathf.Clamp01(sinceBreak / .35f));
        bubbleMat.SetColor("_Color", tint);
        bubbleMat.SetColor("_HotColor", Color.Lerp(new Color(.85f, 1f, 1f), Color.white, breaking ? 1f : 0f));

        float fade;
        float breakDissolve = 0f, flash = 0f, sweep = 2f, flicker = 0f;
        if (breaking)
        {
            fade = 1f;
            // 0 - .12 s: overload (white-hot, flickering). Then the lattice drops out cell by cell.
            flash = Mathf.Clamp01(1f - sinceBreak / .16f);
            flicker = sinceBreak < .14f ? .55f : 0f;
            breakDissolve = Mathf.Clamp01((sinceBreak - .1f) / .75f);
            if (breakDissolve <= 0f) breakDissolve = 0f;
        }
        else
        {
            fade = Mathf.Max(hitGlow * .9f, onlineFlash);
            if (recharging)
            {
                fade = Mathf.Max(fade, .75f);
                sweep = Normalized;
                // Tail flicker until the lattice is complete.
                flicker = .15f * (1f - Normalized);
            }
            if (low) { fade = Mathf.Max(fade, .5f + .25f * Mathf.Sin(Time.time * 14f)); flicker = Mathf.Max(flicker, .35f * (1f - lowK)); }
            flash = onlineFlash * .8f;
        }

        bubbleMat.SetFloat("_Fade", fade);
        bubbleMat.SetFloat("_Break", breakDissolve);
        bubbleMat.SetFloat("_Flash", flash);
        bubbleMat.SetFloat("_Sweep", sweep);
        bubbleMat.SetFloat("_Flicker", flicker);
        ripples.Apply(bubbleMat);
    }
}
