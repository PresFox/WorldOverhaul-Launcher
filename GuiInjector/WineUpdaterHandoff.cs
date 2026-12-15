using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WorldOverhaul.Injector;

internal static class WineUpdaterHandoff
{
    internal static bool Available => OperatingSystem.IsWindows() &&
        GetProcAddress(GetModuleHandleW("ntdll.dll"), "wine_get_version") != 0;

    private const uint DetachedProcess = 0x00000008;
    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint CreateBreakawayFromJob = 0x01000000;
    private const uint DetachedFlags = DetachedProcess | CreateNewProcessGroup;
    private const int ErrorAccessDenied = 5;

    // CreateProcessW may modify its command line. The first token is the
    // quoted absolute path of the updater selected for this installation.
    internal static StringBuilder CommandLine(ProcessStartInfo updater)
    {
        var command = new StringBuilder(InjectorHandoff.Quote(updater.FileName));
        if (!string.IsNullOrWhiteSpace(updater.Arguments))
            command.Append(' ').Append(updater.Arguments);
        return command;
    }

    internal static SafeProcessHandle LaunchDetached(ProcessStartInfo updater)
    {
        string? directory = string.IsNullOrWhiteSpace(updater.WorkingDirectory) ? null : updater.WorkingDirectory;
        var info = CreateWithJobFallback(flags =>
        {
            SessionLog.Current?.Write($"Launcher updater Wine CreateProcessW: {updater.FileName}; flags=0x{flags:X8}; launcherInJob={JobStatus(GetCurrentProcess())}");
            // CreateProcessW can modify the buffer even when it fails.
            return Win32Process.Create(null, CommandLine(updater), flags, 0, directory);
        });
        Win32Process.CloseHandle(info.Thread);
        // Keep the exact handle for early-exit diagnostics until the ready
        // handshake completes. Closing it does not stop the updater.
        var process = new SafeProcessHandle(info.Process, ownsHandle: true);
        SessionLog.Current?.Write($"Launcher updater Wine CreateProcessW succeeded: updaterPid={info.ProcessId}; updaterInJob={JobStatus(info.Process)}");
        return process;
    }

    internal static Win32Process.ProcessInfo CreateWithJobFallback(Func<uint,Win32Process.ProcessInfo> create)
    {
        try { return create(DetachedFlags | CreateBreakawayFromJob); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorAccessDenied)
        {
            // A job can forbid breakaway. Respect its policy on the retry.
            // This catch only covers process creation, never a started updater.
            SessionLog.Current?.Write("Wine CreateProcessW with CREATE_BREAKAWAY_FROM_JOB returned access denied (Win32=5). Retrying once without breakaway.");
            return create(DetachedFlags);
        }
    }

    // Windows job membership is only a diagnostic. It cannot tell us whether
    // the surrounding Linux session will stay alive after the launcher exits.
    private static string JobStatus(nint process)
    {
        try { return IsProcessInJob(process, 0, out bool inJob) ? inJob.ToString() : $"unknown (Win32={Marshal.GetLastWin32Error()})"; }
        catch (EntryPointNotFoundException) { return "unavailable"; }
    }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(nint process, nint job, out bool inJob);

    [DllImport("kernel32",CharSet=CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)] private static extern nint GetProcAddress(nint module,string name);
}
