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

/// Shared raycast + light-vs-thick bullet penetration solver used by PlayerCombat and BotBrain.
public static class BallisticsHelper
{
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
        bool allowExitDeflection = true)
    {
        var result = new BallisticShotResult
        {
            endPoint = origin + direction.normalized * maxRange,
            records = new List<BallisticHitRecord>(4)
        };

        Vector3 curOrigin = origin;
        Vector3 curDir = direction.normalized;
        float remainingRange = maxRange;
        float curDamage = baseDamage;
        float curPower = penetrationPower;
        var visitedColliders = new HashSet<Collider>();

        for (int step = 0; step < MaxPenetrationSteps && remainingRange > 0.05f && curDamage > 1f; step++)
        {
            var hits = Physics.RaycastAll(curOrigin, curDir, remainingRange, hitMask, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0) break;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            bool foundHit = false;
            RaycastHit hit = default;
            for (int i = 0; i < hits.Length; i++)
            {
                var c = hits[i].collider;
                if (c == null || c.gameObject.layer == 2) continue; // Ignore Raycast (brass shells, debris, VFX)
                if (visitedColliders.Contains(c)) continue;
                if (shooter != null && c.transform.root == shooter.transform.root) continue;
                hit = hits[i];
                foundHit = true;
                break;
            }
            if (!foundHit) break;

            visitedColliders.Add(hit.collider);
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
                    victim.TakeDamage(curDamage, shooter, hit.point, curDir);
                    result.hitCombatant = true;
                    result.hitWasKill = victim.LastHitFatal;
                    result.hitWasHeadshot = victim.LastHitWasHeadshot;
                    result.combatantDamageDealt = victim.LastDamage;
                }
                else
                {
                    victim.GetComponent<TacticalPhysicalBody>()?.ApplyPostMortemBulletForce(hit.point, curDir, propImpulse * 1.8f);
                }

                BallisticVfxPool.SpawnCombatantImpact(hit.point, hit.normal, result.hitWasHeadshot);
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
            var destructible = hit.collider.GetComponentInParent<DestructiblePart>();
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
