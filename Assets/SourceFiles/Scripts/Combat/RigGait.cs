using System;
using UnityEngine;

/// Procedural, distance-locked gait for free Rig movement (jog, sprint, slide-out and settling at rest).
///
/// The authored locomotion clips cannot cover a 6 to 18.5 m/s speed range, so feet slid and the arms stayed frozen in the
/// guard pose. This solver runs after the Animator and the baked combat overlays and takes over the legs, pelvis, torso
/// lean and (when unarmed) the arms:
///   * Moving: each foot follows a stance / swing trajectory whose stance sweep equals the ground the body covers in that
///     time, so a planted foot does not slide. Cadence, stride, duty factor, knee lift, lean and arm drive all follow speed.
///   * At rest: feet are world-locked. When the body drifts or turns far enough from a planted foot, the other foot stays put
///     and that foot takes a short step to the animated stance, which gives real turn-in-place and settle steps.
///   * Slide-out: when RigLocomotion starts a slide the pelvis drops, one leg reaches forward on its heel, the other folds
///     under, the torso leans back, the arms spread for balance, and the ground throws dust.
/// Everything is blended by Weight, so handing control back to the Animator (airborne, aiming, cover) never pops.
internal sealed class RigGait
{
    public struct Bones
    {
        public Transform root, hips, spine, chest, neck, head;
        public Transform lUpLeg, lLowLeg, lFoot, lToes, rUpLeg, rLowLeg, rFoot, rToes;
        public Transform lUpArm, lLowArm, lHand, rUpArm, rLowArm, rHand;
    }

    public struct Frame
    {
        public float dt;
        public bool active;          // grounded, free movement, nothing else owns the legs
        public bool driveArms;       // unarmed: arms swing; otherwise another system owns them
        public Vector3 planarVelocity;
        public bool facingLock;      // locked on: the body faces a target, so travel is often sideways or backwards
        public bool sliding;
        public float slideProgress;
        public Vector3 localAcceleration;
        public float turnRate;       // deg/s of the root yaw
        public float maxSpeed;
    }

    sealed class Leg
    {
        public Transform up, low, foot, toes;
        public float side;           // -1 left, +1 right
        public float phaseOffset;
        public float l1, l2;
        public bool plantValid, stepping, lastValid;
        public Vector3 plantPos, stepFrom, stepTo, lastOut;
        public Quaternion plantRot;
        public float stepT, stepDur, groundOff, prevPhase = -1f;
        public Collider groundCollider;
        public Vector3 toeLocal;               // toe offset in the foot bone's local space (constant)
        public Vector3 animPos;                // animated ankle this frame, before this solver touches anything
        public Quaternion animRot;
    }

    readonly Leg left = new Leg { side = -1f, phaseOffset = 0f };
    readonly Leg right = new Leg { side = 1f, phaseOffset = 0.5f };
    Bones b;
    bool bound;
    readonly PhysicsHitBuffer casts = new();

    public float Weight { get; private set; }
    public float ArmWeight { get; private set; }
    public float SlideWeight { get; private set; }
    public float Phase => phase;
    /// Called when a foot touches down while moving: (world position, speed).
    public Action<Vector3, float> FootStrike;
    /// Called while the slide is throwing dust: (world position, speed, ground collider).
    public Action<Vector3, float, Collider> SlideDust;

    float phase, sSpeed, sLean;
    Vector3 dirSmooth = Vector3.forward;
    float slideLead, slideT;
    bool wasSliding;
    float nextDust;
    float standHipH = -1f;

    const float AnkleHeight = 0.095f;

    public void Bind(Bones bones)
    {
        b = bones;
        left.up = b.lUpLeg; left.low = b.lLowLeg; left.foot = b.lFoot; left.toes = b.lToes;
        right.up = b.rUpLeg; right.low = b.rLowLeg; right.foot = b.rFoot; right.toes = b.rToes;
        bound = b.root && b.hips && b.spine && b.chest
                && left.up && left.low && left.foot && right.up && right.low && right.foot;
        if (!bound) return;
        left.toeLocal = left.toes ? Quaternion.Inverse(left.foot.rotation) * (left.toes.position - left.foot.position) : Vector3.forward * 0.12f;
        right.toeLocal = right.toes ? Quaternion.Inverse(right.foot.rotation) * (right.toes.position - right.foot.position) : Vector3.forward * 0.12f;
        left.l1 = Vector3.Distance(left.up.position, left.low.position);
        left.l2 = Vector3.Distance(left.low.position, left.foot.position);
        right.l1 = Vector3.Distance(right.up.position, right.low.position);
        right.l2 = Vector3.Distance(right.low.position, right.foot.position);
    }

