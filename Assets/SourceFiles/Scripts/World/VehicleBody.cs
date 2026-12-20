using System.Collections.Generic;
using UnityEngine;

/// Shared behaviour of every Zone 1 vehicle: lane driving, wheel spin, health, being picked up and thrown by the player
/// (thrown vehicles explode on impact with massive area damage) and wrecking. Subclasses decide how to drive.
[RequireComponent(typeof(Rigidbody))]
public abstract class VehicleBody : MonoBehaviour, IDestructible
{
    public static readonly List<VehicleBody> All = new();

    public enum Mode { Drive, Held, Thrown, Wreck }
    public Mode mode = Mode.Drive;

    public float maxHealth = 250f;
    public float health;
    [Tooltip("Can the player pick this vehicle up and throw it?")]
    public bool liftable = true;
    public float laneOffset = 4.5f;
    public float length = 4.5f;
    public float impactRadius = 6f;

    public Transform[] wheels;
    public float wheelRadius = 0.4f;
    public Vector3 wheelAxis = Vector3.right;

    [HideInInspector] public GameObject sourcePrefab;
    [HideInInspector] public Rigidbody rb;
    protected readonly LaneDriver driver = new();
    protected float speed;
    Collider[] cols;
    Renderer[] renderers;
    Quaternion[] wheelBase;
    float wheelAngle;
    Transform holdAnchor;
    Combatant thrower;
    float modeTime, wreckLife;
    bool awake;
    static MaterialPropertyBlock burnt;     // created lazily: static initialisers must not touch Unity APIs (the asset indexer builds this type off the main thread)

    public Combatant Thrower => thrower;
    // Cached in body space so wheel spin, steering and turret rotation cannot perturb tracking.
    Vector3 bodyCentre;
    public Vector3 BodyPoint => transform.TransformPoint(bodyCentre);
    public bool Targetable => gameObject.activeInHierarchy && mode == Mode.Drive && health > 0f;
    public float Speed => speed;
    public bool Grabbable => liftable && mode == Mode.Drive;

    public void Init()
    {
        if (awake) return;
        awake = true;
        rb = GetComponent<Rigidbody>();
        cols = GetComponentsInChildren<Collider>(true);
        float largest = 0f;
        bodyCentre = Vector3.up;
        foreach (var col in cols)
        {
            if (col.isTrigger) continue;
            var size = col.bounds.size;
            float volume = size.x * size.y * size.z;
            if (volume <= largest) continue;
            largest = volume;
            bodyCentre = col is BoxCollider box
                ? transform.InverseTransformPoint(box.transform.TransformPoint(box.center))
                : transform.InverseTransformPoint(col.bounds.center);
        }
        renderers = GetComponentsInChildren<Renderer>(true);
        if (wheels != null)
        {
            wheelBase = new Quaternion[wheels.Length];
            for (int i = 0; i < wheels.Length; i++) wheelBase[i] = wheels[i] != null ? wheels[i].localRotation : Quaternion.identity;
        }
        driver.laneOffset = laneOffset;
        driver.turnRadius = Mathf.Clamp(length * 0.85f, 4f, 9f);
        health = maxHealth;
    }

    protected virtual void Awake() { Init(); }
    protected virtual void OnEnable() { All.Add(this); }
    protected virtual void OnDisable() { All.Remove(this); }

    /// (Re)start driving on an edge of the street grid.
    public virtual void ResetOnRoad(Vector2Int from, Vector2Int heading, float along)
    {
        Init();
        gameObject.SetActive(false);
        mode = Mode.Drive; health = maxHealth; speed = 0f; thrower = null;
        rb.isKinematic = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
        foreach (var c in cols) c.enabled = true;
        foreach (var r in renderers) r.SetPropertyBlock(null);
        driver.laneOffset = laneOffset;
        driver.Place(transform, from, heading, along);
        gameObject.SetActive(true);
    }

    // ------------------------------------------------------------------ per-frame
    protected virtual void Update()
    {
        float dt = Time.deltaTime;
        modeTime += dt;
        switch (mode)
        {
            case Mode.Drive: DriveUpdate(dt); SpinWheels(speed, dt); break;
            case Mode.Held: SpinWheels(0f, dt); break;
            case Mode.Thrown:
                if (modeTime > 8f || (modeTime > 1.2f && rb.linearVelocity.sqrMagnitude < 1f)) Wreck();
                break;
            case Mode.Wreck:
                wreckLife -= dt;
                if (wreckLife <= 0f) TrafficManager.Release(this);
                break;
        }
    }

