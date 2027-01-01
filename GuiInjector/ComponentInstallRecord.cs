using System.Globalization;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Cached paths are used only for conflict detection. They never supply an
// installation source, a write target or a removal command.
internal sealed record InstalledComponent(string WorkshopId, string Version,
    List<string> Files, List<string> Directories, List<string> Removals);

internal sealed class ComponentInstallRecord
{
    internal const string RelativePath = "include/installed.json";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private sealed record Receipt(Dictionary<string,InstalledComponent> Components);
    private readonly string root;
    private readonly Dictionary<ulong,string> names = [];
    private readonly Dictionary<string,InstalledComponent> retained = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ulong> current = [];
    private readonly bool verifyExisting;
    private bool prune, adopted;

    internal IReadOnlySet<ulong> Current => current;
    internal IEnumerable<InstalledComponent> Retained => retained.Values;

    internal ComponentInstallRecord(string root, IReadOnlyDictionary<string,BranchComponent> selected, bool force)
    {
        this.root = root;
        var previous = Read(Configuration.Within(root,RelativePath));
        verifyExisting = !force && previous == null;
        foreach (var (name,component) in selected)
        {
            if (!component.Published) continue;
            names.Add(component.WorkshopId,name);
            if (force || previous == null || !previous.TryGetValue(name,out var old) ||
                old.WorkshopId != component.WorkshopId.ToString(CultureInfo.InvariantCulture) ||
                old.Version != component.Version) continue;
            retained.Add(name,old);
            current.Add(component.WorkshopId);
        }
        prune = previous != null && previous.Count != retained.Count;
    }

    private static Dictionary<string,InstalledComponent>? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 16 * 1024 * 1024) throw new InvalidDataException("Component receipt too large.");
            var receipt = JsonSerializer.Deserialize<Receipt>(stream,Json);
            if (receipt?.Components == null) throw new InvalidDataException("Missing components.");
            var result = new Dictionary<string,InstalledComponent>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<ulong>();
            foreach (var (name,item) in receipt.Components)
            {
                if (!ComponentSwitches.ValidId(name) || item?.WorkshopId == null || item.Files == null ||
                    item.Directories == null || item.Removals == null || !result.TryAdd(name,item) ||
                    !ids.Add(BranchReleases.Id(item.WorkshopId)))
                    throw new InvalidDataException("Invalid installed component.");
                WorkshopRulesFeed.ValidateVersion(item.Version);
                foreach (string target in item.Files.Concat(item.Directories).Concat(item.Removals))
                    if (string.IsNullOrEmpty(target)) throw new InvalidDataException("Missing component destination.");
            }
            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            SessionLog.Current?.Write("Ignoring incomplete component receipt: " + ex.Message);
            return null;
        }
    }

    // Older launchers saved the requested versions before copying. Verify the
    // actual installed files once instead of treating those settings as proof.
    internal ComponentInstaller? Inspect(List<ComponentPackage> packages, IEnumerable<BranchDll> dlls, CancellationToken token)
    {
        var pending = new List<ComponentPackage>();
        foreach (var package in packages)
        {
            token.ThrowIfCancellationRequested();
            if (verifyExisting)
            {
                var candidate = ComponentInstaller.Inspect(root,[package],dlls,Retained,inspectOnly:true);
                if (candidate.MatchesInstallation(token))
                {
                    ulong id = package.Manifest.WorkshopId;
                    retained.Add(names[id],candidate.PlannedComponents[id]);
                    adopted = true;
                    SessionLog.Current?.Write($"Component {id}: verified existing installation, skipping manifest execution.");
                    continue;
                }
            }
            pending.Add(package);
        }
        return pending.Count == 0 ? null : ComponentInstaller.Inspect(root,pending,dlls,Retained);
    }

    // Drop old claims before replacing any files. An interrupted upgrade (or
    // repair of the same version) must not leave the previous version marked good.
    internal void BeforeChanges()
    {
        if (!prune) return;
        Save(retained);
        prune = false;
    }

    internal void Complete(ComponentInstaller? installer)
    {
        if (installer == null && !adopted && !prune) return;
        var result = new Dictionary<string,InstalledComponent>(retained,StringComparer.OrdinalIgnoreCase);
        if (installer != null)
            foreach (var (id,item) in installer.PlannedComponents) result.Add(names[id],item);
        if (result.Count != names.Count) throw new InvalidDataException("Incomplete component installation.");
        Save(result);
    }

    private void Save(Dictionary<string,InstalledComponent> components) =>
        Configuration.SaveAtomicBytes(Configuration.Within(root,RelativePath),
            JsonSerializer.SerializeToUtf8Bytes(new Receipt(components),Json));
}
