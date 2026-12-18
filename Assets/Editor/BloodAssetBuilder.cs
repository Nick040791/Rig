using System.IO;
using UnityEditor;
using UnityEngine;

/// Generates the textures and materials used by BloodSplatter into Assets/Resources/Blood:
/// BloodSplat (2x2 atlas of irregular splats with satellite droplets) and BloodDrop (soft droplet sprite).
public static class BloodAssetBuilder
{
    const string Dir = "Assets/Resources/Blood";

    [MenuItem("Tools/Nicholas/Build Blood Assets")]
    public static string Run()
    {
        Directory.CreateDirectory(Dir);
        WriteSplat(Dir + "/BloodSplat.png");
        WriteDrop(Dir + "/BloodDrop.png");
        AssetDatabase.Refresh();
        Material(Dir + "/BloodSplat.mat", Dir + "/BloodSplat.png");
        Material(Dir + "/BloodDrop.mat", Dir + "/BloodDrop.png");
        AssetDatabase.SaveAssets();
        Debug.Log("[Blood] built " + Dir);
        return "ok";
    }

    static void WriteSplat(string path)
    {
        const int N = 512, C = 256;
        var px = new Color[N * N];
        var rng = new System.Random(8675309);
        for (int cell = 0; cell < 4; cell++)
        {
            int ox = (cell % 2) * C, oy = (cell / 2) * C;
            float R = C * 0.5f;
            // main blob: radius modulated by a few harmonics
            float[] amp = new float[5], ph = new float[5];
            for (int h = 0; h < 5; h++) { amp[h] = (float)rng.NextDouble() * 0.14f / (h + 1) * 2f; ph[h] = (float)rng.NextDouble() * 6.28f; }
            float baseR = R * (0.34f + cell * 0.02f);
            // satellite droplets and streaks
            int sats = 14 + cell * 3;
            var sx = new float[sats]; var sy = new float[sats]; var sr = new float[sats];
            for (int i = 0; i < sats; i++)
            {
                float a = (float)rng.NextDouble() * 6.28f, d = baseR * (1.15f + (float)rng.NextDouble() * 1.25f);
                sx[i] = Mathf.Cos(a) * d; sy[i] = Mathf.Sin(a) * d; sr[i] = R * (0.015f + (float)rng.NextDouble() * 0.05f) * (1.4f - d / (R * 1.1f));
            }
            for (int y = 0; y < C; y++)
                for (int x = 0; x < C; x++)
                {
                    float dx = x - R, dy = y - R;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy), ang = Mathf.Atan2(dy, dx);
                    float rad = baseR;
                    for (int h = 0; h < 5; h++) rad *= 1f + amp[h] * Mathf.Sin(ang * (h + 2) + ph[h]);
                    float a = Mathf.Clamp01((rad - dist) / 3f);
                    for (int i = 0; i < sats; i++)
                    {
                        float ddx = dx - sx[i], ddy = dy - sy[i];
                        // droplets are slightly stretched away from the centre
                        float along = (ddx * sx[i] + ddy * sy[i]) / (Mathf.Sqrt(sx[i] * sx[i] + sy[i] * sy[i]) + 0.001f);
                        float dd = Mathf.Sqrt(ddx * ddx + ddy * ddy) * (1f + Mathf.Abs(along) * 0.02f);
                        a = Mathf.Max(a, Mathf.Clamp01((sr[i] - dd) / 1.5f));
                    }
                    float shade = 0.85f + 0.15f * Mathf.Clamp01(1f - dist / (baseR * 1.2f));
                    px[(oy + y) * N + ox + x] = new Color(0.36f * shade, 0.015f * shade, 0.015f * shade, a * 0.94f);
                }
        }
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false); t.SetPixels(px); t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
    }

    static void WriteDrop(string path)
    {
        const int N = 32;
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                float a = Mathf.Clamp01((1f - d) * 3f);
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false); t.SetPixels(px); t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
    }

    static void Material(string matPath, string texPath)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
        ti.textureType = TextureImporterType.Default; ti.alphaIsTransparency = true; ti.mipmapEnabled = true;
        ti.wrapMode = TextureWrapMode.Clamp; ti.maxTextureSize = 512; ti.isReadable = false;
        ti.SaveAndReimport();
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(m, matPath); }
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", 5f); m.SetFloat("_DstBlend", 10f); m.SetFloat("_ZWrite", 0f); m.SetFloat("_Cull", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = 3000;
        EditorUtility.SetDirty(m);
    }
}
