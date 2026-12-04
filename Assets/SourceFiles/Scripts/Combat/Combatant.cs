using UnityEngine;

/// Everything that can fight: health, kills, deaths, respawn state.
public class Combatant : MonoBehaviour
{
    public string displayName = "INSURGENT";
    public bool isPlayer;

    public float maxHealth = 100f;
    public float health = 100f;

    public int kills;
    public int deaths;

    public bool Alive => health > 0f;

    [HideInInspector] public MatchManager match;
    [HideInInspector] public Vector3 spawnPos;

    public Transform AimPoint
    {
        get
        {
            if (aimPoint != null) return aimPoint;
            var t = transform.Find("AimPoint");
            if (t == null)
            {
                var go = new GameObject("AimPoint");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, isPlayer ? 1.4f : 1.5f, 0f);
                t = go.transform;
            }
            aimPoint = t;
            return aimPoint;
        }
    }
    Transform aimPoint;

    public void ResetState(Vector3 pos)
    {
        health = maxHealth;
        transform.position = pos;
        gameObject.SetActive(true);
    }

    public void TakeDamage(float amount, Combatant from)
    {
        if (!Alive) return;
        health -= amount;
        if (health > 0f) return;

        health = 0f;
        deaths++;
        if (from != null && from != this) from.kills++;
        if (match != null) match.OnKilled(this, from);
    }
}
