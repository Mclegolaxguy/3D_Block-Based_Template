#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// One-stop inspector for the voxel world: validation, generation controls, runtime stats,
/// and inline editors for every profile the world uses.
/// </summary>
[CustomEditor(typeof(WorldManager))]
public class WorldManagerEditor : Editor
{
    private static bool showWorldProfile = true;
    private static bool showTerrainProfile;
    private static bool showBlockRegistry;

    private Editor worldProfileEditor;
    private Editor terrainProfileEditor;
    private Editor registryEditor;

    public override void OnInspectorGUI()
    {
        WorldManager worldManager = (WorldManager)target;

        DrawDefaultInspector();
        EditorGUILayout.Space(8f);

        VoxelWorldProfile profile = worldManager.Profile;
        if (profile == null)
        {
            EditorGUILayout.HelpBox("Assign a World Profile (Assets > Create > Voxel Template > World Profile).", MessageType.Error);
            return;
        }

        DrawValidation(profile.Validate());
        DrawControls(worldManager);

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Profiles", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("These are shared assets. Edits apply to every scene using them and persist after Play Mode.", MessageType.None);

        DrawInlineEditor(ref showWorldProfile, profile, ref worldProfileEditor, "World Profile");
        DrawInlineEditor(ref showTerrainProfile, profile.TerrainProfile, ref terrainProfileEditor, "Terrain Generation");
        DrawInlineEditor(ref showBlockRegistry, profile.BlockRegistry, ref registryEditor, "Block Registry");
    }

    private static void DrawValidation(List<string> problems)
    {
        if (problems.Count == 0)
        {
            EditorGUILayout.HelpBox("World configuration is valid.", MessageType.Info);
            return;
        }
        foreach (string problem in problems) EditorGUILayout.HelpBox(problem, MessageType.Warning);
    }

    private static void DrawControls(WorldManager worldManager)
    {
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("Generation", EditorStyles.boldLabel);

        if (!Application.isPlaying)
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Generate Preview", "Builds a small area around the player in the Scene view.")))
            {
                worldManager.GenerateEditorPreview();
            }
            if (GUILayout.Button(new GUIContent("Clear Preview", "Removes preview chunks. Clear before saving the scene to keep it small.")))
            {
                worldManager.ClearWorld();
            }
            EditorGUILayout.EndHorizontal();
            if (worldManager.LoadedChunkCount > 0)
                EditorGUILayout.HelpBox("Preview chunks are scene objects. Clear them before saving the scene.", MessageType.None);
            return;
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Generate New World", "Discards player edits and generates from the profile seed.")))
        {
            worldManager.GenerateWorld();
        }
        if (GUILayout.Button(new GUIContent("Regenerate (Keep Edits)", "Applies profile changes while keeping the seed and player edits.")))
        {
            worldManager.RegenerateKeepingEdits();
        }
        EditorGUILayout.EndHorizontal();

        int editedBlocks = 0;
        foreach (Dictionary<int, byte> edits in worldManager.ModifiedBlocks.Values) editedBlocks += edits.Count;
        EditorGUILayout.LabelField("Seed", worldManager.CurrentSeed.ToString());
        EditorGUILayout.LabelField("Chunk Size", $"{worldManager.ActiveChunkWidth} x {worldManager.ActiveChunkHeight} x {worldManager.ActiveChunkWidth}");
        EditorGUILayout.LabelField("Loaded Chunks", worldManager.LoadedChunkCount.ToString());
        EditorGUILayout.LabelField("Edited Blocks", editedBlocks.ToString());
    }

    private static void DrawInlineEditor(ref bool expanded, Object asset, ref Editor cachedEditor, string label)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        expanded = EditorGUILayout.Foldout(expanded, label, true, EditorStyles.foldoutHeader);
        using (new EditorGUI.DisabledScope(asset == null))
        {
            if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(60f)))
            {
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
            }
        }
        EditorGUILayout.EndHorizontal();

        if (expanded)
        {
            if (asset == null)
            {
                EditorGUILayout.HelpBox($"No {label} assigned.", MessageType.Warning);
            }
            else
            {
                CreateCachedEditor(asset, null, ref cachedEditor);
                EditorGUI.indentLevel++;
                cachedEditor.OnInspectorGUI();
                EditorGUI.indentLevel--;
            }
        }
        EditorGUILayout.EndVertical();
    }

    private void OnDisable()
    {
        if (worldProfileEditor != null) DestroyImmediate(worldProfileEditor);
        if (terrainProfileEditor != null) DestroyImmediate(terrainProfileEditor);
        if (registryEditor != null) DestroyImmediate(registryEditor);
    }
}
#endif
