using UnityEngine;
using UnityEngine.InputSystem;

/// Lets the player pick up a nearby vehicle (Z) and throw it where they are looking (Z again). Thrown vehicles explode on
/// impact (VehicleBody) with massive area damage. Tanks and the armoured truck are too heavy (VehicleBody.liftable).
/// Drives the full-body pickup, overhead carry, and throw clips in RigHeavyObjectSet synchronized with the vehicle anchor.
public class CarGrabber : MonoBehaviour
{
    public enum Phase { Idle, PickingUp, Holding, Throwing }

    public float reach = 8f;
    public float throwSpeed = 38f;
    public float holdHeight = 2.56f;
    public float holdForward = 0.22f;

    public VehicleBody Held { get; private set; }
    public VehicleBody Candidate { get; private set; }
    public Phase CurrentPhase { get; private set; } = Phase.Idle;
    public float FacingYaw { get; private set; }
    public bool DrivesFacing => CurrentPhase == Phase.PickingUp || CurrentPhase == Phase.Throwing;
    public bool AnimActive => CurrentClip != null && PoseWeight > 0.001f;
    public AnimationClip CurrentClip { get; private set; }
    public float SampleTime { get; private set; }
    public float PoseWeight { get; private set; }
    public bool FullBodyLock => CurrentPhase == Phase.PickingUp || CurrentPhase == Phase.Throwing;

    Transform anchor;
    Combatant me;
    PlayerCombat combat;
    AudioSource audioSource;
    RigHeavyObjectSet set;
    float scanTimer;
    float phaseTime;
    bool grabTriggered;
    bool throwReleased;
    Vector3 grabStartPos;
    Quaternion grabStartRot = Quaternion.identity;
    Vector3 throwDir = Vector3.forward;

    void Awake()
    {
        me = GetComponent<Combatant>();
        combat = GetComponent<PlayerCombat>();
        audioSource = GetComponent<AudioSource>();
        set = Resources.Load<RigHeavyObjectSet>("HeavyLift/LargeObject");
        anchor = new GameObject("VehicleHoldAnchor").transform;
    }

    void OnDisable()
    {
        if (CurrentPhase != Phase.Idle)
        {
            CurrentPhase = Phase.Idle;
            PoseWeight = 0f;
            CurrentClip = null;
            combat?.SetExternalHolster(false);
        }
    }

    void OnDestroy()
    {
        if (anchor != null) Destroy(anchor.gameObject);
    }

    Vector3 AimForward()
    {
        var cam = Camera.main;
        return cam != null ? cam.transform.forward : transform.forward;
    }

    Vector3 FlatForward(Vector3 dir)
    {
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        return flat.sqrMagnitude > 0.001f ? flat.normalized : transform.forward;
    }

    public void Action() => Toggle(AimForward());

    void Update()
    {
        if (RigGamepad.Paused) return;
        if (set == null) set = Resources.Load<RigHeavyObjectSet>("HeavyLift/LargeObject");
        float dt = Time.deltaTime;
        Vector3 fwd = AimForward();
        Vector3 flat = FlatForward(fwd);

        if (Held != null && Held.mode != VehicleBody.Mode.Held) Held = null;

        // If the carried vehicle vanished or was destroyed externally, exit cleanly.
        if ((CurrentPhase == Phase.PickingUp || CurrentPhase == Phase.Holding) && Held == null)
        {
            CurrentPhase = Phase.Idle;
            combat?.SetExternalHolster(false);
        }

        scanTimer -= dt;
        if (Held == null && CurrentPhase == Phase.Idle && scanTimer <= 0f)
        {
            scanTimer = 0.1f;
            Candidate = FindCandidate(flat);
        }
        if (Held != null || CurrentPhase != Phase.Idle) Candidate = null;

        bool pressed = false;
        var kb = Keyboard.current;
        if (kb != null) pressed |= kb.zKey.wasPressedThisFrame;
        if (pressed && !RigGamepad.Captured && (!me || me.isPlayer)) Toggle(fwd);

        AdvancePhase(dt, flat);
    }

