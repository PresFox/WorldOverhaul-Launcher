using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectMarkerTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static BuildingDocument Doc(string[] lines) => BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", lines)), Schema);

    static IReadOnlyList<Marker> Markers(BuildingDocument doc, Bounds3? bounds = null) => MarkerModel.MarkersFrom(doc, bounds, null);

    public static void Markers()
    {
        // 1. A station line is a segment marker with both endpoints in world coordinates.
        var stationDoc = Doc(new[] { "$VEHICLE_STATION 1 0 2 3 0 4" });
        var station = Markers(stationDoc)[0];
        Check.Equal(SpatialKind.Segment, station.Kind, "$VEHICLE_STATION is a segment marker");
        Check.Equal("station", station.Style, "station style");
        Check.Equal(3f, station.Width, "station is 3 m wide");
        Check.Equal("Vehicle station", station.Label, "the schema label");
        Check.Equal(1, station.Index, "the 1-based index");
        Check.Equal(new Vector3(1, 0, 2), station.Points[0], "the station a point");
        Check.Equal(new Vector3(3, 0, 4), station.Points[1], "the station b point");
        Check.Require(station.Valid, "a complete station line is valid");

        // Moving the a-point by (1,0,1) rewrites the line with 4-decimal coordinates, without mutating.
        var moved = MarkerModel.ApplyPoints(stationDoc, station, new[] { new Vector3(2, 0, 3), station.Points[1] });
        Check.Equal("$VEHICLE_STATION 2.0000 0.0000 3.0000 3.0000 0.0000 4.0000", moved.Text.Texts[0], "the moved station line");
        Check.Equal("$VEHICLE_STATION 1 0 2 3 0 4", stationDoc.Text.Texts[0], "applyPoints does not mutate the input");
        Check.Equal(new Vector3(2, 0, 3), Markers(moved)[0].Points[0], "the rewritten line parses back to the moved point");

        // Trailing comments and extra tokens survive a move.
        var commentedDoc = Doc(new[] { "$VEHICLE_PARKING -11.0 0.0 9.5 11.0 0.0 9.5  // bay 1" });
        var parking = Markers(commentedDoc)[0];
        var movedParking = MarkerModel.ApplyPoints(commentedDoc, parking, new[] { new Vector3(-11, 2, 9.5f), new Vector3(11, 2, 9.5f) });
        Check.Equal("$VEHICLE_PARKING -11.0000 2.0000 9.5000 11.0000 2.0000 9.5000  // bay 1", movedParking.Text.Texts[0], "parking keeps its comment");
        Check.Equal(2.5f, parking.Width, "parking is 2.5 m wide");

        // 2. Block-based directives: a box, a polyline, a plane and a rect.
        string[] blockLines =
        {
            "$RESOURCE_VISUALIZATION 0", "positon 48.0319 1.5000 101.1720", "rotation 1.5708", "scale 0.5826 2.0000 1.2161",
            "numstepx 0.0 1", "numstept 0.0 1", "", "$TEXT_CAPTION", "-17.91 13.26 -20.29", "-18.45 13.53 10.54", "end", "",
            "$WATER_STORAGE_POSITION 4.5", "", "$WORKER_RENDERING_AREA", "-3 0 -4", "5 0 6",
        };
        var blockDoc = Doc(blockLines);
        var blockMarkers = Markers(blockDoc, new Bounds3(new Vector3(-20, 0, -30), new Vector3(20, 10, 30)));
        Check.Equal(4, blockMarkers.Count, "four block markers");
        var pile = blockMarkers[0]; var caption = blockMarkers[1]; var water = blockMarkers[2]; var area = blockMarkers[3];

        Check.Equal(SpatialKind.Box, pile.Kind, "$RESOURCE_VISUALIZATION is a box");
        Check.Equal("pile", pile.Style, "the pile style");
        Check.Near(new Vector3(48.0319f, 1.5f, 101.172f), pile.Points[0], 1e-4f, "the box position");
        Check.Near(1.5708f, pile.Rotation, 1e-4f, "the box rotation");
        Check.Near(new Vector3(0.5826f, 2f, 1.2161f), pile.Scale!.Value, 1e-4f, "the box scale");
        var movedPile = MarkerModel.ApplyPoints(blockDoc, pile, new[] { new Vector3(1, 2, 3) });
        Check.Equal("positon 1.0000 2.0000 3.0000", movedPile.Text.Texts[1], "the box position line is rewritten");
        for (int i = 2; i < 6; i++) Check.Equal(blockLines[i], movedPile.Text.Texts[i], $"the box keeps block line {i} byte-identical");
        Check.Equal(blockLines.Length, movedPile.Text.Texts.Count, "rewriting a box keeps the line count");

        Check.Equal(SpatialKind.Polyline, caption.Kind, "$TEXT_CAPTION is a polyline");
        Check.Equal(2, caption.Points.Count, "a 2-point polyline");
        Check.Near(new Vector3(-18.45f, 13.53f, 10.54f), caption.Points[1], 1e-4f, "the caption second point");
        var movedCaption = MarkerModel.ApplyPoints(blockDoc, caption, new[] { new Vector3(0, 1, 2), caption.Points[1] });
        Check.Equal("0.0000 1.0000 2.0000", movedCaption.Text.Texts[8], "the caption point is rewritten");
        Check.Equal("end", movedCaption.Text.Texts[10], "the caption keeps its end terminator");
        Check.Equal(blockLines.Length, movedCaption.Text.Texts.Count, "rewriting a caption keeps the line count");

        Check.Equal(SpatialKind.Plane, water.Kind, "$WATER_STORAGE_POSITION is a plane");
        Check.Near(4.5f, water.Points[0].Y, 1e-4f, "the plane height");
        Check.Near(0f, water.Points[0].X, 1e-4f, "the plane x is centred");
        Check.Near(0f, water.Points[0].Z, 1e-4f, "the plane z is centred");
        Check.Equal(new RectExtent(-20f, -30f, 20f, 30f), water.Extent!.Value, "the plane extent from the bounds");
        var raised = MarkerModel.ApplyPoints(blockDoc, water, new[] { new Vector3(0, 7.25f, 0) });
        Check.Equal("$WATER_STORAGE_POSITION 7.25", raised.Text.Texts[12], "the plane height is rewritten");

        Check.Equal(SpatialKind.Rect, area.Kind, "$WORKER_RENDERING_AREA is a rect");
        Check.Near(new Vector3(5, 0, 6), area.Points[1], 1e-4f, "the area second corner");

        // A block-less directive owns only its line; deleting it keeps the file's own end line.
        string[] tailLines = { "$NAME_STR \"x\"", "", "$PARTICLE residential_heating 1 2 3 1 1", "", "", "end" };
        var tailDoc = Doc(tailLines);
        var particle = Markers(tailDoc)[0];
        Check.Equal(1, MarkerModel.DirectiveLines(particle).Count, "a block-less directive owns only its own line");
        Check.Equal(2, MarkerModel.DirectiveLines(particle)[0], "the particle's line");
        Check.Equal("$NAME_STR \"x\"|||end", string.Join("|", MarkerModel.RemoveMarker(tailDoc, particle).Text.Texts), "deleting a particle keeps the terminator");
        var removedCaption = MarkerModel.RemoveMarker(blockDoc, caption);
        Check.Equal(blockLines.Length - 5, removedCaption.Text.Texts.Count, "deleting a caption removes its head, points, end and a blank");
        Check.Require(!removedCaption.Text.Texts.Contains("end"), "the caption terminator goes too");

        // 2b. Bays side by side: sideways, Shift straightening and a shifted copy after the last bay.
        string[] rowLines =
        {
            "$VEHICLE_PARKING -11.0 0.0 9.5 11.0 0.0 9.5  // bay 1", "$VEHICLE_PARKING_ADVANCED_POINT_PID 0 1 2 3", "",
            "$VEHICLE_STATION 1 0 2 3 0 2", "", "end",
        };
        var rowDoc = Doc(rowLines);
        var rowMarkers = Markers(rowDoc);
        var bay = rowMarkers.First(m => m.UpperName == "$VEHICLE_PARKING");
        var stationRow = rowMarkers.First(m => m.UpperName == "$VEHICLE_STATION");
        Check.Equal(new Vector3(0, 0, 1), MarkerModel.Sideways(bay)!.Value, "right of a bay facing +x is +z");
        Check.Require(MarkerModel.Sideways(rowMarkers.First(m => m.Kind == SpatialKind.Point)) == null, "a point marker has no sideways");
        Check.Equal(new Vector3(5, 1, 0), MarkerModel.Straightened(new Vector3(0, 0, 0), new Vector3(5, 1, 2)), "Shift keeps the x-axis point");
        Check.Equal(new Vector3(0, 1, -5), MarkerModel.Straightened(new Vector3(0, 0, 0), new Vector3(2, 1, -5)), "Shift keeps the z-axis point");
        var (rightCopy, rightLine) = MarkerModel.DuplicateMarker(rowDoc, bay, new Vector3(0, 0, 2.5f));
        Check.Equal(1, rightLine, "the copy follows the bay");
        Check.Equal("$VEHICLE_PARKING -11.0000 0.0000 12.0000 11.0000 0.0000 12.0000", rightCopy.Text.Texts[1], "the shifted copy without its comment");
        Check.Equal(rowLines.Length + 1, rightCopy.Text.Texts.Count, "one line is added");
        Check.Equal(rowLines[0], rightCopy.Text.Texts[0], "the original bay keeps its place");
        Check.Equal(rowLines[1], rightCopy.Text.Texts[2], "the per-slot token keeps its place");
        var stationSide = MarkerModel.Sideways(stationRow)!.Value;
        var (leftCopy, leftLine) = MarkerModel.DuplicateMarker(rowDoc, stationRow, -stationSide * 3f);
        Check.Equal(4, leftLine, "a station copy to the left");
        Check.Equal("$VEHICLE_STATION 1.0000 0.0000 -1.0000 3.0000 0.0000 -1.0000", leftCopy.Text.Texts[4], "the left copy, before the file's end");
        Check.Equal("end", leftCopy.Text.Texts[^1], "the file still ends with end");

        // 3. Skipping built-in lines, and an invalid directive stays visible.
        string[] shared = { "$VEHICLE_STATION 1 0 2 3 0 4", "$CONNECTION_ROAD", "-1 0 -2", "-3 0 -4" };
        var sharedDoc = Doc(shared);
        Check.Equal(2, Markers(sharedDoc).Count, "without a skip list both directives are markers");
        Check.Equal(1, MarkerModel.MarkersFrom(sharedDoc, null, new HashSet<int> { 1 }).Count, "a skipped directive line produces no marker");
        Check.Require(!Markers(Doc(new[] { "$TEXT_CAPTION", "1 2 3", "4 5 6" }))[0].Valid, "a caption without its end terminator is invalid");

        // 4. Placement builds a complete directive with the coordinates and defaults.
        var ctx = new MarkerModel.NewDirectiveContext("steelShape3", null, Schema);
        var newStation = MarkerModel.BuildDirective("$VEHICLE_STATION", Schema.Token("$VEHICLE_STATION")!, Schema.SpatialOf("$VEHICLE_STATION")!,
            new[] { new Vector3(1.5f, 0, 2.5f), new Vector3(4.5f, 0, 2.5f) }, ctx);
        Check.Equal("$VEHICLE_STATION 1.5000 0.0000 2.5000 4.5000 0.0000 2.5000", BuildingDocument.Render(newStation)[0], "a new station");
        var newCaption = MarkerModel.BuildDirective("$TEXT_CAPTION", Schema.Token("$TEXT_CAPTION")!, Schema.SpatialOf("$TEXT_CAPTION")!,
            new[] { new Vector3(0, 1, 0), new Vector3(2, 1, 0), new Vector3(4, 1, 0) }, ctx);
        Check.Equal("$TEXT_CAPTION|0.0000 1.0000 0.0000|2.0000 1.0000 0.0000|4.0000 1.0000 0.0000|end", string.Join("|", BuildingDocument.Render(newCaption)), "a new caption");
        var newPile = MarkerModel.BuildDirective("$RESOURCE_VISUALIZATION", Schema.Token("$RESOURCE_VISUALIZATION")!, Schema.SpatialOf("$RESOURCE_VISUALIZATION")!,
            new[] { new Vector3(7, 0, 8) }, ctx);
        Check.Equal("$RESOURCE_VISUALIZATION 0|positon 7.0000 0.0000 8.0000|rotation 0|scale 1 1 1|numstepx 0 1|numstept 0 1", string.Join("|", BuildingDocument.Render(newPile)), "a new pile");
        var newParticle = MarkerModel.BuildDirective("$PARTICLE", Schema.Token("$PARTICLE")!, Schema.SpatialOf("$PARTICLE")!,
            new[] { new Vector3(1, 2, 3) }, ctx);
        Check.Equal(Schema.Enums["particle"][0], newParticle.Args![0], "the first enum option");
        Check.Equal("1.0000 2.0000 3.0000 0 0", string.Join(" ", newParticle.Args!.Skip(1)), "the particle coordinate and trailing defaults");
        var newSpace = MarkerModel.BuildDirective("$CONNECTIONS_SPACE", Schema.Token("$CONNECTIONS_SPACE")!, Schema.SpatialOf("$CONNECTIONS_SPACE")!,
            new[] { new Vector3(-5, 0, -6), new Vector3(5, 0, 6) }, ctx);
        Check.Equal("$CONNECTIONS_SPACE|-5.0000 -6.0000|5.0000 6.0000", string.Join("|", BuildingDocument.Render(newSpace)), "a ground-plane rectangle stores x/z pairs");
        var newPlane = MarkerModel.BuildDirective("$WATER_STORAGE_POSITION", Schema.Token("$WATER_STORAGE_POSITION")!, Schema.SpatialOf("$WATER_STORAGE_POSITION")!,
            new[] { new Vector3(0, 3.5f, 0) }, ctx);
        Check.Equal("$WATER_STORAGE_POSITION 3.5", BuildingDocument.Render(newPlane)[0], "a new plane");
        var newDoor = MarkerModel.BuildDirective("$MOVEABLE_DOOR", Schema.Token("$MOVEABLE_DOOR")!, Schema.SpatialOf("$MOVEABLE_DOOR")!,
            new[] { new Vector3(1, 0, 2) }, ctx);
        Check.Equal("$MOVEABLE_DOOR model.nmf model.mtl 0 1.0000 0.0000 2.0000 0 0", BuildingDocument.Render(newDoor)[0], "a new door placeholder files");

        // 5. Widths and drawable geometry.
        Check.Equal(40f, MarkerModel.SegmentWidth("$AIRPLANE_STATION_40M", "airplane"), "airplane width comes from the token name");
        Check.Equal(6f, MarkerModel.SegmentWidth("$SHIP_STATION", "ship"), "ship width");
        Check.Equal(8f, MarkerModel.SegmentWidth("$X", "heliport"), "heliport width");
        var shape = MarkerModel.Geometry(station, false);
        Check.Require(shape.Quads.Count == 1 && shape.Quads[0].Length == 4 && shape.Tris.Count == 0, "a game-marked bay draws one quad and no arrow while unselected");
        Check.Equal(1, MarkerModel.Geometry(station, true).Tris.Count, "the selected bay shows its direction arrow");
        Check.Equal(1, MarkerModel.Geometry(Markers(Doc(new[] { "$SHIP_STATION 0 0 0 10 0 0" }))[0], false).Tris.Count, "a bay without a game marking always shows its arrow");
        Check.Equal(2, shape.Handles.Count, "segment handles");
        Check.Near(MarkerModel.Lift, shape.Handles[0].Y, 1e-6f, "segment handles sit just above the points");
        Check.Near(MathF.Sqrt(8f), MarkerModel.Length(station)!.Value, 1e-4f, "a bay reports its stop-to-turn length");
        Check.Require(MarkerModel.Length(Markers(Doc(new[] { "$PARTICLE_REACTOR 1 5 2" }))[0]) == null, "a point has no length");
        Check.Require(MarkerModel.HasTurnPoint("parking") && MarkerModel.HasTurnPoint("station") && !MarkerModel.HasTurnPoint("ship"), "stations and parking have a turning point");
        var pointShape = MarkerModel.Geometry(Markers(Doc(new[] { "$PARTICLE_REACTOR 1 5 2" }))[0], false);
        Check.Require(pointShape.Quads.Count == 1 && pointShape.Lines.Count == 9, "a raised point draws a diamond, an 8-segment halo and a ground tick");
        Check.Equal(8, MarkerModel.Geometry(Markers(Doc(new[] { "$PARTICLE_REACTOR 1 0 2" }))[0], false).Lines.Count, "a point at height 0 has no ground tick");
        Check.Equal(8, MarkerModel.Geometry(pile, false).Lines.Count, "a box draws its four verticals and the top outline");
        Check.Equal(1, MarkerModel.Geometry(caption, false).HitLines.Count, "a 2-point polyline has one grabbable segment");
    }
}
