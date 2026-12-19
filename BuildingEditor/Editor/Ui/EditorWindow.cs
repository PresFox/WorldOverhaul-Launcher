using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The editor window: the native game viewport on the left, a tabbed side panel on the
/// right (Outline, Inspector, Problems, Text, Meshes), a tool bar and a status bar. Once the
/// building loads it opens an <see cref="EditorSession"/> that all four editing tabs read and
/// write through; the tool bar's Undo/Redo/Save and the window title/status reflect that session.
/// </summary>
public sealed partial class EditorWindow : Window
{
    BuildingLocation _location;
    readonly EditorEnvironment _environment;
    readonly string _gameRoot;
    readonly string? _workshopCachePath;
    readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int _loadGeneration;
    float _maxY;
    EditorSession? _session;
    DispatcherTimer? _saveTimer;
    bool _closingConfirmed;

    readonly TextBlock _cutValue;
    readonly TextBlock _statusFolder;
    readonly TextBlock _statusPicked;
    readonly TextBlock _statusGl;
    readonly TextBlock _statusSave;
    readonly TextBlock _statusUnderground;
    readonly StatusCell _statusMode;
    readonly Slider _cutSlider;
    readonly ToggleButton _wireToggle;
    readonly ToggleButton _gridToggle;
    readonly ToggleButton _labelsToggle;
    readonly ToggleButton _effectsToggle;
    readonly Button _undoButton;
    readonly Button _redoButton;
    readonly Button _saveButton;
    readonly Grid _body;
    readonly Border _toolbar;
    bool _browsing;
    readonly Grid _sidePanel;
    readonly Dictionary<WorkspaceMode, ToggleButton> _modeButtons = new();
    readonly WorldLightCatalogue _lightCatalogue;
    readonly WorldLightIcons _lightIcons;
    WorldLightPanel? _lights;
    bool HasLampDraft => _lights?.Pending == true;
    readonly Control _viewTopRow;
    /// <summary>The Cut column over the top-left of the view; the transform panel sits right of it.</summary>
    Border _viewStrip = null!;
    Border _editDock = null!;
    ToggleButton _toolMove = null!;
    ToggleButton _toolScale = null!;
    ToggleButton _toolRotate = null!;
    ToolState? _toolState;
    EditorMode _editorMode = EditorMode.WorldOverhaul;
    WorkspaceMode _workspaceMode = WorkspaceMode.Building;

    public EditorWindow(string buildingFolder, string gameRoot, string? workshopCachePath = null)
        : this(BuildingStore.LocationOf(buildingFolder, gameRoot), gameRoot, workshopCachePath)
    {
    }

    public EditorWindow(BuildingLocation location, string gameRoot, string? workshopCachePath = null)
        : this(new EditorEnvironment(gameRoot, null, null, workshopCachePath), location)
    {
    }

    public EditorWindow(EditorEnvironment environment, BuildingLocation initial)
        : this(environment, initial, startGameRenderer: true)
    {
    }

    public EditorWindow(EditorEnvironment environment, BuildingLocation initial, NativeViewerTerrainPreset island)
        : this(environment, initial, startGameRenderer: true, island)
    {
    }

