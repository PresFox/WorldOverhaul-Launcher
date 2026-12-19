using System.Text.Json;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>The four places the Open dialog lists buildings from.</summary>
public enum BuildingSource { Editor, Wip, Native, Workshop }

/// <summary>One building the dialog can open. Native locations carry a synthesised render config
/// (the buildingtypes.ini block) instead of a renderconfig.ini path; every other source points at
/// the object folder.</summary>
public sealed record BuildingLocation(
    BuildingSource Source, string Name, string Detail, string Folder, string IniPath, string? RenderConfigPath,
    IReadOnlyList<string>? RenderConfigLines, string MediaRoot, string? WorkshopRoot, bool Writable, bool Openable, double Modified, string? Disabled)
{
    /// <summary>A new document that has not yet been saved to the editor's building catalogue.</summary>
    public bool IsNew { get; internal init; }
    internal bool IsWorkingCopy { get; init; }
    internal bool IsDraft => Source == BuildingSource.Editor && !IsNew &&
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(Folder)),
            Path.GetFullPath(Path.Combine(MediaRoot, "buildingeditor", "drafts")), StringComparison.OrdinalIgnoreCase);
    internal string InternalName { get; init; } = Source == BuildingSource.Native ? Name : Path.GetFileName(Folder);
    internal int? NameId { get; init; }
    internal string? LiteralName { get; init; }
    internal string[] Translations { get; init; } = [];
    internal string[] BuildingTypes { get; init; } = [];
    internal bool IsWorldOverhaul { get; init; }
    internal string Classification { get; init; } = "";
    public string DisplayName => LiteralName ?? Translations.FirstOrDefault() ?? Name;
    // Installed DLC packages can refer to materials shared with sibling buildings.
    internal string? DlcBuildingMaterialRoot { get; init; }
}

/// <summary>One page of <see cref="BuildingSources.List"/>: the entries, the total after search,
/// and the offset/limit the slice came from.</summary>
public sealed record BuildingPage(IReadOnlyList<BuildingLocation> Entries, int Total, int Offset, int Limit)
{
    internal IReadOnlyList<string> Types { get; init; } = [];
}

/// <summary>The web tool's natural order: lower-cased, split on digit runs (kept as numbers), so
/// "b2" sorts before "b10" and case does not matter. Equal keys keep their input order.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;
        var a = BuildingSources.NaturalKey(x).ToList();
        var b = BuildingSources.NaturalKey(y).ToList();
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            int c = ComparePart(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Count.CompareTo(b.Count);
    }

    static int ComparePart(object x, object y)
    {
        if (x is long xi && y is long yi) return xi.CompareTo(yi);
        if (x is string xs && y is string ys) return string.CompareOrdinal(xs, ys);
        return x is long ? -1 : 1;   // numbers sort before text in the mixed case Python would reject
    }
}

/// <summary>
/// One catalogue per editor session. Each source builds independently. A cancelled
/// query leaves its index available to the next query, page or browser window.
/// </summary>
public sealed class BuildingSources
{
    const int PageLimitDefault = 60;
    const int PageLimitMax = 500;

