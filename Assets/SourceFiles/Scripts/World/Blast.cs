using UnityEngine;

/// Area damage used by thrown and exploding vehicles: hurts characters, breaks destructibles, throws civilians and loose
/// rigidbodies, spawns the explosion effects and raises the alert.
public static class Blast
{
    static readonly Collider[] buffer = new Collider[192];
    static readonly System.Collections.Generic.HashSet<object> seen = new();

    public static void Explode(Vector3 point, float radius, float damage, Combatant instigator, Transform ignore = null, float alert = 80f)
    {
        BallisticVfxPool.SpawnDestructionBurst(point, Vector3.up, BallisticMaterialType.FuelDrum, Mathf.Clamp(radius * 0.18f, 0.5f, 1.2f));
        BallisticVfxPool.SpawnCollapseShockwave(point, Mathf.Clamp(radius * 0.35f, 1f, 3.2f));
        TacticalCharacterFx.NotifyExplosion(point, radius * 3f, Mathf.Clamp01(radius / 8f));
        if (alert > 0f) ZoneAlert.Report(point, alert);

        seen.Clear();
        int n = Physics.OverlapSphereNonAlloc(point, radius, buffer, ~(1 << 2), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var col = buffer[i];
            if (col == null || (ignore != null && col.transform.IsChildOf(ignore))) continue;
            Vector3 closest = DestructiblePart.SafeClosestPoint(col, point);
            Vector3 to = closest - point; float d = to.magnitude;
            Vector3 dir = d > 0.01f ? to / d : Vector3.up;
            float fall = 1f - Mathf.SmoothStep(0f, 1f, d / radius);

            var victim = col.GetComponentInParent<Combatant>();
            if (victim != null)
            {
                if (victim == instigator || !seen.Add(victim)) continue;
                float before = victim.health;
                if (victim.Alive) victim.TakeExplosiveDamage(damage * fall, instigator, victim.AimPoint.position, dir);
                if (victim.health >= before) continue;
                var launch = victim.GetComponent<ILaunchable>();
                if (launch != null)
                {
                    Vector3 flat = new Vector3(dir.x, 0f, dir.z);
                    flat = flat.sqrMagnitude > 0.01f ? flat.normalized : Random.insideUnitSphere.normalized;
                    if (victim.HasRigArmor)
                        launch.Launch(flat * Mathf.Lerp(14f, 30f, fall) + Vector3.up * Mathf.Lerp(9f, 16f, fall));
                    else
                        launch.Launch(flat * Mathf.Lerp(8f, 24f, fall) + Vector3.up * Mathf.Lerp(5f, 13f, fall));
                }
                continue;
            }
            var part = col.GetComponentInParent<IDestructible>();
            if (part != null && seen.Add(part)) part.TakeDamage(damage * fall, closest, dir);
            var rb = col.attachedRigidbody;
            if (rb != null && !rb.isKinematic && seen.Add(rb)) rb.AddExplosionForce(damage * 6f * fall, point, radius, 0.5f, ForceMode.Impulse);
        }
        CivilianAgent.BroadcastPanic(point, radius * 5f);
    }
}
