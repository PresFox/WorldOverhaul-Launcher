using System.Buffers.Binary;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>
/// Encodes an RGBA image to a DDS file with a full mip chain, using the same header layout as
/// <c>make_asset.py</c>'s <c>make_texture</c> (flags 0xA1007, caps 0x401008, linear size = the mip 0
/// surface length, one entry per level). Dimensions must be powers of two up to 4096; the caller
/// resizes anything else. DXT1 is opaque-only; DXT5 carries an interpolated alpha block.
/// </summary>
public static class DdsWriter
{
    const uint Ddsd = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000;   // 0xA1007
    const uint Ddscaps = 0x8 | 0x1000 | 0x400000;                      // 0x401008

    public static byte[] EncodeDxt1(RgbaImage image, bool mipChain = true) => Encode(image, mipChain, FourCc("DXT1"), hasAlpha: false);

    public static byte[] EncodeDxt5(RgbaImage image, bool mipChain = true) => Encode(image, mipChain, FourCc("DXT5"), hasAlpha: true);

    public static byte[] EncodeDxt5(RgbaImage image, Func<RgbaImage, RgbaImage> downsample) =>
        Encode(image, mipChain: true, FourCc("DXT5"), hasAlpha: true, downsample);

    /// <summary>DXT5 when any pixel is translucent, DXT1 otherwise.</summary>
    public static byte[] Encode(RgbaImage image, Func<RgbaImage, RgbaImage>? downsample = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        bool hasAlpha = false;
        for (int i = 3; i < image.Rgba.Length; i += RgbaImage.BytesPerPixel)
            if (image.Rgba[i] != 255) { hasAlpha = true; break; }
        return Encode(image, mipChain: true, hasAlpha ? FourCc("DXT5") : FourCc("DXT1"), hasAlpha, downsample);
    }

    static byte[] Encode(RgbaImage image, bool mipChain, uint fourCc, bool hasAlpha, Func<RgbaImage, RgbaImage>? downsample = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!IsPowerOfTwo(image.Width) || !IsPowerOfTwo(image.Height))
            throw new InvalidDataException($"DDS dimensions must be powers of two; got {image.Width}x{image.Height}.");
        if (image.Width > DdsImage.MaxDimension || image.Height > DdsImage.MaxDimension)
            throw new InvalidDataException($"DDS dimensions are {image.Width}x{image.Height}, above the {DdsImage.MaxDimension} pixel limit.");

        var levels = new List<RgbaImage>();
        var level = image;
        while (true)
        {
            levels.Add(level);
            if (level.Width == 1 && level.Height == 1) break;
            level = downsample != null && mipChain ? downsample(level) : DdsImage.Downsample(level, mipChain ? 2 : level.Width);
            if (!mipChain) break;
        }

        var surface = new List<byte[]>(levels.Count);
        foreach (var lvl in levels) surface.Add(hasAlpha ? EncodeDxt5Level(lvl) : EncodeDxt1Level(lvl));

