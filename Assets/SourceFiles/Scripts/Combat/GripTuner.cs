using System.Linq;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// Live grip tuner: press G in play mode to get sliders for the active weapon's hand/weapon
/// offsets, watch the character change, then LOG or SAVE the numbers.
public class GripTuner : MonoBehaviour
{
    /// True while the tuner panel is open — combat input is suppressed so slider clicks do not fire.
    public static bool Open { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Open = false; }   // domain reload is off in this project
#if ENABLE_INPUT_SYSTEM
    UnityEngine.InputSystem.Key toggleKey = UnityEngine.InputSystem.Key.G;
    UnityEngine.InputSystem.Key switchKey = UnityEngine.InputSystem.Key.Tab;
#else
    public KeyCode toggleKey = KeyCode.G;
    public KeyCode switchKey = KeyCode.Tab;
#endif

    GameObject panel;
    bool built;
    Camera mainCam, gripCam;
    float camYaw = 160f, camPitch = 10f, camDist = 0.85f;   // front-right view: the hands, not the back
    bool dirty;
    float dirtyAt;
    int index;
    readonly List<(float min, float max, Action<float> set)> refresh = new List<(float, float, Action<float>)>();

    void Awake()
    {
        Open = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // belt and braces: never start with the inspection camera or a stale panel active
        foreach (var c in GetComponentsInChildren<Camera>(true))
            if (c.name == "GripCam") c.enabled = false;
        foreach (var c in FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
            if (c.name != "GripCam") c.enabled = true;

        CaptureDefaults();
        LoadSaved();
    }

    // ---------- defaults / snapshot ----------
    readonly List<SaveEnvelope> defaults = new List<SaveEnvelope>();

    void CaptureDefaults()
    {
        defaults.Clear();
        foreach (var w in PlayerCombat.Loadout) defaults.Add(ToEnvelope(w));
    }

    void ResetDefaults()
    {
        foreach (var d in defaults)
            foreach (var w in PlayerCombat.Loadout)
                if (w.name == d.name) FromEnvelope(w, d);
        Rebuild();
    }

    static SaveEnvelope ToEnvelope(PlayerCombat.WeaponSpec w) => new SaveEnvelope
    {
        name = w.name,
        gripHip = w.gripHip, gripAim = w.gripAim, supportHip = w.supportHip, supportAim = w.supportAim,
        wristFix = w.wristFix, supportWristFix = w.supportWristFix,
        handRoll = w.handRoll, supportRoll = w.supportRoll,
        hipTilt = w.hipTilt, mountPos = w.mountPos, mountEuler = w.mountEuler
    };

    static void FromEnvelope(PlayerCombat.WeaponSpec w, SaveEnvelope e)
    {
        w.gripHip = e.gripHip; w.gripAim = e.gripAim;
        w.supportHip = e.supportHip; w.supportAim = e.supportAim;
        w.wristFix = e.wristFix; w.supportWristFix = e.supportWristFix;
        w.handRoll = e.handRoll; w.supportRoll = e.supportRoll;
        w.hipTilt = e.hipTilt; w.mountPos = e.mountPos; w.mountEuler = e.mountEuler;
    }

    void Update()
    {
        if (RigGamepad.Paused) return;
        bool toggle = false, next = false;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            toggle = kb[(UnityEngine.InputSystem.Key)toggleKey].wasPressedThisFrame;
            next = kb[(UnityEngine.InputSystem.Key)switchKey].wasPressedThisFrame;
        }
#else
        toggle = Input.GetKeyDown(toggleKey);
        next = Input.GetKeyDown(switchKey);
#endif
        if (toggle) Toggle();
        if (next && built && panel.activeSelf)
        {
            index = (index + 1) % PlayerCombat.Loadout.Length;
            var pc = GetComponent<PlayerCombat>();
            if (pc != null) pc.Equip(index, true);
            Rebuild();
        }
    }

    void Toggle()
    {
        if (!built) Build();                       // Build always creates the panel hidden

        bool opening = !panel.activeSelf;
        if (opening)
        {
            var pc = GetComponent<PlayerCombat>();
            if (pc != null) index = pc.Index;      // always tune the weapon actually in hand
        }
        panel.SetActive(opening);
        Open = opening;
        Cursor.lockState = opening ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = opening;

        var motor = GetComponent<PlayerMotor>();
        if (motor != null) motor.enabled = !opening;          // stand still while framing the hands

        var cams = FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
        var grips = cams.Where(c => c.name == "GripCam").ToArray();
        var mains = cams.Where(c => c.name != "GripCam").ToArray();
        foreach (var g in grips) g.enabled = opening && g == (gripCam != null ? gripCam : g);
        foreach (var m in mains) m.enabled = !opening;        // fixed inspection view while tuning

        if (opening) Rebuild();
    }

