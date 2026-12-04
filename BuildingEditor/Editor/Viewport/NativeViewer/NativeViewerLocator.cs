namespace WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

/// <summary>Finds the shared helper without requiring a launcher process or copying game assets.</summary>
public static class NativeViewerLocator
{
    public const string EnvironmentVariable = "WO_NATIVE_VIEWER";
    public const string FileName = "WorldOverhaul.NativeViewer.exe";

    public static string Resolve(string gameRoot, string? executable = null)
    {
        string? requested = executable ?? Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            string fullPath = Path.GetFullPath(requested);
            if (File.Exists(fullPath)) return fullPath;
            throw new FileNotFoundException("The explicitly selected native viewer helper does not exist.", fullPath);
        }
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "include", FileName),
            Path.Combine(AppContext.BaseDirectory, FileName),
            Path.Combine(Path.GetFullPath(gameRoot), "WorldOverhaul", "include", FileName)
        ];
        foreach (string candidate in candidates)
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        throw new FileNotFoundException(
            "Native viewer helper not found. Build the standalone editor with BuildingEditor/build.ps1, " +
            "or select a built helper with --native-viewer (standalone) or WO_NATIVE_VIEWER. Searched: " +
            string.Join("; ", candidates));
    }
}
