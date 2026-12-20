using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// In-match HUD: crosshair, health, ammo, live scoreboard, kill feed, respawn and end-of-match screens.
public class MatchHud : MonoBehaviour
{
    MatchManager match;
    Combatant standalonePlayer;
    TMP_Text healthText, ammoText, scoreText, feedText, statusText, endTitle, endBody;
    Image healthFill, shieldFill, shieldBg;
    RigBodyShield playerShield;
    CanvasGroup endOverlay, statusGroup, crosshairGroup, hitMarkerGroup;
    RectTransform[] crosshairTicks;
    Image feedBackdrop;
    Image[] hitMarkerTicks;
    float nextRefresh;

    static readonly Color Ink = new Color(0.93f, 0.93f, 0.88f);
    static readonly Color Dim = new Color(0.62f, 0.64f, 0.60f);
    static readonly Color Amber = new Color(0.93f, 0.79f, 0.33f);

    public void BuildStandalone(Combatant playerCombatant)
    {
        standalonePlayer = playerCombatant;
        Build(null);
        if (scoreText != null && scoreText.transform.parent != null)
        {
            var sbd = scoreText.transform.parent.Find("ScoreBackdrop");
            if (sbd != null) sbd.gameObject.SetActive(false);
            scoreText.gameObject.SetActive(false);
        }
        if (feedBackdrop != null) feedBackdrop.enabled = false;
    }

    public void Build(MatchManager m)
    {
        match = m;

        var canvasGo = new GameObject("MatchHUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        // ---- crosshair + hitmarker ----
        var chRoot = new GameObject("Crosshair", typeof(RectTransform), typeof(CanvasGroup));
        chRoot.transform.SetParent(canvasGo.transform, false);
        var chRt = (RectTransform)chRoot.transform;
        chRt.anchorMin = chRt.anchorMax = new Vector2(0.5f, 0.5f);
        chRt.sizeDelta = Vector2.zero;
        crosshairGroup = chRoot.GetComponent<CanvasGroup>();

        var dotOutline = Img(chRoot.transform, "DotOutline", new Vector2(7, 7), Vector2.zero);
        dotOutline.color = new Color(0f, 0f, 0f, 0.55f);
        var dot = Img(chRoot.transform, "Dot", new Vector2(4, 4), Vector2.zero);
        dot.color = new Color(1f, 1f, 1f, 0.95f);
        crosshairTicks = new RectTransform[0];

        var hmRoot = new GameObject("HitMarker", typeof(RectTransform), typeof(CanvasGroup));
        hmRoot.transform.SetParent(canvasGo.transform, false);
        var hmRt = (RectTransform)hmRoot.transform;
        hmRt.anchorMin = hmRt.anchorMax = new Vector2(0.5f, 0.5f);
        hmRt.sizeDelta = Vector2.zero;
        hitMarkerGroup = hmRoot.GetComponent<CanvasGroup>();
        hitMarkerGroup.alpha = 0f;
        hitMarkerTicks = new Image[4];
        for (int i = 0; i < 4; i++)
        {
            var hTick = Img(hmRoot.transform, "HM" + i, new Vector2(2, 11), Vector2.zero);
            hTick.color = Amber;
            hitMarkerTicks[i] = hTick;
            float ang = 45f + i * 90f;
            float rad = ang * Mathf.Deg2Rad;
            hTick.rectTransform.anchoredPosition = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * 12f;
            hTick.rectTransform.localRotation = Quaternion.Euler(0f, 0f, ang - 90f);
        }

        // ---- health, bottom left ----
        var hBarBg = Img(canvasGo.transform, "HealthBarBg", new Vector2(320, 14), Vector2.zero);
        hBarBg.color = new Color(0.15f, 0.16f, 0.17f, 0.9f);
        hBarBg.rectTransform.anchorMin = hBarBg.rectTransform.anchorMax = new Vector2(0f, 0f);
        hBarBg.rectTransform.pivot = new Vector2(0f, 0f);
        hBarBg.rectTransform.anchoredPosition = new Vector2(48, 48);

        var fill = Img(hBarBg.rectTransform, "HealthFill", Vector2.zero, Vector2.zero);
        var frt = fill.rectTransform;
        frt.anchorMin = new Vector2(0f, 0f); frt.anchorMax = new Vector2(1f, 1f);
        frt.offsetMin = new Vector2(2, 2); frt.offsetMax = new Vector2(-2, -2);
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Horizontal;
        fill.color = new Color(0.75f, 0.24f, 0.20f);
        healthFill = fill;

        // Body shield bar, tucked under the health bar.
        shieldBg = Img(canvasGo.transform, "ShieldBarBg", new Vector2(320, 9), Vector2.zero);
        shieldBg.color = new Color(0.10f, 0.14f, 0.17f, 0.85f);
        shieldBg.rectTransform.anchorMin = shieldBg.rectTransform.anchorMax = new Vector2(0f, 0f);
        shieldBg.rectTransform.pivot = new Vector2(0f, 0f);
        shieldBg.rectTransform.anchoredPosition = new Vector2(48, 34);
        var sfill = Img(shieldBg.rectTransform, "ShieldFill", Vector2.zero, Vector2.zero);
        var srt = sfill.rectTransform;
        srt.anchorMin = Vector2.zero; srt.anchorMax = Vector2.one;
        srt.offsetMin = new Vector2(2, 2); srt.offsetMax = new Vector2(-2, -2);
        sfill.type = Image.Type.Filled;
        sfill.fillMethod = Image.FillMethod.Horizontal;
        sfill.color = new Color(0.30f, 0.86f, 1f);
        shieldFill = sfill;

        healthText = Txt(canvasGo.transform, "Health", "100", 44, TextAlignmentOptions.Left, Ink);
        Anchor(healthText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(48, 72), new Vector2(200, 60));

        // ---- ammo, bottom right ----
        ammoText = Txt(canvasGo.transform, "Ammo", "30 / 30", 44, TextAlignmentOptions.Right, Ink);
        Anchor(ammoText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-48, 48), new Vector2(880, 84));

        bool duel = match && match.arenaRival;
        var scoreBackdrop = Panel(canvasGo.transform, "ScoreBackdrop", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-30f, -26f), duel ? new Vector2(300, 108) : new Vector2(400f, 260f), 0.42f);
        scoreBackdrop.rectTransform.pivot = new Vector2(1f, 1f);
        feedBackdrop = Panel(canvasGo.transform, "FeedBackdrop", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(30f, -26f), new Vector2(470f, 150f), 0.34f);
        feedBackdrop.rectTransform.pivot = new Vector2(0f, 1f);

