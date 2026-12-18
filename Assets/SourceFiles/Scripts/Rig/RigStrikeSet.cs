using UnityEngine;

// Timing and damage travel with each clip. Contact frames are zero-based.
[CreateAssetMenu(menuName = "Rig/Strike Set")]
public sealed class RigStrikeSet : ScriptableObject
{
    [System.Serializable]
    public class Strike
    {
        public AnimationClip clip;
        public AudioClip impact;
        public int contactFrame;
        public float radius, power;
        public float ContactTime => contactFrame / clip.frameRate;
    }

    public Strike cross, hook, slam;
}
