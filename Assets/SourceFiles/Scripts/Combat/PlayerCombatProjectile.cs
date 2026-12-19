using System.Collections.Generic;
using UnityEngine;

public class PlayerCombatProjectile : MonoBehaviour
{
    public PlayerWeaponKind Kind => kind;
    public bool Detonated => detonated;
    public static int TotalLaunched { get; private set; }
    public static int TotalDetonated { get; private set; }
    public static Vector3 LastDetonationPoint { get; private set; }
    /// Every live projectile. RigKineticShield scans this to deflect rockets and thrown ordnance.
    public static readonly List<PlayerCombatProjectile> Active = new List<PlayerCombatProjectile>();

    public Combatant Shooter => shooter;
    public Vector3 Velocity => velocity;
    public float Damage => damage;
    public bool Deflected { get; private set; }
    public int DeflectCount { get; private set; }
    public float Gravity => gravity;

    PlayerWeaponKind kind;
    Combatant shooter;
    LayerMask hitMask;
    Vector3 velocity;
    float gravity;
    float detonateAt;
    float damage;
    float blastRadius;
    float effectDuration;
    float collisionRadius;
    bool detonated;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetTelemetry()
    {
        TotalLaunched = 0;
        TotalDetonated = 0;
        Active.Clear();
    }

    void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    void OnDisable() { Active.Remove(this); }

    /// Shield deflection: new heading, new owner (so it stops ignoring its original shooter and no longer harms the
    /// deflector) and a damage scale (the parry bonus). The fuse restarts so a deflected rocket still reaches its target.
    public void Deflect(Vector3 newVelocity, Combatant newOwner, float damageScale, float fuseSeconds)
    {
        if (detonated) return;
        velocity = newVelocity;
        shooter = newOwner;
        damage *= damageScale;
        detonateAt = Time.time + Mathf.Max(0.5f, fuseSeconds);
        Deflected = true;
        DeflectCount++;
        if (velocity.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(velocity, Vector3.up);
    }

    /// damageScale / speedScale carry the MSP Rig CombatForce multiplier (firearm damage, throw speed and damage).
    public static PlayerCombatProjectile Launch(
        PlayerCombat.WeaponSpec spec, Vector3 position, Vector3 direction, Combatant owner, LayerMask mask,
        float damageScale = 1f, float speedScale = 1f)
    {
        var go = new GameObject(spec.name + "_Projectile");
        go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up));
        var projectile = go.AddComponent<PlayerCombatProjectile>();
        projectile.kind = spec.kind;
        projectile.shooter = owner;
        projectile.hitMask = mask;
        projectile.velocity = direction.normalized * spec.projectileSpeed * speedScale;
        projectile.gravity = spec.projectileGravity;
        projectile.detonateAt = Time.time + spec.fuse;
        projectile.damage = spec.damage * damageScale;
        projectile.blastRadius = spec.blastRadius;
        projectile.effectDuration = spec.effectDuration;
        projectile.collisionRadius = spec.kind == PlayerWeaponKind.Rocket ? 0.075f : 0.035f;

        string modelPath = string.IsNullOrEmpty(spec.projectileModel) ? spec.model : spec.projectileModel;
        var model = Resources.Load<GameObject>(modelPath);
        if (model != null)
        {
            var visual = Object.Instantiate(model, go.transform, false);
            visual.name = "ProjectileVisual";
            visual.transform.localRotation = Quaternion.Euler(spec.mountEuler);
            foreach (var col in visual.GetComponentsInChildren<Collider>(true)) Object.Destroy(col);
        }
        else
        {
            Debug.LogWarning("Missing projectile model " + modelPath);
        }

