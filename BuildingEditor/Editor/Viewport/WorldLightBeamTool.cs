using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>One reversible aiming gesture, measured from the displayed frame at the press.</summary>
internal sealed class WorldLightBeamTool : IViewportInputHandler
{
    readonly BuildingViewport _view;
    readonly WorldLightBeamOverlay _overlay;
    readonly Action<IReadOnlyDictionary<int, Vector2>, bool> _update;
    readonly Func<Point, bool> _beginPlacement;
    readonly Action<Point?, bool> _place;
    readonly Action<Point?> _hoverPlacement;
    internal delegate bool RotateMountHandler(float degrees, bool placementOnly);
    readonly RotateMountHandler _rotateMount;
    readonly WorldLightMarkers _markers;
    readonly Action<int> _activate;
    WorldLightObstacles? _obstacles;
    BuildingScene? _scene;
    float _cut;
    IReadOnlyList<WorldLightBeam> _full = [];
    static readonly Cursor HiddenCursor = new(StandardCursorType.None);
    static readonly Pen Outline = new(Brushes.Black, 4), Accepted = new(Brushes.LightGreen, 2),
        Rejected = new(Brushes.Red, 2.5), Checking = new(Brushes.White, 2);
    Point? _contact;
    IImage? _fixture;
    bool? _supported;
    string? _placementError;
    Vector3[]? _rejectedOutline;
    Cursor? _previousCursor;
    bool _placing;
    readonly Dictionary<int, string> _warnings = [];
    readonly Dictionary<int, Vector2> _turns = [];
    IReadOnlySet<int> _uncolored = new HashSet<int>();
    bool _editable;
    Point? _mouse;
    Grip? _hover;
    Press? _press;
    Vector3? _held;

    sealed record Grip(WorldLightBeam Beam, bool Aim, Vector3 Position);
    sealed record Press(Grip Grip, Point Pointer, IReadOnlyList<WorldLightBeam> Beams, Vector3 Offset, float TiltOffset);

    internal IReadOnlyList<WorldLightBeam> Beams { get; private set; } = [];
    internal bool IsDragging => _press != null || _placing;
    Vector3 Eye => _view.GameRenderer?.DisplayedEye ?? _view.Camera.Eye;
    bool Visible => _view.PickModelOnly && !_view.Wireframe && !_view.ShowUnderground &&
        !_view.ViewingRoutingGraph && _view.VisibleScene != null && Beams.Count > 0;

    internal WorldLightBeamTool(BuildingViewport view, string root, Action<IReadOnlyDictionary<int, Vector2>, bool> update,
        Func<Point, bool> beginPlacement, Action<Point?, bool> place, Action<Point?> hoverPlacement,
        WorldLightMarkers markers, Action<int> activate, RotateMountHandler rotateMount)
    {
        _view = view;
        _overlay = new(root);
        _update = update;
        _beginPlacement = beginPlacement;
        _place = place;
        _hoverPlacement = hoverPlacement;
        _rotateMount = rotateMount;
        _markers = markers;
        _activate = activate;
        view.PointerExited += (_, _) =>
        {
            if (!_placing) _hoverPlacement(null);
            if (_press == null) Hover(null, null);
        };
    }

    internal void PlacementCursor(Point? at, IImage? fixture = null, bool? supported = null,
        string? error = null, Vector3[]? outline = null)
    {
        if (at == null && _contact == null) return;
        if (at != null && _contact == null && _view.GameRenderer?.Bitmap != null)
        {
            _previousCursor = _view.Cursor;
            _view.Cursor = HiddenCursor;
        }
        if (at == null && _view.Cursor == HiddenCursor) _view.Cursor = _previousCursor;
        _contact = at;
        _fixture = fixture;
        _supported = supported;
        _placementError = error;
        _rejectedOutline = outline;
        _view.RefreshBeams();
    }

