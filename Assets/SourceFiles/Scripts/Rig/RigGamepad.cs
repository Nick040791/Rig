using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// Handle shared gestures before the Rig, camera, and combat read their inputs.
[DefaultExecutionOrder(-100)]
public sealed class RigGamepad : MonoBehaviour
{
    static RigGamepad local;
    public static bool Paused => local && local.paused;
    public static bool Choosing => local && local.wheel;
    public static bool Captured => local && (local.paused || local.wheel || local.consumedFrame == Time.frameCount);
    public bool Sprint { get; private set; }
    public bool Blocking { get; private set; }
    public bool CoverPressed { get; private set; }
    public bool ReloadPressed { get; private set; }

    RigCombat hub;
    PlayerCombat weapon;
    CarGrabber grab;
    bool paused, wheel, restoreGun, showControls;
    int consumedFrame = -1, selected;
    float pressedAt = -1, previousScale;
    bool previousAudioPause;
    readonly List<int> choices = new();

    void Awake()
    {
        hub = GetComponent<RigCombat>();
        weapon = GetComponent<PlayerCombat>();
        grab = GetComponent<CarGrabber>();
    }

    void OnEnable() => local = this;

    void OnDisable()
    {
        if (paused) Pause(false);
        EndBlock();
        CancelWheel();
        Sprint = false;
        if (local == this) local = null;
    }

    void Update()
    {
        CoverPressed = ReloadPressed = false;
        var pad = Gamepad.current;
        if (paused)
        {
            if (pad?.startButton.wasPressedThisFrame == true || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
                Pause(false);
            else if (pad?.buttonEast.wasPressedThisFrame == true)
            {
                if (showControls) showControls = false;
                else Pause(false);
            }
            else if (pad?.buttonWest.wasPressedThisFrame == true) showControls = !showControls;
            return;
        }

        bool menuBlocked = GripTuner.Open || (MatchManager.I && MatchManager.I.MatchOver);
        if (!menuBlocked && pad?.startButton.wasPressedThisFrame == true)
        {
            Pause(true);
            return;
        }
        if (pad == null || menuBlocked || !weapon || (hub.Me && !hub.Me.Alive))
        {
            EndBlock();
            Sprint = false;
            CancelWheel();
            return;
        }

        if (!pad.leftShoulder.isPressed) EndBlock();
        if (grab && grab.CurrentPhase != CarGrabber.Phase.Idle)
        {
            if (pad.buttonWest.wasPressedThisFrame) grab.Action();
            return;
        }
        if (hub.Stripping)
        {
            if (pad.buttonWest.wasPressedThisFrame) hub.CancelStrip();
            return;
        }
        if (Blocking) return;
        if (!weapon.Melee.Active && HandleWheel(pad)) return;
        if (pad.leftStickButton.wasPressedThisFrame) Sprint = !Sprint;
        if (pad.buttonEast.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame) Sprint = false;
        if (weapon.Melee.Active) return;

        if (pad.leftShoulder.isPressed && (!hub.Motor || hub.Motor.Grounded))
        {
            Blocking = true;
            restoreGun = weapon.IsArmed;
            if (restoreGun) weapon.ToggleHolster("block");
        }
        else if (pad.buttonWest.wasPressedThisFrame)
        {
            // One action per press, including beside vehicles with removable weapons.
            if (hub.TryInteract()) return;
            if (grab && grab.Candidate) grab.Action();
            else if (hub.Motor && (hub.Motor.InCover || hub.Motor.CanEnterCover)) CoverPressed = true;
            else ReloadPressed = true;
        }
    }

    void EndBlock()
    {
        if (restoreGun && weapon && !weapon.IsArmed && (!hub.Me || hub.Me.Alive))
            weapon.ToggleHolster("lower block");
        Blocking = restoreGun = false;
    }

    void CancelWheel()
    {
        pressedAt = -1;
        wheel = false;
    }

    bool HandleWheel(Gamepad pad)
    {
        if (pad.buttonNorth.wasPressedThisFrame) pressedAt = Time.unscaledTime;
        if (pressedAt < 0) return false;
        if (!wheel && Time.unscaledTime - pressedAt >= .28f)
        {
            choices.Clear();
            for (int i = 0; i < PlayerCombat.Loadout.Length; i++)
                if (weapon.IsAvailable(i)) choices.Add(i);
            choices.Add(-1);
            selected = Mathf.Max(0, choices.IndexOf(weapon.IsArmed ? weapon.Index : -1));
            wheel = true;
        }
        if (wheel)
        {
            Vector2 stick = pad.rightStick.ReadValue();
            if (stick.sqrMagnitude > .25f)
            {
                float angle = Mathf.Atan2(stick.x, stick.y) / (2 * Mathf.PI);
                selected = (choices.Count + Mathf.RoundToInt(angle * choices.Count)) % choices.Count;
            }
            if (pad.dpad.right.wasPressedThisFrame) selected = (selected + 1) % choices.Count;
            if (pad.dpad.left.wasPressedThisFrame) selected = (selected + choices.Count - 1) % choices.Count;
        }
        if (pad.buttonNorth.isPressed) return true;
        consumedFrame = Time.frameCount;
        if (wheel) weapon.SelectSlot(choices[selected]);
        else if (!weapon.IsArmed) weapon.ToggleHolster("draw");
        else weapon.Cycle(1);
        CancelWheel();
        return true;
    }

    void Pause(bool value)
    {
        paused = value;
        consumedFrame = Time.frameCount;
        CancelWheel();
        showControls = false;
        if (paused)
        {
            previousScale = Time.timeScale;
            previousAudioPause = AudioListener.pause;
            Time.timeScale = 0;
            AudioListener.pause = true;
        }
        else
        {
            Time.timeScale = previousScale;
            AudioListener.pause = previousAudioPause;
        }
    }

    static readonly Color accent = new(.38f, .87f, 1f);
    static readonly Color panel = new(.035f, .07f, .09f, .96f);
    GUIStyle text, title;

    void OnGUI()
    {
        if ((!paused && !wheel) || Event.current.type != EventType.Repaint) return;
        text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 16, fontStyle = FontStyle.Bold };
        title ??= new GUIStyle(text) { fontSize = 26 };
        var old = GUI.matrix;
        int depth = GUI.depth;
        GUI.depth = -100;
        float scale = Mathf.Min(Screen.width / 680f, Screen.height / 550f, 1.35f);
        GUI.matrix = Matrix4x4.TRS(new Vector3(Screen.width, Screen.height) * .5f, Quaternion.identity, Vector3.one * scale);
        if (paused) DrawPause();
        else DrawWheel();
        GUI.matrix = old;
        GUI.depth = depth;
    }

