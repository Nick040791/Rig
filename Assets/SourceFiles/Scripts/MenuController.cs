using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Main menu + local session creator. All navigation works with keyboard and gamepad:
/// arrows / d-pad / stick move the selection, Enter / A submits, Esc / B backs out.
public class MenuController : MonoBehaviour
{
    [Header("Panels")]
    public GameObject mainPanel;
    public GameObject multiplayerPanel;
    public GameObject sessionPanel;
    public GameObject settingsPanel;

    [Header("Settings controls")]
    public Slider volumeSlider;
    public Slider sensitivitySlider;
    public Toggle fullscreenToggle;
    public TMP_Text volumeValue;
    public TMP_Text sensitivityValue;
    public TMP_Text qualityValue;

    [Header("Session creator")]
    public Button startSessionButton;
    public TMP_Text gameModeValue;
    public TMP_Text mapValue;
    public TMP_Text botsValue;
    public TMP_Text difficultyValue;

    [Header("Buttons")]
    public Button btnMultiplayer;
    public Button btnSettings;
    public Button btnLocal;
    public Button btnStartSession;
    public Button btnMpBack;
    public Button btnSeBack;
    public Button btnStBack;
    public Button btnQuality;
    public Button btnModePrev, btnModeNext;
    public Button btnMapPrev, btnMapNext;
    public Button btnBotsPrev, btnBotsNext;
    public Button btnDiffPrev, btnDiffNext;

    [Header("Focus targets")]
    public GameObject mainFirst;
    public GameObject multiplayerFirst;
    public GameObject sessionFirst;
    public GameObject settingsFirst;

    const string KVolume = "set.volume";
    const string KSens = "set.sensitivity";
    const string KFull = "set.fullscreen";
    const string KQuality = "set.quality";

    // map table — label shown in the menu, scene that gets loaded
    static readonly (string label, string scene)[] Maps =
    {
        ("BACKROOMS", "Backrooms_TPose"),
        ("BACKROOMS TPP", "Backrooms_TPP"),
        ("YELLOW ROOMS", "YellowRooms"),
    };
    int mapIndex;

    void Awake()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 1f;

        ApplyAudio(PlayerPrefs.GetFloat(KVolume, 0.8f));
        ApplySensitivity(PlayerPrefs.GetFloat(KSens, 2.4f));
        ApplyFullscreen(PlayerPrefs.GetInt(KFull, Screen.fullScreen ? 1 : 0) == 1);
        ApplyQuality(PlayerPrefs.GetInt(KQuality, QualitySettings.GetQualityLevel()));

        if (volumeSlider != null)
        {
            volumeSlider.SetValueWithoutNotify(PlayerPrefs.GetFloat(KVolume, 0.8f));
            volumeSlider.onValueChanged.AddListener(v => { ApplyAudio(v); PlayerPrefs.Save(); });
        }
        if (sensitivitySlider != null)
        {
            sensitivitySlider.SetValueWithoutNotify(PlayerPrefs.GetFloat(KSens, 2.4f));
            sensitivitySlider.onValueChanged.AddListener(v => { ApplySensitivity(v); PlayerPrefs.Save(); });
        }
        if (fullscreenToggle != null)
        {
            fullscreenToggle.SetIsOnWithoutNotify(Screen.fullScreen);
            fullscreenToggle.onValueChanged.AddListener(v => { ApplyFullscreen(v); PlayerPrefs.Save(); });
        }

