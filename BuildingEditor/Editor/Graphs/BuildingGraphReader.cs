using System.Text;
using System.Xml;
using System.Xml.Linq;
using static WorldOverhaul.BuildingEditor.Graphs.BuildingGraphNative;

namespace WorldOverhaul.BuildingEditor.Graphs;

public static class BuildingGraphReader
{
    public static BuildingGraphSnapshot Load(string path)
    {
        // Opening the path in .NET also handles Windows filenames outside the active ANSI code page.
        var xml = File.ReadAllBytes(path);
        return WithLibrary(() => Read(xml));
    }

    static unsafe BuildingGraphSnapshot Read(byte[] xml)
    {
        byte[] error = new byte[4096];
        xml = AdaptFormatOne(xml);
        var status = wobg_read_graph_xml(xml, (uint)xml.Length, out nint graph, error, (uint)error.Length);
        if (status != 0) throw new InvalidDataException(Message(error, status));
        try
        {
            byte[] report = new byte[4096];
            while (true)
            {
                status = wobg_check(graph, report, (uint)report.Length, error, (uint)error.Length);
                if (status == 0) break;
                int count = Array.IndexOf(report, (byte)0);
                if (count < report.Length - 1)
                    throw new InvalidDataException(count > 0 ? Encoding.UTF8.GetString(report, 0, count).TrimEnd() : Message(error, status));
                report = new byte[checked(report.Length * 2)];
            }

            var counts = Initialize<Counts>();
            Require(wobg_counts(graph, ref counts));
            return new BuildingGraphSnapshot(
                Rows<Level, GraphLevel>(graph, counts.Levels, wobg_level_at, r => new(Text(r.Id), r.Height, Optional(r.Clearance))),
                Rows<Door, GraphDoor>(graph, counts.Doors, wobg_door_at, r => new(r.Index, DoorUses[r.Use], r.Position,
                    r.DirX, r.DirZ, Text(r.Level), r.PassWith < 0 ? null : r.PassWith)),
                Rows<Place, GraphPlace>(graph, counts.Places, wobg_place_at, r => new(Text(r.Id), Text(r.Node), Flips[r.Arrival],
                    Flips[r.Departure], r.FacingX, r.FacingZ, r.Stop, r.Turn, Copy<GraphPoint>(r.Entry, r.EntryCount),
                    Copy<GraphPoint>(r.Exit, r.ExitCount), Copy<uint>(r.EntryDoors, r.EntryDoorCount))),
                Rows<Node, GraphNode>(graph, counts.Nodes, wobg_node_at, r => new(Text(r.Id), r.Position, Text(r.Level),
                    Roles[r.Role], r.DoorIndex < 0 ? null : r.DoorIndex, Text(r.Place), r.Capacity, Text(r.Source))
                {
                    Control = r.Control == 1 ? "priority" : "first-come",
                    Moves = Copy<Move>(r.Moves, r.MoveCount).Select(m => new GraphMove(Text(m.From), Text(m.To), m.Priority)).ToArray()
                }),
                Rows<Lane, GraphLane>(graph, counts.Lanes, wobg_lane_at, r => new(Text(r.Id), Text(r.From), Text(r.To),
                    Copy<GraphPoint>(r.Points, r.PointCount), Optional(r.Width), Optional(r.Speed), Optional(r.Clearance),
                    Text(r.Vehicles), LaneFlip(r.Arrival), LaneFlip(r.Departure), r.Length)));
        }
        finally { wobg_free_graph(graph); }
    }

    static readonly string[] DoorUses = ["both", "in", "out"];
    static readonly string[] Roles = ["door-in", "door-out", "place", "turn", "point", "split", "merge", "wait", "junction"];
    static readonly string[] Flips = ["flip", "noflip"];
    static string? LaneFlip(uint value) => value == 2 ? null : Flips[value];
    static double? Optional(double value) => value == 0 ? null : value;
    static unsafe IReadOnlyList<T> Copy<T>(nint pointer, uint count) where T : unmanaged =>
        Array.AsReadOnly(new ReadOnlySpan<T>((void*)pointer, checked((int)count)).ToArray());

    // The first enhanced format predates junctions. Adapt metadata in memory, preserving the
    // original explicitly authored nodes, lanes and shape points. Never regenerate the network.
    static byte[] AdaptFormatOne(byte[] xml)
    {
        try
        {
            using var stream = new MemoryStream(xml);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            reader.MoveToContent();
            if (reader.Name != "buildingGraph" || reader.GetAttribute("format") != "1") return xml;
            var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            root.SetAttributeValue("format", "enhanced");
            if ((string?)root.Attribute("source") == "points") root.SetAttributeValue("source", "legacy");
            if (root.Element("conversion") is { } conversion && conversion.Attribute("junctions") == null)
            {
                conversion.SetAttributeValue("junctions", "no");
                conversion.SetAttributeValue("junctionRadius", "1.5");
                conversion.SetAttributeValue("junctionClearance", "1");
                conversion.SetAttributeValue("junctionHeight", "2");
            }
            return Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
        }
        catch (XmlException ex) { throw new InvalidDataException(ex.Message, ex); }
    }
}
