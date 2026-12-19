using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Editor placement. All document geometry stays relative to the centre of the site.</summary>
internal readonly record struct BuildingSite(Vector3 Origin, float Size, float Yaw = 0, float HeightOffset = 0)
{
    // Rotation is an editor-only pose around the authored origin. Never bake
    // it into mesh vertices, connection coordinates or the building INI.
    public float Radians => Yaw * (MathF.PI / 180);
    public Vector3 ToWorld(Vector3 local) => Origin + WorldDirection(local);
    public Vector3 ToLocal(Vector3 world) => LocalDirection(world - Origin);
    public Vector3 WorldDirection(Vector3 local) => Vector3.Transform(local, Matrix4x4.CreateRotationY(Radians));
    public Vector3 LocalDirection(Vector3 world) => Vector3.Transform(world, Matrix4x4.CreateRotationY(-Radians));

    public Bounds3 Bounds => new(new(-Size / 2, 0, -Size / 2), new(Size / 2, 0, Size / 2));

    // The full sea is 4 km wide. Only the inner 2 km has a native heightfield.
    public const float MapWidth = 4000, TerrainWidth = 2000, CameraHeight = 1600;
    public const float MaximumSize = MapWidth;

    public static float MinimumSize(BuildingScene? scene)
    {
        if (scene == null || scene.Bounds.IsEmpty) return 20;
        // The grid rotates with the building. In local space its half-width must
        // cover both the longest footprint dimension and any off-centre origin.
        var bounds = scene.Bounds;
        float span = Math.Max(bounds.Extent.X, bounds.Extent.Z);
        float reach = Math.Max(Math.Max(-bounds.Min.X, bounds.Max.X), Math.Max(-bounds.Min.Z, bounds.Max.Z));
        float half = Math.Max(span, reach);
        return float.IsNaN(half) ? 20 : Math.Clamp(MathF.Ceiling(half / 10) * 20, 20, MaximumSize);
    }
}

/// <summary>Square overhead view. Width is the visible span in metres at sea level.</summary>
internal readonly record struct BuildingMapCamera(Vector2 Center, float Width, float Height)
{
    public static BuildingMapCamera Full => new(Vector2.Zero, BuildingSite.MapWidth, BuildingSite.CameraHeight);
    public float Fov => 360 / MathF.PI * MathF.Atan(Width / (2 * Height));
    public float WidthAt(float y) => Width * (1 - y / Height);
    public Vector2 At(Vector2 offset, float y = 0) => Center + offset * WidthAt(y);

    public BuildingMapCamera ZoomAt(Vector2 offset, float width, float ground, float roof)
    {
        // Descend for closer terrain detail and narrow the lens to maintain the requested span.
        // Leave room for the highest land, the full height offset and the preview model.
        float minimum = Math.Clamp(356 + roof + 10, 512, BuildingSite.CameraHeight);
        float height = Math.Max(minimum, BuildingSite.CameraHeight * MathF.Sqrt(width / BuildingSite.MapWidth));
        var next = new BuildingMapCamera(default, width, height);
        var center = At(offset, ground) - next.At(offset, ground);
        var limit = new Vector2((BuildingSite.MapWidth - width) / 2);
        return next with { Center = Vector2.Clamp(center, -limit, limit) };
    }
}
