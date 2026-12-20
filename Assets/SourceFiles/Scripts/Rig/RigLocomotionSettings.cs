using System;
using UnityEngine;

/// Which movement rules currently own the player's velocity.
/// Rig      = Prototype-2 style traversal (RigLocomotion integrates velocity at 60 Hz in FixedUpdate).
/// Tactical = existing PlayerMotor walk / aim / crouch / cover / lean pacing (integrated in PlayerMotor.FixedUpdate).
/// Exactly one of the two owns velocity at any time; see RigLocomotion.Owner.
public enum LocomotionProfile
{
    Rig = 0,
    Tactical = 1
}

/// Optional manual override of the automatic profile choice.
public enum LocomotionProfileMode
{
    /// Cover, crouch or explicit stance = Tactical. Aiming and firing preserve movement.
    Auto = 0,
    ForceRig = 1,
    ForceTactical = 2
}

/// Rig traversal states (spec 4.1 / 4.2). Fall is the neutral airborne state between abilities.
public enum RigState
{
    Jog = 0,
    Sprint = 1,
    AutoVault = 2,
    ChargedJump = 3,   // charge phase (grounded) and the launch ascent until apex
    WallRun = 4,
    WallClimb = 5,
    Glide = 6,
    AirDash = 7,
    Fall = 8,
    /// Heavy launcher fired in the air: cancels forward momentum and forces a landing (spec 2.2). Ends on touchdown.
    RecoilFlip = 9,
    /// Timed dodge (spec 2.1): jump button pressed inside the dodge window of a telegraphed attack. Invulnerable, keeps
    /// horizontal momentum and lands the Rig behind the attacker.
    Dodge = 10
}

/// MSP Rig workbench multipliers (spec 1.2). Every field is neutral at its default so Milestone 1 plays
/// at base values; MSPRigUpgradeProfile.ToRigMultipliers() produces one of these and RigLocomotion applies it
/// through SetMultipliers().
///   God Speed  -> topSpeed 1.5     Cheetah     -> acceleration 4     Jumpy        -> jump 1.25
///   Dashing    -> airDashDistance 1.25   Extra Dashing -> extraAirDashCount 1   Jet Propulsion -> glideDistance 1.25
[Serializable]
public struct RigMultipliers
{
    [Tooltip("Scales MaxSprintSpeed (and jog speed's ceiling). God Speed = 1.5")]
    public float topSpeed;
    [Tooltip("Scales ground and air acceleration. Cheetah = 4")]
    public float acceleration;
    [Tooltip("Scales charged-jump height (and the plain jump). Jumpy = 1.25")]
    public float jump;
    [Tooltip("Scales air dash distance. Dashing = 1.25")]
    public float airDashDistance;
    [Tooltip("Added to the base air dash count, capped at RigLocomotionTuning.maxAirDashCount. Extra Dashing = 1")]
    [Range(0, 1)] public int extraAirDashCount;
    [Tooltip("Divides the glide sink rate, extending horizontal range. Jet Propulsion = 1.25")]
    public float glideDistance;

    public static RigMultipliers Identity => new RigMultipliers
    {
        topSpeed = 1f, acceleration = 1f, jump = 1f, airDashDistance = 1f, extraAirDashCount = 0, glideDistance = 1f
    };

    public static RigMultipliers From(MSPRigUpgradeProfile profile)
        => profile != null ? profile.ToRigMultipliers() : Identity;

    /// Unity zero-initialises structs on new components; treat <=0 as "not set" so a fresh component never freezes the player.
    public RigMultipliers Sanitized()
    {
        var m = this;
        if (m.topSpeed <= 0.01f) m.topSpeed = 1f;
        if (m.acceleration <= 0.01f) m.acceleration = 1f;
        if (m.jump <= 0.01f) m.jump = 1f;
        if (m.airDashDistance <= 0.01f) m.airDashDistance = 1f;
        if (m.glideDistance <= 0.01f) m.glideDistance = 1f;
        m.extraAirDashCount = Mathf.Clamp(m.extraAirDashCount, 0, 1);
        return m;
    }
}

/// Base (un-upgraded) numbers for RigLocomotion. Metric units, 60 Hz FixedUpdate simulation.
[Serializable]
public class RigLocomotionTuning
{
    [Header("Ground")]
    [Tooltip("Jog speed (m/s). ~13 mph.")]
    public float jogSpeed = 6f;
    [Tooltip("Sprint top speed (m/s). 18.5 m/s = 41.4 mph; spec asks for >40 mph (17.9 m/s).")]
    public float maxSprintSpeed = 18.5f;
    public float groundAcceleration = 24f;
    public float groundDeceleration = 36f;
    [Tooltip("Degrees/second the velocity vector may rotate toward the stick while on the ground (speed preserved).")]
    public float groundTurnRate = 520f;
    [Tooltip("Slowest speed that still counts as Sprint when stick + sprint are held (m/s).")]
    public float sprintEnterSpeed = 7f;
    [Header("Sprint slide-out")]
    [Tooltip("Letting go of the stick (or reversing it) above this ground speed starts a slide instead of a hard stop (m/s).")]
    public float slideMinSpeed = 9f;
    [Tooltip("Slide deceleration at the moment it starts (m/s^2). Low: the Rig carries its momentum.")]
    public float slideDecelStart = 11f;
    [Tooltip("Slide deceleration as the Rig runs out of speed (m/s^2). The brake bites harder near the end.")]
    public float slideDecelEnd = 26f;
    [Tooltip("The slide ends below this speed (m/s).")]
    public float slideExitSpeed = 2.4f;
    [Tooltip("Degrees per second the slide heading may be steered by the stick.")]
    public float slideSteerRate = 55f;

