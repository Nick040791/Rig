using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using System;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

public static class TacticalRuntimeAudit
{
    static GameObject Player => GameObject.Find("Player");
    static Camera Cam => Camera.main;

    public static string Run()
    {
        var p = Player; var cam = Cam;
        if (p == null || cam == null) return "missing player/camera";
        var motor = p.GetComponent<PlayerMotor>();
        var ots = cam.GetComponent<OverShoulderCamera>();
        var combat = p.GetComponent<PlayerCombat>();
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var tac = p.GetComponentInChildren<TacticalCharacterAnimation>(true);
        var head = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
        var weapon = combat != null ? combat.HeldTransform : null;
        var muzzle = combat != null ? combat.muzzle : null;
        var sb = new StringBuilder();
        sb.AppendLine($"scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name} frame={Time.frameCount} time={Time.time:F2}");
        sb.AppendLine($"player pos={p.transform.position:F4} rot={p.transform.eulerAngles:F3} aimYaw={(motor != null ? motor.AimYaw : 0):F2} rootTurn={(motor != null ? motor.RootTurnSpeed : 0):F2} speed={(motor != null ? motor.PlanarSpeed : 0):F3} aiming={(motor != null && motor.Aiming)} lean={(motor != null ? motor.LeanAmount : 0):F3} leanTarget={(motor != null ? motor.LeanTarget : 0)}");
        sb.AppendLine($"camera pos={cam.transform.position:F4} rot={cam.transform.eulerAngles:F3} fov={cam.fieldOfView:F2} first={(ots != null && ots.firstPerson)} yaw={(ots != null ? ots.Yaw : 0):F2} pitch={(ots != null ? ots.Pitch : 0):F2}");
        if (head != null) sb.AppendLine($"head pos={head.position:F4} viewport={cam.WorldToViewportPoint(head.position):F4}");
        if (tac != null) sb.AppendLine($"eyeStabilized={tac.GetStabilizedEyePosition(p.transform.position + Vector3.up * 1.79f, ots != null ? ots.Yaw : 0, ots != null ? ots.Pitch : 0, motor != null ? motor.LeanAmount : 0):F4}");
        if (weapon != null)
        {
            sb.AppendLine($"weapon={weapon.name} pos={weapon.position:F4} rot={weapon.rotation.eulerAngles:F3} mountEuler={combat.Current.mountEuler:F3} muzzleSpec={combat.Current.muzzlePos:F4}");
            var canonRot = weapon.rotation * Quaternion.Inverse(Quaternion.Euler(combat.Current.mountEuler));
            var muzzleCanonical = Quaternion.Inverse(canonRot) * (muzzle.position - weapon.position);
            sb.AppendLine($"muzzle pos={muzzle.position:F4} fwd={muzzle.forward:F4} canonicalPos={muzzleCanonical:F4} expectedCanonical={Quaternion.Euler(combat.Current.mountEuler) * combat.Current.muzzlePos:F4} viewport={cam.WorldToViewportPoint(muzzle.position):F4}");
            sb.AppendLine(MuzzleGeometry(weapon.gameObject, canonRot, weapon.position));
        }
        return sb.ToString();
    }

