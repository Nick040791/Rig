using UnityEngine;
using System.Collections.Generic;

/// Anything weapons can damage in the world (used by PlayerCombat/BotBrain/BallisticsHelper).
public interface IDestructible
{
    void TakeDamage(float amount, Vector3 point, Vector3 direction);
}

/// One chunk of a destructible environment object (see TestArenaBuilder).
/// Material-driven physics & VFX destruction:
/// - Wood: splinters into elongated wood planks/slats with directional velocity + spin + sawdust VFX.
/// - ThinMetal: sparks + tears into bent/flat metal panels with metallic bounce.
/// - FuelDrum: pressurized rupture with fiery flash + smoke + sparks + radial blast + bent hull shards.
/// - Concrete/Masonry: high HP, spalls heavy angular concrete chunks (low bounce) + dust plume + collapse.
/// - Sandbag: absorbs hits with sand puffs, bursts/slumps into low-bounce dirt/canvas clumps + sand cloud.
/// - Drywall: brittle shatter into thin plaster slabs + hanging white plaster dust cloud.
/// - Glass: crisp shatter into sharp translucent shards + glinting shard burst.
/// Indestructible surfaces (BallisticSurface.isIndestructible) are completely immune.
public class DestructiblePart : MonoBehaviour, IDestructible
{
    public string sourceName;
    public float maxHealth = 100f;
    public float health = 100f;
    public float mass = 5f;
    public bool isGrounded;
    public DestructiblePart[] supporters = new DestructiblePart[0];
    public DestructiblePart[] neighbors = new DestructiblePart[0];
    /// Optional per-structure support graph (Zone 1). When set, collapse checks only walk this group
    /// instead of the global registry, so cost does not scale with the number of structures in the world.
    public DestructibleGroup group;

    bool detached;
    bool exposedTinted;
    Color baseColor = Color.white;
    MaterialPropertyBlock tintBlock;
    BallisticSurface surface;

    static readonly List<DestructiblePart> registry = new List<DestructiblePart>();
    static int blastDepth;

    public bool Detached => detached;
    public BallisticMaterialType MaterialType => surface != null ? surface.materialType : BallisticSurface.InferMaterial(GetComponent<Collider>());

