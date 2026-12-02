#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Block inspector: hides irrelevant face fields and previews the atlas tiles.</summary>
[CustomEditor(typeof(BlockDefinition))]
public class BlockDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        BlockDefinition block = (BlockDefinition)target;

        EditorGUILayout.PropertyField(serializedObject.FindProperty("blockId"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("displayName"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("isBreakable"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("isPlaceable"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("isTransparent"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("material"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("atlasSizeInTiles"));

        SerializedProperty separate = serializedObject.FindProperty("separateFaces");
        EditorGUILayout.PropertyField(separate);

        Texture atlas = block.Material != null && block.Material.HasProperty("_BaseMap") ? block.Material.GetTexture("_BaseMap")
            : block.Material != null ? block.Material.mainTexture : null;

        if (separate.boolValue)
        {
            SerializedProperty tiles = serializedObject.FindProperty("faceTiles");
            SerializedProperty tints = serializedObject.FindProperty("faceTints");
            for (int face = 0; face < BlockDefinition.FaceCount && face < tiles.arraySize && face < tints.arraySize; face++)
            {
                DrawFaceRow(BlockDefinition.FaceNames[face], tiles.GetArrayElementAtIndex(face), tints.GetArrayElementAtIndex(face), atlas, block.AtlasSizeInTiles);
            }
        }
        else
        {
            DrawFaceRow("All Faces", serializedObject.FindProperty("allFacesTile"), serializedObject.FindProperty("allFacesTint"), atlas, block.AtlasSizeInTiles);
        }

        if (block.Material == null) EditorGUILayout.HelpBox("No material: the registry's fallback material will be used.", MessageType.Warning);
        EditorGUILayout.HelpBox("Rendering changes apply when the world is regenerated.", MessageType.None);
        serializedObject.ApplyModifiedProperties();
    }

    private static void DrawFaceRow(string label, SerializedProperty tile, SerializedProperty tint, Texture atlas, int atlasSize)
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        Rect preview = GUILayoutUtility.GetRect(36f, 36f, GUILayout.Width(36f), GUILayout.Height(36f));
        if (atlas != null)
        {
            float size = 1f / Mathf.Max(1, atlasSize);
            Vector2Int t = tile.vector2IntValue;
            GUI.color = tint.colorValue;
            GUI.DrawTextureWithTexCoords(preview, atlas, new Rect(t.x * size, t.y * size, size, size));
            GUI.color = Color.white;
        }
        else
        {
            EditorGUI.DrawRect(preview, tint.colorValue);
        }

        EditorGUILayout.BeginVertical();
        EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel);
        EditorGUILayout.PropertyField(tile, new GUIContent("Tile"));
        EditorGUILayout.PropertyField(tint, new GUIContent("Tint"));
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndHorizontal();
    }
}

/// <summary>Registry inspector: validation, runtime ID table and a helper to collect blocks.</summary>
[CustomEditor(typeof(BlockRegistry))]
public class BlockRegistryEditor : Editor
{
    private bool showIds = true;

    public override void OnInspectorGUI()
    {
        BlockRegistry registry = (BlockRegistry)target;
        DrawDefaultInspector();

        foreach (string problem in registry.Validate()) EditorGUILayout.HelpBox(problem, MessageType.Warning);

        if (GUILayout.Button(new GUIContent("Add All Block Definitions In Project", "Appends every BlockDefinition asset not yet in this registry.")))
        {
            AddMissingBlocks(registry);
        }

        showIds = EditorGUILayout.Foldout(showIds, $"Runtime IDs ({registry.IdCount} / {BlockRegistry.MaxBlocks + 1})", true);
        if (showIds)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("0", "Air (reserved)");
            for (int i = 0; i < registry.Blocks.Count && i < BlockRegistry.MaxBlocks; i++)
            {
                BlockDefinition block = registry.Blocks[i];
                EditorGUILayout.LabelField((i + 1).ToString(), block != null ? $"{block.DisplayName}  [{block.BlockId}]" : "(empty)");
            }
            EditorGUI.indentLevel--;
            EditorGUILayout.HelpBox("Saves store Block Ids, so reordering this list is safe. Renaming a Block Id breaks existing saves.", MessageType.None);
        }
    }

    private static void AddMissingBlocks(BlockRegistry registry)
    {
        SerializedObject so = new SerializedObject(registry);
        SerializedProperty list = so.FindProperty("blocks");
        HashSet<BlockDefinition> existing = new HashSet<BlockDefinition>(registry.Blocks);
        int added = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:BlockDefinition"))
        {
            BlockDefinition block = AssetDatabase.LoadAssetAtPath<BlockDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (block == null || existing.Contains(block)) continue;
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = block;
            added++;
        }
        so.ApplyModifiedProperties();
        registry.InvalidateLookups();
        Debug.Log($"BlockRegistry: added {added} block(s) to '{registry.name}'.", registry);
    }
}

/// <summary>Terrain inspector: validation plus a readable outline of the feature tree.</summary>
[CustomEditor(typeof(TerrainGenerationProfile))]
public class TerrainGenerationProfileEditor : Editor
{
    private bool showOutline = true;

    public override void OnInspectorGUI()
    {
        TerrainGenerationProfile terrain = (TerrainGenerationProfile)target;
        DrawDefaultInspector();

        BlockRegistry registry = FindRegistryFor(terrain, out int height);
        foreach (string problem in terrain.Validate(registry, height)) EditorGUILayout.HelpBox(problem, MessageType.Warning);

        showOutline = EditorGUILayout.Foldout(showOutline, "Feature Outline Preview", true);
        if (showOutline)
        {
            terrain.ResolveParents(out int[] levels);
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < terrain.Features.Count; i++)
            {
                TerrainFeature f = terrain.Features[i];
                if (f == null) continue;
                builder.Append(' ', levels[i] * 4);
                builder.Append(levels[i] > 0 ? "└ " : "• ");
                builder.Append(f.featureName);
                builder.Append("  →  ");
                builder.Append(f.block != null ? f.block.DisplayName : "Air");
                builder.Append($"  (Y {f.boundingBottomY}-{f.boundingTopY}, {(f.useSpike ? "column" : "volume")})");
                builder.AppendLine();
            }
            EditorGUILayout.HelpBox(builder.Length > 0 ? builder.ToString().TrimEnd() : "No features.", MessageType.None);
        }
        EditorGUILayout.HelpBox("All terrain changes require regenerating the world (WorldManager > Regenerate).", MessageType.None);
    }

    /// <summary>Finds a world profile that uses this terrain profile so block references can be validated.</summary>
    private static BlockRegistry FindRegistryFor(TerrainGenerationProfile terrain, out int height)
    {
        height = 256;
        foreach (string guid in AssetDatabase.FindAssets("t:VoxelWorldProfile"))
        {
            VoxelWorldProfile world = AssetDatabase.LoadAssetAtPath<VoxelWorldProfile>(AssetDatabase.GUIDToAssetPath(guid));
            if (world != null && world.TerrainProfile == terrain)
            {
                height = world.ChunkHeight;
                return world.BlockRegistry;
            }
        }
        return null;
    }
}

/// <summary>World profile inspector: validation of the profile and everything it references.</summary>
[CustomEditor(typeof(VoxelWorldProfile))]
public class VoxelWorldProfileEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        VoxelWorldProfile profile = (VoxelWorldProfile)target;
        EditorGUILayout.LabelField("Loaded voxels (approx.)",
            $"{(long)profile.ChunkWidth * profile.ChunkWidth * profile.ChunkHeight * (long)(Mathf.PI * profile.RenderDistance * profile.RenderDistance):N0}");
    }
}
#endif
