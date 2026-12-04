using System.Numerics;
using Avalonia;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The three transform gizmos the edit dock offers (UI-R19); Move is the default.</summary>
public enum TransformTool { Move, Rotate, Scale }

/// <summary>
/// What the gizmo acts on: one node by its index into the model's mesh list, or the whole model
/// (<c>MeshIndex</c> null), and the pivot it turns and scales about — the target's ORIGIN, the bottom
/// centre of its bounding box, since UI-R21.
/// <para>
/// <see cref="MaxDown"/> is how far a Move may still take this target DOWN in metres, which is
/// <c>max(0, min Y of its bounds)</c>: a target standing above ground may come down to Y = 0 and no
/// further, and one already partly underground may not come down at all (UI-R21 Design 5, the user's
/// request of 2026-09-24 — "when moving, make sure that a building mesh cannot be moved underground").
/// The default is <see cref="float.PositiveInfinity"/>, i.e. no floor at all.
/// </para>
/// <para>
/// <see cref="YawOnly"/> says the target may only be turned about the VERTICAL (file Y) through its
/// pivot, i.e. in the floor plane, the way a building is placed in the game (UI-R22, the user's request
/// of 2026-09-24 — "Let's allow rotating the entire mesh only on the floor plane"). It is set for the
/// whole-model target and left at its default for a single node, which keeps its full rotation: a
/// yaw-only target's Rotate gizmo is the one horizontal ring (<c>AddRotateShapes</c>) and its transform
/// panel shows the vertical row alone. The default is false, i.e. every axis.
/// </para></summary>
public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot,
    float MaxDown = float.PositiveInfinity, bool YawOnly = false);

/// <summary>Where a gizmo drag stands: a live preview, the release that keeps it, or the Escape /
/// right-click that throws it away.</summary>
public enum GizmoPhase { Preview, Commit, Cancel }

/// <summary>
/// One gizmo edit for the window. <see cref="Matrix"/> is always the WHOLE transform measured from
/// the drag's start, never an increment, in the row-vector convention, so the window applies it to
/// the model it kept when the drag began. For a Rotate drag <see cref="Axis"/> is the drag's world
/// axis and <see cref="Angle"/> its signed radians — the same pair the matrix was built from, which
/// is what lets the transform panel's rotation fields add up the turns applied (UI-R20). Both are
/// left at their defaults by a Move and a Scale.
/// </summary>
public readonly record struct GizmoEdit(Matrix4x4 Matrix, int? MeshIndex, GizmoPhase Phase,
    Vector3 Axis = default, float Angle = 0f);

/// <summary>
/// The transform gizmo (UI-R19, the user's request of 2026-09-24 — "When edit model is selected, the
/// three buttons should be used to be able to move, rotate or scale the entire mesh, using markers
/// like blender uses … When edit nodes is selected, I want to be able to do the same with individual
/// nodes"): its geometry, its hover, its hit test and its drag maths. <see cref="ToolState"/> owns all
/// of that and never touches <see cref="ModelEdit"/> — the window listens to
/// <see cref="ToolState.GizmoChanged"/> and owns the model. The pure maths lives in
/// <see cref="GizmoMath"/> so the self-test can check it.
/// </summary>
public sealed partial class ToolState
{
    // ---- gizmo metrics (screen pixels; converted to world units at the pivot's depth) -----

    /// <summary>The gizmo's reach: an axis arrow is this long on screen whatever the zoom.</summary>
    const float GizmoRadiusPx = 100f;
    const float GizmoStrokePx = 2.5f;
    const float GizmoAxisHitPx = 8f;
    const float GizmoRingHitPx = 7f;
    const int GizmoRingSegments = 48;
    const int GizmoConeSegments = 8;

    // Proportions of the radius, as Blender draws them.
    const float GizmoArrowLength = 0.16f;
    const float GizmoArrowWidth = 0.06f;
    const float GizmoPlaneSide = 0.16f;
    const float GizmoPlaneOffset = 0.35f;
    const float GizmoViewCircle = 0.16f;
    const float GizmoOuterRing = 1.2f;
    const float GizmoCubeSide = 0.10f;
    const float GizmoScaleAxis = 0.9f;
    const float GizmoPivotDot = 0.04f;

