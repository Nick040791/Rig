using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// Play Mode grip review: for every loadout weapon renders hip and ADS poses from side, front-3/4 and top-down
// orbit cameras so grip orientation, scale and support-hand placement can be inspected by eye.
public static class CaptureLowPolyGrips
{
    const string OutDir = "Screenshots/lowpoly_loadout/grips";
    static bool drive;
    static bool attached;
    static MouseState mouse;

    public static async Task<string> Run(string onlyWeapon = "")
    {
        if (!Application.isPlaying) return "ERROR: Play Mode required";
        Directory.CreateDirectory(OutDir);
        var combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
        var ots = UnityEngine.Object.FindAnyObjectByType<OverShoulderCamera>();
        foreach (var bot in UnityEngine.Object.FindObjectsByType<BotBrain>()) bot.enabled = false;
        var motor = combat.GetComponent<PlayerMotor>();
        var camGo = new GameObject("GripCam", typeof(Camera));
        var cam = camGo.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.32f, 0.35f, 0.40f);
        cam.fieldOfView = 30f;
        cam.nearClipPlane = 0.05f;
        cam.depth = 50;
        var rt = new RenderTexture(900, 700, 24);
        cam.targetTexture = rt;
        if (!attached) { InputSystem.onAfterUpdate += Pump; attached = true; }
        drive = true;
        mouse = new MouseState();
        try
        {
            for (int i = 0; i < PlayerCombat.Loadout.Length; i++)
            {
                var spec = PlayerCombat.Loadout[i];
                if (onlyWeapon.Length > 0 && spec.name != onlyWeapon) continue;
                combat.Equip(i, true);
                foreach (bool ads in new[] { false, true })
                {
                    mouse = new MouseState { buttons = (ushort)(ads ? 2 : 0) };
                    await Task.Delay(ads ? 900 : 600);
                    var body = combat.transform;
                    Vector3 focus = (combat.HeldTransform != null ? combat.HeldTransform.position : body.position + Vector3.up * 1.3f);
                    focus = Vector3.Lerp(focus, body.position + Vector3.up * 1.3f, 0.35f);
                    var views = new (string, Vector3, float)[]
                    {
                        ("side", body.right * 3.4f, 0f),
                        ("front", (body.forward * 2.6f + body.right * 1.6f), 0f),
                        ("rear", (-body.forward * 2.8f + body.right * 1.0f + Vector3.up * 0.6f), 0f),
                    };
                    foreach (var (name, offset, _) in views)
                    {
                        camGo.transform.position = focus + offset + Vector3.up * 0.15f;
                        camGo.transform.LookAt(focus);
                        cam.Render();
                        Save(rt, $"{spec.name}_{(ads ? "ads" : "hip")}_{name}.png");
                    }
                }
                mouse = new MouseState();
            }
        }
        finally
        {
            drive = false;
            if (attached) { InputSystem.onAfterUpdate -= Pump; attached = false; }
            if (Mouse.current != null) InputState.Change(Mouse.current, new MouseState());
            UnityEngine.Object.Destroy(camGo);
            rt.Release();
        }
        return "grip captures written to " + OutDir;
    }

    static void Pump()
    {
        if (drive && Mouse.current != null)
        {
            mouse.position = Mouse.current.position.ReadValue();
            InputState.Change(Mouse.current, mouse);
        }
    }

    static void Save(RenderTexture rt, string file)
    {
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(Path.Combine(OutDir, file), tex.EncodeToPNG());
        UnityEngine.Object.Destroy(tex);
    }
}
