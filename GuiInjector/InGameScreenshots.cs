namespace WorldOverhaul.Injector;

internal static class InGameScreenshots
{
    internal const int MaxSessionIdLength = 128;
    internal static string EnsureDirectory(string gameRoot)
    {
        string directory = Configuration.Within(gameRoot,"WorldOverhaul/screenshots");
        Directory.CreateDirectory(directory);
        return directory;
    }

    internal static bool IsFilename(string name) => !string.IsNullOrWhiteSpace(name) && name is not "." and not ".." &&
        name.Length <= 255 && !name.EndsWith('.') && !name.EndsWith(' ') &&
        !name.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c));

    internal static bool IsSessionId(string value) => IsFilename(value) && value.Length <= MaxSessionIdLength;

    internal static string ResolveReportFile(string gameRoot, string sessionId, string name)
    {
        if (!IsSessionId(sessionId)) throw new InvalidDataException("Invalid report session folder name.");
        if (!IsFilename(name)) throw new InvalidDataException("Expected an attachment filename inside the report session.");
        return Configuration.Within(gameRoot, Path.Combine("WorldOverhaul", "reports", sessionId, name));
    }

    internal static string Resolve(string gameRoot,string name)
    {
        if (!IsFilename(name)) throw new InvalidDataException("Screenshot references must be filenames from the game's screenshots folder.");
        return Configuration.Within(EnsureDirectory(gameRoot),name);
    }
}
