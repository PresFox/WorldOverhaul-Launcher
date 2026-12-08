using System.Globalization;
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record InjectorSettings
{
    public Guid InjectorGuid { get; init; }
    public bool IsDev { get; init; }
    public bool LaunchDebug { get; init; }
    public ImmutableArray<string> DebuggerStartup { get; init; } = [];
    public bool AutoStart { get; init; }
    public bool DllAllowed { get; init; }
    public LauncherMode? UiMode { get; init; }
    public string Language { get; init; } = "en";
    public string ReleaseBranch { get; init; } = "stable";
    public ImmutableArray<BranchDll> BranchDlls { get; init; } = [];
    public ImmutableHashSet<ulong> RetiredWorkshopIds { get; init; } = ImmutableHashSet<ulong>.Empty;
    // The selected branch's launcher payload item, kept apart from component and
    // content requirements so the injector package is never installed as either.
    public ulong InjectorWorkshopId { get; init; }
    public ImmutableHashSet<ulong> RetiredInjectorWorkshopIds { get; init; } = ImmutableHashSet<ulong>.Empty;
    public string DiscordUsername { get; init; } = "";
    public bool FirstChance { get; init; }
    public bool SteamAutoRefresh { get; init; } = true;
    public int SteamTimeoutSeconds { get; init; } = 30;
    public int SteamDownloadTimeoutSeconds { get; init; } = 1800;
    public string BackendUrl { get; init; } = "";
    public string BackupBackendUrl { get; init; } = "";
    public string VersionUrl { get; init; } = "";
    public string LatestInjectorVersion { get; init; } = "";
    public string InjectorDownloadUrl { get; init; } = "";
    public string NewsUrl { get; init; } = "";
    public string UpdatesUrl { get; init; } = "";
    public string CompatibilityUrl { get; init; } = "";
    public ImmutableDictionary<ulong,RequiredWorkshopType> RequiredWorkshopMods { get; init; } = ImmutableDictionary<ulong,RequiredWorkshopType>.Empty;
    public ImmutableHashSet<ulong> RequiredWorkshopIds => RequiredWorkshopMods.Keys.ToImmutableHashSet();
    public ImmutableDictionary<ulong,string> ComponentVersions { get; init; } = ImmutableDictionary<ulong,string>.Empty;
    public ImmutableHashSet<ulong> IncompatibleWorkshopIds { get; init; } = ImmutableHashSet<ulong>.Empty;
    public ImmutableDictionary<string,string> ComponentRestore { get; init; } = ImmutableDictionary<string,string>.Empty;

    public string? BackupFeedUrl(string primary)
    {
        if (primary.Length == 0 || BackendUrl.Length == 0 || BackupBackendUrl.Length == 0) return null;
        var baseUri = new Uri(BackendUrl); var primaryUri = new Uri(primary);
        if (!baseUri.IsBaseOf(primaryUri)) return null;
        string backup = new Uri(new Uri(BackupBackendUrl),baseUri.MakeRelativeUri(primaryUri)).AbsoluteUri;
        return backup == primary ? null : backup;
    }
}

