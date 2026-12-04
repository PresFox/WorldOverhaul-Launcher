using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>Which of the three whole-model transforms a document edit comes from (UI-R20).</summary>
public enum SpatialTransformKind { Move, Rotate, Scale }

/// <summary>
/// The building.ini half of a whole-model transform (UI-R20): the gizmo moves, turns or scales the
/// NMF, and this carries the objects of building.ini along with it, rewriting only the coordinate
/// lines that change so every untouched line stays byte-identical.
/// <para>
/// Which object follows which transform is the one table <see cref="Follows"/>: a Move and a Rotate
/// carry every spatial object (connections, dead squares and strips, every marker kind, the vehicle
/// roads, and the generated graph is regenerated from the moved roads); a Scale carries only the
/// STRUCTURAL footprint the game flattens — the dead squares and strips — and leaves connections,
/// markers, roads and the graph byte-identical. That is the user's rule of 2026-09-24: "when
/// scaling, do scale structural things on the model, but do not scale game objects like
/// connections, vehicle stations, routing points etc." Changing it for one kind is one line there.
/// </para>
/// </summary>
public static class SpatialTransform
{
    /// <summary>How close a matrix component must be to its ideal value to count as that axis.</summary>
    const float AxisTolerance = 1e-4f;

    /// <summary>The classes of building.ini object a whole-model transform can carry. One line each
    /// in <see cref="Follows"/>, so the user's rule is a one-line change per kind.</summary>
    enum ObjectClass
    {
        Connection, DeadSquare, DeadStrip,
        MarkerPoint, MarkerSegment, MarkerRect, MarkerBox, MarkerPolyline, MarkerPlane,
        Road,
    }

    /// <summary>The rule of UI-R20: structural objects follow every transform, game objects follow a
    /// Move and a Rotate but never a Scale.</summary>
    static bool Follows(ObjectClass what, SpatialTransformKind kind) => what switch
    {
        ObjectClass.DeadSquare => true,                                     // structural: the flattened footprint
        ObjectClass.DeadStrip => true,                                      // structural: the flattened footprint
        ObjectClass.Connection => kind != SpatialTransformKind.Scale,       // road / rail / pipe ends
        ObjectClass.MarkerPoint => kind != SpatialTransformKind.Scale,      // particles, doors, detour and entry points
        ObjectClass.MarkerSegment => kind != SpatialTransformKind.Scale,    // stations, parkings, worker lines
        ObjectClass.MarkerRect => kind != SpatialTransformKind.Scale,       // free-space and worker rectangles
        ObjectClass.MarkerBox => kind != SpatialTransformKind.Scale,        // resource piles (their scale fields are never touched)
        ObjectClass.MarkerPolyline => kind != SpatialTransformKind.Scale,   // caption paths
        ObjectClass.MarkerPlane => kind != SpatialTransformKind.Scale,      // the water storage height
        ObjectClass.Road => kind != SpatialTransformKind.Scale,             // $VEHICLE_ROAD and the graph generated from it
        _ => false,
    };

    static ObjectClass ClassOf(SpatialKind kind) => kind switch
    {
        SpatialKind.Point => ObjectClass.MarkerPoint,
        SpatialKind.Segment => ObjectClass.MarkerSegment,
        SpatialKind.Rect => ObjectClass.MarkerRect,
        SpatialKind.Box => ObjectClass.MarkerBox,
        SpatialKind.Polyline => ObjectClass.MarkerPolyline,
        _ => ObjectClass.MarkerPlane,
    };

    /// <summary>Applies <paramref name="matrix"/> (row-vector convention, file axes, the WHOLE
    /// transform from the drag start) to every building.ini object that follows a
    /// <paramref name="kind"/> transform, rewriting only the coordinate lines that change, then
    /// regenerates the vehicle graph block when roads moved. Returns the same instance when
    /// nothing changes. Never throws for a malformed object: that object is left as it is.</summary>
    public static BuildingDocument Apply(BuildingDocument document, Matrix4x4 matrix, SpatialTransformKind kind)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (matrix.IsIdentity) return document;

        // Everything is read from the input document once. The writers below are in-place line
        // rewrites, so these line indices stay valid for the whole pass.
        var connections = Read(() => ConnectionModel.Parse(document.Text.Texts), Array.Empty<Connection>());
        var assemblies = Read(() => AssemblyModel.Parse(document.Text.Texts), Array.Empty<Assembly>());
        var markers = Read(() => MarkerModel.MarkersFrom(document, null, AssemblyModel.BuiltInLines(connections, assemblies)),
            Array.Empty<Marker>());
        var roads = Read(() => RoadModel.RoadsFrom(document), Array.Empty<VehicleRoad>());

        var next = document;

        if (Follows(ObjectClass.Connection, kind))
            foreach (var connection in connections)
                next = Safe(next, d => ConnectionModel.WriteCoordinates(d, connection,
                    Point(matrix, connection.Front), Point(matrix, connection.Back)));

