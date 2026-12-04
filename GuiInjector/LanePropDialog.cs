using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed record LanePropDialogResult(LanePropPlacement? Placement);

// Barriers and furniture share the same one-placement mesh contract. Keep the
// Lights picker layout and catalogue editor lifecycle for both sibling flows.
internal sealed class LanePropDialog : Window
{
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly string runtime, openingText, prefix, noun;
    private readonly LanePropKind kind;
    private readonly RoadContentKind contentKind;
    private readonly RoadContentLibrary library;
    private readonly CoreEraRanges years;
    private readonly Action<string?> preview;
    private readonly Action? catalogueSaved;
    private readonly WrapPanel choices=new(){Orientation=Orientation.Horizontal};
    private readonly Grid previews=new(){ColumnSpacing=10};
    private readonly Grid placement=new(){ColumnDefinitions=new("Auto,*,Auto"),RowDefinitions=new("Auto,Auto"),ColumnSpacing=8,RowSpacing=5};
    private readonly LanePropPlacementStrip strip;
    private readonly NumericUpDown spacing,startSpacing,rotation;
    private readonly TextBlock error=new(){Foreground=Brush.Parse("#963C30"),FontSize=12,TextWrapping=TextWrapping.Wrap,IsVisible=false};
    private readonly Button edit,apply;
    private readonly List<(Button Button,double Fraction)> placementButtons=[];
    private readonly List<Bitmap> bitmaps=[];
    private IReadOnlyList<RoadContentEntry> entries=[];
    private LanePropPlacement? candidate,previous;
    private bool syncing,editing,closed;

