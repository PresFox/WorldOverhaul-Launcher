using System.Text.Json;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>The six spatial shapes a schema token can describe.</summary>
public enum SpatialKind { Point, Segment, Rect, Box, Polyline, Plane }

/// <summary>A coordinate reference: either the fields of the head arguments (Line = null) or the
/// fields of one block row. A null field name reads 0 and is never written (the horizontal
/// position of a $WATER_STORAGE_POSITION plane).</summary>
public sealed record PointRef(int? Line, IReadOnlyList<string?> Fields);

/// <summary>The block row and field holding a box's rotation.</summary>
public sealed record RotationRef(int Line, string Field);

/// <summary>The block row and fields holding a box's scale.</summary>
public sealed record ScaleRef(int Line, IReadOnlyList<string> Fields);

/// <summary>
/// A typed view of a schema token's <c>spatial</c> JSON block. <see cref="From"/> returns null
/// when the JSON is absent or names an unknown kind (each unknown kind is reported once).
/// <see cref="Style"/> is "space" when the JSON has none.
/// </summary>
public sealed record SpatialSpec(SpatialKind Kind, string Style, PointRef? P, PointRef? A, PointRef? B,
    RotationRef? Rotation, ScaleRef? Scale, string? HeightField, IReadOnlyList<string>? PolylineFields, string? Icon)
{
    public static SpatialSpec? From(JsonElement? spatial)
    {
        if (spatial == null || spatial.Value.ValueKind != JsonValueKind.Object) return null;
        var s = spatial.Value;
        string kindName = Str(s, "kind") ?? "";
        SpatialKind? kind = kindName switch
        {
            "point" => SpatialKind.Point,
            "segment" => SpatialKind.Segment,
            "rect" => SpatialKind.Rect,
            "box" => SpatialKind.Box,
            "polyline" => SpatialKind.Polyline,
            "plane" => SpatialKind.Plane,
            _ => null,
        };
        if (kind == null)
        {
            LogUnknownKind(kindName);
            return null;
        }
        return new SpatialSpec(kind.Value, Str(s, "style") ?? "space",
            Ref(s, "p"), Ref(s, "a"), Ref(s, "b"),
            ParseRotation(s), ParseScale(s), Str(s, "height"), ParsePolylineFields(s), Str(s, "icon"));
    }

    static PointRef? Ref(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind == JsonValueKind.Array)
            return new PointRef(null, RefFields(v));
        int? line = v.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null;
        IReadOnlyList<string?> fields = v.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Array
            ? RefFields(f) : Array.Empty<string?>();
        return new PointRef(line, fields);
    }

    static RotationRef? ParseRotation(JsonElement obj)
    {
        if (!obj.TryGetProperty("rotation", out var v) || v.ValueKind != JsonValueKind.Object) return null;
        int line = v.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : 0;
        return new RotationRef(line, Str(v, "field") ?? "");
    }

    static ScaleRef? ParseScale(JsonElement obj)
    {
        if (!obj.TryGetProperty("scale", out var v) || v.ValueKind != JsonValueKind.Object) return null;
        int line = v.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : 0;
        IReadOnlyList<string> fields = v.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Array
            ? NameFields(f) : Array.Empty<string>();
        return new ScaleRef(line, fields);
    }

    static IReadOnlyList<string>? ParsePolylineFields(JsonElement obj) =>
        obj.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Array
            ? NameFields(f) : null;

    static IReadOnlyList<string?> RefFields(JsonElement array) =>
        array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).ToArray();

    static IReadOnlyList<string> NameFields(JsonElement array) =>
        array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "").ToArray();

    static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static readonly System.Collections.Generic.HashSet<string> Reported = new();
    static void LogUnknownKind(string kind) { lock (Reported) if (Reported.Add(kind)) Console.Error.WriteLine($"objects: unknown spatial kind '{kind}'"); }
}
