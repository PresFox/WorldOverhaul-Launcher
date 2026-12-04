using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>One spatial directive read from a document: its identity, geometry source (points,
/// rotation, scale) and the directive/spec it came from, ready for the viewport to draw or the
/// tools to edit.</summary>
public sealed record Marker(string Id, string Name, string UpperName, string Label, int Index, int Line, int EndLine,
    SpatialKind Kind, string Style, float Width, float Rotation, Vector3? Scale, RectExtent? Extent,
    IReadOnlyList<Vector3> Points, Directive Directive, TokenSpec Spec, SpatialSpec Spatial, bool Valid);

/// <summary>The horizontal span a plane marker covers (the model bounds, or -10..10 without one).</summary>
public readonly record struct RectExtent(float MinX, float MinZ, float MaxX, float MaxZ);

/// <summary>Drawable world geometry: filled quads, fill-only triangles (the a→b arrow), drawn
/// lines, grabbable polyline segments and the draggable control points.</summary>
public sealed record MarkerGeometry(IReadOnlyList<Vector3[]> Quads, IReadOnlyList<Vector3[]> Tris,
    IReadOnlyList<(Vector3 A, Vector3 B)> Lines, IReadOnlyList<(Vector3 A, Vector3 B)> HitLines, IReadOnlyList<Vector3> Handles);

/// <summary>
/// The pure half of markers.js: deriving spatial markers from (directives, schema), writing moved
/// coordinates back line by line, building a fresh directive for placement, and their geometry.
/// </summary>
public static class MarkerModel
{
    public const float Lift = 0.04f;

    static readonly Dictionary<string, float> SegmentWidths = new()
    {
        ["station"] = 3f, ["parking"] = 2.5f, ["ship"] = 6f, ["heliport"] = 8f,
        ["conveyor"] = 1f, ["workers"] = 1f, ["connection"] = 2.5f,
    };
    static readonly HashSet<string> GameMarked = new() { "station", "parking", "airplane", "heliport" };
    static readonly HashSet<string> TurnStyles = new() { "station", "parking" };
    static readonly Dictionary<string, int> NewValues = new()
    {
        ["sx"] = 1, ["sy"] = 1, ["sz"] = 1, ["steps"] = 1, ["radius"] = 1,
    };
    static readonly Regex AirplaneWidth = new(@"_(\d+)M$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Dictionary<string, Vector4> Colors = new()
    {
        ["station"] = new(.36f, .70f, 1f, .34f), ["parking"] = new(.42f, .86f, .94f, .30f),
        ["ship"] = new(.26f, .52f, .96f, .32f), ["airplane"] = new(.72f, .58f, 1f, .24f),
        ["heliport"] = new(.86f, .48f, .96f, .28f), ["connection"] = new(1f, .64f, .28f, .34f),
        ["strip"] = new(1f, .80f, .38f, .38f), ["advanced"] = new(.46f, .95f, .62f, .50f),
        ["detour"] = new(1f, .58f, .52f, .50f), ["entry"] = new(.56f, .86f, 1f, .50f),
        ["particle"] = new(.96f, .86f, .42f, .50f), ["pile"] = new(.84f, .62f, .36f, .42f),
        ["conveyor"] = new(.70f, .88f, .36f, .42f), ["caption"] = new(.92f, .94f, .88f, .62f),
        ["door"] = new(.96f, .68f, .90f, .50f), ["workers"] = new(.38f, .92f, .84f, .28f),
        ["space"] = new(.62f, .70f, .60f, .18f),
    };

    public static readonly Vector4 Selected = new(.86f, .94f, .28f, .58f);
    public static readonly Vector4 Invalid = new(1f, .16f, .10f, .52f);
    public static readonly Vector4 Preview = new(.86f, .94f, .28f, .40f);

    public static float SegmentWidth(string upperName, string style)
    {
        if (style != "airplane") return SegmentWidths.TryGetValue(style, out float w) ? w : 2f;
        var m = AirplaneWidth.Match(upperName.ToUpperInvariant());
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int metres) ? metres : 30f;
    }

    public static bool IsGameMarked(string style) => GameMarked.Contains(style);
    public static bool HasTurnPoint(string style) => TurnStyles.Contains(style);

    public static Vector4 ColorOf(string style) => Colors.TryGetValue(style, out var c) ? c : Colors["space"];

    public static string? BayTexture(string style) => style switch
    {
        "station" => "station.dds",
        "parking" => "parking.dds",
        "airplane" => "stationairplane.dds",
        "heliport" => "stationheliport.dds",
        _ => null,
    };

    // ---- value buffer ---------------------------------------------------------------------
    // A mutable view of one directive's values: head arguments plus one row per block line. Each
    // row remembers the file line it came from (`At`) and the tokens beyond the spec (`Extra`), so
    // a coordinate edit can rewrite that one line and leave the rest of the file byte-identical.

    sealed class ValueBuffer
    {
        public TokenSpec Spec;
        public IReadOnlyList<FieldSpec> Fields;
        public IReadOnlyList<string> Extra;
        public List<object?> Args;
        public List<Row> Rows = new();

        public sealed class Row
        {
            public IReadOnlyList<FieldSpec>? Fields;
            public IReadOnlyList<string> Extra;
            public int? At;
            public List<object?> Values;
            public Row(IReadOnlyList<FieldSpec>? fields, IReadOnlyList<string> extra, int? at, List<object?> values)
            {
                Fields = fields; Extra = extra; At = at; Values = values;
            }
        }

        public ValueBuffer(TokenSpec spec, IReadOnlyList<FieldSpec> fields, IReadOnlyList<string> extra, List<object?> args)
        {
            Spec = spec; Fields = fields; Extra = extra; Args = args;
        }

        public static ValueBuffer From(TokenSpec spec, Directive directive)
        {
            var (argValues, extra) = DirectiveValues.ArgValues(spec, directive.Args);
            var (blockRows, _) = DirectiveValues.BlockValues(spec, directive.Block);
            var buffer = new ValueBuffer(spec, spec.Args, extra, argValues.Select(v => v.Value).ToList());
            foreach (var row in blockRows)
                buffer.Rows.Add(new Row(row.Fields, row.Extra, row.Line.Line, row.Values.Select(v => v.Value).ToList()));
            return buffer;
        }
    }

    static object? ReadField(ValueBuffer buffer, int? line, string? name)
    {
        if (name == null) return null;
        IReadOnlyList<FieldSpec>? fields; IReadOnlyList<object?>? values;
        if (line == null) { fields = buffer.Fields; values = buffer.Args; }
        else if (line >= 0 && line < buffer.Rows.Count) { fields = buffer.Rows[line.Value].Fields; values = buffer.Rows[line.Value].Values; }
        else { fields = null; values = null; }
        if (fields == null || values == null) return null;
        for (int i = 0; i < fields.Count; i++)
            if (fields[i].Name == name) return i < values.Count ? values[i] : null;
        return null;
    }

    static void WriteField(ValueBuffer buffer, int? line, string? name, object? value)
    {
        if (name == null) return;
        IReadOnlyList<FieldSpec>? fields; List<object?>? values;
        if (line == null) { fields = buffer.Fields; values = buffer.Args; }
        else if (line >= 0 && line < buffer.Rows.Count) { fields = buffer.Rows[line.Value].Fields; values = buffer.Rows[line.Value].Values; }
        else return;
        if (fields == null || values == null) return;
        for (int i = 0; i < fields.Count; i++)
            if (fields[i].Name == name) { if (i < values.Count) values[i] = value; return; }
    }

    // World point [x, height, z]. A two-field reference is a ground coordinate pair at height 0.
    static Vector3? ReadPoint(ValueBuffer buffer, PointRef reference)
    {
        var values = new double[reference.Fields.Count];
        for (int i = 0; i < reference.Fields.Count; i++)
        {
            string? name = reference.Fields[i];
            object? v = name == null ? 0d : ReadField(buffer, reference.Line, name);
            if (v is double d && double.IsFinite(d)) values[i] = d;
            else return null;
        }
        return values.Length >= 3
            ? new Vector3((float)values[0], (float)values[1], (float)values[2])
            : new Vector3((float)values[0], 0f, (float)values[1]);
    }

    static void WritePoint(ValueBuffer buffer, PointRef reference, Vector3 point)
    {
        var f = reference.Fields;
        if (f.Count >= 3)
        {
            WriteField(buffer, reference.Line, f[0], (double)point.X);
            WriteField(buffer, reference.Line, f[1], (double)point.Y);
            WriteField(buffer, reference.Line, f[2], (double)point.Z);
        }
        else
        {
            WriteField(buffer, reference.Line, f[0], (double)point.X);
            WriteField(buffer, reference.Line, f[1], (double)point.Z);
        }
    }

    static IReadOnlyList<PointRef> PointRefs(SpatialSpec spatial, int count) => spatial.Kind switch
    {
        SpatialKind.Point or SpatialKind.Box => spatial.P != null ? new[] { spatial.P } : Array.Empty<PointRef>(),
        SpatialKind.Segment or SpatialKind.Rect => new[] { spatial.A, spatial.B }.Where(r => r != null).Cast<PointRef>().ToArray(),
        SpatialKind.Polyline => Enumerable.Range(0, count).Select(i => new PointRef(i, spatial.PolylineFields ?? Array.Empty<string>())).ToArray(),
        SpatialKind.Plane => new[] { new PointRef(null, new string?[] { null, spatial.HeightField, null }) },
        _ => Array.Empty<PointRef>(),
    };

    static (IReadOnlyList<string> Args, IReadOnlyList<string> Block) Serialize(ValueBuffer buffer)
    {
        var args = DirectiveValues.SerializeArgs(buffer.Spec, buffer.Args, buffer.Extra);
        var block = DirectiveValues.SerializeBlock(buffer.Spec, buffer.Rows.Select(r => (IReadOnlyList<object?>)r.Values).ToArray());
        return (args, block);
    }

    static string HeadText(Directive directive, ValueBuffer buffer)
    {
        var parts = new List<string> { directive.Name };
        parts.AddRange(DirectiveValues.SerializeArgs(buffer.Spec, buffer.Args, buffer.Extra));
        string head = string.Join(" ", parts);
        return directive.Comment.Length > 0 ? head + "  " + directive.Comment : head;
    }

    static string RowText(ValueBuffer.Row row)
    {
        var tokens = new List<string>();
        if (row.Fields != null)
        {
            for (int i = 0; i < row.Fields.Count; i++)
            {
                string? token = DirectiveValues.FormatValue(row.Fields[i], i < row.Values.Count ? row.Values[i] : null);
                if (token != null) tokens.Add(token);
            }
        }
        else
        {
            foreach (var v in row.Values) tokens.Add(v is string s ? s : v?.ToString() ?? "");
        }
        tokens.AddRange(row.Extra);
        return string.Join(" ", tokens);
    }

    // ---- reading --------------------------------------------------------------------------

    public static IReadOnlyList<Marker> MarkersFrom(BuildingDocument document, Bounds3? bounds, IReadOnlySet<int>? skipLines = null)
    {
        var markers = new List<Marker>();
        var counts = new Dictionary<string, int>();
        var skip = skipLines ?? new HashSet<int>();
        foreach (var directive in document.Directives)
        {
            var spec = document.Schema.Token(directive.UpperName);
            if (spec == null || skip.Contains(directive.Line)) continue;
            var spatial = SpatialSpec.From(spec.Spatial);
            if (spatial == null) continue;
            counts.TryGetValue(directive.UpperName, out int c);
            int index = c + 1;
            counts[directive.UpperName] = index;
            var marker = MarkerFor(directive, spec, spatial, index, bounds);
            if (marker != null) markers.Add(marker);
        }
        return markers;
    }

    public static Marker? MarkerFor(Directive directive, TokenSpec spec, SpatialSpec spatial, int index, Bounds3? bounds)
    {
        var buffer = ValueBuffer.From(spec, directive);
        var refs = PointRefs(spatial, spatial.Kind == SpatialKind.Polyline ? buffer.Rows.Count : 0);
        var points = new List<Vector3>(refs.Count);
        foreach (var reference in refs)
        {
            Vector3? point = ReadPoint(buffer, reference);
            if (point == null) return null;
            points.Add(point.Value);
        }
        if (points.Count == 0) return null;

        RectExtent? extent = null;
        if (spatial.Kind == SpatialKind.Plane)
        {
            extent = bounds != null
                ? new RectExtent(bounds.Value.Min.X, bounds.Value.Min.Z, bounds.Value.Max.X, bounds.Value.Max.Z)
                : new RectExtent(-10f, -10f, 10f, 10f);
            var e = extent.Value;
            points[0] = new Vector3((e.MinX + e.MaxX) / 2f, points[0].Y, (e.MinZ + e.MaxZ) / 2f);
        }

        float rotation = 0f;
        if (spatial.Rotation != null)
            rotation = ReadField(buffer, spatial.Rotation.Line, spatial.Rotation.Field) is double r && double.IsFinite(r) ? (float)r : 0f;

        Vector3? scale = null;
        if (spatial.Scale != null)
            scale = new Vector3(ScaleValue(buffer, spatial.Scale, 0), ScaleValue(buffer, spatial.Scale, 1), ScaleValue(buffer, spatial.Scale, 2));

        bool valid = DirectiveValues.Validate(spec, directive).Count == 0;
        return new Marker($"{directive.UpperName}#{index}", directive.Name, directive.UpperName,
            spec.Label.Length > 0 ? spec.Label : directive.Name, index, directive.Line, directive.EndLine,
            spatial.Kind, spatial.Style, SegmentWidth(directive.UpperName, spatial.Style),
            rotation, scale, extent, points, directive, spec, spatial, valid);
    }

    static float ScaleValue(ValueBuffer buffer, ScaleRef scale, int index)
    {
        if (index >= scale.Fields.Count) return 1f;
        object? v = ReadField(buffer, scale.Line, scale.Fields[index]);
        double d = v is double dd ? dd : double.NaN;
        return double.IsFinite(d) && d != 0 ? (float)d : 1f;
    }

    // ---- writing --------------------------------------------------------------------------

    public static BuildingDocument ApplyPoints(BuildingDocument document, Marker marker, IReadOnlyList<Vector3> points)
    {
        var buffer = ValueBuffer.From(marker.Spec, marker.Directive);
        var touched = new HashSet<int?>();
        var refs = PointRefs(marker.Spatial, marker.Points.Count);
        for (int i = 0; i < refs.Count; i++)
        {
            if (i >= points.Count) continue;
            if (WritePointIfChanged(buffer, refs[i], points[i])) touched.Add(refs[i].Line);
        }
        var edits = new List<(int Line, string Text)>();
        foreach (var line in touched)
        {
            if (line == null) { edits.Add((marker.Directive.Line, HeadText(marker.Directive, buffer))); continue; }
            var row = buffer.Rows[line.Value];
            if (row.At is int at) edits.Add((at, RowText(row)));
        }
        return edits.Count == 0 ? document : document.RewriteLines(edits);
    }

    // Writes only the fields whose value actually changes, so an unchanged coordinate keeps its
    // line byte-identical (shipped files use fewer decimals than Fixed = 4 would produce).
    static bool WritePointIfChanged(ValueBuffer buffer, PointRef reference, Vector3 point)
    {
        bool changed = false;
        var f = reference.Fields;
        void Put(string? name, float value)
        {
            if (name == null) return;
            var current = ReadField(buffer, reference.Line, name);
            if (current is double d && (float)d == value) return;
            WriteField(buffer, reference.Line, name, (double)value);
            changed = true;
        }
        if (f.Count >= 3) { Put(f[0], point.X); Put(f[1], point.Y); Put(f[2], point.Z); }
        else { Put(f[0], point.X); Put(f[1], point.Z); }
        return changed;
    }

    /// <summary>
    /// Writes a box marker's rotation field, in radians, through the same value buffer
    /// <see cref="ApplyPoints"/> writes points with, so only that one line changes and the rest of
    /// the block stays byte-identical. The same document comes back when the marker has no rotation
    /// field, when its block row is missing, or when the value is already the one asked for. A box
    /// follows a whole-model rotation about the vertical axis by turning (UI-R20); it cannot tilt,
    /// and its scale fields are never touched.
    /// </summary>
    internal static BuildingDocument ApplyRotation(BuildingDocument document, Marker marker, float rotation)
    {
        if (marker.Spatial.Rotation is not { } reference) return document;
        var buffer = ValueBuffer.From(marker.Spec, marker.Directive);
        if (reference.Line < 0 || reference.Line >= buffer.Rows.Count) return document;
        if (ReadField(buffer, reference.Line, reference.Field) is double current && (float)current == rotation) return document;
        WriteField(buffer, reference.Line, reference.Field, (double)rotation);
        var row = buffer.Rows[reference.Line];
        return row.At is int at ? document.RewriteLine(at, RowText(row)) : document;
    }

    public static IReadOnlyList<int> DirectiveLines(Marker marker)
    {
        var entries = marker.Directive.Block;
        var block = marker.Spec.Block;
        var result = new List<int> { marker.Directive.Line };
        if (block == null) return result;
        int described = block.Repeat ? entries.Count : block.Lines.Count + (block.Terminator != null ? 1 : 0);
        for (int i = 0; i < entries.Count; i++)
        {
            bool terminator = block.Terminator != null && entries[i].Text.Equals(block.Terminator, StringComparison.OrdinalIgnoreCase);
            if (i < described || terminator) result.Add(entries[i].Line);
        }
        return result;
    }

    public static BuildingDocument RemoveMarker(BuildingDocument document, Marker marker)
    {
        var drop = new HashSet<int>(DirectiveLines(marker));
        var outLines = document.Text.Lines.Where((_, i) => !drop.Contains(i)).ToList();
        int at = marker.Directive.Line;
        if (at > 0 && at < outLines.Count && outLines[at].Text.Trim().Length == 0 && outLines[at - 1].Text.Trim().Length == 0)
            outLines.RemoveAt(at);
        if (at == outLines.Count && at > 0 && outLines[at - 1].Text.Trim().Length == 0)
            outLines.RemoveAt(at - 1);
        return BuildingDocument.Parse(document.Text.WithLines(outLines), document.Schema);
    }

    public sealed record NewDirectiveContext(string? Node, string? ModelStem, BuildingSchema Schema);

    public static DirectiveEdit BuildDirective(string name, TokenSpec spec, SpatialSpec spatial, IReadOnlyList<Vector3> points, NewDirectiveContext context)
    {
        var lineSpecs = spec.Block?.Lines ?? Array.Empty<BlockLineSpec>();
        int rowCount = spatial.Kind == SpatialKind.Polyline ? points.Count : lineSpecs.Count;
        var buffer = new ValueBuffer(spec, spec.Args, Array.Empty<string>(), spec.Args.Select(f => NewValue(f, context)).ToList());
        for (int i = 0; i < rowCount; i++)
        {
            BlockLineSpec? lineSpec = lineSpecs.Count == 0 ? null : lineSpecs[Math.Min(i, lineSpecs.Count - 1)];
            var fields = lineSpec?.Fields ?? Array.Empty<FieldSpec>();
            buffer.Rows.Add(new ValueBuffer.Row(fields, Array.Empty<string>(), null, fields.Select(f => NewValue(f, context)).ToList()));
        }
        var refs = PointRefs(spatial, points.Count);
        for (int i = 0; i < refs.Count; i++)
            if (i < points.Count) WritePoint(buffer, refs[i], points[i]);
        var (args, block) = Serialize(buffer);
        return new DirectiveEdit(name, args, null, block);
    }

    static object? NewValue(FieldSpec field, NewDirectiveContext context)
    {
        if (NewValues.TryGetValue(field.Name, out int nv)) return nv;
        switch (field.Type)
        {
            case "int": case "float": case "bool01": return 0;
            case "word": return field.FixedValue ?? "0";
            case "node": return context.Node ?? "node";
            case "file": return (context.ModelStem ?? "model") + (field.Ext ?? "");
            case "string": return field.Label ?? field.Name;
            case "enum": return field.Options is { Count: > 0 } ? field.Options[0] : "0";
            default:
                return context.Schema.Enums.TryGetValue(field.Type, out var list) && list.Count > 0 ? list[0] : field.FixedValue ?? "0";
        }
    }

    // ---- placement helpers ----------------------------------------------------------------

    public static Vector3? Sideways(Marker marker)
    {
        if (marker.Kind != SpatialKind.Segment || marker.Points.Count < 2) return null;
        var a = marker.Points[0];
        var b = marker.Points[1];
        float dx = b.X - a.X, dz = b.Z - a.Z, length = MathF.Sqrt(dx * dx + dz * dz);
        return length < 1e-9f ? null : new Vector3(-dz / length, 0f, dx / length);
    }

    public static Vector3 Straightened(Vector3 anchor, Vector3 point)
    {
        float dx = point.X - anchor.X, dz = point.Z - anchor.Z;
        return MathF.Abs(dx) >= MathF.Abs(dz)
            ? new Vector3(point.X, point.Y, anchor.Z)
            : new Vector3(anchor.X, point.Y, point.Z);
    }

    public static DirectiveEdit ShiftedDirective(Marker marker, Vector3 delta)
    {
        var buffer = ValueBuffer.From(marker.Spec, marker.Directive);
        var refs = PointRefs(marker.Spatial, marker.Points.Count);
        for (int i = 0; i < refs.Count; i++)
            if (i < marker.Points.Count) WritePoint(buffer, refs[i], marker.Points[i] + delta);
        var (args, block) = Serialize(buffer);
        return new DirectiveEdit(marker.Name, args, null, block);
    }

    public static (BuildingDocument Document, int Line) DuplicateMarker(BuildingDocument document, Marker marker, Vector3 delta)
    {
        var markers = MarkersFrom(document, null, null);
        Marker last = marker;
        foreach (var m in markers)
            if (m.UpperName == marker.UpperName && m.Line > last.Line) last = m;
        int at = DirectiveLines(last).Max() + 1;
        var doc = document.Insert(at, ShiftedDirective(marker, delta), spaced: false);
        return (doc, at);
    }

    public static float? Length(Marker marker)
    {
        if (marker.Kind != SpatialKind.Segment || marker.Points.Count < 2) return null;
        return Vector3.Distance(marker.Points[0], marker.Points[1]);
    }

    // ---- drawable shapes ------------------------------------------------------------------

    public static MarkerGeometry Geometry(Marker marker, bool selected)
    {
        var quads = new List<Vector3[]>();
        var tris = new List<Vector3[]>();
        var lines = new List<(Vector3 A, Vector3 B)>();
        var hitLines = new List<(Vector3 A, Vector3 B)>();
        var handles = marker.Points.Select(p => p + new Vector3(0f, Lift, 0f)).ToList();
        var first = marker.Points[0];

        if (marker.Kind == SpatialKind.Point)
        {
            float radius = 0.6f, y = first.Y + Lift;
            quads.Add(new[]
            {
                new Vector3(first.X - radius, y, first.Z), new Vector3(first.X, y, first.Z - radius),
                new Vector3(first.X + radius, y, first.Z), new Vector3(first.X, y, first.Z + radius),
            });
            float halo = radius * 2.2f;
            var ring = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float angle = i / 8f * MathF.PI * 2f;
                ring[i] = new Vector3(first.X + MathF.Cos(angle) * halo, y, first.Z + MathF.Sin(angle) * halo);
            }
            for (int i = 0; i < 8; i++) lines.Add((ring[i], ring[(i + 1) % 8]));
            if (MathF.Abs(first.Y) > 0.001f) lines.Add((new Vector3(first.X, 0f, first.Z), new Vector3(first.X, first.Y, first.Z)));
        }
        else if (marker.Kind == SpatialKind.Segment)
        {
            var a = marker.Points[0];
            var b = marker.Points[1];
            float dx = b.X - a.X, dz = b.Z - a.Z, length = MathF.Sqrt(dx * dx + dz * dz);
            if (length == 0f) length = 1f;
            float half = marker.Width / 2f, nx = -dz / length * half, nz = dx / length * half;
            quads.Add(new[]
            {
                new Vector3(a.X - nx, a.Y + Lift, a.Z - nz), new Vector3(a.X + nx, a.Y + Lift, a.Z + nz),
                new Vector3(b.X + nx, b.Y + Lift, b.Z + nz), new Vector3(b.X - nx, b.Y + Lift, b.Z - nz),
            });
            if (!IsGameMarked(marker.Style) || selected)
            {
                float size = MathF.Min(half * 0.9f, length * 0.22f);
                if (size == 0f) size = 0.4f;
                float at = 0.78f;
                var tip = new Vector3(a.X + dx * at + dx / length * size, a.Y + (b.Y - a.Y) * at + Lift, a.Z + dz * at + dz / length * size);
                var basePoint = new Vector3(tip.X - dx / length * size * 1.6f, tip.Y, tip.Z - dz / length * size * 1.6f);
                tris.Add(new[]
                {
                    tip,
                    new Vector3(basePoint.X - nx * 0.8f, basePoint.Y, basePoint.Z - nz * 0.8f),
                    new Vector3(basePoint.X + nx * 0.8f, basePoint.Y, basePoint.Z + nz * 0.8f),
                });
                lines.Add((new Vector3(a.X - nx, a.Y + Lift * 2f, a.Z - nz), new Vector3(a.X + nx, a.Y + Lift * 2f, a.Z + nz)));
            }
        }
        else if (marker.Kind == SpatialKind.Rect)
        {
            var a = marker.Points[0];
            var b = marker.Points[1];
            float y = (a.Y + b.Y) / 2f + Lift;
            float x0 = MathF.Min(a.X, b.X), x1 = MathF.Max(a.X, b.X);
            float z0 = MathF.Min(a.Z, b.Z), z1 = MathF.Max(a.Z, b.Z);
            quads.Add(new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1) });
        }
        else if (marker.Kind == SpatialKind.Box)
        {
            var scale = marker.Scale ?? new Vector3(1f, 1f, 1f);
            float angle = marker.Rotation, cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            Vector3 Corner(float ox, float oz) => new(first.X + ox * cos - oz * sin, first.Y, first.Z + ox * sin + oz * cos);
            var basePoints = new[]
            {
                Corner(-scale.X / 2f, -scale.Z / 2f), Corner(scale.X / 2f, -scale.Z / 2f),
                Corner(scale.X / 2f, scale.Z / 2f), Corner(-scale.X / 2f, scale.Z / 2f),
            };
            var top = basePoints.Select(p => new Vector3(p.X, p.Y + MathF.Abs(scale.Y), p.Z)).ToArray();
            quads.Add(basePoints.Select(p => new Vector3(p.X, p.Y + Lift, p.Z)).ToArray());
            for (int i = 0; i < 4; i++)
            {
                lines.Add((basePoints[i], top[i]));
                lines.Add((top[i], top[(i + 1) % 4]));
            }
        }
        else if (marker.Kind == SpatialKind.Polyline)
        {
            for (int i = 0; i + 1 < marker.Points.Count; i++)
            {
                var a = marker.Points[i];
                var b = marker.Points[i + 1];
                var pair = (new Vector3(a.X, a.Y + Lift, a.Z), new Vector3(b.X, b.Y + Lift, b.Z));
                lines.Add(pair);
                hitLines.Add(pair);
            }
        }
        else if (marker.Kind == SpatialKind.Plane)
        {
            var e = marker.Extent ?? new RectExtent(-10f, -10f, 10f, 10f);
            float y = first.Y;
            quads.Add(new[]
            {
                new Vector3(e.MinX, y, e.MinZ), new Vector3(e.MaxX, y, e.MinZ),
                new Vector3(e.MaxX, y, e.MaxZ), new Vector3(e.MinX, y, e.MaxZ),
            });
        }
        return new MarkerGeometry(quads, tris, lines, hitLines, handles);
    }
}