    void DrawPlacementCursor(DrawingContext context, Point at)
    {
        var viewport = _view.Bounds.Size;
        using var clip = context.PushClip(new Rect(viewport));
        if (_rejectedOutline is { Length: >= 3 } outline)
        {
            void Stroke(Pen stroke)
            {
                var previous = outline[^1];
                foreach (var vertex in outline)
                {
                    context.DrawLine(stroke, new Point(previous.X, previous.Y), new Point(vertex.X, vertex.Y));
                    previous = vertex;
                }
            }
            Stroke(Outline);
            Stroke(Rejected);
        }
        // Keep the actual contact point clear, even with a very small fixture or a distant camera.
        var pen = _supported switch { true => Accepted, false => Rejected, _ => Checking };
        context.DrawEllipse(null, Outline, at, 6, 6);
        context.DrawEllipse(null, pen, at, 6, 6);
        if (_supported == false)
            context.DrawLine(pen, at - new Point(4, 4), at + new Point(4, 4));
        if (_fixture is { } image)
        {
            var size = image.Size * (35 / Math.Max(image.Size.Width, image.Size.Height));
            double x = at.X + 12 + size.Width > viewport.Width ? at.X - 12 - size.Width : at.X + 12;
            double y = at.Y + 12 + size.Height > viewport.Height ? at.Y - 12 - size.Height : at.Y + 12;
            var rect = new Rect(new Point(x, y), size);
            context.DrawImage(image, rect);
            if (_supported == false) context.DrawRectangle(null, Rejected, rect.Inflate(2), 3, 3);
        }
        if (_placementError != null)
        {
            // Leave room for the thumbnail and contact ring near either edge.
            double y = at.Y + 120 <= viewport.Height ? at.Y + 40 : at.Y - 40;
            WorldLightBeamOverlay.Label(context, viewport, new Point(at.X, y), null, _placementError);
        }
    }

    internal void Show(IReadOnlyList<WorldLightBeam> beams, IReadOnlySet<int> uncolored, bool editable, bool dragging)
    {
        if (!dragging) Clear();
        _full = beams;
        ClipBeams();
        _uncolored = uncolored;
        _editable = editable;
        _view.RefreshBeams();
    }

    void ClipBeams()
    {
        // Camera motion only reprojects the result. Rebuild the spatial index
        // on mesh changes, and use the same clipped grips for drawing and input.
        if (_scene != _view.Scene) { _obstacles = null; _scene = _view.Scene; }
        _cut = _view.CutHeight;
        Beams = _full;
        if (_scene != null && _full.Any(b => b.Shape != WorldLightShape.Point && !b.Lamp.NoShadows))
            _obstacles ??= new WorldLightObstacles(_scene);
        _overlay.SetObstacles(_obstacles, _cut);
        if (_obstacles is not { } index || _full.Count == 0) return;
        Beams = _full.Select(beam => beam.Shape == WorldLightShape.Point || beam.Lamp.NoShadows ? beam :
            beam.LimitGrips(beam.Scale.Z * index.VisibleFraction(beam.Light, beam.Direction * beam.Scale.Z, _cut))).ToArray();
    }

    internal void Draw(DrawingContext context)
    {
        if (_cut != _view.CutHeight || _scene != _view.Scene) ClipBeams();
        if (Visible) DrawBeams(context);
        _markers.Draw(context, _view);
        if (_contact is { } at) DrawPlacementCursor(context, at);
    }

    void DrawBeams(DrawingContext context)
    {
        string? hint = null;
        if (_hover is { } grip)
        {
            var turn = _turns.GetValueOrDefault(grip.Beam.Index, grip.Beam.Turn);
            hint = $"Lamp {grip.Beam.Index + 1}  ·  " + (grip.Aim
                ? $"Aim   {turn.X:0.#}° / {turn.Y:0.#}°" : $"Tilt   {turn.Y:0.#}°");
        }
        _overlay.Draw(context, _view.Bounds.Size, _view.DisplayProjection, Eye, Beams, _uncolored,
            _warnings, _hover?.Beam, _hover?.Aim ?? false, _mouse, hint, _held);
    }

    Grip? Nearest(Point at)
    {
        if (!Visible || !_editable) return null;
        float best = 24 * 24;
        Grip? grip = null;
        var pixel = new Vector2((float)at.X, (float)at.Y);
        foreach (var beam in Beams)
        {
            void Test(Vector3? position, bool aim)
            {
                if (position is not { } p || _view.ToScreen(p) is not { } screen) return;
                float d = Vector2.DistanceSquared(pixel, screen);
                if (d > best || (grip != null && best - d < 1 && _markers.IsActive(grip.Beam.Index))) return;
                best = d;
                grip = new(beam, aim, p);
            }
            Test(beam.Aim, true);
            Test(beam.Tilt, false);
        }
        return grip;
    }

    void Hover(Grip? grip, Point? at)
    {
        if (_hover == null && grip == null) return;
        _hover = grip;
        _mouse = at;
        _view.RefreshBeams();
    }

    Vector3 OnLevel(Vector3 direction, float height)
    {
        float distance = Math.Abs(direction.Y) > 1e-5f ? (height - Eye.Y) / direction.Y : -1;
        if (distance is > 0 and < 10000) return Eye + direction * distance;
        direction.Y = 0;
        return new Vector3(Eye.X, height, Eye.Z) + Pick.Normalised(direction) * 10000;
    }

