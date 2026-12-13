using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WorldOverhaul.BuildingEditor.Graphs;

/// <summary>Reads the pre-bay authored graph XML that stored vehicle endpoints as places.</summary>
internal static class PreviousBuildingGraphXml
{
    private static readonly HashSet<string> DoorUses = ["both", "in", "out"];
    private static readonly HashSet<string> PlaceFlips = ["flip", "noflip"];
    private static readonly HashSet<string> NodeRoles = ["door-in", "door-out", "place", "turn", "point", "split", "merge", "wait", "junction"];

    internal static BuildingGraphSnapshot Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length == 0) throw new InvalidDataException("The previous building graph is empty.");
        try
        {
            using var input = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 8 * 1024 * 1024,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            });
            var root = XElement.Load(reader, LoadOptions.SetLineInfo);
            if (root.Name != "buildingGraph" || root.Attribute("format")?.Value is not ("1" or "enhanced") ||
                root.Attribute("source")?.Value is not ("authored" or "points" or "legacy"))
                throw Invalid(root, "Expected a previous-format building graph.");
            string building = Identifier(root, "building");

            // Format 1 was later reused for the bays schema. Only the earlier places
            // dialect belongs here; the current schema is read by the Infrastructure API.
            if (root.Element("places") == null || root.Element("bays") != null)
                throw Invalid(root, "Expected the previous places-based graph schema.");

            var levelsElement = One(root, "levels");
            var levels = levelsElement == null
                ? new[] { new GraphLevel("ground", 0, null) }
                : Items(levelsElement, "level").Select(level => new GraphLevel(
                    Identifier(level, "id"), Number(level, "height"), OptionalNumber(level, "clearance"))).ToArray();
            Unique(levels.Select(level => level.Id), "level ID");
            if (levels.Length == 0) throw Invalid(levelsElement!, "The levels section must contain a level.");
            var levelIds = levels.Select(level => level.Id).ToHashSet(StringComparer.Ordinal);

            var doorsElement = One(root, "doors");
            IEnumerable<GraphDoor> doorRows = doorsElement == null ? Array.Empty<GraphDoor>() : Items(doorsElement, "door").Select(door =>
            {
                uint index = UInt(door, "index");
                string use = Required(door, "use");
                if (!DoorUses.Contains(use)) throw Invalid(door, "Unknown door use " + use + ".");
                return new GraphDoor(index, use, Point(door), Number(door, "dirX"), Number(door, "dirZ"),
                    door.Attribute("level") == null ? "ground" : Identifier(door, "level"), OptionalInt(door, "passWith"));
            });
            var doors = doorRows.ToArray();
            Unique(doors.Select(door => door.Index), "door index");
            var doorIds = doors.Select(door => door.Index).ToHashSet();
            foreach (var door in doors)
            {
                if (!levelIds.Contains(door.Level)) throw Invalid(doorsElement!, "Door references missing level " + door.Level + ".");
                if (door.PassWith is { } passWith && !doorIds.Contains(checked((uint)passWith)))
                    throw Invalid(doorsElement!, "Door references missing passWith door " + passWith + ".");
            }

            var placesElement = One(root, "places")!;
            var places = Items(placesElement, "place").Select(place =>
            {
                EnsureChildren(place, "stop", "turn", "entry", "exit");
                string arrival = Required(place, "arrival"), departure = Required(place, "departure");
                if (!PlaceFlips.Contains(arrival) || !PlaceFlips.Contains(departure))
                    throw Invalid(place, "Place arrival and departure must be flip or noflip.");
                var entryDoors = ParseDoorList(place.Attribute("entryDoors")?.Value, place);
                return new GraphPlace(Identifier(place, "id"), Identifier(place, "node"), arrival, departure,
                    Number(place, "facingX"), Number(place, "facingZ"), Point(ExactlyOne(place, "stop")),
                    Point(ExactlyOne(place, "turn")), ReadPlacePoints(place, "entry"), ReadPlacePoints(place, "exit"), entryDoors);
            }).ToArray();
            Unique(places.Select(place => place.Id), "place ID");
            var placeIds = places.Select(place => place.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var place in places)
                foreach (uint entryDoor in place.EntryDoors)
                    if (!doorIds.Contains(entryDoor)) throw Invalid(placesElement, "Place " + place.Id + " references missing door " + entryDoor + ".");

            var nodesElement = One(root, "nodes");
            IEnumerable<GraphNode> nodeRows = nodesElement == null ? Array.Empty<GraphNode>() : Items(nodesElement, "node").Select(node =>
            {
                EnsureChildren(node, "move");
                string role = Required(node, "role");
                if (!NodeRoles.Contains(role)) throw Invalid(node, "Unknown node role " + role + ".");
                string control = node.Attribute("control")?.Value ?? "first-come";
                if (control is not ("first-come" or "priority")) throw Invalid(node, "Unknown node control " + control + ".");
                return new GraphNode(Identifier(node, "id"), Point(node), node.Attribute("level") == null ? "ground" : Identifier(node, "level"), role,
                    OptionalInt(node, "door"), node.Attribute("place") == null ? "" : Identifier(node, "place"), OptionalUInt(node, "capacity") ?? 0,
                    node.Attribute("src")?.Value ?? "")
                {
                    Control = control,
                    Moves = node.Elements("move").Select(move => new GraphMove(Identifier(move, "from"), Identifier(move, "to"),
                        OptionalUInt(move, "priority") ?? 0)).ToArray()
                };
            });
            var nodes = nodeRows.ToArray();
            Unique(nodes.Select(node => node.Id), "node ID");
            var byNode = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                if (!levelIds.Contains(node.Level)) throw Invalid(nodesElement!, "Node " + node.Id + " references missing level " + node.Level + ".");
                if (node.Door is { } door && !doorIds.Contains(checked((uint)door)))
                    throw Invalid(nodesElement!, "Node " + node.Id + " references missing door " + door + ".");
                if (node.Place.Length > 0 && !placeIds.Contains(node.Place))
                    throw Invalid(nodesElement!, "Node " + node.Id + " references missing place " + node.Place + ".");
                if ((node.Role is "door-in" or "door-out") && node.Door == null)
                    throw Invalid(nodesElement!, "Door node " + node.Id + " must reference a door.");
                if ((node.Role == "place") != (node.Place.Length > 0))
                    throw Invalid(nodesElement!, "Place node " + node.Id + " must name exactly one place.");
            }
            foreach (var place in places)
            {
                if (!byNode.TryGetValue(place.Node, out var node) || node.Role != "place" || node.Place != place.Id)
                    throw Invalid(placesElement, "Place " + place.Id + " must reference its matching place node.");
            }

            var lanesElement = One(root, "lanes");
            XElement[] laneElements = lanesElement == null ? Array.Empty<XElement>() : Items(lanesElement, "lane").ToArray();
            var lanes = laneElements.Select(lane =>
            {
                EnsureChildren(lane, "point");
                string from = Identifier(lane, "from"), to = Identifier(lane, "to");
                if (!byNode.TryGetValue(from, out var start) || !byNode.TryGetValue(to, out var end))
                    throw Invalid(lane, "Lane endpoints must reference existing nodes.");
                var points = lane.Elements("point").Select(Point).ToArray();
                double? width = OptionalNumber(lane, "width"), speed = OptionalNumber(lane, "speed"), clearance = OptionalNumber(lane, "clearance");
                if (width is <= 0 || speed is <= 0 || clearance is <= 0)
                    throw Invalid(lane, "Lane width, speed, and clearance must be positive when supplied.");
                string? arrival = OptionalFlip(lane, "arrival"), departure = OptionalFlip(lane, "departure");
                double length = PolylineLength(start.Position, points, end.Position);
                if (!double.IsFinite(length)) throw Invalid(lane, "Lane length is outside the supported numeric range.");
                return new GraphLane(Identifier(lane, "id"), from, to, points, width, speed, clearance,
                    lane.Attribute("vehicles")?.Value ?? "", arrival, departure, length);
            }).ToArray();
            Unique(lanes.Select(lane => lane.Id), "lane ID");
            var byLane = lanes.ToDictionary(lane => lane.Id, StringComparer.Ordinal);
            foreach (var node in nodes)
                foreach (var move in node.Moves)
                    if (!byLane.TryGetValue(move.From, out var incoming) || !byLane.TryGetValue(move.To, out var outgoing))
                        throw Invalid(nodesElement!, "Node " + node.Id + " move references a missing lane.");
                    else if (incoming.To != node.Id || outgoing.From != node.Id)
                        throw Invalid(nodesElement!, "Node " + node.Id + " move does not join lanes at that node.");

            return new BuildingGraphSnapshot(levels, doors, places, nodes, lanes)
                { Building = building, Source = Required(root, "source") };
        }
        catch (XmlException error) { throw new InvalidDataException("Invalid previous building graph XML: " + error.Message, error); }
        catch (FormatException error) { throw new InvalidDataException("Invalid value in previous building graph XML: " + error.Message, error); }
        catch (OverflowException error) { throw new InvalidDataException("Out-of-range value in previous building graph XML: " + error.Message, error); }
    }

    private static XElement? One(XElement parent, string name)
    {
        var matches = parent.Elements(name).ToArray();
        if (matches.Length > 1) throw Invalid(parent, "Duplicate " + name + " section.");
        return matches.SingleOrDefault();
    }

    private static IEnumerable<XElement> Items(XElement section, string name)
    {
        foreach (var item in section.Elements())
            if (item.Name != name) throw Invalid(item, "Unexpected " + item.Name + " in " + section.Name + ".");
        return section.Elements(name);
    }

    private static void EnsureChildren(XElement parent, params string[] allowed)
    {
        foreach (var child in parent.Elements())
            if (!allowed.Contains(child.Name.LocalName, StringComparer.Ordinal) || child.Name.Namespace != XNamespace.None)
                throw Invalid(child, "Unexpected " + child.Name + " in " + parent.Name + ".");
    }

    private static XElement ExactlyOne(XElement parent, string name)
    {
        var matches = parent.Elements(name).ToArray();
        if (matches.Length != 1) throw Invalid(parent, "Expected exactly one " + name + " element.");
        return matches[0];
    }

    private static IReadOnlyList<GraphPoint> ReadPlacePoints(XElement place, string name) =>
        place.Elements(name).Select(Point).ToArray();

    private static GraphPoint Point(XElement element) => new(Number(element, "x"), Number(element, "y"), Number(element, "z"));

    private static string Required(XElement element, string name)
    {
        string? value = element.Attribute(name)?.Value;
        if (string.IsNullOrWhiteSpace(value)) throw Invalid(element, "Missing " + name + " attribute.");
        return value;
    }

    private static string Identifier(XElement element, string name)
    {
        string value = Required(element, name);
        if (value.Any(char.IsWhiteSpace)) throw Invalid(element, "Invalid whitespace in " + name + " identifier.");
        return value;
    }

    private static double Number(XElement element, string name)
    {
        string value = Required(element, name);
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) || !double.IsFinite(result))
            throw Invalid(element, "Invalid finite number for " + name + ".");
        return result;
    }

    private static double? OptionalNumber(XElement element, string name) =>
        element.Attribute(name) == null ? null : Number(element, name);

    private static uint UInt(XElement element, string name) =>
        uint.TryParse(Required(element, name), NumberStyles.None, CultureInfo.InvariantCulture, out uint value)
            ? value : throw Invalid(element, "Invalid unsigned integer for " + name + ".");

    private static uint? OptionalUInt(XElement element, string name) =>
        element.Attribute(name) == null ? null : UInt(element, name);

    private static int? OptionalInt(XElement element, string name)
    {
        if (element.Attribute(name) == null) return null;
        string value = Required(element, name);
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int result) || result < -1)
            throw Invalid(element, "Invalid index for " + name + ".");
        if (result == -1) return null;
        return result;
    }

    private static uint[] ParseDoorList(string? text, XElement place)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var result = text.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(token => uint.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out uint index)
                ? index : throw Invalid(place, "Invalid entry door index " + token + ".")).ToArray();
        Unique(result, "place entry door index");
        return result;
    }

    private static string? OptionalFlip(XElement element, string name)
    {
        string? value = element.Attribute(name)?.Value;
        if (value != null && !PlaceFlips.Contains(value)) throw Invalid(element, "Invalid " + name + " flip value.");
        return value;
    }

    private static double PolylineLength(GraphPoint from, IReadOnlyList<GraphPoint> points, GraphPoint to)
    {
        double length = 0;
        var previous = from;
        foreach (var point in points.Append(to))
        {
            double x = point.X - previous.X, y = point.Y - previous.Y, z = point.Z - previous.Z;
            length += Math.Sqrt(x * x + y * y + z * z);
            previous = point;
        }
        return length;
    }

    private static void Unique<T>(IEnumerable<T> values, string label) where T : notnull
    {
        var seen = new HashSet<T>();
        foreach (var value in values)
            if (!seen.Add(value)) throw new InvalidDataException("Duplicate " + label + ": " + value + ".");
    }

    private static InvalidDataException Invalid(XObject source, string message)
    {
        var line = (IXmlLineInfo)source;
        return new InvalidDataException(line.HasLineInfo() ? message + " (line " + line.LineNumber + ")" : message);
    }
}