    static readonly Regex TypeRegex = new(@"^\$TYPE\s+(\S+)", RegexOptions.Compiled);
    static readonly Regex ModelRegex = new(@"^MODEL\s+(\S+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    readonly string _gameRoot;
    readonly string _mediaRoot;
    internal BuildingNames Names { get; }
    readonly string _workshopCachePath;
    readonly string? _workshopContentRoot;
    readonly Func<IReadOnlyList<WorkshopInventoryItem>?>? _workshopItems;
    readonly object _lock = new();
    readonly Dictionary<BuildingSource, ((double, double) Signature, Lazy<BuildingSearchIndex> Index)> _cache = new();
    int _warming;

    public BuildingSources(string gameRoot, string? workshopCachePath = null, string? workshopContentRoot = null)
        : this(new EditorEnvironment(gameRoot, null, null, workshopCachePath), workshopContentRoot)
    {
    }

    public BuildingSources(EditorEnvironment environment, string? workshopContentRoot = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrEmpty(environment.GameRoot);
        _gameRoot = Path.GetFullPath(environment.GameRoot);
        _mediaRoot = GameRoot.MediaRoot(_gameRoot);
        Names = new BuildingNames(_gameRoot);
        _workshopCachePath = environment.WorkshopCachePath ?? Path.Combine(_gameRoot, "WorldOverhaul", "cache", "gui_injector", "workshop_inventory.json");
        _workshopContentRoot = workshopContentRoot
            ?? (GameRoot.SteamAppsRoot(_gameRoot) is { } steamapps ? Path.Combine(steamapps, "workshop", "content", "784150") : null);
        _workshopItems = environment.WorkshopItems;
    }

    /// <summary>One page of a source: search runs over the sorted list, then the slice is taken.</summary>
    public BuildingPage List(BuildingSource source, string query, int offset, int limit = PageLimitDefault) =>
        List(source, query, offset, limit, Names.Defaults);

    internal BuildingPage List(BuildingSource source, string query, int offset, int limit, IReadOnlyList<string> languages,
        string? type = null, bool? worldOverhaul = null)
    {
        limit = Math.Clamp(limit, 1, PageLimitMax);
        offset = Math.Max(0, offset);
        return Index(source).Search(Names, languages, (query ?? "").Trim(), type, worldOverhaul, offset, limit);
    }

    public IReadOnlyList<BuildingLocation> All(BuildingSource source) => Index(source).Entries;

    internal void WarmUp()
    {
        if (Interlocked.Exchange(ref _warming, 1) != 0) return;
        // Do not block the local list on a potentially large Steam inventory.
        _ = Task.Run(() =>
        {
            foreach (var source in new[] { BuildingSource.Workshop, BuildingSource.Native, BuildingSource.Wip })
            {
                try { _ = Index(source); }
                catch (Exception ex) { EditorLog.WriteException($"Indexing {source} buildings", ex); }
            }
        });
    }

    /// <summary>The eyebrow/path texts under the four source buttons; workshop adds the cache state.</summary>
    public string SourceHint(BuildingSource source) => source switch
    {
        BuildingSource.Editor => "BUILDING EDITOR\nmedia_soviet / buildingeditor / userbuildings",
        BuildingSource.Wip => "WORKSHOP WIP\nmedia_soviet / workshop_wip",
        BuildingSource.Native => "NATIVE GAME\nmedia_soviet / buildings_types · models from buildings / buildingtypes.ini",
        BuildingSource.Workshop => "WORKSHOP\nsteamapps / workshop / content / 784150 · building items only"
            + (_workshopItems != null || File.Exists(_workshopCachePath) ? " · from the launcher's Steam list" : " · folder scan: refresh the launcher's Workshop page to use the Steam list"),
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    /// <summary>Drops all indexes so the next call rescans.</summary>
    public void Invalidate()
    {
        lock (_lock) _cache.Clear();
    }

    internal void Invalidate(BuildingSource source)
    {
        lock (_lock) _cache.Remove(source);
    }

    /// <summary>The web tool's natural key: the text lower-cased and split on digit runs, kept as
    /// numbers (so they compare by value, not lexicographically).</summary>
    public static IEnumerable<object> NaturalKey(string text)
    {
        var lower = (text ?? "").ToLowerInvariant();
        int start = 0;
        for (int i = 0; i < lower.Length; i++)
        {
            if (lower[i] is >= '0' and <= '9')
            {
                yield return lower[start..i];
                int j = i;
                while (j < lower.Length && lower[j] is >= '0' and <= '9') j++;
                string digits = lower[i..j];
                yield return long.TryParse(digits, out var n) ? (object)n : digits;
                start = j;
                i = j - 1;
            }
        }
        yield return lower[start..];
    }

    IReadOnlyList<BuildingLocation> ListEditor()
    {
        var entries = new List<BuildingLocation>();
        foreach (string collection in new[] { "userbuildings", "drafts" })
        {
            string root = Path.Combine(_mediaRoot, "buildingeditor", collection);
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.EnumerateDirectories(root))
            {
                double modified = Math.Max(Mtime(Path.Combine(folder, "building.ini"), false), Mtime(folder, true));
                entries.Add(FolderLocation(BuildingSource.Editor, folder, Path.GetFileName(folder),
                    collection == "drafts" ? "Draft · editor only" : "", modified));
            }
        }
        return SortByRecent(entries);
    }

    IReadOnlyList<BuildingLocation> ListWip()
    {
        string root = Path.Combine(_mediaRoot, "workshop_wip");
        var entries = new List<BuildingLocation>();
        if (!Directory.Exists(root)) return entries;
        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            var config = ReadWorkshopConfig(folder);
            double configMtime = config != null ? Mtime(Path.Combine(folder, "workshopconfig.ini"), false) : 0;
            if (config != null && config.Objects.Count > 0)
            {
                string title = !string.IsNullOrEmpty(config.ItemName) ? config.ItemName : Path.GetFileName(folder);
                foreach (string obj in config.Objects)
                {
                    string name = !string.IsNullOrEmpty(config.ItemName) && config.Objects.Count == 1 ? title : $"{title} / {obj}";
                    entries.Add(FolderLocation(BuildingSource.Wip, Path.Combine(folder, obj), name, $"{Path.GetFileName(folder)} / {obj}", configMtime));
                }
            }
            else
            {
                entries.Add(FolderLocation(BuildingSource.Wip, folder, Path.GetFileName(folder), config?.ItemName ?? "", Mtime(folder, true)));
            }
        }
        return SortByRecent(entries);
    }

