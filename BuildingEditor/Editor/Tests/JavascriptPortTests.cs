using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// The unit cases of the web tool's <c>tests\ini_model.test.js</c>, ported one-for-one so the C#
/// document layer provably matches the oracle. Every <c>check(...)</c> in that file's section 1
/// is one assertion here (34 of them); the shipped-file loop is covered by <c>document.shipped</c>.
/// </summary>
internal static class JavascriptPortTests
{
    static string[] L(IReadOnlyList<LineEdit> edits) => edits.Select(e => e.Text).ToArray();
    static string J(IReadOnlyList<string> lines) => string.Join("|", lines);

    static readonly string[] Order = { "identity", "type", "storage", "connections", "visualization", "construction" };

    static string? CategoryOf(string name) => name switch
    {
        "$NAME_STR" => "identity",
        "$TYPE_FACTORY" => "type",
        "$STORAGE_PACKCONTAINERS_FROM_STORAGE" => "storage",
        "$RESOURCE_VISUALIZATION" => "visualization",
        "$TEXT_CAPTION" => "visualization",
        "$COST_WORK" => "construction",
        _ => null,
    };

    static string? CostCategory(string name) => name.StartsWith("$COST_", StringComparison.Ordinal) ? "construction" : "identity";

    static FieldSpec Word(string name) => new(name, "word", null, null, false, null, null, null, null, null);
    static FieldSpec Float(string name, int? fixedDecimals = null) => new(name, "float", null, fixedDecimals, false, null, null, null, null, null);

    static TokenSpec Spec(string token, IReadOnlyList<FieldSpec>? args = null, BlockSpec? block = null) =>
        new(token, "", "", null, true, true, args ?? Array.Empty<FieldSpec>(), block, null,
            Array.Empty<string>(), null, null, new Dictionary<string, double>(), Array.Empty<string>());

    static TokenSpec CaptionSpec() => Spec("$TEXT_CAPTION", block: new BlockSpec(
        new[] { new BlockLineSpec(new[] { Float("x", 2), Float("y", 2), Float("z", 2) }) }, true, "end", null));

    static TokenSpec StorageSpec() => Spec("$STORAGE", args: new[] { Word("transport"), Float("capacity") });

