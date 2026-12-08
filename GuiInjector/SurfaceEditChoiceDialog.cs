using Avalonia.Controls;

namespace WorldOverhaul.Injector;

internal static class SurfaceEditChoiceDialog
{
    internal static async Task<SurfaceDraft?> NewDraftAsync(Window owner,SurfaceLibrary library)
    {
        var entries=library.Load();
        var choice=await new NewContentDialog("surface",entries.Select(entry=>new ContentTemplate(
            entry.Id,entry.Name,entry.PreviewPath,DefinitionDirectory:entry.Folder)).ToArray())
            {Icon=owner.Icon,ShowInTaskbar=false}.ShowDialog<NewContentChoice?>(owner);
        return choice==null?null:choice.TemplateId==null?library.NewDraft():library.CopyDraft(entries.Single(entry=>entry.Id==choice.TemplateId));
    }

    internal static async Task<SurfaceDraft?> CreateDraftAsync(Window owner,SurfaceLibrary library,SurfaceEntry entry)
    {
        var choice=await CatalogueItemDialogs.ChooseEditAsync(owner,"surface");
        return choice switch {CatalogueEditChoice.Edit=>library.Edit(entry),CatalogueEditChoice.Copy=>library.CopyDraft(entry),_=>null};
    }
}
