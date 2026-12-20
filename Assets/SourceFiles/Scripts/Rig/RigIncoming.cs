using UnityEngine;

// One presentation per local player. All projectiles compete on the same impact clock.
public sealed class RigIncoming : MonoBehaviour
{
    public PlayerCombatProjectile Threat { get; private set; }
    public float ETA { get; private set; }
    public bool Reflectable { get; private set; }
    Combatant player;
    PlayerMotor motor;
    AudioSource pulse;
    AudioClip tone;
    float nextPulse;
    GUIStyle caption;

    void Awake()
    {
        player = GetComponent<Combatant>();
        motor = GetComponent<PlayerMotor>();
        pulse = new GameObject("Incoming alarm").AddComponent<AudioSource>();
        pulse.transform.SetParent(transform, false);
        pulse.playOnAwake = false;
        pulse.spatialBlend = 0;
        var samples = new float[2400];
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / samples.Length;
            samples[i] = Mathf.Sin(2 * Mathf.PI * 44 * t) * Mathf.Sin(Mathf.PI * t);
        }
        tone = AudioClip.Create("Incoming", samples.Length, 1, 48000, false);
        tone.SetData(samples, 0);
    }

    void OnDisable() { Threat = null; if (pulse) pulse.Stop(); }
    void OnDestroy() { if (tone) Destroy(tone); if (pulse) Destroy(pulse.gameObject); }

    void LateUpdate()
    {
        var previous = Threat;
        Threat = null;
        Reflectable = false;
        ETA = float.PositiveInfinity;
        if (!player || !player.Alive || !motor) { pulse.Stop(); return; }
        foreach (var p in PlayerCombatProjectile.Active)
        {
            if (!p || p.Detonated || p.Shooter == player && p.Deflected) continue;
            if (!p.Predict(player, motor.PlanarVelocity, out float eta, out bool direct) || eta >= ETA) continue;
            Threat = p;
            ETA = eta;
            Reflectable = direct && p.CanReflect(player);
        }
        if (!Threat) { if (pulse.isPlaying) pulse.Stop(); return; }
        if (previous == Threat && Time.time < nextPulse) return;
        float urgency = Mathf.InverseLerp(1.15f, .08f, ETA);
        pulse.pitch = Mathf.Lerp(.8f, 1.6f, urgency);
        pulse.PlayOneShot(tone, .36f);
        nextPulse = Time.time + Mathf.Lerp(.38f, .078f, urgency);
    }

    void OnGUI()
    {
        if (!Threat || Threat.Detonated || Event.current.type != EventType.Repaint) return;
        var cam = Camera.main;
        if (!cam) return;
        Vector3 delta = Threat.transform.position - (transform.position + Vector3.up);
        Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
        Vector2 dir = new(Vector3.Dot(Vector3.Cross(Vector3.up, flat), delta), -Vector3.Dot(flat, delta));
        dir = dir.sqrMagnitude < .01f ? Vector2.down : dir.normalized;
        Vector2 centre = new(Screen.width * .5f, Screen.height * .5f);
        Vector2 pos = centre + dir * Mathf.Min((centre.x - 112) / Mathf.Max(.01f, Mathf.Abs(dir.x)),
            (centre.y - 108) / Mathf.Max(.01f, Mathf.Abs(dir.y)));
        var saved = GUI.matrix;
        var color = GUI.color;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg, pos);
        GUI.color = Reflectable ? new Color(.18f,.95f,1f) : new Color(1f,.37f,.1f);
        for (int i = 0; i < 9; i++)
            GUI.DrawTexture(new Rect(pos.x + 68 + 3*i, pos.y - 9 + i, 3, 18 - 2*i), Texture2D.whiteTexture);
        GUI.matrix = saved;
        var r = new Rect(pos.x - 66, pos.y - 15, 132, 30);
        GUI.color = new Color(.03f,.035f,.06f,.92f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        caption ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 15 };
        caption.normal.textColor = Reflectable ? Color.cyan : new Color(1f,.54f,.22f);
        GUI.color = Color.white;
        GUI.Label(r, (Reflectable ? ">> DEFLECT " : "! BLAST ") + ETA.ToString("0.0") + "s", caption);
        GUI.color = color;
    }
}
