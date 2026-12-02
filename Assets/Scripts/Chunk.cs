using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// One streamed column of voxels. Owns its voxel data and mesh buffers; generation and meshing
/// run in a Burst job. Use WorldManager.SetBlock / GetBlock rather than editing chunks directly.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class Chunk : MonoBehaviour
{
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private Mesh mesh;
    private WorldManager worldManager;

    private int width;
    private int height;

    private NativeArray<byte> voxelMap;
    private NativeList<float3> vertices;
    private NativeList<float2> uvs;
    private NativeList<float4> colors;
    private NativeList<int> triangles;
    private NativeList<int> faceSubmeshIndices;
    private NativeList<int2> chunkEdits;
    private NativeHashMap<int3, byte> borderEdits;

    private JobHandle jobHandle;
    private bool isJobScheduled;
    private bool rebuildRequested;
    private bool meshDirty;
    private List<int>[] submeshTriangles;

    /// <summary>Chunk grid coordinate (X, Z).</summary>
    public Vector2Int Coord { get; private set; }
    /// <summary>World position of this chunk's (0,0,0) voxel.</summary>
    public Vector3Int ChunkPosition { get; private set; }
    /// <summary>True once the first mesh (and collider) has been built.</summary>
    public bool HasMesh { get; private set; }

    public void Initialize(WorldManager owner, Vector2Int coord)
    {
        worldManager = owner;
        width = owner.ActiveChunkWidth;
        height = owner.ActiveChunkHeight;
        Coord = coord;
        ChunkPosition = new Vector3Int(coord.x * width, 0, coord.y * width);

        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshCollider = GetComponent<MeshCollider>();
        meshRenderer.sharedMaterials = owner.ChunkMaterials;

        mesh = new Mesh { name = $"Chunk_{coord.x}_{coord.y}" };
        meshFilter.sharedMesh = mesh;

        voxelMap = new NativeArray<byte>(width * height * width, Allocator.Persistent);
        vertices = new NativeList<float3>(4096, Allocator.Persistent);
        uvs = new NativeList<float2>(4096, Allocator.Persistent);
        colors = new NativeList<float4>(4096, Allocator.Persistent);
        triangles = new NativeList<int>(6144, Allocator.Persistent);
        faceSubmeshIndices = new NativeList<int>(1024, Allocator.Persistent);
        chunkEdits = new NativeList<int2>(16, Allocator.Persistent);
        borderEdits = new NativeHashMap<int3, byte>(16, Allocator.Persistent);

        ScheduleBuild(true);
    }

    public bool IsInBounds(int x, int y, int z) => x >= 0 && x < width && y >= 0 && y < height && z >= 0 && z < width;

    public int GetFlatIndex(int x, int y, int z) => x + (y * width) + (z * width * height);

    public byte GetVoxel(int x, int y, int z)
    {
        if (!voxelMap.IsCreated || !IsInBounds(x, y, z)) return BlockRegistry.AirId;
        CompleteJob();
        return voxelMap[GetFlatIndex(x, y, z)];
    }

    /// <summary>Sets a voxel and rebuilds the mesh. Prefer WorldManager.SetBlock, which also records the edit for saving.</summary>
    public void SetVoxel(int x, int y, int z, byte blockId)
    {
        if (!voxelMap.IsCreated || !IsInBounds(x, y, z)) return;
        CompleteJob();
        voxelMap[GetFlatIndex(x, y, z)] = blockId;
        ScheduleBuild(false);
    }

    /// <summary>Rebuilds the mesh only (e.g. a neighbouring border block changed).</summary>
    public void RequestMeshRebuild()
    {
        if (!voxelMap.IsCreated) return;
        if (isJobScheduled) { rebuildRequested = true; return; }
        ScheduleBuild(false);
    }

    private void ScheduleBuild(bool generateVoxels)
    {
        CompleteJob();
        meshDirty = false; // the new job overwrites the mesh buffers

        worldManager.FillChunkEdits(Coord, chunkEdits);
        worldManager.FillBorderEdits(Coord, borderEdits);

        ChunkBuilderJob job = new ChunkBuilderJob
        {
            seed = worldManager.CurrentSeed,
            chunkWidth = width,
            chunkHeight = height,
            chunkGlobalPos = new int2(ChunkPosition.x, ChunkPosition.z),
            generateVoxels = generateVoxels,
            blockFaceUVs = worldManager.FaceUVs,
            blockFaceColors = worldManager.FaceColors,
            blockMaterialIndices = worldManager.MaterialIndices,
            blockIsOpaque = worldManager.OpaqueFlags,
            features = worldManager.FeatureData,
            chunkEdits = chunkEdits,
            borderEdits = borderEdits,
            voxelMap = voxelMap,
            vertices = vertices,
            uvs = uvs,
            colors = colors,
            triangles = triangles,
            faceSubmeshIndices = faceSubmeshIndices
        };

        jobHandle = job.Schedule();
        isJobScheduled = true;
    }

    /// <summary>Forces the pending job to finish and applies its mesh (used for edit-mode previews).</summary>
    public void CompleteJobImmediately()
    {
        CompleteJob();
        ApplyPendingMesh();
    }

    private void CompleteJob()
    {
        if (!isJobScheduled) return;
        jobHandle.Complete();
        isJobScheduled = false;
        meshDirty = true;
    }

    private void ApplyPendingMesh()
    {
        if (!meshDirty) return;
        meshDirty = false;
        BuildMesh();
    }

    private void Update()
    {
        if (isJobScheduled && jobHandle.IsCompleted) CompleteJob();
        if (isJobScheduled) return;

        ApplyPendingMesh();
        if (rebuildRequested)
        {
            rebuildRequested = false;
            ScheduleBuild(false);
        }
    }

    private void BuildMesh()
    {
        if (mesh == null || !vertices.IsCreated) return;

        int vertexCount = vertices.Length;
        int totalFaces = faceSubmeshIndices.Length;

        mesh.Clear();
        if (vertexCount == 0)
        {
            if (meshCollider != null) meshCollider.sharedMesh = null;
            HasMesh = true;
            return;
        }

        int submeshCount = Mathf.Max(1, worldManager.ChunkMaterials.Length);
        if (submeshTriangles == null || submeshTriangles.Length != submeshCount)
        {
            submeshTriangles = new List<int>[submeshCount];
            for (int i = 0; i < submeshCount; i++) submeshTriangles[i] = new List<int>(1024);
        }
        else
        {
            for (int i = 0; i < submeshCount; i++) submeshTriangles[i].Clear();
        }

        for (int f = 0; f < totalFaces; f++)
        {
            int submeshIdx = faceSubmeshIndices[f];
            if (submeshIdx < 0 || submeshIdx >= submeshCount) submeshIdx = 0;
            int triStart = f * 6;
            List<int> target = submeshTriangles[submeshIdx];
            for (int i = 0; i < 6; i++) target.Add(triangles[triStart + i]);
        }

        // Large chunks easily exceed 65k vertices.
        mesh.indexFormat = vertexCount > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(vertices.AsArray().Reinterpret<Vector3>());
        mesh.SetUVs(0, uvs.AsArray().Reinterpret<Vector2>());
        mesh.SetColors(colors.AsArray().Reinterpret<Color>());

        mesh.subMeshCount = submeshCount;
        for (int i = 0; i < submeshCount; i++) mesh.SetTriangles(submeshTriangles[i], i, false);

        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (meshCollider != null)
        {
            meshCollider.sharedMesh = null; // force the collider to re-cook
            meshCollider.sharedMesh = mesh;
        }
        HasMesh = true;
    }

    public void Cleanup()
    {
        if (isJobScheduled)
        {
            jobHandle.Complete();
            isJobScheduled = false;
        }

        if (voxelMap.IsCreated) voxelMap.Dispose();
        if (vertices.IsCreated) vertices.Dispose();
        if (uvs.IsCreated) uvs.Dispose();
        if (colors.IsCreated) colors.Dispose();
        if (triangles.IsCreated) triangles.Dispose();
        if (faceSubmeshIndices.IsCreated) faceSubmeshIndices.Dispose();
        if (chunkEdits.IsCreated) chunkEdits.Dispose();
        if (borderEdits.IsCreated) borderEdits.Dispose();
        if (mesh != null)
        {
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
            mesh = null;
        }
    }

    private void OnDestroy()
    {
        Cleanup();
    }
}