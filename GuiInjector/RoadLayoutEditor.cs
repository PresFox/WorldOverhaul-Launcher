using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed class RoadLayoutEditor : Grid, IDisposable
{
    internal readonly RoadLayoutDraft Model;
    internal Func<RoadLane,Task<LaneLightDialogResult?>>? PickLaneLight;
    internal Func<RoadLane,Task<LaneTreeDialogResult?>>? PickLaneTree;
    internal Func<RoadLane,LanePropKind,Task<LanePropDialogResult?>>? PickLaneProp;
    internal Action<string?>? PreviewScene;
    internal Func<Task<byte[]>>? CaptureFootpathIcon;
    internal event Action? IconCaptureStateChanged;
    internal bool IconCapturePending {get;private set;}
    private long iconRequest;
    internal event Action<bool>? PickerActiveChanged;
    private readonly RoadLayoutRenderer renderer=new();
    private readonly Action changed,iconChanged;
    private readonly Func<string,string,Task<string?>> browse;
    private readonly bool externalPreview;
    private bool ShowCrossingColumn=>Model.ShowPedestrianCrossings;
    private string LaneColumns=>ShowCrossingColumn?"28,164,112,156,108,76,70,*,124":"28,164,112,156,108,76,*,124";
    internal const string ElectricTramLabel="Electrified tram lane",TramLabel="Tram lane";
    private const string PedestrianCrossingTip="Vehicles stop for crossing citizens. Applies to the whole road; changing one lane changes all lanes.";
    private const int PreviewWidth=320,PreviewHeight=360;
    private readonly Image preview=new(){Name="RoadPreview",Height=PreviewHeight,Stretch=Stretch.Fill};
    private readonly Canvas accessIcons=new(){Name="LaneAccessIcons",ClipToBounds=true};
    private readonly TextBlock warning=new(){Name="RoadLayoutError",FontSize=12,Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock width=new(){Name="LayoutWidth",FontSize=12,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel rows=new(){Spacing=6,Name="LaneControls"},toolbar=new(){Spacing=8};
    private readonly StackPanel pinnedRows=new(){Spacing=6,Name="LaneTablePinnedHeader"};
    private readonly List<(RoadLane Lane,Control Row)> laneCards=[];
    private readonly Dictionary<string,bool> shownLaneKinds=new(){{"Pedestrians",true},{"Vehicles",true},{"Divider",true},{"Trams",true},{"Trolley",true}};
    internal Control LaneVisibilityControls {get;}
    private readonly Border trafficNotice;
    private string? lastSurface;
    private readonly Button generate;
    internal StackPanel GeneralSettings {get;}=new(){Spacing=8};
    private readonly List<NumericUpDown> numericControls=[];
    private readonly List<Action> refreshRows=[];
    private Bitmap? previewBitmap;
    private readonly Dictionary<string,Bitmap> bridgeIcons=new(StringComparer.OrdinalIgnoreCase);
    private bool rendering;
    private bool pickerActive,disposed;
    private IReadOnlyList<TreeContentEntry>? hoverTrees;
    private int selected;
    internal RoadLayoutEditor(RoadLayoutDraft model,Action changed,Action iconChanged,Func<string,string,Task<string?>> browse,bool externalPreview=false)
    {
        Model=model;this.changed=changed;this.iconChanged=iconChanged;this.browse=browse;this.externalPreview=externalPreview;RowSpacing=externalPreview?2:8;
        RowDefinitions=new("Auto,Auto,*");
        LaneVisibilityControls=CreateLaneVisibilityControls();
        trafficNotice=CreateTrafficNotice(model.Bridge);
        Model.AutoFitBridgeWidth=externalPreview&&Model.Bridge;
        Model.ControlValidation=ValidateNumbers;
        Children.Add(toolbar);
        var columns=new Grid{Name="RoadLayoutColumns",ColumnDefinitions=new(externalPreview?"*":$"{PreviewWidth},*"),ColumnSpacing=10};
        if(!externalPreview)columns.SizeChanged+=(_,_)=>{if(columns.Bounds.Width>0)columns.ColumnDefinitions[0].Width=new GridLength(Math.Clamp(columns.Bounds.Width-500,200,PreviewWidth));};
        var previewPanel=new StackPanel{Spacing=7};var previewLayers=new Grid{Height=PreviewHeight};previewLayers.Children.Add(preview);previewLayers.Children.Add(accessIcons);previewPanel.Children.Add(previewLayers);previewPanel.Children.Add(width);
        preview.SizeChanged+=(_,_)=>AccessIcons();
        previewPanel.Children.Add(new TextBlock{Text="Click a lane to highlight its controls.",FontSize=11,Foreground=Brush.Parse("#706855"),TextWrapping=TextWrapping.Wrap});
        generate=Button("Generate icon",async()=>{
            try {await GenerateIconAsync();if(!disposed&&!Model.Bridge&&!Model.IsGroundFootpath)warning.Text="Icon generated. Save to keep it.";}
            catch(Exception e){if(!disposed)warning.Text=e.Message;}
        },role:"saveAction");
        generate.Name="GenerateRoadIcon";generate.HorizontalAlignment=HorizontalAlignment.Stretch;previewPanel.Children.Add(generate);
        var warningBox=new Border{Background=Brush.Parse("#F5E2D8"),BorderBrush=Brush.Parse("#C99580"),BorderThickness=new(1),Padding=new(7),Child=warning,IsVisible=false};
        warning.PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty)warningBox.IsVisible=!string.IsNullOrEmpty(warning.Text);};previewPanel.Children.Add(warningBox);
        if(externalPreview) {
            previewPanel.Children.Remove(width);previewPanel.Children.Remove(generate);previewPanel.Children.Remove(warningBox);
            Grid.SetRow(warningBox,1);Children.Add(warningBox);
        }else {columns.Children.Add(Card("Live preview",previewPanel));Grid.SetColumn(rows,1);}
        if(externalPreview&&!Model.Footpath) {
            // Keep every lane aligned, including its content buttons, when the
            // editor is narrower than the table's compact minimum width.
            var table=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=6,MinWidth=1162};
            table.Children.Add(pinnedRows);
            var body=new ScrollViewer{Name="LaneRowsScroll",Content=rows,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
            Grid.SetRow(body,1);table.Children.Add(body);
            columns.Children.Add(new ScrollViewer{Name="LaneTableScroll",Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        }else columns.Children.Add(rows);
        Grid.SetRow(columns,2);Children.Add(columns);
        preview.PointerPressed+=(_,e)=>{double x=(e.GetPosition(preview).X/preview.Bounds.Width*PreviewWidth-8)/(PreviewWidth-16)*Model.TotalWidth,total=0;for(int i=0;i<Model.Lanes.Count;i++){total+=Model.Lanes[i].Width;if(x<=total){selected=i;Render();break;}}};
        Build();Render();
    }
    private static TextBlock Label(string text)=>new(){Text=text,FontSize=12,TextWrapping=TextWrapping.Wrap};
    private static Border CreateTrafficNotice(bool bridge)
    {
        string message=(bridge?"Bridge":"Road")+" is configured for left-hand traffic";
        var content=new Grid{ColumnDefinitions=new("24,*"),ColumnSpacing=10};
        content.Children.Add(new PathIcon{Width=24,Height=24,VerticalAlignment=VerticalAlignment.Center,
            Foreground=Brush.Parse("#875B00"),Data=Geometry.Parse("F0 M12 1 L24 23 H0 Z M11 8 H13 V16 H11 Z M11 18 H13 V20 H11 Z")});
        var caption=new TextBlock{Text=message,FontSize=14,FontWeight=FontWeight.Bold,Foreground=Brush.Parse("#594000"),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(caption,1);content.Children.Add(caption);
        var notice=new Border{Name="LeftDrivingNotice",Padding=new(12,8),CornerRadius=new(4),
            Background=Brush.Parse("#FFF0B3"),BorderBrush=Brush.Parse("#D9A52C"),BorderThickness=new(1),Child=content};
        AutomationProperties.SetName(notice,message);return notice;
    }
    private Control CreateLaneVisibilityControls()
    {
        var group=new StackPanel{Name="ShowLanes",Orientation=Orientation.Horizontal,Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        group.Children.Add(new TextBlock{Text="Show lanes",FontSize=14,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#304C5D"),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,2,0)});
        foreach(var (kind,label) in new[]{("Pedestrians","Pedestrian lanes"),("Vehicles","Vehicle lanes"),("Divider","Dividers"),("Trams","Tram lanes"),("Trolley","Trolley lanes")}) {
            var button=new ToggleButton{Name="Show"+kind+"Lanes",IsChecked=true,Width=DefinitionEditorHeader.SelectorButtonHeight,Height=DefinitionEditorHeader.SelectorButtonHeight,Padding=new(0)};
            AutomationProperties.SetName(button,label);
            button.Template=new FuncControlTemplate<ToggleButton>((control,_)=>{
                var badge=RoadAccessIcons.Badge(kind,18);badge.Background=Brushes.Transparent;badge.BorderThickness=new(0);
                var icon=(PathIcon)badge.Child!;icon.Width=18;icon.Height=18;
                var state=new TextBlock{FontSize=9,LineHeight=10,FontWeight=FontWeight.Bold,HorizontalAlignment=HorizontalAlignment.Center};
                var border=new Border{CornerRadius=new(4),BorderThickness=new(1),Padding=new(2,1),Child=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Children={badge,state}}};
                void Refresh(){bool on=control.IsChecked==true;border.Background=Brush.Parse(on?"#0078D4":control.IsPointerOver?"#E1E6E9":"#ECE9E2");border.BorderBrush=Brush.Parse(control.IsKeyboardFocusWithin?"#9C352A":on?"#005A9E":"#AAA79F");icon.Foreground=state.Foreground=on?Brushes.White:Brush.Parse("#656762");state.Text=on?"ON":"OFF";}
                control.PropertyChanged+=(_,e)=>{if(e.Property==ToggleButton.IsCheckedProperty||e.Property==IsPointerOverProperty||e.Property==IsKeyboardFocusWithinProperty)Refresh();};Refresh();return border;
            });
            void Tip()=>ToolTip.SetTip(button,label+" · "+(button.IsChecked==true?"shown":"hidden")+" in the list only"+(kind is "Pedestrians" or "Vehicles"?". Shared lanes stay visible while either access filter is on.":"."));
            button.IsCheckedChanged+=(_,_)=>{shownLaneKinds[kind]=button.IsChecked==true;RefreshLaneVisibility();Tip();};Tip();group.Children.Add(button);
        }
        return new Border{Name="ShowLanesPanel",Height=42,Padding=new(8,3),CornerRadius=new(5),Background=Brush.Parse("#DEE7EC"),BorderBrush=Brush.Parse("#A6B9C5"),BorderThickness=new(1),Child=group};
    }
    private void RefreshLaneVisibility()
    {
        foreach(var (lane,row) in laneCards)row.IsVisible=lane.IsTram?shownLaneKinds["Trams"]:lane.Special=="trolley"?shownLaneKinds["Trolley"]:lane.Divider?shownLaneKinds["Divider"]:
            (lane.Pedestrians&&shownLaneKinds["Pedestrians"])||(lane.VehicleLane&&shownLaneKinds["Vehicles"])||(!lane.Pedestrians&&!lane.VehicleLane&&shownLaneKinds["Vehicles"]);
    }
    internal void ViewEra(string era){Model.Catalogue.ViewEra(era);Build();Render();}
    internal void SelectLaneAt(float across) {
        double position=across+Model.TotalWidth/2,total=0;
        if(position<0||position>Model.TotalWidth)return;
        for(int i=0;i<Model.Lanes.Count;i++){total+=Model.Lanes[i].Width;if(position<=total){selected=i;Render();break;}}
    }
    internal string? EditTargetHint(NativeViewerRoadEditTarget target)
    {
        if(disposed||pickerActive||target.LaneIndex<0||target.LaneIndex>=Model.Lanes.Count)return null;
        var lane=Model.Lanes[target.LaneIndex];
        try {
            string? name=null;
            switch(target.Kind) {
                case "surface":
                    return $"Lane {target.LaneIndex+1} · {Model.Surface(lane)?.Name??"Custom surface"} · Click to update";
                case "light" when Model.LaneObjectUnavailableReason==null:
                    var lights=Model.Lights.Where(light=>ReferenceEquals(light.Lane,lane)).ToArray();
                    if(lights.Length==1)name=Model.LightPreset(lights[0])?.Name??"Custom light";
                    break;
                case "tree" when Model.LaneTreeUnavailableReason(lane)==null:
                    if(Model.ReadLaneTree(lane) is {} tree) {
                        hoverTrees??=new TreeContentLibrary(Model.Catalogue.Runtime).Load();
                        name=hoverTrees.FirstOrDefault(entry=>entry.InternalName==tree.TreeType||entry.Reference==tree.TreeType)?.Name??"Custom tree";
                    }
                    break;
                case "furniture" or "barrier" when Model.LaneObjectUnavailableReason==null:
                    var kind=target.Kind=="barrier"?LanePropKind.Barrier:LanePropKind.Furniture;
                    if(Model.PropUnavailableReason(lane,kind)==null&&Model.ReadLaneProp(lane,kind) is {} prop)
                        name=Model.PropFor(kind,prop.CatalogueId)?.Name??(kind==LanePropKind.Barrier?"Custom barrier":"Custom furniture");
                    break;
                case "pole" when lane.HasOverhead:
                    name=Model.PoleFor(lane)?.Name??(lane.Pole.Length>0||lane.Extra.SelectMany(RoadText.Tokens).Any(token=>token.Key=="POLE_MODEL")?"Custom pole":null);
                    break;
            }
            return name==null?null:name+" · Click to update";
        }catch(Exception error) when(error is IOException or ArgumentException or InvalidOperationException) {return null;}
    }
    internal async Task EditSceneTargetAsync(NativeViewerRoadEditTarget target)
    {
        // Use the same selectors as the lane table. A hit is permission to edit
        // an existing placement, never to recreate an object removed meanwhile.
        if(EditTargetHint(target)==null)return;
        var lane=Model.Lanes[target.LaneIndex];selected=target.LaneIndex;Render();
        switch(target.Kind) {
            case "light":await ChooseLaneLight(lane);break;
            case "tree":await ChooseLaneTree(lane);break;
            case "furniture":await ChooseLaneProp(lane,LanePropKind.Furniture);break;
            case "barrier":await ChooseLaneProp(lane,LanePropKind.Barrier);break;
            case "pole":await ChoosePole(lane,lane.Special);break;
            case "surface":await ChooseLaneSurface(lane);break;
        }
    }
    private bool BeginPicker()
    {
        if(disposed||pickerActive)return false;
        pickerActive=true;PickerActiveChanged?.Invoke(true);return true;
    }
    private void EndPicker(){pickerActive=false;hoverTrees=null;PickerActiveChanged?.Invoke(false);}
    private void RequirePickerLane(RoadLane lane,string openingText)
    {
        if(disposed||!Model.Lanes.Contains(lane)||Model.Draft.Text!=openingText)
            throw new IOException("The road draft changed while this selector was open. Reopen it before applying changes.");
    }
    internal async Task GenerateIconAsync()
    {
        if(Model.IsGroundFootpath) {
            var capture=CaptureFootpathIcon??throw new InvalidOperationException("Open the footpath in the 3D viewer to generate its icon.");
            await UpdateFootpathIconAsync(async()=>await capture(),photo:true);
        }else {
            Model.GenerateIcon(renderer);iconChanged();
        }
    }
    internal Task ImportFootpathIconAsync(Func<Task<byte[]?>> chooseIcon)=>UpdateFootpathIconAsync(chooseIcon,photo:false);

    private async Task UpdateFootpathIconAsync(Func<Task<byte[]?>> load,bool photo)
    {
        if(disposed)return;
        var draft=Model.Draft;
        long request=++iconRequest;
        string text=draft.Text,era=Model.Catalogue.ViewingEra;
        var previousGenerated=draft.GeneratedLayoutIcon;
        var previousImport=draft.BareIcon;
        bool Current()=>!disposed&&request==iconRequest&&previousGenerated==draft.GeneratedLayoutIcon&&
            previousImport==draft.BareIcon&&(!photo||(text==draft.Text&&era==Model.Catalogue.ViewingEra));
        IconCapturePending=true;IconCaptureStateChanged?.Invoke();
        try {
            byte[]? bytes;
            try {bytes=await load();}
            catch(Exception) when(!Current()) {return;}
            if(bytes==null||!Current())return;
            if(photo)Model.SetGeneratedIcon(bytes);
            else {draft.BareIcon=bytes;draft.GeneratedLayoutIcon=null;}
            iconChanged();
        }finally {
            if(request==iconRequest) {
                IconCapturePending=false;IconCaptureStateChanged?.Invoke();
            }
        }
    }
    internal void InvalidateIconCapture()
    {
        ++iconRequest;
        if(IconCapturePending){IconCapturePending=false;IconCaptureStateChanged?.Invoke();}
    }
    private static StackPanel Field(string title,Control control)=>new(){Spacing=2,Children={Label(title),control}};
    private static Border Card(string title,Control content,string color="#454C3C") {
        var body=new StackPanel();body.Children.Add(new Border{Background=Brush.Parse(color),Padding=new(9,5),Child=new TextBlock{Text=title,Foreground=Brushes.White,FontSize=12,FontWeight=FontWeight.SemiBold}});
        body.Children.Add(new Border{Padding=new(8),Child=content});
        return new Border{Child=body,VerticalAlignment=VerticalAlignment.Top,Background=Brush.Parse("#F8F3E8"),BorderBrush=Brush.Parse("#C9BFA4"),BorderThickness=new(1),CornerRadius=new(3),ClipToBounds=true};
    }
    private static Button Button(string text,Action action,string? tip=null,string? role=null)
    {
        var b=new Button{Content=text,FontSize=12,FontWeight=FontWeight.SemiBold,Padding=new(9,5),BorderThickness=new(1),MinHeight=29};
        if(role==null){b.Background=Brush.Parse("#F8F3E8");b.Foreground=Brush.Parse("#302D26");b.BorderBrush=Brush.Parse("#9D8E73");}
        else{b.Classes.AddRange(["editorAction",role]);b.HorizontalAlignment=HorizontalAlignment.Left;b.HorizontalContentAlignment=HorizontalAlignment.Center;}
        b.Click+=(_,_)=>action();ToolTip.SetShowOnDisabled(b,true);if(tip!=null){ToolTip.SetTip(b,tip);AutomationProperties.SetName(b,tip);}return b;
    }
    private static void ShowSelected(Button button)
    {
        button.Background=Brush.Parse("#E7D8AE");button.BorderBrush=Brush.Parse("#895D2D");
    }
    private static StackPanel Horizontal(params Control[] controls){var p=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};foreach(var c in controls)p.Children.Add(c);return p;}
    private Button LaneMoveButton(int index,int step,string tip)
    {
        bool toEnd=false;
        var button=Button(step<0?"↑":"↓",()=>{
            int target=toEnd?(step<0?0:Model.Lanes.Count-1):index+step;
            toEnd=false;
            if(target<0||target>=Model.Lanes.Count||target==index)return;
            Change(()=>{
                // Reorder the existing lane instances, retaining their attached content.
                for(int current=index;current!=target;current+=step)
                    (Model.Lanes[current+step],Model.Lanes[current])=(Model.Lanes[current],Model.Lanes[current+step]);
                selected=target;
            },true);
        },tip+" · Ctrl+click to move to "+(step<0?"top":"bottom"));
        button.Name=(step<0?"MoveLaneUp":"MoveLaneDown")+index;
        button.IsEnabled=step<0?index>0:index<Model.Lanes.Count-1;
        // Capture routed input before Button turns pointer/keyboard activation into Click.
        button.AddHandler(InputElement.PointerPressedEvent,(_,e)=>toEnd=e.KeyModifiers.HasFlag(KeyModifiers.Control),RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.PointerReleasedEvent,(_,e)=>toEnd=e.KeyModifiers.HasFlag(KeyModifiers.Control),RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.KeyDownEvent,(_,e)=>toEnd=e.KeyModifiers.HasFlag(KeyModifiers.Control),RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.KeyUpEvent,(_,e)=>toEnd=e.KeyModifiers.HasFlag(KeyModifiers.Control),RoutingStrategies.Tunnel);
        button.LostFocus+=(_,_)=>toEnd=false;
        return button;
    }
    private CheckBox Toggle(string text,bool value,Action<bool> set,string name)
    {
        var c=new CheckBox{Content=text,IsChecked=value,Name=name,FontSize=12,MinHeight=29,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
        // Keep checkbox input/keyboard/accessibility semantics while presenting
        // a full labelled target with a visible selected state.
        c.Template=new FuncControlTemplate<CheckBox>((control,scope)=>{
            var mark=new TextBlock{Width=14,FontSize=13,FontWeight=FontWeight.Bold,VerticalAlignment=VerticalAlignment.Center};
            var caption=new TextBlock{Text=text,FontSize=control.FontSize,VerticalAlignment=VerticalAlignment.Center};
            var border=new Border{CornerRadius=new(3),BorderThickness=new(1),Padding=new(7,4),Child=Horizontal(mark,caption)};
            void State(){bool on=control.IsChecked==true;border.Background=Brush.Parse(on?"#454C3C":control.IsPointerOver?"#EAE1CC":"#F8F3E8");border.BorderBrush=Brush.Parse(control.IsKeyboardFocusWithin?"#9C352A":on?"#454C3C":"#B4AD96");mark.Text=on?"✓":"○";mark.Foreground=caption.Foreground=on?Brushes.White:Brush.Parse("#454C3C");}
            control.PropertyChanged+=(_,e)=>{if(e.Property==CheckBox.IsCheckedProperty||e.Property==IsPointerOverProperty||e.Property==IsKeyboardFocusWithinProperty)State();};State();return border;
        });
        AutomationProperties.SetName(c,text);
        c.IsCheckedChanged+=(_,_)=>{if(!rendering&&c.IsChecked==!value){value=c.IsChecked==true;Change(()=>set(value),true);}};return c;
    }
    private ComboBox Choice(string[] labels,int selection,Action<int> set,string name,double minWidth=80)
    {
        var c=new ComboBox{ItemsSource=labels,SelectedIndex=selection,Name=name,FontSize=12,MinHeight=30,Padding=new(8,4),MinWidth=minWidth,Background=Brush.Parse("#FFFCF5"),BorderBrush=Brush.Parse("#AAA18C"),HorizontalAlignment=HorizontalAlignment.Stretch};
        c.SelectionChanged+=(_,_)=>{if(!rendering&&c.SelectedIndex>=0&&c.SelectedIndex!=selection){selection=c.SelectedIndex;Change(()=>set(selection),true);}};return c;
    }
    private CheckBox AccessToggle(string kind,string label,bool value,Action<bool> set,string name)
    {
        var toggle=Toggle(label,value,set,name);
        toggle.Width=32;toggle.Height=32;toggle.MinHeight=32;toggle.Padding=new(0);toggle.HorizontalAlignment=HorizontalAlignment.Left;
        ToolTip.SetTip(toggle,label);
        ToolTip.SetShowOnDisabled(toggle,true);
        toggle.Template=new FuncControlTemplate<CheckBox>((control,scope)=>{
            var badge=RoadAccessIcons.Badge(kind,32);
            var icon=(PathIcon)badge.Child!;icon.Width=20;icon.Height=20;
            ToolTip.SetTip(badge,ToolTip.GetTip(control)??label);
            void State() {
                bool on=control.IsChecked==true;
                badge.Background=Brush.Parse(on?"#454C3C":control.IsPointerOver?"#EAE1CC":"#F8F3E8");
                badge.BorderBrush=Brush.Parse(control.IsKeyboardFocusWithin?"#9C352A":on?"#454C3C":"#B4AD96");
                icon.Foreground=on?Brushes.White:Brush.Parse("#454C3C");badge.Opacity=control.IsEnabled?1:.5;
            }
            control.PropertyChanged+=(_,e)=>{if(e.Property==CheckBox.IsCheckedProperty||e.Property==IsPointerOverProperty||e.Property==IsKeyboardFocusWithinProperty||e.Property==IsEnabledProperty)State();};
            State();return badge;
        });
        return toggle;
    }
    private Grid Buttons(string[] labels,int selection,Action<int> set,string name,bool allowNone=false,string[]? tips=null)
    {
        var group=new Grid{Name=name,ColumnDefinitions=new(string.Join(",",labels.Select(_=>"*"))),ColumnSpacing=3};
        for(int i=0;i<labels.Length;i++) {
            int option=i;bool active=i==selection;
            var button=new ToggleButton{Name=name+"Option"+i,Content=labels[i],IsChecked=active,FontSize=12,FontWeight=FontWeight.SemiBold,MinHeight=29,Padding=new(7,4),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,Background=Brush.Parse(active?"#454C3C":"#F8F3E8"),Foreground=active?Brushes.White:Brush.Parse("#454C3C"),BorderBrush=Brush.Parse(active?"#454C3C":"#B4AD96"),BorderThickness=new(1)};
            string description=tips?[i]??labels[i];ToolTip.SetTip(button,description);ToolTip.SetShowOnDisabled(button,true);AutomationProperties.SetName(button,description);
            button.Click+=(_,_)=>{if(rendering)return;int next=allowNone&&option==selection?-1:option;if(next==selection){button.IsChecked=true;return;}Change(()=>set(next),true);};
            Grid.SetColumn(button,i);group.Children.Add(button);
        }
        return group;
    }
    private NumericUpDown Number(double value,Action<double> set,string name,bool locked=false,double minimum=0.01)
    {
        var n=new NumericUpDown{Name=name,Minimum=(decimal)minimum,Maximum=1000,ClipValueToMinMax=false,Value=(decimal)value,Increment=.1m,FormatString="0.###",FontSize=12,MinHeight=30,Padding=new(7,4),MinWidth=84,ShowButtonSpinner=!locked,IsEnabled=!locked,Text=((decimal)value).ToString(CultureInfo.CurrentCulture)};
        numericControls.Add(n);
        n.ValueChanged+=(_,_)=>{if(rendering)return;if(n.Value is not decimal next){warning.Text="Enter a valid number.";return;}if((double)next==value)return;value=(double)next;Change(()=>set(value));};return n;
    }
    private string? ValidateNumbers()
    {
        var invalid=numericControls.FirstOrDefault(n=>n.IsEnabled&&(!decimal.TryParse(n.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var number)||number<n.Minimum||number>n.Maximum));
        return invalid==null?null:"Enter valid numbers in the road layout fields before saving.";
    }
    private void Change(Action action,bool rebuild=false)
    {
        bool applied=false;
        try{action();applied=true;Model.ClampDrivingSpeed();Model.Apply();changed();warning.Text="";}catch(Exception e){if(applied)Model.ValidationError=e.Message;warning.Text=e.Message;rebuild=true;}
        if(rebuild)Build();Render();
    }
    private void Build()
    {
        rendering=true;
        try {
            // The native-preview header is rebuilt on lane and era changes.
            if(externalPreview) {
                if(width.Parent is Panel widthParent)widthParent.Children.Remove(width);
                if(GeneralSettings.Parent is Panel settingsParent)settingsParent.Children.Remove(GeneralSettings);
            }
            toolbar.Children.Clear();GeneralSettings.Children.Clear();rows.Children.Clear();pinnedRows.Children.Clear();laneCards.Clear();numericControls.Clear();refreshRows.Clear();
            if(Model.Draft.Family=="footpaths") {
                toolbar.IsVisible=false;
                rows.Children.Add(FootpathLaneRow(Model.Lanes.Single()));
                return;
            }
            var headingsHost=externalPreview&&!Model.Footpath?pinnedRows:rows;
            toolbar.IsVisible=!externalPreview||Model.HasNonstandardVehicleWidths||Model.Bridge;
            if(Model.Draft.Family=="roads"||(externalPreview&&Model.Bridge)) {
                var flags=new Grid{ColumnDefinitions=new(Model.Bridge?"Auto":externalPreview?"Auto,Auto":"*,*"),ColumnSpacing=8};
                if(!Model.Bridge) {
                    var rain=Toggle("Decrease speed when it rains",Model.RainSensitive,v=>Model.RainSensitive=v,"RainSensitive");flags.Children.Add(rain);
                    if(externalPreview){rain.Height=36;rain.FontSize=13;}
                }
                var noMarkings=Toggle(Model.Bridge?"Bridge not suitable for markings":"Road not suitable for markings",Model.NoMarkings,Model.SetNoMarkings,"NoMarkings");Grid.SetColumn(noMarkings,Model.Bridge?0:1);flags.Children.Add(noMarkings);
                if(externalPreview){noMarkings.Height=36;noMarkings.FontSize=13;}
                (externalPreview?GeneralSettings:toolbar).Children.Add(flags);
            }
            // Temporarily omit these panels in the compact native road editor;
            // the draft retains all authored lighting and marking values.
            if(!externalPreview) {
                var controls=new Grid{ColumnDefinitions=new(Model.Footpath||Model.Bridge?"*":"*,*"),ColumnSpacing=8};toolbar.Children.Add(controls);
                if(!Model.Footpath&&!Model.Bridge) {
                    var lineOptions=new StackPanel{Spacing=12,IsEnabled=!Model.NoMarkings};
                    lineOptions.Children.Add(MarkingControls("Outside lines",true));
                    lineOptions.Children.Add(MarkingControls("Between vehicle lanes",false));
                    controls.Children.Add(Card("Road markings",lineOptions));
                }
                var lightOptions=new StackPanel{Spacing=2};
                lightOptions.Children.Add(Label(Model.Footpath?"Light position · one side only":"Light positions"));
                lightOptions.Children.Add(LightPositionControls());
                var lightCard=Card("Lighting",lightOptions,"#666242");
                if(Model.Footpath){toolbar.Children.Clear();rows.Children.Add(lightCard);}else{Grid.SetColumn(lightCard,Model.Bridge?0:1);controls.Children.Add(lightCard);}
            }
            if(Model.HasNonstandardVehicleWidths)toolbar.Children.Add(Button("Use standard 4.6 m vehicle lanes",()=>Change(Model.StandardizeVehicleWidths,true),"Existing widths are preserved until you choose to standardize them."));
            if(Model.Bridge) {
                toolbar.Children.Add(BridgeTypeControls());
            }
            var laneHeader=new Grid{ColumnDefinitions=new(externalPreview?"Auto,Auto,*,Auto,Auto":"*,Auto"),ColumnSpacing=10};
            var laneSummary=new TextBlock{Name="LaneLayoutSummary",FontSize=13,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            void UpdateSummary()=>laneSummary.Text=externalPreview&&Model.Bridge
                ?$"Lanes: {Model.Lanes.Count}   ·   Deck width: {Model.TotalWidth.ToString("0.##",CultureInfo.CurrentCulture)} m   ·   Total width: {(Model.Lanes.Count==0?0:Model.BridgeWidth).ToString("0.##",CultureInfo.CurrentCulture)} m"
                :Model.Footpath?"Path surface":$"Lanes · {Model.Lanes.Count}"+(externalPreview?"":" · left to right");
            if(Model.Bridge)ToolTip.SetTip(laneSummary,"Deck width is the space used by the lanes. Total width includes the bridge's railings and other outer structure.");
            refreshRows.Add(UpdateSummary);UpdateSummary();laneHeader.Children.Add(laneSummary);
            if(externalPreview&&!Model.Bridge){width.FontSize=laneSummary.FontSize;width.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(width,1);laneHeader.Children.Add(width);}
            bool tableAdd=externalPreview&&(Model.Draft.Family is "roads" or "road_bridges")&&!Model.Footpath;
            Button? addLane=null;
            if(!Model.Footpath){addLane=Button("+ Add lane",AddLane,role:"saveAction");if(!tableAdd){Grid.SetColumn(addLane,externalPreview?2:1);laneHeader.Children.Add(addLane);}}headingsHost.Children.Add(laneHeader);
            if(addLane!=null&&Model.BridgeLaneWidthError(Model.TotalWidth+2) is string addError){addLane.IsEnabled=false;ToolTip.SetTip(addLane,addError);ToolTip.SetShowOnDisabled(addLane,true);}
            if(tableAdd) {
                addLane!.MinWidth=124;addLane.Height=36;addLane.FontSize=14;addLane.HorizontalAlignment=HorizontalAlignment.Right;
                GeneralSettings.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(GeneralSettings,3);laneHeader.Children.Add(GeneralSettings);
                Grid.SetColumn(addLane,4);laneHeader.Children.Add(addLane);
            }else if(externalPreview&&Model.Draft.Family=="roads")rows.Children.Add(GeneralSettings);
            if(Model.CanEditPedestrianCrossings&&!externalPreview) {
                var crossing=Toggle("Pedestrians can cross",Model.EffectivePedestrianCrossings,v=>Model.PedestrianCrossings=v,"PedestrianCrossings");
                ToolTip.SetTip(crossing,PedestrianCrossingTip);
                AutomationProperties.SetHelpText(crossing,PedestrianCrossingTip);rows.Children.Add(crossing);
            }
            if(externalPreview&&!Model.Footpath) {
                var headings=new Grid{Name="LaneTableHeader",ColumnDefinitions=new(LaneColumns),ColumnSpacing=8};
                headingsHost.Children.Add(trafficNotice);
                string[] titles=ShowCrossingColumn?["#","Type","Width (m)","Surface","Access","Direction","Can cross","Content","Actions"]:["#","Type","Width (m)","Surface","Access","Direction","Content","Actions"];
                for(int column=0;column<titles.Length;column++) {
                    var label=Label(titles[column]);label.FontWeight=FontWeight.SemiBold;
                    Grid.SetColumn(label,column);headings.Children.Add(label);
                }
                headingsHost.Children.Add(new Border{Padding=new(10,6),Background=Brush.Parse("#DFD8C6"),Child=headings});
            }
            for(int index=0;index<Model.Lanes.Count;index++)LaneRow(index);
        }finally{rendering=false;}
    }
    private Grid LightPositionControls()
    {
        var positions=new Grid{ColumnDefinitions=new(Model.Footpath?"*,*":"*,*,*"),ColumnSpacing=5};
        foreach(string position in Model.Footpath?new[]{"LEFT","RIGHT"}:new[]{"LEFT","CENTER","RIGHT"}) {
            var current=Model.Lights.FirstOrDefault(l=>l.Position==position);
            var button=Button((current==null?"○ ":"✓ ")+DefinitionDraft.Label(position),()=>_=ChooseLight(position));
            button.Name="Lights"+position;button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.IsEnabled=Model.LaneObjectUnavailableReason==null;
            if(current!=null)ShowSelected(button);
            ToolTip.SetTip(button,Model.LaneObjectUnavailableReason??(current==null?"Choose a light model":Model.LightPreset(current)?.Name??"Custom light · choose another model"));
            Grid.SetColumn(button,positions.Children.Count);positions.Children.Add(button);
        }
        return positions;
    }

    private Border FootpathLaneRow(RoadLane lane)
    {
        var fields=new WrapPanel{Orientation=Orientation.Horizontal};
        void AddField(string heading,Control value) {
            var field=Field(heading,value);
            field.Margin=new(0,0,18,6);fields.Children.Add(field);
        }
        static TextBlock FixedValue(string name,string text)=>new() {
            Name=name,Text=text,FontSize=14,FontWeight=FontWeight.SemiBold,LineHeight=30,Foreground=Brush.Parse("#284D40")
        };
        static Border Permission(string kind,string description) {
            var badge=RoadAccessIcons.Badge(kind,30);
            badge.Name="Lane"+kind+"0";
            badge.Background=Brush.Parse("#375D4E");badge.BorderBrush=Brush.Parse("#2E4C40");
            ToolTip.SetTip(badge,description);AutomationProperties.SetName(badge,description);
            return badge;
        }
        AddField("Type",FixedValue("LaneType0","General"));
        var widthInput=Number(lane.Width,value=>Model.SetLaneWidth(lane,value),"LaneWidth0",minimum:lane.MinimumWidth);
        widthInput.Width=100;AddField("Width (m)",widthInput);
        var surface=LaneSurfaceButton(lane,0);surface.MinWidth=130;surface.MaxWidth=220;
        AddField("Surface",surface);
        bool serviceAccess=lane.OtherSupports.Contains("SERVICE_VEHICLES");
        var access=Horizontal(
            Permission("Pedestrians","Pedestrians can always use and cross this footpath."),
            Permission("ServiceVehicles",serviceAccess?"Service vehicles can always use and cross this footpath.":"Service vehicles can cross this footpath."));
        if(!serviceAccess)access.Children.Add(new TextBlock{Text="Crossing only",FontSize=12,VerticalAlignment=VerticalAlignment.Center});
        access.Name="LaneAccessCrossing0";AddField("Access and crossing",access);
        AddField("Direction",FixedValue("LaneDirection0","Both"));
        AddField("Lights · one side only",LightPositionControls());
        string barrierName=Model.BarrierFor(lane)?.Name??"Choose barrier…";
        var chooseBarrier=Button("",()=>_=ChooseLaneProp(lane,LanePropKind.Barrier),"Choose or remove a barrier on this footpath");
        chooseBarrier.Name="LaneBarriers0";
        chooseBarrier.Content=Horizontal(RoadContentIcons.Icon("Barriers"),new TextBlock{Text=barrierName,VerticalAlignment=VerticalAlignment.Center});
        AddField("Barrier",chooseBarrier);
        return new Border{Name="LaneCard0",Child=fields,Padding=new(12,8,0,2),BorderThickness=new(1),CornerRadius=new(3),
            BorderBrush=Brush.Parse("#A9CDC4"),Background=Brush.Parse("#E3F2ED")};
    }

    private Control BridgeTypeControls()
    {
        var presets=Model.Catalogue.Bridges;
        bool custom=Model.BridgeType==null;
        var labels=(custom?new[]{"Current bridge"}:Array.Empty<string>()).Concat(presets.Select(p=>p.Name)).ToArray();
        var type=Choice(labels,custom?0:presets.IndexOf(Model.BridgeType!),i=> {
            int index=i-(custom?1:0);if(index>=0)Model.SelectBridge(presets[index]);
        },"BridgeType");
        type.Width=260;type.HorizontalAlignment=HorizontalAlignment.Left;
        ToolTip.SetTip(type,"Bridge type");AutomationProperties.SetName(type,"Bridge type");
        type.ItemTemplate=new FuncDataTemplate<string>((name,_)=> {
            var item=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            var preset=presets.FirstOrDefault(p=>p.Name==name);
            var image=new Image{Width=28,Height=28,Stretch=Stretch.Uniform};
            if(preset!=null)try {
                if(!bridgeIcons.TryGetValue(preset.Icon,out var bitmap)&&File.Exists(preset.Icon))bridgeIcons[preset.Icon]=bitmap=new Bitmap(preset.Icon);
                image.Source=bitmap;
            }catch(Exception error) when(error is IOException or ArgumentException or InvalidOperationException) {ToolTip.SetTip(image,"Bridge image unavailable.");}
            item.Children.Add(image);item.Children.Add(new TextBlock{Text=name,FontSize=12,VerticalAlignment=VerticalAlignment.Center});return item;
        });
        var row=new Grid{Name="BridgeTypeSummary",ColumnDefinitions=new("Auto,*"),ColumnSpacing=12};row.Children.Add(type);
        var facts=new WrapPanel{Name="BridgeTypeLimits",Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(facts,1);row.Children.Add(facts);
        void Fact(string text) =>facts.Children.Add(new Border{Margin=new(0,2,6,2),Padding=new(8,5),CornerRadius=new(3),
            BorderBrush=Brush.Parse("#BE8A35"),BorderThickness=new(1),Background=Brush.Parse("#FFF0CC"),
            Child=new TextBlock{Text=text,FontSize=12,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#704708")}});
        if(Model.BridgeType is {} selectedType) {
            Fact(selectedType.BridgeType.Equals("curved",StringComparison.OrdinalIgnoreCase)?"Curved":"Straight only");
            Fact("Max speed: "+(selectedType.MaxSpeedKmh is {} speed?speed.ToString("0.##",CultureInfo.CurrentCulture)+" km/h":"None"));
            Fact("Max lane width: "+(selectedType.MaxWidthMetres is {} maxWidth?maxWidth.ToString("0.##",CultureInfo.CurrentCulture)+" m":"None"));
            Fact(selectedType.CanCarryTramsAndTrolleys?"Trams / trolleys allowed":"No trams / trolleys");
            Fact(selectedType.CanMergeAndSplit?"Merging / splitting allowed":"No merging / splitting");
        }
        return row;
    }
    private Control MarkingControls(string title,bool outside)
    {
        string name=outside?"OutsideLines":"LaneLines",colour=outside?Model.Outside:Model.LaneLines,style=outside?Model.OutsideStyle:Model.LaneLineStyle;
        var available=Model.Catalogue.Markings.Values.ToList();
        var styles=available.Select(m=>m.Style).Distinct().ToArray();
        var colours=available.Where(m=>m.Style==style).Select(m=>m.ColourName).Distinct().ToArray();
        void Set(string c,string s){if(outside){Model.Outside=c;Model.OutsideStyle=s;Model.OutsideMarkingId="";}else{Model.LaneLines=c;Model.LaneLineStyle=s;Model.LaneMarkingId="";}}
        var group=new StackPanel{Spacing=5};group.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeight.SemiBold});
        var row=new Grid{ColumnDefinitions=new("Auto,*,*"),ColumnSpacing=7};row.ColumnDefinitions[0].MinWidth=70;
        var none=Button("None",()=>Change(()=>Set("none",style),true));none.Name=name+"None";none.MinHeight=36;none.VerticalAlignment=VerticalAlignment.Bottom;
        if(colour=="none")ShowSelected(none);row.Children.Add(none);
        var types=Choice(styles.Select(DefinitionDraft.Label).ToArray(),colour=="none"?-1:Array.IndexOf(styles,style),i=>{
            string next=styles[i];var candidates=available.Where(m=>m.Style==next).ToList();Set(candidates.Any(m=>m.ColourName==colour)?colour:candidates[0].ColourName,next);
        },name+"Type");types.PlaceholderText="Choose type";types.MinHeight=36;
        var typeField=Field("Line type",types);Grid.SetColumn(typeField,1);row.Children.Add(typeField);
        var colors=Choice(colours.Select(DefinitionDraft.Label).ToArray(),colour=="none"?-1:Array.IndexOf(colours,colour),i=>Set(colours[i],style),name+"Colour");colors.PlaceholderText="Choose colour";colors.MinHeight=36;
        var colourField=Field("Colour",colors);Grid.SetColumn(colourField,2);row.Children.Add(colourField);
        group.Children.Add(row);
        var profiles=available.Where(m=>m.Style==style&&m.ColourName==colour).ToArray();
        if(profiles.Length>1){string selected=outside?Model.OutsideMarkingId:Model.LaneMarkingId;var profile=Choice(profiles.Select(m=>m.Name).ToArray(),Math.Max(0,Array.FindIndex(profiles,m=>m.Id==selected)),i=>{if(outside)Model.OutsideMarkingId=profiles[i].Id;else Model.LaneMarkingId=profiles[i].Id;},name+"Profile");group.Children.Add(Field("Marking profile",profile));}
        return group;
    }
    private void SelectTransitType(RoadLane lane,string type)
    {
        // Changing the power supply of an existing track must not turn a
        // tram-only lane back into a standard-width road vehicle lane.
        bool keepAccess=lane.Vehicles||lane.IsTram&&type is ("tram" or RoadLane.UnwiredTram);
        if(!keepAccess)Model.SetVehicles(lane,true);
        lane.ExtensionLaneToken=null;
        lane.SetSpecial(type);
    }
    private async Task ChoosePole(RoadLane lane,string type,bool selectType=false)
    {
        if(TopLevel.GetTopLevel(this) is not Window owner||!BeginPicker())return;
        string openingText=Model.Draft.Text;
        try{
            var dialog=new RoadPoleDialog(Model,lane,type){Icon=owner.Icon};
            if(await dialog.ShowDialog<RoadPoleChoice?>(owner) is {} choice)
                Change(()=>{
                    RequirePickerLane(lane,openingText);
                    if(selectType)SelectTransitType(lane,type);else lane.SetSpecial(type);
                    Model.SelectPole(lane,choice.Id);lane.PolePosition=choice.Position;lane.PoleStartSpacingMeters=choice.StartSpacingMeters;lane.PoleSpacingMeters=choice.SpacingMeters;lane.PoleRotation=choice.Position=="RIGHT"?180:0;
                },true);
            else {Build();Render();}
        }catch(Exception ex){warning.Text=ex.Message;}finally{EndPicker();}
    }
    private async Task ChooseLight(string position)
    {
        if(TopLevel.GetTopLevel(this) is not Window owner||!BeginPicker())return;
        try {
            var dialog=new RoadLightDialog(Model,position){Icon=owner.Icon};
            if(await dialog.ShowDialog<RoadLightChoice?>(owner) is {} choice)
                Change(()=>{Model.SelectLight(position,choice.Preset);if(choice.Preset!=null)Model.Lights.Single(l=>l.Position==position).Offset=choice.Offset;},true);
        }catch(Exception e){warning.Text=e.Message;}
        finally{EndPicker();}
    }
    private async Task ChooseLaneLight(RoadLane lane)
    {
        if(PickLaneLight==null||!BeginPicker())return;
        string openingText=Model.Draft.Text;
        try {
            if(await PickLaneLight(lane) is {} choice) {
                RequirePickerLane(lane,openingText);
                Model.ReplaceLaneLight(lane,choice.Light);
                changed();warning.Text="";
            }
            Build();Render();
        }catch(Exception error){warning.Text=error.Message;}
        finally{EndPicker();}
    }
    private async Task ChooseLaneTree(RoadLane lane)
    {
        if(PickLaneTree==null||!BeginPicker())return;
        string openingText=Model.Draft.Text;
        try {
            if(await PickLaneTree(lane) is {} choice) {
                RequirePickerLane(lane,openingText);
                Model.ReplaceLaneTree(lane,choice.Placement);
                changed();warning.Text="";
            }
            Build();Render();
        }catch(Exception error){warning.Text=error.Message;}
        finally{EndPicker();}
    }
    private async Task ChooseLaneProp(RoadLane lane,LanePropKind kind)
    {
        if(PickLaneProp==null||!BeginPicker())return;
        string openingText=Model.Draft.Text;
        try {
            if(await PickLaneProp(lane,kind) is {} choice) {
                RequirePickerLane(lane,openingText);
                Model.ReplaceLaneProp(lane,kind,choice.Placement);
                if(Model.Draft.Text!=openingText)changed();
                warning.Text="";
            }
            Build();Render();
        }catch(Exception error){warning.Text=error.Message;}
        finally{EndPicker();}
    }
    private async Task ChooseLaneSurface(RoadLane lane)
    {
        if(TopLevel.GetTopLevel(this) is not Window owner||!BeginPicker())return;
        string openingText=Model.Draft.Text;
        bool temporaryPreview=false,applied=false;
        void ClearPreview() {
            if(!temporaryPreview)return;
            temporaryPreview=false;PreviewScene?.Invoke(null);
        }
        try {
            var picker=new RoadLaneSurfaceDialog(Model,lane,selection=>{
                if(selection==null){ClearPreview();return;}
                RequirePickerLane(lane,openingText);
                temporaryPreview=true;
                PreviewScene?.Invoke(Model.PreviewLaneSurface(lane,selection));
            }){Icon=owner.Icon};
            if(await picker.ShowDialog<string?>(owner) is {} surface) {
                RequirePickerLane(lane,openingText);
                if(!Model.Catalogue.Surfaces.Any(item=>item.Id==surface))throw new IOException("This surface is no longer available.");
                if(Model.IsGroundFootpath)Model.ReplaceFootpathSurface(lane,surface);
                else {lane.Surface=surface;Model.Apply();}
                lastSurface=surface;changed();applied=true;warning.Text="";
            }
            Build();Render();
        }catch(Exception error){Build();Render();warning.Text=error.Message;}
        finally{ClearPreview();EndPicker();}
        if(applied&&!disposed&&(!Model.IsGroundFootpath||CaptureFootpathIcon!=null)) {
            try {await GenerateIconAsync();}
            catch(Exception error){if(!disposed)warning.Text="Surface applied. Icon generation failed: "+error.Message;}
        }
    }
    private void AddLane()
    {
        if(pickerActive)return;
        Change(()=>{Model.AddDefaultLane(lastSurface);selected=Model.Lanes.Count-1;},true);
    }
    private void LaneRow(int index)
    {
        if(externalPreview&&!Model.Footpath){LaneTableRow(index);return;}
        var lane=Model.Lanes[index];var surface=Model.Surface(lane);var choices=Model.Catalogue.Surfaces;
        bool divider=lane.Divider;
        bool unknown=surface==null;string[] names=(unknown?new[]{"Current: "+lane.Surface}:Array.Empty<string>()).Concat(choices.Select(s=>s.Name)).ToArray();
        var surfaceChoice=Choice(names,unknown?0:choices.IndexOf(surface!),i=>{if(unknown&&i==0)return;lane.Surface=choices[i-(unknown?1:0)].Id;},"LaneSurface"+index);
        var settings=new StackPanel{Spacing=5};
        string kind=Model.Footpath?"Footpath":lane.TramsOnly?"Trams only":lane.VehicleLane?(lane.Pedestrians?"Shared lane":"Vehicle lane"):lane.Pedestrians?"Pedestrian lane":"Divider";
        var header=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=6};
        var laneLabel=Button((Model.Footpath?"Path":"Lane "+(index+1))+" · "+kind,()=>{selected=index;Render();},"Highlight this lane in the preview");laneLabel.Background=Brushes.Transparent;laneLabel.BorderThickness=new(0);laneLabel.Padding=new(0);laneLabel.MinHeight=19;laneLabel.HorizontalContentAlignment=HorizontalAlignment.Left;header.Children.Add(laneLabel);
        if(!externalPreview)settings.Children.Add(header);
        var first=new Grid{ColumnDefinitions=new(Model.Footpath||divider?(externalPreview?"*,130":"*,100"):(externalPreview?"*,130,215":"*,90,215")),ColumnSpacing=8};
        if(externalPreview){header.Children.Remove(laneLabel);first.Children.Add(new StackPanel{Spacing=2,Children={laneLabel,surfaceChoice}});}
        else first.Children.Add(Field("Surface",surfaceChoice));
        var laneWidth=Field(lane.VehicleLane&&!Model.Footpath?"Width (m) · fixed":"Width (m)",Number(lane.Width,v=>Model.SetLaneWidth(lane,v),"LaneWidth"+index,!Model.Footpath&&lane.VehicleLane,lane.MinimumWidth));Grid.SetColumn(laneWidth,1);first.Children.Add(laneWidth);
        if(!Model.Footpath&&!divider){
            var vehicles=Toggle("Vehicles",lane.Vehicles,v=>Model.SetVehicles(lane,v),"LaneVehicles"+index);ToolTip.SetTip(vehicles,"Allow road vehicles; fixes lane width at 4.6 m");
            var pedestrians=Toggle("Pedestrians",lane.Pedestrians,v=>Model.SetPedestrians(lane,v),"LanePedestrians"+index);
            var access=Field("Access",Horizontal(vehicles,pedestrians));Grid.SetColumn(access,2);first.Children.Add(access);
        }
        settings.Children.Add(first);
        if(divider&&!Model.Footpath) {
            var choice=Button(Model.BarrierFor(lane)?.Name??"Choose barrier…",()=>_=ChooseLaneProp(lane,LanePropKind.Barrier));choice.Name="LaneBarrier"+index;
            settings.Children.Add(Field("Barrier",choice));
            if(Model.BarrierFor(lane) is {} barrier&&lane.Width<barrier.Width)
                settings.Children.Add(Button("Widen divider to fit · "+RoadText.Number(barrier.Width)+" m",()=>Change(()=>Model.SetLaneWidth(lane,barrier.Width),true)));
        }
        StackPanel? actions=null;
        Grid? second=null;
        if(!Model.Footpath) {
            second=new Grid{ColumnDefinitions=new("76,*,Auto"),ColumnSpacing=6};
            if(lane.VehicleLane) {
                var direction=Buttons(externalPreview?["→","←"]:["↑","↓"],Array.IndexOf(new[]{"A_TO_B","B_TO_A"},lane.Direction),i=>lane.Direction=new[]{"A_TO_B","B_TO_A"}[i],"LaneDirection"+index,tips:externalPreview?["Forward (A to B) · right in the initial preview","Reverse (B to A) · left in the initial preview"]:["Forward — matches the preview arrow","Reverse — matches the preview arrow"]);foreach(var arrow in direction.Children.OfType<ToggleButton>()){arrow.FontSize=18;arrow.Padding=new(7,0);}AutomationProperties.SetName(direction,"Lane direction");second.Children.Add(direction);
                string[] options=["tram","trolley",RoadLane.UnwiredTram];
                var support=Buttons([ElectricTramLabel,"Trolley",TramLabel],Array.IndexOf(options,lane.Special),i=>{
                    if(i<0)lane.SetSpecial("none");
                    else if(options[i]==RoadLane.UnwiredTram)SelectTransitType(lane,options[i]);
                    else _=ChoosePole(lane,options[i],selectType:true);
                },"LaneSpecial"+index,true,[ElectricTramLabel,"Trolleybus wires",TramLabel]);
                AutomationProperties.SetName(support,"Tram or trolley support");settings.Children.Add(support);
                if(lane.IsTram){var only=Buttons(["Trams only"],lane.TramsOnly?0:-1,i=>lane.SetTramsOnly(i==0),"LaneTramsOnly"+index,true,[Model.Bridge?"Allow only trams":"Allow only trams; road vehicles may still cross this lane"]);only.HorizontalAlignment=HorizontalAlignment.Left;Grid.SetColumn(only,1);second.Children.Add(only);}
            } else if(!lane.Pedestrians&&!Model.Bridge){var junctions=Toggle("Junctions can cross this divider",lane.Junctions,v=>lane.Junctions=v,"DividerJunctions"+index);Grid.SetColumnSpan(junctions,2);second.Children.Add(junctions);}
            actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};Grid.SetColumn(actions,2);second.Children.Add(actions);
            actions.Children.Add(Button("Duplicate",()=>Change(()=>{Model.DuplicateLane(index);selected=index+1;},true),"Copy this lane beside it","saveAction"));
            var remove=Button("Remove",()=>Change(()=>{Model.RemoveLane(index);selected=Math.Min(selected,Model.Lanes.Count-1);},true),"Remove this lane","dangerAction");remove.Name="RemoveLane"+index;remove.IsEnabled=Model.Lanes.Count>1;actions.Children.Add(remove);if(second.Children.Count>0)settings.Children.Add(second);
        }
        if(!Model.Footpath&&lane.HasOverhead) {
            var current=Model.PoleFor(lane);
            var poleButton=Button((current?.Name??"Choose pole model")+" · "+DefinitionDraft.Label(lane.PolePosition),()=>_=ChoosePole(lane,lane.Special));
            poleButton.Name="LanePole"+index;settings.Children.Add(poleButton);
        }
        Control content=settings;
        if(!Model.Footpath) {
            var body=new Grid{ColumnDefinitions=new("*,34"),ColumnSpacing=8};body.Children.Add(settings);
            var moves=new Grid{RowDefinitions=new("*,*"),RowSpacing=4};Grid.SetColumn(moves,1);body.Children.Add(moves);
            var up=LaneMoveButton(index,-1,"Move lane up · left in the road preview");
            var down=LaneMoveButton(index,1,"Move lane down · right in the road preview");Grid.SetRow(down,1);
            foreach(var move in new[]{up,down}){move.FontSize=24;move.Padding=new(0);move.MinHeight=48;move.VerticalAlignment=VerticalAlignment.Stretch;move.HorizontalAlignment=HorizontalAlignment.Stretch;move.HorizontalContentAlignment=HorizontalAlignment.Center;move.VerticalContentAlignment=VerticalAlignment.Center;moves.Children.Add(move);}
            content=body;
        }
        var card=new Border{Child=content,Padding=externalPreview?new(8,5):new(8,5,8,8),Name="LaneCard"+index,BorderThickness=new(2),CornerRadius=new(3)};
        refreshRows.Add(()=>{card.BorderBrush=Brush.Parse(selected==index?"#B49A58":"#D0C7B1");card.Background=Brush.Parse(selected==index?"#F6F0DF":"#FFFCF5");});
        rows.Children.Add(card);
    }
    private void LaneTableRow(int index)
    {
        var lane=Model.Lanes[index];bool divider=lane.Divider;
        int crossingColumns=ShowCrossingColumn?1:0;
        var grid=new Grid{Name="LaneTableRow"+index,ColumnDefinitions=new(LaneColumns),ColumnSpacing=8};
        void Cell(Control control,int column,string label) {
            Grid.SetColumn(control,column);control.VerticalAlignment=VerticalAlignment.Center;
            AutomationProperties.SetName(control,$"Lane {index+1}: {label}");grid.Children.Add(control);
        }
        var number=Button((index+1).ToString(CultureInfo.InvariantCulture),()=>{selected=index;Render();},"Select lane "+(index+1));
        number.Name="LaneNumber"+index;number.Padding=new(0);number.Background=Brushes.Transparent;number.BorderThickness=new(0);
        number.HorizontalContentAlignment=HorizontalAlignment.Center;Cell(number,0,"Number");

        string[] types=["General",ElectricTramLabel,"Trolley","Divider",TramLabel];
        int type=lane.Special switch {"tram"=>1,"trolley"=>2,RoadLane.UnwiredTram=>4,_=>divider?3:0};
        if(lane.ExtensionLaneToken is {} extension){type=types.Length;types=[..types,"Current: "+DefinitionDraft.Label(extension.TrimStart('$'))];}
        var typeChoice=new ComboBox{Name="LaneType"+index,ItemsSource=types,SelectedIndex=type,FontSize=12,MinHeight=30,Padding=new(7,4),HorizontalAlignment=HorizontalAlignment.Stretch,Background=Brush.Parse("#FFFCF5"),BorderBrush=Brush.Parse("#AAA18C")};
        typeChoice.SelectionChanged+=(_,_)=>{
            if(rendering||typeChoice.SelectedIndex<0||typeChoice.SelectedIndex==type)return;
            int next=typeChoice.SelectedIndex;
            if(next is 1 or 2){
                // Keep the displayed type in sync even if the picker cannot open.
                typeChoice.SelectedIndex=type;
                _ = ChoosePole(lane,next==1?"tram":"trolley",selectType:true);return;
            }
            if(next==4){Change(()=>SelectTransitType(lane,RoadLane.UnwiredTram),true);return;}
            if(next>3)return;
            Change(()=>{
                RoadLayoutDraft.ValidateLaneWidth(lane.Width,next==3);
                if(next!=3&&lane.TramsOnly)Model.ValidateBridgeLaneWidth(Model.TotalWidth-lane.Width+4.6);
                bool wasVehicle=lane.Vehicles;
                lane.ExtensionLaneToken=null;lane.SetSpecial("none");lane.IsDivider=next==3;
                if(next==3){lane.Vehicles=false;lane.Pedestrians=false;lane.OtherSupports.Clear();lane.Direction="NONE";}
                else {
                    Model.ClearLaneBarrier(lane);
                    if(!wasVehicle&&lane.Vehicles)Model.SetVehicles(lane,true);
                    if(!lane.VehicleLane)lane.Direction=lane.Pedestrians?"BOTH":"NONE";
                }
            },true);
        };
        Cell(typeChoice,1,"Type");
        AutomationProperties.SetName(typeChoice,$"Lane {index+1}: Type");

        {
            var vehicles=AccessToggle("Vehicles","Road vehicles",lane.Vehicles,value=>Model.SetVehicles(lane,value),"LaneVehicles"+index);
            vehicles.IsEnabled=!divider&&lane.Special!="trolley";
            ToolTip.SetTip(vehicles,divider?"Traffic can not use dividers as lane":lane.Special=="trolley"?"Trolley lanes require vehicle access":"Allow road vehicles; sets and locks the width at 4.6 m");
            var pedestrians=AccessToggle("Pedestrians","Pedestrians",lane.Pedestrians,value=>Model.SetPedestrians(lane,value),"LanePedestrians"+index);
            pedestrians.IsEnabled=!divider;
            if(divider)ToolTip.SetTip(pedestrians,"Traffic can not use dividers as lane");
            var access=Horizontal(vehicles,pedestrians);
            string tramIcon=lane.Special==RoadLane.UnwiredTram?"SteamTrams":"Trams";
            var trams=AccessToggle(tramIcon,"Trams only",lane.TramsOnly,value=>{if(!value)Model.ValidateBridgeLaneWidth(Model.TotalWidth-lane.Width+4.6);lane.SetTramsOnly(value);if(!value)Model.SetVehicles(lane,true);},"LaneTramsOnly"+index);
            trams.IsEnabled=lane.IsTram;
            if(!trams.IsEnabled)ToolTip.SetTip(trams,divider?"Traffic can not use dividers as lane":"Choose a tram lane to enable tram-only access");
            access.Children.Add(trams);
            Cell(access,4,"Access");
        }
        var laneWidth=Number(lane.Width,value=>Model.SetLaneWidth(lane,value),"LaneWidth"+index,lane.VehicleLane,lane.MinimumWidth);
        if(lane.VehicleLane)ToolTip.SetTip(laneWidth,"Vehicle lane width is fixed at 4.6 m; existing authored widths are preserved until explicitly changed.");
        ToolTip.SetShowOnDisabled(laneWidth,true);Cell(laneWidth,2,"Width in metres");
        Cell(LaneSurfaceButton(lane,index),3,"Surface");
        if(lane.VehicleLane) {
            var direction=Buttons(["→","←"],Array.IndexOf(new[]{"A_TO_B","B_TO_A"},lane.Direction),i=>lane.Direction=new[]{"A_TO_B","B_TO_A"}[i],"LaneDirection"+index,tips:["Forward (A to B) · right in the initial preview","Reverse (B to A) · left in the initial preview"]);
            foreach(var arrow in direction.Children.OfType<ToggleButton>()){arrow.FontSize=18;arrow.Padding=new(5,0);}
            Cell(direction,5,"Direction");
        }else if(lane.Pedestrians) {
            var direction=new Grid{Name="LaneDirection"+index,ColumnDefinitions=new("*,*"),ColumnSpacing=3};
            string[] arrows=["→","←"];
            for(int option=0;option<arrows.Length;option++) {
                string arrow=arrows[option];
                var button=new ToggleButton{Name="LaneDirection"+index+"Option"+option,Content=arrow,IsChecked=true,IsEnabled=false,MinHeight=29,Background=Brush.Parse("#0078D4"),Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Stretch};
                // Bidirectional pedestrian travel is fixed; keep both arrows blue
                // instead of allowing the disabled theme to imply no direction.
                button.Template=new FuncControlTemplate<ToggleButton>((control,scope)=>new Border{Background=Brush.Parse("#0078D4"),BorderBrush=Brush.Parse("#006CBE"),BorderThickness=new(1),CornerRadius=new(3),Child=new TextBlock{Text=arrow,FontSize=18,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
                ToolTip.SetTip(button,"Pedestrians can walk both directions");ToolTip.SetShowOnDisabled(button,true);AutomationProperties.SetName(button,"Pedestrians can walk both directions");
                Grid.SetColumn(button,option);direction.Children.Add(button);
            }
            ToolTip.SetTip(direction,"Pedestrians can walk both directions");Cell(direction,5,"Direction");
        }else {
            string reason=divider?"Traffic can not use dividers as lane":"Enable vehicle access to choose a driving direction";
            var direction=Buttons(["→","←"],-1,_=>{},"LaneDirection"+index,tips:[reason,reason]);
            foreach(var arrow in direction.Children.OfType<ToggleButton>()){arrow.IsEnabled=false;arrow.FontSize=18;arrow.Padding=new(5,0);}
            Cell(direction,5,"Direction");
        }
        if(ShowCrossingColumn) {
            var crossings=new StackPanel{Name="LaneCrossingControls"+index,Orientation=Orientation.Horizontal,Spacing=6};
            bool active=divider||lane.Pedestrians||lane.VehicleLane;
            var crossing=AccessToggle("PedestrianCrossing","Pedestrians can cross",active&&Model.EffectivePedestrianCrossings,value=>Model.PedestrianCrossings=value,"LaneCanCross"+index);
            crossing.IsEnabled=active&&Model.CanEditPedestrianCrossings;
            string crossingTip=!active?"Enable lane access before configuring crossings":!Model.CanEditPedestrianCrossings?"Every lane allows pedestrians, so pedestrian crossing is always allowed.":PedestrianCrossingTip;
            ToolTip.SetTip(crossing,crossingTip);AutomationProperties.SetHelpText(crossing,crossingTip);
            crossings.Children.Add(crossing);
            string vehicleTip=divider?"Allow vehicles to cross this divider at junctions. Applies only to this divider.":active?"Junctions can cross general and traffic lanes automatically.":"Enable lane access before configuring crossings";
            var vehicles=AccessToggle("Junction","Junctions can cross",divider?lane.Junctions:active,value=>lane.Junctions=value,"DividerJunctions"+index);
            vehicles.IsEnabled=divider;ToolTip.SetTip(vehicles,vehicleTip);AutomationProperties.SetHelpText(vehicles,vehicleTip);crossings.Children.Add(vehicles);
            Cell(crossings,6,"Can cross");
        }
        bool HasToken(params string[] names)=>lane.Extra.SelectMany(RoadText.Tokens).Any(token=>names.Contains(token.Key,StringComparer.Ordinal));
        bool hasLights=Model.Lights.Any(light=>ReferenceEquals(light.Lane,lane)||light.Lane==null&&(light.Position switch {
            "LEFT"=>index==0,"RIGHT"=>index==Model.Lanes.Count-1,_=>Math.Abs(Model.LaneCenter(lane))<=lane.Width/2
        }));
        var laneContent=new StackPanel{Name="LaneContent"+index,Orientation=Orientation.Horizontal,Spacing=4,HorizontalAlignment=HorizontalAlignment.Left};
        void ContentButton(string label,string name,bool present,Func<string?>? disabledReason=null,Action? open=null) {
            var button=Button("",()=>{selected=index;Render();open?.Invoke();},label);
            button.Name=name+index;button.Width=28;button.Height=30;button.MinHeight=30;button.Padding=new(0);
            button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;
            ToolTip.SetShowOnDisabled(button,true);
            button.Template=new FuncControlTemplate<Button>((control,scope)=>{
                var icon=RoadContentIcons.Icon(label);
                var mutedIcon=RoadContentIcons.Icon(label,true);
                Border Badge(string suffix,string shape,string background,string foreground,double size)=>new(){
                    Name=button.Name+suffix,Width=size,Height=size,CornerRadius=new(2),
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
                    Background=Brush.Parse(background),IsHitTestVisible=false,
                    Child=new PathIcon{Data=Geometry.Parse(shape),Width=size-2,Height=size-2,Foreground=Brush.Parse(foreground)}
                };
                var locked=Badge("DisabledBadge","M6 10 V7 A6 6 0 0 1 18 7 V10 H20 V23 H4 V10 Z M9 10 H15 V7 A3 3 0 0 0 9 7 Z","#EEF0F2","#67747D",10);
                var checkedBadge=Badge("PresentBadge","M2 11 L8 17 L22 3 L25 6 L8 23 L0 14 Z","#1984B7","#FFFFFF",9);
                var chrome=new Border{Name=button.Name+"Chrome",CornerRadius=new(3),BorderThickness=new(1),Padding=new(2),
                    Child=new Grid{Children={icon,mutedIcon,checkedBadge,locked}}};
                void Appearance(){
                    bool enabled=control.IsEnabled,hover=enabled&&control.IsPointerOver;
                    chrome.Background=Brush.Parse(!enabled?"#E6EAED":control.IsPressed?"#B9E1F4":present?"#DDF2FC":hover?"#EAF5FC":"#FAF7EF");
                    chrome.BorderBrush=Brush.Parse(!enabled?"#B7C0C6":control.IsKeyboardFocusWithin?"#9C352A":present||hover?"#318EBA":"#B4AD96");
                    icon.IsVisible=enabled;mutedIcon.IsVisible=!enabled;
                    locked.IsVisible=!enabled;checkedBadge.IsVisible=enabled&&present;
                }
                control.PropertyChanged+=(_,e)=>{if(e.Property==IsEnabledProperty||e.Property==IsPointerOverProperty||e.Property==IsKeyboardFocusWithinProperty||e.Property==Avalonia.Controls.Button.IsPressedProperty)Appearance();};
                Appearance();return chrome;
            });
            void State(){
                string? reason=disabledReason?.Invoke();button.IsEnabled=reason==null;
                string tip=reason??(present?label+" · present on this lane":label);
                ToolTip.SetTip(button,tip);AutomationProperties.SetHelpText(button,tip);
            }
            refreshRows.Add(State);State();
            laneContent.Children.Add(button);
        }
        ContentButton("Barriers","LaneBarriers",lane.Barrier.Length>0||HasToken("BARRIER_MODEL"),()=>Model.LaneObjectUnavailableReason??Model.PropUnavailableReason(lane,LanePropKind.Barrier),()=>_=ChooseLaneProp(lane,LanePropKind.Barrier));
        ContentButton("Street furniture","LaneStreetFurniture",HasToken("PROP_MODEL"),()=>Model.LaneObjectUnavailableReason??Model.PropUnavailableReason(lane,LanePropKind.Furniture),()=>_=ChooseLaneProp(lane,LanePropKind.Furniture));
        ContentButton("Lights","LaneLights",hasLights||HasToken("LIGHTS","LIGHT_MODEL"),()=>Model.LaneObjectUnavailableReason,open:()=>_=ChooseLaneLight(lane));
        ContentButton("Trees","LaneTrees",HasToken("TREE","TREE_TYPE"),()=>Model.LaneTreeUnavailableReason(lane),open:()=>_=ChooseLaneTree(lane));
        ContentButton("Poles","LanePoles",Model.PoleFor(lane)!=null,
            ()=>lane.HasOverhead?null:"Poles are available only on wired tram or trolley lanes",
            ()=>{if(lane.HasOverhead)_=ChoosePole(lane,lane.Special);});
        Cell(laneContent,6+crossingColumns,"Content");

        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};Cell(actions,7+crossingColumns,"Actions");
        var copy=Button("⧉",()=>Change(()=>{Model.DuplicateLane(index);selected=index+1;},true),"Duplicate lane");copy.Name="DuplicateLane"+index;
        copy.Foreground=Brush.Parse("#2F6846");copy.Background=Brush.Parse("#E7EEE4");copy.BorderBrush=Brush.Parse("#728E79");
        if(Model.BridgeLaneWidthError(Model.TotalWidth+lane.Width) is string copyError){copy.IsEnabled=false;ToolTip.SetTip(copy,copyError);ToolTip.SetShowOnDisabled(copy,true);}
        var remove=Button("×",()=>Change(()=>{Model.RemoveLane(index);selected=Math.Min(selected,Model.Lanes.Count-1);},true),"Remove lane");remove.Name="RemoveLane"+index;remove.IsEnabled=Model.Lanes.Count>1;
        remove.Foreground=Brush.Parse("#8B332B");remove.Background=Brush.Parse("#FFF4E9");remove.BorderBrush=Brush.Parse("#B37569");
        var up=LaneMoveButton(index,-1,"Move lane left in definition · up in initial preview");
        var down=LaneMoveButton(index,1,"Move lane right in definition · down in initial preview");
        foreach(var action in new[]{copy,remove,up,down}){action.Width=28;action.FontSize=17;action.Padding=new(0);action.HorizontalContentAlignment=HorizontalAlignment.Center;actions.Children.Add(action);}
        var content=new StackPanel{Spacing=4,Children={grid}};
        if(divider) {
            if(Model.BarrierFor(lane) is {} preset&&lane.Width<preset.Width)content.Children.Add(Button("Widen divider to fit · "+RoadText.Number(preset.Width)+" m",()=>Change(()=>Model.SetLaneWidth(lane,preset.Width),true)));
        }
        var card=new Border{Child=content,Padding=new(8,5),Name="LaneCard"+index,BorderThickness=new(2),CornerRadius=new(3),
            BorderBrush=Brush.Parse(divider?"#BBC8AE":lane.IsTram?"#B4C8D9":lane.Special=="trolley"?"#C6BBD5":lane.Pedestrians?(lane.VehicleLane?"#D7BD91":"#A9CDC4"):"#D0C7B1"),
            Background=Brush.Parse(divider?"#EAF0E1":lane.IsTram?"#E4EFF8":lane.Special=="trolley"?"#EEE7F5":lane.Pedestrians?(lane.VehicleLane?"#FFF0D9":"#E3F2ED"):"#FFFCF5")};rows.Children.Add(card);laneCards.Add((lane,card));
    }
    private Button LaneSurfaceButton(RoadLane lane,int index)
    {
        var choice=Button("",()=>_=ChooseLaneSurface(lane),"Choose or edit the lane surface");
        choice.Name="LaneSurface"+index;choice.HorizontalAlignment=HorizontalAlignment.Stretch;choice.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var label=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=4};
        label.Children.Add(new TextBlock{Text=Model.Surface(lane)?.Name??lane.Surface,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        var caret=new TextBlock{Text="▾",VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(caret,1);label.Children.Add(caret);choice.Content=label;
        return choice;
    }
    private void Render()
    {
        try {
            foreach(var refresh in refreshRows)refresh();
            RefreshLaneVisibility();
            var traffic=Model.Lanes.Where(l=>l.VehicleLane).ToArray();
            trafficNotice.IsVisible=traffic.FirstOrDefault()?.Direction=="A_TO_B"&&traffic.Skip(1).Any(l=>l.Direction=="B_TO_A");
            if(!externalPreview) {
                using var stream=new MemoryStream(renderer.Preview(Model,width:PreviewWidth,height:PreviewHeight,selected:selected));var bitmap=new Bitmap(stream);preview.Source=bitmap;previewBitmap?.Dispose();previewBitmap=bitmap;
                AccessIcons();
            }
            width.Text="Layout width: "+Model.TotalWidth.ToString("0.##",CultureInfo.InvariantCulture)+" m"+(Model.Bridge?"\nRequired deck: "+Model.RequiredBridgeWidth.ToString("0.##",CultureInfo.InvariantCulture)+" m\nCurrent deck: "+Model.BridgeWidth.ToString("0.##",CultureInfo.InvariantCulture)+" m":"");
            if(Model.Bridge&&Model.BridgeWidth+0.00001<Model.RequiredBridgeWidth)warning.Text="The usable part of the bridge deck must fit the combined lane width.";
            else if(Model.ValidationError!=null)warning.Text=Model.ValidationError;
        }catch(Exception e){warning.Text="Preview unavailable: "+e.Message;}
    }
    private void AccessIcons()
    {
        accessIcons.Children.Clear();if(Model.Footpath||preview.Bounds.Width<=0||Model.TotalWidth<=0)return;
        double scale=preview.Bounds.Width/PreviewWidth,left=8*scale,available=(PreviewWidth-16)*scale;
        for(int i=0;i<Model.Lanes.Count;i++) {
            var lane=Model.Lanes[i];double laneWidth=available*lane.Width/Model.TotalWidth;
            var kinds=RoadAccessIcons.Allowed(lane).ToArray();
            if(kinds.Length>0) {
                double size=Math.Clamp(laneWidth-3,10,22);int index=i;
                var badges=new StackPanel{Name="LaneAccess"+i,Spacing=3};
                foreach(string kind in kinds)badges.Children.Add(RoadAccessIcons.Badge(kind,size));
                badges.PointerPressed+=(_,e)=>{selected=index;Render();e.Handled=true;};
                Canvas.SetLeft(badges,left+(laneWidth-size)/2);Canvas.SetTop(badges,37);accessIcons.Children.Add(badges);
            }
            left+=laneWidth;
        }
    }
    public void Dispose(){disposed=true;PickerActiveChanged=null;IconCaptureStateChanged=null;InvalidateIconCapture();CaptureFootpathIcon=null;Model.ControlValidation=null;preview.Source=null;previewBitmap?.Dispose();foreach(var icon in bridgeIcons.Values)icon.Dispose();bridgeIcons.Clear();renderer.Dispose();}
}
