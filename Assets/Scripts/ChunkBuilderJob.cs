using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

[BurstCompile]
public struct ChunkBuilderJob : IJob
{
    [ReadOnly] public int seed;
    [ReadOnly] public int2 chunkGlobalPos;
    [ReadOnly] public bool generateVoxels;
    [ReadOnly] public GenerationBlockIDs blockIDs;
    [ReadOnly] public NativeArray<float4> blockFaceUVs;
    [ReadOnly] public NativeArray<float4> blockFaceColors;
    [ReadOnly] public NativeArray<int> blockMaterialIndices;
    [ReadOnly] public NativeArray<FlattenedFeatureData> features;

    public NativeArray<byte> voxelMap;
    public NativeArray<float3> vertices;
    public NativeArray<int> triangles;
    public NativeArray<float2> uvs;
    public NativeArray<float4> colors;
    public NativeArray<int> counter;
    public NativeArray<int> triangleSubmeshIndices;

    public void Execute()
    {
        counter[0] = 0;

        if (generateVoxels)
        {
            for (int i = 0; i < voxelMap.Length; i++)
            {
                voxelMap[i] = blockIDs.air;
            }

            for (int f = 0; f < features.Length; f++)
            {
                FlattenedFeatureData feat = features[f];
                if (feat.xFrequency <= 0f) continue;

                ComputeEffectiveYRange(f, out int effMinY, out int effMaxY);
                if (effMaxY < 0 || effMinY > 63) continue;

                int clampedMinY = math.max(0, effMinY);
                int clampedMaxY = math.min(63, effMaxY);

                float scale = math.lerp(0.002f, 0.12f, feat.yFrequency);
                float threshold = 1f - feat.xFrequency;
                float denom = math.max(0.0001f, 1f - threshold);

                if (feat.useSpike)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        for (int z = 0; z < 16; z++)
                        {
                            int globalX = x + chunkGlobalPos.x;
                            int globalZ = z + chunkGlobalPos.y;

                            // Multi-octave Minecraft-style continentalness + ridge detail
                            float macro = (noise.cnoise(new float2(
                                globalX * (scale * 0.45f) + seed + feat.uniqueSeedOffset,
                                globalZ * (scale * 0.45f) + seed + feat.uniqueSeedOffset
                            )) + 1f) * 0.5f;

                            float detail = (noise.cnoise(new float2(
                                globalX * scale + seed + feat.uniqueSeedOffset * 2.13f,
                                globalZ * scale + seed + feat.uniqueSeedOffset * 2.13f
                            )) + 1f) * 0.5f;

                            float combined01 = math.saturate(macro * 0.65f + detail * 0.35f);
                            if (combined01 < threshold) continue;

                            float excess = (combined01 - threshold) / denom;
                            int spikeHeight = (int)math.round(excess * feat.noiseAmplitude);

                            int topY = math.min(clampedMaxY, clampedMinY + spikeHeight);
                            for (int y = clampedMinY; y <= topY; y++)
                            {
                                TryPlaceBlock(x, y, z, feat.blockID, feat.overrideExisting);
                            }
                        }
                    }
                }
                else
                {
                    for (int x = 0; x < 16; x++)
                    {
                        for (int y = clampedMinY; y <= clampedMaxY; y++)
                        {
                            for (int z = 0; z < 16; z++)
                            {
                                int globalX = x + chunkGlobalPos.x;
                                int globalZ = z + chunkGlobalPos.y;

                                float raw3D = noise.snoise(new float3(
                                    globalX * scale + seed + feat.uniqueSeedOffset,
                                    y * scale + seed + feat.uniqueSeedOffset * 1.37f,
                                    globalZ * scale + seed + feat.uniqueSeedOffset * 0.73f
                                ));
                                float n01 = (raw3D + 1f) * 0.5f;

                                if (n01 >= threshold)
                                {
                                    float excess = (n01 - threshold) / denom;
                                    if (excess * math.max(1f, feat.noiseAmplitude * 0.1f) >= 0.05f)
                                    {
                                        TryPlaceBlock(x, y, z, feat.blockID, feat.overrideExisting);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 64; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    byte blockID = voxelMap[GetFlatIndex(x, y, z)];
                    if (blockID == blockIDs.air) continue;

                    for (int face = 0; face < 6; face++)
                    {
                        if (!IsNeighborSolid(x, y, z, face))
                        {
                            DrawFace(x, y, z, blockID, face);
                        }
                    }
                }
            }
        }
    }

    private void ComputeEffectiveYRange(int featureIndex, out int minY, out int maxY)
    {
        FlattenedFeatureData f = features[featureIndex];
        minY = f.boundingBottomY - f.maxProtrusion;
        maxY = f.boundingTopY + f.maxProtrusion;

        if (f.parentIndex >= 0 && f.parentIndex < features.Length)
        {
            ComputeEffectiveYRange(f.parentIndex, out int parentMin, out int parentMax);
            minY = math.max(parentMin - f.maxProtrusion, minY);
            maxY = math.min(parentMax + f.maxProtrusion, maxY);
        }
    }

    private void TryPlaceBlock(int localX, int localY, int localZ, byte blockID, bool overrideExisting)
    {
        int idx = GetFlatIndex(localX, localY, localZ);
        if (overrideExisting)
        {
            voxelMap[idx] = blockID;
        }
        else if (voxelMap[idx] == blockIDs.air)
        {
            voxelMap[idx] = blockID;
        }
    }

    private byte EvaluateGlobalBlock(int globalX, int globalY, int globalZ)
    {
        if (globalY < 0 || globalY >= 64) return blockIDs.air;

        byte current = blockIDs.air;

        for (int f = 0; f < features.Length; f++)
        {
            FlattenedFeatureData feat = features[f];
            if (feat.xFrequency <= 0f) continue;

            ComputeEffectiveYRange(f, out int effMinY, out int effMaxY);
            if (globalY < effMinY || globalY > effMaxY) continue;

            float scale = math.lerp(0.002f, 0.12f, feat.yFrequency);
            float threshold = 1f - feat.xFrequency;
            float denom = math.max(0.0001f, 1f - threshold);

            bool matches = false;
            if (feat.useSpike)
            {
                float macro = (noise.cnoise(new float2(
                    globalX * (scale * 0.45f) + seed + feat.uniqueSeedOffset,
                    globalZ * (scale * 0.45f) + seed + feat.uniqueSeedOffset
                )) + 1f) * 0.5f;

                float detail = (noise.cnoise(new float2(
                    globalX * scale + seed + feat.uniqueSeedOffset * 2.13f,
                    globalZ * scale + seed + feat.uniqueSeedOffset * 2.13f
                )) + 1f) * 0.5f;

                float combined01 = math.saturate(macro * 0.65f + detail * 0.35f);
                if (combined01 >= threshold)
                {
                    float excess = (combined01 - threshold) / denom;
                    int spikeHeight = (int)math.round(excess * feat.noiseAmplitude);
                    int topY = math.min(effMaxY, effMinY + spikeHeight);
                    if (globalY >= effMinY && globalY <= topY) matches = true;
                }
            }
            else
            {
                float raw3D = noise.snoise(new float3(
                    globalX * scale + seed + feat.uniqueSeedOffset,
                    globalY * scale + seed + feat.uniqueSeedOffset * 1.37f,
                    globalZ * scale + seed + feat.uniqueSeedOffset * 0.73f
                ));
                float n01 = (raw3D + 1f) * 0.5f;
                if (n01 >= threshold)
                {
                    float excess = (n01 - threshold) / denom;
                    if (excess * math.max(1f, feat.noiseAmplitude * 0.1f) >= 0.05f) matches = true;
                }
            }

            if (matches)
            {
                if (feat.overrideExisting || current == blockIDs.air)
                {
                    current = feat.blockID;
                }
            }
        }

        return current;
    }

    private bool IsNeighborSolid(int localX, int localY, int localZ, int face)
    {
        int3 offset = GetFaceNormal(face);
        int nx = localX + offset.x;
        int ny = localY + offset.y;
        int nz = localZ + offset.z;

        if (nx < 0 || nx > 15 || nz < 0 || nz > 15)
        {
            int globalX = nx + chunkGlobalPos.x;
            int globalZ = nz + chunkGlobalPos.y;
            return EvaluateGlobalBlock(globalX, ny, globalZ) != blockIDs.air;
        }

        if (ny < 0 || ny > 63) return false;

        return voxelMap[GetFlatIndex(nx, ny, nz)] != blockIDs.air;
    }

    private void DrawFace(int x, int y, int z, byte blockID, int face)
    {
        int vIndex = counter[0];
        int faceIndex = vIndex / 4;
        int4 triData = GetTriangleIndices(face);

        vertices[vIndex] = GetCornerVertex(triData.x) + new float3(x, y, z);
        vertices[vIndex + 1] = GetCornerVertex(triData.y) + new float3(x, y, z);
        vertices[vIndex + 2] = GetCornerVertex(triData.z) + new float3(x, y, z);
        vertices[vIndex + 3] = GetCornerVertex(triData.w) + new float3(x, y, z);

        int lookupIndex = (blockID * 6) + face;
        float4 uvRect = blockFaceUVs[lookupIndex];
        float4 faceColor = blockFaceColors[lookupIndex];

        uvs[vIndex] = new float2(uvRect.x, uvRect.y);
        uvs[vIndex + 1] = new float2(uvRect.x, uvRect.w);
        uvs[vIndex + 2] = new float2(uvRect.z, uvRect.y);
        uvs[vIndex + 3] = new float2(uvRect.z, uvRect.w);

        colors[vIndex] = faceColor;
        colors[vIndex + 1] = faceColor;
        colors[vIndex + 2] = faceColor;
        colors[vIndex + 3] = faceColor;

        int triStartIndex = (vIndex * 3 / 2);
        triangles[triStartIndex + 0] = vIndex;
        triangles[triStartIndex + 1] = vIndex + 1;
        triangles[triStartIndex + 2] = vIndex + 2;
        triangles[triStartIndex + 3] = vIndex + 2;
        triangles[triStartIndex + 4] = vIndex + 1;
        triangles[triStartIndex + 5] = vIndex + 3;

        int submeshIdx = 0;
        if (blockID < blockMaterialIndices.Length)
        {
            submeshIdx = blockMaterialIndices[blockID];
        }
        triangleSubmeshIndices[faceIndex] = submeshIdx;

        counter[0] += 4;
    }

    private int GetFlatIndex(int x, int y, int z) => x + (y * 16) + (z * 16 * 64);

    private int3 GetFaceNormal(int face)
    {
        if (face == 0) return new int3(0, 0, 1);
        if (face == 1) return new int3(0, 0, -1);
        if (face == 2) return new int3(0, 1, 0);
        if (face == 3) return new int3(0, -1, 0);
        if (face == 4) return new int3(-1, 0, 0);
        return new int3(1, 0, 0);
    }

    private float3 GetCornerVertex(int index)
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

    private int4 GetTriangleIndices(int face)
    {
        if (face == 0) return new int4(5, 6, 4, 7); // Front (+Z)
        if (face == 1) return new int4(0, 3, 1, 2); // Back (-Z)
        if (face == 2) return new int4(3, 7, 2, 6); // Top (+Y)
        if (face == 3) return new int4(4, 0, 5, 1); // Bottom (-Y)
        if (face == 4) return new int4(4, 7, 0, 3); // Left (-X)
        return new int4(1, 2, 5, 6);               // Right (+X)
    }
}