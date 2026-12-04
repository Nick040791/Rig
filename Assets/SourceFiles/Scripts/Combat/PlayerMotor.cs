using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Camera-relative WASD locomotion for the player. Works with or without an Animator.
[RequireComponent(typeof(CharacterController))]
public class PlayerMotor : MonoBehaviour
{
    public float walkSpeed = 3.2f;
    public float sprintSpeed = 5.6f;
    public float jumpHeight = 1.1f;
    public float gravity = -22f;
    public float turnSpeed = 14f;
    public Transform cameraTransform;
    public float bobAmplitude = 0.02f;

    CharacterController cc;
    Animator anim;
    Vector3 velocity;
    Vector3 lastGrounded;
    float bobPhase;
    Vector3 baseLocalPos;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        anim = GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.runtimeAnimatorController != null)
               ?? GetComponentInChildren<Animator>(true);
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
    }

    void Update()
    {
        Vector2 move = Vector2.zero;
        bool sprint = false, jump = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
            sprint = kb.leftShiftKey.isPressed;
            jump = kb.spaceKey.wasPressedThisFrame;
        }
        if (pad != null)
        {
            // left stick only: the right stick is the camera, and its drift used to keep the walk playing
            var stick = pad.leftStick.ReadValue();
            if (stick.magnitude > 0.18f) move = stick;
            sprint |= pad.leftStickButton.isPressed;
            jump |= pad.buttonSouth.wasPressedThisFrame;
        }
#else
        move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        sprint = Input.GetKey(KeyCode.LeftShift);
        jump = Input.GetKeyDown(KeyCode.Space);
#endif
        if (move.sqrMagnitude > 1f) move.Normalize();

        // move relative to where the camera looks
        Vector3 fwd = Vector3.forward, right = Vector3.right;
        if (cameraTransform != null)
        {
            fwd = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            right = Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized;
        }
        Vector3 dir = (fwd * move.y + right * move.x);
        float speed = sprint ? sprintSpeed : walkSpeed;

        if (cc.isGrounded)
        {
            if (velocity.y < 0f) velocity.y = -2f;
            lastGrounded = transform.position;
        }
        else if (transform.position.y < (lastGrounded.y - 25f) || transform.position.y < -30f)
        {
            // fell out of the level (open edge / hole): put the player back on solid ground
            cc.enabled = false;
            transform.position = new Vector3(lastGrounded.x, lastGrounded.y + 0.2f, lastGrounded.z);
            cc.enabled = true;
            velocity = Vector3.zero;
        }
        if (jump && cc.isGrounded) velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
        velocity.y += gravity * Time.deltaTime;

        cc.Move((dir * speed + Vector3.up * velocity.y) * Time.deltaTime);

        if (anim != null) anim.SetFloat("Speed", dir.sqrMagnitude > 0.01f ? speed : 0f, 0.12f, Time.deltaTime);

        bool firstPerson = cameraTransform != null && cameraTransform.GetComponent<OverShoulderCamera>() != null
                           && cameraTransform.GetComponent<OverShoulderCamera>().firstPerson;

        if (firstPerson)
        {
            // body follows the view in first person, otherwise the character yaws away from what you see
            var lookFp = Quaternion.LookRotation(fwd, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookFp, 1f - Mathf.Exp(-turnSpeed * 2f * Time.deltaTime));
        }
        else if (dir.sqrMagnitude > 0.01f)
        {
            var look = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
            bobPhase += Time.deltaTime * (sprint ? 13f : 9f);
        }
        else bobPhase = Mathf.Lerp(bobPhase, 0f, Time.deltaTime * 6f);
    }
}
