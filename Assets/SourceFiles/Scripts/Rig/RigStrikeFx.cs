using System.Collections;
using UnityEngine;

/// Visuals and feel for the sprint punch: a hot ribbon trail and glow on the striking fist, speed lines while the
/// dash commits, and on contact a flash, shock rings, sparks, a light pulse, camera shake, a synthesized thump and a
/// brief hit-stop. Everything is procedural (particle systems + one trail), so it needs no authored assets.
[DefaultExecutionOrder(12)]
public sealed class RigStrikeFx : MonoBehaviour
{
    public static RigStrikeFx For(GameObject owner)
    {
        var fx = owner.GetComponent<RigStrikeFx>();
        return fx != null ? fx : owner.AddComponent<RigStrikeFx>();
    }

    static readonly Color Cool = new Color(1f, 1f, 1f, .2f);   // neutral translucent white: no tint
    static readonly Color Hot = new Color(1f, 1f, 1f, .3f);
    static readonly Color Ember = new Color(.9f, .9f, .9f, .24f);

    PlayerCombat combat;
    TacticalCharacterAnimation pose;
    ParticleSystem flash, ring, groundRing, sparks, streaks, smear;
    TrailRenderer trail;
    Light pulse;
    float pulseLevel;
    Material spriteMat, ringMat, trailMat;
    Texture2D ringTex;
    static AudioClip thump;

    bool running;
    float runStart, dustClock, smearClock, streakClock;
    bool hitStopping;
    float hitStopPrev = 1f;

    public bool Running => running;

    void Awake()
    {
        combat = GetComponent<PlayerCombat>();
        pose = GetComponentInChildren<TacticalCharacterAnimation>(true);
    }

    RigLocomotion loco;
    bool isPlayer;
    float screenFlash;

    void OnEnable()
    {
        loco = GetComponent<RigLocomotion>();
        if (loco != null) loco.AirDashed += OnDashed;
        isPlayer = TryGetComponent(out Combatant c) && c.isPlayer;
    }

    void OnDisable()
    {
        if (loco != null) loco.AirDashed -= OnDashed;
        ReleaseHitStop();
    }

    void OnDestroy() => ReleaseHitStop();

    // Dash in any direction: a ring at the feet, wind lines streaming back and a puff of dust.
    void OnDashed(int index, Vector3 dir, bool snapped)
    {
        EnsureBuilt();
        dir.y = 0f;
        if (dir.sqrMagnitude < .01f) return;
        dir.Normalize();
        Vector3 feet = transform.position + Vector3.up * .06f;
        Emit(groundRing, feet, Vector3.zero, 2.6f, .38f, Cool);
        BallisticVfxPool.TraversalDust(transform.position, 1f);
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        for (int i = 0; i < 9; i++)
        {
            Vector3 pos = transform.position + Vector3.up * Random.Range(.2f, 1.6f) + side * Random.Range(-.7f, .7f) + dir * Random.Range(.1f, .9f);
            Emit(streaks, pos, -dir * Random.Range(10f, 18f), Random.Range(.035f, .075f), Random.Range(.14f, .26f), Cool);
        }
    }

    void OnGUI()
    {
        if (!isPlayer || screenFlash <= .01f) return;
        var old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, screenFlash * .12f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = old;
    }

    void ReleaseHitStop()
    {
        if (!hitStopping) return;
        hitStopping = false;
        Time.timeScale = hitStopPrev;
    }

    // ---- lifecycle ---------------------------------------------------------------------------------------------------
    void LateUpdate()
    {
        screenFlash = Mathf.MoveTowards(screenFlash, 0f, Time.unscaledDeltaTime * 4f);
        if (pulse != null && pulseLevel > 0f)
        {
            pulseLevel = Mathf.MoveTowards(pulseLevel, 0f, Time.unscaledDeltaTime * 30f);
            pulse.intensity = pulseLevel;
            pulse.enabled = pulseLevel > .02f;
        }
        if (combat == null) return;
        var melee = combat.Melee;
        bool punch = melee.Massive && melee.Active && !melee.InBoutStrike;
        if (punch && !running) Begin();
        else if (!punch && running) End();
        if (running) Tick(melee);
    }

