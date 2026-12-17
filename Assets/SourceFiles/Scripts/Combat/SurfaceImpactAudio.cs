using UnityEngine;

/// Shared world-space voice pool for bullet impacts, used by the player and bots.
public static class SurfaceImpactAudio
{
    const int VoiceCount = 16;

    static AudioSource[] sources;
    static int cursor;

    public static void Play(Vector3 position, Collider hitCollider, bool flesh)
    {
        EnsurePool();

        SurfaceType type = flesh ? SurfaceType.Flesh : SurfaceAudio.Classify(hitCollider);
        var set = SurfaceAudioLibrary.Load()?.For(type);
        if (set == null || set.impacts == null || set.impacts.Length == 0) return;

        var source = sources[cursor];
        cursor = (cursor + 1) % sources.Length;

        source.transform.position = position;
        source.pitch = Random.Range(0.94f, 1.06f);
        source.volume = set.impactVolume;
        source.clip = set.impacts[Random.Range(0, set.impacts.Length)];
        source.Play();
    }

    static void EnsurePool()
    {
        if (sources != null && sources.Length > 0 && sources[0] != null) return;

        var root = new GameObject("SurfaceImpactAudio");
        sources = new AudioSource[VoiceCount];

        for (int i = 0; i < sources.Length; i++)
        {
            var go = new GameObject("ImpactVoice" + i);
            go.transform.SetParent(root.transform, false);

            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 2f;
            source.maxDistance = 35f;
            source.dopplerLevel = 0f;
            sources[i] = source;
        }
    }
}