    static void Fill(Rect rect, Color color)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = old;
    }

    void Line(string value, float y, bool heading = false)
    {
        var style = heading ? title : text;
        style.normal.textColor = heading ? accent : Color.white;
        GUI.Label(new Rect(-300, y - 18, 600, 36), value, style);
    }

    void DrawPause()
    {
        float h = showControls ? 220 : 92;
        Fill(new Rect(-Screen.width, -Screen.height, Screen.width * 2, Screen.height * 2), new Color(0, 0, 0, .66f));
        Fill(new Rect(-260, -h, 520, 2 * h), panel);
        Fill(new Rect(-260, -h, 520, 3), accent);
        Line(showControls ? "CONTROLS" : "PAUSED", -h + 42, true);
        if (showControls)
        {
            Line("L3   Sprint       B   Crouch       D-pad down   Tactical pace", -130);
            Line("A   Jump / Air dash         Double A   Dash / Dodge", -92);
            Line("LT   Aim / Lock         RT   Fire / Attack", -54);
            Line("R3   Melee         LB   Block         RB   Secondary", -16);
            Line("Y   Swap         Hold Y   Weapon wheel", 22);
            Line("X   Interact / Cover / Reload", 60);
            Line("Back   Change view         D-pad up   Light", 98);
            Line("B   Return                    Start   Resume", 166);
        }
        else
        {
            Line("START   Resume", 6);
            Line("X   Controls", 44);
        }
    }

    void DrawWheel()
    {
        Fill(new Rect(-126, -47, 252, 94), panel);
        Line("WEAPONS", -17, true);
        Line("Release Y to equip", 19);
        for (int i = 0; i < choices.Count; i++)
        {
            float a = i * 2 * Mathf.PI / choices.Count;
            var r = new Rect(221 * Mathf.Sin(a) - 66, -183 * Mathf.Cos(a) - 23, 132, 46);
            Fill(r, i == selected ? accent : panel);
            text.normal.textColor = i == selected ? panel : Color.white;
            string name = choices[i] < 0 ? "UNARMED" : PlayerCombat.Loadout[choices[i]].name.Replace('_', ' ');
            GUI.Label(r, name.ToUpperInvariant(), text);
        }
        Line("Right stick or D-pad to select", 243);
    }
}
