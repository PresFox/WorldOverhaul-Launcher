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
    public static float MapFov => 360 / MathF.PI * MathF.Atan(MapWidth / (2 * CameraHeight));
    public float MapScale => CameraHeight / (CameraHeight - Origin.Y);
    public Vector2 MapPoint => new Vector2(Origin.X, Origin.Z) * MapScale;
}
