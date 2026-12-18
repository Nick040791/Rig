using UnityEngine;

/// Owns the support graph of one destructible structure (a prop, or a swapped building base).
/// DestructiblePart.CollapseUnsupported walks only this group instead of the global registry.
public class DestructibleGroup : MonoBehaviour
{
    public DestructiblePart[] parts = new DestructiblePart[0];

    public int LiveCount
    {
        get
        {
            int n = 0;
            if (parts == null) return 0;
            foreach (var p in parts) if (p != null && !p.Detached) n++;
            return n;
        }
    }
}
