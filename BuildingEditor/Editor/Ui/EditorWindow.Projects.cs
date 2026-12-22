using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    BuildingProject? _project;
    bool _projectBusy, _workspaceDirty;
    bool HasChanges => _project != null && (_workspaceDirty || _session?.IsDirty == true || IsModelDirty || HasLampDraft);
    internal bool CanSaveBuilding => !_projectBusy && _project is { CanChange: true, CopyOnly: false };
    internal bool CanSaveBuildingAs => !_projectBusy && _project is { CanChange: true, Source.IsNew: false };

    internal async void SaveBuilding() => await SaveBuildingAsync(false);

    internal async Task<bool> SaveBuildingAsync(bool saveAs)
    {
        if (_project is not { } project || _session is not { } session ||
            !(saveAs ? CanSaveBuildingAs : CanSaveBuilding) || _browsing || IsClosed) return false;
        FlushPendingText();
        if (_lights?.FinishEdits() == false) return false;
        session.EndPreview();
        bool newCopy = saveAs || _location.IsNew;
        string? name = null;
        bool disable = false;
        if (newCopy)
        {
            string suggested = _location.IsNew ? "" : _location.DisplayName;
            var choice = await AskSaveNameAsync(_location, suggested);
            if (choice == null || IsClosed || session != _session) return false;
            (name, disable) = choice.Value;
            if (NewBuildingNameError(name) is { } problem) { ShowSaveMessage(problem); return false; }
        }

        _projectBusy = true;
        IsEnabled = false;
        try
        {
            var model = _modelEdit is { IsDirty: true } edit ? edit.Current : null;
            var firstError = session.Problems.FirstOrDefault(p => p.Level == ProblemLevel.Error);
            string? missingAsset = null;
            bool incomplete = firstError != null ||
                session.Building.MissingMainModel || session.Building.Model.Meshes.Count == 0;
            // Only the private copy changes before publication. Keep the saved marks
            // intact until the destination is committed so retry/discard is still possible.
            session.StageProject();
            PreparedProject? Publish()
            {
                if (name != null) return project.PublishCopy(name, incomplete, PrepareProject, out missingAsset);
                project.SaveInPlace(incomplete);
                return null;
            }
            var saved = await Task.Run(() => model == null ? Publish() :
                project.WithStagedModel(session.Building.ModelPath, NmfWriter.Write(model), Publish));
            if (saved != null)
            {
                _buildingSources?.Invalidate(BuildingSource.Editor);
                ActivateProject(saved, null, savedCopy: true);
                if (disable && !_location.IsDraft)
                {
                    try
                    {
                        await Task.Run(project.DisableOriginal);
                        var original = project.Source with { IsWorldOverhaul = true };
                        if (BuildingEditorState.FileFor(_gameRoot, original) is { } path &&
                            BuildingEditorState.Read(path) is { } prior)
                            prior.WithListing(original).Save(path);
                        _buildingSources?.Invalidate(project.Source.Source);
                    }
                    catch (Exception ex)
                    {
                        EditorLog.WriteException("Disabling the original building", ex);
                        await ShowProjectMessage("Local copy saved", "The original could not be disabled. " + ex.Message);
                        return true;
                    }
                }
            }
            else
            {
                _location = project.Source;
                _buildingSources?.Invalidate(_location.Source);
                _workspaceDirty = false;
                session.History.MarkSaved();
                if (model != null)
                {
                    _modelEdit!.MarkSaved(model);
                    ModelOrientation.Forget(model);
                    session.ReplaceBuilding(session.Building with { Model = model });
                    RefreshTransformPanel();
                }
                _statusFolder.Text = LocationPath();
                ToolTip.SetTip(_statusFolder, _statusFolder.Text);
                SwitchEditorStateIdentity(_location);
            }
            ShowSaveMessage(_location.IsDraft ? "Saved as an editor draft" : $"Saved {_location.DisplayName}");
            if (_location.IsDraft && disable)
            {
                string reason = firstError switch
                {
                    { Line: >= 0 } issue => $"building.ini, line {issue.Line + 1}  {issue.Token}\n{issue.Message}",
                    { } issue => issue.Message,
                    _ when missingAsset != null => $"The building needs the missing file {missingAsset}.",
                    _ => "The main building model is missing or has no meshes.",
                };
                await ShowProjectMessage("Draft saved", $"{reason}\n\nThe original remains enabled.");
            }
            return true;
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Saving the building", ex);
            await ShowProjectMessage("Could not save building", ex.Message);
            return false;
        }
        finally
        {
            _projectBusy = false;
            IsEnabled = true;
            UpdateChrome();
        }
    }

    async Task ShowProjectMessage(string title, string message)
    {
        if (IsClosed) return;
        IsEnabled = true;
        var dialog = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(dialog);
        var close = EditorControls.PrimaryButton("OK", dialog.Close);
        close.IsDefault = close.IsCancel = true;
        close.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20), Spacing = 16,
            Children = { new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, close },
        };
        await dialog.ShowDialog(this);
    }

    sealed record PreparedProject(BuildingProject Project, EditorSession Session, BuildingScene Scene, GraphLoad Graph,
        bool Converted);

    public async Task<bool> OpenLocationAsync(BuildingLocation location)
    {
        if (_projectBusy || _browsing || IsClosed || _stoppingRenderer) return false;
        var state = BuildingEditorState.Read(EnvironmentFileFor(location));
        NativeViewerTerrainPreset? chooseOn = null;
        if (state == null && Host.Viewport.UsesGameRenderer)
        {
            var maps = new StartBuildingWindow(_environment);
            await maps.ShowDialog(this);
            if (IsClosed || _stoppingRenderer || maps.Choice is not { } choice) return false;
            chooseOn = choice.Terrain;
        }
        return await OpenLocationAsync(location, state, chooseOn);
    }

    async Task<bool> OpenLocationAsync(BuildingLocation location, BuildingEditorState? state,
        NativeViewerTerrainPreset? chooseOn = null)
    {
        FlushPendingText();
        if (HasChanges && !await (ConfirmDiscard?.Invoke() ?? ShowDiscardDialogAsync())) return false;
        if (IsClosed || _stoppingRenderer) return false;
        return await LoadSceneAsync(location, state, chooseOn);
    }

    public async void BeginLoad()
    {
        if (_project == null || _projectBusy) return;
        await OpenLocationAsync(_location);
    }

    PreparedProject PrepareProject(BuildingProject project)
    {
        var working = project.Working;
        var graph = ReadBuildingGraph(working);
        bool converts = ConvertOnOpenObj(working) != null;
        var (building, scene) = LoadCore(working, allowMissingModel: working.IsWorkingCopy || graph.Graph != null || graph.HasLegacyFile);
        var session = new EditorSession(building, BuildingSchema.Load(), _gameRoot);
        session.Analyses.Add(doc => ConnectionModel.Problems(ConnectionModel.Parse(doc.Text.Texts)));
        session.Analyses.Add(doc => RoadsAnalysis.Problems(doc, session.Mode));
        session.Mode = _editorMode;
        session.RecomputeProblems();
        return new(project, session, scene, graph, converts);
    }

    async Task<bool> LoadSceneAsync(BuildingLocation source, BuildingEditorState? state,
        NativeViewerTerrainPreset? chooseOn = null)
    {
        if (_projectBusy) return false;
        int generation = ++_loadGeneration;
        _projectBusy = true;
        IsEnabled = false;
        Host.Overlay.Hud = "Loading…";
        BuildingProject? next = null;
        try
        {
            // Keep the live session until the candidate document and assets have loaded successfully.
            var ready = await Task.Run(() =>
            {
                next = BuildingProject.Open(source);
                return PrepareProject(next);
            });
            if (IsClosed || generation != _loadGeneration) return false;
            if (chooseOn is { } terrain)
            {
                IsEnabled = true;
                var site = await ChooseSiteAsync(terrain, null, ready.Scene, ready.Session.Document);
                if (site == null || IsClosed || _stoppingRenderer || generation != _loadGeneration) return false;
                state = BuildingEditorState.Create(terrain, site.Value);
            }
            ActivateProject(ready, state);
            return true;
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Opening the building failed", ex);
            _statusFolder.Text = $"{source.DisplayName} — load failed: {ex.Message}";
            ToolTip.SetTip(_statusFolder, _statusFolder.Text);
            return false;
        }
        finally
        {
            if (next != _project) next?.Dispose();
            _projectBusy = false;
            IsEnabled = true;
            Host.Overlay.Hud = "";
            UpdateChrome();
            _loaded.TrySetResult();
        }
    }

    void ActivateProject(PreparedProject ready, BuildingEditorState? state, bool savedCopy = false)
    {
        var previous = _project;
        CancelLegacyRoutingPlacement();
        if (_session != null) _session.Changed -= OnSessionChanged;
        if (_toolState != null) _toolState.Changed -= OnToolChanged;
        _lights?.ClearBuilding();
        _routingFileError.IsVisible = false;
        SetBuildingGraph(null);
        ResetUndergroundScene();
        _project = ready.Project;
        _location = _project.Source;
        _workspaceDirty = ready.Converted;
        _session = ready.Session;
        _sidePanel.IsEnabled = true;
        _statusPicked.Text = "";
        _statusFolder.Text = LocationPath();
        ToolTip.SetTip(_statusFolder, _statusFolder.Text);
        if (savedCopy) SwitchEditorStateIdentity(_location);
        else
        {
            if (state != null)
            {
                ApplyEditorState(_location, state);
                Host.Viewport.Camera.Pitch = .85f;
            }
            SetMode(WorkspaceMode.Building);
        }
        ShowLoadedModel(_session.Building, ready.Scene);
        _toolState = new ToolState(_session, Host.Viewport, Host.Overlay, _workspaceMode);
        _toolState.SnapStep = SnapStepSetting;
        _toolState.ShowEffects = _effectsToggle.IsChecked == true;
        SetUndergroundView(_undergroundToggle.IsChecked == true);
        _toolState.Changed += OnToolChanged;
        Host.Viewport.InputHandler = _toolState;
        _session.Changed += OnSessionChanged;
        OnSessionChanged();
        var graph = ready.Graph;
        SetBuildingGraph(graph);
        _modeButtons[WorkspaceMode.Routing].IsEnabled = true;
        if (_modeButtons.TryGetValue(WorkspaceMode.WorldLight, out var lightButton))
            lightButton.IsEnabled = true;
        previous?.Dispose();
    }
}