        Wire();
        ShowMain();
    }

    // ---------- settings ----------
    void ApplyAudio(float v)
    {
        AudioListener.volume = v;
        PlayerPrefs.SetFloat(KVolume, v);
        if (volumeValue != null) volumeValue.text = Mathf.RoundToInt(v * 100f) + "%";
    }
    void ApplySensitivity(float v)
    {
        PlayerPrefs.SetFloat(KSens, v);
        if (sensitivityValue != null) sensitivityValue.text = v.ToString("0.0");
    }
    void ApplyFullscreen(bool on)
    {
        if (Screen.fullScreen != on) Screen.fullScreen = on;
        PlayerPrefs.SetInt(KFull, on ? 1 : 0);
    }
    void ApplyQuality(int level)
    {
        level = Mathf.Clamp(level, 0, QualitySettings.names.Length - 1);
        QualitySettings.SetQualityLevel(level, true);
        PlayerPrefs.SetInt(KQuality, level);
        if (qualityValue != null) qualityValue.text = QualitySettings.names[level];
    }
    public void CycleQuality()
    {
        ApplyQuality((QualitySettings.GetQualityLevel() + 1) % Mathf.Max(1, QualitySettings.names.Length));
        PlayerPrefs.Save();
    }

    // Listeners are attached here, not in the scene builder: UnityEvent listeners added at
    // build time are not serialised, so a saved scene would come back with dead buttons.
    void Wire()
    {
        if (btnMultiplayer) btnMultiplayer.onClick.AddListener(ShowMultiplayer);
        if (btnSettings) btnSettings.onClick.AddListener(ShowSettings);
        if (btnLocal) btnLocal.onClick.AddListener(ShowSessionCreator);
        if (btnStartSession) btnStartSession.onClick.AddListener(StartSession);
        if (btnMpBack) btnMpBack.onClick.AddListener(ShowMain);
        if (btnSeBack) btnSeBack.onClick.AddListener(ShowMultiplayer);
        if (btnStBack) btnStBack.onClick.AddListener(ShowMain);
        if (btnQuality) btnQuality.onClick.AddListener(CycleQuality);
        if (btnModePrev) btnModePrev.onClick.AddListener(() => CycleGameMode(-1));
        if (btnModeNext) btnModeNext.onClick.AddListener(() => CycleGameMode(1));
        if (btnMapPrev) btnMapPrev.onClick.AddListener(() => CycleMap(-1));
        if (btnMapNext) btnMapNext.onClick.AddListener(() => CycleMap(1));
        if (btnBotsPrev) btnBotsPrev.onClick.AddListener(() => CycleBots(-1));
        if (btnBotsNext) btnBotsNext.onClick.AddListener(() => CycleBots(1));
        if (btnDiffPrev) btnDiffPrev.onClick.AddListener(() => CycleDifficulty(-1));
        if (btnDiffNext) btnDiffNext.onClick.AddListener(() => CycleDifficulty(1));
    }

    // ---------- panels ----------
    static void Focus(GameObject go)
    {
        if (EventSystem.current == null) return;
        EventSystem.current.SetSelectedGameObject(null);
        if (go != null) EventSystem.current.SetSelectedGameObject(go);
    }

    public void ShowMain()
    {
        SetPanels(mainPanel);
        Focus(mainFirst);
    }
    public void ShowMultiplayer()
    {
        SetPanels(multiplayerPanel);
        Focus(multiplayerFirst);
    }
    public void ShowSettings()
    {
        SetPanels(settingsPanel);
        Focus(settingsFirst);
    }
    public void ShowSessionCreator()
    {
        SessionConfig.BotCount = Mathf.Clamp(SessionConfig.BotCount, 0, 8);
        SessionConfig.Mode = GameMode.FreeForAll;
        SessionConfig.Difficulty = BotDifficulty.Normal;
        mapIndex = 0;
        RefreshSessionLabels();
        SetPanels(sessionPanel);
        Focus(startSessionButton != null ? startSessionButton.gameObject : sessionFirst);
    }

    void SetPanels(GameObject active)
    {
        if (mainPanel) mainPanel.SetActive(active == mainPanel);
        if (multiplayerPanel) multiplayerPanel.SetActive(active == multiplayerPanel);
        if (sessionPanel) sessionPanel.SetActive(active == sessionPanel);
        if (settingsPanel) settingsPanel.SetActive(active == settingsPanel);
    }

    // ---------- session creator ----------
    void RefreshSessionLabels()
    {
        if (gameModeValue) gameModeValue.text = SessionConfig.ModeLabel;
        if (mapValue) mapValue.text = Maps[mapIndex].label;
        if (botsValue) botsValue.text = SessionConfig.BotCount.ToString();
        if (difficultyValue) difficultyValue.text = SessionConfig.DifficultyLabel;
    }

    public void CycleGameMode(int dir)
    {
        int n = System.Enum.GetValues(typeof(GameMode)).Length;
        SessionConfig.Mode = (GameMode)(((int)SessionConfig.Mode + dir + n) % n);
        RefreshSessionLabels();
    }
    public void CycleMap(int dir)
    {
        mapIndex = (mapIndex + dir + Maps.Length) % Maps.Length;
        RefreshSessionLabels();
    }
    public void CycleBots(int dir)
    {
        SessionConfig.BotCount = Mathf.Clamp(SessionConfig.BotCount + dir, 0, 8);
        RefreshSessionLabels();
    }
    public void CycleDifficulty(int dir)
    {
        int n = System.Enum.GetValues(typeof(BotDifficulty)).Length;
        SessionConfig.Difficulty = (BotDifficulty)(((int)SessionConfig.Difficulty + dir + n) % n);
        RefreshSessionLabels();
    }

    public void StartSession()
    {
        SessionConfig.MapScene = Maps[mapIndex].scene;
        SessionConfig.MapLabel = Maps[mapIndex].label;
        SessionConfig.Active = true;
        SceneManager.LoadScene(SessionConfig.MapScene);
    }

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ---------- confirm / cancel ----------
    // The default UI Submit action is bound to */{Submit}, which only pad/mouse controls carry,
    // so Enter and Space are wired up here to keep the menu fully keyboard driven.
    static void SubmitSelected()
    {
        var es = EventSystem.current;
        if (es == null) return;
        var go = es.currentSelectedGameObject;
        if (go == null) return;
        ExecuteEvents.Execute(go, new PointerEventData(es), ExecuteEvents.submitHandler);
    }

    void Update()
    {
        bool cancel = false;
        bool confirm = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if (kb != null)
        {
            if (kb.escapeKey.wasPressedThisFrame) cancel = true;
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                confirm = true;
        }
        if (pad != null && pad.buttonEast.wasPressedThisFrame) cancel = true;
#else
        if (Input.GetKeyDown(KeyCode.Escape)) cancel = true;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)) confirm = true;
#endif
        if (confirm) SubmitSelected();
        if (!cancel) return;

        if (sessionPanel != null && sessionPanel.activeSelf) ShowMultiplayer();
        else if (settingsPanel != null && settingsPanel.activeSelf) ShowMain();
        else if (multiplayerPanel != null && multiplayerPanel.activeSelf) ShowMain();
    }
}
