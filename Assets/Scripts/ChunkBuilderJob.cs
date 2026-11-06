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
    [ReadOnly] public NativeArray<WorldLayerData> worldLayers;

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

        // 1. GENERATE VOXEL DATA USING CUMULATIVE LAYER STACK
        if (generateVoxels)
        {
            for (int x = 0; x < 16; x++)
            {
                for (int z = 0; z < 16; z++)
                {
                    int globalX = x + chunkGlobalPos.x;
                    int globalZ = z + chunkGlobalPos.y;

                    int currentY = 0;
                    for (int l = 0; l < worldLayers.Length; l++)
                    {
                        WorldLayerData layer = worldLayers[l];

                        int layerThickness = layer.baseThickness;
                        if (layer.noiseAmplitude > 0f)
                        {
                            float noiseVal = noise.cnoise(new float2(
                                globalX * layer.noiseScale + seed + (l * 1000f),
                                globalZ * layer.noiseScale + seed + (l * 1000f)
                            ));
                            layerThickness = math.max(1, layer.baseThickness + (int)(noiseVal * layer.noiseAmplitude));
                        }

                        int startY = currentY;
                        int endY = math.min(63, currentY + layerThickness);

                        for (int y = startY; y <= endY; y++)
                        {
                            if (y < 64)
                            {
                                voxelMap[GetFlatIndex(x, y, z)] = layer.blockID;
                            }
                        }

                        currentY = endY + 1;
                        if (currentY >= 64) break;
                    }

                    for (int y = currentY; y < 64; y++)
                    {
                        voxelMap[GetFlatIndex(x, y, z)] = blockIDs.air;
                    }
                }
            }
        }

        // 2. BUILD MESH DATA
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

    private byte GenerateBlockAtGlobal(int globalX, int globalY, int globalZ)
    {
        int currentY = 0;
        for (int l = 0; l < worldLayers.Length; l++)
        {
            WorldLayerData layer = worldLayers[l];
            int layerThickness = layer.baseThickness;
            if (layer.noiseAmplitude > 0f)
            {
                float noiseVal = noise.cnoise(new float2(
                    globalX * layer.noiseScale + seed + (l * 1000f),
                    globalZ * layer.noiseScale + seed + (l * 1000f)
                ));
                layerThickness = math.max(1, layer.baseThickness + (int)(noiseVal * layer.noiseAmplitude));
            }

            int startY = currentY;
            int endY = currentY + layerThickness;

            if (globalY >= startY && globalY <= endY)
            {
                return layer.blockID;
            }

            currentY = endY + 1;
        }
        return blockIDs.air;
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
            return GenerateBlockAtGlobal(globalX, ny, globalZ) != blockIDs.air;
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