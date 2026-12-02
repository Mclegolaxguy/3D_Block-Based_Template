using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>Burst-friendly copy of a TerrainFeature with its parent resolved to an index.</summary>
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

/// <summary>
/// Generates voxels for one chunk from the flattened feature list, applies player edits,
/// then builds a face-culled mesh. All dimensions and block properties come from data.
/// </summary>
[BurstCompile]
public struct ChunkBuilderJob : IJob
{
    private const byte Air = 0;

    [ReadOnly] public int seed;
    [ReadOnly] public int chunkWidth;
    [ReadOnly] public int chunkHeight;
    [ReadOnly] public int2 chunkGlobalPos;
    [ReadOnly] public bool generateVoxels;
    [ReadOnly] public NativeArray<float4> blockFaceUVs;
    [ReadOnly] public NativeArray<float4> blockFaceColors;
    [ReadOnly] public NativeArray<int> blockMaterialIndices;
    [ReadOnly] public NativeArray<byte> blockIsOpaque;
    [ReadOnly] public NativeArray<FlattenedFeatureData> features;
    /// <summary>Player edits inside this chunk: x = flat voxel index, y = block id.</summary>
    [ReadOnly] public NativeList<int2> chunkEdits;
    /// <summary>Player edits in the neighbouring chunks' border slabs, keyed by global position.</summary>
    [ReadOnly] public NativeHashMap<int3, byte> borderEdits;

    public NativeArray<byte> voxelMap;
    public NativeList<float3> vertices;
    public NativeList<float2> uvs;
    public NativeList<float4> colors;
    public NativeList<int> triangles;
    public NativeList<int> faceSubmeshIndices;

    public void Execute()
    {
        vertices.Clear();
        uvs.Clear();
        colors.Clear();
        triangles.Clear();
        faceSubmeshIndices.Clear();

        if (generateVoxels)
        {
            GenerateTerrain();
            for (int i = 0; i < chunkEdits.Length; i++)
            {
                int2 edit = chunkEdits[i];
                if (edit.x >= 0 && edit.x < voxelMap.Length) voxelMap[edit.x] = (byte)edit.y;
            }
        }

        BuildMesh();
    }

    private void GenerateTerrain()
    {
        int maxY = chunkHeight - 1;
        for (int i = 0; i < voxelMap.Length; i++) voxelMap[i] = Air;

        for (int f = 0; f < features.Length; f++)
        {
            FlattenedFeatureData feat = features[f];
            if (feat.xFrequency <= 0f) continue;

            ComputeEffectiveYRange(f, out int effMinY, out int effMaxY);
            if (effMaxY < 0 || effMinY > maxY) continue;

            int clampedMinY = math.max(0, effMinY);
            int clampedMaxY = math.min(maxY, effMaxY);
            float scale = math.lerp(0.002f, 0.12f, feat.yFrequency);
            float threshold = 1f - feat.xFrequency;
            float denom = math.max(0.0001f, 1f - threshold);

            for (int x = 0; x < chunkWidth; x++)
            {
                for (int z = 0; z < chunkWidth; z++)
                {
                    int globalX = x + chunkGlobalPos.x;
                    int globalZ = z + chunkGlobalPos.y;

                    if (feat.useSpike)
                    {
                        if (!TryGetSpikeTop(feat, globalX, globalZ, scale, threshold, denom, clampedMinY, clampedMaxY, out int topY)) continue;
                        for (int y = clampedMinY; y <= topY; y++) TryPlaceBlock(x, y, z, feat.blockID, feat.overrideExisting);
                    }
                    else
                    {
                        for (int y = clampedMinY; y <= clampedMaxY; y++)
                        {
                            if (VolumeMatches(feat, globalX, y, globalZ, scale, threshold, denom))
                                TryPlaceBlock(x, y, z, feat.blockID, feat.overrideExisting);
                        }
                    }
                }
            }
        }
    }

