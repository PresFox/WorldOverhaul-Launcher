using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Durable state the launcher only ever reads. The installer writes an immutable
// baseline marker at the install root and the updater owns the installed-payload
// receipt after a successful transaction; the launcher must never write either.
internal readonly record struct InstallerBaseline(string Version);
internal readonly record struct InjectorReceipt(string Branch,string Version,string ManifestSha256);

internal static class InjectorState
{
    internal const string BaselineFileName = "launcher-baseline.json";
    internal const string ReceiptRelativePath = "state/gui_injector/injector-update-receipt.json";

    // A missing or malformed marker is not a baseline: the caller must require
    // the installer instead of guessing which installer is already present.
    internal static InstallerBaseline? ReadBaseline(string installRoot)
    {
        try
        {
            string path = Configuration.Within(installRoot,BaselineFileName);
            if(!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path),new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if(!ExactFields(root,["schemaVersion","version"])) return null;
            if(Schema(root) != 1) return null;
            string version = Text(root,"version");
            ReleaseVersions.ValidateInjectorVersion(version);
            return new(version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            SessionLog.Current?.Write("WARNING Launcher baseline marker ignored: " + ex.Message);
            return null;
        }
    }

    // The receipt is the updater's record of the payload it really installed. A
    // missing or malformed receipt is never read as another branch: the caller
    // falls back to the installer's known stable baseline instead.
    internal static InjectorReceipt? ReadReceipt(string installRoot)
    {
        try
        {
            string path = Configuration.Within(installRoot,ReceiptRelativePath);
            if(!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path),new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if(!ExactFields(root,["schemaVersion","branch","version","manifestSha256"])) return null;
            if(Schema(root) != 1) return null;
            string branch = Text(root,"branch"), version = Text(root,"version"), digest = Text(root,"manifestSha256");
            if(branch is not ("stable" or "beta")) return null;
            ReleaseVersions.ValidateInjectorVersion(version);
            if(!Regex.IsMatch(digest,@"\A[0-9a-fA-F]{64}\z")) return null;
            return new(branch,version,digest.ToUpperInvariant());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            SessionLog.Current?.Write("WARNING Launcher update receipt ignored: " + ex.Message);
            return null;
        }
    }

    // What the update decision compares against. The running launcher is the
    // installed launcher: the updater replaces worldOverhaul.exe and restarts it,
    // so the process version is authoritative and the installer baseline marker
    // identifies the version installed without a receipt. The receipt supplies the
    // installed branch and the applied digest only while it names that same
    // launcher version; a receipt for another version is stale (an MSI upgrade or
    // reinstall replaced the launcher outside the updater transaction) and is
    // discarded instead of suppressing the selected branch's payload. Without a
    // matching receipt the installer's stable assumption applies with no digest,
    // so an equal version is not treated as a republished payload.
    internal static (string Branch,string Version,string? ManifestSha256) Installed(string installRoot,string installedVersion)
    {
        var running = ReleaseVersions.ParseInjector(installedVersion);
        var receipt = ReadReceipt(installRoot);
        if(receipt is { } applied && ReleaseVersions.ParseInjector(applied.Version) == running)
            return (applied.Branch,installedVersion,applied.ManifestSha256);
        if(receipt is { } stale)
            SessionLog.Current?.Write("WARNING Launcher update receipt ignored: it records " + stale.Version +
                " but the running launcher is " + installedVersion + ".");
        return ("stable",installedVersion,null);
    }

    private static bool ExactFields(JsonElement root,string[] expected)
    {
        if(root.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach(var property in root.EnumerateObject()) if(!names.Add(property.Name)) return false;
        return names.SetEquals(expected);
    }

    private static int Schema(JsonElement root) =>
        root.GetProperty("schemaVersion").ValueKind == JsonValueKind.Number
            && root.GetProperty("schemaVersion").TryGetInt32(out int schema) ? schema : -1;

    private static string Text(JsonElement root,string name) =>
        root.GetProperty(name).ValueKind == JsonValueKind.String ? root.GetProperty(name).GetString()!
            : throw new InvalidDataException(name + " must be a string.");
}