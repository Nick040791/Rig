using UnityEngine;

/// Shared pieces for the energy shields (RigKineticShield, RigBodyShield): the hard-light material, procedural
/// meshes, impact-ripple slots and short synthesized sounds, so the effect needs no extra authored assets.
public static class RigShieldFx
{
    static Shader shieldShader, shardShader;
    static Mesh hexShard;
    static Texture2D softSprite;
    static AudioClip hitClip, breakClip, onlineClip, lowClip, rechargeClip;

    // ---- materials ---------------------------------------------------------------------------------------------------
    public static Material NewShieldMaterial(Color tint, string name)
    {
        if (shieldShader == null) shieldShader = Resources.Load<Shader>("RigShield");
        Material m;
        if (shieldShader != null && shieldShader.isSupported) m = new Material(shieldShader);
        else { m = new Material(Shader.Find("Sprites/Default")); m.color = new Color(tint.r, tint.g, tint.b, 0.2f); }
        m.name = name;
        if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
        m.renderQueue = 3005;
        return m;
    }

    public static Material NewShardMaterial(bool sprite)
    {
        if (shardShader == null) shardShader = Resources.Load<Shader>("RigShieldShard");
        Material m = shardShader != null && shardShader.isSupported ? new Material(shardShader) : new Material(Shader.Find("Sprites/Default"));
        m.name = sprite ? "Shield spark" : "Shield shard";
        if (m.HasProperty("_Mode")) m.SetFloat("_Mode", sprite ? 1f : 0f);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", SoftSprite());
        return m;
    }

    public static Texture2D SoftSprite()
    {
        if (softSprite != null) return softSprite;
        const int n = 32;
        softSprite = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Shield soft sprite", wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(n * .5f, n * .5f)) / (n * .5f);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                softSprite.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        softSprite.Apply();
        return softSprite;
    }

