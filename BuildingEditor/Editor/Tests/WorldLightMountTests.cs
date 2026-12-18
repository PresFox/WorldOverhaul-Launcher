using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class WorldLightMountTests
{
    static readonly Vector3[] WallMount = [new(-.25f, -.1f, 0), new(.25f, -.1f, 0), new(.25f, .1f, 0), new(-.25f, .1f, 0)];
    static readonly Vector3[] RoofMount = [new(-.25f, 0, -.1f), new(-.25f, 0, .1f), new(.25f, 0, .1f), new(.25f, 0, -.1f)];

    public static void Placement()
    {
        var wall = Panel(-1, 1);
        var forward = new Ray(new(0, .025f, 3), -Vector3.UnitZ);
        var twist = new Vector3(0, 0, 25);
        var slide = Fit([Panel(-1, .05f), Panel(.05f, 1)], forward, twist);
        Check.Require(slide.Fits, "the entire mounting plate may span adjacent triangles and meshes");
        Check.Equal(twist, slide.Rotation, "sliding preserves the authored twist exactly");
        Check.Near(new Vector3(0, .025f, 0), slide.Position, .00001f, "a wall mount sits flush at the picked face");
        var behind = Fit([wall], new Ray(new(0, .025f, -3), Vector3.UnitZ), twist);
        Check.Require(behind.Fits, "both visible sides can support a light");
        Check.Near(-Vector3.UnitZ, Turned(Vector3.UnitZ, behind.Rotation), .00001f, "the visible side determines the mount normal");
        var slope = Matrix4x4.CreateFromYawPitchRoll(.7f, -.3f, .1f);
        var sloped = Mesh(wall.Positions.Select(p => Vector3.Transform(p, slope)).ToArray());
        var outward = Vector3.TransformNormal(Vector3.UnitZ, slope);
        var slopedRay = new Ray(Vector3.Transform(forward.Origin, slope), -outward);
        foreach (bool roof in new[] { false, true })
        {
            var placed = Fit([sloped], slopedRay, new(13, 19, -20), roof);
            Check.Require(placed.Fits, "an oblique panel supports either fixture type");
            Check.Near(outward, Turned(roof ? Vector3.UnitY : Vector3.UnitZ, placed.Rotation), .00001f,
                "surface normal determines the fixture orientation even on a slope");
            Check.Require(WorldLightMountPlacement.Fits(Scene([sloped]), roof ? RoofMount : WallMount,
                roof ? Vector3.UnitY : Vector3.UnitZ, placed.Position, placed.Rotation),
                "the placed pose still fits when applying its saved angles");
        }
        var ceiling = Mesh([new(-1, 4, -1), new(1, 4, -1), new(1, 4, 1), new(-1, 4, 1)]);
        var facingDown = Fit([ceiling], new Ray(new(.1f, 0, 0), Vector3.UnitY), twist);
        Check.Require(facingDown.Fits, "a vertical wall-mount normal is representable");
        Check.Near(-Vector3.UnitY, Turned(Vector3.UnitZ, facingDown.Rotation), .00001f, "vertical normal at the pitch singularity");
        var thin = Panel(-.15f, .15f);
        var narrowWall = Scene([thin]);
        var rolled = new Vector3(0, 0, 90);
        Check.Require(WorldLightMountPlacement.Fits(narrowWall, WallMount, Vector3.UnitZ, new(0, 0, .001f), rolled) &&
            !WorldLightMountPlacement.Fits(narrowWall, WallMount, Vector3.UnitZ, new(0, 0, .0011f), rolled),
            "typed positions allow one millimetre of rounding, without accepting a floating mount");
        Check.Require(!WorldLightMountPlacement.Fits(narrowWall, WallMount, Vector3.UnitZ, default, default) &&
            !WorldLightMountPlacement.Fits(narrowWall, RoofMount, Vector3.UnitY, default, rolled) &&
            !WorldLightMountPlacement.Fits(narrowWall, [], Vector3.UnitZ, default, rolled),
            "Apply rechecks the orientation, fixture contact plane and footprint without snapping");
        Check.Require(!Fit([thin], forward).Fits && Fit([thin], forward, new(0, 0, 90)).Fits,
            "an overhang fails until the real plate fits in the available orientation");
        Check.Require(!Fit([wall, Panel(-.08f, .08f, depth: 1)], forward).Fits,
            "a narrow nearest face must not fall through to a larger wall behind it");
        Check.Require(!Fit([wall], forward, cut: .09f).Fits, "the footprint cannot extend into cut-away geometry");
        Check.Require(!Fit([Panel(-1, .1f), Panel(.11f, 1), Panel(-1, .1f)], forward).Fits,
            "duplicated triangles do not hide a gap between the centre and the outer edge");
        Check.Require(!Fit([Panel(-1, .1f), Panel(.11f, 1), Panel(.1f, .11f, -.03f, -1),
            Panel(.1f, .11f, 1, .01f)], forward).Fits, "a hole inside the contact plate fails even when every edge is supported");
        Check.Require(!Fit([wall, Mesh([new(.15f, -1, 0), new(.15f, 1, 0), new(.15f, 1, 1), new(.15f, -1, 1)])],
            forward).Fits, "a wall crossing an otherwise supported footprint blocks the mount");
    }

    static Vector3 Turned(Vector3 axis, Vector3 rotation)
    {
        var angle = rotation * (MathF.PI / 180f);
        return Vector3.Transform(axis, Matrix4x4.CreateFromYawPitchRoll(angle.X, angle.Y, angle.Z));
    }

    static BuildingScene Scene(SceneMesh[] meshes)
    {
        var bounds = meshes.Aggregate(Bounds3.Empty, (box, mesh) => box.Union(mesh.Bounds));
        return BuildingScene.LoadModel(new("mount-test", [], meshes, bounds), bounds);
    }

    static (bool Fits, Vector3 Position, Vector3 Rotation) Fit(SceneMesh[] meshes, Ray ray, Vector3 start = default,
        bool roof = false, float cut = float.PositiveInfinity)
    {
        var scene = Scene(meshes);
        Check.Require(scene.Pick(ray, cut, out var mesh, out int index, out float distance), "mount test ray hits a face");
        bool fits = WorldLightMountPlacement.TryFit(scene, new(mesh, index, ray.At(distance), distance), ray.Direction, cut,
            roof ? RoofMount : WallMount, roof ? Vector3.UnitY : Vector3.UnitZ, start,
            out var position, out var rotation, out var error);
        Check.Equal(!fits, error.Length > 0, "an unsupported mount explains the refusal");
        return (fits, position, rotation);
    }

    static SceneMesh Panel(float left, float right, float top = 1, float bottom = -1, float depth = 0) =>
        Mesh([new(left, bottom, depth), new(right, bottom, depth), new(right, top, depth), new(left, top, depth)]);

    static SceneMesh Mesh(Vector3[] points) => new("face", points, new Vector3[points.Length], null, null, null,
        [0, 1, 2, 0, 2, 3], [], Bounds3.FromPoints(points));
}
