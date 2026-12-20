using UnityEngine;

/// RT operates the primary melee slot with empty hands and fires the held weapon otherwise.
public enum WeaponModeState
{
    DualRigMelee = 0,
    InfantryFirearm = 1,
    HeavyTurret = 2
}

public enum RigSlot { X = 0, Y = 1 }

/// One MSP Rig arm module that can sit in a melee slot. Stub modules reuse the existing strike clips: no new art.
public sealed class RigMeleeModule
{
    public readonly string name;
    public readonly string blurb;
    public readonly RigMeleeMove lightMove, heavyMove;
    public readonly float lightPower, heavyPower, lightReach, heavyReach;
    public readonly bool stub;

    RigMeleeModule(string name, string blurb, RigMeleeMove lightMove, float lightPower, float lightReach,
        RigMeleeMove heavyMove, float heavyPower, float heavyReach, bool stub = false)
    {
        this.name = name; this.blurb = blurb;
        this.lightMove = lightMove; this.lightPower = lightPower; this.lightReach = lightReach;
        this.heavyMove = heavyMove; this.heavyPower = heavyPower; this.heavyReach = heavyReach;
        this.stub = stub;
    }

    /// Slot defaults mirror the Milestone 1 bindings: X = cross / hook combo, Y = hammer slam.
    public static readonly RigMeleeModule[] All =
    {
        new RigMeleeModule("Kinetic Blades", "cross > hook combo / charged hook",
            RigMeleeMove.Combo, 1f, 1f, RigMeleeMove.Hook, 2.4f, 1.35f),
        new RigMeleeModule("Pneumatic Hammer", "overhead slam / charged slam",
            RigMeleeMove.Slam, 1f, 1f, RigMeleeMove.Slam, 1.8f, 1.4f),
        new RigMeleeModule("Grapple Tether (stub)", "long-reach cross / charged hook",
            RigMeleeMove.Cross, 0.8f, 1.7f, RigMeleeMove.Hook, 1.6f, 1.7f, stub: true),
    };
}
