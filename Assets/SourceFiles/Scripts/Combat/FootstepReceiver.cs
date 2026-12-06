using UnityEngine;

/// Handles animation events from Starter Assets clips AND cadence footsteps for Nicholas's mocap locomotion.
public class FootstepReceiver : MonoBehaviour
{
    public AudioSource source;
    public AudioClip[] steps;
    public AudioClip landClip;

    void Awake()
    {
        if (source == null)
        {
            source = GetComponent<AudioSource>();
            if (source == null) source = gameObject.AddComponent<AudioSource>();
            source.spatialBlend = 0.4f;
            source.playOnAwake = false;
        }
    }

    public void TriggerStep(float volume = 0.34f)
    {
        if (source == null || steps == null || steps.Length == 0) return;
        source.pitch = Random.Range(0.93f, 1.07f);
        source.PlayOneShot(steps[Random.Range(0, steps.Length)], volume);
    }

    public void TriggerLand(float volume = 0.48f)
    {
        if (source == null) return;
        var c = landClip != null ? landClip : (steps != null && steps.Length > 0 ? steps[0] : null);
        if (c != null)
        {
            source.pitch = Random.Range(0.92f, 1.02f);
            source.PlayOneShot(c, volume);
        }
    }

    void OnFootstep() => TriggerStep(0.32f);
    void OnLand() => TriggerLand(0.42f);
}