    public void Reset()
    {
        Weight = ArmWeight = SlideWeight = 0f;
        left.plantValid = right.plantValid = left.lastValid = right.lastValid = false;
        left.stepping = right.stepping = false;
        left.prevPhase = right.prevPhase = -1f;
        sSpeed = sLean = 0f;
        wasSliding = false;
    }

    // ---- gait curves --------------------------------------------------------------------------------------------------
    static float Curve(float v, float v0, float a0, float v1, float a1, float v2, float a2, float v3, float a3, float v4, float a4)
    {
        if (v <= v0) return a0;
        if (v <= v1) return Mathf.Lerp(a0, a1, Mathf.InverseLerp(v0, v1, v));
        if (v <= v2) return Mathf.Lerp(a1, a2, Mathf.InverseLerp(v1, v2, v));
        if (v <= v3) return Mathf.Lerp(a2, a3, Mathf.InverseLerp(v2, v3, v));
        if (v <= v4) return Mathf.Lerp(a3, a4, Mathf.InverseLerp(v3, v4, v));
        return a4;
    }
    // speed (m/s) -> value. Keys sit at walk, brisk walk, jog, run and full sprint.
    static float Cadence(float v) => Curve(v, 0.3f, 0.55f, 1.5f, 0.95f, 3f, 1.4f, 6f, 1.95f, 18.5f, 3.1f);
    static float Duty(float v) => Curve(v, 1.5f, 0.62f, 3f, 0.52f, 6f, 0.42f, 12f, 0.31f, 18.5f, 0.24f);
    static float Lift(float v) => Curve(v, 1.5f, 0.07f, 3f, 0.15f, 6f, 0.24f, 12f, 0.38f, 18.5f, 0.46f);
    static float ArmSwing(float v) => Curve(v, 0.5f, 8f, 1.5f, 18f, 6f, 32f, 12f, 40f, 18.5f, 44f);
    static float ElbowBend(float v) => Curve(v, 0.5f, 14f, 1.5f, 24f, 6f, 70f, 12f, 80f, 18.5f, 86f);
    static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

