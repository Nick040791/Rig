using System.Collections.Generic;
using UnityEngine;

public enum HitZone { Body, Head, Limb }

/// Everything that can fight: health, kills, deaths, respawn state.
public class Combatant : MonoBehaviour
{
    public string displayName = "INSURGENT";
    public bool isPlayer;
    public bool HasRigArmor => isPlayer || (match && match.arenaRival && match.arenaRival.gameObject == gameObject);

    public float maxHealth = 100f;
    public float health = 100f;
    [Tooltip("Default max health applied to the player when a prefab/scene still carries the old 100 HP baseline.")]
    public const float PlayerDefaultMaxHealth = 500f;
    [Tooltip("Scale applied to explosive blast damage on the player (explosives launch the player instead of killing them).")]
    [Range(0f, 1f)] public float playerExplosiveDamageScale = 0.45f;
    [Tooltip("Maximum HP a single explosion can remove from the player.")]
    public float playerMaxExplosiveHit = 120f;

    public int kills;
    public int deaths;

    public bool Alive => health > 0f;
    public HitZone LastHitZone { get; private set; }
    public float LastDamage { get; private set; }
    public Vector3 LastHitPoint { get; private set; }
    public Vector3 LastHitDirection { get; private set; }
    public bool LastHitFatal { get; private set; }
    public bool LastHitWasHeadshot => LastHitZone == HitZone.Head;

    [Header("Hit VFX")]
    [Tooltip("Damage in one hit, after hit-zone scaling, that triggers a heavy impact.")]
    [Min(1f)] public float heavyImpactDamage = 25f;
    [Tooltip("Particle burst color for flesh hits.")]
    public Color bloodColor = new Color(0.55f, 0.07f, 0.045f, 1f);
    [Tooltip("Particle burst color for non-flesh (surface) hits.")]
    public Color surfaceColor = new Color(1f, 0.72f, 0.32f, 1f);
    [Tooltip("How many blood particles to emit on a flesh hit.")]
    public int bloodParticleCount = 12;
    [Tooltip("How many surface particles to emit on a non-flesh hit.")]
    public int surfaceParticleCount = 8;

    [Header("Per-Zone Damage Tracking (for visual damage)")]
    public float headDamageTaken;
    public float bodyDamageTaken;
    public float limbDamageTaken;

    [Header("Visual Damage")]
    [Tooltip("Damage threshold before visible material tint appears (per zone).")]
    public float visualDamageThreshold = 25f;
    [Tooltip("Maximum red tint applied at full damage.")]
    public Color damageTintColor = new Color(1f, 0.2f, 0.2f, 1f);
    [Tooltip("How strongly the material tints red as damage accumulates (0-1).")]
    [Range(0f, 1f)] public float damageTintStrength = 0.4f;

    // Blood decals spawned at hit points on flesh
    readonly List<GameObject> bloodDecals = new List<GameObject>();
    // Material instance for damage tinting
    Material damageMaterialInstance;
    [Tooltip("Per-instance body material for the red damage tint. Off for crowds so they share one material.")]
    public bool tintOnDamage = true;
    [Tooltip("Use the pooled BloodSplatter (droplets + decals on nearby surfaces) instead of the small particle burst. Never used for the player.")]
    public bool splatterBlood = true;
    SkinnedMeshRenderer bodyRenderer;
    Color originalBodyColor;

    [HideInInspector] public MatchManager match;
    [HideInInspector] public Vector3 spawnPos;

    public Transform AimPoint
    {
        get
        {
            if (aimPoint == null)
            {
                var t = transform.Find("AimPoint");
                if (t == null)
                {
                    var go = new GameObject("AimPoint");
                    go.transform.SetParent(transform, false);
                    t = go.transform;
                }
                aimPoint = t;
            }
            var cc = GetComponent<CharacterController>();
            float curH = cc != null ? cc.height : 1.80f;
            aimPoint.localPosition = new Vector3(0f, Mathf.Clamp(curH * 0.78f, 0.85f, HasRigArmor ? 1.42f : 1.50f), 0f);
            return aimPoint;
        }
    }
    Transform aimPoint;

    public void ResetState(Vector3 pos)
    {
        GetComponent<PlayerCombat>()?.ResetFlashlight();
        health = maxHealth;
        GetComponent<RigBodyShield>()?.ResetShield();
        InvulnerableUntil = 0f;
        headDamageTaken = bodyDamageTaken = limbDamageTaken = 0f;
        for (int i = 0; i < bloodDecals.Count; i++) if (bloodDecals[i] != null) Destroy(bloodDecals[i]);
        bloodDecals.Clear();
        ApplyVisualDamage();
        GetComponent<TacticalPhysicalBody>()?.ResetFromRagdoll();
        transform.position = pos;
        gameObject.SetActive(true);
    }

