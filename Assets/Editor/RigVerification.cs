using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif

/// Play-mode verification for Rig Milestone 1 (60 Hz traversal) and Milestone 2 combat (RigVerificationM2.cs). Runs unattended:
///   Unity -batchmode -projectPath . -executeMethod RigVerification.RunBatch -logFile rig.log
/// Opens Assets/Scenes/TestArena.unity, enters play mode, drives the player through the traversal course with the
/// RigLocomotion debug input (and a virtual keyboard / mouse for the tactical handover), measures top speed, jump
/// height, air dash count etc., captures screenshots into Screenshots/rig-m1 and writes
/// Screenshots/rig-m1/verification.txt. The process exits when done (or after a real-time timeout).
[InitializeOnLoad]
public static partial class RigVerification
{
    const string Flag = "RigVerify.Active";
    // For actual Game view captures run without -batchmode and set RIG_VERIFY_GAME_VIEW=1.
    static readonly bool GameViewCapture = Environment.GetEnvironmentVariable("RIG_VERIFY_GAME_VIEW") == "1";
    // RIG_VERIFY_OUT overrides the evidence folder (Milestone 2 uses Screenshots/rig-m2-live).
    static readonly string OutDir = Environment.GetEnvironmentVariable("RIG_VERIFY_OUT")
        ?? (GameViewCapture ? "Screenshots/rig-m1-live" : "Screenshots/rig-m1");
    // RIG_VERIFY_TIMEOUT (seconds) raises the real-time budget; the combined M1 + M2 Game view run needs longer than 900 s.
    static readonly float RealTimeout = float.TryParse(Environment.GetEnvironmentVariable("RIG_VERIFY_TIMEOUT"), out var rt) ? rt : 900f;

    static readonly Stack<IEnumerator> stack = new Stack<IEnumerator>();
    static object waitObj;
    static bool started, finished;
    static double startReal;
    static readonly StringBuilder log = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static int warnings;
    static int passed, failed;

    static GameObject player;
    static RigLocomotion rig;
    static PlayerMotor motor;
    static PlayerCombat combat;
    static Camera cam;
    static OverShoulderCamera ots;

    static RigVerification()
    {
        if (SessionState.GetBool(Flag, false)) EditorApplication.update += Tick;
    }

    public static void RunBatch()
    {
        if (GameViewCapture && Application.isBatchMode)
            throw new InvalidOperationException("Live captures require the interactive Editor Game view.");
        SessionState.SetBool(Flag, true);
        started = finished = false;
        EditorSceneManager.OpenScene("Assets/Scenes/TestArena.unity", OpenSceneMode.Single);
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    // ---------------------------------------------------------------------------------------------------------------
    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        if (finished) return;
        if (!started)
        {
            if (Time.frameCount < 30 || GameObject.Find("Player") == null) return;
            started = true;
            startReal = EditorApplication.timeSinceStartup;
            Application.logMessageReceived += OnLog;
            stack.Push(Run());
        }
        if (EditorApplication.timeSinceStartup - startReal > RealTimeout)
        {
            Log("TIMEOUT: real-time budget exceeded, aborting");
            Finish(2);
            return;
        }
        try
        {
            frameHook?.Invoke();
            if (!Advance()) return;
            Finish(failed == 0 ? 0 : 1);
        }
        catch (Exception e)
        {
            Log("DRIVER EXCEPTION: " + e);
            Finish(3);
        }
    }

    /// Returns true when the whole routine has finished.
    static bool Advance()
    {
        if (waitObj is WaitUntilTime t) { if (Time.time < t.until) return false; }
        else if (waitObj is WaitPred wp) { if (!wp.pred() && Time.time < wp.deadline) return false; }
        waitObj = null;
        while (stack.Count > 0)
        {
            var top = stack.Peek();
            if (!top.MoveNext()) { stack.Pop(); continue; }
            var cur = top.Current;
            if (cur is IEnumerator nested) { stack.Push(nested); continue; }
            if (cur is float f) cur = new WaitUntilTime { until = Time.time + f };
            waitObj = cur;
            return false;
        }
        return true;
    }

    /// Runs once per editor update before the driver coroutine advances (moves dummy targets, samples projectiles).
    static Action frameHook;

    class WaitUntilTime { public float until; }
    class WaitPred { public Func<bool> pred; public float deadline; }
    static WaitPred Until(Func<bool> p, float timeout) { return new WaitPred { pred = p, deadline = Time.time + timeout }; }

    static void Finish(int code)
    {
        if (finished) return;
        finished = true;
        Application.logMessageReceived -= OnLog;
        Directory.CreateDirectory(OutDir);
        var sb = new StringBuilder();
        sb.AppendLine("Rig verification (Milestone 1 regression + Milestone 2 combat)  " + DateTime.Now.ToString("s"));
        sb.AppendLine("checks passed=" + passed + " failed=" + failed + "  console errors=" + errors.Count + " warnings=" + warnings);
        sb.AppendLine();
        sb.Append(log);
        if (errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- console errors / exceptions during play ---");
            foreach (var e in errors) sb.AppendLine(e);
        }
        File.WriteAllText(Path.Combine(OutDir, "verification.txt"), sb.ToString());
        Debug.Log("[RigVerification] done passed=" + passed + " failed=" + failed + " errors=" + errors.Count + " -> " + OutDir + "/verification.txt");
        SessionState.SetBool(Flag, false);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(code);
    }

    static void OnLog(string msg, string stackTrace, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
        {
            if (errors.Count < 60) errors.Add("[" + type + "] " + msg + (type == LogType.Exception ? "\n" + stackTrace : ""));
        }
        else if (type == LogType.Warning) warnings++;
    }

    static void Log(string s) { log.AppendLine(s); Debug.Log("[RigVerification] " + s); }
    static void Check(string name, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        Log("[" + (ok ? "PASS" : "FAIL") + "] " + name + ": " + detail);
    }
    static string F(float v) { return v.ToString("0.00"); }

    // ---------------------------------------------------------------------------------------------------------------
    // scenario helpers
    static void Place(Vector3 pos, float yaw = 0f)
    {
        rig.TeleportTo(pos, Quaternion.Euler(0f, yaw, 0f));
        SetCameraYaw(yaw);
        if (ots != null)
        {
            var f = typeof(OverShoulderCamera).GetField("pivotInitialized", BindingFlags.NonPublic | BindingFlags.Instance);
            f?.SetValue(ots, false);
        }
    }

    static void SetCameraYaw(float yaw)
    {
        if (ots == null) return;
        var f = typeof(OverShoulderCamera).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance);
        f?.SetValue(ots, yaw);
    }

    static void SetLivePitch(float pitch)
    {
        if (!GameViewCapture) return;
        typeof(OverShoulderCamera).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ots, pitch);
    }

    static void Drive(float moveY, bool sprint, bool jump)
    {
        rig.debugMove = new Vector2(0f, moveY);
        rig.debugSprintHeld = sprint;
        rig.debugJumpHeld = jump;
    }

    static Camera shotCam;

    static Camera ShotCam()
    {
        if (shotCam != null) return shotCam;
        var go = new GameObject("RigVerifyShotCam");
        shotCam = go.AddComponent<Camera>();
        shotCam.CopyFrom(cam);
        shotCam.enabled = false;
        var data = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
        data.renderPostProcessing = true;
        data.volumeLayerMask = ~0;
        shotCam.fieldOfView = 60f;
        return shotCam;
    }

    /// Render `c` to a PNG. Camera motion blur is zeroed for the capture only so the stills are readable.
    static void Shot(string name, Camera c = null)
    {
        if (Environment.GetEnvironmentVariable("RIG_VERIFY_NO_STILLS") == "1") return;
        if (GameViewCapture)
        {
            if (c != null && c != cam) return; // Omit alternate angles from the live evidence.
            if (cam == null || !cam.enabled || cam.targetTexture != null)
                throw new InvalidOperationException("Main camera must render directly to the Game view");
            Directory.CreateDirectory(OutDir);
            string path = Path.Combine(OutDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Log("Game view " + path + " state=" + rig.State + " frame=" + Time.frameCount);
            return;
        }
        if (c == null) c = cam;
        if (c == null) return;
        Directory.CreateDirectory(OutDir);
        var blurs = new List<UnityEngine.Rendering.Universal.MotionBlur>();
        var oldIntensity = new List<float>();
        foreach (var v in UnityEngine.Object.FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsInactive.Exclude))
        {
            var prof = v.profile;
            if (prof != null && prof.TryGet<UnityEngine.Rendering.Universal.MotionBlur>(out var mb))
            { blurs.Add(mb); oldIntensity.Add(mb.intensity.value); mb.intensity.value = 0f; }
        }
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
        var prevTarget = c.targetTexture;
        c.targetTexture = rt;
        c.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(OutDir, name + ".png"), tex.EncodeToPNG());
        RenderTexture.active = prev;
        c.targetTexture = prevTarget;
        for (int i = 0; i < blurs.Count; i++) blurs[i].intensity.value = oldIntensity[i];
        UnityEngine.Object.Destroy(rt);
        UnityEngine.Object.Destroy(tex);
        Log("screenshot " + OutDir + "/" + name + ".png");
    }

    /// Fixed-position camera shot (independent of the follow camera).
    static IEnumerator OverviewShot(string name, Vector3 pos, Vector3 look, float fov = 62f)
    {
        var c = ShotCam();
        c.transform.position = pos;
        c.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
        c.fieldOfView = fov;
        yield return null; yield return null;
        Shot(name, c);
    }

    /// Camera placed relative to the player at the moment of the call (world-space offset), looking at the player.
    static void ExternalShot(string name, Vector3 worldOffset, float lookUp = 1.0f, float fov = 55f)
    {
        ExternalShotAt(name, player.transform.position, worldOffset, lookUp, fov);
    }

    static void ExternalShotAt(string name, Vector3 center, Vector3 worldOffset, float lookUp = 1.0f, float fov = 55f)
    {
        var c = ShotCam();
        Vector3 target = center + Vector3.up * lookUp;
        c.transform.position = center + worldOffset;
        c.transform.rotation = Quaternion.LookRotation(target - c.transform.position, Vector3.up);
        c.fieldOfView = fov;
        Shot(name, c);
    }

    static void Diag(string tag)
    {
        var cb = player.GetComponent<Combatant>(); var cc = player.GetComponent<CharacterController>();
        Log("diag[" + tag + "] owner=" + rig.Owner + " intent=" + rig.TacticalIntent + " state=" + rig.State + " grounded=" + rig.Grounded + " speed=" + F(rig.PlanarSpeed) +
            " pos=" + player.transform.position + " alive=" + (cb == null || cb.Alive) + " cc.enabled=" + cc.enabled + " rig.enabled=" + rig.enabled + " timeScale=" + Time.timeScale +
            " crouch=" + motor.IsCrouching + " cover=" + motor.InCover + " aiming=" + motor.Aiming + " sinceShot=" + F(combat != null ? combat.SecondsSinceLastShot : -1f));
    }

    static Vector3 RigPos(float z) { return new Vector3(100f, 0.05f, -30f + z); }

    // ---------------------------------------------------------------------------------------------------------------
