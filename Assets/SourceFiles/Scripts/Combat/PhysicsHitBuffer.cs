using System;
using UnityEngine;

// Reused for sequential queries. Consume the span before the next cast.
// A full NonAlloc buffer may omit the nearest hit, so grow and retry.
internal sealed class PhysicsHitBuffer
{
    RaycastHit[] hits = new RaycastHit[16];

    public ReadOnlySpan<RaycastHit> Ray(Vector3 from, Vector3 direction, float distance, int mask)
    {
        while (true)
        {
            int count = Physics.RaycastNonAlloc(from, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) return hits.AsSpan(0, count);
            hits = new RaycastHit[hits.Length * 2];
        }
    }

    public ReadOnlySpan<RaycastHit> Sphere(Vector3 from, float radius, Vector3 direction, float distance, int mask)
    {
        while (true)
        {
            int count = Physics.SphereCastNonAlloc(from, radius, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) return hits.AsSpan(0, count);
            hits = new RaycastHit[hits.Length * 2];
        }
    }
}