    public static void Ported()
    {
        var schema = BuildingSchema.Load();

        string[] sample =
        {
            "$NAME_STR \"Test hall\"",
            "$TYPE_FACTORY",
            "",
            "$STORAGE_PACKCONTAINERS_FROM_STORAGE 3  //we need to create containers from storage 1",
            "$RESOURCE_VISUALIZATION 0",
            "positon 48.0319 0.0000 101.1720",
            "rotation 0.0000",
            "scale 0.5826 1.0000 1.2161",
            "numstepx 0.0 1",
            "numstept 0.0 1",
            "",
            "$TEXT_CAPTION",
            "-17.91 13.26 -20.29",
            "-18.45 13.53 10.54",
            "end",
            "-------",
            "$COST_WORK SOVIET_CONSTRUCTION_GROUNDWORKS 1.5",
            "",
        };
        var parsed = IniModel.Parse(sample, null);
        Check.Equal(6, parsed.Count, "parses 6 directives");
        Check.Equal("\"Test hall\"", parsed[0].Args[0], "keeps quoted string as one token");
        Check.Require(parsed[2].Args.Count == 1 && parsed[2].Args[0] == "3", "strips the trailing comment from the arguments");
        Check.Require(parsed[2].Comment.StartsWith("//we need"), "keeps the trailing comment text");
        Check.Require(parsed[3].Block.Count == 5 && parsed[3].EndLine == 9, "RESOURCE_VISUALIZATION owns its five value lines");
        Check.Require(parsed[4].Block.Count == 3 && parsed[4].Block[2].Text == "end", "TEXT_CAPTION keeps its end terminator as a block line");
        Check.Require(parsed[5].Line == 16 && parsed[5].EndLine == 16, "separator lines are not part of a directive");

        var captionSpec = CaptionSpec();
        var (captionRows, captionTerminated) = DirectiveValues.BlockValues(captionSpec, parsed[4].Block);
        Check.Require(captionRows.Count == 2 && captionTerminated, "blockValues separates value rows from the terminator");
        Check.Require(captionRows[1].Values[2].Value is 10.54, "blockValues parses floats");
        Check.Equal(0, DirectiveValues.Validate(captionSpec, parsed[4]).Count, "valid caption has no issues");
        var brokenCaption = parsed[4] with { Block = parsed[4].Block.Take(2).ToArray() };
        Check.Require(DirectiveValues.Validate(captionSpec, brokenCaption).Any(i => i.Contains("end")), "missing terminator is reported");

        var storageSpec = StorageSpec();
        var storageLine = IniModel.Render(new DirectiveEdit("$STORAGE", DirectiveValues.SerializeArgs(storageSpec, new object?[] { "RESOURCE_TRANSPORT_COVERED", 12.5 })));
        Check.Equal("$STORAGE RESOURCE_TRANSPORT_COVERED 12.5", storageLine[0], "render formats arguments");
        Check.Require(DirectiveValues.FormatNumber(2) == "2" && DirectiveValues.FormatNumber(0.09) == "0.09" && DirectiveValues.FormatNumber(1 / 3.0) == "0.3333", "formatNumber trims");

        var removed = L(IniModel.Remove(sample, parsed[3]));
        Check.Equal(5, IniModel.Parse(removed, null).Count, "remove drops exactly one directive");
        Check.Require(!HasDoubleBlank(removed), "remove leaves no double blank line");
        var inserted = L(IniModel.Insert(removed, parsed[3].Line, new DirectiveEdit("$WORKERS_NEEDED", new[] { "12" }), true));
        Check.Require(IniModel.Parse(inserted, null).Any(d => d.Name == "$WORKERS_NEEDED" && d.Args.Count == 1 && d.Args[0] == "12"), "insert adds the directive");
        var replaced = L(IniModel.Replace(sample, parsed[5], new DirectiveEdit(parsed[5].Name, new[] { "SOVIET_CONSTRUCTION_GROUNDWORKS", "2" })));
        Check.Require(replaced[16] == "$COST_WORK SOVIET_CONSTRUCTION_GROUNDWORKS 2" && replaced.Length == sample.Length, "replace rewrites one line in place");

        Check.Equal(2, IniModel.InsertionIndex(sample, parsed, "type", Order, CategoryOf), "insertion after the last directive of the same category");
        Check.Equal(4, IniModel.InsertionIndex(sample, parsed, "connections", Order, CategoryOf), "insertion before the first directive of a later category");
        Check.Equal(17, IniModel.InsertionIndex(sample, parsed, "construction", Order, CategoryOf), "insertion after the last directive when nothing follows");
        string[] trailing = { "$NAME_STR \"x\"", "", "" };
        Check.Equal(1, IniModel.InsertionIndex(trailing, IniModel.Parse(trailing, null), "construction", Order, CategoryOf), "insertion at the end skips trailing blank lines");

        string[] spaced = { "$CONNECTION_AIRROAD", "0.0 0.00 15.5 ", "// second point", "0.0 0.00 14 5 ", "", "" };
        var spacedParsed = IniModel.Parse(spaced, null);
        var spacedReplaced = L(IniModel.Replace(spaced, spacedParsed[0], new DirectiveEdit(spacedParsed[0].Name, Block: new[] { "0.0 0.00 15.5", "1.0 0.00 14.0", "2.0 0.00 13.0" })));
        Check.Equal("$CONNECTION_AIRROAD|0.0 0.00 15.5 |// second point|1.0 0.00 14.0|2.0 0.00 13.0||", J(spacedReplaced), "replace keeps interior lines and unchanged rows");
        string[] headLine = { "$STORAGE   RESOURCE_TRANSPORT_COVERED\t12.5  " };
        var headKept = L(IniModel.Replace(headLine, IniModel.Parse(headLine, null)[0], new DirectiveEdit("$STORAGE", new[] { "RESOURCE_TRANSPORT_COVERED", "12.5" })));
        Check.Equal("$STORAGE   RESOURCE_TRANSPORT_COVERED\t12.5  ", headKept[0], "a head rewritten with the same tokens keeps its spacing");
        var spacedShrunk = L(IniModel.Replace(spaced, spacedParsed[0], new DirectiveEdit(spacedParsed[0].Name, Block: new[] { "0.0 0.00 15.5 " })));
        Check.Equal("$CONNECTION_AIRROAD|0.0 0.00 15.5 |// second point||", J(spacedShrunk), "replace drops surplus rows and keeps unchanged spacing");

        string[] ended = { "$NAME 12", "$TYPE_SHOP", "", "$COST_WORK SOVIET_CONSTRUCTION_GROUNDWORKS 2", "$COST_WORK_BUILDING_ALL", "end", "" };
        Check.Equal(5, IniModel.FileEndLine(ended), "fileEndLine finds the trailing end line");
        var endedParsed = IniModel.Parse(ended, null);
        Check.Equal(5, endedParsed[3].EndLine, "the schema-less parse attaches the trailing end to the last directive");
        var endedRemoved = L(IniModel.Remove(ended, endedParsed[3]));
        Check.Require(endedRemoved.Contains("end") && !endedRemoved.Contains("$COST_WORK_BUILDING_ALL"), "removing the last directive keeps the end line");
        var endedAware = IniModel.Parse(ended, schema);
        Check.Require(endedAware[3].EndLine == 4 && endedAware[3].Block.Count == 0, "with a schema the trailing end belongs to no directive");
        Check.Equal(5, IniModel.InsertionIndex(ended, endedAware, "construction", Order, CostCategory), "insertion stays above the end line");
        var endedInserted = L(IniModel.Insert(ended, 5, new DirectiveEdit("$COST_RESOURCE_AUTO", new[] { "steel", "1.0" }), true));
        Check.Require(Array.IndexOf(endedInserted, "end") == endedInserted.Length - 2 && IniModel.Parse(endedInserted, schema).Count == 5, "insert before end keeps end last");

        string[] captionLast = { "$TYPE_SHOP", "$TEXT_CAPTION", "1 2 3", "4 5 6", "end" };
        var captionParsed = IniModel.Parse(captionLast, schema);
        Check.Require(captionParsed[1].Block.Count == 3 && captionParsed[1].EndLine == 4, "a caption closing the file keeps its end terminator");
        Check.Equal(0, DirectiveValues.Validate(captionSpec, captionParsed[1]).Count, "the closing caption validates");
        Check.Equal(5, IniModel.InsertionIndex(captionLast, captionParsed, "construction", Order, CostCategory), "insertion after a closing caption goes after its end");

        string[] twoEnds = { "$TYPE_SHOP", "$TEXT_CAPTION", "1 2 3", "end", "end" };
        var twoEndsParsed = IniModel.Parse(twoEnds, schema);
        Check.Require(twoEndsParsed[1].Block.Count == 2 && IniModel.InsertionIndex(twoEnds, twoEndsParsed, "construction", Order, CostCategory) == 4, "a second end stays the file end");
    }

    static bool HasDoubleBlank(IReadOnlyList<string> lines)
    {
        for (int i = 1; i < lines.Count; i++)
            if (lines[i].Trim().Length == 0 && lines[i - 1].Trim().Length == 0) return true;
        return false;
    }
}
