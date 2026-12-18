using UnityEngine;

// Full-body 60 FPS clips and event frames for picking up, carrying overhead, and throwing large objects.
[CreateAssetMenu(menuName = "Rig/Heavy Object Set")]
public sealed class RigHeavyObjectSet : ScriptableObject
{
    public AnimationClip pickup;
    public AnimationClip carry;
    public AnimationClip throwClip;
    public int grabFrame = 12;
    public int releaseFrame = 17;
    public AudioClip liftSound;
    public AudioClip throwSound;

    public float GrabTime => pickup != null && pickup.frameRate > 0f ? grabFrame / pickup.frameRate : 0.20f;
    public float ReleaseTime => throwClip != null && throwClip.frameRate > 0f ? releaseFrame / throwClip.frameRate : 0.28f;
}
