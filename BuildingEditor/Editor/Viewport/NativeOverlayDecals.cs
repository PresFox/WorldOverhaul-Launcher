using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Each colour and decal variant gets an immutable DDS that can remain resident in C3D
/// while the user drags, recolours or replaces its geometry.</summary>
internal sealed class NativeOverlayDecals : IDisposable
{
    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("wo-guide-");
    readonly Dictionary<(OverlayTexture? Texture, Vector4 Tint, Vector3 MixColor, float Mix), string> paths = [];
    static readonly RgbaImage White = new(1, 1, [255, 255, 255, 255]);

    internal string Get(OverlayTexture? texture, Vector4 color, Vector4? textureTint)
    {
        var tint = textureTint ?? color;
        var rgb = new Vector3(color.X, color.Y, color.Z);
        var mixColor = Vector3.Zero;
        float mix = 0;
        if (texture != null && Vector3.DistanceSquared(rgb, new(1, .16f, .10f)) < .0001f)
            (mixColor, mix) = (new(1, .05f, .025f), .72f);
        else if (texture != null && Vector3.DistanceSquared(rgb, new(.86f, .94f, .28f)) < .0001f)
            (mixColor, mix) = (new(.86f, .94f, .28f), .42f);
        var key = (texture, tint, mixColor, mix);
        if (paths.TryGetValue(key, out var existing)) return existing;

        var image = texture?.Image ?? White;
        int width = ImportMaterials.Power(image.Width), height = ImportMaterials.Power(image.Height);
        image = ImportMaterials.Filter(image, width, height, srgb: true, normal: false);
        byte[] pixels = new byte[image.Rgba.Length];
        var multiplier = new Vector3(tint.X, tint.Y, tint.Z) * (1 - mix);
        var addition = mixColor * (255 * mix);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = Channel(image.Rgba[i] * multiplier.X + addition.X);
            pixels[i + 1] = Channel(image.Rgba[i + 1] * multiplier.Y + addition.Y);
            pixels[i + 2] = Channel(image.Rgba[i + 2] * multiplier.Z + addition.Z);
            byte alpha = image.Rgba[i + 3];
            pixels[i + 3] = alpha < 21 ? (byte)0 : Channel(alpha * tint.W);
        }
        string path = Path.Combine(folder.FullName, paths.Count + ".dds");
        File.WriteAllBytes(path, DdsWriter.Encode(new RgbaImage(width, height, pixels)));
        paths.Add(key, path);
        return path;
    }

    static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);

    public void Dispose()
    {
        try
        {
            string owned = PathGuard.Within(Path.GetTempPath(), folder.Name);
            if (owned == folder.FullName && Directory.Exists(owned)) Directory.Delete(owned, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        paths.Clear();
    }
}