    IReadOnlyList<BuildingLocation> ListNative()
    {
        string buildingTypes = Path.Combine(_mediaRoot, "buildings", "buildingtypes.ini");
        string typesDir = Path.Combine(_mediaRoot, "buildings_types");
        var blocks = ReadNativeCatalogue(buildingTypes);
        var entries = new List<BuildingLocation>();
        if (!Directory.Exists(typesDir)) return entries;
        foreach (string ini in Directory.EnumerateFiles(typesDir, "*.ini"))
        {
            string stem = Path.GetFileNameWithoutExtension(ini);
            var block = blocks.TryGetValue(stem.ToLowerInvariant(), out var b) ? b : null;
            string model = FirstModel(block);
            const string noBlock = "no $TYPE block in buildingtypes.ini";
            string? disabled = model.Length > 0 ? null : block == null ? noBlock : "no MODEL line in buildingtypes.ini";
            string detail = model.Length > 0 ? model : noBlock;
            var lines = new List<string> { $"# Generated by the Building Editor from media_soviet/buildings/buildingtypes.ini ($TYPE {stem}); it is not a file on disk." };
            if (block != null) lines.AddRange(block);
            entries.Add(ReadListing(new BuildingLocation(BuildingSource.Native, stem, detail, _mediaRoot, ini, null, lines,
                _mediaRoot, null, true, model.Length > 0, Mtime(ini, false), disabled)));
        }
        return SortByName(entries);
    }

    IReadOnlyList<BuildingLocation> ListWorkshop()
    {
        var entries = new List<BuildingLocation>();
        var inventory = ReadWorkshopCache();
        if (inventory != null)
        {
            foreach (var item in inventory)
            {
                if (!WorkshopInventory.IsInstalled(item.State)) continue;
                if (string.IsNullOrWhiteSpace(item.Folder) || !Directory.Exists(item.Folder)) continue;
                var config = ReadWorkshopConfig(item.Folder);
                if (config == null || !config.IsBuilding) continue;
                AddWorkshopEntries(entries, item.Folder, config);
            }
        }
        else if (_workshopContentRoot is { } root && Directory.Exists(root))
        {
            foreach (string folder in Directory.EnumerateDirectories(root))
            {
                var config = ReadWorkshopConfig(folder);
                if (config == null || !config.IsBuilding) continue;
                AddWorkshopEntries(entries, folder, config);
            }
        }
        return SortByName(entries);
    }

    void AddWorkshopEntries(List<BuildingLocation> entries, string folder, WorkshopConfig config)
    {
        double configMtime = Mtime(Path.Combine(folder, "workshopconfig.ini"), false);
        if (config.Objects.Count > 0)
        {
            string title = !string.IsNullOrEmpty(config.ItemName) ? config.ItemName : Path.GetFileName(folder);
            foreach (string obj in config.Objects)
            {
                string name = !string.IsNullOrEmpty(config.ItemName) && config.Objects.Count == 1 ? title : $"{title} / {obj}";
                entries.Add(FolderLocation(BuildingSource.Workshop, Path.Combine(folder, obj), name, $"{Path.GetFileName(folder)} / {obj}", configMtime));
            }
        }
        else
        {
            entries.Add(FolderLocation(BuildingSource.Workshop, folder, Path.GetFileName(folder), config.ItemName ?? "", Mtime(folder, true)));
        }
    }

    BuildingLocation FolderLocation(BuildingSource source, string folder, string name, string detail, double modified)
    {
        string renderConfigPath = Path.Combine(folder, "renderconfig.ini");
        bool writable = BuildingStore.TargetOf(folder, _gameRoot) == SaveTarget.Writable;
        // A writable folder with no renderconfig but exactly one model file (OBJ, glTF or GLB)
        // "converts on open": the load turns the model into the NMF/MTL/DDS set first, so it is
        // listed as openable and tagged.
        bool convertsOnOpen = !File.Exists(renderConfigPath) && writable && ModelConverter.SingleConvertibleModel(folder) != null;
        string iniPath = Path.Combine(folder, "building.ini");
        bool openable = File.Exists(renderConfigPath) || convertsOnOpen;
        string shownDetail = convertsOnOpen
            ? (string.IsNullOrEmpty(detail) ? "converts on open" : detail + " · converts on open")
            : detail;
        return ReadListing(new BuildingLocation(source, name, shownDetail, folder, iniPath, renderConfigPath, null,
            _mediaRoot, _workshopContentRoot, writable, openable, modified, openable ? null : "no renderconfig.ini"));
    }

