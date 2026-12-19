using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Session-only placement. All document geometry stays relative to the centre of the site.</summary>
internal readonly record struct BuildingSite(Vector3 Origin, float Size)
{
    public Bounds3 Bounds => new(new(-Size / 2, 0, -Size / 2), new(Size / 2, 0, Size / 2));

    // The full sea is 4 km wide. Only the inner 2 km has a native heightfield.
    public const float MapWidth = 4000, TerrainWidth = 2000, CameraHeight = 1600;
    public static float MapFov => 360 / MathF.PI * MathF.Atan(MapWidth / (2 * CameraHeight));
    public float MapScale => CameraHeight / (CameraHeight - Origin.Y);
    public Vector2 MapPoint => new Vector2(Origin.X, Origin.Z) * MapScale;
}
