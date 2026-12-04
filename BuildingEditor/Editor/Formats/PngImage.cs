using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// Decodes a PNG (or any Skia-supported image) to <see cref="RgbaImage"/> through Avalonia's
/// <see cref="Bitmap"/>, which works headless (unlike the GL texture path). Used for the palette and
/// decal icons; the self-test does not need it.
/// </summary>
public static class PngImage
{
    public static RgbaImage Decode(byte[] png, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(png);
        string source = string.IsNullOrEmpty(sourceName) ? "the image data" : sourceName;
        try
        {
            using var bitmap = new Bitmap(new MemoryStream(png));
            return FromBitmap(bitmap);
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException($"{source}: could not decode the image ({ex.GetType().Name}: {ex.Message})", ex);
        }
    }

    /// <summary>Reads a decoded <see cref="Bitmap"/> into an <see cref="RgbaImage"/> (BGRA pixels are
    /// reordered to RGBA).</summary>
    public static RgbaImage FromBitmap(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var size = bitmap.PixelSize;
        int width = size.Width;
        int height = size.Height;
        int stride = width * RgbaImage.BytesPerPixel;
        var rgba = new byte[width * height * RgbaImage.BytesPerPixel];
        var bgra = new byte[width * height * RgbaImage.BytesPerPixel];
        // Skia decodes to B8G8R8A8; copy in that layout and reorder to R8G8B8A8 below.
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(bgra, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), bgra.Length, stride);
        }
        finally
        {
            handle.Free();
        }
        for (int i = 0; i < width * height; i++)
        {
            int at = i * RgbaImage.BytesPerPixel;
            rgba[at] = bgra[at + 2];
            rgba[at + 1] = bgra[at + 1];
            rgba[at + 2] = bgra[at];
            rgba[at + 3] = bgra[at + 3];
        }
        return new RgbaImage(width, height, rgba);
    }
}
