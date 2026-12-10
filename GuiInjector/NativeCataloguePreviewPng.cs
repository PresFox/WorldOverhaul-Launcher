using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class NativeCataloguePreviewPng
{
    internal static void Validate(byte[] png)
    {
        // Skia can decode all rows before the capture has finished writing the IEND chunk.
        ReadOnlySpan<byte> end=[0,0,0,0,0x49,0x45,0x4e,0x44,0xae,0x42,0x60,0x82];
        if(!png.AsSpan().EndsWith(end))throw Incomplete();
        using var stream=new SKMemoryStream(png);
        using var codec=SKCodec.Create(stream);
        if(codec==null||codec.EncodedFormat!=SKEncodedImageFormat.Png||
            codec.Info.Width is <1 or >4096||codec.Info.Height is <1 or >4096)
            throw new InvalidDataException("The native viewer preview must be a PNG no larger than 4096 pixels per side.");
        using var image=new SKBitmap(codec.Info.Width,codec.Info.Height,SKColorType.Rgba8888,SKAlphaType.Premul);
        if(codec.GetPixels(image.Info,image.GetPixels())!=SKCodecResult.Success)throw Incomplete();
    }

    static InvalidDataException Incomplete()=>new("The native viewer returned an incomplete preview image. Capture it again before saving.");
}
