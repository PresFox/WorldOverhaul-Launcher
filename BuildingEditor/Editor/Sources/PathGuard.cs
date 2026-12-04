namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>
/// Resolves a caller-supplied relative path inside a root, refusing rooted paths, escapes and
/// anything reached through a reparse point. Mirrors GuiInjector's Configuration.Within so the
/// editor cannot read outside the media tree it was pointed at.
/// </summary>
public static class PathGuard
{
    public static string Within(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("Expected a relative path: " + relative);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)) throw new InvalidDataException($"The path \"{relative}\" escapes its root \"{root}\".");
        // A path inside the textual root must not traverse a junction/symlink outside it.
        for (var part = new DirectoryInfo(Path.GetDirectoryName(full)!); part != null; part = part.Parent)
        {
            if (part.Exists && (part.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked directories are not supported: " + part.FullName);
        }
        if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked files are not supported: " + full);
        return full;
    }
}
