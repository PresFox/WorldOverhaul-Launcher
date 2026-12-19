using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Sources;
using RoutingColors = WorldOverhaul.BuildingEditor.Viewport.RoutingColors;
using RoutingLayers = WorldOverhaul.BuildingEditor.Viewport.RoutingLayers;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    sealed record GraphLoad(string? Path, BuildingGraphSnapshot? Graph, string? Error, bool HasLegacyFile, bool FromIni = false);
    sealed record BayChoice(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    GraphLoad? _buildingGraph;
    const string LegacyRouting = "Legacy routing";
    const string EnhancedRouting = "Enhanced graph";
    const string IniPreview = "Infrastructure preview";
    const string RoadTools = "WorldOverhaul road tools";
    ComboBox _routingFormat = null!;
    Control _legacyRoutingPanel = null!;
    TextBlock _graphSummary = null!;
    TextBlock _routingFileError = null!;
    StackPanel _graphTools = null!;
    StackPanel _graphLayers = null!;
    Control _unassignedLaneKey = null!;
    Control _laneKey = null!;
    TextBlock _inspectionHelp = null!;
    TextBlock _redLaneKey = null!, _greenLaneKey = null!;
    BuildingGraphSnapshot? _laneLegendGraph;
    const string BayFlowDescription = "On shared lanes, red leads from entrances to bays and green leads from bays to exits. Both colours appear where incoming and outgoing traffic use the same road.";
    CheckBox _showGraph = null!;
    CheckBox _showLanes = null!, _showRoutes = null!, _showBays = null!, _showDoors = null!;
    ComboBox _graphBay = null!;
    readonly HashSet<string> _selectedBayIds = new(StringComparer.Ordinal);
    bool _updatingBayPicker;
    Button _clearBaySelection = null!;
    RadioButton _arrival = null!;
    RadioButton _departure = null!;
    StackPanel _bayDirection = null!;
    bool _loadingGraph;
    Control _legacyRoadsPanel = null!;

    GraphLoad ReadBuildingGraph(BuildingLocation location)
    {
        string? path = null;
        bool hasLegacyFile;
        try { hasLegacyFile = BuildingGraphSidecar.FindLegacy(location.IniPath) != null; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The legacy panel reports discovery errors independently of the enhanced reader.
            hasLegacyFile = true;
        }
        try
        {
            path = BuildingGraphSidecar.FindEnhanced(location.IniPath);
            return new(path, path == null ? null : BuildingGraphReader.Load(path, _gameRoot), null, hasLegacyFile, path == null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            EditorLog.WriteException("Reading the vehicle graph", ex);
            string file = path == null ? "Vehicle graph" : Path.GetFileName(path);
            return new(path, null, $"{file} — {ex.Message}", hasLegacyFile);
        }
    }

    void PreviewDefinition()
    {
        if (_session == null) return;
        var location = _session.Building.Location;
        bool legacy = _session.LegacyGraphFileName != null;
        try
        {
            // Ask Infrastructure about the current draft. Do not write a game cache or replace a sidecar.
            var graph = BuildingGraphReader.FromDefinition(_gameRoot, _session.Document.Text.Encode(), location.Name);
            SetBuildingGraph(new(null, graph, null, legacy, true), IniPreview);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SetBuildingGraph(new(null, null, ex.Message, legacy, true), IniPreview);
        }
    }

    Control BuildRoutingPanel()
    {
        _routingFileError = EditorControls.Label("");
        _routingFileError.Foreground = EditorTheme.DangerText;
        _routingFileError.IsVisible = false;
        _graphSummary = EditorControls.Label("");
        _graphSummary.Name = "VehicleGraphStatus";
        _showGraph = new CheckBox { Content = "Show graph", Name = "ShowVehicleGraph", IsChecked = true };
        _showGraph.IsCheckedChanged += (_, _) => UpdateBuildingGraphView();
        var fit = EditorControls.Button("Fit graph", () => Host.Viewport.FitRoutingGraph());
        fit.Name = "FitVehicleGraph";
        _graphBay = new ComboBox
        {
            Name = "RoutingVehicleBay",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 280,
        };
        AutomationProperties.SetName(_graphBay, "Vehicle bays to inspect");
        _arrival = new RadioButton { Name = "RoutingBayArriving", Content = "Arriving", IsChecked = true };
        _departure = new RadioButton { Name = "RoutingBayLeaving", Content = "Leaving" };
        _bayDirection = EditorControls.Horizontal(_arrival, _departure);
        _bayDirection.Spacing = 16;
        _graphBay.SelectionChanged += (_, _) =>
        {
            if (_loadingGraph || _updatingBayPicker || _graphBay.SelectedItem is not BayChoice choice) return;
            _selectedBayIds.Clear();
            if (choice.Id != null) _selectedBayIds.Add(choice.Id);
            _graphBay.PlaceholderText = null;
            UpdateBayFocus();
        };
        _departure.IsCheckedChanged += (_, _) => UpdateBayFocus();
        Host.Viewport.RoutingBaySelectionChanged += () =>
        {
            if (_loadingGraph || !Host.Viewport.ViewingRoutingGraph) return;
            _selectedBayIds.Clear();
            _selectedBayIds.UnionWith(Host.Viewport.SelectedRoutingBays);
            UpdateBayPicker();
            UpdateBayFocus();
        };
        _clearBaySelection = EditorControls.Button("Clear selection", () => _graphBay.SelectedIndex = 0);
        _clearBaySelection.Name = "RoutingClearBaySelection";
        AutomationProperties.SetAutomationId(_clearBaySelection, _clearBaySelection.Name);
        var bayActions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bayActions.Children.Add(_bayDirection);
        Grid.SetColumn(_clearBaySelection, 1);
        bayActions.Children.Add(_clearBaySelection);
        _inspectionHelp = EditorControls.Caption("");
        _graphTools = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                EditorControls.Horizontal(_showGraph, fit),
                BuildRoutingLegend(),
                new TextBlock { Text = "Inspect vehicle bays", FontSize = 13, FontWeight = FontWeight.SemiBold,
                    Foreground = EditorTheme.TextStrong, Margin = new Thickness(0, 6, 0, 0) },
                _inspectionHelp,
                _graphBay, bayActions,
            }
        };
        _legacyRoadsPanel = BuildRoadsTab();
        _legacyRoutingPanel = BuildLegacyRoutingPanel();
        Host.Viewport.LegacyRoutingRecordPicked += SelectLegacyRoutingRecord;
        _routingFormat = new ComboBox
        {
            Name = "RoutingFormat", HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(_routingFormat, "Routing format");
        _routingFormat.SelectionChanged += (_, _) =>
        {
            if (_loadingGraph) return;
            CancelLegacyRoutingPlacement();
            _toolState?.CancelTool();
            if (Equals(_routingFormat.SelectedItem, IniPreview))
            {
                PreviewDefinition();
                return;
            }
            if (Equals(_routingFormat.SelectedItem, EnhancedRouting) && _buildingGraph?.Error != null && _session != null)
            {
                SetBuildingGraph(ReadBuildingGraph(_session.Building.Location), EnhancedRouting);
                return;
            }
            UpdateBuildingGraphView();
        };
        var header = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                new TextBlock { Text = "Vehicle routing", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = EditorTheme.TextStrong },
                _routingFormat, _routingFileError, _graphSummary, _graphTools
            }
        };
        var panel = new Grid { Name = "RoadsPanel", RowDefinitions = new RowDefinitions("Auto,*") };
        panel.Children.Add(header);
        Grid.SetRow(_legacyRoadsPanel, 1);
        panel.Children.Add(_legacyRoadsPanel);
        Grid.SetRow(_legacyRoutingPanel, 1);
        panel.Children.Add(_legacyRoutingPanel);
        return panel;
    }

    void OpenRoutingFromToolbar()
    {
        SetMode(WorkspaceMode.Routing);
        if (_workspaceMode == WorkspaceMode.Routing) EnsureRoutingFile();
    }

    void EnsureRoutingFile()
    {
        if (!_modeButtons[WorkspaceMode.Routing].IsEnabled || _session == null) return;
        if (Equals(_routingFormat.SelectedItem, IniPreview)) { PreviewDefinition(); return; }
        if (Equals(_routingFormat.SelectedItem, EnhancedRouting) && _buildingGraph?.Graph?.DynamicAccess == true) return;
        try
        {
            bool hadLegacyFile = _session.LegacyGraphFileName != null;
            _session.EnsureLegacyGraphFile();
            _routingFileError.IsVisible = false;
            if (!hadLegacyFile && _session.LegacyGraphFileName != null)
            {
                _workspaceDirty = true;
                UpdateChrome();
                _routingFormat.SelectedItem = LegacyRouting;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            if (_legacyRoutingPanel.IsVisible) RefreshLegacyRoutingPanel();
            _routingFileError.Text = "Could not open the legacy routing graph. " + ex.Message;
            _routingFileError.IsVisible = !_legacyRoutingPanel.IsVisible || _session.LegacyGraphError != ex.Message;
        }
    }

    Control BuildRoutingLegend()
    {
        // Each key uses the map's shape as well as its colour. Keep a dark backing so the
        // pale road stripe and bright entrance/exit arrows are legible in the cream panel.
        static Border Swatch(Color background, Color foreground, string symbol, double width = 32)
        {
            return new Border
            {
                Width = width, Height = 20, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(background),
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Data = Geometry.Parse(symbol), Fill = new SolidColorBrush(foreground), Stretch = Stretch.Uniform,
                    Width = width - 4, Height = 15, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        CheckBox Layer(string name, string label, Control swatch, string description, Control? key = null)
        {
            var caption = EditorControls.Label(label);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var row = EditorControls.Horizontal(swatch, caption);
            if (key != null) row.Children.Add(key);
            var checkbox = new CheckBox
            {
                Name = name, Content = row, IsChecked = true,
                HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 26, Padding = new Thickness(0),
            };
            AutomationProperties.SetAutomationId(checkbox, name);
            AutomationProperties.SetName(checkbox, label);
            AutomationProperties.SetHelpText(checkbox, description);
            ToolTip.SetTip(checkbox, description);
            checkbox.IsCheckedChanged += (_, _) => UpdateBuildingGraphView();
            return checkbox;
        }

        var backing = Color.FromRgb(50, 46, 44);
        const string inArrow = "M0,6 H12 V2 L20,8 12,14 V10 H0 Z M21,1 H23 V15 H21 Z";
        const string outArrow = "M0,1 H2 V15 H0 Z M4,6 H15 V2 L23,8 15,14 V10 H4 Z";
        const string returnArrow = "M21,1 H23 V15 H21 Z M19,6 H8 V2 L0,8 8,14 V10 H19 Z";
        _redLaneKey = EditorControls.Label("In");
        _greenLaneKey = EditorControls.Label("Out");
        var laneKey = EditorControls.Horizontal(
            Swatch(backing, RoutingColors.IncomingLane, inArrow, 23), _redLaneKey,
            Swatch(backing, RoutingColors.OutgoingLane, returnArrow, 23), _greenLaneKey);
        laneKey.Margin = new Thickness(6, 0, 0, 0);
        _laneKey = laneKey;
        _showLanes = Layer("RoutingShowLanes", "Show lanes",
            Swatch(RoutingColors.Road, RoutingColors.CentreMark, "M0,0 H10 V1.5 H0 Z M15,0 H25 V1.5 H15 Z"),
            BayFlowDescription, laneKey);
        _showRoutes = Layer("RoutingShowRoutes", "Show routes",
            Swatch(backing, RoutingColors.Approach, "M0,12 H9 L18,3 H25 V6 H19 L10,15 H0 Z"),
            "Access paths to individual bays. Select a bay to trace its arriving or leaving routes.");
        _showBays = Layer("RoutingShowBays", "Show vehicle bays",
            Swatch(backing, RoutingColors.Vehicle, "M3,1 Q1,1 1,4 V10 Q1,13 3,13 H20 Q23,13 23,10 V4 Q23,1 20,1 Z M14,3 H17 L18,11 H14 Z M4,4 H6 V10 H4 Z"),
            "Parked vehicle symbols show each bay’s location and facing direction.");
        var ports = EditorControls.Horizontal(
            Swatch(backing, RoutingColors.Entrance, inArrow, 15),
            Swatch(backing, RoutingColors.Exit, outArrow, 15));
        ports.Spacing = 2;
        _showDoors = Layer("RoutingShowDoors", "Show entrances and exits", ports,
            "Green arrows point into the building. Violet arrows point out.");
        _unassignedLaneKey = EditorControls.Horizontal(
            Swatch(backing, RoutingColors.OtherLane, "M0,1 H25 V3 H0 Z"), EditorControls.Label("Other lane · no route to a bay"));
        _unassignedLaneKey.Name = "RoutingUnassignedLaneKey";
        _unassignedLaneKey.Margin = new Thickness(30, 0, 0, 0);
        _unassignedLaneKey.IsVisible = false;
        _graphLayers = EditorControls.Vertical(_showLanes, _unassignedLaneKey, _showRoutes, _showBays, _showDoors);
        _graphLayers.Name = "RoutingLegend";
        _graphLayers.Margin = new Thickness(12, 0, 0, 0);
        _graphLayers.Spacing = 2;
        return _graphLayers;
    }

    static BayChoice DescribeBay(GraphPlace place)
    {
        var id = place.Id;
        var split = id.LastIndexOf('.');
        if (split <= 0 || !uint.TryParse(id.AsSpan(split + 1), out var index)) return new(id, id);
        var kind = id[..split] switch { "personal" => "Parking", "service" => "Service", "garage" => "Garage", _ => "Bay" };
        return new(id, $"{kind} {(long)index + 1} · {id}");
    }

    void SetBuildingGraph(GraphLoad? loaded, string? preferred = null)
    {
        _loadingGraph = true;
        _buildingGraph = loaded;
        SetRoutingFormats(preferred ?? (loaded?.Graph != null && (loaded.Graph.DynamicAccess || !loaded.HasLegacyFile)
            ? EnhancedRouting : LegacyRouting));
        _selectedBayIds.Clear();
        _graphBay.PlaceholderText = null;
        var choices = new List<BayChoice> { new(null, "All vehicle bays") };
        if (loaded?.Graph is { } current) choices.AddRange(current.Places.Select(DescribeBay));
        _graphBay.ItemsSource = choices;
        _graphBay.SelectedIndex = 0;
        _arrival.IsChecked = true;
        _loadingGraph = false;
        static string Count(int number, string unit) => $"{number} {unit}{(number == 1 ? "" : "s")}";
        _graphSummary.Text = loaded?.Graph is { } graph
            ? $"{(loaded.FromIni ? "Current building INI" : Path.GetFileName(loaded.Path))}\n{Count(graph.Lanes.Count, "lane segment")} · {Count(graph.Doors.Count, "door")} · {Count(graph.Places.Count, "vehicle bay")}"
            : loaded?.Error ?? "";
        bool dynamicAccess = loaded?.Graph?.DynamicAccess == true;
        _laneKey.IsVisible = !dynamicAccess;
        _inspectionHelp.Text = "Select a bay or drag around several. Shift adds bays and Ctrl toggles them. " +
            (dynamicAccess ? "Entry and exit points are shown. The game connects each vehicle to the lanes at runtime."
                           : "Turn on Show routes to trace arrivals or departures.");
        string routeHelp = dynamicAccess ? "Show bay entry and exit points. Select a bay to inspect one direction."
                                        : "Access paths to individual bays. Select a bay to trace its arriving or leaving routes.";
        ToolTip.SetTip(_showRoutes, routeHelp);
        AutomationProperties.SetHelpText(_showRoutes, routeHelp);
        ToolTip.SetTip(_graphSummary, loaded?.Graph?.Notes is { Length: > 0 } notes ? notes : null);
        if (loaded?.Graph != null && _session?.Building.MissingMainModel == true)
            _graphSummary.Text += "\nBuilding model unavailable. Showing the graph on the grid.";
        UpdateBuildingGraphView();
    }

    void SetRoutingFormats(string? preferred)
    {
        bool wasLoading = _loadingGraph;
        _loadingGraph = true;
        var choices = new List<string> { LegacyRouting };
        if (_editorMode == EditorMode.WorldOverhaul)
        {
            if (_buildingGraph != null) choices.Add(_buildingGraph.FromIni ? IniPreview : EnhancedRouting);
            choices.Add(RoadTools);
        }
        _routingFormat.ItemsSource = choices;
        _routingFormat.SelectedItem = preferred != null && choices.Contains(preferred) ? preferred : LegacyRouting;
        _routingFormat.IsVisible = choices.Count > 1;
        _loadingGraph = wasLoading;
    }

    void UpdateBuildingGraphView()
    {
        if (_loadingGraph) return;
        var graph = _buildingGraph?.Graph;
        bool enhanced = _routingFormat.SelectedItem is EnhancedRouting or IniPreview;
        bool viewing = graph != null && enhanced;
        bool legacy = Equals(_routingFormat.SelectedItem, LegacyRouting);
        _graphTools.IsVisible = viewing;
        _graphSummary.IsVisible = enhanced || _buildingGraph is { Error: not null, FromIni: false };
        _legacyRoutingPanel.IsVisible = legacy && _buildingGraph != null;
        _legacyRoadsPanel.IsVisible = Equals(_routingFormat.SelectedItem, RoadTools);
        bool showGraph = _showGraph.IsChecked == true;
        _graphLayers.IsEnabled = showGraph;
        var layers = RoutingLayers.None;
        if (_showLanes.IsChecked == true) layers |= RoutingLayers.Lanes;
        if (_showRoutes.IsChecked == true) layers |= RoutingLayers.Routes;
        if (_showBays.IsChecked == true) layers |= RoutingLayers.Bays;
        if (_showDoors.IsChecked == true) layers |= RoutingLayers.Doors;
        var viewportGraph = viewing && _workspaceMode == WorkspaceMode.Routing ? graph : null;
        Host.Viewport.SetRoutingGraph(viewportGraph, showGraph, layers);
        if (legacy && _workspaceMode == WorkspaceMode.Routing && _buildingGraph != null)
            RefreshLegacyRoutingPanel();
        else Host.Viewport.SetLegacyRoutingGraph(null);
        if (viewportGraph != null && !ReferenceEquals(_laneLegendGraph, viewportGraph)) UpdateLaneLegend();
        _laneLegendGraph = viewportGraph;
        _unassignedLaneKey.IsVisible = _showLanes.IsChecked == true && Host.Viewport.HasUnassignedRoutingLanes;
        UpdateBayFocus();
    }

    void UpdateLaneLegend()
    {
        var aisles = Host.Viewport.ThroughAisles;
        string red = "In", green = "Out", description = BayFlowDescription;
        if (_buildingGraph?.Graph?.DynamicAccess == true)
            description = "Arrows show fixed or preferred travel. Dashed lanes allow both directions or follow the connected road.";
        else if (aisles.Count > 0)
        {
            var directions = aisles.Select(a => (a.FromDoor, a.ToDoor)).Distinct()
                .OrderBy(d => d.FromDoor).ThenBy(d => d.ToDoor).ToArray();
            var forward = directions.Where(d => d.FromDoor < d.ToDoor).ToArray();
            var reverse = directions.Where(d => d.FromDoor > d.ToDoor).ToArray();
            static string DoorLabel((uint FromDoor, uint ToDoor) d) => $"Door {d.FromDoor} → {d.ToDoor}";
            if (forward.Length > 0) red = forward.Length == 1 ? DoorLabel(forward[0]) : "To higher door";
            if (reverse.Length > 0) green = reverse.Length == 1 ? DoorLabel(reverse[0]) : "To lower door";
            description = "On shared through roads, arrows show the direction of travel between the paired doors. " +
                "Bay arrivals and departures can use the same road.";
            if (forward.Length > 1) description += $" Red follows {string.Join(", ", forward.Select(DoorLabel))}.";
            if (reverse.Length > 1) description += $" Green follows {string.Join(", ", reverse.Select(DoorLabel))}.";
            description += " On other shared lanes, red marks bay arrivals and green marks departures.";
        }
        _redLaneKey.Text = red;
        _greenLaneKey.Text = green;
        AutomationProperties.SetHelpText(_showLanes, description);
        ToolTip.SetTip(_showLanes, description);
    }

    void UpdateBayFocus()
    {
        if (_loadingGraph) return;
        bool routesVisible = _showRoutes.IsChecked == true;
        _graphBay.IsEnabled = _showGraph.IsChecked == true && (routesVisible || _showBays.IsChecked == true) && _graphBay.ItemCount > 1;
        _bayDirection.IsEnabled = _graphBay.IsEnabled && routesVisible && _selectedBayIds.Count > 0;
        _clearBaySelection.IsVisible = _selectedBayIds.Count > 0;
        _clearBaySelection.IsEnabled = _graphBay.IsEnabled;
        if (Host.Viewport.ViewingRoutingGraph)
            Host.Viewport.SetRoutingBaySelection(_selectedBayIds, _departure.IsChecked == true);
    }

    void UpdateBayPicker()
    {
        if (_graphBay.ItemsSource is not List<BayChoice> choices) return;
        _updatingBayPicker = true;
        try
        {
            _graphBay.PlaceholderText = _selectedBayIds.Count > 1 ? $"{_selectedBayIds.Count} bays selected" : null;
            _graphBay.SelectedItem = _selectedBayIds.Count switch
            {
                0 => choices[0],
                1 => choices.Find(choice => choice.Id != null && _selectedBayIds.Contains(choice.Id)),
                _ => null
            };
        }
        finally
        {
            _updatingBayPicker = false;
        }
    }
}
