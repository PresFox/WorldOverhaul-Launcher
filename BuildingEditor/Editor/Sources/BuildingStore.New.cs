using System.Text;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Sources;

public static partial class BuildingStore
{
    const string NoModelMarker = "// WorldOverhaul Building Editor: no main model assigned";
    const string BlankRenderConfig = "$TYPE_WORKSHOP\r\n" + NoModelMarker + "\r\nEND\r\n";
    internal const string BlankDefinition = "end\r\n";

    /// <summary>Creates a new document identity. Its workspace is allocated when content is first written.</summary>
    public static BuildingLocation NewLocation(string gameRoot)
    {
        string media = Path.GetFullPath(GameRoot.MediaRoot(gameRoot));
        string folder = Path.Combine(media, "buildingeditor", ".drafts", Guid.NewGuid().ToString("N"));
        return new BuildingLocation(BuildingSource.Editor, "New building", "", folder, Path.Combine(folder, IniName),
            Path.Combine(folder, RenderConfigName), null, media, WorkshopRootOrNull(gameRoot), true, true, 0, null) { IsNew = true };
    }

    static LoadedBuilding WithoutModel(BuildingLocation location, RenderConfig config, byte[] bytes, string text)
    {
        var model = new SceneModel(NmfReader.FromObjSignature, [], [], Bounds3.Empty);
        return new(location.Folder, location.IniPath, bytes, text, config, "", null, model, [], [], location, location.Writable);
    }

    // Confirm the editor owns the entire draft before moving or removing it.
    static string DraftFolder(BuildingLocation location)
    {
        string root = Path.Combine(location.MediaRoot, "buildingeditor", ".drafts");
        string id = Path.GetFileName(location.Folder);
        string folder = PathGuard.Within(root, id);
        if (!location.IsNew || !Guid.TryParseExact(id, "N", out _)
            || !string.Equals(folder, Path.GetFullPath(location.Folder), StringComparison.OrdinalIgnoreCase))
            throw new IOException("This folder is not a new building's workspace.");
        _ = PathGuard.Within(folder, IniName); // Includes the draft directory itself in the reparse-point check.
        return folder;
    }

    internal static string EnsureDraftFolder(BuildingLocation location)
    {
        string folder = DraftFolder(location);
        Directory.CreateDirectory(folder);
        return folder;
    }

    static bool IsGraphOnlyDraft(BuildingLocation location)
    {
        string folder = DraftFolder(location);
        string xml = PathGuard.Within(folder, BuildingGraphSidecar.LegacyFileName);
        return File.Exists(xml) && Directory.EnumerateFileSystemEntries(folder).Take(2).Count() == 1;
    }

    /// <summary>Stages the current INI alongside a confirmed import. Nothing is added to the building catalogue.</summary>
    public static void StageDraft(BuildingLocation location, BuildingText text)
    {
        string folder = DraftFolder(location);
        AtomicFile.Save(Path.Combine(folder, IniName), text.Encode(), null);
        string config = PathGuard.Within(folder, RenderConfigName);
        if (!File.Exists(config)) AtomicFile.Save(config, Encoding.UTF8.GetBytes(BlankRenderConfig), null);
    }