    // ---- main ---------------------------------------------------------------------------------------------------------
    public void Apply(in Frame f)
    {
        if (!bound) return;
        float dt = Mathf.Clamp(f.dt, 0.0005f, 0.05f);
        float targetW = f.active ? 1f : 0f;
        Weight = Mathf.MoveTowards(Weight, targetW, dt * (targetW > Weight ? 9f : 7f));
        float armTarget = f.active && f.driveArms ? Smooth(Mathf.InverseLerp(0.35f, 1.3f, f.planarVelocity.magnitude)) : 0f;
        ArmWeight = Mathf.MoveTowards(ArmWeight, armTarget, dt * 9f);
        if (Weight < 0.003f)
        {
            Weight = 0f; ArmWeight = 0f; SlideWeight = 0f;
            left.plantValid = right.plantValid = false;
            left.lastValid = right.lastValid = false;
            left.stepping = right.stepping = false;
            left.prevPhase = right.prevPhase = -1f;
            wasSliding = false;
            return;
        }

        left.animPos = left.foot.position; left.animRot = left.foot.rotation;
        right.animPos = right.foot.position; right.animRot = right.foot.rotation;
        Transform root = b.root;
        Vector3 rootPos = root.position;
        Vector3 fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;
        Vector3 rgt = Vector3.Cross(Vector3.up, fwd);
        Vector3 vel = f.planarVelocity; vel.y = 0f;
        float speed = vel.magnitude;
        sSpeed = Mathf.Lerp(sSpeed, speed, 1f - Mathf.Exp(-16f * dt));
        float spd = sSpeed;
        float maxSpeed = Mathf.Max(8f, f.maxSpeed);
        float speedNorm = Mathf.Clamp01(spd / maxSpeed);

        // Travel direction (the stance foot sweeps against it). Smoothed so a reversal does not flip the legs.
        if (speed > 0.3f)
            dirSmooth = Vector3.Slerp(dirSmooth, vel / speed, 1f - Mathf.Exp(-18f * dt));
        else
            dirSmooth = Vector3.Slerp(dirSmooth, fwd, 1f - Mathf.Exp(-6f * dt));
        Vector3 dir = Vector3.ProjectOnPlane(dirSmooth, Vector3.up).normalized;
        if (dir.sqrMagnitude < 0.5f) dir = fwd;

        float gaitMix = Smooth(Mathf.InverseLerp(0.3f, 0.95f, spd));   // 0 = planted stance, 1 = full gait

        // Slide state.
        if (f.sliding && !wasSliding) BeginSlide(dir);
        wasSliding = f.sliding;
        float slideTarget = f.sliding ? Mathf.Clamp01(Mathf.InverseLerp(2.4f, 6.8f, spd)) : 0f;
        SlideWeight = Mathf.MoveTowards(SlideWeight, slideTarget, dt * (slideTarget > SlideWeight ? 8f : 3.4f));
        float sw = Smooth(SlideWeight);
        if (f.sliding) slideT += dt;

        // Gait clock: advance by speed-matched cadence. The cadence rises with speed so the stance sweep (v * duty / cadence)
        // stays within what a leg can reach; that keeps the planted foot locked to the ground.
        float duty = Duty(spd);
        float legScale = Mathf.Max(0.6f, (left.l1 + left.l2) / 0.9f);
        float maxSweep = 1.25f * legScale;
        float cadence = Mathf.Max(Cadence(spd), spd * duty / maxSweep);
        cadence = Mathf.Min(cadence, 3.7f);
        if (spd > 0.3f) phase = Mathf.Repeat(phase + cadence * dt, 1f);
        float sweep = Mathf.Min(spd * duty / Mathf.Max(0.2f, cadence), maxSweep);
        float lift = Lift(spd) * legScale;

        // Lean, bank and the pelvis motion that goes with the stride.
        float leanTarget = Mathf.Lerp(2f, 24f, Mathf.Pow(speedNorm, 0.8f)) * Smooth(spd / 2.5f)
                         + Mathf.Clamp(f.localAcceleration.z * 0.22f, -7f, 9f) * Smooth(spd / 2f);
        if (f.facingLock && speed > 0.3f)
        {
            // Strafing or backpedalling: only the part of the motion toward the target tips the body forward.
            float ahead = Mathf.Max(0f, Vector3.Dot(vel / speed, fwd));
            leanTarget *= Mathf.Lerp(0.3f, 1f, ahead);
        }
        sLean = Mathf.Lerp(sLean, leanTarget, 1f - Mathf.Exp(-9f * dt));
        float lean = sLean * (1f - sw) * Weight - 15f * sw * Weight;
        float cyc = phase * Mathf.PI * 2f;
        float strideAmp = Smooth(spd / 3f);
        float pelvisYaw = Mathf.Lerp(3f, 12f, speedNorm) * Mathf.Cos(cyc) * strideAmp * (1f - sw);
        float pelvisRoll = -Mathf.Lerp(1.5f, 4.5f, speedNorm) * Mathf.Cos(cyc - duty * Mathf.PI) * strideAmp * (1f - sw);
        float bob = Mathf.Lerp(0.012f, 0.085f, Mathf.Pow(speedNorm, 0.7f)) * strideAmp;
        float bobDrop = bob * 0.5f * (1f + Mathf.Cos(cyc * 2f - duty * Mathf.PI * 2f)) * (1f - sw);

        ApplyTorso(root, fwd, rgt, lean, pelvisYaw, pelvisRoll, f.turnRate, speedNorm, sw);
        PlaceHips(rootPos, rgt, speedNorm, bobDrop, sw, strideAmp, cyc, duty, Mathf.Max(gaitMix, sw));

        // Legs.
        Vector3 hipsFlat = rootPos;
        UpdateLeg(left, f, dt, rootPos, fwd, rgt, dir, gaitMix, sw, duty, sweep, lift, spd, speedNorm);
        UpdateLeg(right, f, dt, rootPos, fwd, rgt, dir, gaitMix, sw, duty, sweep, lift, spd, speedNorm);

        // Arms.
        if (ArmWeight > 0.003f) ApplyArms(root, fwd, rgt, spd, speedNorm, cyc, sw, lean);

        if (f.sliding && SlideWeight > 0.35f && Time.time >= nextDust)
        {
            nextDust = Time.time + Mathf.Lerp(0.16f, 0.06f, Mathf.Clamp01(spd / 14f));
            var lead = slideLead > 0f ? right : left;
            var trail = lead == left ? right : left;
            SlideDust?.Invoke(lead.foot.position, spd, lead.groundCollider);
            if (spd > 5f) SlideDust?.Invoke(trail.foot.position, spd * 0.7f, trail.groundCollider);
        }
    }

