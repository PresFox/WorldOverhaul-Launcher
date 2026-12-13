using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class InfrastructureEditTests
{
    private const string Sample="# Keep\r\n$INTERNAL_NAME example\r\n$NAME_STR \"Example\" # name note\r\n$CAPACITY_MW 42\r\n$PILLAR_DISTANCE 20\r\n$ELECTRICITY_MODEL overhead_pylon_1\r\n$CATEGORY_ELECTRICITY_LOW_VOLTAGE\r\n$SUBCATEGORY_OVERHEAD\r\n$ICON icon.png\r\n#$DISABLED\r\n$MAINTYPE 4\r\n$SUBTYPE 10\r\n$PHASE SOVIET_CONSTRUCTION_WIRE_LAYING\r\n$COST_RESOURCE workers 2\r\n$COST_RESOURCE steel 0.5\r\n";
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    private static void Reject(Action action){try{action();}catch(IOException){return;}throw new Exception("Invalid edit accepted");}
    internal static void Run(string folder)
    {
        ElectricityConstructionTests.Run();
        string added=ConstructionResourceEdits.Add(Sample,0,"rawgravel",.75m);
        Check(added.Contains("$COST_RESOURCE rawgravel 0.75")&&Sample.Contains("$COST_RESOURCE steel 0.5"),"Raw stone addition failed");
        Check(ConstructionResourceEdits.Preserve(added,Sample)==added,"Layout recalculation lost resource addition");
        Check(ConstructionResourceEdits.Preserve(added,added)==added,"Resource addition duplicated");
        Reject(()=>ConstructionResourceEdits.Add(added,0,"rawgravel",1));
        Reject(()=>ConstructionResourceEdits.Add(Sample,0,"raw gravel",1));
        Reject(()=>ConstructionResourceEdits.Add(Sample,0,"rawgravel",0));
        string runtime=Path.Combine(folder,"edit-fixture"),root=Path.Combine(runtime,"config/infrastructure");
        string catalogue=Directory.CreateDirectory(Path.Combine(runtime,"vfx/infrastructure/content/electricity")).FullName;
        File.WriteAllText(Path.Combine(catalogue,"electricity.json"),"""
            {"eraSupported":0,"electricity":[{"id":1,"internal_name":"pylon","asset_directory":"overhead_pylon_1","category":"overhead","models":{"pylon":"one.nmf"},
             "construction_phases":[{"phase":"SOVIET_CONSTRUCTION_WIRE_LAYING","cost":{"workers":40,"steel":10}}]}]}
            """);
        string file=Path.Combine(root,"electricity/definition.ini");Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,Sample,new System.Text.UTF8Encoding(true));
        var definition=InfrastructureDefinitions.Parse(file,Sample,"electricity")!;
        Check(InfrastructureEdit.Modifier(Sample)==1,"Absent cost does not default to 100%");
        Check(InfrastructureEdit.Costs(Sample,1.5m).Contains("workers: 3")&&InfrastructureEdit.Costs(Sample,1.5m).Contains("steel: 0.75"),"Cost preview wrong");
        Check(InfrastructureEdit.Costs(Sample,.1m).Contains("workers: 0.2")&&InfrastructureEdit.Costs(Sample,2m).Contains("workers: 4"),"Cost bounds wrong");
        InfrastructureEdit.SaveReview(root,definition,"electricity","New name",new Dictionary<string,string>{{"CAPACITY_MW","84"}},1.5m,null);
        string review=Path.Combine(Path.GetDirectoryName(file)!,"definition_injector.bak");
        string saved=File.ReadAllText(review);
        Check(File.ReadAllText(file)==Sample,"Review export changed source");
        Check(saved==Sample.Replace("\"Example\"","\"New name\"").Replace("$CAPACITY_MW 42","$CAPACITY_MW 84").Replace("$COST_RESOURCE workers 2","$AMOUNT_BASIS SEGMENT_LENGTH\r\n$COST_RESOURCE workers 2")+"$COST_BUILD_MODIFY 1.5\r\n","Editor changed unrelated lines");
        Check(File.ReadAllBytes(review)[0]==239,"BOM lost");
        File.AppendAllText(file,"# external edit");
        Reject(()=>InfrastructureEdit.SaveReview(root,definition,"electricity","Stale",new Dictionary<string,string>(),1m,null));
        Reject(()=>InfrastructureEdit.Compose(definition,"electricity","Bad\nname",new Dictionary<string,string>(),1m));
        foreach(var value in new[]{"NaN","-1","0","1e50"})Reject(()=>InfrastructureEdit.Compose(definition,"electricity","Name",new Dictionary<string,string>{{"CAPACITY_MW",value}},1m));
        Reject(()=>InfrastructureEdit.Compose(definition,"electricity","Name",new Dictionary<string,string>(),1.05m));
        Reject(()=>InfrastructureEdit.Modifier(Sample+"$COST_BUILD_MODIFY 5\n"));
        Check(InfrastructureEdit.Modifier(saved)==1.5m,"Saved modifier not restored");
        string legacy=Sample+"$BUILD_COST_MODIFY 1.5 # Keep cost note\r\n";
        Check(InfrastructureEdit.Modifier(legacy)==1.5m,"legacy launcher modifier not read");
        Check(InfrastructureEdit.WithModifier(legacy,1.5m)==legacy.Replace("$BUILD_COST_MODIFY","$COST_BUILD_MODIFY"),"modifier migration changed resources or comments");
        string both=legacy+"$COST_BUILD_MODIFY 0.7\r\n";
        Check(InfrastructureEdit.Modifier(both)==.7m,"runtime token must take precedence");
        string migrated=InfrastructureEdit.WithModifier(both,.7m);
        Check(!migrated.Contains("$BUILD_COST_MODIFY")&&migrated.Contains("$COST_BUILD_MODIFY 0.7")&&migrated.Contains("# Keep cost note"),"duplicate spelling not removed on export");
        string railFolder=Path.Combine(root,"rails/custom/rail");Directory.CreateDirectory(railFolder);
        string railPath=Path.Combine(railFolder,"rail.ini");
        const string rail="$INTERNAL_NAME rail\n$NAME_STR \"Rail\"\n$RAIL_CLASS CONVENTIONAL_CONCRETE\n$FORM SURFACE\n$POWER_MODE NONE\n$SUBCATEGORY_FUEL\n$MAINTYPE 1\n$SUBTYPE 0\n$PHASE SOVIET_CONSTRUCTION_RAILWAY_LAYING\n$COST_RESOURCE workers 1\n$COST_RESOURCE steel 1\n";
        string profileFolder=Path.Combine(root,"rails/profiles");Directory.CreateDirectory(profileFolder);
        File.WriteAllText(Path.Combine(profileFolder,"rail_classes.ini"),"$RAIL_CLASS_PROFILE CONVENTIONAL_CONCRETE\n$VEHICLE_GROUP CONVENTIONAL\n$SERVICE_GROUP TEST\n$PLACEMENT_MODE TRACK\n$REQUIRED_PHASE SOVIET_CONSTRUCTION_RAILWAY_LAYING\n$RAIL_CLASS_PROFILE_ADD\n");
        File.WriteAllText(railPath,rail);
        string electricFolder=Path.Combine(root,"rails/custom/electric");Directory.CreateDirectory(electricFolder);
        File.WriteAllText(Path.Combine(electricFolder,"electric.ini"),rail.Replace("INTERNAL_NAME rail","INTERNAL_NAME electric").Replace("NONE","OVERHEAD").Replace("SUBCATEGORY_FUEL","SUBCATEGORY_ELECTRIC")+"$PHASE SOVIET_CONSTRUCTION_WIRE_LAYING\n$COST_RESOURCE ecomponents 0.05\n");
        var draft=new DefinitionDraft(root,"rails",InfrastructureDefinitions.Parse(railPath,rail,"rails")!);
        draft.Electrify(true);draft.Electrify(true);
        Check(InfrastructureDefinitions.Directives(draft.Text).Count(d=>d.Key=="$PHASE"&&d.Value=="SOVIET_CONSTRUCTION_WIRE_LAYING")==1 &&
            draft.Text.Contains("$COST_RESOURCE ecomponents 0.005"),"Electrification failed to use the catalogue wiring rate.");
        Check(draft.Flag("SUBCATEGORY_")=="SUBCATEGORY_ELECTRIC"&&draft.Get("POWER_MODE")=="OVERHEAD","Electric selection not synchronized");
        Check(File.ReadAllText(railPath)==rail,"Draft wrote source");
        draft.Electrify(false);Check(!draft.Text.Contains("WIRE_LAYING")&&draft.Text.Contains("$MAINTYPE 1")&&draft.Text.Contains("$COST_RESOURCE steel 0.041666667"),"Removing wiring damaged unrelated tokens");
        string authoredWiring=rail+"$PHASE SOVIET_CONSTRUCTION_WIRE_LAYING\n$COST_RESOURCE ecomponents 0.123\n";
        var authoredDraft=new DefinitionDraft(root,"rails",InfrastructureDefinitions.Parse(railPath,authoredWiring,"rails")!);
        authoredDraft.Electrify(true);authoredDraft.Electrify(false);
        Check(!authoredDraft.Text.Contains("WIRE_LAYING")&&authoredDraft.Text.Contains("$COST_RESOURCE steel 0.041666667"),
            "Turning overhead off did not remove the earlier wiring phase independently of the track recipe.");
        string railReview=draft.SaveReview();Check(railReview.EndsWith("_injector.bak")&&File.ReadAllText(railPath)==rail,"Unsafe review export");
        Check(InfrastructureDefinitions.Read(root,"rails").Count==2,"Review export was discovered as a definition");
        InfrastructureDefinition Electricity(string name,string voltage,string placement,int capacity)=>InfrastructureDefinitions.Parse(name+".ini",Sample.Replace("Example",name).Replace("LOW_VOLTAGE",voltage).Replace("OVERHEAD",placement).Replace("CAPACITY_MW 42","CAPACITY_MW "+capacity),"electricity")!;
        var ordered=InfrastructureDefinitions.LogicalOrder(new[]{Electricity("A","HIGH_VOLTAGE","OVERHEAD",1),Electricity("B","LOW_VOLTAGE","UNDERGROUND",1),Electricity("C","LOW_VOLTAGE","OVERHEAD",20),Electricity("D","LOW_VOLTAGE","OVERHEAD",2)},"electricity");
        Check(string.Join("",ordered.Select(d=>d.Name))=="DCBA","Electricity sort lost voltage/placement/capacity grouping");
        string fenceCatalogue=Directory.CreateDirectory(Path.Combine(runtime,"vfx/infrastructure/content/fences")).FullName;
        File.WriteAllText(Path.Combine(fenceCatalogue,"fences.json"),"""
            {"eraSupported":0,"fences":[{"id":1,"internal_name":"fence","asset_directory":"fence_1","construction_phases":[{"phase":"SOVIET_CONSTRUCTION_PANELS_LAYING",
             "amount_basis":"FENCE_MESH_QUANTITY","cost":{"workers":1,"concrete":3}}]}]}
            """);
        string fenceFolder=Path.Combine(root,"fences/native/wall");Directory.CreateDirectory(fenceFolder);string fenceFile=Path.Combine(fenceFolder,"wall.ini");
        const string fence="$INTERNAL_NAME wall\n$NAME_STR \"Wall\"\n$CATEGORY_FENCE\n$SUBCATEGORY_REGULAR\n$CENTERLINE_SAMPLE_SPACING 4\n$PLACEMENT_CLEARANCE_RADIUS 2\n$VERTICAL_OFFSET -0.05\n$MINIMUM_RADIUS 0.1\n$MAXIMUM_SELECTABLE_RADIUS 200\n$INITIAL_CURVE_RADIUS 10\n$FENCE_MODEL fence_1\n$PHASE SOVIET_CONSTRUCTION_PANELS_LAYING\n$AMOUNT_BASIS FENCE_MESH_QUANTITY\n$COST_RESOURCE workers 1\n$COST_RESOURCE concrete 3\n$MAINTYPE 10\n$SUBTYPE 1\n";
        File.WriteAllText(fenceFile,fence);var fences=InfrastructureDefinitions.Read(root,"fences");Check(fences.Count==1&&fences[0].Info.Contains("4 m"),"Fence discovery and facts");
        var fenceDraft=new DefinitionDraft(root,"fences",fences[0]);fenceDraft.Set("CENTERLINE_SAMPLE_SPACING","3");fenceDraft.Set("VERTICAL_OFFSET","-0.1");string fenceOutput=fenceDraft.SaveReview();
        Check(File.ReadAllText(fenceFile)==fence&&File.ReadAllText(fenceOutput).Contains("$AMOUNT_BASIS SEGMENT_LENGTH")&&File.ReadAllText(fenceOutput).Contains("$COST_RESOURCE concrete 0.15"),"Fence review changed source or used the wrong sample spacing");
        fenceDraft.Set("MINIMUM_RADIUS","20");Reject(()=>fenceDraft.Save());fenceDraft.Set("MINIMUM_RADIUS","0");Reject(()=>fenceDraft.Save());
        byte[] mesh=new byte[88+256+112];
        "fromObj\0"u8.CopyTo(mesh);void U(int at,uint value)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mesh.AsSpan(at,4),value);
        U(8,1);U(12,1);U(16,(uint)mesh.Length);U(88,(uint)(mesh.Length-88));U(88+0xE8,2);U(88+0xF8,0x4013A);
        void F(int at,float value)=>System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(mesh.AsSpan(at,4),value);
        F(344,-2);F(348,1);F(352,-3);F(356,2);F(360,4);F(364,3);
        byte[] scaled=NmfDimensions.ScaleWidth(mesh,1.25);var size=NmfDimensions.Parse(scaled);
        Check(size.Width==5&&size.Height==3&&size.Length==6&&NmfDimensions.Parse(mesh).Width==4,"Width transform changed other dimensions/source");
        Reject(()=>NmfDimensions.ScaleWidth(mesh,0));Reject(()=>NmfDimensions.Parse(mesh[..100]));
        Console.WriteLine("PASS: direct definition edits, 100% default and 10–200% costs, base recipe/identity/comment/BOM preservation, invalid values and stale save rejection.");
    }
    internal static void RunUi(string output,bool catalogueReturnOnly=false)
    {
        string game=Path.Combine(output,"editor-"+Guid.NewGuid().ToString("N")),runtime=Path.Combine(game,"WorldOverhaul"),folder=Path.Combine(runtime,"config/infrastructure/electricity/custom/example");Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"definition.ini");File.WriteAllText(file,Sample);
        var config=InjectorConfiguration.LoadOrCreate(runtime);File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("$AUTO_REFRESH_WORKSHOP 1","$AUTO_REFRESH_WORKSHOP 0"));
        byte[] png;using(var stream=Avalonia.Platform.AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/assets/worldoverhaullogo.png"))) {using var memory=new MemoryStream();stream.CopyTo(memory);png=memory.ToArray();}
        File.WriteAllBytes(Path.Combine(folder,"icon.png"),png);
        var original=InfrastructureDefinitions.Parse(file,Sample,"electricity")!;
        InfrastructureEdit.SaveReview(Path.Combine(runtime,"config/infrastructure"),original,"electricity","Example",new Dictionary<string,string>(),1m,png);
        string review=Path.Combine(folder,"definition_injector.bak");
        string icon=InfrastructureEdit.Value(File.ReadAllText(review),"ICON")!;
        Check(icon.Contains("_injector_")&&File.ReadAllBytes(Path.Combine(folder,icon)).SequenceEqual(DefinitionIcon.Prepare(png)),"Imported icon missing");
        File.WriteAllText(file,Sample);
        InjectorConfiguration.LoadOrCreate(runtime).SaveUiMode(LauncherMode.ContentEditor);
        var window=new MainWindow(game){ReviewDefinitionExports=true};window.Show();window.Navigate("infra_edit_electricity");Dispatcher.UIThread.RunJobs();
        void Click(Control owner,string label){
            if(owner is MainWindow main)owner=RoadEditorWindowTests.EditorHost(main);
            if(label=="Cancel"&&owner is Window {Name:"RoadDefinitionEditor"} road)road.Close();
            else owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        T Find<T>(Control owner,string name) where T:Control {if(owner is MainWindow main)owner=RoadEditorWindowTests.EditorHost(main);return owner.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);}
        void CheckCatalogueReturn(string action)
        {
            Check(Find<TextBox>(window,"InfrastructureSearch").Text=="Example"&&
                !Find<Border>(window,"PreparationFooter").IsVisible&&Find<ScrollViewer>(window,"PageScroll").Bounds.Height==900,
                action+" must return to the originating full-height catalogue with its search retained");
        }
        try {
            Find<TextBox>(window,"InfrastructureSearch").Text="Example";Dispatcher.UIThread.RunJobs();
            Click(window,"Edit");
            CheckCatalogueReturn("A failed inline editor");
            var failure=Find<TextBlock>(window,"PageActionFeedback");
            Check(failure.IsEffectivelyVisible&&failure.Text?.Contains("Missing catalogue",StringComparison.Ordinal)==true,
                "A failed inline editor must display its error in the catalogue");
            string cataloguePath=Path.Combine(runtime,"vfx/infrastructure/content/electricity/electricity.json");
            Directory.CreateDirectory(Path.GetDirectoryName(cataloguePath)!);
            File.WriteAllText(cataloguePath,"{\"electricity\":[]}");
            Click(window,"Edit");var dialog=window;
            Check(Find<ComboBox>(window,"Category").SelectedIndex>=0&&Find<ComboBox>(window,"Subcategory").SelectedIndex>=0,"Current classifications not selected");
            Click(window,"Cancel");Check(window.OwnedWindows.Count==0,"Untouched editor prompted for unsaved changes");
            CheckCatalogueReturn("Cancel");
            Click(window,"Edit");
            Check(window.OwnedWindows.Count==0 && !Find<Border>(window,"PreparationFooter").IsVisible && Find<ScrollViewer>(window,"PageScroll").Bounds.Height==900,"Editor did not occupy full cream area");
            Check(Find<Slider>(dialog,"CostModifier").Value==100,"Slider not 100 initially");
            Find<TextBox>(dialog,"DefinitionName").Text="Cancelled";Dispatcher.UIThread.RunJobs();Click(dialog,"Cancel");Click(window.OwnedWindows.Single(),"Discard changes");Check(File.ReadAllText(file)==Sample,"Cancel changed INI");
            CheckCatalogueReturn("Discard changes");
            Click(window,"Edit");dialog=window;
            Find<TextBox>(dialog,"DefinitionName").Text="High capacity line";
            Find<TextBox>(dialog,"CAPACITY_MW").Text="84";
            var slider=Find<Slider>(dialog,"CostModifier");slider.Value=150;Dispatcher.UIThread.RunJobs();
            Check(slider.Minimum==10&&slider.Maximum==200&&slider.TickFrequency==10&&slider.IsSnapToTickEnabled,"Slider range/step wrong");
            Check(Find<TextBlock>(dialog,"ConstructionCostPreview").Text!.Contains("workers: 3"),"Slider did not update preview");
            using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96))) {bitmap.Render(dialog);bitmap.Save(Path.Combine(output,"definition-editor.png"));}
            Click(dialog,"Save");
            Check(File.ReadAllText(file)==Sample&&File.ReadAllText(review).Contains("$COST_BUILD_MODIFY 1.5")&&File.ReadAllText(review).Contains("$CAPACITY_MW 84"),"UI save failed");
            CheckCatalogueReturn("Save");
            Click(window,"Edit");dialog=window;Check(Find<Slider>(dialog,"CostModifier").Value==100,"Review export altered original multiplier");Click(dialog,"Cancel");
            if(catalogueReturnOnly){Console.WriteLine("PASS: inline editor failure, Cancel, Discard and review Save return to the full-height catalogue with search retained.");return;}
            foreach(string roadFamily in new[]{"roads","road_bridges","footpaths"}) {
                string roadFolder=Path.Combine(runtime,"config/infrastructure",roadFamily,"custom/test");Directory.CreateDirectory(roadFolder);
                string bridgeLimits=roadFamily=="road_bridges"?"$BRIDGE_MAXIMUM_GRADE 12.5\n$BRIDGE_MINIMUM_RADIUS 17\n":"";
                string roadText=Sample+"$MAX_DRIVING_SPEED 80\n$MAX_WALKING_SPEED 90\n$MAX_SLOPE_COMPONENT 0.8\n$PILLAR_DISTANCE 4\n"+bridgeLimits;
                string roadFile=Path.Combine(roadFolder,"test.ini");File.WriteAllText(roadFile,roadText);
                window.Navigate("infra_"+roadFamily);Dispatcher.UIThread.RunJobs();Click(window,"Edit");
                var roadHost=RoadEditorWindowTests.EditorHost(window);
                Check(roadHost.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name=="MAX_DRIVING_SPEED"),"Road basic fields missing");
                Check(!roadHost.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name=="MAX_SLOPE_COMPONENT"),"Advanced road field exposed");
                Check(roadHost.GetVisualDescendants().OfType<TextBlock>().Any(c=>c.Text?.Contains("Advanced edits")==true)==(roadFamily=="road_bridges"),"Wrong road advanced section visibility");
                Check(!roadHost.GetVisualDescendants().OfType<TextBlock>().Any(c=>c.Text?.Contains("Models & textures")==true),"Road models section exposed");
                Check(roadHost.GetVisualDescendants().OfType<Slider>().Any(c=>c.Name=="CostModifier"),"Road construction editor missing");
                if(roadFamily=="road_bridges") {
                    var grade=Find<TextBox>(window,"BRIDGE_MAXIMUM_GRADE");var radius=Find<TextBox>(window,"BRIDGE_MINIMUM_RADIUS");
                    Check(grade.Text=="12.5"&&radius.Text=="17","Existing bridge limits not selected");
                    Click(window,"Cancel");Check(window.OwnedWindows.Count==0,"Untouched bridge limits made editor dirty");Click(window,"Edit");
                    grade=Find<TextBox>(window,"BRIDGE_MAXIMUM_GRADE");radius=Find<TextBox>(window,"BRIDGE_MINIMUM_RADIUS");
                    radius.Text="0";Dispatcher.UIThread.RunJobs();Click(window,"Save");
                    Check(Find<TextBlock>(window,"DefinitionEditorError").Text!.Contains("invalid",StringComparison.OrdinalIgnoreCase)&&!File.Exists(Path.Combine(roadFolder,"test_injector.bak")),"Zero radius was saved");
                    grade.Text="0";radius.Text="85.5";Dispatcher.UIThread.RunJobs();
                    Check(File.ReadAllText(roadFile)==roadText,"Bridge controls wrote before Save");Click(window,"Save");
                    string savedBridge=File.ReadAllText(Path.Combine(roadFolder,"test_injector.bak"));
                    Check(savedBridge.Contains("$BRIDGE_MAXIMUM_GRADE 0")&&savedBridge.Contains("$BRIDGE_MINIMUM_RADIUS 85.5")&&File.ReadAllText(roadFile)==roadText,"Bridge limit save failed");
                    File.WriteAllText(roadFile,roadText+"$IS_RAMP\n");window.Navigate("infra_road_bridges");Dispatcher.UIThread.RunJobs();Click(window,"Edit");
                    Check(!window.GetVisualDescendants().OfType<TextBlock>().Any(c=>c.Text?.Contains("Road layout")==true||c.Text?.Contains("Advanced edits")==true||c.Text?.Contains("Models & textures")==true),"Ramp exposed restricted editor sections");
                    Check(!window.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name=="BRIDGE_MAXIMUM_GRADE"||c.Name=="BRIDGE_MINIMUM_RADIUS"),"Ramp exposed bridge limits");
                    Check(Find<TextBox>(window,"MAX_DRIVING_SPEED").Text=="80"&&Find<Slider>(window,"CostModifier").Value==100,"Ramp basic/cost settings unavailable");
                    Click(window,"Cancel");Check(window.OwnedWindows.Count==0,"Untouched ramp editor became dirty");
                    // A commented flag must not disable the normal bridge editor.
                    File.WriteAllText(roadFile,roadText+"#$IS_RAMP\n");window.Navigate("infra_road_bridges");Dispatcher.UIThread.RunJobs();Click(window,"Edit");
                    Check(window.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name=="BRIDGE_MAXIMUM_GRADE"),"Commented ramp flag disabled advanced settings");Click(window,"Cancel");
                }else Click(window,"Cancel");
            }
            string railBridgeFolder=Path.Combine(runtime,"config/infrastructure/rail_bridges/custom/test");Directory.CreateDirectory(railBridgeFolder);
            File.WriteAllText(Path.Combine(railBridgeFolder,"test.ini"),Sample+"$RAIL_CLASS CONVENTIONAL\n$POWER_MODE NONE\n$MAX_SPEED 150\n");
            string profilesFolder=Path.Combine(runtime,"config/infrastructure/rails/profiles");Directory.CreateDirectory(profilesFolder);
            string profileFile=Path.Combine(profilesFolder,"rail_classes.ini");
            const string profileText="$RAIL_CLASS_PROFILE CONVENTIONAL\n$GAUGE 1.435\n$BRIDGE_MAXIMUM_GRADE 8\n$BRIDGE_MINIMUM_RADIUS 40\n$RAIL_CLASS_PROFILE_ADD\n$RAIL_CLASS_PROFILE HSR\n$BRIDGE_MAXIMUM_GRADE 6\n$BRIDGE_MINIMUM_RADIUS 60\n$RAIL_CLASS_PROFILE_ADD\n$RAIL_CLASS_PROFILE DEFAULT\n$RAIL_CLASS_PROFILE_ADD\n";
            File.WriteAllText(profileFile,profileText);window.Navigate("infra_rail_bridges");Dispatcher.UIThread.RunJobs();Click(window,"Edit");
            Check(Find<Border>(window,"RailClassSummary").IsEffectivelyVisible,"Rail class summary missing");
            Check(!window.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name is "InheritedBridgeGrade" or "InheritedBridgeRadius"),
                "Rail definition editor exposes rail-class limits");
            Click(window,"Cancel");
            Check(window.OwnedWindows.Count==0&&File.ReadAllText(profileFile)==profileText,"Inherited controls dirtied or wrote rail profiles");
            Console.WriteLine("PASS: editor dialog, icon import, cancel preservation, cost preview, bridge limit controls/save and rail class summary.");
        }finally{window.Close();}
    }
}
