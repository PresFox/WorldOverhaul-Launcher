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

    internal static ComponentConfigMenuSnapshot Read(string runtimeRoot,
        IReadOnlyDictionary<string, ComponentCardInfo>? cards = null)
    {
        try
        {
            string root = Path.GetFullPath(runtimeRoot);
            string registry = Configuration.Within(root, ExperimentalPackages.FileName);
            if (!File.Exists(registry)) return new([], null);
            var entries = new List<ComponentConfigMenuEntry>();
            foreach (var component in Registrations(root).OrderBy(x => x.LoadOrder).ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
            {
                var card = cards?.GetValueOrDefault(component.Id);
                string descriptorPath = card?.MenuFile ?? RelativeDescriptor(component);
                if (descriptorPath.Length == 0) continue;
                try
                {
                    descriptorPath = Configuration.Within(root, descriptorPath);
                    var source = ReadDescriptor(descriptorPath, card == null ? component.Id : null);
                    if (source is null) continue;
                    RequireBinary(root, component);
                    descriptorPath = source.Value.Name;
                    var descriptor = Parse(source.Value.Bytes, descriptorPath);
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

    internal static ComponentConfigMenuSession Open(string runtimeRoot, string componentId, bool useCard = false)
    {
        if (!ComponentSwitches.ValidId(componentId)) throw new InvalidDataException("Invalid component ID: " + componentId);
        string root = Path.GetFullPath(runtimeRoot);
        var component = Find(root, componentId);
        RequireBinary(root, component);
        string? CardMenu() => useCard ? ComponentCardInfo.TryRead(root, component.Id, component.Binary)?.MenuFile : null;
        string? selectedMenu = CardMenu();
        string relative = selectedMenu ?? RelativeDescriptor(component);
        if (relative.Length == 0) throw new InvalidDataException("This component has no settings menu.");
        string path = Configuration.Within(root, relative);
        string? fallback = selectedMenu == null ? component.Id : null;
        var source = ReadDescriptor(path, fallback) ?? throw new FileNotFoundException("Component menu missing: " + path, path);
        var descriptor = Parse(source.Bytes, source.Name);
        string configRoot = Configuration.Within(root, "config/" + component.Id);
        Configuration.Within(root, "config/" + component.Id + "/" + descriptor.File);
        var document = new ModConfigDocument(configRoot, descriptor, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["mod"] = root,
            ["game"] = Directory.GetParent(root)?.FullName ?? throw new InvalidDataException("The runtime directory has no game directory.")
        }, droneCamSettings: component.Id.Equals("dronecam", StringComparison.OrdinalIgnoreCase) &&
            descriptor.File.Equals("settings.ini", StringComparison.OrdinalIgnoreCase));
        void Validate()
        {
            // Unrelated component registrations may legitimately change while
            // this page is open; only this exact parsed mapping is bound.
            if (Find(root, component.Id) != component)
                throw new IOException("This component registration changed. Reopen its settings page before saving.");
            RequireBinary(root, component);
            if (CardMenu() != selectedMenu)
                throw new IOException("This component's menu location changed. Reopen Other before saving.");
            var current = ReadDescriptor(Configuration.Within(root, relative), fallback);
            if (current is null || current.Value.Name != source.Name || !current.Value.Bytes.SequenceEqual(source.Bytes))
                throw new IOException("This component menu changed. Reopen its settings page before saving.");
            Configuration.Within(root, "config/" + component.Id + "/" + descriptor.File);
        }
        Validate();
        return new(Entry(component, source.Name, descriptor), document, Validate);
    }

    private static bool Expected(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    private static string RelativeDescriptor(ExperimentalPackageEntry component) =>
        Path.Combine(Path.GetDirectoryName(component.Binary)!, component.Id + ".menu");
    private static IReadOnlyList<ExperimentalPackageEntry> Registrations(string root) =>
        ExperimentalPackages.Parse(ExperimentalPackages.ReadText(root));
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
    private static (string Name, byte[] Bytes)? ReadDescriptor(string path, string? componentId)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return (path, ReadBytes(file, path));
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        string? descriptor = componentId?.ToLowerInvariant() switch {
            "diagnostics" => "WorldOverhaul.Diagnostics.menu",
            "dronecam" => "WorldOverhaul.DroneCam.menu",
            "worldlight" => "WorldOverhaul.WorldLight.menu",
            _ => null
        };
        if (descriptor == null) return null;
        using var resource = typeof(ComponentConfigMenus).Assembly.GetManifestResourceStream(descriptor)
            ?? throw new InvalidDataException($"The launcher is missing its embedded {componentId} menu.");
        return (descriptor, ReadBytes(resource, descriptor));
    }

    private static byte[] ReadBytes(Stream stream, string path)
    {
        if (stream.Length > MaximumDescriptorBytes) throw new InvalidDataException($"{path}: File exceeds the {MaximumDescriptorBytes / 1024} KiB limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException("The file changed while it was read: " + path);
        return bytes;
    }
}