#if ENABLE_INPUT_SYSTEM
    // Optional RIG_VERIFY_ONLY=3P. Compare the same sprint with and without automatic fire.
    // Time wall-clock intervals because the simulation step is fixed for repeatability.
    static IEnumerator MeasureViews()
    {
        const int samples = 108;
        var frameMs = new double[samples];
        var target = new RenderTexture(1920, 1080, 24);
        var previousTarget = cam.targetTexture;
        bool firstPerson = ots.firstPerson;
        float step = Time.captureDeltaTime;
        var mouse = InputSystem.AddDevice<Mouse>("RigPerfMouse");
        var background = InputSystem.settings.backgroundBehavior;
        var focus = InputSystem.settings.editorInputBehaviorInPlayMode;
        try
        {
            cam.targetTexture = target;
            Time.captureFramerate = 60;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Log($"TestArena 1920x1080, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, {samples} frames per sample");
            // Warm the rendering pipelines and muzzle effects, then alternate the order.
            foreach (string view in new[] { "warmup", "1P", "3P", "3P", "1P" })
            foreach (bool firing in new[] { false, true })
            {
                ots.SetFirstPerson(view == "1P");
                combat.Equip(0, true);
                Place(RigPos(-3f));
                Drive(1f, true, false);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left, firing));
                for (int i = 0; i < 42; ++i) { yield return null; cam.Render(); }
                int shots = combat.ShotSequence;
                for (int i = 0; i < samples; ++i)
                {
                    double start = Time.realtimeSinceStartupAsDouble;
                    yield return null;
                    cam.Render();
                    frameMs[i] = 1000 * (Time.realtimeSinceStartupAsDouble - start);
                }
                Array.Sort(frameMs);
                shots = combat.ShotSequence - shots;
                Check($"{view} sprint firing={firing}", (firing ? shots > 0 : shots == 0) && rig.PlanarSpeed > .95f * rig.MaxSprintSpeed,
                    $"shots={shots} median={frameMs[samples / 2]:F2}ms p95={frameMs[(int)(samples * .95)]:F2}ms max={frameMs[samples - 1]:F2}ms");
                InputSystem.QueueStateEvent(mouse, new MouseState());
                Drive(0f, false, false);
                for (int i = 0; i < 32; ++i) yield return null;
            }
        }
        finally
        {
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = focus;
            InputSystem.RemoveDevice(mouse);
            Time.captureDeltaTime = step;
            ots.SetFirstPerson(firstPerson);
            cam.targetTexture = previousTarget;
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }
#endif

    static IEnumerator Run()
    {
        // The player loop is throttled to about 1 fps when the Editor window is not focused (runInBackground is off in
        // the project). With Time.captureFramerate that stretches the run by 60x, so keep it running in the background.
        Application.runInBackground = true;
        Log("Unity " + Application.unityVersion + "  fixedDeltaTime=" + Time.fixedDeltaTime.ToString("0.000000"));
        Check("60 Hz fixed timestep", Mathf.Abs(Time.fixedDeltaTime - 1f / 60f) < 1e-5f, "Time.fixedDeltaTime=" + Time.fixedDeltaTime.ToString("0.000000"));

        if (GameViewCapture)
        {
            var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            gameView.maximized = true;
            gameView.Focus();
            Time.captureFramerate = 60;
        }
        player = GameObject.Find("Player");
        rig = player != null ? player.GetComponent<RigLocomotion>() : null;
        motor = player != null ? player.GetComponent<PlayerMotor>() : null;
        combat = player != null ? player.GetComponent<PlayerCombat>() : null;
        cam = Camera.main;
        ots = cam != null ? cam.GetComponent<OverShoulderCamera>() : null;
        Check("Player has RigLocomotion + RigTraversalVfx", rig != null && player.GetComponent<RigTraversalVfx>() != null, "rig=" + (rig != null));
        if (rig == null) yield break;
#if ENABLE_INPUT_SYSTEM
        // Ignore physical mouse and controller motion from other windows in unattended runs.
        if (Application.isBatchMode || GameViewCapture)
        {
            foreach (var device in InputSystem.devices)
                if (device.native && (device is Mouse || device is Keyboard || device is Gamepad))
                    InputSystem.DisableDevice(device);
            typeof(OverShoulderCamera).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, 4f);
        }
#endif
        Check("Traversal course present", GameObject.Find("RigTraversalCourse") != null && GameObject.Find("RigCourseStart") != null, "RigTraversalCourse/RigCourseStart");

        foreach (var b in UnityEngine.Object.FindObjectsByType<BotBrain>(FindObjectsInactive.Include)) if (b != null) b.enabled = false;
        BallisticVfxPool.WarmUp();
        for (int i = 0; i < 20; i++) yield return null;
        yield return 0.5f;

        var anim = player.GetComponentInChildren<Animator>();
        if (anim != null && anim.runtimeAnimatorController != null)
        {
            var have = new HashSet<string>();
            foreach (var p in anim.parameters) have.Add(p.name);
            var missing = new List<string>();
            foreach (var n in TacticalCharacterAnimation.RigParameterNames) if (!have.Contains(n)) missing.Add(n);
            Check("Animator has Rig parameters", missing.Count == 0, missing.Count == 0 ? "all " + TacticalCharacterAnimation.RigParameterNames.Length : "missing " + string.Join(",", missing));
        }

        rig.useDebugInput = true; rig.debugAimWorldYawOverride = true; rig.debugWorldYaw = 0f;
        RigTraversalVfx.ResetTelemetry();
        Log("MaxSprintSpeed=" + F(rig.MaxSprintSpeed) + " m/s (" + F(rig.MaxSprintSpeed * 2.23694f) + " mph)  jogSpeed=" + F(rig.tuning.jogSpeed) + "  maxJumpHeight(x1)=" + F(rig.tuning.maxJumpHeight) + " m  airDashes=" + rig.AirDashesAllowed);

        yield return OverviewShot("course_overview_vault_row", new Vector3(100f, 3.2f, -36f), new Vector3(100f, 1.0f, 90f), 58f);
        yield return OverviewShot("course_overview_tower_gap", new Vector3(30f, 24f, 128f), new Vector3(100f, 14f, 205f), 70f);
        Place(RigPos(0f), 0f);
        yield return 0.6f;

        string only = Environment.GetEnvironmentVariable("RIG_VERIFY_ONLY") ?? "";
        bool Want(string id) { return only.Length == 0 || only.Contains(id); }
#if ENABLE_INPUT_SYSTEM
        if (only == "3P") yield return MeasureViews();
