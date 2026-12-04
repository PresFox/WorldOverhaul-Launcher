namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>Finds the game installation the editor reads buildings and textures from.</summary>
public static class GameRoot
{
    public const string Executable = "SOVIET64.exe";
    public const string MediaFolder = "media_soviet";

    /// <summary>
    /// Walks up from the executable's own folder, then checks the working directory.
    /// The App's bin folder sits inside the game tree, so a normal run finds the game without help.
    /// </summary>
    public static string Discover()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, Executable))) return dir.FullName;
        if (File.Exists(Path.Combine(Environment.CurrentDirectory, Executable))) return Environment.CurrentDirectory;
        throw new IOException($"Cannot find {Executable} above \"{AppContext.BaseDirectory}\" or in \"{Environment.CurrentDirectory}\". Pass --game-root followed by the installation directory.");
    }

    /// <summary>Discovery that reports failure as null; used by the self-test, which skips fixtures instead.</summary>
    public static string? TryDiscover()
    {
        try { return Discover(); }
        catch (IOException) { return null; }
    }

    public static string MediaRoot(string gameRoot) => Path.Combine(gameRoot, MediaFolder);

    /// <summary>The steamapps folder holding workshop content: the grandparent of the game root.</summary>
    public static string? SteamAppsRoot(string gameRoot)
    {
        var common = Directory.GetParent(Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return common?.Parent?.FullName;
    }
}
