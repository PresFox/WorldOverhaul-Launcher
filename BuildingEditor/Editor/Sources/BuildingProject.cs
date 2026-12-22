using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>Source is the catalogue identity. The session, importers and graph editor see only Working.</summary>
internal sealed class BuildingProject : IDisposable
{
    readonly BuildingWorkspace? workspace;
    readonly byte[]? originalDefinition;
    public BuildingLocation Source { get; private set; }
    public BuildingLocation Working { get; }
    public bool CanChange => workspace != null;
    public bool CopyOnly => Source.Source is BuildingSource.Native or BuildingSource.Workshop;

    BuildingProject(BuildingLocation source, BuildingWorkspace? workspace, byte[]? originalDefinition = null)
    {
        Source = source;
        this.workspace = workspace;
        this.originalDefinition = originalDefinition;
        Working = workspace == null ? source : InFolder(source, workspace.Folder) with
        {
            Name = source.IsNew || source.Source == BuildingSource.Native ? source.Name : Path.GetFileName(source.Folder),
            IsWorkingCopy = true,
        };
    }

    static BuildingLocation InFolder(BuildingLocation source, string folder) =>
        new(BuildingSource.Editor, Path.GetFileName(folder), "", folder,
            Path.Combine(folder, "building.ini"), Path.Combine(folder, "renderconfig.ini"), null,
            source.MediaRoot, source.WorkshopRoot, true, true, 0, null);

    public static BuildingProject Open(BuildingLocation source)
    {
        if (!source.Writable && source.Source is not (BuildingSource.Native or BuildingSource.Workshop))
            return new(source, null);
        if (!source.IsNew && source.Source is BuildingSource.Editor or BuildingSource.Wip)
            return new(source, BuildingWorkspace.Create(source));

        var workspace = BuildingWorkspace.CreateEmpty(source.MediaRoot);
        try
        {
            if (source.IsNew)
            {
                var draft = InFolder(source, workspace.Folder) with { IsNew = true };
                BuildingStore.StageDraft(draft, BuildingText.FromString(BuildingStore.BlankDefinition));
                return new(source, workspace);
            }
            if (new FileInfo(source.IniPath).Length > BuildingStore.MaxIniBytes)
                throw new InvalidDataException("This building definition exceeds the editor size limit.");
            var original = File.ReadAllBytes(source.IniPath);
            BuildingPackage.Copy(source, workspace.Folder);
            LegacySidecarSave.Verify(source.IniPath, original);
            return new(source, workspace, original);
        }
        catch { workspace.Dispose(); throw; }
    }

    public void DisableOriginal()
    {
        if (!CopyOnly || originalDefinition == null) throw new InvalidOperationException("No original selected.");
        BuildingSaveIdentity.DisableOriginal(Source, originalDefinition);
    }

    // Both persistent locations are siblings of the private .drafts directory.
    // Nothing goes into the game's search path until the complete directory is ready.
    static string Destination(string media, string id, bool draft) =>
        PathGuard.Within(media, Path.Combine("buildingeditor", draft ? "drafts" : "userbuildings", id));

    // Keep an unsuccessful save from changing what Reset model or the next save will use.
    public T WithStagedModel<T>(string modelPath, byte[] bytes, Func<T> publish)
    {
        if (workspace == null) throw new IOException("No editable building is open.");
        string path = PathGuard.Within(Working.Folder, Path.GetRelativePath(Working.Folder, modelPath));
        string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
        File.Copy(path, backup);
        T result;
        try
        {
            AtomicFile.Save(path, bytes, null);
            result = publish();
        }
        catch
        {
            File.Move(backup, path, overwrite: true);
            throw;
        }
        // Backup files are private and excluded from publication.
        try { File.Delete(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EditorLog.WriteException("Cleaning up the staged model", ex);
        }
        return result;
    }

    public void SaveInPlace(bool incomplete)
    {
        if (workspace == null || CopyOnly || Source.IsNew) throw new IOException("Use Save as to create a local building.");
        if (!Source.IsDraft && incomplete)
            throw new InvalidDataException("This building is incomplete. Use Save as to keep a draft without replacing the playable building.");
        string? promote = Source.IsDraft && !incomplete && !BuildingPackage.MissingDependencies(Working)
            ? Destination(Source.MediaRoot, Path.GetFileName(Source.Folder), false) : null;
        if (promote != null)
        {
            if (Directory.Exists(promote) || File.Exists(promote))
                throw new IOException("The local building folder already exists. Use Save as to choose another name.");
            Directory.CreateDirectory(Path.GetDirectoryName(promote)!);
        }
        workspace.Commit();
        if (promote != null)
        {
            var saved = InFolder(Source, promote);
            Directory.Move(Source.Folder, promote);
            workspace.FollowMove(saved);
            Source = saved;
        }
        Source = BuildingNames.ReadIdentity(Source);
    }

    public T PublishCopy<T>(string name, bool incomplete, Func<BuildingProject, T> prepare, out string? missingAsset)
    {
        using var staging = BuildingWorkspace.CreateEmpty(Source.MediaRoot);
        missingAsset = BuildingPackage.Copy(Working, staging.Folder);
        if (missingAsset != null) incomplete = true;
        var package = InFolder(Source, staging.Folder);
        BuildingSaveIdentity.SetName(package.IniPath, name, CopyOnly);
        int first = Random.Shared.Next(9000);
        for (int attempt = 0; attempt < 9000; attempt++)
        {
            string id = $"{1000 + (first + attempt) % 9000}_{name}";
            string target = Destination(Source.MediaRoot, id, incomplete);
            string alternate = Destination(Source.MediaRoot, id, !incomplete);
            if (Directory.Exists(target) || File.Exists(target) || Directory.Exists(alternate) || File.Exists(alternate)) continue;
            BuildingSaveIdentity.NameGraph(package.IniPath, id);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var saved = BuildingNames.ReadIdentity(InFolder(Source, target), package.IniPath) with { LiteralName = name };
            // Read the exact result into a new private session before publishing it.
            var copy = new BuildingProject(saved, BuildingWorkspace.Create(package));
            try
            {
                T ready = prepare(copy);
                try { Directory.Move(staging.Folder, target); }
                catch (IOException) when (Directory.Exists(target) || File.Exists(target))
                {
                    copy.Dispose();
                    continue;
                }
                copy.workspace!.FollowMove(saved);
                return ready;
            }
            catch { copy.Dispose(); throw; }
        }
        throw new IOException("All four-digit numbers for this name are taken. Choose a different name.");
    }

    public void Dispose() => workspace?.Dispose();
}
