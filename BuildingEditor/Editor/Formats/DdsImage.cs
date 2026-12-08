using System.Buffers.Binary;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>A decoded texture: top-down rows, four bytes per pixel, red first.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Rgba)
{
    public const int BytesPerPixel = 4;

    public ReadOnlySpan<byte> Pixel(int x, int y) => Rgba.AsSpan((y * Width + x) * BytesPerPixel, BytesPerPixel);
}

/// <summary>
/// Decodes the DDS files the game ships: the mip 0 surface only, in DXT1, DXT3, DXT5 or
/// uncompressed 24/32 bit form. The DX10 extended header is rejected rather than guessed at.
/// </summary>
public static class DdsImage
{
    public const int HeaderBytes = 128;
    public const int MaxDimension = 4096;

    const uint Magic = 0x20534444;               // "DDS "
    const uint PixelFormatFourCc = 0x4;
    const uint PixelFormatRgb = 0x40;
    const uint FourCcDx10 = 0x30315844;          // "DX10"
    const uint FourCcDxt1 = 0x31545844;
    const uint FourCcDxt3 = 0x33545844;
    const uint FourCcDxt5 = 0x35545844;

    public static RgbaImage Decode(byte[] dds, string sourceName) => Decode(dds, sourceName, forConversion: false);

    /// <summary>Decode one source texture for conversion. Allows larger strips within the
    /// existing pixel budget and the equivalent BC1/2/3 DX10 two-dimensional formats.</summary>
    public static RgbaImage DecodeForConversion(byte[] dds, string sourceName) => Decode(dds, sourceName, forConversion: true);

