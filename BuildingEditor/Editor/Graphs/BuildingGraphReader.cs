using System.Xml;
using static WorldOverhaul.BuildingEditor.Graphs.BuildingGraphNative;

namespace WorldOverhaul.BuildingEditor.Graphs;

/// <summary>Reads Infrastructure's checked, vehicle-independent geometry. No graph DLL ships with the editor.</summary>
public static class BuildingGraphReader
{
    public static BuildingGraphSnapshot Load(string path, string gameRoot)
    {
        byte[] xml = File.ReadAllBytes(path);
        if (PreviousFormat(xml)) return PreviousBuildingGraphXml.Read(xml);
        return Read(gameRoot, xml, null);
    }

    // Only the old place/node schema needs compatibility handling. Current format="1" is
    // also used by Infrastructure and must reach the native reader without XML rewriting.
    static bool PreviousFormat(byte[] xml)
    {
        try
        {
            using var input = new MemoryStream(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            reader.MoveToContent();
            if (reader.Name != "buildingGraph") return false;
            if (reader.GetAttribute("format") == "enhanced") return true;
            if (reader.GetAttribute("format") != "1") return false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.Depth == 1 && reader.Name == "places") return true;
                if (reader.Depth == 2 && reader.Name == "door")
                    return reader.GetAttribute("index") != null && reader.GetAttribute("use") != null;
                if (reader.Depth == 1 && reader.Name == "bays") return false;
            }
            return false;
        }
        catch (XmlException ex) { throw new InvalidDataException(ex.Message, ex); }
    }

    public static BuildingGraphSnapshot FromDefinition(string gameRoot, byte[] ini, string building) =>
        Read(gameRoot, ini, building);

    static BuildingGraphSnapshot Read(string gameRoot, byte[] bytes, string? definition) => WithLibrary(gameRoot, api =>
    {
        byte[] error = new byte[4096], notes = new byte[8192];
        nint graph;
        int status = definition == null
            ? api.ReadGraph(bytes, (uint)bytes.Length, out graph, error, (uint)error.Length)
            : api.ReadDefinition(bytes, (uint)bytes.Length, definition, 0, out graph,
                notes, (uint)notes.Length, error, (uint)error.Length);
        if (status != 0) throw new InvalidDataException(Message(error, status));
        try
        {
            byte[] report = new byte[16384];
            status = api.Check(graph, report, (uint)report.Length, error, (uint)error.Length);
            if (status != 0) throw new InvalidDataException(Message(report[0] == 0 ? error : report, status).TrimEnd());
            var counts = api.GetCounts(graph);
            uint laneIndex = 0, doorIndex = 0;
            return new BuildingGraphSnapshot(
                Rows<Level, GraphLevel>(graph, counts.Levels, api.LevelAt, r => new(Text(r.Id), r.Height, Optional(r.Clearance))),
                Rows<Door, GraphDoor>(graph, counts.Doors, api.DoorAt, r =>
                    new(doorIndex++, r.Right == r.Left && r.Right < 2 ? Uses[r.Right] : "both",
                        r.Position, r.DirX, r.DirZ, Text(r.Level), null)
                    {
                        Id = Text(r.Id), Right = Uses[r.Right], Left = Uses[r.Left], LaneOffset = r.LaneOffset,
                        Connection = r.Connection < 0 ? null : r.Connection, Group = Text(r.Group)
                    }),
                Rows<Bay, GraphPlace>(graph, counts.Bays, api.BayAt, r =>
                {
                    var (dx, dz) = Math.SinCos(r.Angle * Math.PI / 180);
                    return new(Text(r.Id), "", r.Flip == 1 ? "flip" : "noflip", r.Flip == 2 ? "flip" : "noflip",
                        dx, dz, r.Position, r.Entry, [r.Entry], [r.Exit], [])
                    {
                        Kind = Kinds[r.Kind], Length = r.Length, Electric = r.Electric != 0,
                        Group = Text(r.Group), Follows = Text(r.Follows)
                    };
                }),
                Rows<Node, GraphNode>(graph, counts.Nodes, api.NodeAt, r => new(Text(r.Id), r.Position, Text(r.Level),
                    Roles[r.Role], null, "", 0, Text(r.Source))
                {
                    DoorLane = Text(r.DoorLane),
                    Moves = Copy<Move>(r.Moves, r.MoveCount).Select(m => new GraphMove(Text(m.From), Text(m.To), 0)).ToArray()
                }),
                Rows<Lane, GraphLane>(graph, counts.Lanes, api.LaneAt, r => new(Text(r.Id), Text(r.From), Text(r.To),
                    Shape(api, graph, laneIndex++, r), Optional(r.Width), Optional(r.Speed), null, "", null, null, r.Length)
                {
                    Direction = r.Direction, Follows = Text(r.Follows), Group = Text(r.Group), Electric = r.Electric != 0
                }))
            {
                DynamicAccess = true, Building = Text(counts.Building), Source = Text(counts.Source),
                Notes = notes[0] == 0 ? "" : Message(notes, 0).TrimEnd(),
                Groups = Rows<Group, GraphGroup>(graph, counts.Groups, api.GroupAt,
                    r => new(Text(r.Id), r.Moving, r.LeavingFirst != 0))
            };
        }
        finally { api.Free(graph); }
    });

    // Keep every authored corner. For arcs ask the same DLL as the game for points along
    // the actual curve, including its change in elevation. Endpoints come from the nodes.
    static IReadOnlyList<GraphPoint> Shape(Library api, nint graph, uint laneIndex, Lane lane)
    {
        var pieces = Copy<Piece>(lane.Pieces, lane.PieceCount);
        var points = new List<GraphPoint>();
        double distance = 0;
        for (int i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            if (piece.Kind == 1)
            {
                int steps = (int)Math.Clamp(Math.Ceiling(Math.Abs(piece.Angle) * 36 / Math.PI), 2, 720);
                for (int j = 1; j < steps; j++)
                    points.Add(api.Position(graph, laneIndex, distance + j * piece.Length / steps));
            }
            if (i + 1 < pieces.Length) points.Add(piece.End);
            distance += piece.Length;
        }
        return points;
    }

    static readonly string[] Uses = ["in", "out", "variable"];
    static readonly string[] Kinds = ["station", "parking", "personal"];
    static readonly string[] Roles = ["point", "split", "merge", "junction", "door"];
    static double? Optional(double value) => value == 0 ? null : value;
    static unsafe T[] Copy<T>(nint pointer, uint count) where T : unmanaged =>
        new ReadOnlySpan<T>((void*)pointer, checked((int)count)).ToArray();
}