    void EnsureBuilt()
    {
        if (flash != null) return;
        spriteMat = Translucent(RigShieldFx.NewShardMaterial(true));
        ringTex = BuildRingTexture();
        ringMat = Translucent(RigShieldFx.NewShardMaterial(true));
        ringMat.SetTexture("_MainTex", ringTex);
        trailMat = Translucent(RigShieldFx.NewShardMaterial(true));
        if (trailMat.HasProperty("_Mode")) trailMat.SetFloat("_Mode", 2f);

        flash = MakeSystem("StrikeFlash", spriteMat, ParticleSystemRenderMode.Billboard, 24, 0f);
        Curve(flash, 1f, 1.7f);
        smear = MakeSystem("StrikeSmear", spriteMat, ParticleSystemRenderMode.Billboard, 160, 0f);
        Curve(smear, 1f, .25f);
        ring = MakeSystem("StrikeRing", ringMat, ParticleSystemRenderMode.Billboard, 24, 0f);
        Curve(ring, .12f, 1f, true);
        groundRing = MakeSystem("StrikeGroundRing", ringMat, ParticleSystemRenderMode.HorizontalBillboard, 24, 0f);
        Curve(groundRing, .1f, 1f, true);
        sparks = MakeSystem("StrikeSparks", spriteMat, ParticleSystemRenderMode.Stretch, 220, .7f);
        Curve(sparks, 1f, .2f);
        var sr = sparks.GetComponent<ParticleSystemRenderer>();
        sr.lengthScale = 2.4f; sr.velocityScale = .045f;
        streaks = MakeSystem("StrikeStreaks", spriteMat, ParticleSystemRenderMode.Stretch, 200, 0f);
        Curve(streaks, 1f, .6f);
        var st = streaks.GetComponent<ParticleSystemRenderer>();
        st.lengthScale = 5f; st.velocityScale = .06f;

        var lightGo = new GameObject("StrikeLight");
        lightGo.transform.SetParent(transform, false);
        pulse = lightGo.AddComponent<Light>();
        pulse.type = LightType.Point;
        pulse.color = Color.white;
        pulse.range = 7f;
        pulse.shadows = LightShadows.None;
        pulse.enabled = false;
    }

    // Alpha-blended rather than additive, so the effect stays visible as translucent white over bright ground.
    static Material Translucent(Material m)
    {
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", 10f);
        return m;
    }

