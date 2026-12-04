using UnityEngine;

public enum GameMode { FreeForAll, TeamDeathmatch, Survival }
public enum BotDifficulty { Easy, Normal, Hard }

/// Settings chosen in the session creator, carried across the scene load.
public static class SessionConfig
{
    public static bool Active;
    public static GameMode Mode = GameMode.FreeForAll;
    public static BotDifficulty Difficulty = BotDifficulty.Normal;
    public static string MapScene = "Backrooms_TPose";
    public static string MapLabel = "BACKROOMS";
    public static int BotCount = 4;

    public static string ModeLabel => Mode switch
    {
        GameMode.TeamDeathmatch => "TEAM DEATHMATCH",
        GameMode.Survival => "SURVIVAL",
        _ => "FREE FOR ALL"
    };

    public static int ScoreLimit => Mode == GameMode.Survival ? 15 : 25;

    public static string DifficultyLabel => Difficulty switch
    {
        BotDifficulty.Easy => "EASY",
        BotDifficulty.Hard => "HARD",
        _ => "NORMAL"
    };

    public static float BotSpeed => Difficulty switch
    {
        BotDifficulty.Easy => 1.1f,
        BotDifficulty.Hard => 2.4f,
        _ => 1.7f
    };

    public static float BotAggro => Difficulty switch
    {
        BotDifficulty.Easy => 6f,
        BotDifficulty.Hard => 16f,
        _ => 11f
    };

    public static void Clear() { Active = false; }

    // this project disables domain reload, so statics survive between play sessions — wipe them
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Active = false;
        Mode = GameMode.FreeForAll;
        Difficulty = BotDifficulty.Normal;
        MapScene = "Backrooms_TPose";
        MapLabel = "BACKROOMS";
        BotCount = 4;
    }
}
