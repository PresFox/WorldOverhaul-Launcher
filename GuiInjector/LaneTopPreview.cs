using SkiaSharp;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

// The placement artwork is authored at a fixed scale. Its nearly opaque blue
// marker identifies the base, independently of the model bounds or image centre.
// Keep this decoder separate from PoleImage, whose alpha crop serves older icons.
internal sealed class LaneTopPreview : IDisposable
{
    internal const float AuthoredPixelsPerMetre = 20;
    internal const int MaximumPngBytes = 16 * 1024 * 1024;
    internal SKBitmap Bitmap { get; }
    internal SKRectI? MarkerBounds { get; }
    internal SKPoint? Base => MarkerBounds is { } rect ? new SKPoint((rect.Left + rect.Right) / 2f, (rect.Top + rect.Bottom) / 2f) : null;
    private readonly SKRectI visibleBounds;

    private LaneTopPreview(SKBitmap bitmap, SKRectI? marker, SKRectI visible)
    { Bitmap = bitmap; MarkerBounds = marker; visibleBounds = visible; }

    internal static LaneTopPreview? Load(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > MaximumPngBytes) return null;
        using var data = SKData.CreateCopy(File.ReadAllBytes(path));
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png
            || codec.Info.Width <= 0 || codec.Info.Height <= 0 || codec.Info.Width > 4096 || codec.Info.Height > 4096) return null;
        // Explicitly decode straight RGBA: premultiplying alpha 254 rounds RGB
        // values and would make the exact authored marker impossible to identify.
        var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) { bitmap.Dispose(); return null; }
        return Inspect(bitmap);
    }

    // Continuous barrier artwork is authored along the road, with many model
    // repetitions in one strip. Select one physical segment at the same scale.
    internal LaneTopPreview? ExtractCenteredStrip(float lengthMetres)
    {
        int width = Math.Clamp((int)Math.Ceiling(lengthMetres * AuthoredPixelsPerMetre), 1, Bitmap.Width);
        int left = Math.Clamp((int)Math.Round((Base?.X ?? Bitmap.Width / 2f) - width / 2f), 0, Bitmap.Width - width);
        var segment = new SKBitmap();
        if (!Bitmap.ExtractSubset(segment, new SKRectI(left, 0, left + width, Bitmap.Height)))
        { segment.Dispose(); return null; }
        return Inspect(segment);
    }

    private static LaneTopPreview? Inspect(SKBitmap bitmap)
    {
        var bytes = bitmap.GetPixelSpan();
        int ml = bitmap.Width, mt = bitmap.Height, mr = -1, mb = -1;
        int vl = bitmap.Width, vt = bitmap.Height, vr = -1, vb = -1;
        for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++)
        {
            int i = y * bitmap.RowBytes + x * 4;
            if (bytes[i + 3] > 0) { vl = Math.Min(vl, x); vt = Math.Min(vt, y); vr = Math.Max(vr, x); vb = Math.Max(vb, y); }
            if (bytes[i] == 0 && bytes[i + 1] == 160 && bytes[i + 2] == 255 && bytes[i + 3] == 254)
            { ml = Math.Min(ml, x); mt = Math.Min(mt, y); mr = Math.Max(mr, x); mb = Math.Max(mb, y); }
        }
        if (vr < vl) { bitmap.Dispose(); return null; }
        // Pixel rectangles have exclusive right/bottom edges: this includes the
        // half-pixel centre of each sample, including even-sized marker outlines.
        return new LaneTopPreview(bitmap, mr < ml ? null : new SKRectI(ml, mt, mr + 1, mb + 1), new SKRectI(vl, vt, vr + 1, vb + 1));
    }

    internal void Draw(SKCanvas canvas, SKPoint placement, float rotation, float pixelsPerMetre, Bounds3 modelBounds)
    {
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
        canvas.Save();
        canvas.Translate(placement.X, placement.Y); canvas.RotateDegrees(rotation);
        if (Base is { } anchor)
        {
            float scale = pixelsPerMetre / AuthoredPixelsPerMetre;
            canvas.Scale(scale, scale);
            canvas.DrawBitmap(Bitmap, -anchor.X, -anchor.Y, paint);
        }
        else
        {
            // Older artwork has no authored scale/base: retain alpha-cropping
            // and model X/Z extents, exactly as the original placement strips.
            canvas.DrawBitmap(Bitmap, visibleBounds, new SKRect(modelBounds.Min.X * pixelsPerMetre, modelBounds.Min.Z * pixelsPerMetre,
                modelBounds.Max.X * pixelsPerMetre, modelBounds.Max.Z * pixelsPerMetre), paint);
        }
        canvas.Restore();
    }

    public void Dispose() => Bitmap.Dispose();
}
