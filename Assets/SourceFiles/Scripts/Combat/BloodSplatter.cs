using System.Collections.Generic;
using UnityEngine;

/// Pooled blood for character hits: a burst of streaking droplets plus splat decals thrown onto whatever surfaces are
/// near the wound (the floor under the victim, walls and objects behind and beside them), and growing puddles under
/// bodies. Everything is pooled (no per-hit allocations). Materials come from Resources/Blood (built by
/// Tools/Nicholas/Build Blood Assets); a flat fallback is used if they are missing.
public sealed class BloodSplatter : MonoBehaviour
{
    const int DecalPool = 160;
    const int ParticlePool = 6;

    public static int ActiveDecals { get; private set; }
    public static int TotalSpawned { get; private set; }

    static BloodSplatter instance;

    struct Decal { public Transform t; public MeshRenderer r; public float target, grow, speed; }
    Decal[] decals;
    int nextDecal;
    readonly List<int> growing = new();
    ParticleSystem[] drops;
    int nextDrops;
    Mesh[] quads;
    Material splatMat, dropMat;
    static readonly Collider[] noCollider = new Collider[0];

    static BloodSplatter Ensure()
    {
        if (instance != null) return instance;
        if (!Application.isPlaying) return null;
        var go = new GameObject("BloodSplatter");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<BloodSplatter>();
        instance.Build();
        return instance;
    }

    /// Warm the pool (call during loading so the first hit does not hitch).
    public static void Prewarm() => Ensure();

    void Build()
    {
        splatMat = Resources.Load<Material>("Blood/BloodSplat");
        dropMat = Resources.Load<Material>("Blood/BloodDrop");
        if (splatMat == null) splatMat = Fallback(new Color(0.35f, 0.02f, 0.02f, 0.9f));
        if (dropMat == null) dropMat = Fallback(new Color(0.5f, 0.03f, 0.03f, 1f));

        // 2x2 atlas of splat shapes: four quad meshes that differ only in UVs
        quads = new Mesh[4];
        for (int i = 0; i < 4; i++)
        {
            float u0 = (i % 2) * 0.5f, v0 = (i / 2) * 0.5f;
            var m = new Mesh { name = "BloodQuad" + i };
            m.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(.5f, -.5f, 0), new Vector3(.5f, .5f, 0), new Vector3(-.5f, .5f, 0) };
            m.uv = new[] { new Vector2(u0, v0), new Vector2(u0 + .5f, v0), new Vector2(u0 + .5f, v0 + .5f), new Vector2(u0, v0 + .5f) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.RecalculateBounds();
            quads[i] = m;
        }

        decals = new Decal[DecalPool];
        for (int i = 0; i < DecalPool; i++)
        {
            var go = new GameObject("Decal");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = quads[i % 4];
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = splatMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.enabled = false;
            decals[i] = new Decal { t = go.transform, r = r };
        }

        drops = new ParticleSystem[ParticlePool];
        for (int i = 0; i < ParticlePool; i++) drops[i] = BuildDrops(i);
    }

    static Material Fallback(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        var m = new Material(sh) { color = c };
        return m;
    }