    [Header("Gravity & Air")]
    public float gravity = -30f;
    public float terminalFallSpeed = -96f;
    [Tooltip("Gravity multipliers for free flight only. Vault and wall geometry use the base gravity.")]
    public float ascentGravityScale = 1.28f;
    public float descentGravityScale = 3f;
    public float airAcceleration = 14f;
    public float airTurnRate = 200f;

    [Header("Charged Jump")]
    [Tooltip("Seconds to reach full charge. At this time the jump auto-releases (spec 4.1 #3).")]
    public float maxChargeTime = 1.1f;
    [Tooltip("Height (m) of an uncharged tap jump.")]
    public float minJumpHeight = 1.4f;
    [Tooltip("Height (m) at full charge with jump multiplier 1. 28 m = 8 stories; Jumpy (x1.25) = 35 m = 10 stories (spec).")]
    public float maxJumpHeight = 28f;
    [Tooltip("Story height used for reporting only (m).")]
    public float storyHeight = 3.5f;
    [Tooltip("Horizontal speed kept while charging, as a fraction of entry speed at full charge (never reaches zero).")]
    public float chargeCarryAtFull = 0.55f;

    [Header("Air Dash")]
    [Tooltip("Dashes per jump before upgrades (spec: up to 3).")]
    [Range(0, 2)] public int baseAirDashCount = 2;
    [Tooltip("Hard cap on total dashes per jump regardless of multipliers.")]
    [Range(0, 3)] public int maxAirDashCount = 3;
    [Tooltip("Dash distance (m) at multiplier 1.")]
    public float airDashDistance = 11f;
    public float airDashDuration = 0.20f;
    [Tooltip("Horizontal speed after a dash is at least this (m/s); the pre-dash speed is kept if higher.")]
    public float airDashExitSpeed = 14f;
    public float airDashCooldown = 0.10f;
    [Tooltip("Dash within this height above ground while falling: snap horizontal speed to MaxSprintSpeed (spec 4.1 #2).")]
    public float landingSnapHeight = 3.0f;

    [Header("Glide")]
    [Tooltip("Downward speed while gliding (m/s) at glide multiplier 1.")]
    public float glideSinkSpeed = 6.2f;
    public float glideVerticalResponse = 32f;
    public float glideTurnRate = 110f;
    [Tooltip("Glide horizontal speed bleeds toward the floor at this rate (m/s^2). 0 = no decay (late-game thrusters).")]
    public float glideSpeedDecay = 0.9f;
    public float glideMinSpeed = 11f;
    [Tooltip("Glide may start once vertical speed is below this (m/s), i.e. at/after the jump apex.")]
    public float glideEntryVerticalSpeed = 0f;

    [Header("Auto-Vault")]
    public float maxVaultHeight = 1.45f;
    public float vaultClearance = 0.30f;
    [Tooltip("Obstacle-ahead probe is speed*this + skin (s).")]
    public float vaultMinSpeed = 5f;

    [Header("Wall Run / Climb")]
    public float wallProbeDistance = 0.75f;
    public float wallMinHeight = 2.2f;
    public float wallRunMinSpeed = 9f;
    [Tooltip("Speed bleed while wall running (m/s^2). Small: spec says wall run preserves sprint speed.")]
    public float wallRunSpeedDecay = 0.8f;
    public float wallRunMaxDuration = 6f;
    public float wallJumpSpeed = 11f;
    public float wallClimbSpeed = 4.2f;
    public float wallClimbSideSpeed = 2.4f;

    [Header("Recoil Backflip (heavy launcher fired airborne)")]
    [Tooltip("Horizontal speed after the recoil, directed backwards from the aim (m/s). Forward momentum is cancelled.")]
    public float recoilBackSpeed = 3.2f;
    [Tooltip("Upward speed ceiling at the moment of recoil (m/s): the flip never extends the jump.")]
    public float recoilMaxUpSpeed = 2.0f;
    [Tooltip("Gravity multiplier while recoiling so the character is forced to land.")]
    public float recoilGravityScale = 2.0f;
    [Tooltip("Visual flip duration is the predicted fall time, clamped to this range (s).")]
    public Vector2 recoilFlipDurationRange = new Vector2(0.35f, 0.9f);
    [Tooltip("Minimum height above ground for a recoil backflip (m).")]
    public float recoilMinHeight = 0.6f;

    [Header("Dodge (timed, shares the jump button)")]
    [Tooltip("Press this many seconds before a telegraphed hit lands or earlier and it is a plain jump. Predictive Threat LiDAR widens it by 25%.")]
    public float dodgeWindow = RigThreat.BaseDodgeWindow;
    [Tooltip("Length of the dodge state (s).")]
    public float dodgeDuration = 0.32f;
    [Tooltip("Seconds into the dodge when the Rig slips to its counter-position behind the attacker.")]
    public float dodgeBlinkTime = 0.12f;
    [Tooltip("How far behind the attacker's back the Rig reappears (m).")]
    public float dodgeCounterDistance = 1.6f;
    [Tooltip("Invulnerability kept after the telegraphed impact time (s).")]
    public float dodgeIFrameTail = 0.12f;
    [Tooltip("Minimum seconds between dodges.")]
    public float dodgeCooldown = 0.5f;
    [Tooltip("How long the counter opening stays marked on the attacker after a timed dodge (s).")]
    public float dodgeCounterWindow = 1.5f;

    [Header("Landing")]
    // The suit absorbs falls on Rig-owned landings only. Tactical falls use normal damage.
    [Tooltip("Absorb fall damage when the Rig owns movement at touchdown.")]
    public bool negateFallDamage = true;
    [Tooltip("Impact speed (m/s) that counts as a heavy landing for VFX/animation.")]
    public float heavyLandingSpeed = 20f;
}
