using UnityEngine;

/// Implemented by anything that should be thrown through the air by a melee strike (civilians). RigMelee calls this
/// on every Combatant it hits, after applying damage.
public interface ILaunchable
{
    void Launch(Vector3 velocity);
}
