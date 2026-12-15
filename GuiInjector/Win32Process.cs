using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace WorldOverhaul.Injector;

// Both callers supply their own creation flags and a writable command line
// including argv[0]. The caller owns both handles on success.
internal static class Win32Process
{
    internal static ProcessInfo Create(string? application, StringBuilder command, uint flags, nint environment, string? directory)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcessW(application, command, 0, 0, false, flags, environment, directory, ref startup, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return info;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
        public ushort Show, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string? application, StringBuilder command, nint processAttributes,
        nint threadAttributes, bool inherit, uint flags, nint environment, string? directory,
        ref StartupInfo startup, out ProcessInfo info);

    [DllImport("kernel32.dll")]
    internal static extern bool CloseHandle(nint handle);
}
