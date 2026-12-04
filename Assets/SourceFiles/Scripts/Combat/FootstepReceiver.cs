using UnityEngine;

/// The Starter Assets locomotion clips fire an OnFootstep animation event; without a receiver
/// Unity logs "has no receiver" every step. This swallows it and can grow into real footsteps.
public class FootstepReceiver : MonoBehaviour
{
    public AudioSource source;
    public AudioClip[] steps;

    void OnFootstep()
    {
        if (source != null && steps != null && steps.Length > 0)
            source.PlayOneShot(steps[Random.Range(0, steps.Length)], 0.35f);
    }
}
