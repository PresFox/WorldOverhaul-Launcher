using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void InfrastructureSettings(StackPanel target,StackPanel saveFeedback)
    {
        StackPanel? traffic=null;
        try {
            string original=BeginAdvancedSettings("infrastructure/settings.ini",out var attach,target:saveFeedback);
            if (original.Contains('\0')) throw new InvalidDataException("Infrastructure settings.ini contains a NUL byte.");
            var edits=new Dictionary<string,decimal>(StringComparer.OrdinalIgnoreCase);
            const string capacityKey="border_connection_capacity_mw";
            string initialCapacity=CurrentSettingsText.Read(original,capacityKey)??"18";
            string? capacityEdit=null;
            string Export(){
                string text=original;foreach(var e in edits)text=InfrastructureSettingsConfiguration.Rewrite(text,e.Key,e.Value);
                return capacityEdit==null?text:CurrentSettingsText.Set(text,capacityKey,capacityEdit);
            }
            void Validate(){
                if(capacityEdit!=null&&(!double.TryParse(capacityEdit,NumberStyles.Float,CultureInfo.InvariantCulture,out double mw)||!double.IsFinite(mw)||mw<18))
                    throw new InvalidDataException("Border power connection capacity must be at least 18 MW.");
            }
            var autosave=attach(Export,Validate);
            Grid Row(StackPanel section,string label,string help){
                var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=16};
                var caption=new StackPanel{Spacing=6,VerticalAlignment=VerticalAlignment.Center};
                caption.Children.Add(new TextBlock{Text=label,FontSize=17,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#252B26"),TextWrapping=TextWrapping.Wrap});
                caption.Children.Add(new TextBlock{Text=help,FontSize=14,LineHeight=20,Classes={"muted"},TextWrapping=TextWrapping.Wrap});
                row.Children.Add(caption);
                section.Children.Add(ComponentSettingsRow(row));
                return row;
            }
            void Toggle(StackPanel section,string key,string name,string label,string help,Button? configure=null){
                decimal initial;
                bool editable = true;
                try
                {
                    initial = InfrastructureSettingsConfiguration.Read(original, key);
                }
                catch (IOException)
                {
                    initial = InfrastructureSettingsConfiguration.DefaultEnabled(key) ? 1 : 0;
                    editable = false;
                    help += $" The game uses its default because the {key.ToLowerInvariant()} entry in settings.ini is invalid or repeated.";
                }
                var row=Row(section,label,help);
                var toggle=new CheckBox{Name=name,IsChecked=initial==1,IsEnabled=editable,VerticalAlignment=VerticalAlignment.Center};
                AutomationProperties.SetName(toggle,label);
                toggle.IsCheckedChanged+=(_,_)=>{
                    bool enabled=toggle.IsChecked==true;
                    edits[key]=enabled?1:0;
                    if(configure!=null)configure.IsVisible=enabled;
                    autosave.Schedule();
                };
                Grid.SetColumn(toggle,1);row.Children.Add(toggle);
                if(configure!=null){
                    configure.IsVisible=toggle.IsChecked==true;
                    configure.HorizontalAlignment=HorizontalAlignment.Right;
                    configure.Margin=new(0,8,0,0);
                    row.RowDefinitions=new("Auto,Auto");
                    Grid.SetRow(configure,1);
                    Grid.SetColumnSpan(configure,2);
                    row.Children.Add(configure);
                }
            }
            var general=AddConfigurationSection(target,"InfrastructureGeneralSettings","General settings");
            Toggle(general,"CLICK_TO_BUILD","ClickToBuild","Start builders in click-to-build mode","Click the start point, then each following point. The builder's Drag / Click buttons change this for the current game only.");
            Toggle(general, InfrastructureSettingsConfiguration.TutorialsKey, "InfrastructureTutorials",
                "Enable tutorials", "Show lessons for Infrastructure features such as using the builder panel and building monorail.");
            Toggle(general, InfrastructureSettingsConfiguration.HintsKey, "InfrastructureHints",
                "Enable hints", "Show short tips above the pointer as you pick up and use Infrastructure tools.");
            var road=AddConfigurationSection(target,"InfrastructureRoadSettings","Road");
            Toggle(road,"DISABLE_ONE_WAY_ARROWS","DisableOneWayArrows","Hide painted one-way arrows","Hide direction arrows on roads and bridge decks. Turn arrows, crossings, stop lines and yield markings remain visible.");
            var rail=AddConfigurationSection(target,"InfrastructureRailSettings","Rail");
            Toggle(rail,"RAIL_DYNAMICS","RailDynamics","Enable rail dynamics","Use each track's rail class settings for train acceleration, braking and climbing grades.");
            Toggle(rail,"TRACKBUILDERS_IGNORE_SIGNALS","TrackbuildersIgnoreSignals","Let track builders pass every signal","Railway construction vehicles ignore signal restrictions. Track occupancy and reservations still apply.");
            Toggle(rail,"DISABLE_RAIL_ROAD_CROSSING_CLEARANCE","DisableRoadEndCrossingCheck","Allow crossings near road endpoints","Remove the endpoint clearance check when placing rail across a road.");
            Toggle(rail,"DISABLE_RAIL_ROAD_CROSSING_ANGLE_CHECK","DisableRoadAngleCrossingCheck","Allow unrestricted crossing angles","Remove the crossing-angle restriction when placing rail across roads.");
            var electricity=AddConfigurationSection(target,"InfrastructureElectricitySettings","Electricity");
            Toggle(electricity,"BLOCK_OVERHEAD_UNDERGROUND_ELECTRICITY_CONNECTIONS","BlockMixedCableConnections","Keep overhead and underground power lines separate","Prevent overhead and underground electricity lines from connecting directly at their endpoints.");
            var capacityRow=Row(electricity,"Border power connection capacity",
                "Set how much power each connection at the map border can carry. The game's standard capacity is 18 MW; higher values increase it for new maps and newly placed border connections.");
            var capacityControls=new StackPanel {Orientation=Orientation.Horizontal,Spacing=8,VerticalAlignment=VerticalAlignment.Center};
            var capacity=new TextBox {Name="BorderConnectionCapacityMw",Text=initialCapacity,Width=120,VerticalContentAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(capacity,"Border power connection capacity in MW");
            capacity.TextChanged+=(_,_)=>{string value=(capacity.Text??"").Trim();capacityEdit=value==initialCapacity?null:value;autosave.Schedule();};
            capacityControls.Children.Add(capacity);
            capacityControls.Children.Add(new TextBlock {Text="MW",VerticalAlignment=VerticalAlignment.Center});
            Grid.SetColumn(capacityControls,1);capacityRow.Children.Add(capacityControls);
            traffic=AddConfigurationSection(target,"InfrastructureTrafficSettings","Traffic");
            var configureOverlay=EditorActionButton("Configure road debug overlay",()=>Navigate("infra_route_debug"),"configurationAction");
            configureOverlay.Name="OpenInfrastructureRouteDiagnostics";
            Toggle(traffic,"TRAFFIC_OVERLAY","TrafficOverlay","Enable road debug overlay","Open the in-game Traffic overlays panel to see vehicle routes, traffic lights and where vehicles are waiting. The default shortcut is F9.",configureOverlay);
            var logging=AddConfigurationSection(target,"InfrastructureLoggingSettings","Logging");
            Toggle(logging,"PERFORMANCE_MONITOR_LOG","PerformanceMonitorLog","Log traffic performance","Write 10-second summaries, frames over 100 ms, slow routes and jobs, memory use and road draw timings to the log.");
            Toggle(logging,"PLACEMENT_TIMING_LOG","PlacementTimingLog","Log network placement timings","Record road placement stages and routing network preparation and publication times.");
            Toggle(logging,"ROUTING_ADOPTION_LOG","RoutingAdoptionLog","Log navigation updates","Record the time needed to adopt each new navigation revision.");
            Toggle(logging,"REFUEL_TIMING_LOG","RefuelTimingLog","Log slow refuelling decisions","Record refuelling decisions that take longer than 50 ms.");
        }catch(Exception ex){
            saveFeedback.Children.Add(new TextBlock{Text="Infrastructure settings unavailable: "+ex.Message,Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap});
            log.WriteException("Infrastructure settings unavailable",ex);
        }
        traffic??=AddConfigurationSection(target,"InfrastructureTrafficSettings","Traffic");
        AddInfrastructureTrafficPlayerSettings(traffic,saveFeedback);
    }
}
