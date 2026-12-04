using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The three road tools in the Roads tab.</summary>
public enum RoadTool { Select, Road, Curve }

/// <summary>What a road end can snap onto in the viewport.</summary>
public enum SnapKind { Free, Junction, Connection, Station, Parking, Split }

/// <summary>The per-road-drawing options shown while a road tool is armed.</summary>
public sealed record RoadOptions(bool OneWay, double? Width, double? Speed, IReadOnlyList<string> Categories);

/// <summary>Options for <see cref="ToolState.SnapAt"/>: the junction being dragged and whether a road split is allowed.</summary>
public sealed record SnapOptions(string? ExcludeKey = null, bool NoSplit = false);

/// <summary>A road that will be cut where a new road lands on it.</summary>
public sealed record SplitTarget(int RoadId, double T);

/// <summary>The result of snapping a pointer to a road end, connection, bay, road interior or free point.</summary>
public sealed record SnapResult(SnapKind Kind, Vector3 Point, Binding? Bind, Vector3? Tangent, string? Label, string? Key, SplitTarget? Split);

/// <summary>The road currently being drawn: its snapped start and, for a curve, the corner.</summary>
public sealed record RoadSketch(SnapResult Start, Vector3? Corner);

/// <summary>One edit from a road row in the Roads tab; null members leave that aspect unchanged.</summary>
public sealed record RoadRowEdit(Vector3? Start = null, Vector3? End = null, Vector3? Corner = null, bool? OneWay = null,
    double? Width = null, double? Speed = null, IReadOnlyList<string>? Categories = null);

public sealed partial class ToolState
{
    // ---- road colours and metrics (the web tool's constants) ----------------------------

    const float Lift = 0.05f;
    const float SnapPx = 14f;
    const float SplitPx = 9f;
    const float RoadHandleHitPx = 10f;

    static readonly Vector4 RoadFill = new(.60f, .64f, .70f, .30f);
    static readonly Vector4 RoadEdge = new(.78f, .82f, .88f, .65f);
    static readonly Vector4 RoadSelectedFill = new(.86f, .94f, .28f, .34f);
    static readonly Vector4 RoadInvalidFill = new(1f, .22f, .14f, .30f);
    static readonly Vector4 LaneColor = new(.86f, .92f, 1f, .80f);
    static readonly Vector4 LaneInvalid = new(1f, .22f, .14f, .96f);
    static readonly Vector4 RoadPreviewFill = new(.86f, .94f, .28f, .18f);
    static readonly Vector4 RoadPreviewEdge = new(.86f, .94f, .28f, .85f);
    static readonly Vector4 SnapColor = new(.40f, .86f, 1f, 1f);
    static readonly Vector4 GuideColor = new(.86f, .94f, .28f, .45f);

    static readonly IReadOnlyDictionary<NodeRole, Vector4> RoleColors = new Dictionary<NodeRole, Vector4>
    {
        [NodeRole.Lane] = new(.72f, .82f, .70f, .90f),
        [NodeRole.Junction] = new(1f, .84f, .30f, .96f),
        [NodeRole.PortIn] = new(.40f, .86f, 1f, .96f),
        [NodeRole.PortOut] = new(1f, .62f, .32f, .96f),
        [NodeRole.Station] = new(.68f, .60f, 1f, .96f),
        [NodeRole.Parking] = new(.46f, .94f, .66f, .96f),
    };

    static readonly IReadOnlyDictionary<NodeRole, float> RoleRadii = new Dictionary<NodeRole, float>
    {
        [NodeRole.Lane] = .32f, [NodeRole.Junction] = .5f, [NodeRole.PortIn] = .8f,
        [NodeRole.PortOut] = .8f, [NodeRole.Station] = .8f, [NodeRole.Parking] = .8f,
    };

    // One road-segment ribbon from the last draw pass: its lifted world endpoints, their screen
    // projections and the four ribbon corners (world + screen), used for splitting and hit tests.
    sealed record RoadScreenSegment(VehicleRoad Road, Vector3 Wa, Vector3 Wb, Vector2? A, Vector2? B, Vector3[] Quad, Vector2?[] QuadScreen);

    // One road handle from the last draw pass, for the handle-first hit test.
    sealed record RoadScreenHandle(VehicleRoad Road, string Which, Vector3 World, Vector2? Screen);

    // ---- road state ----------------------------------------------------------------------