        var header = new byte[DdsImage.HeaderBytes];
        var span = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x20534444);           // "DDS "
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 124);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], Ddsd);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)image.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)image.Width);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)surface[0].Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], 0);              // depth
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)levels.Count);
        // span[32..76] reserved (44 bytes) stays zero.
        BinaryPrimitives.WriteUInt32LittleEndian(span[76..], 32);             // pixel format size
        BinaryPrimitives.WriteUInt32LittleEndian(span[80..], 0x4);            // DDPF_FOURCC
        BinaryPrimitives.WriteUInt32LittleEndian(span[84..], fourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[108..], Ddscaps);

        var result = new byte[header.Length + surface.Sum(s => s.Length)];
        header.CopyTo(result, 0);
        int at = header.Length;
        foreach (var s in surface) { s.CopyTo(result, at); at += s.Length; }
        return result;
    }

    static byte[] EncodeDxt1Level(RgbaImage image)
    {
        int blocksWide = (image.Width + 3) / 4, blocksHigh = (image.Height + 3) / 4;
        var data = new byte[blocksWide * blocksHigh * 8];
        Span<byte> pixels = stackalloc byte[16 * 3];
        Span<byte> block = stackalloc byte[8];
        for (int by = 0; by < blocksHigh; by++)
            for (int bx = 0; bx < blocksWide; bx++)
            {
                Gather(image, bx, by, pixels, hasAlpha: false);
                EncodeDxt1Block(pixels, block);
                block.CopyTo(data.AsSpan((by * blocksWide + bx) * 8, 8));
            }
        return data;
    }

    static byte[] EncodeDxt5Level(RgbaImage image)
    {
        int blocksWide = (image.Width + 3) / 4, blocksHigh = (image.Height + 3) / 4;
        var data = new byte[blocksWide * blocksHigh * 16];
        Span<byte> pixels = stackalloc byte[16 * 4];
        Span<byte> block = stackalloc byte[16];
        for (int by = 0; by < blocksHigh; by++)
            for (int bx = 0; bx < blocksWide; bx++)
            {
                Gather(image, bx, by, pixels, hasAlpha: true);
                EncodeDxt5Block(pixels, block);
                block.CopyTo(data.AsSpan((by * blocksWide + bx) * 16, 16));
            }
        return data;
    }

    /// <summary>Copies the block's pixels (edge-clamped) into <paramref name="pixels"/> as 3 or 4 bytes each.</summary>
    static void Gather(RgbaImage image, int bx, int by, Span<byte> pixels, bool hasAlpha)
    {
        int stride = hasAlpha ? 4 : 3;
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int sx = Math.Min(bx * 4 + x, image.Width - 1);
                int sy = Math.Min(by * 4 + y, image.Height - 1);
                var p = image.Pixel(sx, sy);
                var dst = pixels.Slice((y * 4 + x) * stride, stride);
                dst[0] = p[0]; dst[1] = p[1]; dst[2] = p[2];
                if (hasAlpha) dst[3] = p[3];
            }
    }

    /// <summary>Range-fit DXT1: the two endpoints sit on the block's principal colour axis.</summary>
    static void EncodeDxt1Block(ReadOnlySpan<byte> pixels, Span<byte> block)
    {
        double meanR = 0, meanG = 0, meanB = 0;
        for (int i = 0; i < 16; i++)
        {
            meanR += pixels[i * 3]; meanG += pixels[i * 3 + 1]; meanB += pixels[i * 3 + 2];
        }
        meanR /= 16; meanG /= 16; meanB /= 16;

        var cov = new double[9];
        for (int i = 0; i < 16; i++)
        {
            double r = pixels[i * 3] - meanR, g = pixels[i * 3 + 1] - meanG, b = pixels[i * 3 + 2] - meanB;
            cov[0] += r * r; cov[1] += r * g; cov[2] += r * b;
            cov[4] += g * g; cov[5] += g * b;
            cov[8] += b * b;
        }
        cov[3] = cov[1]; cov[6] = cov[2]; cov[7] = cov[5];

        var axis = new double[3];
        PrincipalAxis(cov, axis);

        double minDot = double.PositiveInfinity, maxDot = double.NegativeInfinity;
        for (int i = 0; i < 16; i++)
        {
            double r = pixels[i * 3] - meanR, g = pixels[i * 3 + 1] - meanG, b = pixels[i * 3 + 2] - meanB;
            double dot = r * axis[0] + g * axis[1] + b * axis[2];
            if (dot < minDot) minDot = dot;
            if (dot > maxDot) maxDot = dot;
        }

        double loR = Clamp(meanR + axis[0] * minDot), loG = Clamp(meanG + axis[1] * minDot), loB = Clamp(meanB + axis[2] * minDot);
        double hiR = Clamp(meanR + axis[0] * maxDot), hiG = Clamp(meanG + axis[1] * maxDot), hiB = Clamp(meanB + axis[2] * maxDot);

        ushort c0 = Pack565(hiR, hiG, hiB);
        ushort c1 = Pack565(loR, loG, loB);
        // The decoder's four-colour mode needs c0 > c1 numerically; the palette below is built from
        // the endpoints in their final order, so the indices found against it need no remapping.
        if (c0 < c1) (c0, c1) = (c1, c0);

        var palette = new (int R, int G, int B)[4];
        palette[0] = Unpack565(c0);
        palette[1] = Unpack565(c1);
        palette[2] = ((2 * palette[0].R + palette[1].R) / 3, (2 * palette[0].G + palette[1].G) / 3, (2 * palette[0].B + palette[1].B) / 3);
        palette[3] = ((palette[0].R + 2 * palette[1].R) / 3, (palette[0].G + 2 * palette[1].G) / 3, (palette[0].B + 2 * palette[1].B) / 3);

        uint indices = 0;
        // Equal endpoints select the decoder's three-colour mode, whose index 3 is transparent
        // black: every pixel then stays at index 0 (the one colour).
        if (c0 != c1)
            for (int i = 0; i < 16; i++)
            {
                int r = pixels[i * 3], g = pixels[i * 3 + 1], b = pixels[i * 3 + 2];
                int best = 0, bestDist = int.MaxValue;
                for (int k = 0; k < 4; k++)
                {
                    int dr = r - palette[k].R, dg = g - palette[k].G, db = b - palette[k].B;
                    int dist = dr * dr + dg * dg + db * db;
                    if (dist < bestDist) { bestDist = dist; best = k; }
                }
                indices |= (uint)best << (2 * i);
            }

        BinaryPrimitives.WriteUInt16LittleEndian(block, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(block[2..], c1);
        BinaryPrimitives.WriteUInt32LittleEndian(block[4..], indices);
    }

    static void EncodeDxt5Block(ReadOnlySpan<byte> pixels, Span<byte> block)
    {
        byte minA = 255, maxA = 0;
        for (int i = 0; i < 16; i++)
        {
            byte a = pixels[i * 4 + 3];
            if (a < minA) minA = a;
            if (a > maxA) maxA = a;
        }
        byte alpha0 = maxA, alpha1 = minA;
        block[0] = alpha0;
        block[1] = alpha1;

        var table = new byte[8];
        table[0] = alpha0; table[1] = alpha1;
        if (alpha0 > alpha1)
            for (int i = 1; i <= 6; i++) table[i + 1] = (byte)(((7 - i) * alpha0 + i * alpha1) / 7);
        else
        {
            for (int i = 1; i <= 4; i++) table[i + 1] = (byte)(((5 - i) * alpha0 + i * alpha1) / 5);
            table[6] = 0; table[7] = 255;
        }

        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            byte a = pixels[i * 4 + 3];
            int best = 0, bestDist = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                int dist = Math.Abs(a - table[k]);
                if (dist < bestDist) { bestDist = dist; best = k; }
            }
            bits |= (ulong)best << (3 * i);
        }
        for (int i = 0; i < 6; i++) block[2 + i] = (byte)(bits >> (8 * i));

        Span<byte> colour = stackalloc byte[16 * 3];
        for (int i = 0; i < 16; i++)
        {
            colour[i * 3] = pixels[i * 4];
            colour[i * 3 + 1] = pixels[i * 4 + 1];
            colour[i * 3 + 2] = pixels[i * 4 + 2];
        }
        EncodeDxt1Block(colour, block[8..]);
    }

    static void PrincipalAxis(double[] cov, double[] axis)
    {
        int seed = 0;
        double best = cov[0];
        if (cov[4] > best) { best = cov[4]; seed = 1; }
        if (cov[8] > best) { seed = 2; }
        axis[0] = axis[1] = axis[2] = 0;
        axis[seed] = 1.0;
        for (int iter = 0; iter < 4; iter++)
        {
            double x = cov[0] * axis[0] + cov[1] * axis[1] + cov[2] * axis[2];
            double y = cov[3] * axis[0] + cov[4] * axis[1] + cov[5] * axis[2];
            double z = cov[6] * axis[0] + cov[7] * axis[1] + cov[8] * axis[2];
            double len = Math.Sqrt(x * x + y * y + z * z);
            if (len < 1e-12) break;
            axis[0] = x / len; axis[1] = y / len; axis[2] = z / len;
        }
    }

    static ushort Pack565(double r, double g, double b) =>
        (ushort)(((int)Math.Round(r / 255 * 31) << 11) | ((int)Math.Round(g / 255 * 63) << 5) | (int)Math.Round(b / 255 * 31));

    static (int R, int G, int B) Unpack565(ushort value) =>
        (Expand((value >> 11) & 0x1F, 5), Expand((value >> 5) & 0x3F, 6), Expand(value & 0x1F, 5));

    static int Expand(int value, int bits) { int max = (1 << bits) - 1; return (value * 255 + max / 2) / max; }

    static double Clamp(double value) => Math.Max(0, Math.Min(255, value));

    static bool IsPowerOfTwo(int value) => value >= 1 && (value & (value - 1)) == 0;

    static uint FourCc(string text) => BinaryPrimitives.ReadUInt32LittleEndian(System.Text.Encoding.ASCII.GetBytes(text));
}
