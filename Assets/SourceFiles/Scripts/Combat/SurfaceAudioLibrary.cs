using UnityEngine;

/// Clip banks for surface-aware footsteps and bullet impacts.
[CreateAssetMenu(menuName = "Tactical/Surface Audio Library", fileName = "SurfaceAudioLibrary")]
public class SurfaceAudioLibrary : ScriptableObject
{
    [System.Serializable]
    public class SurfaceSet
    {
        public SurfaceType surface;

        [Header("Footsteps")]
        public AudioClip[] walk;
        public AudioClip[] run;
        public AudioClip[] land;
        public AudioClip[] jump;
        [Range(0f, 3f)] public float stepGain = 1f;
        [Range(0f, 3f)] public float landGain = 1f;

        [Header("Bullet Impacts")]
        public AudioClip[] impacts;
        [Range(0f, 1f)] public float impactVolume = 0.55f;
    }

    public SurfaceSet[] surfaces;

    static SurfaceAudioLibrary cached;

    public static SurfaceAudioLibrary Load()
    {
        if (cached == null) cached = Resources.Load<SurfaceAudioLibrary>("SurfaceAudioLibrary");
        return cached;
    }

    public SurfaceSet For(SurfaceType type)
    {
        if (surfaces == null || surfaces.Length == 0) return null;

        SurfaceSet fallback = null;
        for (int i = 0; i < surfaces.Length; i++)
        {
            var set = surfaces[i];
            if (set == null) continue;
            if (set.surface == type) return set;
            if (set.surface == SurfaceType.Default) fallback = set;
        }

        return fallback ?? surfaces[0];
    }
}
