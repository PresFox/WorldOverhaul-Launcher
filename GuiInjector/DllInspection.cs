using System.Buffers.Binary;
using System.Text;

namespace WorldOverhaul.Injector;

// Result of a purely static inspection. Version and shutdown presence are
// informational only.
internal sealed record DllInspection(bool Valid, string Status, long Size, string? Version, bool HasShutdown)
{
    // Available when the Describe export directly returns a readable descriptor.
    internal string? ComponentId { get; init; }
    internal static DllInspection Broken(string status, long size = 0, string? version = null) => new(false, status, size, version, false);
}

// Static, read-only inspection of a candidate Loader component DLL.
//
// Nothing here maps, loads or executes the inspected file: one bounded read
// (<= 64 MiB, exact length re-checked after opening) followed by range-checked
// PE header, section, export and CLR-directory parsing. The checks mirror what
// the Loader needs before it calls LoadLibraryW/GetProcAddress, so they cannot
// prove that dependencies resolve, that the component honours the Host ABI, or
// that it behaves correctly at runtime. Those remain unverified until a live
// session.
internal static class DllInspector
{
    internal const long MaxSize = 64L * 1024 * 1024;
    internal const string InitializeExport = "WorldOverhaulComponentInitialize";
    internal const string ShutdownExport = "WorldOverhaulComponentShutdown";
    private const string DescribeExport = "WorldOverhaulComponentDescribe";
    internal const string NativeStatus = "Native x64 component DLL";

    internal static DllInspection InspectComponent(string path) => Inspect(path, DescribeExport);

    internal static string? ReadComponentVersion(string path) =>
        ReleaseVersions.ReadFile(path) ?? InspectComponent(path).Version;

