using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Serializable save file. Only player edits are stored; terrain is rebuilt from the seed.</summary>
[Serializable]
public class WorldSaveData
{
    public int version;
    public string worldProfile;
    public int seed;
    public int chunkWidth;
    public int chunkHeight;
    public Vector3 playerPosition;
    public float playerYaw;
    public float cameraPitch;
    /// <summary>Block Ids referenced by this save. Index 0 is always "air".</summary>
    public List<string> palette = new List<string>();
    public List<ChunkSaveData> chunks = new List<ChunkSaveData>();
}

[Serializable]
public class ChunkSaveData
{
    public int x;
    public int z;
    public List<int> voxelIndices = new List<int>();
    public List<int> paletteIndices = new List<int>();
}

/// <summary>
/// Saves and loads worlds as JSON in Application.persistentDataPath/&lt;folder&gt;/&lt;slot&gt;.json.
/// Block edits are stored by BlockDefinition.BlockId so registries can be reordered or extended safely.
/// </summary>
public class WorldSaveSystem : MonoBehaviour
{
    public const int CurrentVersion = 1;

    [Header("References")]
    [SerializeField] private WorldManager worldManager;
    [SerializeField] private FirstPersonController player;

    [Header("Files")]
    [Tooltip("Sub-folder of Application.persistentDataPath.")]
    [SerializeField] private string saveFolder = "Saves";
    [Tooltip("Slot used by the quick save / quick load actions.")]
    [SerializeField] private string quickSaveSlot = "quicksave";

    [Header("Input Actions")]
    [SerializeField] private InputActionReference quickSaveAction;
    [SerializeField] private InputActionReference quickLoadAction;

    [Header("Feedback")]
    [SerializeField] private bool showNotifications = true;
    [Min(0f)] [SerializeField] private float notificationDuration = 2f;

    /// <summary>Raised after a successful save with the file path.</summary>
    public event Action<string> Saved;
    /// <summary>Raised after a successful load with the file path.</summary>
    public event Action<string> Loaded;

    private string notification;
    private float notificationUntil;

    public string QuickSaveSlot => quickSaveSlot;

    private void OnEnable()
    {
        if (quickSaveAction != null && quickSaveAction.action != null) quickSaveAction.action.Enable();
        if (quickLoadAction != null && quickLoadAction.action != null) quickLoadAction.action.Enable();
    }

    private void Update()
    {
        if (quickSaveAction != null && quickSaveAction.action != null && quickSaveAction.action.WasPressedThisFrame()) Save(quickSaveSlot);
        if (quickLoadAction != null && quickLoadAction.action != null && quickLoadAction.action.WasPressedThisFrame()) Load(quickSaveSlot);
    }

    public string GetSavePath(string slot) => Path.Combine(Application.persistentDataPath, saveFolder, slot + ".json");

    public bool HasSave(string slot) => File.Exists(GetSavePath(slot));

