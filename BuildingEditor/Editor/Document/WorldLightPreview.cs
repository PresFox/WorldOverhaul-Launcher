using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Document;

internal static class WorldLightPreview
{
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string Serialize(WorldLightCatalogue catalogue, IEnumerable<WorldLightLamp> lamps, WorldLightEra era,
        WorldLightEra? placed = null, BuildingSite? siteWithoutModel = null)
    {
        var fixtures = new List<object>();
        foreach (var lamp in lamps)
        {
            var fixture = catalogue.Find(lamp.Fixture);
            var variant = fixture?.GetVariant(era);
            if (fixture == null || variant?.Emitter is not { } emitter) continue;

            var parts = variant.Parts.Select(part => new
            {
                id = part.Node,
                node = part.Node,
                parent = part.Parent,
                pivot = part.Motion is { } motion ? Coordinates(motion.Pivot) : null,
                turn = part.Motion is { } moving ? Turn(moving, fixture.Mount, lamp.Turn) : null,
                shadow = false,
            }).ToArray();

            fixtures.Add(new
            {
                id = "lamp_" + (fixtures.Count + 1).ToString(CultureInfo.InvariantCulture),
                // A new site can have a lamp before its first building mesh is imported.
                buildingId = siteWithoutModel == null ? "building" : null,
                model = variant.ModelPath,
                material = variant.MaterialPath,
                position = Coordinates(siteWithoutModel?.ToWorld(lamp.Position) ?? lamp.Position),
                rotation = new { yaw = lamp.Rotation.X + (siteWithoutModel?.Yaw ?? 0), pitch = lamp.Rotation.Y, roll = lamp.Rotation.Z },
                parts,
                lights = new[] { Light(fixture, variant, emitter, lamp, catalogue.Settings, era, placed ?? era) },
            });
        }

        return JsonSerializer.Serialize(new { lights = Array.Empty<object>(), fixtures }, WireOptions);
    }

    private static object Light(WorldLightFixture fixture, WorldLightVariant variant, WorldLightEmitter emitter,
        WorldLightLamp lamp, WorldLightSettings settings, WorldLightEra era, WorldLightEra placed)
    {
        bool spot = fixture.Shape == WorldLightShape.Spot;
        bool flood = fixture.Shape == WorldLightShape.Flood;
        var angle = lamp.Angle;
        // The component ignores the entire angle when its operand count does not match the shape.
        if (spot && angle?.Vertical != null || flood && angle?.Vertical == null) angle = null;
        return new
        {
            shape = spot ? "spot" : flood ? "rect" : "point",
            part = emitter.Part,
            position = Coordinates(emitter.Offset),
            direction = emitter.Direction is { } direction ? Coordinates(direction) : null,
            up = emitter.Up is { } up ? Coordinates(up) : null,
            coneAngle = spot ? Beam(angle?.Horizontal, variant.HorizontalAngle) : null,
            horizontalAngle = flood ? Beam(angle?.Horizontal, variant.HorizontalAngle) : null,
            verticalAngle = flood ? Beam(angle?.Vertical, variant.VerticalAngle) : null,
            apertureRadius = spot ? (float?)(Math.Min(emitter.ApertureWidth, emitter.ApertureHeight) / 2f) : null,
            apertureWidth = flood ? (float?)emitter.ApertureWidth : null,
            apertureHeight = flood ? (float?)emitter.ApertureHeight : null,
            colorSrgb = new { r = lamp.Color.R, g = lamp.Color.G, b = lamp.Color.B },
            strength = settings.EffectiveStrength(lamp.Strength, fixture.Size, era, placed),
            mode = lamp.Mode switch { WorldLightMode.Always => "always", WorldLightMode.Off => "off", _ => "night" },
            group = lamp.Group,
            noShadows = lamp.NoShadows,
            needsPower = true,
        };
    }

    private static object Turn(WorldLightMotion motion, WorldLightMount mount, Vector2 turn)
    {
        if (motion.Axis == WorldLightTurnAxis.Yaw) return new { yaw = motion.Limit.Hold(turn.X) };
        // The component ignores a pan-only $TURN when its swivel operand is nonzero.
        float pitch = mount == WorldLightMount.Pan && turn.X != 0f ? 0f : turn.Y;
        return new { pitch = motion.Limit.Hold(pitch) };
    }

    private static float? Beam(float? authored, float? maximum) =>
        authored is > 0f && maximum is { } widest ? Math.Min(authored.Value, widest) : maximum;

    private static object Coordinates(Vector3 vector) => new { x = vector.X, y = vector.Y, z = vector.Z };
}