        foreach (var assembly in assemblies)
        {
            var what = assembly.Kind == AssemblyKind.Square ? ObjectClass.DeadSquare : ObjectClass.DeadStrip;
            if (!Follows(what, kind)) continue;
            next = Safe(next, d => WriteAssembly(d, matrix, assembly));
        }

        foreach (var marker in markers)
        {
            if (!Follows(ClassOf(marker.Kind), kind)) continue;
            next = Safe(next, d => WriteMarker(d, matrix, marker));
        }

        bool roadsMoved = false;
        if (Follows(ObjectClass.Road, kind))
            foreach (var road in roads)
                foreach (var (which, point, line) in RoadPoints(road))
                {
                    var moved = Safe(next, d => RoadModel.MovePointLine(d, road, which, Point(matrix, point), null, keepBind: true));
                    // MovePointLine rebuilds the document even when the text is the same, so the
                    // one line it writes decides whether this road really moved.
                    if (line < 0 || line >= next.Text.Texts.Count || line >= moved.Text.Texts.Count
                        || string.Equals(moved.Text.Texts[line], next.Text.Texts[line], StringComparison.Ordinal)) continue;
                    next = moved;
                    roadsMoved = true;
                }

        // The graph is generated from the roads, so it is rewritten last: it inserts and removes
        // lines, which the in-place rewrites above must not see. A document without roads never
        // gets a graph block, so nothing happens here when nothing moved.
        if (roadsMoved) next = Safe(next, d => RoadsAnalysis.Commit(d).Document);
        return next;
    }

    /// <summary>The road's point lines that exist: which end, the point and the file line.</summary>
    static IEnumerable<(string Which, Vector3 Point, int Line)> RoadPoints(VehicleRoad road)
    {
        if (road.Start is { } start && road.LineOf.Start is int startLine) yield return ("start", start, startLine);
        if (road.End is { } end && road.LineOf.End is int endLine) yield return ("end", end, endLine);
        if (road.Control is { } control && road.LineOf.Curve is int curveLine) yield return ("control", control, curveLine);
    }

    // ---- the per-object rules --------------------------------------------------------------

    static BuildingDocument WriteAssembly(BuildingDocument document, Matrix4x4 matrix, Assembly assembly)
    {
        if (assembly.Kind == AssemblyKind.Strip)
        {
            // A strip is a segment at one height: both ends move, and the height it writes is the
            // mean of the two transformed heights (the two lines share one value).
            var a = Point(matrix, new Vector3(assembly.A.X, assembly.Height, assembly.A.Y));
            var b = Point(matrix, new Vector3(assembly.B.X, assembly.Height, assembly.B.Y));
            return AssemblyModel.Write(document, assembly, new Vector2(a.X, a.Z), new Vector2(b.X, b.Z), (a.Y + b.Y) / 2f);
        }
        // A square is an axis-aligned rectangle; its height line (water squares only) takes the
        // transformed height of the corner that stays the A corner.
        var (low, high) = TransformRectangle(matrix,
            new Vector3(assembly.A.X, assembly.Height, assembly.A.Y),
            new Vector3(assembly.B.X, assembly.Height, assembly.B.Y));
        return AssemblyModel.Write(document, assembly, new Vector2(low.X, low.Z), new Vector2(high.X, high.Z), low.Y);
    }

    static BuildingDocument WriteMarker(BuildingDocument document, Matrix4x4 matrix, Marker marker)
    {
        if (marker.Kind == SpatialKind.Rect && marker.Points.Count >= 2)
        {
            var (a, b) = TransformRectangle(matrix, marker.Points[0], marker.Points[1]);
            return MarkerModel.ApplyPoints(document, marker, new[] { a, b });
        }

        // Point, Segment, Polyline: every point through the matrix. A Plane's representative point
        // is (0, height, 0), and only its height field is written back.
        var points = new Vector3[marker.Points.Count];
        for (int i = 0; i < points.Length; i++) points[i] = Point(matrix, marker.Points[i]);
        var next = MarkerModel.ApplyPoints(document, marker, points);

        if (marker.Kind != SpatialKind.Box || marker.Spatial.Rotation == null) return next;
        // A box cannot tilt, so it follows a rotation about the vertical axis by turning its own
        // rotation field; any other rotation only moves its point. Its scale fields are never
        // touched. A move and a scale yield a yaw of 0, which writes nothing.
        float yaw = IsAboutVertical(matrix) ? Yaw(matrix) : 0f;
        if (yaw == 0f) return next;
        return MarkerModel.ApplyRotation(next, marker, GizmoMath.Wrap(marker.Rotation + yaw));
    }

    /// <summary>
    /// Transforms the axis-aligned rectangle whose opposite corners are <paramref name="a"/> and
    /// <paramref name="b"/> (with their own heights), and returns two opposite corners of the
    /// axis-aligned BOUNDS of the transformed rectangle. A move, a positive scale and a multiple of
    /// 90 degrees keep a rectangle axis aligned, so for those the result is exactly the transformed
    /// corners; at any other angle a rectangle cannot stay axis aligned and the result is the
    /// ENCLOSING rectangle, which is larger than the input. The corner roles are kept: A takes the
    /// bounds it is on the low or high side of, so a move never swaps the two lines.
    /// </summary>
    static (Vector3 A, Vector3 B) TransformRectangle(Matrix4x4 matrix, Vector3 a, Vector3 b)
    {
        // The two corners the document names keep their own heights; the two it does not name sit
        // between them, which is what a rectangle drawn at two heights means.
        float mean = (a.Y + b.Y) / 2f;
        var ta = Point(matrix, a);
        var tb = Point(matrix, b);
        var tc = Point(matrix, new Vector3(b.X, mean, a.Z));
        var td = Point(matrix, new Vector3(a.X, mean, b.Z));
        float x0 = MathF.Min(MathF.Min(ta.X, tb.X), MathF.Min(tc.X, td.X));
        float x1 = MathF.Max(MathF.Max(ta.X, tb.X), MathF.Max(tc.X, td.X));
        float z0 = MathF.Min(MathF.Min(ta.Z, tb.Z), MathF.Min(tc.Z, td.Z));
        float z1 = MathF.Max(MathF.Max(ta.Z, tb.Z), MathF.Max(tc.Z, td.Z));
        bool aLowX = ta.X <= tb.X, aLowZ = ta.Z <= tb.Z;
        return (new Vector3(aLowX ? x0 : x1, ta.Y, aLowZ ? z0 : z1),
                new Vector3(aLowX ? x1 : x0, tb.Y, aLowZ ? z1 : z0));
    }

    // ---- the maths --------------------------------------------------------------------------

    /// <summary>A world point through the whole matrix (row-vector convention, as
    /// <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>), computed in double with the same 1e-9
    /// snap <c>SceneTransform</c> uses on the model, so multiples of 90 degrees stay exact.</summary>
    static Vector3 Point(Matrix4x4 m, Vector3 p)
    {
        double x = (double)m.M11 * p.X + (double)m.M21 * p.Y + (double)m.M31 * p.Z + m.M41;
        double y = (double)m.M12 * p.X + (double)m.M22 * p.Y + (double)m.M32 * p.Z + m.M42;
        double z = (double)m.M13 * p.X + (double)m.M23 * p.Y + (double)m.M33 * p.Z + m.M43;
        return new Vector3(Snap(x), Snap(y), Snap(z));
    }

    static float Snap(double value) => (float)(Math.Abs(value) < 1e-9 ? 0.0 : value);

    /// <summary>True when the linear part maps the up axis onto +Y and nothing else into it — a
    /// rotation about the vertical, the only rotation a box marker can follow. A 180 degree flip
    /// about a horizontal axis maps Y onto -Y and mirrors the ground plane, which no yaw can
    /// express, so it is not one of these and such a box only moves.</summary>
    static bool IsAboutVertical(Matrix4x4 m) =>
        MathF.Abs(m.M22 - 1f) <= AxisTolerance
        && MathF.Abs(m.M21) <= AxisTolerance && MathF.Abs(m.M23) <= AxisTolerance
        && MathF.Abs(m.M12) <= AxisTolerance && MathF.Abs(m.M32) <= AxisTolerance;

    /// <summary>The yaw the matrix turns the ground plane by, in the box marker's own convention: the
    /// angle of the image of the unit X axis under the linear part, measured from +X towards +Z, which
    /// is how <see cref="MarkerModel.Geometry"/> draws a box's local X at (cos θ, 0, sin θ). So the
    /// editor's +90 degrees about Y — which maps (x, y, z) to (z, y, -x), i.e. +X onto -Z — is -pi/2
    /// here, and a turned pile keeps turning WITH the building in the viewport (Fable's review fix of
    /// UI-R20a: the brief's sign spun it the other way).</summary>
    static float Yaw(Matrix4x4 m)
    {
        var image = Vector3.TransformNormal(Vector3.UnitX, m);
        return MathF.Abs(image.X) + MathF.Abs(image.Z) < 1e-9f ? 0f : MathF.Atan2(image.Z, image.X);
    }

    // ---- never throw for one bad object ------------------------------------------------------

    /// <summary>One object's rewrite. A malformed object (a coordinate line that is not a
    /// coordinate, a truncated block, a line index the readers and the writers disagree about) is
    /// left exactly as it is instead of failing the whole transform.</summary>
    static BuildingDocument Safe(BuildingDocument current, Func<BuildingDocument, BuildingDocument> write)
    {
        try { return write(current); }
        catch (Exception) { return current; }
    }

    /// <summary>One reader. A reader that cannot make sense of the file contributes nothing.</summary>
    static T Read<T>(Func<T> read, T fallback) where T : class
    {
        try { return read(); }
        catch (Exception) { return fallback; }
    }
}
