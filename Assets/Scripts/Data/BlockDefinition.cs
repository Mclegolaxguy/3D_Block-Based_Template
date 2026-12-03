using UnityEngine;

/// <summary>
/// One block type. Create via Assets > Create > Voxel Template > Block Definition,
/// then add it to a BlockRegistry to make it available to the world.
/// </summary>
[CreateAssetMenu(menuName = "Voxel Template/Block Definition", fileName = "NewBlock", order = 0)]
public class BlockDefinition : ScriptableObject
{
    public const int FaceCount = 6;

    // Face order used by the mesher: 0 Front(+Z), 1 Back(-Z), 2 Top(+Y), 3 Bottom(-Y), 4 Left(-X), 5 Right(+X)
    public static readonly string[] FaceNames = { "Front (+Z)", "Back (-Z)", "Top (+Y)", "Bottom (-Y)", "Left (-X)", "Right (+X)" };

    [Header("Identity")]
    [Tooltip("Stable identifier written into save files. Changing it after release breaks existing saves.")]
    [SerializeField] private string blockId = "new_block";

    [Tooltip("Human readable name shown in UI.")]
    [SerializeField] private string displayName = "New Block";

    [Header("Gameplay")]
    [Tooltip("Can the player break this block? (e.g. disable for bedrock)")]
    [SerializeField] private bool isBreakable = true;

    [Tooltip("Does this block appear in the player's block selection?")]
    [SerializeField] private bool isPlaceable = true;

    [Header("Rendering  (requires world regeneration)")]
    [Tooltip("Transparent blocks do not hide the faces of neighbouring blocks (glass, leaves, ice).")]
    [SerializeField] private bool isTransparent = false;

    [Tooltip("Material used for this block. Blocks sharing a material are batched into one submesh.")]
    [SerializeField] private Material material;

    [Tooltip("Number of tiles across one side of the material's texture atlas. Use 1 for a single texture.")]
    [Min(1)]
    [SerializeField] private int atlasSizeInTiles = 1;

    [Tooltip("Use different atlas tiles / tints for each face instead of one for all faces.")]
    [SerializeField] private bool separateFaces = false;

    [Tooltip("Atlas tile (column, row from bottom) used on all faces when Separate Faces is off.")]
    [SerializeField] private Vector2Int allFacesTile = Vector2Int.zero;

    [Tooltip("Tint used on all faces when Separate Faces is off.")]
    [SerializeField] private Color allFacesTint = Color.white;

    [Tooltip("Per-face atlas tiles in order: Front, Back, Top, Bottom, Left, Right.")]
    [SerializeField] private Vector2Int[] faceTiles = new Vector2Int[FaceCount];

    [Tooltip("Per-face tints in order: Front, Back, Top, Bottom, Left, Right.")]
    [SerializeField] private Color[] faceTints = { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white };

    public string BlockId => blockId;
    public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
    public bool IsBreakable => isBreakable;
    public bool IsPlaceable => isPlaceable;
    public bool IsTransparent => isTransparent;
    public Material Material => material;
    public int AtlasSizeInTiles => Mathf.Max(1, atlasSizeInTiles);
    public bool SeparateFaces => separateFaces;

    public Vector2Int GetFaceTile(int face)
    {
        if (!separateFaces || faceTiles == null || face < 0 || face >= faceTiles.Length) return allFacesTile;
        return faceTiles[face];
    }

    public Color GetFaceTint(int face)
    {
        if (!separateFaces || faceTints == null || face < 0 || face >= faceTints.Length) return allFacesTint;
        return faceTints[face];
    }

    /// <summary>Editor/migration helper to configure a block in one call.</summary>
    public void Configure(string id, string display, bool breakable, bool placeable, bool transparent,
        Material mat, int atlasSize, bool separate, Vector2Int singleTile, Color singleTint,
        Vector2Int[] tiles, Color[] tints)
    {
        blockId = id;
        displayName = display;
        isBreakable = breakable;
        isPlaceable = placeable;
        isTransparent = transparent;
        material = mat;
        atlasSizeInTiles = Mathf.Max(1, atlasSize);
        separateFaces = separate;
        allFacesTile = singleTile;
        allFacesTint = singleTint;
        if (tiles != null && tiles.Length == FaceCount) faceTiles = tiles;
        if (tints != null && tints.Length == FaceCount) faceTints = tints;
    }

    private void OnValidate()
    {
        if (faceTiles == null || faceTiles.Length != FaceCount) System.Array.Resize(ref faceTiles, FaceCount);
        if (faceTints == null || faceTints.Length != FaceCount)
        {
            int oldLength = faceTints == null ? 0 : faceTints.Length;
            System.Array.Resize(ref faceTints, FaceCount);
            for (int i = oldLength; i < FaceCount; i++) faceTints[i] = Color.white;
        }
        if (string.IsNullOrWhiteSpace(blockId)) blockId = name.ToLowerInvariant().Replace(' ', '_');
    }
}
