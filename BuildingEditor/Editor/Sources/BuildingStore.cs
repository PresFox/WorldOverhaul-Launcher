using System.Text;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>One texture a material asks for. A missing file is recorded, not thrown.</summary>
public sealed record TextureRef(string MaterialName, string DeclaredPath, string? ResolvedPath, string? Problem);

/// <summary>Everything the editor needs about one building folder.</summary>
public sealed record LoadedBuilding(
    string Folder,
    string IniPath,
    byte[] IniBytes,
    string IniText,
    RenderConfig RenderConfig,
    string ModelPath,
    string? MaterialPath,
    SceneModel Model,
    IReadOnlyList<MaterialDefinition> Materials,
    IReadOnlyList<TextureRef> Textures,
    BuildingLocation Location,
    bool Writable)
{
    public bool MissingMainModel { get; init; }
}

/// <summary>Write permission for folder-based packages. Stock definitions are opened by catalogue ID.</summary>
public enum SaveTarget { NativeReadOnly, Writable }

/// <summary>An underground model loaded from the building's $UNDERGROUND_MESH_WORKSHOP directive.</summary>
public sealed record UndergroundModel(SceneModel Model, Bounds3 Bounds, string NmfPath, string MtlPath);

/// <summary>Loads a building folder from disk: sources, then the model, then the textures.</summary>
public static partial class BuildingStore
{
    public const long MaxIniBytes = 8L * 1024 * 1024;
    public const long MaxModelFileBytes = 256L * 1024 * 1024;
    const string IniName = "building.ini";
    const string RenderConfigName = "renderconfig.ini";
    const string WorkshopPrefix = "workshop_subscribed/";
    const string WorkshopContentFolder = @"workshop\content\784150";

    public static LoadedBuilding Load(string folder, string gameRoot, Func<string, RgbaImage?>? decodeImage = null,
        Func<byte[], RgbaImage?>? decodeBytes = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        return Load(LocationOf(folder, gameRoot), decodeImage, decodeBytes);
    }

    /// <summary>Loads a building; <paramref name="decodeImage"/> and <paramref name="decodeBytes"/>
    /// are the converter's texture seams (an image file, an image embedded in a glTF) for a folder
    /// that converts on open.</summary>
    public static LoadedBuilding Load(BuildingLocation location, Func<string, RgbaImage?>? decodeImage = null,
        Func<byte[], RgbaImage?>? decodeBytes = null) =>
        Load(location, decodeImage, decodeBytes, allowMissingModel: false);

    internal static LoadedBuilding Load(BuildingLocation location, Func<string, RgbaImage?>? decodeImage,
        Func<byte[], RgbaImage?>? decodeBytes, bool allowMissingModel)
    {
        ArgumentNullException.ThrowIfNull(location);
        return EditorLog.Run($"building.load {location.Source} {location.Name}", () => LoadCore(location, decodeImage, decodeBytes, allowMissingModel));
    }

    /// <summary>The <see cref="BuildingLocation"/> a direct folder open becomes: a writable-or-not
    /// folder source whose model and material resolve against the folder itself.</summary>
    public static BuildingLocation LocationOf(string folder, string gameRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        string renderConfigPath = Path.Combine(folder, RenderConfigName);
        bool writable = TargetOf(folder, gameRoot) == SaveTarget.Writable;
        string iniPath = Path.Combine(folder, IniName);
        bool openable = File.Exists(renderConfigPath) || (writable && ModelConverter.SingleConvertibleModel(folder) != null)
            || HasGraphForViewing(iniPath);
        return new BuildingLocation(BuildingSource.Wip, Path.GetFileName(folder), "", folder, iniPath,
            renderConfigPath, null, MediaRoot(folder, gameRoot), WorkshopRootOrNull(gameRoot),
            writable, openable, 0, openable ? null : "no renderconfig.ini")
        {
            DlcBuildingMaterialRoot = writable ? null : DlcBuildingRoot(folder, gameRoot)
        };
    }

