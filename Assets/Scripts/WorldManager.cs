using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public struct GenerationBlockIDs
{
    public byte air;
    public byte bedrock;
    public byte grass;
    public byte dirt;
    public byte stone;
}

public struct FlattenedFeatureData
{
    public byte blockID;
    public int parentIndex;
    public int depth;
    public bool overrideExisting;
    public bool useSpike;
    public int boundingBottomY;
    public int boundingTopY;
    public int maxProtrusion;
    public float noiseAmplitude;
    public float yFrequency; // 0..1: smoothness / steepness / width
    public float xFrequency; // 0..1: rarity / appearance threshold
    public int blendDistance;
    public float blendFrequency; // 0..1
    public float blendBias;      // 0..1
    public int uniqueSeedOffset;
}

public class WorldManager : MonoBehaviour
{
    [Serializable]
    public class BlockType
    {
        [Tooltip("Unique name used to look up this block ID during generation.")]
        public string blockName;

        [Tooltip("Whether this block allows light/visibility or acts as transparent.")]
        public bool isTransparent = false;

        [Tooltip("Material rendered for this block type.")]
        public Material blockMaterial;

        [Header("Texture Configuration")]
        [Tooltip("If checked, uses separate texture coordinates per face instead of Single Texture.")]
        public bool seperateFaces;

        [Tooltip("Number of block tiles across one side of the texture atlas.")]
        public int textureAtlasSizeInBlocks = 4;

        [Header("Atlas Texture Coords (int2)")]
        [Tooltip("Atlas tile (X, Y) used on all faces when Seperate Faces is unchecked.")]
        public int2 singleTexture;

        [Tooltip("Atlas tile (X, Y) for the +Y top face.")]
        public int2 topTexture;

        [Tooltip("Atlas tile (X, Y) for the -Y bottom face.")]
        public int2 bottomTexture;

        [Tooltip("Atlas tile (X, Y) for the +Z front face.")]
        public int2 frontTexture;

        [Tooltip("Atlas tile (X, Y) for the -Z back face.")]
        public int2 backTexture;

        [Tooltip("Atlas tile (X, Y) for the -X left face.")]
        public int2 leftTexture;

        [Tooltip("Atlas tile (X, Y) for the +X right face.")]
        public int2 rightTexture;

        [Header("Face Colors (RGB Tint)")]
        [Tooltip("Tint color applied to all faces when Seperate Faces is unchecked.")]
        public Color singleColor = Color.white;

        [Tooltip("Tint color for the +Y top face.")]
        public Color topColor = Color.white;

        [Tooltip("Tint color for the -Y bottom face.")]
        public Color bottomColor = Color.white;

        [Tooltip("Tint color for the +Z front face.")]
        public Color frontColor = Color.white;

        [Tooltip("Tint color for the -Z back face.")]
        public Color backColor = Color.white;

        [Tooltip("Tint color for the -X left face.")]
        public Color leftColor = Color.white;

        [Tooltip("Tint color for the +X right face.")]
        public Color rightColor = Color.white;
    }

    [Serializable]
    public class WorldFeature
    {
        [Tooltip("Display label for organizing this feature.")]
        public string featureName = "New Feature";

        [Tooltip("Name of the BlockType to place when this feature generates.")]
        public string blockName = "Stone";

        [Tooltip("True = replaces/carves existing blocks in range. False = cumulative/sand-like stacking.")]
        public bool overrideExisting = true;

        [Tooltip("True = 1D vertical spike/column extrusion. False = 3D volumetric molded ball/vein.")]
        public bool useSpike = true;

        [Tooltip("Inclusive lower Y boundary for this feature.")]
        public int boundingBottomY = 0;

        [Tooltip("Inclusive upper Y boundary for this feature.")]
        public int boundingTopY = 16;

        [Tooltip("Maximum blocks this feature is allowed to protrude outside its bounding range.")]
        public int maxProtrusion = 0;

        [Tooltip("Maximum height or radius strength of the feature.")]
        public float noiseAmplitude = 8f;

        [Range(0f, 1f)]
        [Tooltip("0 to 1 slider controlling smoothness, steepness, and width of the shape/spikes.")]
        public float yFrequency = 0.25f;

        [Range(0f, 1f)]
        [Tooltip("0 to 1 slider controlling how frequently this feature appears (0 = never, 1 = always).")]
        public float xFrequency = 1f;