    static RgbaImage Decode(byte[] dds, string sourceName, bool forConversion)
    {
        ArgumentNullException.ThrowIfNull(dds);
        string source = string.IsNullOrEmpty(sourceName) ? "the DDS data" : sourceName;
        if (dds.Length < HeaderBytes) throw new InvalidDataException($"{source}: the file is {dds.Length} bytes, shorter than the 128 byte DDS header.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(dds) != Magic) throw new InvalidDataException($"{source}: the file does not start with the \"DDS \" magic.");
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(4));
        if (headerSize != 124) throw new InvalidDataException($"{source}: the DDS header size is {headerSize}, expected 124.");
        uint height = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(12));
        uint width = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(16));
        if (height == 0 || width == 0) throw new InvalidDataException($"{source}: the DDS header declares a {width}x{height} surface.");
        if (forConversion)
        {
            if ((ulong)width * height > (ulong)MaxDimension * MaxDimension)
                throw new InvalidDataException($"{source}: the DDS exceeds the {MaxDimension * MaxDimension:N0} pixel import limit.");
            if (BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(112)) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(24)) > 1)
                throw new InvalidDataException($"{source}: choose one two-dimensional texture. Cubemaps and volumes cannot be imported.");
        }
        else if (width > MaxDimension || height > MaxDimension) throw new InvalidDataException($"{source}: the DDS is {width}x{height}, above the {MaxDimension} pixel limit.");

        uint pixelFormatSize = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(76));
        if (pixelFormatSize != 32) throw new InvalidDataException($"{source}: the DDS pixel format size is {pixelFormatSize}, expected 32.");
        uint pixelFormatFlags = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(80));
        uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(84));
        uint bitCount = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(88));
        var masks = (
            R: BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(92)),
            G: BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(96)),
            B: BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(100)),
            A: BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(104)));

        if ((pixelFormatFlags & PixelFormatFourCc) != 0)
        {
            int offset = HeaderBytes;
            if (fourCc == FourCcDx10)
            {
                if (!forConversion) throw new InvalidDataException($"{source}: the DX10 extended DDS header is not supported.");
                if (dds.Length < HeaderBytes + 20) throw new InvalidDataException($"{source}: the DX10 DDS header is truncated.");
                var header = dds.AsSpan(HeaderBytes, 20);
                if (BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != 3 ||
                    (BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) & 4) != 0 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(header[12..]) != 1)
                    throw new InvalidDataException($"{source}: choose a single 2D DDS texture.");
                fourCc = BinaryPrimitives.ReadUInt32LittleEndian(header) switch
                {
                    71 or 72 => FourCcDxt1, // BC1 UNORM / sRGB
                    74 or 75 => FourCcDxt3, // BC2
                    77 or 78 => FourCcDxt5, // BC3
                    _ => throw new InvalidDataException($"{source}: expected BC1, BC2 or BC3 in the DX10 DDS header.")
                };
                offset += 20;
            }
            var surface = dds.AsSpan(offset);
            if (fourCc == FourCcDxt1) return DecodeBlocks(source, surface, width, height, 8, DecodeDxt1Block, dxt1: true);
            if (fourCc == FourCcDxt3) return DecodeBlocks(source, surface, width, height, 16, DecodeDxt3Block, dxt1: false);
            if (fourCc == FourCcDxt5) return DecodeBlocks(source, surface, width, height, 16, DecodeDxt5Block, dxt1: false);
            throw new InvalidDataException($"{source}: the unsupported DDS fourCC 0x{fourCc:X8}.");
        }
        if ((pixelFormatFlags & PixelFormatRgb) != 0)
        {
            if (bitCount is not (24 or 32)) throw new InvalidDataException($"{source}: uncompressed DDS with {bitCount} bits per pixel is not supported; only 24 and 32 are.");
            uint pitch = forConversion && (BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(8)) & 8) != 0
                ? BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(20)) : width * (bitCount / 8);
            return DecodeUncompressed(source, dds.AsSpan(HeaderBytes), width, height, bitCount, pitch, masks);
        }
        throw new InvalidDataException($"{source}: the DDS pixel format flags 0x{pixelFormatFlags:X8} describe neither a fourCC nor uncompressed RGB.");
    }

    /// <summary>Box filter; the result is at least one pixel and the source size is truncated to a multiple of the factor.</summary>
    public static RgbaImage Downsample(RgbaImage image, int factor)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (factor < 1) throw new InvalidDataException($"The downsample factor {factor} must be at least 1.");
        if (factor == 1) return image with { Rgba = (byte[])image.Rgba.Clone() };
        int width = Math.Max(1, image.Width / factor);
        int height = Math.Max(1, image.Height / factor);
        var rgba = new byte[width * height * RgbaImage.BytesPerPixel];
        for (int y = 0; y < height; y++)
        {
            int y0 = y * factor, y1 = Math.Min(image.Height, y0 + factor);
            for (int x = 0; x < width; x++)
            {
                int x0 = x * factor, x1 = Math.Min(image.Width, x0 + factor);
                int r = 0, g = 0, b = 0, a = 0, count = 0;
                for (int sy = y0; sy < y1; sy++)
                    for (int sx = x0; sx < x1; sx++)
                    {
                        var pixel = image.Pixel(sx, sy);
                        r += pixel[0]; g += pixel[1]; b += pixel[2]; a += pixel[3];
                        count++;
                    }
                if (count == 0) count = 1;
                int at = (y * width + x) * RgbaImage.BytesPerPixel;
                rgba[at] = (byte)(r / count);
                rgba[at + 1] = (byte)(g / count);
                rgba[at + 2] = (byte)(b / count);
                rgba[at + 3] = (byte)(a / count);
            }
        }
        return new RgbaImage(width, height, rgba);
    }

    delegate void BlockDecoder(ReadOnlySpan<byte> block, Span<byte> pixels, bool dxt1);

    static RgbaImage DecodeBlocks(string source, ReadOnlySpan<byte> surface, uint width, uint height, int blockBytes, BlockDecoder decode, bool dxt1)
    {
        int blocksWide = ((int)width + 3) / 4;
        int blocksHigh = ((int)height + 3) / 4;
        long required = (long)blocksWide * blocksHigh * blockBytes;
        if (surface.Length < required) throw new InvalidDataException($"{source}: the DDS is truncated; {required} bytes of {blockBytes}-byte blocks are needed but {surface.Length} follow the header.");
        var rgba = new byte[(int)width * (int)height * RgbaImage.BytesPerPixel];
        Span<byte> storage = stackalloc byte[16];
        Span<byte> pixels = stackalloc byte[64];
        for (int by = 0; by < blocksHigh; by++)
            for (int bx = 0; bx < blocksWide; bx++)
            {
                var block = storage[..blockBytes];
                surface.Slice((by * blocksWide + bx) * blockBytes, blockBytes).CopyTo(block);
                decode(block, pixels, dxt1);
                for (int y = 0; y < 4; y++)
                {
                    int py = by * 4 + y;
                    if (py >= (int)height) break;
                    for (int x = 0; x < 4; x++)
                    {
                        int px = bx * 4 + x;
                        if (px >= (int)width) break;
                        pixels.Slice((y * 4 + x) * 4, 4).CopyTo(rgba.AsSpan((py * (int)width + px) * RgbaImage.BytesPerPixel, 4));
                    }
                }
            }
        return new RgbaImage((int)width, (int)height, rgba);
    }

    static void DecodeDxt1Block(ReadOnlySpan<byte> block, Span<byte> pixels, bool dxt1)
    {
        ColourBlock(block, pixels, dxt1);
    }

    static void DecodeDxt3Block(ReadOnlySpan<byte> block, Span<byte> pixels, bool dxt1)
    {
        ColourBlock(block[8..], pixels, dxt1: false);
        for (int i = 0; i < 16; i++)
        {
            int nibble = (block[i / 2] >> ((i % 2) * 4)) & 0xF;
            pixels[i * 4 + 3] = (byte)(nibble * 17);
        }
    }

    static void DecodeDxt5Block(ReadOnlySpan<byte> block, Span<byte> pixels, bool dxt1)
    {
        ColourBlock(block[8..], pixels, dxt1: false);
        byte alpha0 = block[0], alpha1 = block[1];
        var table = new byte[8];
        table[0] = alpha0;
        table[1] = alpha1;
        if (alpha0 > alpha1)
            for (int i = 1; i <= 6; i++) table[i + 1] = (byte)(((7 - i) * alpha0 + i * alpha1) / 7);
        else
        {
            for (int i = 1; i <= 4; i++) table[i + 1] = (byte)(((5 - i) * alpha0 + i * alpha1) / 5);
            table[6] = 0;
            table[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) pixels[i * 4 + 3] = table[(int)((bits >> (3 * i)) & 7)];
    }

    /// <summary>
    /// DXT1 colour halves, shared with DXT3 and DXT5. The interpolated colours are averaged on the
    /// expanded 8-bit values, and DXT1's colour-key mode (c0 &lt;= c1) makes index 3 transparent.
    /// </summary>
    static void ColourBlock(ReadOnlySpan<byte> block, Span<byte> pixels, bool dxt1)
    {
        ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block);
        ushort c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        Span<byte> table = stackalloc byte[16];
        ToRgb565(c0, table);
        ToRgb565(c1, table[4..]);
        if (dxt1 && c0 <= c1)
        {
            for (int i = 0; i < 3; i++) table[8 + i] = (byte)((table[i] + table[4 + i]) / 2);
            table[11] = 255;
            table[12] = table[13] = table[14] = table[15] = 0;   // Transparent colour key.
        }
        else
        {
            for (int i = 0; i < 3; i++)
            {
                table[8 + i] = (byte)((2 * table[i] + table[4 + i]) / 3);
                table[12 + i] = (byte)((table[i] + 2 * table[4 + i]) / 3);
            }
            table[11] = 255;
            table[15] = 255;
        }
        uint indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        for (int i = 0; i < 16; i++)
        {
            int index = (int)((indices >> (2 * i)) & 3);
            table.Slice(index * 4, 4).CopyTo(pixels.Slice(i * 4, 4));
        }
    }

    static void ToRgb565(ushort value, Span<byte> target)
    {
        target[0] = Expand((value >> 11) & 0x1F, 5);
        target[1] = Expand((value >> 5) & 0x3F, 6);
        target[2] = Expand(value & 0x1F, 5);
        target[3] = 255;
    }

    /// <summary>Rounds a masked value up to eight bits, e.g. 5 bits 3 becomes 25.</summary>
    static byte Expand(int value, int bits)
    {
        int max = (1 << bits) - 1;
        return (byte)((value * 255 + max / 2) / max);
    }

    static RgbaImage DecodeUncompressed(string source, ReadOnlySpan<byte> surface, uint width, uint height, uint bitCount, uint pitch, (uint R, uint G, uint B, uint A) masks)
    {
        int bytesPerPixel = (int)bitCount / 8;
        if (pitch < width * bytesPerPixel) throw new InvalidDataException($"{source}: the DDS pitch is shorter than one row.");
        long required = (long)pitch * height;
        if (surface.Length < required) throw new InvalidDataException($"{source}: the DDS is truncated; {required} bytes are needed but {surface.Length} follow the header.");
        if (masks.R == 0 || masks.G == 0 || masks.B == 0) throw new InvalidDataException($"{source}: an uncompressed DDS needs red, green and blue bit masks.");
        var rgba = new byte[(int)width * (int)height * RgbaImage.BytesPerPixel];
        for (int y = 0; y < (int)height; y++)
        for (int x = 0; x < (int)width; x++)
        {
            int i = y * (int)width + x;
            int start = y * (int)pitch + x * bytesPerPixel;
            uint packed = 0;
            for (int b = 0; b < bytesPerPixel; b++) packed |= (uint)surface[start + b] << (8 * b);
            rgba[i * 4] = ExpandMasked(packed, masks.R);
            rgba[i * 4 + 1] = ExpandMasked(packed, masks.G);
            rgba[i * 4 + 2] = ExpandMasked(packed, masks.B);
            rgba[i * 4 + 3] = masks.A == 0 ? (byte)255 : ExpandMasked(packed, masks.A);
        }
        return new RgbaImage((int)width, (int)height, rgba);
    }

    static byte ExpandMasked(uint packed, uint mask)
    {
        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        uint value = (packed & mask) >> shift;
        return (byte)((value * 255 + max / 2) / max);
    }
}
