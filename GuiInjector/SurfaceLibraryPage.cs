using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

// Surface overview page. It is opened from the Create content "Surfaces" tile
// rather than through the navigation menu, so it clears and titles the page
// itself and owns its preview bitmap lifetime through leaveDefinitionEditor.
public sealed partial class MainWindow
{
    private const int SurfaceCardSize = 130;
    private readonly List<Bitmap> surfacePreviewBitmaps = [];
    private bool surfaceLibraryBusy;
    private string? surfaceLibraryError;
    private TextBlock? surfaceErrorText;

    private void DisposeSurfacePreviews()
    {
        foreach (var bitmap in surfacePreviewBitmaps) bitmap.Dispose();
        surfacePreviewBitmaps.Clear();
    }

    private Bitmap? SurfacePreview(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            // Decode to a small card size instead of retaining full 2048px previews.
            using var stream = File.OpenRead(path);
            var bitmap = Bitmap.DecodeToWidth(stream, 220);
            surfacePreviewBitmaps.Add(bitmap);
            return bitmap;
        }
        catch (Exception ex) { log.Write("Surface preview unavailable: " + ex.Message); return null; }
    }

    private void ShowSurfaceError(string message)
    {
        surfaceLibraryError = message;
        if (surfaceErrorText != null) { surfaceErrorText.Text = message; surfaceErrorText.IsVisible = message.Length > 0; }
    }

    private void SurfaceLibraryOverview()
    {
        DisposeSurfacePreviews();
        surfaceLibraryError = null;
        surfaceLibraryBusy = false;
        definitionDirty = null;
        leaveDefinitionEditor = () =>
        {
            leaveDefinitionEditor = null;
            DisposeSurfacePreviews();
        };
        page.Children.Clear();

        var heading = new StackPanel { Spacing = 6 };
        heading.Children.Add(new TextBlock { Text = "Surfaces", Classes = { "heading" }, Margin = new(0) });
        heading.Children.Add(Text("Browse the installed road, footpath and divider surfaces. Edit any surface. Only surfaces you add can be removed."));
        page.Children.Add(heading);

        var add = new Button { Name = "AddSurface", Content = "+ Add surface", Classes = { "editorAction", "saveAction" },
            FontSize = 20, FontWeight = FontWeight.SemiBold, Padding = new(30,16), MinWidth = 300, MinHeight = 58,
            HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(add, "Add surface");
        add.Click += async (_, _) => await AddSurface();
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new(0,2,0,2) };
        addRow.Children.Add(add);
        page.Children.Add(addRow);

        surfaceErrorText = new TextBlock { Name = "SurfaceLibraryError", Foreground = Brush.Parse("#9C352A"),
            TextWrapping = TextWrapping.Wrap, IsVisible = surfaceLibraryError != null, Text = surfaceLibraryError ?? "" };
        page.Children.Add(surfaceErrorText);

        SurfaceLibrary library;
        IReadOnlyList<SurfaceEntry> entries;
        try
        {
            library = new SurfaceLibrary(RuntimeRoot);
            entries = library.Load();
        }
        catch (Exception ex)
        {
            log.WriteException("Surface catalogue unavailable", ex);
            page.Children.Add(Panel(Text("The surface catalogue could not be read: " + ex.Message)));
            return;
        }

        int custom = entries.Count(entry => entry.IsCustom);
        page.Children.Add(Text($"{entries.Count} surfaces installed · {custom} custom · {entries.Count - custom} native", true));

        var wrap = new Avalonia.Controls.Primitives.UniformGrid { Name="SurfaceCards",Columns=4,Margin = new(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Stretch };
        wrap.SizeChanged+=(_,_)=>wrap.Columns=Math.Max(1,(int)(wrap.Bounds.Width/190));
        if (entries.Count == 0) wrap.Children.Add(Text("No surfaces are installed."));
        foreach (var entry in entries.OrderBy(entry => entry.IsCustom ? 1 : 0).ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase))
            wrap.Children.Add(SurfaceCard(library, entry));
        page.Children.Add(wrap);
    }

    private Control SurfaceCard(SurfaceLibrary library, SurfaceEntry entry)
    {
        var body = new Grid { RowDefinitions=new("130,38,30,Auto"),RowSpacing=6 };
        var frame = new Border { Height = SurfaceCardSize, Background = Brush.Parse("#E4DCC9"),
            BorderBrush = Brush.Parse("#B9AE93"), BorderThickness = new(1), ClipToBounds = true };
        var preview = SurfacePreview(entry.PreviewPath);
        frame.Child = preview != null
            ? new Image { Source = preview, Height = SurfaceCardSize, Stretch = Stretch.UniformToFill }
            : new TextBlock { Text = "No preview", FontSize = 13, Foreground = Brush.Parse("#706855"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(frame);
        var name=new TextBlock { Text = entry.Name, FontSize = 14, FontWeight = FontWeight.SemiBold,TextWrapping = TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis };Grid.SetRow(name,1);body.Children.Add(name);
        var source=new TextBlock { Text = "Source: " + entry.Source, TextWrapping=TextWrapping.Wrap, Foreground=Brush.Parse("#514633"), FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis };Grid.SetRow(source,2);body.Children.Add(source);
        {
            var actions = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
            var edit = EditorActionButton("Edit", () => _ = EditSurface(library, entry));
            edit.Name = "EditSurface_" + entry.Id; edit.FontSize = 13; edit.Padding = new(8,6);
            var remove = EditorActionButton("Remove", () => _ = RemoveSurface(library, entry));
            remove.Classes.Add("dangerAction");
            remove.Name = "RemoveSurface_" + entry.Id; remove.FontSize = 13; remove.Padding = new(8,6);
            actions.Children.Add(edit);
            if(entry.IsCustom){Grid.SetColumn(remove, 1); actions.Children.Add(remove);}
            else Grid.SetColumnSpan(edit,2);
            Grid.SetRow(actions,3);body.Children.Add(actions);
        }
        var card = new Border { Margin = new(0,0,10,10), Padding = new(10),
            Background = Brush.Parse("#F8F3E8"), BorderBrush = Brush.Parse("#CEC4AD"), BorderThickness = new(1),
            CornerRadius = new(3), Child = body };
        Avalonia.Automation.AutomationProperties.SetName(card, entry.Name + (entry.IsCustom ? " custom surface" : " native surface"));
        return card;
    }

    private async Task AddSurface()
    {
        if (surfaceLibraryBusy) return;
        SurfaceLibrary library;
        SurfaceDraft draft;
        try {
            library = new SurfaceLibrary(RuntimeRoot);
            var entries=library.Load();
            var choice=await new NewContentDialog("surface",entries.Select(e=>new ContentTemplate(e.Id,e.Name,e.PreviewPath,
                DefinitionDirectory:e.Folder)).ToArray()){Icon=Icon,ShowInTaskbar=false}.ShowDialog<NewContentChoice?>(this);
            if(choice==null)return;
            draft=choice.TemplateId==null?library.NewDraft():library.CopyDraft(entries.Single(e=>e.Id==choice.TemplateId));
        }
        catch (Exception ex) { ShowSurfaceError("A new surface could not be started: " + ex.Message); return; }
        await OpenSurfaceEditor(library, draft);
    }

    private async Task EditSurface(SurfaceLibrary library, SurfaceEntry entry)
    {
        if (surfaceLibraryBusy) return;
        SurfaceDraft draft;
        try {
            var chosen=await SurfaceEditChoiceDialog.CreateDraftAsync(this,library,entry);
            if(chosen==null)return;
            draft=chosen;
        }
        catch (Exception ex) { ShowSurfaceError("This surface could not be opened for editing: " + ex.Message); return; }
        await OpenSurfaceEditor(library, draft);
    }

    private async Task OpenSurfaceEditor(SurfaceLibrary library, SurfaceDraft draft)
    {
        try
        {
            var dialog = new SurfaceEditorDialog(library, draft);
            if (await dialog.ShowDialog<bool>(this)) SurfaceLibraryOverview();
        }
        catch (Exception ex)
        {
            log.WriteException("Surface editor failed", ex);
            ShowSurfaceError("The surface editor could not be opened: " + ex.Message);
        }
    }

    private async Task RemoveSurface(SurfaceLibrary library, SurfaceEntry entry)
    {
        if (surfaceLibraryBusy) return;
        // Reuses the shared Core confirmation dialog (Cancel/one danger action).
        if (!await ConfirmCoreAction(this, "Remove surface",
            "Remove \"" + entry.Name + "\"? The surface folder is archived on disk. Definitions that already reference it are not changed.",
            "Remove")) return;
        surfaceLibraryBusy = true;
        try
        {
            await Task.Run(() => library.Remove(entry));
            SurfaceLibraryOverview();
        }
        catch (Exception ex)
        {
            log.WriteException("Surface removal failed", ex);
            ShowSurfaceError("This surface could not be removed: " + ex.Message);
        }
        finally { surfaceLibraryBusy = false; }
    }
}
