using UnityEngine;

/// Immediate-mode combat HUD: weapon mode, slot modules, shield state, strip progress, lock-on reticle and Power Wheel.
public sealed partial class RigCombat
{
    GUIStyle label, big, small;
    static Texture2D white;

    static readonly Color Cyan = new Color(0.35f, 0.88f, 1f, 1f);
    static readonly Color Amber = new Color(1f, 0.78f, 0.25f, 1f);
    static readonly Color Red = new Color(1f, 0.38f, 0.30f, 1f);

    void EnsureStyles()
    {
        if (label != null) return;
        white = Texture2D.whiteTexture;
        label = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, normal = { textColor = Color.white } };
        big = new GUIStyle(label) { fontSize = 20, fontStyle = FontStyle.Bold };
        small = new GUIStyle(label) { fontSize = 12, normal = { textColor = new Color(0.78f, 0.82f, 0.78f) } };
    }

    static void Box(Rect r, Color c)
    {
        var old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, white);
        GUI.color = old;
    }

    static string ModeName(WeaponModeState m)
    {
        switch (m)
        {
            case WeaponModeState.DualRigMelee: return "DUAL RIG MELEE";
            case WeaponModeState.InfantryFirearm: return "INFANTRY FIREARM";
            default: return "HEAVY TURRET";
        }
    }

    void OnGUI()
    {
        if (!showHud || Combat == null || (Me != null && !Me.Alive)) return;
        if (Event.current.type != EventType.Repaint && Event.current.type != EventType.Layout) return;
        EnsureStyles();
        var mode = Combat.Mode;
        Color modeColor = mode == WeaponModeState.DualRigMelee ? Cyan : (mode == WeaponModeState.InfantryFirearm ? Amber : Red);

        // Bottom-left status panel.
        const float w = 330f;
        float h = 112f;
        var panel = new Rect(18f, Screen.height - h - 18f, w, h);
        Box(panel, new Color(0f, 0f, 0f, 0.46f));
        Box(new Rect(panel.x, panel.y, 4f, panel.height), modeColor);
        float y = panel.y + 6f;
        var prevColor = GUI.contentColor;
        GUI.contentColor = modeColor;
        GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 26f), ModeName(mode), big);
        GUI.contentColor = Color.white;
        y += 27f;
        if (mode == WeaponModeState.DualRigMelee)
        {
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), "X  " + SlotModule(RigSlot.X).name, label); y += 20f;
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), "Y  " + SlotModule(RigSlot.Y).name, label); y += 20f;
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), ShieldLine(), label);
        }
        else
        {
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), "X  FIRE   " + Combat.HeldName + "  " + Combat.Ammo + " + " + Combat.Reserve, label); y += 20f;
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), "LT  LOCK-ON  " + (LockOn.HasTarget ? "<color=#FF6655>" + LockOn.Target.displayName + "</color>" : "no target"), label); y += 20f;
            GUI.Label(new Rect(panel.x + 12f, y, w - 16f, 20f), "B / D-Pad Down  drop", small);
        }
        GUI.contentColor = prevColor;
        int on = CountBits((int)Upgrades.UnlockMask);
        GUI.Label(new Rect(panel.x + 12f, panel.yMax - 20f, w - 16f, 18f), "MSP RIG UPGRADES " + on + " / 10   [F10] toggle all", small);

        // Slot charge bars.
        for (int i = 0; i < 2; i++)
        {
            if (!SlotCharging((RigSlot)i)) continue;
            var bar = new Rect(Screen.width * 0.5f - 90f, Screen.height * 0.62f + i * 14f, 180f, 8f);
            Box(bar, new Color(0f, 0f, 0f, 0.55f));
            Box(new Rect(bar.x, bar.y, bar.width * SlotCharge01((RigSlot)i), bar.height), i == 0 ? Cyan : Amber);
        }

        // Interaction prompt and strip progress.
        if (Stripping && StripTarget != null)
        {
            var bar = new Rect(Screen.width * 0.5f - 130f, Screen.height * 0.68f, 260f, 12f);
            Box(bar, new Color(0f, 0f, 0f, 0.6f));
            Box(new Rect(bar.x, bar.y, bar.width * StripProgress01, bar.height), Red);
            GUI.Label(new Rect(bar.x, bar.y - 24f, bar.width, 22f), "STRIPPING " + StripTarget.displayName.ToUpper() + "  " +
                (StripDuration - StripElapsed).ToString("0.0") + " s   [B] cancel", label);
        }
        else if (NearbyInteractable != null)
        {
            string verb = NearbyInteractable.kind == RigStripTarget.TargetKind.Pickup ? "PICK UP " : "STRIP ";
            string extra = NearbyInteractable.kind == RigStripTarget.TargetKind.Turret
                ? "  (" + NearbyInteractable.StripSeconds(Upgrades.HijackStripSpeedMultiplier).ToString("0.0") + " s)" : "";
            GUI.Label(new Rect(Screen.width * 0.5f - 160f, Screen.height * 0.66f, 340f, 24f), "[B] " + verb + NearbyInteractable.displayName.ToUpper() + extra, label);
        }

        // Shield flash text.
        if (Time.time - LastShieldEventTime < 0.6f)
        {
            GUI.contentColor = LastShieldEvent == "PARRY" ? Amber : Cyan;
            GUI.Label(new Rect(Screen.width * 0.5f - 60f, Screen.height * 0.45f, 160f, 30f), LastShieldEvent, big);
            GUI.contentColor = prevColor;
        }

        DrawLockOn();
        if (WheelOpen) DrawWheel();
    }

    string ShieldLine()
    {
        if (Shield.Active)
        {
            bool parry = Shield.InParryWindow;
            return "SHIELD  <color=" + (parry ? "#FFC840" : "#59E0FF") + ">RAISED" + (parry ? "  PARRY WINDOW" : "") + "</color>";
        }
        return "SHIELD  ready  (RB / G)";
    }

    static int CountBits(int v) { int n = 0; while (v != 0) { n += v & 1; v >>= 1; } return n; }

    void DrawLockOn()
    {
        var cam = Camera.main;
        if (cam == null || !LockOn.HasTarget) return;
        Vector3 sp = cam.WorldToScreenPoint(LockOn.TargetAimPoint);
        if (sp.z <= 0f) return;
        float yy = Screen.height - sp.y;
        var r = new Rect(sp.x - 22f, yy - 22f, 44f, 44f);
        Color c = new Color(1f, 0.30f, 0.25f, 0.95f);
        Box(new Rect(r.x, r.y, 12f, 2f), c); Box(new Rect(r.x, r.y, 2f, 12f), c);
        Box(new Rect(r.xMax - 12f, r.y, 12f, 2f), c); Box(new Rect(r.xMax - 2f, r.y, 2f, 12f), c);
        Box(new Rect(r.x, r.yMax - 2f, 12f, 2f), c); Box(new Rect(r.x, r.yMax - 12f, 2f, 12f), c);
        Box(new Rect(r.xMax - 12f, r.yMax - 2f, 12f, 2f), c); Box(new Rect(r.xMax - 2f, r.yMax - 12f, 2f, 12f), c);
        // Lead marker: where the smart-link predicts the target will be when the round arrives.
        if (Combat.Current.kind != PlayerWeaponKind.Hitscan && LockOn.TargetVelocity.sqrMagnitude > 0.04f)
        {
            Vector3 lead = LockOn.TargetAimPoint + LockOn.TargetVelocity * Mathf.Max(0.05f, LockOn.LastSolution.flightTime > 0f
                ? LockOn.LastSolution.flightTime
                : Vector3.Distance(cam.transform.position, LockOn.TargetAimPoint) / Mathf.Max(1f, Combat.Current.projectileSpeed));
            Vector3 lp = cam.WorldToScreenPoint(lead);
            if (lp.z > 0f)
                Box(new Rect(lp.x - 5f, Screen.height - lp.y - 5f, 10f, 10f), new Color(1f, 0.86f, 0.25f, 0.95f));
        }
        GUI.Label(new Rect(r.x - 20f, r.yMax + 2f, 140f, 20f), LockOn.Target.displayName + "  " + Vector3.Distance(transform.position, LockOn.Target.transform.position).ToString("0") + " m", small);
    }

    void DrawWheel()
    {
        Vector2 centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        var mods = RigMeleeModule.All;
        Box(new Rect(centre.x - 250f, centre.y - 150f, 500f, 300f), new Color(0f, 0f, 0f, 0.55f));
        GUI.Label(new Rect(centre.x - 240f, centre.y - 144f, 480f, 26f), "POWER WHEEL   hover: arrows / D-Pad   assign: LMB·X = slot X, RMB·Y = slot Y", small);
        for (int i = 0; i < mods.Length; i++)
        {
            float ang = (-90f + i * (360f / mods.Length)) * Mathf.Deg2Rad;
            Vector2 p = centre + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 92f;
            var r = new Rect(p.x - 78f, p.y - 24f, 156f, 48f);
            bool hover = i == WheelHover;
            Box(r, hover ? new Color(0.25f, 0.65f, 0.85f, 0.85f) : new Color(0.12f, 0.16f, 0.2f, 0.85f));
            string tag = (slotModule[0] == i ? "[X] " : "") + (slotModule[1] == i ? "[Y] " : "");
            GUI.Label(new Rect(r.x + 6f, r.y + 2f, r.width - 8f, 22f), tag + mods[i].name, label);
            GUI.Label(new Rect(r.x + 6f, r.y + 24f, r.width - 8f, 20f), mods[i].blurb, small);
        }
    }
}