#endif
        if (Want("S0")) yield return S0_ReactiveAnimation();
        if (Want("S1")) yield return S1_TopSpeedAndVault();
        if (Want("S2")) yield return S2_ChargedJump();
        if (Want("S3")) yield return S3_DashAndGlide();
        if (Want("S4")) yield return S4_PreLandingSnap();
        if (Want("S5"))
        {
            yield return S5_WallRun();
            yield return SideWallRun();
        }
        if (Want("S6")) yield return S6_WallClimb();
        if (Want("S7")) yield return S7_GlideGapAndHeavyLanding();
        if (Want("S8")) yield return S8_Handover();
        if (Want("S9")) yield return S9_Impacts();
        if (Want("S10")) yield return S10_HeavyObjectPickupThrow();
        if (Want("Falls")) yield return FallDamageProfiles();
        if (GameViewCapture && Want("Ring")) yield return RingCapture();
        if (Want("M2") || (only.Length > 0 && (only.Contains("M3") || only.Contains("M4")))) yield return RunM2(Want);

        Log("VFX telemetry: launchShockwaves=" + RigTraversalVfx.LaunchShockwaves + " landingShockwaves=" + RigTraversalVfx.LandingShockwaves +
            " dashShockwaves=" + RigTraversalVfx.DashShockwaves + " skippedMissingPrefab=" + RigTraversalVfx.SkippedMissingPrefab +
            " totalAssetStoreShockwavesSpawned=" + BallisticVfxPool.TotalAssetStoreShockwavesSpawned);
        Check("Expected shockwave hooks fired through TestArenaVfxLibrary",
            (!(Want("S2") || Want("S3") || Want("S4") || Want("S9")) || RigTraversalVfx.LaunchShockwaves > 0)
            && (!(Want("S2") || Want("S7")) || RigTraversalVfx.LandingShockwaves > 0)
            && (!(Want("S3") || Want("S4")) || RigTraversalVfx.DashShockwaves > 0)
            && RigTraversalVfx.SkippedMissingPrefab == 0,
            "launch=" + RigTraversalVfx.LaunchShockwaves + " land=" + RigTraversalVfx.LandingShockwaves + " dash=" + RigTraversalVfx.DashShockwaves + " missing=" + RigTraversalVfx.SkippedMissingPrefab);
        Check("No console errors during play", errors.Count == 0, errors.Count + " errors/exceptions");
    }

    // ---- S0 ------------------------------------------------------------------------------------------------------
    static IEnumerator S0_ReactiveAnimation()
    {
        Log("\n== S0 reactive physical animation (surge, bank, brake, settle) ==");
        var animator = player.GetComponentInChildren<Animator>();
        var hip = animator != null ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        var chestBone = animator != null ? (animator.GetBoneTransform(HumanBodyBones.UpperChest) ?? animator.GetBoneTransform(HumanBodyBones.Chest)) : null;
        var response = player.GetComponentInChildren<TacticalCharacterAnimation>();
        var leanField = typeof(TacticalCharacterAnimation).GetField("bodyLean", BindingFlags.NonPublic | BindingFlags.Instance);
        if (response == null || leanField == null || hip == null || chestBone == null)
        {
            Check("Reactive animation components available", false, "missing bones/field");
            yield break;
        }

        foreach (int side in new[] { 1, -1 })
        {
            string tag = side > 0 ? "right" : "left";
            Place(RigPos(-2f));
            Drive(0f, false, false);
            yield return 0.6f;

            // Sprint start acceleration surge
            Drive(1f, true, false);
            yield return 0.24f;
            Vector2 surgeLean = (Vector2)leanField.GetValue(response);
            if (side > 0) Check("Sprint start pitches torso forward into acceleration", surgeLean.y > 1.5f, "lean=" + surgeLean);

            // Build speed then cut sharply left/right
            yield return 0.36f;
            rig.debugMove = new Vector2(side, 0f);
            yield return 0.22f;
            Vector2 cutLean = (Vector2)leanField.GetValue(response);
            Vector3 chestLocal = player.transform.InverseTransformDirection(chestBone.position - hip.position);
            Shot("reactive_cut_" + tag);
            Check("Body banks into " + tag + " cut", side * cutLean.x > 4.5f,
                "lean=" + cutLean + " chestOffset=" + chestLocal.ToString("F3"));

            // Release input to brake hard
            Drive(0f, false, false);
            yield return 0.16f;
            Vector2 brakeLean = (Vector2)leanField.GetValue(response);
            if (side > 0) Shot("reactive_brake");
            Check("Hard stop shifts weight back on " + tag + " brake", brakeLean.y < -1.2f, "lean=" + brakeLean);

            // Settle cleanly to neutral
            yield return 0.85f;
            Vector2 settled = (Vector2)leanField.GetValue(response);
            Check("Weight transfer settles cleanly after " + tag + " stop", settled.magnitude < 0.5f, "lean=" + settled);
        }
    }

    // ---- S1 ------------------------------------------------------------------------------------------------------
    static IEnumerator S1_TopSpeedAndVault()
    {
        Log("\n== S1 top speed + auto-vault ==");
        Place(RigPos(0f));
        yield return 0.5f;
        var states = new List<string>();
        float maxSpeed = 0f; int vaults = 0;
        var vaultHeights = new List<float>();
        var speedAtVault = new List<float>();
        var speedAfterVault = new List<float>();
        bool awaitingAfter = false;
        Action<float> onVault = h => { vaults++; vaultHeights.Add(h); speedAtVault.Add(rig.PlanarSpeed); awaitingAfter = true; };
        Action<RigState, RigState> onState = (a, b) => { states.Add(a + ">" + b); };
        rig.AutoVaulted += onVault; rig.StateChanged += onState;
        Drive(1f, true, false);
        float t0 = Time.time;
        float speedAt1s = 0f;
        bool shotVault = false;
        while (player.transform.position.z < 105f && Time.time - t0 < 12f)
        {
            float sp = rig.PlanarSpeed;
            maxSpeed = Mathf.Max(maxSpeed, sp);
            if (Time.time - t0 > 1.0f && speedAt1s == 0f) speedAt1s = sp;
            if (awaitingAfter && rig.State == RigState.Sprint && rig.Grounded) { speedAfterVault.Add(sp); awaitingAfter = false; }
            if (!shotVault && rig.State == RigState.AutoVault && vaults >= 2) { Shot("vault_midair"); shotVault = true; }
            yield return null;
        }
        rig.AutoVaulted -= onVault; rig.StateChanged -= onState;
        Drive(0f, false, false);
        Log("states: " + string.Join(" ", states));
        Log("top speed " + F(maxSpeed) + " m/s = " + F(maxSpeed * 2.23694f) + " mph; speed after 1 s " + F(speedAt1s) + " m/s");
        Check("Sprint top speed > 40 mph", maxSpeed * 2.23694f > 40f, F(maxSpeed * 2.23694f) + " mph (" + F(maxSpeed) + " m/s)");
        Check("Auto-vault triggered on all 3 low obstacles", vaults >= 3, "vaults=" + vaults + " heights=" + string.Join(",", vaultHeights.ConvertAll(F)));
        for (int i = 0; i < speedAfterVault.Count && i < speedAtVault.Count; i++)
            Check("Vault " + (i + 1) + " keeps speed", speedAfterVault[i] >= speedAtVault[i] - 0.6f, "before " + F(speedAtVault[i]) + " after " + F(speedAfterVault[i]) + " m/s");
        Check("Reached course past vault row", player.transform.position.z > 95f, "z=" + F(player.transform.position.z));
        yield return 1.2f;
    }

    // ---- S2 ------------------------------------------------------------------------------------------------------
    static IEnumerator S2_ChargedJump()
    {
        Log("\n== S2 charged jump ==");
        rig.SetMultipliers(RigMultipliers.Identity);
        var pelvis = player.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips);
        float previousPeak = 0f;
        foreach (float fraction in new[] { 0.20f, 0.50f, 0.80f })
        {
            Place(RigPos(0f));
            Drive(0f, false, false);
            yield return 0.6f;
            float floor = player.transform.position.y;
            float standing = pelvis.position.y;
            Drive(0f, false, true);
            yield return Until(() => rig.Charge01 >= fraction, 1.5f);
            float drop = standing - pelvis.position.y;
            float release = -1f;
            Action<float, Vector3, float> recordCharge = (charge, _, _) => release = charge;
            rig.SuperJumpLaunched += recordCharge;
            Drive(0f, false, false);
            yield return Until(() => !rig.Grounded, 1f);
            rig.SuperJumpLaunched -= recordCharge;
            float apex = 0f, deadline = Time.time + 4f;
            while (!rig.Grounded && Time.time < deadline)
            {
                apex = Mathf.Max(apex, player.transform.position.y - floor);
                yield return null;
            }
            Check("Higher manual release at " + F(fraction) + " charge", release >= fraction && release < 1f && apex > previousPeak + 0.5f
                && apex < rig.MaxJumpHeight, "charge=" + F(release) + " hip drop=" + F(drop) + " m height=" + F(apex) + " m");
            previousPeak = apex;
        }
        foreach (float mult in new[] { 1f, 1.25f })
        {
            var m = RigMultipliers.Identity; m.jump = mult; rig.SetMultipliers(m);
            Diag("S2 before place x" + F(mult));
            // Stand just short of a lane stripe so the refracted line is visible off the blue spawn pad.
            Place(RigPos(14.4f));
            bool lookingDown = GameViewCapture && mult == 1f;
            if (lookingDown) SetLivePitch(24f);
            yield return 0.8f;
            Diag("S2 after place x" + F(mult));
            float startY = player.transform.position.y;
            int launch0 = rig.LaunchCount;
            float launchCharge = -1f, launchHeightPlanned = 0f;
            Vector3 launchPos = Vector3.zero, landPos = Vector3.zero;
            Action<float, Vector3, float> onLaunch = (c, p, h) => { launchCharge = c; launchHeightPlanned = h; launchPos = p; };
            float impact = 0f; bool heavy = false;
            Action<float, bool, Vector3> onLand = (i, hv, p) => { impact = i; heavy = hv; landPos = p; };
            rig.SuperJumpLaunched += onLaunch; rig.Landed += onLand;
            float tHold = Time.time;
            Drive(0f, false, true);
            if (mult == 1f)
            {
                yield return Until(() => rig.Charge01 >= 0.12f, 1f);
                float early = pelvis.position.y;
                yield return Until(() => rig.Charge01 >= 0.5f, 1f);
                float mid = pelvis.position.y;
                yield return Until(() => rig.Charge01 >= 0.88f, 1f);
                float late = pelvis.position.y;
                Check("Jump wind-up progressively lowers hips", rig.Charging && early > mid + 0.08f && mid > late + 0.08f,
                    "hip Y " + F(early) + " > " + F(mid) + " > " + F(late));
                Shot("charge_windup");
                var booster = Array.Find(player.GetComponentsInChildren<Light>(), l => l.name == "Backpack booster");
                Check("Charge light follows the backpack", booster != null && booster.enabled && booster.intensity > 0f
                    && booster.transform.position.y > pelvis.position.y + 0.18f,
                    booster == null ? "missing" : booster.transform.parent.name + " height above hips=" + F(booster.transform.position.y - pelvis.position.y));
                ExternalShotAt("backpack_charge", player.transform.position, new Vector3(0.75f, 1.55f, -1.8f), 0.94f, 46f);
            }
            yield return Until(() => rig.LaunchCount != launch0, 3f);
            float lowest = 1f, highest = 0f;
            float chargeTime = Time.time - tHold;
            // keep holding Jump (as a player would) so auto-release is what fired the launch
            float peak = startY; float t1 = Time.time; bool shotLaunch = false, shotApex = false;
            float apexTime = t1;
            while (Time.time - t1 < 25f)
            {
                if (player.transform.position.y > peak) apexTime = Time.time;
                peak = Mathf.Max(peak, player.transform.position.y);
                Vector3 feet = player.transform.position;
                lowest = Mathf.Min(lowest, cam.WorldToViewportPoint(feet).y);
                highest = Mathf.Max(highest, cam.WorldToViewportPoint(feet + Vector3.up * 2f).y);
                if (!shotLaunch && Time.time - t1 > 0.06f && mult == 1f) { ExternalShotAt("shockwave_super_jump_launch", launchPos, new Vector3(5f, 2.7f, -4f), 1.9f, 60f); Shot("shockwave_super_jump_launch_followcam"); shotLaunch = true; }
                if (lookingDown && Time.time - t1 > .18f)
                {
                    SetLivePitch(4f);
                    lookingDown = false;
                }
                if (!shotApex && rig.VerticalVelocity < 0f && mult == 1f) { Shot("super_jump_apex"); shotApex = true; }
                if (rig.VerticalVelocity < 0f) Drive(0f, false, false);
                if (Time.time - t1 > 1f && rig.Grounded && rig.State != RigState.ChargedJump) break;
                yield return null;
            }
            Drive(0f, false, false);
            Check("Follow camera keeps full jump in frame", lowest > 0f && highest < 1f, "viewport Y " + F(lowest) + " to " + F(highest));
            float h = peak - startY;
            Check("Free fall from jump apex takes under one second", rig.Grounded && Time.time - apexTime < 1f,
                F(h) + " m in " + F(Time.time - apexTime) + " s");
            yield return 0.1f;   // let the touch-down tick (and its Landed event) run
            Diag("S2 after landing x" + F(mult));
            if (mult == 1f) { ExternalShotAt("heavy_landing_shockwave", landPos, new Vector3(6f, 1.6f, -5f), 1.0f, 60f); Shot("heavy_landing_followcam"); }
            yield return 0.1f;
            rig.SuperJumpLaunched -= onLaunch; rig.Landed -= onLand;
            Log("jump multiplier x" + F(mult) + ": charge time " + F(chargeTime) + " s (max " + F(rig.tuning.maxChargeTime) + "), launch charge " + F(launchCharge) + ", planned " + F(launchHeightPlanned) + " m, measured peak " + F(h) + " m = " + F(h / rig.StoryHeight) + " stories, landing impact " + F(impact) + " m/s heavy=" + heavy);
            Check("Charged jump auto-releases at max charge (button held)", launchCharge >= 0.99f && chargeTime <= rig.tuning.maxChargeTime + 0.25f, "charge=" + F(launchCharge) + " after " + F(chargeTime) + " s");
            if (mult == 1f)
                Check("Base max jump height sensible (8 stories)", Mathf.Abs(h - rig.tuning.maxJumpHeight) < 1.5f, F(h) + " m = " + F(h / rig.StoryHeight) + " stories");
            else
                Check("Max-upgrade (jump x1.25) reaches ~10 stories", h / rig.StoryHeight > 9.5f && h / rig.StoryHeight < 10.6f, F(h) + " m = " + F(h / rig.StoryHeight) + " stories");
            Check("Heavy landing detected", heavy, "impact " + F(impact) + " m/s");
            yield return 0.5f;
        }
        SetLivePitch(4f);
        rig.SetMultipliers(RigMultipliers.Identity);
    }

    // ---- S3 ------------------------------------------------------------------------------------------------------
    static IEnumerator S3_DashAndGlide()
    {
        var previous = rig.multipliers;
        Check("Default loadout has two air dashes", rig.AirDashesAllowed == 2, rig.AirDashesAllowed.ToString());
        yield return DashSequence(2);
        var upgraded = previous;
        upgraded.extraAirDashCount = 1;
        rig.SetMultipliers(upgraded);
        yield return DashSequence(3);
        upgraded.extraAirDashCount = 10;
        rig.SetMultipliers(upgraded);
        Check("Extra dash cannot stack past three", rig.AirDashesAllowed == 3, rig.AirDashesAllowed.ToString());
        rig.SetMultipliers(previous);
    }

    static IEnumerator DashSequence(int expected)
    {
        Log("\n== S3 sprint -> charged jump -> glide <-> air dash x" + expected + " ==");
        Place(RigPos(0f));
        yield return 0.6f;
        float minSpeed = 999f;
        int dashes = 0; var dashInfo = new List<string>(); var dashAfterVy = new List<float>(); bool dashShot = false;
        float prevVy = 0f;
        Vector3 dashPos = Vector3.zero;
        Action<int, Vector3, bool> onDash = (i, d, snap) => { dashes++; dashPos = player.transform.position; dashInfo.Add("#" + i + " vyBefore=" + F(prevVy) + " vyAfter=" + F(rig.VerticalVelocity) + " speed=" + F(rig.PlanarSpeed)); dashAfterVy.Add(rig.VerticalVelocity); };
        rig.AirDashed += onDash;
        // sprint, then hold jump: Sprint -> ChargedJump must not zero horizontal velocity
        Drive(1f, true, false);
        yield return 1.4f;
        float sprintSpeed = rig.PlanarSpeed;
        int l0 = rig.LaunchCount;
        Drive(1f, true, true);
        float minWhileCharging = 999f;
        float deadline = Time.time + 5f;
        while (rig.LaunchCount == l0 && Time.time < deadline)
        {
            minWhileCharging = Mathf.Min(minWhileCharging, rig.PlanarSpeed);
            minSpeed = Mathf.Min(minSpeed, rig.PlanarSpeed);
            yield return null;
        }
        float speedAtLaunch = rig.PlanarSpeed;
        Check("Sprint -> ChargedJump keeps horizontal velocity", minWhileCharging > 0.4f * sprintSpeed && speedAtLaunch > 0.4f * sprintSpeed, "sprint " + F(sprintSpeed) + " m/s, min during charge " + F(minWhileCharging) + ", at launch " + F(speedAtLaunch));
        Drive(1f, true, false);   // release jump, keep RT (glide)
        yield return Until(() => rig.State == RigState.Glide, 6f);
        Check("Glide starts at apex with RT held", rig.State == RigState.Glide, "state=" + rig.State);
        yield return 0.8f;
        Log("glide sink " + F(rig.VerticalVelocity) + " m/s (target " + F(-rig.tuning.glideSinkSpeed) + ")");
        if (GameViewCapture && expected == 2) SetCameraYaw(45f);
        // Four separate presses in one flight must exhaust either allowance.
        var stateAfterDash = new List<string>();
        for (int k = 0; k < 4; k++)
        {
            prevVy = rig.VerticalVelocity;
            Drive(1f, true, true);
            yield return null;
            Drive(1f, true, false);
            if (GameViewCapture && expected == 2 && k == 0)
            {
                yield return .065f;
                Shot("air_dash_launch");
            }
            if (expected == 2 && k == 1 && !dashShot)
            {
                yield return 0.075f;
                var fx = player.GetComponent<TacticalCharacterFx>();
                var trail = player.GetComponent<RigTraversalVfx>();
                Check("Air dash enables translucent body trail", trail.MotionTrailStrength > 0f,
                    "strength=" + F(trail.MotionTrailStrength));
                var bodyShader = Resources.Load<Shader>("RigTrail");
                Check("Dash briefly blurs the body in the trail pass", bodyShader != null && bodyShader.isSupported
                    && !ShaderUtil.ShaderHasError(bodyShader) && trail.DashBlurStrength > 0f
                    && trail.DashBlurStrength <= trail.dashBodyBlur, "strength=" + F(trail.DashBlurStrength));
                Check("Air dash boosts motion blur", fx != null && fx.CurrentMotionBlur > 0.45f,
                    fx != null ? F(fx.CurrentMotionBlur) : "no FX controller");
                ExternalShotAt("air_dash_shockwave", dashPos, new Vector3(2.7f, 2.2f, -3.2f), 0.85f, 60f);
                Shot("air_dash_followcam");
                var zoom = Resources.Load<Shader>("RigZoom");
                Check("Easy Zoom Blur shader compiles", zoom != null && zoom.isSupported && !ShaderUtil.ShaderHasError(zoom),
                    zoom != null ? zoom.name : "missing");
                var wave = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude);
                bool distortion = Array.Exists(wave, ps => ps.name.StartsWith("Shockwave_MirzaBlastSecondary")
                    && ps.particleCount > 0 && ps.main.startColor.color.a < 1f && ps.main.startColor.color.a > 0f
                    && ps.GetComponent<ParticleSystemRenderer>().sharedMaterial.shader.name == "Mirza Beig/Distortion Shockwave Particle");
                Check("Dash emits translucent Mirza refraction", distortion, "alpha=" + F(trail.distortionOpacity));
                dashShot = true;
            }
            yield return 0.36f;
            if (k == 1) Check("Body blur clears after air dash",
                player.GetComponent<RigTraversalVfx>().DashBlurStrength == 0f, rig.State.ToString());
            stateAfterDash.Add(rig.State.ToString());
            minSpeed = Mathf.Min(minSpeed, rig.PlanarSpeed);
        }
        rig.AirDashed -= onDash;
        Log("dash events: " + string.Join(" | ", dashInfo));
        Log("state 0.36 s after each press: " + string.Join(",", stateAfterDash));
        Check("Air dash count capped at " + expected + " per jump", dashes == expected && rig.AirDashesAllowed == expected, "dashes=" + dashes + " (4 presses)");
        bool allReset = dashAfterVy.Count > 0; foreach (var v in dashAfterVy) if (v < -0.01f) allReset = false;
        Check("Each dash resets downward velocity", allReset, string.Join(",", dashAfterVy.ConvertAll(F)));
        Check("Glide resumes after dash (Glide <-> AirDash chain)", stateAfterDash.Count >= 3 && stateAfterDash[0] == "Glide" && stateAfterDash[1] == "Glide", string.Join(",", stateAfterDash));
        Check("Horizontal speed never zero across Sprint/Charge/Glide/Dash", minSpeed > 3f, "min " + F(minSpeed) + " m/s");
        Drive(1f, false, false);
        yield return Until(() => rig.Grounded, 25f);
        Drive(0f, false, false);
        yield return 1.0f;
    }

    // ---- S4 ------------------------------------------------------------------------------------------------------
    static IEnumerator S4_PreLandingSnap()
    {
        Log("\n== S4 dash just before landing snaps to MaxSprintSpeed ==");
        Place(RigPos(0f));
        yield return 0.6f;
        Drive(1f, false, false);
        yield return 1.3f;
        float jogSpeed = rig.PlanarSpeed;
        bool snapped = false; Action<int, Vector3, bool> onDash = (i, d, s) => { snapped = s; };
        rig.AirDashed += onDash;
        // tap jump (press + release)
        Drive(1f, false, true); yield return null; Drive(1f, false, false);
        yield return Until(() => !rig.Grounded && rig.VerticalVelocity < -0.5f && player.transform.position.y < 2.4f, 4f);
        Drive(1f, false, true); yield return null; Drive(1f, false, false);
        yield return Until(() => rig.Grounded, 3f);
        float landSpeed = rig.PlanarSpeed; var landState = rig.State;
        yield return 0.05f;
        float landSpeed2 = rig.PlanarSpeed;
        rig.AirDashed -= onDash;
        Log("jog speed before " + F(jogSpeed) + "; at touch-down " + F(landSpeed) + " / +50 ms " + F(landSpeed2) + " (MaxSprintSpeed " + F(rig.MaxSprintSpeed) + "), state " + landState);
        Check("Dash near ground flagged as landing snap", snapped, "snap=" + snapped);
        Check("Landing after snap dash = MaxSprintSpeed", Mathf.Abs(landSpeed - rig.MaxSprintSpeed) < 0.8f || Mathf.Abs(landSpeed2 - rig.MaxSprintSpeed) < 1.2f, F(landSpeed) + " / " + F(landSpeed2) + " vs " + F(rig.MaxSprintSpeed));
        Drive(0f, false, false);
        yield return 1.2f;
    }

    // ---- S5 ------------------------------------------------------------------------------------------------------
    static IEnumerator S5_WallRun()
    {
        Log("\n== S5 sprint into tower face: wall run ==");
        Place(new Vector3(100f, 0.05f, 96f));
        if (GameViewCapture) SetCameraYaw(52f);
        yield return 0.5f;
        var states = new List<string>();
        Action<RigState, RigState> onState = (a, b) => states.Add(a + ">" + b + "@" + F(Time.time));
        rig.StateChanged += onState;
        Drive(1f, true, false);
        float speedAtEntry = 0f, maxY = 0f; float wallStart = -1f, wallEnd = -1f; bool shot = false; bool top = false;
        float t0 = Time.time;
        RigState prev = rig.State;
        while (Time.time - t0 < 10f)
        {
            if (rig.State == RigState.WallRun && prev != RigState.WallRun) { speedAtEntry = rig.Velocity.magnitude; wallStart = Time.time; }
            if (rig.State != RigState.WallRun && prev == RigState.WallRun) wallEnd = Time.time;
            if (rig.State == RigState.WallRun && !shot && player.transform.position.y > 12f) { Shot("wall_run"); shot = true; }
            prev = rig.State;
            maxY = Mathf.Max(maxY, player.transform.position.y);
            if (maxY > 28f && rig.Grounded && rig.State != RigState.WallRun) { top = true; break; }
            yield return null;
        }
        rig.StateChanged -= onState;
        Drive(0f, false, false);
        Log("states: " + string.Join(" ", states));
        Log("wall-run entry speed " + F(speedAtEntry) + " m/s, peak y " + F(maxY) + " m, wall-run duration " + F(wallEnd - wallStart) + " s, final y " + F(player.transform.position.y));
        Check("Sprint -> WallRun on the tower", states.Exists(s => s.Contains(">WallRun")), string.Join(" ", states));
        Check("Wall run preserves sprint speed", speedAtEntry > 0.9f * rig.MaxSprintSpeed, F(speedAtEntry) + " of " + F(rig.MaxSprintSpeed) + " m/s");
        Check("Wall run tops out onto the roof", top && player.transform.position.y > 29.5f, "maxY=" + F(maxY) + " final y=" + F(player.transform.position.y));
        yield return 1.0f;
    }

    static IEnumerator SideWallRun()
    {
        var wall = GameObject.Find("Course_SideWall").GetComponent<Collider>().bounds;
        Place(new Vector3(wall.min.x - .6f, .05f, wall.min.z - 14f));
        yield return .4f;
        Drive(1f, true, false);
        yield return Until(() => player.transform.position.z > wall.min.z + 2f, 3f);
        Drive(1f, true, true);
        yield return .07f;
        Drive(1f, true, false);
        yield return Until(() => rig.State == RigState.WallRun, 1f);
        if (GameViewCapture) SetCameraYaw(48f);
        yield return .35f; // allow the run to settle along the wall
        Vector3 from = player.transform.position;
        bool along = true;
        float until = Time.time + .7f;
        Shot("side_wall_run");
        while (Time.time < until)
        {
            along &= rig.State == RigState.WallRun && rig.WallNormal.x < -.95f && !rig.Grounded
                && Mathf.Abs(player.transform.position.x - wall.min.x) < 1f;
            yield return null;
        }
        Vector3 delta = player.transform.position - from;
        Check("Horizontal wall run stays airborne along Course_SideWall", along && delta.z > 8f && Mathf.Abs(delta.y) < .5f,
            "travel=" + F(delta.z) + " m rise=" + F(delta.y) + " m");
        Drive(0f, false, false);
        yield return Until(() => rig.Grounded, 3f);
        yield return .4f;
    }

    // ---- S6 ------------------------------------------------------------------------------------------------------
    static IEnumerator S6_WallClimb()
    {
        Log("\n== S6 jog into tower face: wall climb ==");
        Place(new Vector3(100f, 0.05f, 134f));
        if (GameViewCapture) SetCameraYaw(52f);
        yield return 0.5f;
        var states = new List<string>();
        int exitLogs = 0;
        Action<RigState, RigState> onState = (a, b) => { states.Add(a + ">" + b); if (a == RigState.WallClimb && exitLogs++ < 3) Log("   climb exit: " + rig.DebugWallExit + " y=" + F(player.transform.position.y)); };
        rig.StateChanged += onState;
        Drive(1f, false, false);
        float t0 = Time.time; float y0 = 0f, tClimb = -1f; bool shot = false; bool top = false; float maxY = 0f;
        while (Time.time - t0 < 18f)
        {
            if (rig.State == RigState.WallClimb && tClimb < 0f) { tClimb = Time.time; y0 = player.transform.position.y; }
            if (rig.State == RigState.WallClimb && !shot && player.transform.position.y > 9f) { Shot("wall_climb"); shot = true; }
            maxY = Mathf.Max(maxY, player.transform.position.y);
            if (maxY > 28f && rig.Grounded && rig.State != RigState.WallClimb) { top = true; break; }
            yield return null;
        }
        float tEnd = Time.time;
        rig.StateChanged -= onState;
        Drive(0f, false, false);
        float rate = tClimb > 0f ? (maxY - y0) / Mathf.Max(0.01f, tEnd - tClimb) : 0f;
        Log("states: " + string.Join(" ", states));
        Log("climb rate ~" + F(rate) + " m/s (target " + F(rig.tuning.wallClimbSpeed) + "), peak y " + F(maxY));
        Check("Jog into tall wall -> WallClimb", states.Exists(s => s.Contains(">WallClimb")), string.Join(" ", states));
        Check("Wall climb is slower than wall run", rate > 2.5f && rate < rig.tuning.wallClimbSpeed + 1f, F(rate) + " m/s");
        Check("Wall climb mantles onto the roof", top && player.transform.position.y > 29.5f, "final y=" + F(player.transform.position.y));
        yield return 0.8f;
    }

    // ---- S7 ------------------------------------------------------------------------------------------------------
    static IEnumerator S7_GlideGapAndHeavyLanding()
    {
        Log("\n== S7 glide across the gap, then free-fall heavy landing ==");
        Place(new Vector3(100f, 30.4f, 150f));
        if (GameViewCapture) SetCameraYaw(47f);
        yield return 0.6f;
        Drive(1f, true, false);
        float t0 = Time.time; bool shot = false; var states = new List<string>();
        Action<RigState, RigState> onState = (a, b) => states.Add(a + ">" + b);
        rig.StateChanged += onState;
        float glideStartZ = -1f, glideStartY = 0f;
        while (Time.time - t0 < 25f)
        {
            if (rig.State == RigState.Glide && glideStartZ < 0f) { glideStartZ = player.transform.position.z; glideStartY = player.transform.position.y; }
            if (rig.State == RigState.Glide && !shot && player.transform.position.z > 205f)
            {
                var glideFx = player.GetComponent<RigTraversalVfx>();
                Check("Sustained glide lights the backpack and leaves a translucent trail",
                    glideFx.BoosterIntensity > .3f && glideFx.MotionTrailStrength > 0f && glideFx.MotionTrailStrength < .4f,
                    "light=" + F(glideFx.BoosterIntensity) + " trail=" + F(glideFx.MotionTrailStrength));
                Check("Glide sustains mild peripheral zoom", glideFx.ZoomIntensity > 0f && glideFx.ZoomIntensity < .025f, F(glideFx.ZoomIntensity));
                Shot("glide_over_gap");
                shot = true;
            }
            if (Time.time - t0 > 2f && rig.Grounded && rig.State != RigState.Glide) break;
            yield return null;
        }
        float landZ = player.transform.position.z, landY = player.transform.position.y;
        rig.StateChanged -= onState;
        Drive(0f, false, false);
        Log("states: " + string.Join(" ", states));
        Log("glide began at z=" + F(glideStartZ) + " y=" + F(glideStartY) + "; landed at z=" + F(landZ) + " y=" + F(landY) + " (deck z 235..275, top y 4)");
        Check("Glide crosses the 65 m gap onto the landing deck", landZ > 236f && landZ < 276f && landY > 3.5f && landY < 5f, "land z=" + F(landZ) + " y=" + F(landY) + " glide distance " + F(landZ - glideStartZ) + " m");
        yield return 1.0f;
        // heavy landing: jog off the roof edge without RT
        int landBefore = RigTraversalVfx.LandingShockwaves;
        int impactsBefore = BallisticVfxPool.TotalAssetStoreImpactsSpawned;
        Place(new Vector3(100f, 30.4f, 160f));
        yield return 0.5f;
        float impact = 0f; bool heavy = false;
        Action<float, bool, Vector3> onLand = (i, h, p) => { impact = i; heavy = h; };
        rig.Landed += onLand;
        Drive(1f, false, false);
        yield return Until(() => !rig.Grounded && player.transform.position.z > 171f, 6f);
        yield return Until(() => rig.Grounded, 8f);
        yield return 0.15f;
        Shot("heavy_landing_from_roof");
        rig.Landed -= onLand;
        Drive(0f, false, false);
        Log("free-fall landing impact " + F(impact) + " m/s heavy=" + heavy + " landing shockwaves +" + (RigTraversalVfx.LandingShockwaves - landBefore));
        Check("Hard landing also spawns a surface impact", BallisticVfxPool.TotalAssetStoreImpactsSpawned > impactsBefore,
            "impacts=" + (BallisticVfxPool.TotalAssetStoreImpactsSpawned - impactsBefore));
        Check("30 m fall is a heavy landing with shockwave", heavy && RigTraversalVfx.LandingShockwaves > landBefore, "impact " + F(impact) + " m/s");
        yield return 1.0f;
    }

    // ---- S8 ------------------------------------------------------------------------------------------------------
    static IEnumerator S8_Handover()
    {
        Log("\n== S8 Rig <-> Tactical handover ==");
        rig.useDebugInput = false;
        rig.profileMode = LocomotionProfileMode.Auto;
        Place(RigPos(-5f));
        yield return 0.6f;
#if ENABLE_INPUT_SYSTEM
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;   // batchmode window is never focused
        // Dedicated virtual devices: native ones are focus-gated in an unfocused batchmode editor.
        var kb = InputSystem.AddDevice<Keyboard>("RigVerifyKeyboard");
        var mouse = InputSystem.AddDevice<Mouse>("RigVerifyMouse");
        // Desktop mouse movement must not replace the virtual device between a down and up event.
        void SelectTestDevices() { kb.MakeCurrent(); mouse.MakeCurrent(); }
        InputSystem.onAfterUpdate += SelectTestDevices;
        var keys = new List<Key>();
        Action<bool, bool, bool, bool, bool> press = (w, shift, space, rmb, lmb) =>
        {
            keys.Clear();
            if (w) keys.Add(Key.W);
            if (shift) keys.Add(Key.LeftShift);
            if (space) keys.Add(Key.Space);
            InputSystem.QueueStateEvent(kb, new KeyboardState(keys.ToArray()));
            var ms = new MouseState();
            if (rmb) ms = ms.WithButton(MouseButton.Right, true);
            if (lmb) ms = ms.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(mouse, ms);
        };
        // F9 teleports to the traversal course start
        Place(new Vector3(0f, 1f, 0f));
        yield return 0.3f;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.F9));
        yield return 0.1f;
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return 0.4f;
        var startGo = GameObject.Find("RigCourseStart");
        float distToStart = startGo != null ? Vector3.Distance(player.transform.position, startGo.transform.position) : -1f;
        Check("F9 teleports the player to RigCourseStart", startGo != null && distToStart < 2.5f, "marker=" + (startGo != null) + " dist=" + F(distToStart) + " pos=" + player.transform.position);
        Place(RigPos(-5f));
        yield return 0.6f;
        // a) sprint in Rig profile
        press(true, true, false, false, false);
        yield return 1.6f;
        float rigSprint = rig.PlanarSpeed; var ownerA = rig.Owner;
        Log("a) Shift+W: owner " + ownerA + ", speed " + F(rigSprint) + " m/s, state " + rig.State + ", kb=" + (Keyboard.current != null));
        Check("Unaimed sprint runs under Rig profile at full speed", ownerA == LocomotionProfile.Rig && rigSprint > 0.95f * rig.MaxSprintSpeed, "owner=" + ownerA + " speed=" + F(rigSprint));
        var animator = player.GetComponentInChildren<Animator>();
        float cadence = animator.GetFloat("RunPlay");
        var movementFx = player.GetComponent<RigTraversalVfx>();
        var cameraFx = player.GetComponent<TacticalCharacterFx>();
        Check("Sprint uses light motion blur and peripheral zoom",
            cameraFx.CurrentMotionBlur <= .2f && movementFx.ZoomIntensity > 0f && movementFx.ZoomIntensity < .015f,
            "blur=" + F(cameraFx.CurrentMotionBlur) + " zoom=" + F(movementFx.ZoomIntensity));
        Check("Rig sprint animation rate", cadence >= 0.9f && cadence <= 1.2f, F(cadence));
        int shots = combat.ShotSequence;
        press(true, true, false, false, true);
        yield return 0.22f;
        var body = Array.Find(player.GetComponentsInChildren<SkinnedMeshRenderer>(true), r => r.name == "Nicholas_Mesh");
        int activeShapes = 0;
        if (body != null)
            for (int i = 0; i < body.sharedMesh.blendShapeCount; ++i)
                if (body.GetBlendShapeWeight(i) != 0f) ++activeShapes;
        Check("Rear camera sprint fire keeps the body visible without facial deformation",
            body != null && body.enabled && body.sharedMesh.blendShapeCount > 0 && activeShapes == 0,
            "active blend shapes=" + activeShapes);
        Check("Firing clears sprint trail and zoom and caps blur",
            movementFx.MotionTrailStrength == 0f && movementFx.DashBlurStrength == 0f &&
            movementFx.ZoomIntensity == 0f && cameraFx.CurrentMotionBlur <= .05f,
            "blur=" + F(cameraFx.CurrentMotionBlur) + " trail=" + F(movementFx.MotionTrailStrength) + " zoom=" + F(movementFx.ZoomIntensity));
        Check("Hip fire keeps sprint", combat.ShotSequence > shots && motor.OwnedByRig && rig.PlanarSpeed > 0.95f * rig.MaxSprintSpeed,
            "shots=" + (combat.ShotSequence - shots) + " speed=" + F(rig.PlanarSpeed));
        press(true, true, false, true, false);
        yield return 0.2f;
        shots = combat.ShotSequence;
        press(true, true, false, true, true);
        yield return 0.25f;
        Check("Aimed fire keeps sprint", motor.Aiming && combat.ShotSequence > shots && motor.OwnedByRig && rig.PlanarSpeed > 0.95f * rig.MaxSprintSpeed,
            "shots=" + (combat.ShotSequence - shots) + " speed=" + F(rig.PlanarSpeed));

        // Move to a clear lane, away from auto-vaults.
        press(false, false, false, false, false);
        Place(new Vector3(119f, 0.05f, -30f));
        yield return 0.5f;
        press(true, true, true, true, false);
        yield return Until(() => !rig.Grounded && rig.VerticalVelocity > 5f, 2f);
        shots = combat.ShotSequence;
        press(true, true, false, true, true);
        yield return 0.25f;
        Check("Aimed fire in flight", !rig.Grounded && motor.Aiming && motor.OwnedByRig && combat.ShotSequence > shots,
            "shots=" + (combat.ShotSequence - shots) + " state=" + rig.State);
        press(false, false, false, true, false);
        yield return Until(() => rig.Grounded, 5f);
        yield return 0.3f;
        Check("ADS after touchdown stays in Rig", motor.Aiming && rig.Grounded && motor.OwnedByRig, rig.Owner.ToString());
        press(false, false, false, false, false);
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.H));
        yield return 0.3f;
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return 0.2f;
        Check("H selects tactical pace", rig.Owner == LocomotionProfile.Tactical, rig.Owner.ToString());
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.H));
        yield return 0.2f;
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return 0.3f;
        Check("H restores Rig", motor.OwnedByRig, rig.Owner.ToString());

        int savedAmmo = combat.Ammo;
        int savedShots = combat.ShotSequence;
        var previous = combat.HeldTransform;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.R));
        yield return 0.1f;
        Check("Reload starts before holstering", combat.Reloading, "ammo=" + savedAmmo);
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.B));
        yield return 0.2f;
        press(true, true, false, true, true);
        yield return 1.1f;
        Check("B holsters, cancels reload and blocks weapon input", !combat.IsArmed && !previous.gameObject.activeSelf
            && !combat.Reloading && !motor.Aiming && combat.ShotSequence == savedShots && !combat.FlashlightOn
            && animator.GetLayerWeight(1) < 0.01f && combat.HeldTransform == null, combat.HeldName);
        Check("Unarmed sprint stays in Rig", !combat.IsArmed && motor.OwnedByRig && rig.PlanarSpeed > 0.95f * rig.MaxSprintSpeed, F(rig.PlanarSpeed));
        ExternalShotAt("unarmed_sprint", player.transform.position, new Vector3(2.5f, 1.25f, 1.7f), 1f, 48f);
        press(false, false, false, false, false);
        yield return 0.35f;
        Place(RigPos(12f));
        yield return 0.5f;
        Combatant Target(float x, float z)
        {
            var go = new GameObject("Strike target");
            go.transform.position = player.transform.position + new Vector3(x, 0f, z);
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.center = Vector3.up;
            capsule.height = 2f;
            capsule.radius = 0.27f;
            go.AddComponent<BoxCollider>().center = Vector3.up;
            var target = go.AddComponent<Combatant>();
            target.health = target.maxHealth = 1000f;
            return target;
        }
        // Read specific strike frames even when a still takes longer to render than the wind-up.
        float priorCaptureDelta = Time.captureDeltaTime;
        Time.captureFramerate = 60;
        var near = Target(0f, 1.7f);
        var far = Target(3.6f, 3.6f);
        var hidden = Target(-3f, 2.1f);
        var barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
        barrier.transform.position = player.transform.position + new Vector3(-1.7f, 1f, 1.6f);
        barrier.transform.localScale = new Vector3(0.3f, 2.5f, 2.5f);
        float hp = player.GetComponent<Combatant>().health;
        int waves = BallisticVfxPool.TotalAssetStoreShockwavesSpawned;
        yield return 0.1f;
        // Milestone 2: a slot tap starts the light attack on release, so the wind-up is timed from the release.
        press(false, false, false, false, true);
        yield return 0.05f;
        press(false, false, false, false, false);
        yield return 0.12f;
        var pelvis = animator.GetBoneTransform(HumanBodyBones.Hips);
        var wrist = animator.GetBoneTransform(HumanBodyBones.RightHand);
        var leftWrist = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        var rearHeel = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        float loadZ = player.transform.InverseTransformPoint(pelvis.position).z;
        float heelY = rearHeel.position.y;
        bool windup = near.health == 1000f && combat.Melee.Active;
        yield return 0.12f;
        ExternalShotAt("unarmed_punch", player.transform.position, new Vector3(2.3f, 1.23f, 1.1f), 1.1f, 50f);
        float drive = player.transform.InverseTransformPoint(pelvis.position).z - loadZ;
        float pivot = rearHeel.position.y - heelY;
        Check("Cross drives the hips forward and pivots off the rear foot", drive > .08f && pivot > .02f,
            "forward=" + F(drive) + " heel rise=" + F(pivot));
        float damage = 1000f - near.health;
        Check("Punch makes one contact after wind-up", windup && damage > 120f && damage <= 240f && far.health == 1000f,
            "damage=" + F(damage));
        yield return 0.32f;
        press(false, false, false, true, false);
        yield return 0.05f;
        press(false, false, false, false, false);
        yield return 0.23f;
        float overhead = Mathf.Min(wrist.position.y, leftWrist.position.y) - player.transform.position.y;
        float highHip = pelvis.position.y;
        ExternalShotAt("slam_windup", player.transform.position, new Vector3(2.3f, 1.55f, 1.2f), 1.1f, 58f);
        yield return 0.19f;
        ExternalShotAt("slam_contact", player.transform.position, new Vector3(2.3f, 1.55f, 1.2f), 1.1f, 58f);
        float low = Mathf.Max(wrist.position.y, leftWrist.position.y) - player.transform.position.y;
        Check("Overhead slam drops hips and both wrists to contact", overhead > 1.75f && low < .32f && highHip - pelvis.position.y > .32f,
            "hands=" + F(overhead) + " to " + F(low) + " hip drop=" + F(highHip - pelvis.position.y));
        float heavyHit = 1000f - near.health - damage;
        Check("Slam has radial falloff and hits each target once", heavyHit > damage && heavyHit <= 420f
            && far.health < 1000f && 1000f - far.health < heavyHit, "near=" + F(heavyHit) + " far=" + F(1000f - far.health));
        Check("Wave respects cover and excludes the player", hidden.health == 1000f && player.GetComponent<Combatant>().health == hp,
            "blocked=" + F(1000f - hidden.health));
        Check("Both strikes emit a distortion wave", BallisticVfxPool.TotalAssetStoreShockwavesSpawned == waves + 2,
            "waves=" + (BallisticVfxPool.TotalAssetStoreShockwavesSpawned - waves));
        foreach (var go in new[] { near.gameObject, far.gameObject, hidden.gameObject, barrier }) UnityEngine.Object.Destroy(go);
        yield return 0.55f;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.B));
        yield return 0.25f;
        Check("B redraws the same weapon without refilling", combat.IsArmed && previous == combat.HeldTransform
            && combat.Ammo == savedAmmo && animator.GetLayerWeight(1) > 0.99f, combat.HeldName + " ammo=" + combat.Ammo);
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return 0.1f;
        var pad = InputSystem.AddDevice<Gamepad>("RigVerifyGamepad");
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
        yield return 0.15f;
        Check("Gamepad Select holsters", !combat.IsArmed, combat.HeldName);
        // Milestone 2 remap: LB / L1 is the Power Wheel, X / Square is Rig slot 1 (tap = light on release).
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
        yield return 0.05f;
        InputSystem.QueueStateEvent(pad, new GamepadState());
        yield return 0.12f;
        Check("X / Square tap starts a punch", combat.Melee.Active && !combat.Melee.Heavy, combat.HeldName);
        yield return 0.20f;
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
        yield return 0.05f;
        InputSystem.QueueStateEvent(pad, new GamepadState());
        yield return 0.31f;
        Check("Buffered second punch plays a left hook", combat.Melee.Active && !combat.Melee.Right && !combat.Melee.Heavy
            && player.transform.InverseTransformPoint(leftWrist.position).z > .35f, "clip=" + combat.Melee.Clip?.name);
        ExternalShotAt("unarmed_hook", player.transform.position, new Vector3(-2.3f, 1.23f, 1.1f), 1.1f, 50f);
        yield return 0.4f;
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.North));
        yield return 0.05f;
        InputSystem.QueueStateEvent(pad, new GamepadState());
        yield return 0.12f;
        Check("Y / Triangle (slot 2) starts the hammer slam", combat.Melee.Active && combat.Melee.Heavy, combat.HeldName);
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
        yield return 0.2f;
        Check("Gamepad Select redraws", combat.IsArmed && combat.Ammo == savedAmmo, combat.HeldName);
        Time.captureDeltaTime = priorCaptureDelta;
        InputSystem.RemoveDevice(pad);
        press(false, false, false, false, true);
        yield return 0.2f;
        Check("Redrawn weapon fires", combat.ShotSequence > savedShots, "shots=" + (combat.ShotSequence - savedShots));
        press(false, false, false, false, false);
        yield return 0.2f;