    void AdvancePhase(float dt, Vector3 flatAim)
    {
        float grabT = set != null ? set.GrabTime : 0.20f;
        float pickLen = set != null && set.pickup != null ? set.pickup.length : 0.60f;
        float carryLen = set != null && set.carry != null ? set.carry.length : 1.00f;
        float relT = set != null ? set.ReleaseTime : 0.28f;
        float throwLen = set != null && set.throwClip != null ? set.throwClip.length : 0.65f;

        switch (CurrentPhase)
        {
            case Phase.Idle:
                PoseWeight = Mathf.MoveTowards(PoseWeight, 0f, dt * 8f);
                if (PoseWeight <= 0.001f) CurrentClip = null;
                anchor.position = transform.position + Vector3.up * holdHeight + flatAim * holdForward;
                anchor.rotation = Quaternion.LookRotation(flatAim, Vector3.up);
                break;

            case Phase.PickingUp:
                phaseTime += dt;
                CurrentClip = set != null ? set.pickup : null;
                SampleTime = !grabTriggered ? Mathf.Min(phaseTime, grabT) : Mathf.Min(phaseTime, pickLen);
                PoseWeight = Mathf.MoveTowards(PoseWeight, 1f, dt * 14f);

                if (!grabTriggered && phaseTime >= grabT)
                {
                    grabTriggered = true;
                    if (set != null && set.liftSound != null && audioSource != null)
                        audioSource.PlayOneShot(set.liftSound, 0.72f);
                    BallisticVfxPool.TraversalDust(grabStartPos, 0.85f);
                    Camera.main?.GetComponent<OverShoulderCamera>()?.AddShake(0.14f);
                }

                Vector3 faceDir = Quaternion.Euler(0f, FacingYaw, 0f) * Vector3.forward;
                Vector3 overhead = transform.position + Vector3.up * holdHeight + faceDir * holdForward;
                Vector3 mid = transform.position + Vector3.up * (holdHeight * 0.72f) + faceDir * (holdForward + 0.65f);
                float liftRaw = Mathf.InverseLerp(grabT, pickLen - 0.06f, phaseTime);
                float liftU = Mathf.Pow(Mathf.Clamp01(liftRaw), 0.72f);
                anchor.position = Vector3.Lerp(Vector3.Lerp(grabStartPos, mid, liftU), Vector3.Lerp(mid, overhead, liftU), liftU);
                anchor.rotation = Quaternion.Slerp(grabStartRot, Quaternion.LookRotation(faceDir, Vector3.up), liftU);

                if (phaseTime >= pickLen)
                {
                    CurrentPhase = Phase.Holding;
                    phaseTime = 0f;
                }
                break;

            case Phase.Holding:
                phaseTime += dt;
                CurrentClip = set != null ? set.carry : null;
                SampleTime = carryLen > 0.01f ? Mathf.Repeat(phaseTime, carryLen) : 0f;
                PoseWeight = Mathf.MoveTowards(PoseWeight, 1f, dt * 12f);
                FacingYaw = Quaternion.LookRotation(flatAim, Vector3.up).eulerAngles.y;

                float bob = Mathf.Sin(SampleTime / Mathf.Max(0.01f, carryLen) * Mathf.PI * 2f) * 0.025f;
                anchor.position = transform.position + Vector3.up * (holdHeight + bob) + flatAim * holdForward;
                anchor.rotation = Quaternion.LookRotation(flatAim, Vector3.up);
                break;

            case Phase.Throwing:
                phaseTime += dt;
                CurrentClip = set != null ? set.throwClip : null;
                SampleTime = !throwReleased ? Mathf.Min(phaseTime, relT) : Mathf.Min(phaseTime, throwLen);
                float fadeOut = 1f - Mathf.SmoothStep(0f, 1f, (phaseTime - (throwLen - 0.16f)) / 0.16f);
                PoseWeight = Mathf.Clamp01(fadeOut);

                Vector3 flatThrow = FlatForward(throwDir);
                if (!throwReleased)
                {
                    float u = Mathf.Clamp01(phaseTime / Mathf.Max(0.05f, relT));
                    float fwdOff, yOff;
                    if (u < 0.60f)
                    {
                        float k = Mathf.SmoothStep(0f, 1f, u / 0.60f);
                        fwdOff = Mathf.Lerp(holdForward, -0.75f, k);
                        yOff = Mathf.Lerp(0f, -0.14f, k);
                    }
                    else
                    {
                        float k = Mathf.SmoothStep(0f, 1f, (u - 0.60f) / 0.40f);
                        fwdOff = Mathf.Lerp(-0.75f, 1.85f, k);
                        yOff = Mathf.Lerp(-0.14f, -0.06f, k);
                    }
                    anchor.position = transform.position + Vector3.up * (holdHeight + yOff) + flatThrow * fwdOff;
                    anchor.rotation = Quaternion.LookRotation(flatThrow, Vector3.up);

                    if (phaseTime >= relT)
                    {
                        throwReleased = true;
                        if (Held != null)
                        {
                            var v = Held;
                            Held = null;
                            v.Throw(throwDir * throwSpeed);
                        }
                        GetComponent<RigTraversalVfx>()?.StrikeWave(transform.position + Vector3.up * 2.1f + flatThrow * 1.15f, true);
                        if (set != null && set.throwSound != null && audioSource != null)
                            audioSource.PlayOneShot(set.throwSound, 0.85f);
                        Camera.main?.GetComponent<OverShoulderCamera>()?.AddShake(0.28f);
                    }
                }

                if (phaseTime >= throwLen)
                {
                    CurrentPhase = Phase.Idle;
                    phaseTime = 0f;
                    PoseWeight = 0f;
                    CurrentClip = null;
                    combat?.SetExternalHolster(false);
                }
                break;
        }
    }