    public bool OnPointerPressed(ViewportPointerEvent e)
    {
        if (e.Button != MouseButton.Left || e.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            Cancel();
            _hoverPlacement(null);
            return false;
        }
        if (_press != null || _placing) return true;
        if (_beginPlacement(e.Position)) return _placing = true;
        if (Nearest(e.Position) is not { } grip) return false;
        var direction = _view.PickRay(e.Position).Direction;
        var beam = grip.Beam;
        _activate(beam.Index);
        // All heads share one $TURN. Use the grabbed head as leader and each linked mount once.
        var linked = Beams.Where(b => b.Key == beam.Key ||
            b.Index != beam.Index && beam.Lamp.Group.Length > 0 && b.Lamp.Group == beam.Lamp.Group)
            .DistinctBy(b => b.Index).ToArray();
        _press = new(grip, e.Position, linked,
            grip.Aim ? grip.Position - OnLevel(direction, grip.Position.Y) : default,
            grip.Aim ? 0 : beam.Turn.Y - WorldLightBeam.FitTilt(beam, Eye, direction, beam.Turn.Y));
        Hover(grip, e.Position);
        return true;
    }

    public bool OnPointerMoved(ViewportPointerEvent e)
    {
        if (e.Button != MouseButton.Left || e.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            if (_press != null || _placing) Cancel();
            _hoverPlacement(null);
            Hover(null, null);
            return false;
        }
        if (_placing) { _place(e.Position, false); return true; }
        if (_press is not { } press)
        {
            _hoverPlacement(e.Position);
            Hover(Nearest(e.Position), e.Position);
            return false;
        }
        if (!Visible || !_editable) { Cancel(); return true; }
        var delta = e.Position - press.Pointer;
        if (_held == null && delta.X * delta.X + delta.Y * delta.Y <= 16) return true;
        var grip = press.Grip;
        var beam = grip.Beam;
        var direction = _view.PickRay(e.Position).Direction;
        float metres = Vector3.Distance(beam.Light, grip.Position);
        Vector2 requested;
        if (grip.Aim)
        {
            var target = OnLevel(direction, grip.Position.Y) + press.Offset;
            metres = Math.Min(500, Vector3.Distance(beam.Light, target));
            if (metres < .5f) return true;
            requested = WorldLightBeam.AimAt(beam, target);
        }
        else requested = new(beam.Turn.X, WorldLightBeam.FitTilt(beam, Eye, direction, beam.Turn.Y) + press.TiltOffset);

        _mouse = e.Position;
        _turns.Clear();
        _warnings.Clear();
        var result = WorldLightBeam.Turns(press.Beams, beam.Index, requested);
        foreach (var original in press.Beams)
        {
            if (!result.TryGetValue(original.Index, out var value)) continue;
            if (value.Turn != original.Turn) _turns[original.Index] = value.Turn;
            if (value.Warning != null) _warnings[original.Index] = value.Warning;
        }
        _update(_turns, false);
        var current = Beams.FirstOrDefault(b => b.Key == beam.Key) ?? beam;
        _held = current.Light + current.Direction * Math.Min(metres, current.AxisLength);
        _view.RefreshBeams();
        return true;
    }

    public bool OnPointerReleased(ViewportPointerEvent e)
    {
        if (e.Button != MouseButton.Left || e.Modifiers.HasFlag(KeyModifiers.Alt)) { Cancel(); return true; }
        if (_placing) { _placing = false; _place(e.Position, true); return true; }
        if (_press == null) return false;
        if (e.Position != _mouse) OnPointerMoved(e);
        var changes = new Dictionary<int, Vector2>(_turns);
        bool moved = _held != null;
        Clear();
        if (moved) _update(changes, true);
        Hover(Nearest(e.Position), e.Position);
        return true;
    }

    void Clear()
    {
        _press = null;
        _held = null;
        _warnings.Clear();
        _turns.Clear();
        Hover(null, null);
    }

    internal void Cancel()
    {
        if (_placing) { _placing = false; _place(null, true); }
        bool moved = _held != null;
        Clear();
        if (moved) _update(_turns, false);
    }

    public bool OnWheel(ViewportPointerEvent e, float delta)
    {
        if (e.Modifiers.HasFlag(KeyModifiers.Shift)) return false;
        if (_press != null) return true;
        if (e.Button == MouseButton.Left && e.Modifiers == KeyModifiers.None && delta != 0)
            return _rotateMount(5 * delta, placementOnly: true);
        return _placing;
    }

    public bool OnKeyDown(Key key, KeyModifiers modifiers)
    {
        if (key == Key.R && modifiers == KeyModifiers.None && _press == null &&
            _rotateMount(90, placementOnly: false)) return true;
        if (_press == null && !_placing) return false;
        if (key == Key.Escape) Cancel();
        return true;
    }
}
