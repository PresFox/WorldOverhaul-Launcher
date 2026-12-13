using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using System.Text.RegularExpressions;
using ActionIconPath = Avalonia.Controls.Shapes.Path;
namespace WorldOverhaul.Injector;
internal static class AdvancedInfrastructureSettingsTests
{
    private static void Check(bool condition,string message){if(!condition)throw new Exception("Advanced infrastructure: "+message);}
    private static void Reject(Action action,string message){try{action();}catch(InvalidDataException){return;}throw new Exception("Accepted "+message);}
    internal const string Traffic="# Keep this comment\r\n$ENABLED ON\r\n$SIMULATION_CLOCK ON\r\n$VEHICLE_DESTINATIONS CONTROL\r\n$VEHICLE_MOVEMENT CONTROL\r\n$VEHICLE_LIFECYCLE CONTROL\r\n$PEDESTRIANS CONTROL\r\n$DESIRED_SPEED 13.8888889\r\n$PEDESTRIAN_SPEED 1.4\r\n$FUTURE_FLAG\r\n$FUTURE_MODE some future arguments\r\n$FUTURE_MODE another entry\r\n";
    private static readonly string SectionedTraffic = """
        # Keep this comment
        # ====================================================================
        # PLAYER SETTINGS: for players who just want to play the game.
        # ====================================================================
        $STUCK_WARNING_SECONDS 180
        $STUCK_VEHICLE_SECONDS 600
        $SNOW_SPEED_EFFECT 100% # retain this note
        $PEDESTRIAN_SURFACE_SPEED OFF

        # ====================================================================
        # EDITOR SETTINGS: for modders who want to tinker with the variables.
        # ====================================================================
        $PEDESTRIAN_SPEED 1.4
        $WALKING_TIME_BUDGET 342.857
        $ACCELERATION 1.4
        $TIME_HEADWAY 1.5
        $MINIMUM_GAP 1.5
        $POLITENESS 0
        $MOTORCYCLE_ACCELERATION +60%
        $MOTORCYCLE_EMERGENCY_BRAKING +0% # retain this note
        $MOTORCYCLE_TIME_HEADWAY -0.5
        $MOTORCYCLE_MINIMUM_GAP -1
        $MOTORCYCLE_POLITENESS +0.5 # preserve a fixed adjustment with zero common value
        $MOTORCYCLE_KEEP_RIGHT_CLEAR_DISTANCE +120% # preserve an older adjustment beyond the slider range
        $SIGNAL_MODE ACTUATED
        $SIGNAL_SKIP_EMPTY_PHASES ON

        # ====================================================================
        # CREATOR SETTINGS: settings with a large impact on the game.
        # ====================================================================
        $FLEET_SPEED_CAP 0

        # ====================================================================
        # DEVELOPER SETTINGS: switches, internal limits and diagnostics for testing.
        # ====================================================================
        $ENABLED OFF
        $SIMULATION_CLOCK OFF
        $VEHICLE_DESTINATIONS CONTROL
        $VEHICLE_MOVEMENT CONTROL
        $VEHICLE_LIFECYCLE CONTROL
        $PEDESTRIANS CONTROL
        $DESIRED_SPEED 13.8888889
        $MAX_APPROACH_DISTANCE 120
        $MAX_WORKSITE_APPROACH_DISTANCE 1000
        $GRAPH_CENSUS ON
        $FUTURE_FLAG
        $FUTURE_MODE some future arguments
        """.ReplaceLineEndings("\r\n")+"\r\n";
    internal const string Tool="$TOOL ACTIVE\r\n$NAME_STR \"Change lane direction\"\r\n$CATEGORY_ROAD_TOOLS\r\n$SUBCATEGORY_DIRECTION\r\n$MANAGER 0\r\n$MAINTYPE 50\r\n$SUBTYPE 1\r\n$ICON one_lane.png\r\n$INTERNAL_NAME lane_direction\r\n$TOOL_ADD\r\n";
    internal static void Run()
    {
        CurrentComponentSettingsTests.Run();
        const string infraKey="DISABLE_ONE_WAY_ARROWS";
        Check(InfrastructureSettingsConfiguration.Rewrite("# Keep\r\ndisable_one_way_arrows=off\r\n$FUTURE value\r\n",infraKey,1)=="# Keep\r\ndisable_one_way_arrows=1\r\n$FUTURE value\r\n","infrastructure formatting preservation");
        bool malformedRejected=false;
        try{InfrastructureSettingsConfiguration.Rewrite("disable_one_way_arrows=\n",infraKey,1);}catch(IOException){malformedRejected=true;}
        Check(malformedRejected,"malformed infrastructure directive duplicated");
        Check(InfrastructureSettingsConfiguration.Read("PeRfOrMaNcE_MoNiToR_LoG=ON\n","PERFORMANCE_MONITOR_LOG")==1,"case insensitive current settings");
        foreach (string key in InfrastructureSettingsConfiguration.Keys)
        {
            string enabledRow = key.ToLowerInvariant() + "=1\n";
            string disabledRow = key.ToLowerInvariant() + "=0\n";
            Check(InfrastructureSettingsConfiguration.Read(enabledRow, key) == 1 &&
                InfrastructureSettingsConfiguration.Read(disabledRow, key) == 0 &&
                InfrastructureSettingsConfiguration.Rewrite(enabledRow, key, 0) == disabledRow,
                "every Infrastructure switch reads and writes numeric values: " + key);
        }
        const string guidance = "# Player guidance\r\n\tTuToRiAlS = ON \r\nhints=off\r\n$TUTORIALS OFF\r\nunknown_setting=keep\r\n";
        const string tutorials = InfrastructureSettingsConfiguration.TutorialsKey;
        const string hints = InfrastructureSettingsConfiguration.HintsKey;
        Check(InfrastructureSettingsConfiguration.Read("", tutorials) == 1 &&
            InfrastructureSettingsConfiguration.Read("# hints=off\r\n", hints) == 1,
            "both guidance switches default to on");
        Check(InfrastructureSettingsConfiguration.Read(guidance, tutorials) == 1 &&
            InfrastructureSettingsConfiguration.Read(guidance, hints) == 0,
            "guidance switches are independent and read case-insensitively");
        Check(InfrastructureSettingsConfiguration.Rewrite(guidance, tutorials, 0) ==
            guidance.Replace("= ON ", "= 0 ", StringComparison.Ordinal),
            "editing guidance preserves comments, spelling, spacing and unrelated settings");
        Check(InfrastructureSettingsConfiguration.Rewrite("# Player guidance\r\n", hints, 0) ==
            "# Player guidance\r\nhints=0\r\n",
            "editing an absent guidance switch writes a native row");
        foreach (string invalid in new[] { "hints=true\n", "hints=0 # inline\n", "hints=0\nHINTS=on\n" })
        {
            bool rejected = false;
            try { InfrastructureSettingsConfiguration.Rewrite(invalid, hints, 1); }
            catch (IOException) { rejected = true; }
            Check(rejected, "malformed or duplicate guidance switch was accepted");
        }
        var bike=new TrafficSettingsDraft(Traffic+"$MOTORCYCLE_ACCELERATION +60% # keep\r\n");
        bike.Motorcycle("MOTORCYCLE_ACCELERATION","-0.5");bike.Validate();
        Check(bike.Text.EndsWith("$MOTORCYCLE_ACCELERATION -0.5 # keep\r\n"),"motorcycle delta round trip");
        bike.Motorcycle("MOTORCYCLE_ACCELERATION",null);Check(!bike.Text.Contains("$MOTORCYCLE_ACCELERATION"),"motorcycle unset");
        foreach(string value in new[]{"60%","NaN","+-1","+Infinity","+1%%"})Reject(()=>TrafficSettingsDraft.ValidateMotorcycle(value),"invalid motorcycle override");
        CheckMotorcycleProfile();
        string boundary="$SKILL A 1\r\n$SKILL_CONDITION A CONDITION\r\n$SKILL_ADD\r\n";
        Check(SettingsTokens.Remove(boundary,"SKILL")=="$SKILL_CONDITION A CONDITION\r\n$SKILL_ADD\r\n","prefix removal corrupted neighbouring directives");
        Check(SettingsTokens.Remove("$SKILL A 1 # retain explanation\n","SKILL")=="# retain explanation\n","removal lost comment");
        foreach(string comment in new[]{"# comment","// comment","; comment"}){
            string line="  $MINIMUM_GAP 2  "+comment+"\r\n";
            Check(SettingsTokens.Set(line,"MINIMUM_GAP","3")==line.Replace("GAP 2","GAP 3"),"setting lost formatting/comment");
            var commented=new TrafficSettingsDraft(Traffic+line);commented.Number("MINIMUM_GAP",3);commented.Validate();
            Check(commented.Text.EndsWith(line.Replace("GAP 2","GAP 3")),"traffic comment roundtrip");
        }
        Check(SettingsTokens.Read("$NAME_STR \"a # b // c; d\" # tail\n","NAME_STR")=="\"a # b // c; d\"","quoted comment characters");
        Check(SettingsTokens.Set("$FLAG\n","FLAG","ON")=="$FLAG ON\n","empty flag separator");
        Reject(()=>SettingsTokens.Set("$NAME_STR \"unterminated\n","NAME_STR","x"),"malformed setting duplication");
        string extended=Traffic+"$VEHICLE_ACCELERATION_PER_KW_PER_TON 0.1\r\n$VEHICLE_ACCELERATION_MINIMUM 0.3\r\n$GRAPH_CENSUS ON\r\n$SIGNAL_MODE ACTUATED\r\n$SIGNAL_MIN_GREEN 7\r\n$SIGNAL_MAX_GREEN 45\r\n$SIGNAL_GAP 3\r\n$SIGNAL_DETECTOR_DISTANCE 40\r\n$SIGNAL_SKIP_EMPTY_PHASES ON\r\n";
        var updated=new TrafficSettingsDraft(extended);Check(updated.Text==extended,"new traffic settings changed on open");
        updated.SignalMode("FIXED");updated.Number("SIGNAL_GAP",4);updated.Toggle("GRAPH_CENSUS",false);updated.Toggle("SIGNAL_SKIP_EMPTY_PHASES",false);updated.Validate();
        var saved=new TrafficSettingsDraft(updated.Text);Check(saved.Mode("SIGNAL_MODE")=="FIXED"&&saved.Number("SIGNAL_GAP")==4&&saved.Mode("GRAPH_CENSUS")=="OFF"&&saved.Mode("SIGNAL_SKIP_EMPTY_PHASES")=="OFF","new traffic settings roundtrip");
        var defaults=new TrafficSettingsDraft(Traffic);Check(defaults.Mode("SIGNAL_MODE")=="ACTUATED"&&defaults.Mode("SIGNAL_SKIP_EMPTY_PHASES")=="ON"&&
            defaults.Number("VEHICLE_ACCELERATION_MINIMUM")==.3&&defaults.Number("STUCK_WARNING_SECONDS")==180&&
            defaults.Number("STUCK_VEHICLE_SECONDS")==600&&defaults.SnowSpeedEffectPercent==100,"native defaults");
        foreach(string bad in new[]{"$SIGNAL_MODE INVALID","$GRAPH_CENSUS MAYBE","$SIGNAL_MIN_GREEN 0","$SIGNAL_MAX_GREEN 6","$SIGNAL_GAP 0","$SIGNAL_DETECTOR_DISTANCE 0","$VEHICLE_ACCELERATION_MINIMUM 0","$VEHICLE_ACCELERATION_PER_KW_PER_TON -1"})Reject(()=>new TrafficSettingsDraft(Traffic+bad+"\n"),bad);
        var legacyBias=new TrafficSettingsDraft(Traffic+"$KEEP_LEFT_BIAS 0.7\r\n");
        Check(legacyBias.Number("KEEP_RIGHT_BIAS")==.7,"legacy bias not displayed");legacyBias.Number("KEEP_RIGHT_BIAS",.8);legacyBias.Validate();
        Check(legacyBias.Text.Contains("$KEEP_LEFT_BIAS 0.8")&&!legacyBias.Text.Contains("$KEEP_RIGHT_BIAS"),"legacy alias duplicated");
        Reject(()=>new TrafficSettingsDraft(Traffic+"$KEEP_LEFT_BIAS 0.3\n$KEEP_RIGHT_BIAS 0.4\n"),"duplicate bias aliases");
        Reject(()=>new TrafficSettingsDraft(Traffic+"$OVERTAKE_SLOW_RATIO 1.01\n"),"overtaking ratio above one");
        foreach(string key in new[]{"KEEP_RIGHT_BIAS","KEEP_RIGHT_CLEAR_DISTANCE","KEEP_RIGHT_CLEAR_HEADWAY","OVERTAKE_SLOW_RATIO","OVERTAKE_DELAY","OVERTAKE_MIN_GAP","OVERTAKE_FRONT_HEADWAY","OVERTAKE_REAR_HEADWAY","STUCK_WARNING_SECONDS","STUCK_VEHICLE_SECONDS"}) {
            var draft=new TrafficSettingsDraft(Traffic);draft.Number(key,0);draft.Validate();
            Check(new TrafficSettingsDraft(draft.Text).Number(key)==0,"new traffic setting roundtrip: "+key);
            Reject(()=>new TrafficSettingsDraft(Traffic+"$"+key+" -1\n"),"negative "+key);
        }
        var traffic=new TrafficSettingsDraft(Traffic);Check(traffic.Text==Traffic,"opening rewrote traffic");
        traffic.Number("DESIRED_SPEED",TrafficSettingsDraft.DesiredSpeedBaseline*1.25);traffic.Validate();var reopened=new TrafficSettingsDraft(traffic.Text);
        Check(Math.Abs(reopened.Number("DESIRED_SPEED")/TrafficSettingsDraft.DesiredSpeedBaseline*100-125)<1e-9,"percentage rebased after save");
        Check(traffic.Text.Contains("# Keep this comment\r\n")&&traffic.Text.Contains("$PEDESTRIAN_SPEED 1.4\r\n"),"unrelated traffic lines changed");
        var reverted=new TrafficSettingsDraft(Traffic);reverted.Number("DESIRED_SPEED",20);reverted.Number("DESIRED_SPEED",TrafficSettingsDraft.DesiredSpeedBaseline);Check(reverted.Text==Traffic,"reverting a slider left a false dirty draft");
        var observe=new TrafficSettingsDraft(Traffic.Replace("CONTROL","OBSERVE").Replace("$SIMULATION_CLOCK ON","$SIMULATION_CLOCK OFF"));
        observe.Number("MINIMUM_GAP",3);Check(TrafficSettingsDraft.VehicleKeys.All(k=>observe.Mode(k)=="OBSERVE"),"observation mode changed");
        observe.Toggle("VEHICLES",true);observe.Validate();Check(observe.Mode("SIMULATION_CLOCK")=="ON"&&TrafficSettingsDraft.VehicleKeys.All(k=>observe.Mode(k)=="CONTROL"),"control dependencies");
        observe.Toggle("VEHICLES",false);Check(TrafficSettingsDraft.VehicleKeys.All(k=>observe.Mode(k)=="OFF"),"partial vehicle disable");
        observe.Toggle("PEDESTRIANS",true);observe.Validate();
        Reject(()=>new TrafficSettingsDraft(Traffic+"$DESIRED_SPEED 2\n"),"duplicate traffic token");
        string futureText=Traffic+"  $UNKNOWN ON\r\n";
        var future=new TrafficSettingsDraft(futureText);Check(future.Text==futureText,"unknown tokens changed on open");
        future.Number("MINIMUM_GAP",3);future.Validate();
        Check(new TrafficSettingsDraft(future.Text).Text==futureText+"$MINIMUM_GAP 3\r\n","unknown tokens changed after edit/save");
        Reject(()=>new TrafficSettingsDraft(Traffic+"$MINIMUM_GAP NaN\n"),"nonfinite value");
        Reject(()=>new TrafficSettingsDraft(Traffic.Replace("$SIMULATION_CLOCK ON","$SIMULATION_CLOCK OFF")),"clock dependency");
        Reject(()=>new TrafficSettingsDraft(Traffic.Replace("$VEHICLE_MOVEMENT CONTROL","$VEHICLE_MOVEMENT OFF")),"partial control");
        traffic.Number("SAFE_LANE_CHANGE_BRAKING",9);Reject(traffic.Validate,"unsafe braking relationship");
        var sectioned=new TrafficSettingsDraft(SectionedTraffic);
        sectioned.Number("ACCELERATION",1.6);sectioned.Validate();
        int inserted=sectioned.Text.IndexOf("$ACCELERATION 1.6",StringComparison.Ordinal);
        Check(inserted>sectioned.Text.IndexOf("# EDITOR SETTINGS:",StringComparison.Ordinal)&&
            inserted<sectioned.Text.IndexOf("# CREATOR SETTINGS:",StringComparison.Ordinal),
            "adding a missing editor setting must keep it in the Editor section");
        var sparseWalking = new TrafficSettingsDraft(SettingsTokens.Remove(SettingsTokens.Remove(SectionedTraffic, "PEDESTRIAN_SPEED"), "WALKING_TIME_BUDGET"));
        sparseWalking.Number("PEDESTRIAN_SPEED", 1.75);
        sparseWalking.Number("WALKING_TIME_BUDGET", 420);
        int playerStart = sparseWalking.Text.IndexOf("# PLAYER SETTINGS:", StringComparison.Ordinal);
        int editorStart = sparseWalking.Text.IndexOf("# EDITOR SETTINGS:", StringComparison.Ordinal);
        string playerSettings = sparseWalking.Text[playerStart..editorStart];
        Check(SettingsTokens.Read(playerSettings, "PEDESTRIAN_SPEED") == "1.75" && SettingsTokens.Read(playerSettings, "WALKING_TIME_BUDGET") == "420",
            "new walking directives must be added to the Player section");
        string toolsText="# keep\r\n$TOOL_DISABLE road_oneway\r\n\r\n"+Tool+"\r\n"+Tool.Replace("$SUBTYPE 1","$SUBTYPE 2");
        var tools=new ToolSettingsDraft(toolsText);Check(tools.Export()==toolsText&&tools.Tools.Count==2,"tool opening changed content or duplicate names collapsed");
        tools.Tools[0].Enabled=false;string disabled=tools.Export();var reload=new ToolSettingsDraft(disabled);Check(!reload.Tools[0].Enabled&&reload.Tools[1].Enabled,"disabled tool was lost");
        reload.Tools[0].Enabled=true;Check(reload.Export()==toolsText,"tool re-enable failed lossless restoration");
        reload.NativeOneWay(true);Check(reload.NativeOneWayEnabled&&!reload.Export().Contains("$TOOL_DISABLE road_oneway"),"standard tool enable");
        reload.NativeOneWay(false);Check(!reload.NativeOneWayEnabled,"standard tool disable");
        reload.Tools[1].Customize("Bus tool","bus_lane.png","ROAD_TOOLS","ACCESS");reload.Validate();
        Check(reload.Tools[1].Classification("SUBCATEGORY")=="ACCESS"&&reload.Tools[1].Read("SUBTYPE")=="2"&&reload.Tools[0].Block==Tool,"customization changed identity or neighbour");
        Reject(()=>reload.Tools[1].Customize("bad\nname","a.png","A","B"),"multiline name");
        Reject(()=>reload.Tools[1].Customize("name","../a.png","A","B"),"icon traversal");
        Reject(()=>new ToolSettingsDraft(Tool.Replace("$TOOL_ADD","")),"incomplete tool");
        Reject(()=>new ToolSettingsDraft(Tool+Tool),"duplicate identity");
        Reject(()=>new ToolSettingsDraft(Tool.Replace("$CATEGORY_ROAD_TOOLS","$CATEGORY_ROAD_TOOLS\n$CATEGORY OTHER")),"duplicate classification");
        Console.WriteLine("PASS: advanced settings roundtrips, traffic dependencies, fixed percentages, tool disable/restore and invalid inputs.");
    }