    private bool TryGetSpikeTop(FlattenedFeatureData feat, int globalX, int globalZ, float scale, float threshold, float denom, int minY, int maxY, out int topY)
    {
        // Multi-octave continentalness + ridge detail
        float macro = (noise.cnoise(new float2(
            globalX * (scale * 0.45f) + seed + feat.uniqueSeedOffset,
            globalZ * (scale * 0.45f) + seed + feat.uniqueSeedOffset)) + 1f) * 0.5f;
        float detail = (noise.cnoise(new float2(
            globalX * scale + seed + feat.uniqueSeedOffset * 2.13f,
            globalZ * scale + seed + feat.uniqueSeedOffset * 2.13f)) + 1f) * 0.5f;

        float combined01 = math.saturate(macro * 0.65f + detail * 0.35f);
        topY = 0;
        if (combined01 < threshold) return false;

        float excess = (combined01 - threshold) / denom;
        int spikeHeight = (int)math.round(excess * feat.noiseAmplitude);
        topY = math.min(maxY, minY + spikeHeight);
        return true;
    }

    private bool VolumeMatches(FlattenedFeatureData feat, int globalX, int y, int globalZ, float scale, float threshold, float denom)
    {
        float raw3D = noise.snoise(new float3(
            globalX * scale + seed + feat.uniqueSeedOffset,
            y * scale + seed + feat.uniqueSeedOffset * 1.37f,
            globalZ * scale + seed + feat.uniqueSeedOffset * 0.73f));
        float n01 = (raw3D + 1f) * 0.5f;
        if (n01 < threshold) return false;
        float excess = (n01 - threshold) / denom;
        return excess * math.max(1f, feat.noiseAmplitude * 0.1f) >= 0.05f;
    }

    private void BuildMesh()
    {
        for (int x = 0; x < chunkWidth; x++)
        {
            for (int y = 0; y < chunkHeight; y++)
            {
                for (int z = 0; z < chunkWidth; z++)
                {
                    byte blockID = voxelMap[GetFlatIndex(x, y, z)];
                    if (blockID == Air) continue;

                    for (int face = 0; face < 6; face++)
                    {
                        if (ShouldDrawFace(blockID, GetNeighbor(x, y, z, face)))
                        {
                            DrawFace(x, y, z, blockID, face);
                        }
                    }
                }
            }
        }
    }

    private bool ShouldDrawFace(byte self, byte neighbor)
    {
        if (neighbor == Air) return true;
        if (neighbor < blockIsOpaque.Length && blockIsOpaque[neighbor] != 0) return false;
        // Transparent neighbour: draw, unless it is the same block (glass next to glass).
        return neighbor != self;
    }

    private void ComputeEffectiveYRange(int featureIndex, out int minY, out int maxY)
    {
        // Iterative walk up the parent chain (Burst does not like deep recursion).
        FlattenedFeatureData f = features[featureIndex];
        minY = f.boundingBottomY - f.maxProtrusion;
        maxY = f.boundingTopY + f.maxProtrusion;
        int protrusion = f.maxProtrusion;
        int parent = f.parentIndex;
        int guard = 0;
        while (parent >= 0 && parent < features.Length && guard++ < 64)
        {
            FlattenedFeatureData p = features[parent];
            minY = math.max(p.boundingBottomY - p.maxProtrusion - protrusion, minY);
            maxY = math.min(p.boundingTopY + p.maxProtrusion + protrusion, maxY);
            protrusion += p.maxProtrusion;
            parent = p.parentIndex;
        }
    }

    private void TryPlaceBlock(int localX, int localY, int localZ, byte blockID, bool overrideExisting)
    {
        int idx = GetFlatIndex(localX, localY, localZ);
        if (overrideExisting || voxelMap[idx] == Air)
        {
            voxelMap[idx] = blockID;
        }
    }

    /// <summary>Procedurally evaluates a block outside this chunk (used for border face culling).</summary>
    private byte EvaluateGlobalBlock(int globalX, int globalY, int globalZ)
    {
        if (globalY < 0 || globalY >= chunkHeight) return Air;

        byte current = Air;
        for (int f = 0; f < features.Length; f++)
        {
            FlattenedFeatureData feat = features[f];
            if (feat.xFrequency <= 0f) continue;

            ComputeEffectiveYRange(f, out int effMinY, out int effMaxY);
            int clampedMinY = math.max(0, effMinY);
            int clampedMaxY = math.min(chunkHeight - 1, effMaxY);
            if (globalY < clampedMinY || globalY > clampedMaxY) continue;

            float scale = math.lerp(0.002f, 0.12f, feat.yFrequency);
            float threshold = 1f - feat.xFrequency;
            float denom = math.max(0.0001f, 1f - threshold);

            bool matches;
            if (feat.useSpike)
            {
                matches = TryGetSpikeTop(feat, globalX, globalZ, scale, threshold, denom, clampedMinY, clampedMaxY, out int topY)
                          && globalY <= topY;
            }
            else
            {
                matches = VolumeMatches(feat, globalX, globalY, globalZ, scale, threshold, denom);
            }

            if (matches && (feat.overrideExisting || current == Air))
            {
                current = feat.blockID;
            }
        }
        return current;
    }