    RoadTool _roadTool = RoadTool.Select;
    IReadOnlyList<VehicleRoad> _roads = Array.Empty<VehicleRoad>();
    BindingContext _context = new(Array.Empty<ContextConnection>(), Array.Empty<ContextBay>(), Array.Empty<ContextBay>());
    Graph _graph = new(Array.Empty<GraphNode>(), Array.Empty<GraphEdge>());
    IReadOnlyList<GraphProblem> _roadProblems = Array.Empty<GraphProblem>();
    readonly List<RoadScreenSegment> _roadScreenSegments = new();
    readonly List<RoadScreenHandle> _roadScreenHandles = new();
    RoadSketch? _sketch;
    SnapResult? _snap;
    Vector3? _cursor;
    RoadOptions _options = new(false, null, null, Array.Empty<string>());
    float _roadElevation;
    string? _flash;
    DispatcherTimer? _roadTimer;

    // ---- public surface ------------------------------------------------------------------

    public RoadTool RoadToolKind => _roadTool;

    public IReadOnlyList<VehicleRoad> Roads => _roads;

    public VehicleRoad? SelectedRoad => _selection is RoadSelection rs ? _roads.FirstOrDefault(r => r.Id == rs.RoadId) : null;

    public Graph? GeneratedGraph => _session.Mode == EditorMode.WorldOverhaul ? _graph : null;

    public IReadOnlyList<GraphProblem> RoadProblems => _roadProblems;

    public RoadSketch? Sketch => _sketch;

    public SnapResult? Snap => _snap;

    public RoadOptions Options
    {
        get => _options;
        set { _options = value; if (_roadTool != RoadTool.Select) Rebuild(); }
    }

    public float RoadElevation
    {
        get => _roadElevation;
        set { _roadElevation = value; if (_roadTool != RoadTool.Select) Rebuild(); }
    }

    // ---- arming --------------------------------------------------------------------------

    /// <summary>Arms a road drawing tool, or returns to selecting (the Roads tab's Select button):
    /// the Select road tool is the ordinary pick/drag tool, so a click then selects a road or its
    /// handle instead of starting a sketch, and the current selection is kept.</summary>
    public void ArmRoadTool(RoadTool tool)
    {
        if (_session.Mode != EditorMode.WorldOverhaul) return; // hidden in Native mode
        _tool = tool == RoadTool.Select ? ToolKind.Select : ToolKind.PlaceRoad;
        _roadTool = tool;
        _sketch = null; _snap = null; _cursor = null; _flash = null; _drag = null;
        _armedKey = null; _armedName = null; _armedSpec = null; _armedSpatial = null;
        _pendingPoints.Clear();
        if (tool != RoadTool.Select) Select(null);
        Rebuild();
    }

    /// <summary>Leaves the road tool without touching the session: called when another tool is armed.</summary>
    void LeaveRoadTool()
    {
        _roadTool = RoadTool.Select;
        _sketch = null; _snap = null; _cursor = null; _flash = null;
    }

    // ---- derivation ----------------------------------------------------------------------

    void DeriveRoads(BuildingDocument document)
    {
        if (_session.Mode != EditorMode.WorldOverhaul)
        {
            _roads = Array.Empty<VehicleRoad>();
            _context = new BindingContext(Array.Empty<ContextConnection>(), Array.Empty<ContextBay>(), Array.Empty<ContextBay>());
            _graph = new Graph(Array.Empty<GraphNode>(), Array.Empty<GraphEdge>());
            _roadProblems = Array.Empty<GraphProblem>();
            return;
        }
        _roads = RoadModel.RoadsFrom(document);
        _context = GraphModel.ContextOf(document);
        _graph = _roads.Count > 0 ? GraphModel.Generate(_roads, _context) : GraphModel.GraphFrom(document);
        var problems = new List<GraphProblem>();
        foreach (var road in _roads)
            foreach (var issue in road.Issues)
                problems.Add(new GraphProblem(ProblemLevel.Error, "road", road.Id, road.Line, issue));
        problems.AddRange(GraphModel.Validate(_graph, _context));
        _roadProblems = problems;
    }

    static string BindWord(BindKind kind) => kind switch { BindKind.Connection => "connection", BindKind.Station => "station", _ => "parking" };

    bool HasError(string kind, int id) => _roadProblems.Any(p => p.Kind == kind && p.Id == id && p.Level == ProblemLevel.Error);