    void Awake()
    {
        if (isPlayer && maxHealth <= 100f)
        {
            maxHealth = PlayerDefaultMaxHealth;
            if (health <= 100f) health = maxHealth;
        }
        // Cache the body skinned mesh renderer for damage tinting
        bodyRenderer = GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (tintOnDamage && bodyRenderer != null && bodyRenderer.sharedMaterials.Length > 0)
        {
            originalBodyColor = bodyRenderer.sharedMaterials[0].color;
            // Create a per-instance material so we don't modify the shared asset
            damageMaterialInstance = new Material(bodyRenderer.sharedMaterials[0]);
            var mats = bodyRenderer.materials;
            mats[0] = damageMaterialInstance;
            bodyRenderer.materials = mats;
        }
    }

    public void TakeDamage(float amount, Combatant from)
    {
        TakeDamage(amount, from, Vector3.zero, Vector3.zero);
    }

    public void TakeDamage(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection)
        => TakeDamage(amount, from, hitPoint, hitDirection, null);

    // Kinetic Shield (RigKineticShield) may absorb a frontal hit before any damage, VFX or hit reaction happens.
    RigKineticShield shield;
    bool shieldResolved;
    RigBodyShield bodyShield;
    bool bodyShieldResolved;

    /// Damage is ignored until this time (Time.time). The Rig dodge grants it for the length of the move (spec 2.1).
    public float InvulnerableUntil { get; private set; }
    public bool Invulnerable => Time.time < InvulnerableUntil;
    /// Hits swallowed by invulnerability since the last respawn; the dodge verification reads it.
    public int HitsAvoided { get; private set; }
    public void GrantInvulnerability(float seconds) => InvulnerableUntil = Mathf.Max(InvulnerableUntil, Time.time + seconds);
    public void ClearInvulnerability() => InvulnerableUntil = 0f;

    public void TakeExplosiveDamage(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (HasRigArmor)
        {
            float scaled = Mathf.Min(amount * playerExplosiveDamageScale, playerMaxExplosiveHit);
            TakeDamageInternal(scaled, from, hitPoint, hitDirection, null, nonLethal: true);
            return;
        }
        TakeDamageInternal(amount, from, hitPoint, hitDirection, null, nonLethal: false);
    }

    public void TakeDamage(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection, Vector3? bulletNormal)
        => TakeDamageInternal(amount, from, hitPoint, hitDirection, bulletNormal, nonLethal: false);

    // A swept attack may first touch a different limb depending on the render sample.
    // Retain the real hit zone for reactions without changing the authored strike power.
    public void TakeMeleeDamage(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection)
        => TakeDamageInternal(amount, from, hitPoint, hitDirection, null, nonLethal: false, melee: true);

    void TakeDamageInternal(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection, Vector3? bulletNormal, bool nonLethal, bool melee = false)
    {
        if (!Alive) return;
        if (from != null && from.isPlayer && !isPlayer) ZoneAlert.Report(transform.position, 55f);
        if (Invulnerable) { HitsAvoided++; return; }
        if (!shieldResolved) { shieldResolved = true; shield = GetComponent<RigKineticShield>(); }
        if (shield != null && shield.TryAbsorb(amount, from, hitPoint, hitDirection)) return;
        // Halo-style body shield: soaks damage from any direction, health only takes what is left once it breaks.
        if (!bodyShieldResolved) { bodyShieldResolved = true; bodyShield = GetComponent<RigBodyShield>(); }
        if (bodyShield != null)
        {
            amount = bodyShield.Absorb(amount, hitPoint, hitDirection, from);
            if (amount <= 0.001f) return;
        }

        HitZone zone = HitZone.Body;
        float multiplier = 1f;
        if (hitPoint.sqrMagnitude > 0.0001f)
        {
            var tacAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
            if (tacAnim != null && tacAnim.Head != null && Vector3.Distance(hitPoint, tacAnim.Head.position + Vector3.up * 0.06f) <= 0.19f)
            {
                zone = HitZone.Head;
                multiplier = 1.5f;
            }
            else
            {
                var cc = GetComponent<CharacterController>();
                float height = cc != null ? cc.height : 1.80f;
                float localY = transform.InverseTransformPoint(hitPoint).y;
                if (localY >= height * 0.84f)
                {
                    zone = HitZone.Head;
                    multiplier = 1.5f;
                }
                else if (localY <= height * 0.52f)
                {
                    zone = HitZone.Limb;
                    multiplier = 0.55f;
                }
            }
        }

        LastHitZone = zone;
        LastHitPoint = hitPoint;
        LastHitDirection = hitDirection.sqrMagnitude > 0.001f ? hitDirection.normalized : transform.forward;
        LastDamage = melee ? amount : amount * multiplier;
        LastHitFatal = false;

        // Track per-zone damage for visual damage system
        switch (zone)
        {
            case HitZone.Head: headDamageTaken += LastDamage; break;
            case HitZone.Limb: limbDamageTaken += LastDamage; break;
            case HitZone.Body: bodyDamageTaken += LastDamage; break;
        }

        // Spawn blood / surface impact VFX at the hit point
        Vector3 effectPoint = hitPoint.sqrMagnitude > 0.0001f ? hitPoint : transform.position + Vector3.up * 1.2f;
        bool heavy = LastDamage >= heavyImpactDamage;
        // Bullets always get their surface effect. Explosions and other hard hits share this path.
        if (bulletNormal.HasValue || heavy)
            BallisticVfxPool.SpawnCombatantImpact(effectPoint, bulletNormal ?? -LastHitDirection, zone == HitZone.Head, heavy);
        if (splatterBlood && !isPlayer)
        {
            BloodSplatter.Spawn(effectPoint, LastHitDirection, LastDamage, health - LastDamage <= 0f);
        }
        else
        {
            SpawnHitVFX(effectPoint, LastHitDirection, zone);

            // Spawn a persistent blood decal on flesh hits
            if (zone != HitZone.Body)
                SpawnBloodDecal(hitPoint, LastHitDirection, zone);
        }

        // Apply visual damage tint based on accumulated zone damage
        ApplyVisualDamage();

        if (nonLethal)
            health = Mathf.Max(1f, health - LastDamage);
        else
            health -= LastDamage;
        if (health > 0f)
        {
            // Zone-specific hit reactions + physical bone-chain spring impulse
            var tacAnim = GetComponentInChildren<TacticalCharacterAnimation>(true);
            switch (zone)
            {
                case HitZone.Head: tacAnim?.HeadHit(LastHitDirection); break;
                case HitZone.Limb: tacAnim?.LimbHit(LastHitDirection, zone); break;
                case HitZone.Body: default: tacAnim?.Hit(LastHitDirection, zone); break;
            }
            GetComponent<TacticalPhysicalBody>()?.ApplyAliveHitImpulse(hitPoint, LastHitDirection, zone, LastDamage);
            if (isPlayer)
            {
                var cam = Camera.main;
                if (cam != null) cam.GetComponent<OverShoulderCamera>()?.AddShake(nonLethal ? 0.65f : 0.45f);
                TacticalCharacterFx.NotifyPlayerDamage(LastDamage);
            }
            return;
        }

        health = 0f;
        LastHitFatal = true;
        var anim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (anim != null) anim.Die(LastHitDirection, zone);
        GetComponent<TacticalPhysicalBody>()?.ActivateRagdoll(hitPoint, LastHitDirection, zone, LastDamage);
        deaths++;
        if (from != null && from != this) from.kills++;
        if (match != null) match.OnKilled(this, from);
    }

