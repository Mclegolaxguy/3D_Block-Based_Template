using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One layer / shape in the terrain feature tree. The tree is stored as a flat, ordered outline:
/// a feature's children are the entries directly below it with a higher <see cref="nestLevel"/>.
/// Children are constrained to their parent's vertical range.
/// </summary>
[Serializable]
public class TerrainFeature
{
    [Tooltip("Display label for organising this feature.")]
    public string featureName = "New Feature";

    [Tooltip("Outline depth. 0 = root feature. A feature becomes a child of the nearest entry above it with a nest level one lower.")]
    [Min(0)] public int nestLevel = 0;

    [Tooltip("Block placed by this feature. Must be in the world's Block Registry. Empty = carve Air.")]
    public BlockDefinition block;

    [Tooltip("True = replaces existing blocks in range. False = only fills Air (sand-like stacking).")]
    public bool overrideExisting = true;

    [Tooltip("True = 2D height-map column. False = 3D noise volume (pockets, veins, caves).")]
    public bool useSpike = true;

    [Tooltip("Inclusive lower Y boundary for this feature.")]
    public int boundingBottomY = 0;

    [Tooltip("Inclusive upper Y boundary for this feature.")]
    public int boundingTopY = 16;

    [Tooltip("Maximum blocks this feature may protrude outside its bounding range.")]
    [Min(0)] public int maxProtrusion = 0;

    [Tooltip("Maximum height (columns) or strength (volumes) of the feature.")]
    public float noiseAmplitude = 8f;

    [Range(0f, 1f)]
    [Tooltip("Noise scale: low = smooth/wide, high = steep/narrow.")]
    public float yFrequency = 0.25f;

    [Range(0f, 1f)]
    [Tooltip("Coverage: 0 = never appears, 1 = appears everywhere.")]
    public float xFrequency = 1f;

    [Tooltip("Transition width in blocks between regional variations. (Reserved for biome blending.)")]
    [Min(0)] public int blendDistance = 0;

    [Range(0f, 1f)]
    [Tooltip("Border pattern: low = smooth waves, high = spotty. (Reserved for biome blending.)")]
    public float blendFrequency = 0.2f;

    [Range(0f, 1f)]
    [Tooltip("Shifts where the transition boundary sits. (Reserved for biome blending.)")]
    public float blendBias = 0.5f;

    public TerrainFeature Clone() => (TerrainFeature)MemberwiseClone();
}

/// <summary>
/// Procedural generation settings. Every change here requires the world to be regenerated.
/// </summary>
[CreateAssetMenu(menuName = "Voxel Template/Terrain Generation Profile", fileName = "TerrainGenerationProfile", order = 2)]
public class TerrainGenerationProfile : ScriptableObject
{
    [Header("Seed")]
    [Tooltip("Deterministic seed. The same seed + profile always produces the same world.")]
    [SerializeField] private int seed = 0;

    [Tooltip("Pick a random seed every time a new world is generated (loaded saves keep their seed).")]
    [SerializeField] private bool randomizeSeed = false;

    [Header("Feature Outline  (evaluated top to bottom)")]
    [Tooltip("Ordered features. Use Nest Level to make a feature a child of the one above it.")]
    [SerializeField] private List<TerrainFeature> features = new List<TerrainFeature>();

    public int Seed { get => seed; set => seed = value; }
    public bool RandomizeSeed => randomizeSeed;
    public List<TerrainFeature> Features => features;

    public void SetFeatures(List<TerrainFeature> newFeatures, int newSeed)
    {
        features = newFeatures;
        seed = newSeed;
    }

    /// <summary>
    /// Resolves the parent index of every feature (-1 = root). Invalid nest-level jumps are clamped
    /// so a feature can never be more than one level deeper than the entry above it.
    /// </summary>
    public int[] ResolveParents(out int[] effectiveLevels)
    {
        int[] parents = new int[features.Count];
        effectiveLevels = new int[features.Count];
        List<int> stack = new List<int>(); // stack[level] = feature index currently open at that level
        for (int i = 0; i < features.Count; i++)
        {
            int level = features[i] == null ? 0 : Mathf.Clamp(features[i].nestLevel, 0, stack.Count);
            if (stack.Count > level) stack.RemoveRange(level, stack.Count - level);
            parents[i] = level == 0 ? -1 : stack[level - 1];
            effectiveLevels[i] = level;
            stack.Add(i);
        }
        return parents;
    }

    public List<string> Validate(BlockRegistry registry, int chunkHeight)
    {
        List<string> problems = new List<string>();
        if (features.Count == 0) problems.Add("Terrain profile has no features; the world will be empty.");
        ResolveParents(out int[] levels);
        for (int i = 0; i < features.Count; i++)
        {
            TerrainFeature feature = features[i];
            if (feature == null) continue;
            string label = string.IsNullOrEmpty(feature.featureName) ? $"Feature {i}" : feature.featureName;
            if (levels[i] != feature.nestLevel) problems.Add($"'{label}' nest level {feature.nestLevel} has no parent; treated as level {levels[i]}.");
            if (feature.block != null && registry != null && registry.GetId(feature.block) == BlockRegistry.AirId)
                problems.Add($"'{label}' uses block '{feature.block.name}', which is not in the Block Registry (it will generate Air).");
            if (feature.boundingBottomY > feature.boundingTopY) problems.Add($"'{label}' has Bottom Y above Top Y.");
            if (feature.boundingBottomY >= chunkHeight) problems.Add($"'{label}' starts above the world height ({chunkHeight}).");
        }
        return problems;
    }
}
