using System.Diagnostics;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class ReleaseVersions
{
    internal static Version Parse(string value)
    {
        if (!Regex.IsMatch(value,@"\A[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") || !Version.TryParse(value,out var version))
            throw new InvalidDataException("Release versions must contain three or four numeric parts.");
        return new(version.Major,version.Minor,version.Build,Math.Max(0,version.Revision));
    }

    // The launcher payload, its branch feed entry and the updater receipt all use
    // the contract's x.y.z form. A fourth part would be silently dropped by the
    // three-part display and comparison, so it is rejected instead of truncated.
    internal static string ValidateInjectorVersion(string value)
    {
        if (!Regex.IsMatch(value,@"\A[0-9]+\.[0-9]+\.[0-9]+\z"))
            throw new InvalidDataException("Launcher versions must contain exactly three numeric parts (x.y.z).");
        return value;
    }

    internal static Version ParseInjector(string value) => Parse(ValidateInjectorVersion(value));

    // Inspect file resources without loading or executing the DLL.
    internal static string? ReadFile(string path)
    {
        try {
            if (!File.Exists(path)) return null;
            var info = FileVersionInfo.GetVersionInfo(path);
            if (string.IsNullOrWhiteSpace(info.FileVersion)) return null;
            return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return null; }
    }

    internal static List<string> Newer(InjectorVersionInfo feed, string? installed)
    {
        if (installed == null || feed.Version.Length == 0 || Parse(feed.Version) <= Parse(installed)) return [];
        return [$"Injector: {installed} → {feed.Version}"];
    }
}
