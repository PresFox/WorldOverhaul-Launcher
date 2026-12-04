using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal static class SurfaceEditChoiceDialog
{
    internal static async Task<SurfaceDraft?> CreateDraftAsync(Window owner,SurfaceLibrary library,SurfaceEntry entry)
    {
        var choice=await CatalogueItemDialogs.ChooseEditAsync(owner,"surface");
        return choice switch {CatalogueEditChoice.Edit=>library.Edit(entry),CatalogueEditChoice.Copy=>library.CopyDraft(entry),_=>null};
    }
}
