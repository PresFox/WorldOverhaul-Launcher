using Avalonia.Controls;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static class ElectricityPickerEditing
{
    internal static async Task<string?> OpenAsync(Window picker, ElectricityContentLibrary library,
        string runtimeRoot, ElectricityContentEntry? entry, string? category)
    {
        bool CanEdit() => UiAudience.CurrentMode >= LauncherMode.ContentEditor;
        if (!CanEdit() || entry == null && UiAudience.CurrentMode != LauncherMode.ContentCreator) return null;
        if (category is not (null or "overhead" or "underground"))
            throw new ArgumentException("Unknown electricity model category.", nameof(category));
        ElectricityContentDraft draft;
        if (entry == null)
        {
            var entries = library.Load().Where(item => category == null || item.Category == category).ToArray();
            var chooser = new NewContentDialog("electricity model", entries.Select(item =>
                new ContentTemplate(item.Id, item.Name, item.PreviewPath, Type: item.Category,
                    DefinitionDirectory: item.Folder,
                    TopPreviewPath: CatalogueItemDialogs.TopPreviewPath(item.Folder, item.Data))).ToArray(),
                blankTypes: category == null ? [("overhead", "Overhead"), ("underground", "Underground")] : null)
                { Icon = picker.Icon, ShowInTaskbar = false };
            var choice = await chooser.ShowDialog<NewContentChoice?>(picker);
            if (choice == null || UiAudience.CurrentMode != LauncherMode.ContentCreator) return null;
            draft = choice.TemplateId is { } id
                ? library.CopyDraft(entries.Single(item => item.Id == id)) : library.NewDraft(category ?? choice.PropType);
        }
        else
        {
            if (entry.Category != category) throw new IOException("The selected electricity model is incompatible with this definition.");
            if (entry.IsNative) draft = library.CopyDraft(entry);
            else
            {
                var choice = await CatalogueItemDialogs.ChooseEditAsync(picker, "electricity model", "electricity definitions");
                if (choice == CatalogueEditChoice.Cancel || !CanEdit()) return null;
                draft = choice == CatalogueEditChoice.Copy ? library.CopyDraft(entry) : library.Edit(entry);
            }
        }

        var window = new CatalogueEditorWindow
        {
            Name = "ElectricityPickerEditor", Icon = picker.Icon, ShowInTaskbar = false,
            Background = Brush.Parse("#F0E9D8"), Foreground = Brush.Parse("#302D26"), FontSize = 14
        };
        bool approved = false, asking = false;
        ElectricityContentEditor? editor = null;
        void Saved() { approved = true; window.Close(editor?.SavedEntry?.Id); }
        void Cancel() { window.Close(); }
        async Task DiscardAsync()
        {
            if (asking) return;
            asking = true;
            try
            {
                if (await MainWindow.ConfirmCoreAction(window, "Unsaved changes", "Discard your unsaved changes?", "Discard changes"))
                { approved = true; window.Close(); }
            }
            finally { asking = false; }
        }
        using (editor = new ElectricityContentEditor(library, draft, runtimeRoot, Saved, Cancel,
            async () => CanEdit() &&
                await MainWindow.ConfirmCoreAction(window, "Save electricity model",
                    "Saving this catalogue model affects definitions that reference it. Continue?", "Save", "saveAction")))
        {
            window.Content = editor;
            if (editor.Content is CatalogueEditorLayout layout) window.Title = layout.EditorTitle;
            UiAudience.SetMinimumMode(editor, entry == null ? LauncherMode.ContentCreator : LauncherMode.ContentEditor);
            NativeViewerViewport.SetCloseEditorOnInitializationFailure(editor, () => { approved = true; window.Close(); });
            window.Closing += (_, args) =>
            {
                if (approved) return;
                if (editor.IsSaving) { args.Cancel = true; return; }
                if (editor.IsDirty) { args.Cancel = true; _ = DiscardAsync(); }
            };
            return await window.ShowDialog<string?>(picker);
        }
    }
}
