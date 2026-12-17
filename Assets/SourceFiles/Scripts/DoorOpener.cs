using System.Collections.Generic;
using UnityEngine;

/// The Backrooms level ships every doorway with a closed door leaf that has a collider.
/// This swings the nearest leaves open around a hinge so the player can actually walk through.
public class DoorOpener : MonoBehaviour
{
    public float openAngle = -100f;
    public float openDistance = 3.5f;
    public float speed = 260f;      // degrees per second

    class Leaf
    {
        public Transform pivot;     // generated hinge
        public Transform leaf;
        public Vector3 closedPos;
        public Quaternion closedRot;
        public Vector3 hingeWorld;
        public float angle;
    }

    readonly List<Leaf> leaves = new List<Leaf>();
    Transform player;

    void Start()
    {
        BuildLeaves();
    }

    void BuildLeaves()
    {
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
        {
            if (!t.name.EndsWith("_Door")) continue;                 // the leaf, not the knob
            if (t.parent != null && t.parent.name.StartsWith("Hinge_")) continue;   // already handled

            var rend = t.GetComponentInChildren<Renderer>();
            float width = rend != null ? rend.bounds.size.x : 0.9f;
            if (width < 0.4f || width > 1.6f) width = 0.9f;

            // hinge on the leaf edge so it swings like a real door
            var hingeGo = new GameObject("Hinge_" + t.name);
            hingeGo.transform.SetParent(t.parent, false);
            hingeGo.transform.position = t.position + t.right * (width * 0.5f);
            hingeGo.transform.rotation = t.rotation;

            var leafT = t;
            leafT.SetParent(hingeGo.transform, true);

            leaves.Add(new Leaf
            {
                pivot = hingeGo.transform,
                leaf = leafT,
                closedPos = hingeGo.transform.position,
                closedRot = hingeGo.transform.rotation,
                hingeWorld = hingeGo.transform.position,
                angle = 0f
            });
        }
    }

    void Update()
    {
        if (player == null)
        {
            var p = GameObject.Find("Player");
            if (p != null) player = p.transform;
            if (player == null) return;
        }

        foreach (var l in leaves)
        {
            if (l.pivot == null) continue;
            float d = Vector3.Distance(l.pivot.position, player.position);
            float want = d < openDistance ? openAngle : 0f;
            l.angle = Mathf.MoveTowards(l.angle, want, speed * Time.deltaTime);
            l.pivot.rotation = l.closedRot * Quaternion.Euler(0f, l.angle, 0f);
        }
    }
}
