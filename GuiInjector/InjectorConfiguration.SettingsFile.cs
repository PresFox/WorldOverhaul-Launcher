using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class InjectorConfiguration
{
    internal const string SettingsRelativePath = "config/launcher/settings.ini";
    internal static string SettingsPath(string runtimeRoot) => Configuration.Within(runtimeRoot,SettingsRelativePath);

    private static string SettingPattern(string key) => @"^[\t ]*" + Regex.Escape(key) + @"[\t ]*=[^\r\n]*(?=\r?$)";
    private static bool HasSetting(string text,string key) => Regex.IsMatch(text,SettingPattern(key),RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static string ReplaceSetting(string text,string key,string value)
    {
        string pattern = SettingPattern(key);
        string replacement = key + "=" + value;
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        return Regex.IsMatch(text,pattern,RegexOptions.Multiline | RegexOptions.IgnoreCase)
            ? Regex.Replace(text,pattern,_ => replacement,RegexOptions.Multiline | RegexOptions.IgnoreCase)
            : text + (text.Length == 0 || text.EndsWith('\n') ? "" : newline) + replacement + newline;
    }

    private void SaveText(string text)
    {
        string output = Encode(text);
        if (Encoding.UTF8.GetByteCount(output) > 64 * 1024) throw new InvalidDataException("Configuration exceeds 64 KiB.");
        var validated = Parse(text);
        Configuration.Within(Path.GetDirectoryName(FilePath)!,Path.GetFileName(FilePath));
        Configuration.SaveAtomic(FilePath,output,original);
        original = text; Settings = validated;
    }

    private static string BackfillSettings(string text)
    {
        // Change just the value on recognized stock rows. Keep relative paths,
        // custom mirrors and previous component IDs until Beta preparation.
        text = Regex.Replace(text,
            @"^(?<prefix>[^\S\r\n]*(?<key>release_branch|backend_url|backup_backend_url|version_url|news_url|updates_url|compatibility_url)[^\S\r\n]*=[^\S\r\n]*)(?<value>\S+)(?=[^\S\r\n]*\r?$)",
            MigrateStockSetting, RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var settings = Parse(text);
        // A stock installation may have pinned one of the former public filenames.
        // A relative filename on somebody else's backend belongs to that backend.
        if (settings.BackendUrl == PublicBackendUrl)
        {
            if (settings.VersionUrl == PublicBackendUrl + "version-v4.json") text = ReplaceSetting(text,"version_url","version.json");
            if (settings.CompatibilityUrl == PublicBackendUrl + "compatibility.json") text = ReplaceSetting(text,"compatibility_url","workshop.json");
        }
        if (settings.InjectorGuid == Guid.Empty) text = ReplaceSetting(text,"injector_guid",Guid.NewGuid().ToString("D"));
        if (!HasSetting(text,"language")) text = ReplaceSetting(text,"language","en");
        return text;
    }

    private static string MigrateStockSetting(Match row)
    {
        string key = row.Groups["key"].Value.ToLowerInvariant();
        string value = row.Groups["value"].Value;
        if (key == "release_branch")
            return value.Equals("experimental",StringComparison.OrdinalIgnoreCase) ? row.Groups["prefix"].Value + "beta" : row.Value;

        bool quoted = value.Length >= 2 && value[0] == '"' && value[^1] == '"';
        string url = quoted ? value[1..^1] : value;
        const string oldBase = "https://presfox.github.io/world-overhaul-backend";
        const string oldBackup = "https://raw.githubusercontent.com/PresFox/world-overhaul-backend/main/site";
        if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || !uri.IsWellFormedOriginalString()) return row.Value;
        string? replacement = (key,uri.AbsoluteUri) switch
        {
            ("backend_url",oldBase or oldBase + "/") => PublicBackendUrl,
            ("backup_backend_url",oldBackup or oldBackup + "/") => "",
            ("version_url",oldBase + "/version.json" or oldBase + "/version-v4.json") => PublicBackendUrl + "version.json",
            ("news_url",oldBase + "/news.json") => PublicBackendUrl + "news.json",
            ("updates_url",oldBase + "/updates.json") => PublicBackendUrl + "updates.json",
            ("compatibility_url",oldBase + "/workshop.json" or oldBase + "/compatibility.json") => PublicBackendUrl + "workshop.json",
            _ => null
        };
        if (replacement is null) return row.Value;
        return row.Groups["prefix"].Value + (quoted ? "\"" + replacement + "\"" : replacement);
    }

    private static (string Text,bool Bom) InitialSettings(string runtimeRoot)
    {
        // The new file always wins. This method is called only while it is absent.
        // Keep earlier files byte-for-byte as backups; no ongoing legacy reads.
        foreach (string relative in new[] { "injector.ini", "config/gui_injector/injector.ini" })
        {
            string previous = Configuration.Within(runtimeRoot,relative);
            if (!File.Exists(previous)) continue;
            var (text,bom) = ReadTextWithBom(previous);
            return (ConvertLegacySettings(text),bom);
        }

        string defaults = DefaultText;
        string legacyPreference = Configuration.Within(runtimeRoot,"config/gui_injector/preferences.ini");
        if (File.Exists(legacyPreference))
        {
            var lines = ReadText(legacyPreference).Split('\n').Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
            if (lines.Length != 1 || lines[0] is not ("$FIRST_CHANCE 0" or "$FIRST_CHANCE 1"))
                throw new InvalidDataException("Cannot import legacy preferences.ini: expected one $FIRST_CHANCE 0|1 setting.");
            defaults += "first_chance=" + lines[0][^1] + "\n";
        }
        return (defaults,false);
    }

    // Compatibility is confined to this one-time conversion. Parse and every
    // normal writer use key=value exclusively after the new file exists.
    private static string ConvertLegacySettings(string text)
    {
        if (text.Length > 64 * 1024 || text.Contains('\0')) throw new InvalidDataException("Legacy configuration is oversized or contains NUL bytes.");
        return Regex.Replace(text,@"(?m)^(?<indent>[\t ]*)(?<body>[^\r\n]+)",match =>
        {
            string line = match.Groups["body"].Value;
            if (line.StartsWith('#') || line.StartsWith(';') || string.IsNullOrWhiteSpace(line)) return match.Value;
            var fields = line.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0 || !Regex.IsMatch(fields[0],@"\A\$[A-Za-z_][A-Za-z0-9_]*\z"))
                throw new InvalidDataException("Cannot migrate launcher settings: expected a $TOKEN line.");
            string key = fields[0][1..].ToLowerInvariant() switch
            {
                "launchdebug" => "launch_debug",
                "start" => "auto_start",
                var other => other
            };
            bool presence = key is "launch_debug" or "auto_start" or "is_dev" or "dll_allowed";
            if (presence && fields.Length != 1) throw new InvalidDataException(fields[0] + " is a presence flag without a value.");
            if (!presence && fields.Length != 2) throw new InvalidDataException(fields[0] + " needs a value.");
            string value = presence ? "1" : fields[1].Trim();
            return match.Groups["indent"].Value + key + "=" + value;
        });
    }

    internal static string ValidateLanguage(string value)
    {
        value = value.Trim();
        // Validate the tag's shape without requiring installed translations or
        // changing process culture. This preference is reserved for localization.
        if (value.Length > 63 || !Regex.IsMatch(value,@"\A[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*\z"))
            throw new InvalidDataException("Language must be a language tag such as en, ru or pt-BR.");
        return value;
    }

    public void SaveLanguage(string value)
    {
        value = ValidateLanguage(value);
        if (Settings.Language == value && HasSetting(original,"language")) return;
        SaveText(ReplaceSetting(original,"language",value));
    }
}
