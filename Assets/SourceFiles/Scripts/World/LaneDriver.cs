using System;
using System.Collections.Generic;
using UnityEngine;

/// Follows the StreetGrid with right-hand traffic: plans a few waypoints per intersection (approach, corner, exit) and
/// steers toward them with a turn-rate limit proportional to speed. Not physics: it moves a transform.
public sealed class LaneDriver
{
    public Vector2Int node;                 // the intersection currently being approached
    public Vector2Int heading;              // unit grid heading along the current edge
    public float laneOffset = 4.5f;
    public float turnRadius = 7f;
    /// (intersection, heading on arrival) -> heading to leave with. Defaults to a random patrol.
    public Func<Vector2Int, Vector2Int, Vector2Int> chooser = StreetGrid.RandomHeading;
    readonly Queue<Vector3> waypoints = new();

    public bool HasTarget => waypoints.Count > 0;
    public Vector3 Target => waypoints.Count > 0 ? waypoints.Peek() : Vector3.zero;

    public void Place(Transform t, Vector2Int from, Vector2Int h, float along)
    {
        heading = h; node = from + h;
        waypoints.Clear();
        Vector3 pos = StreetGrid.NodePos(from) + StreetGrid.Dir(h) * along + StreetGrid.Right(h) * laneOffset;
        t.SetPositionAndRotation(pos, Quaternion.LookRotation(StreetGrid.Dir(h), Vector3.up));
    }

    /// Place at an arbitrary spot on the street (snapped to this driver's lane), travelling `h` toward intersection `next`.
    public void PlaceAt(Transform t, Vector3 pos, Vector2Int next, Vector2Int h)
    {
        heading = h; node = next;
        waypoints.Clear();
        Vector3 np = StreetGrid.NodePos(next), r = StreetGrid.Right(h) * laneOffset;
        if (h.x != 0) pos.z = np.z + r.z; else pos.x = np.x + r.x;
        pos.y = 0f;
        t.SetPositionAndRotation(pos, Quaternion.LookRotation(StreetGrid.Dir(h), Vector3.up));
    }

    void Plan(Vector3 from)
    {
        var h = heading; var n = node;
        var h2 = chooser(n, h);
        if (h2 == Vector2Int.zero || !StreetGrid.Valid(n + h2)) h2 = StreetGrid.RandomHeading(n, h);
        Vector3 np = StreetGrid.NodePos(n);
        Vector3 R = StreetGrid.Right(h) * laneOffset, R2 = StreetGrid.Right(h2) * laneOffset;
        Vector3 approach = np - StreetGrid.Dir(h) * 10f + R;
        if (Vector3.Dot(approach - from, StreetGrid.Dir(h)) > 0.5f) waypoints.Enqueue(approach);
        if (h2 == h) waypoints.Enqueue(np + StreetGrid.Dir(h) * 10f + R);
        else
        {
            // a smooth curve (quadratic Bezier) from the approach lane to the exit lane, steered through its sample points,
            // so a turn is an arc rather than a square corner the vehicle would orbit around
            Vector3 p0 = np - StreetGrid.Dir(h) * 10f + R, c = np + R + R2, p2 = np + StreetGrid.Dir(h2) * 10f + R2;
            for (int i = 1; i <= 3; i++)
            {
                float u = i * 0.25f, v = 1f - u;
                waypoints.Enqueue(v * v * p0 + 2f * u * v * c + u * u * p2);
            }
            waypoints.Enqueue(p2);
        }
        heading = h2; node = n + h2;
    }

    /// Advance one frame. `speed` is the current forward speed; returns how sharply the vehicle is turning (0-1) so the
    /// caller can slow down in corners.
    public float Step(Transform t, float speed, float dt)
    {
        if (waypoints.Count == 0) Plan(t.position);
        Vector3 pos = t.position;
        Vector3 to = Target - pos; to.y = 0f;
        float dist = to.magnitude;
        bool passed = waypoints.Count > 1 && dist < turnRadius * 3f && Vector3.Dot(to, t.forward) < 0f;   // already beyond it: never orbit a waypoint
        if ((dist < 2.5f || passed) && waypoints.Count > 0) { waypoints.Dequeue(); if (waypoints.Count == 0) Plan(pos); to = Target - pos; to.y = 0f; dist = to.magnitude; }
        if (dist < 0.01f) return 0f;
        Quaternion want = Quaternion.LookRotation(to / dist, Vector3.up);
        float degPerSec = Mathf.Rad2Deg * Mathf.Max(speed, 3f) / turnRadius;
        t.rotation = Quaternion.RotateTowards(t.rotation, want, degPerSec * dt);
        t.position = pos + t.forward * (speed * dt);
        return Mathf.Clamp01(Quaternion.Angle(t.rotation, want) / 60f);
    }
}
