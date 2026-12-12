using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Globalization;
namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private static bool RailClassMenuAvailable => false;

    private void AddInfrastructureHeader()
    {
        var toggle=new ToggleSwitch {Name="InfrastructureEnabled",IsChecked=true,IsEnabled=false,OnContent="Enabled",OffContent="Disabled",
            FontSize=17,FontWeight=FontWeight.SemiBold,MinWidth=144,Foreground=Brush.Parse("#FFF0D6"),VerticalAlignment=VerticalAlignment.Center};
        Avalonia.Automation.AutomationProperties.SetName(toggle,"Enable Infrastructure");
        ToolTip.SetTip(toggle,"Infrastructure is always enabled in this version.");
        AddComponentOverviewHeader("Infrastructure",
            "Build and customise your republic’s roads, railways and utility networks, with expanded construction tools and traffic controls.",toggle);
    }
    private void InfrastructureOverview()
    {
        AddInfrastructureHeader();
        var settings=new StackPanel {Name="InfrastructureInlineSettings",Spacing=18,Margin=new(20,12,20,40)};
        page.Children.Add(settings);

        var saveFeedback=new StackPanel {Margin=new(16,0)};
        var player=AddComponentConfiguration(settings,"InfrastructurePlayerConfiguration",
            "Infrastructure player configuration",LauncherMode.Player,ComponentConfigurationBackButton(),saveFeedback);
        var editor=AddComponentConfiguration(settings,"InfrastructureEditorConfiguration",
            "Infrastructure Editor configuration",LauncherMode.ContentEditor);
        var creator=AddComponentConfiguration(settings,"InfrastructureCreatorConfiguration",
            "Infrastructure creator configuration",LauncherMode.ContentCreator);

        var editors=AddConfigurationSection(editor,"InfrastructureContentEditors","Content editors");
        var definitionCards=InfrastructureDefinitions.EditorGroups.Select(group=>
            InfrastructureOverviewAction("OpenContentEditors_"+group.Id,group.Label,"infra_edit_"+group.Id,
                string.Join(", ", group.Families.Select(id=>InfrastructureDefinitions.Families.First(family=>family.Id==id).Label)),
                tiles:group.TileNames.Select(ContentEditorTile),visibleDescription:group.Description));
        var railClasses=InfrastructureOverviewAction("OpenInfrastructureRailClasses","Rail classes","infra_rail_classes","Rail class profiles",available:RailClassMenuAvailable,
            visibleDescription:"Define the tracks a narrow-gauge freight train or a high-speed passenger train can use. Set the gauge, minimum curve radius and steepest grade for every railway that shares the class.");
        var editorGrid=ComponentActionGrid(definitionCards.Append(railClasses),columns:3);
        editorGrid.Name="InfrastructureContentEditorsGrid";
        editors.Children.Add(editorGrid);
        AddInfrastructureConfiguration(editor,advanced:false);
        AddInfrastructureAssetEditors(creator);
        AddInfrastructureConfiguration(creator,advanced:true);
        InfrastructureSettings(player,saveFeedback);
    }

    private Button InfrastructureOverviewAction(string name,string label,string route,string description,string? role=null,
        bool available=true,IEnumerable<Border>? tiles=null,string? visibleDescription=null,bool showCaption=false)
    {
        var button=EditorActionButton(label,()=>Navigate(route),role);
        button.Name=name;
        StyleInfrastructureOverviewAction(button,label,description,tiles??[InfrastructureVectorTile(route,available)],available,visibleDescription,showCaption);
        return button;
    }

    private Border ContentEditorTile(string name)
    {
        using var stream=AssetLoader.Open(new Uri($"avares://WorldOverhaul.Injector/assets/infrastructure-content-tiles/{name}.png"));
        var bitmap=new Bitmap(stream);
        infrastructureIcons.Add(bitmap);
        var image=new Image {Name="InfrastructureActionIcon",Tag=name,Source=bitmap,Stretch=Stretch.Uniform,IsHitTestVisible=false};
        RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.HighQuality);
        return new Border {Name="InfrastructureIconTile",Width=36,Height=36,Child=image,IsHitTestVisible=false};
    }

    private static Border InfrastructureVectorTile(string key,bool available=true)
    {
        var icon=new Avalonia.Controls.Shapes.Path
        {
            Name="InfrastructureActionIcon",Data=InfrastructureOverviewIcons.For(key),
            Width=22,Height=22,Stretch=Stretch.Uniform,StrokeThickness=1.8,
            StrokeLineCap=PenLineCap.Round,StrokeJoin=PenLineJoin.Round,Stroke=Brushes.White,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
        };
        return new Border
        {
            Name="InfrastructureIconTile",Width=36,Height=36,CornerRadius=new(4),
            Background=available?InfrastructureOverviewIcons.TileBrush(key):Brush.Parse("#747168"),Child=icon
        };
    }

    private static void StyleInfrastructureOverviewAction(Button button,string label,string description,IEnumerable<Border> tiles,bool available=true,
        string? visibleDescription=null,bool showCaption=false)
    {
        button.Classes.Add("infrastructureOverviewAction");
        button.MinHeight=80;
        button.FontSize=16;
        button.Padding=new(8,9);
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        Avalonia.Automation.AutomationProperties.SetHelpText(button,visibleDescription==null?description:visibleDescription+" "+description);

        var icons=new StackPanel {Orientation=Orientation.Horizontal,Spacing=6,HorizontalAlignment=HorizontalAlignment.Center};
        icons.Children.AddRange(tiles);

        Control caption;
        if(available){
            caption=new TextBlock {Text=label,FontWeight=FontWeight.Bold,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
            Avalonia.Automation.AutomationProperties.SetName(button,label);
        }else{
            var unavailable=MarkEditorComingSoon(button,label,Brush.Parse("#615644"));
            foreach(var line in unavailable.Children.OfType<TextBlock>())
                line.TextAlignment=TextAlignment.Center;
            caption=unavailable;
        }
        var body=new StackPanel {Spacing=5,Children={icons,caption}};
        if(visibleDescription!=null || showCaption){
            body.Children.Add(new TextBlock {
                Name="InfrastructureEditorDescription",Text=visibleDescription ?? description,FontSize=14,FontWeight=FontWeight.Normal,
                LineHeight=19,Foreground=Brush.Parse("#51493D"),TextWrapping=TextWrapping.Wrap,
                TextAlignment=showCaption ? TextAlignment.Center : TextAlignment.Left,
                Margin=new(6,2,6,3)
            });
        }
        button.Content=body;
    }

    private void AddInfrastructureConfiguration(StackPanel target,bool advanced)
    {
        string sectionName=advanced?"InfrastructureAdvancedConfiguration":"InfrastructureConfiguration";
        var body=AddConfigurationSection(target,sectionName,advanced?"Advanced Configuration":"Configuration");
        var buttons=new List<Button>();
        void AddButton(string name,string label,string route,string description)=>
            buttons.Add(InfrastructureOverviewAction(name,label,route,description,"configurationAction"));
        if(advanced){
            AddButton("OpenInfrastructureRendering","Rendering","infra_rendering","Adjust how infrastructure is drawn.");
            AddButton("OpenInfrastructureTools","Tool settings","infra_tools","Choose and customise construction tools.");
            if(ComponentSettingsAction("infrastructure") is { } component){
                StyleInfrastructureOverviewAction(component,"Component settings","Open the installed Infrastructure component’s settings.",[InfrastructureVectorTile("infra_component_settings")]);
                buttons.Add(component);
            }
        }else{
            AddButton("OpenInfrastructureTraffic","Configure basic traffic behavior","infra_traffic","Adjust speeds, following distances and lane changes.");
        }
        var grid=ComponentActionGrid(buttons,columns:advanced?2:1);
        grid.Name=sectionName+"Grid";
        body.Children.Add(grid);
    }
    // Uses the same close/navigation guard as definition editors, including update restarts.
    private string BeginAdvancedSettings(string relative, out Func<Func<string>,Action,SettingsAutosave> attachSave,
        string? returnPage=null, StackPanel? target=null, string errorName="AdvancedSettingsError", bool allowMissing=false)
    {
        var destination=target??page;
        if(returnPage!=null){
            destination.Children.Add(SettingsBackButton(returnPage));
            destination.Children.Add(Text("Changes save automatically and apply on the next game launch.",true));
        }
        string path=Configuration.Within(ConfigRoot,relative),runtime=RuntimeRoot;
        bool exists=File.Exists(path);
        if((!exists&&!allowMissing)||(exists&&new FileInfo(path).Length>1024*1024))throw new IOException("This settings file is missing or too large: "+relative);
        byte[] latestBytes=exists?File.ReadAllBytes(path):[];
        bool bom=latestBytes.AsSpan().StartsWith(new byte[]{239,187,191});
        var encoding=new System.Text.UTF8Encoding(bom,true);
        int start=bom?3:0;
        string original=encoding.GetString(latestBytes,start,latestBytes.Length-start);
        var saveError=new TextBlock {Name=errorName,Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap,IsVisible=false};
        destination.Children.Add(saveError);
        attachSave=(export,validate)=>{
            string latestSaved=original;
            var autosave=new SettingsAutosave(()=>{
                try {
                    string updated=export();
                    if(updated!=latestSaved){
                        if(busy)throw new IOException("Wait for installation preparation to finish.");
                        if(RuntimeRoot!=runtime)throw new IOException("The selected installation changed. Reopen this page.");
                        using var lease=RequiredPreparation.Acquire(runtime);
                        if(Configuration.Within(ConfigRoot,relative)!=path||File.Exists(path)!=exists||
                            (exists&&!File.ReadAllBytes(path).AsSpan().SequenceEqual(latestBytes)))
                            throw new IOException("This file changed outside the launcher. Reopen this page before editing.");
                        validate();
                        byte[] bytes=[..encoding.GetPreamble(),..encoding.GetBytes(updated)];
                        Configuration.SaveAtomicBytes(path,bytes,overwrite:exists);
                        exists=true;
                        latestBytes=bytes;
                        latestSaved=updated;
                        SetStatus("Settings saved. Changes apply on the next game launch.");
                    }
                    saveError.IsVisible=false;
                    return true;
                }catch(Exception ex){
                    saveError.Text=ex.Message;saveError.IsVisible=true;
                    log.WriteException("Advanced settings not saved",ex);SetStatus(ex.Message);
                    return false;
                }
            });
            TrackSettingsAutosave(autosave);
            EditorFooter(true);
            return autosave;
        };
        return original;
    }

    private static StackPanel SettingsGroup(StackPanel target,string title,string? description=null)
    {
        var group=new StackPanel {Spacing=16};group.Children.Add(new TextBlock {Text=title,FontSize=21,FontWeight=FontWeight.SemiBold});
        if(description!=null)group.Children.Add(Text(description,true));target.Children.Add(Panel(group));return group;
    }
    private static void DraftToggle(StackPanel group,string name,string label,string description,bool initial,Action<bool> change,SettingsAutosave autosave)
    {
        var row=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=24};var caption=new StackPanel {Spacing=4};caption.Children.Add(Text(label));caption.Children.Add(Text(description,true));row.Children.Add(caption);
        var toggle=new ToggleSwitch {Name=name,IsChecked=initial,OnContent="On",OffContent="Off",VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(toggle,1);row.Children.Add(toggle);
        toggle.IsCheckedChanged+=(_,_)=>{change(toggle.IsChecked==true);autosave.Schedule();};group.Children.Add(row);
    }
    private void ToolSettings()
    {
        var draft=new ToolSettingsDraft(BeginAdvancedSettings("infrastructure/tooladditions.ini",out var attach,returnPage:"infrastructure"));
        string icons=Configuration.Within(RuntimeRoot,"vfx/infrastructure/icons");
        var autosave=attach(draft.Export,()=>{draft.Validate();foreach(var tool in draft.Tools.Where(t=>t.Enabled)){string path=Configuration.Within(icons,tool.Read("ICON"));if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Tool icon is missing or linked: "+tool.Read("ICON"));}});
        var content=new StackPanel {Spacing=16};page.Children.Add(content);
        void Render()
        {
            content.Children.Clear();DisposeInfrastructureIcons();
            var native=SettingsGroup(content,"Standard game tools");
            DraftToggle(native,"NativeOneWayTool","Original one-way road tool","Show the standard game tool alongside the custom direction tools.",draft.NativeOneWayEnabled,draft.NativeOneWay,autosave);
            string Group(ToolSettingsDraft.ToolEntry t)=>t.Classification("SUBCATEGORY").ToUpperInvariant() switch {"DIRECTION"=>"Lane directions","ROUNDABOUT"=>"Roundabouts","ACCESS"=>"Lane access","ROUNDABOUT_BRIDGE"=>"Raised roundabouts",_=>"Other tools"};
            foreach(var group in draft.Tools.GroupBy(Group)){
                var section=SettingsGroup(content,group.Key);
                foreach(var tool in group){
                    var row=new Grid {ColumnDefinitions=new("48,*,Auto,Auto"),ColumnSpacing=16};
                    try {string icon=Configuration.Within(icons,tool.Read("ICON"));if(File.Exists(icon)){var bitmap=LoadToolPreview(icon);infrastructureIcons.Add(bitmap);row.Children.Add(new Image {Source=bitmap,Width=40,Height=40,Stretch=Stretch.Uniform});}}
                    catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException){log.Write("Tool preview unavailable: "+ex.Message);}
                    var name=new TextBlock {Text=tool.Read("NAME_STR") is {Length:>0} n?n:tool.Read("INTERNAL_NAME"),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};Grid.SetColumn(name,1);row.Children.Add(name);
                    var enabled=new ToggleSwitch {IsChecked=tool.Enabled,OnContent="Enabled",OffContent="Disabled",VerticalAlignment=VerticalAlignment.Center};
                    enabled.IsCheckedChanged+=(_,_)=>{tool.Enabled=enabled.IsChecked==true;autosave.Schedule();};
                    Grid.SetColumn(enabled,2);row.Children.Add(enabled);
                    var edit=EditorAsyncButton("Edit",async()=>{if(autosave.Flush()&&await EditToolSettings(tool,draft,icons,autosave))Render();});
                    Grid.SetColumn(edit,3);row.Children.Add(edit);section.Children.Add(row);
                }
            }
        }
        Render();
    }
    private static Bitmap LoadToolPreview(string path)
    {
        if(new FileInfo(path).Length>8*1024*1024)throw new IOException("Tool icon exceeds 8 MiB.");
        if(!path.EndsWith(".dds",StringComparison.OrdinalIgnoreCase))return new Bitmap(path);
        var image=WorldOverhaul.BuildingEditor.Formats.DdsImage.Decode(File.ReadAllBytes(path),path);
        var bitmap=new WriteableBitmap(new PixelSize(image.Width,image.Height),new Vector(96,96),Avalonia.Platform.PixelFormats.Rgba8888,Avalonia.Platform.AlphaFormat.Unpremul);
        using(var buffer=bitmap.Lock())for(int row=0;row<image.Height;row++)System.Runtime.InteropServices.Marshal.Copy(image.Rgba,row*image.Width*4,buffer.Address+row*buffer.RowBytes,image.Width*4);
        return bitmap;
    }
    private sealed record ToolChoice(string Value)
    {
        public override string ToString()=>Value.ToUpperInvariant() switch {"DIRECTION"=>"Lane directions","ACCESS"=>"Lane access","ROUNDABOUT"=>"Roundabouts","ROUNDABOUT_BRIDGE"=>"Raised roundabouts",_=>CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Value.Replace('_',' ').ToLowerInvariant())};
    }
    private async Task<bool> EditToolSettings(ToolSettingsDraft.ToolEntry tool,ToolSettingsDraft draft,string icons,SettingsAutosave pageAutosave)
    {
        var dialog=new Window {Title="Customize tool",Width=560,Height=550,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var content=new StackPanel {Spacing=10,Margin=new(24)};
        content.Children.Add(Text("Display name"));var name=new TextBox {Name="ToolDisplayName",Text=tool.Read("NAME_STR")};content.Children.Add(name);
        string[] choices=Directory.Exists(icons)?Directory.EnumerateFiles(icons).Select(Path.GetFileName).OfType<string>().Where(ToolSettingsDraft.ToolEntry.ValidIcon).Append(tool.Read("ICON")).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToArray():[tool.Read("ICON")];
        content.Children.Add(Text("Icon · installed library"));var icon=new ComboBox {ItemsSource=choices,SelectedItem=tool.Read("ICON"),HorizontalAlignment=HorizontalAlignment.Stretch};content.Children.Add(icon);
        Bitmap? previewBitmap=null;
        var preview=new Image {Width=48,Height=48,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};content.Children.Add(preview);
        void Preview(){preview.Source=null;previewBitmap?.Dispose();previewBitmap=null;try{if(icon.SelectedItem is string file){previewBitmap=LoadToolPreview(Configuration.Within(icons,file));preview.Source=previewBitmap;}}catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException){log.Write("Tool preview unavailable: "+ex.Message);}}
        icon.SelectionChanged+=(_,_)=>Preview();Preview();dialog.Closed+=(_,_)=>previewBitmap?.Dispose();
        var classification=new Grid {ColumnDefinitions=new("*,*"),ColumnSpacing=14};
        ComboBox Choice(string key,string label,int column){var stack=new StackPanel {Spacing=6};stack.Children.Add(Text(label));var c=new ComboBox {ItemsSource=draft.Tools.Select(t=>t.Classification(key)).Append(tool.Classification(key)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).Select(x=>new ToolChoice(x)).ToArray(),SelectedItem=new ToolChoice(tool.Classification(key)),HorizontalAlignment=HorizontalAlignment.Stretch};stack.Children.Add(c);Grid.SetColumn(stack,column);classification.Children.Add(stack);return c;}
        var category=Choice("CATEGORY","Category",0);var subcategory=Choice("SUBCATEGORY","Subcategory",1);content.Children.Add(classification);
        content.Children.Add(Text("Changes save automatically and apply on the next game launch.",true));
        var error=new TextBlock {Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap};content.Children.Add(error);
        (string Name,string Icon,string Category,string Subcategory) Values() =>
            (name.Text??"",icon.SelectedItem as string??"",(category.SelectedItem as ToolChoice)?.Value??"",(subcategory.SelectedItem as ToolChoice)?.Value??"");
        var saved=Values();
        bool changed=false;
        using var autosave=new SettingsAutosave(()=>{
            var proposed=Values();
            if(proposed==saved){error.Text="";return true;}
            string previous=tool.Block;
            try {
                tool.Customize(proposed.Name,proposed.Icon,proposed.Category,proposed.Subcategory);
                if(!pageAutosave.Flush())throw new IOException("Tool settings could not be saved. Check the icon or reopen this page if the file changed.");
                saved=proposed;changed|=tool.Block!=previous;
                error.Text="";
                return true;
            }catch(Exception ex){
                tool.Block=previous;
                error.Text=ex.Message;
                return false;
            }
        });
        name.TextChanged+=(_,_)=>autosave.Schedule();
        icon.SelectionChanged+=(_,_)=>autosave.Schedule();
        category.SelectionChanged+=(_,_)=>autosave.Schedule();
        subcategory.SelectionChanged+=(_,_)=>autosave.Schedule();
        bool confirming=false,discarded=false;
        dialog.Closing+=async(_,e)=>{
            if(discarded)return;
            if(confirming){e.Cancel=true;return;}
            if(autosave.Flush())return;
            e.Cancel=true;confirming=true;
            try {
                discarded=await ConfirmCoreAction(dialog,"Unsaved changes","Discard the tool settings that could not be saved?","Discard changes");
                if(discarded)dialog.Close();
            }finally{confirming=false;}
        };
        var back=StyleLauncherAction(ActionButton("Back",dialog.Close));
        back.Name="SettingsBack";back.HorizontalAlignment=HorizontalAlignment.Right;
        content.Children.Add(back);dialog.Content=content;
        await dialog.ShowDialog(this);
        return changed;
    }
}