    void BeginSlide(Vector3 dir)
    {
        slideT = 0f;
        // Lead with whichever foot is already ahead.
        float l = Vector3.Dot(left.foot.position - b.root.position, dir);
        float r = Vector3.Dot(right.foot.position - b.root.position, dir);
        slideLead = r >= l ? 1f : -1f;
    }

    // ---- torso --------------------------------------------------------------------------------------------------------
    static void Rotate(Transform t, float deg, Vector3 axis)
    {
        if (t == null || Mathf.Abs(deg) < 0.01f) return;
        t.rotation = Quaternion.AngleAxis(deg, axis) * t.rotation;
    }

    void ApplyTorso(Transform root, Vector3 fwd, Vector3 rgt, float lean, float pelvisYaw, float pelvisRoll,
                    float turnRate, float speedNorm, float sw)
    {
        float w = Weight;
        // Positive pitch about +right tips the body forward.
        Rotate(b.hips, lean * 0.22f, rgt);
        Rotate(b.spine, lean * 0.38f, rgt);
        Rotate(b.chest, lean * 0.40f, rgt);
        // Head stays up and looks ahead.
        Rotate(b.neck, -lean * 0.45f, rgt);
        Rotate(b.head, -lean * 0.28f, rgt);

        Rotate(b.hips, pelvisYaw * w, Vector3.up);
        Rotate(b.spine, -pelvisYaw * 0.55f * w, Vector3.up);
        Rotate(b.chest, -pelvisYaw * 0.65f * w, Vector3.up);
        Rotate(b.head, pelvisYaw * 0.5f * w, Vector3.up);

        Rotate(b.hips, pelvisRoll * w, fwd);
        Rotate(b.spine, -pelvisRoll * 0.55f * w, fwd);
        Rotate(b.chest, -pelvisRoll * 0.50f * w, fwd);
        Rotate(b.head, -pelvisRoll * 0.30f * w, fwd);

        // Corner banking: the body leans into the turn in proportion to how hard the heading is changing.
        float bank = Mathf.Clamp(-turnRate * 0.028f, -14f, 14f) * speedNorm * (1f - sw) * w;
        Rotate(b.hips, bank * 0.35f, fwd);
        Rotate(b.spine, bank * 0.4f, fwd);
        Rotate(b.chest, bank * 0.3f, fwd);
        Rotate(b.head, -bank * 0.6f, fwd);
    }

    void PlaceHips(Vector3 rootPos, Vector3 rgt, float speedNorm, float bobDrop, float sw, float strideAmp, float cyc, float duty, float hipW)
    {
        float legLen = (left.l1 + left.l2 + right.l1 + right.l2) * 0.5f;
        float reach = Mathf.Lerp(0.985f, 0.915f, speedNorm * strideAmp);
        reach = Mathf.Lerp(reach, 0.64f, sw);                             // slide: sit down on the trailing leg
        float desired = AnkleHeight + legLen * reach - bobDrop;
        float groundY = rootPos.y + 0.5f * (left.groundOff + right.groundOff);
        float current = 0.5f * (left.up.position.y + right.up.position.y);
        float delta = (groundY + desired) - current;
        // A second-order feel: never snap more than a few cm per frame while the stance is changing.
        b.hips.position += Vector3.up * (delta * Weight * hipW);
        // Weight shifts over the stance leg.
        float sway = -Mathf.Cos(cyc - duty * Mathf.PI) * 0.022f * Smooth(speedNorm * 4f) * (1f - sw);
        b.hips.position += rgt * (sway * Weight * hipW);
    }