    internal LanePropDialog(RoadLayoutDraft layout,RoadLane lane,string runtime,LanePropKind kind,Action<string?> preview,Action? catalogueSaved=null)
    {
        this.layout=layout;this.lane=lane;this.runtime=runtime;this.kind=kind;this.preview=preview;this.catalogueSaved=catalogueSaved;
        prefix=kind==LanePropKind.Barrier?"LaneBarrier":"LaneFurniture";noun=kind==LanePropKind.Barrier?"barrier":"furniture";
        contentKind=kind==LanePropKind.Barrier?RoadContentKind.Barriers:RoadContentKind.Props;
        openingText=layout.Draft.Text;candidate=layout.ReadLaneProp(lane,kind)?.Copy();previous=candidate?.Copy();
        library=new(runtime);years=CoreEraRanges.Read(runtime);
        Title=kind==LanePropKind.Barrier?"Barriers":"Street furniture";Name=prefix+"Picker";
        Width=1000;Height=620;MinWidth=850;MinHeight=550;CanResize=true;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F0E9D8");Foreground=Brush.Parse("#252B26");FontSize=13;
        choices.Name=prefix+"Choices";previews.Name=prefix+"Previews";placement.Name=prefix+"Placement";error.Name=prefix+"Error";
        spacing=Number(prefix+"Spacing",.01m,10000,1);startSpacing=Number(prefix+"StartSpacing",0,10000,1);rotation=Number(prefix+"Rotation",-36000,36000,5);
        var root=new Grid{RowDefinitions=new("*,Auto,Auto"),Margin=new(16),RowSpacing=10};Content=root;
        var body=new Grid{RowDefinitions=new("Auto,Auto,220,Auto"),RowSpacing=10};
        root.Children.Add(new ScrollViewer{Content=body,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        body.Children.Add(new TextBlock{Text=Title,FontSize=21,FontWeight=FontWeight.SemiBold});
        Grid.SetRow(choices,1);body.Children.Add(choices);Grid.SetRow(previews,2);body.Children.Add(previews);
        var positionHeader=new DockPanel {LastChildFill=true};
        var positions=new StackPanel {Orientation=Orientation.Horizontal,Spacing=4};
        foreach(var (label,fraction) in new[]{("Left",-.5),("Center",0.0),("Right",.5)}) {
            var button=Button(label,prefix+"Position"+label,()=>SetLanePosition(fraction));
            button.FontSize=12;button.MinHeight=28;button.Padding=new(8,3);
            ToolTip.SetTip(button,fraction==0?"Place the base at the centre of this lane.":fraction<0
                ?"Fit the base inside the left edge (top of this strip).":"Fit the base inside the right edge (bottom of this strip).");
            placementButtons.Add((button,fraction));positions.Children.Add(button);
        }
        DockPanel.SetDock(positions,Dock.Right);positionHeader.Children.Add(positions);
        positionHeader.Children.Add(Label("Position on lane"));Grid.SetColumn(positionHeader,1);placement.Children.Add(positionHeader);
        strip=new(layout,lane,kind);Grid.SetRow(strip,1);Grid.SetColumn(strip,1);placement.Children.Add(strip);
        Height=Math.Clamp(490+strip.Height,MinHeight,760);
        var arrows=new StackPanel{Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        arrows.Children.Add(Button("↑",prefix+"MoveUp",()=>Nudge(-.1)));arrows.Children.Add(Button("↓",prefix+"MoveDown",()=>Nudge(.1)));
        Grid.SetRow(arrows,1);placement.Children.Add(arrows);
        var numbers=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center};
        var distances=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={new StackPanel{Spacing=4,Children={Label("Spacing (m)"),spacing}},new StackPanel{Spacing=4,Children={Label("Start distance (m)"),startSpacing}}}};numbers.Children.Add(distances);
        ToolTip.SetTip(startSpacing,"Absolute distance from the segment start to the first placement; 0 starts at the beginning.");numbers.Children.Add(Label("Rotation (°)"));numbers.Children.Add(rotation);
        Grid.SetRow(numbers,1);Grid.SetColumn(numbers,2);placement.Children.Add(numbers);Grid.SetRow(placement,3);body.Children.Add(placement);
        Grid.SetRow(error,1);root.Children.Add(error);
        var footer=new Grid{ColumnDefinitions=new("Auto,*,Auto,Auto"),ColumnSpacing=8,Margin=new(0,4,0,0)};
        edit=Button(kind==LanePropKind.Barrier?"✎  Edit this barrier":"✎  Edit this prop","Edit"+prefix,async()=>await EditAsync(false),null);UiAudience.SetMinimumMode(edit,LauncherMode.ContentCreator);footer.Children.Add(edit);
        var notice=new TextBlock{Name=prefix+"LivePreviewNotice",Text="Changes will be visible on the preview right away",FontSize=12,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(10,0)};
        Grid.SetColumn(notice,1);footer.Children.Add(notice);
        var cancel=Button("Cancel","Cancel"+prefix,()=>Close());Grid.SetColumn(cancel,2);footer.Children.Add(cancel);
        apply=Button("Apply","Apply"+prefix,Apply,"saveAction");
        Grid.SetColumn(apply,3);footer.Children.Add(apply);Grid.SetRow(footer,2);root.Children.Add(footer);
        foreach(var input in new[]{spacing,startSpacing,rotation}) {
            input.ValueChanged+=(_,_)=>{if(!syncing)ChangeNumbers();};
            input.PropertyChanged+=(_,args)=>{if(args.Property==NumericUpDown.TextProperty&&!syncing&&candidate!=null)Error(ValidNumbers()?null:"Enter positive spacing, a nonnegative start distance and valid rotation.");};
        }
        KeyDown+=(_,args)=>{if(args.Key==Key.Escape&&!editing){args.Handled=true;Close();}};
        Closing+=(_,args)=>{if(editing)args.Cancel=true;};
        Closed+=(_,_)=>{closed=true;preview(null);DisposePreviews();strip.Dispose();};
        Reload();DrawChoices();DrawPreviews();SyncPlacement();UpdateEnabled();
    }
    private static TextBlock Label(string text)=>new(){Text=text,VerticalAlignment=VerticalAlignment.Center};
    private static NumericUpDown Number(string name,decimal min,decimal max,decimal increment)=>new(){Name=name,Minimum=min,Maximum=max,Increment=increment,Width=90,ClipValueToMinMax=false,FormatString="0.##",ShowButtonSpinner=false};
    private static Button Button(string text,string name,Action action,string? role="secondaryAction")
    {
        var button=new Button{Name=name,Content=text,Padding=new(9,5),MinHeight=30,FontSize=13,
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,
            CornerRadius=new(3),Classes={"editorAction"}};
        if(role!=null)button.Classes.Add(role);
        button.Click+=(_,_)=>action();return button;
    }
    private RoadContentEntry? Entry=>candidate==null?null:entries.FirstOrDefault(e=>e.Id==candidate.CatalogueId);
    private bool FootpathBarriers=>layout.IsGroundFootpath&&kind==LanePropKind.Barrier;
    private bool LegacyBarriers=>FootpathBarriers&&layout.Catalogue.LegacyBarriers;
    private const string LegacyAuthoringTip="Creating and editing shared barriers requires the current barrier catalogue format.";
    private void Reload()=>entries=FootpathBarriers?layout.Catalogue.BarrierChoices:library.Load(contentKind);
    private void DrawChoices()
    {
        choices.Children.Clear();
        void Add(Button button,bool selected=false){button.Margin=new(0,0,6,6);button.Classes.Set("selected",selected);choices.Children.Add(button);}
        Add(Button("None",prefix+"Choice_none",()=>Choose(null)),candidate==null);
        foreach(var entry in entries)Add(Button(entry.Name,prefix+"Choice_"+entry.Id,()=>Choose(entry)),candidate?.CatalogueId==entry.Id);
        if(candidate!=null&&Entry==null)Add(Button("Current "+noun+" unavailable",prefix+"Choice_current",()=>{}),true);
        var create=Button("＋ Create new","Create"+prefix+"Content",async()=>await EditAsync(true),"saveAction");
        if(LegacyBarriers) {
            create.IsEnabled=false;ToolTip.SetTip(create,LegacyAuthoringTip);ToolTip.SetShowOnDisabled(create,true);
        }
        UiAudience.SetMinimumMode(create,LauncherMode.ContentCreator);Add(create);
    }
    private void DrawPreviews()
    {
        previews.Children.Clear();DisposePreviews();
        string[] variants=(Entry?.Data["era"] is JsonObject) ? new[]{"old","mid","late"} : new[]{"flat"};
        previews.ColumnDefinitions=new(string.Join(',',variants.Select(_=>"*")));
        for(int i=0;i<variants.Length;i++) {
            string era=variants[i];var frame=new Grid();
            var card=new Border{Background=Brush.Parse("#FFFCF3"),BorderBrush=Brush.Parse("#CEC4AA"),BorderThickness=new(1),Padding=new(10),Child=frame};Grid.SetColumn(card,i);previews.Children.Add(card);
            var missing=new TextBlock{Name=prefix+"MissingPreview_"+era,Text=candidate==null?"No "+noun+" selected":"Preview unavailable",Foreground=Brush.Parse("#746D5B"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};frame.Children.Add(missing);
            try {
                var data=era=="flat"?Entry?.Data:Entry?.Data["era"]?[era];
                if(data?["preview"] is JsonValue value&&value.TryGetValue<string>(out var relative)&&!string.IsNullOrWhiteSpace(relative)) {
                    string path=Configuration.Within(Entry!.Folder,relative);
                    if(File.Exists(path)){var bitmap=RoadLightDialog.LoadPreview(path);bitmaps.Add(bitmap);frame.Children.Add(new Image{Name=prefix+"Preview_"+era,Source=bitmap,Stretch=Stretch.Uniform,Margin=new(0,0,0,era=="flat"?0:34)});missing.IsVisible=false;}
                }
            }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException){ToolTip.SetTip(missing,ex.Message);}
            if(era!="flat") {
                var badge=new Border{Name=prefix+"YearBadge_"+era,Background=Brush.Parse("#454C3C"),CornerRadius=new(3),Padding=new(8,5),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Child=new TextBlock{Text=years.Badge(era),FontSize=12,Foreground=Brushes.White}};
                if(years.Error!=null)ToolTip.SetTip(badge,years.Error);frame.Children.Add(badge);
            }
        }
    }
    private void DisposePreviews(){foreach(var bitmap in bitmaps)bitmap.Dispose();bitmaps.Clear();}
    private void SyncPlacement(){syncing=true;try{spacing.Value=(decimal)layout.PropSpacing(kind,candidate??previous);startSpacing.Value=(decimal)((candidate??previous)?.StartSpacingMeters??0);startSpacing.Text=startSpacing.Value.Value.ToString(CultureInfo.CurrentCulture);rotation.Value=(decimal)(candidate?.Rotation??previous?.Rotation??0);spacing.Text=spacing.Value.Value.ToString(CultureInfo.CurrentCulture);rotation.Text=rotation.Value.Value.ToString(CultureInfo.CurrentCulture);strip.SetPlacement(candidate);RefreshPlacementButtons();}finally{syncing=false;}}
    private void UpdateEnabled()
    {
        placement.IsEnabled=candidate!=null&&!editing;
        edit.IsEnabled=Entry!=null&&!editing&&!LegacyBarriers;
        choices.IsEnabled=!editing;apply.IsEnabled=!editing&&!error.IsVisible;
        ToolTip.SetShowOnDisabled(edit,true);
        ToolTip.SetTip(edit,LegacyBarriers?LegacyAuthoringTip:Entry==null?"Select a catalogue model to edit.":"Choose whether to edit this "+noun+" in the shared catalogue or make an independent copy.");
    }
    private void Choose(RoadContentEntry? entry)
    {
        try{if(entry==null){if(candidate!=null)previous=candidate.Copy();candidate=null;}else candidate=layout.CreateLaneProp(lane,kind,entry.Id,candidate??previous);DrawChoices();DrawPreviews();SyncPlacement();strip.SetPlacement(candidate,true);RequestPreview();}
        catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException){Error(ex.Message);}
    }
    private void Nudge(double amount){if(candidate==null)return;candidate.Offset=Math.Clamp(Math.Round(candidate.Offset+(candidate.Position=="RIGHT"?-amount:amount),9),-1000,1000);RequestPreview();}
    private void SetLanePosition(double fraction)
    {
        if(candidate==null)return;
        double across=strip.PresetAcross(fraction);
        if(FootpathBarriers)candidate.Position=fraction<0?"LEFT":fraction>0?"RIGHT":"CENTER";
        candidate.Offset=candidate.Position switch {"LEFT"=>across+lane.Width/2,"RIGHT"=>lane.Width/2-across,_=>across};
        RequestPreview();
    }
    private void RefreshPlacementButtons()
    {
        double across=strip.MarkerAcross-layout.LaneCenter(lane);
        foreach(var (button,fraction) in placementButtons) {
            bool selected=Math.Abs(across-strip.PresetAcross(fraction))<.000001;
            button.Classes.Set("selected",selected);
        }
    }
    private bool ValidNumbers()=>decimal.TryParse(spacing.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var distance)&&distance>=spacing.Minimum&&distance<=spacing.Maximum&&decimal.TryParse(startSpacing.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var start)&&start>=0&&start<=startSpacing.Maximum&&decimal.TryParse(rotation.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var angle)&&angle>=rotation.Minimum&&angle<=rotation.Maximum;
    private void ChangeNumbers(){if(candidate==null)return;if(!ValidNumbers()){Error("Enter positive spacing, a nonnegative start distance and valid rotation.");return;}candidate.Spacing=(double)decimal.Parse(spacing.Text!,CultureInfo.CurrentCulture);candidate.StartSpacingMeters=(double)decimal.Parse(startSpacing.Text!,CultureInfo.CurrentCulture);candidate.Rotation=(double)decimal.Parse(rotation.Text!,CultureInfo.CurrentCulture);RequestPreview();}
    private void CheckDraft(){if(layout.Draft.Text!=openingText)throw new IOException("The road draft changed while this selector was open. Cancel and reopen it.");}
    private void RequestPreview(){try{CheckDraft();strip.SetPlacement(candidate);RefreshPlacementButtons();preview(layout.PreviewLaneProp(lane,kind,candidate));Error(candidate!=null&&!ValidNumbers()?"Enter positive spacing, a nonnegative start distance and valid rotation.":null);}catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException){Error(ex.Message);}}
    private void Error(string? message){error.Text=message??"";error.IsVisible=message!=null;UpdateEnabled();}
    private void Apply()
    {
        if(editing)return;
        try{CheckDraft();if(candidate!=null){if(!ValidNumbers())throw new IOException("Enter positive spacing, a nonnegative start distance and valid rotation.");double distance=(double)decimal.Parse(spacing.Text!,CultureInfo.CurrentCulture);if(candidate.Spacing!=null||distance!=layout.PropSpacing(kind,candidate))candidate.Spacing=distance;candidate.StartSpacingMeters=(double)decimal.Parse(startSpacing.Text!,CultureInfo.CurrentCulture);candidate.Rotation=(double)decimal.Parse(rotation.Text!,CultureInfo.CurrentCulture);}_=layout.PreviewLaneProp(lane,kind,candidate);Close(new LanePropDialogResult(candidate?.Copy()));}
        catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException){Error(ex.Message);}
    }
    private async Task EditAsync(bool create)
    {
        if(editing||LegacyBarriers||!create&&Entry==null)return;editing=true;UpdateEnabled();
        try {
            string itemNoun=kind==LanePropKind.Barrier?"barrier":"prop";
            var draft=create
                ?await CatalogueItemDialogs.CreateDraftAsync(this,library,contentKind,itemNoun,kind==LanePropKind.Barrier?"barrier":"other")
                :await CatalogueItemDialogs.EditDraftAsync(this,library,Entry!,itemNoun);
            if(draft==null||closed)return;
            var editor=new RoadContentEditorDialog(library,draft,runtime);
            if(await editor.ShowDialog<bool>(this)&&editor.SavedEntry is {} saved&&!closed){layout.Catalogue.ViewEra(layout.Catalogue.ViewingEra);Reload();Choose(entries.FirstOrDefault(e=>e.Id==saved.Id)??throw new IOException("The saved "+noun+" could not be reloaded."));catalogueSaved?.Invoke();}
        }catch(Exception ex)when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException){Error(ex.Message);}
        finally{editing=false;UpdateEnabled();}
    }
}