    /// Spawns a burst of blood particles on flesh hits or surface sparks on non-flesh hits.
    void SpawnHitVFX(Vector3 position, Vector3 direction, HitZone zone)
    {
        bool isFlesh = zone != HitZone.Body; // Head/Limb are flesh; Body is treated as flesh too for blood
        isFlesh = true; // All character hits are flesh — show blood

        var go = new GameObject("HitVFX");
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.30f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
        main.startColor = isFlesh ? bloodColor : surfaceColor;
        main.maxParticles = isFlesh ? bloodParticleCount : surfaceParticleCount;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.6f;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, isFlesh ? bloodParticleCount : surfaceParticleCount) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 25f;
        shape.radius = 0.02f;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = new Material(Shader.Find("Sprites/Default"));
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        ps.Play();

        // Clean up after particles finish
        Destroy(go, 0.5f);
    }

    /// Applies a red material tint based on accumulated damage per zone.
    /// The tint grows stronger as the character takes more damage.
    void ApplyVisualDamage()
    {
        if (damageMaterialInstance == null || bodyRenderer == null) return;

        float totalDamage = headDamageTaken + bodyDamageTaken + limbDamageTaken;
        float tint = Mathf.Clamp01(totalDamage / (visualDamageThreshold * 3f)) * damageTintStrength;
        if (tint <= 0.001f)
        {
            damageMaterialInstance.color = originalBodyColor;
            return;
        }

        damageMaterialInstance.color = Color.Lerp(originalBodyColor, damageTintColor, tint);
    }

    /// Spawns a persistent blood decal quad at the hit point on the character mesh.
    /// The decal is parented to the character root so it stays with the body.
    void SpawnBloodDecal(Vector3 hitPoint, Vector3 hitDirection, HitZone zone)
    {
        // Never attach floating quad decals to the player character.
        if (isPlayer || hitPoint.sqrMagnitude < 0.0001f) return;

        var decal = GameObject.CreatePrimitive(PrimitiveType.Quad);
        decal.name = "BloodDecal";
        decal.transform.position = hitPoint + hitDirection * 0.002f; // slight offset to avoid z-fighting
        decal.transform.rotation = Quaternion.LookRotation(-hitDirection, Vector3.up);
        decal.transform.localScale = new Vector3(0.08f, 0.08f, 1f);

        // Create a blood-colored decal material
        var decalMat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default"));
        decalMat.color = bloodColor;
        decalMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 50;
        decal.GetComponent<Renderer>().sharedMaterial = decalMat;
        decal.GetComponent<Collider>().enabled = false; // don't block movement/raycasts

        // Parent to character root so the decal moves with the body, and expire after 10 s
        decal.transform.SetParent(transform.root, true);
        Destroy(decal, 10f);

        bloodDecals.RemoveAll(d => d == null);
        bloodDecals.Add(decal);
        // Clean up old decals if we have too many
        if (bloodDecals.Count > 12)
        {
            var old = bloodDecals[0];
            bloodDecals.RemoveAt(0);
            if (old != null) Destroy(old);
        }
    }
}
