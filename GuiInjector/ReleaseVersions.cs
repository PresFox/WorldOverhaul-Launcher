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

    // Only the injector and the Loader are shipped/self-updated files. A legacy
    // feed's workshopManager record is still parsed for compatibility, but the
    // standalone DLL is retired and no longer compared or reported here.
    internal static List<string> Newer(InjectorVersionInfo feed, string? injector, string? loader)
    {
        var updates = new List<string>();
        void Check(string label,string? installed,string published) {
            // A missing/unversioned file is an installation issue, not evidence of an older release.
            if (installed is null) return;
            try { if (Parse(published) > Parse(installed)) updates.Add($"{label}: {installed} → {published}"); }
            catch (InvalidDataException) { /* Legacy non-numeric versions cannot be ordered. */ }
        }
        Check("Injector",injector,feed.Version);
        if (feed.Loader is { } l) Check("Loader",loader,l.Version);
        return updates;
    }
}