    // ---- legs ---------------------------------------------------------------------------------------------------------
    void UpdateLeg(Leg leg, in Frame f, float dt, Vector3 rootPos, Vector3 fwd, Vector3 rgt, Vector3 dir,
                   float gaitMix, float sw, float duty, float sweep, float lift, float spd, float speedNorm)
    {
        Vector3 animPos = leg.animPos;
        Quaternion animRot = leg.animRot;

        // --- foot-locked stance (rest, turn-in-place, settling) ---
        Vector3 ideal = animPos;
        if (!leg.plantValid)
        {
            leg.plantPos = leg.lastValid ? leg.lastOut : animPos;
            leg.plantRot = animRot;
            leg.plantValid = true;
            leg.stepping = false;
        }
        Vector3 idlePos;
        Quaternion idleRot;
        var other = leg == left ? right : left;
        if (!leg.stepping)
        {
            Vector3 err = ideal - leg.plantPos; err.y = 0f;
            float yawErr = Mathf.DeltaAngle(FootYaw(leg, leg.plantRot), FootYaw(leg, animRot));
            bool need = err.magnitude > 0.30f || Mathf.Abs(yawErr) > 42f;
            if (need && !other.stepping && gaitMix < 0.5f)
            {
                leg.stepping = true;
                leg.stepT = 0f;
                leg.stepFrom = leg.plantPos;
                leg.stepTo = ideal + (err.sqrMagnitude > 1e-4f ? err.normalized * 0.06f : Vector3.zero);
                leg.stepDur = Mathf.Lerp(0.26f, 0.16f, Mathf.Clamp01(err.magnitude / 0.8f));
            }
        }
        if (leg.stepping)
        {
            leg.stepT += dt / Mathf.Max(0.08f, leg.stepDur);
            float t = Smooth(leg.stepT);
            idlePos = Vector3.Lerp(leg.stepFrom, leg.stepTo, t);
            idlePos.y += 0.09f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(leg.stepT));
            idleRot = Quaternion.Slerp(leg.plantRot, animRot, t);
            if (leg.stepT >= 1f)
            {
                leg.plantPos = leg.stepTo; leg.plantRot = animRot; leg.stepping = false;
                idlePos = leg.plantPos; idleRot = animRot;
            }
        }
        else { idlePos = leg.plantPos; idleRot = leg.plantRot; }

