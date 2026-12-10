using Avalonia.Controls;

namespace WorldOverhaul.Injector;

internal static class CatalogueEditorTarget
{
    private static readonly Dictionary<string, RoadContentKind> RoadCatalogues = new()
    {
        ["lights"] = RoadContentKind.Lights,
        ["props"] = RoadContentKind.Props,
        ["barriers"] = RoadContentKind.Barriers,
        ["tree_holes"] = RoadContentKind.TreeHoles,
        ["tram_poles"] = RoadContentKind.TramPoles,
        ["trolley_poles"] = RoadContentKind.TrolleyPoles
    };

    internal static async Task Open(MainWindow owner, string runtimeRoot, string catalogue, string asset)
    {
        string family = catalogue.ToLowerInvariant();
        if (family == "surfaces")
        {
            var library = new SurfaceLibrary(runtimeRoot);
            var entry = Find(library.Load(), family, asset, e => e.Id, e => e.Name);
            await Show(new SurfaceEditorDialog(library, library.Edit(entry)));
        }
        else if (RoadCatalogues.TryGetValue(family, out var kind))
        {
            var library = new RoadContentLibrary(runtimeRoot);
            var entry = Find(library.Load(kind), family, asset, e => e.Id, e => e.Name);
            await Show(new RoadContentEditorDialog(library, library.Edit(entry), runtimeRoot));
        }
        else if (family == "rail_classes")
        {
            var library = new RailClassLibrary(runtimeRoot);
            var entry = Find(library.Load(), family, asset, e => e.Id, e => e.Name);
            await owner.OpenRailClassEditor(library, library.Edit(entry));
        }
        else if (family == "trees")
        {
            var library = new TreeContentLibrary(runtimeRoot);
            var entry = Find(library.Load(), family, asset, e => e.Reference, e => e.Name);
            await owner.OpenTreeContentEditor(library, library.EditShared(entry));
        }
        else if (family == "electricity")
        {
            var library = new ElectricityContentLibrary(runtimeRoot);
            var entry = Find(library.Load(), family, asset, e => e.Id, e => e.Name);
            var draft = entry.IsNative ? library.CopyDraft(entry) : library.Edit(entry);
            await owner.OpenElectricityContentEditor(library, draft);
        }
        else if (AssemblyCatalogue.Families.ContainsKey(family))
        {
            var library = new AssemblyCatalogue(runtimeRoot, family);
            var entry = Find(library.Entries, family, asset, library.Id, e => (string?)e["name"] ?? "");
            using var draft = library.Edit(entry);
            await Show(new AssemblyEditorDialog(draft));
        }
        else
        {
            var names = RoadCatalogues.Keys.Concat(AssemblyCatalogue.Families.Keys)
                .Concat(["surfaces", "trees", "electricity", "rail_classes"]).Order(StringComparer.Ordinal);
            throw new InvalidDataException($"Unknown asset catalogue '{catalogue}'. Choose from {string.Join(", ", names)}.");
        }

        Task Show(Window editor)
        {
            editor.Icon = owner.Icon;
            return editor.ShowDialog<bool>(owner);
        }
    }

    internal static T Find<T>(IEnumerable<T> entries, string catalogue, string asset,
        Func<T, string> reference, Func<T, string> displayName)
    {
        var matches = entries.Where(entry =>
            reference(entry).Equals(asset, StringComparison.OrdinalIgnoreCase) ||
            displayName(entry).Equals(asset, StringComparison.OrdinalIgnoreCase)).ToArray();
        var references = matches.Where(entry => reference(entry).Equals(asset, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (references.Length == 1) return references[0];
        if (matches.Length == 1) return matches[0];
        if (matches.Length == 0)
            throw new InvalidDataException($"No asset named '{asset}' in '{catalogue}'. Use a catalogue reference or display name.");
        throw new InvalidDataException($"'{asset}' is ambiguous in '{catalogue}'. Matching references: {string.Join(", ", matches.Select(reference))}.");
    }
}