    // Blender's axis colours mapped onto the game's frame: X across, Y up, Z depth.
    static readonly Vector4 GizmoXColor = new(1f, .30f, .30f, .9f);
    static readonly Vector4 GizmoYColor = new(.30f, .50f, 1f, .9f);
    static readonly Vector4 GizmoZColor = new(.40f, .85f, .30f, .9f);
    static readonly Vector4 GizmoWhiteColor = new(1f, 1f, 1f, .9f);
    const float GizmoPlaneAlpha = .6f;

    /// <summary>The handle names, which are also what <see cref="GizmoHandles"/> reports.</summary>
    static readonly string[] GizmoAxisNames = ["X", "Y", "Z"];
    const string GizmoViewHandle = "View";

    enum GizmoShapeKind { Axis, Plane, Circle, Ring }

    /// <summary>One drawable, hit-testable handle of the gizmo, in world space.</summary>
    sealed class GizmoShape
    {
        public string Handle = "";
        public GizmoShapeKind Kind;
        public Vector4 Color;
        public Vector3 Axis;                      // Axis / Ring: the world axis it works about
        public Vector3 Normal;                    // Plane / Circle: the plane it slides in
        public Vector3 End;                       // Axis: the arrow tip or the cube's centre
        public bool Arrow;                        // Axis: a cone at End (Move)
        public bool Cube;                         // Axis: a camera-facing square at End (Scale)
        public Vector3[] Corners = [];            // Plane: the four corners
        public Vector3[] Ring = [];               // Circle / Ring: the closed world polyline
        public float RingPx;                      // Circle / camera-facing Ring: its screen radius
        public Vector3 ScaleAxes = Vector3.One;   // which axes a scale drag multiplies
    }

    /// <summary>The whole gizmo for one frame: where it sits, how big it is and its handles.</summary>
    sealed class GizmoLayout
    {
        public Vector3 Pivot;
        public float Radius;
        public float Stroke;
        public Vector3 Right = Vector3.UnitX;
        public Vector3 Up = Vector3.UnitY;
        public Vector3 Forward = Vector3.UnitZ;
        public List<GizmoShape> Shapes = [];
    }

    /// <summary>A running gizmo drag. The pivot and the press's measurements are frozen here, so a
    /// preview that moves the target cannot move the drag's own frame of reference.</summary>
    sealed class GizmoDrag
    {
        public string Handle = "";
        public TransformTool Tool;
        public int? MeshIndex;
        public GizmoShapeKind Kind;
        public Vector3 Pivot;
        public Vector2 PivotScreen;
        public Vector3 Axis;
        public Vector3 Normal;
        public Vector3 ScaleAxes = Vector3.One;
        public float StartParam;
        public Vector3? StartHit;
        public Vector3 Delta;
        public float LastScreenAngle;
        public float TurnedOnScreen;
        public float Angle;
        public float StartRadiusPx;
        public float Ratio = 1f;
        public bool Moved;
    }

    TransformTool _gizmoTool = TransformTool.Move;
    GizmoTarget? _gizmoTarget;
    string? _gizmoHover;
    GizmoDrag? _gizmoDrag;

    /// <summary>What the gizmo acts on, or null when nothing is being edited (no gizmo is drawn).</summary>
    public GizmoTarget? GizmoTarget => _gizmoTarget;

    /// <summary>The gizmo in use; Move until the dock says otherwise.</summary>
    public TransformTool GizmoTool => _gizmoTool;

    /// <summary>The handle under the pointer ("X", "XY", "View", …), or null.</summary>
    public string? GizmoHover => _gizmoHover;

    /// <summary>True between a press on a handle and its release (or its Escape).</summary>
    public bool GizmoDragging => _gizmoDrag != null;

    /// <summary>The projected grab point of every visible handle, for the tests and for anything else
    /// that needs to aim at one: "X", "Y", "Z" (the arrow tips, the cube centres or a ring's
    /// screen-rightmost point), "XY", "XZ", "YZ" (the plane squares) and "View" (Move's centre circle,
    /// the outer white ring for Rotate and Scale, both at their rightmost point). Recomputed on each
    /// read, so it follows the camera without waiting for a rebuild.</summary>
    public IReadOnlyList<(string Handle, Vector2 Screen)> GizmoHandles => ProjectGizmoHandles(BuildGizmoLayout());