    static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);

    static double Distance(Vector3 a, Vector3 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    static double GroundDistance(Vector3 a, Vector3 b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    static double PolylineLength(IReadOnlyList<Vector3> points)
    {
        double total = 0;
        for (int i = 1; i < points.Count; i++) total += Distance(points[i - 1], points[i]);
        return total;
    }

    static (Vector3 Point, Vector3 Direction) PointAlong(IReadOnlyList<Vector3> points, double along)
    {
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1]; var b = points[i];
            double seg = Distance(a, b);
            if (along <= seg || i == points.Count - 1)
            {
                double t = seg > 1e-9 ? along / seg : 0;
                var direction = RoadModel.UnitXZ(new Vector3(b.X - a.X, 0f, b.Z - a.Z)) ?? new Vector3(1f, 0f, 0f);
                return (RoadModel.Lerp(a, b, t), direction);
            }
            along -= seg;
        }
        return (points[^1], new Vector3(1f, 0f, 0f));
    }

    static Vector3 LiftPoint(Vector3 p) => new(p.X, p.Y + Lift, p.Z);

    // ---- snapping ------------------------------------------------------------------------

    /// <summary>The free point under the pointer: the model surface plus the road elevation, snapped.</summary>
    Vector3? FreePoint(Point logical)
    {
        var surface = _viewport.SurfacePoint(logical, _roadElevation);
        return surface == null ? null : SnapRules.PlacementPoint(surface.Value, SnapStep);
    }

    public SnapResult? SnapAt(Point logical, SnapOptions? options = null)
    {
        if (_session.Mode != EditorMode.WorldOverhaul) return null;
        options ??= new SnapOptions();
        var pointer = Pointer(logical);
        bool Near(Vector3 point, float radiusPx)
        {
            var s = _viewport.ToScreen(point);
            return s is { } sp && Vector2.Distance(sp, pointer) <= radiusPx;
        }
        var free = FreePoint(logical);
        float reference = _drag?.Height ?? free?.Y ?? _roadElevation;
        bool Reachable(Vector3 world) =>
            MathF.Abs(world.Y - reference) <= (float)RoadModel.CrossingRise && !_viewport.Occluded(logical, world);

        foreach (var junction in RoadModel.JunctionsOf(_roads))
        {
            if (junction.Key == options.ExcludeKey || !Near(junction.Point, SnapPx) || !Reachable(junction.Point)) continue;
            Binding? bind = null;
            foreach (var end in junction.Ends)
            {
                var b = RoadModel.BindOf(end.Road, end.Which);
                if (b != null) { bind = b; break; }
            }
            Vector3? tangent = junction.Ends.Count == 1 ? -RoadModel.TangentOut(junction.Ends[0].Road, junction.Ends[0].Which) : null;
            string label = bind != null
                ? $"{BindWord(bind.Kind)} {bind.Index}"
                : $"junction of {junction.Ends.Count} road{(junction.Ends.Count == 1 ? "" : "s")}";
            return new SnapResult(SnapKind.Junction, junction.Point, bind, tangent, label, junction.Key, null);
        }

        foreach (var connection in _context.Connections)
        {
            if (!connection.Road || !Near(connection.Front, SnapPx) || !Reachable(connection.Front)) continue;
            var inward = RoadModel.UnitXZ(new Vector3(connection.Back.X - connection.Front.X, 0f, connection.Back.Z - connection.Front.Z))
                ?? new Vector3(1f, 0f, 0f);
            return new SnapResult(SnapKind.Connection, connection.Front, new Binding(BindKind.Connection, connection.Index),
                inward, $"road connection {connection.Index}", null, null);
        }

        foreach (var (kind, bindKind, bays) in new (string, BindKind, IReadOnlyList<ContextBay>)[]
                 { ("station", BindKind.Station, _context.Stations), ("parking", BindKind.Parking, _context.Parkings) })
            foreach (var bay in bays)
            {
                if (!Near(bay.Stop, SnapPx) || !Reachable(bay.Stop)) continue;
                return new SnapResult(bindKind == BindKind.Station ? SnapKind.Station : SnapKind.Parking, bay.Stop,
                    new Binding(bindKind, bay.Index), null, $"{kind} {bay.Index}", null, null);
            }

        if (!options.NoSplit)
        {
            RoadScreenSegment? closest = null;
            float closestDist = float.PositiveInfinity;
            double closestT = 0;
            Vector3 closestWorld = default;
            foreach (var seg in _roadScreenSegments)
            {
                if (seg.A is not { } a || seg.B is not { } b) continue;
                var hit = SegmentDistancePx(a, b, pointer);
                if (hit.Distance > SplitPx || (closest != null && hit.Distance >= closestDist)) continue;
                var world = RoadModel.Lerp(seg.Wa, seg.Wb, hit.T);
                if (!Reachable(world)) continue;
                closest = seg; closestDist = hit.Distance; closestT = hit.T; closestWorld = world;
            }
            if (closest != null)
            {
                var ground = _viewport.PlanePoint(logical, closestWorld.Y);
                if (ground != null)
                {
                    var on = RoadModel.ClosestOnRoad(closest.Road, ground.Value);
                    if (on.T > .02 && on.T < .98)
                        return new SnapResult(SnapKind.Split, on.Point, null, null, $"on road {closest.Road.Id} (it will be cut here)",
                            null, new SplitTarget(closest.Road.Id, on.T));
                }
            }
        }

        return free != null ? new SnapResult(SnapKind.Free, free.Value, null, null, null, null, null) : null;
    }

    static (float Distance, double T) SegmentDistancePx(Vector2 a, Vector2 b, Vector2 p)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        double t = len2 == 0f ? 0f : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0f, 1f);
        return (Vector2.Distance(p, new Vector2(a.X + (float)(t * dx), a.Y + (float)(t * dy))), t);
    }

    // ---- sketching -----------------------------------------------------------------------

    void Flash(string text) => _flash = text;

    Vector3 CornerFor(Vector3 clicked)
    {
        var tangent = _sketch!.Start.Tangent;
        if (tangent == null) return clicked;
        float along = MathF.Max(.5f, (clicked.X - _sketch.Start.Point.X) * tangent.Value.X + (clicked.Z - _sketch.Start.Point.Z) * tangent.Value.Z);
        return new Vector3(_sketch.Start.Point.X + tangent.Value.X * along, clicked.Y, _sketch.Start.Point.Z + tangent.Value.Z * along);
    }

    public void SketchClick(Point logical)
    {
        if (_session.Mode != EditorMode.WorldOverhaul) return;
        var snap = SnapAt(logical);
        if (snap == null) return;
        _flash = null;
        if (_sketch == null) { _sketch = new RoadSketch(snap, null); Rebuild(); return; }
        if (_roadTool == RoadTool.Curve && _sketch.Corner == null)
        {
            var clicked = snap.Kind == SnapKind.Free ? snap.Point : FreePoint(logical) ?? snap.Point;
            _sketch = _sketch with { Corner = CornerFor(clicked) };
            Rebuild();
            return;
        }
        if (RoadModel.JunctionKey(snap.Point) == RoadModel.JunctionKey(_sketch.Start.Point)) { Flash("The end must differ from the start"); Rebuild(); return; }
        CreateRoad(_sketch.Start, snap, _sketch.Corner);
    }

    void CreateRoad(SnapResult start, SnapResult end, Vector3? control)
    {
        // The next road continues from this one's end, along the direction that leaves it.
        var temp = new VehicleRoad(0, false, start.Point, end.Point, control, null, null, null, null,
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "", -1, -1, new RoadLines(null, null, null), Array.Empty<string>());
        var tangent = -RoadModel.TangentOut(temp, "end");
        _sketch = new RoadSketch(new SnapResult(SnapKind.Junction, end.Point, end.Bind, tangent, end.Label, RoadModel.JunctionKey(end.Point), null), null);

        var document = _session.Document;
        foreach (var snap in new[] { start, end })
        {
            if (snap.Split == null) continue;
            document = RoadModel.SplitInLines(document, snap.Split.RoadId, snap.Split.T, snap.Point).Document;
        }
        int id = RoadModel.NextId(RoadModel.RoadsFrom(document));
        var road = new VehicleRoad(id, _options.OneWay, start.Point, end.Point, control, start.Bind, end.Bind,
            _options.Width, _options.Speed, _options.Categories, Array.Empty<string>(), Array.Empty<string>(), "",
            -1, -1, new RoadLines(null, null, null), Array.Empty<string>());
        CommitRoads(RoadModel.AddRoad(document, road).Document, "Draw road", null);
        var drawn = RoadModel.RoadsFrom(_session.Document).FirstOrDefault(r => r.Id == id);
        if (drawn != null) Select(new RoadSelection(drawn, null));
        else Rebuild();
    }

    // ---- commit / move ----------------------------------------------------------------

    static bool SameText(BuildingDocument a, BuildingDocument b)
    {
        var la = a.Text.Texts; var lb = b.Text.Texts;
        if (la.Count != lb.Count) return false;
        for (int i = 0; i < la.Count; i++)
            if (!string.Equals(la[i], lb[i], StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>Applies a road document change, then cuts crossings and regenerates the graph block.</summary>
    void CommitRoads(BuildingDocument next, string label, string? coalesceKey)
    {
        var (final, _) = RoadsAnalysis.Commit(next);
        if (!SameText(final, _session.Document))
            _session.Apply(final, label, coalesceKey);
    }

    /// <summary>Applies an in-place coordinate rewrite without regenerating the graph (a drag or the wheel).</summary>
    void ApplyRoadMove(BuildingDocument next, string label, string coalesceKey)
    {
        if (!SameText(next, _session.Document))
            _session.Apply(next, label, coalesceKey);
    }

    void QueueRoadFlush()
    {
        StopRoadTimer();
        _roadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _roadTimer.Tick += OnRoadFlushTick;
        _roadTimer.Start();
    }

    void OnRoadFlushTick(object? sender, EventArgs e) => FlushRoadCommit();

    void StopRoadTimer()
    {
        if (_roadTimer == null) return;
        _roadTimer.Stop();
        _roadTimer = null;
    }

    /// <summary>Regenerates the graph block now (the 350 ms debounce the headless smoke tests never fire).</summary>
    public void FlushRoadCommit()
    {
        StopRoadTimer();
        var (next, changed) = RoadsAnalysis.Commit(_session.Document);
        if (changed) _session.Apply(next, "Update graph", null);
    }

    public void RegenerateGraph() => FlushRoadCommit();

    void RoadMove(Point logical)
    {
        _snap = SnapAt(logical);
        _cursor = _snap?.Point;
        Rebuild();
    }

    void MoveRoadDrag(Point logical)
    {
        if (_drag == null || _drag.RoadWhich == null) return;
        string which = _drag.RoadWhich;
        var road = _roads.FirstOrDefault(r => r.Id == ((RoadSelection)_drag.Selection).RoadId);
        if (road == null) return;
        var cursor = _viewport.PlanePoint(logical, _drag.Height);
        if (cursor == null) return;
        var anchor = which == "control" ? road.Control!.Value : (which == "end" ? road.End!.Value : road.Start!.Value);
        float x = SnapRules.DraggedValue(anchor.X + cursor.Value.X - _drag.Origin.X, anchor.X, SnapStep);
        float z = SnapRules.DraggedValue(anchor.Z + cursor.Value.Z - _drag.Origin.Y, anchor.Z, SnapStep);
        var point = new Vector3(x, _drag.Height, z);
        Binding? bind = null;
        if (which != "control")
        {
            var snap = SnapAt(logical, new SnapOptions(_drag.RoadKey, NoSplit: true));
            if (snap != null && snap.Kind != SnapKind.Free) { point = snap.Point; bind = snap.Bind; }
            _snap = snap != null && snap.Kind != SnapKind.Free ? snap : null;
        }
        if (point.X == anchor.X && point.Z == anchor.Z && !_drag.Moved) return;
        _drag.Moved = true;
        var document = _session.Document;
        if (which == "control")
            document = RoadModel.MovePointLine(document, road, "control", point, null, false);
        else
        {
            document = RoadModel.MoveJunction(document, _roads, _drag.RoadKey!, point, bind, false);
            _drag.RoadKey = RoadModel.JunctionKey(point);
        }
        ApplyRoadMove(document, "Move road", $"drag:road:{road.Id}:{_drag.Gesture}");
    }

    void LiftSelectedRoad(int direction)
    {
        var road = SelectedRoad;
        if (road == null || road.Start == null || road.End == null) return;
        float height = road.Start.Value.Y;
        float amount = SnapRules.NextElevation(height, direction, SnapStep) - height;
        if (MathF.Abs(amount) < 1e-9f) return;
        var document = _session.Document;
        document = RoadModel.MoveJunction(document, _roads, RoadModel.JunctionKey(road.Start.Value),
            new Vector3(road.Start.Value.X, road.Start.Value.Y + amount, road.Start.Value.Z), null, true);
        document = RoadModel.MoveJunction(document, _roads, RoadModel.JunctionKey(road.End.Value),
            new Vector3(road.End.Value.X, road.End.Value.Y + amount, road.End.Value.Z), null, true);
        if (road.Control is { } control)
            document = RoadModel.MovePointLine(document, road, "control",
                new Vector3(control.X, control.Y + amount, control.Z), null, false);
        ApplyRoadMove(document, "Lift road", $"wheel:road:{road.Id}");
        QueueRoadFlush();
    }

    // ---- road edits ---------------------------------------------------------------------

    public void CommitRoadRow(int roadId, RoadRowEdit edit)
    {
        var road = _roads.FirstOrDefault(r => r.Id == roadId);
        if (road == null) return;
        var document = _session.Document;
        if (edit.Start is { } start && road.Start != null && RoadModel.JunctionKey(start) != RoadModel.JunctionKey(road.Start.Value))
        {
            document = RoadModel.MoveJunction(document, _roads, RoadModel.JunctionKey(road.Start.Value), start, null, false);
            CommitRoads(document, "Move road end", null);
            document = _session.Document;
            road = _roads.FirstOrDefault(r => r.Id == roadId) ?? road;
        }
        if (edit.End is { } end && road.End != null && RoadModel.JunctionKey(end) != RoadModel.JunctionKey(road.End.Value))
        {
            document = RoadModel.MoveJunction(document, _roads, RoadModel.JunctionKey(road.End.Value), end, null, false);
            CommitRoads(document, "Move road end", null);
            document = _session.Document;
            road = _roads.FirstOrDefault(r => r.Id == roadId) ?? road;
        }
        if (edit.Corner is { } corner)
        {
            document = RoadModel.MovePointLine(document, road, "control", corner, null, false);
            CommitRoads(document, "Move road corner", null);
            document = _session.Document;
            road = _roads.FirstOrDefault(r => r.Id == roadId) ?? road;
        }
        if (edit.OneWay != null || edit.Width != null || edit.Speed != null || edit.Categories != null)
        {
            var updated = road with
            {
                OneWay = edit.OneWay ?? road.OneWay,
                Width = edit.Width ?? road.Width,
                Speed = edit.Speed ?? road.Speed,
                Categories = edit.Categories ?? road.Categories,
            };
            CommitRoads(RoadModel.UpdateRoad(document, updated), "Edit road", null);
        }
    }

    public void FlipSelectedRoad()
    {
        if (SelectedRoad is not { } road) return;
        var updated = road with { Start = road.End, End = road.Start, StartBind = road.EndBind, EndBind = road.StartBind };
        CommitRoads(RoadModel.UpdateRoad(_session.Document, updated), "Flip road", null);
    }

    public void StraightenSelectedRoad()
    {
        if (SelectedRoad is not { } road) return;
        CommitRoads(RoadModel.UpdateRoad(_session.Document, road with { Control = null }), "Straighten road", null);
    }

    public void RemoveSelectedRoad()
    {
        if (SelectedRoad is not { } road) return;
        Select(null);
        CommitRoads(RoadModel.RemoveRoad(_session.Document, road), "Remove road", null);
    }

    // ---- drawing ------------------------------------------------------------------------

    void AddRoads(OverlayBatch batch)
    {
        _roadScreenSegments.Clear();
        _roadScreenHandles.Clear();
        if (_session.Mode != EditorMode.WorldOverhaul || _undergroundView) return;
        var current = SelectedRoad;
        foreach (var road in _roads) AddRoad(batch, road, ReferenceEquals(road, current), false);
        foreach (var edge in _graph.Edges) AddLaneEdge(batch, edge);
        foreach (var node in _graph.Nodes) AddNode(batch, node);
        if (current != null) AddHandles(batch, current);
        if (_tool == ToolKind.PlaceRoad) { AddSketch(batch); AddSnap(batch); }
    }

    void AddRoad(OverlayBatch batch, VehicleRoad road, bool selected, bool preview)
    {
        var points = RoadModel.RoadPoints(road);
        if (points.Count == 0 || points.Any(p => !Finite(p))) return;
        bool invalid = !preview && (road.Issues.Count > 0 || HasError("road", road.Id));
        float width = (float)(road.Width ?? RoadModel.DefaultWidth);
        Vector4 fill = preview ? RoadPreviewFill : invalid ? RoadInvalidFill : selected ? RoadSelectedFill : RoadFill;
        Vector4 edge = preview ? RoadPreviewEdge : invalid ? LaneInvalid : selected ? SelectedRgb : RoadEdge;
        float half = width / 2f;
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1]; var b = points[i];
            float dx = b.X - a.X, dz = b.Z - a.Z, len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 1e-9f) len = 1f;
            float nx = -dz / len * half, nz = dx / len * half;
            var q0 = new Vector3(a.X - nx, a.Y + Lift, a.Z - nz);
            var q1 = new Vector3(a.X + nx, a.Y + Lift, a.Z + nz);
            var q2 = new Vector3(b.X + nx, b.Y + Lift, b.Z + nz);
            var q3 = new Vector3(b.X - nx, b.Y + Lift, b.Z - nz);
            batch.Quads.Add(new OverlayQuad(new[] { q0, q1, q2, q3 }, fill));
            batch.Lines.Add(new OverlayLine(q0, q3, edge));
            batch.Lines.Add(new OverlayLine(q1, q2, edge));
            if (preview) continue;
            var wa = LiftPoint(a); var wb = LiftPoint(b);
            var quad = new[] { q0, q1, q2, q3 };
            _roadScreenSegments.Add(new RoadScreenSegment(road, wa, wb,
                _viewport.ToScreen(wa), _viewport.ToScreen(wb), quad,
                quad.Select(q => _viewport.ToScreen(q)).ToArray()));
        }
    }

    void AddLaneEdge(OverlayBatch batch, GraphEdge edge)
    {
        var points = GraphModel.Polyline(_graph, edge);
        if (points.Count == 0 || points.Any(p => !Finite(p))) return;
        var color = HasError("edge", edge.Id) ? LaneInvalid : LaneColor;
        for (int i = 1; i < points.Count; i++)
            batch.Lines.Add(new OverlayLine(LiftPoint(points[i - 1]), LiftPoint(points[i]), color));
        foreach (var l in Chevrons(points, 1f, 7f))
            batch.Lines.Add(new OverlayLine(l.A, l.B, color));
    }

    static IEnumerable<(Vector3 A, Vector3 B)> Chevrons(IReadOnlyList<Vector3> points, float width, float spacing)
    {
        double total = PolylineLength(points);
        float size = MathF.Max(.35f, MathF.Min(1f, width * .3f));
        var result = new List<(Vector3, Vector3)>();
        if (total <= .5) return result;
        double start = total < spacing ? total / 2 : spacing / 2;
        for (double along = start; along < total; along += spacing)
        {
            var (point, direction) = PointAlong(points, along);
            float dx = direction.X, dz = direction.Z, flat = MathF.Sqrt(dx * dx + dz * dz);
            if (flat < 1e-9f) continue;
            float ux = dx / flat, uz = dz / flat, nx = -uz, nz = ux;
            var tip = new Vector3(point.X + ux * size * .6f, point.Y + Lift * 2f, point.Z + uz * size * .6f);
            result.Add((tip, new Vector3(tip.X - ux * size * 1.4f + nx * size * .8f, tip.Y, tip.Z - uz * size * 1.4f + nz * size * .8f)));
            result.Add((tip, new Vector3(tip.X - ux * size * 1.4f - nx * size * .8f, tip.Y, tip.Z - uz * size * 1.4f - nz * size * .8f)));
        }
        return result;
    }

    static void AddDiscFan(OverlayBatch batch, Vector3 point, float radius, float y, Vector4 color)
    {
        const int steps = 14;
        var centre = new Vector3(point.X, y, point.Z);
        for (int i = 0; i < steps; i++)
        {
            double a0 = i / (double)steps * Math.PI * 2, a1 = (i + 1) / (double)steps * Math.PI * 2;
            var p0 = new Vector3(point.X + (float)Math.Cos(a0) * radius, y, point.Z + (float)Math.Sin(a0) * radius);
            var p1 = new Vector3(point.X + (float)Math.Cos(a1) * radius, y, point.Z + (float)Math.Sin(a1) * radius);
            batch.Tris.Add(new OverlayTriangle(centre, p0, p1, color));
        }
    }

    static void AddDiscRing(OverlayBatch batch, Vector3 point, float radius, float y, Vector4 color)
    {
        const int steps = 14;
        for (int i = 0; i < steps; i++)
        {
            double a0 = i / (double)steps * Math.PI * 2, a1 = (i + 1) / (double)steps * Math.PI * 2;
            var p0 = new Vector3(point.X + (float)Math.Cos(a0) * radius, y, point.Z + (float)Math.Sin(a0) * radius);
            var p1 = new Vector3(point.X + (float)Math.Cos(a1) * radius, y, point.Z + (float)Math.Sin(a1) * radius);
            batch.Lines.Add(new OverlayLine(p0, p1, color));
        }
    }

    void AddNode(OverlayBatch batch, GraphNode node)
    {
        var p = node.Position;
        if (!Finite(p)) return;
        bool invalid = HasError("node", node.Id);
        Vector4 color = invalid ? LaneInvalid : RoleColors.TryGetValue(node.Role, out var c) ? c : RoleColors[NodeRole.Lane];
        float radius = RoleRadii.TryGetValue(node.Role, out var r) ? r : .32f;
        float y = p.Y + Lift * 2f;
        AddDiscFan(batch, p, radius, y, color);
        if (IsBound(node.Role))
            AddDiscRing(batch, p, radius * 1.6f, y, new Vector4(color.X, color.Y, color.Z, .9f));
        if (MathF.Abs(p.Y) > .001f && node.Role != NodeRole.Lane)
            batch.Lines.Add(new OverlayLine(new Vector3(p.X, 0f, p.Z), new Vector3(p.X, p.Y, p.Z), new Vector4(color.X, color.Y, color.Z, .5f)));
    }

    static bool IsBound(NodeRole role) => role is NodeRole.PortIn or NodeRole.PortOut or NodeRole.Station or NodeRole.Parking;

    void AddHandles(OverlayBatch batch, VehicleRoad road)
    {
        float size = MathF.Max(.25f, MathF.Min(1.4f, _viewport.Camera.Distance * .012f));
        foreach (var which in new[] { "start", "end" })
        {
            var point = which == "start" ? road.Start!.Value : road.End!.Value;
            var world = new Vector3(point.X, point.Y + Lift * 2f, point.Z);
            batch.Handles.Add(new OverlayHandle(world, size, SelectedRgb, HandleShape.Square));
            _roadScreenHandles.Add(new RoadScreenHandle(road, which, world, _viewport.ToScreen(world)));
        }
        if (road.Control is { } control)
        {
            var world = new Vector3(control.X, control.Y + Lift * 2f, control.Z);
            batch.Handles.Add(new OverlayHandle(world, size * 1.3f, TurnColor, HandleShape.Diamond));
            _roadScreenHandles.Add(new RoadScreenHandle(road, "control", world, _viewport.ToScreen(world)));
            batch.Lines.Add(new OverlayLine(LiftPoint(road.Start!.Value), world, GuideColor));
            batch.Lines.Add(new OverlayLine(LiftPoint(road.End!.Value), world, GuideColor));
        }
    }

    void AddSketch(OverlayBatch batch)
    {
        if (_sketch == null || _cursor == null) return;
        var sketch = _sketch;
        var end = _cursor.Value;
        var control = _roadTool == RoadTool.Curve ? sketch.Corner : null;
        var preview = new VehicleRoad(0, false, sketch.Start.Point, end, control, null, null, _options.Width, null,
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "", -1, -1, new RoadLines(null, null, null), Array.Empty<string>());
        if (GroundDistance(sketch.Start.Point, end) > .05f)
            AddRoad(batch, preview, false, true);
        if (_roadTool == RoadTool.Curve && sketch.Corner is { } corner)
        {
            batch.Lines.Add(new OverlayLine(LiftPoint(sketch.Start.Point), LiftPoint(corner), GuideColor));
            batch.Lines.Add(new OverlayLine(LiftPoint(corner), LiftPoint(end), GuideColor));
        }
    }

    void AddSnap(OverlayBatch batch)
    {
        if (_snap == null || _snap.Kind == SnapKind.Free || (_sketch == null && _tool != ToolKind.PlaceRoad)) return;
        AddDiscRing(batch, _snap.Point, 1.1f, _snap.Point.Y + Lift * 3f, SnapColor);
    }

    // ---- road hit testing ---------------------------------------------------------------

    SpatialSelection? HitTestRoad(Point logical)
    {
        if (_session.Mode != EditorMode.WorldOverhaul) return null;
        var pointer = Pointer(logical);
        foreach (var h in _roadScreenHandles)
        {
            if (h.Screen is not { } sp || Vector2.Distance(sp, pointer) > RoadHandleHitPx) continue;
            if (_viewport.Occluded(logical, h.World)) continue;
            return new RoadSelection(h.Road, h.Which);
        }
        var current = SelectedRoad;
        foreach (var seg in _roadScreenSegments.OrderByDescending(s => ReferenceEquals(s.Road, current)))
        {
            if (seg.A is not { } a || seg.B is not { } b || seg.QuadScreen.Any(s => s == null)) continue;
            if (!PointInPolygon(pointer, seg.QuadScreen.Select(s => s!.Value).ToArray())) continue;
            var hit = SegmentDistancePx(a, b, pointer);
            var world = RoadModel.Lerp(seg.Wa, seg.Wb, hit.T);
            if (_viewport.Occluded(logical, world)) continue;
            return new RoadSelection(seg.Road, null);
        }
        return null;
    }

    // ---- labels and HUD -----------------------------------------------------------------

    static string RoadTitle(VehicleRoad road)
    {
        double length = road.Start != null && road.End != null ? RoadModel.RoadLength(road) : 0;
        double rise = road.Start != null && road.End != null ? road.End.Value.Y - road.Start.Value.Y : 0;
        return $"R{road.Id} · {length.ToString("F1", CultureInfo.InvariantCulture)} m" +
            (Math.Abs(rise) > .01 ? $" · rise {(rise > 0 ? "+" : "")}{rise.ToString("F1", CultureInfo.InvariantCulture)} m" : "") +
            (road.OneWay ? " · one-way" : "") +
            (road.Control != null ? " · curve" : "");
    }

    string RoadHudText()
    {
        if (_flash != null) return _flash;
        string snap = _snap?.Label != null ? $" · {_snap.Label}" : "";
        if (_sketch == null) return $"Click the start{snap} · wheel changes the height · Escape returns to Select";
        if (_roadTool == RoadTool.Curve && _sketch.Corner == null)
            return $"Click the corner the road bends around{(_sketch.Start.Tangent != null ? " (kept on the road's direction)" : "")} · Backspace or Escape cancels";
        return $"Click the end{snap} · {(_roadTool == RoadTool.Curve ? "Backspace drops the corner" : "Backspace cancels")} · Escape stops";
    }
}
