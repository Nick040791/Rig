using UnityEngine;

/// How suspicious the player has been. Shots, hurting anyone, thrown cars and explosions raise it; it decays over time.
/// Military vehicles go hostile above HostileLevel and pursue until it has decayed away.
public static class ZoneAlert
{
    public const float HostileLevel = 25f;
    public const float DecayPerSecond = 1.4f;
    public const float Max = 100f;

    static float level0, t0;

    // Enter Play Mode without a domain reload keeps statics, but Time.time restarts at 0
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { level0 = 0f; t0 = 0f; Reports = 0; player = null; nextLookup = 0f; }
    public static Vector3 LastPosition { get; private set; }
    public static int Reports { get; private set; }

    public static float Level => Mathf.Max(0f, level0 - DecayPerSecond * (Time.time - t0));
    public static bool Hostile => Level >= HostileLevel;

    public static void Report(Vector3 position, float amount)
    {
        level0 = Mathf.Min(Max, Level + amount);
        t0 = Time.time;
        LastPosition = position;
        Reports++;
    }

    /// Keeps the alert from decaying below `floor` (e.g. while a vehicle still sees the player).
    public static void Refresh(float floor)
    {
        if (Level < floor) { level0 = floor; t0 = Time.time; }
    }

    public static void Clear() { level0 = 0f; t0 = Time.time; Reports = 0; }

    // ---- the player's Combatant, cached
    static Combatant player;
    static float nextLookup;
    public static Combatant Player
    {
        get
        {
            if ((player == null || !player.gameObject.activeInHierarchy) && Time.time >= nextLookup)
            {
                nextLookup = Time.time + 1.5f;
                player = null;
                foreach (var c in Object.FindObjectsByType<Combatant>())
                    if (c.isPlayer && c.gameObject.activeInHierarchy) { player = c; break; }
            }
            return player;
        }
    }
}