internal sealed partial class InjectorConfiguration
{
    public string FilePath { get; }
    public InjectorSettings Settings { get; private set; }
    private string original;
    private readonly bool bom;
    private InjectorConfiguration(string path, string text, bool bom, InjectorSettings settings) { FilePath = path; original = text; this.bom = bom; Settings = settings; }
    // Parse and conflict checks work on BOM-free text, so the marker the reader
    // stripped is re-applied on every write. A generated file has no BOM and
    // stays BOM-free; an edited file keeps the BOM its editor wrote.
    private string Encode(string text) => bom ? "\uFEFF" + text : text;
    internal const string PublicBackendUrl = "https://presfox.github.io/WorldOverhaul-Launcher/";
    public const string DefaultText = $"""
        # WorldOverhaul launcher settings. UTF-8; key=value; full-line # or ; comments.
        # Edit this file, then use Settings > Reload launcher configuration.
        # Only affects the launcher; game/component enable flags are separate.
        # injector_guid is generated once on first launch and retained locally.
        # First-chance exception logging is always enabled (up to 1,000 per session).
        # first_chance is retained as a preference but no longer disables capture.
        # ui_mode is saved after choosing Player, Content editor or Content creator.
        # Language preference is reserved; language switching is not enabled yet.
        language=en
        release_branch=stable
        is_dev=0
        launch_debug=0
        auto_start=0
        dll_allowed=0
        # Branch switching rewrites the entries below automatically: the selected
        # branch's expected DLL versions (branch_dll), its launcher payload item
        # (injector_workshop_id) and any items waiting to be unsubscribed
        # (retired_workshop_id, retired_injector_workshop_id). The launcher
        # package is never installed as a component or content requirement.
        steam_auto_refresh=1
        # Steam helper timeout, in seconds (5 through 120).
        steam_timeout_seconds=30
        # Total required-item download/update budget (30 through 7200 seconds).
        steam_download_timeout_seconds=1800

        # Backend directory URL. Feed paths below are relative to this address.
        backend_url={PublicBackendUrl}
        version_url=version.json
        # Refreshed from version.json. Empty download URL means no release available.
        backup_backend_url=
        latest_injector_version=
        injector_download_url=
        # Home news feed; the updates reader is not connected yet.
        news_url=news.json
        updates_url=updates.json
        # Workshop JSON synchronises the two lists below; empty disables sync.
        compatibility_url=workshop.json

        # Required Workshop mods
        # Repeat required_workshop_id with a positive decimal ID and COMPONENT or CONTENT.
        # No active entries means an empty list. Example:
        # required_workshop_id=123456789 COMPONENT 1.0.0
        # required_workshop_id=234567890 CONTENT
        # Legacy entries without a type are read as CONTENT.

        # Incompatible Workshop mods
        # Repeat incompatible_workshop_id with one positive decimal Workshop ID.
        # No active entries means an empty list. Example:
        # incompatible_workshop_id=987654321
        # Duplicate IDs in a list are ignored. An ID cannot be in both lists.
        # A configured Workshop feed replaces these lists on successful sync.
        # Missing required subscriptions are added through Steam automatically.
        # Incompatible-mod enforcement is not wired yet.
        """ + "\n";

    internal static string FileInRuntimeRoot(string runtimeRoot, string filename)
    {
        if (filename != "navigation.ini") throw new ArgumentException("Unknown launcher navigation file.",nameof(filename));
        string destination = Configuration.Within(runtimeRoot,filename);
        if (!File.Exists(destination))
        {
            string previous = Configuration.Within(runtimeRoot,"config/gui_injector/" + filename);
            if (File.Exists(previous))
            {
                // Move unchanged bytes; never overwrite a root-level configuration.
                try { File.Move(previous,destination,false); }
                catch (IOException) when (File.Exists(destination)) { /* Another instance migrated it. */ }
            }
        }
        return destination;
    }

