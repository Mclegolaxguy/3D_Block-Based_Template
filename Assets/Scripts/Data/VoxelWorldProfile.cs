using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Top-level world preset. Assign one to a WorldManager to define an entire game world.
/// Duplicate it to create variants (flat world, sky islands, ...).
/// </summary>
[CreateAssetMenu(menuName = "Voxel Template/World Profile", fileName = "VoxelWorldProfile", order = 3)]
public class VoxelWorldProfile : ScriptableObject
{
    [Header("Content")]
    [Tooltip("Every block that exists in this world.")]
    [SerializeField] private BlockRegistry blockRegistry;

    [Tooltip("Procedural generation rules for this world.")]
    [SerializeField] private TerrainGenerationProfile terrainProfile;

    [Header("Chunk Dimensions  (requires regeneration · changes break existing saves)")]
    [Tooltip("Blocks along X and Z in one chunk.")]
    [Range(8, 64)]
    [SerializeField] private int chunkWidth = 16;

    [Tooltip("World height in blocks.")]
    [Range(16, 256)]
    [SerializeField] private int chunkHeight = 64;

    [Header("Streaming  (applies immediately)")]
    [Tooltip("Chunk radius kept loaded around the player.")]
    [Range(1, 32)]
    [SerializeField] private int renderDistance = 6;

    [Tooltip("Maximum chunks spawned per frame. Higher = faster loading, more frame spikes.")]
    [Range(1, 16)]
    [SerializeField] private int chunksPerFrame = 2;

    public BlockRegistry BlockRegistry => blockRegistry;
    public TerrainGenerationProfile TerrainProfile => terrainProfile;
    public int ChunkWidth => chunkWidth;
    public int ChunkHeight => chunkHeight;
    public int RenderDistance { get => renderDistance; set => renderDistance = Mathf.Clamp(value, 1, 32); }
    public int ChunksPerFrame => chunksPerFrame;

    public void Configure(BlockRegistry registry, TerrainGenerationProfile terrain, int width, int height, int distance, int perFrame)
    {
        blockRegistry = registry;
        terrainProfile = terrain;
        chunkWidth = width;
        chunkHeight = height;
        renderDistance = distance;
        chunksPerFrame = perFrame;
    }

    /// <summary>Validates this profile and everything it references.</summary>
    public List<string> Validate()
    {
        List<string> problems = new List<string>();
        if (blockRegistry == null) problems.Add("No Block Registry assigned.");
        else problems.AddRange(blockRegistry.Validate());
        if (terrainProfile == null) problems.Add("No Terrain Generation Profile assigned.");
        else problems.AddRange(terrainProfile.Validate(blockRegistry, chunkHeight));

        long voxelsLoaded = (long)chunkWidth * chunkWidth * chunkHeight * (long)(Mathf.PI * renderDistance * renderDistance);
        if (voxelsLoaded > 60_000_000) problems.Add($"~{voxelsLoaded / 1_000_000}M voxels will be loaded. Consider a smaller render distance or chunk size.");
        return problems;
    }
}
