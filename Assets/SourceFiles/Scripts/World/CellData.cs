using UnityEngine;

/// Marker at the root of every Zone 1 cell scene (Near and Distant variants).
public class CellData : MonoBehaviour
{
    public int cx;
    public int cy;
    public bool distant;

    [Header("Stats written by the builder")]
    public int buildingCount;
    public int propCount;
    public int chunkedPartCount;
    public int windowRows;
    public int civilianCount;
}
