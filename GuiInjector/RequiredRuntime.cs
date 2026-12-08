using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class RequiredRuntime
{
    internal static void Validate(string root, string? registry = null)
    {
        var entries = ExperimentalPackages.Validate(registry ?? ExperimentalPackages.ReadText(root));
        foreach (var entry in entries.Where(component => component.Enabled))
            GameLaunch.VerifyPe64(Configuration.Within(root, entry.Binary));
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
