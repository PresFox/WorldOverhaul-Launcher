using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class StoreTests
{
    public static void Load()
    {
        string gameRoot = Fixtures.GameRoot;
        var building = BuildingStore.Load(Fixtures.Building, gameRoot);
        Check.Equal(Path.Combine(Fixtures.Building, "building.ini"), building.IniPath, "the ini path");
        Check.Require(building.IniBytes.Length > 0 && building.IniText.Contains("$COST_WORK_BUILDING_NODE ground_slab", StringComparison.Ordinal), "the ini text is read");
        Check.Require(!building.IniText.StartsWith('﻿'), "a byte order mark is not part of the ini text");
        Check.Equal("two_floor_test.nmf", building.RenderConfig.Model, "the render config model");
        Check.Equal(4, building.Model.Meshes.Count, "mesh count");
        Check.Equal(1, building.Materials.Count, "material count");
        Check.Equal("two_floor_test", building.Materials[0].Name, "material name");
        Check.Equal(1, building.Textures.Count, "texture count");
        var texture = building.Textures[0];
        Check.Equal("two_floor_test", texture.MaterialName, "texture material");
        Check.Require(texture.ResolvedPath != null && File.Exists(texture.ResolvedPath), $"the diffuse texture must resolve and exist: {texture.DeclaredPath} -> {texture.ResolvedPath ?? texture.Problem}");
        Check.Require(texture.ResolvedPath!.EndsWith(@"media_soviet\workshop_wip\9000000042\two_floor_test\two_floor_test_asphalt.dds", StringComparison.OrdinalIgnoreCase),
            "the texture resolves under the media root: " + texture.ResolvedPath);

        // What the placeholder window lists: one line per mesh, then one per texture.
        var lines = BuildingStore.Summaries(building);
        Check.Equal(5, lines.Count, "summary line count");
        Check.Equal("ground_slab: 24 vertices, 12 triangles, material two_floor_test", lines[0], "first mesh line");
        Check.Equal("structure: 576 vertices, 288 triangles, material two_floor_test", lines[3], "last mesh line");
        Check.Require(lines[4].Contains("two_floor_test_asphalt.dds", StringComparison.Ordinal), "the texture line names the resolved file: " + lines[4]);

        string temp = Path.Combine(Path.GetTempPath(), "building-editor-store", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllText(Path.Combine(temp, "building.ini"), "$NAME_STR \"fallback\"\nend\n");
            File.Copy(Path.Combine(Fixtures.Building, "two_floor_test.nmf"), Path.Combine(temp, "single.nmf"));
            var fallback = BuildingStore.Load(temp, gameRoot);
            Check.Equal(Path.Combine(temp, "single.nmf"), fallback.ModelPath, "the single NMF is the fallback model");
            Check.Equal(4, fallback.Model.Meshes.Count, "fallback mesh count");
            Check.Equal(0, fallback.Materials.Count, "fallback material count");
            Check.Equal(0, fallback.Textures.Count, "fallback texture count");
            Check.Require(!fallback.RenderConfig.Lines.Any(), "a missing renderconfig.ini is an empty config");

            // A renderconfig that names a material which is not there must be visible in the log,
            // not fatal: the model still loads, without materials.
            File.WriteAllText(Path.Combine(temp, "renderconfig.ini"), "MODEL single.nmf\nMATERIAL missing.mtl\n");
            var logged = new List<string>();
            var previousSink = EditorLog.Sink;
            EditorLog.Sink = logged.Add;
            try
            {
                var declared = BuildingStore.Load(temp, gameRoot);
                Check.Equal(0, declared.Materials.Count, "a missing MTL loads with no materials");
                Check.Equal(0, declared.Textures.Count, "a missing MTL loads with no textures");
                Check.Equal(4, declared.Model.Meshes.Count, "a missing MTL does not stop the model");
            }
            finally
            {
                EditorLog.Sink = previousSink;
            }
            Check.Require(logged.Any(line => line.Contains("missing.mtl", StringComparison.Ordinal)),
                "the missing MATERIAL must be logged: " + string.Join(" | ", logged));
            File.Delete(Path.Combine(temp, "renderconfig.ini"));

            File.WriteAllText(Path.Combine(temp, "second.nmf"), "not a model");
            Check.Reject(() => BuildingStore.Load(temp, gameRoot), "two NMF files and no renderconfig.ini", "*.nmf");
            File.Delete(Path.Combine(temp, "second.nmf"));

            string empty = Path.Combine(Path.GetTempPath(), "building-editor-store", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(empty);
            try
            {
                Check.Reject(() => BuildingStore.Load(empty, gameRoot), "a folder without building.ini", "building.ini");
            }
            finally
            {
                Directory.Delete(empty, true);
            }
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }
}
