using System.Text;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class DocumentTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static string Tokens(string line) => string.Join(" ", BuildingDocument.Tokenize(line));

    static BuildingDocument Doc(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    public static void Roundtrip()
    {
        var utf8 = new UTF8Encoding(false, true);
        var bom = new byte[] { 0xEF, 0xBB, 0xBF };
        byte[] Cat(byte[] a, byte[] b) => a.Concat(b).ToArray();

        var b1 = Cat(bom, utf8.GetBytes("first\r\nsecond\r\n"));
        var t1 = BuildingText.Decode(b1);
        Check.Require(t1.HasBom, "a leading UTF-8 BOM is detected");
        Check.Equal(65001, t1.Encoding.CodePage, "valid UTF-8 decodes as UTF-8");
        Check.Equal(2, t1.Lines.Count, "two CRLF lines");
        Check.Require(b1.SequenceEqual(t1.Encode()), "UTF-8 + BOM + CRLF roundtrips byte-identically");

        var b2 = utf8.GetBytes("a\nb\n");
        Check.Require(b2.SequenceEqual(BuildingText.Decode(b2).Encode()), "LF roundtrip");

        var b3 = new byte[] { (byte)'"', 0xE9, (byte)'"', (byte)'\n' };
        var t3 = BuildingText.Decode(b3);
        Check.Require(t3.Encoding == Encoding.Latin1, "invalid UTF-8 decodes as Latin-1");
        Check.Equal("\"é\"", t3.Lines[0].Text, "the 0xE9 byte becomes é");
        Check.Require(b3.SequenceEqual(t3.Encode()), "Latin-1 roundtrip");

        var b4 = utf8.GetBytes("a\r\nb\nc\rd");
        var t4 = BuildingText.Decode(b4);
        Check.Require(b4.SequenceEqual(t4.Encode()), "mixed endings roundtrip");
        Check.Equal("\r\n", t4.Lines[0].Ending, "CRLF is one ending");
        Check.Equal("\n", t4.Lines[1].Ending, "LF ending");
        Check.Equal("\r", t4.Lines[2].Ending, "CR ending");
        Check.Equal("", t4.Lines[3].Ending, "no trailing ending");

        var b5 = utf8.GetBytes("abc");
        Check.Require(b5.SequenceEqual(BuildingText.Decode(b5).Encode()), "no-trailing-newline roundtrip");

        var b6 = Array.Empty<byte>();
        Check.Require(b6.SequenceEqual(BuildingText.Decode(b6).Encode()), "empty roundtrip");

        var changed = t1.WithLines(new[] { t1.Lines[0] with { Text = "CHANGED" }, t1.Lines[1] });
        var encoded = changed.Encode();
        Check.Require(changed.HasBom && encoded[0] == 0xEF && encoded[1] == 0xBB && encoded[2] == 0xBF, "the BOM survives an edit");
        Check.Equal("\r\n", changed.Lines[1].Ending, "an untouched line keeps its ending");
        Check.Equal("CHANGED\r\nsecond\r\n", utf8.GetString(encoded[3..]), "only the edited line's text changed");
    }

    public static void Parse()
    {
        var path = Path.Combine(Fixtures.Building, "building.ini");
        var doc = BuildingDocument.Parse(BuildingText.Decode(File.ReadAllBytes(path)), Schema);
        string[] expected =
        {
            "$NAME_STR", "$TYPE_DISTRIBUTION_OFFICE", "$STYLE_FLAG", "$WORKING_VEHICLES_NEEDED", "$STORAGE_FUEL",
            "$CONNECTION_ROAD", "$CONNECTIONS_DEAD_MAKE_FROM_ROADS", "$CONNECTIONS_ROAD_DEAD_SQUARE",
            "$COST_WORK", "$COST_WORK_BUILDING_NODE", "$COST_WORK_VEHICLE_STATION_ACCORDING_NODE", "$COST_RESOURCE_AUTO",
            "$COST_WORK", "$COST_WORK_BUILDING_NODE", "$COST_WORK_BUILDING_NODE", "$COST_RESOURCE_AUTO",
            "$COST_WORK", "$COST_WORK_BUILDING_NODE", "$COST_RESOURCE_AUTO", "$TEXT_CAPTION",
        };
        Check.Equal(expected.Length, doc.Directives.Count, "directive count");
        for (int i = 0; i < expected.Length; i++)
            Check.Equal(expected[i], doc.Directives[i].Name, $"directive {i}");
        Check.Equal(0, doc.Directives[0].Line, "the first directive starts at line 0");
        var road = doc.Find("$CONNECTION_ROAD");
        Check.Equal(1, road.Count, "one $CONNECTION_ROAD");
        Check.Equal(2, road[0].Block.Count, "$CONNECTION_ROAD has two block rows");
        var caption = doc.Find("$TEXT_CAPTION");
        Check.Equal(1, caption.Count, "one $TEXT_CAPTION");
        Check.Equal(3, caption[0].Block.Count, "$TEXT_CAPTION has two rows plus the file end");
        Check.Equal(54, doc.FileEndLine, "the closing end line index");
    }

    public static void Edit()
    {
        // Unchanged values keep a double-space head line verbatim; changing the arg rewrites only it.
        var head = Doc("$NAME_STR  \"Test\"\nend");
        var name = head.Find("$NAME_STR")[0];
        Check.Equal("$NAME_STR  \"Test\"\nend", head.Replace(name, new DirectiveEdit(name.Name)).ToPlainText(), "unchanged values keep the double-space head verbatim");
        Check.Equal("$NAME_STR \"Other\"\nend", head.Replace(name, new DirectiveEdit(name.Name, new[] { "\"Other\"" })).ToPlainText(), "changing the arg rewrites only the head line");

        // Block edits touch only the changed row; extra rows append; fewer rows drop.
        var roadDoc = Doc("$CONNECTION_ROAD\nA\nB\nC\nend");
        var road = roadDoc.Find("$CONNECTION_ROAD")[0];
        Check.Equal("$CONNECTION_ROAD\nA\nX\nC\nend", roadDoc.Replace(road, new DirectiveEdit(road.Name, Block: new[] { "A", "X", "C" })).ToPlainText(), "changing block row 2 rewrites only that row");
        Check.Equal("$CONNECTION_ROAD\nA\nB\nC\nD\nend", roadDoc.Replace(road, new DirectiveEdit(road.Name, Block: new[] { "A", "B", "C", "D" })).ToPlainText(), "extra rows append after the last old row");
        Check.Equal("$CONNECTION_ROAD\nA\nend", roadDoc.Replace(road, new DirectiveEdit(road.Name, Block: new[] { "A" })).ToPlainText(), "fewer rows drop the surplus");

        // Removing the middle directive collapses the blank pair around it.
        var middle = Doc("$NAME_STR \"T\"\n$TYPE_FACTORY\n\n$CONNECTION_ROAD\nA\nB\n\nend");
        Check.Equal("$NAME_STR \"T\"\n$TYPE_FACTORY\n\nend", middle.Remove(middle.Find("$CONNECTION_ROAD")[0]).ToPlainText(), "removing the middle directive collapses the blank pair");

        // Removing the last directive keeps the file's closing end line.
        var fixture = BuildingDocument.Parse(BuildingText.Decode(File.ReadAllBytes(Path.Combine(Fixtures.Building, "building.ini"))), Schema);
        var removed = fixture.Remove(fixture.Find("$TEXT_CAPTION")[0]);
        Check.Require(removed.FileEndLine >= 0, "the file still ends with end");
        Check.Equal("end", removed.Text.Lines[removed.FileEndLine].Text.Trim(), "removing the last directive keeps the file end");

        // Inserting between non-blank lines pads with one blank line on each side.
        var insertDoc = Doc("$NAME_STR \"T\"\n$TYPE_FACTORY\nend");
        Check.Equal("$NAME_STR \"T\"\n\n$STYLE_FLAG modern_industry\n\n$TYPE_FACTORY\nend",
            insertDoc.Insert(1, new DirectiveEdit("$STYLE_FLAG", new[] { "modern_industry" })).ToPlainText(),
            "inserting between non-blank lines adds one blank line on each side");

        // A file without a trailing newline: lines added after its last line get an ending, so
        // nothing runs together when encoded, and the untouched lines keep their bytes.
        var tail = Doc("$NAME_STR \"T\"\n$TYPE_FACTORY");
        var appended = tail.Insert(2, new DirectiveEdit("$STYLE_FLAG", new[] { "modern_industry" }));
        Check.Equal("$NAME_STR \"T\"\n$TYPE_FACTORY\n\n$STYLE_FLAG modern_industry\n", Encoding.UTF8.GetString(appended.Text.Encode()),
            "appending after a last line without an ending separates the lines");
        var rawAppended = tail.InsertLines(2, new[] { "end" });
        Check.Equal("$NAME_STR \"T\"\n$TYPE_FACTORY\nend\n", Encoding.UTF8.GetString(rawAppended.Text.Encode()),
            "InsertLines after a last line without an ending separates the lines");
    }

    public static void Shipped()
    {
        var files = new List<string>();
        string typesDir = Path.Combine(Fixtures.MediaRoot, "buildings_types");
        if (Directory.Exists(typesDir)) files.AddRange(Directory.GetFiles(typesDir, "*.ini"));
        Check.Equal(488, files.Count, "buildings_types ini count");
        string userDir = Path.Combine(Fixtures.MediaRoot, "buildingeditor", "userbuildings");
        if (Directory.Exists(userDir))
            foreach (var folder in Directory.GetDirectories(userDir))
            {
                var ini = Path.Combine(folder, "building.ini");
                if (File.Exists(ini)) files.Add(ini);
            }
        files.Add(Path.Combine(Fixtures.Building, "building.ini"));

        int directives = 0;
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            var text = BuildingText.Decode(bytes);
            var doc = BuildingDocument.Parse(text, Schema);
            foreach (var directive in doc.Directives)
            {
                var rendered = BuildingDocument.Render(new DirectiveEdit(directive.Name, directive.Args, directive.Comment,
                    directive.Block.Select(b => b.Text).ToArray()));
                Check.Equal(1 + directive.Block.Count, rendered.Count, $"rendered line count for {directive.Name}");
                Check.Require(Tokens(text.Lines[directive.Line].Text) == Tokens(rendered[0]), $"head tokens for {directive.Name} in {path}");
                for (int i = 0; i < directive.Block.Count; i++)
                    Check.Require(Tokens(text.Lines[directive.Block[i].Line].Text) == Tokens(rendered[i + 1]), $"block tokens for {directive.Name} in {path}");
            }
            var rewritten = doc;
            foreach (var directive in doc.Directives)
                rewritten = rewritten.Replace(directive, new DirectiveEdit(directive.Name));
            Check.Require(bytes.SequenceEqual(rewritten.Text.Encode()), $"byte-identical rewrite of {path}");
            directives += doc.Directives.Count;
        }
        Console.WriteLine($"NOTE document.shipped: {files.Count} files, {directives} directives");
    }
}
