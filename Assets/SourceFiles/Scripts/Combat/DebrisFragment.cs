using UnityEngine;

/// Short-lived pooled/capped physics debris fragment (registered with BallisticVfxPool).
/// Smoothly scales out over the final second of its lifetime and rescues pieces that
/// tunnel under the floor slab instead of falling forever.
public class DebrisFragment : MonoBehaviour
{
    public BallisticMaterialType materialType = BallisticMaterialType.Concrete;
    public DebrisShapeKind shapeKind = DebrisShapeKind.ConcreteChunk;

    float dieAt;
    float fadeDuration = 1.0f;
    Vector3 startScale = Vector3.one;
    Rigidbody rb;
    bool initialized;

    public void Initialize(BallisticMaterialType mat, DebrisShapeKind shape, float lifetime, float fadeTime = 1.0f)
    {
        materialType = mat;
        shapeKind = shape;
        int ignoreLayer = LayerMask.NameToLayer("Ignore Raycast");
        gameObject.layer = ignoreLayer >= 0 ? ignoreLayer : 2;
        startScale = transform.localScale;
        fadeDuration = Mathf.Max(0.25f, fadeTime);
        dieAt = Time.time + Mathf.Max(0.8f, lifetime);
        rb = GetComponent<Rigidbody>();
        initialized = true;
        BallisticVfxPool.RegisterDebris(this);
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        if (!initialized)
        {
            startScale = transform.localScale;
            dieAt = Time.time + 4.0f;
            BallisticVfxPool.RegisterDebris(this);
        }
    }

    void OnDestroy()
    {
        BallisticVfxPool.UnregisterDebris(this);
    }

    void Update()
    {
        float remain = dieAt - Time.time;
        if (remain <= 0f)
        {
            Destroy(gameObject);
            return;
        }
        if (remain < fadeDuration)
        {
            float t = Mathf.Clamp01(remain / fadeDuration);
            transform.localScale = startScale * Mathf.Max(t * t, 0.02f);
        }
        if (transform.position.y < -2f)
        {
            var p = transform.position;
            p.y = 0.8f;
            transform.position = p;
            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }
    }
}