    private byte GetNeighbor(int localX, int localY, int localZ, int face)
    {
        int3 offset = GetFaceNormal(face);
        int nx = localX + offset.x;
        int ny = localY + offset.y;
        int nz = localZ + offset.z;

        if (ny < 0 || ny >= chunkHeight) return Air;

        if (nx < 0 || nx >= chunkWidth || nz < 0 || nz >= chunkWidth)
        {
            int3 global = new int3(nx + chunkGlobalPos.x, ny, nz + chunkGlobalPos.y);
            if (borderEdits.IsCreated && borderEdits.TryGetValue(global, out byte edited)) return edited;
            return EvaluateGlobalBlock(global.x, global.y, global.z);
        }

        return voxelMap[GetFlatIndex(nx, ny, nz)];
    }

    private void DrawFace(int x, int y, int z, byte blockID, int face)
    {
        int vIndex = vertices.Length;
        int4 triData = GetTriangleIndices(face);
        float3 origin = new float3(x, y, z);

        vertices.Add(GetCornerVertex(triData.x) + origin);
        vertices.Add(GetCornerVertex(triData.y) + origin);
        vertices.Add(GetCornerVertex(triData.z) + origin);
        vertices.Add(GetCornerVertex(triData.w) + origin);

        int lookupIndex = (blockID * 6) + face;
        float4 uvRect = lookupIndex < blockFaceUVs.Length ? blockFaceUVs[lookupIndex] : new float4(0, 0, 1, 1);
        float4 faceColor = lookupIndex < blockFaceColors.Length ? blockFaceColors[lookupIndex] : new float4(1, 1, 1, 1);

        uvs.Add(new float2(uvRect.x, uvRect.y));
        uvs.Add(new float2(uvRect.x, uvRect.w));
        uvs.Add(new float2(uvRect.z, uvRect.y));
        uvs.Add(new float2(uvRect.z, uvRect.w));

        colors.Add(faceColor);
        colors.Add(faceColor);
        colors.Add(faceColor);
        colors.Add(faceColor);

        triangles.Add(vIndex);
        triangles.Add(vIndex + 1);
        triangles.Add(vIndex + 2);
        triangles.Add(vIndex + 2);
        triangles.Add(vIndex + 1);
        triangles.Add(vIndex + 3);

        faceSubmeshIndices.Add(blockID < blockMaterialIndices.Length ? blockMaterialIndices[blockID] : 0);
    }

    private int GetFlatIndex(int x, int y, int z) => x + (y * chunkWidth) + (z * chunkWidth * chunkHeight);

    private static int3 GetFaceNormal(int face)
    {
        if (face == 0) return new int3(0, 0, 1);
        if (face == 1) return new int3(0, 0, -1);
        if (face == 2) return new int3(0, 1, 0);
        if (face == 3) return new int3(0, -1, 0);
        if (face == 4) return new int3(-1, 0, 0);
        return new int3(1, 0, 0);
    }

    private static float3 GetCornerVertex(int index)
    {
        if (index == 0) return new float3(0, 0, 0);
        if (index == 1) return new float3(1, 0, 0);
        if (index == 2) return new float3(1, 1, 0);
        if (index == 3) return new float3(0, 1, 0);
        if (index == 4) return new float3(0, 0, 1);
        if (index == 5) return new float3(1, 0, 1);
        if (index == 6) return new float3(1, 1, 1);
        return new float3(0, 1, 1);
    }

    private static int4 GetTriangleIndices(int face)
    {
        if (face == 0) return new int4(5, 6, 4, 7); // Front (+Z)
        if (face == 1) return new int4(0, 3, 1, 2); // Back (-Z)
        if (face == 2) return new int4(3, 7, 2, 6); // Top (+Y)
        if (face == 3) return new int4(4, 0, 5, 1); // Bottom (-Y)
        if (face == 4) return new int4(4, 7, 0, 3); // Left (-X)
        return new int4(1, 2, 5, 6);               // Right (+X)
    }
}