    void Build()
    {
        var canvasGo = new GameObject("GripTunerCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            var es = new GameObject("TunerEventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            es.transform.SetParent(transform, false);
        }
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvasGo.transform, false);
        var prt = (RectTransform)panel.transform;
        prt.anchorMin = new Vector2(0f, 0.5f); prt.anchorMax = new Vector2(0f, 0.5f);
        prt.pivot = new Vector2(0f, 0.5f);
        prt.sizeDelta = new Vector2(430f, 880f);
        prt.anchoredPosition = new Vector2(12f, 0f);
        panel.GetComponent<Image>().color = new Color(0.04f, 0.05f, 0.06f, 0.88f);

        foreach (var stale in GetComponentsInChildren<Camera>(true).Where(c => c.name == "GripCam").ToArray())
            Destroy(stale.gameObject);

        mainCam = Camera.main;
        if (mainCam == null) mainCam = FindObjectsByType<Camera>(FindObjectsInactive.Exclude).FirstOrDefault(c => c.name != "GripCam");
        var camGo = new GameObject("GripCam", typeof(Camera));
        camGo.transform.SetParent(transform, false);
        gripCam = camGo.GetComponent<Camera>();
        gripCam.fieldOfView = 45f;
        gripCam.clearFlags = CameraClearFlags.Skybox;
        gripCam.enabled = false;

