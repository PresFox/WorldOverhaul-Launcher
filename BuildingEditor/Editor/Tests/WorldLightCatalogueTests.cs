using System.Text;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class WorldLightCatalogueTests
{
    public static void InstalledCatalogue()
    {
        string game = Directory.CreateTempSubdirectory("wo-light-catalogue-").FullName;
        try
        {
            string install = Path.Combine(game, "WorldOverhaul");
            string folder = Path.Combine(install, "vfx", "worldlight", "content", "lightfixtures");
            string fixture = Path.Combine(folder, "test_spot");
            foreach (string era in new[] { "default", "old", "late" })
            {
                string assets = Directory.CreateDirectory(Path.Combine(fixture, era)).FullName;
                foreach (string file in new[] { "model.nmf", "material.mtl", "diffuse.dds" })
                    File.WriteAllBytes(Path.Combine(assets, file), []);
                if (era != "old") File.WriteAllBytes(Path.Combine(assets, "preview.png"), []);
            }

            string jsonPath = Path.Combine(folder, "lightfixtures.json");
            var entry = new
            {
                id = "test_spot", name = "Test spotlight", type = "spot", sizeCategory = "small",
                mountType = "pan_rotate", mountingSurface = "wall", asset_directory = "test_spot",
                era = new
                {
                    @default = Variant("default", 70f, -20f), old = Variant("old", 45f, -10f),
                    late = Variant("late", 80f, -20f, "../model.nmf"),
                },
            };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { schemaVersion = 1, fixtures = new[] { entry, entry } }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Check.Require(!WorldLightCatalogue.Load(game).Installed, "assets alone do not install the component");
            string bin = Directory.CreateDirectory(Path.Combine(install, "bin")).FullName;
            // A placeholder proves that catalogue inspection does not load or inspect the DLL.
            File.WriteAllBytes(Path.Combine(bin, "wo_worldlight.dll"), []);
            var defaults = WorldLightCatalogue.Load(game).Settings;
            Check.Equal(8000f, defaults.MaximumStrength(WorldLightSize.Medium, WorldLightEra.Default), "missing settings use defaults");

            string config = Directory.CreateDirectory(Path.Combine(install, "config", "worldlight")).FullName;
            File.WriteAllText(Path.Combine(config, "settings.ini"),
                "  SMALLMAXSTRENGTH = 3e3\r\nsmallMaxStrength=1\r\nmidMaxStrength=0\r\n" +
                "oldEraLimiter=50\r\nlateEraLimiter=101\r\nlateEraLimiter=20\r\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var catalogue = WorldLightCatalogue.Load(game);
            Check.Require(catalogue.Installed, "installed component detected by its DLL");
            Check.Equal<string?>(null, catalogue.Error, "usable fixtures survive invalid rows and variants");
            Check.Equal(1, catalogue.Fixtures.Count, "first fixture ID counts");
            var spot = catalogue.Find("TEST_SPOT") ?? throw new Exception("Case-insensitive fixture lookup failed.");
            Check.Equal(WorldLightShape.Spot, spot.Shape, "spot shape");
            var old = spot.GetVariant(WorldLightEra.Old) ?? throw new Exception("Old variant was missing.");
            Check.Equal<float?>(45f, old.HorizontalAngle, "old-era cone angle");
            Check.Equal<float?>(null, old.VerticalAngle, "spot has one beam angle");
            Check.Equal<float?>(-10f, old.Pitch?.Hold(-40f), "tilt clamps at the old-era limit");
            Check.Equal<float?>(5f, old.Yaw?.Hold(365f), "a full-turn swivel wraps");
            Check.Equal<string?>(null, old.PreviewPath, "missing preview does not suppress the model");
            Check.Equal(Path.Combine(fixture, "old", "material.mtl"), old.MaterialPath, "asset path is resolved from the fixture directory");
            Check.Equal(WorldLightEra.Default, spot.GetVariant(WorldLightEra.Mid)!.Era, "a missing era uses the default model");
            Check.Equal(WorldLightEra.Default, spot.GetVariant(WorldLightEra.Late)!.Era, "an invalid era uses the default model");
            Check.Equal(3000f, catalogue.Settings.MaximumStrength(spot.Size, WorldLightEra.Default), "case-insensitive key and scientific notation");
            Check.Equal(3000f, catalogue.Settings.MaximumStrength(spot.Size, WorldLightEra.Late), "the first invalid setting keeps its default");
            Check.Equal(750f, catalogue.Settings.EffectiveStrength(1500f, spot.Size, WorldLightEra.Old), "era reduces authored strength proportionally");
            Check.Equal(1500f, catalogue.Settings.EffectiveStrength(6000f, spot.Size, WorldLightEra.Old), "authored strength is capped before era reduction");
            Check.Equal(0f, catalogue.Settings.EffectiveStrength(6000f, WorldLightSize.Medium, WorldLightEra.Old), "a zero size cap avoids division");
            Check.Equal(6, catalogue.Warnings.Count, "three settings warnings, duplicate ID, missing preview and invalid path");

            File.WriteAllText(jsonPath, """{"schemaVersion":"1","fixtures":[]}""");
            var invalid = WorldLightCatalogue.Load(game);
            Check.Require(invalid.Installed && invalid.Error != null && invalid.Fixtures.Count == 0,
                "a malformed catalogue reports an error for an installed component");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    private static object Variant(string era, float cone, float pitchMinimum, string? model = null) => new
    {
        model = model ?? $"{era}/model.nmf", material = $"{era}/material.mtl", preview = $"{era}/preview.png",
        textures = new[] { $"{era}/diffuse.dds" },
        parts = new object[]
        {
            new { node = "mount", parent = (string?)null },
            new { node = "joint", parent = "mount", motion = new { axis = "yaw", minAngle = -180f, maxAngle = 180f, defaultAngle = 0f } },
            new { node = "head", parent = "joint", motion = new { axis = "pitch", minAngle = pitchMinimum, maxAngle = 40f, defaultAngle = 0f } },
        },
        emitter = new { part = "head", maxConeAngle = cone },
    };
}