    BuildingLocation ReadListing(BuildingLocation source)
    {
        // Graph discovery can itself read building.ini, so consult the saved marker first.
        if (BuildingEditorState.MarkedBuilding(_gameRoot, source) is { } marked) return marked;
        if (!source.Openable && BuildingStore.HasGraphForViewing(source.IniPath))
            source = source with
            {
                Openable = true, Disabled = null,
                Detail = source.Source == BuildingSource.Native ? "Vehicle graph" : source.Detail,
            };
        return BuildingNames.ReadIdentity(source);
    }

    static IReadOnlyList<BuildingLocation> SortByRecent(IEnumerable<BuildingLocation> e) =>
        e.OrderByDescending(x => x.Modified).ThenBy(x => x.Name, NaturalComparer.Instance).ToList();

    static IReadOnlyList<BuildingLocation> SortByName(IEnumerable<BuildingLocation> e) =>
        e.OrderBy(x => x.Name, NaturalComparer.Instance).ThenBy(x => x.Detail ?? "", NaturalComparer.Instance).ToList();

    BuildingSearchIndex Index(BuildingSource source)
    {
        var signature = source switch
        {
            BuildingSource.Editor => (Mtime(Path.Combine(_mediaRoot, "buildingeditor", "userbuildings"), true),
                Mtime(Path.Combine(_mediaRoot, "buildingeditor", "drafts"), true)),
            BuildingSource.Wip => (Mtime(Path.Combine(_mediaRoot, "workshop_wip"), true), 0d),
            BuildingSource.Native => NativeSignature(),
            BuildingSource.Workshop => WorkshopSignature(),
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
        Lazy<BuildingSearchIndex> index;
        lock (_lock)
        {
            if (_cache.TryGetValue(source, out var hit) && hit.Signature == signature) index = hit.Index;
            else
            {
                index = new(() => new BuildingSearchIndex(source, source switch
                {
                    BuildingSource.Editor => ListEditor(),
                    BuildingSource.Wip => ListWip(),
                    BuildingSource.Native => ListNative(),
                    BuildingSource.Workshop => ListWorkshop(),
                    _ => throw new ArgumentOutOfRangeException(nameof(source)),
                }));
                _cache[source] = (signature, index);
            }
        }
        try { return index.Value; }
        catch
        {
            lock (_lock)
                if (_cache.TryGetValue(source, out var failed) && failed.Index == index) _cache.Remove(source);
            throw;
        }
    }

    (double, double) NativeSignature() => (Mtime(Path.Combine(_mediaRoot, "buildings", "buildingtypes.ini"), false),
        Mtime(Path.Combine(_mediaRoot, "buildings_types"), true));

    (double, double) WorkshopSignature() => (Mtime(_workshopCachePath, false), Mtime(_workshopContentRoot ?? "", true));

    static double Mtime(string path, bool directory)
    {
        try
        {
            var dt = directory ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
            return (dt - DateTime.UnixEpoch).TotalSeconds;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }

    IReadOnlyList<WorkshopInventoryItem>? ReadWorkshopCache()
    {
        var provided = _workshopItems?.Invoke();
        if (provided != null) return provided;
        try { return WorkshopInventory.ReadCache(_workshopCachePath); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            EditorLog.Write($"workshop cache {_workshopCachePath}: {ex.Message}");
            return null;
        }
    }

    WorkshopConfig? ReadWorkshopConfig(string folder)
    {
        string path = Path.Combine(folder, "workshopconfig.ini");
        try { return WorkshopConfigParser.Read(path); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            EditorLog.Write($"{path}: {ex.Message}");
            return null;
        }
    }

    static Dictionary<string, List<string>> ReadNativeCatalogue(string path)
    {
        var blocks = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return blocks;
        List<string>? current = null;
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            var match = TypeRegex.Match(line);
            if (match.Success)
            {
                if (!blocks.TryGetValue(match.Groups[1].Value, out current))
                {
                    current = new List<string>();
                    blocks[match.Groups[1].Value] = current;
                }
                continue;
            }
            if (current == null) continue;
            if (line.Equals("END", StringComparison.OrdinalIgnoreCase)) { current = null; continue; }
            current.Add(line);
        }
        return blocks;
    }

    static string FirstModel(List<string>? block)
    {
        if (block == null) return "";
        foreach (string line in block)
        {
            var match = ModelRegex.Match(line);
            if (match.Success) return match.Groups[1].Value;
        }
        return "";
    }
}
