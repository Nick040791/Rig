using UnityEngine;
using UnityEditor;
using System.IO;
using System.Reflection;

public static class CapturePlay
{
    const string Dir = "Screenshots/verify";

    public static string Run()
    {
        Directory.CreateDirectory(Dir);
        var player = GameObject.Find("Player");
        var cam = Camera.main;
        if (player == null || cam == null) return "missing player/camera";
        player.transform.position = new Vector3(0, 0.05f, 0);
        player.transform.rotation = Quaternion.identity;
        var ots = cam.GetComponent<OverShoulderCamera>();
        var motor = player.GetComponent<PlayerMotor>();
        bool motorWas = motor != null && motor.enabled;
        if (motor != null) motor.enabled = false;
        bool wasEnabled = ots != null && ots.enabled;
        if (ots != null)
        {
            ots.distance = 2.20f; ots.height = 1.5f; ots.shoulder = 0.75f; ots.distanceAim = 1.35f; ots.heightAim = 1.52f; ots.shoulderAim = 0.85f;
            SetYaw(ots, player.transform.eulerAngles.y);
            cam.transform.rotation = Quaternion.Euler(ots.Pitch, player.transform.eulerAngles.y, 0);
            ots.enabled = false;
        }

        var target = player.transform.position + Vector3.up * 1.15f;
        var p = player.transform;
        Render(cam, target + p.forward * 3.0f + Vector3.up * 0.15f, target, "p90_front.png");
        Render(cam, target - p.forward * 3.0f + Vector3.up * 0.15f, target, "p90_back.png");
        Render(cam, target + p.right * 3.0f + Vector3.up * 0.15f, target, "p90_right.png");
        Render(cam, target - p.right * 3.0f + Vector3.up * 0.15f, target, "p90_left.png");
        Render(cam, target + (p.forward + p.right).normalized * 2.7f + Vector3.up * 0.2f, target, "p90_front_right.png");
        Render(cam, target - (p.forward + p.right).normalized * 2.7f + Vector3.up * 0.2f, target, "p90_back_left.png");
        Render(cam, target + Vector3.up * 3.2f + p.forward * 0.01f, target, "p90_top.png");

        // close-up of the firing hand and support hand
        var anim = player.GetComponentInChildren<Animator>();
        var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var mid = (rh.position + lh.position) * 0.5f;
        Render(cam, mid + p.right * 0.42f + p.forward * 0.48f + Vector3.up * 0.12f, mid, "p90_hands.png");

        Restore(ots, cam, player, wasEnabled);
        if (motor != null) motor.enabled = motorWas;
        return "captured";
    }

    static void SetYaw(OverShoulderCamera ots, float yaw)
    {
        var f = typeof(OverShoulderCamera).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null) f.SetValue(ots, yaw);
    }

    static void Restore(OverShoulderCamera ots, Camera cam, GameObject player, bool wasEnabled)
    {
        if (ots == null) return;
        SetYaw(ots, player.transform.eulerAngles.y);
        cam.transform.rotation = Quaternion.Euler(ots.Pitch, player.transform.eulerAngles.y, 0);
        ots.enabled = wasEnabled;
    }

    public static string RunNamed(string prefix)
    {
        Directory.CreateDirectory(Dir);
        var player = GameObject.Find("Player");
        var cam = Camera.main;
        if (player == null || cam == null) return "missing player/camera";
        player.transform.position = new Vector3(0, 0.05f, 0);
        player.transform.rotation = Quaternion.identity;
        var ots = cam.GetComponent<OverShoulderCamera>();
        var motor = player.GetComponent<PlayerMotor>();
        bool motorWas = motor != null && motor.enabled;
        if (motor != null) motor.enabled = false;
        bool wasEnabled = ots != null && ots.enabled;
        if (ots != null)
        {
            ots.distance = 2.20f; ots.height = 1.5f; ots.shoulder = 0.75f; ots.distanceAim = 1.35f; ots.heightAim = 1.52f; ots.shoulderAim = 0.85f;
            SetYaw(ots, player.transform.eulerAngles.y);
            cam.transform.rotation = Quaternion.Euler(ots.Pitch, player.transform.eulerAngles.y, 0);
            ots.enabled = false;
        }
        var target = player.transform.position + Vector3.up * 1.15f;
        var p = player.transform;
        Render(cam, target + p.forward * 3.0f + Vector3.up * 0.15f, target, prefix + "_front.png");
        Render(cam, target + p.right * 3.0f + Vector3.up * 0.15f, target, prefix + "_right.png");
        Render(cam, target - p.forward * 3.0f + Vector3.up * 0.15f, target, prefix + "_back.png");
        var anim = player.GetComponentInChildren<Animator>();
        var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        var mid = (rh.position + lh.position) * 0.5f;
        Render(cam, mid + p.right * 0.42f + p.forward * 0.48f + Vector3.up * 0.12f, mid, prefix + "_hands.png");
        Restore(ots, cam, player, wasEnabled);
        if (motor != null) motor.enabled = motorWas;
        return "captured " + prefix;
    }

    static void Render(Camera cam, Vector3 pos, Vector3 look, string file)
    {
        cam.transform.position = pos;
        cam.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
        var rt = new RenderTexture(1100, 900, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(Dir, file), tex.EncodeToPNG());
        RenderTexture.active = prev;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }
}
