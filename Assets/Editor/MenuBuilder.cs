using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using TMPro;
using System.Linq;

/// Builds Assets/Scenes/MainMenu.unity: title, Campaign (coming soon), Multiplayer, Settings.
public static class MenuBuilder
{
    static TMP_FontAsset font;

    public static string Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        font = TMP_Settings.defaultFontAsset;
        if (font == null)
            font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        if (font == null)
        {
            var g = AssetDatabase.FindAssets("t:TMP_FontAsset").FirstOrDefault();
            if (!string.IsNullOrEmpty(g)) font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(g));
        }

        // ---- camera (canvas is overlay, camera only clears the screen) ----
        var camGo = new GameObject("Menu Camera");
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.04f, 0.045f, 0.05f);
        cam.cullingMask = 0;
        cam.tag = "MainCamera";
        camGo.AddComponent<AudioListener>();

        // ---- canvas ----
        var canvasGo = new GameObject("Menu Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        // ---- event system (new Input System) ----
        var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        // ---- background ----
        var bg = NewUI("Background", canvasGo.transform);
        Stretch(bg);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0.05f, 0.055f, 0.06f, 1f);
        bgImg.raycastTarget = false;

        var stripe = NewUI("AccentBar", canvasGo.transform);
        var srt = stripe;
        srt.anchorMin = new Vector2(0f, 0f); srt.anchorMax = new Vector2(0f, 1f);
        srt.pivot = new Vector2(0f, 0.5f);
        srt.sizeDelta = new Vector2(6f, 0f);
        srt.anchoredPosition = Vector2.zero;
        var sImg = stripe.gameObject.AddComponent<Image>();
        sImg.color = new Color(0.85f, 0.72f, 0.25f, 0.9f);
        sImg.raycastTarget = false;

        // ---- controller ----
        var ctrlGo = new GameObject("Menu");
        var ctrl = ctrlGo.AddComponent<MenuController>();

        // ================= MAIN =================
        var main = NewUI("Panel_Main", canvasGo.transform); Stretch(main);

        var title = MakeText(main, "Title", "SH!T", 110, new Vector2(0, 250), TextAlignmentOptions.Center, new Color(0.95f, 0.95f, 0.92f));
        title.fontStyle = FontStyles.Bold;

        var sub = MakeText(main, "Subtitle", "B A C K R O O M S", 30, new Vector2(0, 165), TextAlignmentOptions.Center, new Color(0.62f, 0.64f, 0.60f));

        var campaign = MakeButton(main, "Btn_Campaign", "CAMPAIGN   ·   COMING SOON", new Vector2(0, 55), new Vector2(460, 70), null, false);
        var multiplayer = MakeButton(main, "Btn_Multiplayer", "MULTIPLAYER", new Vector2(0, -35), new Vector2(460, 70), null, true);
        var settingsBtn = MakeButton(main, "Btn_Settings", "SETTINGS", new Vector2(0, -125), new Vector2(460, 70), null, true);

        var hint = MakeText(main, "Hint", "v0.1  ·  pre-alpha", 20, new Vector2(0, -330), TextAlignmentOptions.Center, new Color(0.45f, 0.47f, 0.45f));

        // ================= MULTIPLAYER =================
        var mp = NewUI("Panel_Multiplayer", canvasGo.transform); Stretch(mp);
        MakeText(mp, "MPTitle", "MULTIPLAYER", 64, new Vector2(0, 260), TextAlignmentOptions.Center, new Color(0.95f, 0.95f, 0.92f));
        MakeText(mp, "MPBody", "Online play is not wired up yet.\nRun a local match against bots.", 26,
                 new Vector2(0, 170), TextAlignmentOptions.Center, new Color(0.68f, 0.70f, 0.66f));
        var localBtn = MakeButton(mp, "Btn_Local", "LOCAL MATCH (BOTS)", new Vector2(0, 40), new Vector2(460, 70), null, true);
        var onlineBtn = MakeButton(mp, "Btn_Online", "ONLINE   ·   COMING SOON", new Vector2(0, -50), new Vector2(460, 70), null, false);
        var mpBack = MakeButton(mp, "Btn_MPBack", "BACK", new Vector2(0, -160), new Vector2(220, 56), null, true);

        // ================= SETTINGS =================
        var st = NewUI("Panel_Settings", canvasGo.transform); Stretch(st);
        MakeText(st, "STitle", "SETTINGS", 64, new Vector2(0, 330), TextAlignmentOptions.Center, new Color(0.95f, 0.95f, 0.92f));

        MakeRowLabel(st, "VolLabel", "MASTER VOLUME", 230);
        var volSlider = MakeSlider(st, "Slider_Volume", new Vector2(200, 230), new Vector2(420, 24), 0f, 1f, out var volVal);

        MakeRowLabel(st, "SensLabel", "MOUSE SENSITIVITY", 140);
        var sensSlider = MakeSlider(st, "Slider_Sens", new Vector2(200, 140), new Vector2(420, 24), 0.5f, 8f, out var sensVal);

        MakeRowLabel(st, "FsLabel", "FULLSCREEN", 50);
        var fsToggle = MakeToggle(st, "Toggle_Fullscreen", new Vector2(-10, 50));

        MakeRowLabel(st, "QualLabel", "QUALITY", -40);
        var qualBtn = MakeButton(st, "Btn_Quality", "", new Vector2(200, -40), new Vector2(420, 52), null, true);
        var qualVal = qualBtn.transform.Find("Label").GetComponent<TMP_Text>();

        var stBack = MakeButton(st, "Btn_StBack", "BACK", new Vector2(0, -230), new Vector2(220, 56), null, true);


        // ================= SESSION CREATOR =================
        var se = NewUI("Panel_Session", canvasGo.transform); Stretch(se);
        MakeText(se, "SeTitle", "LOCAL SESSION", 64, new Vector2(0, 350), TextAlignmentOptions.Center, new Color(0.95f, 0.95f, 0.92f));
        MakeText(se, "SeSub", "deathmatch rules  ·  bots only", 24, new Vector2(0, 285), TextAlignmentOptions.Center, new Color(0.60f, 0.62f, 0.58f));

        var modePrev  = MakeButton(se, "Btn_ModePrev",  "<", new Vector2(-20, 190), new Vector2(56, 52), null, true);
        var mapPrev   = MakeButton(se, "Btn_MapPrev",   "<", new Vector2(-20, 100), new Vector2(56, 52), null, true);
        var botsPrev  = MakeButton(se, "Btn_BotsPrev",  "<", new Vector2(-20, 10),  new Vector2(56, 52), null, true);
        var diffPrev  = MakeButton(se, "Btn_DiffPrev",  "<", new Vector2(-20, -80), new Vector2(56, 52), null, true);
        var modeNext  = MakeButton(se, "Btn_ModeNext",  ">", new Vector2(300, 190), new Vector2(56, 52), null, true);
        var mapNext   = MakeButton(se, "Btn_MapNext",   ">", new Vector2(300, 100), new Vector2(56, 52), null, true);
        var botsNext  = MakeButton(se, "Btn_BotsNext",  ">", new Vector2(300, 10),  new Vector2(56, 52), null, true);
        var diffNext  = MakeButton(se, "Btn_DiffNext",  ">", new Vector2(300, -80), new Vector2(56, 52), null, true);

        MakeRowLabel(se, "ModeLabel", "GAME TYPE", 190);
        MakeRowLabel(se, "MapLabel", "MAP", 100);
        MakeRowLabel(se, "BotsLabel", "BOTS", 10);
        MakeRowLabel(se, "DiffLabel", "DIFFICULTY", -80);

        var modeVal = MakeValue(se, "Val_Mode", "DEATHMATCH", 190);
        var mapVal  = MakeValue(se, "Val_Map", "BACKROOMS", 100);
        var botsVal = MakeValue(se, "Val_Bots", "4", 10);
        var diffVal = MakeValue(se, "Val_Diff", "NORMAL", -80);

        var startSession = MakeButton(se, "Btn_StartSession", "START SESSION", new Vector2(0, -200), new Vector2(460, 70), null, true);
        var seBack = MakeButton(se, "Btn_SeBack", "BACK", new Vector2(0, -290), new Vector2(220, 56), null, true);

        // ---- wiring ----
        ctrl.mainPanel = main.gameObject;
        ctrl.multiplayerPanel = mp.gameObject;
        ctrl.settingsPanel = st.gameObject;
        ctrl.volumeSlider = volSlider;
        ctrl.sensitivitySlider = sensSlider;
        ctrl.fullscreenToggle = fsToggle;
        ctrl.volumeValue = volVal;
        ctrl.sensitivityValue = sensVal;
        ctrl.qualityValue = qualVal;

        ctrl.sessionPanel = se.gameObject;
        ctrl.startSessionButton = startSession.GetComponent<Button>();
        ctrl.gameModeValue = modeVal;
        ctrl.mapValue = mapVal;
        ctrl.botsValue = botsVal;
        ctrl.difficultyValue = diffVal;
        ctrl.mainFirst = multiplayer;
        ctrl.multiplayerFirst = localBtn;
        ctrl.sessionFirst = startSession;
        ctrl.settingsFirst = volSlider.gameObject;

        ctrl.btnMultiplayer = multiplayer.GetComponent<Button>();
        ctrl.btnSettings = settingsBtn.GetComponent<Button>();
        ctrl.btnLocal = localBtn.GetComponent<Button>();
        ctrl.btnStartSession = startSession.GetComponent<Button>();
        ctrl.btnMpBack = mpBack.GetComponent<Button>();
        ctrl.btnSeBack = seBack.GetComponent<Button>();
        ctrl.btnStBack = stBack.GetComponent<Button>();
        ctrl.btnQuality = qualBtn.GetComponent<Button>();
        ctrl.btnModePrev = modePrev.GetComponent<Button>();
        ctrl.btnModeNext = modeNext.GetComponent<Button>();
        ctrl.btnMapPrev = mapPrev.GetComponent<Button>();
        ctrl.btnMapNext = mapNext.GetComponent<Button>();
        ctrl.btnBotsPrev = botsPrev.GetComponent<Button>();
        ctrl.btnBotsNext = botsNext.GetComponent<Button>();
        ctrl.btnDiffPrev = diffPrev.GetComponent<Button>();
        ctrl.btnDiffNext = diffNext.GetComponent<Button>();

        mp.gameObject.SetActive(false);
        st.gameObject.SetActive(false);
        se.gameObject.SetActive(false);

        EditorSceneManager.SaveScene(scene, "Assets/Scenes/MainMenu.unity");

        // ---- build settings: menu first, then the level ----
        var scenes = new[] { "Assets/Scenes/MainMenu.unity", "Assets/Scenes/Backrooms_TPose.unity", "Assets/Scenes/Backrooms_TPP.unity", "Assets/Scenes/YellowRooms.unity", "Assets/Scenes/TacticalDuel.unity" }
            .Where(p => AssetDatabase.LoadAssetAtPath<Object>(p) != null).ToList();
        EditorBuildSettings.scenes = scenes.Select(p => new EditorBuildSettingsScene(p, true)).ToArray();

        return "menu built | font=" + (font != null ? font.name : "MISSING") +
               " | buttons=" + new[] { campaign, multiplayer, settingsBtn }.Length +
               " | buildScenes=" + string.Join(",", scenes.Select(System.IO.Path.GetFileNameWithoutExtension));
    }

    // ---------------- UI helpers ----------------
    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    static TMP_Text MakeText(Transform parent, string name, string text, float size, Vector2 pos, TextAlignmentOptions align, Color color)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1200, size * 1.6f);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    static void MakeRowLabel(Transform parent, string name, string text, float y)
    {
        var t = MakeText(parent, name, text, 24, new Vector2(-260, y), TextAlignmentOptions.Right, new Color(0.75f, 0.77f, 0.73f));
        t.rectTransform.sizeDelta = new Vector2(420f, 40f);
    }

    static TMP_Text MakeValue(Transform parent, string name, string text, float y)
    {
        var t = MakeText(parent, name, text, 28, new Vector2(140, y), TextAlignmentOptions.Center, new Color(0.93f, 0.90f, 0.72f));
        t.rectTransform.sizeDelta = new Vector2(260f, 52f);
        t.fontStyle = FontStyles.Bold;
        return t;
    }

    static GameObject MakeButton(Transform parent, string name, string label, Vector2 pos, Vector2 size,
                                 UnityEngine.Events.UnityAction onClick, bool interactable)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = rt.gameObject.AddComponent<Image>();
        img.color = interactable ? new Color(0.11f, 0.12f, 0.13f, 1f) : new Color(0.07f, 0.075f, 0.08f, 1f);

        var btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.interactable = interactable;
        var cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = interactable ? new Color(1f, 0.92f, 0.55f) : new Color(0.5f, 0.5f, 0.5f);
        cb.pressedColor = new Color(0.8f, 0.7f, 0.35f);
        cb.selectedColor = cb.highlightedColor;
        cb.disabledColor = new Color(0.4f, 0.4f, 0.4f);
        btn.colors = cb;
        if (onClick != null) btn.onClick.AddListener(onClick);

        var t = MakeText(rt, "Label", label, interactable ? 26 : 24, Vector2.zero, TextAlignmentOptions.Center,
                         interactable ? new Color(0.9f, 0.9f, 0.86f) : new Color(0.45f, 0.46f, 0.44f));
        t.fontStyle = interactable ? FontStyles.Bold : FontStyles.Normal;

        return rt.gameObject;
    }

    static Slider MakeSlider(Transform parent, string name, Vector2 pos, Vector2 size, float min, float max, out TMP_Text valueLabel)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var bgRt = NewUI("Background", rt);
        Stretch(bgRt);
        var bg = bgRt.gameObject.AddComponent<Image>();
        bg.color = new Color(0.16f, 0.17f, 0.18f);

        var fillArea = NewUI("Fill Area", rt);
        Stretch(fillArea);
        fillArea.offsetMin = new Vector2(0f, 6f); fillArea.offsetMax = new Vector2(0f, -6f);
        var fill = NewUI("Fill", fillArea);
        Stretch(fill);
        var fillImg = fill.gameObject.AddComponent<Image>();
        fillImg.color = new Color(0.85f, 0.72f, 0.25f);

        var handleArea = NewUI("Handle Slide Area", rt);
        Stretch(handleArea);
        var handle = NewUI("Handle", handleArea);
        handle.sizeDelta = new Vector2(20f, 34f);
        var handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.color = new Color(0.92f, 0.9f, 0.82f);

        var slider = rt.gameObject.AddComponent<Slider>();
        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImg;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;

        valueLabel = MakeText(parent, name + "_Value", "", 22, pos + new Vector2(size.x / 2f + 70f, 0f),
                              TextAlignmentOptions.Left, new Color(0.8f, 0.82f, 0.78f));
        valueLabel.rectTransform.sizeDelta = new Vector2(120f, 40f);
        return slider;
    }

    static Toggle MakeToggle(Transform parent, string name, Vector2 pos)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(34, 34);

        var bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(0.16f, 0.17f, 0.18f);

        var check = NewUI("Checkmark", rt);
        Stretch(check);
        check.offsetMin = new Vector2(5, 5); check.offsetMax = new Vector2(-5, -5);
        var ci = check.gameObject.AddComponent<Image>();
        ci.color = new Color(0.85f, 0.72f, 0.25f);

        var toggle = rt.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = bg;
        toggle.graphic = ci;
        return toggle;
    }
}