    void LateUpdate()
    {
        if (mode != Mode.Held || holdAnchor == null) return;
        Vector3 target = holdAnchor.position;
        transform.position = Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-14f * Time.deltaTime));
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, holdAnchor.eulerAngles.y, 0f), 1f - Mathf.Exp(-8f * Time.deltaTime));
    }

    protected abstract void DriveUpdate(float dt);

    // ------------------------------------------------------------------ collision probe ahead
    static readonly RaycastHit[] probeHits = new RaycastHit[8];
    float probeTimer, probeDist = float.MaxValue, ghostUntil, stuckTime;
    static readonly float[] probeOffsets = { 0f, -1f, 1f };

    /// Distance to the nearest vehicle or character in front within `reach` (cached, refreshed every 0.15 s).
    protected float Ahead(float reach, float dt)
    {
        if (Time.time < ghostUntil) return float.MaxValue;
        probeTimer -= dt;
        if (probeTimer <= 0f)
        {
            probeTimer = 0.15f;
            probeDist = float.MaxValue;
            Vector3 fwd = transform.forward, right = transform.right;
            for (int k = 0; k < probeOffsets.Length; k++)
            {
                Vector3 o = transform.position + Vector3.up * 0.9f + fwd * (length * 0.5f) + right * probeOffsets[k];
                int n = Physics.RaycastNonAlloc(o, fwd, probeHits, reach, ~(1 << 2), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var h = probeHits[i];
                    if (h.collider.transform.IsChildOf(transform) || h.distance >= probeDist) continue;
                    if (h.collider.GetComponentInParent<VehicleBody>() != null || h.collider.GetComponentInParent<Combatant>() != null) probeDist = h.distance;
                }
            }
        }
        return probeDist;
    }

    /// Speed control shared by cars and military vehicles: brake for what is ahead, slow in corners, never deadlock.
    protected void Cruise(float cruiseSpeed, float dt, bool brakeForPlayer = true)
    {
        float reach = Mathf.Max(7f, speed * 1.4f + 5f);
        float ahead = Ahead(reach, dt);
        float target = cruiseSpeed;
        if (ahead < reach) target = Mathf.Clamp01((ahead - 3.5f) / (reach - 3.5f)) * cruiseSpeed;
        if (target < 0.5f && speed < 0.5f) { stuckTime += dt; if (stuckTime > 3.5f) { ghostUntil = Time.time + 2.5f; stuckTime = 0f; } }
        else stuckTime = 0f;
        float turn = driver.Step(transform, speed, dt);
        target *= 1f - 0.55f * turn;
        speed = Mathf.MoveTowards(speed, target, (target > speed ? 5f : 14f) * dt);
    }

    void SpinWheels(float spd, float dt)
    {
        if (wheels == null || wheels.Length == 0 || Mathf.Abs(spd) < 0.05f) return;
        wheelAngle += spd / wheelRadius * Mathf.Rad2Deg * dt;
        wheelAngle %= 360f;
        for (int i = 0; i < wheels.Length; i++)
            if (wheels[i] != null) wheels[i].localRotation = wheelBase[i] * Quaternion.AngleAxis(wheelAngle, wheelAxis);
    }

    // ------------------------------------------------------------------ pick up / throw
    public void Grab(Transform anchor, Combatant who)
    {
        if (!Grabbable) return;
        mode = Mode.Held; modeTime = 0f; holdAnchor = anchor; thrower = who; speed = 0f;
        rb.isKinematic = true;
        foreach (var c in cols) c.enabled = false;           // never shove the player while carried
        ZoneAlert.Report(transform.position, 30f);
    }

    public void Throw(Vector3 velocity)
    {
        if (mode != Mode.Held) return;
        mode = Mode.Thrown; modeTime = 0f; holdAnchor = null;
        foreach (var c in cols) c.enabled = true;
        rb.isKinematic = false;
        rb.mass = Mathf.Max(rb.mass, 1500f);
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.linearVelocity = velocity;
        rb.angularVelocity = Random.onUnitSphere * 3f;
        ZoneAlert.Report(transform.position, 80f);
    }

    public void Drop() { if (mode == Mode.Held) { Throw(Vector3.zero); } }

    void OnCollisionEnter(Collision c)
    {
        if (mode != Mode.Thrown || modeTime < 0.12f) return;
        float rel = c.relativeVelocity.magnitude;
        if (rel < 6f) return;
        Vector3 p = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
        Blast.Explode(p, impactRadius + rel * 0.12f, 350f + rel * 45f, thrower, transform);
        health = 0f;
        Wreck();
    }

    // ------------------------------------------------------------------ damage
    public virtual void TakeDamage(float amount, Vector3 point, Vector3 direction)
    {
        if (mode == Mode.Wreck || amount <= 0f) return;
        health -= amount;
        OnHit(point);
        if (health <= 0f)
        {
            Blast.Explode(transform.position + Vector3.up, 5.5f, 200f, thrower, transform, 60f);
            if (rb.isKinematic && mode == Mode.Drive) { rb.isKinematic = false; rb.AddForce(Vector3.up * 5500f + Random.insideUnitSphere * 1500f, ForceMode.Impulse); rb.AddTorque(Random.onUnitSphere * 3000f, ForceMode.Impulse); }
            Wreck();
        }
    }

    protected virtual void OnHit(Vector3 point) { }

    public void Wreck()
    {
        if (mode == Mode.Wreck) return;
        mode = Mode.Wreck; wreckLife = 7f; speed = 0f;
        burnt ??= new MaterialPropertyBlock();
        burnt.SetColor("_BaseColor", new Color(0.12f, 0.11f, 0.1f));
        foreach (var r in renderers) r.SetPropertyBlock(burnt);
        OnWrecked();
    }

    protected virtual void OnWrecked() { }
}
