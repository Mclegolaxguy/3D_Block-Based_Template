using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// In-game panel for tweaking terrain features, seed and render distance, and for saving/loading.
/// Toggled by an input action (F1 by default). Unlocks the cursor while open.
/// Note: in the Editor, changes are written to the profile assets and persist after Play Mode.
/// </summary>
public class WorldCustomizerGUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private WorldManager worldManager;
    [Tooltip("Optional. Enables the Save / Load buttons.")]
    [SerializeField] private WorldSaveSystem saveSystem;

    [Header("Input Actions")]
    [SerializeField] private InputActionReference toggleAction;

    [Header("Panel")]
    [SerializeField] private bool visibleOnStart = false;
    [SerializeField] private float panelWidth = 520f;

    private bool visible;
    private Vector2 scroll;

    private void OnEnable()
    {
        if (toggleAction != null && toggleAction.action != null) toggleAction.action.Enable();
    }

    private void Start() => SetVisible(visibleOnStart);

    private void Update()
    {
        if (toggleAction != null && toggleAction.action != null && toggleAction.action.WasPressedThisFrame()) SetVisible(!visible);
    }

    public void SetVisible(bool show)
    {
        visible = show;
        Cursor.lockState = show ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = show;
    }

    private void OnGUI()
    {
        if (!visible || worldManager == null || worldManager.Profile == null) return;
        VoxelWorldProfile profile = worldManager.Profile;
        TerrainGenerationProfile terrain = profile.TerrainProfile;
        BlockRegistry registry = profile.BlockRegistry;
        if (terrain == null || registry == null) return;

        float width = Mathf.Min(panelWidth, Screen.width - 20f);
        Rect panel = new Rect(10f, 10f, width, Screen.height - 20f);
        GUI.Box(panel, "World Customizer (F1 to close)");
        GUILayout.BeginArea(new Rect(panel.x + 10f, panel.y + 26f, panel.width - 20f, panel.height - 36f));

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Generate New World", "Discard edits and generate from the seed below."), GUILayout.Height(26f))) worldManager.GenerateWorld();
        if (GUILayout.Button(new GUIContent("Regenerate (Keep Edits)", "Apply feature changes, keep your builds."), GUILayout.Height(26f))) worldManager.RegenerateKeepingEdits();
        GUILayout.EndHorizontal();

        if (saveSystem != null)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"Save '{saveSystem.QuickSaveSlot}'")) saveSystem.Save(saveSystem.QuickSaveSlot);
            GUI.enabled = saveSystem.HasSave(saveSystem.QuickSaveSlot);
            if (GUILayout.Button($"Load '{saveSystem.QuickSaveSlot}'")) saveSystem.Load(saveSystem.QuickSaveSlot);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent($"Seed: {terrain.Seed}", "Used by Generate New World."), GUILayout.Width(120f));
        terrain.Seed = Mathf.RoundToInt(GUILayout.HorizontalSlider(terrain.Seed, -10000f, 10000f));
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent($"Render Dist: {profile.RenderDistance}", "Applies immediately."), GUILayout.Width(120f));
        profile.RenderDistance = Mathf.RoundToInt(GUILayout.HorizontalSlider(profile.RenderDistance, 1f, 16f));
        GUILayout.EndHorizontal();

        GUILayout.Label($"Current seed {worldManager.CurrentSeed}  ·  {worldManager.LoadedChunkCount} chunks loaded");

        GUILayout.Space(4f);
        if (GUILayout.Button(new GUIContent("+ Add Root Feature", "Append a top-level feature."))) terrain.Features.Add(new TerrainFeature { featureName = $"Feature {terrain.Features.Count + 1}" });

        scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
        terrain.ResolveParents(out int[] levels);
        for (int i = 0; i < terrain.Features.Count; i++)
        {
            if (DrawFeature(terrain.Features, i, levels[i], registry, worldManager.ActiveChunkHeight)) break; // list changed; redraw next frame
        }
        GUILayout.EndScrollView();

        GUILayout.Label(string.IsNullOrEmpty(GUI.tooltip) ? "Hover a control for help." : GUI.tooltip, GUI.skin.box);
        GUILayout.EndArea();
    }

    /// <summary>Draws one feature. Returns true if the list was structurally modified.</summary>
    private static bool DrawFeature(List<TerrainFeature> features, int index, int level, BlockRegistry registry, int worldHeight)
    {
        TerrainFeature f = features[index];
        if (f == null) return false;
        float indent = level * 16f;

        GUILayout.BeginVertical("box");
        GUILayout.BeginHorizontal();
        GUILayout.Space(indent);
        f.featureName = GUILayout.TextField(f.featureName ?? "", GUILayout.Width(110f));

        if (GUILayout.Button("◄", GUILayout.Width(22f))) f.block = CycleBlock(registry, f.block, -1);
        GUILayout.Label(new GUIContent(f.block != null ? f.block.DisplayName : "Air", "Block placed by this feature."), GUILayout.Width(70f));
        if (GUILayout.Button("►", GUILayout.Width(22f))) f.block = CycleBlock(registry, f.block, 1);

        bool changed = false;
        if (GUILayout.Button(new GUIContent("+Child", "Add a child feature constrained to this one."), GUILayout.Width(50f)))
        {
            int insertAt = SubtreeEnd(features, index, level);
            features.Insert(insertAt, new TerrainFeature { featureName = "Child", nestLevel = level + 1 });
            changed = true;
        }
        if (!changed && GUILayout.Button(new GUIContent("X", "Remove this feature and its children."), GUILayout.Width(22f)))
        {
            features.RemoveRange(index, SubtreeEnd(features, index, level) - index);
            changed = true;
        }
        GUILayout.EndHorizontal();

        if (!changed)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(indent);
            f.overrideExisting = GUILayout.Toggle(f.overrideExisting, new GUIContent("Override", "ON replaces blocks, OFF only fills Air."), GUILayout.Width(80f));
            f.useSpike = GUILayout.Toggle(f.useSpike, new GUIContent("Column", "ON = height-map column, OFF = 3D volume."), GUILayout.Width(80f));
            GUILayout.EndHorizontal();

            int maxY = worldHeight - 1;
            GUILayout.BeginHorizontal();
            GUILayout.Space(indent);
            f.boundingBottomY = IntSlider($"Bottom {f.boundingBottomY}", "Inclusive lower Y.", f.boundingBottomY, 0, maxY);
            f.boundingTopY = IntSlider($"Top {f.boundingTopY}", "Inclusive upper Y.", f.boundingTopY, 0, maxY);
            f.maxProtrusion = IntSlider($"Protrude {f.maxProtrusion}", "Blocks allowed outside bounds.", f.maxProtrusion, 0, 16);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Space(indent);
            f.noiseAmplitude = FloatSlider($"Amp {f.noiseAmplitude:0.0}", "Height / strength.", f.noiseAmplitude, 0f, worldHeight);
            f.yFrequency = FloatSlider($"Scale {f.yFrequency:0.00}", "Low = smooth, high = steep.", f.yFrequency, 0f, 1f);
            f.xFrequency = FloatSlider($"Cover {f.xFrequency:0.00}", "How often it appears.", f.xFrequency, 0f, 1f);
            GUILayout.EndHorizontal();
        }

        GUILayout.EndVertical();
        return changed;
    }

    private static int SubtreeEnd(List<TerrainFeature> features, int index, int level)
    {
        int end = index + 1;
        while (end < features.Count && features[end] != null && features[end].nestLevel > level) end++;
        return end;
    }

    private static BlockDefinition CycleBlock(BlockRegistry registry, BlockDefinition current, int step)
    {
        int count = registry.IdCount; // includes Air at id 0
        int id = (registry.GetId(current) + step + count) % count;
        return registry.GetBlock((byte)id);
    }

    private static int IntSlider(string label, string tip, int value, int min, int max)
    {
        GUILayout.Label(new GUIContent(label, tip), GUILayout.Width(78f));
        return Mathf.RoundToInt(GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(60f)));
    }

    private static float FloatSlider(string label, string tip, float value, float min, float max)
    {
        GUILayout.Label(new GUIContent(label, tip), GUILayout.Width(78f));
        return GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(60f));
    }
}
