using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class SchemaTests
{
    public static void Load()
    {
        var schema = BuildingSchema.Load();
        Check.Equal(426, schema.Tokens.Count, "token count");
        Check.Equal(403, schema.Tokens.Values.Count(t => t.Recognized), "recognized token count");
        Check.Equal(13, schema.Categories.Count, "category count");
        string[] order =
        {
            "identity", "type", "workforce", "production", "storage", "utilities", "attraction",
            "footprint", "connections", "stations", "visualization", "construction", "other",
        };
        Check.Equal(order.Length, schema.CategoryOrder.Count, "category order count");
        for (int i = 0; i < order.Length; i++)
            Check.Equal(order[i], schema.CategoryOrder[i], $"category order {i}");
        Check.Equal(82, schema.Types.Count, "type count");
        Check.Equal(24, schema.Subtypes.Count, "subtype count");
        Check.Equal(7, schema.Enums.Count, "enum count");

        var caption = schema.Token("$TEXT_CAPTION")!;
        Check.Require(caption.Block != null, "$TEXT_CAPTION exists with a block");
        var captionBlock = caption.Block!;
        Check.Equal("end", captionBlock.Terminator, "$TEXT_CAPTION terminator");
        Check.Require(captionBlock.Repeat, "$TEXT_CAPTION block repeats");
        Check.Equal(2, captionBlock.Min!.Value, "$TEXT_CAPTION min rows");
        Check.Require(caption.Spatial is { } spatial && spatial.TryGetProperty("kind", out var kind) && kind.GetString() == "polyline",
            "$TEXT_CAPTION spatial kind is polyline");

        var road = schema.Token("$CONNECTION_ROAD")!;
        Check.Require(road.Block != null, "$CONNECTION_ROAD exists with a block");
        var roadBlock = road.Block!;
        Check.Equal(2, roadBlock.Lines.Count, "$CONNECTION_ROAD block has two line specs");
        Check.Equal(null, roadBlock.Terminator, "$CONNECTION_ROAD has no terminator");
        Check.Require(road.Repeatable, "$CONNECTION_ROAD is repeatable");

        var name = schema.Token("$NAME_STR")!;
        Check.Require(name.Args.Count == 1 && name.Args[0].Type == "string", "$NAME_STR has one string arg");

        Check.Require(schema.Requirements.TryGetValue("$TYPE_DISTRIBUTION_OFFICE", out var req), "distribution office requirements exist");
        Check.Require(req!.Required.Count > 0, "distribution office has required tokens");
        Check.Equal("$CONNECTION_ROAD", req!.Required[0], "first required token of a distribution office");
    }

    public static void Defaults()
    {
        var schema = BuildingSchema.Load();
        string[] nodeNames = { "ground_slab", "upper_slab", "ramp_deck", "structure" };
        int checkedTokens = 0;
        foreach (var (name, spec) in schema.Tokens)
        {
            if (!spec.Recognized) continue;
            var rendered = BuildingDocument.Render(DirectiveValues.Default(spec, schema, nodeNames));
            var doc = BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", rendered)), schema);
            Check.Equal(1, doc.Directives.Count, $"the default of {name} parses to one directive");
            var issues = DirectiveValues.Validate(spec, doc.Directives[0]);
            Check.Require(issues.Count == 0, $"the default of {name} validates cleanly: {string.Join("; ", issues)}");
            checkedTokens++;
        }
        Console.WriteLine($"NOTE schema.defaults: {checkedTokens} tokens checked");
    }
}