    public bool TryGrab(VehicleBody v)
    {
        if (v == null || !v.Grabbable) return false;
        if (CurrentPhase == Phase.Throwing) return false;
        Held = v;
        grabStartPos = v.transform.position;
        grabStartRot = v.transform.rotation;
        Vector3 toCar = v.transform.position - transform.position;
        toCar.y = 0f;
        Vector3 face = toCar.sqrMagnitude > 0.01f ? toCar.normalized : transform.forward;
        FacingYaw = Quaternion.LookRotation(face, Vector3.up).eulerAngles.y;

        anchor.position = grabStartPos;
        anchor.rotation = grabStartRot;
        v.Grab(anchor, me);

        CurrentPhase = Phase.PickingUp;
        phaseTime = 0f;
        grabTriggered = false;
        throwReleased = false;
        combat?.SetExternalHolster(true);
        return true;
    }

    public void Toggle(Vector3 aimDir)
    {
        if (CurrentPhase == Phase.Throwing) return;
        if (Held != null)
        {
            throwDir = (aimDir + Vector3.up * 0.1f).normalized;
            FacingYaw = Quaternion.LookRotation(FlatForward(throwDir), Vector3.up).eulerAngles.y;
            CurrentPhase = Phase.Throwing;
            phaseTime = 0f;
            throwReleased = false;
            return;
        }
        TryGrab(Candidate != null ? Candidate : FindCandidate(FlatForward(aimDir)));
    }

    VehicleBody FindCandidate(Vector3 flatForward)
    {
        VehicleBody best = null; float bestScore = float.MaxValue;
        foreach (var v in VehicleBody.All)
        {
            if (v == null || !v.Grabbable) continue;
            Vector3 to = v.transform.position - transform.position; to.y = 0f;
            float d = to.magnitude;
            if (d > reach + v.length * 0.5f) continue;
            float angle = d < 3f ? 0f : Vector3.Angle(flatForward, to);
            if (angle > 75f) continue;
            float score = d + angle * 0.05f;
            if (score < bestScore) { bestScore = score; best = v; }
        }
        return best;
    }

    void OnGUI()
    {
        string msg = Held != null
            ? (CurrentPhase == Phase.Throwing ? null : "Z  throw vehicle")
            : (Candidate != null ? "Z  pick up vehicle" : null);
        if (msg == null) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        var r = new Rect(Screen.width * 0.5f - 160f, Screen.height * 0.72f, 320f, 34f);
        style.normal.textColor = Color.black; GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), msg, style);
        style.normal.textColor = Color.white; GUI.Label(r, msg, style);
    }
}
