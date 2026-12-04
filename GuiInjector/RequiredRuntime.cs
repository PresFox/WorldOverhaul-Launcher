using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class RequiredRuntime
{
    private static Dictionary<string,string> Section(string text,string id)
    {
        string? current = null;
        bool found = false;
        var values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            string line = raw.Trim(); if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']')) throw new InvalidDataException("Malformed Loader section.");
                current = line[1..^1];
                if (current.Equals(id,StringComparison.OrdinalIgnoreCase))
                {
                    if (found) throw new InvalidDataException("Duplicate required section: " + id);
                    found = true;
                }
                continue;
            }
            if (!string.Equals(current,id,StringComparison.OrdinalIgnoreCase)) continue;
            var pair = line.Split('=',2);
            if (pair.Length != 2 || !values.TryAdd(pair[0].Trim(),pair[1].Trim())) throw new InvalidDataException("Malformed required section: " + id);
        }
        if (!found) throw new InvalidDataException("Missing required section: " + id);
        return values;
    }
    internal static void ValidateConfiguration(string text)
    {
        var core = Section(text,"component.core");
        if (core.GetValueOrDefault("enabled") != "1" || core.GetValueOrDefault("package") != "world_overhaul" || core.ContainsKey("binary"))
            throw new InvalidDataException("Core components must remain enabled in WorldOverhaul.dll.");
    }
    internal static void Validate(string root, string branch = "stable")
    {
        if (branch.Equals("experimental",StringComparison.OrdinalIgnoreCase))
        {
            ExperimentalPackages.Validate(File.ReadAllText(Configuration.Within(root,ExperimentalPackages.FileName),new UTF8Encoding(false,true)));
            return;
        }
        ValidateConfiguration(ComponentSwitches.ReadFile(root));
        // The built-in Loader filter owns the Workshop policy. Its INI is still
        // required to be present and enabled; the retired standalone
        // bin/workshopManager.dll is neither required nor inspected.
        var policy = Configuration.ReadWorkshop(File.ReadAllText(Configuration.Within(root,"config/workshopmanager/workshop_manager.ini"),new UTF8Encoding(false,true)));
        if (!policy.Enabled) throw new InvalidDataException("Workshop Manager filtering is required. Prepare the installation before playing.");
    }
    internal static string EnablePolicy(string original)
    {
        var policy = Configuration.ReadWorkshop(original);
        if (policy.Enabled) return original;
        const string pattern = @"^[\t ]*\$ENABLED[\t ]+0[\t ]*(?=\r?$)";
        return Regex.IsMatch(original,pattern,RegexOptions.Multiline | RegexOptions.IgnoreCase)
            ? Regex.Replace(original,pattern,_ => "$ENABLED 1",RegexOptions.Multiline | RegexOptions.IgnoreCase)
            : original + (original.EndsWith('\n') ? "" : "\n") + "$ENABLED 1\n";
    }
    internal static void PreparePolicy(string root)
    {
        // configuration.ini stays Loader-owned. The former standalone Workshop
        // Manager registration is retired and is never migrated or reinserted,
        // so a stale [component.workshopmanager] section is preserved byte-for-byte.
        string path = Configuration.Within(root,"config/workshopmanager/workshop_manager.ini");
        string original = File.ReadAllText(path,new UTF8Encoding(false,true));
        string updated = EnablePolicy(original);
        if (updated != original) Configuration.SaveAtomic(path,updated,original);
    }
}
