using System.Buffers.Binary;
using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal static class ModelTextureImport
{
    internal static SurfaceTextureImportResult Prepare(string sourcePath, SurfaceTextureKind kind, string stagingDirectory) =>
        CatalogueTextureImport.Prepare(sourcePath, kind, stagingDirectory, roadSurface: false);

    internal static RgbaImage? DecodeImage(byte[] bytes) =>
        CatalogueTextureImport.DecodeImage(bytes, "The model texture", roadSurface: false);

    // Validate the actual snapshot used for publication, including every declared mip.
    // Authored game DDS files may contain a single mip and newer BC formats such as BC7.
    internal static (int Width, int Height) ValidateDds(byte[] bytes, string name, bool checkAspect = true)
    {
        if (bytes.Length < DdsImage.HeaderBytes) throw new InvalidDataException($"{name} has a truncated DDS header.");
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        if (width is <= 0 or > DdsImage.MaxDimension || height is <= 0 or > DdsImage.MaxDimension)
            throw new InvalidDataException($"{name} must be between 1 and {DdsImage.MaxDimension} pixels per side.");
        if (checkAspect) ModelTextureAspect.Validate(width, height);
        CheckDdsPayload(bytes, name, width, height);
        return (width, height);
    }

    internal static void CheckDdsPayload(byte[] bytes, string name, int width, int height)
    {
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
        if (!bytes.AsSpan(0,4).SequenceEqual("DDS "u8) || U32(4) != 124 || U32(76) != 32)
            throw new InvalidDataException($"{name} has an invalid DDS header.");
        if (U32(112) != 0 || U32(24) > 1)
            throw new InvalidDataException($"Choose a single 2D texture for {name}.");

        int block = 0, bytesPerPixel = 0, header = DdsImage.HeaderBytes;
        uint flags = U32(80);
        if ((flags & 4) != 0)
        {
            uint fourCc = U32(84);
            if (fourCc == 0x30315844) // DX10
            {
                header += 20;
                if (bytes.Length < header || U32(132) != 3 || U32(136) != 0 || U32(140) != 1)
                    throw new InvalidDataException($"{name} must have a complete, single-image 2D DX10 DDS header.");
                block = U32(128) switch
                {
                    71 or 72 or 80 or 81 => 8,  // BC1/4
                    74 or 75 or 77 or 78 or 83 or 84 or 95 or 96 or 98 or 99 => 16, // BC2/3/5/6/7
                    _ => throw new InvalidDataException($"{name} uses an unsupported DX10 DDS format.")
                };
            }
            else block = fourCc switch
            {
                0x31545844 => 8,                   // DXT1
                0x33545844 or 0x35545844 => 16,    // DXT3/5
                _ => throw new InvalidDataException($"{name} uses an unsupported DDS compression format.")
            };
        }
        else if ((flags & 0x40) != 0 && U32(88) is 24 or 32 && U32(92) != 0 && U32(96) != 0 && U32(100) != 0)
            bytesPerPixel = (int)U32(88) / 8;
        else throw new InvalidDataException($"{name} uses an unsupported DDS pixel layout.");

        uint levels = Math.Max(1, U32(28));
        if (levels > 1 + BitOperations.Log2((uint)Math.Max(width, height)))
            throw new InvalidDataException($"{name} declares too many mip levels.");
        long length = header;
        for (int level = 0; level < levels; level++, width = Math.Max(1, width / 2), height = Math.Max(1, height / 2))
        {
            if (block != 0) length += (long)((width + 3) / 4) * ((height + 3) / 4) * block;
            else
            {
                long pitch = (long)width * bytesPerPixel;
                if (level == 0 && (U32(8) & 8) != 0)
                {
                    if (U32(20) < pitch) throw new InvalidDataException($"{name} declares a DDS row shorter than its width.");
                    pitch = U32(20);
                }
                length += pitch * height;
            }
        }
        if (bytes.LongLength < length)
            throw new InvalidDataException($"{name} is truncated. Its declared DDS mip levels require {length} bytes.");
    }
}