    ParticleSystem MakeSystem(string name, Material mat, ParticleSystemRenderMode mode, int max, float gravity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true; main.playOnAwake = false; main.maxParticles = max;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSpeed = 0f; main.startLifetime = .4f; main.startSize = .5f;
        main.gravityModifier = gravity;
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = mode;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(.7f, 0f), new GradientAlphaKey(.4f, .35f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        ps.Play();
        return ps;
    }

    static void Curve(ParticleSystem ps, float from, float to, bool easeOut = false)
    {
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        AnimationCurve c = easeOut
            ? new AnimationCurve(new Keyframe(0f, from, 0f, 6f), new Keyframe(1f, to, 0f, 0f))
            : AnimationCurve.Linear(0f, from, 1f, to);
        sz.size = new ParticleSystem.MinMaxCurve(1f, c);
    }

    static Texture2D BuildRingTexture()
    {
        const int n = 96;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Strike ring", wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(n * .5f, n * .5f)) / (n * .5f);
                float band = Mathf.Exp(-Mathf.Pow((d - .84f) / .06f, 2f));      // thin bright rim
                float wash = Mathf.Clamp01(1f - d) * .05f;                      // faint inner glow
                float edge = Mathf.Clamp01((1f - d) * 14f);
                t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01((band + wash) * edge)));
            }
        t.Apply();
        return t;
    }

    // ---- the dash and the fist ---------------------------------------------------------------------------------------
    void Begin()
    {
        EnsureBuilt();
        running = true;
        runStart = Time.time;
        dustClock = smearClock = streakClock = 0f;
        AttachTrail(combat.Melee);
        Vector3 back = -combat.Melee.Heading;
        Vector3 feet = transform.position + Vector3.up * .06f;
        bool low = NearGround();
        if (low) Emit(groundRing, feet, Vector3.zero, 3.2f, .45f, Cool);
        Emit(flash, transform.position + Vector3.up * 1.0f + back * .5f, Vector3.zero, .9f, .14f, Cool);
        if (low) BallisticVfxPool.TraversalDust(transform.position, 1.3f);
        else Emit(ring, transform.position + Vector3.up * 1.0f + back * .3f, Vector3.zero, 3.2f, .3f, Cool);
        var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
        if (cam != null && combat.TryGetComponent(out Combatant c) && c.isPlayer) cam.AddShake(.14f);
    }

    Transform StrikeBone(RigMelee melee)
    {
        if (pose == null || melee.Style == RigDashStyle.None) return null;
        switch (melee.Limb)
        {
            case StrikeLimb.RightLeg: return pose.RightFootBone;
            case StrikeLimb.LeftLeg: return melee.Style == RigDashStyle.Knee ? pose.LeftKneeBone : pose.LeftFootBone;
            case StrikeLimb.LeftArm: return pose.LeftHandBone;
            default: return melee.Style == RigDashStyle.Elbow ? pose.RightElbowBone : pose.RightHandBone;
        }
    }

    void AttachTrail(RigMelee melee)
    {
        Transform bone = null;
        Vector3 offset = new Vector3(0f, .09f, 0f);
        if (!melee.BladeStrike && !melee.GunStrike)   // blades carry their own trail; the gun is in hand
        {
            bone = StrikeBone(melee);
            var l = melee.Limb;
            if (l == StrikeLimb.RightLeg || l == StrikeLimb.LeftLeg) offset = new Vector3(0f, .12f, 0f);
        }
        if (bone == null) { if (trail != null) trail.emitting = false; return; }
        if (trail == null)
        {
            var go = new GameObject("StrikeTrail");
            go.transform.SetParent(bone, false);
            trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailMat;
            trail.time = .24f;
            trail.minVertexDistance = .03f;
            trail.alignment = LineAlignment.View;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, .26f), new Keyframe(.25f, .2f), new Keyframe(1f, 0f));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, .5f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(.32f, 0f), new GradientAlphaKey(.18f, .5f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = g;
        }
        if (trail.transform.parent != bone) trail.transform.SetParent(bone, false);
        trail.transform.localPosition = offset;
        trail.Clear();
        trail.emitting = true;
    }

    void Tick(RigMelee melee)
    {
        float t = melee.SampleTime, contact = melee.Contact;
        float charge = Mathf.Clamp01(t / Mathf.Max(.05f, contact));
        Vector3 heading = melee.Heading;
        Transform hand = StrikeBone(melee);
        bool bladeFx = melee.Style == RigDashStyle.None && combat.BladeDrawn && combat.Blade != null;

        if (hand != null || bladeFx)
        {
            // Fist glow builds through the wind-up and burns hottest as the arm snaps straight.
            Vector3 p = bladeFx ? combat.Blade.Tip : hand.position + hand.up * .09f;
            float size = Mathf.Lerp(.12f, .34f, charge * charge);
            smearClock -= Time.deltaTime;
            if (smearClock <= 0f)
            {
                smearClock = .014f;
                Color sc = Color.Lerp(Cool, Hot, charge);
                sc.a = .14f;
                Emit(smear, p, Vector3.zero, size, .14f, sc);
            }
            if (pulse != null && t < contact + .12f)
            {
                pulse.transform.position = p;
                pulseLevel = Mathf.Max(pulseLevel, Mathf.Lerp(.3f, 1.4f, charge));
                pulse.intensity = pulseLevel;
                pulse.enabled = true;
            }
        }

        // Wind lines streaming past the body while the dash commits.
        if (t < contact + .08f)
        {
            Vector3 center = transform.position + Vector3.up * 1.05f;
            streakClock -= Time.deltaTime;
            int lines = 0;
            while (streakClock <= 0f && lines < 4) { streakClock += .018f; lines++; }
            for (int i = 0; i < lines; i++)
            {
                Vector3 side = Vector3.Cross(Vector3.up, heading);
                Vector3 pos = center + heading * Random.Range(.4f, 2.4f) + side * Random.Range(-.9f, .9f) + Vector3.up * Random.Range(-.8f, .8f);
                Emit(streaks, pos, -heading * Random.Range(14f, 24f), Random.Range(.04f, .09f), Random.Range(.16f, .3f),
                    Color.Lerp(Cool, Color.white, Random.value * .6f));
            }
            dustClock -= Time.deltaTime;
            if (dustClock <= 0f && NearGround())
            {
                dustClock = .07f;
                BallisticVfxPool.TraversalDust(transform.position, .7f);
            }
        }
    }

    bool NearGround() => Physics.Raycast(transform.position + Vector3.up * .25f, Vector3.down, 1.1f, ~0, QueryTriggerInteraction.Ignore);

    void End()
    {
        running = false;
        if (trail != null) trail.emitting = false;
    }

    // ---- contact -----------------------------------------------------------------------------------------------------
    /// Landed on something: the full hit burst. `power` is the effective damage.
    public void Impact(Vector3 point, Vector3 heading, float power, bool player)
    {
        EnsureBuilt();
        float k = Mathf.Clamp(power / 200f, .7f, 1.8f);
        Vector3 view = Camera.main != null ? (Camera.main.transform.position - point).normalized : -heading;
        Vector3 spawn = point + view * .12f;

        Emit(flash, spawn, Vector3.zero, .9f * k, .1f, Cool);
        Emit(flash, spawn, Vector3.zero, .55f * k, .16f, Cool);
        Emit(ring, spawn, Vector3.zero, 4.6f * k, .34f, Cool);
        Emit(ring, spawn, Vector3.zero, 2.8f * k, .22f, Hot);
        if (Physics.Raycast(point + Vector3.up * .3f, Vector3.down, out var floor, 2.2f, ~0, QueryTriggerInteraction.Ignore))
        {
            Emit(groundRing, floor.point + floor.normal * .05f, Vector3.zero, 5.5f * k, .5f, Cool);
            BallisticVfxPool.TraversalDust(floor.point, 1.4f * k);
        }

        // Radial spark burst thrown mostly along the punch.
        int n = Mathf.RoundToInt(38 * k);
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = (heading * Random.Range(.2f, 1f) + Random.onUnitSphere * Random.Range(.5f, 1.1f)).normalized;
            Color c = Random.value < .3f ? Ember : Random.value < .5f ? Hot : Cool;
            Emit(sparks, point, dir * Random.Range(5f, 17f), Random.Range(.035f, .08f), Random.Range(.22f, .5f), c);
        }
        for (int i = 0; i < 10; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            Emit(streaks, point + dir * .15f, dir * Random.Range(10f, 22f), Random.Range(.05f, .1f), Random.Range(.12f, .22f), Hot);
        }

        if (pulse != null)
        {
            pulse.transform.position = spawn;
            pulseLevel = 1.4f * k;
            pulse.intensity = pulseLevel;
            pulse.enabled = true;
        }
        RigShieldFx.PlayAt(Thump(), point, .95f, Random.Range(.94f, 1.04f));

        if (player)
        {
            var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
            if (cam != null) cam.AddShake(.62f);
            HitStop(.085f);
        }
    }

    /// Contact frame with nothing in reach: still a violent air-pop at the fist so the swing reads.
    public void Whiff(Vector3 point, Vector3 heading)
    {
        EnsureBuilt();
        Emit(ring, point, Vector3.zero, 2.6f, .26f, Cool);
        Emit(flash, point, Vector3.zero, .8f, .12f, Cool);
        for (int i = 0; i < 12; i++)
        {
            Vector3 dir = (heading + Random.onUnitSphere * .6f).normalized;
            Emit(sparks, point, dir * Random.Range(4f, 11f), Random.Range(.03f, .06f), Random.Range(.18f, .34f), Cool);
        }
        RigShieldFx.PlayAt(Thump(), point, .45f, 1.35f);
    }

    /// A blow landing on a raised guard: a small ring and a fan of sparks across the guard, a dull thump.
    public static void BlockHit(Vector3 point, Vector3 heading, float k, bool player, GameObject owner)
    {
        var fx = For(owner);
        fx.BlockBurst(point, heading, k, player);
    }

    void BlockBurst(Vector3 point, Vector3 heading, float k, bool player)
    {
        EnsureBuilt();
        Vector3 view = Camera.main != null ? (Camera.main.transform.position - point).normalized : -heading;
        Vector3 spawn = point + view * .1f;
        Emit(flash, spawn, Vector3.zero, .6f * k, .09f, Cool);
        Emit(ring, spawn, Vector3.zero, 2.4f * k, .26f, Cool);
        Emit(ring, spawn, Vector3.zero, 1.5f * k, .18f, Hot);
        Vector3 side = Vector3.Cross(Vector3.up, heading).normalized;
        int n = Mathf.RoundToInt(18 * k);
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = (side * Random.Range(-1f, 1f) + Vector3.up * Random.Range(-.5f, 1f) - heading * Random.Range(0f, .5f)).normalized;
            Emit(sparks, spawn, dir * Random.Range(4f, 13f), Random.Range(.03f, .06f), Random.Range(.16f, .34f), Random.value < .3f ? Ember : Cool);
        }
        if (pulse != null)
        {
            pulse.transform.position = spawn;
            pulseLevel = Mathf.Max(pulseLevel, 1.1f * k);
            pulse.intensity = pulseLevel;
            pulse.enabled = true;
        }
        RigShieldFx.PlayAt(Thump(), spawn, .5f, 1.15f);
        if (player)
        {
            var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
            if (cam != null) cam.AddShake(.3f * k);
            HitStop(.045f);
        }
    }

    /// Two strikes met mid-dash (Zone of the Enders style): a blinding burst at the meeting point, expanding rings,
    /// a spray of sparks, a heavy thump, a freeze-frame that eases back into slow motion, and both fighters recoil.
    public static void Clash(Vector3 mid, Vector3 axis, int count, Combatant a, Combatant b)
    {
        var fx = For(a.gameObject);
        fx.ClashBurst(mid, axis, count, a.isPlayer || b.isPlayer);
        if (a.isPlayer) fx.screenFlash = 1f;
        if (b.isPlayer) For(b.gameObject).screenFlash = 1f;
    }

    void ClashBurst(Vector3 mid, Vector3 axis, int count, bool playerInvolved)
    {
        EnsureBuilt();
        float k = 1f + Mathf.Min(count - 1, 3) * .25f;
        Emit(flash, mid, Vector3.zero, 1.8f * k, .14f, Cool);
        Emit(flash, mid, Vector3.zero, 1.2f * k, .24f, Cool);
        Emit(ring, mid, Vector3.zero, 7.5f * k, .42f, Hot);
        Emit(ring, mid, Vector3.zero, 4.6f * k, .3f, Cool);
        Emit(ring, mid, Vector3.zero, 11f * k, .6f, Cool);
        if (Physics.Raycast(mid + Vector3.up * .3f, Vector3.down, out var floor, 3f, ~0, QueryTriggerInteraction.Ignore))
        {
            Emit(groundRing, floor.point + floor.normal * .05f, Vector3.zero, 10f * k, .6f, Cool);
            BallisticVfxPool.TraversalDust(floor.point, 1.8f * k);
        }
        Vector3 side = Vector3.Cross(Vector3.up, axis).normalized;
        int n = Mathf.RoundToInt(70 * k);
        for (int i = 0; i < n; i++)
        {
            // Sparks fan out across the meeting plane, like a blade-lock spray.
            Vector3 dir = (side * Random.Range(-1f, 1f) + Vector3.up * Random.Range(-.6f, 1f) + axis * Random.Range(-.25f, .25f)).normalized;
            Emit(sparks, mid, dir * Random.Range(6f, 24f), Random.Range(.03f, .08f), Random.Range(.25f, .6f), Random.value < .35f ? Ember : Random.value < .5f ? Hot : Cool);
        }
        for (int i = 0; i < 26; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            Emit(streaks, mid + dir * .2f, dir * Random.Range(12f, 28f), Random.Range(.05f, .11f), Random.Range(.12f, .26f), Hot);
        }
        if (pulse != null)
        {
            pulse.transform.position = mid;
            pulseLevel = 2.6f * k;
            pulse.intensity = pulseLevel;
            pulse.enabled = true;
        }
        RigShieldFx.PlayAt(Thump(), mid, 1f, .82f);
        RigShieldFx.PlayAt(Thump(), mid, .7f, 1.25f);
        if (playerInvolved)
        {
            var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
            if (cam != null) cam.AddShake(.95f);
            TimeBeat(.15f, .03f, .45f);
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------
    static void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life, Color color)
    {
        var ep = new ParticleSystem.EmitParams
        {
            position = pos, velocity = vel, startSize = size, startLifetime = life, startColor = color
        };
        ps.Emit(ep, 1);
    }

    void HitStop(float seconds) => TimeBeat(seconds, .05f, 0f);

    /// Freeze-frame then ease back: `hold` real seconds at `scale`, then `ramp` seconds back to normal.
    void TimeBeat(float hold, float scale, float ramp)
    {
        if (hitStopping || Time.timeScale < .5f || Time.timeScale > 1.01f) return;
        StartCoroutine(BeatRoutine(hold, scale, ramp));
    }

    IEnumerator BeatRoutine(float hold, float scale, float ramp)
    {
        hitStopping = true;
        hitStopPrev = Time.timeScale;
        Time.timeScale = scale;
        yield return new WaitForSecondsRealtime(hold);
        for (float t = 0f; t < ramp; t += Time.unscaledDeltaTime)
        {
            Time.timeScale = Mathf.Lerp(scale, hitStopPrev, Mathf.SmoothStep(0f, 1f, t / ramp));
            yield return null;
        }
        ReleaseHitStop();
    }

    static AudioClip Thump()
    {
        if (thump != null) return thump;
        const int rate = 44100;
        int n = Mathf.CeilToInt(.42f * rate);
        var data = new float[n];
        float phase = 0f;
        var rng = new System.Random(7);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = Mathf.Lerp(150f, 38f, Mathf.Clamp01(t / .18f));
            phase += 2f * Mathf.PI * freq / rate;
            float body = Mathf.Sin(phase) * Mathf.Exp(-t * 9f);
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (noise - lp) * .22f;
            float crack = lp * Mathf.Exp(-t * 38f) * 1.2f;
            float tail = Mathf.Sin(phase * .5f) * Mathf.Exp(-t * 6f) * .35f;
            data[i] = Mathf.Clamp(body * 1.1f + crack + tail, -1f, 1f);
        }
        thump = AudioClip.Create("Sprint punch thump", n, 1, rate, false);
        thump.SetData(data, 0);
        return thump;
    }
}
