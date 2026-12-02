using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// First-person movement driven by Input System actions and a <see cref="PlayerProfile"/>.
/// Rebind controls in the Input Actions asset; tune movement in the Player Profile asset.
/// Player input is ignored while the cursor is unlocked (e.g. a menu is open).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : MonoBehaviour
{
    [Header("Configuration")]
    [Tooltip("Movement and camera tuning. Changes apply immediately, even in Play Mode.")]
    [SerializeField] private PlayerProfile profile;

    [Header("References")]
    [Tooltip("Camera pitched by mouse/stick Y. Defaults to Camera.main.")]
    [SerializeField] private Transform playerCamera;

    [Tooltip("Optional. When assigned, the player is held in place until the chunk below them has been built, so they never fall through an unloaded world.")]
    [SerializeField] private WorldManager worldManager;

    [Header("Input Actions")]
    [SerializeField] private InputActionReference moveAction;
    [SerializeField] private InputActionReference lookAction;
    [SerializeField] private InputActionReference jumpAction;
    [SerializeField] private InputActionReference sprintAction;

    [Header("Cursor")]
    [Tooltip("Lock and hide the cursor when Play Mode starts.")]
    [SerializeField] private bool lockCursorOnStart = true;

    private CharacterController controller;
    private Vector3 velocity;
    private float pitch;

    public PlayerProfile Profile => profile;
    public float Yaw => transform.eulerAngles.y;
    public float Pitch => pitch;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();

        // WorldManager falls back to the 'Player' tag when no transform is assigned.
        if (!CompareTag("Player")) tag = "Player";

        if (playerCamera == null && Camera.main != null) playerCamera = Camera.main.transform;
        if (profile == null) Debug.LogError("FirstPersonController: No Player Profile assigned.", this);
    }

    private void OnEnable()
    {
        EnableAction(moveAction);
        EnableAction(lookAction);
        EnableAction(jumpAction);
        EnableAction(sprintAction);
    }

    private void Start()
    {
        if (lockCursorOnStart)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private void Update()
    {
        if (profile == null) return;

        // Wait for terrain to exist under the player before simulating.
        if (worldManager != null && !worldManager.IsChunkReadyAt(transform.position)) return;

        bool hasControl = Cursor.lockState == CursorLockMode.Locked;
        if (hasControl) UpdateLook();

        bool isGrounded = controller.isGrounded;
        if (isGrounded && velocity.y < 0f) velocity.y = -2f;

        Vector2 moveInput = hasControl ? ReadVector2(moveAction) : Vector2.zero;
        bool sprinting = hasControl && IsPressed(sprintAction);
        float speed = sprinting ? profile.SprintSpeed : profile.WalkSpeed;
        Vector3 move = transform.right * moveInput.x + transform.forward * moveInput.y;
        controller.Move(Vector3.ClampMagnitude(move, 1f) * speed * Time.deltaTime);

        if (hasControl && isGrounded && WasPressed(jumpAction))
        {
            velocity.y = Mathf.Sqrt(profile.JumpHeight * -2f * profile.Gravity);
        }

        velocity.y += profile.Gravity * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
    }

    private void UpdateLook()
    {
        if (lookAction == null || lookAction.action == null) return;
        Vector2 raw = lookAction.action.ReadValue<Vector2>();

        // Mouse delta is in pixels per frame; sticks are -1..1 and need scaling by time.
        bool fromPointer = lookAction.action.activeControl?.device is Pointer;
        Vector2 delta = fromPointer ? raw * profile.MouseSensitivity : raw * (profile.GamepadLookSpeed * Time.deltaTime);

        pitch += profile.InvertY ? delta.y : -delta.y;
        pitch = Mathf.Clamp(pitch, -profile.MaxLookAngle, profile.MaxLookAngle);
        if (playerCamera != null) playerCamera.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        transform.Rotate(Vector3.up * delta.x);
    }

    /// <summary>Moves the player instantly (CharacterController must be disabled to teleport).</summary>
    public void Teleport(Vector3 position, float yaw, float cameraPitch = 0f)
    {
        controller.enabled = false;
        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        controller.enabled = true;
        velocity = Vector3.zero;
        pitch = Mathf.Clamp(cameraPitch, -90f, 90f);
        if (playerCamera != null) playerCamera.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    private static void EnableAction(InputActionReference reference)
    {
        if (reference != null && reference.action != null) reference.action.Enable();
    }

    private static Vector2 ReadVector2(InputActionReference reference) =>
        reference != null && reference.action != null ? reference.action.ReadValue<Vector2>() : Vector2.zero;

    private static bool IsPressed(InputActionReference reference) =>
        reference != null && reference.action != null && reference.action.IsPressed();

    private static bool WasPressed(InputActionReference reference) =>
        reference != null && reference.action != null && reference.action.WasPressedThisFrame();
}
