using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class InGameReportHardware
{
    internal static void Append(StringBuilder text)
    {
        text.AppendLine("Processor: " + Read(CpuName));
        text.AppendLine("Graphics adapters: " + (ReadOptional(DxgiAdapters) ?? Read(DisplayAdapters)));
        text.AppendLine("RAM: " + Read(PhysicalMemory));
    }

    private static string Read(Func<string?> lookup) => ReadOptional(lookup) ?? "Unavailable";

    private static string? ReadOptional(Func<string?> lookup)
    {
        try
        {
            string? result = lookup();
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
            BadImageFormatException or PlatformNotSupportedException or ExternalException)
        {
            return null;
        }
    }

    private static string? CpuName()
    {
        const uint extended = 0x80000000;
        if (!X86Base.IsSupported || unchecked((uint)X86Base.CpuId(unchecked((int)extended), 0).Eax) < extended + 4)
            return null;
        Span<int> brand = stackalloc int[12];
        for (int i = 0; i < 3; i++)
        {
            var registers = X86Base.CpuId(unchecked((int)(extended + 2 + (uint)i)), 0);
            (brand[4 * i], brand[4 * i + 1], brand[4 * i + 2], brand[4 * i + 3]) = registers;
        }
        return Encoding.ASCII.GetString(MemoryMarshal.AsBytes(brand)).Trim('\0', ' ');
    }

    private static string? PhysicalMemory()
    {
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref memory) || memory.TotalPhys == 0) return null;
        return (memory.TotalPhys / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture) + " GiB";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailablePhys, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static string? DxgiAdapters()
    {
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        if (CreateDXGIFactory1(ref iid, out nint factory) < 0 || factory == 0) return null;
        var devices = new List<string>();
        var software = new List<string>();
        try
        {
            // The base COM interfaces precede IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1.
            var enumerate = ComMethod<EnumAdapters1>(factory, 12);
            for (uint index = 0; enumerate(factory, index, out var adapter) == 0; index++)
            {
                try
                {
                    if (ComMethod<GetDesc1>(adapter, 10)(adapter, out var description) < 0) continue;
                    string? name = description.Description?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if ((description.Flags & 2) != 0) software.Add(name + " (software)");
                    else devices.Add(name);
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return string.Join(", ", devices.Count > 0 ? devices : software);
    }

    private static T ComMethod<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * nint.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1(nint factory, uint index, out nint adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1(nint adapter, out AdapterDescription description);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Description;
        public uint VendorId, DeviceId, SubsystemId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid iid, out nint factory);

    // Some Wine prefixes expose adapters through User32 even when DXGI is unavailable.
    private static string? DisplayAdapters()
    {
        var devices = new List<string>();
        for (uint index = 0; ; index++)
        {
            var device = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevicesW(null, index, ref device, 0)) break;
            string? name = device.DeviceString?.Trim();
            if ((device.StateFlags & 8) == 0 && !string.IsNullOrEmpty(name) && !devices.Contains(name, StringComparer.OrdinalIgnoreCase))
                devices.Add(name);
        }
        return string.Join(", ", devices);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? deviceName, uint index, ref DisplayDevice device, uint flags);
}
