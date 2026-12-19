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
        if (!session.Building.Location.IsWorkingCopy || _projectBusy) return;
        _projectBusy = true;
        IsEnabled = false;
        try
        {
            await install();
            _workspaceDirty = true;
        }
        finally
        {
            _projectBusy = false;
            if (!IsClosed && !_stoppingRenderer)
            {
                IsEnabled = true;
                UpdateChrome();
            }
        }
    }
}