    // ---- meshes ------------------------------------------------------------------------------------------------------
    /// Ellipsoid with real-world semi-axes. uv.x runs around (0..1), uv.y from the feet to the head.
    public static Mesh BuildEllipsoid(float rx, float ry, float rz, int segments = 40, int rings = 24)
    {
        var verts = new Vector3[(segments + 1) * (rings + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float lat = Mathf.Lerp(-Mathf.PI * .5f, Mathf.PI * .5f, v);
            float cy = Mathf.Sin(lat), cr = Mathf.Cos(lat);
            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                float lon = u * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Sin(lon) * cr, cy, Mathf.Cos(lon) * cr);
                int i = r * (segments + 1) + s;
                verts[i] = new Vector3(d.x * rx, d.y * ry, d.z * rz);
                norms[i] = new Vector3(d.x / rx, d.y / ry, d.z / rz).normalized;
                uvs[i] = new Vector2(u, v);
            }
        }
        var tris = new int[segments * rings * 6];
        int t = 0;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        var m = new Mesh { name = "Shield ellipsoid", vertices = verts, normals = norms, uv = uvs, triangles = tris };
        m.RecalculateBounds();
        return m;
    }

    /// Curved wall: a cylinder segment centred on +Z, spanning +-halfAngle around the Rig. The top and bottom
    /// edges bow in toward the sides so the plate reads as a shaped emitter field rather than a rectangle.
    public static Mesh BuildArc(float radius, float halfAngleDeg, float bottom, float top, int cols = 36, int rows = 18)
    {
        var verts = new Vector3[(cols + 1) * (rows + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        for (int c = 0; c <= cols; c++)
        {
            float u = (float)c / cols;
            float ang = Mathf.Lerp(-halfAngleDeg, halfAngleDeg, u) * Mathf.Deg2Rad;
            float side = Mathf.Abs(u - .5f) * 2f;
            float taper = side * side * .22f;                         // metres trimmed from top and bottom at the far edge
            float y0 = bottom + taper * 1.4f, y1 = top - taper;
            Vector3 n = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            for (int r = 0; r <= rows; r++)
            {
                float v = (float)r / rows;
                int i = r * (cols + 1) + c;
                verts[i] = new Vector3(n.x * radius, Mathf.Lerp(y0, y1, v), n.z * radius);
                norms[i] = n;
                uvs[i] = new Vector2(u, v);
            }
        }
        var tris = new int[cols * rows * 6];
        int t = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int a = r * (cols + 1) + c, b = a + cols + 1;
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        var m = new Mesh { name = "Shield arc", vertices = verts, normals = norms, uv = uvs, triangles = tris };
        m.RecalculateBounds();
        return m;
    }

    /// Flat hexagon fragment, 0.5 across, with a slight pillow so shards catch the camera as they tumble.
    public static Mesh HexShard()
    {
        if (hexShard != null) return hexShard;
        var verts = new Vector3[7];
        var uvs = new Vector2[7];
        verts[0] = new Vector3(0, 0, 0.012f); uvs[0] = new Vector2(.5f, .5f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            verts[i + 1] = new Vector3(Mathf.Cos(a) * .5f, Mathf.Sin(a) * .5f, 0f);
            uvs[i + 1] = new Vector2(.5f + Mathf.Cos(a) * .5f, .5f + Mathf.Sin(a) * .5f);
        }
        var tris = new int[18];
        for (int i = 0; i < 6; i++) { tris[i * 3] = 0; tris[i * 3 + 1] = 1 + i; tris[i * 3 + 2] = 1 + (i + 1) % 6; }
        hexShard = new Mesh { name = "Shield hex shard", vertices = verts, uv = uvs, triangles = tris };
        hexShard.RecalculateNormals();
        hexShard.RecalculateBounds();
        return hexShard;
    }

    // ---- impact ripples ----------------------------------------------------------------------------------------------
    /// Four recent impacts written into a shield material. Positions are in the renderer's object space.
    public sealed class Ripples
    {
        readonly Vector3[] pos = new Vector3[4];
        readonly float[] born = { -99f, -99f, -99f, -99f };
        readonly float[] power = new float[4];
        int next;
        public const float Life = 0.95f;

        public void Add(Vector3 objectPos, float strength)
        {
            pos[next] = objectPos; born[next] = Time.time; power[next] = strength;
            next = (next + 1) & 3;
        }
        public void Clear() { for (int i = 0; i < 4; i++) born[i] = -99f; }

        public void Apply(Material m)
        {
            if (m == null || !m.HasProperty("_Hit0")) return;
            var p = new Vector4(1, 1, 1, 1);
            for (int i = 0; i < 4; i++)
            {
                float age = Time.time - born[i];
                bool live = age >= 0f && age < Life;
                m.SetVector("_Hit" + i, live ? new Vector4(pos[i].x, pos[i].y, pos[i].z, age) : new Vector4(0, 0, 0, -1));
                p[i] = power[i];
            }
            m.SetVector("_HitPower", p);
        }
    }

    // ---- audio -------------------------------------------------------------------------------------------------------
    const int Rate = 44100;

    static AudioClip Synth(string name, float seconds, System.Func<float, float, float> sample)
    {
        int n = Mathf.CeilToInt(seconds * Rate);
        var data = new float[n];
        for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(sample(i / (float)Rate, i / (float)n), -1f, 1f);
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    public static void PlayAt(AudioClip clip, Vector3 pos, float volume, float pitch = 1f)
    {
        if (clip == null) return;
        var go = new GameObject("ShieldSfx");
        go.transform.position = pos;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip; src.volume = volume; src.pitch = pitch; src.spatialBlend = 0.65f; src.minDistance = 4f; src.maxDistance = 40f;
        src.Play();
        Object.Destroy(go, clip.length / Mathf.Max(.1f, pitch) + .1f);
    }

    public static AudioClip HitClip()
    {
        if (hitClip != null) return hitClip;
        var rng = new System.Random(7);
        float last = 0f;
        return hitClip = Synth("ShieldHit", .22f, (t, k) =>
        {
            float env = Mathf.Exp(-t * 22f);
            float tone = Mathf.Sin(2f * Mathf.PI * (1100f * t - 3200f * t * t)) * env;
            last = Mathf.Lerp(last, (float)(rng.NextDouble() * 2 - 1), .35f);
            return (tone * .55f + last * Mathf.Exp(-t * 55f) * .5f) * .8f;
        });
    }

    public static AudioClip BreakClip()
    {
        if (breakClip != null) return breakClip;
        var rng = new System.Random(11);
        float lp = 0f;
        var pings = new float[7]; var pingAt = new float[7];
        for (int i = 0; i < 7; i++) { pings[i] = 2400f + (float)rng.NextDouble() * 3400f; pingAt[i] = .04f + i * .055f + (float)rng.NextDouble() * .04f; }
        return breakClip = Synth("ShieldBreak", 1.3f, (t, k) =>
        {
            float cut = Mathf.Lerp(.9f, .04f, Mathf.Clamp01(t / .9f));
            lp = Mathf.Lerp(lp, (float)(rng.NextDouble() * 2 - 1), cut);
            float burst = lp * Mathf.Exp(-t * 4.5f) * .8f;
            float thump = Mathf.Sin(2f * Mathf.PI * (95f * t - 60f * t * t)) * Mathf.Exp(-t * 7f) * .8f;
            float desc = (Mathf.Sin(2f * Mathf.PI * (780f * t - 520f * t * t)) + Mathf.Sin(2f * Mathf.PI * (790f * t - 524f * t * t))) * .22f * Mathf.Exp(-t * 3.2f);
            float glass = 0f;
            for (int i = 0; i < 7; i++)
            {
                float a = t - pingAt[i];
                if (a > 0f) glass += Mathf.Sin(2f * Mathf.PI * pings[i] * a) * Mathf.Exp(-a * 24f) * .16f;
            }
            return (burst + thump + desc + glass) * Mathf.Min(1f, t * 400f);
        });
    }

    public static AudioClip RechargeClip()
    {
        if (rechargeClip != null) return rechargeClip;
        return rechargeClip = Synth("ShieldRecharge", 1.5f, (t, k) =>
        {
            float f = 260f + 900f * k * k;
            float trem = .65f + .35f * Mathf.Sin(2f * Mathf.PI * (9f + 14f * k) * t);
            float env = Mathf.Min(1f, t * 8f) * Mathf.Min(1f, (1f - k) * 6f);
            return Mathf.Sin(2f * Mathf.PI * f * t) * trem * env * .22f;
        });
    }

    public static AudioClip OnlineClip()
    {
        if (onlineClip != null) return onlineClip;
        return onlineClip = Synth("ShieldOnline", .5f, (t, k) =>
        {
            float a = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 9f);
            float b = t > .09f ? Mathf.Sin(2f * Mathf.PI * 1320f * (t - .09f)) * Mathf.Exp(-(t - .09f) * 7f) : 0f;
            return (a + b) * .3f;
        });
    }

    public static AudioClip LowClip()
    {
        if (lowClip != null) return lowClip;
        return lowClip = Synth("ShieldLow", .16f, (t, k) => Mathf.Sin(2f * Mathf.PI * 760f * t) * Mathf.Sin(Mathf.PI * k) * .3f);
    }
}
