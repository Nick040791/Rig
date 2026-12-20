using System.Collections.Generic;
using UnityEngine;

/// Something gamepad X or keyboard B can interact with (spec 2.2).
///   Pickup - a loose weapon (a wheel loadout weapon or a PickupLoadout one). Instant: draws it into InfantryFirearm mode.
///   Turret - a vehicle weapon (APC Tow, Heli Rocket Pod, Tank Gatling, Heli Missile). B starts a timed strip that
///            RigCombat scales with HijackStripSpeedMultiplier; on completion the weapon becomes the player's
///            HeavyTurret weapon. The vehicle prop stays, minus the weapon, and re-arms after respawnSeconds.
public sealed class RigStripTarget : MonoBehaviour
{
    public enum TargetKind { Pickup = 0, Turret = 1 }

    public static readonly List<RigStripTarget> All = new List<RigStripTarget>();

    public TargetKind kind = TargetKind.Turret;
    public bool arenaPickup;
    public string displayName = "Turret";
    [Tooltip("Turret: name of a PlayerCombat.TurretLoadout entry.")]
    public string turretSpecName = "APC TOW";
    [Tooltip("Pickup: name of a PlayerCombat.Loadout or PlayerCombat.PickupLoadout entry.")]
    public string pickupWeaponName = "AR_X";
    [Tooltip("Strip time at HijackStripSpeedMultiplier 1 (s).")]
    public float baseStripSeconds = 3f;
    public float interactRange = 3.4f;
    [Tooltip("Seconds before the weapon grows back so the arena can be reused. 0 = never.")]
    public float respawnSeconds = 15f;
    [Tooltip("Hidden while the weapon is stripped.")]
    public Transform weaponVisual;
    [Tooltip("Where the player stands relative to this prop for the prompt and range check.")]
    public Transform interactPoint;

    public bool Available { get; private set; } = true;
    public int TimesTaken { get; private set; }
    public Vector3 Point => interactPoint != null ? interactPoint.position : transform.position;
    float rearmAt = -1f;

    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }

    void Update()
    {
        if (!Available && rearmAt > 0f && Time.time >= rearmAt) Rearm();
    }

    public float StripSeconds(float speedMultiplier) => kind == TargetKind.Pickup ? 0f : baseStripSeconds / Mathf.Max(0.01f, speedMultiplier);

    public PlayerCombat.WeaponSpec Spec => kind == TargetKind.Turret ? PlayerCombat.FindTurretSpec(turretSpecName) : null;

    public void Take()
    {
        Available = false;
        TimesTaken++;
        if (weaponVisual != null) weaponVisual.gameObject.SetActive(false);
        rearmAt = respawnSeconds > 0f ? Time.time + respawnSeconds : -1f;
    }

    public void Rearm()
    {
        Available = true;
        rearmAt = -1f;
        if (weaponVisual != null) weaponVisual.gameObject.SetActive(true);
    }

    /// Nearest available interactable within range and roughly in front of `from`.
    public static RigStripTarget FindNearest(Transform from, Vector3 facing)
    {
        RigStripTarget best = null;
        float bestScore = float.MaxValue;
        foreach (var t in All)
        {
            if (t == null || !t.Available) continue;
            Vector3 to = t.Point - from.position;
            if (t.arenaPickup && Mathf.Abs(to.y) > 1.5f) continue;
            to.y = 0f;
            float d = to.magnitude;
            if (d > t.interactRange) continue;
            if (t.arenaPickup && Physics.Linecast(from.position + Vector3.up * 1.2f,
                t.Point + Vector3.up, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            // Facing is a tie-breaker, not a gate: at close range the prop is always reachable.
            float facingPenalty = d < 1.4f ? 0f : (1f - Vector3.Dot(facing.normalized, to.normalized)) * 2f;
            if (d >= 1.4f && Vector3.Dot(facing.normalized, to.normalized) < -0.2f) continue;
            float score = d + facingPenalty;
            if (score < bestScore) { bestScore = score; best = t; }
        }
        return best;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = kind == TargetKind.Turret ? Color.red : Color.green;
        Gizmos.DrawWireSphere(Point, interactRange);
    }
}