    internal EditorWindow(EditorEnvironment environment, BuildingLocation initial, bool startGameRenderer,
        NativeViewerTerrainPreset island = NativeViewerTerrainPreset.BuildingPlain, WorldLightCatalogue? lights = null)
    {
        _environment = environment;
        _location = initial;
        _gameRoot = environment.GameRoot;
        _lightCatalogue = lights ?? WorldLightCatalogue.Load(_gameRoot);
        _lightIcons = new WorldLightIcons(_gameRoot);
        _workshopCachePath = environment.WorkshopCachePath;
        if (environment.Log is { } sink) EditorLog.Sink = sink;

        EditorTheme.Apply(this);
        Title = BaseTitle;
        Width = 1500;
        Height = 950;
        MinWidth = 1100;
        MinHeight = 700;

        Host = new BuildingViewportHost(useGameRenderer: startGameRenderer) { Name = "ViewportHost" };

        _wireToggle = EditorControls.Toggle("Wireframe", false, on => Host.Viewport.Wireframe = on);
        _wireToggle.Name = "WireToggle";
        _gridToggle = EditorControls.Toggle("Grid", true, on => Host.Viewport.ShowGrid = on);
        _gridToggle.Name = "GridToggle";
        // Labels start off (UI-R18-C, the user's request of 2026-09-24 — "Also, set labels off by
        // default"); ViewportOverlay.ShowLabels defaults to false to match. Edit nodes still switches
        // them on.
        _labelsToggle = EditorControls.Toggle("Labels", false, on =>
        {
            Host.Overlay.ShowLabels = on;
            Host.Overlay.Update(Host.Viewport);
            Host.Viewport.RequestNextFrameRendering();
        });
        _labelsToggle.Name = "LabelsToggle";
        // Off by default (the user's request of 2026-09-24: "set effects to be disabled by default").
        _effectsToggle = EditorControls.Toggle("Effects", false, on => { if (_toolState is { } t) t.ShowEffects = on; });
        _effectsToggle.Name = "EffectsToggle";
        _cutSlider = EditorControls.Number(0, 1, 1, ApplyCut);
        _cutSlider.Name = "CutSlider";
        _cutValue = new TextBlock
        {
            Text = "∞",
            Name = "CutValue",
            Foreground = Brushes.White,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Host.AddControls(BuildViewStrip(), fitHeight: true);
        _viewTopRow = BuildViewTopRow();
        Host.AddControls(_viewTopRow);
        Host.AddControls(BuildModeDock());
        Host.AddControls(BuildEditDock());
        Host.AddControls(BuildTransformPanel());

        // The band's brand block: the launcher's sidebar logo, then the Georgia display title
        // (UI-R13a-A). The logo carries the launcher's own automation name.
        var logo = new Image
        {
            Name = "ToolBarLogo",
            Source = EditorTheme.Logo(),
            Height = 34,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Avalonia.Automation.AutomationProperties.SetName(logo, "World Overhaul");

        var appTitle = new TextBlock
        {
            Name = "AppTitle",
            Text = "Building Editor",
            FontFamily = EditorTheme.DisplayFont,
            FontSize = 22,
            Foreground = EditorTheme.HeroText,
            Margin = new Thickness(10, 0, 24, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        brand.Children.Add(logo);
        brand.Children.Add(appTitle);

        _undoButton = ImageButtons.Button("UndoButton", "topbar/undo.png", "Undo (Ctrl+Z)", 36, UndoEdit);
        _undoButton.IsEnabled = false;
        _redoButton = ImageButtons.Button("RedoButton", "topbar/redo.png", "Redo (Ctrl+Y)", 36, RedoEdit);
        _redoButton.IsEnabled = false;
        _saveButton = EditorControls.PrimaryButton("Save", SaveBuilding);
        _saveButton.Name = "SaveButton";
        _saveButton.FontSize = 14;
        _saveButton.Padding = new Thickness(18, 6);
        _saveButton.IsEnabled = false;
        _saveButton.HorizontalAlignment = HorizontalAlignment.Right;
        _saveButton.VerticalAlignment = VerticalAlignment.Center;

        // The tool bar mirrors the body's two columns (the viewport column and the 420 px side
        // panel), so Undo / Redo line up with the right edge of the 3D view and Save stays over the
        // side panel at the window's right end (UI-R9b-H). The Menu button and the mode toggles are
        // no longer here — they float over the bottom centre of the view (see BuildModeDock).
        var resetView = EditorControls.Button("Fit building", FitCurrentView);
        ToolTip.SetTip(resetView, "Frame the whole building (F)");
        var undoRedo = EditorControls.Horizontal(BuildTerrainControl(island), BuildLightingControl(), resetView, _undoButton, _redoButton);
        undoRedo.Spacing = 8;
        undoRedo.HorizontalAlignment = HorizontalAlignment.Right;
        undoRedo.VerticalAlignment = VerticalAlignment.Center;
        var viewportTools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(brand, 0);
        Grid.SetColumn(undoRedo, 1);
        viewportTools.Children.Add(brand);
        viewportTools.Children.Add(undoRedo);

        // The problems badge sits just left of Save (the user's request of 2026-09-24: "Add a warning
        // icon with a number (4) for problems next to the save button").
        var saveRow = EditorControls.Horizontal(BuildProblemsBadge(), _saveButton);
        saveRow.Spacing = 0;
        saveRow.HorizontalAlignment = HorizontalAlignment.Right;
        saveRow.VerticalAlignment = VerticalAlignment.Center;
        var saveHost = new Grid { Margin = new Thickness(0, 0, 12, 0) };
        saveHost.Children.Add(saveRow);

        var toolbarRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,420") };
        Grid.SetColumn(viewportTools, 0);
        Grid.SetColumn(saveHost, 1);
        toolbarRow.Children.Add(viewportTools);
        toolbarRow.Children.Add(saveHost);

        _toolbar = new Border
        {
            Name = "ToolBar",
            Background = EditorTheme.Band,
            Height = EditorTheme.ToolBarHeight,
            Child = toolbarRow,
        };

        _sidePanel = BuildSidePanel();

        // A hairline in the side panel's own gutter separates the 3D view from the panel (UI-R13a-C).
        var panelEdge = new Border
        {
            Name = "SidePanelEdge",
            Width = 1,
            Background = EditorTheme.PanelBorder,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        // The 3D view owns its whole column: the palette strip that used to sit above it is gone
        // (UI-R17), so nothing stands between the tool bar and the view.
        _body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,420"), RowDefinitions = new RowDefinitions("*") };
        Grid.SetColumn(Host, 0);
        Grid.SetColumn(panelEdge, 1);
        Grid.SetColumn(_sidePanel, 1);
        _body.Children.Add(Host);
        _body.Children.Add(panelEdge);
        _body.Children.Add(_sidePanel);

        _statusFolder = new StatusCell { Name = "StatusPath" };
        _statusPicked = new StatusCell { Name = "StatusPick" };
        _statusSave = new StatusCell { Name = "StatusSave" };
        _statusMode = new StatusCell { Name = "StatusMode" };
        _statusGl = new StatusCell { Name = "StatusGl", Foreground = EditorTheme.TextMuted };
        _statusUnderground = new StatusCell { Name = "StatusUnderground" };
        var status = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("2*,3*,2*,Auto,Auto,Auto"),
            Margin = new Thickness(8, 2, 8, 4),
        };
        Grid.SetColumn(_statusFolder, 0);
        Grid.SetColumn(_statusPicked, 1);
        Grid.SetColumn(_statusSave, 2);
        Grid.SetColumn(_statusMode, 3);
        Grid.SetColumn(_statusGl, 4);
        Grid.SetColumn(_statusUnderground, 5);
        status.Children.Add(_statusFolder);
        status.Children.Add(_statusPicked);
        status.Children.Add(_statusSave);
        status.Children.Add(_statusMode);
        status.Children.Add(_statusGl);
        status.Children.Add(_statusUnderground);

        // The launcher's footer: a cream band under a 1 px top line (UI-R13a-B).
        var statusBar = new Border
        {
            Name = "StatusBar",
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.PanelBorder,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = status,
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(_toolbar, 0);
        Grid.SetRow(_body, 1);
        Grid.SetRow(statusBar, 2);
        root.Children.Add(_toolbar);
        root.Children.Add(_body);
        root.Children.Add(statusBar);
        Content = root;

        // Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z are read on the way down, so they reach the session from
        // anywhere in the window — the viewport, a focused button, the side panel — instead of being
        // swallowed by whatever control has focus. Only the ini editor keeps them (UI-R9b-I).
        AddHandler(KeyDownEvent, OnUndoRedoKeyDown, RoutingStrategies.Tunnel);

        Host.Viewport.Picked += OnPicked;
        _statusFolder.Text = LocationPath();
        if (startGameRenderer)
        {
            SetGameStatus("Starting game renderer…");
            Host.NativeStatusChanged += SetGameStatus;
            Opened += (_, _) => Host.StartGameRenderer(_gameRoot);
        }

        SetEditorMode(EditorMode.WorldOverhaul);
        SetMode(WorkspaceMode.Building);

        BeginLoad();
    }

    /// <summary>The viewport host this window owns.</summary>
    public BuildingViewportHost Host { get; }

    void SetGameStatus(string message)
    {
        _statusGl.MaxWidth = 320;
        _statusGl.Text = message;
        ToolTip.SetTip(_statusGl, message);
    }

    internal void FitCurrentView() => Host.Viewport.Fit();

    /// <summary>Opens the Menu window on top of the editor and returns it (for tests). The window
    /// is shown as a modal dialog so its Open/Save/Reload/Fit/Quit actions can close it first.</summary>
    public MenuWindow ShowMenu()
    {
        var menu = new MenuWindow(this);
        _ = menu.ShowDialog(this);
        return menu;
    }

    /// <summary>The workspace the six mode buttons select; Building at start.</summary>
    public WorkspaceMode Mode => _workspaceMode;

    /// <summary>The session mode (WorldOverhaul at start); see <see cref="SetEditorMode"/>.</summary>
    public EditorMode EditorMode => _editorMode;

    /// <summary>The building currently shown, which the window's own Open building… may change.</summary>
    public BuildingLocation Location => _location;

    /// <summary>Completes when the building is shown or the load has failed.</summary>
    public Task BuildingShown => _loaded.Task;

    /// <summary>The editing session, once the building has loaded; null before then.</summary>
    public EditorSession? Session => _session;

    /// <summary>The viewport tool state, once the building has loaded; null before then.</summary>
    public ToolState? ToolState => _toolState;

    /// <summary>Set by the smoke test to answer the unsaved-changes prompt without a dialog.
    /// Returns true to discard and close, false to keep editing.</summary>
    public Func<Task<bool>>? ConfirmDiscard { get; set; }

    /// <summary>Set by the smoke test to answer the import-model file pick without a dialog; returns
    /// the chosen OBJ path, or null to cancel.</summary>
    public Func<Task<string?>>? PickModelFile { get; set; }

    /// <summary>True once the window has actually closed (for the smoke test's close check).</summary>
    public bool IsClosed { get; private set; }

    /// <summary>The window title: the building name and its source, with a dirty star.</summary>
    string BaseTitle => $"{_location.DisplayName} — {SourceLabel(_location.Source)}";

    static string SourceLabel(BuildingSource source) => source switch
    {
        BuildingSource.Editor => "editor",
        BuildingSource.Wip => "workshop WIP",
        BuildingSource.Native => "native",
        BuildingSource.Workshop => "workshop",
        _ => "building",
    };

    /// <summary>The path shown in the status bar: the native ini, or the building folder.</summary>
    string LocationPath() => _location.IsNew ? "Unsaved building" :
        _location.Source == BuildingSource.Native ? _location.IniPath : _location.Folder;

    internal async void StartNewBuilding() => await ChooseNewBuildingAsync();

    async Task<bool> ChooseNewBuildingAsync()
    {
        if (_browsing) return false;
        var start = new StartBuildingWindow(_environment);
        await start.ShowDialog(this);
        if (IsClosed || _stoppingRenderer || start.Choice is not { } choice) return false;
        var site = await ChooseSiteAsync(choice.Terrain, null);
        return site.HasValue && !IsClosed && !_stoppingRenderer &&
            await OpenLocationAsync(choice.Location, choice.Terrain, site);
    }

    /// <summary>Browse in the viewport, then use the normal unsaved-changes guard before switching.</summary>
    internal async void OpenBuilding(BuildingSource source = BuildingSource.Editor) =>
        await ChooseBuildingAsync(source);

    async Task<bool> ChooseBuildingAsync(BuildingSource source)
    {
        if (_browsing) return false;
        try
        {
            var chosen = await BrowseInViewportAsync(source);
            return !IsClosed && !_stoppingRenderer && chosen is { } location && await OpenLocationAsync(location);
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Open building failed", ex);
            return false;
        }
    }

    async Task<BuildingLocation?> BrowseInViewportAsync(BuildingSource source)
    {
        var browser = new OpenBuildingBrowser(new BuildingSources(_environment), source);
        var result = new TaskCompletionSource<BuildingLocation?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Cancel(object? sender, EventArgs e) => result.TrySetResult(null);
        browser.Finished += location => result.TrySetResult(location);
        Closed += Cancel;
        _browsing = true;
        try
        {
            // Leave the native renderer attached so cancelling restores the same camera and edits.
            _toolbar.IsEnabled = _sidePanel.IsEnabled = Host.IsVisible = false;
            _body.Children.Add(browser);
            browser.FocusSearch();
            return await result.Task;
        }
        finally
        {
            Closed -= Cancel;
            _body.Children.Remove(browser);
            _browsing = false;
            _toolbar.IsEnabled = _sidePanel.IsEnabled = Host.IsVisible = true;
            if (!IsClosed && !_stoppingRenderer) Host.Viewport.Focus();
        }
    }

    /// <summary>Swaps the window to <paramref name="location"/>, asking first when the current
    /// session is dirty; returns false (leaving the current building) when the discard is refused.</summary>
    public Task<bool> OpenLocationAsync(BuildingLocation location) => OpenLocationAsync(location, null);

    async Task<bool> OpenLocationAsync(BuildingLocation location, NativeViewerTerrainPreset? island,
        BuildingSite? site = null)
    {
        if (_session?.IsDirty == true || IsModelDirty || HasLampDraft)
        {
            bool discard = ConfirmDiscard != null
                ? await ConfirmDiscard()
                : await ShowDiscardDialogAsync();
            if (!discard) return false;
        }
        if (_location.IsNew && _location != location) ReleaseDraft(_location);
        _location = location;
        Host.Viewport.Site = site;
        if (island is { } terrain)
        {
            Host.Viewport.ResetAllTerrainEdits();
            SelectTerrain(terrain);
            _undergroundToggle.IsChecked = false;
            _gridToggle.IsChecked = true;
            Host.Viewport.Camera.Pitch = .85f;
            SetMode(WorkspaceMode.Building);
        }
        Title = BaseTitle;
        _statusFolder.Text = LocationPath();
        BeginLoad();
        return true;
    }

    /// <summary>Loads (or reloads) the building and shows the result; failures stay in the status bar.</summary>
    public void BeginLoad()
    {
        int generation = ++_loadGeneration;
        CancelLegacyRoutingPlacement();
        _modeButtons[WorkspaceMode.Routing].IsEnabled = false;
        if (_modeButtons.TryGetValue(WorkspaceMode.WorldLight, out var lightButton))
        {
            lightButton.IsEnabled = false;
            _lights?.ClearBuilding();
        }
        _routingFileError.IsVisible = false;
        SetBuildingGraph(null);
        Host.Viewport.Scene = null;
        ResetUndergroundScene();
        _statusPicked.Text = "";
        Host.Overlay.Hud = "Loading…";
        LoadSceneAsync(generation);
    }

    async void LoadSceneAsync(int generation)
    {
        GraphLoad? graph = null;
        try
        {
            var location = _location;
            if (ConvertOnOpenObj(location) is { } converting)
                _statusFolder.Text = "Converting " + Path.GetFileName(converting) + "…";
            graph = await Task.Run(() => ReadBuildingGraph(location));
            if (generation != _loadGeneration) return;
            var (building, scene) = await Task.Run(() => LoadCore(location, allowMissingModel: graph.Graph != null || graph.HasLegacyFile));
            if (generation != _loadGeneration) return;
            ShowLoadedModel(building, scene);
            _statusFolder.Text = LocationPath();
            if (_session != null) _session.Changed -= OnSessionChanged;
            _session = new EditorSession(building, BuildingSchema.Load(), _gameRoot);
            _session.Analyses.Add(document => ConnectionModel.Problems(ConnectionModel.Parse(document.Text.Texts)));
            _session.Analyses.Add(document => RoadsAnalysis.Problems(document, _session.Mode));
            _session.Mode = _editorMode;
            _session.RecomputeProblems();
            if (_toolState != null) _toolState.Changed -= OnToolChanged;
            _toolState = new ToolState(_session, Host.Viewport, Host.Overlay);
            _toolState.SnapStep = SnapStepSetting; // a reload or another building keeps the chosen snapping
            _toolState.MeshMode = _workspaceMode == WorkspaceMode.Mesh;
            _toolState.ShowEffects = _effectsToggle.IsChecked == true; // ... and the effects view
            SetUndergroundView(_undergroundToggle.IsChecked == true); // ... and the underground view
            _toolState.Changed += OnToolChanged;
            Host.Viewport.InputHandler = _toolState;
            _session.Changed += OnSessionChanged;
            OnSessionChanged();
            SetBuildingGraph(graph);
            _modeButtons[WorkspaceMode.Routing].IsEnabled = true;
            if (_modeButtons.TryGetValue(WorkspaceMode.WorldLight, out var lightButton))
                lightButton.IsEnabled = true;
            if (graph.HasLegacyFile || graph.Graph != null && _editorMode == EditorMode.WorldOverhaul)
            {
                SetMode(WorkspaceMode.Routing);
                Host.Viewport.FitRoutingGraph();
            }
            if (graph?.Error != null) _statusFolder.Text = $"{LocationPath()} — {graph.Error}";
            Host.Overlay.Hud = "";
            _loaded.TrySetResult();
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;
            EditorLog.WriteException("Opening the building failed", ex);
            Host.Viewport.Scene = null;
            _statusFolder.Text = $"{LocationPath()} — load failed: {ex.Message}";
            if (graph?.Error != null)
            {
                SetBuildingGraph(graph);
                _statusFolder.Text += " — " + graph.Error;
            }
            Host.Overlay.Hud = "Load failed";
            _loaded.TrySetResult();
        }
    }

    (LoadedBuilding, BuildingScene) LoadCore(BuildingLocation location, bool allowMissingModel = false)
    {
        var building = BuildingStore.Load(location, DecodeImage, DecodeBytes, allowMissingModel: allowMissingModel);
        return (building, BuildingScene.Load(building));
    }

    /// <summary>The model file (OBJ, glTF or GLB) a writable folder converts on open, or null when
    /// it loads normally.</summary>
    static string? ConvertOnOpenObj(BuildingLocation location) =>
        !location.IsNew && location.Source != BuildingSource.Native && location.Writable && !File.Exists(location.RenderConfigPath ?? Path.Combine(location.Folder, "renderconfig.ini"))
            ? ModelConverter.SingleConvertibleModel(location.Folder)
            : null;

    /// <summary>Switches the wireframe through its toggle (the <c>--screenshot --wireframe</c>
    /// path and tests).</summary>
    public void ShowWireframe(bool on) => _wireToggle.IsChecked = on;

    /// <summary>The compact look shared by the toggles floating over the 3D view.</summary>
    static void SmallToggle(ToggleButton toggle)
    {
        toggle.FontSize = 11;
        toggle.Padding = new Thickness(6, 1);
        toggle.MinHeight = 0;
        toggle.Height = 22;
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.HorizontalContentAlignment = HorizontalAlignment.Center;
        toggle.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>The view controls floating over the top-left corner of the 3D view (the user's
    /// feedback of 2026-09-23: a short vertical Cut slider on a translucent black card): the Cut
    /// caption, the vertical <see cref="_cutSlider"/> with its readout under it, then the small
    /// Grid / Labels toggles, all on one <see cref="OverlayTheme"/> card named ViewStrip. The
    /// Wireframe toggle sits in <see cref="BuildViewTopRow"/>.</summary>
    Control BuildViewStrip()
    {
        SmallToggle(_gridToggle);
        SmallToggle(_labelsToggle);
        SmallToggle(_effectsToggle);
        ToolTip.SetTip(_gridToggle, "Grid (G; F1 cycles grid, grid + snap, off)");
        ToolTip.SetTip(_labelsToggle, "Node labels (L)");
        ToolTip.SetTip(_effectsToggle, "Effects (particle preview and lights)");
        var toggles = EditorControls.Vertical(_gridToggle, _labelsToggle, _effectsToggle);
        toggles.Spacing = 3;
        toggles.Margin = new Thickness(0, 6, 0, 0);

        _cutSlider.Orientation = Orientation.Vertical;
        _cutSlider.VerticalAlignment = VerticalAlignment.Stretch;
        _cutSlider.HorizontalAlignment = HorizontalAlignment.Center;
        _cutSlider.MinHeight = 60;
        ToolTip.SetTip(_cutSlider, "Cut height: hides everything above it (top shows everything)");

        var caption = new TextBlock
        {
            Text = "Cut",
            Foreground = Brushes.White,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
            RowSpacing = 4,
        };
        var rows = new Control[] { caption, _cutSlider, _cutValue, toggles };
        for (int i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            body.Children.Add(rows[i]);
        }

        var card = new Border
        {
            Name = "ViewStrip",
            Padding = new Thickness(6),
            Margin = new Thickness(10, 8, 0, 0),
            MinWidth = 52,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = body,
        };
        OverlayTheme.Apply(card);
        _viewStrip = card;   // the transform panel keeps 12 px to the right of it (UI-R20)
        return card;
    }

    void ConfigureCutSlider()
    {
        _cutSlider.Minimum = 0;
        _cutSlider.Maximum = Math.Max(1, Math.Ceiling(_maxY) + 1);
        _cutSlider.Value = _cutSlider.Maximum;
    }

    void ApplyCut(double value)
    {
        bool noCut = value >= _cutSlider.Maximum;
        Host.Viewport.CutHeight = noCut ? float.PositiveInfinity : (float)value;
        _cutValue.Text = noCut ? "∞" : value.ToString("0.0");
    }

    /// <summary>The height of the Menu button and the mode toggles in the dock.</summary>
    const double ModeButtonSize = 50;

    /// <summary>The width of the Menu button and the mode toggles in the dock: one uniform box for
    /// all ten buttons, wide enough that every PNG (aspect ratios 1.129 to 1.297) stretches by at
    /// most 8 % to fill it (the user's request of 2026-09-23 — "please make all buttons have the
    /// same amount of padding"). Shrunk from 68 x 56 for UI-R14 ("Add a Storage button"), so the
    /// ten buttons plus their nine 4 px gaps and the card's 12 px of padding still fit the 1100 px
    /// minimum window.</summary>
    const double ModeButtonWidth = 60;

    /// <summary>The dock floating over the bottom centre of the 3D view (the user's request of
    /// 2026-09-23 — "put the row of top buttons in the center of the viewer on the bottom"): the
    /// Menu button, then the mode toggles, on one <see cref="OverlayTheme"/> card named
    /// ModeDock, horizontally centred on the viewport host and 12 px above its bottom edge. The card
    /// paints a background, so a click on it never reaches the viewport; everywhere else the view
    /// stays hit-testable. <see cref="BuildingViewportHost.AddControls"/> keeps it above the
    /// renderer and the label overlay, like the other two floating cards.
    /// <para>
    /// The order left to right is Menu, <b>Building, Mesh</b>, Connections, Assembly, Construction,
    /// Storage, Effects, Edit ini, Routing (the user's request of 2026-09-24 — "Swap building and mesh
    /// buttons from place"): Building comes first because it is the mode the editor opens in. The dock
    /// lays the toggles out in the insertion order of <see cref="_modeButtons"/>, so that order — and
    /// nothing else about the buttons — is what changed.
    /// </para></summary>
    Control BuildModeDock()
    {
        var menuButton = ImageButtons.Button("MenuButton", "topbar/menu.png", "Menu", ModeButtonSize, () => ShowMenu(), ModeButtonWidth);

        var modeBar = new StackPanel
        {
            Name = "ModeBar",
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _modeButtons[WorkspaceMode.Building] = ImageButtons.Toggle("ModeBuilding", "topbar/building.png", "Building mode", ModeButtonSize, () => SetMode(WorkspaceMode.Building), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Mesh] = ImageButtons.Toggle("ModeMesh", "topbar/mesh.png", "Mesh mode", ModeButtonSize, () => SetMode(WorkspaceMode.Mesh), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Connections] = ImageButtons.Toggle("ModeConnections", "topbar/connections.png", "Connections mode", ModeButtonSize, () => SetMode(WorkspaceMode.Connections), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Assembly] = ImageButtons.Toggle("ModeAssembly", "topbar/assembly.png", "Assembly mode", ModeButtonSize, () => SetMode(WorkspaceMode.Assembly), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Construction] = ImageButtons.Toggle("ModeConstruction", "topbar/construction.png", "Construction mode", ModeButtonSize, () => SetMode(WorkspaceMode.Construction), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Storage] = ImageButtons.Toggle("ModeStorage", "topbar/storage.png", "Storage mode", ModeButtonSize, () => SetMode(WorkspaceMode.Storage), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Effects] = ImageButtons.Toggle("ModeEffects", "topbar/effects.png", "Effects mode", ModeButtonSize, () => SetMode(WorkspaceMode.Effects), ModeButtonWidth);
        if (_lightCatalogue.Installed)
            _modeButtons[WorkspaceMode.WorldLight] = WorldLightPanel.ModeButton(_lightIcons, () => SetMode(WorkspaceMode.WorldLight));
        _modeButtons[WorkspaceMode.EditIni] = ImageButtons.Toggle("ModeEditIni", "topbar/editini.png", "Edit ini mode", ModeButtonSize, () => SetMode(WorkspaceMode.EditIni), ModeButtonWidth);
        _modeButtons[WorkspaceMode.Routing] = ImageButtons.Toggle("ModeRouting", "topbar/routing.png", "Routing mode", ModeButtonSize, OpenRoutingFromToolbar, ModeButtonWidth);
        foreach (var button in _modeButtons.Values) modeBar.Children.Add(button);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(menuButton);
        row.Children.Add(modeBar);

        var card = new Border
        {
            Name = "ModeDock",
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = _lightCatalogue.Installed
                ? new Viewbox { Child = row, StretchDirection = StretchDirection.DownOnly }
                : row,
        };
        OverlayTheme.Apply(card);
        return card;
    }

    /// <summary>The gap between the edit dock and the top edge of the 3D view, and the gap it keeps
    /// below the <c>ViewTopRow</c> card when the view is too narrow for both (see
    /// <see cref="PlaceEditDock"/>).</summary>
    const double EditDockTopMargin = 12;
    const double EditDockCardGap = 8;

    /// <summary>The dock floating over the top centre of the 3D view (the user's request of
    /// 2026-09-24 — "Generate buttons for move, scale and rotate. Make them appear at the center top
    /// of the viewer when edit nodes or edit model is clicked"): the Move, Scale and Rotate image
    /// buttons in the same uniform boxes the mode dock uses, on one <see cref="OverlayTheme"/> card
    /// named EditDock. They are exclusive toggles since UI-R19 — one transform gizmo at a time, Move
    /// checked whenever Edit model or Edit nodes is switched on — and the card is hidden until one of
    /// those two is pressed (<see cref="RefreshEditDock"/>).</summary>
    Control BuildEditDock()
    {
        _toolMove = ImageButtons.Toggle("ToolMove", "topbar/move.png", "Move", ModeButtonSize,
            () => SetTransformTool(TransformTool.Move), ModeButtonWidth);
        _toolScale = ImageButtons.Toggle("ToolScale", "topbar/scale.png", "Scale", ModeButtonSize,
            () => SetTransformTool(TransformTool.Scale), ModeButtonWidth);
        _toolRotate = ImageButtons.Toggle("ToolRotate", "topbar/rotate.png", "Rotate", ModeButtonSize,
            () => SetTransformTool(TransformTool.Rotate), ModeButtonWidth);
        _toolMove.IsChecked = true;   // Move is the default (the user's request of 2026-09-24)

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(_toolMove);
        row.Children.Add(_toolScale);
        row.Children.Add(_toolRotate);

        _editDock = new Border
        {
            Name = "EditDock",
            Padding = new Thickness(6),
            Margin = new Thickness(0, EditDockTopMargin, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
            Child = row,
        };
        OverlayTheme.Apply(_editDock);

        // The two cards' arranged bounds are what decides the dock's top margin, so the rule runs
        // whenever either of them moves (a Bounds change is raised inside the arrange pass, so the
        // new margin is taken in the same layout pass) and when the view itself resizes.
        _editDock.PropertyChanged += OnOverlayCardBoundsChanged;
        _viewTopRow.PropertyChanged += OnOverlayCardBoundsChanged;
        Host.SizeChanged += (_, _) => PlaceEditDock();
        return _editDock;
    }

    void OnOverlayCardBoundsChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.BoundsProperty) PlaceEditDock();
    }

    /// <summary>Keeps the centred edit dock clear of the top-right <c>ViewTopRow</c> card: at the
    /// 1100 px minimum window width the view is about 680 px wide, too narrow for the 200 px dock and
    /// the 345 px card side by side, so the dock drops to just below that card. The overlap is always
    /// tested against the dock's default position, never its current one, so the two margins cannot
    /// oscillate.</summary>
    void PlaceEditDock()
    {
        if (_editDock == null) return;
        var card = _viewTopRow.Bounds;
        var wanted = new Rect(_editDock.Bounds.X, EditDockTopMargin, _editDock.Bounds.Width, _editDock.Bounds.Height);
        double top = wanted.Intersects(card) ? card.Bottom + EditDockCardGap : EditDockTopMargin;
        if (Math.Abs(_editDock.Margin.Top - top) > 0.5) _editDock.Margin = new Thickness(0, top, 0, 0);
    }

    /// <summary>Shows the edit dock exactly while one of the two Mesh-mode edit toggles is pressed —
    /// Edit nodes, Edit model or both — and hides it otherwise.</summary>
    void RefreshEditDock()
    {
        if (_editDock == null) return; // called before the dock is built
        _editDock.IsVisible = NodeEditing || ModelEditing;
    }

    /// <summary>Switches the workspace: disarms the tool, checks the mode's toggle and unchecks the
    /// others and selects the side-panel tab for the mode. Idempotent — clicking the already-checked
    /// toggle keeps it checked.</summary>
    public void SetMode(WorkspaceMode mode)
    {
        if (mode == WorkspaceMode.WorldLight && (_lights == null || _editorMode != EditorMode.WorldOverhaul))
            return;
        if (_workspaceMode == WorkspaceMode.EditIni && mode == WorkspaceMode.WorldLight && _textTimer != null)
            FlushTextDebounce();
        if (_workspaceMode == WorkspaceMode.WorldLight && mode != _workspaceMode && !_lights!.FinishEdits())
        {
            foreach (var (key, toggle) in _modeButtons) toggle.IsChecked = key == _workspaceMode;
            return;
        }
        if (_workspaceMode == WorkspaceMode.Routing && mode != WorkspaceMode.Routing)
            CancelLegacyRoutingPlacement();
        _workspaceMode = mode;
        foreach (var (m, button) in _modeButtons) button.IsChecked = m == mode;

        _toolState?.CancelTool();
        Host.Viewport.PickModelOnly = mode == WorkspaceMode.WorldLight;
        if (Host.Viewport.PickModelOnly) _digToggle.IsChecked = false;
        _digToggle.IsEnabled = !Host.Viewport.PickModelOnly && _undergroundToggle.IsChecked != true;
        if (_toolState != null) _toolState.MeshMode = mode == WorkspaceMode.Mesh;
        if (mode != WorkspaceMode.Mesh) LeaveMeshMode();

        ShowModePanel(mode);
        UpdateBuildingGraphView();
        switch (mode)
        {
            case WorkspaceMode.Connections: ScrollOutlineToCategory("connections"); break;
            case WorkspaceMode.Assembly: ScrollOutlineToCategory("stations"); break;
            case WorkspaceMode.Construction: ScrollOutlineToCategory("construction"); break;
            case WorkspaceMode.Storage: ScrollOutlineToCategory("storage"); break;
            case WorkspaceMode.Effects: ScrollOutlineToCategory("visualization"); break;
            case WorkspaceMode.WorldLight: _lights!.Refresh(_session, entering: true); break;
            case WorkspaceMode.Building: ScrollOutlineToTop(); break;
        }
    }

    /// <summary>Switches the session mode between WorldOverhaul and Native: sets the session (or
    /// remembers the choice until the session arrives), writes the mode into the status bar and
    /// adjusts the available routing formats.</summary>
    public void SetEditorMode(EditorMode mode)
    {
        if (mode != EditorMode.WorldOverhaul && _workspaceMode == WorkspaceMode.WorldLight)
        {
            SetMode(WorkspaceMode.Building);
            if (_workspaceMode == WorkspaceMode.WorldLight) return;
        }
        if (_modeButtons.TryGetValue(WorkspaceMode.WorldLight, out var lightButton))
            lightButton.IsVisible = mode == EditorMode.WorldOverhaul;
        _editorMode = mode;
        if (_session != null) _session.Mode = mode;

        _statusMode.Text = mode == EditorMode.WorldOverhaul ? "WorldOverhaul" : "Native";

        SetRoutingFormats(_routingFormat.SelectedItem as string);
        UpdateBuildingGraphView();
    }

    /// <summary>One step back in the session's history. Since UI-R20 an entry may carry the model that
    /// goes with the restored document — every committed transform pushes one — so the model is put back
    /// with it (<see cref="RestoreModel"/>), without re-framing the camera.</summary>
    internal void UndoEdit()
    {
        if (HasLampDraft) { _lights!.Revert(); return; }
        if (_session is not { History.CanUndo: true } session) return;
        CancelLegacyRoutingPlacement();
        RestoreModel(session.Undo());
    }

    /// <summary>One step forward, restoring the model of the entry it steps over (see
    /// <see cref="UndoEdit"/>).</summary>
    internal void RedoEdit()
    {
        if (HasLampDraft) return;
        if (_session is not { History.CanRedo: true } session) return;
        CancelLegacyRoutingPlacement();
        RestoreModel(session.Redo());
    }

    internal void SaveBuilding()
    {
        if (_session is not { } session) return;
        if (_lights?.FinishEdits() == false) return;
        var result = session.Save(_gameRoot);
        if (!result.Saved && session.IsDirty)
        {
            ShowSaveMessage(result.Message);
            return;
        }
        if (_location.IsNew)
        {
            if (!result.Saved)
            {
                ShowSaveMessage(result.Message);
                return;
            }
            // The whole draft (including its assets) now lives at its permanent path.
            _location = session.Building.Location;
            var scene = BuildingScene.Load(session.Building);
            Host.Viewport.Scene = _modelEdit is { IsDirty: true } model ? scene.WithModel(model.Current) : scene;
            ResetUndergroundScene();
            UpdateUnderground();
            _statusFolder.Text = LocationPath();
            UpdateChrome();
        }

        // The ini saved (or refused) as before; a Mesh-mode transform writes the current model
        // back over the building's NMF, backing the previous one up first.
        if (_modelEdit is { IsDirty: true } edit)
        {
            if (!session.IsWritable)
            {
                ShowSaveMessage("The transformed model cannot be saved for a read-only building.");
                return;
            }
            string modelPath = session.Building.ModelPath;
            string name = Path.GetFileNameWithoutExtension(modelPath);
            try
            {
                var bytes = NmfWriter.Write(edit.Current);
                string backupPath = modelPath + ".bak";
                if (File.Exists(modelPath)) File.Copy(modelPath, backupPath, overwrite: true);
                AtomicFile.Save(modelPath, bytes, null);
                edit.MarkSaved(edit.Current);
                // The file now holds the turn, so the transform panel's rotation fields — which read
                // the orientation relative to the file — go back to zero (UI-R20 Design 7).
                ModelOrientation.Forget(edit.Current);
                RefreshTransformPanel();
                session.ReplaceBuilding(session.Building with { Model = edit.Current });
                ShowSaveMessage(result.Saved
                    ? result.Message + "; model saved (backup " + name + ".nmf.bak)"
                    : "model saved (backup " + name + ".nmf.bak)");
                UpdateChrome();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                ShowSaveMessage(ex.Message);
            }
            return;
        }
        ShowSaveMessage(result.Message);
    }

    /// <summary>The "Import model…" action: picks a model (.obj, .gltf or .glb — through
    /// <see cref="PickModelFile"/> in tests, the storage picker otherwise), converts it into the
    /// building folder and reloads the building so the new model is shown.</summary>
    /// <remarks>The Main model row's action button binds it since UI-R15 ("Import model…" without a
    /// model, "Replace model…" with one); it is disabled for a read-only building.</remarks>
    internal async void ImportModel()
    {
        try
        {
            if (_session is not { IsWritable: true }) return;
            var session = _session;
            var location = _location;
            using var imported = PickModelFile != null
                ? await ImportPickedModelAsync(await PickModelFile())
                : await ModelImportDialog.PickAsync(this);
            if (imported == null || !ReferenceEquals(_session, session)) return;
            string modelName = Path.GetFileName(imported.ModelPath);
            if (location.Source != BuildingSource.Native && File.Exists(Path.Combine(location.Folder, modelName))
                && !await ConfirmReplaceAsync(modelName, "Replace model?")) return;
            string? materialPath = null;
            if (!imported.WasConverted)
            {
                var material = await PickStorageFileAsync("Choose the model's game MTL", "MTL material", ["*.mtl"]);
                materialPath = material?.TryGetLocalPath();
                if (materialPath == null || !ReferenceEquals(_session, session)) return;
            }
            if (location.Source == BuildingSource.Native)
            {
                if (!await ConfirmReplaceAsync($"the model for {location.DisplayName} in buildingtypes.ini", "Replace native model?")
                    || !ReferenceEquals(_session, session)) return;
                var replacement = await Task.Run(() => BuildingStore.ReplaceNativeModel(location, imported, materialPath));
                if (IsClosed || !ReferenceEquals(_session, session)) return;
                _location = replacement;
                var (updated, view) = await Task.Run(() => LoadCore(replacement));
                if (IsClosed || !ReferenceEquals(_session, session)) return;
                ShowLoadedModel(updated, view);
                session.ReplaceBuilding(updated);
                return;
            }
            await WithDraftWorkspaceAsync(session, async () =>
            {
                await Task.Run(() =>
                {
                    if (imported.WasConverted)
                        ModelConverter.InstallBuilding(imported, location.Folder, location.MediaRoot);
                    else
                    {
                        var files = BuildingStore.ImportModelFiles(location.Folder, imported.ModelPath, materialPath!, true);
                        ModelConverter.SetBuildingModel(location.Folder, files.NmfPath, files.MtlPath);
                    }
                });
                if (!ReferenceEquals(_session, session) || IsClosed) return;
                if (!location.IsNew)
                {
                    BeginLoad();
                    return;
                }
                // Keep the draft's edited directives, selection and document history.
                var (building, scene) = await Task.Run(() => LoadCore(location));
                if (!ReferenceEquals(_session, session) || IsClosed) return;
                ShowLoadedModel(building, scene);
                session.ReplaceBuilding(building);
            });
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Import model failed", ex);
            ShowSaveMessage("Import failed: " + ex.Message);
        }
    }

    Task<ModelImportFiles?> ImportPickedModelAsync(string? path) => string.IsNullOrEmpty(path)
        ? Task.FromResult<ModelImportFiles?>(null) : ModelImportDialog.ShowAsync(this, path);

    /// <summary>Decodes a texture the converter found (PNG/JPG/BMP through Skia) to an
    /// <see cref="RgbaImage"/>, or null so the converter falls back to blankdiffuse.dds.</summary>
    static RgbaImage? DecodeImage(string path) => ModelImportImageDecoder.DecodeImage(path);
    static RgbaImage? DecodeBytes(byte[] bytes) => ModelImportImageDecoder.DecodeBytes(bytes);

    /// <summary>Shows a transient status message (a save result) for five seconds.</summary>
    void ShowSaveMessage(string message)
    {
        _saveTimer?.Stop();
        _statusSave.Text = message;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _saveTimer.Tick += (_, _) => { _saveTimer = null; UpdateChrome(); };
        _saveTimer.Start();
    }

    /// <summary>Re-reads the session into the four editing tabs and the window chrome.</summary>
    void OnSessionChanged()
    {
        RefreshOutline();
        RefreshInspector();
        RefreshProblems();
        RefreshText();
        RefreshRoadsTab();
        // Saved fixtures also belong in the normal building view. Refresh on
        // load, raw INI edits, undo and redo, even with the lamp panel closed.
        _lights?.Refresh(_session);
        if (_workspaceMode == WorkspaceMode.Routing && _buildingGraph != null && _legacyRoutingPanel.IsVisible)
            RefreshLegacyRoutingPanel();
        UpdateChrome();
        UpdateUnderground();
    }

    void UpdateChrome()
    {
        var session = _session;
        if (session == null) return;
        bool dirty = session.IsDirty || IsModelDirty || HasLampDraft;
        Title = dirty ? BaseTitle + " *" : BaseTitle;
        _undoButton.IsEnabled = session.History.CanUndo || HasLampDraft;
        _redoButton.IsEnabled = session.History.CanRedo && !HasLampDraft;
        _saveButton.IsEnabled = dirty && session.IsWritable
            && !session.Problems.Any(p => p.Level == ProblemLevel.Error);
        if (_saveTimer == null)
            _statusSave.Text = session.IsWritable ? "" : session.Building.MissingMainModel
                ? "read-only (missing model)" : "read-only";
        RefreshMeshCard();
    }

    /// <summary>The undo/redo gestures, read while the key event still travels down to the focused
    /// control: Ctrl+Z undoes, Ctrl+Y and Ctrl+Shift+Z redo, wherever the focus sits. Text boxes are
    /// the exception — the ini editor, the Inspector fields, the Mesh card fields and the Outline
    /// search box all keep the keys for their own text undo stack (UI-R9b-I).</summary>
    void OnUndoRedoKeyDown(object? sender, KeyEventArgs e)
    {
        if (_browsing) return;
        if (e.Handled || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (e.Source is TextBox) return;
        switch (e.Key)
        {
            case Key.Z when e.KeyModifiers.HasFlag(KeyModifiers.Shift): RedoEdit(); e.Handled = true; break;
            case Key.Z: UndoEdit(); e.Handled = true; break;
            case Key.Y: RedoEdit(); e.Handled = true; break;
        }
    }

    /// <summary>Ctrl+S and the window-wide F1 / F3, then the viewport's own keys when it has focus
    /// (F1 and F3 never type a character, so they also work while a text box has focus). Undo and
    /// redo are handled earlier, in <see cref="OnUndoRedoKeyDown"/>.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_browsing) { base.OnKeyDown(e); return; }
        if (_workspaceMode == WorkspaceMode.Routing && _legacyRoutingPanel.IsVisible)
        {
            if (e.Key == Key.Escape && IsPlacingLegacyComponent)
            {
                CancelLegacyRoutingPlacement();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && Host.Viewport.IsKeyboardFocusWithin)
            {
                DeleteSelectedLegacyComponent();
                e.Handled = true;
                return;
            }
        }
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            ShowStartActions();
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.S)
        {
            SaveBuilding();
            e.Handled = true;
        }
        if (e.Key == Key.F1)
        {
            CycleGridAndSnap();
            e.Handled = true;
        }
        else if (e.Key == Key.F3)
        {
            if (_undergroundToggle.IsEnabled)
                _undergroundToggle.IsChecked = _undergroundToggle.IsChecked != true;
            e.Handled = true;
        }
        base.OnKeyDown(e);
        if (!Host.Viewport.IsKeyboardFocusWithin) return;
        switch (e.Key)
        {
            case Key.F: Host.Viewport.Fit(); e.Handled = true; break;
            case Key.G: _gridToggle.IsChecked = _gridToggle.IsChecked != true; e.Handled = true; break;
            case Key.L: _labelsToggle.IsChecked = _labelsToggle.IsChecked != true; e.Handled = true; break;
            case Key.X: _wireToggle.IsChecked = _wireToggle.IsChecked != true; e.Handled = true; break;
        }
    }

    /// <summary>F1: a three-state cycle over the grid and snapping — no grid (snapping left alone)
    /// → grid → grid + snapping → no grid (snapping off). Snapping alone stays on the Snap checkbox.</summary>
    void CycleGridAndSnap()
    {
        bool grid = _gridToggle.IsChecked == true;
        if (!grid) _gridToggle.IsChecked = true;
        else if (_snapEnabled.IsChecked != true) _snapEnabled.IsChecked = true;
        else { _gridToggle.IsChecked = false; _snapEnabled.IsChecked = false; }
    }

    /// <summary>Closing a dirty session asks first; <see cref="ConfirmDiscard"/> answers for tests.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_closingConfirmed && (_session?.IsDirty == true || IsModelDirty || HasLampDraft))
        {
            e.Cancel = true;
            _ = ConfirmDiscardAsync();
            return;
        }
        base.OnClosing(e);
        if (e.Cancel || !Host.HasGameRenderer) return;
        e.Cancel = true;
        if (!_stoppingRenderer) _ = CloseAfterRendererAsync();
    }

    bool _stoppingRenderer;
    async Task CloseAfterRendererAsync()
    {
        _stoppingRenderer = true;
        IsEnabled = false;
        await Task.Yield(); // Allow the current cancellable Closing event to return first.
        await Host.StopGameRendererAsync();
        if (!IsClosed) Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        _lightIcons.Dispose();
        CancelLegacyRoutingPlacement();
        ++_loadGeneration;
        ++_undergroundGeneration;
        Host.NativeStatusChanged -= SetGameStatus;
        _ = Host.StopGameRendererAsync();
        ReleaseDraft(_location);
        base.OnClosed(e);
    }

    /// <summary>Closes the window when its session is clean; when the session is dirty it asks the
    /// discard dialog (or <see cref="ConfirmDiscard"/>) first and only then closes. Returns false
    /// when the user keeps editing (the editor stays open). Used by the launcher's closing guard.</summary>
    public async Task<bool> TryCloseAsync()
    {
        if (_session?.IsDirty != true && !IsModelDirty && !HasLampDraft)
        {
            await Host.StopGameRendererAsync();
            Close();
            return true;
        }
        bool discard = ConfirmDiscard != null
            ? await ConfirmDiscard()
            : await ShowDiscardDialogAsync();
        if (!discard) return false;
        _closingConfirmed = true;
        await Host.StopGameRendererAsync();
        Close();
        return true;
    }

    async Task ConfirmDiscardAsync()
    {
        bool discard = ConfirmDiscard != null
            ? await ConfirmDiscard()
            : await ShowDiscardDialogAsync();
        if (!discard) return;
        _closingConfirmed = true;
        Close();
    }

    /// <summary>The unsaved-changes dialog: Save (accent) writes the building and continues only when
    /// the save actually went through, Discard (danger) throws the edits away and Cancel keeps
    /// editing (UI-R13a-J). <see cref="ConfirmDiscard"/> answers for the smoke test instead.</summary>
    async Task<bool> ShowDiscardDialogAsync()
    {
        string name = _location.Name;
        var dialog = new Window
        {
            Title = "Unsaved changes",
            Width = 420,
            Height = 180,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(dialog);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Discard unsaved changes to {name}?",
            Foreground = EditorTheme.Text,
            TextWrapping = TextWrapping.Wrap,
        });
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var save = EditorControls.PrimaryButton("Save", () =>
        {
            SaveBuilding();
            dialog.Close(_session?.IsDirty != true && !IsModelDirty && !HasLampDraft);
        });
        save.Name = "DiscardSave";
        save.IsEnabled = _saveButton.IsEnabled;
        var discardButton = EditorControls.DangerButton("Discard", () => dialog.Close(true));
        discardButton.Name = "DiscardDiscard";
        var keep = EditorControls.Button("Cancel", () => dialog.Close(false));
        keep.Name = "DiscardCancel";
        row.Children.Add(save);
        row.Children.Add(discardButton);
        row.Children.Add(keep);
        panel.Children.Add(row);
        EditorControls.Restyle(panel);
        dialog.Content = panel;
        return await dialog.ShowDialog<bool>(this);
    }

    void OnPicked(PickResult? pick)
    {
        if (_workspaceMode == WorkspaceMode.Mesh)
            SelectPickedMesh(pick);
        if (pick is not { } picked)
        {
            _statusPicked.Text = "";
            return;
        }
        var point = picked.Point;
        _statusPicked.Text = string.Create(CultureInfo.InvariantCulture,
            $"{picked.Mesh.Mesh.Name}: triangle {picked.Triangle} at ({point.X:0.00}, {point.Y:0.00}, {point.Z:0.00})");
    }

    sealed class StatusCell : TextBlock
    {
        public StatusCell()
        {
            TextTrimming = TextTrimming.CharacterEllipsis;
            VerticalAlignment = VerticalAlignment.Center;
            Margin = new Thickness(4, 0);
            FontSize = 12;
            Foreground = EditorTheme.Text;
        }
    }
}