        // --- gait ---
        float p = Mathf.Repeat(phase + leg.phaseOffset, 1f);
        if (leg.prevPhase >= 0f && p < leg.prevPhase && spd > 1.4f && gaitMix > 0.5f)
            FootStrike?.Invoke(leg.foot.position, spd);
        leg.prevPhase = p;
        float along, liftNow, toePitch;
        if (p < duty)
        {
            float s = p / duty;
            along = (0.5f - s) * sweep;
            liftNow = 0.045f * Smooth((s - 0.78f) / 0.22f);                         // heel peels away at toe-off
            toePitch = s < 0.4f ? Mathf.Lerp(-0.28f, 0f, Smooth(s / 0.4f))
                     : s < 0.7f ? 0f : Mathf.Lerp(0f, 0.65f, Smooth((s - 0.7f) / 0.3f));
        }
        else
        {
            float u = (p - duty) / (1f - duty);
            float e = u * u * (3f - 2f * u);
            e = Mathf.Lerp(u, e, 0.7f);
            along = -sweep * 0.5f + sweep * e;
            liftNow = lift * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.85f)), 0.9f);
            toePitch = u < 0.5f ? Mathf.Lerp(0.65f, 0.9f, u * 2f) : Mathf.Lerp(0.9f, -0.28f, Smooth((u - 0.5f) * 2f));
        }
        float lateral = leg.side * Mathf.Lerp(0.105f, 0.065f, speedNorm);
        Vector3 gaitPos = rootPos + dir * (along - 0.02f - 0.05f * speedNorm) + rgt * lateral;
        float gOff = SampleGround(leg, gaitPos, rootPos);
        gaitPos.y = rootPos.y + gOff + AnkleHeight + liftNow;

        // --- slide ---
        Vector3 slidePos = gaitPos;
        float slidePitch = 0f;
        Vector3 pole;
        if (sw > 0.001f)
        {
            bool lead = leg.side * slideLead > 0f;
            Vector3 flatDir = dir;
            if (lead)
            {
                float legLen = leg.l1 + leg.l2;
                float hipH = AnkleHeight + legLen * 0.64f - (AnkleHeight + 0.03f);
                float canReach = Mathf.Sqrt(Mathf.Max(0.01f, legLen * legLen * 0.94f - hipH * hipH));
                float reachLead = Mathf.Min(canReach, Mathf.Lerp(0.82f, 0.64f, Mathf.Clamp01(slideT / 0.8f)));
                slidePos = rootPos + flatDir * reachLead + rgt * (leg.side * 0.11f);
                slidePos.y = rootPos.y + leg.groundOff + AnkleHeight + 0.03f;
                slidePitch = -0.6f;                                                    // toes up, heel dug in
            }
            else
            {
                slidePos = rootPos - flatDir * 0.18f + rgt * (leg.side * 0.22f);
                slidePos.y = rootPos.y + leg.groundOff + AnkleHeight + 0.15f;
                slidePitch = 0.5f;
            }
            pole = lead ? flatDir + rgt * (leg.side * 0.1f) : (rgt * leg.side * 0.9f + flatDir * 0.25f);
        }
        else pole = fwd + rgt * (leg.side * 0.12f);

        // --- mix ---
        Vector3 moving = Vector3.Lerp(idlePos, gaitPos, gaitMix);
        Vector3 target = Vector3.Lerp(moving, slidePos, sw);
        float pitch = Mathf.Lerp(0f, toePitch, gaitMix);
        pitch = Mathf.Lerp(pitch, slidePitch, sw);
        // Plant on the ground the foot actually stands on while locked.
        float lockGround = SampleGround(leg, idlePos, rootPos);
        target.y = Mathf.Lerp(Mathf.Max(idlePos.y, rootPos.y + lockGround + AnkleHeight - 0.02f), target.y, gaitMix);
        if (gaitMix < 0.999f && sw < 0.001f && !leg.stepping) target.y = Mathf.Max(target.y, rootPos.y + lockGround + AnkleHeight);
        leg.lastOut = target;
        leg.lastValid = true;
        if (gaitMix > 0.995f) leg.plantValid = false;

        Vector3 solved = Vector3.Lerp(animPos, target, Weight);
        Quaternion savedRot = Quaternion.Slerp(animRot, idleRot, Weight * (1f - gaitMix));
        SolveLeg(leg, solved, savedRot, pole, pitch, fwd, rgt, Weight, gaitMix, sw);
    }

    static float FootYaw(Leg leg, Quaternion rot)
    {
        Vector3 toeDir = rot * leg.toeLocal;
        toeDir.y = 0f;
        return toeDir.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(toeDir.x, toeDir.z) * Mathf.Rad2Deg;
    }

    float SampleGround(Leg leg, Vector3 at, Vector3 rootPos)
    {
        float target = 0f;
        var hits = casts.Ray(new Vector3(at.x, rootPos.y + 0.7f, at.z), Vector3.down, 1.5f, ~0);
        float best = float.MaxValue;
        Collider col = null;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.root == b.root.root) continue;
            if (h.normal.y < 0.55f) continue;
            if (h.distance < best) { best = h.distance; target = h.point.y - rootPos.y; col = h.collider; }
        }
        if (col == null) target = leg.groundOff;
        else leg.groundCollider = col;
        target = Mathf.Clamp(target, -0.45f, 0.45f);
        leg.groundOff = Mathf.Lerp(leg.groundOff, target, 1f - Mathf.Exp(-18f * Time.deltaTime));
        return leg.groundOff;
    }

    /// Two-bone leg IK to an ankle target, then the foot is pitched about the ankle to the stride phase.
    void SolveLeg(Leg leg, Vector3 targetAnkle, Quaternion footRotation, Vector3 pole, float toePitch,
                  Vector3 fwd, Vector3 rgt, float weight, float gaitMix, float sw)
    {
        Vector3 a = leg.up.position;
        float l1 = leg.l1, l2 = leg.l2;
        Vector3 toT = targetAnkle - a;
        float dist = Mathf.Clamp(toT.magnitude, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.995f);
        Vector3 dirT = toT.sqrMagnitude > 1e-6f ? toT.normalized : Vector3.down;
        Vector3 pl = Vector3.ProjectOnPlane(pole, dirT);
        if (pl.sqrMagnitude < 1e-5f) pl = Vector3.ProjectOnPlane(fwd, dirT);
        pl.Normalize();
        float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
        Vector3 knee = a + (dirT * cosA + pl * sinA) * l1;

        Quaternion savedFoot = leg.foot.rotation;
        leg.up.rotation = Quaternion.FromToRotation((leg.low.position - a).normalized, (knee - a).normalized) * leg.up.rotation;
        Vector3 ankleNow = leg.foot.position;
        Vector3 end = a + dirT * dist;
        leg.low.rotation = Quaternion.FromToRotation((ankleNow - leg.low.position).normalized, (end - leg.low.position).normalized) * leg.low.rotation;

        // Foot: start from the supplied rotation and pitch the toes about the ankle.
        leg.foot.rotation = footRotation;
        if (leg.toes != null)
        {
            Vector3 flat = (fwd + rgt * (leg.side * 0.08f)).normalized;
            Vector3 want = (flat + Vector3.up * (-0.32f - toePitch)).normalized;
            Vector3 have = leg.toes.position - leg.foot.position;
            float lockToFlat = Mathf.Clamp01(gaitMix + sw);
            if (have.sqrMagnitude > 1e-6f)
            {
                Quaternion turn = Quaternion.FromToRotation(have.normalized, want);
                leg.foot.rotation = Quaternion.Slerp(Quaternion.identity, turn, lockToFlat) * leg.foot.rotation;
            }
        }
        leg.foot.rotation = Quaternion.Slerp(savedFoot, leg.foot.rotation, weight);
    }

    // ---- arms ---------------------------------------------------------------------------------------------------------
    internal static void PoseChain(Transform a, Transform bT, Transform c, Vector3 dirAB, Vector3 dirBC, float weight)
    {
        if (a == null || bT == null || c == null || weight <= 0.001f) return;
        Quaternion turn = Quaternion.FromToRotation(bT.position - a.position, dirAB);
        a.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * a.rotation;
        turn = Quaternion.FromToRotation(c.position - bT.position, dirBC);
        bT.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * bT.rotation;
    }

    void ApplyArms(Transform root, Vector3 fwd, Vector3 rgt, float spd, float speedNorm, float cyc, float sw, float lean)
    {
        float swing = ArmSwing(spd) * Smooth(spd / 1.2f);
        float bend = ElbowBend(spd);
        float baseFwd = Mathf.Lerp(4f, 8f, speedNorm);                  // elbows sit slightly ahead of the ribs
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Transform u = i == 0 ? b.lUpArm : b.rUpArm, l = i == 0 ? b.lLowArm : b.rLowArm, h = i == 0 ? b.lHand : b.rHand;
            // Arm opposite its own-side leg: the left arm drives forward as the right leg does.
            float phaseSign = side;                                      // left: -cos, right: +cos
            float swingNow = phaseSign * Mathf.Cos(cyc) * swing;
            float upperAngle = baseFwd + swingNow;                       // degrees forward of hanging straight down
            float flare = Mathf.Lerp(3f, 7f, speedNorm) + Mathf.Abs(Mathf.Sin(cyc)) * 2f;
            // Elbow flexes more as the hand comes back, like a pumping arm.
            float fwdness = swing > 0.5f ? swingNow / swing : 0f;      // +1 arm fully forward, -1 fully back
            float elbow = bend * (0.78f + 0.22f * fwdness);              // closed at the front, opens as the hand drives back
            Quaternion outward = Quaternion.AngleAxis(side * flare, fwd);
            Vector3 down = Vector3.down;
            Vector3 dirU = Quaternion.AngleAxis(-upperAngle, rgt) * (outward * down);
            Vector3 dirL = Quaternion.AngleAxis(-(upperAngle + elbow), rgt) * (Quaternion.AngleAxis(side * (flare * 0.4f - 5f * Mathf.Max(0f, fwdness)), fwd) * down);
            // Slide: spread the arms for balance, one slightly across the body.
            if (sw > 0.001f)
            {
                bool lead = side * slideLead > 0f;
                float spread = lead ? 58f : 74f;
                float fw = lead ? 38f : 14f;
                Vector3 sU = Quaternion.AngleAxis(-fw, rgt) * (Quaternion.AngleAxis(side * spread, fwd) * down);
                Vector3 sL = Quaternion.AngleAxis(-(fw + 36f), rgt) * (Quaternion.AngleAxis(side * (spread - 8f), fwd) * down);
                dirU = Vector3.Slerp(dirU, sU, sw);
                dirL = Vector3.Slerp(dirL, sL, sw);
            }
            PoseChain(u, l, h, dirU, dirL, ArmWeight);
        }
    }
}
