using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    // The launcher can start with a placeholder location. Only ApplyEditorState activates a project.
    BuildingLocation? _environmentSource;
    string? _environmentFile;
    BuildingEditorState? _savedEnvironment;
    bool _applyingEnvironment;

    bool SameEnvironment(BuildingLocation source, string? file) => _environmentSource is { } current &&
        (file != null ? file == _environmentFile :
            current.Source == source.Source && current.IniPath == source.IniPath);

    BuildingEditorState? ReadEditorState(BuildingLocation source)
    {
        string? file = BuildingEditorState.FileFor(_gameRoot, source);
        return SameEnvironment(source, file) ? CurrentEnvironment() : BuildingEditorState.Read(file);
    }

    BuildingEditorState? CurrentEnvironment()
    {
        if (Host.Viewport.Site is not { } site ||
            _terrainSelector.SelectedItem is not ComboBoxItem { Tag: NativeViewerTerrainPreset terrain } ||
            _previewEra.SelectedIndex < 0 || _previewSeason.SelectedIndex < 0) return null;
        var state = BuildingEditorState.Create(terrain, site) with
        {
            Era = (WorldLightEra)_previewEra.SelectedIndex,
            Season = (NativeViewerSeason)_previewSeason.SelectedIndex,
            Hour = (float)_previewTime.Value,
        };
        return _environmentSource == null ? state : state.WithListing(_environmentSource);
    }

    void ApplyEditorState(BuildingLocation source, BuildingEditorState state)
    {
        string? file = BuildingEditorState.FileFor(_gameRoot, source);
        bool different = !SameEnvironment(source, file);
        if (different) SaveEditorState();
        _applyingEnvironment = true;
        try
        {
            if (_environmentSource == null && _lights != null)
                _lights.PreviewEraChanged += era => _previewEra.SelectedIndex = (int)era;
            if (different)
            {
                if (_environmentSource != null) Host.Viewport.ResetAllTerrainEdits();
                _digToggle.IsChecked = false;
                _undergroundToggle.IsChecked = false;
                _gridToggle.IsChecked = true;
                _savedEnvironment = BuildingEditorState.Read(file);
            }
            _environmentSource = source;
            _environmentFile = file;
            Host.Viewport.Site = state.Site;
            SelectTerrain(state.Terrain);
            _previewSeason.SelectedIndex = (int)state.Season;
            _previewTime.Value = state.Hour;
            _previewEra.SelectedIndex = (int)state.Era;
            Host.Viewport.RequestNextFrameRendering();
        }
        finally { _applyingEnvironment = false; }
        SaveEditorState();
    }

    void SaveEditorState()
    {
        if (_applyingEnvironment || _environmentFile == null || CurrentEnvironment() is not { } state ||
            state == _savedEnvironment) return;
        if (state.Save(_environmentFile)) _savedEnvironment = state;
    }

    void SwitchEditorStateIdentity(BuildingLocation source)
    {
        if (_environmentSource == null) return;
        string? file = BuildingEditorState.FileFor(_gameRoot, source);
        if (!SameEnvironment(source, file)) _savedEnvironment = null;
        // A first save or Save As carries the live settings to the new identity without
        // reloading the map or discarding the user's temporary terrain edits.
        _environmentSource = source;
        _environmentFile = file;
        SaveEditorState();
    }
}
