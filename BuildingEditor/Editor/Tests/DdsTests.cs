using System.Buffers.Binary;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class DdsTests
{
    /// <summary>Hand-built blocks: DXT1 (both modes), DXT5 alpha, uncompressed 32 bit, and the rejections.</summary>
    public static void Blocks()
    {
        // Two-colour DXT1: red above green, so the block uses the four-colour mode.
        var dxt1 = Dds(4, 4, FourCc("DXT1"), 8, Dxt1Block(0xF800, 0x07E0, 0xE4u));
        var image = DdsImage.Decode(dxt1, "dxt1.dds");
        Check.Equal(4, image.Width, "dxt1 width");
        Check.Equal(4, image.Height, "dxt1 height");
        CheckPixel(image, 0, 0, 255, 0, 0, 255, "dxt1 colour 0");
        CheckPixel(image, 1, 0, 0, 255, 0, 255, "dxt1 colour 1");
        CheckPixel(image, 2, 0, 170, 85, 0, 255, "dxt1 colour 2");
        CheckPixel(image, 3, 0, 85, 170, 0, 255, "dxt1 colour 3");
        CheckPixel(image, 0, 1, 255, 0, 0, 255, "dxt1 wraps to the next row");

        // Colour-key DXT1: c0 <= c1, so index 3 is transparent and index 2 is the midpoint.
        var keyed = DdsImage.Decode(Dds(4, 4, FourCc("DXT1"), 8, Dxt1Block(0x0000, 0xFFFF, 0xE4u)), "key.dds");
        CheckPixel(keyed, 0, 0, 0, 0, 0, 255, "keyed colour 0");
        CheckPixel(keyed, 1, 0, 255, 255, 255, 255, "keyed colour 1");
        CheckPixel(keyed, 2, 0, 127, 127, 127, 255, "keyed colour 2");
        CheckPixel(keyed, 3, 0, 0, 0, 0, 0, "keyed colour 3 is transparent");

        // DXT5 with an alpha ramp from opaque to clear.
        var dxt5 = DdsImage.Decode(Dds(4, 4, FourCc("DXT5"), 16, Dxt5Block(255, 0, Dxt1Colour(0xF800, 0x07E0, 0))), "dxt5.dds");
        byte[] ramp = [255, 0, 218, 182, 145, 109, 72, 36];
        for (int i = 0; i < ramp.Length; i++) Check.Equal(ramp[i], dxt5.Rgba[i * 4 + 3], $"dxt5 alpha {i}");
        CheckPixel(dxt5, 0, 0, 255, 0, 0, 255, "dxt5 keeps the colour half");

        // DXT3: four bits of alpha per pixel, doubled into eight bits.
        var dxt3 = DdsImage.Decode(Dds(4, 4, FourCc("DXT3"), 16, Dxt3Block(0xF800, 0x07E0, 0, 0x3210)), "dxt3.dds");
        for (int i = 0; i < 4; i++) Check.Equal(i * 17, dxt3.Rgba[i * 4 + 3], $"dxt3 alpha {i}");
        CheckPixel(dxt3, 0, 0, 255, 0, 0, 0, "dxt3 colour half and its first alpha nibble");

        // Uncompressed 32 bit BGRA.
        var raw = Dds(2, 2, 0, 32, [0, 0, 255, 255, 0, 255, 0, 128, 255, 0, 0, 0, 30, 20, 10, 40]);
        var rawImage = DdsImage.Decode(raw, "raw.dds");
        CheckPixel(rawImage, 0, 0, 255, 0, 0, 255, "raw pixel 0");
        CheckPixel(rawImage, 1, 0, 0, 255, 0, 128, "raw pixel 1");
        CheckPixel(rawImage, 0, 1, 0, 0, 255, 0, "raw pixel 2");
        CheckPixel(rawImage, 1, 1, 10, 20, 30, 40, "raw pixel 3");

        var halved = DdsImage.Downsample(new RgbaImage(2, 2, [0, 0, 0, 0, 4, 8, 12, 16, 8, 16, 24, 32, 12, 24, 36, 48]), 2);
        Check.Equal(1, halved.Width, "downsample width");
        CheckPixel(halved, 0, 0, 6, 12, 18, 24, "downsample average");

        Check.Reject(() => DdsImage.Decode(Dds(4, 4, FourCc("DX10"), 8, new byte[8]), "dx10.dds"), "the DX10 header");
        Check.Reject(() => DdsImage.Decode(Dds(8192, 4, FourCc("DXT1"), 8, new byte[8192 / 4 * 8]), "wide.dds"), "a 8192 pixel surface");
        Check.Reject(() => DdsImage.Decode(Dds(4, 4, FourCc("DXT1"), 8, new byte[7]), "short.dds"), "a truncated DXT1 block");
        Check.Reject(() => DdsImage.Decode(Dds(2, 2, 0, 32, new byte[8]), "shortraw.dds"), "a truncated uncompressed surface");
        Check.Reject(() => DdsImage.Decode(new byte[127], "tiny.dds"), "a file shorter than the header");
    }

    public static void Fixture()
    {
        var path = Fixtures.BuildingFile("two_floor_test_asphalt.dds");
        var image = DdsImage.Decode(File.ReadAllBytes(path), path);
        Check.Equal(1024, image.Width, "width");
        Check.Equal(1024, image.Height, "height");
        Check.Equal(1024 * 1024 * 4, image.Rgba.Length, "pixel bytes");
        Check.Require(image.Rgba.Any(x => x != 0), "the decoded texture is entirely zero");
    }

    static void CheckPixel(RgbaImage image, int x, int y, byte r, byte g, byte b, byte a, string what)
    {
        var pixel = image.Pixel(x, y);
        Check.Require(pixel[0] == r && pixel[1] == g && pixel[2] == b && pixel[3] == a,
            $"{what}: expected ({r},{g},{b},{a}), got ({pixel[0]},{pixel[1]},{pixel[2]},{pixel[3]})");
    }

    static uint FourCc(string text)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    static byte[] Dxt1Block(ushort c0, ushort c1, uint indices) => Dxt1Colour(c0, c1, indices);

    static byte[] Dxt1Colour(ushort c0, ushort c1, uint indices)
    {
        var block = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(block, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), c1);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), indices);
        return block;
    }

    static byte[] Dxt5Block(byte alpha0, byte alpha1, byte[] colour)
    {
        ulong bits = 0;
        for (int i = 0; i < 8; i++) bits |= (ulong)i << (3 * i);
        var block = new byte[16];
        block[0] = alpha0;
        block[1] = alpha1;
        for (int i = 0; i < 6; i++) block[2 + i] = (byte)(bits >> (8 * i));
        colour.CopyTo(block, 8);
        return block;
    }

    static byte[] Dxt3Block(ushort c0, ushort c1, uint indices, ushort alphaNibbles)
    {
        var block = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(block, alphaNibbles);
        Dxt1Colour(c0, c1, indices).CopyTo(block, 8);
        return block;
    }

    /// <summary>A 128 byte DDS header followed by the compressed or raw surface.</summary>
    static byte[] Dds(uint width, uint height, uint fourCc, uint bitCount, byte[] surface)
    {
        const uint fourCcFlag = 0x4, rgbFlag = 0x40, alphaPixels = 0x1;
        var file = new byte[DdsImage.HeaderBytes + surface.Length];
        var span = file.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x20534444);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 124);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000);   // CAPS, HEIGHT, WIDTH, PIXELFORMAT, LINEARSIZE.
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], height);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], width);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], fourCc == 0 ? width * bitCount / 8 : Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 16);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], 1);                                   // One mip level.
        BinaryPrimitives.WriteUInt32LittleEndian(span[76..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(span[80..], fourCc == 0 ? rgbFlag | alphaPixels : fourCcFlag);
        BinaryPrimitives.WriteUInt32LittleEndian(span[84..], fourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[88..], fourCc == 0 ? bitCount : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[92..], fourCc == 0 ? 0x00FF0000u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[96..], fourCc == 0 ? 0x0000FF00u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[100..], fourCc == 0 ? 0x000000FFu : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[104..], fourCc == 0 ? 0xFF000000u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(span[108..], 0x1000);
        surface.CopyTo(file, DdsImage.HeaderBytes);
        return file;
    }
}