    ParticleSystem BuildDrops(int i)
    {
        var go = new GameObject("BloodDrops" + i);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false; main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.085f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.42f, 0.02f, 0.02f), new Color(0.72f, 0.05f, 0.04f));
        main.gravityModifier = 2.4f;
        main.maxParticles = 300;
        var em = ps.emission; em.enabled = false;
        var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 32f; shape.radius = 0.04f;
        var col = ps.collision; col.enabled = true; col.type = ParticleSystemCollisionType.World; col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = ParticleSystemCollisionQuality.Low; col.lifetimeLoss = 1f; col.maxCollisionShapes = 6; col.radiusScale = 0.5f;
        col.collidesWith = ~(1 << 2);
        var rend = ps.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = dropMat;
        rend.renderMode = ParticleSystemRenderMode.Stretch;
        rend.velocityScale = 0.06f; rend.lengthScale = 1.6f;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rend.receiveShadows = false;
        return ps;
    }

    static readonly RaycastHit[] hitBuffer = new RaycastHit[12];

    /// Nearest non-character surface along a ray. Characters (including the wounded one, whose capsule the ray starts on) are skipped.
    static bool FirstSurface(Vector3 origin, Vector3 dir, float reach, out RaycastHit best)
    {
        int n = Physics.RaycastNonAlloc(origin, dir, hitBuffer, reach, ~(1 << 2), QueryTriggerInteraction.Ignore);
        best = default; float bestD = float.MaxValue; bool found = false;
        for (int i = 0; i < n; i++)
        {
            var h = hitBuffer[i];
            if (h.distance < bestD
                && h.collider.GetComponentInParent<Combatant>() == null
                && h.collider.GetComponentInParent<CharacterController>() == null)
            { best = h; bestD = h.distance; found = true; }
        }
        return found;
    }

    // ------------------------------------------------------------------ public API

    /// Blood from a hit at `point` that travels along `direction`. `damage` scales the amount; `kill` adds a bigger spray.
    public static void Spawn(Vector3 point, Vector3 direction, float damage, bool kill)
    {
        var s = Ensure();
        if (s == null) return;
        Vector3 dir = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.up;
        float amount = Mathf.Clamp01(damage / 120f);

        var ps = s.drops[s.nextDrops++ % ParticlePool];
        ps.transform.SetPositionAndRotation(point, Quaternion.LookRotation(dir));
        ps.Emit(Mathf.RoundToInt(Mathf.Lerp(14, 40, amount)) + (kill ? 26 : 0));

        int n = 6 + Mathf.RoundToInt(amount * 6f) + (kill ? 4 : 0);
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        flat = flat.sqrMagnitude > 0.001f ? flat.normalized : Vector3.forward;
        for (int i = 0; i < n; i++)
        {
            Vector3 d; float reach = 5f;
            if (i == 0) { d = dir; reach = 8f; }                    // exit spray onto what is behind the victim
            else if (i == 1) d = Vector3.down;                      // floor under the victim
            else if (i % 3 != 0)                                    // a fan of drops landing on the floor along the shot line
            {
                float yaw = Random.Range(-50f, 50f), pitch = Random.Range(18f, 70f);
                d = Quaternion.AngleAxis(yaw, Vector3.up) * flat;
                d = Quaternion.AngleAxis(pitch, Vector3.Cross(Vector3.up, d)) * d;
            }
            else                                                    // sideways spatter onto walls and objects
            {
                d = Vector3.Slerp(dir, Random.onUnitSphere, Random.Range(0.35f, 0.8f));
            }
            if (!FirstSurface(point, d.normalized, reach, out var hit)) continue;
            float far = 1f - hit.distance / reach * 0.5f;
            float size = Random.Range(0.22f, 0.6f) * (0.7f + amount) * far * (i == 1 ? 1.25f : 1f);
            s.Place(hit.point, hit.normal, size, grow: false);
        }
    }

    /// A pool of blood that grows under a body.
    public static void SpawnPuddle(Vector3 position, float radius)
    {
        var s = Ensure();
        if (s == null) return;
        if (FirstSurface(position + Vector3.up * 0.6f, Vector3.down, 2.5f, out var hit) && hit.normal.y > 0.35f)
            s.Place(hit.point, hit.normal, radius * 2f, grow: true);
    }

    // ------------------------------------------------------------------ pool

    void Place(Vector3 point, Vector3 normal, float size, bool grow)
    {
        int idx = nextDecal++ % DecalPool;
        var d = decals[idx];
        growing.Remove(idx);
        float lift = 0.011f + (idx % 7) * 0.0016f;
        d.t.SetPositionAndRotation(point + normal * lift,
            Quaternion.AngleAxis(Random.value * 360f, normal) * Quaternion.LookRotation(-normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up));
        d.t.localScale = Vector3.one * (grow ? 0.15f : size);
        d.r.enabled = true;
        d.target = size; d.grow = grow ? 0f : 1f; d.speed = 1f / Random.Range(3.5f, 5.5f);
        decals[idx] = d;
        if (grow) growing.Add(idx);
        TotalSpawned++;
        ActiveDecals = Mathf.Min(DecalPool, TotalSpawned);
    }

    void Update()
    {
        for (int i = growing.Count - 1; i >= 0; i--)
        {
            int idx = growing[i];
            var d = decals[idx];
            d.grow = Mathf.Min(1f, d.grow + Time.deltaTime * d.speed);
            float e = 1f - (1f - d.grow) * (1f - d.grow);
            d.t.localScale = Vector3.one * Mathf.Lerp(0.15f, d.target, e);
            decals[idx] = d;
            if (d.grow >= 1f) growing.RemoveAt(i);
        }
    }
}
