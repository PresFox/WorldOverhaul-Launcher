using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WorldOverhaul.Injector;

internal static class InstallationPaths
{
    // Resolve only externally selected installation/Steam roots, before deriving
    // managed paths from them. Configuration.Within still rejects linked files
    // and directories inside those roots. Path.GetFullPath alone keeps aliases
    // such as an old Steam directory junction after moving to another drive.
    internal static string ResolveDirectory(string path)
    {
        string full = Path.GetFullPath(path);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException("Installation directory not found: " + full);
        if (!OperatingSystem.IsWindows()) return ResolvePortable(full, 0);

        using var handle = CreateFileW(full, 0, FileShare.Read | FileShare.Write | FileShare.Delete,
            0, FileMode.Open, 0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */, 0);
        if (handle.IsInvalid) throw PathError(full);
        var buffer = new StringBuilder(512);
        uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder(checked((int)length + 1));
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0 || length >= buffer.Capacity) throw PathError(full);
        string resolved = buffer.ToString();
        if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) resolved = @"\\" + resolved[8..];
        else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal)) resolved = resolved[4..];
        return Path.TrimEndingDirectorySeparator(resolved);
    }

    private static string ResolvePortable(string path, int depth)
    {
        if (depth > 40) throw new IOException("Too many linked installation directories: " + path);
        var directory = new DirectoryInfo(path);
        if (directory.Parent == null) return directory.FullName;
        string parent = ResolvePortable(directory.Parent.FullName, depth + 1);
        directory = new DirectoryInfo(Path.Combine(parent, directory.Name));
        var target = directory.ResolveLinkTarget(true);
        return target == null ? directory.FullName : ResolvePortable(target.FullName, depth + 1);
    }

    private static IOException PathError(string path) =>
        new("Cannot resolve installation directory: " + path, new Win32Exception(Marshal.GetLastWin32Error()));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        FileMode creation, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);
}
