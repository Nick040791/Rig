using System.Collections;
using UnityEngine;

/// Military vehicle (Hummer, APC, tank). Patrols the street grid slowly; once the alert level is hostile it hunts the player
/// along the streets, keeps chasing while the player runs, and opens fire when it has a line of sight.
public class MilitaryVehicle : VehicleBody
{
    public enum Weapon { MachineGun, Cannon }
    public Weapon weapon = Weapon.MachineGun;
    public Transform turret;          // yaw-rotates toward the target (tank turret / roof gun)
    public Transform muzzle;
    public float patrolSpeed = 6f, pursueSpeed = 13f;
    public float engageRange = 60f, holdDistance = 24f, loseTrackRange = 380f;
    public float bulletDamage = 7f;
    public float turretDegPerSec = 110f;
    [Tooltip("Soldiers carried; they dismount when the vehicle engages the player.")] public int cargo;
    public int CargoLeft { get; private set; }

    float nextFire;
    float provokedUntil;
    bool firing;
    Combatant target;
    public bool Pursuing { get; private set; }
    public bool Engaging { get; private set; }
    public int ShotsFired { get; private set; }
    static readonly RaycastHit[] losHits = new RaycastHit[8];

    public override void ResetOnRoad(Vector2Int from, Vector2Int heading, float along)
    {
        base.ResetOnRoad(from, heading, along);
        speed = patrolSpeed;
        Pursuing = Engaging = firing = false; provokedUntil = 0f; ShotsFired = 0; CargoLeft = cargo;
        nextFire = Time.time + 1f;
        driver.chooser = StreetGrid.RandomHeading;
    }

    protected override void OnHit(Vector3 point) { provokedUntil = Time.time + 30f; ZoneAlert.Report(point, 35f); }

    bool Hostile => ZoneAlert.Hostile || Time.time < provokedUntil;

    protected override void DriveUpdate(float dt)
    {
        target = ZoneAlert.Player;
        Vector3 tp = target != null ? target.transform.position : Vector3.zero;
        float dist = target != null ? Vector3.Distance(transform.position, tp) : float.MaxValue;
        bool hunting = Hostile && target != null && target.Alive && dist < loseTrackRange;
        Pursuing = hunting; Engaging = false;

        if (!hunting)
        {
            driver.chooser = StreetGrid.RandomHeading;
            Cruise(patrolSpeed, dt);
            AimTurret(transform.forward, dt);
            return;
        }

        Vector3 aim = target.AimPoint.position;
        Vector3 from = muzzle != null ? muzzle.position : transform.position + Vector3.up * 2f;
        bool los = dist < engageRange * 1.5f && Visible(from, aim);
        if (los) ZoneAlert.Refresh(ZoneAlert.HostileLevel + 15f);       // as long as it can see you the hunt stays on

        Vector2Int goal = StreetGrid.NearestNode(tp);
        driver.chooser = (n, h) =>
        {
            var step = StreetGrid.StepToward(n, goal, h);
            if (step != Vector2Int.zero) return step;
            // already at the player's intersection: leave along the street that keeps closest to them
            Vector2Int best = h; float bestDot = float.MinValue;
            Vector3 np = StreetGrid.NodePos(n);
            foreach (var d in StreetGrid.Dirs)
            {
                if (d == -h || !StreetGrid.Valid(n + d)) continue;
                float dot = Vector3.Dot(StreetGrid.Dir(d), (tp - np).normalized);
                if (dot > bestDot) { bestDot = dot; best = d; }
            }
            return best;
        };

        bool inRange = los && dist < engageRange;
        float cruise = pursueSpeed;
        if (inRange && CargoLeft > 0)
        {
            SoldierManager.SpawnSquadAt(transform.position - transform.forward * (length * 0.5f + 2f), transform.forward, CargoLeft);
            CargoLeft = 0;
        }
        if (inRange) { Engaging = true; cruise = dist > holdDistance ? pursueSpeed * 0.4f : 0f; }
        Cruise(cruise, dt);

        Vector3 flat = aim - transform.position; flat.y = 0f;
        AimTurret(flat.sqrMagnitude > 0.01f ? flat.normalized : transform.forward, dt);
        if (inRange && !firing && Time.time >= nextFire) StartCoroutine(Attack(aim));
    }

    bool Visible(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from; float len = d.magnitude;
        int n = Physics.RaycastNonAlloc(from, d / len, losHits, len, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue; bool blocked = false;
        for (int i = 0; i < n; i++)
        {
            var h = losHits[i];
            if (h.collider.transform.IsChildOf(transform) || h.collider.GetComponentInParent<Combatant>() != null) continue;
            if (h.distance < nearest) { nearest = h.distance; blocked = true; }
        }
        return !blocked;
    }

    void AimTurret(Vector3 flatDir, float dt)
    {
        if (turret == null) return;
        var want = Quaternion.LookRotation(flatDir, Vector3.up);
        turret.rotation = Quaternion.RotateTowards(turret.rotation, want, turretDegPerSec * dt);
    }

    IEnumerator Attack(Vector3 aim)
    {
        firing = true;
        int shots = weapon == Weapon.MachineGun ? 9 : 1;
        for (int i = 0; i < shots && mode == Mode.Drive; i++)
        {
            if (target == null || !target.Alive) break;
            Shoot(target.AimPoint.position);
            yield return new WaitForSeconds(weapon == Weapon.MachineGun ? 0.075f : 0.1f);
        }
        nextFire = Time.time + (weapon == Weapon.MachineGun ? Random.Range(1.2f, 2.0f) : Random.Range(3.4f, 4.4f));
        firing = false;
    }

    void Shoot(Vector3 aim)
    {
        Vector3 origin = muzzle != null ? muzzle.position : transform.position + Vector3.up * 2f + transform.forward * 2f;
        Vector3 dir = (aim - origin).normalized;
        float dist = Vector3.Distance(origin, aim);
        float spread = weapon == Weapon.MachineGun ? 0.02f + dist * 0.0007f : 0.006f;
        dir = (dir + Random.insideUnitSphere * spread).normalized;
        if (weapon == Weapon.Cannon)
        {
            PlayerCombatProjectile.Ordnance(transform, target, origin, dir, false);
            BallisticVfxPool.SpawnMuzzleFlash(origin, dir, false);
            ShotsFired++;
            return;
        }
        float dmg = bulletDamage;
        var shot = BallisticsHelper.FireBullet(origin, dir, 140f, dmg, 0.4f, ~0, null, 1f, 8f, false);
        BallisticVfxPool.SpawnMuzzleFlash(origin, dir, false);
        BallisticVfxPool.SpawnTracer(origin, shot);
        ShotsFired++;
    }
}