    internal static DllInspection Inspect(string path, string requiredExport = InitializeExport)
    {
        string? version = ReleaseVersions.ReadFile(path);
        FileInfo info;
        try { info = new FileInfo(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return DllInspection.Broken("Invalid file path", 0, version);
        }
        if (!info.Exists) return DllInspection.Broken("Missing file", 0, version);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return DllInspection.Broken("Linked files are not supported", info.Length, version);
        if (info.Length == 0) return DllInspection.Broken("Empty file", 0, version);
        if (info.Length > MaxSize) return DllInspection.Broken("Larger than the 64 MiB inspection limit", info.Length, version);
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            long length = stream.Length;
            if (length == 0) return DllInspection.Broken("Empty file", 0, version);
            if (length > MaxSize) return DllInspection.Broken("Larger than the 64 MiB inspection limit", length, version);
            if (length != info.Length) return DllInspection.Broken("File changed while it was read", length, version);
            bytes = new byte[(int)length];
            if (!ReadExactly(stream,bytes)) return DllInspection.Broken("File changed while it was read", length, version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return DllInspection.Broken("File cannot be read", info.Length, version);
        }
        var inspection = InspectImage(bytes,requiredExport);
        return inspection with { Size = bytes.LongLength, Version = version ?? inspection.Version };
    }

    private static bool ReadExactly(Stream stream, byte[] buffer)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int count = stream.Read(buffer,offset,buffer.Length - offset);
            if (count <= 0) return false;
            offset += count;
        }
        return true;
    }

    internal static DllInspection InspectImage(byte[] bytes, string requiredExport = InitializeExport)
    {
        var image = new Image(bytes);
        DllInspection Fail(string status) => DllInspection.Broken(status, bytes.LongLength);

        if (!image.Has(0, 0x40)) return Fail("Not a PE file");
        if (image.U16(0) != 0x5A4D) return Fail("Not a PE file");
        long peOffset = image.U32(0x3C);
        if (peOffset < 0x40 || !image.Has(peOffset, 24)) return Fail("Invalid PE header offset");
        if (image.U32(peOffset) != 0x00004550) return Fail("Invalid PE signature");
        long fileHeader = peOffset + 4;
        ushort machine = image.U16(fileHeader);
        ushort sectionCount = image.U16(fileHeader + 2);
        ushort optionalSize = image.U16(fileHeader + 16);
        ushort characteristics = image.U16(fileHeader + 18);
        if (sectionCount is 0 or > 96) return Fail("Invalid PE section count");
        long optional = fileHeader + 20;
        if (!image.Has(optional, optionalSize)) return Fail("Truncated optional header");
        if (optionalSize < 2) return Fail("Truncated optional header");
        ushort magic = image.U16(optional);
        if (magic == 0x010B) return Fail("32-bit image; an x64 component DLL is required");
        if (magic != 0x020B) return Fail("Not a PE32+ image");
        if (optionalSize < 0xF0) return Fail("Truncated PE32+ optional header");
        if (machine != 0x8664) return Fail(machine == 0x014C ? "32-bit x86 image; an x64 component DLL is required" : "Not an AMD64 image");
        if ((characteristics & 0x2000) == 0) return Fail("Not a DLL (the PE DLL characteristic is absent)");

        uint directoryCount = image.U32(optional + 108);
        long directories = optional + 112;
        long totalDirectories = directoryCount > 16 ? 16 : directoryCount;
        if (totalDirectories * 8 > optionalSize - 112) totalDirectories = (optionalSize - 112) / 8;
        (uint Rva, uint Size) DataDirectory(int index) => index >= 0 && index < totalDirectories
            ? (image.U32(directories + index * 8), image.U32(directories + index * 8 + 4))
            : (0, 0);

        uint sizeOfHeaders = image.U32(optional + 60);
        if (sizeOfHeaders == 0 || sizeOfHeaders > image.Length) return Fail("Invalid SizeOfHeaders");
        long sectionTable = optional + optionalSize;
        if (!image.Has(sectionTable, sectionCount * 40L) || sectionTable + sectionCount * 40L > sizeOfHeaders) return Fail("Truncated PE section table");
        var sections = new List<Section>(sectionCount);
        for (int i = 0; i < sectionCount; i++)
        {
            long header = sectionTable + i * 40L;
            uint rawSize = image.U32(header + 16), rawPointer = image.U32(header + 20);
            if (rawSize > 0)
            {
                if (rawPointer == 0) return Fail("Section has no raw data offset");
                if (rawPointer < sizeOfHeaders) return Fail("Section data overlaps the PE headers");
                if (!image.Has(rawPointer,rawSize)) return Fail("Truncated section data");
            }
            sections.Add(new(image.U32(header + 12),image.U32(header + 8),rawPointer,rawSize,image.U32(header + 36)));
        }

        // Map an RVA to a file offset, refusing ranges that leave the raw data of
        // a section or the declared header region.
        bool Map(uint rva, long length, out long offset, out long available)
        {
            offset = 0; available = 0;
            if (rva == 0 || length < 0) return false;
            foreach (Section section in sections)
            {
                if (rva < section.VirtualAddress || (ulong)(rva - section.VirtualAddress) >= section.Span) continue;
                long delta = rva - (long)section.VirtualAddress;
                if (section.RawPointer == 0 || delta >= section.RawSize) return false;
                available = section.RawSize - delta;
                if (length > available) return false;
                offset = section.RawPointer + delta;
                return image.Has(offset,length);
            }
            if (rva < sizeOfHeaders)
            {
                long headerEnd = Math.Min(sizeOfHeaders,image.Length);
                if (rva + length > headerEnd) return false;
                offset = rva; available = headerEnd - rva;
                return image.Has(offset,length);
            }
            return false;
        }

        // A component entry point must be code inside an executable section, not
        // a header range and not the export/data directory.
        bool MapCode(uint rva, out long offset)
        {
            offset = 0;
            if (rva == 0) return false;
            foreach (Section section in sections)
            {
                if (!section.Executable) continue;
                if (rva < section.VirtualAddress || (ulong)(rva - section.VirtualAddress) >= section.Span) continue;
                long delta = rva - (long)section.VirtualAddress;
                if (section.RawPointer == 0 || delta >= section.RawSize) return false;
                offset = section.RawPointer + delta;
                return image.Has(offset,1);
            }
            return false;
        }

        (uint Rva, uint Size) export = DataDirectory(0);
        if (export.Rva == 0 || export.Size == 0) return Fail("Missing required export " + requiredExport);
        if (export.Size < 40 || !Map(export.Rva, 40, out long exportOffset, out _)) return Fail("Malformed export directory");
        uint functionCount = image.U32(exportOffset + 0x14);
        uint nameCount = image.U32(exportOffset + 0x18);
        uint functionsRva = image.U32(exportOffset + 0x1C);
        uint namesRva = image.U32(exportOffset + 0x20);
        uint ordinalsRva = image.U32(exportOffset + 0x24);
        if (functionCount == 0 || functionCount > 1_000_000 || nameCount == 0 || nameCount > functionCount) return Fail("Missing required export " + requiredExport);
        if (!Map(functionsRva, functionCount * 4L, out long functions, out _) || !Map(namesRva, nameCount * 4L, out long names, out _)
            || !Map(ordinalsRva, nameCount * 2L, out long ordinals, out _)) return Fail("Malformed export tables");

        bool foundInitialize = false, hasShutdown = false, undecodableName = false;
        uint describeAddress = 0;
        for (uint i = 0; i < nameCount; i++)
        {
            // Export names are read only inside the mapped region, so a name that
            // runs into the next section cannot be accepted.
            if (!Map(image.U32(names + i * 4), 1, out long nameOffset, out long nameAvailable)) return Fail("Malformed export name table");
            string? name = image.Name(nameOffset,nameAvailable);
            // An odd-named sibling export must not hide the required export; the
            // required name is still required to be readable and defined.
            if (name is null) { undecodableName = true; continue; }
            bool required = name == requiredExport, optionalExport = name == ShutdownExport;
            if (!required && !optionalExport) continue;
            ushort ordinal = image.U16(ordinals + i * 2);
            if (ordinal >= functionCount) return Fail("Malformed export ordinal table");
            uint address = image.U32(functions + ordinal * 4);
            if (address == 0)
            {
                if (required) return Fail("Export " + requiredExport + " has no address");
                continue;
            }
            // A function address inside the export directory is a forwarded
            // export, not a definition in this file.
            if (address >= export.Rva && (ulong)address < (ulong)export.Rva + export.Size)
            {
                if (required) return Fail("Export " + requiredExport + " is a forwarded export");
                continue;
            }
            if (required)
            {
                if (!MapCode(address,out _)) return Fail("Export " + requiredExport + " does not point into an executable section");
                foundInitialize = true;
                if (name == DescribeExport) describeAddress = address;
            }
            else if (Map(address,1,out _,out _)) hasShutdown = true;
        }
        if (!foundInitialize) return Fail("Missing required export " + requiredExport + (undecodableName ? " (export names could not be read)" : ""));

        (uint Rva, uint Size) clr = DataDirectory(14);
        if (clr.Rva != 0 || clr.Size != 0)
        {
            if (clr.Rva == 0 || clr.Size < 72 || !Map(clr.Rva, 72, out long cor, out _)) return Fail("Malformed managed header");
            // COMIMAGE_FLAGS_ILONLY: the image carries only managed IL.
            if ((image.U32(cor + 16) & 0x1) != 0) return Fail("Managed .NET assembly; a native component DLL is required");
        }
        var descriptorInfo = ReadStaticDescriptor(describeAddress);
        return new DllInspection(true, NativeStatus, bytes.LongLength, descriptorInfo?.Version, hasShutdown)
        {
            ComponentId = descriptorInfo?.Id
        };

        (string Id, string Version)? ReadStaticDescriptor(uint address)
        {
            // The public x64 Describe export returns an address of immutable component_api.h data.
            // MSVC incremental builds can put one relative jump before the address-returning stub.
            if (!MapCode(address, out long code)) return null;
            if (image.Byte(code) == 0xE9)
            {
                if (!Map(address, 5, out code, out _)) return null;
                long target = (long)address + 5 + unchecked((int)image.U32(code + 1));
                if (target is < 0 or > uint.MaxValue || !MapCode((uint)target, out _)) return null;
                address = (uint)target;
            }
            if (!Map(address, 8, out code, out _) || image.U16(code) != 0x8D48 ||
                image.Byte(code + 2) != 0x05 || image.Byte(code + 7) != 0xC3) return null;
            long descriptorRva = (long)address + 7 + unchecked((int)image.U32(code + 3));
            if (descriptorRva < sizeOfHeaders || descriptorRva > uint.MaxValue ||
                !Map((uint)descriptorRva, 28, out long descriptor, out long available) ||
                MapCode((uint)descriptorRva, out _)) return null;
            uint abi = image.U32(descriptor), size = image.U32(descriptor + 4);
            if (abi is not (1 or 2) || size < (abi == 1 ? 88u : 104u) || size > available) return null;
            ulong imageBase = image.U64(optional + 24);
            ulong idPointer = image.U64(descriptor + 8);
            if (idPointer < imageBase || idPointer - imageBase > uint.MaxValue) return null;
            uint idRva = (uint)(idPointer - imageBase);
            if (idRva < sizeOfHeaders || !Map(idRva, 2, out long id, out long idBytes)) return null;
            var componentId = new StringBuilder();
            for (int i = 0; i <= 128 && 2L * (i + 1) <= idBytes; i++)
            {
                char c = (char)image.U16(id + 2L * i);
                if (c == '\0')
                {
                    string idText = componentId.ToString();
                    if (!ComponentSwitches.ValidId(idText)) return null;
                    string version = FormattableString.Invariant($"{image.U32(descriptor + 16)}.{image.U32(descriptor + 20)}.{image.U32(descriptor + 24)}");
                    return (idText, version);
                }
                componentId.Append(c);
            }
            return null;
        }
    }

    private readonly record struct Section(uint VirtualAddress, uint VirtualSize, uint RawPointer, uint RawSize, uint Characteristics)
    {
        internal bool Executable => (Characteristics & 0x20000000) != 0;
        internal ulong Span => Math.Max(VirtualSize,RawSize);
    }

    private sealed class Image
    {
        private readonly byte[] bytes;
        internal Image(byte[] bytes) { this.bytes = bytes; }

        internal long Length => bytes.LongLength;
        internal byte Byte(long offset) => bytes[(int)offset];
        internal bool Has(long offset, long length) => offset >= 0 && length >= 0 && offset <= bytes.LongLength && length <= bytes.LongLength - offset;
        internal ushort U16(long offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)offset, 2));
        internal uint U32(long offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)offset, 4));
        internal ulong U64(long offset) => BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)offset, 8));

        // Export names are NUL-terminated printable ASCII, bounded to the mapped
        // region and to 256 bytes.
        internal string? Name(long offset, long available)
        {
            long limit = Math.Min(available,256);
            var builder = new StringBuilder(64);
            for (long index = 0; index < limit; index++)
            {
                byte value = bytes[offset + index];
                if (value == 0) return builder.Length == 0 ? null : builder.ToString();
                if (value is < 0x20 or > 0x7E) return null;
                builder.Append((char)value);
            }
            return null;
        }
    }
}