    static string? DlcBuildingRoot(string folder, string gameRoot)
    {
        string media = Path.GetFullPath(GameRoot.MediaRoot(gameRoot));
        var parts = Path.GetRelativePath(media, Path.GetFullPath(folder)).Split(Path.DirectorySeparatorChar);
        if (parts.Length != 3 || !parts[1].Equals("buildings", StringComparison.OrdinalIgnoreCase)
            || !Regex.IsMatch(parts[0], @"\A(?:cwc|dlc[0-9]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return null;
        return Path.Combine(media, parts[0], parts[1]);
    }

    // The chooser only discovers filenames. The editor validates the graph before allowing
    // a missing model on load; a problem in one package must not interrupt a catalogue listing.
    internal static bool HasGraphForViewing(string iniPath)
    {
        if (!File.Exists(iniPath)) return false;
        try { return BuildingGraphSidecar.FindLegacy(iniPath) != null || BuildingGraphSidecar.FindEnhanced(iniPath) != null; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    static LoadedBuilding LoadCore(BuildingLocation location, Func<string, RgbaImage?>? decodeImage,
        Func<byte[], RgbaImage?>? decodeBytes, bool allowMissingModel)
    {
        string folder = location.Folder;
        if (location.IsNew && (!Directory.Exists(folder) || (!File.Exists(location.IniPath) && IsGraphOnlyDraft(location))))
            return WithoutModel(location, RenderConfig.Empty, Encoding.UTF8.GetBytes(BlankDefinition), BlankDefinition);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The building folder does not exist: " + folder);

        // A writable folder with no renderconfig but exactly one model file (OBJ, glTF or GLB)
        // converts on open: the model becomes the NMF/MTL/DDS set (and a renderconfig.ini pointing
        // at them) before the load. Convert dispatches by extension.
        if (location.Source != BuildingSource.Native && location.Writable && !File.Exists(location.RenderConfigPath ?? Path.Combine(folder, RenderConfigName))
            && ModelConverter.SingleConvertibleModel(folder) is { } convertible)
            ModelConverter.Convert(convertible, folder, location.MediaRoot, decodeImage: decodeImage, decodeBytes: decodeBytes);

        string iniPath = location.IniPath;
        if (!File.Exists(iniPath)) throw new FileNotFoundException($"The building folder is missing its {Path.GetFileName(iniPath)}: {iniPath}", iniPath);
        var iniBytes = File.ReadAllBytes(iniPath);
        if (iniBytes.LongLength > MaxIniBytes) throw new InvalidDataException($"{iniPath}: {Path.GetFileName(iniPath)} is {iniBytes.LongLength} bytes, above the {MaxIniBytes / (1024 * 1024)} MiB limit.");
        string iniText = DecodeText(iniBytes, iniPath);

        RenderConfig renderConfig;
        if (location.RenderConfigLines is { } lines)
        {
            renderConfig = RenderConfigParser.FromLines(lines);
        }
        else
        {
            string renderPath = location.RenderConfigPath ?? Path.Combine(folder, RenderConfigName);
            renderConfig = RenderConfig.Empty;
            if (File.Exists(renderPath))
            {
                var renderBytes = File.ReadAllBytes(renderPath);
                if (renderBytes.LongLength > MaxIniBytes) throw new InvalidDataException($"{renderPath}: the render config is {renderBytes.LongLength} bytes, above the {MaxIniBytes / (1024 * 1024)} MiB limit.");
                renderConfig = RenderConfigParser.Parse(DecodeText(renderBytes, renderPath));
            }
        }

        // Native MODEL/MATERIAL paths are relative to the media root (the synthesised
        // buildingtypes block); every other source resolves them against the building folder.
        if (renderConfig.Model == null && renderConfig.Material == null && renderConfig.Lines.Contains(NoModelMarker))
            return WithoutModel(location, renderConfig, iniBytes, iniText);
        string modelRoot = location.Source == BuildingSource.Native ? location.MediaRoot : folder;
        string? declaredMaterial = renderConfig.Material is { Length: > 0 } material ? material : null;
        string? materialPath;
        if (declaredMaterial == null) materialPath = OptionalSingleSibling(folder, "*.mtl");
        else if (location.DlcBuildingMaterialRoot is { } shared)
        {
            string package = new DirectoryInfo(folder).Name;
            _ = PathGuard.Within(shared, Path.Combine(package, RenderConfigName));
            materialPath = PathGuard.Within(shared, Path.Combine(package, declaredMaterial));
        }
        else materialPath = PathGuard.Within(modelRoot, declaredMaterial);
        // A declared material that is not there is a fact about the building, not a crash: the
        // model still loads, and the line below is what tells the user why it has no materials.
        if (declaredMaterial != null && !File.Exists(materialPath))
            EditorLog.Write($"{(location.RenderConfigPath ?? iniPath)}: MATERIAL {declaredMaterial} not found at {materialPath}; no materials loaded");

        // A missing catalogue MODEL entry is normally a disabled native building. Its media
        // folder is shared, so an arbitrary NMF from there cannot identify this building.
        string? modelPath = renderConfig.Model is { Length: > 0 } declaredModel
            ? PathGuard.Within(modelRoot, declaredModel)
            : location.Source == BuildingSource.Native && allowMissingModel ? null : SingleSiblingModel(folder);
        if (allowMissingModel && (modelPath == null || IsMissingModelFile(modelPath)))
            return WithoutModel(location.Source == BuildingSource.Native ? location : location with { Writable = false },
                renderConfig, iniBytes, iniText) with { MissingMainModel = true };
        if (modelPath == null)
            throw new FileNotFoundException($"The building folder {folder} has no model and no renderconfig.ini path for one.");
        var model = NmfReader.Read(modelPath);
        IReadOnlyList<MaterialDefinition> materials = materialPath != null && File.Exists(materialPath)
            ? MtlMaterials.Parse(ReadText(materialPath))
            : Array.Empty<MaterialDefinition>();
        var textures = ResolveTextures(location.MediaRoot, location.WorkshopRoot, materialPath, materials);
        return new LoadedBuilding(folder, iniPath, iniBytes, iniText, renderConfig, modelPath, materialPath, model, materials, textures, location, location.Writable);
    }

    /// <summary>
    /// Writable when the folder sits under <c>media_soviet\workshop_wip</c>,
    /// <c>media_soviet\buildingeditor</c> or the Steam workshop content folder for the game
    /// (784150). A native catalogue entry grants access to one INI, never the entire media root.
    /// </summary>
    public static SaveTarget TargetOf(string folder, string gameRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        string full = Path.GetFullPath(folder);
        string mediaRoot = GameRoot.MediaRoot(gameRoot);
        if (Under(full, Path.Combine(mediaRoot, "workshop_wip"))) return SaveTarget.Writable;
        if (Under(full, Path.Combine(mediaRoot, "buildingeditor"))) return SaveTarget.Writable;
        if (GameRoot.SteamAppsRoot(gameRoot) is { } steamapps
            && Under(full, Path.Combine(steamapps, "workshop", "content", "784150"))) return SaveTarget.Writable;
        return SaveTarget.NativeReadOnly;
    }

    /// <summary>Saves the document back to the building's ini, refusing read-only folders and
    /// files changed since load, and returns the building with the new bytes and text.</summary>
    public static LoadedBuilding Save(LoadedBuilding building, BuildingText text, string gameRoot) =>
        Save(building, text, gameRoot, null);

    internal static LoadedBuilding Save(LoadedBuilding building, BuildingText text, string gameRoot, LegacySidecarSave? legacy)
    {
        ArgumentNullException.ThrowIfNull(building);
        ArgumentNullException.ThrowIfNull(text);
        if (!building.Writable)
            throw new IOException("This building is read-only.");
        return LegacySidecarSave.WithBuildingLock(building.IniPath, () =>
        {
            if (building.Location.IsNew) return SaveNew(building, text, gameRoot, legacy);
            if (building.Location.Source == BuildingSource.Native)
            {
                var file = PathGuard.Within(GameRoot.MediaRoot(gameRoot), Path.Combine("buildings_types", building.Location.Name + ".ini"));
                if (!file.Equals(Path.GetFullPath(building.IniPath), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The native building no longer matches the selected installation.");
                if (!File.Exists(file + ".bak")) File.Copy(file, file + ".bak");
            }
            var bytes = text.Encode();
            if (legacy == null) AtomicFile.Save(building.IniPath, bytes, building.IniBytes);
            else legacy.SavePair(building.IniPath, building.IniBytes, bytes);
            return building with { IniBytes = bytes, IniText = text.ToPlainText() };
        });
    }

    internal static string NativeImportFolder(BuildingLocation location) =>
        $"buildings/editor/{ModelConverter.SafeFileStem(location.Name)}/{Guid.NewGuid():N}";

    // Stock definitions have no private renderconfig.ini. Keep imported files separate from
    // shared stock models and update only the explicit MODEL/MATERIAL of this building.
    internal static BuildingLocation ReplaceNativeModel(BuildingLocation location, ModelImportFiles imported, string? materialPath)
    {
        string path = PathGuard.Within(location.MediaRoot, "buildings/buildingtypes.ini");
        var original = File.ReadAllBytes(path);
        var text = BuildingText.Decode(original);
        var lines = text.Lines.ToList();
        int first = -1, last = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i].Text.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("$TYPE ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("$TYPE\t", StringComparison.OrdinalIgnoreCase))
            {
                if (first >= 0 && last < 0) throw new InvalidDataException("The selected native type has no END.");
                var fields = IniModel.Tokenize(line);
                if (fields.Count < 2 || !fields[1].Equals(location.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (first >= 0) throw new InvalidDataException("The native catalogue contains duplicate building IDs.");
                first = i;
            }
            else if (first >= 0 && last < 0 && line.Equals("END", StringComparison.OrdinalIgnoreCase)) last = i;
        }
        if (first < 0 || last < 0) throw new IOException("Cannot locate this building in buildingtypes.ini.");
        var block = lines.GetRange(first, last - first + 1);
        var current = RenderConfigParser.FromLines(block.Select(l => l.Text).ToArray());
        var expected = RenderConfigParser.FromLines(location.RenderConfigLines!);
        if (current.Model != expected.Model || current.Material != expected.Material)
            throw new IOException("The native model changed on disk. Reopen this building before replacing it.");
        using var staged = imported.WasConverted ? null : ReplacementModelImport.Stage(imported.ModelPath, materialPath);
        var files = staged ?? imported;
        string subfolder = NativeImportFolder(location);
        string model = subfolder + "/" + Path.GetFileName(files.ModelPath);
        string material = subfolder + "/" + Path.GetFileName(files.MaterialPath);
        var updated = ModelConverter.RewriteRenderConfig(string.Concat(block.Select(l => l.Text + l.Ending)), model, material);
        var rewritten = BuildingText.FromString(updated);
        lines.RemoveRange(first, block.Count);
        lines.InsertRange(first, rewritten.Lines);
        string folder = Path.GetDirectoryName(PathGuard.Within(location.MediaRoot, model))!;
        files.CopyTo(folder);
        if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        AtomicFile.Save(path, text.WithLines(lines).Encode(), original);
        return location with { RenderConfigLines = rewritten.Texts, Detail = model };
    }

    /// <summary>Loads the building's underground model, or null with an explanation when there is
    /// none (also null and no error) or the file is missing, non-underground or unsupported.</summary>
    public static UndergroundModel? LoadUnderground(LoadedBuilding building, out string? error)
    {
        ArgumentNullException.ThrowIfNull(building);
        error = null;
        try
        {
            var references = UndergroundMesh.References(SplitLines(building.IniText));
            if (references.Count == 0) return null;
            if (references.Count > 1) { error = "Only one underground model is supported."; return null; }
            var reference = references[0];
            string nmfPath = PathGuard.Within(building.Folder, reference.NmfPath);
            if (!File.Exists(nmfPath)) { error = "Underground mesh file not found"; return null; }
            var model = NmfReader.Read(nmfPath);
            if (model.Meshes.Any(mesh => mesh.Positions.Any(p => p.Y > 0.0001f)))
            {
                error = "Mesh coordinates are not underground";
                return null;
            }
            string mtlPath = PathGuard.Within(building.Folder, reference.MtlPath);
            if (!File.Exists(mtlPath)) { error = "Underground material file not found"; return null; }
            var bounds = Bounds3.Empty;
            foreach (var mesh in model.Meshes) bounds = bounds.Union(mesh.Bounds);
            return new UndergroundModel(model, bounds, reference.NmfPath, reference.MtlPath);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Copies the NMF and MTL sources into the building folder (their basenames), refusing
    /// files over 256 MiB, sources already inside the folder, destinations that escape it, and,
    /// unless <paramref name="overwrite"/> is set, destinations that already exist, so an import
    /// can never silently replace the building's own model. Both files are checked before either
    /// is copied.</summary>
    public static (string NmfPath, string MtlPath) ImportModelFiles(string folder, string nmfSource, string mtlSource, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(nmfSource);
        ArgumentException.ThrowIfNullOrEmpty(mtlSource);
        var (nmfFrom, nmfTo) = CheckIn(folder, nmfSource, "NMF", overwrite);
        var (mtlFrom, mtlTo) = CheckIn(folder, mtlSource, "MTL", overwrite);
        File.Copy(nmfFrom, nmfTo, overwrite: true);
        File.Copy(mtlFrom, mtlTo, overwrite: true);
        return (nmfTo, mtlTo);
    }

    static (string Source, string Destination) CheckIn(string folder, string source, string what, bool overwrite)
    {
        if (!File.Exists(source)) throw new FileNotFoundException($"The {what} source does not exist: {source}", source);
        var info = new FileInfo(source);
        if (info.Length > MaxModelFileBytes) throw new InvalidDataException($"{source}: the {what} is {info.Length} bytes, above the {MaxModelFileBytes / (1024 * 1024)} MiB limit.");
        string folderFull = Path.GetFullPath(folder);
        string sourceFull = Path.GetFullPath(source);
        if (Under(sourceFull, folderFull)) throw new IOException($"The {what} is already inside the building folder: {source}");
        string destination = PathGuard.Within(folder, Path.GetFileName(source));
        if (!overwrite && File.Exists(destination))
            throw new IOException($"The building folder already holds {Path.GetFileName(source)}; confirm replacing it first.");
        return (sourceFull, destination);
    }

    static string[] SplitLines(string text) => Regex.Split(text, @"\r?\n");

    static bool Under(string full, string root)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.Equals(rootFull, comparison) || full.StartsWith(rootFull + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>The lines the placeholder window shows: one per mesh, then one per texture.</summary>
    public static IReadOnlyList<string> Summaries(LoadedBuilding building)
    {
        ArgumentNullException.ThrowIfNull(building);
        var lines = new List<string>();
        foreach (var mesh in building.Model.Meshes)
        {
            string material = mesh.Ranges.Length > 0
                ? building.Model.MaterialName(mesh.Ranges[0].MaterialIndex)
                : building.Model.MaterialName(0);
            lines.Add($"{mesh.Name}: {mesh.VertexCount} vertices, {mesh.TriangleCount} triangles, material {material}");
        }
        foreach (var texture in building.Textures)
            lines.Add(texture.ResolvedPath != null
                ? $"{texture.MaterialName}: texture {texture.ResolvedPath}"
                : $"{texture.MaterialName}: texture {texture.DeclaredPath} missing ({texture.Problem})");
        return lines;
    }

    static IReadOnlyList<TextureRef> ResolveTextures(string mediaRoot, string? workshopRoot, string? materialPath, IReadOnlyList<MaterialDefinition> materials)
    {
        var textures = new List<TextureRef>();
        string? materialFolder = materialPath != null ? Path.GetDirectoryName(Path.GetFullPath(materialPath)) : null;
        foreach (var material in materials)
        {
            if (material.DiffuseTexture is not { Length: > 0 } declared) continue;
            try
            {
                string resolved;
                if (material.DiffuseRelativeToMtl)
                {
                    if (materialFolder == null) throw new IOException($"The material {material.Name} asks for a texture relative to its own MTL file, but no MTL file was loaded.");
                    resolved = PathGuard.Within(materialFolder, declared);
                }
                else if (declared.StartsWith(WorkshopPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (workshopRoot == null) throw new IOException($"Cannot resolve workshop_subscribed textures: {declared}");
                    resolved = PathGuard.Within(workshopRoot, declared[WorkshopPrefix.Length..]);
                }
                else resolved = PathGuard.Within(mediaRoot, declared);
                textures.Add(File.Exists(resolved)
                    ? new TextureRef(material.Name, declared, resolved, null)
                    : new TextureRef(material.Name, declared, null, $"no file at {resolved}"));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
            {
                textures.Add(new TextureRef(material.Name, declared, null, ex.Message));
            }
        }
        return textures;
    }

    /// <summary>The nearest ancestor named media_soviet, or the game's own media folder.</summary>
    internal static string MediaRoot(string folder, string gameRoot)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(folder)); dir != null; dir = dir.Parent)
            if (dir.Name.Equals(GameRoot.MediaFolder, StringComparison.OrdinalIgnoreCase)) return dir.FullName;
        return GameRoot.MediaRoot(gameRoot);
    }

    static string? WorkshopRootOrNull(string gameRoot) =>
        GameRoot.SteamAppsRoot(gameRoot) is { } steamapps ? Path.Combine(steamapps, WorkshopContentFolder) : null;

    static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return DecodeText(bytes, path);
    }

    /// <summary>UTF-8 when the bytes are valid UTF-8, Latin-1 otherwise. A BOM is not part of the text.</summary>
    internal static string DecodeText(byte[] bytes, string path)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            EditorLog.Write($"{path}: the text is not valid UTF-8; decoded as Latin-1.");
            text = Encoding.Latin1.GetString(bytes);
        }
        return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
    }

    static bool IsMissingModelFile(string path)
    {
        try { _ = File.GetAttributes(path); }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        return false;
    }

    static string? SingleSiblingModel(string folder)
    {
        var matches = Directory.GetFiles(folder, "*.nmf");
        if (matches.Length > 1) throw new InvalidDataException($"The building folder {folder} has {matches.Length} *.nmf files; name the model in renderconfig.ini.");
        return matches.FirstOrDefault();
    }

    static string? OptionalSingleSibling(string folder, string pattern)
    {
        var matches = Directory.GetFiles(folder, pattern);
        return matches.Length == 1 ? matches[0] : null;
    }
}
