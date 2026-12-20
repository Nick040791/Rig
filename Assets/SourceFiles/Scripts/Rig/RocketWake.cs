using System.Collections.Generic;
using UnityEngine;

// Detach on impact. Reuse only after the tail has faded.
public sealed class RocketWake : MonoBehaviour
{
    static readonly Stack<RocketWake> pool = new();
    TrailRenderer flame, smoke;
    Transform source;
    float expires;
    Material shared;
    Light ignitionLight;

    public static RocketWake Rent(Transform projectile)
    {
        RocketWake wake = null;
        while (!wake && pool.Count > 0) wake = pool.Pop();
        if (!wake)
        {
            wake = new GameObject("Rocket wake").AddComponent<RocketWake>();
            wake.ignitionLight = wake.gameObject.AddComponent<Light>();
            wake.ignitionLight.color = new Color(1,.38f,.08f);
            wake.ignitionLight.range = 1.4f;
            wake.ignitionLight.shadows = LightShadows.None;
            wake.shared = new Material(Shader.Find("Sprites/Default"));
            wake.flame = wake.Trail(.085f, .17f, .035f, new Color(1,.54f,.06f), Color.red);
            wake.smoke = wake.Trail(.74f, .11f, .56f, new Color(.24f,.21f,.2f,.75f), Color.gray);
        }
        wake.transform.position = projectile.position;
        wake.source = projectile;
        wake.ignitionLight.intensity = 4;
        wake.gameObject.SetActive(true);
        wake.flame.Clear();
        wake.smoke.Clear();
        wake.flame.emitting = wake.smoke.emitting = true;
        return wake;
    }

    TrailRenderer Trail(float duration, float start, float end, Color a, Color b)
    {
        var go = new GameObject(duration < .1f ? "Exhaust" : "Smoke");
        go.transform.SetParent(transform, false);
        var r = go.AddComponent<TrailRenderer>();
        r.sharedMaterial = shared;
        r.time = duration;
        r.minVertexDistance = .07f;
        r.startWidth = start;
        r.endWidth = end;
        r.startColor = a;
        b.a = 0;
        r.endColor = b;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return r;
    }

    public void Release()
    {
        source = null;
        ignitionLight.intensity = 0;
        flame.emitting = smoke.emitting = false;
        expires = Time.time + smoke.time;
    }

    void LateUpdate()
    {
        if (source) transform.position = source.position - source.forward * .13f;
        else if (Time.time >= expires)
        {
            gameObject.SetActive(false);
            if (pool.Count < 48) pool.Push(this);
            else Destroy(gameObject);
        }
    }

    void OnDestroy() { if (shared) Destroy(shared); }
}