    /// <summary>Raised while a gizmo drag previews, commits or is cancelled. The window applies it to
    /// the model; <see cref="ToolState"/> itself never edits the model.</summary>
    public event Action<GizmoEdit>? GizmoChanged;

    /// <summary>
    /// Points the gizmo at <paramref name="target"/> with <paramref name="tool"/>, or hides it with a
    /// null target. The window calls it from the Edit model / Edit nodes toggles, the three tool
    /// buttons, <c>SelectMesh</c>, <c>LeaveMeshMode</c>, the load hook and after every applied
    /// transform, so a node's pivot follows its new centre. A running drag is cancelled first.
    /// </summary>
    public void SetGizmo(TransformTool tool, GizmoTarget? target)
    {
        if (_gizmoDrag != null) CancelGizmoDrag();
        if (_gizmoTool == tool && _gizmoTarget == target) return;
        _gizmoTool = tool;
        _gizmoTarget = target;
        _gizmoHover = null;
        Rebuild();
    }

    // ---- geometry ------------------------------------------------------------------------

    /// <summary>The gizmo as it stands this frame, or null when there is nothing to draw (no target,
    /// not in Mesh mode, or the viewport has no size yet).</summary>
    GizmoLayout? BuildGizmoLayout()
    {
        if (!MeshMode || _gizmoTarget is not { } target) return null;
        float heightPx = (float)_viewport.Bounds.Height;
        if (heightPx <= 1f) return null;

        // A Move drag carries the gizmo with the target; Rotate and Scale keep it on the pivot.
        var pivot = target.Pivot + (_gizmoDrag is { Tool: TransformTool.Move } drag ? drag.Delta : Vector3.Zero);
        var camera = _viewport.Camera;
        float unitsPerPx = GizmoMath.UnitsPerPixel(Vector3.Distance(camera.Eye, pivot), camera.FovY, heightPx);
        if (unitsPerPx <= 0f) return null;

        var forward = camera.Forward;
        var right = camera.Right;
        var up = camera.Up;
        var layout = new GizmoLayout
        {
            Pivot = pivot,
            Radius = GizmoRadiusPx * unitsPerPx,
            Stroke = GizmoStrokePx * unitsPerPx,
            Right = right,
            Up = up,
            Forward = forward,
        };
        switch (_gizmoTool)
        {
            case TransformTool.Rotate: AddRotateShapes(layout); break;
            case TransformTool.Scale: AddScaleShapes(layout); break;
            default: AddMoveShapes(layout); break;
        }
        return layout;
    }

    /// <summary>Move: three axis arrows, the three plane squares and the white centre circle.</summary>
    void AddMoveShapes(GizmoLayout layout)
    {
        for (int i = 0; i < 3; i++)
        {
            var axis = GizmoAxis(i);
            layout.Shapes.Add(new GizmoShape
            {
                Handle = GizmoAxisNames[i],
                Kind = GizmoShapeKind.Axis,
                Color = GizmoAxisColor(i),
                Axis = axis,
                End = layout.Pivot + axis * layout.Radius,
                Arrow = true,
                ScaleAxes = axis,
            });
        }
        AddPlaneShapes(layout);
        layout.Shapes.Add(new GizmoShape
        {
            Handle = GizmoViewHandle,
            Kind = GizmoShapeKind.Circle,
            Color = GizmoWhiteColor,
            Normal = -layout.Forward,
            Ring = GizmoRing(layout.Pivot, layout.Right, layout.Up, layout.Radius * GizmoViewCircle),
            RingPx = GizmoRadiusPx * GizmoViewCircle,
        });
    }