    public bool Save(string slot)
    {
        if (worldManager == null || !worldManager.IsGenerated || worldManager.Registry == null)
        {
            Notify("Save failed: no world is loaded.", true);
            return false;
        }

        BlockRegistry registry = worldManager.Registry;
        WorldSaveData data = new WorldSaveData
        {
            version = CurrentVersion,
            worldProfile = worldManager.Profile.name,
            seed = worldManager.CurrentSeed,
            chunkWidth = worldManager.ActiveChunkWidth,
            chunkHeight = worldManager.ActiveChunkHeight
        };

        if (player != null)
        {
            data.playerPosition = player.transform.position;
            data.playerYaw = player.Yaw;
            data.cameraPitch = player.Pitch;
        }

        Dictionary<string, int> paletteLookup = new Dictionary<string, int>();
        data.palette.Add(BlockRegistry.AirBlockId);
        paletteLookup[BlockRegistry.AirBlockId] = 0;

        foreach (KeyValuePair<Vector2Int, Dictionary<int, byte>> chunk in worldManager.ModifiedBlocks)
        {
            if (chunk.Value.Count == 0) continue;
            ChunkSaveData chunkData = new ChunkSaveData { x = chunk.Key.x, z = chunk.Key.y };
            foreach (KeyValuePair<int, byte> edit in chunk.Value)
            {
                string blockId = registry.GetBlockId(edit.Value);
                if (!paletteLookup.TryGetValue(blockId, out int paletteIndex))
                {
                    paletteIndex = data.palette.Count;
                    data.palette.Add(blockId);
                    paletteLookup[blockId] = paletteIndex;
                }
                chunkData.voxelIndices.Add(edit.Key);
                chunkData.paletteIndices.Add(paletteIndex);
            }
            data.chunks.Add(chunkData);
        }

        string path = GetSavePath(slot);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(data, true));
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            Notify("Save failed: " + e.Message, true);
            return false;
        }

        Notify($"Saved '{slot}'");
        Debug.Log($"WorldSaveSystem: saved {data.chunks.Count} edited chunk(s) to {path}", this);
        Saved?.Invoke(path);
        return true;
    }

    public bool Load(string slot)
    {
        string path = GetSavePath(slot);
        if (!File.Exists(path))
        {
            Notify($"No save named '{slot}'.", true);
            return false;
        }
        if (worldManager == null || worldManager.Profile == null || worldManager.Registry == null)
        {
            Notify("Load failed: WorldManager is not configured.", true);
            return false;
        }

        WorldSaveData data;
        try
        {
            data = JsonUtility.FromJson<WorldSaveData>(File.ReadAllText(path));
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            Notify("Load failed: file is corrupt.", true);
            return false;
        }

        if (data == null || data.version < 1 || data.version > CurrentVersion)
        {
            Notify($"Load failed: unsupported save version {data?.version}.", true);
            return false;
        }

        VoxelWorldProfile profile = worldManager.Profile;
        if (data.chunkWidth != profile.ChunkWidth || data.chunkHeight != profile.ChunkHeight)
        {
            Notify($"Load failed: save uses {data.chunkWidth}x{data.chunkHeight} chunks, profile uses {profile.ChunkWidth}x{profile.ChunkHeight}.", true);
            return false;
        }

        // Map saved Block Ids onto the current registry.
        BlockRegistry registry = worldManager.Registry;
        byte[] paletteToId = new byte[data.palette.Count];
        for (int i = 0; i < data.palette.Count; i++)
        {
            if (!registry.TryGetIdByBlockId(data.palette[i], out paletteToId[i]))
            {
                Debug.LogWarning($"WorldSaveSystem: block '{data.palette[i]}' is not in the registry; it will load as Air.", this);
                paletteToId[i] = BlockRegistry.AirId;
            }
        }

        int maxIndex = data.chunkWidth * data.chunkWidth * data.chunkHeight;
        Dictionary<Vector2Int, Dictionary<int, byte>> edits = new Dictionary<Vector2Int, Dictionary<int, byte>>();
        foreach (ChunkSaveData chunk in data.chunks)
        {
            Dictionary<int, byte> chunkEdits = new Dictionary<int, byte>();
            int count = Mathf.Min(chunk.voxelIndices.Count, chunk.paletteIndices.Count);
            for (int i = 0; i < count; i++)
            {
                int voxel = chunk.voxelIndices[i];
                int palette = chunk.paletteIndices[i];
                if (voxel < 0 || voxel >= maxIndex || palette < 0 || palette >= paletteToId.Length) continue;
                chunkEdits[voxel] = paletteToId[palette];
            }
            edits[new Vector2Int(chunk.x, chunk.z)] = chunkEdits;
        }

        // Move the player first so streaming starts around the saved position.
        if (player != null) player.Teleport(data.playerPosition, data.playerYaw, data.cameraPitch);
        worldManager.LoadWorld(data.seed, edits);

        Notify($"Loaded '{slot}'");
        Loaded?.Invoke(path);
        return true;
    }

    private void Notify(string message, bool isError = false)
    {
        if (isError) Debug.LogWarning("WorldSaveSystem: " + message, this);
        notification = message;
        notificationUntil = Time.unscaledTime + notificationDuration;
    }

    private void OnGUI()
    {
        if (!showNotifications || string.IsNullOrEmpty(notification) || Time.unscaledTime > notificationUntil) return;
        GUI.Box(new Rect(Screen.width - 330f, 10f, 320f, 26f), notification);
    }
}
