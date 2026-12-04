using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using static WorldOverhaul.BuildingEditor.Graphs.BuildingGraphNative;

namespace WorldOverhaul.BuildingEditor.Graphs;

/// <summary>Reads the game's vehicle records and serializes the editable legacy format using buildingGraph.</summary>
public static class LegacyGraphCodec
{
    static readonly string[] Uses = ["both", "in", "out"];
    static readonly string[] BayKinds = ["service", "garage", "personal"];
    static readonly string[] PointKinds = ["advanced", "stationEntry", "stationDetour", "parkingDetour"];

    public static LegacyGraphSnapshot Load(string path) => Read(File.ReadAllBytes(path));

    public static LegacyGraphSnapshot Read(byte[] xml) => WithLibrary(() => ReadXml(xml));

    static LegacyGraphSnapshot ReadXml(byte[] xml)
    {
        byte[] error = new byte[4096];
        int status = wobg_read_legacy_xml(xml, (uint)xml.Length, out nint graph, error, (uint)error.Length);
        Check(status, error);
        try
        {
            // The C API exposes all records, but the building name is available only in the file header.
            using var stream = new MemoryStream(xml);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            reader.MoveToContent();
            return Snapshot(graph, reader.GetAttribute("building")!);
        }
        catch (XmlException ex) { throw new InvalidDataException(ex.Message, ex); }
        finally { wobg_free_legacy(graph); }
    }

    public static LegacyGraphSnapshot FromIni(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string building = Path.GetFileNameWithoutExtension(fullPath);
        if (building.Equals("building", StringComparison.OrdinalIgnoreCase))
            building = Path.GetFileName(Path.GetDirectoryName(fullPath))!;
        return FromIni(File.ReadAllBytes(fullPath), building);
    }

    public static LegacyGraphSnapshot FromIni(byte[] ini, string building) => WithLibrary(() => WithScratchFile((file, nativeFile) =>
    {
        File.WriteAllBytes(file, ini);
        byte[] notes = new byte[8192], error = new byte[4096];
        int status = wobg_read_definition_ini(nativeFile, out nint graph, notes, (uint)notes.Length, error, (uint)error.Length);
        Check(status, error);
        try
        {
            var snapshot = Snapshot(graph, building);
            if (notes[0] == 0) return snapshot;
            string message = Message(notes, 0).TrimEnd();
            EditorLog.Write($"Legacy road routing in {building}: {message}");
            return snapshot with { IniReaderNotes = message };
        }
        finally { wobg_free_legacy(graph); }
    }));

    static LegacyGraphSnapshot Snapshot(nint graph, string building)
    {
        var counts = Initialize<LegacyCounts>();
        var rules = Initialize<LegacyRules>();
        Require(wobg_legacy_counts(graph, ref counts));
        Require(wobg_legacy_rules(graph, ref rules));
        return new(building, rules.StationNotBlock != 0, rules.NotFlip != 0,
            Rows<LegacyDoor, LegacyGraphDoor>(graph, counts.Doors, wobg_legacy_door_at, r =>
                new(r.Index, Uses[r.Use], r.Center, r.Inner, r.AllowPass != 0, Text(r.Source))),
            Rows<LegacyBay, LegacyGraphBay>(graph, counts.Bays, wobg_legacy_bay_at, r =>
                new(BayKinds[r.Kind], r.Index, r.Stop, r.Turn, Text(r.Source))),
            Rows<LegacyPoint, LegacyGraphPoint>(graph, counts.Points, wobg_legacy_point_at, r =>
                new(PointKinds[r.Kind], r.Bay, r.Position, Text(r.Source))));
    }

    public static byte[] Write(LegacyGraphSnapshot value) => WithLibrary(() => WriteXml(value));

    static byte[] WriteXml(LegacyGraphSnapshot value)
    {
        Require(wobg_legacy_create(XmlConvert.VerifyXmlChars(value.Building), out nint graph));
        try
        {
            var rules = Initialize<LegacyRules>();
            rules.StationNotBlock = Convert.ToByte(value.StationNotBlock);
            rules.NotFlip = Convert.ToByte(value.NotFlip);
            Require(wobg_legacy_set_rules(graph, rules));
            foreach (var door in value.Doors)
            {
                var row = Initialize<LegacyDoor>();
                row.Index = door.Index;
                row.Use = Code(Uses, door.Use, "door use");
                row.Center = door.Center;
                row.Inner = door.Inner;
                row.AllowPass = Convert.ToByte(door.AllowPass);
                WithSource(door.Source, ptr => { row.Source = ptr; return wobg_legacy_add_door(graph, row); });
            }
            foreach (var bay in value.Bays)
            {
                var row = Initialize<LegacyBay>();
                row.Index = bay.Index;
                row.Kind = Code(BayKinds, bay.Kind, "bay kind");
                row.Stop = bay.Stop;
                row.Turn = bay.Turn;
                WithSource(bay.Source, ptr => { row.Source = ptr; return wobg_legacy_add_bay(graph, row); });
            }
            foreach (var point in value.Points)
            {
                var row = Initialize<LegacyPoint>();
                row.Kind = Code(PointKinds, point.Kind, "point kind");
                row.Bay = point.Bay;
                row.Position = point.Position;
                WithSource(point.Source, ptr => { row.Source = ptr; return wobg_legacy_add_point(graph, row); });
            }
            return WithScratchFile((file, nativeFile) =>
            {
                byte[] error = new byte[4096];
                Check(wobg_write_legacy(graph, nativeFile, error, (uint)error.Length), error);
                var xml = File.ReadAllBytes(file);
                // The construction API permits duplicate IDs. Validate the actual serialized result before publishing.
                Check(wobg_read_legacy_xml(xml, (uint)xml.Length, out nint verified, error, (uint)error.Length), error);
                wobg_free_legacy(verified);
                return xml;
            });
        }
        finally { wobg_free_legacy(graph); }
    }

    static uint Code(string[] choices, string value, string field)
    {
        int index = Array.IndexOf(choices, value);
        return index >= 0 ? (uint)index : throw new InvalidDataException($"Unknown {field} '{value}'.");
    }

    static void WithSource(string source, Func<nint, int> add)
    {
        nint pointer = Marshal.StringToCoTaskMemUTF8(XmlConvert.VerifyXmlChars(source));
        try { Require(add(pointer)); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    static void Check(int status, byte[] error)
    {
        if (status != 0) throw new InvalidDataException(Message(error, status));
    }

    // INI reading and XML writing are file-based in the native API. Keep user paths on the .NET
    // side and use an existing, exclusively named file so concurrent documents can never collide.
    static T WithScratchFile<T>(Func<string, string, T> operation)
    {
        string file = Path.GetTempFileName();
        try
        {
            if (file.All(char.IsAscii) && file.Length < 260) return operation(file, file);
            var path = new StringBuilder(32768);
            uint size = GetShortPathNameW(file, path, (uint)path.Capacity);
            return operation(file, size > 0 && size < path.Capacity ? path.ToString() : file);
        }
        finally { File.Delete(file); }
    }

    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint capacity);
}
