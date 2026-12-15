using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

internal static class WineUpdaterHandoff
{
    internal static bool Available => OperatingSystem.IsWindows() &&
        GetProcAddress(GetModuleHandleW("ntdll.dll"), "wine_get_version") != 0;

    // Run in the launcher's Wine prefix, using the same validated Windows
    // arguments. No /unix, shell interpreter or /wait: the updater itself
    // must wait for the launcher to leave before replacing its files.
    internal static ProcessStartInfo CommandLine(ProcessStartInfo updater) =>
        new(Path.Combine(Environment.SystemDirectory,"start.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = updater.WorkingDirectory,
            Arguments = InjectorHandoff.Quote(updater.FileName) + " " + updater.Arguments
        };

    [DllImport("kernel32",CharSet=CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)] private static extern nint GetProcAddress(nint module,string name);
}