        [Tooltip("Transition width in blocks between regional/zone variations.")]
        public int blendDistance = 0;

        [Range(0f, 1f)]
        [Tooltip("0 to 1 slider controlling border pattern (low = smooth waves, high = spotty/static).")]
        public float blendFrequency = 0.2f;

        [Range(0f, 1f)]
        [Tooltip("0 to 1 slider shifting where the transition boundary sits between regions.")]
        public float blendBias = 0.5f;

        [Tooltip("Recursive child features evaluated within this feature's space.")]
        public List<WorldFeature> subFeatures = new List<WorldFeature>();
    }

    [Header("References")]
    [Tooltip("Prefab containing the Chunk component and mesh/collider components.")]
    public GameObject chunkPrefab;

    [Tooltip("Anchor transform for dynamic chunk streaming. Auto-finds 'Player' tag if left empty.")]
    public Transform playerTransform;

    [Header("World Settings")]
    [Tooltip("Chunk radius around the player to keep loaded.")]
    public int renderDistance = 6;

    [Tooltip("Deterministic world seed used across noise evaluations.")]
    public int seed = 0;

    [Tooltip("Maximum new chunks spawned per frame to prevent frame spikes.")]
    public int chunksProcessedPerFrame = 2;

    [Header("Runtime Unity GUI")]
    [Tooltip("Show or hide the runtime Unity IMGUI feature customizer panel.")]
    public bool showRuntimeGUI = true;

    [Tooltip("Key used to toggle the runtime Unity IMGUI panel.")]
    public KeyCode toggleGUIKey = KeyCode.F1;

    [Header("Recursive Feature Tree")]
    [Tooltip("Top-level features evaluated in order; each can contain nested sub-features.")]
    public List<WorldFeature> rootFeatures = new List<WorldFeature>();

    [Header("Block Definitions")]
    [Tooltip("All available block types and visual settings in the world.")]
    public List<BlockType> blockTypes = new List<BlockType>();

    private NativeArray<float4> cachedUVMap;
    private NativeArray<float4> cachedColorMap;
    private NativeArray<int> cachedMaterialIndices;
    private NativeArray<FlattenedFeatureData> cachedFeatureData;
    private List<Material> cachedUniqueMaterials;

    private Dictionary<Vector2Int, Chunk> activeChunks = new Dictionary<Vector2Int, Chunk>();
    private Queue<Vector2Int> chunkLoadQueue = new Queue<Vector2Int>();
    private Dictionary<string, byte> blockNameToID = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

    private Vector2Int lastPlayerChunkCoord = new Vector2Int(int.MinValue, int.MinValue);
    private bool isWorldGenerated = false;
    private Vector2 guiScrollPos;

    private void Awake()
    {
        BuildBlockDictionary();
        EnsureDefaultMinecraftPresetIfEmpty();
    }

    private void EnsureDefaultMinecraftPresetIfEmpty()
    {
        if (rootFeatures != null && rootFeatures.Count > 0) return;

        rootFeatures = new List<WorldFeature>
        {
            new WorldFeature
            {
                featureName = "Bedrock Base",
                blockName = "Bedrock",
                overrideExisting = true,
                useSpike = true,
                boundingBottomY = 0,
                boundingTopY = 2,
                maxProtrusion = 0,
                noiseAmplitude = 2f,
                yFrequency = 0.2f,
                xFrequency = 1f
            },
            new WorldFeature
            {
                featureName = "Overworld Stone",
                blockName = "Stone",
                overrideExisting = true,
                useSpike = true,
                boundingBottomY = 1,
                boundingTopY = 36,
                maxProtrusion = 6,
                noiseAmplitude = 18f,
                yFrequency = 0.15f,
                xFrequency = 1f,
                subFeatures = new List<WorldFeature>
                {
                    new WorldFeature
                    {
                        featureName = "Ore Vein Pocket",
                        blockName = "Stone",
                        overrideExisting = true,
                        useSpike = false,
                        boundingBottomY = 4,
                        boundingTopY = 30,
                        maxProtrusion = 0,
                        noiseAmplitude = 4f,
                        yFrequency = 0.45f,
                        xFrequency = 0.35f
                    }
                }
            },
            new WorldFeature
            {
                featureName = "Subsurface Dirt",
                blockName = "Dirt",
                overrideExisting = true,
                useSpike = true,
                boundingBottomY = 20,
                boundingTopY = 42,
                maxProtrusion = 2,
                noiseAmplitude = 4f,
                yFrequency = 0.2f,
                xFrequency = 1f
            },
            new WorldFeature
            {
                featureName = "Surface Grass Cap",
                blockName = "Grass",
                overrideExisting = true,
                useSpike = true,
                boundingBottomY = 24,
                boundingTopY = 45,
                maxProtrusion = 1,
                noiseAmplitude = 2f,
                yFrequency = 0.2f,
                xFrequency = 1f
            }
        };
    }

