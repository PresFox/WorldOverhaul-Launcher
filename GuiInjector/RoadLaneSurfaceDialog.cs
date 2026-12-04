using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

// Return a catalogue selection only; the owning lane editor commits the draft.
internal sealed class RoadLaneSurfaceDialog : Window
{
    private const string LegacyCatalogueHint="You can select any installed surface. Editing and creating shared surfaces requires the current surface catalogue format.";
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly Action<string?>? preview;
    private readonly SurfaceLibrary library;
    private readonly UniformGrid cards=new(){Name="LaneSurfaceCards",Columns=6,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly List<Bitmap> bitmaps=[];
    private readonly Dictionary<string,Bitmap> previews=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Border> frames=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Border> selectionMarks=new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string,SurfaceEntry> entries=new(StringComparer.OrdinalIgnoreCase);
    private readonly Image createPreview=new(){Stretch=Stretch.UniformToFill,Opacity=.5,ClipToBounds=true};
    private readonly TextBlock error=new(){Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap,IsVisible=false};
    private readonly Button edit=new(){Name="EditLaneSurface",Content="Edit surface",MinHeight=32,Padding=new(16,6),Classes={"editorAction"}};
    private readonly Button apply=new(){Name="ApplyLaneSurface",Content="Apply surface",IsDefault=true,MinHeight=32,Padding=new(16,6),Classes={"editorAction","saveAction"}};
    private readonly Button cancel=new(){Name="CancelLaneSurface",Content="Cancel",IsCancel=true,MinHeight=32,Padding=new(16,6),Classes={"editorAction","secondaryAction"}};
    private string? selected;
    private bool editing,closed;

    internal RoadLaneSurfaceDialog(RoadLayoutDraft layout,RoadLane lane,Action<string?>? preview=null)
    {
        this.layout=layout;this.lane=lane;this.preview=preview;
        UiAudience.SetMinimumMode(edit,LauncherMode.ContentCreator);
        int laneIndex=layout.Lanes.IndexOf(lane);
        if(laneIndex<0)throw new IOException("This lane no longer exists.");
        library=new SurfaceLibrary(layout.Catalogue.Runtime);
        selected=layout.Surface(lane)?.Id;
        Name="LaneSurfacePicker";Title=$"Lane {laneIndex+1} surface";
        Width=800;Height=380;MinWidth=470;MinHeight=280;CanResize=true;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Opened+=(_,_)=>PositionAboveViewer();
        Background=Brush.Parse("#F5EFE1");Foreground=Brush.Parse("#252B26");FontSize=13;

        var panel=new Grid{Margin=new(12),RowDefinitions=new("Auto,*,Auto"),RowSpacing=8};Content=panel;
        panel.Children.Add(new TextBlock{Text=layout.IsGroundFootpath?"Click a surface to preview it on the footpath.":"Click a surface to preview it on the road.",FontSize=13,FontWeight=FontWeight.SemiBold});
        var scroll=new ScrollViewer{Name="LaneSurfaceScroll",Content=cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetRow(scroll,1);panel.Children.Add(scroll);
        cards.SizeChanged+=(_,_)=>cards.Columns=Math.Max(1,(int)(cards.Bounds.Width/122));
        var footer=new StackPanel{Spacing=8};Grid.SetRow(footer,2);panel.Children.Add(footer);
        footer.Children.Add(error);
        footer.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Children={cancel,edit,apply}});
        cancel.Click+=(_,_)=>Close(null);
        edit.Click+=(_,_)=>{if(selected!=null&&entries.TryGetValue(selected,out var entry))_=EditAsync(entry);};
        apply.Click+=(_,_)=>Apply();
        Closing+=(_,e)=>{if(editing)e.Cancel=true;};
        Closed+=(_,_)=>{closed=true;try{preview?.Invoke(null);}finally{ClearCards();}};
        ReloadCards();
    }

    private void PositionAboveViewer()
    {
        if(Owner is not Window owner)return;
        var screen=Screens.ScreenFromWindow(owner)??Screens.Primary;
        double scale=screen?.Scaling??owner.RenderScaling;
        Width=Math.Max(MinWidth,Math.Min(800,owner.ClientSize.Width-24));
        Height=Math.Clamp(owner.ClientSize.Height*.46,MinHeight,380);
        var area=screen?.WorkingArea;
        int x=owner.Position.X+(int)Math.Round((owner.ClientSize.Width-Width)*scale/2);
        int y=owner.Position.Y+(int)Math.Round(28*scale);
        if(area is {} bounds) {
            x=Math.Clamp(x,bounds.X,Math.Max(bounds.X,bounds.Right-(int)Math.Ceiling(Width*scale)));
            y=Math.Clamp(y,bounds.Y,Math.Max(bounds.Y,bounds.Bottom-(int)Math.Ceiling((Height+32)*scale)));
        }
        Position=new PixelPoint(x,y);
    }

