using UnityEngine;

/// Grid constants for Zone 1 (70 m blocks, 20 m streets, 3x3 blocks per cell, 3x3 cells per zone).
/// The zone is centred on the world origin. Cell (1,1) is the centre cell.
public static class Zone1Grid
{
    public const float BlockSize = 70f;
    public const float StreetWidth = 20f;
    public const float BlockPitch = BlockSize + StreetWidth;      // 90
    public const int BlocksPerCellSide = 3;
    public const int CellsPerSide = 3;
    public const float CellPitch = BlockPitch * BlocksPerCellSide; // 270
    public const float ZoneSize = CellPitch * CellsPerSide;        // 810

    public static Vector3 CellCenter(int cx, int cy) =>
        new Vector3((cx - 1) * CellPitch, 0f, (cy - 1) * CellPitch);

    /// bx, by in 0..2 within the cell.
    public static Vector3 BlockCenter(int cx, int cy, int bx, int by) =>
        CellCenter(cx, cy) + new Vector3((bx - 1) * BlockPitch, 0f, (by - 1) * BlockPitch);

    public static Bounds CellBounds(int cx, int cy) =>
        new Bounds(CellCenter(cx, cy) + Vector3.up * 30f, new Vector3(CellPitch, 120f, CellPitch));

    public static string CellName(int cx, int cy) => "Cell_" + cx + "_" + cy;
    public static string NearAddress(int cx, int cy) => "Zone1/" + CellName(cx, cy) + "_Near";
    public static string DistantAddress(int cx, int cy) => "Zone1/" + CellName(cx, cy) + "_Distant";
    public const string MapDataAddress = "Zone1/MapData";

    /// Horizontal distance from a point to a cell's footprint (0 when inside).
    public static float DistanceToCell(Vector3 p, int cx, int cy)
    {
        var c = CellCenter(cx, cy);
        float dx = Mathf.Max(0f, Mathf.Abs(p.x - c.x) - CellPitch * 0.5f);
        float dz = Mathf.Max(0f, Mathf.Abs(p.z - c.z) - CellPitch * 0.5f);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}

/// Tunables for Zone 1 streaming, fog and breakable budgets. Buildings are solid; only props and storefront window panes break.
[CreateAssetMenu(menuName = "Rig/Zone 1 Layout", fileName = "Zone1Layout")]
public class Zone1Layout : ScriptableObject
{
    [Header("Streaming")]
    [Tooltip("A cell is 'Near' (full colliders + breakables) when the target is within this distance of its footprint.")]
    public float nearRadius = 110f;
    [Tooltip("Extra distance a Near cell must be exceeded by before it drops back to Distant.")]
    public float nearHysteresis = 40f;

    [Header("Horizon fog (masks the edge of the Distant cells)")]
    public Color fogColor = new Color(0.00f, 0.62f, 0.68f, 1f);   // matches SkyDay horizon so distant cells fade into the sky
    public float fogStart = 300f;
    public float fogEnd = 1000f;
    [Tooltip("Camera far clip; kept just past fogEnd so geometry is fully fogged before it clips.")]
    public float farClip = 1150f;

    [Header("Breakables")]
    [Tooltip("Budget used by the verifier: live DestructiblePart per Near cell.")]
    public int chunkBudgetPerCell = 1500;
}
