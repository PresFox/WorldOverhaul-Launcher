using System.Security.Cryptography;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>One editor session's private copy. Only Commit writes to the bound project.</summary>
internal sealed class BuildingWorkspace : IDisposable
{
    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    readonly string media;
    readonly string privatePath;
    BuildingLocation? original;
    Dictionary<string, string> snapshot = new(Paths);
    bool disposed;

    public string Folder { get; }

    BuildingWorkspace(string mediaRoot)
    {
        media = Path.GetFullPath(mediaRoot);
        privatePath = Path.Combine("buildingeditor", ".drafts", Guid.NewGuid().ToString("N"));
        Folder = PathGuard.Within(media, privatePath);
        RequireAbsent(Folder);
        Directory.CreateDirectory(Folder);
    }

    public static BuildingWorkspace CreateEmpty(string mediaRoot) => new(mediaRoot);

    public static BuildingWorkspace Create(BuildingLocation source)
    {
        var workspace = CreateEmpty(source.MediaRoot);
        try
        {
            string root = workspace.Project(source);
            workspace.snapshot = LegacySidecarSave.WithBuildingLock(source.IniPath, () => Scan(root, workspace.Folder));
            workspace.original = source;
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    // The snapshotted directory was moved intact. Never adopt changes made by a
    // different editor after publication as the baseline for our next commit.
    internal void FollowMove(BuildingLocation saved) => original = saved;

    string Project(BuildingLocation location)
    {
        if (!location.Writable || location.Source is not (BuildingSource.Editor or BuildingSource.Wip) ||
            !Paths.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(location.MediaRoot)), Path.TrimEndingDirectorySeparator(media)) ||
            location.Folder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).Contains(".."))
            throw new IOException("Choose a writable local project or Workshop WIP building.");