    /// <summary>
    /// Rotate: the three axis rings and the white ring in the plane facing the camera — except for a
    /// <see cref="GizmoTarget.YawOnly"/> target, the whole model, which gets the ONE horizontal ring
    /// (handle "Y", file Y, the blue ring lying in the floor plane) at the same radius, stroke and
    /// colour as ever and no white ring at all: the building may only be turned about the vertical
    /// through its origin (UI-R22, the user's request of 2026-09-24 — "Let's allow rotating the entire
    /// mesh only on the floor plane"), and a turn about the view axis off the white ring would tilt it,
    /// so that ring goes with the other two. Nothing else in the tool needs a rule — the hover, the hit
    /// test and <see cref="GizmoHandles"/> all read the shapes this method adds, so the drag maths of
    /// the "Y" ring and the 5° snapping are exactly what they were.
    /// </summary>
    void AddRotateShapes(GizmoLayout layout)
    {
        bool yawOnly = _gizmoTarget is { YawOnly: true };
        for (int i = 0; i < 3; i++)
        {
            if (yawOnly && i != 1) continue;
            layout.Shapes.Add(new GizmoShape
            {
                Handle = GizmoAxisNames[i],
                Kind = GizmoShapeKind.Ring,
                Color = GizmoAxisColor(i),
                Axis = GizmoAxis(i),
                Ring = GizmoRing(layout.Pivot, GizmoAxis((i + 1) % 3), GizmoAxis((i + 2) % 3), layout.Radius),
            });
        }
        if (!yawOnly) AddOuterRing(layout);
    }

    /// <summary>Scale: three axis lines ending in cubes, the plane squares and the white ring.</summary>
    void AddScaleShapes(GizmoLayout layout)
    {
        for (int i = 0; i < 3; i++)
        {
            var axis = GizmoAxis(i);
            layout.Shapes.Add(new GizmoShape
            {
                Handle = GizmoAxisNames[i],
                Kind = GizmoShapeKind.Axis,
                Color = GizmoAxisColor(i),
                Axis = axis,
                End = layout.Pivot + axis * (layout.Radius * GizmoScaleAxis),
                Cube = true,
                ScaleAxes = axis,
            });
        }
        AddPlaneShapes(layout);
        AddOuterRing(layout);
    }

    /// <summary>The white ring of radius 1.2 R facing the camera: the view rotation and the uniform
    /// scale.</summary>
    void AddOuterRing(GizmoLayout layout)
    {
        layout.Shapes.Add(new GizmoShape
        {
            Handle = GizmoViewHandle,
            Kind = GizmoShapeKind.Ring,
            Color = GizmoWhiteColor,
            Axis = -layout.Forward,
            Normal = -layout.Forward,
            Ring = GizmoRing(layout.Pivot, layout.Right, layout.Up, layout.Radius * GizmoOuterRing),
            RingPx = GizmoRadiusPx * GizmoOuterRing,
        });
    }

    /// <summary>The three plane squares, each in the colour of the axis perpendicular to it (the XY
    /// square in Z's colour) as Blender draws them.</summary>
    void AddPlaneShapes(GizmoLayout layout)
    {
        float half = layout.Radius * GizmoPlaneSide * .5f;
        float offset = layout.Radius * GizmoPlaneOffset;
        (string Handle, int First, int Second, int Normal)[] planes =
            [("XY", 0, 1, 2), ("XZ", 0, 2, 1), ("YZ", 1, 2, 0)];
        foreach (var (handle, first, second, normal) in planes)
        {
            var a = GizmoAxis(first);
            var b = GizmoAxis(second);
            var centre = layout.Pivot + a * offset + b * offset;
            var color = GizmoAxisColor(normal);
            layout.Shapes.Add(new GizmoShape
            {
                Handle = handle,
                Kind = GizmoShapeKind.Plane,
                Color = new Vector4(color.X, color.Y, color.Z, GizmoPlaneAlpha),
                Normal = GizmoAxis(normal),
                Corners =
                [
                    centre - a * half - b * half,
                    centre + a * half - b * half,
                    centre + a * half + b * half,
                    centre - a * half + b * half,
                ],
                ScaleAxes = a + b,
            });
        }
    }

    static Vector3 GizmoAxis(int index) => index switch
    {
        0 => Vector3.UnitX,
        1 => Vector3.UnitY,
        _ => Vector3.UnitZ,
    };

    static Vector4 GizmoAxisColor(int index) => index switch
    {
        0 => GizmoXColor,
        1 => GizmoYColor,
        _ => GizmoZColor,
    };

    static Vector3[] GizmoRing(Vector3 centre, Vector3 u, Vector3 v, float radius)
    {
        var points = new Vector3[GizmoRingSegments];
        for (int i = 0; i < points.Length; i++)
        {
            float angle = i / (float)points.Length * MathF.PI * 2f;
            points[i] = centre + u * (MathF.Cos(angle) * radius) + v * (MathF.Sin(angle) * radius);
        }
        return points;
    }

