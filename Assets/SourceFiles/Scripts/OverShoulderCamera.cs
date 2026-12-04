using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Classic over-the-shoulder third-person camera: orbits the character,
/// framed from roughly the hips upward.</summary>
public class OverShoulderCamera : MonoBehaviour
{
    public Transform target;                       // the character root
    public float distance = 3.1f;
    public float height = 1.55f;                   // look-at height on the character
    public float shoulder = 0.5f;                 // lateral offset (to the character's right)
    public float fov = 40f;
    public float mouseSensitivity = 2.4f;
    public float minPitch = -25f;
    public float maxPitch = 45f;

    [Header("View")]
    public bool firstPerson = false;
    public float eyeHeight = 1.60f;
    public float fovFirstPerson = 72f;
    public float fovThirdPerson = 55f;
    public float fovAim = 40f;

    float yaw;
    float pitch = 6f;
    SkinnedMeshRenderer[] bodyRenderers;
    WeaponHold weaponHold;

    bool Blocked(Vector3 from, Vector3 to, Transform owner)
    {
        var delta = to - from;
        var hits = Physics.RaycastAll(from, delta.normalized, delta.magnitude + 0.05f, ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
            if (h.collider.transform.root != owner.root) return true;
        return false;
    }

    Vector3 ClosestBlock(Vector3 from, Vector3 to, Transform owner)
    {
        var delta = to - from;
        var hits = Physics.RaycastAll(from, delta.normalized, delta.magnitude + 0.05f, ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
            if (h.collider.transform.root != owner.root) return h.point + h.normal * 0.15f;
        return to;
    }

    public void SetFirstPerson(bool on)
    {
        firstPerson = on;
        pitch = on ? 0f : 6f;
        if (!on && target != null) { yaw = target.eulerAngles.y; pitch = 6f; }      // a stale look-down angle from the other view reads as broken
        if (bodyRenderers == null || bodyRenderers.Length == 0)
            bodyRenderers = target != null ? target.GetComponentsInChildren<SkinnedMeshRenderer>(true) : new SkinnedMeshRenderer[0];
        foreach (var r in bodyRenderers) if (r != null) r.enabled = !on;
    }

    void Start()
    {
        if (target == null)
        {
            var p = GameObject.Find("Player");
            if (p != null) target = p.transform;
        }
        if (target != null) { yaw = target.eulerAngles.y; pitch = 6f; }
        mouseSensitivity = PlayerPrefs.GetFloat("set.sensitivity", mouseSensitivity);   // set in the menu
        bodyRenderers = target != null ? target.GetComponentsInChildren<SkinnedMeshRenderer>(true) : new SkinnedMeshRenderer[0];
        weaponHold = target != null ? target.GetComponentInChildren<WeaponHold>(true) : null;
        var cam = GetComponent<Camera>();
        if (cam != null) cam.fieldOfView = fov;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void LateUpdate()
    {
        // the match may respawn the player after this camera started, so re-resolve every frame
        if (target == null)
        {
            var p = GameObject.Find("Player");
            if (p != null) target = p.transform;
        }
        if (target == null) return;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if ((kb != null && kb.vKey.wasPressedThisFrame) || (pad != null && pad.buttonNorth.wasPressedThisFrame))
            SetFirstPerson(!firstPerson);
#else
        if (Input.GetKeyDown(KeyCode.V)) SetFirstPerson(!firstPerson);
#endif

        float mx = 0f, my = 0f;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            var d = Mouse.current.delta.ReadValue() * 0.08f;
            mx = d.x; my = d.y;
        }
#else
        mx = Input.GetAxis("Mouse X") * 10f;
        my = Input.GetAxis("Mouse Y") * 10f;
#endif
        yaw += mx * mouseSensitivity;
        pitch = Mathf.Clamp(pitch - my * mouseSensitivity, minPitch, maxPitch);

        float aim = weaponHold != null ? weaponHold.AimBlend : 0f;
        var camComp = GetComponent<Camera>();
        if (camComp != null)
            camComp.fieldOfView = firstPerson
                ? Mathf.Lerp(fovFirstPerson, fovAim + 10f, aim)
                : Mathf.Lerp(fovThirdPerson, fovAim, aim);

        if (firstPerson)
        {
            var rot1 = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = target.position + Vector3.up * eyeHeight + rot1 * Vector3.forward * 0.08f;
            transform.rotation = rot1;
            return;
        }

        var pivot = target.position + Vector3.up * height;
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        var back = rot * Vector3.back * distance;
        var side = rot * Vector3.right * shoulder;
        var desired = pivot + back + side;

        // keep the camera out of geometry: first try the shoulder view, then straight behind,
        // and only pull in when both are blocked — otherwise it jams against every pillar
        var from = pivot - Vector3.up * 0.15f;
        var behind = pivot + back;

        if (Blocked(from, desired, target))
        {
            if (!Blocked(from, behind, target)) desired = behind;
            else desired = ClosestBlock(from, behind, target);
        }

        transform.position = desired;
        transform.rotation = Quaternion.LookRotation(pivot - transform.position, Vector3.up);
    }
}
