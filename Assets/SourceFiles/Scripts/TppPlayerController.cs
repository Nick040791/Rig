using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Minimal 3P shooter locomotion: camera-relative WASD, sprint, gravity,
/// drives the Animator's Speed blend parameter. Root motion stays off — this moves the root.</summary>
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(Animator))]
public class TppPlayerController : MonoBehaviour
{
    public float walkSpeed = 0.95f;   // matches the baked stride (~0.9 m per cycle)
    public float runSpeed = 2.6f;
    public float accel = 14f;
    public float turnLerp = 12f;
    public float gravity = -20f;
    public Transform cameraTransform;

    [Header("Test hook")]
    public bool useDebugInput;
    public Vector2 debugMove;
    public bool debugSprint;

    CharacterController cc;
    Animator anim;
    float vy;
    Vector3 planarVelocity;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        anim = GetComponent<Animator>();
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        anim.SetBool("Aiming", true);      // start shouldered
    }

    void Update()
    {
        Vector2 input = Vector2.zero;
        bool sprint = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) input.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) input.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) input.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) input.x -= 1f;
            sprint = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
        }
#else
        input = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        sprint = Input.GetKey(KeyCode.LeftShift);
#endif

        if (useDebugInput)
        {
            input = debugMove;
            sprint = debugSprint;
        }

        // camera-relative basis, flattened to the ground plane
        Vector3 fwd = cameraTransform != null
            ? Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized
            : Vector3.forward;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

        Vector3 wish = fwd * input.y + right * input.x;
        float wishMag = Mathf.Clamp01(wish.magnitude);

        float targetSpeed = wishMag > 0.01f ? (sprint ? runSpeed : walkSpeed) : 0f;
        Vector3 targetVel = wishMag > 0.01f ? wish.normalized * targetSpeed : Vector3.zero;
        planarVelocity = Vector3.MoveTowards(planarVelocity, targetVel, accel * Time.deltaTime);

        if (wishMag > 0.01f)
        {
            var targetRot = Quaternion.LookRotation(wish.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnLerp * Time.deltaTime));
        }

        if (cc.isGrounded && vy < 0f) vy = -2f;
        vy += gravity * Time.deltaTime;

        cc.Move((planarVelocity + Vector3.up * vy) * Time.deltaTime);

        // Speed param: 0 idle, 2 walk, 5 run (blend tree thresholds)
        float p = planarVelocity.magnitude;
        float speedParam = p < 0.15f ? 0f : Mathf.Lerp(2f, 5f, Mathf.InverseLerp(walkSpeed, runSpeed, p));
        anim.SetFloat("Speed", Mathf.Lerp(anim.GetFloat("Speed"), speedParam, 1f - Mathf.Exp(-10f * Time.deltaTime)));
    }
}
