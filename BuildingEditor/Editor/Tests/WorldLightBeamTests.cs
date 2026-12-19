using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class WorldLightBeamTests
{
    // Late-era emitter data for the worked examples in worldLight/docs/design/beams_for_the_building_editor.md.
    private static readonly WorldLightTurnLimit Swivel = new(0, 360, 0), Tilt = new(-55, 55, 0);
    private static readonly WorldLightVariant Spot = new(WorldLightEra.Late, "", "", null, [], 39, null, Swivel, Tilt)
    {
        Parts = [
            new("rotate", "mount", new(WorldLightTurnAxis.Yaw, new(0, 0.030450901f, 0), Swivel)),
            new("pan", "rotate", new(WorldLightTurnAxis.Pitch, new(0, 0.24450055f, 0), Tilt)),
        ],
        Emitter = new("light", new(0, 0.24450055f, 0.10926f), Vector3.UnitZ, null, 0.19338f, 0.19338f),
    };
    private static readonly WorldLightVariant Flood = new(WorldLightEra.Late, "", "", null, [], 104, 55, null, Tilt)
    {
        Parts = [new("pan", "mount", new(WorldLightTurnAxis.Pitch, new(0, 0.35024914f, 0), Tilt))],
        Emitter = new("light", new(0, 0.35024914f, 0.15337f), Vector3.UnitZ, Vector3.UnitY, 0.702f, 0.382f),
    };

    private static WorldLightBeam Service(int index, Vector3 position, Vector2 turn, float roll = 0) =>
        new(index, new("spot_service_large", position, 4000) { Turn = turn, Angle = new(20), Rotation = new(0, 0, roll) },
            WorldLightShape.Spot, Spot, 4000);

    private static WorldLightBeam Yard(int index, Vector3 position, float pitch) =>
        new(index, new("flood_yard_large", position, 2500) { Turn = new(0, pitch), Angle = new(95, 55), Rotation = new(90, 0, 0) },
            WorldLightShape.Flood, Flood, 2500);

    public static void PlacementAndAiming(WorldLightCatalogue catalogue)
    {
        var old = WorldLightBeam.Create(5, new("test_spot", Vector3.Zero, 6000) { Turn = new(365, -40), Angle = new(80) },
            catalogue, WorldLightEra.Old) ?? throw new Exception("Missing catalogue beam.");
        Check.Equal(new Vector2(5, -10), old.Turn, "overlay follows the same era limits as the mounted model");
        double concentrated = 1500 / (2 * (1 - Math.Cos(Math.PI / 8)));
        Check.Require(Math.Abs(old.Reach - Math.Sqrt(concentrated / 0.3 - 1)) < 0.001, "overlay concentrates the era-limited strength into the allowed cone");
        Check.Require(MathF.Abs(old.Scale.X / old.Scale.Z - MathF.Tan(MathF.PI / 8)) < 0.001f, "overlay uses era cone limit");
        Check.Require(WorldLightBeam.Create(6, new("missing", Vector3.Zero, 4000), catalogue, WorldLightEra.Old) == null,
            "an unknown fixture cannot place a beam");

        var down = Service(3, new(0, 10, 0), new(30, 40));
        CheckPose(down, new(0.042f, 10.174f, 0.072f), new(0.383f, -0.643f, 0.663f), new(3.533f, 3.533f, 20.039f),
            new(6.104f, 0, 10.573f), new(3.073f, 5.087f, 5.323f));
        var up = Service(4, new(0, 10, 16), new(0, -20));
        CheckPose(up, new(0, 10.282f, 16.103f), new(0, 0.342f, 0.940f), new(35.265f, 35.265f, 199.9975f),
            new(0, 27.383f, 63.087f), new(0, 18.832f, 39.595f));
        var hanging = Service(5, new(0, 10, 8), new(30, -40), 180);
        CheckPose(hanging, new(-0.042f, 9.685f, 8.072f), new(-0.383f, -0.643f, 0.663f), new(3.364f, 3.364f, 19.076f),
            new(-5.813f, 0, 18.069f), new(-2.927f, 4.843f, 13.071f));
        CheckPose(Yard(6, new(5, 8, -2), 25), new(5.139f, 8.285f, -2), new(0.906f, -0.423f, 0),
            new(149.7915f, 71.4523f, 137.2586f), null, new(22.907f, 0, -2));

        var point = new WorldLightBeam(7, new("point", new(0, 3, 0), 7.8f), WorldLightShape.Point,
            new(WorldLightEra.Late, "", "", null, [], null, null, null, null)
            {
                Emitter = new("light", Vector3.Zero, null, null, 1, 1),
            }, 7.8f);
        Check.Require(point.Aim == null && point.Tilt == null && point.Scale == new Vector3(1.2f) &&
            Math.Abs(point.DiscDiameter - 8) < 0.001f, "a point light has a ball and a ground disc without grips");

        var asked = WorldLightBeam.AimAt(down, new(12, 0, 20));
        Check.Equal(new Vector2(31, 23.6f), WorldLightBeam.Turns([down], 3, asked)[3].Turn, "aim at a ground position");
        Check.Require(Vector2.Distance(WorldLightBeam.AimAt(hanging, hanging.Aim!.Value), hanging.Turn) < 0.001f,
            "aim undoes the rotation of a hanging mount");
        var eye = up.Light + new Vector3(30, 0, 25);
        Check.Near(0, WorldLightBeam.FitTilt(up, eye, -Vector3.UnitX, up.Turn.Y), 0.01f,
            "tilt grip follows the pointer ray across level");
        Check.Equal(up.Turn.Y, WorldLightBeam.FitTilt(up, eye, Vector3.Zero, up.Turn.Y),
            "a degenerate ray holds the current tilt");
        Followers(point);
    }

    private static void CheckPose(WorldLightBeam beam, Vector3 light, Vector3 direction, Vector3 scale, Vector3? aim, Vector3 tilt)
    {
        Check.Near(light, beam.Light, 0.001f, $"beam {beam.Index} emitter");
        Check.Near(direction, beam.Direction, 0.001f, $"beam {beam.Index} direction");
        Check.Near(scale, beam.Scale, 0.001f, $"beam {beam.Index} scale");
        Check.Equal(aim.HasValue, beam.Aim.HasValue, $"beam {beam.Index} aim grip availability");
        if (aim.HasValue) Check.Near(aim.Value, beam.Aim!.Value, 0.001f, $"beam {beam.Index} aim grip");
        Check.Near(tilt, beam.Tilt!.Value, 0.001f, $"beam {beam.Index} tilt grip");
    }

    private static void Followers(WorldLightBeam point)
    {
        WorldLightBeam[] selection = [
            Service(2, new(-5, 10, 0), new(0, 0)),
            Service(4, new(5, 10, 0), new(0, 0)),
            Service(6, new(5, 12, 0), new(0, 0), 180),
            point,
            Yard(8, new(0, 10, 0), 0),
            Service(9, new(0.5f, 10, 0), new(30, 0)),
            Service(12, new(-4, 10, 0), new(15, 50)),
        ];
        var moved = WorldLightBeam.Turns(selection, 2, new(10.25f, 15));
        Check.Equal(new Vector2(10.3f, 15), moved[2].Turn, "round to tenths away from zero");
        Check.Equal(new Vector2(349.7f, 15), moved[4].Turn, "mirror the swivel across the group");
        Check.Equal(new Vector2(10.3f, -15), moved[6].Turn, "the upside-down follower reverses both axes");
        Check.Require(!moved.ContainsKey(7), "fixed lights do not gain turns");
        Check.Equal(new Vector2(0, 15), moved[8].Turn, "the flood tilts without a swivel");
        Check.Equal(new Vector2(30, 15), moved[9].Turn, "the middle five percent keep their swivel");
        Check.Require(moved[12].Turn == new Vector2(25.3f, 55) && moved[12].Warning?.Contains("55°") == true,
            "a follower can reach its own limit while the leader moves");
        var restored = WorldLightBeam.Turns(selection, 2, Vector2.Zero);
        Check.Require(selection.Where(b => b.Tilt != null).All(b => restored[b.Index] == (b.Turn, (string?)null)),
            "returning the pointer to the start restores every pose");
        var central = WorldLightBeam.Turns(selection, 9, new(40, 55.5f));
        Check.Require(central[2].Turn == central[4].Turn && central[9].Warning == null, "central leader and half-degree tolerance");
        var limited = WorldLightBeam.Turns(selection, 2, new(-90, -55.6f));
        Check.Require(limited[2].Turn == new Vector2(270, -55) && limited[2].Warning != null,
            "a full swivel wraps and the tilt warns beyond half a degree");
    }
}
