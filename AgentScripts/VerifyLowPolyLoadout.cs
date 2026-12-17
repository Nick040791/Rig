using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

public static class VerifyLowPolyLoadout
{
    const string EvidenceRoot = "Screenshots/lowpoly_loadout";
    static readonly string[] PackWeapons =
    {
        "AK74", "Bennelli_M4", "Flash", "M107", "M1911", "M2_50cal",
        "M249", "M4_8", "RGD-5", "RPG7", "Smoke", "Uzi"
    };

    static bool driveInput;
    static bool inputDriverAttached;
    static MouseState drivenMouse;
    static KeyboardState drivenKeys;
    static StringBuilder log;
    static int passed, failed;

    public static async Task<string> RunAll()
    {
        if (!Application.isPlaying) return "ERROR: Play Mode required";
        Directory.CreateDirectory(EvidenceRoot);
        log = new StringBuilder();
        passed = failed = 0;
        PlayerCombat combat = null;
        try
        {
            combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            if (combat == null)
            {
                var prefab = Resources.Load<GameObject>("NicholasTacticalPlayer");
                Check("Player prefab loads", prefab != null, "Assets/Resources/NicholasTacticalPlayer.prefab");
                if (prefab == null) return Finish();
                var player = UnityEngine.Object.Instantiate(prefab, new Vector3(0f, 0.05f, 0f), Quaternion.identity);
                player.name = "Player";
                combat = player.GetComponent<PlayerCombat>();
            }
            else combat.gameObject.name = "Player";

            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                camGo.tag = "MainCamera";
                cam = camGo.GetComponent<Camera>();
            }
            var ots = cam.GetComponent<OverShoulderCamera>() ?? cam.gameObject.AddComponent<OverShoulderCamera>();
            ots.target = combat.transform;
            foreach (var bot in UnityEngine.Object.FindObjectsByType<BotBrain>()) bot.enabled = false;
            CreateTestArea();
            BallisticVfxPool.WarmUp();
            StartDrivenInput();
            DriveMouse(0);
            drivenKeys = new KeyboardState();
            combat.Equip(0, true);
            SetView(ots, false, 0f, 4f);
            await Task.Delay(700);
            await WaitFrames(4);

            Check("Exact inventory size", PlayerCombat.Loadout.Length == 13, "13 entries = P90 + 12 pack weapons");
            foreach (string name in PackWeapons)
                Check("Pack entry present: " + name, PlayerCombat.Loadout.Count(w => w.name == name) == 1, "one distinct usable entry");
            Check("All weapons initially available", Enumerable.Range(0, PlayerCombat.Loadout.Length).All(combat.IsAvailable), "all 13 selectable");
            Check("Attachments excluded", new[] { "ANPEQ15", "ELCAN", "SR_Scope_00", "TAN_LR_Scope_01" }.All(n => PlayerCombat.Loadout.All(w => w.name != n)), "four attachment prefabs are not loadout slots");

            for (int i = 0; i < PlayerCombat.Loadout.Length; i++)
            {
                var spec = PlayerCombat.Loadout[i];
                log.AppendLine($"INVENTORY {i}: {spec.name} | {spec.model} | {spec.kind} | auto={spec.automatic} | pellets={spec.pellets} | damage={spec.damage} | interval={spec.interval} | mag={spec.mag} | reload={spec.reload} | spread={spec.spread} | range={spec.maxRange} | muzzle={spec.muzzlePos} | anim={spec.AnimationIndex}");
                Check("Prefab/audio: " + spec.name, Resources.Load<GameObject>(spec.model) != null && Resources.Load<WeaponAudioLibrary>("WeaponAudioLibrary")?.For(spec.name) != null, spec.model);
            }

            await Cycle(combat, 1);
            bool firstCycleValid = ValidateCurrent(combat, out string firstCycleDetail);
            Check("Forward cycle 01", combat.Index == 1 && firstCycleValid, firstCycleDetail);
            combat.SetAvailable(1, false);
            await Cycle(combat, 1);
            Check("Availability skips forward", combat.Index == 2, "M1911 unavailable: index 0 -> Uzi index 2");
            await Cycle(combat, -1);
            Check("Availability skips backward", combat.Index == 0, "Uzi index 2 -> P90 index 0");
            combat.SetAvailable(1, true);
            await Task.Delay(320);
            for (int i = 1; i < PlayerCombat.Loadout.Length; i++) combat.SetAvailable(i, false);
            bool cycledWithoutAvailability = combat.Cycle(1);
            Check("No available alternate is safe", !cycledWithoutAvailability && combat.Index == 0, "index remains valid with one available weapon");
            for (int i = 0; i < PlayerCombat.Loadout.Length; i++) combat.SetAvailable(i, true);
            await Task.Delay(320);

            combat.Equip(0, true);
            await Task.Delay(350);
            for (int step = 1; step <= PlayerCombat.Loadout.Length; step++)
            {
                await ScrollCycle(combat, 1);
                int expected = step % PlayerCombat.Loadout.Length;
                bool forwardValid = ValidateCurrent(combat, out string forwardDetail);
                Check($"Mouse wheel forward {step:00}", combat.Index == expected && forwardValid, forwardDetail);
            }
            for (int step = 1; step <= PlayerCombat.Loadout.Length; step++)
            {
                await ScrollCycle(combat, -1);
                int expected = (PlayerCombat.Loadout.Length - step) % PlayerCombat.Loadout.Length;
                bool backwardValid = ValidateCurrent(combat, out string backwardDetail);
                Check($"Mouse wheel backward {step:00}", combat.Index == expected && backwardValid, backwardDetail);
            }

            for (int i = 0; i < PlayerCombat.Loadout.Length; i++)
                await TestWeapon(combat, ots, i);

            int detonatedBeforeWait = PlayerCombatProjectile.TotalDetonated;
            await Task.Delay(8500);
            await WaitFrames(3);
            Check("All four projectiles detonated", PlayerCombatProjectile.TotalLaunched >= 4 && PlayerCombatProjectile.TotalDetonated >= 4,
                $"launched={PlayerCombatProjectile.TotalLaunched} detonated={PlayerCombatProjectile.TotalDetonated} beforeWait={detonatedBeforeWait}");
            Check("Smoke cloud effect exists", GameObject.Find("SmokeGrenade_Cloud") != null, "timed smoke particle cloud");
            Check("No live projectile remains", UnityEngine.Object.FindObjectsByType<PlayerCombatProjectile>().Length == 0, "rocket and all throwables completed");

            var library = Resources.Load<WeaponAudioLibrary>("WeaponAudioLibrary");
            Check("Explosion audio wired", library != null && library.explosion != null, library != null && library.explosion != null ? library.explosion.name : "missing");
            combat.Equip(0, true);
            SetView(ots, false, 0f, 4f);
            DriveMouse(0);
            await Task.Delay(300);
        }
        catch (Exception ex)
        {
            failed++;
            log.AppendLine("[FAIL] Harness exception: " + ex);
        }
        finally
        {
            StopDrivenInput();
        }
        return Finish();
    }

    static async Task TestWeapon(PlayerCombat combat, OverShoulderCamera ots, int index)
    {
        var spec = PlayerCombat.Loadout[index];
        combat.Equip(index, true);
        SetView(ots, false, 0f, 4f);
        DriveMouse(0);
        await Task.Delay(420);
        await WaitFrames(3);
        Check("Runtime model: " + spec.name, ValidateCurrent(combat, out string modelDetail), modelDetail);
        Capture(spec.name + "_01_third_person.png");
        await WaitFrames(2);

        SetView(ots, true, 0f, 0f);
        DriveMouse(2);
        await Task.Delay(500);
        await WaitFrames(3);
        var tactical = combat.GetComponentInChildren<TacticalCharacterAnimation>(true);
        var motor = combat.GetComponent<PlayerMotor>();
        var animator = combat.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        Check("Aim integration: " + spec.name,
            motor != null && motor.Aiming && tactical != null && tactical.AimBlend > 0.95f && animator != null && animator.GetInteger("Weapon") == spec.AnimationIndex,
            $"aiming={(motor != null && motor.Aiming)} blend={(tactical != null ? tactical.AimBlend : -1f):F2} weaponParam={(animator != null ? animator.GetInteger("Weapon") : -1)} expected={spec.AnimationIndex}");
        var adsCam = Camera.main;
        var adsHeld = combat.HeldTransform;
        if (adsCam != null && adsHeld != null)
        {
            Quaternion adsCanon = adsHeld.rotation * Quaternion.Inverse(Quaternion.Euler(spec.mountEuler));
            Vector3 sightWorld = adsHeld.position + adsCanon * spec.sightCanonical;
            Vector3 viewport = adsCam.WorldToViewportPoint(sightWorld);
            float offCenter = new Vector2(viewport.x - 0.5f, viewport.y - 0.5f).magnitude;
            float sightAngle = Vector3.Angle(adsCanon * Vector3.forward, adsCam.transform.forward);
            Check("ADS sight alignment: " + spec.name, viewport.z > 0f && offCenter < 0.02f && sightAngle < 2f,
                $"sight viewport=({viewport.x:F3},{viewport.y:F3}) offCenter={offCenter:F3} depth={viewport.z:F2}m barrelVsCamera={sightAngle:F1}deg");
        }
        else Check("ADS sight alignment: " + spec.name, false, "missing camera or held weapon");
        Capture(spec.name + "_02_ads.png");
        await WaitFrames(2);

        int ammoBefore = combat.Ammo;
        int sequenceBefore = combat.ShotSequence;
        int flashBefore = BallisticVfxPool.TotalMuzzleFlashes;
        int tracerBefore = BallisticVfxPool.TotalTracersSpawned;
        int shellBefore = BallisticVfxPool.TotalShellsEjected;
        int projectileBefore = PlayerCombatProjectile.TotalLaunched;
        DriveMouse(3);
        await WaitFrames(3);
        bool audioPlaying = combat.GetComponents<AudioSource>().Any(s => s.isPlaying);
        float recoil = tactical != null ? tactical.Recoil : -1f;
        Capture(spec.name + "_03_fire.png");
        DriveMouse(2);
        await WaitFrames(2);
        int consumed = ammoBefore - combat.Ammo;
        Check("Fire input: " + spec.name,
            combat.ShotSequence > sequenceBefore && (spec.automatic ? consumed >= 1 : consumed == 1) && recoil > 0f,
            $"ammo={ammoBefore}->{combat.Ammo} consumed={consumed} sequence={sequenceBefore}->{combat.ShotSequence} recoil={recoil:F2} audioPlaying={audioPlaying}");

        if (spec.kind == PlayerWeaponKind.Hitscan)
        {
            Check("Gun VFX/audio: " + spec.name,
                BallisticVfxPool.TotalMuzzleFlashes > flashBefore && BallisticVfxPool.TotalTracersSpawned >= tracerBefore + spec.pellets && audioPlaying &&
                (!spec.ejectShells || BallisticVfxPool.TotalShellsEjected > shellBefore),
                $"flash={flashBefore}->{BallisticVfxPool.TotalMuzzleFlashes} tracers={tracerBefore}->{BallisticVfxPool.TotalTracersSpawned} shells={shellBefore}->{BallisticVfxPool.TotalShellsEjected}");
        }
        else
        {
            Check("Projectile launch: " + spec.name, PlayerCombatProjectile.TotalLaunched == projectileBefore + 1 && audioPlaying,
                $"projectiles={projectileBefore}->{PlayerCombatProjectile.TotalLaunched} muzzleFlash={flashBefore}->{BallisticVfxPool.TotalMuzzleFlashes}");
        }

        if (spec.name == "RPG7")
        {
            var loadedRocket = combat.HeldTransform.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Rocket");
            Check("RPG loaded round hides after firing", loadedRocket != null && !loadedRocket.gameObject.activeSelf, "launcher tube is empty until reload/equip");
        }
        DriveMouse(0);
        await Task.Delay(120);
    }

    static bool ValidateCurrent(PlayerCombat combat, out string detail)
    {
        var spec = combat.Current;
        var held = combat.HeldTransform;
        if (held == null || combat.muzzle == null)
        {
            detail = $"{combat.Index}:{spec.name} missing held model or muzzle";
            return false;
        }
        var prefab = Resources.Load<GameObject>(spec.model);
        int activeRoots = combat.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("HeldWeapon_") && t.gameObject.activeInHierarchy);
        int expectedMeshes = prefab != null ? prefab.GetComponentsInChildren<MeshFilter>(true).Length : -1;
        int actualMeshes = held.GetComponentsInChildren<MeshFilter>(true).Count(t => !HasMuzzleAncestor(t.transform));
        bool meshesValid = held.GetComponentsInChildren<MeshFilter>(true).All(m => m.sharedMesh != null);
        Quaternion canon = held.rotation * Quaternion.Inverse(Quaternion.Euler(spec.mountEuler));
        Vector3 muzzleCanonical = Quaternion.Inverse(canon) * (combat.muzzle.position - held.position);
        float muzzleError = Vector3.Distance(muzzleCanonical, spec.muzzlePos);
        float forwardDot = Vector3.Dot(combat.muzzle.forward, canon * Vector3.forward);
        var animator = combat.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        int weaponParam = animator != null ? animator.GetInteger("Weapon") : -1;
        bool m2GunOnly = spec.name != "M2_50cal" || (held.childCount == 2 && held.GetChild(0).name == "Gun");
        bool ok = combat.HeldName == spec.name && held.name == "HeldWeapon_" + spec.name && activeRoots == 1 &&
            prefab != null && expectedMeshes == actualMeshes && meshesValid && muzzleError < 0.002f && forwardDot > 0.999f &&
            weaponParam == spec.AnimationIndex && m2GunOnly;
        detail = $"index={combat.Index} name={combat.HeldName} roots={activeRoots} meshes={actualMeshes}/{expectedMeshes} muzzleError={muzzleError:F4} fwdDot={forwardDot:F3} anim={weaponParam}/{spec.AnimationIndex} m2GunOnly={m2GunOnly}";
        return ok;
    }

    static bool HasMuzzleAncestor(Transform transform)
    {
        while (transform != null)
        {
            if (transform.name == "Muzzle" || transform.name == "CinematicFlashlight") return true;
            transform = transform.parent;
        }
        return false;
    }

    static async Task ScrollCycle(PlayerCombat combat, int direction)
    {
        DriveMouse(0, new Vector2(0f, direction * 120f));
        await WaitFrames(1);
        DriveMouse(0);
        await Task.Delay(340);
        await WaitFrames(2);
    }

    static async Task Cycle(PlayerCombat combat, int direction)
    {
        combat.Cycle(direction);
        await Task.Delay(340);
        await WaitFrames(2);
    }

    static void CreateTestArea()
    {
        if (GameObject.Find("LOWPOLY_QA_ROOT") != null) return;
        var root = new GameObject("LOWPOLY_QA_ROOT");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "QA_Floor";
        floor.transform.SetParent(root.transform, false);
        floor.transform.position = new Vector3(0f, -0.10f, 5f);
        floor.transform.localScale = new Vector3(20f, 0.20f, 30f);
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "QA_BallisticWall";
        wall.transform.SetParent(root.transform, false);
        wall.transform.position = new Vector3(0f, 2f, 18f);
        wall.transform.localScale = new Vector3(12f, 4f, 0.25f);
        var lightGo = new GameObject("QA_Light");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.rotation = Quaternion.Euler(35f, -25f, 0f);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.4f;
    }

    static void SetView(OverShoulderCamera ots, bool firstPerson, float yaw, float pitch)
    {
        ots.SetFirstPerson(firstPerson);
        typeof(OverShoulderCamera).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, yaw);
        typeof(OverShoulderCamera).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, pitch);
        typeof(OverShoulderCamera).GetField("pivotInitialized", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, false);
    }

    static void Capture(string filename)
    {
        ScreenCapture.CaptureScreenshot(EvidenceRoot + "/" + filename);
        log.AppendLine("SCREENSHOT " + EvidenceRoot + "/" + filename);
    }

    static void Check(string name, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}");
    }

    static string Finish()
    {
        string summary = $"LowPoly loadout verification: {passed} passed, {failed} failed";
        log.AppendLine(summary);
        File.WriteAllText(EvidenceRoot + "/verification.log", log.ToString());
        Debug.Log(summary + ". Evidence: " + EvidenceRoot);
        return summary;
    }

    static async Task WaitFrames(int count)
    {
        int target = Time.frameCount + count;
        while (Time.frameCount < target) await Task.Delay(16);
    }

    static void DriveInputAfterUpdate()
    {
        if (!driveInput) return;
        if (Keyboard.current != null) InputState.Change(Keyboard.current, drivenKeys);
        if (Mouse.current != null) InputState.Change(Mouse.current, drivenMouse);
    }

    static void StartDrivenInput()
    {
        drivenMouse = new MouseState();
        drivenKeys = new KeyboardState();
        if (!inputDriverAttached)
        {
            InputSystem.onAfterUpdate += DriveInputAfterUpdate;
            inputDriverAttached = true;
        }
        driveInput = true;
    }

    static void StopDrivenInput()
    {
        driveInput = false;
        drivenMouse = new MouseState();
        drivenKeys = new KeyboardState();
        if (Mouse.current != null) InputState.Change(Mouse.current, drivenMouse);
        if (Keyboard.current != null) InputState.Change(Keyboard.current, drivenKeys);
        if (inputDriverAttached)
        {
            InputSystem.onAfterUpdate -= DriveInputAfterUpdate;
            inputDriverAttached = false;
        }
    }

    static void DriveMouse(ushort buttons, Vector2 scroll = default)
    {
        drivenMouse = new MouseState
        {
            buttons = buttons,
            scroll = scroll,
            position = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero
        };
    }
}
