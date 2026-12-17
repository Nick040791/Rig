using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.Linq;

/// Builds the TPP player on top of a level: rifle socketed to the right hand in the bind pose,
/// poses made by rotating bones, wrists oriented so the bore follows the aim direction.
public static class TppBuilder4
{
    static string Fbx = "Assets/Characters/Nicholas/Nicholas_rigged_fingers.fbx";
    static string WeaponFbx = "Assets/Weapons/M4A1/M4A1_aligned.fbx";
    static GameObject ch;
    static Dictionary<string, (Vector3 pos, Quaternion rot, Quaternion parentWorld)> bind;

    public static string Run(string scenePath)
    {
        var scene = string.IsNullOrEmpty(scenePath)
            ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single)
            : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        ch = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx));
        ch.name = "Player";
        ch.transform.position = new Vector3(0f, 0.2f, 0f);
        ch.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        Transform B(string n) => ch.GetComponentsInChildren<Transform>().First(t => t.name == n);
        Transform BF(string frag) => ch.GetComponentsInChildren<Transform>().First(t => t.name.Contains(frag));

        var rUp = B("RightUpperArm"); var rLo = B("RightLowerArm"); var rHa = B("RightHand");
        var lUp = B("LeftUpperArm"); var lLo = B("LeftLowerArm"); var lHa = B("LeftHand");
        var chest = B("Chest");
        var head = B("Head");

        void Aim(Transform bone, Transform child, Vector3 target)
        {
            var cur = child.position - bone.position; var want = target - bone.position;
            if (cur.sqrMagnitude < 1e-8f || want.sqrMagnitude < 1e-8f) return;
            bone.rotation = Quaternion.FromToRotation(cur.normalized, want.normalized) * bone.rotation;
        }
        void TwoBone(Transform up, Transform lo, Transform end, Vector3 target, Vector3 pole)
        {
            Vector3 root = up.position;
            float a = (lo.position - root).magnitude, b = (end.position - lo.position).magnitude;
            Vector3 toT = target - root;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.005f);
            Vector3 dir = toT.normalized;
            float ang = Mathf.Acos(Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f));
            Vector3 p = pole - dir * Vector3.Dot(pole, dir); p.Normalize();
            Aim(up, lo, root + (dir * Mathf.Cos(ang) + p * Mathf.Sin(ang)) * a);
            Aim(lo, end, root + dir * d);
        }
        Vector3 HandFingersWorld(Transform h) =>
            (h.GetComponentsInChildren<Transform>().First(t => t.name.Contains("Middle3")).position
           - h.GetComponentsInChildren<Transform>().First(t => t.name.Contains("Middle1")).position).normalized;
        Vector3 HandPalmWorld(Transform h)
        {
            var ts = h.GetComponentsInChildren<Transform>();
            var i1 = ts.First(t => t.name.Contains("Index1")).position;
            var i3 = ts.First(t => t.name.Contains("Index3")).position;
            var p1 = ts.First(t => t.name.Contains("Pinky1")).position;
            return Vector3.Cross((i3 - i1).normalized, (i1 - p1).normalized).normalized;
        }
        void Orient(Transform h, Vector3 fingers, Vector3 palm)
        {
            fingers.Normalize(); palm.Normalize();
            h.rotation = Quaternion.FromToRotation(HandFingersWorld(h), fingers) * h.rotation;
            var pa = Vector3.ProjectOnPlane(HandPalmWorld(h), fingers);
            var pb = Vector3.ProjectOnPlane(palm, fingers);
            if (pa.sqrMagnitude > 1e-8f && pb.sqrMagnitude > 1e-8f)
                h.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(pa, pb, fingers), fingers) * h.rotation;
        }

        // ---------- rifle socket ----------
        var weaponRoot = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WeaponFbx));
        var rootT = weaponRoot.transform;
        var meshT = weaponRoot.GetComponentInChildren<MeshFilter>().transform;
        bool meshIsRoot = meshT == rootT;
        meshT.SetParent(rHa, true);
        if (!meshIsRoot) Object.DestroyImmediate(weaponRoot);
        meshT.name = "M4A1";

        var handFwd = (rHa.GetChild(0).position - rHa.position).normalized;
        var knuckles = (BF("RightHandIndex1").position - BF("RightHandPinky1").position).normalized;
        var palmNorm = Vector3.Cross(handFwd, knuckles).normalized;

        meshT.rotation = Quaternion.LookRotation(knuckles, -palmNorm);
        meshT.position = rHa.position + handFwd * 0.045f;

        var qAttach = meshT.localRotation;
        var pAttach = meshT.localPosition;
        float handScale = Mathf.Max(rHa.lossyScale.x, 1e-6f);

        void PlaceRifle(Vector3 gripWorld, Vector3 barrelDir, Vector3 upHint)
        {
            var barrel = barrelDir.normalized;
            var up = Vector3.ProjectOnPlane(upHint, barrel).normalized;
            var qGun = Quaternion.LookRotation(barrel, up);
            var qHand = qGun * Quaternion.Inverse(qAttach);
            var offset = qHand * (pAttach * handScale);
            TwoBone(rUp, rLo, rHa, gripWorld - offset, new Vector3(0.8f, -1f, -0.2f));
            rHa.rotation = qHand;
        }
        void PlaceLeftHand(float d)
        {
            var hg = meshT.position + meshT.forward * d - meshT.up * 0.035f;   // support hand under the handguard
            TwoBone(lUp, lLo, lHa, hg, new Vector3(-0.9f, -0.8f, -0.1f));
            Orient(lHa, meshT.right, meshT.up);
        }

        // ---------- aim ----------
        chest.rotation = Quaternion.AngleAxis(28f, Vector3.up) * chest.rotation;
        PlaceRifle(new Vector3(0.13f, 1.30f, 0.18f), new Vector3(-0.10f, 0f, 1f), Vector3.up);
        PlaceLeftHand(0.17f);
        head.rotation = Quaternion.AngleAxis(5f, Vector3.right) * head.rotation;
        {
            var hf = ch.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "headfront");
            var bore = meshT.forward; bore.y = 0f;
            if (hf != null && bore.sqrMagnitude > 1e-6f)
            {
                var vis = hf.position - head.position; vis.y = 0f;
                if (vis.sqrMagnitude > 1e-6f)
                {
                    float err = Vector3.SignedAngle(vis.normalized, bore.normalized, Vector3.up);
                    head.rotation = Quaternion.AngleAxis(err, Vector3.up) * head.rotation;
                }
            }
        }

        bind = new Dictionary<string, (Vector3, Quaternion, Quaternion)>();
        foreach (var t in ch.GetComponentsInChildren<Transform>())
            bind[t.name] = (t.localPosition, t.localRotation, t.parent != null ? t.parent.rotation : Quaternion.identity);

        var aimPose = new Dictionary<string, Quaternion>();
        foreach (var t in ch.GetComponentsInChildren<Transform>()) aimPose[t.name] = t.localRotation;

        // ---------- lowered ----------
        var lowPose = new Dictionary<string, Quaternion>();
        PlaceRifle(new Vector3(0.15f, 1.03f, 0.16f), new Vector3(-0.08f, -0.62f, 0.78f), Vector3.up);
        PlaceLeftHand(0.17f);
        foreach (var t in ch.GetComponentsInChildren<Transform>()) lowPose[t.name] = t.localRotation;
        foreach (var t in ch.GetComponentsInChildren<Transform>())
            if (aimPose.TryGetValue(t.name, out var q)) t.localRotation = q;

        // ---------- clips ----------
        var dir = "Assets/Animations";
        if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets", "Animations");
        var aimClip = MakeClip("Aim", 2.0f, 0f, null);
        var lowClip = MakeClip("Lowered", 2.0f, 0f, lowPose);
        var walkClip = MakeClip("Walk", 1.0f, 1f, null);
        var runClip = MakeClip("Run", 0.7f, 2f, null);
        foreach (var c in new[] { aimClip, lowClip, walkClip, runClip })
        {
            var p = $"{dir}/{c.name}.anim";
            AssetDatabase.DeleteAsset(p);
            AssetDatabase.CreateAsset(c, p);
        }

        // ---------- controller ----------
        var ctrlPath = $"{dir}/PlayerLocomotion.controller";
        AssetDatabase.DeleteAsset(ctrlPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        ctrl.AddParameter("Aiming", AnimatorControllerParameterType.Bool);
        ctrl.parameters.First(x => x.name == "Aiming").defaultBool = true;
        var sm = ctrl.layers[0].stateMachine;
        AnimationClip Load(string n) => AssetDatabase.LoadAssetAtPath<AnimationClip>($"{dir}/{n}.anim");

        var sAim = sm.AddState("Aim"); sAim.motion = Load("Aim");
        var sLow = sm.AddState("Lowered"); sLow.motion = Load("Lowered");
        var sWalk = sm.AddState("Walk"); sWalk.motion = Load("Walk");
        var sRun = sm.AddState("Run"); sRun.motion = Load("Run");
        sm.defaultState = sAim;

        void Trans(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, float threshold, string param)
        {
            var t = from.AddTransition(to);
            t.AddCondition(mode, threshold, param);
            t.hasExitTime = false; t.duration = 0.2f;
        }
        Trans(sAim, sLow, AnimatorConditionMode.IfNot, 0, "Aiming");
        Trans(sLow, sAim, AnimatorConditionMode.If, 0, "Aiming");
        Trans(sAim, sWalk, AnimatorConditionMode.Greater, 0.1f, "Speed");
        Trans(sWalk, sAim, AnimatorConditionMode.Less, 0.1f, "Speed");
        Trans(sWalk, sRun, AnimatorConditionMode.Greater, 3.5f, "Speed");
        Trans(sRun, sWalk, AnimatorConditionMode.Less, 3.5f, "Speed");

        var anim = ch.GetComponent<Animator>();
        if (anim == null) anim = ch.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var cc = ch.GetComponent<CharacterController>();
        if (cc == null) cc = ch.AddComponent<CharacterController>();
        cc.height = 1.78f; cc.radius = 0.30f; cc.center = new Vector3(0f, 0.89f, 0f);
        var driver = ch.GetComponent<TppPlayerController>();
        if (driver == null) driver = ch.AddComponent<TppPlayerController>();

        var fillGo = new GameObject("PlayerFill");
        fillGo.transform.SetParent(ch.transform, false);
        fillGo.transform.localPosition = new Vector3(0f, 1.45f, 0.25f);
        var fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Point; fill.range = 6f; fill.intensity = 2.2f;
        fill.color = new Color(1f, 0.96f, 0.88f); fill.shadows = LightShadows.None;

        // ---------- camera ----------
        var cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
        GameObject camGo; Camera cam;
        if (cams.Length > 0)
        {
            cam = cams[0]; camGo = cam.gameObject;
            foreach (var extra in cams.Skip(1)) Object.DestroyImmediate(extra.gameObject);
            foreach (var al in Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Skip(1))
                Object.DestroyImmediate(al);
            foreach (var mb in camGo.GetComponents<MonoBehaviour>()) Object.DestroyImmediate(mb);
        }
        else
        {
            camGo = new GameObject("Main Camera");
            cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
        }
        cam.fieldOfView = 45f; cam.nearClipPlane = 0.05f; cam.tag = "MainCamera";
        camGo.transform.position = new Vector3(0.82f, 1.50f, -1.10f);
        camGo.transform.LookAt(new Vector3(0.34f, 1.38f, 0.22f));
        driver.cameraTransform = camGo.transform;
        var osc = camGo.AddComponent<OverShoulderCamera>();
        osc.target = ch.transform; osc.distance = 1.10f; osc.height = 1.38f; osc.shoulder = 0.34f; osc.fov = 45f;

        var outPath = string.IsNullOrEmpty(scenePath) ? "Assets/Scenes/TPP_OverShoulder.unity" : "Assets/Scenes/Backrooms_TPP.unity";
        EditorSceneManager.SaveScene(scene, outPath);

        return "v4 bore=" + meshT.forward.ToString("F2") + " gun=" + meshT.position.ToString("F2") +
               " | clips " + aimClip.length.ToString("F2") + "/" + walkClip.length.ToString("F2") + "/" + runClip.length.ToString("F2");
    }

    static AnimationClip MakeClip(string name, float length, float gait, Dictionary<string, Quaternion> overridePose)
    {
        var clip = new AnimationClip { name = name, frameRate = 30f };
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        int frames = Mathf.Max(9, Mathf.RoundToInt(length * 30f));
        var times = Enumerable.Range(0, frames + 1).Select(i => i * length / frames).ToArray();

        float thighAmp = gait == 0 ? 0f : (gait == 1 ? 22f : 38f);
        float kneeAmp = gait == 0 ? 0f : (gait == 1 ? 46f : 86f);
        float lean = gait == 0 ? 0f : (gait == 1 ? 4f : 11f);
        float bob = gait == 0 ? 0.004f : (gait == 1 ? 0.018f : 0.032f);

        var hp = bind["Hips"].pos;
        var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve();
        foreach (var t in times)
        {
            float ph = t / length * Mathf.PI * 2f;
            cx.AddKey(t, hp.x); cy.AddKey(t, hp.y + Mathf.Cos(ph * 2f) * bob); cz.AddKey(t, hp.z);
        }
        var hpath = Path("Hips");
        clip.SetCurve(hpath, typeof(Transform), "localPosition.x", cx);
        clip.SetCurve(hpath, typeof(Transform), "localPosition.y", cy);
        clip.SetCurve(hpath, typeof(Transform), "localPosition.z", cz);

        foreach (var side in new[] { "Left", "Right" })
        {
            float phase = side == "Left" ? 0f : Mathf.PI;
            var thigh = new AnimationCurve(); var knee = new AnimationCurve(); var foot = new AnimationCurve();
            foreach (var t in times)
            {
                float ph = t / length * Mathf.PI * 2f + phase;
                thigh.AddKey(t, -thighAmp * Mathf.Sin(ph));
                knee.AddKey(t, kneeAmp * Mathf.Clamp01(-Mathf.Sin(ph)));
                foot.AddKey(t, thighAmp * 0.30f * Mathf.Sin(ph) - kneeAmp * 0.30f * Mathf.Clamp01(-Mathf.Sin(ph)));
            }
            AddRotWorldX(clip, side + "UpperLeg", thigh);
            AddRotWorldX(clip, side + "LowerLeg", knee);
            AddRotWorldX(clip, side + "Foot", foot);
        }

        AddRotWorldFunc(clip, "Chest", times, t =>
        {
            float ph = t / length * Mathf.PI * 2f;
            float yaw = -Mathf.Sin(ph) * (gait == 0 ? 0.4f : 2.5f);
            return Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-lean, Vector3.right);
        });

        foreach (var t in ch.GetComponentsInChildren<Transform>())
        {
            if (t == ch.transform || IsAnimated(t.name)) continue;
            if (!bind.TryGetValue(t.name, out var b)) continue;
            var q = (overridePose != null && overridePose.TryGetValue(t.name, out var o)) ? o : b.rot;
            AddConstRotation(clip, Path(t.name), q, length);
        }
        return clip;
    }

    static bool IsAnimated(string n) =>
        n.EndsWith("UpperLeg") || n.EndsWith("LowerLeg") || n.EndsWith("Foot") || n == "Chest" || n == "Hips";

    static string Path(string bone)
    {
        var t = ch.GetComponentsInChildren<Transform>().First(x => x.name == bone);
        var parts = new List<string>();
        while (t != null && t != ch.transform) { parts.Insert(0, t.name); t = t.parent; }
        return string.Join("/", parts);
    }

    static void AddRotWorldX(AnimationClip clip, string bone, AnimationCurve degrees) =>
        AddRotWorldFunc(clip, bone, degrees.keys.Select(k => k.time).ToArray(),
            t => Quaternion.AngleAxis(degrees.Evaluate(t), Vector3.right));

    static void AddRotWorldFunc(AnimationClip clip, string bone, float[] times, System.Func<float, Quaternion> worldDelta)
    {
        var b = bind[bone];
        var qx = new AnimationCurve(); var qy = new AnimationCurve(); var qz = new AnimationCurve(); var qw = new AnimationCurve();
        foreach (var t in times)
        {
            var world = worldDelta(t) * (b.parentWorld * b.rot);
            var local = Quaternion.Inverse(b.parentWorld) * world;
            qx.AddKey(t, local.x); qy.AddKey(t, local.y); qz.AddKey(t, local.z); qw.AddKey(t, local.w);
        }
        var p = Path(bone);
        clip.SetCurve(p, typeof(Transform), "localRotation.x", qx);
        clip.SetCurve(p, typeof(Transform), "localRotation.y", qy);
        clip.SetCurve(p, typeof(Transform), "localRotation.z", qz);
        clip.SetCurve(p, typeof(Transform), "localRotation.w", qw);
    }

    static void AddConstRotation(AnimationClip clip, string path, Quaternion q, float endTime)
    {
        clip.SetCurve(path, typeof(Transform), "localRotation.x", AnimationCurve.Constant(0f, endTime, q.x));
        clip.SetCurve(path, typeof(Transform), "localRotation.y", AnimationCurve.Constant(0f, endTime, q.y));
        clip.SetCurve(path, typeof(Transform), "localRotation.z", AnimationCurve.Constant(0f, endTime, q.z));
        clip.SetCurve(path, typeof(Transform), "localRotation.w", AnimationCurve.Constant(0f, endTime, q.w));
    }
}
