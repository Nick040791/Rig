using UnityEngine;

/// Shared helpers for the Zone 1 hostile AI (soldiers, military vehicles, helicopters).
public static class CombatUtil
{
    static readonly RaycastHit[] hits = new RaycastHit[10];

    /// True when nothing solid (other than characters and `ignore`'s own colliders) lies between the two points.
    public static bool Visible(Vector3 from, Vector3 to, Transform ignore)
    {
        Vector3 d = to - from; float len = d.magnitude;
        if (len < 0.5f) return true;
        int n = Physics.RaycastNonAlloc(from, d / len, hits, len, ~(1 << 2), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if ((ignore != null && c.transform.IsChildOf(ignore)) || c.GetComponentInParent<Combatant>() != null) continue;
            return false;
        }
        return true;
    }

    /// Fires one hostile (non-player) bullet with the usual muzzle flash and tracer.
    public static BallisticShotResult Shoot(Vector3 origin, Vector3 aim, float damage, float spread, float range = 140f, float penetration = 0.4f)
    {
        Vector3 dir = (aim - origin).normalized;
        dir = (dir + Random.insideUnitSphere * spread).normalized;
        var shot = BallisticsHelper.FireBullet(origin, dir, range, damage, penetration, ~0, null, 1f, 8f, false);
        BallisticVfxPool.SpawnMuzzleFlash(origin, dir, false);
        BallisticVfxPool.SpawnTracer(origin, shot);
        return shot;
    }
}
