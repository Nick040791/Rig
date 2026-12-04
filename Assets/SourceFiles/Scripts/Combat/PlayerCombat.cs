using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Player weapons: M4A1, P90, M1911. 1/2/3, mouse wheel or pad shoulder switches, R reloads.
public class PlayerCombat : MonoBehaviour
{
    public class WeaponSpec
    {
        public string name, model;      // model = Resources path
        public float damage, interval, reload, spread;
        public int mag;
        public Vector3 mountPos, mountEuler, muzzlePos;
        // two-handed pose targets (player space) and the first-person viewmodel placement
        public Vector3 gripHip, gripAim, supportHip, supportAim, viewPos, viewEuler;
        public float hipTilt;      // muzzle angle below level when not aiming
        public float handRoll;     // wrist roll about the bore so the palm grips the grip properly
        public float supportRoll;  // left wrist roll so the palm faces up under the grip
        public Vector3 wristFix;        // forearm→hand bind offset for the shooting hand, degrees
        public Vector3 supportWristFix; // same for the support hand — tuned separately

        public WeaponSpec(string name, string model, float damage, float interval, int mag, float reload, float spread,
                          Vector3 mountPos, Vector3 mountEuler, Vector3 muzzlePos,
                          Vector3 gripHip, Vector3 gripAim, Vector3 supportHip, Vector3 supportAim,
                          Vector3 viewPos, Vector3 viewEuler, float hipTilt = 0f, float handRoll = 90f, float supportRoll = -90f, Vector3 wristFix = default, Vector3 supportWristFix = default)
        {
            this.name = name; this.model = model; this.damage = damage; this.interval = interval;
            this.mag = mag; this.reload = reload; this.spread = spread;
            this.mountPos = mountPos; this.mountEuler = mountEuler; this.muzzlePos = muzzlePos;
            this.gripHip = gripHip; this.gripAim = gripAim;
            this.supportHip = supportHip; this.supportAim = supportAim;
            this.viewPos = viewPos; this.viewEuler = viewEuler; this.hipTilt = hipTilt; this.handRoll = handRoll; this.supportRoll = supportRoll; this.wristFix = wristFix;
            this.supportWristFix = supportWristFix == default ? wristFix : supportWristFix;
        }
    }

    public static readonly WeaponSpec[] Loadout =
    {
        // P90: two hands, long gun, sits out from the body
        new WeaponSpec("P90", "Weapons/P90", 18f, 0.075f, 50, 2.2f, 1.3f,
            new Vector3(0f, 0.02f, 0.02f), Vector3.zero, new Vector3(0f, 0.02f, 0.42f),
            new Vector3(0.18f, 1.22f, 0.30f), new Vector3(0.12f, 1.46f, 0.32f),
            new Vector3(0.12f, 1.24f, 0.56f), new Vector3(0.04f, 1.48f, 0.58f),
            new Vector3(0.19f, -0.21f, 0.55f), new Vector3(0f, -90f, 0f), -22f),

        // M1911: compact, held closer, support hand tucks under the grip
        // M1911 — tuned in the grip editor. See GRIP_NOTES.md for what each value means.
        // grip hip 1.159/0.428, aim 1.617/0.439, support aim 1.671/0.771, tilt 30,
        // wristFix (7.527, 1.673, -88.655), supportWristFix (-4.254, 29.164, 27.481),
        // rolls 105.709 / -93.582, mount (-0.022, 0.091, -0.031)
        new WeaponSpec("M1911", "Weapons/M1911", 34f, 0.200f, 8, 1.5f, 0.7f,
            new Vector3(-0.022f, 0.091f, -0.031f), new Vector3(0f, -90f, 0f), new Vector3(0f, 0.02f, 0.24f),
            new Vector3(0.19f, 1.159f, 0.428f), new Vector3(0.10f, 1.617f, 0.439f),
            new Vector3(0.14f, 1.10f, 0.40f), new Vector3(0.06f, 1.671f, 0.771f),
            new Vector3(0.15f, -0.16f, 0.32f), new Vector3(0f, -90f, 0f),
            30f, 105.709f, -93.582f,
            new Vector3(7.527f, 1.673f, -88.655f), new Vector3(-4.254f, 29.164f, 27.481f)),
    };


