using System.Collections.Generic;
using UnityEngine;

public struct BallisticHitRecord
{
    public Collider collider;
    public BallisticMaterialType material;
    public Vector3 entryPoint;
    public Vector3 exitPoint;
    public Vector3 normal;
    public float damageAtHit;
    public bool penetrated;
    public bool wasIndestructible;
    public bool hitCombatant;
}

public struct BallisticShotResult
{
    public Vector3 endPoint;
    public bool hitAnything;
    public bool hitCombatant;
    public bool hitFlesh;
    public bool hitWasKill;
    public bool hitWasHeadshot;
    public float combatantDamageDealt;
    public int penetrationCount;
    public bool stoppedByThickCover;
    public BallisticMaterialType stopMaterial;
    public Collider finalCollider;
    public List<BallisticHitRecord> records;
}

/// Result of BallisticsHelper.SolveLead.
public struct LeadSolution
{
    public bool valid;          // false when the target is out of reach; direction is then the best-effort aim
    public Vector3 direction;   // unit launch direction
    public Vector3 intercept;   // where the target is predicted to be when the projectile arrives
    public float flightTime;    // seconds
}

/// Shared raycast + light-vs-thick bullet penetration solver used by PlayerCombat and BotBrain.
public static class BallisticsHelper
{
    /// Automatic projectile lead (spec 2.2: the MSP Rig smart-link optics lead non-homing projectiles).
    /// Solves for the launch direction that meets a target moving with constant velocity.
    /// gravity is the downward acceleration applied to the projectile (0 for rockets, 9.81 for lobbed ordnance).
    public static LeadSolution SolveLead(Vector3 origin, Vector3 targetPos, Vector3 targetVelocity, float speed, float gravity)
    {
        var result = new LeadSolution { direction = (targetPos - origin).sqrMagnitude > 1e-6f ? (targetPos - origin).normalized : Vector3.forward, intercept = targetPos };
        if (speed < 0.01f) return result;
        Vector3 d = targetPos - origin;

        if (gravity < 0.01f)
        {
            // |d + v t| = s t  ->  (v.v - s^2) t^2 + 2 (d.v) t + d.d = 0
            float a = Vector3.Dot(targetVelocity, targetVelocity) - speed * speed;
            float b = 2f * Vector3.Dot(d, targetVelocity);
            float c = Vector3.Dot(d, d);
            float t;
            if (Mathf.Abs(a) < 1e-4f) t = Mathf.Abs(b) > 1e-6f ? -c / b : -1f;
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc < 0f) return result;
                float sq = Mathf.Sqrt(disc);
                float t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
                t = float.MaxValue;
                if (t1 > 0f) t = Mathf.Min(t, t1);
                if (t2 > 0f) t = Mathf.Min(t, t2);
                if (t == float.MaxValue) t = -1f;
            }
            if (t <= 0f) return result;
            Vector3 hit = targetPos + targetVelocity * t;
            result.valid = true;
            result.flightTime = t;
            result.intercept = hit;
            result.direction = (hit - origin).normalized;
            return result;
        }

        // Lobbed: fixed-point iteration on flight time. Each pass aims the low arc at the predicted position.
        float time = d.magnitude / speed;
        Vector3 aim = targetPos;
        Vector3 dirOut = result.direction;
        bool reached = false;
        for (int i = 0; i < 8; i++)
        {
            aim = targetPos + targetVelocity * time;
            reached = SolveArc(origin, aim, speed, gravity, out dirOut, out float arcTime);
            if (Mathf.Abs(arcTime - time) < 1e-3f) { time = arcTime; break; }
            time = arcTime;
        }
        result.valid = reached;
        result.direction = dirOut;
        result.intercept = aim;
        result.flightTime = time;
        return result;
    }

    /// Low-arc launch direction that reaches `target` at the given speed under constant gravity. Falls back to the
    /// 45 degree maximum-range arc when the point is out of range.
    public static bool SolveArc(Vector3 origin, Vector3 target, float speed, float gravity, out Vector3 direction, out float flightTime)
    {
        Vector3 d = target - origin;
        Vector3 flat = new Vector3(d.x, 0f, d.z);
        float dist = flat.magnitude;
        float h = d.y;
        Vector3 flatDir = dist > 1e-4f ? flat / dist : Vector3.forward;
        float v2 = speed * speed;
        float disc = v2 * v2 - gravity * (gravity * dist * dist + 2f * h * v2);
        float tan;
        bool reachable = disc >= 0f && dist > 1e-4f;
        if (!reachable) tan = 1f;
        else tan = (v2 - Mathf.Sqrt(disc)) / (gravity * dist);
        float theta = Mathf.Atan(tan);
        direction = (flatDir * Mathf.Cos(theta) + Vector3.up * Mathf.Sin(theta)).normalized;
        float horizontalSpeed = speed * Mathf.Cos(theta);
        flightTime = horizontalSpeed > 1e-3f ? dist / horizontalSpeed : 0f;
        return reachable;
    }

    static readonly PhysicsHitBuffer casts = new();

    const int MaxPenetrationSteps = 5;
    const float MaxExitProbeDist = 1.6f;

    public static BallisticShotResult FireBullet(
        Vector3 origin,
        Vector3 direction,
        float maxRange,
        float baseDamage,
        float penetrationPower,
        LayerMask hitMask,
        Combatant shooter,
        float envDamageScale = 0.4f,
        float propImpulse = 10f,
        bool allowExitDeflection = true,
        List<BallisticHitRecord> scratchRecords = null)
    {
        if (shooter != null && shooter.isPlayer) ZoneAlert.Report(origin, 35f);
        scratchRecords?.Clear();
        var result = new BallisticShotResult
        {
            endPoint = origin + direction.normalized * maxRange,
            records = scratchRecords ?? new List<BallisticHitRecord>(MaxPenetrationSteps)
        };

        Vector3 curOrigin = origin;
        Vector3 curDir = direction.normalized;
        float remainingRange = maxRange;
        float curDamage = baseDamage;
        float curPower = penetrationPower;


        for (int step = 0; step < MaxPenetrationSteps && remainingRange > 0.05f && curDamage > 1f; step++)
        {
            var hits = casts.Ray(curOrigin, curDir, remainingRange, hitMask);
            if (hits.IsEmpty) break;

            bool foundHit = false;
            RaycastHit hit = default;
            for (int i = 0; i < hits.Length; i++)
            {
                var c = hits[i].collider;
                if (c == null || c.gameObject.layer == 2) continue; // Ignore Raycast (brass shells, debris, VFX)
                if (foundHit && hits[i].distance >= hit.distance) continue;
                bool visited = false;
                foreach (var record in result.records)
                    if (record.collider == c) { visited = true; break; }
                if (visited) continue;
                if (shooter != null && c.transform.IsChildOf(shooter.transform)) continue;
                hit = hits[i];
                foundHit = true;
            }
            if (!foundHit) break;

            result.hitAnything = true;
            result.endPoint = hit.point;
            result.finalCollider = hit.collider;
            remainingRange -= hit.distance;

            // 1. Combatant hit?
            var victim = hit.collider.GetComponentInParent<Combatant>();
            if (victim != null && victim != shooter)
            {
                result.hitFlesh = true;
                if (victim.Alive)
                {
                    victim.TakeDamage(curDamage, shooter, hit.point, curDir, hit.normal);
                    result.hitCombatant = true;
                    result.hitWasKill = victim.LastHitFatal;
                    result.hitWasHeadshot = victim.LastHitWasHeadshot;
                    result.combatantDamageDealt = victim.LastDamage;
                }
                else
                {
                    victim.GetComponent<TacticalPhysicalBody>()?.ApplyPostMortemBulletForce(hit.point, curDir, propImpulse * 1.8f);
                    BallisticVfxPool.SpawnCombatantImpact(hit.point, hit.normal);
                }
                SurfaceImpactAudio.Play(hit.point, hit.collider, true);
                result.records.Add(new BallisticHitRecord
                {
                    collider = hit.collider,
                    material = BallisticMaterialType.Concrete,
                    entryPoint = hit.point,
                    exitPoint = hit.point,
                    normal = hit.normal,
                    damageAtHit = curDamage,
                    penetrated = false,
                    hitCombatant = true
                });
                break;
            }

            // 2. Environment / prop hit
            var surf = BallisticSurface.Resolve(hit.collider);
            BallisticMaterialType matType = surf != null ? surf.materialType : BallisticSurface.InferMaterial(hit.collider);
            var profile = BallisticProfiles.Get(matType);
            bool isIndestructible = surf != null && surf.isIndestructible;
            bool canPenetrate = surf != null ? surf.CanPenetrate : (!isIndestructible && profile.penetrable);

            // Surface entry VFX + decal + impact audio
            BallisticVfxPool.SpawnImpact(hit.point, hit.normal, matType, isExit: false, hitTransform: hit.collider != null ? hit.collider.transform : null);
            SurfaceImpactAudio.Play(hit.point, hit.collider, false);

            // Apply damage to destructible part ONLY if not indestructible
            var destructible = hit.collider.GetComponentInParent<IDestructible>();
            if (destructible != null && !isIndestructible)
            {
                destructible.TakeDamage(curDamage * envDamageScale, hit.point, curDir);
            }
            else if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
            {
                hit.rigidbody.AddForceAtPosition(curDir * propImpulse, hit.point, ForceMode.Impulse);
            }

            // 3. Check light-vs-thick penetration
            if (!canPenetrate || curPower < profile.penetrationCost)
            {
                result.stoppedByThickCover = !canPenetrate;
                result.stopMaterial = matType;
                result.records.Add(new BallisticHitRecord
                {
                    collider = hit.collider,
                    material = matType,
                    entryPoint = hit.point,
                    exitPoint = hit.point,
                    normal = hit.normal,
                    damageAtHit = curDamage,
                    penetrated = false,
                    wasIndestructible = isIndestructible,
                    hitCombatant = false
                });
                break;
            }

            // Bullet penetrates this light material! Find exit point on the far side of the collider.
            Vector3 exitPoint = FindExitPoint(hit.collider, hit.point, curDir, surf != null ? surf.thicknessMeters : 0.25f);
            float travelThrough = Vector3.Distance(hit.point, exitPoint);

            // Spawn exit VFX + exit mark emerging from the back face along the bullet's travel direction
            BallisticVfxPool.SpawnImpact(exitPoint, curDir, matType, isExit: true, hitTransform: hit.collider != null ? hit.collider.transform : null);

            result.records.Add(new BallisticHitRecord
            {
                collider = hit.collider,
                material = matType,
                entryPoint = hit.point,
                exitPoint = exitPoint,
                normal = hit.normal,
                damageAtHit = curDamage,
                penetrated = true,
                wasIndestructible = false,
                hitCombatant = false
            });

            result.penetrationCount++;
            curPower -= profile.penetrationCost;
            curDamage *= profile.damageRetention;
            remainingRange -= (travelThrough + 0.03f);

            if (allowExitDeflection && profile.exitSpreadDeg > 0.01f)
            {
                Quaternion defl = Quaternion.Euler(
                    Random.Range(-profile.exitSpreadDeg, profile.exitSpreadDeg),
                    Random.Range(-profile.exitSpreadDeg, profile.exitSpreadDeg),
                    0f);
                curDir = (Quaternion.LookRotation(curDir) * defl) * Vector3.forward;
            }

            curOrigin = exitPoint + curDir * 0.025f;
            result.endPoint = curOrigin + curDir * Mathf.Max(0f, remainingRange);
        }

        return result;
    }

    static Vector3 FindExitPoint(Collider col, Vector3 entryPoint, Vector3 dir, float fallbackThickness)
    {
        if (col == null) return entryPoint + dir * Mathf.Max(0.05f, fallbackThickness);
        // Reverse-cast from beyond the collider back toward entryPoint against this exact collider
        float probe = Mathf.Clamp(col.bounds.size.magnitude + 0.15f, 0.2f, MaxExitProbeDist);
        Vector3 backStart = entryPoint + dir * probe;
        var ray = new Ray(backStart, -dir);
        if (col.Raycast(ray, out var backHit, probe + 0.05f))
            return backHit.point;
        return entryPoint + dir * Mathf.Clamp(fallbackThickness, 0.04f, 0.55f);
    }
}
