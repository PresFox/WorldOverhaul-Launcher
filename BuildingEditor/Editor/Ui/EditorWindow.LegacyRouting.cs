using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    sealed record LegacyVariant(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    sealed record LegacyScope(int Index, string Label)
    {
        public override string ToString() => Label;
    }

    static readonly LegacyVariant[] DoorVariants =
    [
        new("CONNECTION_ROAD", "Two-way road"),
        new("CONNECTION_ROAD_INPUT", "Entrance only"),
        new("CONNECTION_ROAD_OUTPUT", "Exit only"),
        new("CONNECTION_ROAD_ALLOWPASS", "Two-way road with passing"),
        new("CONNECTION_ROAD_HEIGHT", "Height-adjusted road with passing"),
        new("CONNECTION_ROAD_BORDER", "Border road")
    ];
    static readonly LegacyVariant TramDoor = new("SOVIET_BUILDING_CONNECTION_TRAM_SPECIAL", "Road in a tram connection");
    static readonly LegacyVariant[] BayVariants =
    [
        new("service", "Service bay"), new("garage", "Garage bay"), new("personal", "Personal parking")
    ];
    static readonly LegacyVariant[] PointVariants =
    [
        new("advanced", "Parking approach"), new("stationEntry", "Station entry"),
        new("stationDetour", "Station detour"), new("parkingDetour", "Parking detour")
    ];
    static readonly string[] LegacyGroups = ["Road connections", "Vehicle bays", "Route points"];
    static readonly string[] LegacyKinds = ["door", "bay", "point"];
    static readonly string[] LegacyComponentNames = ["road connection", "vehicle bay", "route point"];

    EditorSession? _legacyPanelSession;
    LegacyGraphSnapshot? _legacyPanelGraph;
    (bool Sidecar, string? FileName, bool Conflict, string? Error, bool Preview) _legacyPanelState;
    StackPanel _legacyBody = null!;
    TextBlock _legacyFeedback = null!;
    RoutingLayers _legacyLayers = RoutingLayers.Doors | RoutingLayers.Bays | RoutingLayers.Routes;
    int _legacyGroup, _legacyIndex = -1;
    bool _legacyAdding, _legacyMultipleBays;
    Action? _placeLegacyDraft, _removeLegacySelection;
    bool _legacyPicking;
    TextBlock _legacyPlacementHint = null!;
    StackPanel _legacyPlacementStatus = null!;

    static T LegacyControl<T>(T control, string name, string label) where T : Control
    {
        control.Name = name;
        AutomationProperties.SetAutomationId(control, name);
        AutomationProperties.SetName(control, label);
        return control;
    }

    Control BuildLegacyRoutingPanel()
    {
        _legacyBody = new StackPanel { Spacing = 8 };
        _legacyFeedback = LegacyControl(EditorControls.Label(""), "LegacyFeedback", "Routing feedback");
        _legacyFeedback.Foreground = EditorTheme.DangerText;
        return new ScrollViewer
        {
            Name = "LegacyRoutingPanel", Content = _legacyBody,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    void RefreshLegacyRoutingPanel()
    {
        if (_legacyBody == null || _session is not { } session) return;
        bool newBuilding = !ReferenceEquals(_legacyPanelSession, session);
        if (newBuilding)
        {
            _legacyPanelSession = session;
            _legacyGroup = 0;
            _legacyIndex = -1;
            _legacyAdding = false;
            _legacyMultipleBays = false;
        }
        var graph = session.LegacyGraph;
        var state = (session.HasLegacySidecar, session.LegacyGraphFileName, session.LegacyGraphConflict, session.LegacyGraphError, session.IsPreviewing);
        bool changed = newBuilding || !ReferenceEquals(_legacyPanelGraph, graph) || _legacyPanelState != state;
        _legacyPanelGraph = graph;
        _legacyPanelState = state;
        if (graph == null || _legacyIndex >= LegacyRecordCount(graph)) _legacyIndex = -1;
        Host.Viewport.SetLegacyRoutingGraph(graph, true, _legacyLayers);
        if (_legacyMultipleBays && Host.Viewport.SelectedLegacyBayIndices.Count < 2)
        {
            _legacyMultipleBays = false;
            _legacyIndex = Host.Viewport.SelectedLegacyBayIndices.DefaultIfEmpty(-1).First();
            changed = true;
        }
        SyncLegacyRoutingSelection();
        if (changed) DrawLegacyRoutingPanel();
    }

    void SelectLegacyRoutingRecord(string? kind, int ordinal)
    {
        if (kind == "bays")
        {
            _legacyMultipleBays = true;
            _legacyAdding = false;
            _legacyGroup = 1;
            _legacyIndex = -1;
            DrawLegacyRoutingPanel();
            return;
        }
        int group = Array.IndexOf(LegacyKinds, kind);
        if (group < 0 && _legacyIndex < 0 && !_legacyAdding && !_legacyMultipleBays) return;
        _legacyMultipleBays = false;
        _legacyAdding = false;
        if (group >= 0) _legacyGroup = group;
        _legacyIndex = group >= 0 && _legacyPanelGraph != null && ordinal >= 0 && ordinal < LegacyRecordCount(_legacyPanelGraph)
            ? ordinal : -1;
        SyncLegacyRoutingSelection();
        DrawLegacyRoutingPanel();
    }

    void SyncLegacyRoutingSelection()
    {
        if (!_legacyMultipleBays)
            Host.Viewport.SetLegacyRoutingSelection(_legacyIndex < 0 || _legacyAdding ? null : LegacyKinds[_legacyGroup], _legacyIndex);
    }

    int LegacyRecordCount(LegacyGraphSnapshot graph) => _legacyGroup switch
    {
        0 => graph.Doors.Count, 1 => graph.Bays.Count, _ => graph.Points.Count
    };

    void DrawLegacyRoutingPanel()
    {
        if (_legacyBody == null || _legacyPanelSession is not { } session) return;
        CancelLegacyRoutingPlacement();
        _placeLegacyDraft = null;
        _removeLegacySelection = null;
        _legacyBody.Children.Clear();
        _legacyFeedback.Text = "";
        _legacyFeedback.IsVisible = false;
        if (_legacyPanelState.Error is { Length: > 0 } error)
            _legacyBody.Children.Add(EditorControls.Label(error));
        if (_legacyPanelGraph is not { } graph) return;
        bool writable = session.IsWritable && _legacyPanelState.Error == null && !_legacyPanelState.Preview;
        bool editable = writable && !_legacyPanelState.Conflict;
        var source = new StackPanel { Spacing = 4 };
        if (_legacyPanelState.Conflict)
        {
            source.Children.Add(EditorControls.Label("The legacy XML and building INI contain different routing. The viewer is showing the XML. Choose the version to keep in both files when you save."));
            source.Children.Add(EditorControls.Horizontal(
                LegacyAction("Use building INI", "LegacySyncFromIni", writable, session.UseLegacyIni),
                LegacyAction("Use legacy XML", "LegacySyncFromXml", writable, session.UseLegacyXml)));
        }
        else if (!_legacyPanelState.Sidecar)
        {
            source.Children.Add(EditorControls.Caption("Showing the road-vehicle records from the building INI."));
            source.Children.Add(LegacyAction("Create legacy XML", "LegacySyncFromIni", !_legacyPanelState.Preview, EnsureRoutingFile));
        }
        else source.Children.Add(EditorControls.Caption(session.LegacyGraphFileName is { Length: > 0 } file
            ? $"Editing {file}. Save also updates the building INI." : "Save will create the legacy XML beside the building INI."));
        if (graph.IniReaderNotes is { Length: > 0 } notes)
            source.Children.Add(EditorControls.Caption(notes));
        if (!session.IsWritable) source.Children.Add(EditorControls.Caption("This building is read-only."));

        CheckBox Layer(string label, RoutingLayers layer)
        {
            var box = new CheckBox { Content = label, FontSize = 12, IsChecked = (_legacyLayers & layer) != 0 };
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) _legacyLayers |= layer; else _legacyLayers &= ~layer;
                Host.Viewport.SetLegacyRoutingGraph(_legacyPanelGraph, true, _legacyLayers);
                SyncLegacyRoutingSelection();
            };
            return box;
        }
        var display = EditorControls.Vertical(EditorControls.Horizontal(Layer("Doors", RoutingLayers.Doors),
            Layer("Bays", RoutingLayers.Bays), Layer("Points", RoutingLayers.Routes)),
            EditorControls.Caption("Click a marker to inspect it. Drag a box to select bays, hold Shift to add, or Ctrl to toggle."),
            EditorControls.Caption("Select one bay to see its turn point and numbered waypoints. Dotted lines show which points belong to it."),
            EditorControls.Button("Fit graph", () => Host.Viewport.FitRoutingGraph()));
        // A conflict needs a source decision before the component tools can be used.
        if (_legacyPanelState.Conflict) _legacyBody.Children.Add(EditorControls.Card(source, "Choose routing source"));
        _legacyBody.Children.Add(BuildLegacyToolbox(editable));

        CheckBox Rule(string label, string id, string hint, bool current, Func<bool, LegacyGraphSnapshot> update)
        {
            var box = LegacyControl(new CheckBox { Content = label, IsChecked = current, IsEnabled = editable, FontSize = 12 }, id, label);
            AutomationProperties.SetHelpText(box, hint);
            ToolTip.SetTip(box, hint);
            box.IsCheckedChanged += (_, _) =>
            {
                bool value = box.IsChecked == true;
                if (value != current && !RunLegacyAction(() => session.EditLegacyGraph(update(value), label)))
                    box.IsChecked = current;
            };
            return box;
        }
        var rules = EditorControls.Card(EditorControls.Vertical(
            Rule("Allow simultaneous arrivals and departures", "LegacyStationNotBlock",
                "Vehicles may enter and leave at the same time. They drive forward and follow the exit detour points.", graph.StationNotBlock,
                value => graph with { StationNotBlock = value }),
            Rule("Keep vehicles facing forward at stations", "LegacyNotFlip",
                "Vehicles keep their arrival heading at service bays. Each bay uses the door with the same game index.", graph.NotFlip,
                value => graph with { NotFlip = value })), "Vehicle rules");

        string noun = LegacyKinds[_legacyGroup];
        var group = LegacyCombo("LegacyRecordType", "Component type", LegacyGroups, _legacyGroup);
        group.SelectionChanged += (_, _) =>
        {
            if (group.SelectedIndex < 0 || group.SelectedIndex == _legacyGroup) return;
            _legacyGroup = group.SelectedIndex;
            _legacyIndex = -1;
            _legacyAdding = false;
            _legacyMultipleBays = false;
            SyncLegacyRoutingSelection();
            DrawLegacyRoutingPanel();
        };
        string[] labels = _legacyGroup switch
        {
            0 => graph.Doors.Select(d => $"Connection {d.Index} · {DoorVariant(d).Label}").ToArray(),
            1 => graph.Bays.Select(b => $"{BayLabel(b.Kind)} {b.Index}").ToArray(),
            _ => graph.Points.Select((p, i) => $"{i + 1}. {PointVariants.First(v => v.Key == p.Kind).Label} · {ScopeLabel(p.Bay)}").ToArray()
        };
        string component = LegacyComponentNames[_legacyGroup];
        var record = LegacyCombo("LegacyRecord", $"Select a {component}", labels, _legacyIndex);
        record.PlaceholderText = labels.Length == 0 ? $"No {LegacyGroups[_legacyGroup].ToLowerInvariant()}" : $"Select a {component}";
        if (_legacyMultipleBays) record.PlaceholderText = $"{Host.Viewport.SelectedLegacyBayIndices.Count} bays selected";
        record.IsEnabled = labels.Length > 0;
        record.SelectionChanged += (_, _) =>
        {
            if (record.SelectedIndex >= 0) SelectLegacyRoutingRecord(noun, record.SelectedIndex);
        };
        var records = EditorControls.Vertical(group, record);
        if (_legacyMultipleBays)
        {
            records.Children.Add(EditorControls.Caption("Choose a single bay to edit its position."));
            var clear = LegacyAction("Clear selection", "LegacyClearSelection", true, () => SelectLegacyRoutingRecord(null, -1));
            if (editable) _removeLegacySelection = () =>
            {
                var next = LegacyGraphIni.WithoutBays(graph, Host.Viewport.SelectedLegacyBayIndices);
                session.EditLegacyGraph(next, "Remove selected vehicle bays");
                SelectLegacyRoutingRecord(null, -1);
            };
            var remove = LegacyControl(EditorControls.DangerButton("Remove selected bays", DeleteSelectedLegacyComponent),
                "LegacyDeleteSelectedBays", "Remove selected bays");
            remove.IsEnabled = editable;
            records.Children.Add(EditorControls.Horizontal(clear, remove));
        }
        if (_legacyAdding || _legacyIndex >= 0) BuildLegacyRecordFields(records, session, graph, editable);
        if (!_legacyAdding)
            records.Children.Add(LegacyAction("Add by coordinates", "LegacyAddRecord", editable, () => StartLegacyComponent(_legacyGroup, place: false)));
        _legacyBody.Children.Add(EditorControls.Card(records, _legacyAdding ? $"New {component}" : "Component inspector"));
        _legacyBody.Children.Add(_legacyFeedback);
        _legacyBody.Children.Add(EditorControls.Card(display, "Show in the viewer"));
        _legacyBody.Children.Add(rules);
        if (!_legacyPanelState.Conflict) _legacyBody.Children.Add(EditorControls.Card(source, "Routing source"));
    }

    Control BuildLegacyToolbox(bool editable)
    {
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
        string[] ids = ["LegacyPlaceDoor", "LegacyPlaceBay", "LegacyPlacePoint"];
        for (int i = 0; i < LegacyKinds.Length; i++)
        {
            int kind = i;
            string label = "Add " + LegacyComponentNames[i];
            var button = LegacyControl(EditorControls.DarkButton(label, () =>
                RunLegacyAction(() => StartLegacyComponent(kind, place: true))), ids[i], label);
            button.Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new Thickness(5, 5);
            button.MinHeight = 42;
            button.IsEnabled = editable;
            Grid.SetColumn(button, i);
            actions.Children.Add(button);
        }
        _legacyPlacementHint = LegacyControl(EditorControls.Label(""), "LegacyPlacementHint", "Placement instructions");
        _legacyPlacementStatus = EditorControls.Vertical(_legacyPlacementHint,
            LegacyAction("Cancel placement", "LegacyCancelPlacement", true, CancelLegacyRoutingPlacement));
        _legacyPlacementStatus.IsVisible = false;
        return EditorControls.Card(EditorControls.Vertical(actions, _legacyPlacementStatus), "Place in the viewer");
    }

    void StartLegacyComponent(int kind, bool place)
    {
        _legacyGroup = kind;
        _legacyIndex = -1;
        _legacyAdding = true;
        _legacyMultipleBays = false;
        _legacyLayers |= kind switch { 0 => RoutingLayers.Doors, 1 => RoutingLayers.Bays, _ => RoutingLayers.Routes };
        Host.Viewport.SetLegacyRoutingGraph(_legacyPanelGraph, true, _legacyLayers);
        SyncLegacyRoutingSelection();
        DrawLegacyRoutingPanel();
        if (place) _placeLegacyDraft?.Invoke();
    }

    bool IsPlacingLegacyComponent => _legacyPicking;

    void CancelLegacyRoutingPlacement()
    {
        if (_legacyPicking) Host.Viewport.CancelLegacyPositionPick();
    }

    void DeleteSelectedLegacyComponent()
    {
        if (!_legacyPicking && _removeLegacySelection is { } remove) RunLegacyAction(remove);
    }

    void PickLegacyPosition(string instruction, TextBox height, Action<GraphPoint> picked, GraphPoint? anchor = null)
    {
        CancelLegacyRoutingPlacement();
        double initialY = ReadCoordinate(height);
        void SetHint(double y) => _legacyPlacementHint.Text = $"{instruction}   Y = {y:G6} m. Esc cancels.";
        void HeightChanged(object? sender, TextChangedEventArgs args)
        {
            if (TryReadCoordinate(height, out double y) && float.IsFinite((float)y))
            {
                Host.Viewport.SetLegacyPickHeight(y);
                SetHint(y);
            }
            else _legacyPlacementHint.Text = "Enter a valid Y height to place this point. Esc cancels.";
        }
        void Finish()
        {
            height.TextChanged -= HeightChanged;
            _legacyPicking = false;
            _legacyPlacementStatus.IsVisible = false;
        }
        Host.Viewport.BeginLegacyPositionPick(initialY, point =>
        {
            Finish();
            RunLegacyAction(() =>
            {
                double currentY = ReadCoordinate(height);
                // A pointer event may arrive before the queued TextChanged notification.
                // Re-arm the same step rather than accepting a hit on an earlier plane.
                if (currentY != point.Y) PickLegacyPosition(instruction, height, picked, anchor);
                else picked(LegacyPlacementPoint(point));
            });
        }, Finish, anchor);
        height.TextChanged += HeightChanged;
        _legacyPicking = true;
        SetHint(initialY);
        _legacyPlacementStatus.IsVisible = true;
    }

    GraphPoint LegacyPlacementPoint(GraphPoint hit)
    {
        float step = SnapStepSetting;
        if (step > 0)
        {
            var snapped = SnapRules.PlacementPoint(new Vector3((float)hit.X, 0, (float)hit.Z), step);
            return hit with { X = snapped.X, Z = snapped.Z };
        }
        static double Millimetres(double value)
        {
            double rounded = Math.Round(value, 3, MidpointRounding.AwayFromZero);
            return rounded == 0 ? 0 : rounded;
        }
        return hit with { X = Millimetres(hit.X), Z = Millimetres(hit.Z) };
    }

    static ComboBox LegacyCombo<T>(string id, string label, IEnumerable<T> items, int selected)
        => LegacyControl(new ComboBox { ItemsSource = items, SelectedIndex = selected,
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260 }, id, label);

    static LegacyVariant DoorVariant(LegacyGraphDoor door)
    {
        string token = door.Source.Split(' ', 2)[0].TrimStart('$');
        if (token == TramDoor.Key) return TramDoor;
        var known = DoorVariants.FirstOrDefault(v => v.Key == token);
        return known ?? (door.Use switch { "in" => DoorVariants[1], "out" => DoorVariants[2],
            _ when door.AllowPass => DoorVariants[3], _ => DoorVariants[0] });
    }

    static string BayLabel(string kind) => BayVariants.First(v => v.Key == kind).Label;
    static string ScopeLabel(int bay) => bay < 0 ? "All bays" : $"Bay {bay}";

    void BuildLegacyRecordFields(StackPanel records, EditorSession session, LegacyGraphSnapshot graph, bool editable)
    {
        int index = _legacyIndex;
        string noun = LegacyComponentNames[_legacyGroup];
        var door = _legacyGroup == 0 && index >= 0 ? graph.Doors[index] : null;
        var bay = _legacyGroup == 1 && index >= 0 ? graph.Bays[index] : null;
        var point = _legacyGroup == 2 && index >= 0 ? graph.Points[index] : null;
        bool tram = door != null && DoorVariant(door) == TramDoor;
        LegacyVariant[] variants = _legacyGroup switch
        {
            0 when tram => [TramDoor], 0 => DoorVariants, 1 => BayVariants, _ => PointVariants
        };
        string selected = door != null ? DoorVariant(door).Key : bay?.Kind ?? point?.Kind ?? variants[0].Key;
        var variant = LegacyCombo("LegacyVariant", $"{noun} type", variants, Array.FindIndex(variants, v => v.Key == selected));
        variant.IsEnabled = editable && !tram;
        var typeHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        var typeLabel = EditorControls.Caption("Component type");
        typeLabel.VerticalAlignment = VerticalAlignment.Center;
        typeHeader.Children.Add(typeLabel);
        records.Children.Add(typeHeader);
        records.Children.Add(variant);
        if (tram) records.Children.Add(EditorControls.Caption("These coordinates control the road part of the tram connection."));
        ComboBox? scope = null;
        if (_legacyGroup == 2)
        {
            scope = LegacyCombo("LegacyPointBay", "Applies to", Array.Empty<LegacyScope>(), -1);
            scope.IsEnabled = editable;
            void ShowScopes(int current)
            {
                if (variant.SelectedItem is not LegacyVariant v) return;
                bool station = v.Key is "stationEntry" or "stationDetour";
                var choices = new List<LegacyScope> { new(-1, "All bays") };
                choices.AddRange(graph.Bays.Where(b => (b.Kind == "service") == station && b.Index <= int.MaxValue)
                    .Select(b => new LegacyScope((int)b.Index, $"{BayLabel(b.Kind)} {b.Index}")));
                // Existing files can refer to an unlisted station (ship or aircraft).
                if (current >= 0 && !choices.Any(c => c.Index == current) && point?.Kind == v.Key)
                    choices.Add(new(current, $"Bay {current} (unlisted)"));
                scope.ItemsSource = choices;
                scope.SelectedIndex = Math.Max(0, choices.FindIndex(c => c.Index == current));
            }
            ShowScopes(point?.Bay ?? -1);
            variant.SelectionChanged += (_, _) => ShowScopes((scope.SelectedItem as LegacyScope)?.Index ?? -1);
            records.Children.Add(EditorControls.Caption("Applies to"));
            records.Children.Add(scope);
        }

        string firstName = _legacyGroup switch { 0 => "Road boundary", 1 => "Vehicle stop", _ => "Route point" };
        string secondName = _legacyGroup == 0 ? "Interior direction point" : "Turning point";
        string firstHint = _legacyGroup switch
        {
            0 => "Where the outside road meets the building.", 1 => "Where the vehicle stops at this bay.",
            _ => "A position the vehicle passes along its route."
        };
        string secondHint = _legacyGroup == 0 ? "A point inside the building that sets the connection direction."
            : "The second position that sets how the vehicle turns at the bay.";
        TextBox[] position = [];
        TextBox[]? second = null;
        var moveFirst = index < 0 ? null : LegacyAction("Move in viewer", "LegacyPickPosition", editable, () =>
            MoveEndpoint(position, second, firstName));
        var moveSecond = index < 0 || _legacyGroup == 2 ? null : LegacyAction("Move in viewer", "LegacyPickSecond", editable, () =>
            MoveEndpoint(second!, position, secondName));
        position = CoordinateFields(records, firstName, firstHint, "LegacyPosition",
            door?.Center ?? bay?.Stop ?? point?.Position ?? default, editable, moveFirst);
        if (_legacyGroup != 2) second = CoordinateFields(records, secondName, secondHint, "LegacySecond",
            door?.Inner ?? bay?.Turn ?? new GraphPoint(0, 0, 1), editable, moveSecond);

        void MoveEndpoint(TextBox[] target, TextBox[]? opposite, string endpoint)
        {
            PickLegacyPosition($"Click to move the {endpoint.ToLowerInvariant()}.", target[1], p =>
            {
                WriteCoordinates(target, p);
                ApplyValues();
            }, opposite == null ? null : ReadCoordinates(opposite));
        }

        void PlaceDraft()
        {
            string instruction = second == null ? "Click where the vehicle should pass." :
                $"First, click the {firstName.ToLowerInvariant()}.";
            PickLegacyPosition(instruction, position[1], first =>
            {
                if (second == null)
                {
                    WriteCoordinates(position, first);
                    ApplyValues();
                    return;
                }
                PickLegacyPosition($"Now click the {secondName.ToLowerInvariant()}.", second[1], last =>
                {
                    // Both clicks form one edit. Escape after the first click leaves the inputs intact.
                    WriteCoordinates(position, first);
                    WriteCoordinates(second, last);
                    ApplyValues();
                }, first);
            });
        }

        void ApplyValues()
        {
            CancelLegacyRoutingPlacement();
            var first = ReadCoordinates(position);
            var last = second == null ? default : ReadCoordinates(second);
            if (variant.SelectedItem is not LegacyVariant choice) throw new InvalidDataException($"Choose a {noun} type.");
            LegacyGraphSnapshot next;
            if (_legacyGroup == 0)
            {
                string use = choice.Key switch { "CONNECTION_ROAD_INPUT" => "in", "CONNECTION_ROAD_OUTPUT" => "out", _ => "both" };
                bool pass = choice.Key is "CONNECTION_ROAD_ALLOWPASS" or "CONNECTION_ROAD_HEIGHT";
                uint id = door?.Index ?? LegacyGraphIni.NextDoorIndex(session.Document);
                string src = door != null && choice.Key == selected ? door.Source : WithLegacyToken(door?.Source, choice.Key);
                next = graph with { Doors = SetLegacyItem(graph.Doors, index, new(id, use, first, last, pass, src)) };
            }
            else if (_legacyGroup == 1)
            {
                bool changesPool = bay != null && (bay.Kind == "service") != (choice.Key == "service");
                uint id = bay != null && !changesPool
                    ? bay.Index : LegacyGraphIni.NextBayIndex(session.Document, choice.Key);
                string token = choice.Key switch { "service" => "VEHICLE_STATION", "personal" => "VEHICLE_PARKING_PERSONAL", _ => "VEHICLE_PARKING" };
                string src = bay != null && bay.Kind == choice.Key ? bay.Source : WithLegacyToken(bay?.Source, token);
                var edited = new LegacyGraphBay(choice.Key, id, first, last, src);
                if (changesPool)
                {
                    // The native INI assigns separate indices for station and parking records.
                    // Move to the end of the new pool so its existing bay numbers stay valid.
                    next = LegacyGraphIni.WithoutBay(graph, bay!.Kind, bay.Index);
                    next = next with { Bays = SetLegacyItem(next.Bays, -1, edited) };
                    CommitLegacyRecord(session, next, "Change vehicle bay type", next.Bays.Count - 1);
                    return;
                }
                next = graph with { Bays = SetLegacyItem(graph.Bays, index, edited) };
            }
            else
            {
                if (scope?.SelectedItem is not LegacyScope target) throw new InvalidDataException("Choose the bays this point applies to.");
                if (target.Index >= 100 && choice.Key is "advanced" or "stationDetour")
                    throw new InvalidDataException("The game reserves IDs from 100 for another point type. Choose all bays or a bay numbered below 100.");
                string token = choice.Key switch
                {
                    "stationEntry" => "VEHICLE_STATION_NOT_BLOCK_ENTRY_POINT", "stationDetour" => "STATION_NOT_BLOCK_DETOUR_POINT",
                    "parkingDetour" => "PARKING_NOT_BLOCK_DETOUR_POINT", _ => "VEHICLE_PARKING_ADVANCED_POINT"
                };
                if (target.Index >= 0) token += "_PID";
                string src = point != null && point.Kind == choice.Key && (point.Bay < 0) == (target.Index < 0)
                    ? point.Source : WithLegacyToken(point?.Source, token);
                next = graph with { Points = SetLegacyItem(graph.Points, index, new(choice.Key, target.Index, first, src)) };
            }
            CommitLegacyRecord(session, next, $"{(index < 0 ? "Add" : "Edit")} routing {noun}", index < 0 ? LegacyRecordCount(next) - 1 : index);
        }

        var apply = LegacyAction(index < 0 ? "Create from coordinates" : "Apply changes", "LegacyApplyRecord", editable, ApplyValues);
        var actions = EditorControls.Horizontal(apply);
        records.Children.Add(actions);
        if (index < 0)
        {
            if (editable) _placeLegacyDraft = PlaceDraft;
            actions.Children.Add(LegacyAction("Place in viewer", "LegacyStartPlacement", editable, PlaceDraft));
            records.Children.Add(LegacyAction("Cancel", "LegacyCancelAdd", true, () =>
            {
                _legacyAdding = false;
                DrawLegacyRoutingPanel();
            }));
            return;
        }
        if (_legacyGroup == 2)
        {
            Button Move(string label, string id, int step) => LegacyAction(label, id,
                editable && index + step >= 0 && index + step < graph.Points.Count, () =>
                {
                    var reordered = graph.Points.ToArray();
                    (reordered[index], reordered[index + step]) = (reordered[index + step], reordered[index]);
                    CommitLegacyRecord(session, graph with { Points = reordered }, "Reorder route points", index + step);
                });
            records.Children.Add(EditorControls.Horizontal(Move("Earlier", "LegacyMoveEarlier", -1), Move("Later", "LegacyMoveLater", 1)));
        }
        if (editable && !tram) _removeLegacySelection = () =>
        {
            LegacyGraphSnapshot next = _legacyGroup switch
            {
                0 => LegacyGraphIni.WithoutDoor(graph, door!.Index),
                1 => LegacyGraphIni.WithoutBay(graph, bay!.Kind, bay.Index),
                _ => graph with { Points = RemoveLegacyItem(graph.Points, index) }
            };
            CommitLegacyRecord(session, next, $"Remove routing {noun}", Math.Min(index, LegacyRecordCount(next) - 1));
        };
        var remove = LegacyControl(EditorControls.DangerButton($"Remove {noun}", DeleteSelectedLegacyComponent), "LegacyDeleteRecord", $"Remove {noun}");
        remove.IsEnabled = editable && !tram;
        Grid.SetColumn(remove, 1);
        typeHeader.Children.Add(remove);
    }

    static T[] SetLegacyItem<T>(IReadOnlyList<T> items, int index, T value)
    {
        var result = items.ToList();
        if (index < 0) result.Add(value); else result[index] = value;
        return result.ToArray();
    }

    static T[] RemoveLegacyItem<T>(IReadOnlyList<T> items, int index)
    {
        var result = items.ToList();
        result.RemoveAt(index);
        return result.ToArray();
    }

    static string WithLegacyToken(string? original, string token)
    {
        int suffix = original?.IndexOf(" line ", StringComparison.Ordinal) ?? -1;
        return suffix >= 0 ? token + original![suffix..] : token;
    }

    static TextBox[] CoordinateFields(StackPanel parent, string title, string hint, string name, GraphPoint value, bool editable, Button? pick)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        var label = EditorControls.Label(title + " (metres)");
        label.FontWeight = FontWeight.SemiBold;
        label.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(label);
        if (pick != null)
        {
            Grid.SetColumn(pick, 1);
            header.Children.Add(pick);
            AutomationProperties.SetName(pick, $"Move {title} in the viewer");
        }
        parent.Children.Add(header);
        parent.Children.Add(EditorControls.Caption(hint));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 6 };
        var boxes = new TextBox[3];
        double[] values = [value.X, value.Y, value.Z];
        for (int i = 0; i < 3; i++)
        {
            string axis = "XYZ"[i].ToString();
            var box = LegacyControl(new TextBox
            {
                Text = values[i].ToString("R", CultureInfo.InvariantCulture), IsReadOnly = !editable,
                MinWidth = 0, FontSize = 12, Padding = new Thickness(5, 3)
            }, name + axis, title + " " + axis);
            var field = EditorControls.Vertical(EditorControls.Caption(axis), box);
            field.Spacing = 1;
            Grid.SetColumn(field, i);
            grid.Children.Add(field);
            boxes[i] = box;
        }
        parent.Children.Add(grid);
        return boxes;
    }

    static void WriteCoordinates(TextBox[] boxes, GraphPoint value)
    {
        boxes[0].Text = value.X.ToString("R", CultureInfo.InvariantCulture);
        boxes[1].Text = value.Y.ToString("R", CultureInfo.InvariantCulture);
        boxes[2].Text = value.Z.ToString("R", CultureInfo.InvariantCulture);
    }

    static bool TryReadCoordinate(TextBox box, out double value) =>
        (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        || double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) && double.IsFinite(value);

    static double ReadCoordinate(TextBox box)
    {
        if (TryReadCoordinate(box, out double value)) return value;
        box.Focus();
        throw new InvalidDataException($"Enter a finite number for {AutomationProperties.GetName(box)}.");
    }

    static GraphPoint ReadCoordinates(TextBox[] boxes) => new(ReadCoordinate(boxes[0]), ReadCoordinate(boxes[1]), ReadCoordinate(boxes[2]));

    Button LegacyAction(string label, string name, bool enabled, Action action)
    {
        var button = LegacyControl(EditorControls.Button(label, () => RunLegacyAction(action)), name, label);
        button.IsEnabled = enabled;
        return button;
    }

    void CommitLegacyRecord(EditorSession session, LegacyGraphSnapshot next, string label, int select)
    {
        var previous = (_legacyIndex, _legacyAdding);
        var previousGraph = _legacyPanelGraph;
        _legacyIndex = select;
        _legacyAdding = false;
        try { session.EditLegacyGraph(next, label); }
        catch
        {
            (_legacyIndex, _legacyAdding) = previous;
            throw;
        }
        // Equivalent values can be entered in different units of precision. Show the stored
        // coordinates on Apply even when the session did not need an undo step.
        if (ReferenceEquals(previousGraph, _legacyPanelGraph)) DrawLegacyRoutingPanel();
        SyncLegacyRoutingSelection();
    }

    bool RunLegacyAction(Action action)
    {
        try
        {
            action();
            _legacyFeedback.IsVisible = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _legacyFeedback.Text = ex.Message;
            _legacyFeedback.IsVisible = true;
            _legacyFeedback.BringIntoView();
            return false;
        }
    }
}
