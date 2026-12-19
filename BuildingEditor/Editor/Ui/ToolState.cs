using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Platform;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The tool the viewport is in: pick/drag, or placing a connection/assembly/marker/road.</summary>
public enum ToolKind { Select, PlaceConnection, PlaceAssembly, PlaceMarker, PlaceRoad }

/// <summary>A spatial object selected in the viewport, identified by the line of its head directive.</summary>
public abstract record SpatialSelection(int DirectiveLine);

public sealed record MarkerSelection(Marker Marker, int? Handle) : SpatialSelection(Marker.Line);

public sealed record ConnectionSelection(Connection Connection) : SpatialSelection(Connection.DirectiveLine);

public sealed record AssemblySelection(Assembly Assembly, int? Handle) : SpatialSelection(Assembly.DirectiveLine);

/// <summary>A selected vehicle road and the handle being dragged ("start", "end", "control" or null).</summary>
public sealed record RoadSelection(VehicleRoad Road, string? Handle) : SpatialSelection(Road.Line)
{
    public int RoadId => Road.Id;
}

/// <summary>
/// The one placement / selection / drag state over the viewport: derives markers, connections and
/// assemblies from the session document, rebuilds the overlay batch, and consumes pointer, wheel
/// and key input before the camera. Placement, drag and edit all apply through
/// <see cref="EditorSession.Apply"/> so everything is undoable.
/// </summary>
public sealed partial class ToolState : IViewportInputHandler
{
    const float HandleHitPx = 10f;
    const float BodyHitPx = 7f;
    const float AssemblyHandleHitPx = 12f;
    const float DecalLift = 0.025f;
    const float HandleLift = 0.02f;

