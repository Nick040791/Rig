using UnityEngine;

/// Keeps a few helicopters in the sky: an attack helicopter and a heavy flyer on patrol, plus (when the alert is hostile)
/// a transport that drops soldiers and a second attack helicopter. Destroyed ones are replaced after a cooldown.
public class AirTraffic : MonoBehaviour
{
    public HelicopterAgent attackPrefab, transportPrefab, heavyPrefab;
    public float respawnCooldown = 40f, spawnDistance = 330f;
    float tick, nextAttack, nextHeavy, nextTransport, nextSecond;
    public static int Live { get; private set; }

    void Update()
    {
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = 0.7f;
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 focus = cam.transform.position;
        bool hostile = ZoneAlert.Hostile;

        int attack = 0, transport = 0, heavy = 0;
        foreach (var h in HelicopterAgent.All)
        {
            if (h == null || h.mode == HelicopterAgent.Mode.Wreck || h.mode == HelicopterAgent.Mode.Crash) continue;
            if (h.role == HelicopterAgent.Role.Attack) attack++; else if (h.role == HelicopterAgent.Role.Transport) transport++; else heavy++;
            if ((h.transform.position - focus).magnitude > 600f && h.mode != HelicopterAgent.Mode.Attack) Destroy(h.gameObject);
        }
        Live = attack + transport + heavy;
        float now = Time.time;
        if (attackPrefab != null && attack < (hostile ? 2 : 1) && now >= (attack == 0 ? nextAttack : nextSecond)) { Spawn(attackPrefab, focus, 75f); if (attack == 0) nextAttack = now + respawnCooldown; else nextSecond = now + respawnCooldown; }
        if (heavyPrefab != null && heavy < 1 && now >= nextHeavy) { Spawn(heavyPrefab, focus, 110f); nextHeavy = now + respawnCooldown * 1.5f; }
        if (transportPrefab != null && hostile && transport < 1 && now >= nextTransport) { Spawn(transportPrefab, focus, 95f); nextTransport = now + respawnCooldown * 1.5f; }
    }

    void Spawn(HelicopterAgent prefab, Vector3 focus, float altitude)
    {
        float a = Random.value * 6.28f;
        var pos = new Vector3(focus.x + Mathf.Cos(a) * spawnDistance, altitude, focus.z + Mathf.Sin(a) * spawnDistance);
        var h = Instantiate(prefab, pos, Quaternion.identity);
        h.patrolAltitude = altitude;
        h.StartAt(pos, Mathf.Atan2(focus.x - pos.x, focus.z - pos.z) * Mathf.Rad2Deg);
    }
}
