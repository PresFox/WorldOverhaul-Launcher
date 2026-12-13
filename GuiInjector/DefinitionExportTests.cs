using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Opt-in installed-content round trip: actual controls and Save handlers, with
// every write confined to a fresh fixture. The native companion reads cases.tsv.
internal static class DefinitionExportTests
{
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    private sealed record Result(string Case,string Family,string Source,bool Passed,string Detail);
    internal static int Run(string[] args)
    {
        try { return Execute(args); }
        catch(Exception e) { Console.Error.WriteLine(e);return 1; }
    }
    private static int Execute(string[] args)
    {
        string runtime=Path.GetFullPath(Program.Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));
        string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new output directory; previous test evidence is preserved.");
        if(output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Test output must be outside the runtime directory.");
        string liveConfig=Path.Combine(runtime,"config/infrastructure");
        var liveBefore=Hashes(liveConfig);
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"live-before.json"),JsonSerializer.Serialize(liveBefore));
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul"),root=Path.Combine(copyRuntime,"config/infrastructure");
        CopyTree(liveConfig,root,p=>!p.EndsWith(".bak",StringComparison.OrdinalIgnoreCase));
        CopyTree(Path.Combine(runtime,"vfx/infrastructure/surfaces"),Path.Combine(copyRuntime,"vfx/infrastructure/surfaces"));
        CopyTree(Path.Combine(runtime,"vfx/infrastructure/content"),Path.Combine(copyRuntime,"vfx/infrastructure/content"));
        CopyTree(Path.Combine(runtime,"vfx/infrastructure/icon_overlays"),Path.Combine(copyRuntime,"vfx/infrastructure/icon_overlays"));
        CopyTree(Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet/resources"),Path.Combine(game,"media_soviet/resources"),p=>p.EndsWith(".png",StringComparison.OrdinalIgnoreCase));
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        var results=new List<Result>();var manifest=new List<string>();
        var window=new MainWindow(game){ReviewDefinitionExports=true};window.Show();Pump();
        var sources=InfrastructureDefinitions.Families.SelectMany(f=>InfrastructureDefinitions.Read(root,f.Id).Select(d=>(Family:f.Id,Definition:d))).ToArray();
        int sequence=0;
        T Find<T>(string name) where T:Control=>RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
        void SetText(string name,string value){Find<TextBox>(name).Text=value;Pump();}
        void Select(string name,int index){
            var combo=RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<ComboBox>().SingleOrDefault(c=>c.Name==name);
            if(combo!=null)combo.SelectedIndex=index;
            else {
                int option=name.StartsWith("LaneSpecial",StringComparison.Ordinal)?index-1:index;
                var group=Find<Grid>(name);
                var button=option<0?group.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>().SingleOrDefault(b=>b.IsChecked==true):group.Children.OfType<Button>().Single(b=>b.Name==name+"Option"+option);
                button?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Pump();
        }
        void Toggle(string name,bool value){Find<CheckBox>(name).IsChecked=value;Pump();}
        RoadLayoutDraft Layout()=>RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<RoadLayoutEditor>().Single().Model;
        void AddLane(){Click(window,"+ Add lane");Click(RoadEditorWindowTests.EditorHost(window).OwnedWindows.Single(),"Add lane");}
        void Cleanup() {
            var editor=RoadEditorWindowTests.EditorHost(window);
            if(editor.Name=="RoadDefinitionEditor"){editor.Close();Pump();}
            else if(editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Content?.ToString()=="Cancel"))Click(window,"Cancel");
            if(RoadEditorWindowTests.OwnedWindows(window).FirstOrDefault(w=>w.Title=="Unsaved changes") is {} prompt)Click(prompt,"Discard changes");Pump();
        }
        void Test((string Family,InfrastructureDefinition Definition) item,string scenario,Action<Dictionary<string,string>> edit,bool save=true,bool reject=false)
        {
            string id=$"{++sequence:D3}-{scenario}",file=item.Definition.Path;
            string review=Path.Combine(Path.GetDirectoryName(file)!,Path.GetFileNameWithoutExtension(file)+"_injector.bak");
            var expected=new Dictionary<string,string>();
            var before=Hashes(Path.GetDirectoryName(file)!);
            try {
                Task<bool> completion=window.EditInfrastructure(root,item.Family,item.Definition);Pump();
                Check(!completion.IsCompleted,"Editor failed to open");
                edit(expected);Pump();
                Check(Equal(before,Hashes(Path.GetDirectoryName(file)!)),"An edit wrote files before Save");
                if(!save) {
                    if(item.Family=="roads"){RoadEditorWindowTests.EditorHost(window).Close();Pump();}else Click(window,"Cancel");
                    if(scenario is "cancel-clean" or "cancel-reverted" or "read-only-open")Check(!RoadEditorWindowTests.OwnedWindows(window).Any(),"Unchanged definition triggered unsaved warning");
                    else {Check(RoadEditorWindowTests.OwnedWindows(window).Count(w=>w.Title=="Unsaved changes")==1,"Missing unsaved-changes warning");Click(RoadEditorWindowTests.OwnedWindows(window).Single(w=>w.Title=="Unsaved changes"),"Discard changes");}
                    Check(completion.IsCompletedSuccessfully&&!completion.Result,"Cancel did not finish without saving");
                    Check(Equal(before,Hashes(Path.GetDirectoryName(file)!)),"Cancel wrote files");
                } else {
                    Click(window,"Save");
                    if(reject) {
                        Check(!completion.IsCompleted,"Invalid input was saved");
                        Check(!string.IsNullOrEmpty(Find<TextBlock>("DefinitionEditorError").Text),"Save failed without an explanation");
                        Check(Equal(before,Hashes(Path.GetDirectoryName(file)!)),"Rejected save wrote files");
                    } else {
                        Check(completion.IsCompletedSuccessfully&&completion.Result,"Save failed: "+RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(c=>c.Name=="DefinitionEditorError")?.Text);
                        Check(File.Exists(review),"Save produced no review export");
                        Check(File.ReadAllText(file)==item.Definition.Original,"Save changed the source INI");
                        string saved=File.ReadAllText(review),folder=Path.GetDirectoryName(file)!;
                        if(item.Family=="electricity") {
                            var draft=new DefinitionDraft(root,item.Family,item.Definition);
                            string expectedRecipe=draft.Text;
                            if(ElectricityConstruction.UsesPylon(draft)) {
                                expected.Remove("PHASES_UNCHANGED");
                                if(expected.TryGetValue("PILLAR_DISTANCE",out var spacing))draft.Set("PILLAR_DISTANCE",spacing);
                                expectedRecipe=draft.PreviewText();
                            }
                            static IEnumerable<(string,string)> Rows(string text)=>InfrastructureDefinitions.Directives(text)
                                .Where(row=>row.Key is "$PHASE" or "$COST_RESOURCE" or "$SHOW" or "$AMOUNT_BASIS");
                            Check(Rows(expectedRecipe).SequenceEqual(Rows(saved)),"Saved electricity recipe differs from expected.");
                            if(expected.TryGetValue("COST_BUILD_MODIFY",out var modifier))
                                Check(InfrastructureEdit.Modifier(saved)==decimal.Parse(modifier,Invariant),"Wrong electricity modifier.");
                        }
                        if(expected.TryGetValue("ICON_SIZE",out var iconSize)) {
                            using var icon=SkiaSharp.SKBitmap.Decode(Path.Combine(folder,InfrastructureEdit.Value(saved,"ICON")!));
                            Check(icon!=null&&icon.Width==int.Parse(iconSize)&&icon.Height==int.Parse(iconSize),"Generated icon dimensions differ from 96 × 96");
                        }
                        if(expected.TryGetValue("PRIMARY_WIDTH",out var primaryWidth)) {
                            double width=double.Parse(primaryWidth,Invariant);
                            var actual=NmfDimensions.Read(Path.Combine(folder,InfrastructureEdit.Value(saved,"PRIMARY_MODEL")!));
                            Check(Math.Abs(actual.Width-width)<.0001,"Exported primary width differs from requested width");
                            if(scenario=="bridge-resize") {
                                double factor=width/NmfDimensions.Read(Path.Combine(folder,InfrastructureEdit.Value(item.Definition.Original,"PRIMARY_MODEL")!)).Width;
                                foreach(string token in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"}) {
                                    string? original=InfrastructureEdit.Value(item.Definition.Original,token);if(original==null)continue;
                                    var beforeSize=NmfDimensions.Read(Path.Combine(folder,original));var afterSize=NmfDimensions.Read(Path.Combine(folder,InfrastructureEdit.Value(saved,token)!));
                                    Check(Math.Abs(afterSize.Width-beforeSize.Width*factor)<.0001&&afterSize.Height==beforeSize.Height&&afterSize.Length==beforeSize.Length,"Bridge sections did not use the same X scale");
                                }
                            }
                        }
                        string export=Path.Combine(Path.GetDirectoryName(file)!,Path.GetFileNameWithoutExtension(file)+"_"+id+".ini.bak");
                        File.Copy(review,export,false);
                        foreach(var entry in expected)Check(!entry.Key.Contains('\t')&&!entry.Value.Any(c=>c=='\t'||c=='\r'||c=='\n'),"Invalid manifest value");
                        manifest.Add(string.Join('\t',new[]{id,file,export}.Concat(expected.Select(p=>p.Key+"="+p.Value))));
                    }
                }
                results.Add(new(id,item.Family,Path.GetRelativePath(root,file),true,reject?"Invalid save blocked":save?"Saved through editor controls":"Cancelled without writes"));
            } catch(Exception e) {results.Add(new(id,item.Family,Path.GetRelativePath(root,file),false,e.Message));Console.WriteLine("FAIL "+id+" "+file+": "+e.Message);}
            finally {Cleanup();File.WriteAllLines(Path.Combine(output,"cases.tsv"),manifest,new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        }
        try {
            if(args.Contains("--electricity-only")) {
                foreach(var item in sources.Where(s=>s.Family=="electricity")) {
                    Test(item,"electricity",expected=>{
                        var draft=new DefinitionDraft(root,item.Family,item.Definition);
                        bool pylon=ElectricityConstruction.UsesPylon(draft);
                        if(pylon)SetText("PILLAR_DISTANCE",expected["PILLAR_DISTANCE"]="75");
                        else expected["PHASES_UNCHANGED"]="1";
                        Find<TabControl>("ElectricityDefinitionTabs").SelectedIndex=1;Pump();
                        Find<Slider>("CostModifier").Value=150;Pump();expected["COST_BUILD_MODIFY"]="1.5";
                        if(!pylon)return;
                        var resources=InfrastructureDefinitions.Directives(ElectricityConstruction.Recipe(draft,perPylon:true))
                            .Where(row=>row.Key=="$COST_RESOURCE").Select(row=>row.Value.Split(' ')).ToArray();
                        decimal first=decimal.Parse(resources[0][1],Invariant);
                        var amount=Find<NumericUpDown>("BaseCost0_0");
                        Check(amount.Value==first,"Expected the amount for one pylon.");
                        amount.Value=22m;amount.RaiseEvent(new RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));Pump();
                        Click(window,"Reset changes");
                        Check(Find<NumericUpDown>("BaseCost0_0").Value==first,"Pylon reset failed.");
                        Find<Slider>("CostModifier").Value=150;Pump();
                        if(draft.Get("INTERNAL_NAME")=="eletric_low2") {
                            // Verify the visible 1 m row, including quantities below the ordinary 0.01 display precision.
                            var totals=Find<StackPanel>("EraConstructionCosts");
                            var timeout=System.Diagnostics.Stopwatch.StartNew();
                            while(totals.Children.Count==0&&timeout.Elapsed.TotalSeconds<35){Thread.Sleep(10);Pump();}
                            var cells=totals.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text).ToArray();
                            foreach(var resource in resources) {
                                decimal rate=decimal.Parse(resource[1],Invariant)*1.5m/75;
                                Check(cells.Any(cell=>decimal.TryParse(cell,out var value)&&Math.Abs(value-rate)<0.0000001m),
                                    "Missing per-metre total for "+resource[0]+". Displayed "+string.Join(" | ",cells));
                            }
                        }
                    });
                }
                Check(results.Count>0,"No electricity definitions found.");
                Console.WriteLine($"Electricity editor exports: {results.Count} cases, {results.Count(r=>!r.Passed)} failures.");
                return results.Any(r=>!r.Passed)?1:0;
            }
            if(args.Contains("--read-only-editors")) {
                var fixtureBefore=Hashes(root);int warnings=0;
                foreach(var item in sources) {
                    string[] optionalWarnings=[];
                    Test(item,"read-only-open",_=>{
                        var messages=window.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text??"").ToArray();
                        optionalWarnings=messages.Where(t=>t.Contains("Width editing unavailable",StringComparison.OrdinalIgnoreCase)).ToArray();
                        var errors=messages.Where(t=>t.Contains("editor unavailable",StringComparison.OrdinalIgnoreCase)
                                ||t.Contains("Catalogue selection unavailable",StringComparison.OrdinalIgnoreCase)).ToArray();
                        Check(errors.Length==0,string.Join(" | ",errors));
                        Check(string.IsNullOrEmpty(Find<TextBlock>("DefinitionEditorError").Text),"Editor reported an error on opening");
                    },save:false);
                    if(optionalWarnings.Length>0) {
                        warnings+=optionalWarnings.Length;
                        results[^1]=results[^1] with {Detail=results[^1].Detail+"; optional control warnings: "+string.Join(" | ",optionalWarnings)};
                        File.WriteAllText(Path.Combine(output,"ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
                    }
                    if(results.Count%20==0)Console.WriteLine($"Read-only editor progress: {results.Count}/{sources.Length}; {results.Count(r=>!r.Passed)} failures");
                }
                Check(Equal(fixtureBefore,Hashes(root)),"Read-only editor opening changed fixture definitions or assets");
                Console.WriteLine($"Read-only editors: {sources.Length} definitions, {results.Count(r=>!r.Passed)} failures, {warnings} optional control warnings. Definition files and assets preserved.");
                return results.Any(r=>!r.Passed)?1:0;
            }
            if(!args.Contains("--extended-only")) {
            foreach(var item in sources) {
                Test(item,"unchanged",e=>{e["NAME_STR"]=item.Definition.Name;e["PHASES_UNCHANGED"]="1";});
                Test(item,"basic",e=>{
                    e["NAME_STR"]=item.Definition.Name+" [editor test]";SetText("DefinitionName",e["NAME_STR"]);
                    var draft=new DefinitionDraft(root,item.Family,item.Definition);
                    string? key=DefinitionDraft.Scalars.FirstOrDefault(k=>draft.IsBasic(k)&&draft.Get(k)!=null);
                    if(key!=null){double value=double.Parse(draft.Get(key)!,Invariant);e[key]=(value>0?value*1.1:0.25).ToString("0.######",Invariant);SetText(key,e[key]);}
                    int percent=(sequence%3) switch {0=>10,1=>100,_=>200};Find<Slider>("CostModifier").Value=percent;Pump();e["COST_BUILD_MODIFY"]=(percent/100m).ToString(Invariant);e["PHASES_UNCHANGED"]="1";
                });
                if(sequence%20==0)Console.WriteLine($"UI progress: {results.Count} cases; {results.Count(r=>!r.Passed)} failures");
            }
            var rail=sources.First(x=>x.Family=="rails"&&InfrastructureEdit.Value(x.Definition.Original,"POWER_MODE")=="NONE"&&InfrastructureEdit.Value(x.Definition.Original,"RAIL_CLASS")=="CONVENTIONAL_CONCRETE");
            Test(rail,"rail-power-1",e=>{Select("Electrification",1);e["POWER_MODE"]="OVERHEAD";e["SUBCATEGORY"]="ELECTRIC";e["PHASE_PRESENT"]="SOVIET_CONSTRUCTION_WIRE_LAYING";});
            var tunnel=sources.First(x=>x.Family=="rails"&&InfrastructureEdit.Value(x.Definition.Original,"FORM")=="TUNNEL"&&InfrastructureEdit.Value(x.Definition.Original,"POWER_MODE")=="NONE");
            Test(tunnel,"rail-power-2",e=>{Select("Electrification",2);e["POWER_MODE"]="INTEGRATED";e["SUBCATEGORY"]="ELECTRIC";});
            var electricRail=sources.First(x=>x.Family=="rails"&&InfrastructureEdit.Value(x.Definition.Original,"POWER_MODE")=="OVERHEAD");
            Test(electricRail,"rail-power-off",e=>{Select("Electrification",0);e["POWER_MODE"]="NONE";e["SUBCATEGORY"]="FUEL";e["PHASE_ABSENT"]="SOVIET_CONSTRUCTION_WIRE_LAYING";});
            Test(rail,"class-and-categories",e=>{
                foreach(string name in new[]{"Category","Subcategory","Railclass"}){var combo=Find<ComboBox>(name);Select(name,(combo.SelectedIndex+1)%combo.ItemCount);e[name.ToUpperInvariant()]=combo.SelectedItem!.ToString()!;}
            });
            var pipe=sources.First(x=>x.Family=="pipes");
            Test(pipe,"pipe-network",e=>{int selected=Find<ComboBox>("Networkkind").SelectedIndex==0?1:0;Select("Networkkind",selected);e["NETWORK_KIND"]=selected==1?"SEWAGE":"WATER";});
            var fence=sources.First(x=>x.Family=="fences");
            Test(fence,"fence-geometry",e=>{e["CENTERLINE_SAMPLE_SPACING"]="1.25";e["VERTICAL_OFFSET"]="-0.25";foreach(var pair in e)SetText(pair.Key,pair.Value);});
            Test(fence,"invalid-fence-radii",_=>SetText("INITIAL_CURVE_RADIUS","0.001"),reject:true);
            var railBridge=sources.First(x=>x.Family=="rail_bridges"&&InfrastructureEdit.Value(x.Definition.Original,"PILLAR_DISTANCE")!=null);
            Test(railBridge,"pillar-distance",e=>{e["PILLAR_DISTANCE"]="33";SetText("PILLAR_DISTANCE","33");e["PHASES_UNCHANGED"]="1";});
            foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
                var item=sources.First(x=>x.Family==family&&x.Definition.Error==null);
                Test(item,"surface-lights-icon",e=>{
                    var surfaces=Find<ComboBox>("LaneSurface0");Select("LaneSurface0",(surfaces.SelectedIndex+1)%surfaces.ItemCount);
                    if(family=="footpaths"){Select("FootpathLights",1);e["LIGHT_COUNT"]="1";e["LAMP_RADIUS"]="3";e["LANE_COUNT"]="1";}
                    else {Toggle("LightsLEFT",true);Toggle("LightsCENTER",true);Toggle("LightsRIGHT",true);e["LIGHT_COUNT"]="3";Select("OutsideLines",2);Select("LaneLines",1);}
                    if(family=="road_bridges")Click(window,"Resize bridge to fit");
                    Click(window,"Generate icon");e["ICON_SIZE"]="96";
                });
                Test(item,"cancel-clean",_=>{},save:false);
                Test(item,"cancel-dirty",_=>SetText("DefinitionName","Discard this edit"),save:false);
            }
            var road=sources.First(x=>x.Family=="roads");
            foreach(int special in new[]{1,2})Test(road,"road-special-"+special,e=>{
                AddLane();int index=Layout().Lanes.Count-1;
                Select("LaneSpecial"+index,special);Select("LaneDirection"+index,1);
                e["LANE_KIND_"+index]=special==1?"LANE_SPECIAL_TRAM":"LANE_SPECIAL_TROLLEY";e["LANE_WIDTH_"+index]="4.6";e["LANE_DIRECTION_"+index]="B_TO_A";
                Toggle("LanePedestrians"+index,true);e["LANE_SUPPORT_"+index]="PEDESTRIANS";
            });
            for(int bits=0;bits<4;bits++) {
                int mask=bits;Test(road,"divider-"+mask,e=>{
                    AddLane();int index=Layout().Lanes.Count-1;Toggle("LaneVehicles"+index,false);
                    Toggle("DividerJunctions"+index,(mask&1)!=0);Toggle("PedestrianCrossings",(mask&2)!=0);
                    e["LANE_CROSSING_"+index]=new[]{"NONE","ROAD_VEHICLES","PEDESTRIANS","ALL"}[mask];
                });
            }
            var bridge=sources.First(x=>x.Family=="road_bridges");
            Test(bridge,"bridge-resize",e=>{
                double target=Layout().RequiredBridgeWidth*1.2;Find<NumericUpDown>("BridgeWidth").Value=(decimal)target;Pump();e["PRIMARY_WIDTH"]=target.ToString("0.######",Invariant);
            });
            for(int index=1;index<=9;index++){int selected=index;Test(bridge,"bridge-type-"+index,e=>{Select("BridgeType",selected);Click(window,"Resize bridge to fit");e["PRIMARY_WIDTH"]=Layout().RequiredBridgeWidth.ToString("0.######",Invariant);});}
            foreach(string invalid in new[]{"-1","0","NaN","Infinity","abc"})Test(rail,"invalid-speed-"+sequence,_=>SetText("MAX_SPEED",invalid),reject:true);
            Test(rail,"invalid-name",_=>SetText("DefinitionName","bad\"name"),reject:true);
            Test(bridge,"invalid-bridge-width",_=>{Find<NumericUpDown>("BridgeWidth").Value=.01m;Pump();},reject:true);
            Test(rail,"cancel-reverted",_=>{SetText("DefinitionName","Temporary");SetText("DefinitionName",rail.Definition.Name);},save:false);
            }
            foreach(var family in InfrastructureDefinitions.Families) {
                var item=sources.First(x=>x.Family==family.Id);
                foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"}) {
                    var options=sources.Where(x=>x.Family==family.Id).SelectMany(x=>InfrastructureDefinitions.Directives(x.Definition.Original)).Where(d=>d.Key.StartsWith("$"+prefix)).Select(d=>d.Key[1..]).Distinct().Order().ToArray();
                    string current=new DefinitionDraft(root,item.Family,item.Definition).Flag(prefix);
                    foreach(string option in options.Where(o=>o!=current)) {
                        int index=Array.IndexOf(options,option);
                        Test(item,"classification-"+option,e=>{Select(prefix=="CATEGORY_"?"Category":"Subcategory",index);e[prefix.TrimEnd('_')]=option[prefix.Length..];});
                    }
                }
            }
            var sampleRail=sources.First(x=>x.Family=="rails"&&InfrastructureEdit.Value(x.Definition.Original,"RAIL_CLASS")=="CONVENTIONAL_CONCRETE");
            var classes=InfrastructureDefinitions.Directives(File.ReadAllText(Path.Combine(root,"rails/profiles/rail_classes.ini"))).Where(d=>d.Key=="$RAIL_CLASS_PROFILE").Select(d=>d.Value).ToArray();
            foreach(string railClass in classes.Where(c=>c!="CONVENTIONAL_CONCRETE"))Test(sampleRail,"rail-class-"+railClass,e=>{Select("Railclass",Array.IndexOf(classes,railClass));e["RAILCLASS"]=railClass;});
            for(int step=1;step<=20;step++) {
                int percent=step*10;Test(sampleRail,"modifier-"+percent,e=>{Find<Slider>("CostModifier").Value=percent;Pump();e["COST_BUILD_MODIFY"]=(percent/100m).ToString(Invariant);e["PHASES_UNCHANGED"]="1";});
            }
            var sewage=sources.First(x=>x.Family=="pipes"&&InfrastructureEdit.Value(x.Definition.Original,"NETWORK_KIND")=="SEWAGE");
            Test(sewage,"sewage-to-water",e=>{Select("Networkkind",0);e["NETWORK_KIND"]="WATER";});
        } finally {
            Cleanup();window.Close();
            bool preserved=Equal(liveBefore,Hashes(liveConfig));
            File.WriteAllText(Path.Combine(output,"preservation.json"),JsonSerializer.Serialize(new{Preserved=preserved,Files=liveBefore.Count,OriginalBackups=liveBefore.Keys.Count(p=>p.EndsWith("_original.bak",StringComparison.OrdinalIgnoreCase))}));
            Check(preserved,"Live files changed during the test run");
        }
        Console.WriteLine($"UI exports: {sources.Length} definitions, {results.Count} cases, {manifest.Count} saved exports, {results.Count(r=>!r.Passed)} failures. Live files preserved.");
        return results.Any(r=>!r.Passed)?1:0;
    }
    private static void Pump()=>Dispatcher.UIThread.RunJobs();
    private static void Click(Control owner,string text) {if(owner is MainWindow main)owner=RoadEditorWindowTests.EditorHost(main);owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    private static void Check(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
    private static Dictionary<string,string> Hashes(string root)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(root,p),p=>{using var stream=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(stream));});
    private static bool Equal(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.TryGetValue(p.Key,out var value)&&p.Value==value);
    private static void CopyTree(string source,string destination,Func<string,bool>? filter=null) {
        if(!Directory.Exists(source))return;
        foreach(string file in Directory.EnumerateFiles(source,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})) {
            if(filter!=null&&!filter(file))continue;string target=Path.Combine(destination,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,false);
        }
    }
}
