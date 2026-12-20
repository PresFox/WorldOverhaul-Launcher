using System.Text;

namespace WorldOverhaul.Injector;

internal sealed record MenuEntry(string Id, string Parent, string Label, string ConfigFolder = "", ComponentBinding? Component = null);
internal sealed record ComponentBinding(ulong WorkshopId, string[] LoaderIds, string Description);

internal static class Configuration
{
    internal static readonly MenuEntry[] SupportPages =
    [
        new("settings", "root", "Settings"),
        new("get_help", "root", "Get help"),
        new("bugreport", "root", "Report a bug")
    ];

    public static readonly MenuEntry[] DefaultMenu =
    [
        new("home", "root", "Home"), new("infrastructure", "root", "Infrastructure"),
        ..InfrastructureDefinitions.Families.Select(f => new MenuEntry("infra_"+f.Id,"infrastructure",f.Label)),
        new("workshop", "root", "Workshop"),
        new("edit_definitions", "root", "Edit definitions"),
        ..SupportPages, new("diagnostics", "root", "Diagnostics")
    ];

    public static string DiscoverGameRoot(string? applicationDirectory = null)
    {
        // The published managed entry point lives in WorldOverhaul/include,
        // beside the apphost's resources. Discover from that location, never
        // from a shortcut's working directory or a previous installation path.
        for (DirectoryInfo? dir = new(applicationDirectory ?? AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "SOVIET64.exe"))) return InstallationPaths.ResolveDirectory(dir.FullName);
        throw new IOException("Cannot find the game. Start with --game-root followed by the installation directory.");
    }

    public static string Within(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("Expected a relative path.");
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)) throw new InvalidDataException("Path escapes its configured root.");
        // A path inside the textual root must not traverse a junction/symlink outside it.
        for (var part = new DirectoryInfo(Path.GetDirectoryName(full)!); part != null; part = part.Parent)
        {
            if (part.Exists && (part.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked directories are not supported for configuration writes.");
        }
        if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked files are not supported.");
        return full;
    }

    public static void SaveAtomic(string path, string contents, string? expectedContents = null)
    {
        if (expectedContents != null && (!File.Exists(path) || File.ReadAllText(path) != expectedContents))
            throw new IOException("This file changed outside the injector. Reload it before saving.");
        SaveAtomicBytes(path, new UTF8Encoding(false).GetBytes(contents));
    }

    internal static void SaveAtomicBytes(string path, byte[] contents, bool overwrite = true, byte[]? expectedContents = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, contents);
            // Check after writing the temporary file, immediately before replacement.
            if (expectedContents != null && !File.ReadAllBytes(path).AsSpan().SequenceEqual(expectedContents))
                throw new IOException("Settings changed during preparation. Retry to keep the latest edits: " + path);
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static (Encoding, byte[]) DetectEncoding(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[]{255,254,0,0})) return (new UTF32Encoding(false,false,true), [255,254,0,0]);
        if (bytes.AsSpan().StartsWith(new byte[]{0,0,254,255})) return (new UTF32Encoding(true,false,true), [0,0,254,255]);
        if (bytes.AsSpan().StartsWith(new byte[]{255,254})) return (new UnicodeEncoding(false,false,true), [255,254]);
        if (bytes.AsSpan().StartsWith(new byte[]{254,255})) return (new UnicodeEncoding(true,false,true), [254,255]);
        if (bytes.AsSpan().StartsWith(new byte[]{239,187,191})) return (new UTF8Encoding(false,true), [239,187,191]);
        return (new UTF8Encoding(false,true), []);
    }

    public static List<MenuEntry> ReadMenu(string text)
    {
        var entries = new List<MenuEntry>();
        var bindings = new Dictionary<string,ComponentBinding>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("$COMPONENT ",StringComparison.OrdinalIgnoreCase))
            {
                var fields = line[11..].Split('|').Select(x => x.Trim()).ToArray();
                if (fields.Length != 4 || !ulong.TryParse(fields[1],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong workshopId))
                    throw new InvalidDataException("Expected $COMPONENT page|Workshop ID or 0|Loader IDs separated by commas|fallback description");
                var ids = fields[2].Split(',').Select(x => x.Trim()).ToArray();
                if (ids.Length == 0 || ids.Any(x => !ComponentSwitches.ValidId(x)) || ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Length || !bindings.TryAdd(fields[0],new(workshopId,ids,fields[3])))
                    throw new InvalidDataException("Invalid or duplicate component binding.");
                continue;
            }
            if (!line.StartsWith("$PAGE ", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unknown navigation token: " + line);
            var p = line[6..].Split('|').Select(x => x.Trim()).ToArray();
            if (p.Length != 4 || p[0].Length == 0 || p[2].Length == 0 || p[0] == "root" || p[0].Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                throw new InvalidDataException("Expected $PAGE id|parent|label|configuration folder");
            if (entries.Any(e => e.Id == p[0])) throw new InvalidDataException("Duplicate page: " + p[0]);
            if (p[3].Length > 0) Within(Path.GetTempPath(), p[3]);
            var defaults = DefaultMenu.FirstOrDefault(x => x.Id == p[0]);
            entries.Add(new(p[0], p[1], p[0] == "testers" && p[2] == "Testers suite" ? "Easy Start" : p[2], p[0] == "testers" && p[3].Length == 0 ? "easy_start" : p[3], defaults?.Component));
        }
        foreach (var binding in bindings)
        {
            int index = entries.FindIndex(x => x.Id == binding.Key && x.Parent == "components");
            if (index < 0) throw new InvalidDataException("Component binding needs a page directly under Components.");
            entries[index] = entries[index] with { Component = binding.Value };
        }
        var boundIds = entries.Where(x => x.Parent == "components" && x.Component != null).SelectMany(x => x.Component!.LoaderIds).ToArray();
        if (boundIds.Contains("core",StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Core must remain outside switchable component groups.");
        if (boundIds.Contains("workshopmanager",StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Workshop Manager is built into the Loader and cannot be listed as a switchable component.");
        if (boundIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != boundIds.Length) throw new InvalidDataException("Component groups cannot overlap.");
        foreach (var entry in entries)
        {
            var seen = new HashSet<string> { entry.Id };
            string parent = entry.Parent;
            while (parent != "root")
            {
                if (!seen.Add(parent)) throw new InvalidDataException("Navigation cycle at " + parent);
                parent = entries.SingleOrDefault(e => e.Id == parent)?.Parent ?? throw new InvalidDataException("Missing parent: " + parent);
            }
        }
        foreach (var required in new[] { "home", "workshop", "settings", "diagnostics" })
            if (!entries.Any(e => e.Id == required)) throw new InvalidDataException("Missing required page: " + required);
        return entries;
    }
    public static string DefaultMenuText => "# Navigation and component bindings; native dependencies remain package-owned.\n# $PAGE id|parent|label|folder relative to WorldOverhaul/config\n" + string.Join('\n', DefaultMenu.Select(e => $"$PAGE {e.Id}|{e.Parent}|{e.Label}|{e.ConfigFolder}")) + "\n# $COMPONENT page|Workshop ID or 0|Loader IDs separated by commas|fallback description\n" + string.Join('\n',DefaultMenu.Where(e => e.Component != null).Select(e => $"$COMPONENT {e.Id}|{e.Component!.WorkshopId}|{string.Join(',',e.Component.LoaderIds)}|{e.Component.Description}")) + "\n";

    public static (bool Enabled, string Mode, List<ulong> Ids, bool LoadWorkshopWip, HashSet<ulong> RequiredContentIds) ReadWorkshop(string text)
    {
        bool enabled = false, loadWorkshopWip = false; string mode = "WHITELIST"; var ids = new List<ulong>(); var required = new HashSet<ulong>(); var seen = new HashSet<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim(); if (line.Length == 0 || line.StartsWith('#')) continue;
            var p = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 2) throw new InvalidDataException("Missing Workshop token value: " + line);
            var token = p[0].ToUpperInvariant(); var value = p[1].Trim();
            if (token is not ("$WORKSHOP_ID" or "$REQUIRED_CONTENT_ID") && !seen.Add(token)) throw new InvalidDataException("Duplicate Workshop token: " + token);
            switch (token)
            {
                case "$ENABLED": enabled = value switch { "0" => false, "1" => true, _ => throw new InvalidDataException("ENABLED must be 0 or 1") }; break;
                case "$LOAD_WORKSHOP_WIP": loadWorkshopWip = value switch { "0" => false, "1" => true, _ => throw new InvalidDataException("LOAD_WORKSHOP_WIP must be 0 or 1") }; break;
                case "$REQUIRED_CONTENT_ID":
                    if (value.Length == 0 || value.Any(c => c is < '0' or > '9') || !ulong.TryParse(value,out ulong contentId) || contentId == 0) throw new InvalidDataException("Invalid required content ID");
                    required.Add(contentId); break;
                case "$MODE": mode = value.ToUpperInvariant(); if (mode != "WHITELIST") throw new InvalidDataException("Only WHITELIST is supported. A previous blacklist cannot be converted into enabled selections automatically."); break;
                case "$WORKSHOP_ID": if (!ulong.TryParse(value, out var id) || id == 0 || ids.Contains(id)) throw new InvalidDataException("Invalid or duplicate Workshop ID"); ids.Add(id); break;
                default: throw new InvalidDataException("Unknown Workshop token: " + token);
            }
        }
        return (enabled, mode, ids, loadWorkshopWip, required);
    }
}
