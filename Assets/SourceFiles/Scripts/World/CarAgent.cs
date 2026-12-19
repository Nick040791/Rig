using UnityEngine;

/// A civilian car doing laps of the street grid. Spawned, recycled and kept near the player by TrafficManager.
public class CarAgent : VehicleBody
{
    public Vector2 cruiseRange = new Vector2(10f, 18f);
    float cruise;

    public override void ResetOnRoad(Vector2Int from, Vector2Int heading, float along)
    {
        base.ResetOnRoad(from, heading, along);
        cruise = Random.Range(cruiseRange.x, cruiseRange.y);
        speed = cruise * 0.8f;
        driver.chooser = StreetGrid.RandomHeading;
    }

    protected override void DriveUpdate(float dt) => Cruise(cruise, dt);

    protected override void OnHit(Vector3 point) { cruise = Mathf.Min(cruiseRange.y + 6f, cruise * 1.25f); CivilianAgent.BroadcastPanic(transform.position, 20f); }
}
