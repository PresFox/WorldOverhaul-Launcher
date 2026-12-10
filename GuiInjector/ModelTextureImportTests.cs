using System.Buffers.Binary;
using System.Numerics;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal static class ModelTextureImportTests
{
    internal static void Run(string root)
    {
        string inputs = Directory.CreateDirectory(Path.Combine(root, "model-texture-inputs")).FullName;
        string staging = Directory.CreateDirectory(Path.Combine(root, "model-texture-staging")).FullName;
        string Image(string filename, int width, int height, SKColor left, SKColor right)
        {
            string path = Path.Combine(inputs, filename);
            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    bitmap.SetPixel(x, y, x < width / 2 ? left : right);
            using var image = SKImage.FromBitmap(bitmap);
            var format = Path.GetExtension(path) == ".jpeg" ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
            using var encoded = image.Encode(format, 100);
            using var file = File.Create(path);
            encoded.SaveTo(file);
            return path;
        }

        byte[] Import(string path, SurfaceTextureKind kind)
        {
            byte[] original = File.ReadAllBytes(path);
            var imported = ModelTextureImport.Prepare(path, kind, staging);
            Check(!imported.LowResolution, $"A model map received a road resolution warning: {path}");
            Check(Path.GetFullPath(imported.Path).StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                $"The selected model map was not staged: {imported.Path}");
            Check(File.ReadAllBytes(path).SequenceEqual(original), $"Import changed {path}");
            return File.ReadAllBytes(imported.Path);
        }

        void Reject(string path)
        {
            byte[] original = File.ReadAllBytes(path);
            var staged = Directory.GetFiles(staging, "*", SearchOption.AllDirectories).ToHashSet(StringComparer.OrdinalIgnoreCase);
            try
            {
                ModelTextureImport.Prepare(path, SurfaceTextureKind.Diffuse, staging);
                throw new InvalidOperationException($"Model texture import accepted {path}");
            }
            catch (InvalidDataException) { }
            Check(File.ReadAllBytes(path).SequenceEqual(original), $"Rejection changed {path}");
            Check(staged.SetEquals(Directory.GetFiles(staging, "*", SearchOption.AllDirectories)), $"Rejection staged a partial map for {path}");
        }

        var leftNormal = new SKColor(204, 128, 229, 91);
        var rightNormal = new SKColor(128, 204, 229, 217);
        byte[] map = Import(Image("landscape-normal.png", 32, 8, leftNormal, rightNormal), SurfaceTextureKind.Normal);
        var normal = ReadMap(map, 32, 8);
        CheckPixel(normal, 4, 4, leftNormal);
        CheckPixel(normal, 28, 4, rightNormal);

        foreach (var (w, h) in new[] { (8, 8), (8, 16), (4096, 1) })
        {
            string source = Image($"diffuse-{w}x{h}.png", w, h, SKColors.Blue, SKColors.Red);
            ReadMap(Import(source, SurfaceTextureKind.Diffuse), w, h);
        }
        var jpeg = ReadMap(Import(Image("landscape.jpeg", 32, 16, SKColors.White, SKColors.Black), SurfaceTextureKind.Specular), 32, 16);
        CheckPixel(jpeg, 4, 8, SKColors.White);
        CheckPixel(jpeg, 28, 8, SKColors.Black);
        ReadMap(Import(Image("five-ten.png", 5, 10, SKColors.Gray, SKColors.Gray), SurfaceTextureKind.Diffuse), 4, 8);
        string invalidSize = Image("six-ten.png", 6, 10, SKColors.Gray, SKColors.Gray);
        Reject(invalidSize);
        try
        {
            ModelTextureImport.DecodeImage(File.ReadAllBytes(invalidSize));
            throw new InvalidOperationException("The embedded image reader accepted the invalid source aspect.");
        }
        catch (InvalidDataException) { }
        var embedded = ModelTextureImport.DecodeImage(File.ReadAllBytes(Path.Combine(inputs, "landscape.jpeg")));
        Check(embedded is { Width: 32, Height: 16 }, "Embedded JPEG did not retain the native pixel orientation.");
        Reject(Image("three-to-one.png", 24, 8, SKColors.Gray, SKColors.Gray));
        Reject(Image("too-wide.png", 8192, 1, SKColors.Gray, SKColors.Gray));

        var rgba = new RgbaImage(8, 16, new byte[8 * 16 * 4]);
        byte[] bc1 = DdsWriter.EncodeDxt1(rgba), bc3 = DdsWriter.EncodeDxt5(rgba);
        foreach (var (name, data) in new[] { ("bc1", bc1), ("bc3", bc3), ("bc7", Bc7Fixture(bc3)) })
        {
            data[^1] ^= 0x31; // Authored data in the last mip must survive the round trip.
            string dds = Path.Combine(inputs, name + ".dds");
            File.WriteAllBytes(dds, data);
            Check(Import(dds, SurfaceTextureKind.Diffuse).SequenceEqual(data), $"Authored {name} was re-encoded.");
            string truncated = Path.Combine(inputs, name + "-truncated.dds");
            File.WriteAllBytes(truncated, data[..^1]);
            Reject(truncated);
        }
        string malformed = Path.Combine(inputs, "short-dx10-header.dds");
        File.WriteAllBytes(malformed, Bc7Fixture(bc3)[..140]);
        Reject(malformed);
        string excessMips = Path.Combine(inputs, "excess-mip-count.dds");
        byte[] badMips = (byte[])bc3.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(badMips.AsSpan(28), 32);
        File.WriteAllBytes(excessMips, badMips);
        Reject(excessMips);
    }

    static RgbaImage ReadMap(byte[] dds, int w, int h)
    {
        int levels = 1 + BitOperations.Log2((uint)Math.Max(w, h));
        Check(BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)) == levels, "Missing generated DDS levels.");
        var image = DdsImage.Decode(dds, "model texture fixture");
        Check(image.Width == w && image.Height == h, $"Expected {w}×{h}, received {image.Width}×{image.Height}.");
        return image;
    }

    static void CheckPixel(RgbaImage image, int x, int y, SKColor expected)
    {
        var rgba = image.Pixel(x, y);
        Check(Math.Abs(rgba[0] - expected.Red) <= 10 && Math.Abs(rgba[1] - expected.Green) <= 10 &&
              Math.Abs(rgba[2] - expected.Blue) <= 10 && Math.Abs(rgba[3] - expected.Alpha) <= 6,
              $"Pixel at {x},{y} differs from {expected}: {rgba[0]}, {rgba[1]}, {rgba[2]}, {rgba[3]}.");
    }

    static byte[] Bc7Fixture(byte[] bc3)
    {
        // BC7 and BC3 both store 16-byte blocks. Use a valid single-subset BC7
        // mode 6 block at each position, following the extra DX10 header.
        var data = new byte[bc3.Length + 20];
        bc3.AsSpan(0, 128).CopyTo(data);
        "DX10"u8.CopyTo(data.AsSpan(84));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(128), 98); // DXGI_FORMAT_BC7_UNORM
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(132), 3);  // TEXTURE2D
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(140), 1);  // arraySize
        for (int i = 148; i < data.Length; i += 16) data[i] = 0x40;
        return data;
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