    private static void CheckMotorcycleProfile()
    {
        const string acceleration = "MOTORCYCLE_ACCELERATION";
        const string emergency = "MOTORCYCLE_EMERGENCY_BRAKING";
        const string gap = "MOTORCYCLE_MINIMUM_GAP";
        const string comfortable = "MOTORCYCLE_COMFORTABLE_BRAKING";
        const string overtake = "MOTORCYCLE_OVERTAKE_SLOW_RATIO";
        static bool Near(double value, double expected) => Math.Abs(value - expected) < 1e-9;

        var draft = new TrafficSettingsDraft(SectionedTraffic);
        var initial = MotorcycleTrafficSettings.Evaluate(draft);
        Check(initial.Values.Count == 18 && TrafficSettingsDraft.MotorcycleKeys.All(initial.Values.ContainsKey),
            "motorcycle preview must cover all 18 native overrides");
        Check(Near(initial.Values[acceleration].Shared, 1.4) && Near(initial.Values[acceleration].Effective, 2.24) &&
            Near(initial.Values[gap].Effective, .5) && Near(initial.Values[comfortable].Effective, initial.Values[comfortable].Shared),
            "motorcycle preview must resolve percentages, fixed offsets and inheritance");
        Check(MotorcycleAdjustment.FromToken(null).ToToken() is null &&
            MotorcycleAdjustment.FromToken("+0%").ToToken() == "+0%" &&
            MotorcycleAdjustment.FromToken("-0.5").ToToken() == "-0.5", "motorcycle modes must round-trip to the native token grammar");

        var adjustments = new Dictionary<string, MotorcycleAdjustment>
        {
            [acceleration] = MotorcycleAdjustment.FromToken("-100%"),
            [gap] = MotorcycleAdjustment.FromToken("-1"),
            [overtake] = MotorcycleAdjustment.FromToken("+200%")
        };
        draft.Number("MINIMUM_GAP", .2);
        var limited = MotorcycleTrafficSettings.Evaluate(draft, adjustments);
        Check(!limited.UsesSharedProfile && limited.Values[acceleration].IsLimited &&
            Near(limited.Values[acceleration].Requested, 0) && Near(limited.Values[acceleration].Effective, .1) &&
            Near(limited.Values[gap].Effective, .2) && Near(limited.Values[overtake].Effective, 1),
            "motorcycle limits must apply the native floor, cap, and exception for a shared value below the floor");

        adjustments[emergency] = MotorcycleAdjustment.FromToken("-4");
        var fallback = MotorcycleTrafficSettings.Evaluate(draft, adjustments);
        Check(fallback.UsesSharedProfile && Near(fallback.Values[emergency].Limited, 4) &&
            fallback.Values.Values.All(value => Near(value.Effective, value.Shared)),
            "equal safe and emergency braking must restore the entire shared profile");

        var unusualZero = SectionedTraffic.Replace("+0% # retain this note", "+0.00% # retain this note");
        var unchanged = new TrafficSettingsDraft(unusualZero);
        unchanged.Motorcycle(emergency, MotorcycleAdjustment.FromToken(unchanged.Motorcycle(emergency)).ToToken());
        Check(unchanged.Text == unusualZero, "showing a formatted zero adjustment must preserve the authored token and inline comment");
    }