        // ---- scoreboard, top right ----
        scoreText = Txt(canvasGo.transform, "Scores", "", 26, TextAlignmentOptions.TopRight, Ink);
        Anchor(scoreText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-48, -40), new Vector2(420, 300));

        // ---- kill feed, top left ----
        feedText = Txt(canvasGo.transform, "Feed", "", 22, TextAlignmentOptions.TopLeft, Dim);
        Anchor(feedText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(48, -40), new Vector2(620, 180));

        // ---- respawn notice ----
        statusText = Txt(canvasGo.transform, "Status", "", 40, TextAlignmentOptions.Center, Amber);
        Anchor(statusText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(700, 60));

        // ---- end of match ----
        var endGo = new GameObject("EndOverlay", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        endGo.transform.SetParent(canvasGo.transform, false);
        var ert = (RectTransform)endGo.transform;
        ert.anchorMin = Vector2.zero; ert.anchorMax = Vector2.one;
        ert.offsetMin = Vector2.zero; ert.offsetMax = Vector2.zero;
        endGo.GetComponent<Image>().color = new Color(0.02f, 0.025f, 0.03f, 0.94f);
        endOverlay = endGo.GetComponent<CanvasGroup>();

        endTitle = Txt(endGo.transform, "EndTitle", "MATCH OVER", 84, TextAlignmentOptions.Center, Ink);
        Anchor(endTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 300), new Vector2(1200, 100));

        endBody = Txt(endGo.transform, "EndBody", "", 30, TextAlignmentOptions.Center, Dim);
        Anchor(endBody.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -60), new Vector2(1000, 500));

        var btnGo = new GameObject("BackToMenu", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(endGo.transform, false);
        var brt = (RectTransform)btnGo.transform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(340, 66);
        brt.anchoredPosition = new Vector2(0, -360);
        var bimg = btnGo.GetComponent<Image>();
        bimg.color = new Color(0.12f, 0.13f, 0.14f);
        var btn = btnGo.GetComponent<Button>();
        btn.targetGraphic = bimg;
        if (match != null) btn.onClick.AddListener(match.LeaveToMenu);
        var blabel = Txt(btnGo.transform, "Label", "MAIN MENU", 26, TextAlignmentOptions.Center, Ink);
        Anchor(blabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        blabel.fontStyle = FontStyles.Bold;

        endOverlay.alpha = 0f;
        endOverlay.blocksRaycasts = false;
        endOverlay.interactable = false;

        Refresh();
    }

    // ---------- helpers ----------
    static Image Img(Transform parent, string name, Vector2 size, Vector2 pos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = pos;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    static TMP_Text Txt(Transform parent, string name, string text, float size, TextAlignmentOptions align, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        t.outlineWidth = 0.18f;                       // readable over bright backrooms wallpaper
        t.outlineColor = new Color32(0, 0, 0, 190);
        return t;
    }

    static Image Panel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pos, Vector2 size, float alpha)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(anchorMin.x, anchorMin.y);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.color = new Color(0.03f, 0.035f, 0.04f, alpha);
        img.raycastTarget = false;
        return img;
    }

    static void Anchor(RectTransform rt, Vector2 min, Vector2 max, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = min; rt.anchorMax = max;
        rt.pivot = new Vector2(min.x, min.y);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    void UpdateShieldBar(RigBodyShield s)
    {
        if (shieldBg == null) return;
        bool has = s != null;
        if (shieldBg.enabled != has) { shieldBg.enabled = has; shieldFill.enabled = has; }
        if (!has) return;
        shieldFill.fillAmount = s.Normalized;
        Color cyan = new Color(0.30f, 0.86f, 1f), amber = new Color(1f, 0.55f, 0.18f);
        Color c = s.IsLow ? Color.Lerp(amber, cyan, 0.5f + 0.5f * Mathf.Sin(Time.time * 14f)) * 1f : cyan;
        if (s.State == RigBodyShield.ShieldState.Recharging) c = Color.Lerp(cyan, Color.white, 0.25f + 0.2f * Mathf.Sin(Time.time * 18f));
        if (s.Broken) c = amber;
        c.a = 1f;
        shieldFill.color = c;
        // A just-broken shield flashes the empty trough.
        float since = Time.time - s.LastBreakTime;
        shieldBg.color = since < 0.5f ? Color.Lerp(new Color(1f, 0.4f, 0.2f, 0.95f), new Color(0.10f, 0.14f, 0.17f, 0.85f), since / 0.5f)
                                      : new Color(0.10f, 0.14f, 0.17f, 0.85f);
    }

    // ---------- per frame ----------
    void Update()
    {
        if (match == null && standalonePlayer == null) return;

        var p = match != null ? match.PlayerCombatant : standalonePlayer;
        if (p != null)
        {
            healthText.text = Mathf.CeilToInt(p.health).ToString();
            healthFill.fillAmount = Mathf.Clamp01(p.health / p.maxHealth);
            healthFill.color = p.health > 40f ? new Color(0.75f, 0.24f, 0.20f) : new Color(0.9f, 0.15f, 0.1f);
            if (playerShield == null || playerShield.gameObject != p.gameObject) playerShield = p.GetComponent<RigBodyShield>();
            UpdateShieldBar(playerShield);

            var w = p.GetComponent<PlayerCombat>();
            var motor = p.GetComponent<PlayerMotor>();
            if (w != null)
            {
                string lightTag = w.FlashlightOn ? "<color=#EDC954>LIGHT ON</color>" : "LIGHT";
                string stanceTag = "STAND";
                if (motor != null)
                {
                    if (motor.InCover)
                    {
                        string covKind = motor.CurrentCoverHeight == CoverHeight.Low ? "LOW COVER" : "HIGH COVER";
                        string edgeHint = motor.CoverPeeking ? " · PEEKING" :
                            ((motor.AtLeftCoverEdge || motor.AtRightCoverEdge) ? " · [RMB] CORNER PEEK" :
                             (motor.CurrentCoverHeight == CoverHeight.Low ? " · [RMB] POP-UP" : ""));
                        stanceTag = "<color=#7AD19A>" + covKind + edgeHint + "</color>";
                    }
                    else if (motor.CanEnterCover)
                    {
                        stanceTag = "<color=#EDC954>[X] TAKE " + (motor.CandidateCoverHeight == CoverHeight.Low ? "LOW " : "") + "COVER</color>";
                    }
                    else if (motor.IsCrouching)
                    {
                        stanceTag = "<color=#8CC6EC>CROUCH</color>";
                    }
                }
                string weapon = w.BladeDrawn ? "VIBRATION BLADE" : w.IsArmed ? (w.Reloading ? "RELOADING" : w.Ammo.ToString()) + " / " + w.Magazine + "  +" + w.Reserve : "UNARMED";
                string hint = w.BladeDrawn ? "[LMB] CUT · HOLD HEAVY · [RMB] LOCK · [B] STOW" : w.IsArmed ? w.HeldName + " · [G] RUSH · [B] PICK UP / STOW · [F] " + lightTag : "[B] DRAW " + w.Current.name + " · [LMB] SLOT X · [RMB] SLOT Y · [G] SHIELD · [TAB] WHEEL";
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Gamepad.current != null)
                {
                    hint = w.IsArmed ? w.HeldName + " · [Y] SWAP · HOLD [Y] WHEEL" : "[RT] ATTACK · [R3] MELEE · [Y] DRAW";
                    ammoText.text = weapon + "\n<size=17><color=#9aa093>" + hint + " · [X] ACTION · [B] CROUCH · [L3] SPRINT</color></size>";
                }
                else
#endif
                ammoText.text = weapon + "\n<size=17><color=#9aa093>" + hint + " · " + stanceTag
                                + " · [C] CROUCH · [X] COVER · [Q/E] LEAN</color></size>";
            }

            if (crosshairGroup != null)
            {
                var cam = Camera.main != null ? Camera.main.GetComponent<OverShoulderCamera>() : null;
                var anim = p.GetComponentInChildren<TacticalCharacterAnimation>();
                float ads = anim != null ? anim.AimBlend : 0f;
                float ads1P = (cam != null && cam.firstPerson) ? ads : 0f;
                crosshairGroup.alpha = !p.Alive || (w != null && !w.IsArmed) ? 0f : Mathf.Clamp01(1f - ads1P * 1.15f);

                if (crosshairTicks != null && crosshairTicks.Length == 4)
                {
                    float spd = motor != null ? motor.PlanarSpeed : 0f;
                    float rec = anim != null ? anim.Recoil : 0f;
                    float gap = Mathf.Lerp(16f, 9f, ads) + spd * 2.2f + rec * 10f;
                    crosshairTicks[0].anchoredPosition = new Vector2(0f, gap);
                    crosshairTicks[1].anchoredPosition = new Vector2(0f, -gap);
                    crosshairTicks[2].anchoredPosition = new Vector2(-gap, 0f);
                    crosshairTicks[3].anchoredPosition = new Vector2(gap, 0f);
                }
            }

            if (hitMarkerGroup != null && w != null)
            {
                float hmAge = Time.time - w.LastHitMarkerTime;
                float hmDuration = w.LastHitWasKill ? 0.28f : 0.16f;
                hitMarkerGroup.alpha = hmAge < hmDuration ? Mathf.Clamp01(1f - hmAge / hmDuration) : 0f;
                float hmScale = w.LastHitWasKill ? 1.45f : (w.LastHitWasHeadshot ? 1.20f : 1f);
                hitMarkerGroup.transform.localScale = Vector3.one * hmScale;
                if (hitMarkerTicks != null)
                {
                    Color hmColor = w.LastHitWasKill ? new Color(1f, 0.28f, 0.18f) : (w.LastHitWasHeadshot ? new Color(1f, 0.88f, 0.45f) : Amber);
                    foreach (var hm in hitMarkerTicks) if (hm != null) hm.color = hmColor;
                }
            }

            bool dead = !p.Alive;
            statusText.text = (dead && match != null) ? "RESPAWNING  ·  " + Mathf.CeilToInt(match.respawnDelay) + "s" : "";
        }

        if (match != null && Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + 0.2f;
            Refresh();
        }
    }

    void Refresh()
    {
        if (match == null) return;
        var sb = new System.Text.StringBuilder();
        if (match.arenaRival)
        {
            var rival = match.Combatants[1];
            sb.AppendLine($"<color=#EDC954>YOU   {match.PlayerCombatant.kills}</color>    /    {rival.kills}   {rival.displayName}");
            sb.Append($"<size=20><color=#9aa093>{(rival.Alive ? Mathf.CeilToInt(rival.health) + " HP" : "RESPAWNING")}</color></size>");
        }
        else
        {
            sb.AppendLine("<size=20><color=#9aa093>FREE FOR ALL   ·   FIRST TO " + match.scoreLimit + "</color></size>");
            foreach (var c in match.Standings())
            {
                if (c == null) continue;
                string who = c.isPlayer ? "<color=#EDC954>" + c.displayName + "</color>" : c.displayName;
                string dead = c.Alive ? "" : "  <size=18><color=#777></color></size>";
                sb.AppendLine(who + "   " + c.kills + dead);
            }
        }
        scoreText.text = sb.ToString();

        var feed = new System.Text.StringBuilder();
        foreach (var kv in match.KillFeed)
            if (Time.time - kv.Value < 7f) feed.AppendLine(kv.Key);
        feedText.text = feed.ToString();
        if (feedBackdrop != null) feedBackdrop.enabled = feed.Length > 0;
    }

    public void ShowEnd()
    {
        endOverlay.alpha = 1f;
        endOverlay.blocksRaycasts = true;
        endOverlay.interactable = true;

        var w = match.Winner;
        endTitle.text = w != null && w.isPlayer ? "VICTORY" : "MATCH OVER";
        endTitle.color = w != null && w.isPlayer ? Amber : Ink;

        var sb = new System.Text.StringBuilder();
        string who = w == null ? "NOBODY" : (w.isPlayer ? "YOU WIN" : w.displayName + " WINS");
        sb.AppendLine(who + " WITH " + (w != null ? w.kills : 0) + " KILLS\n");
        foreach (var c in match.Standings())
            if (c != null) sb.AppendLine(c.displayName + "   " + c.kills + " / " + c.deaths);
        sb.AppendLine("\nESC  ·  main menu");
        endBody.text = sb.ToString();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
