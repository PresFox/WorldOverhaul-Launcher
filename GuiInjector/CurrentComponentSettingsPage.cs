using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private sealed record CurrentSlider(int Minimum,int Maximum,int DefaultValue,string Unit);
    private sealed record CurrentField(string Key,string Label,string? Section=null,string[]? Choices=null,Func<string,bool>? Accept=null,string? Help=null,string? GroupName=null,CurrentSlider? Range=null,string? DefaultValue=null,bool SelectOnly=false,LauncherMode MinimumMode=LauncherMode.Player);
    private void CurrentSettingsPage(string file,IEnumerable<CurrentField> fields,bool tokens=false,string returnPage="infrastructure",
        StackPanel? target=null,bool showDefaults=true,bool corePage=false)
    {
        var destination=target??page;
        bool inline=target!=null;
        StackPanel? playerConfiguration=null;
        var feedback=target;
        if(corePage)(playerConfiguration,feedback)=AddCorePlayerConfiguration(destination);
        string original=BeginAdvancedSettings(file,out var attach,inline?null:returnPage,feedback);
        var edits=new Dictionary<CurrentField,string?>();
        string? Read(CurrentField f)=>tokens?SettingsTokens.Read(original,f.Key):CurrentSettingsText.Read(original,f.Key,f.Section);
        string Export(){string text=original;foreach(var pair in edits)text=tokens?(pair.Value==null?SettingsTokens.Remove(text,pair.Key.Key):SettingsTokens.Set(text,pair.Key.Key,pair.Value)):CurrentSettingsText.Set(text,pair.Key.Key,pair.Value,pair.Key.Section);return text;}
        void Validate(){foreach(var pair in edits)if(pair.Value!=null&&pair.Key.Accept!=null&&!pair.Key.Accept(pair.Value))throw new InvalidDataException("Invalid value for "+pair.Key.Label+".");if(corePage&&edits.Keys.Any(f=>f.Key is "old" or "mid" or "late" or "eraOn")){string updated=Export();if(new[]{"old","mid","late"}.Any(k=>CurrentSettingsText.Read(updated,k)!=null)){var ranges=CoreEraRanges.Parse(updated);if(ranges.Error!=null)throw new InvalidDataException(ranges.Error);}}}
        var autosave=attach(Export,Validate);
        void ChangeField(CurrentField field,string? value)
        {
            if(value==Read(field))edits.Remove(field);else edits[field]=value;
            autosave.Schedule();
        }
        StackPanel? group=null;
        foreach(var field in fields) {
            if(field.GroupName is {} groupName){
                group=field.MinimumMode==LauncherMode.Player
                    ?AddConfigurationSection(playerConfiguration??destination,groupName,field.Label)
                    :AddCoreConfiguration(destination,groupName,field.Label,field.MinimumMode);
                continue;
            }
            if(playerConfiguration!=null&&field.Key=="eraOn"){
                var eraGroup=group=AddConfigurationSection(playerConfiguration,"CoreEraSettings","Era");
                string? initialEra=Read(field);
                bool? initialEnabled=initialEra!=null&&CoreBoolean(initialEra)?initialEra.Trim('"').ToLowerInvariant() is "1" or "true":null;
                eraGroup.Children.Add(CoreSettingsDescription(
                    "The game year automatically switches workers and supported infrastructure between Old, Mid and Late appearances. Roads can change surfaces, streetlights and street furniture as your republic enters a new era."));
                eraGroup.Children.Add(CoreSettingsDescription(
                    "Use the timeline to choose when each era begins. Content without era variants keeps its usual appearance."));
                var examples=new CoreEraExamples(RuntimeRoot);
                eraGroup.Children.Add(ComponentSettingsRow(examples));
                leaveDefinitionEditor+=examples.Dispose;
                var enableRow=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=16};
                var enableCaption=new StackPanel {Spacing=6,VerticalAlignment=VerticalAlignment.Center};
                enableCaption.Children.Add(new TextBlock {Text="Enable the era system",FontSize=17,FontWeight=FontWeight.SemiBold,
                    Foreground=Brush.Parse("#252B26"),TextWrapping=TextWrapping.Wrap});
                var enableHelp=Text("See the infrastructure and citizens in your republic automatically grow with time.",true);
                enableHelp.FontSize=14;enableHelp.LineHeight=20;enableCaption.Children.Add(enableHelp);
                if(initialEra!=null&&!CoreBoolean(initialEra))enableCaption.Children.Add(Text("The saved enable setting is not supported. It remains unchanged until edited.",true));
                enableRow.Children.Add(enableCaption);
                var enabled=new CheckBox {Name="CurrentSetting_eraOn",IsChecked=initialEnabled,VerticalAlignment=VerticalAlignment.Center};
                Avalonia.Automation.AutomationProperties.SetName(enabled,"Enable the era system");
                enabled.IsCheckedChanged+=(_,_)=>ChangeField(field,enabled.IsChecked==true?"1":"0");
                Grid.SetColumn(enabled,1);enableRow.Children.Add(enabled);
                eraGroup.Children.Add(ComponentSettingsRow(enableRow));
                var eraControl=new StackPanel {Spacing=12};
                eraControl.Children.Add(new TextBlock {Text="Set your eras below",FontSize=17,FontWeight=FontWeight.SemiBold,
                    Foreground=Brush.Parse("#252B26"),TextWrapping=TextWrapping.Wrap});
                var ranges=CoreEraRanges.Parse(original);
                bool canDisplay=ranges.Error==null&&ranges.MidFirst is >=1851 and <=2019&&ranges.LateFrom is >=1852 and <=2020;
                string rangeProblem=ranges.Error==null?"The saved era boundaries fall outside this timeline's 1850–2020 range.":"The saved era dates could not be read. "+ranges.Error;
                var warning=Text(rangeProblem+" Move a marker to set and save valid era dates.",true);
                warning.IsVisible=!canDisplay;
                var timeline=new CoreEraTimeline(canDisplay?ranges.MidFirst!.Value:1930,canDisplay?ranges.LateFrom!.Value:1980) {Name="CoreEraTimeline"};
                var oldField=new CurrentField("old","Old era");
                var midField=new CurrentField("mid","Mid era");
                var lateField=new CurrentField("late","Late era");
                timeline.BoundariesChanged+=(midStart,lateStart)=>{
                    ChangeField(oldField,"BEFORE_"+midStart.ToString(CultureInfo.InvariantCulture));
                    ChangeField(midField,midStart.ToString(CultureInfo.InvariantCulture)+"_"+(lateStart-1).ToString(CultureInfo.InvariantCulture));
                    ChangeField(lateField,"FROM_"+lateStart.ToString(CultureInfo.InvariantCulture));
                    warning.IsVisible=false;
                };
                eraControl.Children.Add(warning);
                eraControl.Children.Add(timeline);
                eraGroup.Children.Add(ComponentSettingsRow(eraControl));
                continue;
            }
            if(playerConfiguration!=null&&field.Key=="toolLockerEnabled"){
                group=AddConfigurationSection(playerConfiguration,"CoreToolLockerSettings","ToolLocker");
                AddCoreToolLockerControls(group,Read(field),value=>ChangeField(field,value));
                continue;
            }
            if(playerConfiguration!=null&&field.Key=="hideDLC"){
                var dlcs=new CoreDlcVisibility(gameRoot,Read(field),async()=>{
                    InvalidatePreparation();await ShowSteamConnectionError();Close();
                });
                (group??destination).Children.Add(dlcs);
                dlcs.SelectionChanged+=value=>ChangeField(field,value);
                leaveDefinitionEditor+=dlcs.Dispose;
                continue;
            }
            var row=new StackPanel {Spacing=6};
            var line=new Grid{ColumnDefinitions=new(showDefaults?"*,Auto,Auto":"*,Auto"),ColumnSpacing=12};
            var label=Text(field.Label);label.VerticalAlignment=VerticalAlignment.Center;
            if(corePage){label.FontSize=17;label.FontWeight=FontWeight.SemiBold;label.Foreground=Brush.Parse("#252B26");}
            var caption=new StackPanel {Spacing=corePage?6:4,VerticalAlignment=VerticalAlignment.Center};caption.Children.Add(label);
            line.Children.Add(caption);row.Children.Add(line);
            string? initial=Read(field);
            void Change(string? value)=>ChangeField(field,value);
            Action clear;
            if(field.Range is { } range){
                bool parsed=int.TryParse(initial?.Trim('"'),NumberStyles.Integer,CultureInfo.InvariantCulture,out int initialNumber)&&initialNumber>=range.Minimum;
                int shown=parsed?initialNumber:range.DefaultValue;
                string Format(int value)=>value.ToString("N0",CultureInfo.CurrentCulture)+" "+range.Unit;
                var valueLabel=new TextBlock {Text=Format(shown),FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(valueLabel,1);line.Children.Add(valueLabel);
                var slider=new Slider {Name="CurrentSetting_"+field.Key,Minimum=range.Minimum,Maximum=Math.Max(range.Maximum,shown),
                    Value=shown,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=100,LargeChange=1000,HorizontalAlignment=HorizontalAlignment.Stretch};
                Avalonia.Automation.AutomationProperties.SetName(slider,field.Label);
                slider.PropertyChanged+=(_,e)=>{
                    if(e.Property!=Avalonia.Controls.Primitives.RangeBase.ValueProperty)return;
                    int value=(int)Math.Round(slider.Value);
                    valueLabel.Text=Format(value);ToolTip.SetTip(slider,Format(value));
                    Change(value.ToString(CultureInfo.InvariantCulture));
                };
                ToolTip.SetTip(slider,Format(shown));row.Children.Add(slider);
                clear=()=>{slider.Value=range.DefaultValue;Change(null);};
            } else if(field.SelectOnly&&field.Choices is {Length:>0} choices){
                var options=choices.ToList();
                string? shown=initial??field.DefaultValue;
                if(shown!=null&&!options.Contains(shown))options.Add(shown);
                var selector=new ComboBox {Name="CurrentSetting_"+field.Key,ItemsSource=options,SelectedItem=shown,
                    MinWidth=inline?160:250,VerticalAlignment=VerticalAlignment.Center};
                Avalonia.Automation.AutomationProperties.SetName(selector,field.Label);
                selector.SelectionChanged+=(_,_)=>{
                    string? value=selector.SelectedItem as string;
                    Change(value==shown?initial:value);
                };
                Grid.SetColumn(selector,1);line.Children.Add(selector);
                clear=()=>{selector.SelectedItem=field.DefaultValue;Change(null);};
            } else if(field.Choices is {Length:2} && field.Accept!=null && (field.Choices.Contains("0")||field.Choices.Contains("off")||field.Choices.Contains("OFF"))) {
                string on=field.Choices.First(v=>v is "1" or "on" or "ON"),off=field.Choices.First(v=>v is "0" or "off" or "OFF");
                bool? initialState=initial==null||!field.Accept(initial)?null:initial.Trim('"').ToLowerInvariant() is "1" or "on" or "true";
                var toggle=new CheckBox{Name="CurrentSetting_"+field.Key,IsThreeState=true,IsChecked=initialState,Content="",VerticalAlignment=VerticalAlignment.Center};
                toggle.IsCheckedChanged+=(_,_)=>Change(toggle.IsChecked is bool state?state?on:off:null);
                ToolTip.SetTip(toggle,"Checked: on. Unchecked: off. Indeterminate: component default or unsupported saved value.");Grid.SetColumn(toggle,1);line.Children.Add(toggle);clear=()=>{toggle.IsChecked=null;Change(null);};
            } else {
                string? shown=initial??field.DefaultValue;
                var input=new TextBox {Name="CurrentSetting_"+field.Key,Text=shown,Watermark="Component default",Width=inline?160:250,VerticalAlignment=VerticalAlignment.Center};
                Avalonia.Automation.AutomationProperties.SetName(input,field.Label);
                input.TextChanged+=(_,_)=>Change(input.Text==shown?initial:string.IsNullOrWhiteSpace(input.Text)?null:input.Text);
                if(field.Choices!=null){
                    var buttons=new WrapPanel {Orientation=Orientation.Horizontal};
                    foreach(string option in field.Choices)buttons.Children.Add(StyleLauncherAction(ActionButton(option,()=>input.Text=option)));
                    row.Children.Add(buttons);
                }
                Grid.SetColumn(input,1);line.Children.Add(input);clear=()=>{input.Text=null;Change(null);};
            }
            if(showDefaults){
                var reset=StyleLauncherAction(ActionButton("Default",clear));reset.VerticalAlignment=VerticalAlignment.Center;
                if(inline){reset.FontSize=12;reset.MinWidth=64;reset.Padding=new(8,6);}
                ToolTip.SetTip(reset,"Remove this setting and use the component default.");Grid.SetColumn(reset,2);line.Children.Add(reset);
            }
            if(field.Help!=null){
                var help=Text(field.Help,true);
                if(corePage){help.FontSize=14;help.LineHeight=20;}
                (inline?caption:row).Children.Add(help);
            }
            if(initial!=null&&field.Accept!=null&&!field.Accept(initial))row.Children.Add(Text("The saved value is not supported. It remains unchanged until edited.",true));
            if(group==null)destination.Children.Add(Panel(row));else group.Children.Add(ComponentSettingsRow(row));
        }
    }
    private static bool OnOff(string v)=>v.ToLowerInvariant() is "on" or "off";
    private static bool CoreBoolean(string v)
    {
        if(v.StartsWith('"')&&v.EndsWith('"')&&v.Length>=2)v=v[1..^1];
        return v.ToLowerInvariant() is "0" or "1" or "true" or "false";
    }
    private void DiagnosticsSettings(string returnPage)=>CurrentSettingsPage("diagnostics/settings.ini",new[]{
        new CurrentField("agent","Allow local agent control",Choices:["on","off"],Accept:OnOff,Help:"Allows the local diagnostics pipe and MCP server to control the game."),
        new CurrentField("performance_display","Show performance panel",Choices:["on","off"],Accept:OnOff),
        new CurrentField("performance_log","Write performance log",Choices:["on","off"],Accept:OnOff,Help:"Writes one performance record per second.")},returnPage:returnPage);
    private void RenderingSettings()=>CurrentSettingsPage("infrastructure/rendering.ini",new[]{
        new CurrentField("smooth_curves","Smooth curved bridge decks and walls","bridges",["1","0"],v=>v is "0" or "1", "Default: on."),
        new CurrentField("claim","Infrastructure reads road and footpath files (expert)","road_file",["1","0"],v=>v is "0" or "1","Default: on. Turning this off leaves road.bin and pedestrianway.bin to the game. Internal rendering switches are preserved.")});
    private void RouteDebugSettings()
    {
        bool Positive(string v)=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n)&&n>0;
        bool Nonnegative(string v)=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n)&&n>=0;
        CurrentSettingsPage("infrastructure/route_debug.ini",new[]{
            new CurrentField("ROUTE_DEBUG","Route overlay",Choices:["OFF","SELECTED","ALL"],Accept:v=>new[]{"OFF","SELECTED","ALL"}.Contains(v.ToUpperInvariant())),
            new CurrentField("ROUTE_DEBUG_KEY","Cycle overlay key",Accept:v=>Regex.IsMatch(v,@"^(?:F(?:[1-9]|1[0-9]|2[0-4])|[A-Z0-9]|0x[0-9A-F]{1,2})$",RegexOptions.IgnoreCase)),
            new CurrentField("ROUTE_DEBUG_RADIUS","Camera radius (m)",Accept:Positive),
            new CurrentField("ROUTE_DEBUG_MAX_MARKERS","Maximum markers per frame",Accept:v=>int.TryParse(v,out int n)&&n>0),
            new CurrentField("ROUTE_DEBUG_LOOKAHEAD","Route lookahead (m)",Accept:Positive),
            new CurrentField("ROUTE_DEBUG_TRAIL","Travelled trail (m)",Accept:Nonnegative,Help:"Zero disables the trail."),
            new CurrentField("ROUTE_DEBUG_MARKER_SIZE","Marker size",Accept:Positive),
            new CurrentField("ROUTE_DEBUG_STANDSTILL","Show standing-time dots",Choices:["ON","OFF"],Accept:OnOff),
            new CurrentField("ROUTE_DEBUG_STANDSTILL_STEP","Seconds per standing-time dot",Accept:Positive)},tokens:true);
    }
    private void CoreSettings(StackPanel target)
    {
        CurrentSettingsPage("core/settings.ini",[
            new CurrentField("","General settings",GroupName:"CoreGeneralSettings"),
            new CurrentField("enhancedVisuals","Use enhanced scenery",Choices:["1","0"],Accept:CoreBoolean,Help:"Uses Lex713's replacement terrain and grass textures, sky and weather visuals, plus snow and daylight adjustments."),
            new CurrentField("loadEditorBuildings","Use buildings from your local editor",Choices:["1","0"],Accept:CoreBoolean,Help:"Turn this on to try your own building projects in your republic while you work on them. These buildings become available in a normal game, outside the building editor."),
            new CurrentField("eraOn","Enable the era system",Choices:["1","0"],Accept:CoreBoolean),
            new CurrentField("toolLockerEnabled","Enable ToolLocker",Choices:["1","0"],Accept:CoreBoolean,DefaultValue:"1"),
            new CurrentField("hideDLC","Hidden DLCs",Accept:CoreDlcVisibility.IsValidSelection),
            new CurrentField("","Core Editor configuration",GroupName:"CoreEditorConfiguration",MinimumMode:LauncherMode.ContentEditor),
            new CurrentField("workerWagesSettable","Allow components to set foreign-worker wages",Choices:["1","0"],Accept:CoreBoolean,Help:"Allows components to adjust the wages offered to foreign workers at customs houses."),
            new CurrentField("autoLod","Generate building levels of detail",Choices:["1","0"],Accept:CoreBoolean,Help:"Creates lower-detail models for buildings that do not include their own, improving distant rendering."),
            new CurrentField("autoLodMinTriangles","LOD minimum",Accept:v=>int.TryParse(v.Trim('"'),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)&&n>=1,
                Help:"Generate lower-detail models only for buildings whose main model has at least this many triangles. Lower values include simpler buildings; higher values include only more detailed buildings. Applies when automatic building LODs are enabled. Default: 15,000 triangles.",
                Range:new(1,100000,15000,"triangles")),
            new CurrentField("","Core creator configuration",GroupName:"CoreCreatorConfiguration",MinimumMode:LauncherMode.ContentCreator),
            ..CoreUndergroundFields()],target:target,showDefaults:false,corePage:true);
    }
}
