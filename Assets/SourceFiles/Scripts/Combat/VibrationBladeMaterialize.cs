using UnityEngine;
using System.Collections;

/// Opt-in blade: hidden by default. When spawned by the weapon selector
/// (PlayerCombat loadout, held instance named HeldWeapon_*), it follows the
/// selector automatically: selecting the blade materializes it (hilt pop,
/// blade extends, flash + spark burst), selecting anything else retracts it.
/// Manual use (e.g. attached in a prefab): SelectBlade()/DeselectBlade().
public class VibrationBladeMaterialize : MonoBehaviour
{
    public Animation anim;
    public GameObject bladeRoot; // model instance, inactive until selected
    public Light flashLight;
    public ParticleSystem sparks;

    public float secondFlashDelay = 1.0f; // when blade extension completes (clip timeline)

    PlayerCombat combat;
    bool selectorDriven;
    bool retracting;
    Coroutine retractRoutine;
    Coroutine secondFlashRoutine;

    public bool IsSelected => bladeRoot != null && bladeRoot.activeSelf;

    Transform edge;
    public bool Ready => IsSelected && !retracting && edge && edge.localScale.y >= .96f;
    public Vector3 Heel => edge.position;
    public Vector3 Tip => edge.TransformPoint(Vector3.down * 1.01f);
    TrailRenderer trail;
    Material trailMaterial;

    public void Retire()
    {
        selectorDriven = false;
        Trail(false);
        DeselectBlade();
    }

    public void Trail(bool cutting)
    {
        if (!edge || !cutting && !trail) return;
        if (!trail)
        {
            var go = new GameObject("Blade tip");
            go.transform.SetParent(edge, false);
            go.transform.localPosition = Vector3.down * 1.01f;
            trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailMaterial = new Material(Shader.Find("Sprites/Default"));
            trail.startColor = new Color(.4f, .95f, 1, .92f);
            trail.endColor = new Color(.1f, .48f, 1, 0);
            trail.startWidth = .17f;
            trail.endWidth = .01f;
            trail.time = .11f;
            trail.emitting = false;
        }
        if (cutting && !trail.emitting) trail.Clear();
        trail.emitting = cutting;
    }

    void OnDestroy() { if (trailMaterial) Destroy(trailMaterial); }

    void OnDisable()
    {
        // Deactivating a player or carrying a prop stops coroutines. Do not
        // leave the next draw latched midway through a retraction.
        if (!selectorDriven) return;
        retractRoutine = secondFlashRoutine = null;
        retracting = false;
        Trail(false);
        if (bladeRoot) bladeRoot.SetActive(false);
    }

    void Start()
    {
        if (anim == null) anim = GetComponentInChildren<Animation>();
        if (bladeRoot == null && anim != null) bladeRoot = anim.gameObject;
        foreach (var node in GetComponentsInChildren<Transform>(true))
            if (node.name == "Blade") { edge = node; break; }
        selectorDriven = name.StartsWith("HeldWeapon_");
        if (bladeRoot != null) bladeRoot.SetActive(false); // not equipped by default
    }

    void Update()
    {
        if (flashLight != null && flashLight.intensity > 0f)
            flashLight.intensity = Mathf.Max(0f, flashLight.intensity - 90f * Time.deltaTime);
        if (!selectorDriven) return;
        if (combat == null) combat = GetComponentInParent<PlayerCombat>();
        if (combat == null) return;
        bool want = combat.BladeDrawn && combat.HeldTransform == transform;
        if (want && !IsSelected && !retracting) SelectBlade();
        else if (!want && IsSelected && !retracting) DeselectBlade();
    }

    public void SelectBlade()
    {
        if (bladeRoot == null && anim != null) bladeRoot = anim.gameObject;
        if (bladeRoot == null) return;
        if (retractRoutine != null)
        {
            StopCoroutine(retractRoutine);
            retractRoutine = null;
            retracting = false;
        }
        if (anim == null) anim = GetComponentInChildren<Animation>();
        if (anim != null && anim.clip != null)
        {
            var st = anim[anim.clip.name];
            if (st != null)
            {
                st.speed = 1f;
                st.time = 0;
            }
        }
        bladeRoot.SetActive(true);
        if (anim != null) { anim.enabled = true; anim.Play(); }
        if (sparks != null) sparks.Play();
        if (flashLight != null) flashLight.intensity = 18f;
        if (secondFlashRoutine != null) StopCoroutine(secondFlashRoutine);
        secondFlashRoutine = StartCoroutine(SecondFlashRoutine());
    }

    IEnumerator SecondFlashRoutine()
    {
        yield return new WaitForSeconds(secondFlashDelay);
        secondFlashRoutine = null;
        if (retracting || bladeRoot == null || !bladeRoot.activeSelf) yield break;
        if (flashLight != null) flashLight.intensity = 7f; // smaller spike as extension completes
        if (sparks != null) sparks.Play();
    }

    public void DeselectBlade()
    {
        if (secondFlashRoutine != null) { StopCoroutine(secondFlashRoutine); secondFlashRoutine = null; }
        if (bladeRoot == null || !bladeRoot.activeSelf || retracting) return;
        if (anim != null && anim.clip != null)
        {
            retractRoutine = StartCoroutine(RetractRoutine());
        }
        else
        {
            bladeRoot.SetActive(false);
        }
    }

    IEnumerator RetractRoutine()
    {
        retracting = true;
        var st = anim[anim.clip.name];
        if (st != null)
        {
            st.wrapMode = WrapMode.ClampForever;
            st.speed = -2.5f;
            float at = anim.isPlaying ? st.time : st.length;
            anim.enabled = true;
            anim.Play();
            st.time = at;
        }
        yield return new WaitForSeconds(0.85f);
        if (st != null) st.speed = 1f;
        if (bladeRoot != null) bladeRoot.SetActive(false);
        retracting = false;
        retractRoutine = null;
    }

    public void ToggleBlade()
    {
        if (IsSelected) DeselectBlade();
        else SelectBlade();
    }
}