    // ---- drawing -------------------------------------------------------------------------

    /// <summary>Puts the gizmo into <see cref="OverlayBatch.Gizmo"/> as triangles: ribbons for every
    /// stroke (ANGLE ignores a GL line width), filled squares for the planes. While a drag runs only
    /// the dragged handle and the pivot dot are drawn.</summary>
    void AddGizmo(OverlayBatch batch)
    {
        var layout = BuildGizmoLayout();
        if (layout == null) return;
        string? active = _gizmoDrag?.Handle ?? _gizmoHover;
        foreach (var shape in layout.Shapes)
        {
            if (_gizmoDrag != null && shape.Handle != _gizmoDrag.Handle) continue;
            var color = shape.Handle == active ? GizmoHighlight(shape.Color) : shape.Color;
            EmitGizmoShape(batch, layout, shape, color);
        }
        if (_gizmoTool == TransformTool.Rotate || _gizmoDrag != null)
            AddGizmoSquare(batch, layout, layout.Pivot, layout.Radius * GizmoPivotDot, GizmoWhiteColor);
    }

    /// <summary>The hovered or dragged handle: half way to white, fully opaque.</summary>
    static Vector4 GizmoHighlight(Vector4 color) =>
        new((color.X + 1f) * .5f, (color.Y + 1f) * .5f, (color.Z + 1f) * .5f, 1f);

    void EmitGizmoShape(OverlayBatch batch, GizmoLayout layout, GizmoShape shape, Vector4 color)
    {
        switch (shape.Kind)
        {
            case GizmoShapeKind.Axis:
                if (shape.Arrow)
                {
                    var head = shape.End - shape.Axis * (layout.Radius * GizmoArrowLength);
                    AddGizmoRibbon(batch, layout, layout.Pivot, head, layout.Stroke, color);
                    AddGizmoCone(batch, layout, head, shape.End, layout.Radius * GizmoArrowWidth * .5f, color);
                }
                else
                {
                    AddGizmoRibbon(batch, layout, layout.Pivot, shape.End, layout.Stroke, color);
                    if (shape.Cube) AddGizmoSquare(batch, layout, shape.End, layout.Radius * GizmoCubeSide, color);
                }
                return;
            case GizmoShapeKind.Plane:
                AddGizmoQuad(batch, shape.Corners, color);
                return;
            default:
                for (int i = 0; i < shape.Ring.Length; i++)
                    AddGizmoRibbon(batch, layout, shape.Ring[i], shape.Ring[(i + 1) % shape.Ring.Length], layout.Stroke, color);
                return;
        }
    }

