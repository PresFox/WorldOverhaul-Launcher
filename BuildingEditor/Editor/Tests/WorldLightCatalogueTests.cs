using System.Numerics;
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
                mountType = "pan_rotate", mountingNode = "mount", asset_directory = "test_spot",
                era = new
                {
                    @default = Variant("default", 70f, -20f), old = Variant("old", 45f, -10f),
                    late = Variant("late", 80f, -20f, "../model.nmf"),
                },
            };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { schemaVersion = 2,
                fixtures = new object[] { entry, entry, TwinFloodlight() } }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Check.Require(!WorldLightCatalogue.Load(game).Installed, "assets alone do not install the component");
            string bin = Directory.CreateDirectory(Path.Combine(install, "bin")).FullName;
            // A placeholder proves that catalogue inspection does not load or inspect the DLL.
            File.WriteAllBytes(Path.Combine(bin, "wo_worldlight.dll"), []);
            var defaults = WorldLightCatalogue.Load(game).Settings;
            Check.Equal(8000f, defaults.MaximumStrength(WorldLightSize.Medium, WorldLightEra.Default), "missing settings use defaults");
            Check.Equal(300f, defaults.MaximumStrength(WorldLightSize.Tiny, WorldLightEra.Old), "tiny lights default to 600 before era reduction");

            string config = Directory.CreateDirectory(Path.Combine(install, "config", "worldlight")).FullName;
            File.WriteAllText(Path.Combine(config, "settings.ini"),
                "  SMALLMAXSTRENGTH = 3e3\r\nsmallMaxStrength=1\r\nmidMaxStrength=0\r\n" +
                "oldEraLimiter=50\r\nlateEraLimiter=101\r\nlateEraLimiter=20\r\ntinyMaxStrength=420\r\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var catalogue = WorldLightCatalogue.Load(game);
            Check.Require(catalogue.Installed, "installed component detected by its DLL");
            Check.Equal<string?>(null, catalogue.Error, "usable fixtures survive invalid rows and variants");
            Check.Equal(3, catalogue.Fixtures.Count, "two distinct modelled fixtures and a bare bulb");
            Check.Equal(210f, catalogue.Settings.MaximumStrength(WorldLightSize.Tiny, WorldLightEra.Old), "tiny strength setting");
            Check.Equal(50f, catalogue.Settings.MaximumStrength(WorldLightSize.Bulb, WorldLightEra.Old, true),
                "bare bulbs keep their own cap across all eras, even with a far-light flag");
            var bulb = catalogue.Find("none")?.GetVariant(WorldLightEra.Late);
            Check.Require(bulb is { Parts.Count: 0, Emitters.Count: 1 } && bulb.Emitter?.Offset == Vector3.Zero,
                "the reserved NONE fixture has one point light and no model");
            var pole = catalogue.Find("twin_flood") ?? throw new Exception("Missing two-head pole.");
            var pair = pole.GetVariant(WorldLightEra.Default)!;
            Check.Require(pole.Surface == WorldLightSurface.Ground && pair.Emitters.Count == 2 &&
                pair.Parts[2].Motion?.AxisVector == -Vector3.UnitX,
                "a free-standing pole carries two independent tilt axes");
            var tilted = new WorldLightLamp(pole.Id, Vector3.Zero, 100) { Turn = new(0, 30) };
            var heads = WorldLightBeam.CreateAll(0, tilted, catalogue, WorldLightEra.Default, loose: true).ToArray();
            Check.Require(heads.Length == 2 && heads.All(head => head.Direction.Y < -.49f) &&
                heads[0].Direction.Z > 0 && heads[1].Direction.Z < 0, "positive tilt points both heads down");
            var spot = catalogue.Find("TEST_SPOT") ?? throw new Exception("Case-insensitive fixture lookup failed.");
            Check.Equal(WorldLightShape.Spot, spot.Shape, "spot shape");
            Check.Equal(WorldLightSurface.Wall, spot.Surface, "a +Z mounting plate identifies a wall fixture");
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
            Check.Equal(1200f, catalogue.Settings.EffectiveStrength(1200f, spot.Size, WorldLightEra.Old), "the authored strength below the era cap is used");
            Check.Equal(1500f, catalogue.Settings.EffectiveStrength(6000f, spot.Size, WorldLightEra.Old), "authored strength is held to the era cap");
            Check.Equal(0f, catalogue.Settings.EffectiveStrength(6000f, WorldLightSize.Medium, WorldLightEra.Old), "a zero size cap produces no light");
            Check.Equal(0f, new WorldLightSettings(OldEraLimiter: 100).EffectiveStrength(6000f, spot.Size, WorldLightEra.Old),
                "a fully limited era produces no light");
            Check.Equal(6, catalogue.Warnings.Count, "three settings warnings, duplicate ID, missing preview and invalid path");
            FixturePreview(catalogue, old);
            WorldLightBeamTests.PlacementAndAiming(catalogue);
            WorldLightMountTests.Placement();
            Check.Near(7500, defaults.EffectiveStrength(5000, WorldLightSize.Large, WorldLightEra.Mid, WorldLightEra.Old),
                .002f, "a lamp placed in the old era keeps its percentage into mid");
            Check.Near(10000, defaults.EffectiveStrength(5000, WorldLightSize.Large, WorldLightEra.Late, WorldLightEra.Old),
                .002f, "the same percentage reaches late");
            File.WriteAllText(Path.Combine(config, "settings.ini"),
                "smallMaxStrength=2500\nmidMaxStrength=3750\nlargeMaxStrength=9000\noldEraLimiter=60\nmidEraLimiter=20\nlateEraLimiter=10\n");
            catalogue.ReloadSettings();
            Check.Equal(new WorldLightSettings(2500, 3750, 9000, 60, 20, 10), catalogue.Settings, "refresh all six settings");
            Check.Equal(3, catalogue.Warnings.Count, "reload replaces only the settings warnings");
            var placed = new WorldLightLamp("test_spot", new(2, 4, 5), 500);
            using var scene = JsonDocument.Parse(WorldLightPreview.Serialize(catalogue, [placed], WorldLightEra.Late, WorldLightEra.Old));
            Check.Equal(1125f, scene.RootElement.GetProperty("fixtures")[0].GetProperty("lights")[0].GetProperty("strength").GetSingle(),
                "custom settings and the original percentage reach the native viewer");
            var guide = WorldLightBeam.Create(0, placed, catalogue, WorldLightEra.Late, WorldLightEra.Old)!;
            Check.Near(MathF.Sqrt(1125 / .3f - 1), guide.Reach, .001f, "the beam follows the same settings");
            Check.Equal(0f, new WorldLightSettings(OldEraLimiter: 100).EffectiveStrength(500, WorldLightSize.Small, WorldLightEra.Old),
                "an unlit placement era gives no output");
            Check.Equal(4000f, new WorldLightSettings(OldEraLimiter: 100).EffectiveStrength(500, WorldLightSize.Small,
                WorldLightEra.Late, WorldLightEra.Old), "worldLight stores a zero placement cap as 100 percent");

            File.WriteAllText(jsonPath, """{"schemaVersion":"2","fixtures":[]}""");
            var invalid = WorldLightCatalogue.Load(game);
            Check.Require(invalid.Installed && invalid.Error != null && invalid.Fixtures.Count == 0,
                "a malformed catalogue reports an error for an installed component");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    private static void FixturePreview(WorldLightCatalogue catalogue, WorldLightVariant old)
    {
        var spot = new WorldLightLamp("TEST_SPOT", new Vector3(1f, 2f, 3f), 5000f)
        {
            Rotation = new(25f, -5f, 3f),
            Turn = new(365f, -40f),
            Color = new(20, 130, 255),
            Angle = new(85f),
            Mode = WorldLightMode.Always,
            Group = "YARD",
            NoShadows = true,
        };
        var second = spot with { Position = Vector3.Zero, Angle = new(28f), Mode = WorldLightMode.Off };
        using var oldScene = JsonDocument.Parse(WorldLightPreview.Serialize(catalogue,
            [spot, new WorldLightLamp("missing", Vector3.Zero, 0), second], WorldLightEra.Old));
        var root = oldScene.RootElement;
        Check.Equal(0, root.GetProperty("lights").GetArrayLength(), "the authored viewer-light list is replaced");
        var fixtures = root.GetProperty("fixtures");
        Check.Equal(2, fixtures.GetArrayLength(), "only available fixtures are included");
        var fixture = fixtures[0];
        Check.Require(fixture.GetProperty("id").GetString() != fixtures[1].GetProperty("id").GetString(),
            "two uses of the same model have distinct scene IDs");
        Check.Equal("building", fixture.GetProperty("buildingId").GetString(), "fixtures follow the building instance");
        Check.Equal(old.ModelPath, fixture.GetProperty("model").GetString(), "old-era model");
        Check.Equal(old.MaterialPath, fixture.GetProperty("material").GetString(), "old-era material");
        Check.Equal(2f, fixture.GetProperty("position").GetProperty("y").GetSingle(), "building-local mount position");
        Check.Equal(-5f, fixture.GetProperty("rotation").GetProperty("pitch").GetSingle(), "authored mount rotation");
        var parts = fixture.GetProperty("parts");
        Check.Require(!parts[0].TryGetProperty("parent", out _), "the root omits its parent");
        Check.Equal("mount", parts[1].GetProperty("parent").GetString(), "the swivel follows the mount");
        Check.Equal("joint", parts[2].GetProperty("parent").GetString(), "the tilt follows the swivel");
        Check.Equal("head", parts[2].GetProperty("node").GetString(), "parts bind to their NMF nodes");
        Check.Require(!parts[2].GetProperty("shadow").GetBoolean(), "fixture parts cast no sun shadow");
        Check.Equal(0.5f, parts[2].GetProperty("pivot").GetProperty("y").GetSingle(), "the tilt uses the authored pivot");
        Check.Equal(5f, parts[1].GetProperty("turn").GetProperty("yaw").GetSingle(), "full-range swivel wraps");
        Check.Equal(-10f, parts[2].GetProperty("turn").GetProperty("pitch").GetSingle(), "old-era tilt is held at its limit");

        var light = fixture.GetProperty("lights")[0];
        Check.Equal("spot", light.GetProperty("shape").GetString(), "spot shape");
        Check.Equal("head", light.GetProperty("part").GetString(), "the lamp follows the lens node");
        Check.Equal(0.25f, light.GetProperty("position").GetProperty("z").GetSingle(), "emitter offset stays in fixture model space");
        Check.Equal(1f, light.GetProperty("direction").GetProperty("z").GetSingle(), "direction stays in fixture model space");
        Check.Equal(45f, light.GetProperty("coneAngle").GetSingle(), "old-era beam is held at its limit");
        Check.Equal(0.125f, light.GetProperty("apertureRadius").GetSingle(), "spot aperture uses half the shorter dimension");
        Check.Equal(130, light.GetProperty("colorSrgb").GetProperty("g").GetInt32(), "colour remains in sRGB bytes");
        Check.Require(!light.TryGetProperty("range", out _) && !light.TryGetProperty("color", out _),
            "light uses the native strength and colour contract");
        Check.Equal(1500f, light.GetProperty("strength").GetSingle(), "strength uses the selected era cap");
        Check.Equal("always", light.GetProperty("mode").GetString(), "always mode");
        Check.Equal("YARD", light.GetProperty("group").GetString(), "group is carried to the viewer");
        Check.Require(light.GetProperty("needsPower").GetBoolean(), "the mounted lamp needs building power");
        Check.Require(light.GetProperty("noShadows").GetBoolean(), "the fixture uses the Core shadow option");
        var off = fixtures[1].GetProperty("lights")[0];
        Check.Equal("off", off.GetProperty("mode").GetString(), "off mode keeps the fixture in the scene");
        Check.Equal(28f, off.GetProperty("coneAngle").GetSingle(), "an authored beam below its limit is used");

        using var fallbackScene = JsonDocument.Parse(WorldLightPreview.Serialize(catalogue, [spot], WorldLightEra.Mid));
        var fallback = fallbackScene.RootElement.GetProperty("fixtures")[0];
        Check.Equal(catalogue.Find("test_spot")!.GetVariant(WorldLightEra.Default)!.ModelPath,
            fallback.GetProperty("model").GetString(), "a missing era uses the default model");
        var fallbackLight = fallback.GetProperty("lights")[0];
        Check.Equal(70f, fallbackLight.GetProperty("coneAngle").GetSingle(), "beam limit comes from the fallback model");
        Check.Equal(2250f, fallbackLight.GetProperty("strength").GetSingle(), "era strength still comes from the requested era");
    }

    private static object Variant(string era, float cone, float pitchMinimum, string? model = null) => new
    {
        model = model ?? $"{era}/model.nmf", material = $"{era}/material.mtl", preview = $"{era}/preview.png",
        clearance = new { attachmentPlanePointM = new[] { 0, 0, 0 }, attachmentPlaneNormal = new[] { 0, 0, 1 },
            minOpticalClearanceM = .1f },
        boundsM = new { min = new[] { -1, -1, 0 }, max = new[] { 1, 1, 1 } },
        construction_phases = Array.Empty<object>(),
        parts = new object[]
        {
            new { node = "mount", parent = (string?)null },
            new { node = "joint", parent = "mount", motion = new
                { axis = "yaw", pivotM = new[] { 0f, 0.125f, 0f }, minAngle = -180f, maxAngle = 180f, defaultAngle = 0f } },
            new { node = "head", parent = "joint", motion = new
                { axis = "pitch", pivotM = new[] { 0f, 0.5f, 0f }, minAngle = pitchMinimum, maxAngle = 40f, defaultAngle = 0f } },
        },
        emitters = new[] { new
        {
            part = "head", offsetM = new[] { 0f, 0.5f, 0.25f }, direction = new[] { 0f, 0f, 1f },
            aperture = new { widthM = 0.25f, heightM = 0.375f }, maxConeAngle = cone,
        } },
    };

    private static object TwinFloodlight()
    {
        static object Pan(string node, int sign) => new
        {
            node, parent = "stand", motion = new { axis = "pitch", axisVector = new[] { sign, 0, 0 },
                pivotM = new[] { 0, 5, 0 }, minAngle = -25, maxAngle = 65, defaultAngle = 0 },
        };
        static object Lens(string part, int sign) => new
        {
            part, offsetM = new[] { 0, 5, sign }, direction = new[] { 0, 0, sign }, up = new[] { 0, 1, 0 },
            aperture = new { widthM = .5f, heightM = .3f }, maxHorizontalAngle = 95, maxVerticalAngle = 55,
        };
        return new
        {
            id = "twin_flood", name = "Twin floodlight", type = "rect", sizeCategory = "tiny",
            mountType = "pan", mountingNode = "none", asset_directory = "test_spot",
            era = new { @default = new
            {
                model = "default/model.nmf", material = "default/material.mtl", preview = "default/preview.png",
                boundsM = new { min = new[] { -1, 0, -2 }, max = new[] { 1, 6, 2 } },
                parts = new object[] { new { node = "stand", parent = (string?)null }, Pan("a", 1), Pan("b", -1) },
                emitters = new[] { Lens("a", 1), Lens("b", -1) },
                clearance = new { attachmentPlanePointM = new[] { 0, 0, 0 }, attachmentPlaneNormal = new[] { 0, 1, 0 },
                    minOpticalClearanceM = 4f },
                construction_phases = Array.Empty<object>(),
            } },
        };
    }
}