    static string MuzzleGeometry(GameObject weapon, Quaternion canonRot, Vector3 origin)
    {
        var pts = new System.Collections.Generic.List<Vector3>();
        foreach (var mf in weapon.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || HasMuzzleAncestor(mf.transform)) continue;
            foreach (var v in mf.sharedMesh.vertices) pts.Add(Quaternion.Inverse(canonRot) * (mf.transform.TransformPoint(v) - origin));
        }
        foreach (var sr in weapon.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (sr.sharedMesh == null || HasMuzzleAncestor(sr.transform)) continue;
            var baked = new Mesh();
            sr.BakeMesh(baked, false);
            foreach (var v in baked.vertices)
            {
                Vector3 world = sr.transform.rotation * v + sr.transform.position;
                pts.Add(Quaternion.Inverse(canonRot) * (world - origin));
            }
            UnityEngine.Object.Destroy(baked);
        }
        if (pts.Count == 0) return "geometry=none";
        float maxZ = pts.Max(v => v.z);
        var tip = pts.Where(v => v.z >= maxZ - 0.0015f).ToArray();
        Vector3 center = tip.Aggregate(Vector3.zero, (a, b) => a + b) / tip.Length;
        return $"geometry verts={pts.Count} maxZ={maxZ:F4} tipCenter={center:F4} tipSamples={tip.Length} muzzleError={Vector3.Distance(center, new Vector3(0,0,maxZ)):F4}";
    }

    static bool HasMuzzleAncestor(Transform t)
    {
        while (t != null)
        {
            if (t.name == "Muzzle" || t.name == "CinematicFlashlight") return true;
            t = t.parent;
        }
        return false;
    }

    public static void SetView(bool firstPerson, float yaw, float pitch)
    {
        var cam = Cam; var ots = cam != null ? cam.GetComponent<OverShoulderCamera>() : null;
        if (ots == null) return;
        ots.SetFirstPerson(firstPerson);
        typeof(OverShoulderCamera).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, yaw);
        typeof(OverShoulderCamera).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, pitch);
        typeof(OverShoulderCamera).GetField("pivotInitialized", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(ots, false);
    }

    static void ResetLean()
    {
        var p = Player; var motor = p != null ? p.GetComponent<PlayerMotor>() : null;
        if (motor == null) return;
        typeof(PlayerMotor).GetField("leanToggle", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, 0);
        typeof(PlayerMotor).GetField("qDownTime", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, -10f);
        typeof(PlayerMotor).GetField("eDownTime", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, -10f);
        typeof(PlayerMotor).GetProperty("LeanAmount")?.SetValue(motor, 0f);
        typeof(PlayerMotor).GetProperty("LeanTarget")?.SetValue(motor, 0);
    }

    static bool driveInput;
    static bool inputDriverAttached;
    static KeyboardState drivenKeys;
    static MouseState drivenMouse;

    static void DriveInputAfterUpdate()
    {
        if (!driveInput) return;
        if (Keyboard.current != null) InputState.Change(Keyboard.current, drivenKeys);
        if (Mouse.current != null) InputState.Change(Mouse.current, drivenMouse);
    }

    static void StartDrivenInput()
    {
        drivenKeys = new KeyboardState();
        drivenMouse = new MouseState();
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
        drivenKeys = new KeyboardState();
        drivenMouse = new MouseState();
        if (Keyboard.current != null) InputState.Change(Keyboard.current, drivenKeys);
        if (Mouse.current != null) InputState.Change(Mouse.current, drivenMouse);
        if (inputDriverAttached)
        {
            InputSystem.onAfterUpdate -= DriveInputAfterUpdate;
            inputDriverAttached = false;
        }
    }

    static void DriveKeys(params Key[] keys) => drivenKeys = new KeyboardState(keys);

    static void DriveMouse(ushort buttons, Vector2 delta = default)
    {
        drivenMouse = new MouseState
        {
            buttons = buttons,
            delta = delta,
            position = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero
        };
    }

    public static async Task<string> TestLean()
    {
        var sb = new StringBuilder();
        var p = Player;
        StartDrivenInput();
        try
        {
            SetView(false, p.transform.eulerAngles.y, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(400);
            sb.AppendLine("3P neutral " + Compact());

            DriveKeys(Key.Q);
            await Task.Delay(450);
            sb.AppendLine("3P Q hold " + Compact());
            DriveKeys();
            await Task.Delay(150);

            DriveKeys(Key.Q);
            await Task.Delay(90);
            DriveKeys();
            await Task.Delay(450);
            sb.AppendLine("3P Q tap " + Compact());

            DriveKeys(Key.E);
            await Task.Delay(90);
            DriveKeys();
            await Task.Delay(450);
            sb.AppendLine("3P E tap " + Compact());

            DriveKeys();
            await Task.Delay(150);
            SetView(true, p.transform.eulerAngles.y, 0f);
            ResetLean();
            await Task.Delay(400);
            sb.AppendLine("1P neutral " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());

            DriveKeys(Key.Q);
            await Task.Delay(90);
            DriveKeys();
            await Task.Delay(450);
            sb.AppendLine("1P Q tap " + Compact());

            DriveKeys(Key.E);
            await Task.Delay(90);
            DriveKeys();
            await Task.Delay(450);
            sb.AppendLine("1P E tap " + Compact());
            DriveKeys();
            DriveMouse(0);
            await Task.Delay(150);
            ResetLean();
        }
        finally
        {
            StopDrivenInput();
            SetView(false, p.transform.eulerAngles.y, 4f);
        }
        return sb.ToString();
    }

    static string HandFit()
    {
        var p = Player;
        var combat = p.GetComponent<PlayerCombat>();
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        if (combat == null || combat.HeldTransform == null) return "hands=noweapon";
        var spec = combat.Current;
        var weapon = combat.HeldTransform;
        var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        Quaternion canon = weapon.rotation * Quaternion.Inverse(Quaternion.Euler(spec.mountEuler));
        Quaternion rightFrame = canon * Quaternion.Euler(spec.gripEulerOffset);
        Vector3 rightTarget = weapon.position + canon * spec.gripCanonical - rightFrame * spec.gripInHand;
        Quaternion leftFrame = canon * Quaternion.Euler(spec.supportEulerOffset);
        Vector3 leftTarget = weapon.position + canon * spec.supportCanonical - leftFrame * spec.supportInHand;
        return $"Rgrip={Vector3.Distance(rh.position, rightTarget):F3} Lgrip={Vector3.Distance(lh.position, leftTarget):F3}";
    }

    static string Compact()
    {
        var p = Player; var cam = Cam; var motor = p.GetComponent<PlayerMotor>(); var ots = cam.GetComponent<OverShoulderCamera>();
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var combat = p.GetComponent<PlayerCombat>();
        return $"lean={motor.LeanAmount:F3} target={motor.LeanTarget} root={p.transform.position:F3} rotY={p.transform.eulerAngles.y:F2} aimYaw={motor.AimYaw:F2} move={motor.MoveDirection:F2} speed={motor.PlanarSpeed:F2} aiming={motor.Aiming} turn={motor.RootTurnSpeed:F1} accel={motor.LocalAcceleration:F2} head={head.position:F3} headVP={cam.WorldToViewportPoint(head.position):F3} cam={cam.transform.position:F3} muzzle={(combat.muzzle != null ? combat.muzzle.position : Vector3.zero):F3} fps={ots.firstPerson} {HandFit()}";
    }

    static void ResetPlayerPose(Vector3 position)
    {
        var p = Player;
        var controller = p.GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;
        p.transform.SetPositionAndRotation(position, Quaternion.identity);
        if (controller != null) controller.enabled = true;
        var motor = p.GetComponent<PlayerMotor>();
        if (motor == null) return;
        typeof(PlayerMotor).GetField("planarVelocity", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, Vector3.zero);
        typeof(PlayerMotor).GetField("verticalVelocity", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, 0f);
        typeof(PlayerMotor).GetField("rootYaw", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, 0f);
        typeof(PlayerMotor).GetField("rootYawVel", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(motor, 0f);
    }

    public static async Task<string> TestAimWalk()
    {
        var sb = new StringBuilder();
        var p = Player;
        StartDrivenInput();
        try
        {
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
            SetView(false, 35f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(700);
            sb.AppendLine("idle " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_idle.png");

            DriveMouse(2);
            await Task.Delay(450);
            sb.AppendLine("ads idle " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_idle.png");

            DriveKeys(Key.W);
            await Task.Delay(1100);
            sb.AppendLine("ads W " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_walk.png");

            DriveKeys(Key.A);
            await Task.Delay(900);
            sb.AppendLine("ads A " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_left.png");
            await Task.Delay(150);

            DriveKeys(Key.D);
            await Task.Delay(900);
            sb.AppendLine("ads D " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_right.png");
            await Task.Delay(150);

            DriveKeys();
            await Task.Delay(500);
            sb.AppendLine("ads stop " + Compact() + " " + PoseSnapshot());
        }
        finally
        {
            StopDrivenInput();
            DriveMouse(0);
        }
        return sb.ToString();
    }

    public static async Task<string> TestKeyboard()
    {
        StartDrivenInput();
        try
        {
            DriveKeys(Key.Q);
            bool downImmediate = Keyboard.current.qKey.isPressed;
            await Task.Delay(120);
            bool down = Keyboard.current.qKey.isPressed;
            DriveKeys();
            await Task.Delay(120);
            return $"qImmediate={downImmediate} qDown={down} qAfter={Keyboard.current.qKey.isPressed}";
        }
        finally { StopDrivenInput(); }
    }

    public static async Task<string> TestMouseButtons()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            foreach (var b in new ushort[] { 1, 2, 4 })
            {
                DriveMouse(b);
                bool leftImmediate = Mouse.current.leftButton.isPressed;
                bool rightImmediate = Mouse.current.rightButton.isPressed;
                bool middleImmediate = Mouse.current.middleButton.isPressed;
                await Task.Delay(120);
                sb.AppendLine($"buttons={b} immediate={leftImmediate}/{rightImmediate}/{middleImmediate} held={Mouse.current.leftButton.isPressed}/{Mouse.current.rightButton.isPressed}/{Mouse.current.middleButton.isPressed}");
                DriveMouse(0);
                await Task.Delay(120);
            }
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    static float WorldYaw(Vector3 forward)
    {
        forward.y = 0f;
        return forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward.normalized, Vector3.up).eulerAngles.y : 0f;
    }

    static string PoseSnapshot()
    {
        var p = Player;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        var chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var lua = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var rua = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        return $"hipsYaw={WorldYaw(hips.forward):F1} chestYaw={WorldYaw(chest.forward):F1} headYaw={WorldYaw(head.forward):F1} chestLocal={chest.localEulerAngles:F1} luaLocal={lua.localEulerAngles:F1} ruaLocal={rua.localEulerAngles:F1}";
    }

    public static async Task<string> TestAimStrafeTurn()
    {
        var sb = new StringBuilder();
        var p = Player;
        StartDrivenInput();
        try
        {
            SetView(false, 35f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);

            DriveMouse(2);
            await Task.Delay(450);
            DriveKeys(Key.A);
            await Task.Delay(500);
            sb.AppendLine("A steady " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/aim_strafe_turn_neutral.png");
            await Task.Delay(100);

            DriveMouse(2, new Vector2(6f, 0f));
            await Task.Delay(500);
            sb.AppendLine("A turn right " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/aim_strafe_turn_right.png");
            await Task.Delay(100);

            DriveMouse(2, new Vector2(-6f, 0f));
            await Task.Delay(500);
            sb.AppendLine("A turn left " + Compact() + " " + PoseSnapshot());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/aim_strafe_turn_left.png");
            await Task.Delay(100);

            DriveKeys();
            DriveMouse(0);
            await Task.Delay(300);
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    public static async Task<string> TestP90Locomotion()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
            SetView(false, 35f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            sb.AppendLine("hip idle " + Compact());

            DriveKeys(Key.W);
            await Task.Delay(120);
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_start.png");
            await Task.Delay(780);
            sb.AppendLine("hip walk " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_hip_walk.png");
            await Task.Delay(100);

            DriveKeys(Key.A);
            await Task.Delay(750);
            sb.AppendLine("hip left " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_hip_left.png");
            await Task.Delay(100);

            DriveKeys(Key.D);
            await Task.Delay(750);
            sb.AppendLine("hip right " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_hip_right.png");
            await Task.Delay(100);

            DriveKeys(Key.LeftShift, Key.W);
            await Task.Delay(500);
            sb.AppendLine("sprint " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_sprint.png");
            await Task.Delay(100);

            DriveKeys();
            await Task.Delay(120);
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_stop.png");
            await Task.Delay(380);
            sb.AppendLine("stop " + Compact());
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    public static string TestLethality()
    {
        var sb = new StringBuilder();
        var attacker = Player.GetComponent<Combatant>();
        var targetGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        targetGo.name = "LethalityProbe";
        var target = targetGo.AddComponent<Combatant>();
        target.transform.position = Player.transform.position + Player.transform.forward * 4f;
        target.transform.rotation = Quaternion.identity;
        foreach (var zone in new[] { HitZone.Body, HitZone.Head, HitZone.Limb })
        {
            target.health = target.maxHealth;
            targetGo.SetActive(true);
            float y = zone == HitZone.Head ? 1.60f : (zone == HitZone.Limb ? 0.70f : 1.25f);
            Vector3 hitPoint = target.transform.position + Vector3.up * y;
            target.TakeDamage(105f, attacker, hitPoint, Player.transform.forward);
            sb.AppendLine($"{zone}: damage={target.LastDamage:F1} health={target.health:F1} alive={target.Alive} zone={target.LastHitZone}");
        }
        UnityEngine.Object.Destroy(targetGo);
        return sb.ToString();
    }

    public static async Task<string> TestWeaponSwitch()
    {
        var sb = new StringBuilder();
        var p = Player;
        var combat = p.GetComponent<PlayerCombat>();
        StartDrivenInput();
        try
        {
            DriveKeys();
            DriveMouse(0);
            combat.Equip(0, true);
            await Task.Delay(500);
            sb.AppendLine($"P90 start weapon={combat.HeldName} ammo={combat.Ammo}");

            combat.Equip(1);
            await Task.Delay(80);
            float dip = (float)typeof(TacticalCharacterAnimation).GetField("weaponSwitch", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p.GetComponentInChildren<TacticalCharacterAnimation>(true));
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_weapon_switch_dip.png");
            await Task.Delay(420);
            sb.AppendLine($"M1911 switch weapon={combat.HeldName} ammo={combat.Ammo} hand={HandFit()} switchBlend={dip:F2}");

            SetView(true, p.transform.eulerAngles.y, 0f);
            await Task.Delay(500);
            var body = p.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
            var weaponRenderers = combat.HeldTransform.GetComponentsInChildren<Renderer>(true);
            sb.AppendLine($"1P M1911 bodyEnabled={body.enabled} weaponRenderers={weaponRenderers.Count(r => r.enabled)}/{weaponRenderers.Length}");

            combat.Equip(0);
            await Task.Delay(80);
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_weapon_switch_raise.png");
            await Task.Delay(420);
            weaponRenderers = combat.HeldTransform.GetComponentsInChildren<Renderer>(true);
            sb.AppendLine($"1P P90 bodyEnabled={body.enabled} weaponRenderers={weaponRenderers.Count(r => r.enabled)}/{weaponRenderers.Length}");

            SetView(false, p.transform.eulerAngles.y, 4f);
            await Task.Delay(500);
            sb.AppendLine($"3P P90 bodyEnabled={body.enabled} weapon={combat.HeldName}");
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    public static async Task<string> TestCoverLean()
    {
        var sb = new StringBuilder();
        var p = Player;
        var motor = p.GetComponent<PlayerMotor>();
        StartDrivenInput();
        try
        {
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
            SetView(false, 90f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            DriveKeys(Key.Q);
            await Task.Delay(500);
            sb.AppendLine($"open Q lean={motor.LeanAmount:F3} wall={motor.WallProximity:F3} cam={Cam.transform.position:F3}");
            DriveKeys();
            ResetLean();
            await Task.Delay(300);

            ResetPlayerPose(new Vector3(-2.6f, 0.05f, 3.85f));
            SetView(false, 90f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            DriveKeys(Key.Q);
            await Task.Delay(500);
            sb.AppendLine($"cover Q lean={motor.LeanAmount:F3} wall={motor.WallProximity:F3} cam={Cam.transform.position:F3}");
            DriveKeys();
            ResetLean();
            await Task.Delay(200);
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    public static async Task<string> TestM1911()
    {
        var sb = new StringBuilder();
        var p = Player;
        var combat = p.GetComponent<PlayerCombat>();
        StartDrivenInput();
        try
        {
            combat.Equip(1, true);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            SetView(false, p.transform.eulerAngles.y, 0f);
            await Task.Delay(600);
            sb.AppendLine("M1911 hip " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/m1911_proto_hip.png");
            await Task.Delay(100);

            DriveMouse(2);
            await Task.Delay(450);
            sb.AppendLine("M1911 ads " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/m1911_proto_ads.png");
            await Task.Delay(100);

            DriveKeys(Key.W);
            await Task.Delay(900);
            sb.AppendLine("M1911 ads W " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/m1911_proto_ads_walk.png");
            await Task.Delay(100);

            DriveKeys(Key.A);
            await Task.Delay(750);
            sb.AppendLine("M1911 ads A " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/m1911_proto_ads_left.png");
            await Task.Delay(100);

            DriveKeys(Key.D);
            await Task.Delay(750);
            sb.AppendLine("M1911 ads D " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/m1911_proto_ads_right.png");
            await Task.Delay(100);

            DriveKeys();
            DriveMouse(0);
            await Task.Delay(300);

            int before = combat.Ammo;
            DriveMouse(1);
            await Task.Delay(140);
            bool pressed = Mouse.current.leftButton.isPressed;
            int during = combat.Ammo;
            DriveMouse(0);
            await Task.Delay(100);
            sb.AppendLine($"M1911 fire pressed={pressed} consumed={before - during} ammo={combat.Ammo}");
        }
        finally
        {
            StopDrivenInput();
            combat.Equip(0, true);
        }
        return sb.ToString();
    }

    public static async Task<string> TestM1911Muzzle()
    {
        var p = Player;
        var combat = p.GetComponent<PlayerCombat>();
        combat.Equip(1, true);
        await Task.Delay(450);
        return await TestMuzzleShot();
    }

    static string AlignmentSample()
    {
        var p = Player;
        var motor = p.GetComponent<PlayerMotor>();
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        var chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        float aim = motor.AimYaw;
        return $"hipErr={Mathf.DeltaAngle(p.transform.eulerAngles.y, WorldYaw(hips.forward)):F1} chestErr={Mathf.DeltaAngle(aim, WorldYaw(chest.forward)):F1} headErr={Mathf.DeltaAngle(aim, WorldYaw(head.forward)):F1}";
    }

    static async Task<string> MeasureSlip(string label)
    {
        var p = Player;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var left = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        var right = anim.GetBoneTransform(HumanBodyBones.RightFoot);
        Vector3 prevL = left.position, prevR = right.position, prevRoot = p.transform.position;
        bool prevLeftLower = prevL.y < prevR.y;
        float slip = 0f, travel = 0f;
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(50);
            Vector3 curL = left.position, curR = right.position;
            bool leftLower = curL.y < curR.y;
            Vector3 rootFlat = p.transform.position - prevRoot;
            rootFlat.y = 0f;
            travel += rootFlat.magnitude;
            if (leftLower == prevLeftLower)
            {
                Vector3 footDelta = (leftLower ? curL - prevL : curR - prevR);
                footDelta.y = 0f;
                slip += footDelta.magnitude;
            }
            prevL = curL; prevR = curR; prevRoot = p.transform.position; prevLeftLower = leftLower;
        }
        return $"{label} slip={slip:F3} travel={travel:F3} ratio={(travel > 0.001f ? slip / travel : 0f):F2} {AlignmentSample()}";
    }

    public static async Task<string> TestBodyAlignment()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
            SetView(false, 35f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(400);
            DriveKeys(Key.W);
            sb.AppendLine(await MeasureSlip("W"));
            DriveKeys(Key.A);
            sb.AppendLine(await MeasureSlip("A"));
            DriveKeys(Key.D);
            sb.AppendLine(await MeasureSlip("D"));
            DriveMouse(2);
            DriveKeys(Key.W);
            sb.AppendLine(await MeasureSlip("ADS W"));
            DriveKeys();
            DriveMouse(0);
            await Task.Delay(200);
        }
        finally { StopDrivenInput(); }
        System.IO.File.WriteAllText("Screenshots/verify/body_alignment_baseline.txt", sb.ToString());
        return sb.ToString();
    }

    public static async Task<string> TestTurnInPlace()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            ResetPlayerPose(new Vector3(0, 0.05f, 0));
            SetView(false, 35f, 4f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(700);
            sb.AppendLine("hip idle " + Compact());

            DriveMouse(0, new Vector2(1.5f, 0f));
            await Task.Delay(700);
            sb.AppendLine("hip turn right " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_hip_turn_right.png");
            await Task.Delay(100);

            DriveMouse(0, new Vector2(-1.5f, 0f));
            await Task.Delay(700);
            sb.AppendLine("hip turn left " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_hip_turn_left.png");
            await Task.Delay(100);

            DriveMouse(0);
            DriveMouse(2);
            await Task.Delay(450);
            DriveMouse(2, new Vector2(1.0f, 0f));
            await Task.Delay(700);
            sb.AppendLine("ads turn right " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_turn_right.png");
            await Task.Delay(100);

            DriveMouse(2, new Vector2(-1.0f, 0f));
            await Task.Delay(700);
            sb.AppendLine("ads turn left " + Compact());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/p90_proto_ads_turn_left.png");
            await Task.Delay(100);

            DriveMouse(0);
            await Task.Delay(300);
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    public static async Task<string> TestFireInput()
    {
        var p = Player; var combat = p.GetComponent<PlayerCombat>();
        StartDrivenInput();
        try
        {
            combat.Equip(0, true);
            DriveKeys();
            DriveMouse(0);
            await Task.Delay(450);
            int before = combat.Ammo;
            DriveMouse(1);
            await Task.Delay(140);
            bool pressedDuring = Mouse.current.leftButton.isPressed;
            int ammoDuring = combat.Ammo;
            DriveMouse(0);
            await Task.Delay(100);
            bool pending = (bool)typeof(PlayerCombat).GetField("shotPending", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(combat);
            return $"ammoBefore={before} ammoDuring={ammoDuring} ammoAfter={combat.Ammo} consumed={before - combat.Ammo} pressedDuring={pressedDuring} pending={pending} muzzle={combat.muzzle.position:F4}";
        }
        finally { StopDrivenInput(); }
    }

    static string UpperBodyCameraSpace()
    {
        var p = Player; var cam = Cam;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var l = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var r = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
        return $"LUA={cam.transform.InverseTransformPoint(l.position):F3}/{cam.WorldToViewportPoint(l.position):F3} RUA={cam.transform.InverseTransformPoint(r.position):F3}/{cam.WorldToViewportPoint(r.position):F3} chest={cam.transform.InverseTransformPoint(chest.position):F3}/{cam.WorldToViewportPoint(chest.position):F3}";
    }

    static string BodyVisibleBoneGroups()
    {
        var p = Player;
        var cam = Cam;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var renderer = p.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
        var mesh = renderer.sharedMesh;
        var baked = new Mesh();
        renderer.BakeMesh(baked, false);
        var verts = baked.vertices;
        var weights = mesh.boneWeights;
        var bones = renderer.bones;
        var groups = new System.Collections.Generic.Dictionary<string, int[]>();
        for (int i = 0; i < verts.Length && i < weights.Length; i++)
        {
            var w = weights[i];
            int bi = w.boneIndex0;
            float bw = w.weight0;
            if (w.weight1 > bw) { bi = w.boneIndex1; bw = w.weight1; }
            if (w.weight2 > bw) { bi = w.boneIndex2; bw = w.weight2; }
            if (w.weight3 > bw) { bi = w.boneIndex3; bw = w.weight3; }
            if (bi < 0 || bi >= bones.Length) continue;
            Vector3 world = renderer.transform.TransformPoint(verts[i]);
            Vector3 vp = cam.WorldToViewportPoint(world);
            if (vp.z <= cam.nearClipPlane || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;
            string name = bones[bi] != null ? bones[bi].name : "null";
            if (!groups.TryGetValue(name, out var data)) groups[name] = data = new int[5];
            data[0]++;
            int px = Mathf.RoundToInt(vp.x * cam.pixelWidth), py = Mathf.RoundToInt(vp.y * cam.pixelHeight);
            data[1] = data[1] == 0 ? px : Mathf.Min(data[1], px);
            data[2] = data[2] == 0 ? px : Mathf.Max(data[2], px);
            data[3] = data[3] == 0 ? py : Mathf.Min(data[3], py);
            data[4] = data[4] == 0 ? py : Mathf.Max(data[4], py);
        }
        UnityEngine.Object.Destroy(baked);
        var rows = groups.OrderByDescending(g => g.Value[0]).Take(12)
            .Select(g => $"{g.Key}:{g.Value[0]}@({g.Value[1]},{g.Value[3]})-({g.Value[2]},{g.Value[4]})");
        return string.Join(", ", rows);
    }

    static string HandCameraSpace()
    {
        var p = Player; var cam = Cam;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        var lel = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var rel = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        return $"Lhand={cam.transform.InverseTransformPoint(lh.position):F3}/{cam.WorldToViewportPoint(lh.position):F3} Rhand={cam.transform.InverseTransformPoint(rh.position):F3}/{cam.WorldToViewportPoint(rh.position):F3} Lelbow={cam.transform.InverseTransformPoint(lel.position):F3} Relbow={cam.transform.InverseTransformPoint(rel.position):F3}";
    }

    public static async Task<string> TestBodyGroups()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            SetView(true, Player.transform.eulerAngles.y, 0f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            sb.AppendLine("hip: " + BodyVisibleBoneGroups() + " " + HandCameraSpace());
            DriveMouse(2);
            await Task.Delay(500);
            sb.AppendLine("ads: " + BodyVisibleBoneGroups() + " " + HandCameraSpace());
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    static string ArmsPixelVisibility()
    {
        var p = Player; var cam = Cam;
        var arms = p.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Arms_FP");
        if (arms == null) return "arms=missing";
        bool wasEnabled = arms.enabled;
        var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
        var prevTarget = cam.targetTexture;
        var prevActive = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            arms.enabled = true;
            cam.Render();
            RenderTexture.active = rt;
            var withArms = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            withArms.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            withArms.Apply();
            var a = withArms.GetPixels32();

            arms.enabled = false;
            cam.Render();
            RenderTexture.active = rt;
            var withoutArms = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            withoutArms.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            withoutArms.Apply();
            var b = withoutArms.GetPixels32();

            int changed = 0, minX = rt.width, minY = rt.height, maxX = -1, maxY = -1;
            for (int i = 0; i < a.Length; i++)
            {
                int delta = Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
                if (delta <= 24) continue;
                changed++;
                int x = i % rt.width, y = i / rt.width;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
            var mask = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            var maskPixels = new Color32[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                int delta = Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
                maskPixels[i] = delta > 24 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            }
            mask.SetPixels32(maskPixels);
            mask.Apply();
            if (changed > 0) System.IO.File.WriteAllBytes("Screenshots/verify/fp_arms_mask.png", mask.EncodeToPNG());
            UnityEngine.Object.Destroy(mask);
            UnityEngine.Object.Destroy(withArms);
            UnityEngine.Object.Destroy(withoutArms);
            return changed == 0 ? $"armsEnabled={wasEnabled} pixels=0" : $"armsEnabled={wasEnabled} pixels={changed} bounds=({minX},{minY})-({maxX},{maxY})";
        }
        finally
        {
            arms.enabled = wasEnabled;
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            UnityEngine.Object.Destroy(rt);
        }
    }

    public static async Task<string> TestFirstPersonArms()
    {
        var sb = new StringBuilder();
        StartDrivenInput();
        try
        {
            SetView(true, Player.transform.eulerAngles.y, 0f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            sb.AppendLine("1P hip " + ArmsPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_arms_hip.png");
            await Task.Delay(100);
            DriveMouse(2);
            await Task.Delay(500);
            sb.AppendLine("1P ads " + ArmsPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_arms_ads.png");
            await Task.Delay(100);
            DriveMouse(0);
            await Task.Delay(200);
        }
        finally { StopDrivenInput(); }
        return sb.ToString();
    }

    static string BodyPixelVisibility()
    {
        var p = Player; var cam = Cam;
        var body = p.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
        if (body == null) return "bodyPixels=missing";
        var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
        var prevTarget = cam.targetTexture;
        var prevActive = RenderTexture.active;
        bool wasEnabled = body.enabled;
        try
        {
            cam.targetTexture = rt;
            body.enabled = true;
            cam.Render();
            RenderTexture.active = rt;
            var withBody = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            withBody.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            withBody.Apply();
            var a = withBody.GetPixels32();

            body.enabled = false;
            cam.Render();
            RenderTexture.active = rt;
            var withoutBody = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            withoutBody.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            withoutBody.Apply();
            var b = withoutBody.GetPixels32();
            body.enabled = wasEnabled;

            int changed = 0, minX = rt.width, minY = rt.height, maxX = -1, maxY = -1;
            for (int i = 0; i < a.Length; i++)
            {
                int delta = Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
                if (delta <= 24) continue;
                changed++;
                int x = i % rt.width, y = i / rt.width;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
            UnityEngine.Object.Destroy(withBody);
            UnityEngine.Object.Destroy(withoutBody);
            return changed == 0 ? $"bodyEnabled={wasEnabled} forcedPixels=0" : $"bodyEnabled={wasEnabled} forcedPixels={changed} bounds=({minX},{minY})-({maxX},{maxY})";
        }
        finally
        {
            body.enabled = wasEnabled;
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            UnityEngine.Object.Destroy(rt);
        }
    }

    static string ShoulderMeshCameraSpace()
    {
        var p = Player; var cam = Cam;
        var anim = p.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null);
        var left = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var renderer = p.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
        if (renderer == null || renderer.sharedMesh == null) return "shoulderMesh=missing";
        var mesh = renderer.sharedMesh;
        var baked = new Mesh();
        renderer.BakeMesh(baked, false);
        var verts = baked.vertices;
        var weights = mesh.boneWeights;
        var bones = renderer.bones;
        int leftIndex = System.Array.IndexOf(bones, left);
        int rightIndex = System.Array.IndexOf(bones, right);
        int count = 0, inFront = 0, inView = 0;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int i = 0; i < verts.Length && i < weights.Length; i++)
        {
            var w = weights[i];
            float shoulderWeight = 0f;
            if (w.boneIndex0 == leftIndex || w.boneIndex0 == rightIndex) shoulderWeight += w.weight0;
            if (w.boneIndex1 == leftIndex || w.boneIndex1 == rightIndex) shoulderWeight += w.weight1;
            if (w.boneIndex2 == leftIndex || w.boneIndex2 == rightIndex) shoulderWeight += w.weight2;
            if (w.boneIndex3 == leftIndex || w.boneIndex3 == rightIndex) shoulderWeight += w.weight3;
            if (shoulderWeight < 0.25f) continue;
            Vector3 local = cam.transform.InverseTransformPoint(renderer.transform.TransformPoint(verts[i]));
            count++;
            minZ = Mathf.Min(minZ, local.z);
            maxZ = Mathf.Max(maxZ, local.z);
            if (local.z > cam.nearClipPlane) inFront++;
            Vector3 vp = cam.WorldToViewportPoint(renderer.transform.TransformPoint(verts[i]));
            if (vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f) inView++;
        }
        UnityEngine.Object.Destroy(baked);
        return $"shoulderMesh verts={count} z=[{minZ:F3},{maxZ:F3}] inFront={inFront} inView={inView}";
    }

    public static async Task<string> TestFirstPersonTurn()
    {
        var sb = new StringBuilder();
        var p = Player;
        StartDrivenInput();
        try
        {
            SetView(true, p.transform.eulerAngles.y, 0f);
            DriveKeys();
            DriveMouse(0);
            ResetLean();
            await Task.Delay(500);
            sb.AppendLine("1P neutral " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_turn_neutral.png");
            await Task.Delay(100);

            DriveMouse(0, new Vector2(8f, 0f));
            await Task.Delay(650);
            sb.AppendLine("1P turn right " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_turn_right.png");
            await Task.Delay(100);

            DriveMouse(0, new Vector2(-8f, 0f));
            await Task.Delay(650);
            sb.AppendLine("1P turn left " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_turn_left.png");
            await Task.Delay(100);

            DriveMouse(0);
            await Task.Delay(250);

            DriveMouse(2);
            await Task.Delay(450);
            sb.AppendLine("1P ADS neutral " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_ads_turn_neutral.png");
            await Task.Delay(100);

            DriveMouse(2, new Vector2(8f, 0f));
            await Task.Delay(650);
            sb.AppendLine("1P ADS turn right " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_ads_turn_right.png");
            await Task.Delay(100);

            DriveMouse(2, new Vector2(-8f, 0f));
            await Task.Delay(650);
            sb.AppendLine("1P ADS turn left " + Compact() + " " + UpperBodyCameraSpace() + " " + ShoulderMeshCameraSpace() + " " + BodyPixelVisibility());
            ScreenCapture.CaptureScreenshot("Screenshots/verify/fp_ads_turn_left.png");
            await Task.Delay(100);

            DriveMouse(0);
            await Task.Delay(250);
        }
        finally
        {
            StopDrivenInput();
            SetView(false, p.transform.eulerAngles.y, 4f);
        }
        return sb.ToString();
    }

    public static async Task<string> TestMuzzleShot()
    {
        var p = Player; var cam = Cam; var combat = p.GetComponent<PlayerCombat>();
        var ots = cam.GetComponent<OverShoulderCamera>();
        SetView(false, p.transform.eulerAngles.y, 0f);
        await Task.Delay(500);
        var muzzle = combat.muzzle;
        Vector3 aimPoint = ots.GetWorldAimPoint(combat.range, combat.hitMask, false);
        Vector3 dir = (aimPoint - muzzle.position).normalized;
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "MuzzleProbe";
        cube.transform.position = muzzle.position + dir * 0.65f;
        cube.transform.localScale = Vector3.one * 0.09f;
        Physics.SyncTransforms();
        var probeHits = Physics.RaycastAll(muzzle.position, dir, 2f, combat.hitMask, QueryTriggerInteraction.Ignore);
        var shoot = typeof(PlayerCombat).GetMethod("Shoot", BindingFlags.NonPublic | BindingFlags.Instance);
        shoot.Invoke(combat, null);
        var impact = typeof(PlayerCombat).GetField("impactFlashLight", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) as Light;
        var tracer = typeof(PlayerCombat).GetField("tracer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) as LineRenderer;
        Vector3 impactPos = impact != null ? impact.transform.position : Vector3.zero;
        Vector3 tracerStart = tracer != null ? tracer.GetPosition(0) : Vector3.zero;
        Vector3 expectedImpact = cube.transform.position - dir * 0.125f;
        string result = $"muzzle={muzzle.position:F4} aimPoint={aimPoint:F3} probe={cube.transform.position:F4} probeHits={string.Join(",", probeHits.Select(h => h.collider.name + "@" + h.distance.ToString("F2")))} impact={impactPos:F4} impactError={Vector3.Distance(impactPos, expectedImpact):F4} tracerStart={tracerStart:F4} tracerError={Vector3.Distance(tracerStart, muzzle.position):F4}";
        UnityEngine.Object.Destroy(cube);
        await Task.Delay(100);
        return result;
    }

}
