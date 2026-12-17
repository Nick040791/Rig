using UnityEngine;

/// Handles animation events from Starter Assets clips AND cadence footsteps for Nicholas's mocap locomotion.
/// Uses Footstep Essentials clips selected by the surface under the character.
public class FootstepReceiver : MonoBehaviour
{
    public AudioSource source;

    [Tooltip("Legacy fallback clips used only if the surface library is missing.")]
    public AudioClip[] steps;
    public AudioClip landClip;

    SurfaceAudioLibrary library;
    static readonly RaycastHit[] groundHits = new RaycastHit[16];

    void Awake()
    {
        if (source == null)
        {
            source = GetComponent<AudioSource>();
            if (source == null) source = gameObject.AddComponent<AudioSource>();

            var combatant = GetComponentInParent<Combatant>();
            source.spatialBlend = combatant != null && combatant.isPlayer ? 0.4f : 0.9f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 1.5f;
            source.maxDistance = 28f;
            source.playOnAwake = false;
        }

        library = SurfaceAudioLibrary.Load();
    }

    public void TriggerStep(float volume = 0.34f, bool running = false)
    {
        var groundCol = DetectGroundCollider(out var footPos);
        if (groundCol != null)
            BallisticVfxPool.SpawnFootstepPuff(footPos, BallisticSurface.InferMaterial(groundCol), running);

        if (source == null) return;

        var set = CurrentSet(groundCol);
        AudioClip[] clips = null;
        if (set != null)
            clips = running && set.run != null && set.run.Length > 0 ? set.run : set.walk;

        if (clips != null && clips.Length > 0)
        {
            source.pitch = Random.Range(0.93f, 1.07f);
            source.PlayOneShot(clips[Random.Range(0, clips.Length)], volume * (set != null ? set.stepGain : 1f));
            return;
        }

        if (steps == null || steps.Length == 0) return;
        source.pitch = Random.Range(0.93f, 1.07f);
        source.PlayOneShot(steps[Random.Range(0, steps.Length)], volume);
    }

    public void TriggerLand(float volume = 0.48f)
    {
        var groundCol = DetectGroundCollider(out var footPos);
        if (groundCol != null)
            BallisticVfxPool.SpawnLandingDust(footPos, BallisticSurface.InferMaterial(groundCol), Mathf.Clamp(volume / 0.45f, 0.7f, 1.6f));

        if (source == null) return;

        var set = CurrentSet(groundCol);
        AudioClip clip = null;
        if (set != null && set.land != null && set.land.Length > 0)
        {
            clip = set.land[Random.Range(0, set.land.Length)];
            volume *= set.landGain;
        }
        else
        {
            clip = landClip != null ? landClip : (steps != null && steps.Length > 0 ? steps[0] : null);
        }

        if (clip == null) return;
        source.pitch = Random.Range(0.92f, 1.02f);
        source.PlayOneShot(clip, volume);
    }

    public void TriggerJump(float volume = 0.38f)
    {
        var groundCol = DetectGroundCollider(out var footPos);
        if (groundCol != null)
            BallisticVfxPool.SpawnFootstepPuff(footPos, BallisticSurface.InferMaterial(groundCol), running: true);

        if (source == null) return;

        var set = CurrentSet(groundCol);
        if (set == null || set.jump == null || set.jump.Length == 0) return;

        source.pitch = Random.Range(0.95f, 1.05f);
        source.PlayOneShot(set.jump[Random.Range(0, set.jump.Length)], volume * set.stepGain);
    }

    SurfaceAudioLibrary.SurfaceSet CurrentSet(Collider collider = null)
    {
        if (library == null) library = SurfaceAudioLibrary.Load();
        if (library == null) return null;

        if (collider == null) collider = DetectGroundCollider(out _);
        return library.For(SurfaceAudio.Classify(collider));
    }

    Collider DetectGroundCollider(out Vector3 hitPoint)
    {
        hitPoint = transform.position;
        var controller = GetComponentInParent<CharacterController>();
        Vector3 origin;
        float distance;

        if (controller != null)
        {
            var bounds = controller.bounds;
            origin = bounds.center;
            distance = bounds.extents.y + 1.2f;
        }
        else
        {
            origin = transform.position + Vector3.up * 0.8f;
            distance = 1.6f;
        }

        var hits = groundHits;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, distance, ~0, QueryTriggerInteraction.Ignore);

        var root = transform.root;
        Collider best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var hit = hits[i];
            if (hit.collider == null) continue;
            if (hit.collider.transform.root == root) continue;
            if (hit.distance >= bestDistance) continue;
            bestDistance = hit.distance;
            best = hit.collider;
            hitPoint = hit.point;
        }

        return best;
    }

    void OnFootstep() => TriggerStep(0.32f);
    void OnLand() => TriggerLand(0.42f);
}