#endif
        // Forced tactical profile: single owner, PlayerMotor pace
        rig.profileMode = LocomotionProfileMode.ForceTactical;
        yield return Until(() => rig.Owner == LocomotionProfile.Tactical, 4f);
        Check("ForceTactical hands velocity to PlayerMotor", rig.Owner == LocomotionProfile.Tactical && !motor.OwnedByRig, "owner=" + rig.Owner + " motor.OwnedByRig=" + motor.OwnedByRig);
#if ENABLE_INPUT_SYSTEM
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.W));
        yield return 1.2f;
        float walk = rig.PlanarSpeed;
        Log("f) tactical walk speed " + F(walk) + " m/s (PlayerMotor walkSpeed " + F(motor.walkSpeed) + ")");
        Check("Tactical walk pace = PlayerMotor.walkSpeed (kept, not Rig speeds)", Mathf.Abs(walk - motor.walkSpeed) < 0.5f, F(walk) + " vs " + F(motor.walkSpeed));
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Digit2));
        yield return 0.8f;
        var arm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        float forward = Vector3.Dot(wrist.position - arm.position, player.transform.forward);
        Check("One-handed hip pose holds wrist out in front", combat.Current.oneHanded && forward > 0.32f, "reach=" + F(forward));
        ExternalShotAt("pistol_ready", player.transform.position, new Vector3(2f, 1.34f, 0.9f), 1.12f, 52f);
        press(false, false, false, true, false);
        yield return 0.45f;
        ExternalShotAt("pistol_aim", player.transform.position, new Vector3(-2f, 1.34f, 0.9f), 1.12f, 52f);
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Digit1));
        InputSystem.QueueStateEvent(mouse, new MouseState());
        yield return 0.4f;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.C, Key.Q));
        yield return .35f;
        Check("Tactical crouch and held lean", motor.IsCrouching && motor.LeanAmount < -.5f, "lean=" + F(motor.LeanAmount));
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return .3f;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Space));
        yield return .1f;
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return .4f;
        Check("Jump stands up without launching", !motor.IsCrouching && motor.Grounded && !motor.OwnedByRig, rig.Owner.ToString());
        Place(new Vector3(100f, .05f, 59f));
        yield return .3f;
        InputSystem.QueueStateEvent(kb, new KeyboardState(Key.X));
        yield return .25f;
        press(false, false, false, true, false);
        yield return .4f;
        Check("Low cover and aim pop-up", motor.InCover && motor.Aiming && motor.CoverPeeking && motor.CoverPopUpBlend > .75f,
            motor.CurrentCoverHeight + " pop=" + F(motor.CoverPopUpBlend));
        press(false, false, true, false, false);
        yield return .1f;
        press(false, false, false, false, false);
        yield return .25f;
        Check("Jump leaves cover without launching", !motor.InCover && motor.Grounded && !motor.OwnedByRig, rig.Owner.ToString());
        motor.SetCrouch(false);
        yield return .4f;
        InputSystem.onAfterUpdate -= SelectTestDevices;
        InputSystem.RemoveDevice(kb);
        InputSystem.RemoveDevice(mouse);
