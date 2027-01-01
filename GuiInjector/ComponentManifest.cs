using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record ManifestFile(string Path, string Sha256);
internal sealed record ManifestOperation(string Operation, string Destination, string? Source, string? Sha256, List<ManifestFile>? Files);
internal sealed record ComponentManifest(ulong WorkshopId, string Version, List<ManifestOperation> Operations)
{
    internal static void Fields(JsonElement value, params string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a manifest object.");
        var fields = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (fields.Length != expected.Length || !fields.ToHashSet().SetEquals(expected)) throw new InvalidDataException("Unexpected, missing or duplicate manifest fields.");
    }
    internal static string Text(JsonElement value, string name) => value.TryGetProperty(name,out var field) && field.ValueKind == JsonValueKind.String
        ? field.GetString()! : throw new InvalidDataException("Expected string: " + name);
    private static string Hash(JsonElement value) => Regex.IsMatch(Text(value,"sha256"),@"\A[0-9a-fA-F]{64}\z")
        ? Text(value,"sha256").ToUpperInvariant() : throw new InvalidDataException("Expected SHA-256 hex digest.");
    public static ComponentManifest Read(string folder, ulong id, string expectedVersion)
    {
        var path = PackagePaths.Resolve(folder,"manifest.json");
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Component manifest exceeds 4 MiB.");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path),new JsonDocumentOptions { MaxDepth = 12 });
        var root = doc.RootElement; Fields(root,"schemaVersion","workshopId","version","operations");
        if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1)
            throw new InvalidDataException("Unsupported component manifest schema.");
        if (Text(root,"workshopId") != id.ToString(System.Globalization.CultureInfo.InvariantCulture)) throw new InvalidDataException("Component manifest Workshop ID mismatch.");
        string version = WorkshopRulesFeed.ValidateVersion(Text(root,"version"));
        if (version != expectedVersion) throw new InvalidDataException($"Component {id}: expected version {expectedVersion}, Steam installed {version}. Refresh after the expected release is available.");
        var operations = root.GetProperty("operations");
        if (operations.ValueKind != JsonValueKind.Array || operations.GetArrayLength() > 10000) throw new InvalidDataException("Invalid manifest operations list.");
        List<ManifestOperation> result = [];
        foreach (var op in operations.EnumerateArray())
        {
            if (op.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected manifest operation.");
            string action = Text(op,"operation"), destination = Text(op,"destination");
            PackagePaths.Validate(destination);
            if (action == "copy") action = "update";
            if (action is "remove" or "remove-dir" or "create-dir") { Fields(op,"operation","destination"); result.Add(new(action,destination,null,null,null)); continue; }
            if (action is not ("copy-only" or "update" or "compare")) throw new InvalidDataException("Unknown manifest operation: " + action);
            string source = Text(op,"source"); PackagePaths.Validate(source);
            if (op.TryGetProperty("files",out var files))
            {
                Fields(op,"operation","source","destination","files");
                if (files.ValueKind != JsonValueKind.Array || files.GetArrayLength() > 10000) throw new InvalidDataException("Invalid directory file list.");
                List<ManifestFile> entries = []; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files.EnumerateArray())
                {
                    Fields(file,"path","sha256"); string relative = Text(file,"path"); PackagePaths.Validate(relative);
                    if (!seen.Add(relative)) throw new InvalidDataException("Duplicate manifest file path.");
                    entries.Add(new(relative,Hash(file)));
                }
                result.Add(new(action,destination,source,null,entries));
            }
            else { Fields(op,"operation","source","destination","sha256"); result.Add(new(action,destination,source,Hash(op),null)); }
        }
        return new(id,version,result);
    }
}

internal static class PackagePaths
{
    internal static void Validate(string value)
    {
        if (value.Length == 0 || value.Length > 240 || value.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)) || Path.IsPathRooted(value))
            throw new InvalidDataException("Invalid package-relative path: " + value);
        foreach (string part in value.Split('/'))
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || Regex.IsMatch(part,@"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase))
                throw new InvalidDataException("Invalid package path segment: " + value);
    }
    internal static string Resolve(string root,string relative)
    {
        Validate(relative); string result = Configuration.Within(root,relative);
        for (var parent = Path.GetDirectoryName(result); parent != null; parent = Path.GetDirectoryName(parent))
            if (File.Exists(parent)) throw new IOException("A file occupies a required parent directory: " + parent);
        if (Directory.Exists(result) && (File.GetAttributes(result) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked package directories are not supported.");
        return result;
    }
    // Both Workshop readers allow any directory below WorldOverhaul. The
    // native updater owns its executable, markers and final receipt. It can
    // reset state/ because it commits a fresh receipt after applying the plan.
    internal static void UpdateDestination(string relative,bool directory)
    {
        Validate(relative);
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        const string receipt = InjectorState.ReceiptRelativePath;
        if (Path.GetFileName(relative).Equals(InjectorHandoff.UpdaterName,comparison) ||
            Overlaps(relative,InjectorState.BaselineFileName) || Overlaps(relative,".migrated") ||
            (Overlaps(relative,receipt) && !(directory && receipt.StartsWith(relative + "/",comparison))))
            throw new InvalidDataException("This update path is reserved by the installer or updater: " + relative);
    }
    internal static void Destination(string relative,bool directory = false)
    {
        UpdateDestination(relative,directory);
        if (Overlaps(relative,ComponentInstallRecord.RelativePath) &&
            !(directory && ComponentInstallRecord.RelativePath.StartsWith(relative + "/",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The launcher owns the component installation record: " + relative);
        if (Overlaps(relative,ExperimentalPackages.FileName))
            throw new InvalidDataException("The launcher owns the root package registry: " + relative);
    }
    internal static bool Overlaps(string a,string b) => a.Equals(b,StringComparison.OrdinalIgnoreCase)
        || a.StartsWith(b + "/",StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "/",StringComparison.OrdinalIgnoreCase);
    // Exact reserved identity of the retired standalone Workshop Manager binary.
    // Callers ignore stale first-party registrations of this path only; every
    // other DLL keeps full path, version and hash validation.
    internal const string RetiredWorkshopManagerPath = "bin/workshopManager.dll";
    internal static bool IsRetiredWorkshopManager(string relative)
        => relative.Replace('\\','/').Equals(RetiredWorkshopManagerPath,StringComparison.OrdinalIgnoreCase);
}
