using UnityEngine;

public enum HitZone { Body, Head, Limb }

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
    public HitZone LastHitZone { get; private set; }
    public float LastDamage { get; private set; }
    public Vector3 LastHitPoint { get; private set; }
    public Vector3 LastHitDirection { get; private set; }
    public bool LastHitFatal { get; private set; }
    public bool LastHitWasHeadshot => LastHitZone == HitZone.Head;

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
        TakeDamage(amount, from, Vector3.zero, Vector3.zero);
    }

    public void TakeDamage(float amount, Combatant from, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (!Alive) return;

        HitZone zone = HitZone.Body;
        float multiplier = 1f;
        if (hitPoint.sqrMagnitude > 0.0001f)
        {
            var cc = GetComponent<CharacterController>();
            float height = cc != null ? cc.height : 1.80f;
            float localY = transform.InverseTransformPoint(hitPoint).y;
            if (localY >= height * 0.84f)
            {
                zone = HitZone.Head;
                multiplier = 1.5f;
            }
            else if (localY <= height * 0.55f)
            {
                zone = HitZone.Limb;
                multiplier = 0.55f;
            }
        }

        LastHitZone = zone;
        LastHitPoint = hitPoint;
        LastHitDirection = hitDirection.sqrMagnitude > 0.001f ? hitDirection.normalized : transform.forward;
        LastDamage = amount * multiplier;
        LastHitFatal = false;

        health -= LastDamage;
        if (health > 0f)
        {
            GetComponentInChildren<TacticalCharacterAnimation>(true)?.Hit(LastHitDirection, zone);
            if (isPlayer)
            {
                var cam = Camera.main;
                if (cam != null) cam.GetComponent<OverShoulderCamera>()?.AddShake(0.45f);
            }
            return;
        }

        health = 0f;
        LastHitFatal = true;
        var anim = GetComponentInChildren<TacticalCharacterAnimation>(true);
        if (anim != null) anim.Die(LastHitDirection, zone);
        deaths++;
        if (from != null && from != this) from.kills++;
        if (match != null) match.OnKilled(this, from);
    }
}
