using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// Breaks and places blocks from the camera's view and lets the player choose which block to place.
/// Respects BlockDefinition.IsBreakable / IsPlaceable. Attach to the player camera.
/// </summary>
[RequireComponent(typeof(Camera))]
public class PlayerVoxelInteractor : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private WorldManager worldManager;

    [Tooltip("Reach and repeat-rate tuning.")]
    [SerializeField] private PlayerProfile profile;

    [Tooltip("The player's collider. Prevents placing blocks inside the player.")]
    [SerializeField] private Collider playerCollider;

    [Header("Input Actions")]
    [SerializeField] private InputActionReference breakAction;
    [SerializeField] private InputActionReference placeAction;
    [SerializeField] private InputActionReference nextBlockAction;
    [SerializeField] private InputActionReference previousBlockAction;
    [Tooltip("Axis (e.g. mouse scroll) that cycles the selected block.")]
    [SerializeField] private InputActionReference cycleBlockAction;

    [Header("Selection")]
    [Tooltip("Block placed on Place. Defaults to the first placeable block in the registry.")]
    [SerializeField] private BlockDefinition selectedBlock;

    [Header("HUD")]
    [SerializeField] private bool showHud = true;
    [SerializeField] private Color crosshairColor = Color.white;

    [Header("Events")]
    [SerializeField] private UnityEvent<Vector3Int, BlockDefinition> onBlockBroken = new UnityEvent<Vector3Int, BlockDefinition>();
    [SerializeField] private UnityEvent<Vector3Int, BlockDefinition> onBlockPlaced = new UnityEvent<Vector3Int, BlockDefinition>();

    private readonly List<BlockDefinition> placeableBlocks = new List<BlockDefinition>();
    private BlockRegistry cachedRegistry;
    private int cachedRegistryCount = -1;
    private Camera cam;
    private float nextRepeatTime;
    private GUIStyle hudStyle;

    public BlockDefinition SelectedBlock
    {
        get => selectedBlock;
        set => selectedBlock = value;
    }

    public UnityEvent<Vector3Int, BlockDefinition> OnBlockBroken => onBlockBroken;
    public UnityEvent<Vector3Int, BlockDefinition> OnBlockPlaced => onBlockPlaced;

    private void Awake()
    {
        cam = GetComponent<Camera>();
        if (worldManager == null) Debug.LogError("PlayerVoxelInteractor: No WorldManager assigned.", this);
        if (profile == null) Debug.LogError("PlayerVoxelInteractor: No Player Profile assigned.", this);
    }

    private void OnEnable()
    {
        EnableAction(breakAction);
        EnableAction(placeAction);
        EnableAction(nextBlockAction);
        EnableAction(previousBlockAction);
        EnableAction(cycleBlockAction);
    }

    private void Update()
    {
        if (worldManager == null || profile == null || !worldManager.IsGenerated) return;
        if (Cursor.lockState != CursorLockMode.Locked) return; // a menu owns the mouse

        RefreshPlaceableBlocks();
        UpdateSelection();

        if (ShouldAct(breakAction)) TryBreak();
        else if (ShouldAct(placeAction)) TryPlace();
    }

    private bool ShouldAct(InputActionReference reference)
    {
        if (reference == null || reference.action == null) return false;
        InputAction action = reference.action;
        if (action.WasPressedThisFrame())
        {
            nextRepeatTime = Time.time + profile.RepeatInterval;
            return true;
        }
        if (profile.RepeatInterval > 0f && action.IsPressed() && Time.time >= nextRepeatTime)
        {
            nextRepeatTime = Time.time + profile.RepeatInterval;
            return true;
        }
        return false;
    }

    private bool TryRaycast(out Vector3Int targetBlock, out Vector3Int adjacentBlock)
    {
        targetBlock = adjacentBlock = default;
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        if (!Physics.Raycast(ray, out RaycastHit hit, profile.Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
        if (!hit.collider.TryGetComponent(out Chunk _)) return false;

        // Step half a block into / out of the hit face to find the voxel.
        targetBlock = Vector3Int.FloorToInt(hit.point - hit.normal * 0.5f);
        adjacentBlock = Vector3Int.FloorToInt(hit.point + hit.normal * 0.5f);
        return true;
    }

    public bool TryBreak()
    {
        if (!TryRaycast(out Vector3Int target, out _)) return false;
        BlockDefinition block = worldManager.GetBlockDefinition(target);
        if (block == null || !block.IsBreakable) return false;
        if (!worldManager.SetBlock(target, BlockRegistry.AirId)) return false;
        onBlockBroken.Invoke(target, block);
        return true;
    }

    public bool TryPlace()
    {
        if (selectedBlock == null || !TryRaycast(out _, out Vector3Int target)) return false;
        if (worldManager.Registry.GetId(selectedBlock) == BlockRegistry.AirId) return false; // not in this world's registry

        if (playerCollider != null)
        {
            Bounds blockBounds = new Bounds(target + Vector3.one * 0.5f, Vector3.one * 0.98f);
            if (playerCollider.bounds.Intersects(blockBounds)) return false;
        }

        if (!worldManager.TryGetBlock(target, out byte existing) || existing != BlockRegistry.AirId) return false;
        if (!worldManager.SetBlock(target, selectedBlock)) return false;
        onBlockPlaced.Invoke(target, selectedBlock);
        return true;
    }

    private void UpdateSelection()
    {
        int step = 0;
        if (nextBlockAction != null && nextBlockAction.action != null && nextBlockAction.action.WasPressedThisFrame()) step++;
        if (previousBlockAction != null && previousBlockAction.action != null && previousBlockAction.action.WasPressedThisFrame()) step--;
        if (cycleBlockAction != null && cycleBlockAction.action != null)
        {
            float scroll = cycleBlockAction.action.ReadValue<float>();
            if (scroll > 0.01f) step--;
            else if (scroll < -0.01f) step++;
        }
        if (step != 0) CycleSelection(step);
    }

    public void CycleSelection(int step)
    {
        if (placeableBlocks.Count == 0) return;
        int index = Mathf.Max(0, placeableBlocks.IndexOf(selectedBlock));
        index = ((index + step) % placeableBlocks.Count + placeableBlocks.Count) % placeableBlocks.Count;
        selectedBlock = placeableBlocks[index];
    }

    private void RefreshPlaceableBlocks()
    {
        BlockRegistry registry = worldManager.Registry;
        if (registry == cachedRegistry && registry != null && registry.Blocks.Count == cachedRegistryCount) return;

        cachedRegistry = registry;
        cachedRegistryCount = registry != null ? registry.Blocks.Count : -1;
        placeableBlocks.Clear();
        if (registry == null) return;
        foreach (BlockDefinition block in registry.Blocks)
        {
            if (block != null && block.IsPlaceable) placeableBlocks.Add(block);
        }
        if ((selectedBlock == null || !placeableBlocks.Contains(selectedBlock)) && placeableBlocks.Count > 0) selectedBlock = placeableBlocks[0];
    }

    private void OnGUI()
    {
        if (!showHud || Cursor.lockState != CursorLockMode.Locked) return;

        Color previous = GUI.color;
        GUI.color = crosshairColor;
        float cx = Screen.width * 0.5f;
        float cy = Screen.height * 0.5f;
        GUI.DrawTexture(new Rect(cx - 8f, cy - 1f, 16f, 2f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(cx - 1f, cy - 8f, 2f, 16f), Texture2D.whiteTexture);
        GUI.color = previous;

        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
        }
        string blockName = selectedBlock != null ? selectedBlock.DisplayName : "None";
        GUI.Box(new Rect(cx - 160f, Screen.height - 48f, 320f, 32f), $"Block: {blockName}   (scroll / 1 / 2 to change)", hudStyle);
    }

    private static void EnableAction(InputActionReference reference)
    {
        if (reference != null && reference.action != null) reference.action.Enable();
    }
}