    public float range = 120f;
    public LayerMask hitMask = ~0;
    public Transform muzzle;               // set per weapon

    public int Index { get; private set; }
    public WeaponSpec Current => Loadout[Index];
    public int Ammo => ammo;
    public int Magazine => Current.mag;
    public bool Reloading => reloadAt > 0f && Time.time < reloadAt;
    public string HeldName => heldWeapon;
    public Transform HeldTransform => held != null ? held.transform : null;

    int ammo;
    float nextShot, reloadAt = -1f, nextSwitchAt;
    Light flash;
    LineRenderer tracer;
    float tracerOffAt;
    GameObject held;
    string heldWeapon;
    Transform socket;
    Transform handBone;

    void Awake()
    {
        // a GameObject can only hold one Light; reuse it instead of AddComponent returning null
        flash = GetComponent<Light>();
        if (flash == null) flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point; flash.range = 6f; flash.intensity = 0f;
        flash.color = new Color(1f, 0.85f, 0.55f);

        var t = new GameObject("Tracer");
        tracer = t.AddComponent<LineRenderer>();
        tracer.positionCount = 2;
        tracer.startWidth = tracer.endWidth = 0.012f;
        tracer.material = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.9f, 0.6f, 0.9f) };
        tracer.enabled = false;
    }

    void Start()
    {
        var model = GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null)
                    ?? GetComponentInChildren<Animator>(true);
        if (model != null && model.avatar != null)
        {
            var hand = model.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand != null)
            {
                var s = hand.Find("WeaponSocket");
                if (s == null)
                {
                    var go = new GameObject("WeaponSocket");
                    go.transform.SetParent(hand, false);
                    s = go.transform;
                }
                socket = s;
                handBone = hand;
            }
        }

        Equip(0, true);
    }

    public void Equip(int index, bool force = false)
    {
        if (!force && Time.time < nextSwitchAt) return;
        index = Mathf.Clamp(index, 0, Loadout.Length - 1);
        Index = index;
        nextSwitchAt = Time.time + 0.35f;

        if (held != null) Destroy(held);
        ammo = Current.mag;
        reloadAt = -1f;
        heldWeapon = Current.name;

        // clear strays (scene copies saved during play, previous equips) so only one gun can exist
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t == transform) continue;
            bool isWeaponRoot = t.name == "M1911" || t.name == "P90";
            if (!isWeaponRoot) continue;
            if (held != null && t.gameObject == held) continue;
            Destroy(t.gameObject);
        }

        var prefab = Resources.Load<GameObject>(Current.model);
        if (prefab == null) { Debug.LogWarning("missing weapon prefab " + Current.model); return; }

        held = Instantiate(prefab, socket != null ? socket : transform, false);
        held.name = Current.name;
        held.transform.localPosition = Current.mountPos;
        // fixed mount inside the hand; WeaponHold rotates the hand itself
        held.transform.localRotation = Quaternion.Euler(Current.mountEuler);
        foreach (var c in held.GetComponentsInChildren<Collider>(true)) Destroy(c);
        foreach (var r in held.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        var m = new GameObject("Muzzle");
        m.transform.SetParent(held.transform, false);
        m.transform.localPosition = Current.muzzlePos;
        muzzle = m.transform;
    }

    bool viewModel;   // weapon parented to the camera (first person)

    void UpdateViewModel()
    {
        var cam = Camera.main;
        var ots = cam != null ? cam.GetComponent<OverShoulderCamera>() : null;
        bool fp = ots != null && ots.firstPerson;
        if (held == null || fp == viewModel) return;
        viewModel = fp;

        if (fp)
        {
            held.transform.SetParent(cam.transform, false);
            held.transform.localPosition = Current.viewPos;
            held.transform.localRotation = Quaternion.Euler(Current.viewEuler);
        }
        else
        {
            if (socket == null)
            {
                var a = GetComponentsInChildren<Animator>(true).FirstOrDefault(x => x.runtimeAnimatorController != null);
                if (a != null && a.avatar != null)
                {
                    handBone = a.GetBoneTransform(HumanBodyBones.RightHand);
                    if (handBone != null) socket = handBone.Find("WeaponSocket") ?? new GameObject("WeaponSocket").transform;
                    if (socket != null && socket.parent == null) socket.SetParent(handBone, false);
                }
            }
            if (socket == null) return;
            held.transform.SetParent(socket, false);
            held.transform.localPosition = Current.mountPos;
            held.transform.localRotation = Quaternion.identity;
            held.transform.rotation = Quaternion.LookRotation(
                Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized, Vector3.up)
                * Quaternion.Euler(Current.mountEuler);
        }
    }

    void Update()
    {
        UpdateViewModel();
        if (flash.intensity > 0f) flash.intensity = Mathf.Max(0f, flash.intensity - Time.deltaTime * 30f);
        if (tracer.enabled && Time.time > tracerOffAt) tracer.enabled = false;

        var me = GetComponent<Combatant>();
        if (me != null && !me.Alive) return;

        bool fire = false, reload = false;
        int switchTo = -1;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        var mouse = Mouse.current;
        if (mouse != null)
        {
            fire = mouse.leftButton.isPressed;
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.1f) switchTo = (Index + (scroll > 0 ? 1 : Loadout.Length - 1)) % Loadout.Length;
        }
        if (kb != null)
        {
            if (kb.rKey.wasPressedThisFrame) reload = true;
            if (kb.digit1Key.wasPressedThisFrame) switchTo = 0;
            if (kb.digit2Key.wasPressedThisFrame) switchTo = 1;

        }
        if (pad != null)
        {
            if (pad.rightTrigger.isPressed) fire = true;
            if (pad.buttonWest.wasPressedThisFrame) reload = true;
            if (pad.rightShoulder.wasPressedThisFrame) switchTo = (Index + 1) % Loadout.Length;
        }
