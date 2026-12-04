using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    void ShowLoadedModel(LoadedBuilding building, BuildingScene scene)
    {
        Host.Viewport.Scene = scene;
        Host.Viewport.Fit();
        _maxY = scene.Bounds.IsEmpty ? 0 : scene.Bounds.Max.Y;
        ConfigureCutSlider();
        _modelEdit = new ModelEdit(building.Model);
        _selectedMesh = null;
        OnBuildingLoaded(building);
    }

    async Task WithDraftWorkspaceAsync(EditorSession session, Func<Task> install)
    {
        if (!ReferenceEquals(_session, session) || IsClosed) return;
        var location = session.Building.Location;
        if (!location.IsNew)
        {
            await install();
            return;
        }

        // Keep first save/discard from moving the workspace while the importer writes.
        IsEnabled = false;
        try
        {
            BuildingStore.StageDraft(location, session.Document.Text);
            await install();
        }
        finally
        {
            if (IsClosed || location != _location) ReleaseDraft(location);
            if (!IsClosed && !_stoppingRenderer) IsEnabled = true;
        }
    }

    void ReleaseDraft(BuildingLocation location)
    {
        try { BuildingStore.DiscardDraft(location); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EditorLog.WriteException("Could not remove the building draft workspace", ex);
        }
    }
}