    static readonly Vector4 White = new(1f, 1f, 1f, 1f);
    static readonly Vector4 SelectedRgb = new(.86f, .94f, .28f, 1f);
    static readonly Vector4 MeshHighlightColor = new(0.784f, 0.851f, 0.541f, 1f);
    static readonly Vector4 InvalidRgb = new(1f, .16f, .10f, 1f);
    static readonly Vector4 PreviewTint = new(.86f, .94f, .28f, 2.2f);
    static readonly Vector4 TurnColor = new(1f, .62f, .25f, .95f);
    static readonly Vector4 StopColor = new(.90f, .96f, .34f, .95f);
    static readonly Vector4 HandleColor = new(.86f, .94f, .28f, 1f);
    static readonly Vector4 RailLinkColor = new(.42f, .23f, .08f, 1f);
    static readonly Vector4 RailLinkInvalid = new(1f, .05f, .025f, 1f);
    static readonly Vector4 RailLinkPlacementValid = new(.58f, .31f, .08f, 1f);
    static readonly Vector2[] BayUvs = [new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f)];
    static readonly Directive DummyDirective = new(0, "", "", Array.Empty<string>(), "", -1, -1, Array.Empty<DirectiveBlockLine>(), "");

    static readonly Dictionary<string, Vector4> Tints = new()
    {
        ["station"] = new(.40f, .92f, 1f, 2.2f),
        ["parking"] = new(.58f, 1f, .62f, 2.2f),
        ["airplane"] = new(.88f, .74f, 1f, 2.2f),
        ["heliport"] = new(1f, .64f, .94f, 2.2f),
    };

    sealed class DragState
    {
        public required SpatialSelection Selection;
        public int Gesture;
        public Vector2 Origin;
        public Vector2 StartA;
        public Vector2 StartB;
        public IReadOnlyList<Vector3> Points = Array.Empty<Vector3>();
        public float Height;
        public bool Moved;
        public string? RoadWhich;
        public string? RoadKey;
    }

    readonly EditorSession _session;
    readonly BuildingViewport _viewport;
    readonly ViewportOverlay _overlay;
    readonly Dictionary<string, OverlayTexture> _icons = new();
    readonly Dictionary<string, OverlayTexture> _bays = new();

    IReadOnlyList<Marker> _markers = Array.Empty<Marker>();
    IReadOnlyList<Connection> _connections = Array.Empty<Connection>();
    IReadOnlyList<Assembly> _assemblies = Array.Empty<Assembly>();
    SpatialSelection? _selection;
    ToolKind _tool = ToolKind.Select;
    string? _armedKey;
    string? _armedName;
    TokenSpec? _armedSpec;
    SpatialSpec? _armedSpatial;
    readonly List<Vector3> _pendingPoints = [];
    Vector3? _pointerWorld;
    DragState? _drag;
    int _gestureId;
    bool _undergroundView;
    bool _connectUnderground;
    bool _showEffects = true;
    WorkspaceMode _workspace;

    public ToolState(EditorSession session, BuildingViewport viewport, ViewportOverlay overlay,
        WorkspaceMode workspace = WorkspaceMode.Building)
    {
        _session = session;
        _viewport = viewport;
        _overlay = overlay;
        _workspace = workspace;
        _session.Changed += OnSessionChanged;
        Refresh();
    }

    public IReadOnlyList<Marker> Markers => _markers;
    public IReadOnlyList<Connection> Connections => _connections;
    public IReadOnlyList<Assembly> Assemblies => _assemblies;

    public SpatialSelection? Selection => _selection;
    public ToolKind Tool => _tool;
    public string? ArmedKey => _armedKey;

    public bool UndergroundView
    {
        get => _undergroundView;
        set { if (_undergroundView == value) return; _undergroundView = value; RefreshVisibility(); }
    }

    public bool ConnectUnderground
    {
        get => _connectUnderground;
        set { if (_connectUnderground == value) return; _connectUnderground = value; RefreshVisibility(); }
    }

    /// <summary>Whether the particle preview shows. False hides markers whose
    /// spatial style is "particle" from the overlay, the world labels and hit-testing; they stay in
    /// the Outline and Inspector. Default true.</summary>
    public bool ShowEffects
    {
        get => _showEffects;
        set { if (_showEffects == value) return; _showEffects = value; RefreshVisibility(); }
    }

    public float SnapStep { get; set; }
    public float PlacementElevation { get; set; }

    /// <summary>Mesh mode: while true, a left press returns false so the viewport picks meshes
    /// (and orbits on empty space) instead of hit-testing spatial objects; the right press keeps
    /// its cancel behaviour.</summary>
    public bool MeshMode => _workspace == WorkspaceMode.Mesh;

    internal void SetWorkspace(WorkspaceMode mode)
    {
        CancelTool();
        _workspace = mode;
        RefreshVisibility();
    }

    /// <summary>The bounding box and axis-size labels drawn for the selected mesh, or null.</summary>
    public (Bounds3 Box, string[] Labels)? MeshHighlight { get; set; }

    /// <summary>Re-renders the overlay and world labels after <see cref="MeshHighlight"/> changed.</summary>
    public void RefreshMeshHighlight() => Rebuild();

    /// <summary>Bay copy spacing by style; the copy spacing defaults to the marker's width.</summary>
    public IDictionary<string, float> SpacingByStyle { get; } = new Dictionary<string, float>();

    /// <summary>Raised on the UI thread when selection, tool, hover or geometry changed.</summary>
    public event Action? Changed;

    void OnSessionChanged() => Refresh();

    // ---- arming --------------------------------------------------------------------------

    public void ArmConnection(string type)
    {
        if (_workspace != WorkspaceMode.Connections) return;
        LeaveRoadTool();
        _tool = ToolKind.PlaceConnection;
        _armedKey = type.ToUpperInvariant();
        _armedName = null; _armedSpec = null; _armedSpatial = null;
        _pendingPoints.Clear();
        PlacementElevation = 0f;
        _drag = null;
        Select(null);
    }

    public void ArmAssembly(string typeKey)
    {
        if (!CanEditSurfaces) return;
        LeaveRoadTool();
        _tool = ToolKind.PlaceAssembly;
        _armedKey = typeKey;
        _armedName = null; _armedSpec = null; _armedSpatial = null;
        _pendingPoints.Clear();
        PlacementElevation = 0f;
        _drag = null;
        Select(null);
    }

    public void ArmMarker(string token)
    {
        string name = token.ToUpperInvariant();
        var spec = _session.Schema.Token(name);
        var spatial = spec != null ? SpatialSpec.From(spec.Spatial) : null;
        if (spec == null || spatial == null || !MarkerInWorkspace(spec, spatial.Style)) return;
        LeaveRoadTool();
        _tool = ToolKind.PlaceMarker;
        _armedKey = name;
        _armedName = name;
        _armedSpec = spec;
        _armedSpatial = spatial;
        _pendingPoints.Clear();
        PlacementElevation = 0f;
        _drag = null;
        Select(null);
    }

    public void Disarm()
    {
        CancelTool();
        Select(null);
    }

    /// <summary>Cancels an armed tool, pending points, a drag and the road tool without touching the
    /// directive selection: a workspace mode switch uses this so a user who selects a directive and
    /// presses "Edit ini" keeps the caret on it (the Inspector keeps showing it in Building mode).</summary>
    public void CancelTool()
    {
        if (_gizmoDrag != null) CancelGizmoDrag();
        _tool = ToolKind.Select;
        _armedKey = null; _armedName = null; _armedSpec = null; _armedSpatial = null;
        _pendingPoints.Clear();
        PlacementElevation = 0f;
        _drag = null;
        _pointerWorld = null;
        LeaveRoadTool();
    }

    // ---- refresh and selection ----------------------------------------------------------

    /// <summary>
    /// Re-derives the markers, connections and assemblies from <see cref="EditorSession.Document"/>
    /// and rebuilds the overlay. The selection is kept by directive line when it still resolves.
    /// </summary>
    public void Refresh()
    {
        var document = _session.Document;
        var bounds = _viewport.SceneBounds;
        _connections = ConnectionModel.Parse(document.Text.Texts);
        _assemblies = AssemblyModel.Parse(document.Text.Texts);
        _markers = MarkerModel.MarkersFrom(document, bounds.IsEmpty ? null : bounds, AssemblyModel.BuiltInLines(_connections, _assemblies));
        DeriveRoads(document);
        RefreshVisibility();
    }

    // Keep the text/outline selection, but never let the wheel or Delete act on a hidden guide.
    void RefreshVisibility()
    {
        if (!CanEditSurfaces && (_tool == ToolKind.PlaceAssembly ||
            IsSurfaceGuide(_armedName) || IsSurfaceSelection(_drag?.Selection)))
            CancelTool();
        var selected = _session.Selected;
        _selection = selected != null ? ResolveSelection(selected.Line) : null;
        Rebuild();
    }

    public void Select(SpatialSelection? selection)
    {
        if (!CanEditSurfaces && IsSurfaceSelection(selection)) return;
        _selection = selection;
        var dir = selection != null ? _session.Document.At(selection.DirectiveLine) : null;
        bool same = ReferenceEquals(_session.Selected, dir);
        _session.Selected = dir;
        if (same) Rebuild();
    }

    /// <summary>Selects the spatial object whose directive spans <paramref name="line"/>, mirroring to
    /// <see cref="EditorSession.Selected"/>. Returns false when nothing spatial is there.</summary>
    public bool SelectByLine(int line)
    {
        var resolved = ResolveSelection(line);
        if (resolved == null) return false;
        Select(resolved);
        return true;
    }

    SpatialSelection? ResolveSelection(int line)
    {
        if (RoadsVisible)
            foreach (var r in _roads) if (r.Line == line) return new RoadSelection(r, null);
        foreach (var m in _markers) if (m.Line == line && MarkerVisible(m)) return new MarkerSelection(m, null);
        foreach (var c in _connections) if (c.DirectiveLine == line && ConnectionVisible(c)) return new ConnectionSelection(c);
        if (CanEditSurfaces)
            foreach (var a in _assemblies)
                if (a.DirectiveLine == line || a.SecondDirectiveLine == line) return new AssemblySelection(a, null);
        return null;
    }

    void Rebuild()
    {
        RebuildOverlay();
        _overlay.Hud = HudText;
        _overlay.SetWorldLabels(BuildLabels());
        _viewport.RequestNextFrameRendering();
        Changed?.Invoke();
    }

    // ---- overlay building ----------------------------------------------------------------

    readonly HashSet<string> _missingIcons = new();
    readonly HashSet<string> _missingBays = new();

    // Paved strips and squares remain part of the site. Their handles and the worker
    // and footprint guides are editing aids for the Connections workspace only.
    bool CanEditSurfaces => _workspace == WorkspaceMode.Connections && !UndergroundView;

    static bool IsSurfaceGuide(string? token) => token is "$CONNECTIONS_SPACE" or "$WORKER_RENDERING_AREA"
        or "$WORKER_RENDERING_LINE" or "$WORKER_RENDERING_LINE_NEW";

    static bool IsSurfaceSelection(SpatialSelection? selection) =>
        selection is AssemblySelection || selection is MarkerSelection m && IsSurfaceGuide(m.Marker.UpperName);

    // Entry and detour points are filed under connections in the schema but belong to vehicle routes.
    bool MarkerInWorkspace(TokenSpec spec, string style)
    {
        if (IsSurfaceGuide(spec.Token)) return CanEditSurfaces;
        if (spec.Category == "stations" || style is "station" or "entry" or "detour")
            return _workspace == WorkspaceMode.Routing;
        return spec.Category != "connections" || _workspace == WorkspaceMode.Connections;
    }

    bool MarkerVisible(Marker marker) =>
        !UndergroundView && MarkerInWorkspace(marker.Spec, marker.Style) &&
        (ShowEffects || !string.Equals(marker.Style, "particle", StringComparison.OrdinalIgnoreCase));

    bool ConnectionVisible(Connection c) =>
        _workspace == WorkspaceMode.Connections &&
        ConnectionModel.VisibleForMode(c, UndergroundView, ConnectUnderground, _viewport.UndergroundScene?.Bounds);

    Bounds3? PlacementBounds()
    {
        if (ConnectUnderground) return _viewport.UndergroundScene?.Bounds;
        var b = _viewport.SceneBounds;
        return b.IsEmpty ? null : b;
    }

    void RebuildOverlay()
    {
        var batch = new OverlayBatch();
        float handleSize = MathF.Max(0.2f, MathF.Min(2f, _viewport.Camera.Distance * 0.014f));

        if (!UndergroundView)
        {
            foreach (var asm in _assemblies)
            {
                bool selected = CanEditSurfaces && _selection is AssemblySelection a && a.Assembly.Id == asm.Id;
                var color = asm.Color;
                if (selected)
                    color = new Vector4(MathF.Min(1f, color.X + 0.28f), MathF.Min(1f, color.Y + 0.28f),
                        MathF.Min(1f, color.Z + 0.12f), MathF.Min(1f, color.W + 0.12f));
                batch.Ground.Add(new OverlayQuad(AssemblyModel.WorldQuad(asm), color));
                if (selected)
                    foreach (var h in AssemblyModel.Handles(asm))
                        batch.Handles.Add(new OverlayHandle(h, 0.65f, HandleColor, HandleShape.Square));
            }
        }

        foreach (var conn in _connections)
        {
            if (!ConnectionVisible(conn)) continue;
            AddConnectionDecal(batch, conn, _selection is ConnectionSelection cs && cs.Connection.Id == conn.Id);
        }
        AddRailLinks(batch);

        if (!UndergroundView)
        {
            foreach (var marker in _markers)
            {
                if (!MarkerVisible(marker)) continue;
                AddMarker(batch, marker, _selection is MarkerSelection ms && ms.Marker.Line == marker.Line, false, handleSize);
            }
        }

        if (_tool == ToolKind.PlaceMarker) AddMarkerPreview(batch, handleSize);
        else if (_tool == ToolKind.PlaceConnection) AddConnectionPreview(batch);
        else if (_tool == ToolKind.PlaceAssembly) AddAssemblyPreview(batch);

        AddRoads(batch);
        AddMeshHighlight(batch);
        AddGizmo(batch);
        _viewport.Overlay = batch;
    }

    void AddMeshHighlight(OverlayBatch batch)
    {
        if (MeshHighlight is not { } highlight) return;
        var b = highlight.Box;
        var c0 = new Vector3(b.Min.X, b.Min.Y, b.Min.Z);
        var c1 = new Vector3(b.Max.X, b.Min.Y, b.Min.Z);
        var c2 = new Vector3(b.Max.X, b.Min.Y, b.Max.Z);
        var c3 = new Vector3(b.Min.X, b.Min.Y, b.Max.Z);
        var c4 = new Vector3(b.Min.X, b.Max.Y, b.Min.Z);
        var c5 = new Vector3(b.Max.X, b.Max.Y, b.Min.Z);
        var c6 = new Vector3(b.Max.X, b.Max.Y, b.Max.Z);
        var c7 = new Vector3(b.Min.X, b.Max.Y, b.Max.Z);
        foreach (var (a, end) in new (Vector3 A, Vector3 B)[]
        {
            (c0, c1), (c1, c2), (c2, c3), (c3, c0),
            (c4, c5), (c5, c6), (c6, c7), (c7, c4),
            (c0, c4), (c1, c5), (c2, c6), (c3, c7),
        })
            batch.Lines.Add(new OverlayLine(a, end, MeshHighlightColor));
    }

    void AddConnectionDecal(OverlayBatch batch, Connection conn, bool selected)
    {
        var icon = ConnectionIcon(conn.Icon);
        if (icon == null) return;
        var quad = DecalQuad(conn.Front, conn.Back, ConnectionModel.DecalSize(conn));
        if (quad.Length == 0) return;
        var color = selected ? SelectedRgb : conn.Valid ? White : InvalidRgb;
        batch.Quads.Add(new OverlayQuad(quad, color, icon, White, conn.Type == "RAIL_ALLOWPASS_INPUT"));
    }

    void AddRailLinks(OverlayBatch batch)
    {
        var seen = new HashSet<string>();
        foreach (var conn in _connections)
        {
            if (!ConnectionModel.IsRail(conn.Type) || conn.PairId == null || seen.Contains(conn.PairId)) continue;
            if (!ConnectionVisible(conn)) continue;
            var partner = _connections.FirstOrDefault(c => c.Id != conn.Id && c.PairId == conn.PairId);
            if (partner == null || !ConnectionVisible(partner)) continue;
            seen.Add(conn.PairId);
            var color = (!conn.Valid || !partner.Valid) ? RailLinkInvalid : RailLinkColor;
            batch.Lines.Add(new OverlayLine(
                new Vector3(conn.Back.X, conn.Back.Y + 0.06f, conn.Back.Z),
                new Vector3(partner.Back.X, partner.Back.Y + 0.06f, partner.Back.Z), color));
        }
    }

    void AddMarker(OverlayBatch batch, Marker marker, bool selected, bool preview, float handleSize)
    {
        var geom = MarkerModel.Geometry(marker, selected);
        bool gameMarked = MarkerModel.IsGameMarked(marker.Style);
        var texture = marker.Kind == SpatialKind.Segment && gameMarked ? BayTexture(marker.Style) : null;
        Vector4 fill = texture != null ? OutlineColor(marker, selected, preview) : MarkerColor(marker, selected, preview);
        Vector4 edge = new(fill.X, fill.Y, fill.Z, MathF.Min(1f, fill.W + 0.45f));

        for (int i = 0; i < geom.Quads.Count; i++)
        {
            var quad = geom.Quads[i];
            if (texture != null && i == 0)
            {
                var tint = preview ? PreviewTint : (Tints.TryGetValue(marker.Style, out var t) ? t : new Vector4(1f, 1f, 1f, 2f));
                batch.Quads.Add(new OverlayQuad(quad, fill, texture, tint, false, true, BayUvs));
            }
            else
            {
                batch.Quads.Add(new OverlayQuad(quad, fill, null, null, false, true));
            }
        }
        foreach (var tri in geom.Tris) batch.Tris.Add(new OverlayTriangle(tri[0], tri[1], tri[2], fill));
        foreach (var line in geom.Lines) batch.Lines.Add(new OverlayLine(line.A, line.B, edge));

        if (selected || preview)
        {
            bool turnBay = marker.Kind == SpatialKind.Segment && MarkerModel.HasTurnPoint(marker.Style);
            for (int i = 0; i < geom.Handles.Count; i++)
            {
                var h = geom.Handles[i];
                var point = new Vector3(h.X, h.Y + HandleLift, h.Z);
                if (turnBay && i == 1)
                    batch.Handles.Add(new OverlayHandle(point, handleSize, TurnColor, HandleShape.TurnPoint));
                else
                    batch.Handles.Add(new OverlayHandle(point, handleSize, StopColor, HandleShape.Square));
            }
        }
    }

    Vector4 MarkerColor(Marker marker, bool selected, bool preview)
    {
        var baseColor = MarkerModel.ColorOf(marker.Style);
        bool plane = marker.Kind == SpatialKind.Plane;
        float alpha = plane ? 0.13f : baseColor.W;
        float lift = plane ? 0.10f : 0.26f;
        Vector4? tint = preview ? MarkerModel.Preview : !marker.Valid ? MarkerModel.Invalid : selected ? MarkerModel.Selected : null;
        if (tint == null) return new Vector4(baseColor.X, baseColor.Y, baseColor.Z, alpha);
        return new Vector4(tint.Value.X, tint.Value.Y, tint.Value.Z, MathF.Min(tint.Value.W, alpha + lift));
    }

    Vector4 OutlineColor(Marker marker, bool selected, bool preview)
    {
        var tint = Tints.TryGetValue(marker.Style, out var t) ? t : White;
        Vector4? swap = preview ? MarkerModel.Preview : !marker.Valid ? MarkerModel.Invalid : selected ? MarkerModel.Selected : null;
        return swap != null
            ? new Vector4(swap.Value.X, swap.Value.Y, swap.Value.Z, 0.85f)
            : new Vector4(tint.X, tint.Y, tint.Z, 0.55f);
    }

    static Vector3[] DecalQuad(Vector3 front, Vector3 back, float size)
    {
        float dx = front.X - back.X, dy = front.Y - back.Y, dz = front.Z - back.Z;
        float length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 0.001f) return [];
        float scale = size / length;
        var right = new Vector3(-dz / length, 0f, dx / length);
        float half = size * 0.5f;
        var outside = new Vector3(front.X + dx * scale, front.Y + dy * scale, front.Z + dz * scale);
        Vector3 C(Vector3 p, float s) => new(p.X + right.X * half * s, p.Y + DecalLift, p.Z + right.Z * half * s);
        return [C(front, -1f), C(front, 1f), C(outside, 1f), C(outside, -1f)];
    }

    Vector3 CentreOfPlane(float height)
    {
        var b = _viewport.SceneBounds;
        return b.IsEmpty ? new Vector3(0f, height, 0f) : new Vector3((b.Min.X + b.Max.X) / 2f, height, (b.Min.Z + b.Max.Z) / 2f);
    }

    void AddMarkerPreview(OverlayBatch batch, float handleSize)
    {
        var spec = _armedSpec; var spatial = _armedSpatial;
        if (spec == null || spatial == null) return;
        var kind = spatial.Kind;
        var sceneBounds = _viewport.SceneBounds;
        RectExtent? extent = kind == SpatialKind.Plane
            ? (sceneBounds.IsEmpty ? new RectExtent(-10f, -10f, 10f, 10f)
                : new RectExtent(sceneBounds.Min.X, sceneBounds.Min.Z, sceneBounds.Max.X, sceneBounds.Max.Z))
            : null;

        var points = new List<Vector3>(_pendingPoints);
        if (kind == SpatialKind.Plane) points.Add(CentreOfPlane(PlacementElevation));
        else if (_pointerWorld != null) points.Add(_pointerWorld.Value);
        if (points.Count == 0) return;
        int needed = kind switch
        {
            SpatialKind.Point or SpatialKind.Box or SpatialKind.Plane => 1,
            SpatialKind.Segment or SpatialKind.Rect => 2,
            _ => points.Count,
        };
        while (points.Count < needed) points.Add(points[^1]);
        if (kind != SpatialKind.Polyline && points.Count > needed) points = points.Take(needed).ToList();

        var marker = new Marker("__preview__", _armedName!, _armedName!, spec.Label, 0, -1, -1,
            kind, spatial.Style, MarkerModel.SegmentWidth(_armedName!, spatial.Style), 0f, null, extent, points,
            DummyDirective, spec, spatial, true);
        AddMarker(batch, marker, false, true, handleSize);
    }

    static Connection PreviewConnection(string type, Vector3 front, Vector3 back, string id) =>
        new(id, $"$CONNECTION_{type}", type, front, back, -1, -1, -1, ConnectionModel.IconOf(type), true, null, true, null);

    static (Vector3 Front, Vector3 Back) OppositePair(Boundary edge, float length, Bounds3 bounds)
    {
        bool alongX = MathF.Abs(edge.Out.X) > 0.5f;
        var oppositeAnchor = alongX
            ? new Vector3(edge.Out.X < 0f ? bounds.Max.X : bounds.Min.X, edge.Anchor.Y, edge.Anchor.Z)
            : new Vector3(edge.Anchor.X, edge.Anchor.Y, edge.Out.Z < 0f ? bounds.Max.Z : bounds.Min.Z);
        return ConnectionModel.ForEdge(new Boundary(0f, oppositeAnchor, -edge.Out), length);
    }

    void AddConnectionPreview(OverlayBatch batch)
    {
        if (_armedKey == null) return;
        string type = _armedKey;
        var bounds = PlacementBounds();
        if (bounds == null || bounds.Value.IsEmpty || _pointerWorld == null) return;
        var point = SnapRules.PlacementPoint(_pointerWorld.Value, SnapStep);
        point = new Vector3(point.X, ConnectionModel.ClampElevation(point.Y, ConnectUnderground, bounds), point.Z);
        var edge = ConnectionModel.NearestBoundary(bounds, point, point.Y);
        if (edge == null) return;
        float length = ConnectionModel.MedianLength(_connections, type);

        if (ConnectionModel.IsRail(type))
        {
            var first = ConnectionModel.ForEdge(edge.Value, length);
            var second = OppositePair(edge.Value, length, bounds.Value);
            var firstConn = PreviewConnection(type, first.Front, first.Back, "placement-preview");
            var secondConn = PreviewConnection(type, second.Front, second.Back, "placement-preview-pair");
            bool valid = ConnectionModel.RailPairValid(firstConn, secondConn, _connections);
            AddConnectionDecal(batch, firstConn with { Valid = valid }, false);
            AddConnectionDecal(batch, secondConn with { Valid = valid }, false);
            AddRailPlacementLink(batch, firstConn.Back, secondConn.Back, !valid);
        }
        else
        {
            var (front, back) = ConnectionModel.ForEdge(edge.Value, length);
            var conn = PreviewConnection(type, front, back, "placement-preview");
            AddConnectionDecal(batch, conn with { Valid = ConnectionModel.SpacingValid(conn, _connections) }, false);
        }
    }

    void AddRailPlacementLink(OverlayBatch batch, Vector3 a, Vector3 b, bool invalid)
    {
        float dx = b.X - a.X, dz = b.Z - a.Z, length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 0.001f) return;
        float half = 0.28f;
        float rx = -dz / length * half, rz = dx / length * half;
        float y = MathF.Max(a.Y, b.Y) + 0.38f;
        var corners = new[]
        {
            new Vector3(a.X - rx, y, a.Z - rz), new Vector3(a.X + rx, y, a.Z + rz),
            new Vector3(b.X + rx, y, b.Z + rz), new Vector3(b.X - rx, y, b.Z - rz),
        };
        batch.Ground.Add(new OverlayQuad(corners, invalid ? RailLinkInvalid : RailLinkPlacementValid));
    }

    void AddAssemblyPreview(OverlayBatch batch)
    {
        if (_armedKey == null) return;
        var type = AssemblyModel.TypeOf(_armedKey);
        if (type == null || _pendingPoints.Count == 0 || _pointerWorld == null) return;
        var start = new Vector2(_pendingPoints[0].X, _pendingPoints[0].Z);
        var cur = new Vector2(_pointerWorld.Value.X, _pointerWorld.Value.Z);
        var preview = new Assembly("__preview__", type.Key, type.Kind, _pendingPoints[0].Y, start, cur, -1, null, -1, -1, null, type.Width, type.Color);
        batch.Ground.Add(new OverlayQuad(AssemblyModel.WorldQuad(preview), type.Color));
    }

    // ---- icon and texture loading --------------------------------------------------------

    OverlayTexture? ConnectionIcon(string? name) => name == null ? null : LoadIcon("connections/" + name, name);

    OverlayTexture? AssemblyIcon(string? name) => name == null ? null : LoadIcon("assembly/" + name, name);

    OverlayTexture? LoadIcon(string path, string name)
    {
        if (_icons.TryGetValue(name, out var cached)) return cached;
        if (_missingIcons.Contains(name)) return null;
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://WorldOverhaul.BuildingEditor/assets/icons/{path}"));
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var texture = OverlayTexture.FromImage(PngImage.Decode(ms.ToArray(), name), name);
            _icons[name] = texture;
            return texture;
        }
        catch (Exception)
        {
            _missingIcons.Add(name);
            return null;
        }
    }

    OverlayTexture? BayTexture(string style)
    {
        string? file = MarkerModel.BayTexture(style);
        if (file == null) return null;
        if (_bays.TryGetValue(file, out var cached)) return cached;
        if (_missingBays.Contains(file)) return null;
        try
        {
            string path = Path.Combine(_session.GameRoot, "media_soviet", "paths", file);
            if (!File.Exists(path)) { _missingBays.Add(file); return null; }
            var texture = OverlayTexture.FromImage(DdsImage.Decode(File.ReadAllBytes(path), file), file);
            _bays[file] = texture;
            return texture;
        }
        catch (Exception)
        {
            _missingBays.Add(file);
            return null;
        }
    }

    IReadOnlyList<(Vector3, string, bool)> BuildLabels()
    {
        var result = new List<(Vector3, string, bool)>();
        if (MeshHighlight is { } meshHighlight && meshHighlight.Labels.Length >= 3)
        {
            // The three size labels in the shown axis order (UI-R21: X across, Y depth, Z up), each
            // on the edge it measures: X along the bottom X edge, Y along the bottom depth edge, Z up
            // the vertical edge.
            var box = meshHighlight.Box;
            result.Add((new Vector3((box.Min.X + box.Max.X) / 2f, box.Min.Y, box.Min.Z), meshHighlight.Labels[0], false));
            result.Add((new Vector3(box.Min.X, box.Min.Y, (box.Min.Z + box.Max.Z) / 2f), meshHighlight.Labels[1], false));
            result.Add((new Vector3(box.Min.X, (box.Min.Y + box.Max.Y) / 2f, box.Min.Z), meshHighlight.Labels[2], false));
        }
        foreach (var marker in _markers)
        {
            if (!MarkerVisible(marker)) continue;
            var p = marker.Points[0];
            result.Add((new Vector3(p.X, p.Y + 0.5f, p.Z), marker.Label, false));
            if (_selection is MarkerSelection ms && ms.Marker.Line == marker.Line
                && marker.Kind == SpatialKind.Segment && marker.Points.Count >= 2)
            {
                result.Add((marker.Points[0] + new Vector3(0f, 0.5f, 0f), "1 - stop point", true));
                result.Add((marker.Points[1] + new Vector3(0f, 0.5f, 0f), "2 - turn point", true));
            }
        }
        if (RoadsVisible)
        {
            var currentRoad = SelectedRoad;
            foreach (var road in _roads)
            {
                var points = RoadModel.RoadPoints(road);
                if (points.Count == 0 || points.Any(p => !Finite(p))) continue;
                var mid = PointAlong(points, PolylineLength(points) / 2).Point;
                result.Add((new Vector3(mid.X, mid.Y + 0.3f, mid.Z), RoadTitle(road), ReferenceEquals(road, currentRoad)));
            }
            foreach (var node in _graph.Nodes)
            {
                if (!Finite(node.Position)) continue;
                bool bound = IsBound(node.Role), invalid = HasError("node", node.Id);
                if (!bound && !invalid) continue;
                result.Add((new Vector3(node.Position.X, node.Position.Y + 0.6f, node.Position.Z), bound ? GraphModel.NodeTitle(node) : $"N{node.Id}", false));
            }
            foreach (var edge in _graph.Edges)
            {
                if (!HasError("edge", edge.Id)) continue;
                var points = GraphModel.Polyline(_graph, edge);
                if (points.Count == 0) continue;
                var mid = PointAlong(points, PolylineLength(points) / 2).Point;
                result.Add((new Vector3(mid.X, mid.Y + 0.3f, mid.Z), $"E{edge.Id}", false));
            }
        }
        return result;
    }

    public string HudText
    {
        get
        {
            if (_tool == ToolKind.PlaceMarker && _armedSpec != null && _armedSpatial != null)
            {
                int needed = _armedSpatial.Kind switch
                {
                    SpatialKind.Point or SpatialKind.Box or SpatialKind.Plane => 1,
                    SpatialKind.Segment or SpatialKind.Rect => 2,
                    _ => int.MaxValue,
                };
                int remaining = Math.Max(0, needed - _pendingPoints.Count);
                string how = _armedSpatial.Kind == SpatialKind.Polyline
                    ? "click points · Enter or double-click finishes · Escape cancels"
                    : $"click {remaining} more point{(remaining == 1 ? "" : "s")} · wheel changes height · Escape cancels";
                return $"{_armedSpec.Label}: {how}";
            }
            if (_tool == ToolKind.PlaceConnection && _armedKey != null)
                return $"{ConnectionModel.DisplayName(_armedKey)}: click an edge to place · wheel changes height · Escape cancels";
            if (_tool == ToolKind.PlaceAssembly && _armedKey != null)
                return $"{AssemblyModel.TypeOf(_armedKey)?.Label ?? _armedKey}: click two points · Escape cancels";
            if (_tool == ToolKind.PlaceRoad)
                return $"Road · {(_roadTool == RoadTool.Curve ? "Curve" : "Road")} · {RoadHudText()}";
            return _selection switch
            {
                MarkerSelection m => $"{m.Marker.Label} (#{m.Marker.Index})",
                ConnectionSelection c => ConnectionModel.DisplayName(c.Connection.Type),
                AssemblySelection a => AssemblyModel.TypeOf(a.Assembly.Type)?.Label ?? a.Assembly.Type,
                RoadSelection r => RoadTitle(r.Road),
                _ => "",
            };
        }
    }

    // ---- input --------------------------------------------------------------------------

    public bool OnPointerPressed(ViewportPointerEvent e)
    {
        // The transform gizmo comes first in Mesh mode: a press on one of its handles starts a drag
        // (so the viewport neither picks a node nor orbits), and a right press throws that drag away.
        if (MeshMode)
        {
            if (_gizmoDrag != null && e.Button == MouseButton.Right) { CancelGizmoDrag(); return true; }
            if (e.Button == MouseButton.Left && BeginGizmoDrag(e.Position)) return true;
        }
        if (MeshMode && e.Button == MouseButton.Left) return false; // mesh picking / orbit on empty space
        if (e.Button == MouseButton.Right)
        {
            if (_tool == ToolKind.PlaceRoad && _sketch != null) { _sketch = null; _cursor = null; _snap = null; Rebuild(); return true; }
            if (_tool != ToolKind.Select) { Disarm(); Rebuild(); return true; }
            if (_selection != null) { Select(null); return true; }
            return false;
        }
        if (e.Button != MouseButton.Left) return false;
        switch (_tool)
        {
            case ToolKind.PlaceConnection: PlaceConnectionClick(e.Position); return true;
            case ToolKind.PlaceAssembly: PlaceAssemblyClick(e.Position); return true;
            case ToolKind.PlaceMarker: PlaceMarkerClick(e); return true;
            case ToolKind.PlaceRoad: SketchClick(e.Position); return true;
            default:
                var hit = HitTest(e.Position);
                if (hit != null) { Select(hit); BeginDrag(hit, e.Position); return true; }
                Select(null);
                return false; // let the viewport pick meshes / orbit on empty space
        }
    }

    public bool OnPointerMoved(ViewportPointerEvent e)
    {
        // A gizmo drag owns the pointer; otherwise the gizmo only tracks which handle is under it
        // (with or without a button down) and lets the move fall through to the camera logic.
        if (_gizmoDrag != null) { MoveGizmoDrag(e.Position); return true; }
        if (MeshMode && _gizmoTarget != null) UpdateGizmoHover(e.Position);
        switch (_tool)
        {
            case ToolKind.PlaceConnection:
                _pointerWorld = _viewport.PlanePoint(e.Position, PlacementElevation);
                Rebuild();
                return true;
            case ToolKind.PlaceMarker:
                _pointerWorld = _viewport.SurfacePoint(e.Position, PlacementElevation);
                Rebuild();
                return true;
            case ToolKind.PlaceAssembly:
                _pointerWorld = _viewport.SurfacePoint(e.Position, 0f);
                if (_pendingPoints.Count > 0) Rebuild();
                return true;
            case ToolKind.PlaceRoad:
                RoadMove(e.Position);
                return true;
            default:
                if (_drag != null) { MoveDrag(e); return true; }
                return false;
        }
    }

    public bool OnPointerReleased(ViewportPointerEvent e)
    {
        if (_gizmoDrag != null) { CommitGizmoDrag(); return true; }
        if (_drag == null) return false;
        bool roadDrag = _drag.Selection is RoadSelection && _drag.Moved;
        _drag = null;
        if (roadDrag) FlushRoadCommit();
        return true;
    }

    public bool OnWheel(ViewportPointerEvent e, float delta)
    {
        float direction = delta > 0f ? 1f : -1f;
        if (_tool == ToolKind.PlaceRoad)
        {
            _roadElevation = SnapRules.NextElevation(_roadElevation, direction, SnapStep);
            Rebuild();
            return true;
        }
        if (_tool != ToolKind.Select)
        {
            PlacementElevation = SnapRules.NextElevation(PlacementElevation, direction, SnapStep);
            if (_tool == ToolKind.PlaceMarker || _tool == ToolKind.PlaceConnection) Rebuild();
            return true;
        }
        if (_selection is RoadSelection) { LiftSelectedRoad(direction > 0f ? 1 : -1); return true; }
        return LiftSelected(direction > 0f ? 1 : -1);
    }

    /// <summary>Raises or lowers the selected object by one snapped elevation step (the Inspector's
    /// Elevation stepper and the wheel's select-mode behaviour). Returns false for camera zoom.</summary>
    public bool LiftSelected(int direction)
    {
        if (_selection is MarkerSelection m) { LiftMarker(m.Marker, direction); return true; }
        if (_selection is ConnectionSelection c) { LiftConnection(c.Connection, direction); return true; }
        if (_selection is AssemblySelection a && AssemblyModel.TypeOf(a.Assembly.Type)?.Water == true)
        {
            var asm = _assemblies.FirstOrDefault(x => x.Id == a.Assembly.Id);
            if (asm != null)
            {
                float height = SnapRules.NextElevation(asm.Height, direction, SnapStep);
                _session.Apply(AssemblyModel.Write(_session.Document, asm, asm.A, asm.B, height), "Lift assembly", null);
            }
            return true;
        }
        return false; // camera zoom
    }

    public bool OnKeyDown(Key key, KeyModifiers modifiers)
    {
        bool ctrl = modifiers.HasFlag(KeyModifiers.Control);
        switch (key)
        {
            case Key.Escape:
                if (_gizmoDrag != null) { CancelGizmoDrag(); return true; }
                if (_tool == ToolKind.PlaceRoad && _sketch != null) { _sketch = null; _cursor = null; _snap = null; Rebuild(); return true; }
                if (_tool != ToolKind.Select) { Disarm(); Rebuild(); return true; }
                if (_selection != null) { Select(null); return true; }
                return false;
            case Key.Back:
                if (_tool == ToolKind.PlaceRoad && _sketch != null)
                {
                    if (_sketch.Corner != null) _sketch = _sketch with { Corner = null };
                    else _sketch = null;
                    _cursor = null; _snap = null;
                    Rebuild();
                    return true;
                }
                return false;
            case Key.Delete:
                if (_selection is RoadSelection) { DeleteSelected(); return true; }
                if (_tool == ToolKind.Select && _selection != null) { DeleteSelected(); return true; }
                return false;
            case Key.Enter:
                if (_tool == ToolKind.PlaceMarker && _armedSpatial?.Kind == SpatialKind.Polyline && _pendingPoints.Count >= 2)
                { FinishMarkerPlacement(); return true; }
                return false;
            case Key.D:
                if (ctrl && _tool == ToolKind.Select && _selection is MarkerSelection)
                { DuplicateSelected(modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); return true; }
                return false;
            default:
                return false;
        }
    }

    // ---- hit testing --------------------------------------------------------------------

    static Vector2 Pointer(Point p) => new((float)p.X, (float)p.Y);

    static float PointSegmentPx(Vector2 p, Vector2 a, Vector2 b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        float t = len2 == 0f ? 0f : MathF.Max(0f, MathF.Min(1f, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2));
        return Vector2.Distance(p, new Vector2(a.X + t * dx, a.Y + t * dy));
    }

    static bool PointInPolygon(Vector2 p, IReadOnlyList<Vector2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var pi = poly[i]; var pj = poly[j];
            if ((pi.Y > p.Y) != (pj.Y > p.Y) && p.X < (pj.X - pi.X) * (p.Y - pi.Y) / (pj.Y - pi.Y) + pi.X)
                inside = !inside;
        }
        return inside;
    }

    bool QuadHit(Vector3[] corners, Point logical)
    {
        var pts = new List<Vector2>(corners.Length);
        foreach (var corner in corners)
        {
            var s = _viewport.ToScreen(corner);
            if (s == null) return false;
            pts.Add(s.Value);
        }
        return PointInPolygon(Pointer(logical), pts);
    }

    bool MarkerBodyHit(Marker m, bool selected, Point logical)
    {
        var geom = MarkerModel.Geometry(m, selected);
        switch (m.Kind)
        {
            case SpatialKind.Point:
            {
                var s = _viewport.ToScreen(m.Points[0]);
                return s is { } sp && Vector2.Distance(sp, Pointer(logical)) <= 12f;
            }
            case SpatialKind.Polyline:
                foreach (var hl in geom.HitLines)
                {
                    var a = _viewport.ToScreen(hl.A); var b = _viewport.ToScreen(hl.B);
                    if (a is { } sa && b is { } sb && PointSegmentPx(Pointer(logical), sa, sb) <= BodyHitPx) return true;
                }
                return false;
            default:
                foreach (var quad in geom.Quads) if (QuadHit(quad, logical)) return true;
                foreach (var tri in geom.Tris) if (QuadHit(tri, logical)) return true;
                return false;
        }
    }

    SpatialSelection? HitTest(Point logical)
    {
        var roadHit = HitTestRoad(logical);
        if (roadHit != null) return roadHit;
        var pointer = Pointer(logical);
        bool Selected(Marker m) => _selection is MarkerSelection ms && ms.Marker.Line == m.Line;
        var ordered = _markers.Where(MarkerVisible).OrderByDescending(Selected).ToList();

        // Marker handles first (the selected marker keeps priority), then bodies, planes last.
        foreach (var m in ordered)
        {
            var geom = MarkerModel.Geometry(m, Selected(m));
            for (int i = 0; i < geom.Handles.Count; i++)
            {
                var s = _viewport.ToScreen(geom.Handles[i]);
                if (s is { } sp && Vector2.Distance(sp, pointer) <= HandleHitPx) return new MarkerSelection(m, i);
            }
        }
        foreach (var m in ordered.Where(m => m.Kind != SpatialKind.Plane))
            if (MarkerBodyHit(m, Selected(m), logical)) return new MarkerSelection(m, null);
        foreach (var m in ordered.Where(m => m.Kind == SpatialKind.Plane))
            if (MarkerBodyHit(m, Selected(m), logical)) return new MarkerSelection(m, null);

        // Connections (topmost drawn last).
        foreach (var c in _connections.Where(ConnectionVisible).Reverse())
            if (QuadHit(DecalQuad(c.Front, c.Back, ConnectionModel.DecalSize(c)), logical)) return new ConnectionSelection(c);

        // Assemblies: handles of the selected one, then bodies.
        if (!CanEditSurfaces) return null;
        if (_selection is AssemblySelection sel)
        {
            var selectedAsm = _assemblies.FirstOrDefault(a => a.Id == sel.Assembly.Id);
            if (selectedAsm != null)
            {
                var handles = AssemblyModel.Handles(selectedAsm);
                for (int i = 0; i < handles.Length; i++)
                {
                    var s = _viewport.ToScreen(handles[i]);
                    if (s is { } sh && Vector2.Distance(sh, pointer) <= AssemblyHandleHitPx) return new AssemblySelection(selectedAsm, i);
                }
            }
        }
        foreach (var a in _assemblies)
            if (QuadHit(AssemblyModel.WorldQuad(a), logical)) return new AssemblySelection(a, null);
        return null;
    }

    // ---- dragging -----------------------------------------------------------------------

    void BeginDrag(SpatialSelection hit, Point logical)
    {
        if (hit is MarkerSelection { Marker.Kind: SpatialKind.Plane }) return; // planes select but do not drag
        if (hit is RoadSelection { Handle: null }) return; // a road body selects but does not drag
        _gestureId++;
        var drag = new DragState { Selection = hit, Gesture = _gestureId };
        switch (hit)
        {
            case MarkerSelection m:
            {
                int index = m.Handle ?? 0;
                var anchor = m.Marker.Points[index];
                drag.Points = m.Marker.Points;
                drag.Height = anchor.Y;
                drag.StartA = new Vector2(anchor.X, anchor.Z);
                var c = _viewport.PlanePoint(logical, anchor.Y);
                drag.Origin = c is { } cp ? new Vector2(cp.X, cp.Z) : drag.StartA;
                break;
            }
            case ConnectionSelection cc:
            {
                drag.Points = new[] { cc.Connection.Front, cc.Connection.Back };
                drag.Height = cc.Connection.Front.Y;
                drag.StartA = new Vector2(cc.Connection.Front.X, cc.Connection.Front.Z);
                var c = _viewport.PlanePoint(logical, drag.Height);
                drag.Origin = c is { } cp ? new Vector2(cp.X, cp.Z) : drag.StartA;
                break;
            }
            case AssemblySelection aa:
            {
                drag.StartA = aa.Assembly.A;
                drag.StartB = aa.Assembly.B;
                drag.Height = aa.Assembly.Height;
                var c = _viewport.PlanePoint(logical, aa.Assembly.Height);
                drag.Origin = c is { } cp ? new Vector2(cp.X, cp.Z) : aa.Assembly.A;
                break;
            }
            case RoadSelection rr:
            {
                var anchor = rr.Handle == "control" ? rr.Road.Control!.Value
                    : rr.Handle == "end" ? rr.Road.End!.Value : rr.Road.Start!.Value;
                drag.RoadWhich = rr.Handle;
                drag.RoadKey = rr.Handle == "control" ? null : RoadModel.JunctionKey(anchor);
                drag.Height = anchor.Y;
                drag.StartA = new Vector2(anchor.X, anchor.Z);
                var c = _viewport.PlanePoint(logical, anchor.Y);
                drag.Origin = c is { } cp ? new Vector2(cp.X, cp.Z) : drag.StartA;
                break;
            }
        }
        _drag = drag;
    }

    void MoveDrag(ViewportPointerEvent e)
    {
        if (_drag == null) return;
        switch (_drag.Selection)
        {
            case MarkerSelection: MoveMarkerDrag(e.Position, e.Modifiers.HasFlag(KeyModifiers.Shift)); break;
            case ConnectionSelection: MoveConnectionDrag(e.Position); break;
            case AssemblySelection: MoveAssemblyDrag(e.Position); break;
            case RoadSelection: MoveRoadDrag(e.Position); break;
        }
    }

    void MoveMarkerDrag(Point logical, bool shift)
    {
        var sel = (MarkerSelection)_drag!.Selection;
        int handle = sel.Handle ?? -1;
        var anchor = _drag.Points[handle >= 0 ? handle : 0];
        var cursor = _viewport.PlanePoint(logical, _drag.Height);
        if (cursor == null) return;
        float x = SnapRules.DraggedValue(anchor.X + cursor.Value.X - _drag.Origin.X, anchor.X, SnapStep);
        float z = SnapRules.DraggedValue(anchor.Z + cursor.Value.Z - _drag.Origin.Y, anchor.Z, SnapStep);
        if (handle >= 0 && sel.Marker.Kind == SpatialKind.Segment && _drag.Points.Count == 2 && shift)
        {
            var other = _drag.Points[1 - handle];
            var straightened = MarkerModel.Straightened(other, new Vector3(x, anchor.Y, z));
            x = straightened.X; z = straightened.Z;
        }
        float shiftX = x - anchor.X, shiftZ = z - anchor.Z;
        if (shiftX == 0f && shiftZ == 0f && !_drag.Moved) return;
        _drag.Moved = true;
        var current = _markers.FirstOrDefault(m => m.Line == sel.Marker.Line);
        if (current == null) return;
        var points = _drag.Points.Select((p, i) =>
            handle < 0 || i == handle ? new Vector3(p.X + shiftX, p.Y, p.Z + shiftZ) : p).ToList();
        _session.Apply(MarkerModel.ApplyPoints(_session.Document, current, points), "Move marker", $"drag:{current.Line}:{_drag.Gesture}");
    }

    void MoveConnectionDrag(Point logical)
    {
        var sel = (ConnectionSelection)_drag!.Selection;
        var conn = _connections.FirstOrDefault(c => c.Id == sel.Connection.Id);
        if (conn == null) return;
        var bounds = PlacementBounds();
        if (bounds == null || bounds.Value.IsEmpty) return;
        var cursor = _viewport.PlanePoint(logical, _drag.Height);
        if (cursor == null) return;
        var target = new Vector3(
            SnapRules.DraggedValue(cursor.Value.X, _drag.StartA.X, SnapStep),
            cursor.Value.Y,
            SnapRules.DraggedValue(cursor.Value.Z, _drag.StartA.Y, SnapStep));
        var partner = conn.PairId != null ? _connections.FirstOrDefault(c => c.Id != conn.Id && c.PairId == conn.PairId) : null;
        var moved = ConnectionModel.MoveTo(conn, partner, target, bounds.Value);
        if (moved == null) return;
        var (front, back, partnerFront, partnerBack) = moved.Value;
        var first = conn with { Front = front, Back = back };
        var excluded = new HashSet<string> { conn.Id };
        if (partner != null) excluded.Add(partner.Id);
        bool valid = partner != null && partnerFront is { } pf && partnerBack is { } pb
            ? ConnectionModel.RailPairValid(first, partner with { Front = pf, Back = pb }, _connections, excluded)
            : ConnectionModel.SpacingValid(first, _connections, excluded);
        if (!valid) return;
        var doc = ConnectionModel.WriteCoordinates(_session.Document, conn, front, back);
        if (partner != null && partnerFront is { } pf2 && partnerBack is { } pb2)
            doc = ConnectionModel.WriteCoordinates(doc, partner, pf2, pb2);
        _session.Apply(doc, "Move connection", $"drag:{conn.DirectiveLine}:{_drag.Gesture}");
    }

    void MoveAssemblyDrag(Point logical)
    {
        var sel = (AssemblySelection)_drag!.Selection;
        var asm = _assemblies.FirstOrDefault(a => a.Id == sel.Assembly.Id);
        if (asm == null) return;
        var cursor = _viewport.PlanePoint(logical, asm.Height);
        if (cursor == null) return;
        var xy = new Vector2(cursor.Value.X, cursor.Value.Z);
        int handle = sel.Handle ?? -1;
        Vector2 a, b;
        if (handle == 0) { a = xy; b = asm.B; }
        else if (handle == 1) { a = asm.A; b = xy; }
        else
        {
            float dx = xy.X - _drag.Origin.X, dy = xy.Y - _drag.Origin.Y;
            a = new Vector2(_drag.StartA.X + dx, _drag.StartA.Y + dy);
            b = new Vector2(_drag.StartB.X + dx, _drag.StartB.Y + dy);
        }
        _session.Apply(AssemblyModel.Write(_session.Document, asm, a, b, asm.Height), "Move assembly", $"drag:{asm.DirectiveLine}:{_drag.Gesture}");
    }

    // ---- placement ----------------------------------------------------------------------

    void PlaceMarkerClick(ViewportPointerEvent e)
    {
        var spatial = _armedSpatial;
        if (spatial == null) return;
        var kind = spatial.Kind;
        if (kind == SpatialKind.Polyline && e.ClickCount >= 2)
        {
            if (_pendingPoints.Count >= 2) FinishMarkerPlacement();
            return;
        }
        var point = _viewport.SurfacePoint(e.Position, PlacementElevation);
        if (point == null) return;
        var p = SnapRules.PlacementPoint(point.Value, SnapStep);
        if (kind == SpatialKind.Segment && _pendingPoints.Count == 1 && e.Modifiers.HasFlag(KeyModifiers.Shift))
            p = MarkerModel.Straightened(_pendingPoints[0], p);
        if (kind == SpatialKind.Plane)
        {
            _pendingPoints.Clear();
            _pendingPoints.Add(CentreOfPlane(PlacementElevation));
            FinishMarkerPlacement();
            return;
        }
        _pendingPoints.Add(p);
        int needed = kind is SpatialKind.Segment or SpatialKind.Rect ? 2 : 1;
        if (kind != SpatialKind.Polyline && _pendingPoints.Count >= needed) FinishMarkerPlacement();
    }

    void FinishMarkerPlacement()
    {
        var spec = _armedSpec; var spatial = _armedSpatial; var name = _armedName;
        if (spec == null || spatial == null || name == null) return;
        if (spatial.Kind == SpatialKind.Polyline && _pendingPoints.Count < 2) return;
        var points = _pendingPoints.ToList();
        int at = _session.Document.InsertionIndex(spec.Category, _session.Mode);
        var context = new MarkerModel.NewDirectiveContext(_session.NodeNames.FirstOrDefault(), null, _session.Schema);
        var doc = _session.Document.Insert(at, MarkerModel.BuildDirective(name, spec, spatial, points, context));
        _session.Apply(doc, "Place marker", null);
        Disarm();
        var inserted = _markers.FirstOrDefault(m => m.UpperName == name && m.Line >= at);
        if (inserted != null) Select(new MarkerSelection(inserted, null));
    }

    void PlaceConnectionClick(Point logical)
    {
        if (_armedKey == null) return;
        string type = _armedKey;
        var bounds = PlacementBounds();
        if (bounds == null || bounds.Value.IsEmpty) return;
        var point = _viewport.PlanePoint(logical, PlacementElevation);
        if (point == null) return;
        var p = SnapRules.PlacementPoint(point.Value, SnapStep);
        p = new Vector3(p.X, ConnectionModel.ClampElevation(p.Y, ConnectUnderground, bounds), p.Z);
        var doc = ConnectionModel.Place(_session.Document, type, p, bounds.Value, _connections);
        if (ReferenceEquals(doc, _session.Document)) return; // refused (spacing/rail invalid)
        _session.Apply(doc, "Place connection", null);
        Disarm();
    }

    void PlaceAssemblyClick(Point logical)
    {
        if (_armedKey == null) return;
        var type = AssemblyModel.TypeOf(_armedKey);
        if (type == null) return;
        var point = _viewport.SurfacePoint(logical, 0f);
        if (point == null) return;
        var xy = new Vector2(point.Value.X, point.Value.Z);
        if (_pendingPoints.Count == 0)
        {
            _pendingPoints.Add(point.Value);
            return;
        }
        var a = new Vector2(_pendingPoints[0].X, _pendingPoints[0].Z);
        if (Vector2.Distance(a, xy) < 0.1f) return;
        var doc = AssemblyModel.Place(_session.Document, type, a, xy, _pendingPoints[0].Y);
        _session.Apply(doc, "Place assembly", null);
        Disarm();
    }

    // ---- edits --------------------------------------------------------------------------

    public void DeleteSelected()
    {
        switch (_selection)
        {
            case MarkerSelection m:
                Select(null);
                _session.Apply(MarkerModel.RemoveMarker(_session.Document, m.Marker), "Delete marker", null);
                break;
            case ConnectionSelection c:
                Select(null);
                _session.Apply(ConnectionModel.Remove(_session.Document, c.Connection, _connections), "Delete connection", null);
                break;
            case AssemblySelection a:
                Select(null);
                _session.Apply(AssemblyModel.Remove(_session.Document, a.Assembly), "Delete assembly", null);
                break;
            case RoadSelection:
                RemoveSelectedRoad();
                break;
        }
    }

    public void DuplicateSelected(int side)
    {
        if (_selection is not MarkerSelection m) return;
        var sideways = MarkerModel.Sideways(m.Marker);
        if (sideways == null) return;
        float spacing = SpacingByStyle.TryGetValue(m.Marker.Style, out var s) && s > 0f ? s : m.Marker.Width;
        var (doc, line) = MarkerModel.DuplicateMarker(_session.Document, m.Marker, sideways.Value * (spacing * side));
        _session.Apply(doc, "Duplicate marker", null);
        SelectByLine(line);
    }

    void LiftMarker(Marker marker, float direction)
    {
        var current = _markers.FirstOrDefault(m => m.Line == marker.Line);
        if (current == null || current.Points.Count == 0) return;
        float height = current.Points[0].Y;
        float amount = SnapRules.NextElevation(height, direction, SnapStep) - height;
        if (MathF.Abs(amount) < 1e-9f) return;
        var points = current.Points.Select(p => new Vector3(p.X, p.Y + amount, p.Z)).ToList();
        _session.Apply(MarkerModel.ApplyPoints(_session.Document, current, points), "Lift marker", null);
    }

    void LiftConnection(Connection connection, float direction)
    {
        var conn = _connections.FirstOrDefault(c => c.Id == connection.Id);
        if (conn == null) return;
        var partner = conn.PairId != null ? _connections.FirstOrDefault(c => c.Id != conn.Id && c.PairId == conn.PairId) : null;
        float height = conn.Front.Y;
        float amount = ConnectionModel.ClampElevation(SnapRules.NextElevation(height, direction, SnapStep), ConnectUnderground, _viewport.UndergroundScene?.Bounds) - height;
        if (MathF.Abs(amount) < 1e-9f) return;
        var excluded = new HashSet<string> { conn.Id };
        if (partner != null) excluded.Add(partner.Id);
        var first = conn with { Front = new Vector3(conn.Front.X, conn.Front.Y + amount, conn.Front.Z), Back = new Vector3(conn.Back.X, conn.Back.Y + amount, conn.Back.Z) };
        if (partner != null)
        {
            var second = partner with { Front = new Vector3(partner.Front.X, partner.Front.Y + amount, partner.Front.Z), Back = new Vector3(partner.Back.X, partner.Back.Y + amount, partner.Back.Z) };
            if (!ConnectionModel.RailPairValid(first, second, _connections, excluded)) return;
        }
        else if (!ConnectionModel.SpacingValid(first, _connections, excluded)) return;
        var doc = ConnectionModel.WriteCoordinates(_session.Document, conn, first.Front, first.Back);
        if (partner != null)
            doc = ConnectionModel.WriteCoordinates(doc, partner,
                new Vector3(partner.Front.X, partner.Front.Y + amount, partner.Front.Z),
                new Vector3(partner.Back.X, partner.Back.Y + amount, partner.Back.Z));
        _session.Apply(doc, "Lift connection", null);
    }

    public void CycleRailDirection()
    {
        if (_selection is not ConnectionSelection c) return;
        var doc = ConnectionModel.CycleDirection(_session.Document, c.Connection);
        if (ReferenceEquals(doc, _session.Document)) return;
        _session.Apply(doc, "Cycle rail direction", null);
    }

    public void SetEndOfLine(bool enabled)
    {
        var doc = ConnectionModel.SetEndOfLine(_session.Document, enabled);
        if (ReferenceEquals(doc, _session.Document)) return;
        _session.Apply(doc, enabled ? "Set end of line" : "Restore full line", null);
    }

    // ---- Inspector edits -----------------------------------------------------------------

    /// <summary>Sets one marker point (already in world coordinates) and re-derives.</summary>
    public void SetMarkerPoint(Marker marker, int index, Vector3 point)
    {
        var current = _markers.FirstOrDefault(m => m.Line == marker.Line);
        if (current == null || index < 0 || index >= current.Points.Count) return;
        if (!CanEditSurfaces && IsSurfaceGuide(current.UpperName)) return;
        var points = current.Points.ToArray();
        points[index] = point;
        var doc = MarkerModel.ApplyPoints(_session.Document, current, points);
        if (ReferenceEquals(doc, _session.Document)) return;
        _session.Apply(doc, "Edit marker point", null);
    }

    /// <summary>Writes a connection's two coordinate lines; the Problems analysis flags any
    /// spacing/crossing it produces (blocking Save) just like a drag would.</summary>
    public void SetConnection(Connection connection, Vector3 front, Vector3 back)
    {
        var current = _connections.FirstOrDefault(c => c.Id == connection.Id);
        if (current == null) return;
        var doc = ConnectionModel.WriteCoordinates(_session.Document, current, front, back);
        if (ReferenceEquals(doc, _session.Document)) return;
        _session.Apply(doc, "Edit connection", null);
    }

    /// <summary>Writes an assembly's A/B and height lines (Inspector edit).</summary>
    public void SetAssembly(Assembly assembly, Vector2 p1, Vector2 p2, float height)
    {
        if (!CanEditSurfaces) return;
        var current = _assemblies.FirstOrDefault(a => a.Id == assembly.Id);
        if (current == null) return;
        var doc = AssemblyModel.Write(_session.Document, current, p1, p2, height);
        if (ReferenceEquals(doc, _session.Document)) return;
        _session.Apply(doc, "Edit assembly", null);
    }
}