        built = true;
        Rebuild();
        panel.SetActive(false);      // always starts closed; the first G opens it
    }

    void Rebuild()
    {
        foreach (Transform child in panel.transform) Destroy(child.gameObject);
        refresh.Clear();

        var weapon = PlayerCombat.Loadout[index];
        float y = -18f;

        Header(weapon.name + "   [Tab] weapon   [G] close", ref y);

        Row("grip hip Y", weapon.gripHip.y, 0.6f, 1.6f, v => weapon.gripHip = new Vector3(weapon.gripHip.x, v, weapon.gripHip.z), ref y);
        Row("grip hip Z", weapon.gripHip.z, 0f, 1f, v => weapon.gripHip = new Vector3(weapon.gripHip.x, weapon.gripHip.y, v), ref y);
        Row("grip aim Y", weapon.gripAim.y, 0.8f, 1.7f, v => weapon.gripAim = new Vector3(weapon.gripAim.x, v, weapon.gripAim.z), ref y);
        Row("grip aim Z", weapon.gripAim.z, 0f, 1f, v => weapon.gripAim = new Vector3(weapon.gripAim.x, weapon.gripAim.y, v), ref y);
        Row("support aim Y", weapon.supportAim.y, 0.6f, 1.7f, v => weapon.supportAim = new Vector3(weapon.supportAim.x, v, weapon.supportAim.z), ref y);
        Row("support aim Z", weapon.supportAim.z, 0f, 1f, v => weapon.supportAim = new Vector3(weapon.supportAim.x, weapon.supportAim.y, v), ref y);
        Row("wristFix X", weapon.wristFix.x, -180f, 180f, v => weapon.wristFix = new Vector3(v, weapon.wristFix.y, weapon.wristFix.z), ref y);
        Row("wristFix Y", weapon.wristFix.y, -180f, 180f, v => weapon.wristFix = new Vector3(weapon.wristFix.x, v, weapon.wristFix.z), ref y);
        Row("wristFix Z", weapon.wristFix.z, -180f, 180f, v => weapon.wristFix = new Vector3(weapon.wristFix.x, weapon.wristFix.y, v), ref y);
        Row("support wristFix X", weapon.supportWristFix.x, -180f, 180f, v => weapon.supportWristFix = new Vector3(v, weapon.supportWristFix.y, weapon.supportWristFix.z), ref y);
        Row("support wristFix Y", weapon.supportWristFix.y, -180f, 180f, v => weapon.supportWristFix = new Vector3(weapon.supportWristFix.x, v, weapon.supportWristFix.z), ref y);
        Row("support wristFix Z", weapon.supportWristFix.z, -180f, 180f, v => weapon.supportWristFix = new Vector3(weapon.supportWristFix.x, weapon.supportWristFix.y, v), ref y);
        Row("hand roll", weapon.handRoll, -180f, 180f, v => weapon.handRoll = v, ref y);
        Row("support roll", weapon.supportRoll, -180f, 180f, v => weapon.supportRoll = v, ref y);
        Row("hip tilt", weapon.hipTilt, -60f, 30f, v => weapon.hipTilt = v, ref y);
        Row("mount X", weapon.mountPos.x, -0.15f, 0.25f, v => weapon.mountPos = new Vector3(v, weapon.mountPos.y, weapon.mountPos.z), ref y);
        Row("mount Y", weapon.mountPos.y, -0.15f, 0.25f, v => weapon.mountPos = new Vector3(weapon.mountPos.x, v, weapon.mountPos.z), ref y);
        Row("mount Z", weapon.mountPos.z, -0.15f, 0.25f, v => weapon.mountPos = new Vector3(weapon.mountPos.x, weapon.mountPos.y, v), ref y);

        Row("gun rot X", weapon.mountEuler.x, -180f, 180f, v => weapon.mountEuler = new Vector3(v, weapon.mountEuler.y, weapon.mountEuler.z), ref y);
        Row("gun rot Y", weapon.mountEuler.y, -180f, 180f, v => weapon.mountEuler = new Vector3(weapon.mountEuler.x, v, weapon.mountEuler.z), ref y);
        Row("gun rot Z", weapon.mountEuler.z, -180f, 180f, v => weapon.mountEuler = new Vector3(weapon.mountEuler.x, weapon.mountEuler.y, v), ref y);

        Row("CAM yaw", camYaw, -180f, 180f, v => camYaw = v, ref y);
        Row("CAM pitch", camPitch, -40f, 80f, v => camPitch = v, ref y);
        Row("CAM zoom", camDist, 0.25f, 2.5f, v => camDist = v, ref y);

        Button("LOG VALUES", ref y, LogValues);
        Button("SAVE NOW", ref y, () => { SaveAll(); Debug.Log("GripTuner: saved all weapon grips to " + SavePath); });
        Button("RESET TO DEFAULTS", ref y, ResetDefaults);
    }

    void LateUpdate()
    {
        if (!Open || gripCam == null) return;
        var anim = GetComponentInChildren<Animator>();
        var p = transform;
        Vector3 target = (anim != null && anim.avatar != null)
            ? anim.GetBoneTransform(HumanBodyBones.RightHand).position
            : p.position + Vector3.up * 1.3f;

        var rot = Quaternion.Euler(camPitch, camYaw, 0f);
        gripCam.transform.position = target - rot * Vector3.forward * camDist;
        gripCam.transform.rotation = Quaternion.LookRotation(target - gripCam.transform.position, Vector3.up);
    }

    void Header(string text, ref float y)
    {
        var go = new GameObject("Header", typeof(RectTransform));
        go.transform.SetParent(panel.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(14f, y);
        rt.sizeDelta = new Vector2(400f, 34f);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = text; t.fontSize = 18f; t.color = new Color(0.95f, 0.9f, 0.6f);
        y -= 38f;
    }

    void Row(string label, float value, float min, float max, Action<float> setter, ref float y)
    {
        var rowGo = new GameObject("Row_" + label, typeof(RectTransform));
        rowGo.transform.SetParent(panel.transform, false);
        var rt = (RectTransform)rowGo.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(14f, y);
        rt.sizeDelta = new Vector2(400f, 30f);

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(rowGo.transform, false);
        var lrt = (RectTransform)labelGo.transform;
        lrt.anchorMin = new Vector2(0f, 0.5f); lrt.anchorMax = new Vector2(0f, 0.5f);
        lrt.pivot = new Vector2(0f, 0.5f);
        lrt.sizeDelta = new Vector2(140f, 26f);
        var lt = labelGo.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) lt.font = TMP_Settings.defaultFontAsset;
        lt.text = label; lt.fontSize = 16f; lt.color = new Color(0.8f, 0.84f, 0.8f);

        var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
        sliderGo.transform.SetParent(rowGo.transform, false);
        var srt = (RectTransform)sliderGo.transform;
        srt.anchorMin = srt.anchorMax = new Vector2(0f, 0.5f);
        srt.pivot = new Vector2(0f, 0.5f);
        srt.anchoredPosition = new Vector2(150f, 0f);
        srt.sizeDelta = new Vector2(180f, 16f);

        var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(sliderGo.transform, false);
        var bgr = (RectTransform)bg.transform; bgr.anchorMin = Vector2.zero; bgr.anchorMax = Vector2.one;
        bgr.offsetMin = Vector2.zero; bgr.offsetMax = Vector2.zero;
        bg.GetComponent<Image>().color = new Color(0.18f, 0.19f, 0.2f);

        var fillArea = new GameObject("FillArea", typeof(RectTransform));
        fillArea.transform.SetParent(sliderGo.transform, false);
        var far = (RectTransform)fillArea.transform; far.anchorMin = Vector2.zero; far.anchorMax = Vector2.one;
        far.offsetMin = new Vector2(0, 4); far.offsetMax = new Vector2(0, -4);
        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        var frt = (RectTransform)fill.transform; frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
        frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
        fill.GetComponent<Image>().color = new Color(0.85f, 0.72f, 0.3f);

        var handleArea = new GameObject("HandleArea", typeof(RectTransform));
        handleArea.transform.SetParent(sliderGo.transform, false);
        var har = (RectTransform)handleArea.transform; har.anchorMin = Vector2.zero; har.anchorMax = Vector2.one;
        har.offsetMin = Vector2.zero; har.offsetMax = Vector2.zero;
        var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        ((RectTransform)handle.transform).sizeDelta = new Vector2(12f, 22f);
        handle.GetComponent<Image>().color = new Color(0.92f, 0.9f, 0.84f);

        var slider = sliderGo.GetComponent<Slider>();
        slider.minValue = min; slider.maxValue = max;
        slider.fillRect = frt; slider.handleRect = (RectTransform)handle.transform;
        slider.targetGraphic = handle.GetComponent<Image>();
        slider.SetValueWithoutNotify(value);
        slider.onValueChanged.AddListener(v => setter(v));

        // click-to-type value field: drag for coarse, type for precise
        var valGo = new GameObject("Value", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
        valGo.transform.SetParent(rowGo.transform, false);
        var vrt = (RectTransform)valGo.transform;
        vrt.anchorMin = vrt.anchorMax = new Vector2(0f, 0.5f);
        vrt.pivot = new Vector2(0f, 0.5f);
        vrt.anchoredPosition = new Vector2(340f, 0f);
        vrt.sizeDelta = new Vector2(78f, 24f);
        valGo.GetComponent<Image>().color = new Color(0.12f, 0.13f, 0.14f);

        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(valGo.transform, false);
        var trt2 = (RectTransform)textGo.transform;
        trt2.anchorMin = Vector2.zero; trt2.anchorMax = Vector2.one;
        trt2.offsetMin = new Vector2(6f, 2f); trt2.offsetMax = new Vector2(-4f, -2f);
        var vt = textGo.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) vt.font = TMP_Settings.defaultFontAsset;
        vt.fontSize = 15f;
        vt.color = new Color(0.92f, 0.92f, 0.88f);
        vt.alignment = TextAlignmentOptions.Left;

        var field = valGo.GetComponent<TMP_InputField>();
        field.textViewport = trt2;
        field.textComponent = vt;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.SetTextWithoutNotify(value.ToString("0.###"));

        void Apply(string raw)
        {
            if (!float.TryParse(raw, out var typed)) return;
            typed = Mathf.Clamp(typed, min, max);
            setter(typed);
            slider.SetValueWithoutNotify(typed);
            field.SetTextWithoutNotify(typed.ToString("0.###"));
            Debug.Log("[GripTuner] " + label + " = " + typed.ToString("0.###"));
        }

        field.onSubmit.AddListener(Apply);
        field.onEndEdit.AddListener(Apply);
        slider.onValueChanged.AddListener(v => field.SetTextWithoutNotify(v.ToString("0.###")));

        y -= 32f;
    }

    void Button(string label, ref float y, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(panel.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(14f, y);
        rt.sizeDelta = new Vector2(190f, 30f);
        go.GetComponent<Image>().color = new Color(0.16f, 0.17f, 0.18f);
        go.GetComponent<Button>().onClick.AddListener(action);

        var tGo = new GameObject("Text", typeof(RectTransform));
        tGo.transform.SetParent(go.transform, false);
        var trt = (RectTransform)tGo.transform; trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
        var t = tGo.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = label; t.fontSize = 16f; t.alignment = TextAlignmentOptions.Center;
        t.color = new Color(0.9f, 0.9f, 0.86f);
        y -= 36f;
    }

    void LogValues()
    {
        var w = PlayerCombat.Loadout[index];
        var sb = new StringBuilder();
        sb.AppendLine("=== GRIP: " + w.name + " ===");
        sb.AppendLine("gripHip=" + V(w.gripHip) + " gripAim=" + V(w.gripAim));
        sb.AppendLine("supportHip=" + V(w.supportHip) + " supportAim=" + V(w.supportAim));
        sb.AppendLine("wristFix=" + V(w.wristFix) + " handRoll=" + w.handRoll.ToString("F1"));
        sb.AppendLine("supportWristFix=" + V(w.supportWristFix) + " supportRoll=" + w.supportRoll.ToString("F1"));
        sb.AppendLine("hipTilt=" + w.hipTilt.ToString("F1") + " mountPos=" + V(w.mountPos) + " mountEuler=" + V(w.mountEuler));
        Debug.Log(sb.ToString());
    }

    static string V(Vector3 v) => "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";

    static string SavePath => System.IO.Path.Combine(Application.persistentDataPath, "WeaponGrips.json");

    static SaveFile ReadFile()
    {
        try
        {
            if (System.IO.File.Exists(SavePath))
                return JsonUtility.FromJson<SaveFile>(System.IO.File.ReadAllText(SavePath)) ?? new SaveFile();
            var asset = Resources.Load<TextAsset>("WeaponGrips");
            if (asset != null) return JsonUtility.FromJson<SaveFile>(asset.text) ?? new SaveFile();
        }
        catch (Exception e) { Debug.LogWarning("GripTuner read failed: " + e.Message); }
        return new SaveFile();
    }

    /// Writes every weapon's grip so switching weapons never overwrites the other one.
    void SaveAll()
    {
        var file = ReadFile();
        foreach (var w in PlayerCombat.Loadout)
        {
            var entry = file.weapons.Find(e => e.name == w.name);
            if (entry == null) { entry = new SaveEnvelope { name = w.name }; file.weapons.Add(entry); }
            entry.name = w.name;
            entry.gripHip = w.gripHip; entry.gripAim = w.gripAim;
            entry.supportHip = w.supportHip; entry.supportAim = w.supportAim;
            entry.wristFix = w.wristFix; entry.supportWristFix = w.supportWristFix;
            entry.handRoll = w.handRoll; entry.supportRoll = w.supportRoll;
            entry.hipTilt = w.hipTilt; entry.mountPos = w.mountPos; entry.mountEuler = w.mountEuler;
        }
        var json = JsonUtility.ToJson(file, true);
        try { System.IO.File.WriteAllText(SavePath, json); }
        catch (Exception e) { Debug.LogWarning("GripTuner save failed: " + e.Message); }
#if UNITY_EDITOR
        try
        {
            System.IO.File.WriteAllText("Assets/Resources/WeaponGrips.json", json);
            UnityEditor.AssetDatabase.Refresh();
        }
        catch { }
#endif
    }

    /// Pulls every saved weapon grip back in so tuning survives play sessions.
    void LoadSaved()
    {
        var file = ReadFile();
        if (file == null || file.weapons == null || file.weapons.Count == 0) return;
        foreach (var saved in file.weapons)
        {
            foreach (var w in PlayerCombat.Loadout)
            {
                if (saved.name != w.name) continue;
                w.gripHip = saved.gripHip; w.gripAim = saved.gripAim;
                w.supportHip = saved.supportHip; w.supportAim = saved.supportAim;
                w.wristFix = saved.wristFix; w.supportWristFix = saved.supportWristFix;
                w.handRoll = saved.handRoll; w.supportRoll = saved.supportRoll;
                w.hipTilt = saved.hipTilt; w.mountPos = saved.mountPos; w.mountEuler = saved.mountEuler;
                Debug.Log("GripTuner: loaded saved grip for " + w.name);
            }
        }
    }

    [Serializable]
    public class SaveFile { public List<SaveEnvelope> weapons = new List<SaveEnvelope>(); }

    [Serializable]
    public class SaveEnvelope
    {
        public string name;
        public Vector3 gripHip, gripAim, supportHip, supportAim, wristFix, supportWristFix;
        public float handRoll, supportRoll, hipTilt;
        public Vector3 mountPos, mountEuler;
    }
}
