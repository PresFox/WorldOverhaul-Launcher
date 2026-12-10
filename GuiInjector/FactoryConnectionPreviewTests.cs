using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class FactoryConnectionPreviewTests
{
    const string Family = "factory_connections";

    internal static void Run(string runtime, string fixture)
    {
        var catalogue = new AssemblyCatalogue(runtime, Family);
        var stock = catalogue.Entries.First();
        using var draft = catalogue.Edit(stock);
        using var files = new NativeAssetPreviewFiles(Path.Combine(catalogue.GameRoot, "media_soviet"));
        string[] roles = ["foundation", "gravel", "surface", "edge", "arrows", "arrows_forward", "arrows_reverse",
            "edge_blueprint", "surface_blueprint", "arrows_blueprint"];
        foreach (string era in new[] { "default", "old", "mid", "late" })
        {
            var scene = draft.FactoryConnectionScene(era)!;
            var factory = scene.FactoryConnection!;
            var staged = files.Stage(scene);
            Check(scene.Models.Count == 0 && scene.RoadSurface == null && factory.SelectedRole == null &&
                factory.Materials.Keys.ToHashSet().SetEquals(roles) &&
                staged.FactoryMaterials!.Keys.ToHashSet().SetEquals(roles), era + " lost procedural material roles");
            string expectedEra = era == "default" ? "mid" : era;
            Check(factory.Materials.Values.All(material =>
                Path.GetFileName(Path.GetDirectoryName(material.Path)) == expectedEra), era + " resolved another era's material");
            foreach (string role in roles)
                Check(File.ReadAllBytes(Diffuse(staged.FactoryMaterials![role])).AsSpan()
                    .SequenceEqual(File.ReadAllBytes(Diffuse(factory.Materials[role].Path))),
                    era + " staged a different DDS for " + role);
        }

        var old = draft.Appearance("old");
        var reverse = draft.Parts("old").Single(part => part.Role(old) == "materials.arrows_reverse/material");
        string original = draft.Resolve(reverse.Material);
        string replacement = draft.FactoryConnectionScene("old")!.FactoryConnection!.Materials["surface"].Path;
        var mid = draft.FactoryConnectionScene("mid")!.FactoryConnection!.Materials["arrows_reverse"].Path;
        draft.ImportMaterial("old", reverse, replacement);
        var changed = draft.FactoryConnectionScene("old", reverse)!;
        var packed = files.Stage(changed).FactoryMaterials!;
        Check(changed.FactoryConnection!.SelectedRole == "arrows_reverse" &&
            changed.FactoryConnection.Materials["arrows_reverse"].Path != original &&
            draft.FactoryConnectionScene("mid")!.FactoryConnection!.Materials["arrows_reverse"].Path == mid,
            "unsaved reverse-arrow edit did not stay selected and scoped to Old");
        Check(File.Exists(original) && File.ReadAllBytes(Diffuse(packed["arrows_reverse"])).AsSpan()
            .SequenceEqual(File.ReadAllBytes(Diffuse(replacement))),
            "preview did not use the imported diffuse DDS before Save");

        string privateRuntime = Path.Combine(Path.GetDirectoryName(fixture)!, "factory-width", "WorldOverhaul");
        string directory = Path.Combine(privateRuntime, "vfx", "infrastructure", "content", Family);
        string definitionRoot = Path.Combine(privateRuntime, "config", "infrastructure", Family, "custom", "test");
        string id = catalogue.Id(stock);
        string assets = Path.Combine(directory, id);
        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(definitionRoot);
        var sample = new JsonObject
        {
            ["id"] = stock["id"]!.DeepClone(), ["internal_name"] = stock["internal_name"]!.DeepClone(),
            ["name"] = "Factory width fixture", ["asset_directory"] = id,
            ["materials"] = new JsonObject { ["surface"] = new JsonObject { ["material"] = "surface.mtl" } }
        };
        File.Copy(replacement, Path.Combine(assets, "surface.mtl"));
        File.WriteAllText(Path.Combine(directory, Family + ".json"),
            new JsonObject { [Family] = new JsonArray(sample) }.ToJsonString());
        File.WriteAllText(Path.Combine(definitionRoot, "definition.ini"), $"""
            $INTERNAL_NAME factory_width
            $NAME_STR "Factory width"
            $CATEGORY_FACTORY_CONNECTION
            $FACTORY_CONNECTION_MODEL {id}
            $WIDTH 12.25
            $VERTICAL_OFFSET 0.6
            $SAMPLE_DISTANCE 2.5
            """);
        var privateCatalogue = new AssemblyCatalogue(privateRuntime, Family);
        using var privateDraft = privateCatalogue.Edit(privateCatalogue.Entries.Single());
        var measured = privateDraft.FactoryConnectionScene("mid")!.FactoryConnection!;
        Check(measured is { Width: 12.25f, VerticalOffset: .6f, SampleDistance: 2.5f },
            "preview did not use the referencing definition's width, offset and sampling");
    }

    static string Diffuse(string material)
    {
        Match line = CatalogueMaterialTuning.TextureLine.Matches(File.ReadAllText(material))
            .First(match => match.Groups["slot"].Value == "0");
        return CatalogueMaterialTuning.TexturePath(line, material, "");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("Factory connection preview: " + message);
    }
}