    private void ClearCards()
    {
        cards.Children.Clear();frames.Clear();selectionMarks.Clear();createPreview.Source=null;previews.Clear();
        if(createPreview.Parent is Panel previewParent)previewParent.Children.Remove(createPreview);
        foreach(var bitmap in bitmaps)bitmap.Dispose();
        bitmaps.Clear();
    }

    private Bitmap? Thumbnail(string path)
    {
        if(!File.Exists(path))return null;
        try {
            using var stream=File.OpenRead(path);
            var bitmap=Bitmap.DecodeToWidth(stream,160);bitmaps.Add(bitmap);return bitmap;
        }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException){return null;}
    }

    private void ReloadCards()
    {
        entries=layout.Catalogue.LegacySurfaces?new(StringComparer.OrdinalIgnoreCase):
            library.Load().ToDictionary(item=>item.Id,StringComparer.OrdinalIgnoreCase);
        ClearCards();
        foreach(var surface in layout.Catalogue.Surfaces.OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase)) {
            var body=new Grid{RowDefinitions=new("64,30"),RowSpacing=4};
            var bitmap=Thumbnail(surface.Preview);
            if(bitmap!=null)previews[surface.Id]=bitmap;
            body.Children.Add(new Border{Background=Brush.Parse("#E4DCC9"),ClipToBounds=true,Child=bitmap!=null?
                (Control)new Image{Source=bitmap,Stretch=Stretch.UniformToFill}:
                new TextBlock{Text="No preview",FontSize=11,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
            var name=new TextBlock{Text=surface.Name,FontSize=11,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};
            ToolTip.SetTip(name,surface.Name);Grid.SetRow(name,1);body.Children.Add(name);
            var selectedMark=new Border{Name="SelectedSurface_"+surface.Id,Width=22,Height=22,CornerRadius=new(3),Margin=new(3),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false,
                Background=Brush.Parse("#78501F"),BorderBrush=Brush.Parse("#FFF0D6"),BorderThickness=new(1),
                Child=new TextBlock{Text="✓",FontSize=16,FontWeight=FontWeight.Bold,Foreground=Brush.Parse("#FFF0D6"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            body.Children.Add(selectedMark);selectionMarks[surface.Id]=selectedMark;
            var tile=new Button{Name="LaneSurfacePreview_"+surface.Id,Content=body,Padding=new(5),Background=Brushes.Transparent,BorderThickness=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            AutomationProperties.SetName(tile,"Preview "+surface.Name);ToolTip.SetTip(tile,"Preview "+surface.Name+" on this lane");
            tile.Click+=(_,_)=>Choose(surface.Id);
            var frame=new Border{Margin=new(0,0,6,6),CornerRadius=new(4),BorderThickness=new(3),Child=tile};
            AutomationProperties.SetName(frame,surface.Name+" surface");
            frames.Add(surface.Id,frame);cards.Children.Add(frame);
        }
        var createBody=new Grid{RowDefinitions=new("64,30"),RowSpacing=4};
        var previewLayer=new Grid{ClipToBounds=true,Background=Brush.Parse("#D3D9CE"),Children={createPreview}};
        var create=ActionButton("＋ Create new","CreateLaneSurface","saveAction");
        if(layout.Catalogue.LegacySurfaces) {
            create.IsEnabled=false;
            ToolTip.SetShowOnDisabled(create,true);
            ToolTip.SetTip(create,LegacyCatalogueHint);
        }
        create.FontSize=11;create.Padding=new(6,4);create.MinHeight=28;create.HorizontalAlignment=HorizontalAlignment.Center;create.VerticalAlignment=VerticalAlignment.Center;
        create.Click+=(_,_)=>_=EditAsync(null);previewLayer.Children.Add(create);createBody.Children.Add(previewLayer);
        var createLabel=new TextBlock{Text="Create new surface",FontSize=11,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};Grid.SetRow(createLabel,1);createBody.Children.Add(createLabel);
        var createTile=new Border{Margin=new(0,0,6,6),Padding=new(5),CornerRadius=new(4),BorderThickness=new(2),BorderBrush=Brush.Parse("#79A389"),Background=Brush.Parse("#E5EFE5"),Child=createBody};
        UiAudience.SetMinimumMode(createTile,LauncherMode.ContentCreator);cards.Children.Add(createTile);
        RefreshSelection();
    }

    private static Button ActionButton(string text,string name,string? style=null)
    {
        var button=new Button{Name=name,Content=text,MinHeight=32,Padding=new(9,6),FontSize=13,
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,Classes={"editorAction"}};
        if(style!=null)button.Classes.Add(style);
        AutomationProperties.SetName(button,text);return button;
    }

    private void RefreshSelection()
    {
        var current=layout.Catalogue.Surfaces.FirstOrDefault(surface=>surface.Id==selected);
        foreach(var (id,frame) in frames) {
            bool active=id==selected;
            frame.Background=Brush.Parse(active?"#EBDBB6":"#F8F3E8");
            frame.BorderBrush=Brush.Parse(active?"#78501F":"#CEC4AD");
            selectionMarks[id].IsVisible=active;
            AutomationProperties.SetHelpText(frame.Child!,active?"Selected surface":"Click to preview this surface");
        }
        apply.IsEnabled=!editing&&!error.IsVisible&&current!=null;
        var entry=selected==null?null:entries.GetValueOrDefault(selected);
        edit.IsEnabled=!editing&&entry!=null;
        ToolTip.SetShowOnDisabled(edit,true);
        ToolTip.SetTip(edit,layout.Catalogue.LegacySurfaces?LegacyCatalogueHint:
            entry?.IsCustom==false?"Choose whether to edit this shared surface or create a copy.":"Edit the selected surface in the shared catalogue.");
        createPreview.Source=selected!=null&&previews.TryGetValue(selected,out var bitmap)?bitmap:previews.Values.FirstOrDefault();
    }

    private bool Choose(string id)
    {
        if(editing||closed)return false;
        try {
            if(!layout.Lanes.Contains(lane))throw new IOException("This lane no longer exists.");
            if(!layout.Catalogue.Surfaces.Any(surface=>surface.Id==id))throw new IOException("This surface is no longer available.");
            preview?.Invoke(id);selected=id;Error(null);return true;
        }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException){Error(ex.Message);return false;}
    }

    private void Apply()
    {
        if(selected!=null&&Choose(selected))Close(selected);
    }

    private void Error(string? message)
    {
        error.Text=message??"";error.IsVisible=message!=null;RefreshSelection();
    }

    private async Task EditAsync(SurfaceEntry? entry)
    {
        if(editing||closed)return;
        editing=true;cards.IsEnabled=false;cancel.IsEnabled=false;RefreshSelection();
        string? savedId=null;
        try {
            SurfaceDraft draft;
            if(entry==null) {
                var entries=library.Load();
                var choice=await new NewContentDialog("surface",entries.Select(item=>new ContentTemplate(item.Id,item.Name,item.PreviewPath,
                    DefinitionDirectory:item.Folder)).ToArray()){Icon=Icon}.ShowDialog<NewContentChoice?>(this);
                if(choice==null||closed)return;
                draft=choice.TemplateId==null?library.NewDraft():library.CopyDraft(entries.Single(item=>item.Id==choice.TemplateId));
            }else {
                var chosen=await SurfaceEditChoiceDialog.CreateDraftAsync(this,library,entry);
                if(chosen==null||closed)return;
                draft=chosen;
            }
            if(!await new SurfaceEditorDialog(library,draft){Icon=Icon}.ShowDialog<bool>(this)||closed)return;
            // Use the catalogue's existing reader; refreshing a surface must not
            // overwrite the lane draft or its other asset selections.
            var refreshed=new RoadCatalogue(layout.Catalogue.Runtime,layout.Catalogue.ViewingEra,footpath:layout.Catalogue.Footpath);
            if(!refreshed.Surfaces.Any(item=>item.Id==draft.Id))throw new IOException("The saved surface could not be reloaded.");
            layout.Catalogue.Surfaces.Clear();layout.Catalogue.Surfaces.AddRange(refreshed.Surfaces);
            selected=draft.Id;ReloadCards();savedId=draft.Id;Error(null);
        }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException){Error(ex.Message);}
        finally{editing=false;cards.IsEnabled=true;cancel.IsEnabled=true;RefreshSelection();}
        if(savedId!=null)Choose(savedId);
    }
}