    /// <summary>One stroke: a camera-facing strip <paramref name="width"/> wide from a to b.</summary>
    static void AddGizmoRibbon(OverlayBatch batch, GizmoLayout layout, Vector3 a, Vector3 b, float width, Vector4 color)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1e-9f) return;
        along /= length;
        var side = Vector3.Cross(along, layout.Forward);
        if (side.LengthSquared() < 1e-12f) side = Vector3.Cross(along, layout.Up);
        if (side.LengthSquared() < 1e-12f) return;
        side = Vector3.Normalize(side) * (width * .5f);
        AddGizmoQuad(batch, [a - side, a + side, b + side, b - side], color);
    }

    static void AddGizmoQuad(OverlayBatch batch, Vector3[] corners, Vector4 color)
    {
        if (corners.Length < 4) return;
        batch.Gizmo.Add(new OverlayTriangle(corners[0], corners[1], corners[2], color));
        batch.Gizmo.Add(new OverlayTriangle(corners[0], corners[2], corners[3], color));
    }

    /// <summary>A camera-facing square of side <paramref name="side"/> (the scale cubes, the pivot dot).</summary>
    static void AddGizmoSquare(OverlayBatch batch, GizmoLayout layout, Vector3 centre, float side, Vector4 color)
    {
        var u = layout.Right * (side * .5f);
        var v = layout.Up * (side * .5f);
        AddGizmoQuad(batch, [centre - u - v, centre + u - v, centre + u + v, centre - u + v], color);
    }

    /// <summary>An arrow head: an eight-segment fan from the base circle to the tip.</summary>
    static void AddGizmoCone(OverlayBatch batch, GizmoLayout layout, Vector3 baseCentre, Vector3 tip, float radius, Vector4 color)
    {
        var axis = tip - baseCentre;
        if (axis.LengthSquared() < 1e-12f) return;
        axis = Vector3.Normalize(axis);
        var u = Vector3.Cross(axis, layout.Up);
        if (u.LengthSquared() < 1e-12f) u = Vector3.Cross(axis, layout.Right);
        if (u.LengthSquared() < 1e-12f) return;
        u = Vector3.Normalize(u);
        var v = Vector3.Cross(axis, u);
        for (int i = 0; i < GizmoConeSegments; i++)
        {
            float a0 = i / (float)GizmoConeSegments * MathF.PI * 2f;
            float a1 = (i + 1) / (float)GizmoConeSegments * MathF.PI * 2f;
            var p0 = baseCentre + u * (MathF.Cos(a0) * radius) + v * (MathF.Sin(a0) * radius);
            var p1 = baseCentre + u * (MathF.Cos(a1) * radius) + v * (MathF.Sin(a1) * radius);
            batch.Gizmo.Add(new OverlayTriangle(p0, p1, tip, color));
            batch.Gizmo.Add(new OverlayTriangle(p0, p1, baseCentre, color));
        }
    }

    // ---- hover and hit test (screen space) ------------------------------------------------

    List<(string Handle, Vector2 Screen)> ProjectGizmoHandles(GizmoLayout? layout)
    {
        var result = new List<(string, Vector2)>();
        if (layout == null) return result;
        foreach (var shape in layout.Shapes)
        {
            var point = shape.Kind is GizmoShapeKind.Ring or GizmoShapeKind.Circle
                ? RightmostOnScreen(shape.Ring)
                : _viewport.ToScreen(GizmoGrabPoint(shape));
            if (point is { } screen) result.Add((shape.Handle, screen));
        }
        return result;
    }

    static Vector3 GizmoGrabPoint(GizmoShape shape)
    {
        if (shape.Kind == GizmoShapeKind.Plane && shape.Corners.Length == 4)
            return (shape.Corners[0] + shape.Corners[1] + shape.Corners[2] + shape.Corners[3]) * .25f;
        return shape.End;
    }

    /// <summary>The screen-rightmost projected point of a ring, which is where a test aims at it.</summary>
    Vector2? RightmostOnScreen(Vector3[] ring)
    {
        Vector2? best = null;
        foreach (var point in ring)
        {
            if (_viewport.ToScreen(point) is not { } screen) continue;
            if (best == null || screen.X > best.Value.X) best = screen;
        }
        return best;
    }

    /// <summary>The handle under the pointer, in the priority the design fixes: the view circle, then
    /// the plane squares, the arrows and cubes, the axis rings and the white ring last.</summary>
    string? GizmoHitTest(Vector2 pointer, GizmoLayout layout)
    {
        if (_viewport.ToScreen(layout.Pivot) is not { } pivot) return null;

        foreach (var shape in layout.Shapes)
        {
            if (shape.Kind != GizmoShapeKind.Circle) continue;
            if (Vector2.Distance(pointer, pivot) <= shape.RingPx + GizmoRingHitPx) return shape.Handle;
        }
        foreach (var shape in layout.Shapes)
        {
            if (shape.Kind != GizmoShapeKind.Plane) continue;
            if (GizmoPolygonHit(shape.Corners, pointer)) return shape.Handle;
        }
        foreach (var shape in layout.Shapes)
        {
            if (shape.Kind != GizmoShapeKind.Axis) continue;
            if (_viewport.ToScreen(shape.End) is not { } end) continue;
            if (GizmoMath.PointSegmentPx(pointer, pivot, end) <= GizmoAxisHitPx) return shape.Handle;
        }
        foreach (var shape in layout.Shapes)
        {
            if (shape.Kind != GizmoShapeKind.Ring || shape.RingPx > 0f) continue;
            if (GizmoRingHit(shape, pointer)) return shape.Handle;
        }
        foreach (var shape in layout.Shapes)
        {
            if (shape.Kind != GizmoShapeKind.Ring || shape.RingPx <= 0f) continue;
            // The white ring faces the camera, so every point of it projects at the same scale and its
            // screen radius is exactly 1.2 R in pixels.
            if (MathF.Abs(Vector2.Distance(pointer, pivot) - shape.RingPx) <= GizmoRingHitPx) return shape.Handle;
        }
        return null;
    }

    bool GizmoPolygonHit(Vector3[] corners, Vector2 pointer)
    {
        var projected = new List<Vector2>(corners.Length);
        foreach (var corner in corners)
        {
            if (_viewport.ToScreen(corner) is not { } screen) return false;
            projected.Add(screen);
        }
        return PointInPolygon(pointer, projected);
    }

    bool GizmoRingHit(GizmoShape shape, Vector2 pointer)
    {
        var projected = new List<Vector2>(shape.Ring.Length);
        foreach (var point in shape.Ring)
            if (_viewport.ToScreen(point) is { } screen) projected.Add(screen);
        return projected.Count >= 2 && GizmoMath.PolylineDistancePx(pointer, projected) <= GizmoRingHitPx;
    }

    /// <summary>Tracks the hovered handle on every pointer move (button or not) and redraws only when
    /// it changed. The camera logic is untouched: the caller returns false.</summary>
    void UpdateGizmoHover(Point logical)
    {
        var layout = BuildGizmoLayout();
        string? hover = layout == null ? null : GizmoHitTest(Pointer(logical), layout);
        if (hover == _gizmoHover) return;
        _gizmoHover = hover;
        Rebuild();
    }

    // ---- dragging ------------------------------------------------------------------------

    /// <summary>Starts a gizmo drag when a handle is under the pointer. True means the viewport must
    /// neither pick a node nor orbit.</summary>
    bool BeginGizmoDrag(Point logical)
    {
        if (_gizmoTarget is not { } target) return false;
        var layout = BuildGizmoLayout();
        if (layout == null) return false;
        var pointer = Pointer(logical);
        string? handle = GizmoHitTest(pointer, layout);
        if (handle == null) return false;
        var shape = layout.Shapes.First(s => s.Handle == handle);
        if (_viewport.ToScreen(layout.Pivot) is not { } pivotScreen) return false;
        var ray = _viewport.PickRay(logical);

        var drag = new GizmoDrag
        {
            Handle = handle,
            Tool = _gizmoTool,
            MeshIndex = target.MeshIndex,
            Kind = shape.Kind,
            Pivot = layout.Pivot,
            PivotScreen = pivotScreen,
            Axis = shape.Axis,
            Normal = shape.Kind == GizmoShapeKind.Circle ? -layout.Forward : shape.Normal,
            ScaleAxes = shape.ScaleAxes,
        };
        switch (_gizmoTool)
        {
            case TransformTool.Move:
                if (shape.Kind == GizmoShapeKind.Axis)
                    drag.StartParam = GizmoMath.AxisParameter(ray, drag.Pivot, drag.Axis);
                else
                    drag.StartHit = GizmoMath.PlaneHit(ray, drag.Pivot, drag.Normal);
                break;
            case TransformTool.Rotate:
                drag.LastScreenAngle = GizmoMath.ScreenAngle(pointer, pivotScreen);
                break;
            case TransformTool.Scale:
                drag.StartRadiusPx = Vector2.Distance(pointer, pivotScreen);
                break;
        }
        _gizmoDrag = drag;
        _gizmoHover = handle;
        Rebuild();
        return true;
    }

    /// <summary>One pointer move inside a drag: recompute the whole-drag transform and preview it.</summary>
    void MoveGizmoDrag(Point logical)
    {
        var drag = _gizmoDrag;
        if (drag == null) return;
        var pointer = Pointer(logical);
        var ray = _viewport.PickRay(logical);
        switch (drag.Tool)
        {
            case TransformTool.Move:
                if (drag.Kind == GizmoShapeKind.Axis)
                {
                    float t = GizmoMath.AxisParameter(ray, drag.Pivot, drag.Axis, drag.StartParam);
                    drag.Delta = GizmoMath.SnapMove(drag.Axis * (t - drag.StartParam), SnapStep);
                }
                else if (drag.StartHit is { } start && GizmoMath.PlaneHit(ray, drag.Pivot, drag.Normal) is { } hit)
                {
                    drag.Delta = GizmoMath.SnapMove(hit - start, SnapStep);
                }
                // The floor rule (UI-R21 Design 5): however far down the pointer asks the target to go,
                // it stops where its own bounds would reach the floor. This is applied AFTER the snap —
                // the clamp wins, so a snapped drag stops exactly on the floor rather than a step below
                // it — and it covers all three Move handles, the axis arrows, the plane squares and the
                // view circle, since they all land here. BuildGizmoLayout draws the gizmo at
                // pivot + Delta, so the handles stop with the target.
                if (_gizmoTarget is { } moveTarget)
                    drag.Delta.Y = MathF.Max(drag.Delta.Y, -moveTarget.MaxDown);
                break;
            case TransformTool.Rotate:
            {
                float angle = GizmoMath.ScreenAngle(pointer, drag.PivotScreen);
                drag.TurnedOnScreen += GizmoMath.Wrap(angle - drag.LastScreenAngle);
                drag.LastScreenAngle = angle;
                var camera = _viewport.Camera;
                // SceneTransform uses right-handed rotations. C3D's left-handed
                // projection reverses their apparent winding on screen.
                float screenTurn = camera.UseGameProjection ? -drag.TurnedOnScreen : drag.TurnedOnScreen;
                float world = GizmoMath.RotationAngle(screenTurn, drag.Axis, camera.Forward);
                drag.Angle = SnapStep > 0f ? GizmoMath.SnapRotation(world) : world;
                break;
            }
            case TransformTool.Scale:
            {
                float ratio = GizmoMath.ScaleRatio(drag.StartRadiusPx, Vector2.Distance(pointer, drag.PivotScreen));
                drag.Ratio = SnapStep > 0f ? GizmoMath.SnapScale(ratio) : ratio;
                break;
            }
        }

        var matrix = GizmoMatrixOf(drag);
        // A press that has not moved yet leaves the model alone, so clicking a handle never dirties it.
        if (!drag.Moved && matrix.IsIdentity) return;
        drag.Moved = true;
        GizmoChanged?.Invoke(drag.Tool == TransformTool.Rotate
            ? new GizmoEdit(matrix, drag.MeshIndex, GizmoPhase.Preview, drag.Axis, drag.Angle)
            : new GizmoEdit(matrix, drag.MeshIndex, GizmoPhase.Preview));
        Rebuild();
    }

    /// <summary>The release: keep the transform (a drag that never moved is cancelled instead).</summary>
    void CommitGizmoDrag()
    {
        var drag = _gizmoDrag;
        if (drag == null) return;
        _gizmoDrag = null;
        _gizmoHover = null;
        var phase = drag.Moved ? GizmoPhase.Commit : GizmoPhase.Cancel;
        GizmoChanged?.Invoke(drag.Tool == TransformTool.Rotate
            ? new GizmoEdit(GizmoMatrixOf(drag), drag.MeshIndex, phase, drag.Axis, drag.Angle)
            : new GizmoEdit(GizmoMatrixOf(drag), drag.MeshIndex, phase));
        Rebuild();
    }

    /// <summary>Escape, a right press during a drag, or a mode switch: throw the drag away.</summary>
    void CancelGizmoDrag()
    {
        var drag = _gizmoDrag;
        if (drag == null) return;
        _gizmoDrag = null;
        _gizmoHover = null;
        GizmoChanged?.Invoke(drag.Tool == TransformTool.Rotate
            ? new GizmoEdit(GizmoMatrixOf(drag), drag.MeshIndex, GizmoPhase.Cancel, drag.Axis, drag.Angle)
            : new GizmoEdit(GizmoMatrixOf(drag), drag.MeshIndex, GizmoPhase.Cancel));
        Rebuild();
    }

    static Matrix4x4 GizmoMatrixOf(GizmoDrag drag) => drag.Tool switch
    {
        TransformTool.Move => GizmoMath.MoveMatrix(drag.Delta),
        TransformTool.Rotate => GizmoMath.RotateMatrix(drag.Pivot, drag.Axis, drag.Angle),
        _ => GizmoMath.ScaleMatrix(drag.Pivot, new Vector3(
            drag.ScaleAxes.X != 0f ? drag.Ratio : 1f,
            drag.ScaleAxes.Y != 0f ? drag.Ratio : 1f,
            drag.ScaleAxes.Z != 0f ? drag.Ratio : 1f)),
    };
}
