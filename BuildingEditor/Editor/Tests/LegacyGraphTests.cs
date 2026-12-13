using System.Text;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class LegacyGraphTests
{
    const string MixedDefinition = """
        $TYPE_PARKING
        $CONNECTION_RAIL
        41.00 0 42.00
        43.00 0 44.00
        $CONNECTION_ROAD_HEIGHT
        4.00 0 5
        4.00 0 8
        $SHIP_STATION
        12 0 12
        15 0 12
        $VEHICLE_STATION
        4 0 6
        4 0 9
        $VEHICLE_PARKING
        6 0 6
        6 0 9
        $VEHICLE_PARKING_PERSONAL
        8 0 6
        8 0 9
        $VEHICLE_PARKING_ADVANCED_POINT_PID 1
        3 0 4
        $STATION_NOT_BLOCK_DETOUR_POINT
        2 0 3
        $NAME_STR "Unrelated content"
        // Hand-authored notes
        end
        """;

    public static void FormatAndNumbering()
    {
        var ini = Encoding.UTF8.GetBytes(MixedDefinition);
        var source = LegacyGraphCodec.FromIni(ini, "mixed");
        Check.Equal(1u, source.Doors.Single().Index, "Rail connections consume a door number");
        Check.Require(source.Doors[0].AllowPass, "A HEIGHT road allows vehicles to pass");
        Check.Require(source.Bays.Select(b => (b.Kind, b.Index)).SequenceEqual(
            [("service", 1u), ("garage", 0u), ("personal", 1u)]), "Ship stations and both parking kinds contribute to numbering");
        Check.Require(source.Points.Select(p => (p.Kind, p.Bay)).SequenceEqual(
            [("advanced", 1), ("stationDetour", -1)]), "The XML distinguishes bay-specific points and points for all bays");

        var xml = LegacyGraphCodec.Write(source);
        var read = LegacyGraphCodec.Read(xml);
        Check.Require(read.RoutingEquals(source), "The XML round trip retains rules, coordinates, order and indices");
        Check.Equal(source.Doors[0].Source, read.Doors[0].Source, "The XML retains the original road token and line");
        Check.Reject(() => LegacyGraphCodec.Read("<buildingGraph format=\"enhanced\"/>"u8.ToArray()),
            "The legacy reader must reject enhanced XML");
        var tram = LegacyGraphCodec.FromIni("""
            $SOVIET_BUILDING_CONNECTION_TRAM_SPECIAL 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18
            $CONNECTION_ROAD 0 0 0 1 0 1
            end
            """u8.ToArray(), "tram");
        Check.Require(tram.Doors.Count == 2 && tram.Doors[0].Index == 2 && tram.Doors[1].Index == 3 &&
            tram.Doors[0].Center == new GraphPoint(13, 14, 15),
            "The two rail slots of a compound tram connection precede exactly one road slot");

        var schema = BuildingSchema.Load();
        bool HasError(string lines)
        {
            var doc = BuildingDocument.Parse(BuildingText.FromString("$TYPE_PARKING\n" + lines + "\nend"), schema);
            return Problems.Analyse(doc, EditorMode.Native).Any(p => p.Level == ProblemLevel.Error);
        }
        Check.Require(!HasError("$VEHICLE_PARKING_PERSONAL 1 2\n3 4 5\n6") &&
            !HasError("$VEHICLE_PARKING_ADVANCED_POINT_PID 1\n2 3 4") &&
            !HasError("$CONNECTION_ROAD 1 2 3 4 5 6") &&
            !HasError("$SOVIET_BUILDING_CONNECTION_TRAM_SPECIAL 1 2 3 4 5 6\n7 8 9 10 11 12\n13 14 15 16 17 18"),
            "The validator accepts all native operands across lines, including both rails of a compound tram gate");
        Check.Require(HasError("$VEHICLE_PARKING_PERSONAL 1 2\n3 4 bad 6") &&
            HasError("$VEHICLE_PARKING_ADVANCED_POINT_PID .5\n1 2 3") &&
            HasError("$CONNECTION_ROAD 1 2 3 4 5\n$STATION_NOT_BLOCK") &&
            HasError("$SOVIET_BUILDING_CONNECTION_TRAM_SPECIAL 1 2 3 4 5 6"),
            "Malformed numbers, fractional target indices, and incomplete road or tram records still block saving");
    }

    public static void IniEdits()
    {
        var ini = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(MixedDefinition.ReplaceLineEndings("\r\n"))).ToArray();
        var source = LegacyGraphCodec.FromIni(ini, "mixed");
        var doc = BuildingDocument.Parse(BuildingText.Decode(ini), BuildingSchema.Load());
        var movedDoor = source.Doors.Single() with { Center = new(4.5, 0, 5) };
        var desired = source with
        {
            StationNotBlock = true, NotFlip = true, Doors = [movedDoor],
            Points = [source.Points[1], source.Points[0], new("parkingDetour", 0, new(3.125, 0, 2), "")]
        };
        var changed = LegacyGraphIni.Apply(doc, source, desired);
        var contents = changed.Text.Encode();
        var reread = LegacyGraphCodec.FromIni(contents, "mixed");
        Check.Require(desired.RoutingEquals(reread), "Edited positions, point order, new point and both rules agree with the native INI reader");
        Check.Require(contents.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()), "The original BOM survives");
        string text = Encoding.UTF8.GetString(contents);
        foreach (var preserved in new[]
        {
            "$CONNECTION_RAIL\r\n41.00 0 42.00\r\n43.00 0 44.00", "$SHIP_STATION\r\n12 0 12\r\n15 0 12",
            "$CONNECTION_ROAD_HEIGHT", "$NAME_STR \"Unrelated content\"", "// Hand-authored notes"
        })
            Check.Require(text.Contains(preserved, StringComparison.Ordinal), $"The INI edit preserves '{preserved}'");
        var cleared = reread with { Points = [], StationNotBlock = false, NotFlip = false };
        var removed = LegacyGraphIni.Apply(changed, reread, cleared);
        Check.Require(cleared.RoutingEquals(LegacyGraphCodec.FromIni(removed.Text.Encode(), "mixed")),
            "Deleting the points and both rules round trips through the game parser");

        var sameLine = BuildingDocument.Parse(BuildingText.FromString("$TYPE_PARKING\n$CONNECTION_ROAD 0 0 0 1 0 0 end"), doc.Schema);
        var before = LegacyGraphCodec.FromIni(sameLine.Text.Encode(), "mixed");
        var added = LegacyGraphIni.Apply(sameLine, before, before with { NotFlip = true });
        var words = added.Text.ToPlainText().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Check.Require(words[^1] == "end" && words[^2] == "$ROADVEHICLE_NOTFLIP",
            "The existing inline end token still ends the INI after a graph edit");
    }

    public static void DeleteAndRenumber()
    {
        const string definition = """
            $TYPE_PARKING
            $CONNECTION_RAIL 100 0 0 101 0 0
            $CONNECTION_ROAD_INPUT 6 0 4 6 0 8
            $CONNECTION_ROAD_HEIGHT 8.00 0 4 8.00 0 8
            $VEHICLE_PARKING 0 0 0 1 0 0
            $VEHICLE_PARKING_PERSONAL 1.50 0 0 2.50 0 0
            $VEHICLE_PARKING_ADVANCED_POINT_PID 1 4 0 6
            $PARKING_NOT_BLOCK_DETOUR_POINT 8 0 1
            $VEHICLE_STATION 10 0 1 10 0 5
            $VEHICLE_STATION_NOT_BLOCK_ENTRY_POINT_PID 0 1 2 3
            end
            """;
        var doc = BuildingDocument.Parse(BuildingText.FromString(definition), BuildingSchema.Load());
        var graph = LegacyGraphCodec.FromIni(doc.Text.Encode(), "slots");
        var changed = LegacyGraphIni.WithoutDoor(graph, 1);
        changed = LegacyGraphIni.WithoutBay(changed, "garage", 0);
        var rewritten = LegacyGraphIni.Apply(doc, graph, changed);
        var result = LegacyGraphCodec.FromIni(rewritten.Text.Encode(), "slots");
        Check.Require(changed.RoutingEquals(result), "Removing early records preserves the surviving routing records");
        Check.Require(result.Doors.Single() is { Index: 1, AllowPass: true } &&
            result.Bays.Select(b => (b.Kind, b.Index)).SequenceEqual([("personal", 0u), ("service", 0u)]),
            "The remaining door and personal bay take their new indices, with the service pool independent");
        Check.Require(result.Points.Select(p => (p.Kind, p.Bay)).SequenceEqual(
            [("advanced", 0), ("parkingDetour", -1), ("stationEntry", 0)]),
            "The surviving bay keeps its point and unrelated points keep their scopes");
        var text = rewritten.ToPlainText();
        foreach (var literal in new[] { "$CONNECTION_RAIL 100 0 0 101 0 0", "$CONNECTION_ROAD_HEIGHT 8.00 0 4 8.00 0 8",
            "$VEHICLE_PARKING_PERSONAL 1.50 0 0 2.50 0 0", "$VEHICLE_STATION_NOT_BLOCK_ENTRY_POINT_PID 0 1 2 3" })
            Check.Require(text.Contains(literal, StringComparison.Ordinal), $"The surviving line retains its original spelling: {literal}");
        Check.Reject(() => LegacyGraphIni.WithoutBay(result, "personal", 0),
            "The user must first retarget or remove the point that references a bay being deleted");

        static LegacyGraphBay Bay(string kind, uint index) => new(kind, index, new(index, 0, 0), new(index, 0, 2), "");
        var mixed = graph with
        {
            Bays = [Bay("service", 0), Bay("garage", 0), Bay("personal", 1), Bay("garage", 2),
                Bay("service", 1), Bay("service", 2)],
            Points = [new("advanced", 2, new(1, 0, 0), ""), new("stationEntry", 2, new(2, 0, 0), ""),
                new("stationDetour", 1, new(3, 0, 0), ""), new("parkingDetour", -1, new(4, 0, 0), "")]
        };
        var remove = new HashSet<int> { 0, 2 };
        var fewer = LegacyGraphIni.WithoutBays(mixed, remove);
        Check.Require(fewer.Bays.Select(b => (b.Kind, b.Index)).SequenceEqual(
            [("garage", 0u), ("garage", 1u), ("service", 0u), ("service", 1u)]) &&
            fewer.Points.Select(p => p.Bay).SequenceEqual([1, 1, 0, -1]),
            "Removing a mixed selection compacts each index pool and its own targeted points");
        var blocked = mixed with { Points = [.. mixed.Points, new("advanced", 1, default, "")] };
        Check.Reject(() => LegacyGraphIni.WithoutBays(blocked, remove), "A point tied to any selected bay blocks the entire removal");
        Check.Require(blocked.Bays.Count == 6 && blocked.Points[^1].Bay == 1, "A refused group removal changes no routing");
        var noFlip = graph with
        {
            NotFlip = true, Bays = [Bay("garage", 0), Bay("personal", 1), Bay("garage", 2)], Points = [],
            Doors = [.. Enumerable.Range(0, 3).Select(i => new LegacyGraphDoor((uint)i, "both", default, default, false, ""))]
        };
        Check.Equal(0u, LegacyGraphIni.WithoutBays(noFlip, new HashSet<int> { 1, 2 }).Bays.Single().Index,
            "Removing two bays together preserves the final no-flip assignment for the remaining bay");
    }

    public static void EditorSave()
    {
        var root = Directory.CreateTempSubdirectory("wo-legacy-graph-").FullName;
        try
        {
            var schema = BuildingSchema.Load();
            var session = new EditorSession(BuildingStore.Load(BuildingStore.NewLocation(root)), schema, root);
            session.ReplaceText("$NAME_STR \"Test Garage\"\r\n$TYPE_PARKING\r\nend\r\n");
            int undoCount = session.History.Labels.Count;
            session.EnsureLegacyGraphFile();
            var draftGraphPath = Path.Combine(session.Building.Folder, "wo_legacy_graph.xml");
            Check.Require(File.Exists(draftGraphPath) && !File.Exists(session.Building.IniPath),
                "Generating the draft graph creates only its XML on disk");
            Check.Require(session.IsDirty && session.History.Labels.Count == undoCount,
                "Generating the companion preserves the draft edit and undo history");
            var reopenedDraft = new EditorSession(BuildingStore.Load(session.Building.Location), schema, root);
            Check.Require(reopenedDraft.HasLegacySidecar && !reopenedDraft.LegacyGraphConflict &&
                !File.Exists(session.Building.IniPath), "A private draft containing only its graph can reopen");
            var empty = session.LegacyGraph ?? throw new Exception("Create did not start a legacy graph");
            var desired = empty with
            {
                Doors = [new(0, "both", new(0, 0, -8), new(0, 0, -6), false, "")],
                Bays = [new("personal", 0, new(0, 0, 5), new(0, 0, 2), "")],
                Points = [new("advanced", 0, new(1, 0, 1), "")]
            };
            session.EditLegacyGraph(desired, "Add entrance, parking and approach");
            session.Undo();
            Check.Require(session.LegacyGraph!.RoutingEquals(empty), "Undo restores the graph alongside the INI");
            session.Redo();
            var saved = session.Save(root);
            Check.Require(saved.Saved, "Save the new package with both files: " + saved.Message + " " +
                string.Join("; ", session.Problems.Where(p => p.Level == ProblemLevel.Error).Select(p => $"{p.Token} {p.Message}")));
            var folder = session.Building.Folder;
            var iniPath = session.Building.IniPath;
            var xmlPath = BuildingGraphSidecar.FindLegacy(iniPath) ?? throw new Exception("The saved package has no legacy XML");
            Check.Equal("wo_legacy_graph.xml", Path.GetFileName(xmlPath), "The published draft retains the fixed sidecar filename");
            Check.Require(!File.Exists(draftGraphPath) && Directory.GetFiles(folder, "*.xml").Length == 1,
                "Publishing the draft moves its sole XML into the final package");
            Check.Equal(Path.GetFileName(folder), LegacyGraphCodec.Load(xmlPath).Building, "The XML names the final package");
            Check.Require(desired.RoutingEquals(LegacyGraphCodec.Load(xmlPath)) &&
                desired.RoutingEquals(LegacyGraphCodec.FromIni(iniPath)), "The saved XML and INI describe the same routes");
            Check.Require(BuildingGraphSidecar.FindEnhanced(iniPath) == null, "Creating a legacy graph leaves enhanced conversion explicit");

            EditorSession Reopen() => new(BuildingStore.Load(folder, root), schema, root);
            var reopened = Reopen();
            Check.Require(!reopened.IsDirty && reopened.HasLegacySidecar && !reopened.LegacyGraphConflict &&
                reopened.LegacyGraph!.RoutingEquals(desired), "Reopening recognises the saved pair, with a clean history");
            var savedXmlBytes = File.ReadAllBytes(xmlPath);
            var xmlWriteTime = new DateTime(2020, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(xmlPath, xmlWriteTime);
            reopened.EnsureLegacyGraphFile();
            Check.Require(!reopened.IsDirty && savedXmlBytes.SequenceEqual(File.ReadAllBytes(xmlPath)) &&
                File.GetLastWriteTimeUtc(xmlPath) == xmlWriteTime, "Reopening and requesting an existing graph leaves it untouched");
            var modified = reopened.LegacyGraph! with { NotFlip = true };
            reopened.EditLegacyGraph(modified, "Change turning rule");
            var iniBefore = File.ReadAllBytes(iniPath);
            var xmlExternal = LegacyGraphCodec.Write(desired with { StationNotBlock = true });
            File.WriteAllBytes(xmlPath, xmlExternal);
            Check.Require(!reopened.Save(root).Saved && reopened.IsDirty &&
                iniBefore.SequenceEqual(File.ReadAllBytes(iniPath)) && xmlExternal.SequenceEqual(File.ReadAllBytes(xmlPath)),
                "A concurrent change to XML blocks both writes and retains the unsaved edit");
            var conflict = Reopen();
            Check.Require(conflict.LegacyGraphConflict, "A mismatch is visible when loading");
            conflict.UseLegacyXml();
            saved = conflict.Save(root);
            Check.Require(saved.Saved && LegacyGraphCodec.FromIni(iniPath).StationNotBlock,
                "Choosing the XML explicitly transfers its changed rule to the INI: " + saved.Message);
            Check.Require(!Reopen().LegacyGraphConflict, "The synchronised package reopens without a mismatch");
            File.WriteAllBytes(xmlPath, LegacyGraphCodec.Write(desired));
            conflict = Reopen();
            conflict.UseLegacyIni();
            saved = conflict.Save(root);
            Check.Require(saved.Saved && LegacyGraphCodec.Load(xmlPath).StationNotBlock,
                "Choosing the INI transfers its rule to the XML: " + saved.Message);

            var readOnly = new EditorSession(BuildingStore.Load(BuildingStore.LocationOf(folder, root)
                with { Writable = false }), schema, root);
            Check.Reject(() => readOnly.EditLegacyGraph(desired, "Attempt a read-only edit"),
                "A read-only graph cannot stage a routing change");

            var iniOnly = Path.Combine(GameRoot.MediaRoot(root), "workshop_wip", "ini_only");
            Directory.CreateDirectory(iniOnly);
            foreach (var name in new[] { "building.ini", "renderconfig.ini" })
                File.Copy(Path.Combine(folder, name), Path.Combine(iniOnly, name));
            var pending = new EditorSession(BuildingStore.Load(iniOnly, root), schema, root);
            var disk = File.ReadAllBytes(pending.Building.IniPath);
            var routing = LegacyGraphCodec.FromIni(pending.Building.IniPath);
            pending.Apply(pending.Document.InsertLines(pending.Document.FileEndLine, ["$ROADVEHICLE_NOTFLIP"]), "Pending rule");
            int beforeClick = pending.History.Labels.Count;
            pending.EnsureLegacyGraphFile();
            var generated = Path.Combine(iniOnly, "wo_legacy_graph.xml");
            Check.Require(routing.RoutingEquals(LegacyGraphCodec.Load(generated)) &&
                disk.SequenceEqual(File.ReadAllBytes(pending.Building.IniPath)),
                "The first Routing click generates the saved INI's routing and leaves the INI byte-identical");
            Check.Require(pending.IsDirty && pending.History.Labels.Count == beforeClick && pending.LegacyGraph!.NotFlip,
                "Generating from disk preserves pending INI edits and undo");
            saved = pending.Save(root);
            Check.Require(saved.Saved && LegacyGraphCodec.Load(generated).NotFlip,
                "The later explicit Save synchronises the pending routing edit: " + saved.Message);
            CheckSharedStockNames(root, folder, schema);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    static void CheckSharedStockNames(string root, string source, BuildingSchema schema)
    {
        var shared = Path.Combine(GameRoot.MediaRoot(root), "buildings_types");
        Directory.CreateDirectory(shared);
        EditorSession OpenStock(string name)
        {
            var ini = Path.Combine(shared, name + ".ini");
            File.Copy(Path.Combine(source, "building.ini"), ini);
            var location = BuildingStore.LocationOf(source, root) with
            {
                Source = BuildingSource.Native, Name = name, Folder = shared, IniPath = ini, Writable = false,
                RenderConfigPath = null, RenderConfigLines = File.ReadAllLines(Path.Combine(source, "renderconfig.ini"))
            };
            return new(BuildingStore.Load(location), schema, root);
        }
        var first = OpenStock("depot");
        var second = OpenStock("quarry");
        first.EnsureLegacyGraphFile();
        var firstXml = Path.Combine(shared, "wo_legacy_graph.xml");
        var firstBytes = File.ReadAllBytes(firstXml);
        Check.Equal(firstXml, BuildingGraphSidecar.FindLegacy(first.Building.IniPath), "The shared fixed XML belongs to depot.ini");
        Check.Require(BuildingGraphSidecar.FindLegacy(second.Building.IniPath) == null, "quarry.ini cannot inherit depot's graph");
        Check.Reject(second.EnsureLegacyGraphFile, "Opening another stock INI cannot replace the first graph");
        Check.Require(firstBytes.SequenceEqual(File.ReadAllBytes(firstXml)) && !second.HasLegacySidecar,
            "The other building preserves the occupied XML and never adopts it as its own");
        var quarryXml = Path.Combine(shared, "quarry.legacy.xml");
        var quarryBytes = LegacyGraphCodec.Write(LegacyGraphCodec.FromIni(second.Building.IniPath));
        File.WriteAllBytes(quarryXml, quarryBytes);
        second.EnsureLegacyGraphFile();
        Check.Require(second.HasLegacySidecar && BuildingGraphSidecar.FindLegacy(second.Building.IniPath) == quarryXml &&
            firstBytes.SequenceEqual(File.ReadAllBytes(firstXml)) && quarryBytes.SequenceEqual(File.ReadAllBytes(quarryXml)),
            "A stock INI can still reuse its own named legacy graph beside another building's fixed XML");
    }
}
