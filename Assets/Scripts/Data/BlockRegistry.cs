using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ordered list of every block available to a world.
/// Runtime block IDs are: 0 = Air (implicit, always present), 1..N = entries in this list.
/// Save files store <see cref="BlockDefinition.BlockId"/> strings, so reordering this list is save-safe.
/// </summary>
[CreateAssetMenu(menuName = "Voxel Template/Block Registry", fileName = "BlockRegistry", order = 1)]
public class BlockRegistry : ScriptableObject
{
    public const byte AirId = 0;
    public const string AirBlockId = "air";
    /// <summary>Block IDs are stored as bytes; ID 0 is reserved for Air.</summary>
    public const int MaxBlocks = 255;

    [Tooltip("All blocks in the world. The first entry receives runtime ID 1 (ID 0 is always Air).")]
    [SerializeField] private List<BlockDefinition> blocks = new List<BlockDefinition>();

    [Tooltip("Used for blocks without a material assigned.")]
    [SerializeField] private Material fallbackMaterial;

    private Dictionary<BlockDefinition, byte> idByDefinition;
    private Dictionary<string, byte> idByBlockId;

    public IReadOnlyList<BlockDefinition> Blocks => blocks;
    public Material FallbackMaterial => fallbackMaterial;

    /// <summary>Total number of runtime IDs including Air.</summary>
    public int IdCount => Mathf.Min(blocks.Count, MaxBlocks) + 1;

    public BlockDefinition GetBlock(byte id)
    {
        if (id == AirId || id > blocks.Count) return null;
        return blocks[id - 1];
    }

    public byte GetId(BlockDefinition definition)
    {
        if (definition == null) return AirId;
        EnsureLookups();
        return idByDefinition.TryGetValue(definition, out byte id) ? id : AirId;
    }

    public bool TryGetIdByBlockId(string blockId, out byte id)
    {
        id = AirId;
        if (string.IsNullOrEmpty(blockId)) return false;
        if (string.Equals(blockId, AirBlockId, StringComparison.OrdinalIgnoreCase)) return true;
        EnsureLookups();
        return idByBlockId.TryGetValue(blockId, out id);
    }

    public string GetBlockId(byte id)
    {
        BlockDefinition definition = GetBlock(id);
        return definition == null ? AirBlockId : definition.BlockId;
    }

    public void SetBlocks(List<BlockDefinition> newBlocks, Material fallback)
    {
        blocks = newBlocks;
        fallbackMaterial = fallback;
        InvalidateLookups();
    }

    public void InvalidateLookups()
    {
        idByDefinition = null;
        idByBlockId = null;
    }

    private void EnsureLookups()
    {
        if (idByDefinition != null) return;
        idByDefinition = new Dictionary<BlockDefinition, byte>();
        idByBlockId = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        int count = Mathf.Min(blocks.Count, MaxBlocks);
        for (int i = 0; i < count; i++)
        {
            BlockDefinition definition = blocks[i];
            if (definition == null) continue;
            byte id = (byte)(i + 1);
            if (!idByDefinition.ContainsKey(definition)) idByDefinition[definition] = id;
            if (!string.IsNullOrEmpty(definition.BlockId) && !idByBlockId.ContainsKey(definition.BlockId)) idByBlockId[definition.BlockId] = id;
        }
    }

    /// <summary>Returns human readable problems. Empty list = valid.</summary>
    public List<string> Validate()
    {
        List<string> problems = new List<string>();
        if (blocks.Count == 0) problems.Add("Registry has no blocks.");
        if (blocks.Count > MaxBlocks) problems.Add($"Registry has {blocks.Count} blocks; the maximum is {MaxBlocks} (byte IDs, 0 = Air). Extra blocks are ignored.");

        HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<BlockDefinition> seenDefs = new HashSet<BlockDefinition>();
        for (int i = 0; i < blocks.Count; i++)
        {
            BlockDefinition definition = blocks[i];
            if (definition == null) { problems.Add($"Element {i} is empty."); continue; }
            if (!seenDefs.Add(definition)) problems.Add($"'{definition.name}' is listed more than once.");
            if (string.IsNullOrWhiteSpace(definition.BlockId)) problems.Add($"'{definition.name}' has no Block Id.");
            else if (string.Equals(definition.BlockId, AirBlockId, StringComparison.OrdinalIgnoreCase)) problems.Add($"'{definition.name}' uses the reserved id '{AirBlockId}'.");
            else if (!seenIds.Add(definition.BlockId)) problems.Add($"Duplicate Block Id '{definition.BlockId}' ('{definition.name}').");
            if (definition.Material == null && fallbackMaterial == null) problems.Add($"'{definition.name}' has no material and the registry has no fallback material.");
        }
        return problems;
    }

    private void OnValidate() => InvalidateLookups();
}