    // Collider.ClosestPoint only supports primitives and convex meshes; anything else falls back to its bounds.
    public static Vector3 SafeClosestPoint(Collider c, Vector3 point)
    {
        bool supported = c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex);
        return supported ? c.ClosestPoint(point) : c.bounds.ClosestPoint(point);
    }

    void Awake()
    {
        surface = GetComponent<BallisticSurface>();
        var r = GetComponent<Renderer>();
        if (r != null && r.sharedMaterial != null) baseColor = r.sharedMaterial.color;
        if (maxHealth > 0f && health <= 0f) health = maxHealth;
    }

    void OnEnable() { if (group == null && !registry.Contains(this)) registry.Add(this); }
    void OnDisable() { if (group == null) registry.Remove(this); }

    public void TakeDamage(float amount, Vector3 point, Vector3 direction)
    {
        if (surface != null && surface.isIndestructible) return;
        if (detached || health <= 0f || amount <= 0f) return;

        health -= amount;
        ApplyTint();
        if (health <= 0f)
        {
            BreakOff(point, direction);
        }
    }

    void BreakOff(Vector3 point, Vector3 direction)
    {
        var matType = MaterialType;
        var profile = BallisticProfiles.Get(matType);
        var r = GetComponent<Renderer>();
        Vector3 center = r != null ? r.bounds.center : transform.position;
        float radius = r != null ? Mathf.Clamp(r.bounds.extents.magnitude, 0.25f, 1.1f) : 0.45f;

        BallisticVfxPool.SpawnDestructionBurst(center, direction, matType, radius);

        if (SpawnMaterialDebris(point, direction, matType, profile))
        {
            detached = true;
            if (neighbors != null)
            {
                foreach (var n in neighbors)
                {
                    if (n != null && !n.detached) n.ApplyExposureTint();
                }
            }

            if (matType == BallisticMaterialType.FuelDrum)
                TriggerFuelDrumBlast(center, radius);

            CollapseUnsupported(direction * 0.25f, group);
            Destroy(gameObject);
        }
        else
        {
            Detach(direction * 1.4f + Vector3.up * 2.0f, true);
        }
    }

    void TriggerFuelDrumBlast(Vector3 center, float selfRadius)
    {
        if (blastDepth >= 2) return;
        blastDepth++;
        try
        {
            const float blastRadius = 4.5f;
            var cols = Physics.OverlapSphere(center, blastRadius, ~0, QueryTriggerInteraction.Ignore);
            var hitParts = new HashSet<DestructiblePart>();
            var hitBodies = new HashSet<Rigidbody>();
            var hitCombatants = new HashSet<Combatant>();
            foreach (var c in cols)
            {
                if (c == null || c.gameObject == gameObject) continue;
                var combatant = c.GetComponentInParent<Combatant>();
                if (combatant != null && hitCombatants.Add(combatant))
                {
                    Vector3 to = combatant.AimPoint.position - center;
                    float dist = to.magnitude;
                    float falloff = Mathf.Clamp01(1f - dist / blastRadius);
                    Vector3 dir = dist > 0.01f ? to / dist : Vector3.up;
                    if (combatant.Alive)
                        combatant.TakeExplosiveDamage(90f * falloff, null, combatant.AimPoint.position, dir);
                    var launch = combatant.GetComponent<ILaunchable>();
                    if (launch != null)
                    {
                        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
                        flat = flat.sqrMagnitude > 0.01f ? flat.normalized : Random.insideUnitSphere.normalized;
                        launch.Launch(flat * Mathf.Lerp(12f, 25f, falloff) + Vector3.up * Mathf.Lerp(8f, 14f, falloff));
                    }
                    continue;
                }
                var part = c.GetComponentInParent<DestructiblePart>();
                if (part != null && part != this && !part.detached && hitParts.Add(part))
                {
                    var psurf = part.GetComponent<BallisticSurface>();
                    if (psurf == null || !psurf.isIndestructible)
                    {
                        Vector3 to = part.transform.position - center;
                        float dist = to.magnitude;
                        float falloff = Mathf.Clamp01(1f - dist / 3.2f);
                        if (falloff > 0f)
                        {
                            Vector3 dir = dist > 0.01f ? to / dist : Vector3.up;
                            part.TakeDamage(55f * falloff, SafeClosestPoint(c, center), dir);
                        }
                    }
                }
                else if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic && hitBodies.Add(c.attachedRigidbody))
                {
                    c.attachedRigidbody.AddExplosionForce(16f, center, blastRadius, 0.8f, ForceMode.Impulse);
                }
            }
        }
        finally
        {
            blastDepth--;
        }
    }

    void Detach(Vector3 velocity, bool propagate)
    {
        if (detached) return;
        if (surface != null && surface.isIndestructible) return;
        detached = true;
        transform.SetParent(null, true);

        var matType = MaterialType;
        var profile = BallisticProfiles.Get(matType);
        var physMat = BallisticVfxPool.GetPhysicsMaterial(matType);

        var mc = GetComponent<MeshCollider>();
        if (mc != null)
        {
            mc.convex = true;
            mc.sharedMaterial = physMat;
        }
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.mass = Mathf.Max(0.4f, mass * profile.debrisMassScale);
        rb.linearDamping = profile.debrisLinearDamping;
        rb.angularDamping = profile.debrisAngularDamping;
        rb.linearVelocity = velocity;
        rb.angularVelocity = Random.insideUnitSphere * (profile.debrisSpinScale * 0.45f);

        // Register collapsed chunk with the capped DebrisFragment system so rubble cleans up cleanly
        var frag = GetComponent<DebrisFragment>();
        if (frag == null) frag = gameObject.AddComponent<DebrisFragment>();
        frag.Initialize(matType, profile.debrisShape, 12f, 2.5f);

        if (propagate) CollapseUnsupported(velocity * 0.25f, group);
    }

    static void CollapseUnsupported(Vector3 inheritVelocity, DestructibleGroup group = null)
    {
        IList<DestructiblePart> source = group != null ? (IList<DestructiblePart>)group.parts : registry;
        var reachable = new HashSet<DestructiblePart>();
        var stack = new Stack<DestructiblePart>();
        foreach (var p in source)
        {
            if (p != null && !p.detached && p.isGrounded && reachable.Add(p)) stack.Push(p);
        }
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (c.neighbors == null) continue;
            foreach (var n in c.neighbors)
            {
                if (n != null && !n.detached && reachable.Add(n)) stack.Push(n);
            }
        }
        var falling = new List<DestructiblePart>();
        foreach (var p in source)
        {
            if (p != null && !p.detached && !reachable.Contains(p)) falling.Add(p);
        }
        if (falling.Count > 0)
        {
            Vector3 avgPos = Vector3.zero;
            for (int i = 0; i < falling.Count; i++) avgPos += falling[i].transform.position;
            avgPos /= falling.Count;
            BallisticVfxPool.SpawnCollapseShockwave(avgPos, Mathf.Clamp(1.2f + falling.Count * 0.25f, 1.4f, 2.8f));
        }
        foreach (var p in falling) p.Detach(inheritVelocity + Vector3.down * 0.4f, false);
    }

    void ApplyTint()
    {
        var r = GetComponent<Renderer>();
        if (r == null) return;
        float f = maxHealth > 0f ? Mathf.Clamp01(health / maxHealth) : 1f;
        float m = f > 0.66f ? 1f : (f > 0.33f ? 0.88f : 0.74f);
        if (tintBlock == null) tintBlock = new MaterialPropertyBlock();
        tintBlock.SetColor("_BaseColor", new Color(baseColor.r * m, baseColor.g * m, baseColor.b * m, baseColor.a));
        r.SetPropertyBlock(tintBlock);
    }

    public void ApplyExposureTint()
    {
        if (exposedTinted || detached) return;
        exposedTinted = true;
        baseColor = new Color(baseColor.r * 0.82f, baseColor.g * 0.82f, baseColor.b * 0.82f, baseColor.a);
        ApplyTint();
    }

    bool SpawnMaterialDebris(Vector3 hitPoint, Vector3 hitDir, BallisticMaterialType matType, BallisticProfile profile)
    {
        var r = GetComponent<Renderer>();
        if (r == null) return false;
        var wb = r.bounds;
        Vector3 dir = hitDir.sqrMagnitude > 0.0001f ? hitDir.normalized : Vector3.forward;

        float vol = wb.size.x * wb.size.y * wb.size.z;
        int count = Mathf.Clamp(
            Mathf.RoundToInt(Mathf.Lerp(profile.minFragments, profile.maxFragments, Mathf.Clamp01(vol / 0.45f))),
            profile.minFragments,
            profile.maxFragments);

        Mesh sharedDebrisMesh = BallisticVfxPool.GetDebrisMesh(profile.debrisShape);
        PhysicsMaterial physMat = BallisticVfxPool.GetPhysicsMaterial(matType);
        Material visualMat = r.sharedMaterial;

        float baseDim = Mathf.Clamp(Mathf.Pow(Mathf.Max(vol, 0.008f), 1f / 3f), 0.18f, 0.75f);

        for (int i = 0; i < count; i++)
        {
            var go = new GameObject(name + "__" + profile.debrisShape + "_" + i);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = sharedDebrisMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = visualMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;

            Vector3 sc = ComputeDebrisScale(profile.debrisShape, wb.size, baseDim);
            Vector3 offset = new Vector3(
                Random.Range(-0.36f, 0.36f) * wb.size.x,
                Random.Range(-0.34f, 0.34f) * wb.size.y,
                Random.Range(-0.36f, 0.36f) * wb.size.z);
            Vector3 pos = wb.center + offset;
            pos.y = Mathf.Max(pos.y, sc.y * 0.5f + 0.03f);

            go.transform.position = pos;
            go.transform.rotation = profile.debrisShape == DebrisShapeKind.SandClump
                ? Quaternion.Euler(Random.Range(-18f, 18f), Random.Range(0f, 360f), Random.Range(-18f, 18f))
                : Random.rotation;
            go.transform.localScale = sc;

            // Simple box collider scaled to the shard (cheap CPU, no concave mesh cost)
            var bc = go.AddComponent<BoxCollider>();
            bc.sharedMaterial = physMat;
            bc.size = sharedDebrisMesh.bounds.size * 0.92f;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp((mass / count) * profile.debrisMassScale, 0.12f, 18f);
            rb.linearDamping = profile.debrisLinearDamping;
            rb.angularDamping = profile.debrisAngularDamping;
            rb.isKinematic = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            Vector3 outward = offset.sqrMagnitude > 0.002f ? offset.normalized : Random.onUnitSphere;
            Vector3 vel;
            if (matType == BallisticMaterialType.FuelDrum)
            {
                // Explosive radial blast outward + upward
                vel = outward * Random.Range(3.2f, 6.2f) + Vector3.up * Random.Range(2.4f, 5.2f) + dir * 1.0f;
            }
            else if (matType == BallisticMaterialType.Sandbag)
            {
                // Heavy low-energy slump downward & gently outward
                vel = new Vector3(outward.x * Random.Range(0.4f, 1.1f), Random.Range(0.15f, 0.55f), outward.z * Random.Range(0.4f, 1.1f)) + dir * 0.35f;
            }
            else
            {
                // Directional bullet momentum + radial scatter + lift scaled by material profile
                vel = (dir * Random.Range(1.2f, 2.5f) + outward * Random.Range(0.6f, 1.6f) + Vector3.up * Random.Range(0.6f, 1.5f)) * profile.debrisSpeedScale;
            }
            rb.linearVelocity = vel;

            // Hit-point torque + material spin
            Vector3 lever = pos - hitPoint;
            Vector3 hitTorque = Vector3.Cross(lever, dir) * (profile.debrisSpinScale * 0.6f);
            rb.angularVelocity = hitTorque + Random.insideUnitSphere * profile.debrisSpinScale;

            var frag = go.AddComponent<DebrisFragment>();
            frag.Initialize(matType, profile.debrisShape, profile.debrisLifetime * Random.Range(0.82f, 1.18f), 1.0f);
        }

        return true;
    }

    static Vector3 ComputeDebrisScale(DebrisShapeKind shape, Vector3 boundsSize, float baseDim)
    {
        switch (shape)
        {
            case DebrisShapeKind.WoodPlank:
                // Elongated planks/slats/splinters
                return new Vector3(
                    baseDim * Random.Range(0.75f, 1.25f),
                    baseDim * Random.Range(0.32f, 0.55f),
                    baseDim * Random.Range(0.42f, 0.72f));

            case DebrisShapeKind.MetalPanel:
                // Flat/bent sheet metal pieces & drum rings
                return new Vector3(
                    baseDim * Random.Range(0.60f, 1.05f),
                    baseDim * Random.Range(0.55f, 0.90f),
                    baseDim * Random.Range(0.60f, 1.00f));

            case DebrisShapeKind.SandClump:
                // Broad flattened slumped dirt/fabric mounds
                return new Vector3(
                    baseDim * Random.Range(0.65f, 1.05f),
                    baseDim * Random.Range(0.38f, 0.62f),
                    baseDim * Random.Range(0.65f, 1.00f));

            case DebrisShapeKind.DrywallSlab:
                // Thin angular plaster slabs
                return new Vector3(
                    baseDim * Random.Range(0.55f, 0.95f),
                    baseDim * Random.Range(0.45f, 0.80f),
                    baseDim * Random.Range(0.55f, 0.90f));

            case DebrisShapeKind.GlassShard:
                // Crisp small jagged shards
                return new Vector3(
                    baseDim * Random.Range(0.28f, 0.58f),
                    baseDim * Random.Range(0.35f, 0.65f),
                    baseDim * Random.Range(0.28f, 0.52f));

            default: // ConcreteChunk
                // Heavy chunky angular concrete/masonry rubble
                return new Vector3(
                    baseDim * Random.Range(0.40f, 0.72f),
                    baseDim * Random.Range(0.36f, 0.65f),
                    baseDim * Random.Range(0.40f, 0.72f));
        }
    }
}