        string relative = Path.GetRelativePath(media, Path.TrimEndingDirectorySeparator(location.Folder));
        string root = PathGuard.Within(media, relative);
        RequireDirectory(root);
        string ini = PathGuard.Within(root, "building.ini");
        if (Paths.Equals(root, Folder) || !Paths.Equals(ini, Path.GetFullPath(location.IniPath)))
            throw new IOException("The building definition must belong to its own project folder.");

        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        if (parts.Length == 3 && Paths.Equals(parts[0], "buildingeditor") &&
            (Paths.Equals(parts[1], "userbuildings") || Paths.Equals(parts[1], "drafts") ||
             (Paths.Equals(parts[1], ".drafts") && Guid.TryParseExact(parts[2], "N", out _))))
            return root;
        if (parts.Length >= 2 && Paths.Equals(parts[0], "workshop_wip"))
        {
            // A standalone WIP building may live directly in its item. A multi-object
            // item is a shared container and must be opened one object at a time.
            if (parts.Length > 2 || (File.Exists(ini) &&
                WorkshopConfigParser.Read(PathGuard.Within(root, "workshopconfig.ini")) is not { Objects.Count: > 0 }))
                return root;
        }
        throw new IOException("Choose an individual building folder, not a shared directory: " + root);
    }

    static void RequireDirectory(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new IOException("Expected an unlinked building directory: " + path);
    }

    static void RequireAbsent(string path)
    {
        try { _ = File.GetAttributes(path); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        throw new IOException("A file or folder already exists at " + path);
    }

    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // Hash the actual copies. Large meshes and textures never have to fit in memory together.
    static Dictionary<string, string> Scan(string root, string? copyTo = null)
    {
        var files = new Dictionary<string, string>(Paths);
        Visit(root);
        return files;

        void Visit(string directory)
        {
            RequireDirectory(directory);
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked project files and folders are not supported: " + entry.FullName);
                if (entry.Extension.ToLowerInvariant() is ".tmp" or ".temp" or ".bak") continue;
                string relative = Path.GetRelativePath(root, entry.FullName);
                string? destination = copyTo == null ? null : PathGuard.Within(copyTo, relative);
                if (entry is DirectoryInfo)
                {
                    if (destination != null) Directory.CreateDirectory(destination);
                    Visit(entry.FullName);
                    continue;
                }
                if (destination != null)
                {
                    using var input = File.OpenRead(entry.FullName);
                    using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                    input.CopyTo(output);
                }
                files.Add(relative, Hash(destination ?? entry.FullName));
            }
        }
    }

    public void Commit()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var target = original ?? throw new InvalidOperationException("Save this building to a project folder first.");
        string root = Project(target);
        LegacySidecarSave.WithBuildingLock(target.IniPath, () =>
        {
            var current = Scan(PathGuard.Within(media, privatePath));
            // Check every original, even if a different asset was edited. Newly arrived
            // unrelated files are left alone and never silently adopted into the snapshot.
            foreach (var (relative, expected) in snapshot)
                Verify(PathGuard.Within(root, relative), expected);

            var changes = new List<Change>();
            foreach (var (relative, hash) in current)
            {
                snapshot.TryGetValue(relative, out string? before);
                if (before == hash) continue;
                string path = PathGuard.Within(root, relative);
                if (before == null) RequireAbsent(path);
                changes.Add(new Change(relative, path, before, hash));
            }
            // Publish assets before references. Removing a working copy file never
            // removes an original, including assets the new model no longer uses.
            var ordered = changes.OrderBy(c => Paths.Equals(c.Relative, "building.ini") ? 2 :
                Paths.Equals(c.Relative, "renderconfig.ini") ? 1 : 0).ToArray();
            Publish(root, ordered);
            foreach (var change in ordered) snapshot[change.Relative] = change.After;
            return true;
        });
    }

    sealed record Change(string Relative, string Path, string? Before, string After)
    {
        public string Temp { get; } = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        public string Backup { get; } = Path + "." + Guid.NewGuid().ToString("N") + ".bak";
    }

    static void Verify(string path, string expected)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || Hash(path) != expected)
            throw new IOException("The file changed on disk. Reload the building before saving: " + path);
    }

    void Publish(string root, Change[] changes)
    {
        int installed = 0;
        var staged = new List<string>();
        var created = new Stack<string>();
        try
        {
            foreach (var change in changes)
            {
                CreateParent(Path.GetDirectoryName(change.Path)!);
                using (var input = File.OpenRead(PathGuard.Within(Folder, change.Relative)))
                using (var output = new FileStream(change.Temp, FileMode.CreateNew, FileAccess.Write))
                {
                    staged.Add(change.Temp);
                    input.CopyTo(output);
                }
                Verify(change.Temp, change.After);
            }
            foreach (var change in changes)
            {
                string path = PathGuard.Within(root, change.Relative);
                if (change.Before == null)
                {
                    File.Move(change.Temp, path);
                    installed++;
                }
                else
                {
                    RequireAbsent(change.Backup);
                    File.Replace(change.Temp, path, change.Backup);
                    installed++;
                    // Catch another writer between preflight and the replacement.
                    Verify(change.Backup, change.Before);
                }
            }
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            while (installed > 0)
            {
                var change = changes[--installed];
                try
                {
                    string path = PathGuard.Within(root, change.Relative);
                    Verify(path, change.After);
                    if (change.Before == null) File.Delete(path);
                    else File.Replace(change.Backup, path, null);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count != 0)
                throw new IOException("Some files could not be restored. Keep the .bak files for recovery. " + failure.Message,
                    new AggregateException(new[] { failure }.Concat(errors)));
            throw;
        }
        finally
        {
            foreach (string temp in staged) Cleanup(() => File.Delete(temp));
            if (installed == 0)
                foreach (string folder in created) Cleanup(() => Directory.Delete(folder));
        }
        foreach (var change in changes)
            if (change.Before != null) Cleanup(() => File.Delete(change.Backup));

        void CreateParent(string path)
        {
            if (Directory.Exists(path)) { RequireDirectory(path); return; }
            if (Paths.Equals(path, root)) throw new DirectoryNotFoundException(root);
            CreateParent(Path.GetDirectoryName(path)!);
            Directory.CreateDirectory(path);
            created.Push(path);
        }
    }

    static void Cleanup(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EditorLog.WriteException("Cleaning up the building workspace", ex);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Cleanup(() =>
        {
            // Never use the bound project or a path supplied by the session for disposal.
            string owned = PathGuard.Within(media, privatePath);
            if (!Directory.Exists(owned)) return;
            RequireDirectory(owned);
            Directory.Delete(owned, recursive: true);
        });
    }
}
