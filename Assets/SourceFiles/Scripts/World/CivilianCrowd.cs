using System.Collections;
using System.Linq;
using UnityEngine;

/// Root of a Near cell's civilians. The builder saves every civilian inactive; this reveals them a couple per frame, nearest
/// to the camera first, so a cell streaming in does not instantiate a whole crowd of skinned characters in one frame.
public class CivilianCrowd : MonoBehaviour
{
    [Min(1)] public int perBatch = 2;
    public int framesBetweenBatches = 1;
    public static int Pending { get; private set; }

    int remaining;

    IEnumerator Start()
    {
        var kids = new Transform[transform.childCount];
        for (int i = 0; i < kids.Length; i++) kids[i] = transform.GetChild(i);
        var cam = Camera.main;
        if (cam != null) kids = kids.OrderBy(k => (k.position - cam.transform.position).sqrMagnitude).ToArray();
        remaining = kids.Length; Pending += remaining;
        for (int i = 0; i < kids.Length; i++)
        {
            if (kids[i] != null) kids[i].gameObject.SetActive(true);
            remaining--; Pending--;
            if ((i + 1) % perBatch == 0)
                for (int f = 0; f < framesBetweenBatches; f++) yield return null;
        }
    }

    void OnDestroy() { Pending -= remaining; remaining = 0; }
}
