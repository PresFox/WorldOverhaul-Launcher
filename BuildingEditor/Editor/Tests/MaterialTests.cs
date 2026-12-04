using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class MaterialTests
{
    public static void Mtl()
    {
        var path = Fixtures.BuildingFile("two_floor_test.mtl");
        var materials = MtlMaterials.Parse(File.ReadAllText(path));
        Check.Equal(1, materials.Count, "material count");
        var material = materials[0];
        Check.Equal("two_floor_test", material.Name, "material name");
        Check.Equal("workshop_wip/9000000042/two_floor_test/two_floor_test_asphalt.dds", material.DiffuseTexture, "diffuse texture");
        Check.Require(!material.DiffuseRelativeToMtl, "a $TEXTURE path is relative to the media root");
        Check.Require(material.DiffuseColor != null, "the fixture declares $DIFFUSECOLOR");
        Check.Near(new Vector4(0.85f, 0.85f, 0.85f, 1f), material.DiffuseColor!.Value, 0.0001f, "diffuse colour");

        var relative = MtlMaterials.Parse("$SUBMATERIAL wall\n$TEXTURE_MTL 0 textures/wall.dds\n$DIFFUSECOLOR 1 0.5 0.25 0.75\n$END\n");
        Check.Equal(1, relative.Count, "relative material count");
        Check.Equal("textures/wall.dds", relative[0].DiffuseTexture, "relative texture");
        Check.Require(relative[0].DiffuseRelativeToMtl, "$TEXTURE_MTL is relative to the MTL folder");
        Check.Near(new Vector4(1f, 0.5f, 0.25f, 0.75f), relative[0].DiffuseColor!.Value, 0.0001f, "relative diffuse colour");

        var wavefront = MtlMaterials.Parse("# a comment\nnewmtl Plaza\nKd 0.1 0.2 0.3\nmap_Kd plaza.png\n");
        Check.Equal(1, wavefront.Count, "wavefront material count");
        Check.Equal("Plaza", wavefront[0].Name, "wavefront name");
        Check.Equal("plaza.png", wavefront[0].DiffuseTexture, "wavefront texture");
        Check.Require(wavefront[0].DiffuseRelativeToMtl, "a map_Kd path is relative to the MTL folder");
        Check.Near(new Vector4(0.1f, 0.2f, 0.3f, 1f), wavefront[0].DiffuseColor!.Value, 0.0001f, "wavefront colour");

        var ordered = MtlMaterials.Parse("$SUBMATERIAL a\n$END\n$SUBMATERIAL b\n$END\n$SUBMATERIAL c\n$END\n// trailing comment\n");
        Check.Require(ordered.Select(x => x.Name).SequenceEqual(["a", "b", "c"]), "materials keep their file order: " + string.Join(",", ordered.Select(x => x.Name)));
    }

    public static void RenderConfig()
    {
        var path = Fixtures.BuildingFile("renderconfig.ini");
        var config = Formats.RenderConfigParser.Parse(File.ReadAllText(path));
        Check.Equal("two_floor_test.nmf", config.Model, "MODEL");
        Check.Equal("two_floor_test.mtl", config.Material, "MATERIAL");
        Check.Require(config.Lines.Count > 5 && config.Lines[0].Contains("WORKSHOP", StringComparison.Ordinal), "every line is kept verbatim");

        var lower = Formats.RenderConfigParser.Parse("model a.nmf\nmaterial a.mtl\n");
        Check.Equal("a.nmf", lower.Model, "the key is case-insensitive");
        Check.Equal("a.mtl", lower.Material, "the key is case-insensitive");
        Check.Require(Formats.RenderConfigParser.Parse("LIFE 1\n").Model == null, "unrelated keys are ignored");
    }

    public static void PathGuard()
    {
        string root = Path.Combine(Path.GetTempPath(), "building-editor-pathguard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Check.Reject(() => Sources.PathGuard.Within(root, @"..\x"), "parent traversal");
            Check.Reject(() => Sources.PathGuard.Within(root, Path.Combine(root, "absolute.ini")), "a rooted path");
            var accepted = Sources.PathGuard.Within(root, @"a\b");
            Check.Equal(Path.Combine(root, "a", "b"), accepted, "a relative path under the root");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