    public static InjectorConfiguration LoadOrCreate(string runtimeRoot)
    {
        string identityPath = SettingsPath(runtimeRoot);
        string lockId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(identityPath.ToUpperInvariant())));
        using var mutex = new Mutex(false,"WorldOverhaul.InjectorConfiguration." + lockId);
        bool acquired;
        try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException("Another injector is initializing its settings. Try again shortly.");
        try { return LoadOrCreateLocked(runtimeRoot); }
        finally { mutex.ReleaseMutex(); }
    }

    private static InjectorConfiguration LoadOrCreateLocked(string runtimeRoot)
    {
        string path = SettingsPath(runtimeRoot);
        try
        {
            if (!File.Exists(path))
            {
                var (text,sourceBom) = InitialSettings(runtimeRoot);
                // Validate before publishing the converted file. A malformed old
                // file stays untouched and cannot leave a partial new settings file.
                text = BackfillSettings(text);
                Parse(text);
                if (Encoding.UTF8.GetByteCount(text) + (sourceBom ? 3 : 0) > 64 * 1024)
                    throw new InvalidDataException("Configuration exceeds 64 KiB after initialization.");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp,text,new UTF8Encoding(sourceBom));
                    try { File.Move(temp,path,false); }
                    catch (IOException) when (File.Exists(path)) { /* Another instance created it; read their file. */ }
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            var (loaded,loadedBom) = ReadTextWithBom(path);
            string updated = BackfillSettings(loaded);
            var config = new InjectorConfiguration(path,loaded,loadedBom,Parse(updated));
            if (updated != loaded)
            {
                config.SaveText(updated);
            }
            return config;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Cannot load launcher configuration '{path}': {ex.Message}",ex);
        }
    }

    private static string ReadText(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Configuration exceeds 64 KiB.");
        return File.ReadAllText(path,new UTF8Encoding(false,true));
    }

    // Reads the configuration and reports whether it carried a UTF-8 BOM, so a
    // save can reproduce the exact bytes the user's editor wrote.
    private static (string Text, bool Bom) ReadTextWithBom(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Configuration exceeds 64 KiB.");
        byte[] bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        int start = bom ? 3 : 0;
        return (new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length - start),bom);
    }

    internal static string ValidateHttpsUrl(string value, bool directory = false)
    {
        if (value.Length == 0) return "";
        if (value.Length > 2048 || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\\' or '#') ||
            !Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme != "https" || uri.Host.Length == 0 || uri.UserInfo.Length > 0 ||
            (directory && uri.Query.Length > 0))
            throw new InvalidDataException("Expected an HTTPS URL without credentials/fragment" + (directory ? " or query." : "."));
        return directory ? new Uri(value.TrimEnd('/') + "/").AbsoluteUri : value;
    }

    public static InjectorSettings Parse(string text)
    {
        if (text.Length > 64 * 1024 || text.Contains('\0')) throw new InvalidDataException("Configuration is oversized or contains NUL bytes.");
        var settings = new InjectorSettings(); var seen = new HashSet<string>(); int number = 0;
        foreach (string raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            number++; string line = raw.Trim(); if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            try
            {
                int equals = line.IndexOf('=');
                if (equals <= 0) throw new InvalidDataException("Expected key=value.");
                string key = line[..equals].Trim().ToLowerInvariant(), value = line[(equals+1)..].Trim();
                if (!Regex.IsMatch(key,@"\A[a-z_][a-z0-9_]*\z")) throw new InvalidDataException("Invalid setting key; use key=value.");
                if (key == "debugger_startup") { settings = settings with { DebuggerStartup = settings.DebuggerStartup.Add(DevelopmentDebugger.ParseStartup(value)) }; continue; }
                if (key == "retired_workshop_id") { settings = settings with { RetiredWorkshopIds = settings.RetiredWorkshopIds.Add(BranchReleases.Id(value)) }; continue; }
                if (key == "retired_injector_workshop_id") { settings = settings with { RetiredInjectorWorkshopIds = settings.RetiredInjectorWorkshopIds.Add(BranchReleases.Id(value)) }; continue; }
                if (key == "branch_dll") { settings = settings with { BranchDlls = settings.BranchDlls.Add(BranchReleases.ParseDllSetting(value)) }; continue; }
                if (key == "component_restore")
                {
                    var restore = value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                    if (restore.Length != 2 || !ComponentSwitches.ValidId(restore[0]) || settings.ComponentRestore.ContainsKey(restore[0]) || restore[1].Split(',').Any(x => !ComponentSwitches.ValidId(x)))
                        throw new InvalidDataException("Expected unique component_restore=group enabled-component-ids.");
                    settings = settings with { ComponentRestore = settings.ComponentRestore.Add(restore[0],restore[1]) };
                    continue;
                }
                if (key is "required_workshop_id" or "incompatible_workshop_id")
                {
                    bool required = key == "required_workshop_id";
                    var parts = value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 1 || parts.Length > (required ? 3 : 1) || !ulong.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id == 0)
                        throw new InvalidDataException(key + " requires one positive decimal Workshop ID.");
                    var kind = parts.Length == 1 ? RequiredWorkshopType.Content : parts[1].ToUpperInvariant() switch
                    {
                        "COMPONENT" => RequiredWorkshopType.Component, "CONTENT" => RequiredWorkshopType.Content,
                        _ => throw new InvalidDataException("Required Workshop type must be COMPONENT or CONTENT.")
                    };
                    if (required && settings.RequiredWorkshopMods.TryGetValue(id,out var previous) && previous != kind)
                        throw new InvalidDataException("Conflicting types for required Workshop ID " + id + ".");
                    if (parts.Length == 3)
                    {
                        if (kind != RequiredWorkshopType.Component) throw new InvalidDataException("Only component entries have a version.");
                        string version = WorkshopRulesFeed.ValidateVersion(parts[2]);
                        if (settings.ComponentVersions.TryGetValue(id,out var previousVersion) && previousVersion != version)
                            throw new InvalidDataException("Conflicting component versions.");
                        settings = settings with { ComponentVersions = settings.ComponentVersions.SetItem(id,version) };
                    }
                    if ((required ? settings.IncompatibleWorkshopIds : settings.RequiredWorkshopIds).Contains(id))
                        throw new InvalidDataException($"Workshop ID {id} cannot be both required and incompatible.");
                    settings = required
                        ? settings with { RequiredWorkshopMods = settings.RequiredWorkshopMods.SetItem(id,kind) }
                        : settings with { IncompatibleWorkshopIds = settings.IncompatibleWorkshopIds.Add(id) };
                    continue;
                }
                if (!seen.Add(key)) throw new InvalidDataException("Duplicate " + key + ".");
                bool Flag() => value.ToLowerInvariant() switch { "0" or "false" => false, "1" or "true" => true, _ => throw new InvalidDataException(key + " must be 0, 1, false or true.") };
                string VersionValue()
                {
                    string version = value;
                    if (version.StartsWith('"'))
                    {
                        if (version.Length < 2 || !version.EndsWith('"')) throw new InvalidDataException("Unclosed version quotation.");
                        version = version[1..^1];
                    }
                    return version.Length == 0 ? "" : WorkshopRulesFeed.ValidateVersion(version);
                }
                string Url(bool allowRelative = true)
                {
                    if (value.StartsWith('"'))
                    {
                        if (value.Length < 2 || !value.EndsWith('"')) throw new InvalidDataException("Unclosed URL quotation.");
                        value = value[1..^1];
                    }
                    if (value == "") return "";
                    if (value.Length > 2048 || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\\' or '#'))
                        throw new InvalidDataException(key + " contains invalid URL characters.");
                    if (Uri.TryCreate(value,UriKind.Absolute,out var uri))
                    {
                        ValidateHttpsUrl(value);
                    }
                    else if (!allowRelative || value.StartsWith('/') || value.StartsWith('?') || !Uri.TryCreate(value,UriKind.Relative,out _))
                        throw new InvalidDataException(key + " must be an HTTPS URL or a relative feed path.");
                    return value;
                }
                settings = key switch
                {
                    "injector_guid" => settings with { InjectorGuid = Guid.TryParseExact(value,"D",out var guid) && guid != Guid.Empty
                        ? guid : throw new InvalidDataException("Injector GUID must be a nonempty GUID in xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx format.") },
                    "is_dev" => settings with { IsDev = Flag() },
                    "launch_debug" => settings with { LaunchDebug = Flag() },
                    "auto_start" => settings with { AutoStart = Flag() },
                    "dll_allowed" => settings with { DllAllowed = Flag() },
                    "first_chance" => settings with { FirstChance = Flag() },
                    "ui_mode" => settings with { UiMode = ParseUiMode(value) },
                    "language" => settings with { Language = ValidateLanguage(value) },
                    "discord_username" => settings with { DiscordUsername = ValidateDiscordUsername(value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"') ? value[1..^1] : value) },
                    "release_branch" => settings with { ReleaseBranch = value is "stable" or "beta" ? value : throw new InvalidDataException("Release branch must be stable or beta.") },
                    "injector_workshop_id" => settings with { InjectorWorkshopId = BranchReleases.Id(value) },
                    "steam_auto_refresh" => settings with { SteamAutoRefresh = Flag() },
                    "steam_timeout_seconds" => settings with { SteamTimeoutSeconds = int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int timeout) && timeout is >= 5 and <= 120 ? timeout : throw new InvalidDataException("Steam timeout must be 5 through 120 seconds.") },
                    "steam_download_timeout_seconds" => settings with { SteamDownloadTimeoutSeconds = int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int downloadTimeout) && downloadTimeout is >= 30 and <= 7200 ? downloadTimeout : throw new InvalidDataException("Steam download timeout must be 30 through 7200 seconds.") },
                    "backend_url" => settings with { BackendUrl = Url(false) },
                    "backup_backend_url" => settings with { BackupBackendUrl = Url(false) },
                    "version_url" => settings with { VersionUrl = Url() },
                    "latest_injector_version" => settings with { LatestInjectorVersion = VersionValue() },
                    "injector_download_url" => settings with { InjectorDownloadUrl = Url(false) },
                    "news_url" => settings with { NewsUrl = Url() },
                    "updates_url" => settings with { UpdatesUrl = Url() },
                    "compatibility_url" => settings with { CompatibilityUrl = Url() },
                    _ => throw new InvalidDataException("Unknown setting " + key + ".")
                };
            }
            catch (InvalidDataException ex) { throw new InvalidDataException($"Line {number}: {ex.Message}",ex); }
        }
        // Resolve after parsing so the base may appear before or after the feeds.
        Uri? backend = null;
        if (settings.BackendUrl.Length > 0)
        {
            backend = new Uri(settings.BackendUrl);
            if (backend.Query.Length > 0) throw new InvalidDataException("backend_url must be a directory URL without a query.");
            backend = new Uri(settings.BackendUrl.TrimEnd('/') + "/");
        }
        string Resolve(string value, string token)
        {
            if (value.Length == 0 || Uri.TryCreate(value,UriKind.Absolute,out _)) return value;
            if (backend == null) throw new InvalidDataException(token + " is relative but backend_url is not configured.");
            if (!Uri.TryCreate(backend,value,out var resolved) || !backend.IsBaseOf(resolved))
                throw new InvalidDataException(token + " must stay inside the backend directory.");
            return resolved.AbsoluteUri;
        }
        var resolved = settings with
        {
            BackendUrl = backend?.AbsoluteUri ?? "",
            BackupBackendUrl = ValidateHttpsUrl(settings.BackupBackendUrl,directory: true),
            VersionUrl = Resolve(settings.VersionUrl,"version_url"),
            NewsUrl = Resolve(settings.NewsUrl,"news_url"),
            UpdatesUrl = Resolve(settings.UpdatesUrl,"updates_url"),
            CompatibilityUrl = Resolve(settings.CompatibilityUrl,"compatibility_url")
        };
        return ValidateInjectorClassification(resolved);
    }

    // The launcher payload is neither a component nor content, and a pending
    // retirement is not a statement about the selected branch.
    private static InjectorSettings ValidateInjectorClassification(InjectorSettings settings)
    {
        if(settings.InjectorWorkshopId==0)return settings;
        if(settings.RequiredWorkshopMods.ContainsKey(settings.InjectorWorkshopId))
            throw new InvalidDataException("The injector Workshop ID cannot also be a required component or content item.");
        if(settings.IncompatibleWorkshopIds.Contains(settings.InjectorWorkshopId))
            throw new InvalidDataException("The injector Workshop ID cannot also be marked incompatible.");
        if(settings.RetiredInjectorWorkshopIds.Contains(settings.InjectorWorkshopId))
            throw new InvalidDataException("The injector Workshop ID cannot be both selected and pending removal.");
        return settings;
    }

    public bool SaveVersion(InjectorVersionInfo info)
    {
        InjectorVersionFeed.Validate(info);
        info = info with { BackupBackendUrl = ValidateHttpsUrl(info.BackupBackendUrl,directory: true) };
        if (!File.Exists(FilePath) || ReadText(FilePath) != original)
            throw new IOException("Injector configuration changed during version refresh. Reload it before syncing again.");
        if (Settings.LatestInjectorVersion == info.Version && Settings.InjectorDownloadUrl == info.DownloadUrl && Settings.BackupBackendUrl == info.BackupBackendUrl) return false;
        string text = original;
        foreach (var (key,value) in new[] { ("latest_injector_version",info.Version), ("injector_download_url",info.DownloadUrl), ("backup_backend_url",info.BackupBackendUrl) })
        {
            text = ReplaceSetting(text,key,value);
        }
        SaveText(text);
        return true;
    }

    internal static string ValidateDiscordUsername(string value)
    {
        if (value.Length > 80 || value.Any(c => char.IsControl(c) || c == '"')) throw new InvalidDataException("Discord username must be at most 80 characters without quotes or line breaks.");
        return value.Trim();
    }
    public void SaveDiscordUsername(string value)
    {
        value = ValidateDiscordUsername(value);
        if (value == Settings.DiscordUsername) return;
        SaveText(ReplaceSetting(original,"discord_username",value));
    }

    public void SaveFirstChance(bool enabled)
    {
        SaveText(ReplaceSetting(original,"first_chance",enabled ? "1" : "0"));
    }

    public void SaveDllAllowed(bool enabled)
    {
        if (enabled == Settings.DllAllowed) return;
        SaveText(ReplaceSetting(original,"dll_allowed",enabled ? "1" : "0"));
    }

    public void SaveComponentRestore(string group, IEnumerable<string> enabledIds)
    {
        string replacement = "component_restore=" + group + " " + string.Join(',',enabledIds);
        string pattern = @"^[\t ]*(?i:component_restore)[\t ]*=[\t ]*" + Regex.Escape(group) + @"[\t ]+[^\r\n]*(?=\r?$)";
        string newline = original.Contains("\r\n") ? "\r\n" : "\n";
        string text = Regex.IsMatch(original,pattern,RegexOptions.Multiline)
            ? Regex.Replace(original,pattern,_ => replacement,RegexOptions.Multiline)
            : original + (original.Length == 0 || original.EndsWith('\n') ? "" : newline) + replacement + newline;
        SaveText(text);
    }

    public bool SaveWorkshopRules(WorkshopRules rules,string? preparedText = null)
    {
        Configuration.Within(System.IO.Path.GetDirectoryName(FilePath)!,System.IO.Path.GetFileName(FilePath));
        if (!File.Exists(FilePath) || ReadText(FilePath) != original)
            throw new IOException("Injector configuration changed during Workshop sync. Reload it before syncing again.");
        if (preparedText == null && Settings.RequiredWorkshopMods.Count == rules.RequiredMods.Count && Settings.RequiredWorkshopMods.All(p => rules.RequiredMods.TryGetValue(p.Key,out var kind) && kind == p.Value) && Settings.IncompatibleWorkshopIds.SetEquals(rules.Incompatible)
            && Settings.ComponentVersions.Count == rules.ComponentVersions.Count && Settings.ComponentVersions.All(p => rules.ComponentVersions.TryGetValue(p.Key,out var version) && version == p.Value)) return false;
        string Rewrite(string text, string token, IEnumerable<ulong> ids, string heading, Func<ulong,string>? suffix = null)
        {
            string newline = text.Contains("\r\n") ? "\r\n" : "\n";
            string entries = string.Concat(ids.Order().Select(id => token + "=" + id.ToString(CultureInfo.InvariantCulture) + (suffix?.Invoke(id) ?? "") + newline));
            string pattern = @"^[\t ]*" + Regex.Escape(token) + @"[\t ]*=[^\r\n]*(?:\r?\n|$)";
            bool found = false;
            string updated = Regex.Replace(text,pattern,_ => { if (found) return ""; found = true; return entries; },RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (found || entries.Length == 0) return updated;
            var header = Regex.Match(updated,@"^[\t ]*# " + Regex.Escape(heading) + @"[\t ]*(?:\r?\n|$)",RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (header.Success)
                return updated.Insert(header.Index + header.Length,(header.Value.EndsWith('\n') ? "" : newline) + entries);
            return updated + (updated.EndsWith('\n') ? "" : newline) + newline + "# " + heading + newline + entries;
        }
        string text = Rewrite(preparedText ?? original,"required_workshop_id",rules.Required,"Required Workshop mods",id => " " + rules.RequiredMods[id].ToString().ToUpperInvariant() + (rules.ComponentVersions.TryGetValue(id,out var version) ? " " + version : ""));
        text = Rewrite(text,"incompatible_workshop_id",rules.Incompatible,"Incompatible Workshop mods");
        SaveText(text);
        return true;
    }
}