#else
        fire = Input.GetMouseButton(0);
        reload = Input.GetKeyDown(KeyCode.R);
        if (Input.GetKeyDown(KeyCode.Alpha1)) switchTo = 0;
        if (Input.GetKeyDown(KeyCode.Alpha2)) switchTo = 1;

#endif
        if (GripTuner.Open) { fire = false; reload = false; switchTo = -1; }   // tuning the UI is not shooting

        if (switchTo >= 0) { Equip(switchTo); return; }

        if (reload && !Reloading && ammo < Current.mag) reloadAt = Time.time + Current.reload;
        if (Reloading && Time.time >= reloadAt) { ammo = Current.mag; reloadAt = -1f; }

        if (fire && !Reloading && Time.time >= nextShot)
        {
            if (ammo <= 0) { reloadAt = Time.time + Current.reload; return; }
            nextShot = Time.time + Current.interval;
            ammo--;
            Shoot();
        }
    }

    void OnDisable()
    {
        if (tracer != null) tracer.enabled = false;
        if (flash != null) flash.intensity = 0f;
    }

    void Shoot()
    {
        var cam = Camera.main;
        if (cam == null) return;

        flash.transform.position = muzzle != null ? muzzle.position : cam.transform.position + cam.transform.forward * 0.5f;
        flash.intensity = 2.2f;

        Vector3 origin = cam.transform.position;
        Vector3 dir = Quaternion.Euler(
            Random.Range(-Current.spread, Current.spread) * 0.5f,
            Random.Range(-Current.spread, Current.spread) * 0.5f, 0f) * cam.transform.forward;

        var self = GetComponentInParent<Combatant>();
        var hits = Physics.RaycastAll(origin, dir, range, hitMask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        Vector3 end = origin + dir * range;
        foreach (var h in hits)
        {
            var c = h.collider.GetComponentInParent<Combatant>();
            if (c != null && c == self) continue;
            end = h.point;
            if (c != null && c.Alive && c != self) c.TakeDamage(Current.damage, self);
            break;
        }

        tracer.SetPosition(0, flash.transform.position);
        tracer.SetPosition(1, end);
        tracer.enabled = true;
        tracerOffAt = Time.time + 0.05f;
    }
}
