using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using System.Globalization;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
namespace WorldOverhaul.Injector;
public sealed partial class MainWindow
{
    private Action? leaveDefinitionEditor;
    private Func<bool>? definitionDirty;
    private bool discardPrompt;
    private bool savingDefinition;
    private Window? definitionEditorOwner;
    internal bool ReviewDefinitionExports;
    private Grid editorContentArea=null!;
    private Border editorPlayFooter=null!;
    private void EditorFooter(bool editing)
    {
        bool visible = !editing && currentPage == "home";
        editorPlayFooter.IsVisible = visible;
        editorContentArea.RowDefinitions[1].Height = new GridLength(visible ? 100 : 0);
    }
    private async Task ConfirmDefinitionLeave(Action leave)
    {
        if(discardPrompt)return;
        discardPrompt=true;
        try {
            var dialog=new Window {Title="Unsaved changes",Width=420,Height=180,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new StackPanel {Margin=new(20),Spacing=16};panel.Children.Add(Text("Discard your unsaved changes?"));
            var row=new StackPanel {Orientation=Orientation.Horizontal,Spacing=12};
            var keep=EditorActionButton("Keep editing",()=>dialog.Close(false));keep.Classes.Add("secondaryAction");row.Children.Add(keep);
            var discard=EditorActionButton("Discard changes",()=>dialog.Close(true));discard.Classes.Add("confirmDangerAction");row.Children.Add(discard);
            panel.Children.Add(row);dialog.Content=panel;
            if(await dialog.ShowDialog<bool>(definitionEditorOwner??this)){definitionDirty=null;leave();}
        } finally {discardPrompt=false;}
    }
    private sealed record RetainedRailEditor(Grid Host, DefinitionAssetPreview Preview, string Era);
    internal Task<bool> EditInfrastructure(string root,string family,InfrastructureDefinition source,DefinitionDraft? pendingDraft=null,string? returnRoute=null)
        => EditInfrastructureCore(root,family,source,pendingDraft,returnRoute);
    private async Task<bool> EditInfrastructureCore(string root,string family,InfrastructureDefinition source,DefinitionDraft? pendingDraft,string? returnRoute,RetainedRailEditor? retainedRail=null)
    {
        bool basicOnly=family is "roads" or "footpaths" or "road_bridges" or "road_tunnels" or "foot_tunnels" or "foot_bridges";
        bool ramp=family=="road_bridges"&&InfrastructureDefinitions.Directives(source.Original).Any(d=>d.Key=="$IS_RAMP");
        if(busy&&retainedRail==null){SetStatus("Wait for installation preparation to finish before editing definitions.");return false;}
        var images=new List<Bitmap>();
        var modelImports=new List<ModelImportFiles>();
        bool editorFinished=false;
        bool inlinePageMounted=retainedRail!=null&&!editorOnly;
        Grid? inlineLinePage=editorOnly?null:retainedRail?.Host;
        void RemoveInlineLinePage() {
            if(inlineLinePage==null)return;
            editorContentArea.Children.Remove(inlineLinePage);
            pageScroll.IsVisible=true;
            inlineLinePage=null;
        }
        RoadLayoutEditor? layoutEditor=null;
        RoadNativePreview? nativePreview=null;
        RoadTopPreviewPanel? topPreview=null;
        DefinitionAssetPreview? assetPreview=retainedRail?.Preview;
        Grid? railHost=retainedRail?.Host;
        EventHandler? lineLayoutUpdated=null;
        ElectricityDefinitionModelCard? lineModelCard=null;
        UtilityDefinitionModelCard? utilityModelCard=null;
        RailDefinitionSummary? railSummary=null;
        string previewEra=retainedRail?.Era??"default";
        Window? roadWindow=null;
        DefinitionDraft? nextDraft=null;
        bool rebuildRailDraft=false;
        bool savedResult=false;
        using var initializationWatch=new CancellationTokenSource();
        try {
            var draft=pendingDraft??new DefinitionDraft(root,family,source);var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool footpath=family=="footpaths";
            bool electricity=family=="electricity";
            bool utility=UtilityDefinitionSettings.Supports(family);
            bool railEditor=family is "rails" or "rail_bridges";
            bool elevatedGuideway=railEditor&&RailDefinitionKind.IsElevatedGuideway(family,draft.Get("RAIL_CLASS"));
            bool railBridge=family=="rail_bridges"&&!elevatedGuideway;
            bool lineEditor=electricity||utility||railEditor;
            bool roadBridge=family=="road_bridges"&&!ramp;
            if(footpath||roadBridge) {
                draft.Layout??=new RoadLayoutDraft(draft,new RoadCatalogue(RuntimeRoot,footpath:footpath));
                if(roadBridge)draft.Layout.ClampBridgeSpeed();
            }
            bool roadSettings=family=="roads"||roadBridge;
            bool compactRoad=roadSettings||footpath;
            bool separate=compactRoad&&!editorOnly;
            bool fullWindow=separate||editorOnly;
            int settingsTab=footpath?0:1;
            int costsTab=footpath?1:2;
            string layoutNoun=footpath?"footpath":roadBridge?"road bridge":"road";
            bool viewerInitializing=compactRoad&&!ReviewDefinitionExports;
            var editorPage=fullWindow||lineEditor?new StackPanel {Spacing=compactRoad?10:16}:page;
            var headerArea=fullWindow||lineEditor?new StackPanel {Spacing=10}:editorPage;
            if(separate)
                roadWindow=new Window {Name=footpath?"FootpathDefinitionEditor":roadBridge?"RoadBridgeDefinitionEditor":"RoadDefinitionEditor",Title=(draft.IsNew?"Create ":"Edit ")+layoutNoun+" — "+source.Name,
                    Width=Bounds.Width>0?Bounds.Width:Width,Height=Bounds.Height>0?Bounds.Height:Height,
                    MinWidth=850,MinHeight=620,CanResize=true,ShowInTaskbar=false,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#F0E9D8"),Icon=Icon};
            Window editorHost=roadWindow??this;
            Grid? windowContent=null;
            TabControl? roadTabs=null;
            Grid? roadTabPages=null;
            Border? laneFilterSlot=null;
            const double lineEditorSpacing=16;
            if(fullWindow||lineEditor) {
                var content=retainedRail?.Host??new Grid {
                    RowDefinitions=new(compactRoad?"Auto,*,Auto,280":railEditor?"Auto,*,236":lineEditor?"Auto,*,220":"Auto,*"),
                    RowSpacing=compactRoad?DefinitionEditorHeader.ContentSpacing:railEditor?0:lineEditorSpacing,
                    Margin=new(compactRoad?DefinitionEditorHeader.PageInset:24)
                };
                if(compactRoad){content.RowDefinitions[1].MinHeight=roadBridge?260:220;content.RowDefinitions[3].MinHeight=180;}
                windowContent=content;
                if(railEditor)railHost=content;
                if(railEditor)headerArea.Margin=new(0,0,0,lineEditorSpacing);
                // Keep the native host attached while replacing type-dependent controls.
                // Detaching it destroys the child HWND and starts a second viewer process.
                if(retainedRail!=null)
                    foreach(var child in content.Children.Where(child=>child!=assetPreview).ToArray())content.Children.Remove(child);
                content.Children.Add(headerArea);
                if(compactRoad) {
                    roadTabPages=new Grid();
                    Grid.SetRow(roadTabPages,1);content.Children.Add(roadTabPages);
                    string[] tabTitles=footpath?["Footpath layout","Construction costs"]:[roadBridge?"Bridge layout":"Road layout","Settings","Construction costs"];
                    roadTabs=DefinitionEditorHeader.TabStrip("RoadEditorTabs",tabTitles.Select(title=>DefinitionEditorHeader.Tab(title)).ToArray());
                    roadTabs.SelectionChanged+=(_,e)=> {
                        if(e.Source!=roadTabs)return;
                        foreach(var pane in roadTabPages.Children)pane.IsVisible=Equals(pane.Tag,roadTabs.SelectedIndex);
                    };
                }else {
                    var scroll=new ScrollViewer {Name="RoadDefinitionScroll",Content=editorPage,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
                    Grid.SetRow(scroll,1);content.Children.Add(scroll);
                }
                if(fullWindow&&retainedRail==null)editorHost.Content=content;
            }
            definitionEditorOwner=editorHost;
            bool closeApproved=false,completing=false;
            var invalid=new HashSet<string>();definitionDirty=()=>draft.Dirty||invalid.Count>0;
            void Complete(bool saved) {
                if(completing||completion.Task.IsCompleted)return;
                completing=true;
                if(!rebuildRailDraft)RemoveInlineLinePage();
                layoutEditor?.InvalidateIconCapture();
                definitionDirty=null;leaveDefinitionEditor=null;closeApproved=true;
                if(editorOnly&&nextDraft==null)editorOnlyCloseApproved=true;
                if(editorOnly){if(nextDraft==null&&IsVisible)Close();}
                else {
                    if(roadWindow?.IsVisible==true)roadWindow.Close(saved);
                    if(nextDraft==null)Navigate(returnRoute??"infra_"+family);
                }
                // Finish old-window close/navigation before the next editor can
                // install its dirty guard. Avalonia's dialog result may resume inline.
                completion.TrySetResult(saved);
            }
            leaveDefinitionEditor=()=>{
                RemoveInlineLinePage();
                layoutEditor?.InvalidateIconCapture();
                definitionDirty=null;closeApproved=true;completion.TrySetResult(false);
                if(roadWindow?.IsVisible==true)roadWindow.Close(false);
            };
            if(roadWindow!=null) {
                roadWindow.Closing+=(_,e)=>{
                    if(closeApproved)return;
                    if(savingDefinition){e.Cancel=true;return;}
                    if(definitionDirty?.Invoke()==true){e.Cancel=true;_=ConfirmDefinitionLeave(()=>Complete(false));}
                };
                roadWindow.Closed+=(_,_)=>Complete(false);
            } else if(!editorOnly) {
                page.Children.Clear();
                inlinePageMounted=true;
                SetPageContentLayout(fullWidth:false);
                EditorFooter(true);
                if(lineEditor) {
                    inlineLinePage=windowContent!;
                    pageScroll.IsVisible=false;
                    if(retainedRail==null)editorContentArea.Children.Add(inlineLinePage);
                }
            }
            var buttons=new StackPanel {Orientation=compactRoad?Orientation.Vertical:Orientation.Horizontal,Spacing=8};
            if(!compactRoad) {
                var header=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};
                header.Children.Add(new TextBlock {Text=(draft.IsNew?"Creating ":"Editing ")+source.Name,FontSize=26});
                Grid.SetColumn(buttons,1);header.Children.Add(buttons);headerArea.Children.Add(header);
            }
            var error=Text("");error.Name="DefinitionEditorError";error.IsVisible=false;error.PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty)error.IsVisible=!string.IsNullOrEmpty(error.Text);};headerArea.Children.Add(error);
            TabControl? lineTabs=null;
            var settingsPage=editorPage;
            StackPanel? lineCosts=null;
            if(lineEditor) {
                lineTabs=DefinitionEditorHeader.TabStrip(electricity?"ElectricityDefinitionTabs":railEditor?"RailDefinitionTabs":"UtilityDefinitionTabs",
                    DefinitionEditorHeader.Tab(railBridge?"Rail bridge settings":railEditor?"Rail settings":"Line settings"),
                    DefinitionEditorHeader.Tab("Construction cost"));
                settingsPage=new StackPanel {Name=electricity?"ElectricityLineSettings":railEditor?"RailLineSettings":"UtilityLineSettings",Spacing=8};
                lineCosts=new StackPanel {Name=electricity?"ElectricityConstructionPage":railEditor?"RailConstructionPage":"UtilityConstructionPage",Spacing=8,Margin=new(10)};
                var costPage=new Border {IsVisible=false,Background=Brush.Parse("#F5EFE1"),
                    BorderBrush=Brush.Parse("#C9BFA4"),BorderThickness=new(1),Child=lineCosts};
                headerArea.Children.Add(lineTabs);
                editorPage.Children.Add(settingsPage);
                editorPage.Children.Add(costPage);
                lineTabs.SelectionChanged+=(_,e)=>{
                    if(e.Source!=lineTabs)return;
                    settingsPage.IsVisible=lineTabs.SelectedIndex==0;
                    costPage.IsVisible=lineTabs.SelectedIndex==1;
                    if(railEditor) {
                        if(!settingsPage.IsVisible)windowContent!.RowDefinitions[2].Height=new GridLength(0);
                        assetPreview?.SetRailPreviewVisible(settingsPage.IsVisible);
                    }
                };
            }
            Action? refreshSaveState=null;
            RailBridgeWidthControl? bridgeWidthControl=null;
            async Task ObserveViewerInitialization(RoadNativePreview preview)
            {
                try {
                    var failure=await preview.Initialization.WaitAsync(initializationWatch.Token);
                    if(completion.Task.IsCompleted||initializationWatch.IsCancellationRequested||failure!=null)return;
                    viewerInitializing=false;
                    if(roadTabPages!=null)roadTabPages.IsEnabled=true;
                    refreshSaveState?.Invoke();
                }catch(OperationCanceledException) { }
            }
            string? validatedSaveText=null,checkedSaveText=null,saveCheckError=null;
            void Attempt(Action action) {try{action();assetPreview?.Refresh(previewEra);error.Text="";}catch(Exception ex){error.Text=ex.Message;}finally{refreshSaveState?.Invoke();}}
            if(!compactRoad)buttons.Children.Add(EditorActionButton("Cancel",()=>{if(definitionDirty?.Invoke()==true)_=ConfirmDefinitionLeave(()=>Complete(false));else Complete(false);}));
            var save=EditorAsyncButton("Save",async()=>{
                try {
                    if(busy||savingDefinition)throw new IOException("Wait for the current operation to finish.");
                    if(layoutEditor?.IconCapturePending==true)throw new IOException("Wait for the footpath icon to finish updating.");
                    if(invalid.Count>0){if(compactRoad)roadTabs!.SelectedIndex=settingsTab;else if(lineTabs!=null)lineTabs.SelectedIndex=0;throw new IOException("Correct the invalid fields before saving.");}
                    if((compactRoad||electricity)&&!ConstructionResourceEdits.HasWorkers(ElectricityConstruction.Recipe(draft))){
                        if(lineTabs!=null)lineTabs.SelectedIndex=1;else roadTabs!.SelectedIndex=costsTab;
                    }
                    savingDefinition=true;editorHost.IsEnabled=false;error.Text="";
                    draft.ValidateSave();
                    bool live=!ReviewDefinitionExports;
                    if(live)SetStatus("Checking settings and assets…");
                    string output=ReviewDefinitionExports?draft.SaveReview():await draft.SaveAsync();
                    definitionDirty=null;
                    string message=live?"Saved: "+output+". Changes apply on the next game launch.":"Review saved: "+output+". Original definition unchanged.";
                    if(live&&family=="roads") {
                        try {
                            var road=await Task.Run(()=>MatchingBridge.Open(root,output,new RoadCatalogue(RuntimeRoot)));
                            if(!await Task.Run(()=>MatchingBridge.Exists(road))) {
                                editorHost.IsEnabled=true;
                                var dialog=new MatchingBridgeDialog(road);
                                nextDraft=await dialog.ShowDialog<DefinitionDraft?>(editorHost);
                            }
                        }catch(Exception ex){log.WriteException("Matching bridge offer failed after road save",ex);message+=" Matching bridge check unavailable: "+ex.Message;}
                    }
                    SetStatus(message);savingDefinition=false;Complete(true);
                }catch(Exception ex){error.Text=ex.Message;SetStatus("Definition save failed: "+ex.Message);}
                finally {savingDefinition=false;editorHost.IsEnabled=true;refreshSaveState?.Invoke();}
            });save.Classes.Add("saveAction");buttons.Children.Add(save);
            if(railBridge)ToolTip.SetShowOnDisabled(save,true);
            refreshSaveState=()=>{
                if(completion.Task.IsCompleted)return;
                if(railBridge) {
                    string? widthIssue=bridgeWidthControl?.SaveIssue;
                    save.IsEnabled=bridgeWidthControl!=null && widthIssue==null && !savingDefinition;
                    ToolTip.SetTip(save,widthIssue);
                    Avalonia.Automation.AutomationProperties.SetHelpText(save,widthIssue??"Save this rail bridge definition.");
                    return;
                }
                if(!compactRoad)return;
                string? reason=null;
                if(viewerInitializing)reason="Waiting for the 3D viewer to initialize.";
                else if(busy||savingDefinition)reason="Wait for the current operation to finish.";
                else if(layoutEditor?.IconCapturePending==true)reason="Wait for the footpath icon to finish updating.";
                else if(invalid.Count>0)reason="Correct these fields before saving: "+string.Join(", ",invalid.Select(DefinitionDraft.Label))+".";
                else {
                    try {
                        var badNumber=editorHost.GetVisualDescendants().OfType<NumericUpDown>().FirstOrDefault(n=>n.IsEnabled&&
                            (DataValidationErrors.GetHasErrors(n)||!decimal.TryParse(n.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var value)||value<n.Minimum||value>n.Maximum));
                        if(badNumber!=null)reason="Enter valid numbers in the "+layoutNoun+" and construction fields before saving.";
                        else draft.ValidateSave();
                    }catch(Exception ex){reason=ex.Message;}
                    if(reason==null&&validatedSaveText!=draft.Text)reason=checkedSaveText==draft.Text&&saveCheckError!=null?saveCheckError:"Checking the definition and required assets…";
                }
                save.IsEnabled=reason==null;
                string help=reason??"Save this "+layoutNoun+" definition.";
                ToolTip.SetTip(save,new TextBlock {Text=help,MaxWidth=440,TextWrapping=TextWrapping.Wrap});
                Avalonia.Automation.AutomationProperties.SetHelpText(save,help);
            };
            if(compactRoad) {
                buttons.Children.Remove(save);
                save.Name="SaveRoadDefinition";
                save.IsEnabled=false;ToolTip.SetShowOnDisabled(save,true);ToolTip.SetShowDelay(save,200);
                var cancel=ActionButton("Cancel",()=>Complete(false));cancel.Name="CancelRoadDefinition";cancel.IsCancel=true;
                var actions=DefinitionEditorHeader.Actions(cancel,save);
                if(!footpath) {
                    laneFilterSlot=new Border{Height=42};
                    roadTabs!.SelectionChanged+=(_,e)=>{if(e.Source==roadTabs)laneFilterSlot.IsVisible=roadTabs.SelectedIndex==0;};
                }
                headerArea.Children.Insert(0,new DefinitionEditorHeader.Bar(roadTabs!,laneFilterSlot,actions));
            }
            string SectionKey(string title)=>"infrastructure-definition/"+family+"/"+title;
            StackPanel Section(string title,bool open,bool fixedOpen=false) {
                if(compactRoad) {
                    var tabBody=new StackPanel {Spacing=8,Margin=new(8)};
                    int index=title=="Road layout"?0:title=="Basic settings"?settingsTab:costsTab;
                    var pane=new ScrollViewer {Name=index==0?"RoadDefinitionScroll":index==costsTab?"RoadConstructionScroll":"RoadSettingsScroll",
                        Tag=index,Content=tabBody,IsVisible=roadTabs!.SelectedIndex==index,
                        VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
                        HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
                    roadTabPages!.Children.Add(pane);
                    return tabBody;
                }
                string key=SectionKey(title);
                if(!fixedOpen)open=menuOpenStates.GetValueOrDefault(key,open);
                var body=new StackPanel {Spacing=8,Margin=new(fixedOpen?8:10),IsVisible=open};
                var heading=new TextBlock {Text=(fixedOpen?"":open?"▼ ":"▶ ")+title,FontWeight=FontWeight.SemiBold,FontSize=fixedOpen?14:16};
                var group=new StackPanel();
                if(fixedOpen)group.Children.Add(new Border {Background=Brush.Parse("#DFD7C0"),Padding=new(8,3),Child=heading});
                else {
                    var button=new Button {Content=heading,Background=Brush.Parse("#DFD7C0"),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new(10,7),CornerRadius=new(0)};
                    button.Click+=(_,_)=>{
                        bool expanded=!body.IsVisible;
                        body.IsVisible=expanded;
                        heading.Text=(expanded?"▼ ":"▶ ")+title;
                        menuOpenStates[key]=expanded;
                    };
                    group.Children.Add(button);
                }
                group.Children.Add(body);
                (fixedOpen?headerArea:settingsPage).Children.Add(new Border {BorderBrush=Brush.Parse("#C9BFA4"),BorderThickness=new(1),Background=Brush.Parse("#F5EFE1"),Child=group});return body;
            }
            var basic=Section("Basic settings",true,compactRoad);
            StackPanel? roadLayout;
            if(footpath) {
                basic.Children.Add(new TextBlock {Text="Basic settings",FontSize=16,FontWeight=FontWeight.SemiBold});
                roadLayout=new StackPanel {Spacing=6,Children={new TextBlock {Text="Lane layout",FontSize=16,FontWeight=FontWeight.SemiBold}}};
            }else roadLayout=basicOnly&&!ramp?Section("Road layout",true):null;
            var cost=lineCosts??Section("Construction cost",true);
            var lineDefinition=lineEditor?Section("Definition settings",true):null;
            var advanced=ramp||railEditor?new StackPanel():compactRoad?new StackPanel {Spacing=8}:Section(lineEditor?"Advanced settings":"Advanced edits",false);
            if(lineEditor && windowContent is {} lineContent) {
                lineLayoutUpdated=(_,_)=> {
                    if(railEditor&&!settingsPage.IsVisible)return;
                    double spacing=railEditor?lineEditorSpacing:lineContent.RowSpacing;
                    double available=lineContent.Bounds.Height-headerArea.Bounds.Height-2*spacing;
                    if(available<=0)return;
                    // Reserve the ordinary rows and the Advanced heading. Its expanded fields can scroll.
                    double required=editorPage.DesiredSize.Height;
                    if(settingsPage.IsVisible && advanced.IsVisible)required-=advanced.DesiredSize.Height;
                    double height=Math.Floor(settingsPage.IsVisible
                        ? Math.Max(utility||railEditor?150:0,available-required)
                        : Math.Clamp(available-required,160,240));
                    if(railEditor)height+=spacing; // The preview's separation is inside its row.
                    if(lineContent.RowDefinitions[2].Height.Value!=height)
                        lineContent.RowDefinitions[2].Height=new GridLength(height);
                };
                lineContent.LayoutUpdated+=lineLayoutUpdated;
            }
            var models=ramp||lineEditor?new StackPanel():compactRoad?new StackPanel {Spacing=8}:Section("Models & textures",false);
            if(!lineEditor) {
                var warning=Text("Warning: changing models and textures without modding experience has a high chance of making this definition unusable or causing crashes.");warning.Foreground=Brush.Parse("#B02018");models.Children.Add(warning);
            }
            Grid Pair(Control left,Control right) {var grid=new Grid {ColumnDefinitions=new("*,*"),ColumnSpacing=14};Grid.SetColumn(left,0);grid.Children.Add(left);Grid.SetColumn(right,1);grid.Children.Add(right);return grid;}
            StackPanel Field(string label,Control input,bool advancedHelp=false) {
                if(input is Avalonia.Controls.Primitives.TemplatedControl field){field.FontSize=13;field.MinHeight=32;field.Padding=new(8,4);}
                var caption=new TextBlock {Text=label,FontSize=compactRoad?11:12,VerticalAlignment=VerticalAlignment.Center};
                var p=new StackPanel {Spacing=2};
                if(compactRoad&&advancedHelp&&DefinitionFieldContract.RoadHelp(input.Name??label) is {} explanation) {
                    var info=new Border {Name=(input.Name??label.Replace(" ",""))+"Info",Width=15,Height=15,CornerRadius=new(8),Background=Brush.Parse("#087DBD"),BorderBrush=Brushes.White,BorderThickness=new(1),VerticalAlignment=VerticalAlignment.Center,
                        Child=new TextBlock {Text="i",FontSize=11,FontWeight=FontWeight.Bold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
                    ToolTip.SetTip(info,new TextBlock {Text=explanation,MaxWidth=400,TextWrapping=TextWrapping.Wrap});ToolTip.SetShowDelay(info,200);
                    Avalonia.Automation.AutomationProperties.SetName(info,label+" explanation");
                    Avalonia.Automation.AutomationProperties.SetHelpText(input,explanation);
                    p.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=5,Children={caption,info}});
                }else p.Children.Add(caption);
                p.Children.Add(input);return p;
            }
            // TextChanged may be queued for the initial Text assignment. Displaying
            // an INTERNAL_NAME/localization fallback must not create NAME_STR.
            string? displayedName=draft.Get("NAME_STR")??(draft.NewDefinition?"":source.Name);
            var name=new TextBox {Name="DefinitionName",Text=displayedName};name.TextChanged+=(_,_)=>{if(name.Text==displayedName)return;displayedName=name.Text;if(name.Text==InfrastructureEdit.Value(draft.Text,"NAME_STR")){invalid.Remove("NAME_STR");return;}invalid.Add("NAME_STR");Attempt(()=>{if(string.IsNullOrWhiteSpace(name.Text)||name.Text.Any(c=>char.IsControl(c)||c=='"'))throw new IOException("Enter a name without quotes or line breaks.");draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\""+name.Text.Trim()+"\"");invalid.Remove("NAME_STR");});};
            int iconSize=footpath?76:compactRoad||lineEditor?96:64;
            var icon=new Image {Width=iconSize,Height=iconSize,Stretch=Stretch.Uniform};
            if(railEditor)icon.Name="RailDefinitionIcon";
            // Existing electricity artwork is already authored for the 96 px icon.
            // Show those bytes intact; import/generation prepares new artwork explicitly.
            void Preview() {if(draft.IsEmptyNewLayout){icon.Source=null;return;}try {byte[] bare=draft.GeneratedLayoutIcon??(electricity?draft.LoadBare():draft.PrepareBareIcon());if(draft.GeneratedLayoutIcon==null&&draft.Get("POWER_MODE") is "OVERHEAD" or "INTEGRATED")bare=DefinitionIcon.Overlay(bare,File.ReadAllBytes(Path.Combine(RuntimeRoot,"vfx/infrastructure/icon_overlays/electric.png")));using var stream=new MemoryStream(bare);var bitmap=new Bitmap(stream);images.Add(bitmap);icon.Source=bitmap;}catch(Exception ex){error.Text=ex.Message;}}
            var iconPanel=new StackPanel {Spacing=5};
            if(!lineEditor)iconPanel.Children.Add(icon);
            async Task<IReadOnlyList<IStorageFile>> Browse(string title,string extension,bool multiple) => await editorHost.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {Title=title,AllowMultiple=multiple,SuggestedStartLocation=await editorHost.StorageProvider.TryGetFolderFromPathAsync(draft.AssetFolder),FileTypeFilter=[new FilePickerFileType(extension.ToUpperInvariant()+" files"){Patterns=["*"+extension]}]});
            async Task<byte[]?> ChooseIcon() {
                var files=await Browse("Choose square PNG icon",".png",false);
                if(files.Count==0)return null;
                string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
                if(new FileInfo(path).Length>DefinitionIcon.MaxBytes)throw new IOException("Icon exceeds 8 MiB.");
                return DefinitionIcon.Prepare(await File.ReadAllBytesAsync(path));
            }
            if(!roadSettings)iconPanel.Children.Add(EditorAsyncButton(lineEditor?"Edit icon":"Change icon",async()=>{
                try {
                    if(footpath&&layoutEditor!=null)await layoutEditor.ImportFootpathIconAsync(ChooseIcon);
                    else if(await ChooseIcon() is {} bytes&&!completion.Task.IsCompleted){draft.BareIcon=bytes;draft.GeneratedLayoutIcon=null;Preview();}
                }catch(Exception ex){if(!completion.Task.IsCompleted)error.Text=ex.Message;}
            }));
            if(electricity) {
                var generate=new Button { Name="GenerateElectricityIcon", Content="Generate icon", Classes={"editorAction"} };
                generate.Click+=async (_,_)=>{
                    if(!settingsPage.IsEnabled||savingDefinition)return;
                    settingsPage.IsEnabled=save.IsEnabled=false;
                    generate.Content="Rendering…";
                    try {
                        string reference=draft.Get("ELECTRICITY_MODEL")??throw new IOException("Choose an electricity model first.");
                        string? rating=draft.Get("CAPACITY_MW");
                        if(invalid.Contains("CAPACITY_MW")||!DefinitionFieldContract.ValidNumber("CAPACITY_MW",rating))
                            throw new IOException("Enter the line’s capacity in MW before generating its icon.");
                        double capacity=double.Parse(rating!,NumberStyles.Float,CultureInfo.InvariantCulture);
                        string runtime=RuntimeRoot, era=previewEra;
                        string? variant=draft.Get("ELECTRICITY_VARIANT");
                        var token=initializationWatch.Token;
                        byte[] result=await Task.Run(()=>ElectricityLineIcon.GenerateAsync(runtime,reference,era,variant,capacity,token),token);
                        if(completion.Task.IsCompleted)return;
                        draft.BareIcon=result;
                        draft.GeneratedLayoutIcon=null;
                        error.Text="";
                        Preview();
                    }catch(Exception ex){if(!completion.Task.IsCompleted)error.Text=ex.Message;}
                    finally {
                        if(!completion.Task.IsCompleted){
                            generate.Content="Generate icon";
                            settingsPage.IsEnabled=save.IsEnabled=true;
                        }
                    }
                };
                ToolTip.SetTip(generate,"Render a side view of the selected line model with its capacity in MW.");
                iconPanel.Children.Add(generate);
            }
            if(utility||railEditor) {
                var generate=new Button {Name=railEditor?"GenerateRailIcon":"GenerateUtilityIcon",Content="Generate icon",Classes={"editorAction"}};
                generate.Click+=async (_,_)=> {
                    if(!settingsPage.IsEnabled||savingDefinition||assetPreview==null)return;
                    settingsPage.IsEnabled=save.IsEnabled=false;generate.Content="Rendering…";
                    try {
                        byte[] result=DefinitionIcon.Prepare(await assetPreview.CaptureModelPreviewAsync(),keepFrame:elevatedGuideway);
                        if(completion.Task.IsCompleted)return;
                        draft.BareIcon=result;draft.GeneratedLayoutIcon=null;error.Text="";Preview();
                    }catch(Exception ex){if(!completion.Task.IsCompleted)error.Text=ex.Message;}
                    finally {
                        if(!completion.Task.IsCompleted){generate.Content="Generate icon";settingsPage.IsEnabled=save.IsEnabled=true;refreshSaveState?.Invoke();}
                    }
                };
                ToolTip.SetTip(generate,"Create an icon from the selected model preview.");
                iconPanel.Children.Add(generate);
            }
            if(footpath) {
                var generateIcon=EditorAsyncButton("Generate icon",async()=>{
                    try {if(layoutEditor!=null){error.Text="";await layoutEditor.GenerateIconAsync();}}
                    catch(Exception ex){if(!completion.Task.IsCompleted)error.Text=ex.Message;}
                });
                generateIcon.Name="GenerateFootpathIcon";
                iconPanel.Children.Add(generateIcon);
            }
            foreach(var control in iconPanel.Children.OfType<Button>()){control.FontSize=12;control.Padding=new(9,5);control.HorizontalAlignment=HorizontalAlignment.Center;}
            var nameField=Field("Name",name);
            if(!compactRoad&&!lineEditor) {
                var identity=new Grid {ColumnDefinitions=new("110,*"),ColumnSpacing=12};identity.Children.Add(iconPanel);Grid.SetColumn(nameField,1);identity.Children.Add(nameField);basic.Children.Add(identity);
            }
            Preview();
            var basicFields=new List<Control>();var advancedFields=new List<Control>();var modelFields=new List<Control>();
            var lineFields=new List<Control>();
            Control? walkingSpeedField=null;TextBox? walkingSpeedInput=null;
            void WalkingSpeedVisibility() {
                if(walkingSpeedField==null||!basicOnly)return;
                bool allowed=family=="footpaths"||(draft.Layout?.Lanes.Any(l=>l.Pedestrians)
                    ??InfrastructureDefinitions.Directives(draft.Text).Any(d=>d.Key=="$SUPPORTS"&&d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(s=>s is "PEDESTRIANS" or "ALL")));
                // Visibility does not remove the scalar from the draft/export. If
                // invalid input is hidden, retain its last valid stored value.
                if(!allowed&&invalid.Remove("MAX_WALKING_SPEED"))walkingSpeedInput!.Text=draft.Get("MAX_WALKING_SPEED");
                walkingSpeedField.IsVisible=allowed;
            }
            var optionalScalars=draft.OptionalScalars().ToHashSet(StringComparer.Ordinal);
            if(electricity&&draft.Flag("SUBCATEGORY_")=="SUBCATEGORY_OVERHEAD"&&draft.Get("PILLAR_SPACING")==null)optionalScalars.Add("PILLAR_DISTANCE");
            Action? refreshElectricityCosts=null;
            var refreshRoadDefaults=new List<Action>();
            Action? refreshRailSpeed=null;
            foreach(string key in DefinitionDraft.Scalars.Concat(optionalScalars).Distinct()) {
                if(elevatedGuideway&&key=="PILLAR_DISTANCE")continue;
                if(electricity&&key is "MAX_END_HEIGHT" or "MIN_HEIGHT" or "PILLAR_END_CLEARANCE")continue;
                if(key is "ACTIVE_FROM_YEAR" or "ACTIVE_BEFORE_YEAR")continue; // These gates belong to their construction phase.
                if(roadSettings&&key is "SAMPLE_DISTANCE" or "TEXTURE_V_SCALE" or "VERTICAL_OFFSET" or "MAX_SAMPLE_TURN_ANGLE" or "EARTHWORK_SLOPE_ANGLE" or "MAX_CROSS_SLOPE_ANGLE")continue;
                if(roadBridge&&key is "DECK_VERTICAL_OFFSET" or "MESH_WIDTH_FACTOR" or "PLACEMENT_CLEARANCE" or "MAX_SLOPE_COMPONENT" or "MAXIMUM_SELECTABLE_RADIUS" or "MINIMUM_RADIUS" or "INITIAL_CURVE_RADIUS")continue;
                if(InfrastructureDefinitions.Directives(draft.Text).Count(d=>d.Key=="$"+key)>1)continue;
                if(basicOnly&&key=="WIDTH")continue; // Width belongs to each lane, never the first matching token.
                if(DefinitionDraft.IsBridgeLimit(key)) {
                    if(family!="road_bridges"||ramp)continue;
                    string? displayedLimit=draft.Get(key)??DefinitionFieldContract.BridgeDefault(draft,key);
                    var limit=new TextBox {Name=key,Text=displayedLimit};
                    ToolTip.SetTip(limit,key=="BRIDGE_MAXIMUM_GRADE"?"Maximum bridge slope in percent. Zero permits only level bridges. Leave empty to use the default.":"Smallest permitted curve radius in metres. Larger values require gentler turns. Leave empty to use the default.");
                    limit.TextChanged+=(_,_)=>{if(limit.Text==displayedLimit)return;displayedLimit=limit.Text;invalid.Add(key);Attempt(()=>{draft.SetBridgeLimit(key,limit.Text);invalid.Remove(key);});};
                    var limitField=Field(DefinitionDraft.Label(key),limit,advancedHelp:true);
                    void RefreshLimit() {
                        limitField.IsVisible=key!="BRIDGE_MINIMUM_RADIUS"||DefinitionFieldContract.CurvedBridge(draft);
                        if(invalid.Contains(key)||limit.IsKeyboardFocusWithin)return;
                        displayedLimit=draft.Get(key)??DefinitionFieldContract.BridgeDefault(draft,key);limit.Text=displayedLimit;
                    }
                    refreshRoadDefaults.Add(RefreshLimit);limit.LostFocus+=(_,_)=>RefreshLimit();RefreshLimit();
                    advancedFields.Add(limitField);continue;
                }
                if(ramp&&!draft.IsBasic(key))continue;
                bool newRoadSpeed=draft.NewDefinition&&family is "roads" or "road_bridges" or "footpaths"&&key is "MAX_DRIVING_SPEED" or "MAX_WALKING_SPEED";
                string? value=draft.Get(key);if((utility||railEditor)&&value==null)continue;if(value==null&&!optionalScalars.Contains(key)&&!newRoadSpeed&&!(electricity&&key=="CAPACITY_MW"))continue;
                bool slopePercent=compactRoad&&key=="MAX_SLOPE_COMPONENT";
                string? displayedValue=value!=null?(slopePercent?DefinitionFieldContract.RoadSlopeDisplay(value):value):(roadSettings?DefinitionFieldContract.RoadDefault(draft,key):null);
                var input=new TextBox {Name=key,Text=displayedValue,Watermark=!utility&&!railEditor&&!roadSettings&&optionalScalars.Contains(key)?"Default":null};
                if(railEditor&&key=="MAX_SPEED")refreshRailSpeed=()=>{
                    invalid.Remove(key);
                    displayedValue=draft.Get(key);
                    input.Text=displayedValue;
                };
                if(roadSettings)refreshRoadDefaults.Add(()=>{
                    if((!roadBridge&&key!="MAX_DRIVING_SPEED"&&draft.Get(key)!=null)||invalid.Contains(key)||input.IsKeyboardFocusWithin)return;
                    displayedValue=draft.Get(key)??DefinitionFieldContract.RoadDefault(draft,key);input.Text=displayedValue;
                });
                input.TextChanged+=(_,_)=> {
                    if(input.Text==displayedValue)return;
                    displayedValue=input.Text;
                    if(!slopePercent&&(input.Text??"")==(draft.Get(key)??"")){invalid.Remove(key);return;}
                    if(newRoadSpeed&&string.IsNullOrWhiteSpace(input.Text)){Attempt(()=>{draft.Remove(key);invalid.Remove(key);});return;}
                    if(string.IsNullOrWhiteSpace(input.Text)&&optionalScalars.Contains(key)){Attempt(()=>{draft.Remove(key);invalid.Remove(key);foreach(var refresh in refreshRoadDefaults)refresh();});return;}
                    string storedValue=input.Text??"";
                    if(slopePercent&&!DefinitionFieldContract.TryRoadSlopeComponent(storedValue,out storedValue)){invalid.Add(key);error.Text="Enter a valid maximum slope percentage.";return;}
                    if(!DefinitionFieldContract.ValidNumber(key,storedValue)){invalid.Add(key);error.Text="Invalid "+DefinitionDraft.Label(key);return;}
                    invalid.Add(key);Attempt(()=>{draft.Set(key,storedValue);invalid.Remove(key);foreach(var refresh in refreshRoadDefaults)refresh();});
                };
                if(electricity&&key is "PILLAR_DISTANCE" or "PILLAR_SPACING")
                    input.TextChanged+=(_,_)=>refreshElectricityCosts?.Invoke();
                if(roadSettings)input.LostFocus+=(_,_)=>{foreach(var refresh in refreshRoadDefaults)refresh();};
                string label=compactRoad?key switch {
                    "MAX_DRIVING_SPEED" when footpath=>"Service vehicle speed (km/h)",
                    "MAX_SLOPE_COMPONENT"=>"Maximum slope (%)",
                    "MAX_SAMPLE_TURN_ANGLE"=>"Maximum joined-end turn (rad)",
                    "PLACEMENT_CLEARANCE"=>"Placement clearance (m)",
                    "EARTHWORK_SLOPE_ANGLE"=>"Earthwork cross-slope threshold (rad)",
                    "MAX_CROSS_SLOPE_ANGLE"=>"Maximum terrain cross-slope (rad)",
                    _=>DefinitionDraft.Label(key)
                }:DefinitionDraft.Label(key);
                if(electricity&&key=="PLACEMENT_CLEARANCE")label="Placement clearance (m)";
                if(utility){label=UtilityDefinitionSettings.Label(key);ToolTip.SetTip(input,UtilityDefinitionSettings.Help(key));}
                var field=Field(label,input,advancedHelp:!draft.IsBasic(key));
                if(railEditor) {
                    var fields=key switch {
                        "MAX_SPEED" or "MAX_DRIVING_SPEED" or "PILLAR_DISTANCE" or "PILLAR_SPACING"=>lineFields,
                        "CROSSING_HEIGHT_TOLERANCE" or "MIN_HEIGHT" when elevatedGuideway=>lineFields,
                        "DECK_VERTICAL_OFFSET" when family=="rails"=>lineFields,
                        _=>advancedFields
                    };
                    fields.Add(field);
                    continue;
                }
                if(utility){(UtilityDefinitionSettings.IsPrimary(family,key)?lineFields:advancedFields).Add(field);continue;}
                if(electricity&&key is "CAPACITY_MW" or "PILLAR_DISTANCE" or "PILLAR_SPACING" or "PLACEMENT_CLEARANCE")lineFields.Add(field);
                else if(key=="SLEEPER_DISTANCE")modelFields.Add(field);
                else if(draft.IsBasic(key))basicFields.Add(field);
                else advancedFields.Add(field);
                if(key=="MAX_WALKING_SPEED"){walkingSpeedField=field;walkingSpeedInput=input;}
            }
            if(!ramp&&!roadBridge&&(draft.Get("OVER_BUILDINGS_ALLOWED") is not null||family=="foot_bridges")) {
                string? overBuildings=draft.Get("OVER_BUILDINGS_ALLOWED");
                var input=new CheckBox {Name="OVER_BUILDINGS_ALLOWED",Content="Allow crossing buildings",IsChecked=overBuildings=="1"};
                input.IsCheckedChanged+=(_,_)=>Attempt(()=>draft.Set("OVER_BUILDINGS_ALLOWED",input.IsChecked==true?"1":"0"));
                advancedFields.Add(input);
            }            ComboBox Choice(string label,string[] values,string? selected,Action<string> change,List<Control> list,Func<string,string>? display=null) {
                var combo=new ComboBox {Name=label.Replace(" ",""),ItemsSource=values.Select(display??DefinitionDraft.Label).ToArray(),SelectedIndex=Array.IndexOf(values,selected),HorizontalAlignment=HorizontalAlignment.Stretch};
                combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex>=0 && values[combo.SelectedIndex]!=selected)Attempt(()=>{change(values[combo.SelectedIndex]);selected=values[combo.SelectedIndex];});};list.Add(Field(label,combo));return combo;
            }
            var refreshReferences=new List<Action>();
            void RefreshReferences(){foreach(var refresh in refreshReferences)refresh();utilityModelCard?.Refresh(previewEra);}
            var refreshRailClassification=new List<Action>();
            var categoryFields=new List<Control>();
            TextBox? automaticCategory=null,automaticSubcategory=null;
            void RefreshRoadClassification() {
                if(!roadSettings||draft.Layout==null)return;
                automaticCategory!.Text=DefinitionDraft.Label(draft.Layout.AutomaticCategory["CATEGORY_".Length..]);
                automaticSubcategory!.Text=DefinitionDraft.Label(draft.Layout.AutomaticSubcategory["SUBCATEGORY_".Length..]);
            }
            var definitions=InfrastructureDefinitions.Read(root,family);
            if(roadSettings) {
                automaticCategory=new TextBox {Name="Category",IsReadOnly=true};
                automaticSubcategory=new TextBox {Name="Subcategory",IsReadOnly=true};
                categoryFields.Add(Field("Category",automaticCategory));
                categoryFields.Add(Field("Subcategory",automaticSubcategory));
            }else foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"}) {
                var options=definitions.SelectMany(d=>InfrastructureDefinitions.Directives(d.Original)).Where(d=>d.Key.StartsWith("$"+prefix)||d.Key=="$"+prefix.TrimEnd('_')).Select(d=>d.Key=="$"+prefix.TrimEnd('_')?prefix+d.Value.ToUpperInvariant():d.Key[1..]).Append(draft.Flag(prefix)).Where(s=>s.Length>0).Distinct().Order().ToArray();
                string label=prefix=="CATEGORY_"?"Category":"Subcategory";
                string Display(string flag)=>DefinitionDraft.Label(flag[prefix.Length..]);
                if(!railEditor) {
                    Choice(label,options,draft.Flag(prefix),v=>{draft.SetFlag(prefix,v);RefreshReferences();refreshElectricityCosts?.Invoke();},categoryFields,Display);
                    continue;
                }
                var combo=new ComboBox {Name=label,HorizontalAlignment=HorizontalAlignment.Stretch};
                string[] available=[];
                bool refreshing=false;
                void RefreshClassification() {
                    string flag=draft.Flag(prefix);
                    available=options.Append(flag).Where(value=>value.Length>0).Distinct().Order().ToArray();
                    refreshing=true;
                    combo.ItemsSource=available.Select(Display).ToArray();
                    combo.SelectedIndex=Array.IndexOf(available,flag);
                    refreshing=false;
                }
                combo.SelectionChanged+=(_,_)=>{
                    if(!refreshing&&combo.SelectedIndex>=0&&available[combo.SelectedIndex]!=draft.Flag(prefix))
                        Attempt(()=>{draft.SetFlag(prefix,available[combo.SelectedIndex]);RefreshReferences();});
                };
                refreshRailClassification.Add(RefreshClassification);
                RefreshClassification();
                categoryFields.Add(Field(label,combo));
            }
            RailBridgeTypeEntry? CurrentRailBridgeType()=>family=="rail_bridges"?RailBridgeTypeLibrary.Match(RuntimeRoot,draft).Entry:null;
            void RefreshRailSelectionFields(string? previousSpeed) {
                if(draft.Get("MAX_SPEED")!=previousSpeed)refreshRailSpeed?.Invoke();
                foreach(var refresh in refreshRailClassification)refresh();
                RefreshReferences();
            }
            string[] costEras=utility?["old","mid","late"]:["default","old","mid","late"];
            var eraChoice=railEditor?null:new ComboBox{Name="ConstructionViewingEra",ItemsSource=costEras.Select(DefinitionDraft.Label).ToArray(),
                SelectedIndex=compactRoad||utility?Array.IndexOf(costEras,"mid"):0,Width=160};
            if(railEditor)previewEra=retainedRail?.Era??"mid";
            else if(utility)previewEra=costEras[eraChoice!.SelectedIndex];
            bool catalogueCosts=family is "conveyors" or "factory_connections";
            if(catalogueCosts&&eraChoice!=null) {
                cost.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=8,Children={new TextBlock {Text="Viewing era",VerticalAlignment=VerticalAlignment.Center},eraChoice}});
                cost.Children.Add(Text("Construction comes from the selected catalogue content. Edit its recipe in the content editor.",true));
            }
            var projectedCosts=new StackPanel {Spacing=8,Name="EraConstructionCosts"};
            var railAdditions=railEditor?new StackPanel {Spacing=8,IsVisible=false}:null;
            var railTotals=railEditor?new StackPanel {Spacing=8}:null;
            StackPanel? railEraButtons=null;
            string ConstructionEra()=>eraChoice==null?previewEra:costEras[Math.Max(0,eraChoice.SelectedIndex)];
            var resourceImages=new Dictionary<string,Bitmap>();
            var costSummaryImages=new List<Bitmap>();
            string openingRecipe=draft.Text;
            void ClearProjection() {
                if(railAdditions!=null) {
                    railAdditions.Children.Clear();
                    railAdditions.IsVisible=false;
                    railTotals!.Children.Clear();
                }else projectedCosts.Children.Clear();
                foreach(var image in costSummaryImages){images.Remove(image);image.Dispose();}costSummaryImages.Clear();
            }
            int projectionRevision=0;
            async void RefreshProjection() {
                int revision=++projectionRevision;
                validatedSaveText=null;checkedSaveText=null;saveCheckError=null;refreshSaveState?.Invoke();
                if(draft.IsEmptyNewLayout){ClearProjection();projectedCosts.Children.Add(Text("Add a lane to calculate construction costs.",true));return;}
                if(electricity&&(invalid.Contains("PILLAR_DISTANCE")||invalid.Contains("PILLAR_SPACING"))) {
                    ClearProjection();projectedCosts.Children.Add(Text("Enter a positive pillar distance to calculate construction costs.",true));return;
                }
                string? projectedText=null;bool parsed=false;
                try {
                    await Task.Delay(120);if(revision!=projectionRevision||completion.Task.IsCompleted)return;
                    string era=ConstructionEra();
                    projectedText=draft.Text;
                    string json=await DefinitionSave.ProjectCostsAsync(draft,era);
                    if(revision!=projectionRevision||projectedText!=draft.Text||completion.Task.IsCompleted)return;
                    parsed=true;validatedSaveText=projectedText;checkedSaveText=projectedText;refreshSaveState?.Invoke();
                    ClearProjection();
                    using var projection=System.Text.Json.JsonDocument.Parse(json);
                    decimal projectedModifier=projection.RootElement.GetProperty("costBuildModify").GetDecimal();
                    foreach(var (key,title) in catalogueCosts?new[]{("total","Catalogue construction (total)")}:new[]{("eraAdditions","Era additions"),("total","Total")}) {
                        if(key=="eraAdditions") {
                            if(lineEditor&&projection.RootElement.GetProperty(key).GetArrayLength()==0)continue;
                            string explanation=utility||railEditor?"Selected catalogue models can add construction costs to this definition. These costs can change with the selected era.":"Lamps, props, barriers and trees have their own construction costs. These are added to the road's base costs and can change with the selected era.";
                            var info=ConstructionCostPresentation.Info("ComponentConstructionCostsInfo",explanation);
                            var additions=railAdditions??projectedCosts;
                            additions.IsVisible=true;
                            additions.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,Children={new TextBlock {Text=utility||railEditor?"Additional model construction costs":"Added costs for special infrastructure components",FontWeight=FontWeight.Bold},info}});
                        }else if(compactRoad)projectedCosts.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=14,Children={new TextBlock{Text=title,FontWeight=FontWeight.Bold,VerticalAlignment=VerticalAlignment.Center},
                            ConstructionCostPresentation.PriceEraButtons("ConstructionEra",era,selected=>eraChoice!.SelectedIndex=Array.IndexOf(costEras,selected))}});
                        else if(!railEditor)projectedCosts.Children.Add(new TextBlock{Text=title,FontWeight=FontWeight.Bold});
                        var phases=projection.RootElement.GetProperty(key);
                        if(key=="total") {CostTable(phases,projectedModifier,era);continue;}
                        var componentArtwork=new List<Bitmap>();
                        (railAdditions??projectedCosts).Children.Add(ConstructionCostPresentation.Components(phases,gameRoot,RuntimeRoot,era,projectedModifier,componentArtwork,compact:compactRoad||utility||railEditor));
                        costSummaryImages.AddRange(componentArtwork);images.AddRange(componentArtwork);
                    }
                }catch(Exception ex){if(revision==projectionRevision&&!completion.Task.IsCompleted){if(!parsed){checkedSaveText=projectedText;saveCheckError=ex.Message;}refreshSaveState?.Invoke();ClearProjection();(railTotals??projectedCosts).Children.Add(Text("Cost calculation unavailable: "+ex.Message,true));}}
            }
            void CostTable(System.Text.Json.JsonElement phases,decimal modifier,string era) {
                var projected=phases.EnumerateArray().Select(phase=>new ConstructionCostPhase(
                    phase.GetProperty("phaseToken").GetString()!,phase.GetProperty("amountBasis").GetString()!,
                    phase.GetProperty("resources").EnumerateArray().GroupBy(resource=>resource.GetProperty("resource").GetString()!,StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(group=>group.Key,group=>group.Sum(resource=>resource.GetProperty("amount").GetDecimal()),StringComparer.OrdinalIgnoreCase)));
                var artwork=new List<Bitmap>();
                var table=ConstructionCostPresentation.Totals(projected,gameRoot,era,artwork,modifier,
                    compact:compactRoad||utility||railEditor,preciseQuantities:ElectricityConstruction.UsesPylon(draft));
                if(compactRoad)table.Name="RoadConstructionTotals";
                costSummaryImages.AddRange(artwork);images.AddRange(artwork);(railTotals??projectedCosts).Children.Add(table);
            }
            void SelectConstructionEra(string era) {
                previewEra=era;Attempt(()=>{layoutEditor?.ViewEra(era);lineModelCard?.Refresh(era);utilityModelCard?.Refresh(era);});nativePreview?.ViewEra(era);RefreshProjection();
                if(railEraButtons!=null)ConstructionCostPresentation.SetPriceEra(railEraButtons,era);
            }
            if(eraChoice!=null)eraChoice.SelectionChanged+=(_,_)=>SelectConstructionEra(ConstructionEra());
            var phasePanel=new StackPanel {Spacing=7};
            var slider=new Slider {Name="CostModifier",Orientation=Orientation.Vertical,MinHeight=165,VerticalAlignment=VerticalAlignment.Stretch,HorizontalAlignment=HorizontalAlignment.Center,Minimum=10,Maximum=200,TickFrequency=10,SmallChange=10,LargeChange=10,IsSnapToTickEnabled=true,Value=(double)(InfrastructureEdit.Modifier(draft.Text)*100)};
            foreach(string key in new[]{"SliderThumbBackground","SliderThumbBackgroundPointerOver","SliderThumbBackgroundPressed","SliderTrackValueFill","SliderTrackValueFillPointerOver","SliderTrackValueFillPressed"})slider.Resources[key]=Brush.Parse("#9C352A");
            slider.Resources["SystemAccentColor"]=Color.Parse("#9C352A");slider.Resources["SystemAccentColorDark1"]=Color.Parse("#9C352A");slider.Resources["SystemAccentColorLight1"]=Color.Parse("#9C352A");
            var percent=new TextBlock {FontSize=18,FontWeight=FontWeight.SemiBold,Name="CostModifierLabel",HorizontalAlignment=HorizontalAlignment.Center};
            var costText=new TextBlock {Name="ConstructionCostPreview",IsVisible=false};cost.Children.Add(costText);
            int costRevision=0;
            var baseLabel=new TextBlock {FontSize=12,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            if(!catalogueCosts) {
                var baseHeader=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=10};
                baseHeader.Children.Add(baseLabel);
                var actions=new StackPanel {Orientation=Orientation.Horizontal,Spacing=8};
                if(!compactRoad&&eraChoice!=null) {
                    actions.Children.Add(new TextBlock {Text="Viewing era",FontSize=12,VerticalAlignment=VerticalAlignment.Center});
                    eraChoice.VerticalAlignment=VerticalAlignment.Center;actions.Children.Add(eraChoice);
                }
                var reset=ConstructionCostPresentation.Button("Reset changes","ResetConstructionCosts","danger");
                reset.Click+=(_,_)=>Attempt(()=>{
                    if(draft.Layout is {} layout)layout.ResetConstructionCosts();
                    else {
                        string restored=ConstructionResourceEdits.RestoreRecipe(draft.Text,openingRecipe);
                        if(railEditor) {
                            var opening=new DefinitionDraft(root,family,source) {Text=openingRecipe};
                            if(railBridge)restored=RailBridgeWidthCosts.RestoreRecipeWidth(restored,openingRecipe);
                            restored=RailConstructionRecipe.Update(opening,restored,draft.ReadRailClass());
                        }
                        draft.Text=ElectricityConstruction.UsesPylon(draft)?ElectricityConstruction.WithoutOverride(restored):restored;
                    }
                    slider.Value=(double)(InfrastructureEdit.Modifier(draft.Text)*100);Costs();
                });
                ToolTip.SetTip(reset,draft.Layout!=null?"Recalculate the construction costs for the current lane layout and reset the cost modifier to 100%.":
                    railEditor?"Restore the opening costs with the current rail class and electrification.":
                    ElectricityConstruction.UsesPylon(draft)?"Restore the selected pylon's catalogue recipe and the opening cost modifier.":
                    "Restore the construction recipe and cost modifier from when this editor was opened.");CompactCostAction(reset);actions.Children.Add(reset);
                var addPhase=AsyncButton("+ Add new phase",async()=>{
                    try {string? token=await ChooseConstructionPhase(null,gameRoot,editorHost);if(token!=null){EditRecipe(t=>ConstructionResourceEdits.AddPhase(t,token));Costs();}}
                    catch(Exception ex){Attempt(()=>throw new IOException(ex.Message));}
                });addPhase.Name="AddConstructionPhase";addPhase.Classes.AddRange(["editorAction","constructionAction","saveAction"]);CompactCostAction(addPhase);actions.Children.Add(addPhase);
                Grid.SetColumn(actions,1);baseHeader.Children.Add(actions);cost.Children.Add(baseHeader);
            }
            void EditRecipe(Func<string,string> edit)=>ElectricityConstruction.Edit(draft,edit);
            void CompactCostAction(Button button) {button.MinWidth=108;button.Height=26;button.MinHeight=26;button.FontSize=11;button.Padding=new(6,2);}
            void Costs() {
                RefreshProjection();
                int rendered=++costRevision;
                decimal multiplier=(decimal)Math.Round(slider.Value/10)/10;percent.Text=$"{multiplier*100:0}%";phasePanel.Children.Clear();WrapPanel? resources=null;StackPanel? phaseBody=null;int phaseIndex=-1,resourceIndex=-1;
                bool pylon=ElectricityConstruction.UsesPylon(draft);
                baseLabel.Text=pylon?"Per pylon":compactRoad?"All costs per metre":"Base";
                if(pylon&&ElectricityConstruction.Spacing(draft) is {Length:>0} spacing&&
                    !invalid.Contains("PILLAR_DISTANCE")&&!invalid.Contains("PILLAR_SPACING"))
                    baseLabel.Text+=$" · {spacing} m between pylons";
                string recipe;
                try {recipe=ElectricityConstruction.Recipe(draft,perPylon:true);}
                catch(Exception ex) when(pylon){costText.Text="";phasePanel.Children.Add(Text(ex.Message,true));return;}
                costText.Text=InfrastructureEdit.Costs(recipe,multiplier);
                if(catalogueCosts)return;
                foreach(var d in InfrastructureDefinitions.Directives(recipe)) {
                    if(d.Key=="$PHASE") {int selectedPhase=++phaseIndex;string selectedToken=d.Value;resourceIndex=-1;
                        var phaseGrid=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};
                        phaseBody=new StackPanel {Spacing=3};
                        phaseBody.Children.Add(new TextBlock {Text=DefinitionDraft.Label(d.Value.Replace("SOVIET_CONSTRUCTION_","")),FontWeight=FontWeight.Bold,FontSize=12,VerticalAlignment=VerticalAlignment.Center});
                        resources=new WrapPanel();phaseBody.Children.Add(resources);phaseGrid.Children.Add(phaseBody);
                        var phaseActions=new StackPanel {Orientation=Orientation.Horizontal,Spacing=4,VerticalAlignment=VerticalAlignment.Top};
                        var changePhase=AsyncButton("Change phase",async()=>{
                            try {string before=draft.Text;string? token=await ChooseConstructionPhase(selectedToken,gameRoot,editorHost);if(token!=null){if(draft.Text!=before)throw new IOException("The definition changed while choosing a phase. Please choose again.");EditRecipe(t=>ConstructionResourceEdits.ChangePhase(t,selectedPhase,token));Costs();}}
                            catch(Exception ex){Attempt(()=>throw new IOException(ex.Message));}
                        });changePhase.Name="ChangeConstructionPhase"+selectedPhase;changePhase.Classes.AddRange(["editorAction","constructionAction"]);CompactCostAction(changePhase);phaseActions.Children.Add(changePhase);
                        var deletePhase=ActionButton("Delete phase",()=>Attempt(()=>{EditRecipe(t=>ConstructionResourceEdits.RemovePhase(t,selectedPhase));Costs();}));
                        deletePhase.Name="DeleteConstructionPhase"+selectedPhase;deletePhase.Classes.AddRange(["editorAction","constructionAction","dangerAction"]);CompactCostAction(deletePhase);phaseActions.Children.Add(deletePhase);
                        Grid.SetColumn(phaseActions,1);phaseGrid.Children.Add(phaseActions);
                        phasePanel.Children.Add(new Border {Child=phaseGrid,Background=Brush.Parse("#F9F4E7"),BorderBrush=Brush.Parse("#B8AA8D"),BorderThickness=new(1),CornerRadius=new(5),Padding=new(10,7)});
                        var addResource=new Button{Content="+ Add resource",Name="AddPhaseResource"+selectedPhase,Classes={"editorAction","saveAction"},FontSize=11,FontWeight=FontWeight.SemiBold,Height=26,MinHeight=26,Padding=new(6,2),Margin=new(0,1,0,1),VerticalAlignment=VerticalAlignment.Center};
                        addResource.Click+=async (_,_)=>{try{string before=draft.Text;var choice=await ChooseConstructionResource(ElectricityConstruction.Recipe(draft,perPylon:true),selectedPhase,gameRoot,editorHost);if(choice is {} added){if(draft.Text!=before)throw new IOException("The definition changed while choosing a resource. Please choose again.");EditRecipe(t=>ConstructionResourceEdits.Add(t,selectedPhase,added.Id,added.Amount));Costs();}}catch(Exception ex){Attempt(()=>throw new IOException(ex.Message));}};
                        resources.Children.Add(addResource);
                    }
                    if(d.Key=="$AMOUNT_BASIS"&&resources!=null&&(!(compactRoad||pylon)||d.Value!="SEGMENT_LENGTH")) {
                        string unit=ConstructionCostPresentation.BasisName(d.Value);
                        phaseBody!.Children.Insert(1,new TextBlock{Text=unit,FontSize=12,Foreground=Brush.Parse("#686854")});
                    }
                    if(d.Key!="$COST_RESOURCE"||resources==null)continue;
                    int editedPhase=phaseIndex,editedResource=++resourceIndex;
                    var parts=d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);if(parts.Length<2||!decimal.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var amount))continue;
                    var row=new StackPanel {Orientation=Orientation.Horizontal,Spacing=4,Margin=new(0,1,10,1)};
                    string resource=parts[0]=="prefabs"?"prefabpanels":parts[0];string path=Path.Combine(gameRoot,"media_soviet/resources",resource+".png");
                    if(File.Exists(path)){if(!resourceImages.TryGetValue(path,out var bitmap)){bitmap=new Bitmap(path);images.Add(bitmap);resourceImages[path]=bitmap;}var image=new Image {Source=bitmap,Width=18,Height=18};ToolTip.SetTip(image,DefinitionDraft.Label(resource));row.Children.Add(image);}else row.Children.Add(new TextBlock {Text=DefinitionDraft.Label(resource)});
                    var baseAmount=new NumericUpDown{Name="BaseCost"+editedPhase+"_"+editedResource,Minimum=0,Maximum=decimal.MaxValue,Increment=0.001m,Value=amount,Width=128,Height=26,MinHeight=26,FontSize=11,Padding=new(4,1),FormatString="0.#########"};
                    var calculatedAmount=new TextBlock {Text=(amount*multiplier).ToString("0.###",CultureInfo.InvariantCulture),FontSize=11,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center,IsVisible=multiplier!=1};
                    ToolTip.SetTip(calculatedAmount,"Amount including the cost modifier.");
                    // Commit edits without rebuilding the pressed action button before
                    // its Click arrives. Older rows cannot write into a rebuilt recipe.
                    baseAmount.LostFocus+=(_,_)=>{if(rendered==costRevision&&baseAmount.Value is decimal value&&value!=amount)Attempt(()=>{EditRecipe(t=>ConstructionBaseEdit.Set(t,editedPhase,editedResource,value));amount=value;calculatedAmount.Text=(amount*multiplier).ToString("0.###",CultureInfo.InvariantCulture);costText.Text=InfrastructureEdit.Costs(draft.Text,multiplier);RefreshProjection();});};
                    row.Children.Add(baseAmount);
                    row.Children.Add(calculatedAmount);
                    var remove=new Button {Name="RemovePhaseResource"+editedPhase+"_"+editedResource,Classes={"editorAction","constructionAction","dangerAction","resourceDelete"},VerticalAlignment=VerticalAlignment.Center,
                        Width=24,MinWidth=24,Height=24,MinHeight=24,Padding=new(3),Content=new PathIcon {Width=13,Height=13,Data=StreamGeometry.Parse("M9 3H15V5H20V7H4V5H9Z M6 9H18L17 21H7Z")}};
                    string removeLabel="Remove "+DefinitionDraft.Label(resource)+" from this phase";
                    ToolTip.SetTip(remove,removeLabel);Avalonia.Automation.AutomationProperties.SetName(remove,removeLabel);
                    remove.Click+=(_,_)=>Attempt(()=>{EditRecipe(t=>ConstructionResourceEdits.Remove(t,editedPhase,editedResource));Costs();});row.Children.Add(remove);
                    resources.Children.Insert(resources.Children.Count-1,row);
                }
            }
            if(electricity)refreshElectricityCosts=Costs;
            if(family=="pipes")Choice("Network kind",["WATER","SEWAGE"],draft.Get("NETWORK_KIND"),v=>{draft.Set("NETWORK_KIND",v);RefreshReferences();Costs();},lineFields);
            foreach(string key in new[]{"FENCE_STYLE","TRANSPORT_FAMILY","PIPE_MEDIUM","AIRPORT_KIND","SURFACE_CLASS"}) {
                var choices=DefinitionFieldContract.EnumChoices(family,key);
                if(choices.Length>0)Choice(DefinitionDraft.Label(key),choices,draft.Get(key),v=>{draft.Set(key,v);RefreshReferences();Costs();},utility?lineFields:basicFields);
            }
            if(family=="rail_bridges") {
                var spanEnabled=new CheckBox {Name="PILLARS_INSIDE_BUILDINGS_ONLY",Content="Supports only inside buildings",IsChecked=draft.Get("PILLARS_INSIDE_BUILDINGS_ONLY")!=null};
                var span=new TextBox {Name="MAX_SPAN_LENGTH",Text=draft.Get("MAX_SPAN_LENGTH")??"0",IsEnabled=spanEnabled.IsChecked==true};
                ToolTip.SetTip(span,"Maximum building-to-building span in metres. Zero means unlimited. Both building endpoints must be complete.");
                void ChangeSpan(){invalid.Add("MAX_SPAN_LENGTH");Attempt(()=>{draft.SetRailBridgeSpan(spanEnabled.IsChecked==true,span.Text);invalid.Remove("MAX_SPAN_LENGTH");});}
                spanEnabled.IsCheckedChanged+=(_,_)=>{span.IsEnabled=spanEnabled.IsChecked==true;ChangeSpan();};
                span.TextChanged+=(_,_)=>{if(spanEnabled.IsChecked==true&&(span.Text??"")!=(draft.Get("MAX_SPAN_LENGTH")??""))ChangeSpan();};
                advancedFields.Add(spanEnabled);
                (elevatedGuideway?lineFields:advancedFields).Add(Field("Maximum span (m, 0 = unlimited)",span));
            }
            if(family=="airports")foreach(string key in new[]{"SIDE_LIGHT_COLOR","END_LIGHT_COLOR"}) {
                var colour=new TextBox {Name=key,Text=draft.Get(key),Watermark="R G B A (0–1)"};
                colour.TextChanged+=(_,_)=>{
                    if((colour.Text??"")==(draft.Get(key)??"")){invalid.Remove(key);return;}
                    invalid.Add(key);Attempt(()=>{
                        if(string.IsNullOrWhiteSpace(colour.Text)){draft.Remove(key);invalid.Remove(key);return;}
                        var values=colour.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                        if(values.Length!=4||values.Any(v=>!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||!double.IsFinite(n)||n<0||n>1))throw new IOException("Enter four colour components between 0 and 1.");
                        draft.Set(key,string.Join(' ',values));invalid.Remove(key);
                    });
                };advancedFields.Add(Field(DefinitionDraft.Label(key)+" (RGBA)",colour));
            }
            if(railEditor) {
                var classLibrary=new RailClassLibrary(RuntimeRoot);
                var profiles=new Dictionary<string,RailClassEntry>(StringComparer.OrdinalIgnoreCase);
                IReadOnlyList<RailClassEntry> LoadClasses() {
                    var entries=File.Exists(Path.Combine(root,"rails/profiles/rail_classes.ini"))?classLibrary.Load():[];
                    profiles=entries.ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
                    return entries;
                }
                LoadClasses();
                var power=new ComboBox {Name="Electrification",HorizontalAlignment=HorizontalAlignment.Stretch};
                void RefreshPowerChoices() {
                    var profile=profiles.GetValueOrDefault(draft.Get("RAIL_CLASS")??"");
                    bool integrated=string.Equals(draft.Get("FORM"),"TUNNEL",StringComparison.OrdinalIgnoreCase) ||
                        (profile!=null && string.IsNullOrWhiteSpace(profile.Settings.GetValueOrDefault("CATANARY_SET")));
                    string[] choices=integrated?["None","Overhead","Integrated"]:["None","Overhead"];
                    string? current=draft.Get("POWER_MODE");
                    power.ItemsSource=choices;
                    power.SelectedItem=current==null?null:DefinitionDraft.Label(current);
                    // A previously saved mode can still be displayed without offering it as a new choice.
                    power.PlaceholderText=current==null?null:DefinitionDraft.Label(current);
                }
                RefreshPowerChoices();
                power.SelectionChanged+=(_,_)=>{
                    if(power.SelectedItem is not string label)return;
                    string mode=label.ToUpperInvariant();
                    if(mode==draft.Get("POWER_MODE"))return;
                    Attempt(()=>{
                        string? previousSpeed=draft.Get("MAX_SPEED");
                        draft.Electrify(mode,CurrentRailBridgeType());
                        RefreshRailSelectionFields(previousSpeed);
                        bridgeWidthControl?.Refresh();
                        Costs();Preview();
                    });
                };
                lineFields.Add(Field("Electrification",power));
                async Task ChangeClass() {
                    try {
                        if(elevatedGuideway&&invalid.Count>0)throw new IOException("Correct the highlighted fields before changing rail class.");
                        var bridgeType=CurrentRailBridgeType();
                        string currentId=draft.Get("RAIL_CLASS")??"";
                        string? before=profiles.GetValueOrDefault(currentId)?.Block;
                        var selected=await ChooseDefinitionRailClassAsync(editorHost,draft,LoadClasses);
                        if(editorFinished)return;
                        if(selected==null||selected.Id==currentId) {
                            // Saving the shared class is independent of accepting a new
                            // selection. Refresh inherited data without replacing the draft.
                            var current=profiles.GetValueOrDefault(currentId);
                            if(current?.Block!=before) {
                                railSummary!.SetClass(current,currentId);
                                RefreshPowerChoices();
                                bridgeWidthControl?.Refresh();
                                Costs();
                                assetPreview?.Refresh(previewEra,reloadModel:true);
                                refreshSaveState?.Invoke();
                            }
                            return;
                        }
                        bool nextGuideway=RailDefinitionKind.IsElevatedGuideway(family,selected.Id);
                        if(elevatedGuideway||nextGuideway) {
                            if(elevatedGuideway&&nextGuideway)RailBridgeTypeApplication.ChangeGuidewayClass(RuntimeRoot,draft,selected);
                            else draft.ApplyRailClass(selected,bridgeType);
                            nextDraft=draft;rebuildRailDraft=true;Complete(false);
                            return;
                        }
                        Attempt(()=>{
                            string? previousSpeed=draft.Get("MAX_SPEED");
                            draft.ApplyRailClass(selected,bridgeType);
                            RefreshPowerChoices();
                            RefreshRailSelectionFields(previousSpeed);
                            railSummary!.SetClass(selected,selected.Id);
                            bridgeWidthControl?.Refresh();
                            Costs();
                        });
                    } catch(Exception ex) {error.Text=ex.Message;}
                }
                var classButton=EditorAsyncButton("Change rail class",ChangeClass);
                classButton.Name="ChangeRailClass";
                Button? bridgeButton=null;
                if(railBridge) {
                    bridgeButton=EditorAsyncButton("Change bridge type",async()=>{
                        try {
                            if(invalid.Count>0)throw new IOException("Correct the highlighted fields before changing bridge type.");
                            if(!await RailBridgeTypePicker.ChooseDefinitionRailBridgeTypeAsync(editorHost,draft)||editorFinished)return;
                            // A new type can add or remove editable fields and local assets.
                            nextDraft=draft;rebuildRailDraft=true;Complete(false);
                        } catch(Exception ex) {error.Text=ex.Message;}
                    });
                    bridgeButton.Name="ChangeRailBridgeType";
                }
                railSummary=new RailDefinitionSummary(classButton,bridgeButton);
                string classId=draft.Get("RAIL_CLASS")??"";
                railSummary.SetClass(profiles.GetValueOrDefault(classId),classId);
                if(bridgeButton!=null) {
                    railSummary.SetBridge(RailBridgeTypeSummary.Read(RuntimeRoot,draft));
                    bridgeWidthControl?.Refresh();
                    refreshSaveState();
                }
            }
            if(railEditor) {
                // Keep the operating controls and one bridge geometry row above Advanced.
                int RailFieldOrder(Control field) => (field.Name??(field as Panel)?.Children.FirstOrDefault(c=>c.Name!=null)?.Name) switch {
                    "Railclass"=>0,"MAX_SPEED" or "MAX_DRIVING_SPEED"=>1,"Electrification"=>2,
                    "CURVED_ALIGNMENT"=>3,"PILLAR_DISTANCE" or "PILLAR_SPACING"=>4,
                    "CROSSING_HEIGHT_TOLERANCE" or "DECK_VERTICAL_OFFSET"=>5,"MIN_HEIGHT"=>6,"MAX_SPAN_LENGTH"=>7,_=>8
                };
                lineFields=lineFields.OrderBy(RailFieldOrder).ToList();
            }
            void Rows(StackPanel target,List<Control> fields) {for(int i=0;i<fields.Count;i+=2)target.Children.Add(Pair(fields[i],i+1<fields.Count?fields[i+1]:new Border()));}
            if(compactRoad||lineEditor) {
                foreach(var field in new[]{nameField}.Concat(categoryFields).Concat(basicFields).Concat(lineFields).OfType<StackPanel>()) {
                    field.Spacing=1;
                    foreach(var label in field.Children.OfType<TextBlock>())label.FontSize=11;
                    foreach(var input in field.Children.OfType<Avalonia.Controls.Primitives.TemplatedControl>()) {
                        input.FontSize=12;input.MinHeight=28;input.Height=28;input.Padding=new(6,2);
                    }
                }
                foreach(var button in iconPanel.Children.OfType<Button>()){button.FontSize=11;button.MinHeight=26;button.Padding=new(7,3);}
            }
            if(lineEditor) {
                foreach(var button in iconPanel.Children.OfType<Button>()){
                    button.Width=104;button.Height=28;
                }
                iconPanel.VerticalAlignment=VerticalAlignment.Center;
                var identity=new Grid {ColumnDefinitions=new(railBridge?"Auto,Auto,*,Auto":"Auto,Auto,*"),ColumnSpacing=14};
                identity.ColumnDefinitions[2].MaxWidth=560;
                identity.Children.Add(icon);
                Grid.SetColumn(iconPanel,1);identity.Children.Add(iconPanel);
                var fields=new StackPanel {Spacing=4};
                fields.Children.Add(nameField);
                Rows(fields,categoryFields);
                Rows(fields,basicFields);
                Grid.SetColumn(fields,2);identity.Children.Add(fields);
                if(railBridge) {
                    bridgeWidthControl=new RailBridgeWidthControl(draft,Attempt,()=>{
                        assetPreview?.Refresh(previewEra,reloadModel:true);
                        Costs();
                    });
                    Grid.SetColumn(bridgeWidthControl,3);identity.Children.Add(bridgeWidthControl);
                }
                basic.Children.Add(identity);

                if(electricity) {
                    lineModelCard=new ElectricityDefinitionModelCard(editorHost,RuntimeRoot,draft,reference=>Attempt(()=>{
                        if(draft.Get("ELECTRICITY_MODEL")==reference) {
                            lineModelCard?.Refresh(previewEra);
                            assetPreview?.Refresh(previewEra,reloadModel:true);
                            Costs();
                            return;
                        }
                        string original=draft.Text;
                        try {
                            draft.Set("ELECTRICITY_MODEL",reference);
                            if(draft.Get("ELECTRICITY_VARIANT") is {} variant&&
                                !DefinitionCatalogueReferences.ElectricityVariants(RuntimeRoot,reference).Contains(variant))
                                draft.Remove("ELECTRICITY_VARIANT");
                        }catch{draft.Text=original;throw;}
                        lineModelCard?.Refresh(previewEra);
                        Costs();
                    }));
                    lineDefinition!.Children.Add(lineModelCard);
                    lineModelCard.Refresh(previewEra);
                }else if(railEditor) {
                    if(railSummary!=null)lineDefinition!.Children.Add(railSummary);
                }else {
                    utilityModelCard=new UtilityDefinitionModelCard(editorHost,RuntimeRoot,draft,(key,reference)=>Attempt(()=>{
                        if(draft.Get(key)!=reference)draft.Set(key,reference);
                        utilityModelCard?.Refresh(previewEra);
                        assetPreview?.Refresh(previewEra,reloadModel:true);
                        Costs();
                    }));
                    utilityModelCard.Refresh(previewEra);
                    lineDefinition!.Children.Add(utilityModelCard);
                }
                for(int i=0;i<lineFields.Count;i+=3) {
                    var fieldsRow=new Grid {ColumnDefinitions=new("*,*,*"),ColumnSpacing=12};
                    for(int col=0;col<3&&i+col<lineFields.Count;col++) {
                        Grid.SetColumn(lineFields[i+col],col);
                        fieldsRow.Children.Add(lineFields[i+col]);
                    }
                    lineDefinition!.Children.Add(fieldsRow);
                }
            }else if(compactRoad) {
                var compact=new Grid {Name="RoadBasicSettings",ColumnDefinitions=new(footpath?"Auto,3*,2*":"110,*"),ColumnSpacing=10};
                if(footpath) {
                    iconPanel.Children.Remove(icon);
                    iconPanel.VerticalAlignment=VerticalAlignment.Center;
                    compact.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,Children={icon,iconPanel}});
                }else compact.Children.Add(iconPanel);
                var identityFields=new StackPanel {Spacing=4};identityFields.Children.Add(nameField);Rows(identityFields,categoryFields);
                Grid.SetColumn(identityFields,1);compact.Children.Add(identityFields);
                basic.Children.Add(compact);
                var speeds=new StackPanel {Name="RoadSpeedSettings",Spacing=4};
                if(footpath) {
                    foreach(var field in basicFields)speeds.Children.Add(field);
                    Grid.SetColumn(speeds,2);compact.Children.Add(speeds);
                    basic.Children.Add(roadLayout!);
                }else {Rows(speeds,basicFields);basic.Children.Add(speeds);}
                const string geometryTitle="Geometry and advanced settings";
                basic.Children.Add(RememberExpander(SectionKey(geometryTitle),
                    new Expander {Header=geometryTitle,Content=advanced,HorizontalAlignment=HorizontalAlignment.Stretch}));
            }else {Rows(basic,basicFields);Rows(basic,categoryFields);}
            var sliderPanel=new Grid {RowDefinitions=new("Auto,*,Auto"),RowSpacing=3};sliderPanel.Children.Add(new TextBlock {Text="Cost modifier",FontSize=12});Grid.SetRow(slider,1);sliderPanel.Children.Add(slider);Grid.SetRow(percent,2);sliderPanel.Children.Add(percent);
            Control phaseContent=phasePanel;
            if(!catalogueCosts)phaseContent=new StackPanel {Name="ConstructionPhasesSection",Spacing=4,Margin=new(0,3,0,0),Children={new TextBlock {Text="Construction Phases",FontSize=13,FontWeight=FontWeight.Bold},phasePanel}};
            var costGrid=new Grid {ColumnDefinitions=new("100,*"),ColumnSpacing=10};costGrid.Children.Add(new Border {Child=sliderPanel,BorderBrush=Brush.Parse("#C9BFA4"),BorderThickness=new(0,0,1,0),Padding=new(0,0,12,0)});Grid.SetColumn(phaseContent,1);costGrid.Children.Add(phaseContent);cost.Children.Add(costGrid);cost.Children.Add(projectedCosts);
            if(railTotals!=null) {
                railEraButtons=ConstructionCostPresentation.PriceEraButtons("ConstructionEra",previewEra,selected=>{
                    if(selected!=previewEra)SelectConstructionEra(selected);
                });
                projectedCosts.Children.Add(railAdditions!);
                projectedCosts.Children.Add(new StackPanel {Orientation=Orientation.Horizontal,Spacing=14,Children={
                    new TextBlock {Text="Total",FontWeight=FontWeight.Bold,VerticalAlignment=VerticalAlignment.Center},
                    railEraButtons}});
                projectedCosts.Children.Add(railTotals);
            }
            slider.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)Attempt(()=>{decimal value=(decimal)Math.Round(slider.Value/10)/10;if(value!=InfrastructureEdit.Modifier(draft.Text))draft.Set("COST_BUILD_MODIFY",value.ToString("0.0",CultureInfo.InvariantCulture));Costs();});};Costs();
            if(railEditor && advancedFields.Count>0)advanced=Section("Advanced settings",false);
            Rows(advanced,advancedFields);
            if(roadBridge) {
                void ArrangeBridgeFields(){foreach(var field in advancedFields)if(field.Parent is Panel parent)parent.Children.Remove(field);advanced.Children.Clear();Rows(advanced,advancedFields.Where(field=>field.IsVisible).ToList());}
                refreshRoadDefaults.Add(ArrangeBridgeFields);ArrangeBridgeFields();
            }
            var assetInputs=new Dictionary<string,TextBox>(StringComparer.Ordinal);
            foreach(var directive in InfrastructureDefinitions.Directives(basicOnly?RoadLayoutDraft.WithoutLaneContent(source.Original):source.Original).Distinct()) {
                if(ramp||roadSettings||lineEditor)break;
                string key=directive.Key[1..];
                if(DefinitionCatalogueReferences.IsReference(family,key)) {
                    if(InfrastructureDefinitions.Directives(source.Original).Count(d=>d.Key==directive.Key)!=1)continue;
                    try {
                        var selector=new ComboBox {Name="Reference_"+key,HorizontalAlignment=HorizontalAlignment.Stretch};
                        string[] ids=[];bool refreshing=false;
                        void RefreshSelector() {
                            refreshing=true;
                            try {
                                var options=DefinitionCatalogueReferences.Read(RuntimeRoot,family,key,draft.Get("NETWORK_KIND"),draft.Text);
                                var names=options.ToDictionary(v=>v.Id,v=>v.Name+" ("+v.Id+")",StringComparer.Ordinal);
                                string current=draft.Get(key)??directive.Value;
                                if(!names.ContainsKey(current))names[current]=string.IsNullOrEmpty(current)?"Choose an asset":current+" (unavailable or incompatible catalogue entry)";
                                ids=names.Keys.ToArray();selector.ItemsSource=names.Values.ToArray();selector.SelectedIndex=Array.IndexOf(ids,current);
                            }finally{refreshing=false;}
                        }
                        RefreshSelector();refreshReferences.Add(RefreshSelector);
                        selector.SelectionChanged+=(_,_)=>{if(refreshing||selector.SelectedIndex<0)return;string v=ids[selector.SelectedIndex];if(v==draft.Get(key))return;Attempt(()=>{
                            draft.Set(key,v);Costs();
                        });};modelFields.Add(Field(DefinitionDraft.Label(key),selector));
                    }catch(Exception ex) {
                        modelFields.Add(Field(DefinitionDraft.Label(key),new TextBox {Text=directive.Value,IsReadOnly=true}));
                        models.Children.Add(Text("Catalogue selection unavailable: "+ex.Message,true));
                    }
                    continue;
                }
                string? extension=DefinitionDraft.Extension(key);
                if(draft.NewDefinition&&key.EndsWith("BLUEPRINT_MATERIAL",StringComparison.Ordinal))extension=".mtl";
                if(extension==null)continue;
                if(InfrastructureDefinitions.Directives(source.Original).Count(d=>d.Key==directive.Key)!=1)continue;
                var input=new TextBox {Text=directive.Value,IsReadOnly=true};assetInputs[key]=input;
                string? pairedMaterial=extension==".nmf"&&key!="SLEEPER_MODEL"?key[..^5]+"MATERIAL":null;
                if(pairedMaterial!=null&&InfrastructureDefinitions.Directives(source.Original).Count(d=>d.Key=="$"+pairedMaterial)!=1)pairedMaterial=null;
                var browse=EditorAsyncButton("Browse…",async()=>{try{
                    if(pairedMaterial!=null){
                        var imported=await ModelImportDialog.PickAsync(editorHost,allowAnimations:false);if(imported==null)return;
                        if(editorFinished){imported.Dispose();return;}modelImports.Add(imported);
                        string[] importedPaths=imported.MaterialPath is string materialPath?[imported.ModelPath,materialPath]:[imported.ModelPath];
                        var staged=DefinitionAssetImport.Stage(draft,importedPaths);
                        draft.Set(key,staged[0]);input.Text=staged[0];
                        if(staged.Length>1){draft.Set(pairedMaterial,staged[1]);if(assetInputs.TryGetValue(pairedMaterial,out var materialInput))materialInput.Text=staged[1];}
                        assetPreview?.Refresh(previewEra);error.Text="";return;
                    }
                    var files=await Browse("Choose "+DefinitionDraft.Label(key),extension,key=="SLEEPER_MODEL");if(files.Count==0)return;
                    var paths=files.Select(f=>f.TryGetLocalPath()??throw new IOException("Choose local files.")).ToArray();
                    foreach(string p in paths)if(!Path.GetExtension(p).Equals(extension,StringComparison.OrdinalIgnoreCase))throw new IOException("Choose "+extension+" files.");
                    var relative=draft.NewDefinition?DefinitionAssetImport.Stage(draft,paths):paths.Select(p=>Path.GetRelativePath(Path.GetDirectoryName(source.Path)!,Configuration.Within(Path.GetDirectoryName(source.Path)!,Path.GetRelativePath(Path.GetDirectoryName(source.Path)!,p)))).ToArray();
                    if(relative.Any(p=>p.Any(char.IsWhiteSpace)))throw new IOException("Asset paths must not contain spaces.");draft.Set(key,string.Join(' ',relative));input.Text=string.Join(' ',relative);
                    assetPreview?.Refresh(previewEra);
                }catch(Exception ex){error.Text=ex.Message;}});browse.Classes.Add("secondaryAction");
                var row=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=5};row.Children.Add(input);Grid.SetColumn(browse,1);row.Children.Add(browse);modelFields.Add(Field(DefinitionDraft.Label(key),row));
            }
            Rows(models,modelFields);
            if(footpath&&modelFields.Count>0) {
                const string title="Models & textures";
                basic.Children.Add(RememberExpander(SectionKey(title),new Expander {Header=title,Content=models,HorizontalAlignment=HorizontalAlignment.Stretch}));
            }
            if(roadLayout!=null) {
                try {
                    draft.Layout??=new RoadLayoutDraft(draft,new RoadCatalogue(RuntimeRoot));
                    draft.Layout.ClampDrivingSpeed();
                    foreach(var refresh in refreshRoadDefaults)refresh();
                    if(compactRoad)draft.Layout.Catalogue.ViewEra("mid");
                    RefreshRoadClassification();
                    layoutEditor=new RoadLayoutEditor(draft.Layout,()=>{RefreshRoadClassification();foreach(var refresh in refreshRoadDefaults)refresh();Costs();WalkingSpeedVisibility();nativePreview?.Refresh(force:roadBridge);topPreview?.Refresh();},Preview,async(title,extension)=> {
                        var files=await Browse("Choose lighting "+title,extension,false);
                        return files.Count==0?null:files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
                    },externalPreview:compactRoad);
                    layoutEditor.PickLaneLight=async lane=> {
                        var picker=new LaneLightDialog(draft.Layout,lane,RuntimeRoot,
                            text=>nativePreview?.PreviewOverride(text),
                            ()=>{Costs();nativePreview?.Refresh(force:true);topPreview?.Refresh();}) {Icon=editorHost.Icon};
                        return await picker.ShowDialog<LaneLightDialogResult?>(editorHost);
                    };
                    layoutEditor.PickLaneTree=async lane=> {
                        var picker=new LaneTreeDialog(draft.Layout,lane,RuntimeRoot,
                            text=>nativePreview?.PreviewOverride(text),
                            ()=>{Costs();nativePreview?.Refresh(force:true);topPreview?.Refresh();}) {Icon=editorHost.Icon};
                        return await picker.ShowDialog<LaneTreeDialogResult?>(editorHost);
                    };
                    layoutEditor.PickLaneProp=async (lane,kind)=> {
                        var picker=new LanePropDialog(draft.Layout,lane,RuntimeRoot,kind,
                            text=>nativePreview?.PreviewOverride(text),
                            ()=>{Costs();nativePreview?.Refresh(force:true);topPreview?.Refresh();}) {Icon=editorHost.Icon};
                        return await picker.ShowDialog<LanePropDialogResult?>(editorHost);
                    };
                    if(roadSettings) {
                        // Give the lane editor finite height so only its rows scroll;
                        // headings and lane actions remain pinned above them.
                        var pane=roadTabPages!.Children.OfType<ScrollViewer>().Single(p=>Equals(p.Tag,0));
                        pane.Content=null;roadTabPages.Children.Remove(pane);
                        layoutEditor.Tag=0;layoutEditor.Margin=new(8,0,8,4);layoutEditor.IsVisible=roadTabs!.SelectedIndex==0;
                        roadTabPages.Children.Add(layoutEditor);laneFilterSlot!.Child=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=Avalonia.Media.StretchDirection.DownOnly,Child=layoutEditor.LaneVisibilityControls};
                    }else roadLayout.Children.Add(layoutEditor);
                    if(roadBridge) {
                        roadTabs!.SelectionChanged+=async(_,e)=>{
                            if(e.Source!=roadTabs||roadTabs.SelectedIndex!=1||draft.IsEmptyNewLayout)return;
                            try {await layoutEditor.GenerateIconAsync();error.Text="";}
                            catch(Exception ex){error.Text=ex.Message;}
                        };
                    }
                    if(family=="roads") {
                        topPreview=new RoadTopPreviewPanel(draft);
                        topPreview.IconGenerated+=bytes=>{using var stream=new MemoryStream(bytes);var bitmap=new Bitmap(stream);images.Add(bitmap);icon.Source=bitmap;};
                        // Keep detached artwork generation for the icon and Save,
                        // without presenting the top-down image in Settings.
                        roadTabs!.SelectionChanged+=(_,e)=>{if(e.Source==roadTabs)topPreview.SetActive(roadTabs.SelectedIndex==1);};
                        topPreview.SetActive(roadTabs.SelectedIndex==1);
                    }
                }catch(Exception ex){roadLayout.Children.Add(Text("Road layout editor unavailable: "+ex.Message,true));}
            }
            if(compactRoad&&windowContent!=null) {
                nativePreview=new RoadNativePreview(draft,gameRoot,ReviewDefinitionExports,message=>log.Write(message));
                NativeViewerViewport.SetCloseEditorOnInitializationFailure(nativePreview,()=>Complete(false));
                nativePreview.LaneClicked+=x=>{roadTabs!.SelectedIndex=0;layoutEditor?.SelectLaneAt(x);};
                nativePreview.EraChanged+=era=>eraChoice!.SelectedIndex=Array.IndexOf(costEras,era);
                if(layoutEditor!=null) {
                    if(footpath) {
                        if(!ReviewDefinitionExports)layoutEditor.CaptureFootpathIcon=nativePreview.CaptureFootpathIconAsync;
                        layoutEditor.IconCaptureStateChanged+=()=>refreshSaveState?.Invoke();
                    }
                    nativePreview.EditTargetHint=layoutEditor.EditTargetHint;
                    nativePreview.EditTarget=layoutEditor.EditSceneTargetAsync;
                    layoutEditor.PreviewScene=nativePreview.PreviewOverride;
                    layoutEditor.PickerActiveChanged+=nativePreview.SetModalActive;
                }
                var splitter=new GridSplitter {Height=4,HorizontalAlignment=HorizontalAlignment.Stretch,Background=Brush.Parse("#C9BFA4"),ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
                Grid.SetRow(splitter,2);windowContent.Children.Add(splitter);
                Grid.SetRow(nativePreview,3);windowContent.Children.Add(nativePreview);
                GridLength editorHeight=windowContent.RowDefinitions[1].Height,previewHeight=windowContent.RowDefinitions[3].Height;
                GridLength firstPersonEditorHeight=editorHeight,firstPersonPreviewHeight=previewHeight;
                double previewMinHeight=windowContent.RowDefinitions[3].MinHeight;
                double editorMinHeight=windowContent.RowDefinitions[1].MinHeight;
                bool firstPersonExpanded=false;
                void ExpandFirstPersonEditor(bool expand) {
                    if(firstPersonExpanded==expand)return;
                    firstPersonExpanded=expand;
                    if(expand) {
                        firstPersonEditorHeight=windowContent.RowDefinitions[1].Height;
                        firstPersonPreviewHeight=windowContent.RowDefinitions[3].Height;
                        windowContent.RowDefinitions[1].MinHeight=0;windowContent.RowDefinitions[1].Height=new GridLength(0);
                        windowContent.RowDefinitions[3].Height=new GridLength(1,GridUnitType.Star);
                    }else {
                        windowContent.RowDefinitions[1].MinHeight=editorMinHeight;windowContent.RowDefinitions[1].Height=firstPersonEditorHeight;
                        windowContent.RowDefinitions[3].Height=firstPersonPreviewHeight;
                    }
                    roadTabPages!.IsVisible=!expand;
                    splitter.IsVisible=!expand&&nativePreview.IsVisible;
                }
                void ShowTabPreview() {
                    if(roadTabs!.SelectedIndex!=0&&nativePreview.FirstPersonEditor) {
                        ExpandFirstPersonEditor(false);
                        _ = nativePreview.ExitFirstPersonEditorAsync();
                    }
                    bool show=roadTabs!.SelectedIndex!=costsTab;
                    if(nativePreview.IsVisible==show)return;
                    if(!show) {
                        editorHeight=windowContent.RowDefinitions[1].Height;previewHeight=windowContent.RowDefinitions[3].Height;
                        windowContent.RowDefinitions[3].MinHeight=0;windowContent.RowDefinitions[3].Height=new GridLength(0);
                        windowContent.RowDefinitions[1].Height=new GridLength(1,GridUnitType.Star);
                    }else {
                        windowContent.RowDefinitions[3].MinHeight=previewMinHeight;windowContent.RowDefinitions[3].Height=previewHeight;
                        windowContent.RowDefinitions[1].Height=editorHeight;
                    }
                    nativePreview.IsVisible=show;splitter.IsVisible=show&&!firstPersonExpanded;
                    if(nativePreview.Viewport is {} viewport)viewport.IsVisible=show;
                }
                nativePreview.FirstPersonEditorChanged+=enabled=> {
                    if(enabled)roadTabs!.SelectedIndex=0;
                    ExpandFirstPersonEditor(enabled);
                };
                editorHost.AddHandler(Avalonia.Input.InputElement.KeyDownEvent,async(_,e)=> {
                    if(e.Key!=Avalonia.Input.Key.Escape||!nativePreview.FirstPersonEditor)return;
                    e.Handled=true;await nativePreview.ExitFirstPersonEditorAsync();
                },Avalonia.Interactivity.RoutingStrategies.Tunnel);
                roadTabs!.SelectionChanged+=(_,e)=>{if(e.Source==roadTabs)ShowTabPreview();};ShowTabPreview();
            }else if(!ramp) {
                assetPreview??=new DefinitionAssetPreview(draft,gameRoot,ReviewDefinitionExports,message=>log.Write(message),previewEra);
                if(railEditor)assetPreview.RailEraSelected=SelectConstructionEra;
                if(retainedRail!=null)assetPreview.Refresh(previewEra,reloadModel:true);
                NativeViewerViewport.SetCloseEditorOnInitializationFailure(assetPreview,()=>Complete(false));
                if(lineEditor) {
                    Grid.SetRow(assetPreview,2);
                    if(railEditor) {
                        assetPreview.Margin=new(0,lineEditorSpacing,0,0);
                        assetPreview.SetRailPreviewVisible(lineTabs!.SelectedIndex==0);
                    }
                    if(retainedRail==null)windowContent!.Children.Add(assetPreview);
                }else models.Children.Add(assetPreview);
            }
            WalkingSpeedVisibility();
            if(railBridge)refreshSaveState();
            if(compactRoad) {
                draft.TextChanged+=()=>{if(!completion.Task.IsCompleted){RefreshProjection();if(roadBridge||footpath)nativePreview?.Refresh();}};
                void QueueSaveState()=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>refreshSaveState?.Invoke());
                editorHost.AddHandler(TextBox.TextChangedEvent,(_,_)=>QueueSaveState(),handledEventsToo:true);
                editorHost.AddHandler(Avalonia.Input.InputElement.LostFocusEvent,(_,_)=>QueueSaveState(),handledEventsToo:true);
                editorHost.AddHandler(Button.ClickEvent,(_,_)=>QueueSaveState(),handledEventsToo:true);
                refreshSaveState();
            }
            // Invalid text remains visible without replacing the last valid draft value.
            if(viewerInitializing&&roadTabPages!=null)roadTabPages.IsEnabled=false;
            if(roadWindow!=null)_=roadWindow.ShowDialog<bool>(this);
            if(nativePreview!=null&&!ReviewDefinitionExports)_=ObserveViewerInitialization(nativePreview);
            savedResult=await completion.Task;
        }catch(Exception ex){
            rebuildRailDraft=false;
            log.WriteException("Definition editor unavailable",ex);
            if(inlinePageMounted){
                definitionDirty=null;
                Navigate(returnRoute??"infra_"+family);
            }
            SetStatus(ex.Message);
            return false;
        }
        finally {
            if(railHost!=null&&lineLayoutUpdated!=null)railHost.LayoutUpdated-=lineLayoutUpdated;
            if(!rebuildRailDraft)RemoveInlineLinePage();
            editorFinished=true;
            foreach(var import in modelImports)import.Dispose();
            initializationWatch.Cancel();definitionDirty=null;definitionEditorOwner=null;
            if(roadWindow?.IsVisible==true)roadWindow.Close(false);
            nativePreview?.Dispose();topPreview?.Dispose();
            if(!rebuildRailDraft)assetPreview?.Dispose();
            lineModelCard?.Dispose();utilityModelCard?.Dispose();layoutEditor?.Dispose();
            foreach(var image in images)image.Dispose();
        }
        if(rebuildRailDraft&&nextDraft!=null)return await EditInfrastructureCore(root,family,source,nextDraft,returnRoute,new(railHost!,assetPreview!,previewEra));
        if(savedResult&&nextDraft!=null)await EditInfrastructure(nextDraft.Root,nextDraft.Family,nextDraft.Source,nextDraft,returnRoute);
        return savedResult;
    }
}