    /// <summary>Releases this editor's provisional asset files after a confirmed discard.</summary>
    public static void DiscardDraft(BuildingLocation location)
    {
        if (!location.IsNew) return;
        string folder = DraftFolder(location);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static LoadedBuilding SaveNew(LoadedBuilding building, BuildingText text, string gameRoot, LegacySidecarSave? legacy)
    {
        var draft = building.Location;
        string media = Path.GetFullPath(GameRoot.MediaRoot(gameRoot));
        if (!string.Equals(media, draft.MediaRoot, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The draft belongs to another game installation.");
        if (legacy == null)
        {
            if (BuildingGraphSidecar.FindLegacy(draft.IniPath) != null)
                throw new IOException("A legacy routing file appeared in the draft. Reload the building before saving.");
            StageDraft(draft, text);
            return PublishDraft(draft, text, media, null);
        }

        string folder = DraftFolder(draft);
        string ini = PathGuard.Within(folder, IniName);
        string xml = PathGuard.Within(folder, Path.GetFileName(legacy.Path));
        string config = PathGuard.Within(folder, RenderConfigName);
        if (!string.Equals(xml, Path.GetFullPath(legacy.Path), StringComparison.OrdinalIgnoreCase) ||
            (legacy.Expected == null && !string.Equals(Path.GetFileName(xml), BuildingGraphSidecar.LegacyFileName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("A new routing file must use " + BuildingGraphSidecar.LegacyFileName + " in the building's own draft folder.");
        if (!string.Equals(BuildingGraphSidecar.FindLegacy(ini), legacy.Expected == null ? null : xml, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The draft's legacy graph changed on disk. Reload the building before saving.");
        LegacySidecarSave.Verify(xml, legacy.Expected);
        byte[]? oldIni = File.Exists(ini) ? File.ReadAllBytes(ini) : null;
        var iniBytes = text.Encode();
        if (oldIni != null && !oldIni.AsSpan().SequenceEqual(building.IniBytes) && !oldIni.AsSpan().SequenceEqual(iniBytes))
            throw new IOException("The draft definition changed on disk. Reload the building before saving.");
        bool newConfig = !File.Exists(config);
        byte[] configBytes = Encoding.UTF8.GetBytes(BlankRenderConfig);
        byte[]? installed = legacy.Expected;
        bool iniStaged = false, configStaged = false;
        try
        {
            EnsureDraftFolder(draft);
            LegacySidecarSave.StageFile(ini, oldIni, iniBytes);
            iniStaged = oldIni == null || !oldIni.AsSpan().SequenceEqual(iniBytes);
            if (newConfig)
            {
                LegacySidecarSave.StageFile(config, null, configBytes);
                configStaged = true;
            }
            return PublishDraft(draft, text, media, name =>
            {
                // A competing directory claim can change the final building identity between
                // attempts. The sidecar stays at its original path throughout publication.
                legacy.NameNewBuilding(name);
                legacy.StageInDraft(installed);
                installed = legacy.Bytes;
                LegacySidecarSave.Verify(ini, iniBytes);
                LegacySidecarSave.Verify(xml, installed);
                if (!string.Equals(BuildingGraphSidecar.FindLegacy(ini), xml, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The draft's legacy routing file changed before publication.");
            });
        }
        catch (Exception failure)
        {
            // Only our unpublished draft may need restoration. A successful directory
            // move is the single publication point for the INI, XML, and all assets.
            if (Directory.Exists(folder))
            {
                var errors = new List<Exception>();
                if (installed != null && (legacy.Expected == null || !installed.AsSpan().SequenceEqual(legacy.Expected)))
                    Restore(xml, installed, legacy.Expected);
                if (iniStaged) Restore(ini, iniBytes, oldIni);
                if (configStaged) Restore(config, configBytes, null);
                if (errors.Count != 0)
                    throw new IOException("The draft could not be published. Files changed during recovery. " + failure.Message,
                        new AggregateException(new[] { failure }.Concat(errors)));

                void Restore(string file, byte[] staged, byte[]? original)
                {
                    try
                    {
                        if (original != null) LegacySidecarSave.StageFile(file, staged, original);
                        else { LegacySidecarSave.Verify(file, staged); File.Delete(file); }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex); }
                }
            }
            throw;
        }
    }

    static LoadedBuilding PublishDraft(BuildingLocation draft, BuildingText text, string media, Action<string>? stageLegacy)
    {
        // Validate the complete package before publishing. The move commits all files together,
        // including any imported assets, and fails cleanly if another editor claimed the name.
        var prepared = Load(draft);
        string catalogue = Path.Combine(media, "buildingeditor", "userbuildings");
        Directory.CreateDirectory(catalogue);
        string stem = FolderName(text);
        for (int number = 1; ; number++)
        {
            string name = number == 1 ? stem : $"{stem} ({number})";
            string final = PathGuard.Within(catalogue, name);
            if (Directory.Exists(final) || File.Exists(final)) continue;
            stageLegacy?.Invoke(name);
            try { Directory.Move(draft.Folder, final); }
            catch (IOException) when (Directory.Exists(final) || File.Exists(final)) { continue; }
            var saved = draft with
            {
                IsNew = false, Name = name, Folder = final, IniPath = Path.Combine(final, IniName),
                RenderConfigPath = Path.Combine(final, RenderConfigName)
            };
            string? Relocate(string? path) => !string.IsNullOrEmpty(path) && Under(path, draft.Folder)
                ? Path.Combine(final, Path.GetRelativePath(draft.Folder, path)) : path;
            return prepared with
            {
                Location = saved, Folder = final, IniPath = saved.IniPath,
                ModelPath = Relocate(prepared.ModelPath)!, MaterialPath = Relocate(prepared.MaterialPath),
                Textures = prepared.Textures.Select(t => t with { ResolvedPath = Relocate(t.ResolvedPath) }).ToArray()
            };
        }
    }

    static string FolderName(BuildingText text)
    {
        var name = IniModel.Parse(text.Texts, null).FirstOrDefault(d => d.UpperName == "$NAME_STR")?.Args.FirstOrDefault();
        string raw = name?.Trim('"').Trim() ?? "";
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new string(raw.Select(c => invalid.Contains(c) ? '_' : c).Take(80).ToArray()).TrimEnd(' ', '.');
        if (safe.Length == 0) return "New building";
        if (char.IsHighSurrogate(safe[^1])) safe = safe[..^1];
        return Regex.IsMatch(safe, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            ? "_" + safe : safe;
    }
}
