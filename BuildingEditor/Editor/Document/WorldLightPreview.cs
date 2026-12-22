using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Document;

internal static class WorldLightPreview
{
    internal const int FarLightSlots = 16;

    private static readonly JsonSerializerOptions WireOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FixtureId(int number) => "lamp_" + number.ToString(CultureInfo.InvariantCulture);

    internal static string Serialize(WorldLightCatalogue catalogue, IEnumerable<WorldLightLamp> lamps, WorldLightEra era,
        WorldLightEra? placed = null, BuildingSite? siteWithoutModel = null)
    {
        var fixtures = new List<object>();
        foreach (var lamp in lamps)
        {
            var fixture = catalogue.Find(lamp.Fixture);
            var variant = fixture?.GetVariant(era);
            // WorldLight's MakeLamps creates only the first emitter on a building.
            // All heads are drawn, but extra emitters currently light loose fixtures only.
            if (fixture == null || variant?.Emitter is not { } emitter) continue;

            var parts = variant.Parts.Select(part => new
            {
                id = part.Node,
                node = part.Node,
                parent = part.Parent,
                pivot = part.Motion is { } motion ? Coordinates(motion.Pivot) : null,
                axisVector = part.Motion is { } axis ? Coordinates(axis.AxisVector) : null,
                turn = part.Motion is { } moving ? Turn(moving, fixture.Mount, lamp.Turn) : null,
                shadow = false,
            }).ToArray();

            fixtures.Add(new
            {
                id = FixtureId(fixtures.Count + 1),
                // A new site can have a lamp before its first building mesh is imported.
                buildingId = siteWithoutModel == null ? "building" : null,
                model = lamp.IsBulb ? null : variant.ModelPath,
                material = lamp.IsBulb ? null : variant.MaterialPath,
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
        bool far = lamp.FarLight && !lamp.IsBulb;
        var angle = WorldLightBeam.Opening(fixture.Shape, variant, lamp.Angle, emitter);
        // WorldLight's OnPart and PhaseOf convert seconds to Core's fractions.
        // A positive start delays the first flash, so the phase advances by its complement.
        float? on = null, phase = null;
        if (lamp.Blink is { } blink)
        {
            on = Math.Clamp((float)((double)blink.LitFor / blink.Every), 1e-6f, 1f);
            phase = blink.Start == 0 ? 0f : Math.Clamp((float)(1.0 - (double)blink.Start / blink.Every), 0f, .9999f);
        }
        return new
        {
            shape = spot ? "spot" : flood ? "rect" : "point",
            part = lamp.IsBulb ? null : emitter.Part,
            bulb = lamp.IsBulb,
            glowRadius = lamp.IsBulb ? (float?)0f : null,
            position = Coordinates(emitter.Offset),
            direction = emitter.Direction is { } direction ? Coordinates(direction) : null,
            up = emitter.Up is { } up ? Coordinates(up) : null,
            coneAngle = spot ? angle?.Horizontal : null,
            horizontalAngle = flood ? angle?.Horizontal : null,
            verticalAngle = flood ? angle?.Vertical : null,
            apertureRadius = spot ? (float?)(Math.Min(emitter.ApertureWidth, emitter.ApertureHeight) / 2f) : null,
            apertureWidth = flood ? (float?)emitter.ApertureWidth : null,
            apertureHeight = flood ? (float?)emitter.ApertureHeight : null,
            colorSrgb = new { r = lamp.Color.R, g = lamp.Color.G, b = lamp.Color.B },
            strength = settings.EffectiveStrength(lamp.Strength, fixture.Size, era, placed, far),
            farLamp = far,
            blinkPeriod = lamp.Blink?.Every,
            blinkOn = on,
            blinkPhase = phase,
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

    private static object Coordinates(Vector3 vector) => new { x = vector.X, y = vector.Y, z = vector.Z };
}
