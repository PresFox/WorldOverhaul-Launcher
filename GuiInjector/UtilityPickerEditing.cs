using System.Text.Json.Nodes;
using Avalonia.Controls;

namespace WorldOverhaul.Injector;

internal static class UtilityPickerEditing
{
    internal static async Task<string?> OpenAsync(Window picker, string runtimeRoot, string catalogue,
        string? selected, IReadOnlySet<string> compatible)
    {
        bool creating = selected == null;
        if (UiAudience.CurrentMode < (creating ? LauncherMode.ContentCreator : LauncherMode.ContentEditor)) return null;
        var library = new AssemblyCatalogue(runtimeRoot, catalogue);
        var entries = library.Entries.Where(e => compatible.Contains(library.Id(e))).ToArray();
        AssemblyDraft draft;
        if (creating)
        {
            if (entries.Length == 0) throw new IOException("No compatible model template is available.");
            string Type(JsonObject item) => string.Join(" · ", new[] { "category", "type", "medium" }
                .Select(field => item[field]?.GetValue<string>()).Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.OrdinalIgnoreCase));
            var types = entries.GroupBy(Type).ToArray();
            var templates = entries.Select(e => new ContentTemplate(library.Id(e), e["name"]!.GetValue<string>(), library.Preview(e),
                DefinitionDirectory: library.Folder(e), TopPreviewPath: CatalogueItemDialogs.TopPreviewPath(library.Folder(e), e))).ToArray();
            var chooser = new NewContentDialog("model", templates, blankTypes: types.Length < 2 ? null :
                types.Select(t => (t.Key, DefinitionDraft.Label(t.Key))).ToArray()) { Icon = picker.Icon, ShowInTaskbar = false };
            if (await chooser.ShowDialog<NewContentChoice?>(picker) is not { } choice || UiAudience.CurrentMode != LauncherMode.ContentCreator) return null;
            draft = choice.TemplateId is { } id ? library.Copy(entries.Single(e => library.Id(e) == id)) :
                library.Blank(types.Length == 1 ? types[0].First() : types.Single(t => t.Key == choice.PropType).First());
        }
        else
        {
            var entry = entries.SingleOrDefault(e => library.Id(e) == selected) ?? throw new IOException("Choose a compatible model first.");
            var choice = await CatalogueItemDialogs.ChooseEditAsync(picker, "catalogue model", "definitions");
            if (choice == CatalogueEditChoice.Cancel || UiAudience.CurrentMode < LauncherMode.ContentEditor) return null;
            draft = choice == CatalogueEditChoice.Copy ? library.Copy(entry) : library.Edit(entry);
        }
        using (draft)
        {
            var editor = new AssemblyEditorDialog(draft) { Icon = picker.Icon, ShowInTaskbar = false };
            if (!await editor.ShowDialog<bool>(picker)) return null;
            return draft.SavedId ?? throw new IOException("The saved model did not return its catalogue identity.");
        }
    }
}
