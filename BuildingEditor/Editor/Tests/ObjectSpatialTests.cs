using System.Text.Json;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectSpatialTests
{
    static SpatialSpec? From(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return SpatialSpec.From(doc.RootElement);
    }

    // Parses and returns non-null, so the checks below dereference without a nullable warning.
    static SpatialSpec Must(string json) => From(json) ?? throw new Exception("expected a spatial spec from " + json);

    public static void Spatial()
    {
        var point = Must("""{"kind":"point","p":["x","y","z"],"style":"particle"}""");
        Check.Equal(SpatialKind.Point, point.Kind, "a point parses");
        Check.Require(point.P != null && point.P.Line == null, "a point's reference is on the head arguments");
        Check.Equal(3, point.P!.Fields.Count, "a point has three fields");
        Check.Equal("x", point.P.Fields[0], "the first point field");
        Check.Equal("particle", point.Style, "the style is kept");

        var segment = Must("""{"kind":"segment","a":["a_x","a_y","a_z"],"b":["b_x","b_y","b_z"],"style":"station"}""");
        Check.Equal(SpatialKind.Segment, segment.Kind, "a segment parses");
        Check.Equal("a_x", segment.A!.Fields[0], "the segment a field");
        Check.Equal("b_z", segment.B!.Fields[2], "the segment b field");
        Check.Equal("station", segment.Style, "the segment style");

        var rect = Must("""{"kind":"rect","a":{"line":0,"fields":["x","y"]},"b":{"line":1,"fields":["x","y"]},"plane":"xz"}""");
        Check.Equal(SpatialKind.Rect, rect.Kind, "a rect parses");
        Check.Equal(0, rect.A!.Line, "the rect a row");
        Check.Equal(1, rect.B!.Line, "the rect b row");
        Check.Equal(2, rect.A.Fields.Count, "a ground rectangle has two fields per corner");

        var box = Must("""{"kind":"box","p":{"line":0,"fields":["x","y","z"]},"rotation":{"line":1,"field":"angle"},"scale":{"line":2,"fields":["sx","sy","sz"]}}""");
        Check.Equal(SpatialKind.Box, box.Kind, "a box parses");
        Check.Equal("angle", box.Rotation!.Field, "the box rotation field");
        Check.Equal(1, box.Rotation.Line, "the box rotation row");
        Check.Equal(2, box.Scale!.Line, "the box scale row");
        Check.Equal(3, box.Scale.Fields.Count, "the box scale fields");

        var polyline = Must("""{"kind":"polyline","line":"all","fields":["x","y","z"],"style":"caption"}""");
        Check.Equal(SpatialKind.Polyline, polyline.Kind, "a polyline parses");
        Check.Equal(3, polyline.PolylineFields!.Count, "the polyline fields");

        var plane = Must("""{"kind":"plane","height":"height"}""");
        Check.Equal(SpatialKind.Plane, plane.Kind, "a plane parses");
        Check.Equal("height", plane.HeightField, "the plane height field");

        Check.Require(From("""{"kind":"mystery"}""") == null, "an unknown kind returns null");
        Check.Require(SpatialSpec.From(null) == null, "an absent spatial returns null");
    }
}