    private void Start()
    {
        if (playerTransform == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null) playerTransform = playerObj.transform;
            else Debug.LogWarning("WorldManager: No Player transform assigned or found with 'Player' tag!");
        }

        GenerateWorld();
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleGUIKey))
        {
            showRuntimeGUI = !showRuntimeGUI;
        }

        if (!isWorldGenerated || playerTransform == null) return;

        Vector2Int currentPlayerChunkCoord = GetChunkCoordFromPosition(playerTransform.position);

        if (currentPlayerChunkCoord != lastPlayerChunkCoord)
        {
            lastPlayerChunkCoord = currentPlayerChunkCoord;
            UpdateVisibleChunks(currentPlayerChunkCoord);
        }

        ProcessChunkQueue();
    }

    private void OnGUI()
    {
        if (!showRuntimeGUI) return;

        float panelWidth = math.min(460f, Screen.width - 20f);
        float panelHeight = math.min(Screen.height - 20f, 720f);
        Rect panelRect = new Rect(10f, 10f, panelWidth, panelHeight);

        GUI.Box(panelRect, new GUIContent("Minecraft Feature & Layer Customizer (F1 to Toggle)", "Customize recursive terrain features and regenerate the world."));

        GUILayout.BeginArea(new Rect(panelRect.x + 10f, panelRect.y + 26f, panelRect.width - 20f, panelRect.height - 36f));

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Regenerate World", "Rebuild all chunks with current feature settings."), GUILayout.Height(26f)))
        {
            GenerateWorld();
        }
        if (GUILayout.Button(new GUIContent("+ Add Root Feature", "Append a new top-level feature."), GUILayout.Height(26f)))
        {
            if (rootFeatures == null) rootFeatures = new List<WorldFeature>();
            rootFeatures.Add(new WorldFeature { featureName = $"Feature {rootFeatures.Count + 1}" });
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent($"Seed: {seed}", "World seed for deterministic procedural generation."), GUILayout.Width(110f));
        seed = Mathf.RoundToInt(GUILayout.HorizontalSlider(seed, -10000f, 10000f));
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent($"Render Dist: {renderDistance}", "Chunk radius loaded around the player."), GUILayout.Width(110f));
        renderDistance = Mathf.RoundToInt(GUILayout.HorizontalSlider(renderDistance, 2f, 16f));
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        guiScrollPos = GUILayout.BeginScrollView(guiScrollPos, GUILayout.ExpandHeight(true));

        if (rootFeatures != null)
        {
            for (int i = 0; i < rootFeatures.Count; i++)
            {
                if (DrawFeatureGUI(rootFeatures[i], 0, out bool removeThis))
                {
                    if (removeThis)
                    {
                        rootFeatures.RemoveAt(i);
                        i--;
                    }
                }
            }
        }

        GUILayout.EndScrollView();

        GUILayout.Space(4f);
        string activeTooltip = string.IsNullOrEmpty(GUI.tooltip)
            ? "Hover over any button, slider, toggle, or field to see its description."
            : GUI.tooltip;
        GUI.Box(new Rect(0f, panelRect.height - 62f, panelRect.width - 20f, 24f), activeTooltip);

        GUILayout.EndArea();
    }

    private bool DrawFeatureGUI(WorldFeature feature, int depth, out bool removed)
    {
        removed = false;
        if (feature == null) return false;

        GUILayout.BeginVertical("box");
        GUILayout.BeginHorizontal();
        GUILayout.Space(depth * 14f);

        GUILayout.Label(new GUIContent("Name", "Label for this feature."), GUILayout.Width(42f));
        feature.featureName = GUILayout.TextField(feature.featureName ?? "", GUILayout.Width(110f));

        GUILayout.Label(new GUIContent("Block", "BlockType name to place."), GUILayout.Width(38f));
        feature.blockName = GUILayout.TextField(feature.blockName ?? "", GUILayout.Width(80f));

        if (GUILayout.Button(new GUIContent("+Sub", "Add a nested sub-feature inside this feature."), GUILayout.Width(42f)))
        {
            if (feature.subFeatures == null) feature.subFeatures = new List<WorldFeature>();
            feature.subFeatures.Add(new WorldFeature { featureName = "Sub-Feature" });
        }
        if (GUILayout.Button(new GUIContent("X", "Remove this feature."), GUILayout.Width(24f)))
        {
            removed = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            return true;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Space(depth * 14f);
        feature.overrideExisting = GUILayout.Toggle(
            feature.overrideExisting,
            new GUIContent("Override Existing", "ON = overwrites existing blocks. OFF = cumulative sand-like fill into air."),
            GUILayout.Width(130f)
        );
        feature.useSpike = GUILayout.Toggle(
            feature.useSpike,
            new GUIContent("Use Spike (1D/3D)", "ON = 1D column/spike extrusion. OFF = 3D volumetric molded pocket/vein."),
            GUILayout.Width(135f)
        );
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Space(depth * 14f);
        GUILayout.Label(new GUIContent($"Bottom Y: {feature.boundingBottomY}", "Inclusive lower Y bound."), GUILayout.Width(82f));
        feature.boundingBottomY = Mathf.RoundToInt(GUILayout.HorizontalSlider(feature.boundingBottomY, 0f, 63f, GUILayout.Width(65f)));

        GUILayout.Label(new GUIContent($"Top Y: {feature.boundingTopY}", "Inclusive upper Y bound."), GUILayout.Width(72f));
        feature.boundingTopY = Mathf.RoundToInt(GUILayout.HorizontalSlider(feature.boundingTopY, 0f, 63f, GUILayout.Width(65f)));

        GUILayout.Label(new GUIContent($"Protrude: {feature.maxProtrusion}", "Max blocks allowed outside bounds."), GUILayout.Width(82f));
        feature.maxProtrusion = Mathf.RoundToInt(GUILayout.HorizontalSlider(feature.maxProtrusion, 0f, 16f));
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Space(depth * 14f);
        GUILayout.Label(new GUIContent($"Amp: {feature.noiseAmplitude:0.0}", "Height or pocket strength."), GUILayout.Width(72f));
        feature.noiseAmplitude = GUILayout.HorizontalSlider(feature.noiseAmplitude, 0f, 40f, GUILayout.Width(65f));

        GUILayout.Label(new GUIContent($"Y Freq: {feature.yFrequency:0.00}", "0..1 smoothness / steepness / width."), GUILayout.Width(86f));
        feature.yFrequency = GUILayout.HorizontalSlider(feature.yFrequency, 0f, 1f, GUILayout.Width(65f));

        GUILayout.Label(new GUIContent($"X Freq: {feature.xFrequency:0.00}", "0..1 rarity / appearance threshold."), GUILayout.Width(86f));
        feature.xFrequency = GUILayout.HorizontalSlider(feature.xFrequency, 0f, 1f);
        GUILayout.EndHorizontal();

        if (feature.subFeatures != null && feature.subFeatures.Count > 0)
        {
            for (int s = 0; s < feature.subFeatures.Count; s++)
            {
                if (DrawFeatureGUI(feature.subFeatures[s], depth + 1, out bool subRemoved))
                {
                    if (subRemoved)
                    {
                        feature.subFeatures.RemoveAt(s);
                        s--;
                    }
                }
            }
        }

        GUILayout.EndVertical();
        return false;
    }

    public void BuildBlockDictionary()
    {
        blockNameToID.Clear();
        for (int i = 0; i < blockTypes.Count; i++)
        {
            if (!string.IsNullOrEmpty(blockTypes[i].blockName))
            {
                blockNameToID[blockTypes[i].blockName] = (byte)i;
            }
        }
    }

    public void GenerateWorld()
    {
        BuildBlockDictionary();
        ClearWorld();

        if (playerTransform != null)
        {
            lastPlayerChunkCoord = GetChunkCoordFromPosition(playerTransform.position);
        }
        else
        {
            lastPlayerChunkCoord = Vector2Int.zero;
        }

        UpdateVisibleChunks(lastPlayerChunkCoord);
        isWorldGenerated = true;
    }

    public void ClearWorld()
    {
        isWorldGenerated = false;
        chunkLoadQueue.Clear();

        foreach (var kvp in activeChunks)
        {
            if (kvp.Value != null)
            {
                kvp.Value.Cleanup();
                if (Application.isPlaying) Destroy(kvp.Value.gameObject);
                else DestroyImmediate(kvp.Value.gameObject);
            }
        }
        activeChunks.Clear();
        DisposeNativeData();
    }

    private Vector2Int GetChunkCoordFromPosition(Vector3 worldPos)
    {
        int x = Mathf.FloorToInt(worldPos.x / 16f);
        int z = Mathf.FloorToInt(worldPos.z / 16f);
        return new Vector2Int(x, z);
    }

    private void UpdateVisibleChunks(Vector2Int centerCoord)
    {
        HashSet<Vector2Int> requiredChunks = new HashSet<Vector2Int>();

        for (int x = -renderDistance; x <= renderDistance; x++)
        {
            for (int z = -renderDistance; z <= renderDistance; z++)
            {
                if (x * x + z * z <= renderDistance * renderDistance)
                {
                    Vector2Int chunkCoord = new Vector2Int(centerCoord.x + x, centerCoord.y + z);
                    requiredChunks.Add(chunkCoord);
                }
            }
        }

        List<Vector2Int> chunksToRemoval = new List<Vector2Int>();
        foreach (var kvp in activeChunks)
        {
            if (!requiredChunks.Contains(kvp.Key))
            {
                chunksToRemoval.Add(kvp.Key);
            }
        }

        foreach (var coord in chunksToRemoval)
        {
            if (activeChunks.TryGetValue(coord, out Chunk chunk))
            {
                if (chunk != null)
                {
                    chunk.Cleanup();
                    if (Application.isPlaying) Destroy(chunk.gameObject);
                    else DestroyImmediate(chunk.gameObject);
                }
                activeChunks.Remove(coord);
            }
        }

        foreach (var coord in requiredChunks)
        {
            if (!activeChunks.ContainsKey(coord) && !chunkLoadQueue.Contains(coord))
            {
                chunkLoadQueue.Enqueue(coord);
            }
        }
    }

    private void ProcessChunkQueue()
    {
        int processed = 0;
        while (chunkLoadQueue.Count > 0 && processed < chunksProcessedPerFrame)
        {
            Vector2Int coord = chunkLoadQueue.Dequeue();

            if (Vector2Int.Distance(coord, lastPlayerChunkCoord) <= renderDistance)
            {
                SpawnChunk(coord);
                processed++;
            }
        }
    }

    private void SpawnChunk(Vector2Int coord)
    {
        if (activeChunks.ContainsKey(coord)) return;

        Vector3Int chunkWorldPos = new Vector3Int(coord.x * 16, 0, coord.y * 16);
        GameObject chunkObj = Instantiate(chunkPrefab, chunkWorldPos, Quaternion.identity, transform);
        Chunk chunk = chunkObj.GetComponent<Chunk>();

        chunk.Initialize(this, chunkWorldPos);

        if (!Application.isPlaying)
        {
            chunk.CompleteJobImmediately();
        }

        activeChunks[coord] = chunk;
    }

    public Chunk GetChunkFromVector3(Vector3 worldPosition)
    {
        Vector2Int chunkKey = GetChunkCoordFromPosition(worldPosition);
        activeChunks.TryGetValue(chunkKey, out Chunk chunk);
        return chunk;
    }

    public byte GetBlockID(string blockName)
    {
        if (string.IsNullOrEmpty(blockName)) return 0;

        if (blockNameToID.TryGetValue(blockName, out byte id))
        {
            return id;
        }

        for (int i = 0; i < blockTypes.Count; i++)
        {
            if (blockTypes[i].blockName.Equals(blockName, StringComparison.OrdinalIgnoreCase))
            {
                blockNameToID[blockName] = (byte)i;
                return (byte)i;
            }
        }

        Debug.LogWarning($"Block '{blockName}' not found by name lookup! Defaulting to Air (0).");
        return 0;
    }

    public GenerationBlockIDs GetGenerationBlockIDs()
    {
        return new GenerationBlockIDs
        {
            air = GetBlockID("Air"),
            bedrock = GetBlockID("Bedrock"),
            grass = GetBlockID("Grass"),
            dirt = GetBlockID("Dirt"),
            stone = GetBlockID("Stone")
        };
    }

    public NativeArray<FlattenedFeatureData> GetNativeFeatureData()
    {
        if (cachedFeatureData.IsCreated) return cachedFeatureData;

        List<FlattenedFeatureData> flatList = new List<FlattenedFeatureData>();
        int seedCounter = 1;

        if (rootFeatures != null && rootFeatures.Count > 0)
        {
            for (int i = 0; i < rootFeatures.Count; i++)
            {
                if (rootFeatures[i] != null)
                {
                    FlattenFeatureRecursive(rootFeatures[i], -1, 0, ref seedCounter, flatList);
                }
            }
        }
        else
        {
            flatList.Add(new FlattenedFeatureData
            {
                blockID = GetBlockID("Stone"),
                parentIndex = -1,
                depth = 0,
                overrideExisting = true,
                useSpike = true,
                boundingBottomY = 0,
                boundingTopY = 24,
                maxProtrusion = 0,
                noiseAmplitude = 12f,
                yFrequency = 0.25f,
                xFrequency = 1f,
                blendDistance = 0,
                blendFrequency = 0.2f,
                blendBias = 0.5f,
                uniqueSeedOffset = 101
            });
        }

        cachedFeatureData = new NativeArray<FlattenedFeatureData>(flatList.Count, Allocator.Persistent);
        for (int i = 0; i < flatList.Count; i++)
        {
            cachedFeatureData[i] = flatList[i];
        }

        return cachedFeatureData;
    }

    private void FlattenFeatureRecursive(WorldFeature feature, int parentIdx, int depth, ref int seedCounter, List<FlattenedFeatureData> output)
    {
        int currentIndex = output.Count;
        seedCounter += 1009;

        FlattenedFeatureData node = new FlattenedFeatureData
        {
            blockID = GetBlockID(feature.blockName),
            parentIndex = parentIdx,
            depth = depth,
            overrideExisting = feature.overrideExisting,
            useSpike = feature.useSpike,
            boundingBottomY = feature.boundingBottomY,
            boundingTopY = feature.boundingTopY,
            maxProtrusion = math.max(0, feature.maxProtrusion),
            noiseAmplitude = feature.noiseAmplitude,
            yFrequency = math.clamp(feature.yFrequency, 0f, 1f),
            xFrequency = math.clamp(feature.xFrequency, 0f, 1f),
            blendDistance = math.max(0, feature.blendDistance),
            blendFrequency = math.clamp(feature.blendFrequency, 0f, 1f),
            blendBias = math.clamp(feature.blendBias, 0f, 1f),
            uniqueSeedOffset = seedCounter
        };

        output.Add(node);

        if (feature.subFeatures != null)
        {
            for (int i = 0; i < feature.subFeatures.Count; i++)
            {
                if (feature.subFeatures[i] != null)
                {
                    FlattenFeatureRecursive(feature.subFeatures[i], currentIndex, depth + 1, ref seedCounter, output);
                }
            }
        }
    }

    public NativeArray<float4> GetNativeUVMap()
    {
        if (cachedUVMap.IsCreated) return cachedUVMap;

        int count = math.max(1, blockTypes.Count);
        cachedUVMap = new NativeArray<float4>(count * 6, Allocator.Persistent);
        float pad = 0.001f;

        for (int i = 0; i < blockTypes.Count; i++)
        {
            BlockType block = blockTypes[i];
            int baseIndex = i * 6;

            float atlasSize = Mathf.Max(1, block.textureAtlasSizeInBlocks);
            float size = 1f / atlasSize;

            int2 f = block.seperateFaces ? block.frontTexture : block.singleTexture;
            int2 b = block.seperateFaces ? block.backTexture : block.singleTexture;
            int2 t = block.seperateFaces ? block.topTexture : block.singleTexture;
            int2 bt = block.seperateFaces ? block.bottomTexture : block.singleTexture;
            int2 l = block.seperateFaces ? block.leftTexture : block.singleTexture;
            int2 r = block.seperateFaces ? block.rightTexture : block.singleTexture;

            cachedUVMap[baseIndex + 0] = GetAtlasUVRect(f, size, pad);
            cachedUVMap[baseIndex + 1] = GetAtlasUVRect(b, size, pad);
            cachedUVMap[baseIndex + 2] = GetAtlasUVRect(t, size, pad);
            cachedUVMap[baseIndex + 3] = GetAtlasUVRect(bt, size, pad);
            cachedUVMap[baseIndex + 4] = GetAtlasUVRect(l, size, pad);
            cachedUVMap[baseIndex + 5] = GetAtlasUVRect(r, size, pad);
        }

        return cachedUVMap;
    }

    public NativeArray<float4> GetNativeColorMap()
    {
        if (cachedColorMap.IsCreated) return cachedColorMap;

        int count = math.max(1, blockTypes.Count);
        cachedColorMap = new NativeArray<float4>(count * 6, Allocator.Persistent);

        for (int i = 0; i < blockTypes.Count; i++)
        {
            BlockType block = blockTypes[i];
            int baseIndex = i * 6;

            Color f = block.seperateFaces ? block.frontColor : block.singleColor;
            Color b = block.seperateFaces ? block.backColor : block.singleColor;
            Color t = block.seperateFaces ? block.topColor : block.singleColor;
            Color bt = block.seperateFaces ? block.bottomColor : block.singleColor;
            Color l = block.seperateFaces ? block.leftColor : block.singleColor;
            Color r = block.seperateFaces ? block.rightColor : block.singleColor;

            cachedColorMap[baseIndex + 0] = new float4(f.r, f.g, f.b, f.a);
            cachedColorMap[baseIndex + 1] = new float4(b.r, b.g, b.b, b.a);
            cachedColorMap[baseIndex + 2] = new float4(t.r, t.g, t.b, t.a);
            cachedColorMap[baseIndex + 3] = new float4(bt.r, bt.g, bt.b, bt.a);
            cachedColorMap[baseIndex + 4] = new float4(l.r, l.g, l.b, l.a);
            cachedColorMap[baseIndex + 5] = new float4(r.r, r.g, r.b, r.a);
        }

        return cachedColorMap;
    }

    public List<Material> GetUniqueMaterials(out NativeArray<int> materialIndicesOut)
    {
        if (cachedUniqueMaterials == null || !cachedMaterialIndices.IsCreated)
        {
            cachedUniqueMaterials = new List<Material>();
            Dictionary<Material, int> matMap = new Dictionary<Material, int>();
            Material defaultMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));

            int count = math.max(1, blockTypes.Count);
            cachedMaterialIndices = new NativeArray<int>(count, Allocator.Persistent);

            for (int i = 0; i < blockTypes.Count; i++)
            {
                Material mat = blockTypes[i].blockMaterial != null ? blockTypes[i].blockMaterial : defaultMat;
                if (!matMap.TryGetValue(mat, out int matIndex))
                {
                    matIndex = cachedUniqueMaterials.Count;
                    matMap[mat] = matIndex;
                    cachedUniqueMaterials.Add(mat);
                }
                cachedMaterialIndices[i] = matIndex;
            }

            if (cachedUniqueMaterials.Count == 0)
            {
                cachedUniqueMaterials.Add(defaultMat);
                cachedMaterialIndices[0] = 0;
            }
        }

        materialIndicesOut = cachedMaterialIndices;
        return cachedUniqueMaterials;
    }

    private float4 GetAtlasUVRect(int2 texPos, float size, float pad)
    {
        float minU = texPos.x * size;
        float minV = texPos.y * size;
        float maxU = minU + size;
        float maxV = minV + size;
        return new float4(minU + pad, minV + pad, maxU - pad, maxV - pad);
    }

    private void DisposeNativeData()
    {
        if (cachedUVMap.IsCreated) cachedUVMap.Dispose();
        if (cachedColorMap.IsCreated) cachedColorMap.Dispose();
        if (cachedMaterialIndices.IsCreated) cachedMaterialIndices.Dispose();
        if (cachedFeatureData.IsCreated) cachedFeatureData.Dispose();
        cachedUniqueMaterials = null;
    }

    private void OnDisable() => DisposeNativeData();
    private void OnDestroy() => DisposeNativeData();
}