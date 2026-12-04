using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Roads;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The Roads tab: draw, select and edit vehicle roads, read the generated routing graph
/// and the road + graph problems. WorldOverhaul only — Native mode shows a single hint line.</summary>
public sealed partial class EditorWindow
{
    const string RoadIntro = "Build the roads vehicles use inside the building, from the road connections to the bays. " +
        "Each road gives a lane per direction (on the right, like the game), every road end and junction a graph node, " +
        "each junction its turns, a dead end a U-turn; an end on a bay becomes that bay's destination, an end on a road " +
        "connection its entry and exit. The roads are kept as $VEHICLE_ROAD lines and the graph is generated from them (WorldOverhaul only).";

    ScrollViewer _roadsScroll = null!;
    TextBlock _roadsCount = null!;
    TextBlock _roadsInstructions = null!;
    StackPanel _roadsOptions = null!;
    StackPanel _roadsBody = null!;
    StackPanel _roadsList = null!;
    CheckBox _roadOneWay = null!;
    TextBox _roadWidth = null!;
    TextBox _roadSpeed = null!;
    TextBox _roadElevation = null!;
    TextBox _roadCategories = null!;
    bool _syncingRoads;
    readonly Dictionary<RoadTool, Button> _roadToolButtons = new();
    readonly Dictionary<int, Border> _roadRows = new();

    static string ToolLabel(RoadTool tool) => tool switch { RoadTool.Road => "Road", RoadTool.Curve => "Curve", _ => "Select" };

    static string ToolHint(RoadTool tool) => tool switch
    {
        RoadTool.Road => "Click the start, click the end. Ends snap to road connections, bays, road ends and to other roads (which are split there); roads that cross at one level meet at a junction. The next road continues from the end; Escape stops.",
        RoadTool.Curve => "Click the start, click the corner the road bends around, click the end. Continuing a road or leaving a connection keeps the bend smooth. Backspace drops the corner, Escape stops.",
        _ => "Click a road to select it. Drag an end to move its junction (every road ending there follows) or drag the curve handle to bend it; the wheel raises or lowers the selected road; Delete removes it.",
    };

    Control BuildRoadsTab()
    {
        _roadsCount = new TextBlock
        {
            Name = "RoadsCount",
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Foreground = EditorTheme.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var tools = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var kind in new[] { RoadTool.Select, RoadTool.Road, RoadTool.Curve })
        {
            var button = EditorControls.Button(ToolLabel(kind), () => _toolState?.ArmRoadTool(kind));
            button.Name = "RoadTool" + kind;
            ToolTip.SetTip(button, ToolHint(kind));
            _roadToolButtons[kind] = button;
            tools.Children.Add(button);
        }

        _roadsInstructions = new TextBlock
        {
            Name = "RoadsInstructions",
            FontSize = 11,
            Foreground = EditorTheme.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 2),
        };