        TotalLaunched++;
        return projectile;
    }

    void Update()
    {
        if (detonated) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (kind == PlayerWeaponKind.Rocket && Time.time >= detonateAt)
        {
            Detonate(transform.position, Vector3.up);
            return;
        }
        if (kind != PlayerWeaponKind.Rocket && Time.time >= detonateAt)
        {
            Detonate(transform.position, Vector3.up);
            return;
        }

        velocity += Vector3.down * (gravity * dt);
        float travel = velocity.magnitude * dt;
        if (travel > 0.0001f)
        {
            Vector3 direction = velocity / Mathf.Max(velocity.magnitude, 0.0001f);
            if (FindCollision(transform.position, direction, travel, out RaycastHit hit))
            {
                if (kind == PlayerWeaponKind.Rocket)
                {
                    Detonate(hit.point, hit.normal);
                    return;
                }

                transform.position = hit.point + hit.normal * (collisionRadius + 0.005f);
                velocity = Vector3.Reflect(velocity, hit.normal) * 0.42f;
                velocity = Vector3.ProjectOnPlane(velocity, hit.normal) * 0.76f + Vector3.Project(velocity, hit.normal);
                if (velocity.magnitude < 0.65f) velocity = Vector3.zero;
            }
            else
            {
                transform.position += velocity * dt;
            }
        }

        if (velocity.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(velocity, Vector3.up);
        if (transform.position.y < -20f) Destroy(gameObject);
    }

    bool FindCollision(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
    {
        var hits = Physics.SphereCastAll(origin, collisionRadius, direction, distance, hitMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        nearest = default;
        bool found = false;
        foreach (var hit in hits)
        {
            if (hit.collider == null) continue;
            if (shooter != null && hit.collider.transform.IsChildOf(shooter.transform)) continue;
            if (hit.distance < best)
            {
                best = hit.distance;
                nearest = hit;
                found = true;
            }
        }
        return found;
    }

    void Detonate(Vector3 position, Vector3 normal)
    {
        if (detonated) return;
        detonated = true;
        TotalDetonated++;
        LastDetonationPoint = position;

        switch (kind)
        {
            case PlayerWeaponKind.Rocket:
            case PlayerWeaponKind.Grenade:
                BallisticVfxPool.SpawnDestructionBurst(position, normal, BallisticMaterialType.FuelDrum, 1.2f);
                ApplyExplosionDamage(position);
                PlayExplosion(position, 0.9f);
                break;
            case PlayerWeaponKind.Smoke:
                CreateSmoke(position);
                break;
            case PlayerWeaponKind.Flash:
                CreateFlash(position);
                PlayExplosion(position, 0.35f);
                break;
        }
        Destroy(gameObject);
    }

    void ApplyExplosionDamage(Vector3 position)
    {
        var damagedCombatants = new HashSet<Combatant>();
        var damagedParts = new HashSet<IDestructible>();
        var bodies = new HashSet<Rigidbody>();
        foreach (var col in Physics.OverlapSphere(position, blastRadius, hitMask, QueryTriggerInteraction.Ignore))
        {
            float distance = Vector3.Distance(position, col.bounds.center);
            float scale = 1f - Mathf.Clamp01(distance / Mathf.Max(0.01f, blastRadius));
            float amount = damage * Mathf.Lerp(0.20f, 1f, scale);
            Vector3 direction = (col.bounds.center - position).normalized;

            var combatant = col.GetComponentInParent<Combatant>();
            if (combatant != null && damagedCombatants.Add(combatant))
            {
                Vector3 point = combatant.AimPoint != null ? combatant.AimPoint.position : col.bounds.center;
                if (HasBlastLine(position, point, combatant.transform))
                {
                    combatant.TakeExplosiveDamage(amount, shooter, point, direction);
                    var launch = combatant.GetComponent<ILaunchable>();
                    if (launch != null)
                    {
                        Vector3 flat = new Vector3(direction.x, 0f, direction.z);
                        flat = flat.sqrMagnitude > 0.01f ? flat.normalized : Random.insideUnitSphere.normalized;
                        float hSpd = combatant.isPlayer ? Mathf.Lerp(12f, 26f, scale) : Mathf.Lerp(7f, 20f, scale);
                        float vSpd = combatant.isPlayer ? Mathf.Lerp(8f, 15f, scale) : Mathf.Lerp(4f, 11f, scale);
                        launch.Launch(flat * hSpd + Vector3.up * vSpd);
                    }
                }
            }

            var part = col.GetComponentInParent<IDestructible>();
            if (part != null && damagedParts.Add(part))
                part.TakeDamage(amount * 0.65f, DestructiblePart.SafeClosestPoint(col, position), direction);

            var body = col.attachedRigidbody;
            if (body != null && !body.isKinematic && bodies.Add(body))
                body.AddExplosionForce(damage * 2.2f, position, blastRadius, 0.35f, ForceMode.Impulse);
        }
    }

    bool HasBlastLine(Vector3 origin, Vector3 target, Transform targetRoot)
    {
        Vector3 delta = target - origin;
        if (delta.sqrMagnitude < 0.001f) return true;
        var hits = Physics.RaycastAll(origin, delta.normalized, delta.magnitude, hitMask, QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
        {
            if (hit.collider.transform.IsChildOf(targetRoot)) continue;
            if (shooter != null && hit.collider.transform.IsChildOf(shooter.transform)) continue;
            return false;
        }
        return true;
    }

    static void PlayExplosion(Vector3 position, float volume)
    {
        var library = Resources.Load<WeaponAudioLibrary>("WeaponAudioLibrary");
        if (library == null || library.explosion == null) return;
        AudioSource.PlayClipAtPoint(library.explosion, position, volume);
    }

    static void CreateSmoke(Vector3 position)
    {
        var go = new GameObject("SmokeGrenade_Cloud");
        go.transform.position = position + Vector3.up * 0.35f;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 2.2f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(9f, 13f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.85f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.25f, 2.5f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.62f, 0.67f, 0.64f, 0.62f), new Color(0.84f, 0.87f, 0.82f, 0.72f));
        main.maxParticles = 100;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.015f;
        var emission = ps.emission;
        emission.rateOverTime = 28f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.45f;
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = new Material(Shader.Find("Sprites/Default"));
        ps.Play();
        Object.Destroy(go, 15f);
    }

    static void CreateFlash(Vector3 position)
    {
        var go = new GameObject("Flashbang_Burst");
        go.transform.position = position + Vector3.up * 0.15f;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.88f, 0.94f, 1f);
        light.intensity = 45f;
        light.range = 18f;
        light.shadows = LightShadows.None;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.12f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.07f);
        main.startColor = new Color(2.5f, 2.5f, 2.2f, 1f);
        main.maxParticles = 60;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 48) });
        emission.rateOverTime = 0f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.08f;
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = new Material(Shader.Find("Sprites/Default"));
        ps.Play();
        Object.Destroy(go, 0.5f);
    }
}
