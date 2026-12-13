using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Graphs;

/// <summary>Reads and writes the editor's raw legacy routing records. Graph conversion and geometry
/// belong to buildingGraph; this codec only persists the authored INI records and their sidecar.</summary>
public static class LegacyGraphCodec
{
    public static LegacyGraphSnapshot Load(string path) => Read(File.ReadAllBytes(path));

    public static LegacyGraphSnapshot Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader, LoadOptions.SetLineInfo).Root ?? throw new InvalidDataException("The legacy graph has no root element.");
            RequireName(root, "buildingGraph");
            Attributes(root, ["format", "building"], ["generator"]);
            if (Required(root, "format") != "legacy") throw Error(root, "The root format must be 'legacy'.");
            string building = Required(root, "building");
            var doors = new List<LegacyGraphDoor>();
            var bays = new List<LegacyGraphBay>();
            var points = new List<LegacyGraphPoint>();
            bool stationNotBlock = false, notFlip = false;
            var sections = new HashSet<string>(StringComparer.Ordinal);
            foreach (var section in root.Elements())
            {
                if (!sections.Add(section.Name.LocalName)) throw Error(section, "<" + section.Name.LocalName + "> is given more than once.");
                switch (section.Name.LocalName)
                {
                    case "rules":
                        Attributes(section, ["stationNotBlock", "notFlip"], []);
                        Empty(section);
                        stationNotBlock = YesNo(section, "stationNotBlock");
                        notFlip = YesNo(section, "notFlip");
                        break;
                    case "doors":
                        Attributes(section, [], []);
                        foreach (var item in section.Elements())
                        {
                            RequireName(item, "door");
                            Attributes(item, ["index", "use", "allowPass", "x", "y", "z", "innerX", "innerY", "innerZ"], ["src"]);
                            Empty(item);
                            string use = Required(item, "use");
                            if (use is not ("both" or "in" or "out")) throw Error(item, "door use must be both, in or out.");
                            doors.Add(new(UInt(item, "index"), use, Point(item, "x", "y", "z"),
                                Point(item, "innerX", "innerY", "innerZ"), YesNo(item, "allowPass"), Optional(item, "src")));
                        }
                        break;
                    case "bays":
                        Attributes(section, [], []);
                        foreach (var item in section.Elements())
                        {
                            RequireName(item, "bay");
                            Attributes(item, ["kind", "index"], ["src"]);
                            string kind = Required(item, "kind");
                            if (kind is not ("service" or "garage" or "personal")) throw Error(item, "bay kind must be service, garage or personal.");
                            var children = item.Elements().ToArray();
                            if (children.Length != 2 || children[0].Name.LocalName != "stop" || children[1].Name.LocalName != "turn")
                                throw Error(item, "<bay> needs one <stop> followed by one <turn>.");
                            var stop = children[0]; var turn = children[1];
                            Attributes(stop, ["x", "y", "z"], []); Empty(stop);
                            Attributes(turn, ["x", "y", "z"], []); Empty(turn);
                            bays.Add(new(kind, UInt(item, "index"), Point(stop, "x", "y", "z"), Point(turn, "x", "y", "z"), Optional(item, "src")));
                        }
                        break;
                    case "points":
                        Attributes(section, [], []);
                        foreach (var item in section.Elements())
                        {
                            RequireName(item, "point");
                            Attributes(item, ["kind", "bay", "x", "y", "z"], ["src"]); Empty(item);
                            string kind = Required(item, "kind");
                            if (kind is not ("advanced" or "stationEntry" or "stationDetour" or "parkingDetour"))
                                throw Error(item, "Unknown legacy route point kind '" + kind + "'.");
                            string bayText = Required(item, "bay");
                            int bay = bayText == "all" ? -1 : Int(item, "bay");
                            if (bay < -1) throw Error(item, "A legacy route point bay must be 'all' or a non-negative index.");
                            points.Add(new(kind, bay, Point(item, "x", "y", "z"), Optional(item, "src")));
                        }
                        break;
                    default: throw Error(section, "Unknown legacy graph element <" + section.Name.LocalName + ">.");
                }
            }
            var result = new LegacyGraphSnapshot(building, stationNotBlock, notFlip, doors, bays, points);
            Validate(result);
            return result;
        }
        catch (XmlException ex) { throw new InvalidDataException(ex.Message, ex); }
        catch (FormatException ex) { throw new InvalidDataException("Invalid legacy graph number or attribute: " + ex.Message, ex); }
    }

    public static LegacyGraphSnapshot FromIni(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string building = Path.GetFileNameWithoutExtension(fullPath);
        if (building.Equals("building", StringComparison.OrdinalIgnoreCase))
            building = Path.GetFileName(Path.GetDirectoryName(fullPath))!;
        return FromIni(File.ReadAllBytes(fullPath), building);
    }

    public static LegacyGraphSnapshot FromIni(byte[] ini, string building) =>
        LegacyGraphIni.ReadRecords(BuildingText.Decode(ini), building);

    public static byte[] Write(LegacyGraphSnapshot value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Validate(value);
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, IndentChars = "  ", NewLineChars = "\r\n", NewLineHandling = NewLineHandling.Replace, OmitXmlDeclaration = false };
        using (var writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("buildingGraph");
            writer.WriteAttributeString("format", "legacy");
            writer.WriteAttributeString("building", value.Building);
            writer.WriteStartElement("rules");
            writer.WriteAttributeString("stationNotBlock", YesNo(value.StationNotBlock));
            writer.WriteAttributeString("notFlip", YesNo(value.NotFlip));
            writer.WriteEndElement();
            writer.WriteStartElement("doors");
            foreach (var door in value.Doors)
            {
                writer.WriteStartElement("door");
                writer.WriteAttributeString("index", door.Index.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("use", door.Use);
                writer.WriteAttributeString("allowPass", YesNo(door.AllowPass));
                WritePoint(writer, "x", "y", "z", door.Center);
                WritePoint(writer, "innerX", "innerY", "innerZ", door.Inner);
                AttributeIf(writer, "src", door.Source);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteStartElement("bays");
            foreach (var bay in value.Bays)
            {
                writer.WriteStartElement("bay");
                writer.WriteAttributeString("kind", bay.Kind);
                writer.WriteAttributeString("index", bay.Index.ToString(CultureInfo.InvariantCulture));
                AttributeIf(writer, "src", bay.Source);
                WritePointElement(writer, "stop", bay.Stop);
                WritePointElement(writer, "turn", bay.Turn);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteStartElement("points");
            foreach (var point in value.Points)
            {
                writer.WriteStartElement("point");
                writer.WriteAttributeString("kind", point.Kind);
                writer.WriteAttributeString("bay", point.Bay < 0 ? "all" : point.Bay.ToString(CultureInfo.InvariantCulture));
                WritePoint(writer, "x", "y", "z", point.Position);
                AttributeIf(writer, "src", point.Source);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndDocument();
        }
        return stream.ToArray();
    }

    static void WritePointElement(XmlWriter writer, string name, GraphPoint value)
    {
        writer.WriteStartElement(name);
        WritePoint(writer, "x", "y", "z", value);
        writer.WriteEndElement();
    }

    static void WritePoint(XmlWriter writer, string x, string y, string z, GraphPoint value)
    {
        writer.WriteAttributeString(x, Number(value.X));
        writer.WriteAttributeString(y, Number(value.Y));
        writer.WriteAttributeString(z, Number(value.Z));
    }

    static string Number(double value) => double.IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture)
        : throw new InvalidDataException("A legacy coordinate must be finite.");
    static void Validate(LegacyGraphSnapshot graph)
    {
        if (string.IsNullOrWhiteSpace(graph.Building)) throw new InvalidDataException("The legacy graph needs a building name.");
        var doorIndexes = new HashSet<uint>();
        foreach (var door in graph.Doors)
        {
            if (!doorIndexes.Add(door.Index)) throw new InvalidDataException("Duplicate legacy door index " + door.Index + ".");
            if (door.Use is not ("both" or "in" or "out")) throw new InvalidDataException("Unknown legacy door use '" + door.Use + "'.");
            if (door.AllowPass && door.Use != "both") throw new InvalidDataException("Allow-pass doors must allow both directions.");
            _ = Number(door.Center.X); _ = Number(door.Center.Y); _ = Number(door.Center.Z);
            _ = Number(door.Inner.X); _ = Number(door.Inner.Y); _ = Number(door.Inner.Z);
        }
        var bayIndexes = new HashSet<(bool Service, uint Index)>();
        foreach (var bay in graph.Bays)
        {
            if (bay.Kind is not ("service" or "garage" or "personal")) throw new InvalidDataException("Unknown legacy bay kind '" + bay.Kind + "'.");
            if (!bayIndexes.Add((bay.Kind == "service", bay.Index))) throw new InvalidDataException("Duplicate legacy bay index " + bay.Index + ".");
            _ = Number(bay.Stop.X); _ = Number(bay.Stop.Y); _ = Number(bay.Stop.Z);
            _ = Number(bay.Turn.X); _ = Number(bay.Turn.Y); _ = Number(bay.Turn.Z);
        }
        foreach (var point in graph.Points)
        {
            if (point.Kind is not ("advanced" or "stationEntry" or "stationDetour" or "parkingDetour")) throw new InvalidDataException("Unknown legacy route point kind '" + point.Kind + "'.");
            if (point.Bay < -1 || point.Bay >= 100) throw new InvalidDataException("A legacy route point must refer to all bays or a bay index from 0 to 99.");
            _ = Number(point.Position.X); _ = Number(point.Position.Y); _ = Number(point.Position.Z);
        }
    }
    static void AttributeIf(XmlWriter writer, string name, string value) { if (!string.IsNullOrEmpty(value)) writer.WriteAttributeString(name, value); }
    static string YesNo(bool value) => value ? "yes" : "no";
    static bool YesNo(XElement item, string name) => Required(item, name) switch
    {
        "yes" => true, "no" => false, _ => throw Error(item, name + " must be yes or no.")
    };
    static GraphPoint Point(XElement item, string x, string y, string z) => new(Real(item, x), Real(item, y), Real(item, z));
    static uint UInt(XElement item, string name) => uint.TryParse(Required(item, name), NumberStyles.None, CultureInfo.InvariantCulture, out uint value)
        ? value : throw Error(item, name + " must be an unsigned integer.");
    static int Int(XElement item, string name) => int.TryParse(Required(item, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
        ? value : throw Error(item, name + " must be an integer.");
    static double Real(XElement item, string name) => double.TryParse(Required(item, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
        ? value : throw Error(item, name + " must be a finite number.");
    static string Required(XElement item, string name) => (string?)item.Attribute(name) ?? throw Error(item, "Missing '" + name + "'.");
    static string Optional(XElement item, string name) => (string?)item.Attribute(name) ?? "";
    static void RequireName(XElement item, string name) { if (item.Name != name) throw Error(item, "Expected <" + name + ">."); }
    static void Empty(XElement item) { if (item.Elements().Any() || item.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))) throw Error(item, "<" + item.Name.LocalName + "> must be empty."); }
    static void Attributes(XElement item, string[] required, string[] optional)
    {
        var allowed = required.Concat(optional).ToHashSet(StringComparer.Ordinal);
        foreach (var attribute in item.Attributes())
            if (!attribute.IsNamespaceDeclaration && !allowed.Contains(attribute.Name.LocalName)) throw Error(item, "Unknown attribute '" + attribute.Name.LocalName + "'.");
        foreach (string name in required) if (item.Attribute(name) == null) throw Error(item, "Missing '" + name + "'.");
    }
    static InvalidDataException Error(XObject item, string message) => new((item as IXmlLineInfo)?.HasLineInfo() == true
        ? "line " + ((IXmlLineInfo)item).LineNumber.ToString(CultureInfo.InvariantCulture) + ": " + message : message);
}
