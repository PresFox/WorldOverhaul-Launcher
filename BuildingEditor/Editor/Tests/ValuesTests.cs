using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ValuesTests
{
    static FieldSpec Field(string type, int? fixedDecimals = null, string? name = null, IReadOnlyList<string>? options = null) =>
        new(name ?? "value", type, null, fixedDecimals, false, null, null, null, null, options);

    public static void Values()
    {
        var schema = BuildingSchema.Load();

        var intField = Field("int");
        Check.Require(DirectiveValues.ParseValue(intField, "3") is { Valid: true, Value: 3.0 }, "int 3 parses to 3");
        Check.Require(!DirectiveValues.ParseValue(intField, "3.7").Valid, "int 3.7 is invalid");
        Check.Equal("3", DirectiveValues.FormatValue(intField, 3.0), "int 3 formats");
        Check.Equal("4", DirectiveValues.FormatValue(intField, 3.7), "int 3.7 rounds to 4");

        var floatField = Field("float", 4);
        Check.Equal("1.0000", DirectiveValues.FormatValue(floatField, 1.0), "float 1 -> 1.0000");
        Check.Equal("0.0000", DirectiveValues.FormatValue(floatField, -0.00001), "float -0.00001 -> 0.0000");
        Check.Equal("-2.5000", DirectiveValues.FormatValue(floatField, -2.5), "float -2.5 -> -2.5000");

        Check.Equal("1.5", DirectiveValues.FormatNumber(1.5), "FormatNumber 1.5");
        Check.Equal("2", DirectiveValues.FormatNumber(2.0), "FormatNumber 2");
        Check.Equal("1.2346", DirectiveValues.FormatNumber(1.23456), "FormatNumber 1.23456");
        Check.Equal("100000000000000000000", DirectiveValues.FormatNumber(1e20), "FormatNumber 1e20");
        Check.Equal("0", DirectiveValues.FormatNumber(-0.00001), "FormatNumber -0.00001 -> 0, never -0");
        Check.Equal("-0.0001", DirectiveValues.FormatNumber(-0.0001), "FormatNumber -0.0001 keeps its sign");

        var stringField = Field("string");
        Check.Equal("\"a'b\"", DirectiveValues.FormatValue(stringField, "a\"b"), "a string quotes and escapes");

        var boolField = Field("bool01");
        Check.Equal("1", DirectiveValues.FormatValue(boolField, true), "bool01 true");
        Check.Equal("0", DirectiveValues.FormatValue(boolField, false), "bool01 false");
        Check.Require(DirectiveValues.ParseValue(boolField, "1") is { Valid: true, Value: true }, "bool01 1 parses true");
        Check.Require(!DirectiveValues.ParseValue(boolField, "2").Valid, "bool01 2 is invalid");

        var enumField = Field("enum", name: "kind", options: new[] { "A", "B" });
        Check.Require(DirectiveValues.ParseValue(enumField, "A").Valid, "an enum accepts an option");
        Check.Require(!DirectiveValues.ParseValue(enumField, "Z").Valid, "an enum rejects a non-option");

        var transportField = Field("transport", name: "transport");
        Check.Require(schema.Enums.TryGetValue("transport", out var transportOptions) && transportOptions.Count > 0, "Enums has transport");
        var options = transportOptions!;
        Check.Require(schema.FieldOptions(transportField) is { } resolved && resolved.SequenceEqual(options), "a transport field resolves its options from Enums");
        Check.Require(DirectiveValues.ParseValue(transportField, options[0]).Valid, "a transport field accepts an Enums value");

        var caption = schema.Token("$TEXT_CAPTION")!;
        var block = DirectiveValues.SerializeBlock(caption, new IReadOnlyList<object?>[] { new object?[] { 0.0, 0.0, 0.0 } });
        Check.Equal(2, block.Count, "SerializeBlock emits the row and the terminator");
        Check.Equal("end", block[1], "SerializeBlock appends the terminator");

        var road = schema.Token("$CONNECTION_ROAD")!;
        var doc = BuildingDocument.Parse(BuildingText.FromString("$CONNECTION_ROAD\n1.00 2.00 3.00\nend"), schema);
        var issues = DirectiveValues.Validate(road, doc.Find("$CONNECTION_ROAD")[0]);
        Check.Equal(1, issues.Count, "a one-row road has one issue");
        Check.Equal("expects 2 value lines below it", issues[0], "the short-road message");
    }
}
