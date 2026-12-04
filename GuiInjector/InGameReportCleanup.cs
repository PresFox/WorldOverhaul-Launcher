namespace WorldOverhaul.Injector;

internal sealed class InGameReportCleanup
{
    private readonly record struct Stamp(bool Directory, DateTime Created, DateTime Written, long Length);
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly string folder;
    private readonly Dictionary<string, Stamp> entries = new(PathComparer);
    private bool incomplete;

    private InGameReportCleanup(string folder) => this.folder = folder;

    internal static InGameReportCleanup Capture(string gameRoot, string sessionId)
    {
        if (!InGameScreenshots.IsSessionId(sessionId)) throw new InvalidDataException("Invalid report session folder name.");
        string folder = Configuration.Within(gameRoot, Path.Combine("WorldOverhaul", "reports", sessionId));
        var cleanup = new InGameReportCleanup(folder);
        var pending = new Stack<string>();
        cleanup.Attempt(() => {
            Stamp root = ReadStamp(folder);
            if (!root.Directory) throw new IOException("Expected a report session directory.");
            cleanup.entries.Add(folder, root);
            pending.Push(folder);
        });
        while (pending.TryPop(out string? directory))
        {
            cleanup.Attempt(() => {
                cleanup.CheckDirectory(directory);
                foreach (string child in Directory.EnumerateFileSystemEntries(directory))
                {
                    cleanup.Attempt(() => {
                        string path = cleanup.CheckedPath(child);
                        Stamp stamp = ReadStamp(path);
                        cleanup.entries.Add(path, stamp);
                        if (stamp.Directory) pending.Push(path);
                    });
                }
            });
        }
        return cleanup;
    }

    internal void IncludeGenerated(string filename)
    {
        if (!InGameScreenshots.IsFilename(filename)) throw new InvalidDataException("Expected a generated report filename.");
        Attempt(() => {
            string path = CheckedPath(Path.Combine(folder, filename));
            Stamp stamp = ReadStamp(path);
            if (stamp.Directory) throw new IOException("Expected a generated report file.");
            entries[path] = stamp;
        });
    }

    internal string? ClearConfirmed()
    {
        // Take the directory decisions before removing files: our own deletions will
        // change a directory's last-write time. Always use nonrecursive deletion.
        var directories = new List<string>();
        foreach (var (path, original) in entries)
        {
            if (original.Directory && !PathComparer.Equals(path, folder))
                Attempt(() => {
                    if (ReadStamp(CheckedPath(path)) == original) directories.Add(path);
                    else incomplete = true;
                });
        }
        foreach (var (path, original) in entries)
        {
            if (original.Directory) continue;
            Attempt(() => {
                if (ReadStamp(CheckedPath(path)) == original) File.Delete(path);
                else incomplete = true;
            });
        }
        foreach (string path in directories.OrderByDescending(p => p.Length))
            Attempt(() => {
                CheckedPath(path);
                CheckDirectory(path);
                Directory.Delete(path, recursive: false);
            });
        Attempt(() => {
            CheckDirectory(folder);
            if (Directory.EnumerateFileSystemEntries(folder).Any()) incomplete = true;
        });
        return incomplete ? "Some session files were kept because they changed or could not be safely removed." : null;
    }

    private string CheckedPath(string path)
    {
        string full = Configuration.Within(folder, Path.GetRelativePath(folder, path));
        for (string? parent = Path.GetDirectoryName(full); parent != null; parent = Path.GetDirectoryName(parent))
        {
            CheckDirectory(parent);
            if (PathComparer.Equals(parent, folder)) return full;
        }
        throw new IOException("The report entry is outside its session directory.");
    }

    private void CheckDirectory(string path)
    {
        // Configuration.Within excludes linked ancestors, including ancestors above
        // the session. ReadStamp also checks the final directory itself for a link.
        Configuration.Within(Path.GetDirectoryName(path)!, Path.GetFileName(path));
        Stamp current = ReadStamp(path);
        if (!entries.TryGetValue(path, out var original) || !current.Directory ||
            !original.Directory || original.Created != current.Created)
            throw new IOException("The report session directory changed during submission.");
    }

    private static Stamp ReadStamp(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked report entries are preserved.");
        if ((attributes & FileAttributes.Directory) != 0)
        {
            var directory = new DirectoryInfo(path);
            return new(true, directory.CreationTimeUtc, directory.LastWriteTimeUtc, 0);
        }
        var file = new FileInfo(path);
        return new(false, file.CreationTimeUtc, file.LastWriteTimeUtc, file.Length);
    }

    private void Attempt(Action action)
    {
        try { action(); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException or System.Security.SecurityException) { incomplete = true; }
    }
}