        _roadOneWay = new CheckBox { Content = "one-way", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _roadOneWay.IsCheckedChanged += (_, _) =>
        {
            if (_syncingRoads || _toolState is not { } t) return;
            t.Options = t.Options with { OneWay = _roadOneWay.IsChecked == true };
        };
        _roadWidth = RoadNumberBox(null, "7", v => SetOption(o => o with { Width = v }));
        _roadWidth.Width = 64;
        _roadSpeed = RoadNumberBox(null, "none", v => SetOption(o => o with { Speed = v }));
        _roadSpeed.Width = 64;
        _roadElevation = RoadNumberBox(0, null, v => { if (_toolState is { } t && v is { } d) t.RoadElevation = (float)d; });
        _roadElevation.Width = 64;
        _roadCategories = RoadTextBox(null, "all", v => SetOption(o => o with { Categories = v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList() }));

        _roadsOptions = new StackPanel { Name = "RoadsOptions", Spacing = 2, Margin = new Thickness(0, 0, 0, 2) };
        _roadsOptions.Children.Add(new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                _roadOneWay,
                CaptionField("Width m", _roadWidth),
                CaptionField("Speed km/h", _roadSpeed),
                CaptionField("Lift m", _roadElevation),
            },
        });
        _roadsOptions.Children.Add(CaptionField("Categories", _roadCategories));

        _roadsBody = new StackPanel { Spacing = 2 };

        var host = new StackPanel { Spacing = 4 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 2) };
        header.Children.Add(new TextBlock { Text = "Vehicle roads", FontWeight = FontWeight.Bold, FontSize = 14, Foreground = EditorTheme.TextStrong });
        Grid.SetColumn(_roadsCount, 1);
        header.Children.Add(_roadsCount);
        host.Children.Add(header);
        host.Children.Add(new TextBlock
        {
            Text = RoadIntro,
            FontSize = 11,
            Foreground = EditorTheme.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        host.Children.Add(tools);
        host.Children.Add(_roadsInstructions);
        host.Children.Add(_roadsOptions);
        host.Children.Add(_roadsBody);

        _roadsScroll = new ScrollViewer
        {
            Name = "LegacyRoadsPanel",
            Content = host,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        return _roadsScroll;
    }

    static Control CaptionField(string caption, Control control) => EditorControls.Horizontal(EditorControls.Caption(caption), control);

    static string BindWord(BindKind kind) => kind switch { BindKind.Connection => "connection", BindKind.Station => "station", _ => "parking" };

    void SetOption(Func<RoadOptions, RoadOptions> mutate)
    {
        if (_toolState is { } tool) tool.Options = mutate(tool.Options);
    }

    void CommitRoadField(int roadId, RoadRowEdit edit) => _toolState?.CommitRoadRow(roadId, edit);

    static void CommitOnEnterOrBlur(TextBox box, Action commit)
    {
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) commit(); };
        box.LostFocus += (_, _) => commit();
    }

    /// <summary>A nullable-number TextBox: empty means "default", commits on Enter or focus loss.</summary>
    static TextBox RoadNumberBox(double? value, string? placeholder, Action<double?> commit)
    {
        var box = new TextBox
        {
            Text = value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "",
            Watermark = placeholder,
            FontSize = 12,
        };
        CommitOnEnterOrBlur(box, () =>
        {
            string text = box.Text?.Trim() ?? "";
            double? parsed = text.Length == 0 ? null
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
            commit(parsed);
        });
        return box;
    }

    static TextBox RoadTextBox(string? value, string? placeholder, Action<string> commit)
    {
        var box = new TextBox { Text = value ?? "", Watermark = placeholder, FontSize = 12 };
        CommitOnEnterOrBlur(box, () => commit(box.Text ?? ""));
        return box;
    }

    string EndName(VehicleRoad road, string which)
    {
        var bind = which == "start" ? road.StartBind : road.EndBind;
        if (bind != null) return $"{BindWord(bind.Kind)} {bind.Index}";
        var point = which == "start" ? road.Start : road.End;
        if (point == null) return "dead end";
        string key = RoadModel.JunctionKey(point.Value);
        int others = _toolState!.Roads.Count(other => other != road && other.Start != null && other.End != null &&
            (RoadModel.JunctionKey(other.Start.Value) == key || RoadModel.JunctionKey(other.End.Value) == key));
        return others > 0 ? $"junction · {others + 1} roads" : "dead end";
    }

    /// <summary>Re-reads the session into the Roads tab: the count, problems, road rows and the
    /// generated-graph note. Called on every session change (a draw, an edit, an undo).</summary>
    void RefreshRoadsTab()
    {
        var session = _session;
        var tool = _toolState;
        if (session == null || tool == null) return;
        _roadsBody.Children.Clear();
        _roadRows.Clear();

        if (session.Mode != EditorMode.WorldOverhaul)
        {
            _roadsBody.Children.Add(new TextBlock
            {
                Text = "Vehicle roads are a WorldOverhaul feature and are hidden in Native mode.",
                FontSize = 11,
                Foreground = EditorTheme.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4),
            });
            RebuildRoadsPanel();
            return;
        }

        var roads = tool.Roads;
        var graph = tool.GeneratedGraph ?? new Graph(Array.Empty<GraphNode>(), Array.Empty<GraphEdge>());
        int errors = tool.RoadProblems.Count(p => p.Level == ProblemLevel.Error);
        int warnings = tool.RoadProblems.Count(p => p.Level == ProblemLevel.Warning);
        string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
        _roadsCount.Text = $"{Plural(roads.Count, "road")} · {Plural(graph.Nodes.Count, "node")} · {Plural(graph.Edges.Count, "lane")}"
            + (errors > 0 ? $" · {Plural(errors, "error")}" : "")
            + (warnings > 0 ? $" · {Plural(warnings, "warning")}" : "");

        var problems = new StackPanel { Name = "RoadsProblems", Spacing = 1, Margin = new Thickness(0, 2, 0, 0) };
        _roadsBody.Children.Add(problems);
        if (tool.RoadProblems.Count == 0)
        {
            if (roads.Count > 0)
                problems.Children.Add(new TextBlock { Text = "No problems found.", FontSize = 11, Foreground = Brush.Parse("#4A6B2A") });
        }
        else foreach (var problem in tool.RoadProblems)
        {
            string who = problem.Kind switch { "road" => $"R{problem.Id}", "node" => $"N{problem.Id}", "edge" => $"E{problem.Id}", _ => "Graph" };
            problems.Children.Add(new TextBlock
            {
                Text = $"{who} · {problem.Message}",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = problem.Level == ProblemLevel.Error ? EditorTheme.DangerText : Brush.Parse("#8A6D1F"),
            });
        }

        var roadsHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 2) };
        roadsHead.Children.Add(new TextBlock { Text = "Roads", FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = EditorTheme.TextStrong, VerticalAlignment = VerticalAlignment.Center });
        var count = new TextBlock { Text = roads.Count.ToString(CultureInfo.InvariantCulture), Foreground = EditorTheme.TextMuted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(count, 1);
        roadsHead.Children.Add(count);
        _roadsBody.Children.Add(roadsHead);

        _roadsList = new StackPanel { Name = "RoadsList", Spacing = 4 };
        _roadsBody.Children.Add(_roadsList);
        if (roads.Count == 0)
        {
            _roadsList.Children.Add(new TextBlock
            {
                Text = "No roads yet. Start one at a road connection with the Road or Curve tool.",
                FontSize = 11,
                Foreground = EditorTheme.TextMuted,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else foreach (var road in roads) BuildRoadRow(road);

        var generated = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 4) };
        var generatedNote = new TextBlock
        {
            Name = "RoadsGenerated",
            Text = $"Generated graph: {Plural(graph.Nodes.Count, "node")} · {Plural(graph.Edges.Count, "lane")}, written as $VEHICLE_GRAPH_NODE and $VEHICLE_GRAPH_EDGE lines below the roads.",
            FontSize = 11,
            Foreground = EditorTheme.TextMuted,
            TextWrapping = TextWrapping.Wrap,
        };
        generated.Children.Add(generatedNote);
        // The panel's main action takes the launcher's dark button (UI-R13a-H).
        var rewrite = EditorControls.DarkButton("Rewrite graph now", () => _toolState?.RegenerateGraph());
        rewrite.Name = "RoadsRewrite";
        generated.Children.Add(rewrite);
        _roadsBody.Children.Add(generated);

        RebuildRoadsPanel();
    }

    void BuildRoadRow(VehicleRoad road)
    {
        var tool = _toolState!;
        // The launcher's lane card: a pale row that lightens and takes a gold edge while selected.
        var border = new Border
        {
            Background = EditorTheme.Row,
            BorderBrush = EditorTheme.RowBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            Padding = new Thickness(6),
            ClipToBounds = true,
        };
        _roadRows[road.Id] = border;
        var body = new StackPanel { Spacing = 2 };

        int lanes = tool.GeneratedGraph?.Edges.Count(e => e.Road == road.Id) ?? 0;
        string meta = road.Start != null && road.End != null
            ? $"{RoadModel.RoadLength(road).ToString("F1", CultureInfo.InvariantCulture)} m{(road.Control != null ? " · curve" : "")} · {lanes} lane{(lanes == 1 ? "" : "s")}"
            : "incomplete";
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        var select = EditorControls.Button($"R{road.Id}", () => _toolState?.SelectByLine(road.Line));
        Grid.SetColumn(select, 0);
        head.Children.Add(select);
        var metaText = new TextBlock
        {
            Text = meta,
            FontSize = 11,
            Foreground = EditorTheme.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(metaText, 1);
        head.Children.Add(metaText);
        var oneway = new CheckBox { Content = "one-way", FontSize = 11, IsChecked = road.OneWay, VerticalAlignment = VerticalAlignment.Center };
        oneway.IsCheckedChanged += (_, _) => { if (!_syncingRoads) CommitRoadField(road.Id, new RoadRowEdit(OneWay: oneway.IsChecked == true)); };
        Grid.SetColumn(oneway, 2);
        head.Children.Add(oneway);
        var actions = EditorControls.Horizontal(
            EditorControls.Button("⇄", () => { _toolState?.SelectByLine(road.Line); _toolState?.FlipSelectedRoad(); }),
            EditorControls.DangerButton("×", () => { _toolState?.SelectByLine(road.Line); _toolState?.RemoveSelectedRoad(); }));
        Grid.SetColumn(actions, 3);
        head.Children.Add(actions);
        body.Children.Add(head);

        if (road.Start != null && road.End != null)
        {
            body.Children.Add(PointRow($"start · {EndName(road, "start")}", road.Start.Value, p => CommitRoadField(road.Id, new RoadRowEdit(Start: p))));
            body.Children.Add(PointRow($"end · {EndName(road, "end")}", road.End.Value, p => CommitRoadField(road.Id, new RoadRowEdit(End: p))));
            if (road.Control is { } control)
            {
                var corner = PointRow("corner", control, p => CommitRoadField(road.Id, new RoadRowEdit(Corner: p)));
                var straighten = EditorControls.DangerButton("×", () => { _toolState?.SelectByLine(road.Line); _toolState?.StraightenSelectedRoad(); });
                body.Children.Add(EditorControls.Horizontal(corner, straighten));
            }
        }

        var width = RoadNumberBox(road.Width, "7", v => CommitRoadField(road.Id, new RoadRowEdit(Width: v)));
        var speed = RoadNumberBox(road.Speed, "none", v => CommitRoadField(road.Id, new RoadRowEdit(Speed: v)));
        body.Children.Add(EditorControls.Horizontal(CaptionField("Width m", width), CaptionField("Speed km/h", speed)));
        var categories = RoadTextBox(road.Categories.Count > 0 ? string.Join(" ", road.Categories) : null, "all",
            v => CommitRoadField(road.Id, new RoadRowEdit(Categories: v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList())));
        body.Children.Add(CaptionField("Categories", categories));

        foreach (var issue in road.Issues)
            body.Children.Add(new TextBlock { Text = issue, FontSize = 11, Foreground = EditorTheme.DangerText, TextWrapping = TextWrapping.Wrap });
        foreach (var problem in tool.RoadProblems.Where(p => p.Kind == "road" && p.Id == road.Id))
            body.Children.Add(new TextBlock { Text = problem.Message, FontSize = 11, Foreground = EditorTheme.DangerText, TextWrapping = TextWrapping.Wrap });

        border.Child = body;
        _roadsList.Children.Add(border);
    }

    /// <summary>The cheap per-frame part of the panel: the armed-tool highlight, the options row
    /// (visible only while a road tool is armed) and the selected-row outline. Fired from
    /// <see cref="OnToolChanged"/>, so it must not rebuild the road rows or steal their focus.</summary>
    void RebuildRoadsPanel()
    {
        var tool = _toolState;
        bool world = _session?.Mode == EditorMode.WorldOverhaul;
        foreach (var (kind, button) in _roadToolButtons)
        {
            // The armed colours stay the viewport's "armed tool" green (shared with the palettes);
            // the idle state is the launcher's standard button.
            bool active = world && tool != null && tool.RoadToolKind == kind;
            button.Background = active ? Brush.Parse("#C8D98A") : EditorTheme.Button;
            button.BorderBrush = active ? Brush.Parse("#7A8A3E") : EditorTheme.ButtonBorder;
            button.BorderThickness = new Thickness(active ? 2 : 1);
        }
        bool armed = world && tool != null && tool.RoadToolKind != RoadTool.Select;
        _roadsOptions.IsVisible = armed;
        _roadsInstructions.Text = tool != null ? ToolHint(tool.RoadToolKind) : ToolHint(RoadTool.Select);
        if (armed) SyncOptionFields(tool!);

        int? selected = tool?.SelectedRoad?.Id;
        foreach (var (id, border) in _roadRows)
        {
            bool isSel = id == selected;
            border.Background = isSel ? EditorTheme.RowSelected : EditorTheme.Row;
            border.BorderBrush = isSel ? EditorTheme.RowSelectedBorder : EditorTheme.RowBorder;
            border.BorderThickness = new Thickness(isSel ? 2 : 1);
        }
    }

    void SyncOptionFields(ToolState tool)
    {
        _syncingRoads = true;
        try
        {
            var o = tool.Options;
            if (_roadOneWay.IsChecked != o.OneWay) _roadOneWay.IsChecked = o.OneWay;
            SetIfNotFocused(_roadWidth, o.Width?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
            SetIfNotFocused(_roadSpeed, o.Speed?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
            SetIfNotFocused(_roadElevation, tool.RoadElevation.ToString("0.###", CultureInfo.InvariantCulture));
            SetIfNotFocused(_roadCategories, o.Categories.Count > 0 ? string.Join(" ", o.Categories) : "");
        }
        finally { _syncingRoads = false; }
    }

    static void SetIfNotFocused(TextBox box, string value)
    {
        if (!box.IsFocused && box.Text != value) box.Text = value;
    }
}
