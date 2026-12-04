using System.Text;

namespace WorldOverhaul.Injector;

internal sealed record ComponentConfigMenuEntry(string ComponentId, string Label, bool Enabled,
    string DescriptorPath, string? Error);
internal sealed record ComponentConfigMenuSnapshot(IReadOnlyList<ComponentConfigMenuEntry> Entries, string? Warning);

// The host calls Save under its preparation lease and checks that the selected
// installation/branch still match. The descriptor document retains settings-byte
// conflict detection; this session additionally protects the component binding.
internal sealed class ComponentConfigMenuSession
{
    internal ComponentConfigMenuEntry Entry { get; }
    internal ModConfigDocument Document { get; }
    private readonly Action validate;
    internal ComponentConfigMenuSession(ComponentConfigMenuEntry entry, ModConfigDocument document, Action validate)
        => (Entry, Document, this.validate) = (entry, document, validate);
    internal void Validate() => validate();
    internal void Save() { Validate(); Document.Save(); }
}

internal static class ComponentConfigMenus
{
    internal const int MaximumDescriptorBytes = 256 * 1024;

    internal static ComponentConfigMenuSnapshot Read(string runtimeRoot, string releaseBranch)
    {
        if (!Experimental(releaseBranch)) return new([], null);
        try
        {
            string root = Path.GetFullPath(runtimeRoot);
            string registry = Configuration.Within(root, ExperimentalPackages.FileName);
            if (!File.Exists(registry)) return new([], null);
            var entries = new List<ComponentConfigMenuEntry>();
            foreach (var component in Registrations(root).OrderBy(x => x.LoadOrder).ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
            {
                string descriptorPath = Path.Combine(root, "bin-exp", component.Id + ".menu");
                try
                {
                    descriptorPath = DescriptorPath(root, component.Id);
                    if (!File.Exists(descriptorPath)) continue;
                    RequireBinary(root, component);
                    var descriptor = Parse(ReadBytes(descriptorPath, MaximumDescriptorBytes), descriptorPath);
                    // Check the host-supplied root too, even if settings.ini is
                    // not yet present. A component cannot redirect its writes.
                    Configuration.Within(root, "config/" + component.Id + "/" + descriptor.File);
                    entries.Add(Entry(component, descriptorPath, descriptor));
                }
                catch (Exception ex) when (Expected(ex))
                {
                    entries.Add(new(component.Id, component.Id, component.Enabled, descriptorPath, ex.Message));
                }
            }
            return new(entries, null);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return new([], "Could not discover component settings: " + ex.Message);
        }
    }

    internal static ComponentConfigMenuSession Open(string runtimeRoot, string releaseBranch, string componentId)
    {
        if (!Experimental(releaseBranch)) throw new InvalidDataException("Component menu pages are available on the Experimental branch.");
        if (!ComponentSwitches.ValidId(componentId)) throw new InvalidDataException("Invalid component ID: " + componentId);
        string root = Path.GetFullPath(runtimeRoot);
        var component = Find(root, componentId);
        RequireBinary(root, component);
        string path = DescriptorPath(root, component.Id);
        byte[] bytes = ReadBytes(path, MaximumDescriptorBytes);
        var descriptor = Parse(bytes, path);
        string configRoot = Configuration.Within(root, "config/" + component.Id);
        Configuration.Within(root, "config/" + component.Id + "/" + descriptor.File);
        var document = new ModConfigDocument(configRoot, descriptor, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["mod"] = root,
            ["game"] = Directory.GetParent(root)?.FullName ?? throw new InvalidDataException("The runtime directory has no game directory.")
        });
        void Validate()
        {
            // Unrelated component registrations may legitimately change while
            // this page is open; only this exact parsed mapping is bound.
            if (Find(root, component.Id) != component)
                throw new IOException("This component registration changed. Reopen its settings page before saving.");
            RequireBinary(root, component);
            if (!ReadBytes(DescriptorPath(root, component.Id), MaximumDescriptorBytes).SequenceEqual(bytes))
                throw new IOException("This component menu changed. Reopen its settings page before saving.");
            Configuration.Within(root, "config/" + component.Id + "/" + descriptor.File);
        }
        Validate();
        return new(Entry(component, path, descriptor), document, Validate);
    }

    private static bool Experimental(string branch) => branch.Equals("experimental", StringComparison.OrdinalIgnoreCase);
    private static bool Expected(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    private static string DescriptorPath(string root, string id) => Configuration.Within(root, "bin-exp/" + id + ".menu");
    private static IReadOnlyList<ExperimentalPackageEntry> Registrations(string root)
    {
        string path = Configuration.Within(root, ExperimentalPackages.FileName);
        return ExperimentalPackages.Parse(Text(ReadBytes(path, 1024 * 1024)));
    }
    private static ExperimentalPackageEntry Find(string root, string id)
        => Registrations(root).SingleOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("This component is no longer registered: " + id);
    private static void RequireBinary(string root, ExperimentalPackageEntry component)
    {
        string binary = Configuration.Within(root, component.Binary);
        if (!File.Exists(binary)) throw new FileNotFoundException("The registered component DLL is missing: " + component.Binary, binary);
    }
    private static ComponentConfigMenuEntry Entry(ExperimentalPackageEntry component, string path, ModConfigDescriptor descriptor)
        => new(component.Id, descriptor.Items.FirstOrDefault(x => x.Kind == "HEADER")?.Text ?? component.Id,
            component.Enabled, path, null);
    private static ModConfigDescriptor Parse(byte[] bytes, string path) => ModConfigDescriptor.Parse(Text(bytes), path);
    private static string Text(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
    private static byte[] ReadBytes(string path, int maximum)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > maximum) throw new InvalidDataException($"{path}: File exceeds the {maximum / 1024} KiB limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException("The file changed while it was read: " + path);
        return bytes;
    }
}
