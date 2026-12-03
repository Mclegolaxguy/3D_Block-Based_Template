using UnityEngine;

/// <summary>
/// Movement, camera and interaction tuning for the first-person player. Changes apply immediately, even in Play Mode.
/// </summary>
[CreateAssetMenu(menuName = "Voxel Template/Player Profile", fileName = "PlayerProfile", order = 4)]
public class PlayerProfile : ScriptableObject
{
    [Header("Movement")]
    [Min(0f)] [SerializeField] private float walkSpeed = 5f;
    [Min(0f)] [SerializeField] private float sprintSpeed = 8f;
    [Tooltip("Negative value, in units/second².")]
    [SerializeField] private float gravity = -20f;
    [Tooltip("Jump apex height in blocks.")]
    [Min(0f)] [SerializeField] private float jumpHeight = 1.2f;

    [Header("Camera")]
    [Tooltip("Degrees of rotation per pixel of mouse movement.")]
    [Min(0f)] [SerializeField] private float mouseSensitivity = 0.1f;
    [Tooltip("Degrees per second at full gamepad stick deflection.")]
    [Min(0f)] [SerializeField] private float gamepadLookSpeed = 180f;
    [Range(0f, 90f)] [SerializeField] private float maxLookAngle = 90f;
    [SerializeField] private bool invertY = false;

    [Header("Block Interaction")]
    [Tooltip("Maximum distance in blocks the player can break/place.")]
    [Min(0.5f)] [SerializeField] private float reach = 5f;
    [Tooltip("Seconds between repeated actions while the button is held. 0 = one action per press.")]
    [Min(0f)] [SerializeField] private float repeatInterval = 0.25f;

    public float WalkSpeed => walkSpeed;
    public float SprintSpeed => sprintSpeed;
    public float Gravity => gravity;
    public float JumpHeight => jumpHeight;
    public float MouseSensitivity => mouseSensitivity;
    public float GamepadLookSpeed => gamepadLookSpeed;
    public float MaxLookAngle => maxLookAngle;
    public bool InvertY => invertY;
    public float Reach => reach;
    public float RepeatInterval => repeatInterval;

    public void Configure(float walk, float sprint, float grav, float jump, float reachDistance)
    {
        walkSpeed = walk;
        sprintSpeed = sprint;
        gravity = grav;
        jumpHeight = jump;
        reach = reachDistance;
    }
}