#endif
        rig.profileMode = LocomotionProfileMode.Auto;
        yield return 0.6f;
        rig.useDebugInput = true;
        Drive(0f, false, false);
    }

    // The open course has little detail to refract. Use the arena markings and
    // fixtures as a reference behind the same pooled Mirza burst with a fixed view.
    static IEnumerator RingCapture()
    {
        Place(new Vector3(0f, .05f, -14.8f));
        Drive(0f, false, false);
        yield return .8f;
        // One isolated pulse at the same scale, opacity and speed as an air dash.
        // The detailed arena background makes the refracted edges easier to see.
        Shot("mirza_reference");
        yield return .1f;
        var center = cam.transform.position + cam.transform.forward * 5f + cam.transform.right * .8f;
        var fx = player.GetComponent<RigTraversalVfx>();
        Check("Mirza game camera burst", BallisticVfxPool.SpawnShockwave(ShockwaveVfxKind.MirzaBlastSecondary,
            center, Quaternion.identity, fx.dashScale * 3.6f, fx.distortionOpacity, 2.4f), "secondary");
        yield return .10f;
        Shot("mirza_expanding");
        yield return .10f;
        Shot("mirza_peak");
        yield return .6f;
    }

    static IEnumerator FallDamageProfiles()
    {
        var actor = player.GetComponent<Combatant>();
        float health = actor.health, maxHealth = actor.maxHealth;
        bool original = rig.tuning.negateFallDamage;
        Check("Rig fall absorption defaults on", original, "setting=" + original);
        Drive(0f, false, false);
        foreach (var mode in new[] { LocomotionProfileMode.ForceRig, LocomotionProfileMode.ForceTactical, LocomotionProfileMode.ForceRig })
        {
            rig.profileMode = mode;
            actor.maxHealth = actor.health = 1000f;
            Place(new Vector3(118f, .05f, 20f));
            yield return .5f;
            bool tactical = mode == LocomotionProfileMode.ForceTactical;
            bool protectedFall = !tactical && rig.tuning.negateFallDamage;
            Place(new Vector3(118f, 8f, 20f));
            yield return Until(() => !motor.Grounded, .6f);
            bool correctOwner = motor.OwnedByRig != tactical && !motor.Grounded;
            yield return Until(() => motor.Grounded, 3f);
            yield return .15f;
            float damage = actor.maxHealth - actor.health;
            Check("Fall damage " + mode + " immunity=" + rig.tuning.negateFallDamage,
                correctOwner && motor.Grounded && (protectedFall ? damage == 0 : damage > 0), "damage=" + F(damage));
            if (tactical) rig.tuning.negateFallDamage = false;
        }
        rig.tuning.negateFallDamage = original;
        rig.profileMode = LocomotionProfileMode.Auto;
        actor.maxHealth = maxHealth;
        actor.health = health;
    }

    static IEnumerator S9_Impacts()
    {
        Log("\n== S9 Jump, touchdown and damage effects ==");
        Place(RigPos(0f));
        Drive(0f, false, false);
        yield return 0.6f;
        int launches = RigTraversalVfx.LaunchShockwaves;
        int landings = RigTraversalVfx.LandingShockwaves;
        int impacts = BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Concrete);
        Drive(0f, false, true);
        yield return null;
        Drive(0f, false, false);
        yield return Until(() => !rig.Grounded, 1f);
        yield return 0.08f;
        Shot("tap_jump");
        yield return Until(() => rig.Grounded, 3f);
        yield return 0.07f;
        Shot("light_landing");
        Check("Tap jump fires one launch shockwave", RigTraversalVfx.LaunchShockwaves == launches + 1,
            "launches=" + (RigTraversalVfx.LaunchShockwaves - launches));
        int count = BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Concrete) - impacts;
        Check("Light touchdown emits one impact without a heavy shockwave",
            count == 1 && RigTraversalVfx.LandingShockwaves == landings, "impacts=" + count);
        yield return 0.6f;
        var victim = player.GetComponent<Combatant>();
        int hits = BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Combatant);
        Vector3 point = player.transform.position + Vector3.up * 1.25f - Vector3.forward * 0.2f;
        victim.TakeDamage(30f, null, point, Vector3.forward);
        yield return 0.05f;
        Shot("heavy_damage");
        var damageFx = player.GetComponent<RigTraversalVfx>();
        Check("Taking damage briefly reverses peripheral zoom", damageFx.ZoomIntensity < 0f, F(damageFx.ZoomIntensity));
        Check("Damage has no screen-wide impact frame",
            !Array.Exists(cam.GetComponentsInChildren<ParticleSystem>(), ps => ps.name == "Impact Frame" && ps.particleCount > 0),
            "localized impact only");
        Check("Heavy non-bullet damage emits one combatant impact",
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Combatant) == hits + 1, "damage=" + F(victim.LastDamage));
        victim.TakeDamage(30f, null, point, Vector3.forward, Vector3.back);
        Check("Heavy bullet impact is not duplicated",
            BallisticVfxPool.GetAssetStoreImpactSpawns(ImpactVfxCategory.Combatant) == hits + 2, "damage=" + F(victim.LastDamage));
        yield return .3f;
        Check("Damage zoom fades", damageFx.ZoomIntensity == 0f, F(damageFx.ZoomIntensity));

        // Durability and non-lethal explosive knockback
        Check("Player has increased durability (>= 400 max HP)", victim.maxHealth >= 400f, "maxHealth=" + F(victim.maxHealth));
        Place(RigPos(0f));
        Drive(0f, false, false);
        yield return 0.4f;
        victim.health = 25f; // Low HP: a massive nearby blast must still leave the player alive and launch them
        Vector3 blastPos = player.transform.position - player.transform.forward * 2.0f + Vector3.up * 0.5f;
        Vector3 startPos = player.transform.position;
        Blast.Explode(blastPos, 9f, 500f, null, null, 0f);
        int stuckOnPlayer = 0;
        foreach (var tr in player.GetComponentsInChildren<Transform>(true))
            if (tr.name.Contains("Decal")) stuckOnPlayer++;
        Check("Explosions never parent decals onto the player", stuckOnPlayer == 0, "decalsOnPlayer=" + stuckOnPlayer);
        yield return 0.25f;
        float distFlown = Vector3.Distance(player.transform.position, startPos);
        Check("Massive explosion sends the player flying without killing them",
            victim.Alive && victim.health >= 1f && !rig.Grounded && distFlown > 2.5f && player.transform.position.y > startPos.y + 1.0f,
            $"alive={victim.Alive} hp={F(victim.health)} grounded={rig.Grounded} flew={F(distFlown)}m y={F(player.transform.position.y)}");
        yield return Until(() => rig.Grounded, 6f);
        Check("Player survives landing after explosive launch", victim.Alive && victim.health >= 1f, "hp=" + F(victim.health));
        victim.health = victim.maxHealth;
    }

    static IEnumerator S10_HeavyObjectPickupThrow()
    {
        Log("\n== S10 large object pickup, overhead carry and throw animation ==");
        Place(RigPos(0f));
        Drive(0f, false, false);
        yield return 0.5f;

        var set = Resources.Load<RigHeavyObjectSet>("HeavyLift/LargeObject");
        Check("Heavy object animation set baked and loadable",
            set != null && set.pickup != null && set.carry != null && set.throwClip != null,
            set != null ? $"pickup={F(set.pickup?.length ?? 0)}s carry={F(set.carry?.length ?? 0)}s throw={F(set.throwClip?.length ?? 0)}s" : "missing");
        if (set == null || set.pickup == null || set.carry == null || set.throwClip == null) yield break;

        var grabber = player.GetComponent<CarGrabber>() ?? player.AddComponent<CarGrabber>();
        var anim = player.GetComponentInChildren<Animator>();
        var lHand = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
        var rHand = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
        var headBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
        var hipsBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;

        GameObject propGo = null;
        var carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Levels/Zone1/Vehicles/Z1_Car_N_Muscle_Car_10.prefab");
        if (carPrefab != null)
        {
            propGo = UnityEngine.Object.Instantiate(carPrefab, player.transform.position + player.transform.forward * 2.6f, Quaternion.LookRotation(player.transform.right, Vector3.up));
        }
        else
        {
            propGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            propGo.name = "HeavyProp";
            propGo.transform.position = player.transform.position + player.transform.forward * 2.6f + Vector3.up * 0.7f;
            propGo.transform.localScale = new Vector3(1.9f, 1.4f, 4.2f);
            var rb = propGo.AddComponent<Rigidbody>();
            rb.mass = 1500f;
            propGo.AddComponent<CarAgent>();
        }
        var vehicle = propGo.GetComponent<VehicleBody>();
        vehicle.Init();

        bool wasArmed = combat != null && combat.IsArmed;
        float standHipsY = hipsBone != null ? hipsBone.position.y : player.transform.position.y + 0.9f;
        bool grabbed = grabber.TryGrab(vehicle);
        Check("TryGrab starts pickup phase and stows weapon",
            grabbed && grabber.CurrentPhase == CarGrabber.Phase.PickingUp && (combat == null || !combat.IsArmed),
            "phase=" + grabber.CurrentPhase + " armed=" + (combat != null && combat.IsArmed));

        // Grab contact squat frame
        yield return Mathf.Max(0.05f, set.GrabTime - 0.02f);
        float squatHipsY = hipsBone != null ? hipsBone.position.y : standHipsY;
        ExternalShotAt("heavy_pickup_squat", player.transform.position, new Vector3(3.6f, 1.5f, 1.6f), 1.0f, 52f);
        Check("Pickup animation drops into a deep squat at grab contact",
            squatHipsY < standHipsY - 0.15f && grabber.AnimActive,
            $"standHipsY={F(standHipsY)} squatHipsY={F(squatHipsY)}");

        // Mid-heave lifting up
        yield return 0.18f;
        ExternalShotAt("heavy_pickup_lift", player.transform.position, new Vector3(3.8f, 1.8f, 1.4f), 1.3f, 52f);

        // Settle into overhead carry
        yield return 0.55f;
        float handsY = (lHand != null && rHand != null) ? 0.5f * (lHand.position.y + rHand.position.y) : 0f;
        float headY = headBone != null ? headBone.position.y : player.transform.position.y + 1.65f;
        ExternalShotAt("heavy_carry_overhead", player.transform.position, new Vector3(4.6f, 2.3f, 1.6f), 1.9f, 54f);
        Shot("heavy_carry_followcam");
        Check("Pickup completes into overhead carry with hands raised above head",
            grabber.CurrentPhase == CarGrabber.Phase.Holding && handsY > headY + 0.12f
            && vehicle.transform.position.y > player.transform.position.y + 2.5f,
            $"phase={grabber.CurrentPhase} handsY={F(handsY)} headY={F(headY)} carY={F(vehicle.transform.position.y)}");

        // Sprint while carrying overhead (lower body runs, arms stay raised)
        Drive(1f, true, false);
        yield return 0.45f;
        float sprintHandsY = (lHand != null && rHand != null) ? 0.5f * (lHand.position.y + rHand.position.y) : 0f;
        float sprintHeadY = headBone != null ? headBone.position.y : player.transform.position.y + 1.65f;
        ExternalShotAt("heavy_carry_sprint", player.transform.position, new Vector3(4.8f, 2.3f, 1.4f), 1.9f, 54f);
        Check("Running while carrying keeps both hands raised overhead",
            rig.PlanarSpeed > 4f && sprintHandsY > sprintHeadY + 0.10f,
            $"speed={F(rig.PlanarSpeed)} handsY={F(sprintHandsY)} headY={F(sprintHeadY)}");
        Drive(0f, false, false);
        yield return 0.45f;

        // Throw: wind-up -> explosive release -> weapon restore
        grabber.Toggle(player.transform.forward);
        Check("Toggle while holding starts throw windup before release",
            grabber.CurrentPhase == CarGrabber.Phase.Throwing && vehicle.mode == VehicleBody.Mode.Held,
            "phase=" + grabber.CurrentPhase + " mode=" + vehicle.mode);

        yield return set.ReleaseTime * 0.58f;
        ExternalShotAt("heavy_throw_windup", player.transform.position, new Vector3(4.6f, 2.2f, 1.4f), 1.7f, 54f);

        yield return set.ReleaseTime * 0.52f;
        ExternalShotAt("heavy_throw_release", player.transform.position, new Vector3(4.8f, 2.2f, 2.0f), 1.7f, 54f);
        Check("Throw releases object at release frame with high velocity",
            vehicle.mode == VehicleBody.Mode.Thrown && vehicle.rb != null && vehicle.rb.linearVelocity.magnitude > 20f,
            $"mode={vehicle.mode} speed={F(vehicle.rb != null ? vehicle.rb.linearVelocity.magnitude : 0f)}");

        yield return 0.65f;
        Check("Throw finishes cleanly back to Idle and restores weapon",
            grabber.CurrentPhase == CarGrabber.Phase.Idle && (!wasArmed || (combat != null && combat.IsArmed)),
            "phase=" + grabber.CurrentPhase + " armed=" + (combat != null && combat.IsArmed));

        if (propGo != null) UnityEngine.Object.Destroy(propGo);
        yield return 0.2f;
    }
}
