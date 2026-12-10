using System.Buffers.Binary;
using System.Numerics;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal enum SurfaceTextureKind { Diffuse, Specular, Normal }

internal sealed record SurfaceTextureImportResult(string Path, string Message, bool LowResolution);

internal static class SurfaceTextureImport
{
    internal static SurfaceTextureImportResult Prepare(string sourcePath, SurfaceTextureKind kind, string stagingDirectory) =>
        CatalogueTextureImport.Prepare(sourcePath, kind, stagingDirectory, roadSurface: true);
}

internal static class JunctionMarkingTextureImport
{
    internal static SurfaceTextureImportResult Prepare(string sourcePath, string stagingDirectory) =>
        CatalogueTextureImport.Prepare(sourcePath, SurfaceTextureKind.Diffuse, stagingDirectory,
            roadSurface: false, junctionMarking: true);
}

internal static class CatalogueTextureImport
{
    const uint Dxt5 = 0x35545844;
    const int MaxFileBytes = 64 * 1024 * 1024;
    const int MaxPixels = DdsImage.MaxDimension * DdsImage.MaxDimension;

    // The calling editor owns this staging directory until it saves or closes.
    // Snapshot even compatible DDS files so a later external edit cannot change the selection.
    internal static SurfaceTextureImportResult Prepare(string sourcePath, SurfaceTextureKind kind, string stagingDirectory,
        bool roadSurface, bool junctionMarking = false)
    {
        string extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".dds"))
            throw new InvalidDataException("Choose a PNG, JPEG or DDS texture.");
        string name = Path.GetFileName(sourcePath);
        byte[] source = ReadSource(sourcePath);
        bool isDds = extension == ".dds";
        RgbaImage? image = null;
        int width, height;
        if (isDds)
        {
            if (source.Length < DdsImage.HeaderBytes || !source.AsSpan(0, 4).SequenceEqual("DDS "u8))
                throw new InvalidDataException($"{name} does not contain a complete DDS header.");
            width = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(16));
            height = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(12));
            CheckDimensions(width, height, roadSurface);
            if (!roadSurface) ModelTextureImport.CheckDdsPayload(source, name, width, height);
        }
        else
        {
            image = DecodeImage(source, name, roadSurface, extension == ".png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg)
                ?? throw new InvalidDataException($"{name} does not contain the selected PNG or JPEG format.");
            width = image.Width;
            height = image.Height;
        }

        int across = Math.Min(width, height), along = Math.Max(width, height);
        bool rotated = (roadSurface || junctionMarking) && width > height;
        bool diffuse = kind == SurfaceTextureKind.Diffuse;
        bool lowResolution = roadSurface && diffuse && (across < 512 || along < 2048);
        bool unchanged = isDds && (roadSurface
            ? !rotated && SurfaceLibrary.IsImportSize((uint)width, (uint)height) &&
              SurfaceLibrary.DescribeDds(source, out _, out _, out uint format) == null && (!diffuse || format == Dxt5)
            : !rotated && along <= DdsImage.MaxDimension);
        byte[] output = source;
        string message;
        if (unchanged)
            message = $"Selected {name} ({width} × {height}). The DDS is unchanged.";
        else
        {
            image ??= DdsImage.DecodeForConversion(source, name);
            bool normal = kind == SurfaceTextureKind.Normal;
            if (rotated) image = RotateClockwise(image, normal);
            int ratio = along / across;
            int shortSide = 1 << BitOperations.Log2((uint)Math.Min(across, DdsImage.MaxDimension / ratio));
            int targetWidth = image.Width <= image.Height ? shortSide : shortSide * ratio;
            int targetHeight = image.Width <= image.Height ? shortSide * ratio : shortSide;
            bool resized = image.Width != targetWidth || image.Height != targetHeight;
            image = ImportMaterials.Filter(image, targetWidth, targetHeight, srgb: diffuse, normal, preserveNormalAlpha: true);
            RgbaImage NextMip(RgbaImage level) => ImportMaterials.Filter(level,
                Math.Max(1, level.Width / 2), Math.Max(1, level.Height / 2), srgb: diffuse, normal, preserveNormalAlpha: true);
            output = diffuse ? DdsWriter.EncodeDxt5(image, NextMip) : DdsWriter.Encode(image, NextMip);
            message = $"Converted {name} to game DDS ({targetWidth} × {targetHeight}) with a full mip chain.";
            if (rotated) message += normal ? " Rotated 90° clockwise, including the normal vectors." : " Rotated 90° clockwise.";
            if (resized) message += $" Resized from {width} × {height}.";
        }
        if (lowResolution) message += " The diffuse source is below the recommended 512 × 2048 pixels.";

        string directory = Configuration.Within(stagingDirectory, Guid.NewGuid().ToString("N"));
        string target = Configuration.Within(directory, Path.ChangeExtension(name, ".dds"));
        Configuration.SaveAtomicBytes(target, output);
        return new(target, message, lowResolution);
    }

    internal static RgbaImage? DecodeImage(byte[] source, string name, bool roadSurface, SKEncodedImageFormat? expected = null)
    {
        if (source.Length > MaxFileBytes) throw new InvalidDataException($"{name} exceeds the 64 MiB image limit.");
        using var stream = new SKMemoryStream(source);
        using var codec = SKCodec.Create(stream);
        if (codec == null)
        {
            bool png = source.Length >= 4 && source[0] == 0x89 && source.AsSpan(1,3).SequenceEqual("PNG"u8);
            if (png || (source.Length >= 2 && source[0] == 0xff && source[1] == 0xd8))
                throw new InvalidDataException($"{name} has a corrupt PNG or JPEG header.");
            return null;
        }
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg) ||
            (expected.HasValue && codec.EncodedFormat != expected.Value)) return null;
        int width = codec.Info.Width, height = codec.Info.Height;
        CheckDimensions(width, height, roadSurface);
        var pixels = new byte[checked(width * height * 4)];
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        if (codec.GetPixels(info, pixels) != SKCodecResult.Success)
            throw new InvalidDataException($"{name} could not be decoded completely.");
        return new(width, height, pixels);
    }

    static void CheckDimensions(int width, int height, bool roadSurface)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            throw new InvalidDataException($"Choose an image with at most {MaxPixels:N0} pixels.");
        int across = Math.Min(width, height), along = Math.Max(width, height);
        if (!roadSurface) ModelTextureAspect.Validate(width, height);
        else if ((long)across * 4 != along && (long)across * 8 != along)
            throw new InvalidDataException($"The image is {width} × {height}. Use 1:4 or 1:8, for example 512 × 2048 or 512 × 4096. Landscape versions of those ratios also work.");
    }

    static RgbaImage RotateClockwise(RgbaImage source, bool normal)
    {
        byte[] pixels = new byte[source.Rgba.Length];
        for (int y = 0; y < source.Height; y++)
        for (int x = 0; x < source.Width; x++)
        {
            int at = (x * source.Height + source.Height - 1 - y) * 4;
            var original = source.Pixel(x, y);
            original.CopyTo(pixels.AsSpan(at, 4));
            if (normal)
            {
                // In DirectX texture coordinates Y increases down the image.
                // The clockwise UV rotation takes (nx, ny) to (-ny, nx).
                pixels[at] = (byte)(255 - original[1]);
                pixels[at + 1] = original[0];
            }
        }
        return new(source.Height, source.Width, pixels);
    }

    static byte[] ReadSource(string sourcePath)
    {
        var source = new FileInfo(sourcePath);
        if (source.LinkTarget != null) throw new IOException("Choose a texture file instead of a linked file.");
        using var stream = source.OpenRead();
        if (stream.Length is <= 0 or > MaxFileBytes)
            throw new InvalidDataException("Choose a texture file between 1 byte and 64 MiB.");
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