    internal static int RunUi(string[] args)
    {
        try {
            Run();SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
            string output=Path.GetFullPath(Program.Argument(args,"--output")??Path.Combine(AppContext.BaseDirectory,"advanced-settings-evidence"));Directory.CreateDirectory(output);
            InfrastructureCountTests.Run(output,Program.Argument(args,"--catalogue-root"));
            string root=Path.Combine(output,"fixture-game"),config=Path.Combine(root,"WorldOverhaul/config/infrastructure");Directory.CreateDirectory(config);
            string trafficPath=Path.Combine(config,"traffic.ini"),toolPath=Path.Combine(config,"tooladditions.ini");
            var trafficEncoding=new System.Text.UTF8Encoding(true);
            byte[] TrafficBytes(string content)=>trafficEncoding.GetPreamble().Concat(trafficEncoding.GetBytes(content)).ToArray();
            File.WriteAllText(trafficPath,SectionedTraffic,trafficEncoding);File.WriteAllText(toolPath,"$TOOL_DISABLE road_oneway\r\n"+Tool);
            File.WriteAllText(Path.Combine(config,"settings.ini"),"# Preserve this line\r\n");
            string routeDebugPath=Path.Combine(config,"route_debug.ini");
            const string initialRouteDebug="# Retain the route fixture\r\n$ROUTE_DEBUG OFF\r\n$ROUTE_DEBUG_RADIUS 300\r\n";
            File.WriteAllText(routeDebugPath,initialRouteDebug,trafficEncoding);
            string builderPath=Path.Combine(config,"builder_constants.ini");
            const string initialBuilder="# Keep the overrides and their original formatting\r\n"+
                "$FOOTPATH_MIN_LENGTH 1.0\r\n$RAIL_BRIDGE_END_EXEMPT_FACTOR 18.0\r\n$TOOL_PLACE_PREVIEW_MIN_INTERVAL 0.0\r\n"+
                "$TOOL_PLACE_SNAP_END_STICK_RADIUS 2.5\r\n$TOOL_PLACE_DOT_END_SIZE 0.50\r\n"+
                "$TOOL_PLACE_DOT_END_GRAB_PERCENT 500  # grab\r\n$TOOL_PLACE_DOT_END_RELEASE_PERCENT 650\r\n"+
                "$FUTURE_CONSTANT 8.00\r\n";
            File.WriteAllText(builderPath,initialBuilder,trafficEncoding);
            string runtimeRoot=Path.Combine(root,"WorldOverhaul");
            string profiles=Path.Combine(config,"rails","profiles");
            Directory.CreateDirectory(profiles);
            File.WriteAllText(Path.Combine(profiles,"rail_classes.ini"),"");
            string launcherSettings=InjectorConfiguration.SettingsPath(runtimeRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(launcherSettings)!);
            File.WriteAllText(launcherSettings,"ui_mode=asset_creator\nsteam_auto_refresh=0\n");
            string icons=Path.Combine(root,"WorldOverhaul/vfx/infrastructure/icons");Directory.CreateDirectory(icons);
            string[] infrastructureCatalogues=[
                "barriers/barriers.json","conveyors/conveyors.json","electricity/electricity.json",
                "factory_connections/factory_connections.json","fences/fences.json","foot_bridges/foot_bridges.json",
                "heating/heating.json","industrial_pipes/industrial_pipes.json","junctions/junctions.json","lights/lights.json",
                "markings/markings.json","overlays/overlays.json","plumbing/plumbing.json",
                "poles/rail_catenary.json","poles/tram_poles.json","poles/trolley_poles.json","props/props.json",
                "rail_crossings/rail_crossings.json","rail_signals/rail_signals.json","rails/ballast.json","rails/rail_materials.json",
                "rails/rail_wires.json","rails/sleeper_materials.json","rails/sleeper_models.json",
                "road_bridges/bridges.json","surfaces/surfaces.json","tree_holes/tree_holes.json"
            ];
            foreach(string catalogue in infrastructureCatalogues.Select(path=>"vfx/infrastructure/content/"+path)
                .Append("vfx/core/trees/trees.json")){
                string path=Path.Combine(runtimeRoot,catalogue);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string collection=Path.GetFileNameWithoutExtension(path);
                File.WriteAllText(path,"{\""+collection+"\":[]}");
            }
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
            using(var bitmap=new RenderTargetBitmap(new PixelSize(40,40),new Vector(96,96)))bitmap.Save(Path.Combine(icons,"one_lane.png"));
            if(Program.Argument(args,"--catalogue-root") is string runtime){
                var currentTraffic=new TrafficSettingsDraft(File.ReadAllText(Path.Combine(runtime,"config/infrastructure/traffic.ini")));currentTraffic.Validate();
                foreach(string key in InfrastructureSettingsConfiguration.Keys)InfrastructureSettingsConfiguration.Read(File.ReadAllText(Path.Combine(runtime,"config/infrastructure/settings.ini")),key);
                File.Copy(Path.Combine(runtime,"config/infrastructure/tooladditions.ini"),toolPath,true);
                foreach(var tool in new ToolSettingsDraft(File.ReadAllText(toolPath)).Tools){string source=Path.Combine(runtime,"vfx/infrastructure/icons",tool.Read("ICON"));if(File.Exists(source))File.Copy(source,Path.Combine(icons,tool.Read("ICON")),true);}
                string installedSettings=File.ReadAllText(Path.Combine(runtime,"config/infrastructure/settings.ini"));
                foreach(string key in new[]{"rail_dynamics","traffic_overlay","tutorials","hints"})
                    installedSettings=CurrentSettingsText.Set(installedSettings,key,null);
                File.WriteAllText(Path.Combine(config,"settings.ini"),installedSettings);
            }
            string componentBinaries = Directory.CreateDirectory(Path.Combine(root, "WorldOverhaul", "bin-exp")).FullName;
            File.WriteAllText(Path.Combine(componentBinaries, "wo_diagnostics.dll"), "inert component inventory fixture");
            var window=new MainWindow(root,launcherOnly:true);window.Show();Dispatcher.UIThread.RunJobs();
            void Render(string name){Dispatcher.UIThread.RunJobs();window.UpdateLayout();using var shot=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96));shot.Render(window);shot.Save(Path.Combine(output,name+".png"));}
            T Find<T>(string name) where T:Control=>window.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
            void Click(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
            void Choose(Window owner,string text){
                owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void WaitFor(Func<bool> predicate,string message){
                // RunJobs skips the headless platform's dispatcher timer events.
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                using var poll=DispatcherTimer.Run(()=>{
                    if(!predicate())return true;
                    deadline.Cancel();
                    return false;
                },TimeSpan.FromMilliseconds(20));
                Dispatcher.UIThread.MainLoop(deadline.Token);
                Check(predicate(),message);
            }
            void CheckCommands(Window owner){
                var buttons=owner.GetVisualDescendants().OfType<Button>()
                    .Select(b=>Avalonia.Automation.AutomationProperties.GetName(b)??b.Content?.ToString()).ToArray();
                Check(buttons.Contains("Back")&&!buttons.Any(b=>b is "Save changes" or "Cancel" or "Apply to draft"),"settings commands contain manual save or lack Back");
            }
            window.Navigate("infrastructure");Render("infrastructure");
            void CheckAudienceGroup(Border group,LauncherMode mode,Control? exception=null)
            {
                Check(UiAudience.GetMinimumMode(group)==mode,
                    "incorrect audience tier for "+group.Name);
                Check(group.GetVisualDescendants().OfType<Control>()
                    .Where(control=>UiAudience.GetMinimumMode(control)!=null).All(control=>ReferenceEquals(control,exception)),
                    "unexpected nested audience tag inside "+group.Name);
            }
            const string playerName="InfrastructurePlayerConfiguration",editorName="InfrastructureEditorConfiguration",
                creatorName="InfrastructureCreatorConfiguration";
            var inline=Find<StackPanel>("InfrastructureInlineSettings");
            var player=Find<Border>(playerName);
            var editor=Find<Border>(editorName);
            var creator=Find<Border>(creatorName);
            var cards=new[]{player,editor,creator};
            Check(inline.Children.OfType<Border>().SequenceEqual(cards)&&cards.All(card=>card.IsEffectivelyVisible&&
                Math.Abs(card.Bounds.Width-inline.Bounds.Width)<1),"three full-width configuration blocks must be siblings");
            Check(!window.GetVisualDescendants().OfType<Border>().Any(border=>border.Name=="InfrastructureAdvancedTools"),
                "the Infrastructure overview still has a right-hand tools sidebar");
            var playerToggle=Find<Button>("Toggle"+playerName);
            CheckAudienceGroup(player,LauncherMode.Player,playerToggle);
            CheckAudienceGroup(editor,LauncherMode.ContentEditor);
            CheckAudienceGroup(creator,LauncherMode.ContentCreator);
            Check(UiAudience.GetMinimumMode(playerToggle)==LauncherMode.ContentEditor,
                "the Player disclosure must require Content Editor mode");
            var overviewBack=Find<Button>("SettingsBack");
            var playerTitle=Find<TextBlock>(playerName+"Title");
            Check(playerTitle.Text=="Infrastructure player configuration"&&playerTitle.GetVisualParent() is Grid header&&
                ReferenceEquals(overviewBack.GetVisualParent(),header)&&ReferenceEquals(playerToggle.GetVisualParent(),header)&&
                Grid.GetColumn(overviewBack)<Grid.GetColumn(playerTitle)&&Grid.GetColumn(playerTitle)<Grid.GetColumn(playerToggle)&&
                UiAudience.GetMinimumMode(overviewBack)==null,"Infrastructure Back, title, and disclosure must share the Player header");
            Check(Find<TextBlock>(editorName+"Title").Text=="Infrastructure Editor configuration"&&
                Find<TextBlock>(creatorName+"Title").Text=="Infrastructure creator configuration","configuration titles changed");
            var playerBody=Find<StackPanel>(playerName+"Body");
            var editorBody=Find<StackPanel>(editorName+"Body");
            var creatorBody=Find<StackPanel>(creatorName+"Body");
            StackPanel CheckSection(StackPanel card,string sectionName,params Control[] controls)
            {
                var section=Find<StackPanel>(sectionName);
                Check(section.GetVisualAncestors().Contains(card)&&controls.All(control=>control.GetVisualAncestors().Contains(section)),
                    sectionName+" must contain its existing controls inside the assigned configuration block");
                return section;
            }
            var capacity=Find<TextBox>("BorderConnectionCapacityMw");
            var gameplay=Find<CheckBox>("ClickToBuild");
            var arrows=Find<CheckBox>("DisableOneWayArrows");
            var signals=Find<CheckBox>("TrackbuildersIgnoreSignals");
            var railDynamics=Find<CheckBox>("RailDynamics");
            var trafficOverlay=Find<CheckBox>("TrafficOverlay");
            var logging=Find<CheckBox>("PerformanceMonitorLog");
            var stuckWarning=Find<Slider>("Traffic_STUCK_WARNING_SECONDS");
            var stuckRecovery=Find<Slider>("Traffic_STUCK_VEHICLE_SECONDS");
            var snowSlowdown=Find<Slider>("Traffic_SNOW_SPEED_EFFECT");
            var surfaceWalking=Find<CheckBox>("PedestrianSurfaceSpeed");
            var pedestrianSpeed=Find<Slider>("Traffic_PEDESTRIAN_SPEED");
            var walkingBudget=Find<Slider>("Traffic_WALKING_TIME_BUDGET");
            var playerTrafficControls=new Control[]{stuckWarning,stuckRecovery,snowSlowdown,surfaceWalking,pedestrianSpeed,walkingBudget};
            CheckSection(playerBody,"InfrastructureGeneralSettings",gameplay);
            CheckSection(playerBody,"InfrastructureRoadSettings",arrows);
            CheckSection(playerBody,"InfrastructureRailSettings",signals,railDynamics);
            CheckSection(playerBody,"InfrastructureElectricitySettings",capacity);
            var trafficSection=CheckSection(playerBody,"InfrastructureTrafficSettings",
                playerTrafficControls.Append(trafficOverlay).ToArray());
            const string routeDiagnosticsName="OpenInfrastructureRouteDiagnostics";
            var diagnosticsButton=Find<Button>(routeDiagnosticsName);
            Check(railDynamics.IsChecked==false&&trafficOverlay.IsChecked==true&&diagnosticsButton.IsEffectivelyVisible&&
                diagnosticsButton.GetVisualAncestors().Contains(trafficSection),
                "absent settings must leave rail dynamics off and show the Player Traffic overlay and its configuration");
            var loggingSection=CheckSection(playerBody,"InfrastructureLoggingSettings",logging);
            var trafficCard=trafficSection.GetVisualAncestors().OfType<Border>().First();
            var loggingCard=loggingSection.GetVisualAncestors().OfType<Border>().First();
            int trafficIndex=playerBody.Children.IndexOf(trafficCard);
            Check(trafficIndex>=0&&playerBody.Children.IndexOf(loggingCard)==trafficIndex+1&&
                trafficCard.Child is StackPanel sectionContent&&
                sectionContent.Children.FirstOrDefault() is Border { Child: TextBlock { Text: "Traffic" } },
                "the Player Traffic section must be titled Traffic and appear immediately before Logging");
            Check(stuckWarning.Value==180&&stuckRecovery.Value==600&&snowSlowdown.Value==100&&surfaceWalking.IsChecked==false&&
                pedestrianSpeed.Value==100&&Math.Abs(walkingBudget.Value-342.857)<1e-6,
                "Infrastructure must display saved values from traffic.ini");
            foreach(var control in new Control[]{gameplay,arrows,signals,railDynamics,trafficOverlay,capacity,logging}.Concat(playerTrafficControls))
                Check(control.GetVisualAncestors().OfType<Border>().First().Background is ISolidColorBrush brush&&brush.Color==Colors.White,
                    control.Name+" must remain on a white setting row");
            trafficCard.BringIntoView();
            Render("infrastructure-player-traffic");
            overviewBack.BringIntoView();
            var editorArtwork=new Dictionary<string,string[]>(StringComparer.Ordinal){
                ["OpenContentEditors_roads_footpaths"]=["road","pedestrian","road_bridge"],
                ["OpenContentEditors_railways"]=["rail","rail_bridge"],
                ["OpenContentEditors_electricity"]=["high_voltage","low_voltage"],
                ["OpenContentEditors_plumbing"]=["water","sewage","heating"],
                ["OpenContentEditors_industrial"]=["conveyor","cargo_connection","industrial_pipes"],
                ["OpenContentEditors_transport"]=["airplane","helicopter","ship"],
                ["OpenContentEditors_cableway_fence"]=["cableway","fence"]
            };
            var trafficButton=Find<Button>("OpenInfrastructureTraffic");
            Check(AutomationProperties.GetName(trafficButton)=="Configure basic traffic behavior"&&
                editorBody.GetVisualDescendants().OfType<Button>().Where(b=>b.Classes.Contains("infrastructureOverviewAction"))
                    .SequenceEqual(new[]{trafficButton}),
                "Traffic must be the only action in Infrastructure Editor configuration");
            CheckSection(editorBody,"InfrastructureConfiguration",trafficButton);
            var builder=Find<StackPanel>("BuilderSettings");
            var builderSliders=builder.GetVisualDescendants().OfType<Slider>().ToArray();
            Check(builder.GetVisualAncestors().Contains(editorBody)&&builderSliders.Length==30&&
                builderSliders.All(s=>s.IsSnapToTickEnabled&&s.Name is not ("Builder_FOOTPATH_MIN_LENGTH" or
                    "Builder_RAIL_BRIDGE_END_EXEMPT_FACTOR" or "Builder_TOOL_PLACE_PREVIEW_MIN_INTERVAL"))&&
                !builder.GetVisualDescendants().OfType<TextBox>().Any(),
                "Builder settings must show only the 30 slider overrides under the Editor block");
            const string freeEnd="Builder_TOOL_PLACE_DOT_END_";
            var endSize=Find<Slider>(freeEnd+"SIZE");
            var grab=Find<Slider>(freeEnd+"GRAB_PERCENT");
            var release=Find<Slider>(freeEnd+"RELEASE_PERCENT");
            bool ShowsReach(Slider slider,double metres)=>
                Find<TextBlock>(slider.Name+"_Value").Text==$"{slider.Value:0.####}%  ·  {metres:0.####} m";
            Check(ShowsReach(grab,2.5)&&ShowsReach(release,3.25)&&
                ShowsReach(Find<Slider>("Builder_TOOL_PLACE_DOT_ROAD_END_GRAB_PERCENT"),0.9975),
                "close-up distances must use the installed limit, size and percentage");
            var configurationGrid=Find<Grid>("InfrastructureConfigurationGrid");
            Check(configurationGrid.Children.OfType<Button>().SequenceEqual(new[]{trafficButton})&&
                configurationGrid.ColumnDefinitions.Count==1&&Math.Abs(trafficButton.Bounds.Width-configurationGrid.Bounds.Width)<1,
                "basic Configuration must contain only Traffic in a single full-width column");
            const string assetButtonPrefix="OpenAssetEditor_infra_asset_";
            string[] assemblyAssetIds=[
                "conveyors_conveyors","factory_connections_factory_connections","fences_fences","foot_bridges_foot_bridges",
                "heating_heating","industrial_pipes_industrial_pipes","junctions_junctions","plumbing_plumbing","road_bridges_bridges"
            ];
            string[] rootAssetIds=[
                ..assemblyAssetIds,"core_trees","electricity_electricity","group_street_furniture","group_transit_poles",
                "lights_lights","rail_crossings_rail_crossings","rail_classes","surfaces_surfaces"
            ];
            var assetGrid=Find<Grid>("InfrastructureAssetEditorsGrid");
            var assetEditors=assetGrid.Children.OfType<Button>().ToArray();
            Check(assetEditors.Select(button=>button.Name).OrderBy(name=>name,StringComparer.Ordinal)
                .SequenceEqual(rootAssetIds.Select(id=>assetButtonPrefix+id).OrderBy(name=>name,StringComparer.Ordinal)),
                "the Creator grid must contain exactly the curated asset shortcuts");
            CheckSection(creatorBody,"InfrastructureAssetEditors",assetEditors);
            var lights=Find<Button>(assetButtonPrefix+"lights_lights");
            var streetFurniture=Find<Button>(assetButtonPrefix+"group_street_furniture");
            var transitPoles=Find<Button>(assetButtonPrefix+"group_transit_poles");
            Check(lights.IsEnabled,"the lights catalogue must be available");
            foreach(string id in assemblyAssetIds){
                var button=Find<Button>(assetButtonPrefix+id);
                Check(button.IsEnabled&&!button.Classes.Contains("comingSoon"),id+" must have an available catalogue editor");
            }
            Check(streetFurniture.IsEnabled&&AutomationProperties.GetName(streetFurniture)=="Street furniture"&&
                transitPoles.IsEnabled&&AutomationProperties.GetName(transitPoles)=="Tram & trolley poles",
                "the grouped asset shortcuts must identify the content they open");
            var assetIconCounts=new Dictionary<string,int>{[streetFurniture.Name!]=3,[transitPoles.Name!]=2};
            var toolsButton=Find<Button>("OpenInfrastructureTools");
            var renderingButton=Find<Button>("OpenInfrastructureRendering");
            CheckSection(creatorBody,"InfrastructureAdvancedConfiguration",toolsButton,renderingButton);
            var configurationButtons=new[]{trafficButton,toolsButton,renderingButton};
            var tileColours=new Dictionary<Button,Color[]>();
            void CheckActionButton(Button button,bool isContentEditor){
                Check(!button.IsEnabled||button.Background is ISolidColorBrush face&&
                    face.Color.R>=220&&face.Color.G>=210&&face.Color.B>=195&&face.Color.R>=face.Color.G&&face.Color.G>=face.Color.B,
                    button.Name+" must use a light, warm card face when available");
                Check(button==trafficButton||button.GetVisualParent() is Grid grid&&grid.ColumnDefinitions.Count>1,
                    button.Name+" must be laid out in a multi-column grid");
                Check(button.Bounds.Height>0&&(isContentEditor||button.Bounds.Width>button.Bounds.Height),
                    button.Name+" must show its full card and stay compact where there is no description");
                Check(button.Classes.Contains("infrastructureOverviewAction")&&
                    button.Classes.Contains("configurationAction")==configurationButtons.Contains(button),
                    button.Name+" must use the shared card style and retain its action role");
                var descendants=button.GetVisualDescendants().ToArray();
                var pictograms=descendants.OfType<ActionIconPath>().Where(path=>path.Name=="InfrastructureActionIcon").ToArray();
                var tiles=descendants.OfType<Border>().Where(tile=>tile.Name=="InfrastructureIconTile").ToArray();
                editorArtwork.TryGetValue(button.Name!,out var artworkNames);
                int expectedIconCount=artworkNames?.Length??assetIconCounts.GetValueOrDefault(button.Name!,1);
                Check(tiles.Length==expectedIconCount&&tiles.All(tile=>tile.Bounds.Width is >0 and <=42&&tile.Bounds.Height is >0 and <=42),
                    button.Name+" must put each icon on a separate small coloured tile");
                if(artworkNames!=null){
                    var artwork=tiles.Select(tile=>tile.Child).OfType<Image>().ToArray();
                    Check(pictograms.Length==0&&descendants.OfType<Image>().Count()==expectedIconCount&&
                        artwork.Select(image=>image.Tag as string).SequenceEqual(artworkNames)&&
                        artwork.All(image=>image.Name=="InfrastructureActionIcon"&&image.IsEffectivelyVisible&&!image.IsHitTestVisible&&
                            image.Source is Bitmap bitmap&&bitmap.PixelSize==new PixelSize(96,96))&&
                        tiles.All(tile=>tile.Bounds.Width==36&&tile.Bounds.Height==36),
                        button.Name+" must display the approved 96×96 PNGs in order on 36×36 noninteractive tiles");
                }else{
                    Check(pictograms.Length==expectedIconCount&&pictograms.All(path=>path.Data is not null&&path.IsEffectivelyVisible)&&
                        pictograms.Select(path=>path.Data).Distinct().Count()==expectedIconCount&&!descendants.OfType<Image>().Any()&&
                        pictograms.Select(icon=>icon.GetVisualAncestors().OfType<Border>()
                            .FirstOrDefault(border=>border.Name=="InfrastructureIconTile")).SequenceEqual(tiles),
                        button.Name+" must display one distinct vector icon per tile");
                    var colours=tiles.Select(tile=>tile.Background).OfType<ISolidColorBrush>().Select(brush=>brush.Color).ToArray();
                    Check(colours.Length==expectedIconCount&&colours.All(colour=>colour.A==255&&colour!=Colors.White),
                        button.Name+" must use solid colours behind the icons");
                    tileColours.Add(button,colours);
                    Check(!button.IsEnabled||pictograms.All(path=>path.Stroke is ISolidColorBrush stroke&&stroke.Color==Colors.White||
                        path.Fill is ISolidColorBrush fill&&fill.Color==Colors.White),button.Name+" must display white icons");
                }
                var labels=descendants.OfType<TextBlock>().ToArray();
                var descriptions=labels.Where(label=>label.Name=="InfrastructureEditorDescription").ToArray();
                Check(descriptions.Length==(isContentEditor?1:0),
                    button.Name+" must show a description only on Content editor cards");
                var accessibleName=AutomationProperties.GetName(button);
                var caption=labels.FirstOrDefault(label=>!string.IsNullOrWhiteSpace(label.Text)&&label.Text!="Coming soon"&&
                    (accessibleName==label.Text||accessibleName?.StartsWith(label.Text+",",StringComparison.Ordinal)==true));
                Check(caption!=null,
                    button.Name+" must have an accessible name matching its visible label");
                Check(!button.IsEnabled||(caption?.Foreground is ISolidColorBrush textBrush&&
                    textBrush.Color.R<120&&textBrush.Color.G<120&&textBrush.Color.B<120),
                    button.Name+" must display a dark label on its light face");
                var positions=tiles.Select(tile=>tile.TranslatePoint(default,button)!.Value).ToArray();
                double rowCentre=(positions[0].X+positions[^1].X+tiles[^1].Bounds.Width)/2;
                Check(positions.All(point=>Math.Abs(point.Y-positions[0].Y)<1)&&Math.Abs(rowCentre-button.Bounds.Width/2)<2,
                    button.Name+" must arrange the icons in a centered horizontal row");
                for(int i=1;i<tiles.Length;i++)
                    Check(positions[i].X-positions[i-1].X-tiles[i-1].Bounds.Width>=4,
                        button.Name+" must leave space between adjacent icon tiles");
                var captionPosition=caption?.TranslatePoint(default,button);
                Check(caption!=null&&captionPosition is { } labelPosition&&
                    labelPosition.Y>=positions[0].Y+tiles[0].Bounds.Height&&
                    Math.Abs(labelPosition.X+caption.Bounds.Width/2-button.Bounds.Width/2)<2&&
                    caption.TextAlignment==TextAlignment.Center,
                    button.Name+" must center its label on a separate line below the icons");
                if(isContentEditor){
                    var description=descriptions.Single();
                    string descriptionText=description.Text?.Trim()??"";
                    Check(description.IsEffectivelyVisible&&Regex.Matches(descriptionText,@"[.!?](?:\s+(?=\p{Lu})|$)").Count==2&&
                        !descriptionText.Equals(caption!.Text,StringComparison.OrdinalIgnoreCase)&&
                        description.TextAlignment==TextAlignment.Left&&description.TextWrapping==TextWrapping.Wrap&&
                        description.TranslatePoint(default,button) is { } descriptionPosition&&
                        descriptionPosition.Y>=captionPosition!.Value.Y+caption.Bounds.Height&&
                        descriptionPosition.Y+description.Bounds.Height<=button.Bounds.Height+.5&&
                        descriptionPosition.X>0&&descriptionPosition.X+description.Bounds.Width<button.Bounds.Width,
                        button.Name+" must show an inset, left-aligned two-sentence paragraph below its title");
                    var layout=description.TextLayout;
                    Check(layout.Width<=description.Bounds.Width+.5&&layout.Height<=description.Bounds.Height+.5&&
                        layout.TextLines.Count>1&&layout.TextLines.All(line=>!line.HasCollapsed)&&
                        layout.TextLines.Sum(line=>line.Length)>=descriptionText.Length,
                        button.Name+" must show the full description at normal launcher width");
                    string editorSubject="Rail class profiles";
                    if(button.Name!="OpenInfrastructureRailClasses"){
                        var group=InfrastructureDefinitions.EditorGroups.Single(group=>button.Name=="OpenContentEditors_"+group.Id);
                        editorSubject=string.Join(", ",group.Families.Select(id=>InfrastructureDefinitions.Families.Single(family=>family.Id==id).Label));
                    }
                    string helpText=AutomationProperties.GetHelpText(button)??"";
                    int descriptionStart=helpText.IndexOf(descriptionText,StringComparison.Ordinal);
                    Check(descriptionStart>=0&&helpText.Remove(descriptionStart,descriptionText.Length).Contains(editorSubject,StringComparison.Ordinal),
                        button.Name+" must announce its description and editor subject in its accessible help");
                }
                Check(labels.Any(label=>label.Text=="Coming soon")==!button.IsEnabled,
                    button.Name+" must communicate when an editor is unavailable");
                Check(!descendants.OfType<PathIcon>().Any(icon=>icon.Name=="InfrastructureActionChevron")&&ToolTip.GetTip(button)==null,
                    button.Name+" must keep the card clear of floating help and chevrons");
            }
            foreach(var button in assetEditors.Concat(configurationButtons)) CheckActionButton(button,false);
            var trafficColour=tileColours[trafficButton].Single();
            Check(trafficColour.B>trafficColour.R&&trafficColour.B>=trafficColour.G,
                "basic Traffic configuration must use a blue badge");
            var creatorRailClasses=Find<Button>(assetButtonPrefix+"rail_classes");
            Check(creatorRailClasses.IsEnabled&&AutomationProperties.GetName(creatorRailClasses)=="Rail classes",
                "the Creator shortcut must open Rail classes");
            var creatorRailColour=tileColours[creatorRailClasses].Single();
            void CheckDisclosure(string name,bool expanded)
            {
                Check(Find<StackPanel>(name+"Body").IsEffectivelyVisible==expanded&&Find<Button>("Toggle"+name).IsEffectivelyVisible&&
                    Find<TextBlock>(name+"ToggleLabel").Text==(expanded?"Hide settings":"Show settings"),
                    name+" has an incorrect disclosure state");
            }
            CheckDisclosure(playerName,true);
            CheckDisclosure(editorName,true);
            CheckDisclosure(creatorName,true);
            Render("infrastructure-audience");
            Check(Find<ToggleSwitch>("InfrastructureEnabled").IsChecked==true&&!Find<ToggleSwitch>("InfrastructureEnabled").IsEnabled,"master toggle editable/off");
            CheckCommands(window);
            Click("Toggle"+playerName);
            CheckDisclosure(playerName,false);
            CheckDisclosure(editorName,true);
            CheckDisclosure(creatorName,true);
            Render("infrastructure-editor-configuration");
            endSize.BringIntoView();
            Render("infrastructure-builder-dots");
            Check(File.ReadAllBytes(builderPath).SequenceEqual(TrafficBytes(initialBuilder)),
                "opening the page must leave builder_constants.ini untouched");
            endSize.Value=0.25;
            grab.Value=400;
            Check(ShowsReach(grab,1)&&ShowsReach(release,1.625)&&release.Minimum==400&&grab.Maximum==650,
                "the free end sizes and slider limits must follow both sliders");
            endSize.Value=0.5;
            Find<Slider>("Builder_TOOL_PLACE_SNAP_END_STICK_RADIUS").Value=1.5;
            Check(ShowsReach(grab,1.5)&&ShowsReach(release,2.4375)&&
                Find<Slider>("Builder_TOOL_PLACE_DOT_RADIUS").Minimum==1.5,
                "a capped grab must shorten release in the same proportion");
            Find<Slider>("Builder_TOOL_PLACE_SNAP_DWELL_MS").Value=0;
            string savedBuilder=initialBuilder.Replace("RADIUS 2.5","RADIUS 1.5").Replace("500  # grab","400  # grab")+
                "$TOOL_PLACE_SNAP_DWELL_MS 0\r\n";
            var focusedFace=trafficButton.GetVisualDescendants().OfType<Border>().Single(border=>border.Name=="ButtonFace");
            var initialShadow=focusedFace.BoxShadow;
            Check(trafficButton.Focus(NavigationMethod.Tab),"the Traffic action must accept keyboard focus");
            window.UpdateLayout();
            Check(!focusedFace.BoxShadow.Equals(default(BoxShadows))&&!focusedFace.BoxShadow.Equals(initialShadow),
                "the Infrastructure action style must display focus for keyboard users");
            overviewBack.Focus();
            Click("Toggle"+editorName);
            CheckDisclosure(playerName,false);
            CheckDisclosure(editorName,false);
            CheckDisclosure(creatorName,true);
            Render("infrastructure-creator-configuration");
            Click("Toggle"+creatorName);
            CheckDisclosure(creatorName,false);
            Click("Toggle"+playerName);
            CheckDisclosure(playerName,true);
            CheckDisclosure(editorName,false);
            CheckDisclosure(creatorName,false);
            Click("Toggle"+editorName);
            Click("Toggle"+creatorName);
            string infrastructurePath=Path.Combine(config,"settings.ini");
            string originalInfrastructure=File.ReadAllText(infrastructurePath);
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(SectionedTraffic)),
                "opening Infrastructure and toggling disclosures must preserve traffic.ini");
            Check(CurrentSettingsText.Read(originalInfrastructure,"rail_dynamics")==null&&
                CurrentSettingsText.Read(originalInfrastructure,"traffic_overlay")==null&&
                CurrentSettingsText.Read(originalInfrastructure,"tutorials")==null&&
                CurrentSettingsText.Read(originalInfrastructure,"hints")==null&&
                Find<CheckBox>("InfrastructureTutorials").IsChecked==true&&
                Find<CheckBox>("InfrastructureHints").IsChecked==true&&
                File.ReadAllBytes(routeDebugPath).SequenceEqual(TrafficBytes(initialRouteDebug)),
                "opening Infrastructure must display switch defaults without writing the switch keys or route diagnostics");
            stuckWarning.Value=210;
            string savedWarningTraffic=SectionedTraffic.Replace("$STUCK_WARNING_SECONDS 180","$STUCK_WARNING_SECONDS 210");
            capacity.Text="NaN";Dispatcher.UIThread.RunJobs();
            Click("Toggle"+playerName);
            Click("SettingsBack");
            Choose(window.OwnedWindows.Single(w=>w.Title=="Unsaved changes"),"Keep editing");
            Check(File.ReadAllText(infrastructurePath)==originalInfrastructure&&Find<TextBlock>("AdvancedSettingsError").IsEffectivelyVisible,
                "invalid capacity was saved or its error disappeared when the Player settings were collapsed");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(savedWarningTraffic)),
                "a validation error in settings.ini blocked an independent traffic.ini edit");
            Check(File.ReadAllBytes(builderPath).SequenceEqual(TrafficBytes(savedBuilder)),
                "builder autosave must preserve the BOM, comments, excluded lines and untouched overrides");
            CheckDisclosure(playerName,false);
            Click("Toggle"+playerName);
            Check(ReferenceEquals(Find<TextBox>("BorderConnectionCapacityMw"),capacity)&&capacity.Text=="NaN",
                "collapsing Player settings discarded a pending edit");
            stuckRecovery.Value=720;
            snowSlowdown.Value=130;
            surfaceWalking.IsChecked=true;
            railDynamics.IsChecked=true;
            trafficOverlay.IsChecked=false;
            Find<CheckBox>("InfrastructureTutorials").IsChecked=false;
            Find<CheckBox>("InfrastructureHints").IsChecked=false;
            Dispatcher.UIThread.RunJobs();
            Check(!window.GetVisualDescendants().OfType<Button>().Any(button=>
                button.Name==routeDiagnosticsName&&button.IsEffectivelyVisible),
                "disabling the traffic overlay must hide Route diagnostics");
            string expectedPlayerTraffic=savedWarningTraffic.Replace("$STUCK_VEHICLE_SECONDS 600","$STUCK_VEHICLE_SECONDS 720")
                .Replace("$SNOW_SPEED_EFFECT 100%","$SNOW_SPEED_EFFECT 130%")
                .Replace("$PEDESTRIAN_SURFACE_SPEED OFF","$PEDESTRIAN_SURFACE_SPEED ON");
            capacity.Text="36.5";Dispatcher.UIThread.RunJobs();
            Click("Toggle"+playerName);
            Click("SettingsBack");
            string savedInfrastructure=File.ReadAllText(infrastructurePath);
            Check(CurrentSettingsText.Read(savedInfrastructure,"rail_dynamics")=="1"&&
                CurrentSettingsText.Read(savedInfrastructure,"traffic_overlay")=="0"&&
                CurrentSettingsText.Read(savedInfrastructure,"tutorials")=="0"&&
                CurrentSettingsText.Read(savedInfrastructure,"hints")=="0"&&
                File.ReadAllBytes(routeDebugPath).SequenceEqual(TrafficBytes(initialRouteDebug)),
                "saving the switches must write settings.ini and preserve route_debug.ini");
            string settingsWithoutSwitches=CurrentSettingsText.Set(
                CurrentSettingsText.Set(savedInfrastructure,"rail_dynamics",null),"traffic_overlay",null);
            settingsWithoutSwitches=CurrentSettingsText.Set(
                CurrentSettingsText.Set(settingsWithoutSwitches,"tutorials",null),"hints",null);
            Check(settingsWithoutSwitches==CurrentSettingsText.Set(originalInfrastructure,"border_connection_capacity_mw","36.5")&&
                File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedPlayerTraffic)),
                "Infrastructure Back must save both Player settings files losslessly with the Player block collapsed");
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            Check(Find<Slider>(freeEnd+"GRAB_PERCENT").Value==400&&Find<Slider>("Builder_TOOL_PLACE_SNAP_DWELL_MS").Value==0,
                "reopening the page must restore the edited builder values");
            CheckDisclosure(playerName,false);
            CheckDisclosure(editorName,true);
            CheckDisclosure(creatorName,true);
            Click("Toggle"+playerName);
            Check(Find<Slider>(stuckWarning.Name!).Value==210&&Find<Slider>(stuckRecovery.Name!).Value==720&&
                Find<Slider>(snowSlowdown.Name!).Value==130&&Find<CheckBox>(surfaceWalking.Name!).IsChecked==true,
                "reopening Infrastructure must show the saved traffic values");
            Check(Find<CheckBox>("RailDynamics").IsChecked==true&&Find<CheckBox>("TrafficOverlay").IsChecked==false&&
                Find<CheckBox>("InfrastructureTutorials").IsChecked==false&&
                Find<CheckBox>("InfrastructureHints").IsChecked==false&&
                !window.GetVisualDescendants().OfType<Button>().Any(button=>button.Name==routeDiagnosticsName&&button.IsEffectivelyVisible),
                "reopening Infrastructure must restore the switches and keep Route diagnostics hidden");
            const string routeFixtureName="Catalogue routing fixture ";
            foreach(var family in InfrastructureDefinitions.Families){
                string folder=Path.Combine(config,family.Id,"native","routing_fixture");
                Directory.CreateDirectory(folder);
                string classification=family.Id switch {
                    "electricity"=>"$CATEGORY_ELECTRICITY_LOW_VOLTAGE\n",
                    "pipes"=>"$NETWORK_KIND WATER\n",
                    "airports"=>"$AIRPORT_KIND RUNWAY\n",
                    _=>""
                };
                File.WriteAllText(Path.Combine(folder,"routing_fixture.ini"),
                    $"$INTERNAL_NAME routing_fixture_{family.Id}\n$NAME_STR \"{routeFixtureName}{family.Id}\"\n"+classification);
            }
            void CheckCatalogue(string title,IEnumerable<string> familyIds)
            {
                var catalogue=Find<Border>("InfrastructureCatalogue");
                var actualFamilies=catalogue.GetVisualDescendants().OfType<TextBlock>().Select(text=>text.Text)
                    .OfType<string>().Where(text=>text.StartsWith(routeFixtureName,StringComparison.Ordinal))
                    .Select(text=>text[routeFixtureName.Length..]).OrderBy(name=>name,StringComparer.Ordinal);
                Check(actualFamilies.SequenceEqual(familyIds.OrderBy(name=>name,StringComparer.Ordinal)),
                    title+" must show exactly the definition families assigned to this catalogue");
                Check(catalogue.IsEffectivelyVisible&&UiAudience.GetMinimumMode(catalogue)==LauncherMode.ContentEditor&&
                    Find<TextBox>("InfrastructureSearch").GetVisualAncestors().Contains(catalogue)&&
                    Find<Button>("CatalogueBack").GetVisualAncestors().Contains(catalogue),
                    title+" must open the editor catalogue with a search field and Back in its audience frame");
                Check(catalogue.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text==title)&&
                    !window.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text==title&&
                        text.Classes.Contains("heading")&&!text.GetVisualAncestors().Contains(catalogue))&&
                    !window.GetVisualDescendants().OfType<Button>().Any(button=>button.Name?.StartsWith("OpenFamily_",StringComparison.Ordinal)==true),
                    title+" must have one heading and open without an intermediate family picker");
            }
            Click("Navigation_edit_definitions");
            Render("edit-definitions");
            var definitionEditors=InfrastructureDefinitions.EditorGroups.Select(group=>Find<Button>("OpenContentEditors_"+group.Id)).ToArray();
            Check(definitionEditors.Length==editorArtwork.Count&&definitionEditors.All(button=>editorArtwork.ContainsKey(button.Name!)),
                "every definition editor group must use the approved category artwork");
            var railClassButton=Find<Button>("OpenInfrastructureRailClasses");
            var contentEditors=definitionEditors.Append(railClassButton).ToArray();
            var editorGrid=Find<Grid>("InfrastructureContentEditorsGrid");
            Check(editorGrid.Children.OfType<Button>().OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn).SequenceEqual(contentEditors)&&
                contentEditors.Take(2).Select(button=>button.Name).SequenceEqual(new[]{"OpenContentEditors_roads_footpaths","OpenContentEditors_railways"}),
                "the merged road and railway groups must appear first and Rail classes must appear last");
            Check(AutomationProperties.GetName(contentEditors[0])=="Roads, footpaths & road bridges"&&
                AutomationProperties.GetName(contentEditors[1])=="Railways & railway bridges",
                "the merged cards must identify the definition types they open");
            Check(AutomationProperties.GetName(railClassButton)=="Rail classes"&&railClassButton.IsEnabled,
                "the Edit definitions shortcut must open Rail classes");
            foreach(var button in contentEditors) CheckActionButton(button,true);
            Check(tileColours[railClassButton].Single()==creatorRailColour,
                "both Rail classes shortcuts must use the same badge");
            Click("OpenInfrastructureRailClasses");
            Click("CatalogueBack");
            Check(Find<Button>("OpenInfrastructureRailClasses").IsEffectivelyVisible,
                "Rail classes Back must return to Edit definitions");
            void CheckGroupRoute(string groupId,string[] familyIds,(string Tile,string Family)? bridge=null)
            {
                string cardName="OpenContentEditors_"+groupId;
                Click(cardName);
                string title=InfrastructureDefinitions.EditorGroups.Single(group=>group.Id==groupId).Label;
                CheckCatalogue(title,familyIds);
                if(bridge is { } bridgeType){
                    var catalogue=Find<Border>("InfrastructureCatalogue");
                    var selectors=catalogue.GetVisualDescendants().OfType<ToggleButton>()
                        .Where(button=>button.Name?.StartsWith("CatalogueType_",StringComparison.Ordinal)==true);
                    Check(selectors.Select(button=>button.Tag as string).SequenceEqual(editorArtwork[cardName]),
                        title+" must offer the matching type selectors in card artwork order");
                    string selectorName="CatalogueType_"+bridgeType.Tile;
                    var selector=Find<ToggleButton>(selectorName);
                    Check(selector.IsChecked==true,title+" must show bridges initially");
                    selector.IsChecked=false;
                    Dispatcher.UIThread.RunJobs();
                    CheckCatalogue(title,familyIds.Where(family=>family!=bridgeType.Family));
                    Find<ToggleButton>(selectorName).IsChecked=true;
                    Dispatcher.UIThread.RunJobs();
                    CheckCatalogue(title,familyIds);
                }
                Click("CatalogueBack");
                Check(Find<Button>(cardName).IsEffectivelyVisible,groupId+" Back must return to Edit definitions");
            }
            CheckGroupRoute("roads_footpaths",["roads","road_tunnels","footpaths","foot_tunnels","road_bridges"],("road_bridge","road_bridges"));
            CheckGroupRoute("railways",["rails","rail_bridges"],("rail_bridge","rail_bridges"));
            CheckGroupRoute("electricity",["electricity"]);
            CheckGroupRoute("plumbing",["pipes","heating"]);
            CheckGroupRoute("industrial",["conveyors","factory_connections","industrial_pipes"]);
            CheckGroupRoute("transport",["airports"]);
            CheckGroupRoute("cableway_fence",["cableways","fences"]);
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            void CheckAssetGroup(string groupId,params (string Id,string Label,string AddButton)[] members)
            {
                Click(assetButtonPrefix+"group_"+groupId);
                var choices=window.GetVisualDescendants().OfType<Button>()
                    .Where(button=>button.Name?.StartsWith(assetButtonPrefix,StringComparison.Ordinal)==true).ToArray();
                Check(choices.Length==members.Length&&members.All(member=>choices.Any(button=>
                    button.Name==assetButtonPrefix+member.Id&&button.IsEnabled&&AutomationProperties.GetName(button)==member.Label)),
                    groupId+" must show exactly the existing editors assigned to the group");
                Render("infrastructure-assets-"+groupId.Replace('_','-'));
                foreach(var member in members){
                    string memberButton=assetButtonPrefix+member.Id;
                    Click(memberButton);
                    Check(Find<Button>(member.AddButton).IsEffectivelyVisible&&Find<UniformGrid>("RoadContentCards").IsEffectivelyVisible,
                        member.Label+" must open its existing asset library");
                    Click("AssetEditorsBack");
                    Check(Find<Button>(memberButton).IsEffectivelyVisible,member.Label+" Back must return to its asset group");
                }
                Click("AssetEditorsBack");
                Check(Find<Grid>("InfrastructureAssetEditorsGrid").Children.OfType<Button>().Count()==rootAssetIds.Length,
                    groupId+" Back must return to the Creator asset grid");
            }
            CheckAssetGroup("street_furniture",("barriers_barriers","Barriers","AddBarrier"),
                ("props_props","Street furniture","AddFurniture"),("tree_holes_tree_holes","Tree holes","AddTreeHole"));
            CheckAssetGroup("transit_poles",("poles_tram_poles","Tram poles","AddTramPole"),
                ("poles_trolley_poles","Trolley poles","AddTrolleyPole"));
            foreach(string route in assemblyAssetIds){
                Click(assetButtonPrefix+route);
                Check(Find<UniformGrid>("AssemblyContentCards").IsEffectivelyVisible,route+" must open its assembly catalogue");
                Check(window.GetVisualDescendants().OfType<Button>().Any(button=>button.Name=="CreateAssemblyContent"&&button.IsEnabled)==
                    (route!="road_bridges_bridges"),route+" must honour the bridge type creation restriction");
                Click("AssetEditorsBack");
                Check(Find<Button>(assetButtonPrefix+route).IsEffectivelyVisible,route+" must return to the infrastructure overview");
            }
            window.Navigate("infra_definitions");Dispatcher.UIThread.RunJobs();
            CheckCatalogue("Edit definitions",InfrastructureDefinitions.Families.Select(family=>family.Id));
            Click("CatalogueBack");
            Check(Find<Border>(playerName)!=null,"legacy all-definitions Back must go to Infrastructure");
            window.Navigate("infra_foot_bridges");Dispatcher.UIThread.RunJobs();
            CheckCatalogue("Foot bridges",["foot_bridges"]);
            Click("CatalogueBack");
            Check(Find<Border>(playerName)!=null,"direct-family Back must go to Infrastructure");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Collapse Infrastructure"),"sidebar dropdown remains");
            for(int repeat=0;repeat<4;repeat++){window.Navigate("infrastructure");window.Navigate("core");Dispatcher.UIThread.RunJobs();}
            Check(Find<ToggleSwitch>("CoreEnabled")!=null,"navigation must leave the Core page active");
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            Click("Toggle"+creatorName);
            Click("OpenInfrastructureTraffic");Render("traffic");
            CheckCommands(window);
            var infrastructureHeader=Find<Border>("InfrastructureHeader");
            var trafficEnabled=Find<ToggleSwitch>("InfrastructureEnabled");
            Check(trafficEnabled.IsChecked==true&&!trafficEnabled.IsEnabled&&
                trafficEnabled.GetVisualAncestors().Contains(infrastructureHeader)&&
                infrastructureHeader.GetVisualDescendants().OfType<TextBlock>().Any(label=>label.Text=="Infrastructure")&&
                !window.GetVisualDescendants().OfType<Border>().Any(border=>border.Name=="TrafficHeader"),
                "Traffic must retain the Infrastructure header and its read-only enabled indicator");
            const string trafficEditorName="TrafficEditorConfiguration",trafficCreatorName="TrafficCreatorConfiguration";
            var trafficCardNames=new[]{trafficEditorName,trafficCreatorName};
            var trafficCards=trafficCardNames.Select(Find<Border>).ToArray();
            Check(trafficCards[0].GetVisualParent() is StackPanel trafficLayout&&
                trafficLayout.Children.OfType<Border>().SequenceEqual(trafficCards)&&
                trafficCards.All(card=>Math.Abs(card.Bounds.Width-trafficLayout.Bounds.Width)<1),
                "Traffic must use two full-width sibling configuration cards");
            CheckAudienceGroup(trafficCards[0],LauncherMode.ContentEditor);
            CheckAudienceGroup(trafficCards[1],LauncherMode.ContentCreator);
            var trafficEditorToggle=Find<Button>("Toggle"+trafficEditorName);
            var trafficEditorTitle=Find<TextBlock>(trafficEditorName+"Title");
            var trafficBack=Find<Button>("SettingsBack");
            Check(trafficEditorTitle.GetVisualParent() is Grid trafficHeader&&
                ReferenceEquals(trafficBack.GetVisualParent(),trafficHeader)&&
                ReferenceEquals(trafficEditorToggle.GetVisualParent(),trafficHeader)&&
                Grid.GetColumn(trafficBack)<Grid.GetColumn(trafficEditorTitle)&&
                Grid.GetColumn(trafficEditorTitle)<Grid.GetColumn(trafficEditorToggle),
                "Traffic Back, title, and disclosure must share the Editor header");
            var trafficEditorBody=Find<StackPanel>(trafficEditorName+"Body");
            var trafficCreatorBody=Find<StackPanel>(trafficCreatorName+"Body");
            string[] editorSliders=[
                "ACCELERATION","VEHICLE_ACCELERATION_PER_KW_PER_TON",
                "VEHICLE_ACCELERATION_MINIMUM","COMFORTABLE_BRAKING","EMERGENCY_BRAKING","TIME_HEADWAY","MINIMUM_GAP",
                "POLITENESS","SAFE_LANE_CHANGE_BRAKING","LANE_CHANGE_THRESHOLD","KEEP_RIGHT_BIAS",
                "KEEP_RIGHT_CLEAR_DISTANCE","KEEP_RIGHT_CLEAR_HEADWAY","LANE_CHANGE_SECONDS","LANE_CHANGE_COOLDOWN",
                "OVERTAKE_SLOW_RATIO","OVERTAKE_DELAY","OVERTAKE_MIN_GAP","OVERTAKE_FRONT_HEADWAY",
                "OVERTAKE_REAR_HEADWAY","SIGNAL_MIN_GREEN","SIGNAL_MAX_GREEN","SIGNAL_GAP","SIGNAL_DETECTOR_DISTANCE"
            ];
            string[] motorcycleKeys=[
                "ACCELERATION","COMFORTABLE_BRAKING","EMERGENCY_BRAKING","TIME_HEADWAY","MINIMUM_GAP",
                "POLITENESS","SAFE_LANE_CHANGE_BRAKING","LANE_CHANGE_THRESHOLD","KEEP_RIGHT_BIAS",
                "KEEP_RIGHT_CLEAR_DISTANCE","KEEP_RIGHT_CLEAR_HEADWAY","LANE_CHANGE_SECONDS","LANE_CHANGE_COOLDOWN",
                "OVERTAKE_SLOW_RATIO","OVERTAKE_DELAY","OVERTAKE_MIN_GAP","OVERTAKE_FRONT_HEADWAY","OVERTAKE_REAR_HEADWAY"
            ];
            static IEnumerable<string> NamedFields(StackPanel body)=>body.GetVisualDescendants().OfType<Control>()
                .Where(control=>(control.Name?.StartsWith("Traffic",StringComparison.Ordinal)==true||
                    control.Name?.StartsWith("Motorcycle",StringComparison.Ordinal)==true||
                    control.Name=="PedestrianSurfaceSpeed")&&control is (Slider or TextBox or ComboBox or ToggleButton))
                .Select(control=>control.Name!).OrderBy(name=>name,StringComparer.Ordinal);
            void CheckFields(StackPanel body,IEnumerable<string> expected)
            {
                Check(NamedFields(body).SequenceEqual(expected.OrderBy(name=>name,StringComparer.Ordinal)),
                    body.Name+" must contain exactly the controls assigned to that level in traffic.ini");
            }
            Check(!window.GetVisualDescendants().OfType<Control>().Any(control=>control.Name=="TrafficPlayerConfiguration"||
                playerTrafficControls.Any(playerControl=>control.Name==playerControl.Name)),
                "Player traffic controls belong to Infrastructure, and must be absent from the Traffic submenu");
            CheckFields(trafficEditorBody,editorSliders.Select(key=>"Traffic_"+key)
                .Concat(motorcycleKeys.Select(key=>"MotorcycleSlider_MOTORCYCLE_"+key))
                .Concat(["Traffic_SIGNAL_MODE","Traffic_SIGNAL_SKIP_EMPTY_PHASES"]));
            CheckFields(trafficCreatorBody,["Traffic_FLEET_SPEED_CAP"]);
            string[] developerControls=["TrafficEnabled","TrafficVehicles","TrafficPedestrians",
                "Traffic_ENABLED","Traffic_SIMULATION_CLOCK","Traffic_VEHICLE_DESTINATIONS","Traffic_VEHICLE_MOVEMENT",
                "Traffic_VEHICLE_LIFECYCLE","Traffic_PEDESTRIANS","Traffic_DESIRED_SPEED","Traffic_MAX_APPROACH_DISTANCE",
                "Traffic_MAX_WORKSITE_APPROACH_DISTANCE","Traffic_GRAPH_CENSUS"];
            Check(window.GetVisualDescendants().OfType<Control>().All(control=>control.Name is null||!developerControls.Contains(control.Name)),
                "Developer traffic options must stay out of the launcher panel");
            Check(Find<ComboBox>("Traffic_SIGNAL_MODE").SelectedIndex==1&&
                Find<CheckBox>("Traffic_SIGNAL_SKIP_EMPTY_PHASES").IsChecked==true,
                "Traffic controls must display saved Editor values");
            const string bikeAcceleration="MOTORCYCLE_ACCELERATION",bikeEmergency="MOTORCYCLE_EMERGENCY_BRAKING",
                bikeComfortable="MOTORCYCLE_COMFORTABLE_BRAKING",bikeFollowing="MOTORCYCLE_TIME_HEADWAY",
                bikeGap="MOTORCYCLE_MINIMUM_GAP",bikeRatio="MOTORCYCLE_OVERTAKE_SLOW_RATIO",
                bikePoliteness="MOTORCYCLE_POLITENESS",bikeClearDistance="MOTORCYCLE_KEEP_RIGHT_CLEAR_DISTANCE";
            Slider BikeSlider(string key)=>Find<Slider>("MotorcycleSlider_"+key);
            void CheckBikeValues(string key,double shared,double effective,string unit)
            {
                bool Matches(string name,double expected)
                {
                    string text=Find<TextBlock>(name+key).Text??"";
                    return text.EndsWith(unit,StringComparison.Ordinal)&&
                        double.TryParse(text[..^unit.Length],NumberStyles.Float,CultureInfo.CurrentCulture,out double value)&&
                        Math.Abs(value-expected)<1e-9;
                }
                Check(Matches("MotorcycleShared_",shared)&&Matches("MotorcycleEffective_",effective),
                    key+" must show the current shared and effective values in "+unit);
            }
            var motorcycleControls=Find<StackPanel>("TrafficMotorcycleSettings").GetVisualDescendants().OfType<Control>().ToArray();
            Check(!motorcycleControls.Any(control=>control is TextBox or ComboBox or ToggleButton)&&
                motorcycleControls.OfType<Slider>().Count()==18&&motorcycleControls.OfType<Slider>()
                    .All(slider=>slider.IsEffectivelyVisible&&slider.Minimum==-75&&slider.Maximum==75),
                "Motorcycles must expose all 18 adjustments with one visible −75% to +75% slider each");
            foreach(string key in motorcycleKeys){
                var row=BikeSlider("MOTORCYCLE_"+key).GetVisualAncestors().OfType<Border>().First();
                var vehicleIcons=row.GetVisualDescendants().OfType<ActionIconPath>().Where(icon=>icon.Data!=null).ToArray();
                Check(vehicleIcons.Count(icon=>icon.Name=="MotorcycleCarIcon")==1&&vehicleIcons.Count(icon=>icon.Name=="MotorcycleBikeIcon")==1&&
                    Find<TextBlock>("MotorcyclePercent_MOTORCYCLE_"+key).GetVisualAncestors().Contains(row),
                    key+" must show the common car and effective motorcycle figures alongside a percentage readout");
            }
            BikeSlider(bikeGap).GetVisualAncestors().OfType<Border>().First().BringIntoView();
            Render("traffic-motorcycles");
            trafficBack.BringIntoView();
            Check(BikeSlider(bikeAcceleration).Value==60&&BikeSlider(bikeEmergency).Value==0&&
                Math.Abs(BikeSlider(bikeFollowing).Value+100.0/3)<.5&&Math.Abs(BikeSlider(bikeGap).Value+200.0/3)<.5&&
                BikeSlider(bikeComfortable).Value==0&&BikeSlider(bikeRatio).Value==0,
                "Motorcycle sliders must present legacy fixed adjustments as equivalent percentages and default untouched rows to zero");
            Check(BikeSlider(bikePoliteness).IsEnabled&&BikeSlider(bikeClearDistance).Value==75,
                "a zero baseline must still allow percentage edits and an older adjustment must stay within the slider bounds");
            CheckBikeValues(bikeAcceleration,1.4,2.24,"m/s²");
            CheckBikeValues(bikeFollowing,1.5,1,"s");
            CheckBikeValues(bikeGap,1.5,.5,"m");
            CheckBikeValues(bikePoliteness,0,.5,"");
            CheckBikeValues(bikeClearDistance,40,88,"m");
            foreach(var field in new Control[]{Find<ComboBox>("Traffic_SIGNAL_MODE"),
                BikeSlider(bikeAcceleration),Find<Slider>("Traffic_FLEET_SPEED_CAP")})
                Check(field.GetVisualAncestors().OfType<Border>().First().Background is ISolidColorBrush brush&&brush.Color==Colors.White,
                    field.Name+" must use a white setting row");
            CheckDisclosure(trafficEditorName,true);
            CheckDisclosure(trafficCreatorName,true);
            Render("traffic-editor");
            Click("Toggle"+trafficEditorName);
            CheckDisclosure(trafficEditorName,false);
            CheckDisclosure(trafficCreatorName,true);
            Render("traffic-creator");
            Click("Toggle"+trafficCreatorName);
            CheckDisclosure(trafficCreatorName,false);
            CheckDisclosure(trafficEditorName,false);
            Click("SettingsBack");
            Check(Find<Border>(playerName)!=null&&File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedPlayerTraffic)),
                "unchanged traffic Back wrote settings or did not return to Infrastructure");
            CheckDisclosure(playerName,true);
            CheckDisclosure(editorName,true);
            CheckDisclosure(creatorName,false);
            Click("Toggle"+creatorName);
            window.Navigate("infra_traffic");Dispatcher.UIThread.RunJobs();
            CheckDisclosure(trafficEditorName,false);
            CheckDisclosure(trafficCreatorName,false);
            foreach(string cardName in trafficCardNames)Click("Toggle"+cardName);
            Find<CheckBox>("Traffic_SIGNAL_SKIP_EMPTY_PHASES").IsChecked=false;
            Find<Slider>("Traffic_FLEET_SPEED_CAP").Value=18;
            foreach(string cardName in trafficCardNames)Click("Toggle"+cardName);
            Click("SettingsBack");
            string expectedTraffic=expectedPlayerTraffic.Replace("$SIGNAL_SKIP_EMPTY_PHASES ON","$SIGNAL_SKIP_EMPTY_PHASES OFF")
                .Replace("$FLEET_SPEED_CAP 0","$FLEET_SPEED_CAP 18");
            Check(File.ReadAllText(trafficPath)==expectedTraffic&&Find<Border>(playerName)!=null,
                "Traffic Back must save only the edited Editor and Creator values while both blocks are collapsed");
            Find<Slider>("Traffic_PEDESTRIAN_SPEED").Value=125;
            Find<Slider>("Traffic_WALKING_TIME_BUDGET").Value=420;
            string expectedWalking=expectedTraffic.Replace("$PEDESTRIAN_SPEED 1.4","$PEDESTRIAN_SPEED 1.75")
                .Replace("$WALKING_TIME_BUDGET 342.857","$WALKING_TIME_BUDGET 420");
            WaitFor(()=>File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedWalking)),
                "Player walking sliders must autosave their original traffic.ini rows and preserve all other bytes");
            Click("SettingsBack");
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            Check(Math.Abs(Find<Slider>("Traffic_PEDESTRIAN_SPEED").Value-125)<1e-8&&Find<Slider>("Traffic_WALKING_TIME_BUDGET").Value==420,
                "reopening Player Traffic must restore the walking percentage and budget");
            window.Navigate("infra_traffic");Dispatcher.UIThread.RunJobs();
            Click("Toggle"+trafficEditorName);
            CheckDisclosure(trafficEditorName,true);
            CheckDisclosure(trafficCreatorName,false);
            string savedTraffic=File.ReadAllText(trafficPath);
            const string developerHeading="# DEVELOPER SETTINGS:";
            Check(savedTraffic[savedTraffic.IndexOf(developerHeading,StringComparison.Ordinal)..]==
                SectionedTraffic[SectionedTraffic.IndexOf(developerHeading,StringComparison.Ordinal)..],
                "auto-saving visible settings must preserve the entire Developer section");
            BikeSlider(bikeGap).Value=-75;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikeGap,1.5,.5,"m");
            Check(Find<TextBlock>("MotorcycleNote_"+bikeGap).IsEffectivelyVisible,
                "a motorcycle value below the native floor must explain the limited preview");
            BikeSlider(bikeAcceleration).Value=10;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikeAcceleration,1.4,1.54,"m/s²");
            Check(Find<TextBlock>("MotorcyclePercent_"+bikeAcceleration).Text?.Contains("+10%",StringComparison.Ordinal)==true,
                "the rider adjustment must show the updated signed percentage");
            string expectedPercentTraffic=savedTraffic.Replace("$MOTORCYCLE_ACCELERATION +60%","$MOTORCYCLE_ACCELERATION +10%")
                .Replace("$MOTORCYCLE_MINIMUM_GAP -1","$MOTORCYCLE_MINIMUM_GAP -75%");
            WaitFor(()=>File.ReadAllText(trafficPath)!=savedTraffic,"motorcycle percentages did not autosave while open");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedPercentTraffic)),
                "moved sliders must write signed percentage tokens and preserve all other settings and the BOM");

            Find<Slider>("Traffic_ACCELERATION").Value=2;
            Find<Slider>("Traffic_TIME_HEADWAY").Value=2;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikeAcceleration,2,2.2,"m/s²");
            CheckBikeValues(bikeFollowing,2,1.5,"s");
            Check(Math.Abs(BikeSlider(bikeFollowing).Value+25)<.5,
                "a change to the shared value must recompute the untouched fixed token's equivalent percentage");
            BikeSlider(bikeFollowing).Value=25;
            BikeSlider(bikeRatio).Value=10;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikeFollowing,2,2.5,"s");
            CheckBikeValues(bikeRatio,50,55,"%");
            string expectedSharedTraffic=expectedPercentTraffic.Replace("$ACCELERATION 1.4","$ACCELERATION 2")
                .Replace("$TIME_HEADWAY 1.5","$TIME_HEADWAY 2")
                .Replace("$MOTORCYCLE_TIME_HEADWAY -0.5","$MOTORCYCLE_TIME_HEADWAY +25%")
                .Replace("$SIGNAL_SKIP_EMPTY_PHASES OFF\r\n","$SIGNAL_SKIP_EMPTY_PHASES OFF\r\n$MOTORCYCLE_OVERTAKE_SLOW_RATIO +10%\r\n");
            WaitFor(()=>File.ReadAllText(trafficPath)!=expectedPercentTraffic,"shared values and new motorcycle adjustments did not autosave");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedSharedTraffic)),
                "legacy fixtures, revised shared values and new percent tokens must survive autosave together");

            BikeSlider(bikeEmergency).Value=-75;Dispatcher.UIThread.RunJobs();
            Check(Find<TextBlock>("MotorcycleBrakingWarning").IsEffectivelyVisible,
                "a motorcycle braking conflict must explain the shared-profile fallback");
            CheckBikeValues(bikeAcceleration,2,2,"m/s²");
            string expectedFallbackTraffic=expectedSharedTraffic.Replace("$MOTORCYCLE_EMERGENCY_BRAKING +0%","$MOTORCYCLE_EMERGENCY_BRAKING -75%");
            WaitFor(()=>File.ReadAllText(trafficPath)!=expectedSharedTraffic,"the motorcycle fallback adjustment did not autosave");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedFallbackTraffic)),
                "the fallback preview must preserve the requested adjustment and other authored values");

            BikeSlider(bikeEmergency).Value=0;Dispatcher.UIThread.RunJobs();
            Check(!Find<TextBlock>("MotorcycleBrakingWarning").IsEffectivelyVisible,
                "restoring valid braking must clear the fallback warning");
            CheckBikeValues(bikeAcceleration,2,2.2,"m/s²");
            BikeSlider(bikeAcceleration).Value=0;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikeAcceleration,2,2,"m/s²");
            Click("Toggle"+trafficEditorName);
            Click("SettingsBack");
            string expectedInheritedTraffic=expectedSharedTraffic.Replace("$MOTORCYCLE_ACCELERATION +10%\r\n","");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(TrafficBytes(expectedInheritedTraffic))&&Find<Border>(playerName)!=null,
                "returning to 0% must remove the edited override, restore the authored +0%, and preserve everything else");
            window.Navigate("infra_traffic");Dispatcher.UIThread.RunJobs();
            Click("Toggle"+trafficEditorName);
            BikeSlider(bikePoliteness).Value=30;Dispatcher.UIThread.RunJobs();
            CheckBikeValues(bikePoliteness,0,0,"");
            WaitFor(()=>File.ReadAllText(trafficPath).Contains("$MOTORCYCLE_POLITENESS +30%"),"a zero baseline must still save a chosen percentage");
            Check(BikeSlider(bikeAcceleration).Value==0&&BikeSlider(bikeFollowing).Value==25&&BikeSlider(bikeRatio).Value==10,
                "independent motorcycle adjustments must survive reopening the Traffic menu");
            BikeSlider(bikeAcceleration).Value=20;
            File.AppendAllText(trafficPath,"# external edit\r\n");byte[] external=File.ReadAllBytes(trafficPath);
            Click("SettingsBack");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(external)&&Find<TextBlock>("AdvancedSettingsError").IsEffectivelyVisible,
                "a conflicting motorcycle autosave must preserve the external bytes and report the conflict");
            Choose(window.OwnedWindows.Single(w=>w.Title=="Unsaved changes"),"Discard changes");
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            Find<Slider>("Traffic_STUCK_WARNING_SECONDS").Value=220;
            Find<TextBox>("BorderConnectionCapacityMw").Text="40";
            File.AppendAllText(trafficPath,"# Infrastructure external edit\r\n");
            byte[] externalTrafficBytes=File.ReadAllBytes(trafficPath);
            Click("Toggle"+playerName);
            Click("SettingsBack");
            Choose(window.OwnedWindows.Single(w=>w.Title=="Unsaved changes"),"Keep editing");
            Check(File.ReadAllBytes(trafficPath).SequenceEqual(externalTrafficBytes)&&
                Find<TextBlock>("InfrastructureTrafficSettingsError").IsEffectivelyVisible,
                "Infrastructure must preserve outside traffic edits and surface the conflict while collapsed");
            Check(File.ReadAllText(infrastructurePath)==CurrentSettingsText.Set(savedInfrastructure,"border_connection_capacity_mw","40"),
                "a traffic.ini conflict blocked an independent settings.ini edit");
            Click("SettingsBack");
            Choose(window.OwnedWindows.Single(w=>w.Title=="Unsaved changes"),"Discard changes");
            window.Navigate("infrastructure");Click("OpenInfrastructureTools");Render("tools");string before=File.ReadAllText(toolPath);
            CheckCommands(window);
            window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            var customize=window.OwnedWindows.Single(w=>w.Title=="Customize tool");
            CheckCommands(customize);
            Check(customize.GetVisualDescendants().OfType<ComboBox>().All(c=>c.SelectedItem!=null),"customize choices not selected");
            using(var modalShot=new RenderTargetBitmap(new PixelSize(560,550),new Vector(96,96))){modalShot.Render(customize);modalShot.Save(Path.Combine(output,"customize-tool.png"));}
            var toolName=customize.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="ToolDisplayName");
            toolName.Text="Invalid \"name";Dispatcher.UIThread.RunJobs();
            Choose(customize,"Back");
            Choose(customize.OwnedWindows.Single(w=>w.Title=="Unsaved changes"),"Keep editing");
            Check(File.ReadAllText(toolPath)==before&&toolName.Text=="Invalid \"name","invalid tool edit was discarded or saved");
            toolName.Text="Custom lane tool";Dispatcher.UIThread.RunJobs();
            WaitFor(()=>new ToolSettingsDraft(File.ReadAllText(toolPath)).Tools[0].Read("NAME_STR")=="Custom lane tool","tool customization did not autosave while open");
            Choose(customize,"Back");
            var custom=window.GetVisualDescendants().OfType<ToggleSwitch>().First(t=>t.Name!="NativeOneWayTool");
            custom.IsChecked=false;Click("SettingsBack");
            Check(!new ToolSettingsDraft(File.ReadAllText(toolPath)).Tools[0].Enabled,"tool disable not saved by Back");
            window.Navigate("infra_tools");Dispatcher.UIThread.RunJobs();window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();Check(!window.OwnedWindows.Any(),"unchanged tool page is dirty");
            if(!Find<StackPanel>(playerName+"Body").IsEffectivelyVisible)Click("Toggle"+playerName);
            Find<CheckBox>("TrafficOverlay").IsChecked=true;
            Dispatcher.UIThread.RunJobs();
            Check(Find<Button>(routeDiagnosticsName).IsEffectivelyVisible,"enabling the overlay must reveal Route diagnostics");
            Click(routeDiagnosticsName);
            Check(Find<Slider>("CurrentSetting_ROUTE_DEBUG_RADIUS").Value==300,"Route diagnostics must open the installed overlay settings");
            Check(CurrentSettingsText.Read(File.ReadAllText(infrastructurePath),"traffic_overlay")=="1",
                "opening Route diagnostics must flush the player switch");
            Click("SettingsBack");
            Check(Find<Button>(routeDiagnosticsName).IsEffectivelyVisible&&
                File.ReadAllBytes(routeDebugPath).SequenceEqual(TrafficBytes(initialRouteDebug)),
                "Route diagnostics Back must return to the Player shortcut and preserve an untouched file");
            window.Navigate("home");Dispatcher.UIThread.RunJobs();
            string duplicateTutorials = File.ReadAllText(infrastructurePath).Replace("hints=0", "hints=off", StringComparison.Ordinal)
                + "\r\nTUTORIALS=on\r\n";
            File.WriteAllBytes(infrastructurePath, TrafficBytes(duplicateTutorials));
            window.Navigate("infrastructure");Dispatcher.UIThread.RunJobs();
            var duplicateTutorialsControl = Find<CheckBox>("InfrastructureTutorials");
            var independentHints = Find<CheckBox>("InfrastructureHints");
            Check(duplicateTutorialsControl.IsChecked == true && !duplicateTutorialsControl.IsEnabled &&
                independentHints.IsEnabled && independentHints.IsChecked == false,
                "duplicate tutorials must show the native fallback and leave hints editable");
            independentHints.IsChecked = true;
            WaitFor(() => File.ReadAllText(infrastructurePath) == duplicateTutorials.Replace("hints=off", "hints=1", StringComparison.Ordinal),
                "changing a legacy hint value must autosave a numeric value");
            independentHints.IsChecked = false;
            Click("SettingsBack");
            Check(File.ReadAllBytes(infrastructurePath).SequenceEqual(TrafficBytes(
                duplicateTutorials.Replace("hints=off", "hints=0", StringComparison.Ordinal))),
                "returning to off must keep numeric formatting and preserve duplicate tutorials, unrelated settings and the BOM");
            CurrentComponentSettingsTests.RunPages(window,root,output);
            if (Program.Argument(args,"--catalogue-root") is string catalogueRoot) {
                window.Navigate("home");Dispatcher.UIThread.RunJobs();
                byte[] installedTraffic=File.ReadAllBytes(Path.Combine(catalogueRoot,"config/infrastructure/traffic.ini"));
                File.WriteAllBytes(trafficPath,installedTraffic);
                window.Navigate("infra_traffic");Dispatcher.UIThread.RunJobs();
                BikeSlider(bikePoliteness).GetVisualAncestors().OfType<Border>().First().BringIntoView();
                Render("traffic-motorcycles-installed-values");
                Click("SettingsBack");
                Check(installedTraffic.SequenceEqual(File.ReadAllBytes(trafficPath)),"opening the installed motorcycle values must preserve every original byte");
            }
            window.Close();
            InfrastructureDefinitionTests.RunUi(output);
            Console.WriteLine("PASS: settings autosave while open, Back flush, validation, keep/discard, outside edits and BOM preservation. No live INIs written.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
