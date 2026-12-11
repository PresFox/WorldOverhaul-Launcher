using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class RailDefinitionEditorTests
{
    static readonly (string Family,string Id)[] Samples=[("rails","rail_wood"),("rails","rail_eletric"),
        ("rails","rail_tunel"),("rail_bridges","rail_bridge"),("rail_bridges","rail_bridge_curved"),("rail_bridges","rail_bridge_monorail"),
        ("rail_bridges","rail_bridge_narrow_gauge_basic"),("rail_bridges","rail_bridge_narrow_gauge_curved")];

    internal static int Run(string runtime,string output,string? catalogue=null)
    {
        runtime=Path.GetFullPath(runtime);output=Path.GetFullPath(output);
        Check(!Path.Exists(output)&&!output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Use a new isolated output directory.");
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul"),liveRoot=Path.Combine(runtime,"config/infrastructure"),root=Path.Combine(copyRuntime,"config/infrastructure");
        string catalogueSource=Path.GetFullPath(catalogue??Path.Combine(runtime,"vfx/infrastructure/content/rail_bridges"));
        Check(File.Exists(Path.Combine(catalogueSource,"bridges.json")),"Rail bridge regression requires an installed catalogue or --catalogue pointing to its staged rail_bridges folder.");
        var sources=Samples.Select(s=>(Sample:s,Source:InfrastructureDefinitions.Read(liveRoot,s.Family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==s.Id))).ToArray();
        var protectedFiles=sources.SelectMany(s=>Directory.EnumerateFiles(Path.GetDirectoryName(s.Source.Path)!,"*",SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(liveRoot,"rails/profiles"),"*",SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(catalogueSource,"*",SearchOption.AllDirectories)).Distinct().ToDictionary(p=>p,Hash);
        Directory.CreateDirectory(output);
        CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
        CopyTree(catalogueSource,Path.Combine(copyRuntime,"vfx/infrastructure/content/rail_bridges"));
        CopyTree(Path.Combine(runtime,"vfx/launcher"),Path.Combine(copyRuntime,"vfx/launcher"));
        CopyTree(Path.Combine(runtime,"config/resources"),Path.Combine(copyRuntime,"config/resources"));
        // Match the isolated surface-editor fixture when this development runtime
        // has no resource catalogue installed. These are picker identities only.
        string fixtureResources=Path.Combine(copyRuntime,"config/resources/native");
        if(!Directory.Exists(fixtureResources)) {
            Directory.CreateDirectory(fixtureResources);
            foreach(string id in new[]{"workers","gravel","bricks","steel","concrete","prefabpanels"})
                File.WriteAllText(Path.Combine(fixtureResources,id+".ini"),"$INTERNAL_NAME "+id+"\n$ICON "+id+".png\n");
        }
        foreach(string directory in Directory.EnumerateDirectories(liveRoot)) {
            string name=Path.GetFileName(directory),relative=name is "_profiles" or "connections"?name:Path.Combine(name,"profiles");
            CopyTree(Path.Combine(liveRoot,relative),Path.Combine(root,relative));
        }
        foreach(var entry in sources)CopyTree(Path.GetDirectoryName(entry.Source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path)))!);
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),copyMedia=Path.Combine(game,"media_soviet");Directory.CreateDirectory(copyMedia);
        CopyFile(Path.Combine(media,"editor/bottomtab_railways.png"),Path.Combine(copyMedia,"editor/bottomtab_railways.png"));
        foreach(string mtl in Directory.EnumerateFiles(game,"*.mtl",SearchOption.AllDirectories).ToArray())
            foreach(Match match in Regex.Matches(File.ReadAllText(mtl),@"(?mi)^[ \t]*\$TEXTURE(?:_NOMIP)?[ \t]+\d+[ \t]+(\S+)")) {
                string relative=match.Groups[1].Value,source=Configuration.Within(media,relative);if(File.Exists(source))CopyFile(source,Configuration.Within(copyMedia,relative));
            }
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
        var passed=new List<object>();var failures=new List<string>();
        string profile=Path.Combine(root,"rails/profiles/rail_classes.ini"),profileHash=Hash(profile);
        try {
            foreach(var entry in sources) {
                var sample=entry.Sample;string path=Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path));
                DefinitionDraft Open()=>new(root,sample.Family,InfrastructureDefinitions.Parse(path,File.ReadAllText(path),sample.Family)!);
                MainWindow? window=null;
                try {
                    var original=Open();string untouched=original.Text;
                    if(sample.Id.StartsWith("rail_bridge_narrow_gauge",StringComparison.Ordinal))
                        Check(RailBridgeTypeLibrary.Match(copyRuntime,original).Entry==null,"Excluded narrow-gauge structure was relabelled as a catalogue type.");
                    string selectedClass=original.Get("RAIL_CLASS")=="CONVENTIONAL_WOOD"?"CONVENTIONAL_CONCRETE":original.Get("RAIL_CLASS")=="CONVENTIONAL_CONCRETE"?"CONVENTIONAL_WOOD":original.Get("RAIL_CLASS")!;
                    var old=Project(original,"old");var late=Project(original,"late");
                    Check(old.GetProperty("base").GetRawText()==late.GetProperty("base").GetRawText()&&original.Text==untouched&&!original.Dirty,"Era preview changed authored rail recipe.");
                    Check(late.GetProperty("total").GetArrayLength()>0,"Rail cost projection is empty.");
                    window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;window.Show();Wait(()=>Controls<TabControl>(window).Any(t=>t.Name=="RailDefinitionTabs"),"Rail tabs did not open: "+sample.Id);
                    var tabs=Named<TabControl>(window,"RailDefinitionTabs");
                    Check(tabs.ItemCount==2&&tabs.SelectedIndex==0&&Shown(Named<StackPanel>(window,"RailLineSettings")),"Rail did not open settings tab.");
                    Check(!Shown(Named<StackPanel>(window,"RailConstructionPage")),"Construction tab is initially visible.");
                    Check(!Controls<ComboBox>(window).Any(c=>c.Name=="Railclass"&&Shown(c)),"Rail class must use the dedicated picker, not an inline combo.");
                    var advanced=Controls<Button>(window).Single(b=>b.Content is TextBlock t&&t.Text?.EndsWith("Advanced settings",StringComparison.Ordinal)==true);
                    var advancedBody=((StackPanel)advanced.Parent!).Children.OfType<StackPanel>().Last();Check(!advancedBody.IsVisible,"Advanced settings starts expanded.");
                    Check(!Controls<Control>(window).Any(c=>c.Name is "RailDefinitionModelCards" or "RailDefinitionAssetCards" or "InheritedRailAssets"&&Shown(c)),"Definition-local model cards leaked onto the main page.");
                    var classSummary=Named<Control>(window,"RailClassSummary");Check(Shown(classSummary),"Rail class summary is not visible.");
                    string originalSummary=Summary(classSummary),draftName=entry.Source.Name+" regression";
                    Named<TextBox>(window,"DefinitionName").Text=draftName;Pump();
                    Window PickClass() {
                        Click(Named<Button>(window,"ChangeRailClass"));
                        Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailClassPicker"),"Rail class picker did not open.");
                        return window.OwnedWindows.Single(w=>w.Name=="RailClassPicker");
                    }
                    var picker=PickClass();
                    Click(Named<Button>(picker,"ClassPick_"+selectedClass));
                    Check(Summary(Named<Control>(window,"RailClassSummary"))==originalSummary,"Picker selection changed the draft before confirmation. Before: "+originalSummary+"; after: "+Summary(Named<Control>(window,"RailClassSummary")));
                    Click(Named<Button>(picker,"CancelRailClass"));Wait(()=>!picker.IsVisible,"Rail class picker did not cancel.");
                    Check(Summary(Named<Control>(window,"RailClassSummary"))==originalSummary&&Named<TextBox>(window,"DefinitionName").Text==draftName,"Cancel changed class or lost the existing draft.");
                    picker=PickClass();Click(Named<Button>(picker,"ClassPick_"+selectedClass));Click(Named<Button>(picker,"SelectRailClass"));
                    Wait(()=>!picker.IsVisible,"Rail class picker did not accept.");
                    var selectedProfile=new RailClassLibrary(copyRuntime).Load().Single(p=>p.Id==selectedClass);
                    Wait(()=>Summary(Named<Control>(window,"RailClassSummary")).Contains(selectedProfile.Name,StringComparison.Ordinal),"Accepted class details did not refresh.");
                    string acceptedSummary=Summary(Named<Control>(window,"RailClassSummary"));
                    Check(acceptedSummary.Contains(selectedClass,StringComparison.Ordinal),"Class summary omits the selected class ID.");
                    Check(acceptedSummary.Contains(selectedProfile.Gauge.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture),StringComparison.Ordinal),"Class summary omits the selected gauge.");
                    if(MainWindow.RailClassMaximumTrackSpeed(selectedProfile) is double classSpeed)
                        Check(acceptedSummary.Contains(classSpeed.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture),StringComparison.Ordinal),"Class summary omits maximum track speed.");
                    Check(Named<TextBox>(window,"DefinitionName").Text==draftName,"Accepting class lost the existing draft.");
                    Check(File.ReadAllText(path)==untouched,"Class picker wrote the definition before Save.");
                    Click(advanced);
                    var modelDetails=Controls<Expander>(advancedBody).Single(e=>e.Header?.ToString()=="Models & textures");
                    modelDetails.IsExpanded=true;Pump();
                    Check(advancedBody.IsVisible&&Shown(modelDetails),"Model controls are not available under Advanced > Models & textures.");
                    foreach(var field in Controls<TextBox>(advancedBody).Where(c=>c.IsEffectivelyEnabled&&!c.IsReadOnly&&!string.IsNullOrEmpty(c.Name)))
                        Check(original.Get(field.Name!)!=null,"Rail Advanced invented an unauthored property: "+field.Name);
                    if(sample.Family=="rail_bridges") {
                        Check(!Summary(Named<Control>(window,"RailBridgeSummary")).Contains("Compatible rail classes",StringComparison.OrdinalIgnoreCase),"Main bridge summary still displays the catalogue compatibility list.");
                        foreach(string widthControl in new[]{"RailBridgeWidth","RailBridgeMinimumWidth","IncreaseRailBridgeWidth","DecreaseRailBridgeWidth"}) {
                            var control=Named<Control>(window,widthControl);
                            Check(Shown(control)&&!control.GetLogicalAncestors().Contains(advancedBody),"Bridge width control is not in the basic settings: "+widthControl);
                        }
                        if(original.Get("DECK_VERTICAL_OFFSET")!=null) {
                            var deckOffset=Named<TextBox>(window,"DECK_VERTICAL_OFFSET");
                            Check(deckOffset.GetLogicalAncestors().Contains(advancedBody),"Deck vertical offset must be under Advanced settings.");
                        }
                        var alignment=Named<TextBlock>(window,"RailBridgeAlignment");
                        Check(Shown(alignment)&&alignment.Text?.Contains(original.Get("CURVED_ALIGNMENT")!=null?"curved":"straight",StringComparison.OrdinalIgnoreCase)==true,"Read-only bridge alignment does not describe the definition.");
                        Check(!Controls<CheckBox>(window).Any(c=>c.Name=="CURVED_ALIGNMENT"&&c.IsEnabled),"Bridge alignment must not be editable.");
                        foreach(var inheritedLimit in Controls<TextBox>(window).Where(c=>c.Name is "InheritedBridgeGrade" or "InheritedBridgeRadius"))
                            Check(inheritedLimit.IsReadOnly,"Class bridge limits must be read-only.");
                    }
                    Check(string.IsNullOrEmpty(Named<TextBlock>(window,"DefinitionEditorError").Text),"Class selection failed: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                    Named<TextBox>(window,"MAX_SPEED").Text="81";
                    Named<TextBox>(window,"DefinitionName").Text=entry.Source.Name+" regression";
                    string extra=sample.Id=="rail_tunel"?"TUNNEL_TUBE_HEIGHT":sample.Family=="rail_bridges"?"TRACK_VERTICAL_OFFSET":"TEXTURE_V_SCALE";
                    string extraValue=extra=="TUNNEL_TUBE_HEIGHT"?"6.25":extra=="TRACK_VERTICAL_OFFSET"?"-0.1":"0.065";
                    Named<TextBox>(window,extra).Text=extraValue;
                    if(sample.Id=="rail_bridge_monorail")Named<TextBox>(window,"MAX_SPAN_LENGTH").Text="180";
                    Pump();Click(advanced);tabs.SelectedIndex=1;Pump();
                    Check(Shown(Named<StackPanel>(window,"RailConstructionPage"))&&!Shown(Named<StackPanel>(window,"RailLineSettings")),"Rail cost tab routing failed.");
                    Named<Slider>(window,"CostModifier").Value=140;Pump();
                    Wait(()=>Controls<Control>(window).Any(c=>c.Name=="ConstructionTotals"),"Rail construction totals did not render.");
                    Check(!Controls<TextBlock>(window).Any(t=>t.Text?.StartsWith("Cost calculation unavailable:",StringComparison.Ordinal)==true),"Rail construction cost UI reports a calculation failure.");
                    tabs.SelectedIndex=0;Pump();
                    Check(Named<TextBox>(window,"MAX_SPEED").Text=="81","Tab routing lost speed edit.");
                    Check(File.ReadAllText(path)==untouched,"UI edited definition before Save.");
                    Click(Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save"));Wait(()=>closed,"Rail review Save did not close: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                    string review=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"_injector.bak"),reviewed=File.ReadAllText(review);
                    Check(File.ReadAllText(path)==untouched,"UI review Save changed source.");
                    var draft=Open();draft.Text=reviewed;
                    double? importedWidth=null;string? importedMaterial=null;
                    if(sample.Id=="rail_bridge") {
                        // Exercise the same detached import/staging path as the model
                        // picker, without automating a native operating-system dialog.
                        string imports=Path.Combine(output,"model-import");CopyTree(draft.AssetFolder,imports);
                        string mesh=Path.Combine(imports,draft.Get("PRIMARY_MODEL")!),material=Path.Combine(imports,draft.Get("PRIMARY_MATERIAL")!);
                        byte[] scaled=NmfDimensions.ScaleWidth(File.ReadAllBytes(mesh),1.01);File.WriteAllBytes(mesh,scaled);importedWidth=NmfDimensions.Parse(scaled).Width;
                        var appearance=new SleeperMaterial(material,game);appearance.Appearance.SpecularPower=47;File.WriteAllBytes(material,appearance.Serialize());
                        string[] imported=DefinitionAssetImport.Stage(draft,[mesh,material]);draft.Set("PRIMARY_MODEL",imported[0]);draft.Set("PRIMARY_MATERIAL",imported[1]);importedMaterial=imported[1];
                        Check(File.ReadAllText(path)==untouched,"Detached model/material import wrote source.");
                    }
                    string saved=DefinitionSave.Prepare(draft).Commit();Check(Path.GetFullPath(saved).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Rail committed another path.");
                    var reopened=Open();Check(!reopened.Dirty&&reopened.Get("RAIL_CLASS")==selectedClass&&reopened.Get("MAX_SPEED")=="81"&&reopened.Get(extra)==extraValue&&reopened.Get("COST_BUILD_MODIFY")=="1.4","Rail save/reopen lost edits.");
                    Check(reopened.Get("POWER_MODE")==original.Get("POWER_MODE")&&reopened.Get("FORM")==original.Get("FORM")&&reopened.Get("INTERNAL_NAME")==sample.Id,"Rail save changed power/form/identity.");
                    Check((reopened.Get("CURVED_ALIGNMENT")!=null)==(original.Get("CURVED_ALIGNMENT")!=null),"Rail save changed curve flag.");
                    if(sample.Id=="rail_bridge_monorail")Check(reopened.Get("PILLARS_INSIDE_BUILDINGS_ONLY")!=null&&reopened.Get("MAX_SPAN_LENGTH")=="180","Special span rule did not roundtrip.");
                    Check(InfrastructureDefinitions.Directives(untouched).Where(d=>d.Key=="$COST_RESOURCE").SequenceEqual(InfrastructureDefinitions.Directives(reopened.Text).Where(d=>d.Key=="$COST_RESOURCE")),"Rail class change rewrote authored base recipe.");
                    foreach(var token in InfrastructureDefinitions.Directives(reopened.Text).Where(d=>d.Key.EndsWith("_MODEL",StringComparison.Ordinal)||d.Key.EndsWith("_MATERIAL",StringComparison.Ordinal)))
                        if(Path.GetExtension(token.Value) is ".nmf" or ".mtl")Check(File.Exists(Configuration.Within(reopened.AssetFolder,token.Value)),"Saved model/material dependency missing: "+token.Value);
                    if(importedWidth!=null) {
                        Check(Math.Abs(NmfDimensions.Parse(File.ReadAllBytes(Configuration.Within(reopened.AssetFolder,reopened.Get("PRIMARY_MODEL")!))).Width-importedWidth.Value)<0.00001,"Imported bridge geometry did not roundtrip.");
                        var material=new SleeperMaterial(Configuration.Within(reopened.AssetFolder,importedMaterial!),game);Check(material.Appearance.SpecularPower==47,"Imported material appearance did not roundtrip.");
                    }
                    _=Project(reopened,"late");Check(Hash(profile)==profileHash,"Definition editor modified shared rail profiles.");
                    window=Create(path);window.Show();Wait(()=>Controls<TabControl>(window).Any(t=>t.Name=="RailDefinitionTabs"),"Saved rail UI did not reopen.");
                    Check(Named<TextBox>(window,"MAX_SPEED").Text=="81"&&Named<TextBox>(window,"DefinitionName").Text==entry.Source.Name+" regression","Reopened UI did not show saved values.");
                    passed.Add(new {sample.Family,sample.Id,classBefore=original.Get("RAIL_CLASS"),classAfter=selectedClass,form=reopened.Get("FORM"),power=reopened.Get("POWER_MODE"),importedModelAndMaterial=importedWidth!=null,uiReview=true,productionSave=true});
                    Console.WriteLine("PASS rail UI and production save/reopen: "+sample.Id);
                }catch(Exception error){failures.Add(sample.Id+": "+error.Message);Console.WriteLine("FAIL "+sample.Id+": "+error);}
                finally {if(window!=null)Close(window);}
            }
            try {
                string path=Path.Combine(root,Path.GetRelativePath(liveRoot,sources.Single(s=>s.Sample.Id=="rail_bridge").Source.Path));
                passed.Add(TestBridgeCatalogue(root,copyRuntime,path));
            }catch(Exception error){failures.Add("rail_bridge catalogue: "+error.Message);Console.WriteLine("FAIL rail_bridge catalogue: "+error);}
            try {
                passed.Add(TestBridgeWidth(root,copyRuntime,sources.Single(s=>s.Sample.Id=="rail_bridge").Source));
            }catch(Exception error){failures.Add("rail_bridge width: "+error.Message);Console.WriteLine("FAIL rail_bridge width: "+error);}
        }finally {
            var changed=protectedFiles.Where(p=>!File.Exists(p.Key)||Hash(p.Key)!=p.Value).Select(p=>new {path=p.Key,before=p.Value,after=File.Exists(p.Key)?Hash(p.Key):null}).ToArray();
            if(changed.Length>0) {
                File.WriteAllText(Path.Combine(output,"changed-inputs.json"),JsonSerializer.Serialize(changed,new JsonSerializerOptions {WriteIndented=true}));
                failures.Add("Rail input files were modified; see changed-inputs.json.");
            }
        }
        File.WriteAllText(Path.Combine(output,"rail-editor-results.json"),JsonSerializer.Serialize(new {passed,failures},new JsonSerializerOptions {WriteIndented=true}));
        Check(failures.Count==0,string.Join(Environment.NewLine,failures));return 0;
    }
    static object TestBridgeCatalogue(string root,string runtime,string path)
    {
        DefinitionDraft Open()=>new(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        var draft=Open();string original=draft.Text;
        string catalogue=Path.Combine(runtime,"vfx/infrastructure/content/rail_bridges");
        var templates=Directory.EnumerateFiles(catalogue,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Hash);
        var types=RailBridgeTypeLibrary.Read(runtime);
        string[] expectedTypes=["rail_bridge","rail_bridge_curved","rail_bridge_maglev_basic","rail_bridge_metro_new1","rail_bridge_metro_new2","rail_bridge_monorail","rail_bridge_stone","rail_bridge_wood"];
        Check(types.Select(t=>t.Id).ToHashSet(StringComparer.Ordinal).SetEquals(expectedTypes),"Rail bridge catalogue is not the approved eight-type set.");
        foreach(var conventional in types.Where(t=>t.Id is not ("rail_bridge_maglev_basic" or "rail_bridge_monorail")))
            foreach(string classId in new[]{"CONVENTIONAL_WOOD","CONVENTIONAL_CONCRETE","NARROW_GAUGE"})
                Check(conventional.CompatibleRailClasses.Contains(classId),"Catalogue lost compatible rail class "+classId+" on "+conventional.Id);
        Check(types.Single(t=>t.Id=="rail_bridge_stone").CompatibleRailClasses.Contains("METRO"),"Stone bridge lost metro compatibility.");
        var type=types.First(t=>t.BridgeType=="curved"&&RailBridgeTypeApplication.UnavailableReason(draft,t)==null);
        var transition=Open();RailBridgeTypeApplication.Apply(transition,type);transition.Set("RAIL_CLASS","MONORAIL");
        Check(transition.Get("RAIL_CLASS")=="MONORAIL","Temporary incompatible class draft was not retained.");
        bool incompatibleRejected=false;try{RailBridgeTypeApplication.ValidateSelectedType(transition);}catch(IOException){incompatibleRejected=true;}
        Check(incompatibleRejected&&RailBridgeTypeApplication.UnavailableReason(transition,type)!=null,"Incompatible matched type/class pair was accepted for Save or offered in the picker.");
        var monorailType=types.Single(t=>t.Id=="rail_bridge_monorail");
        Check(RailBridgeTypeApplication.UnavailableReason(transition,monorailType)==null,"Temporary class transition cannot choose its compatible guideway type.");
        RailBridgeTypeApplication.Apply(transition,monorailType);RailBridgeTypeApplication.ValidateSelectedType(transition);
        TestRepeatedTypeChoices(Open,type,types.First(t=>t.BridgeType=="straight"&&RailBridgeTypeApplication.UnavailableReason(draft,t)==null));
        var repeatedCr=Open();
        repeatedCr.Text=Regex.Replace(repeatedCr.Text,@"\r*\n","\r\r\n");
        repeatedCr.Text=InfrastructureEdit.Set(repeatedCr.Text,"NAME_STR","\"Repeated CR name regression\"");
        RailBridgeTypeApplication.Apply(repeatedCr,type);
        Check(InfrastructureDefinitions.Directives(repeatedCr.Text).Count(d=>d.Key=="$NAME_STR")==1&&repeatedCr.Get("NAME_STR")=="Repeated CR name regression","Repeated CR line endings retained the old definition name.");
        foreach(string token in type.Models.Keys)
            Check(InfrastructureDefinitions.Directives(repeatedCr.Text).Count(d=>d.Key=="$"+token)==1,"Repeated CR line endings retained a duplicate model token: "+token);
        Check(RailBridgeTypeLibrary.Match(runtime,repeatedCr).Entry?.Id==type.Id,"Repeated CR input did not match the selected detached type.");
        string modifiedModel=repeatedCr.Get("PRIMARY_MODEL")!;
        repeatedCr.LayoutAssets[modifiedModel]=NmfDimensions.ScaleWidth(repeatedCr.LayoutAssets[modifiedModel],1.01);
        Check(RailBridgeTypeLibrary.Match(runtime,repeatedCr).Status=="ModifiedLocal","Modified model was incorrectly recognised as an unchanged catalogue type.");
        string[] retained=["INTERNAL_NAME","NAME_STR","RAIL_CLASS","MAX_SPEED","POWER_MODE","FORM","COST_BUILD_MODIFY","ICON","BLUEPRINT_TEXTURE"];
        var window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;
        try {
            window.Show();Wait(()=>Controls<Button>(window).Any(b=>b.Name=="ChangeRailBridgeType"),"Bridge type action did not open.");
            string pendingName="Unsaved bridge picker regression";
            Named<TextBox>(window,"DefinitionName").Text=pendingName;Pump();
            string originalSummary=Summary(Named<Control>(window,"RailBridgeSummary"));
            Window Picker() {
                Click(Named<Button>(window,"ChangeRailBridgeType"));
                Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailBridgeTypePicker"),"Bridge type picker did not open.");
                return window.OwnedWindows.Single(w=>w.Name=="RailBridgeTypePicker");
            }
            var picker=Picker();Click(Named<Button>(picker,"RailBridgeType_"+type.Id));
            Check(Summary(Named<Control>(window,"RailBridgeSummary"))==originalSummary,"Unconfirmed bridge selection changed the draft. Before: "+originalSummary+"; after: "+Summary(Named<Control>(window,"RailBridgeSummary")));
            Click(Named<Button>(picker,"CancelRailBridgeType"));Wait(()=>!picker.IsVisible,"Bridge type picker did not cancel.");
            Check(Summary(Named<Control>(window,"RailBridgeSummary"))==originalSummary&&File.ReadAllText(path)==original,"Cancelling bridge type changed the definition.");
            Check(Named<TextBox>(window,"DefinitionName").Text==pendingName,"Cancelling bridge type lost the unsaved name.");
            picker=Picker();Click(Named<Button>(picker,"RailBridgeType_"+type.Id));Click(Named<Button>(picker,"SelectRailBridgeType"));
            try {Wait(()=>!picker.IsVisible&&Controls<Control>(window).Any(c=>c.Name=="RailBridgeSummary"&&Summary(c).Contains(type.Name,StringComparison.Ordinal)),"Accepted bridge type did not rebuild the editor summary.");}
            catch(IOException error){throw new IOException(error.Message+" Current: "+string.Join(" | ",Controls<Control>(window).Where(c=>c.Name=="RailBridgeSummary").Select(Summary))+" Error: "+string.Join(" | ",Controls<TextBlock>(window).Where(c=>c.Name=="DefinitionEditorError").Select(c=>c.Text)),error);}
            Check(Named<TextBox>(window,"DefinitionName").Text==pendingName,"Accepting bridge type lost the unsaved name.");
            Check(File.ReadAllText(path)==original,"Bridge type selection wrote the definition before Save.");
            Click(Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save"));Wait(()=>closed,"Bridge type review Save did not close the editor.");
            string review=Path.Combine(draft.AssetFolder,Path.GetFileNameWithoutExtension(path)+"_injector.bak");
            var reviewed=Open();reviewed.Text=File.ReadAllText(review);
            Check(RailBridgeTypeLibrary.Match(runtime,reviewed).Entry?.Id==type.Id,"UI bridge selection did not roundtrip through review Save.");
            foreach(string key in retained)Check(reviewed.Get(key)==(key=="NAME_STR"?pendingName:InfrastructureEdit.Value(original,key)),"Bridge picker changed definition-owned "+key);
            Check(Recipe(reviewed.Text).SequenceEqual(Recipe(original)),"Bridge picker changed the definition recipe.");
            Check(File.ReadAllText(path)==original,"Bridge type review Save replaced source definition.");
        }finally {Close(window);}
        var localBefore=Directory.EnumerateFiles(draft.AssetFolder,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Hash);
        RailBridgeTypeApplication.Apply(draft,type);
        Check(draft.Dirty&&localBefore.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Type selection wrote local files before Save.");
        foreach(string key in retained)Check(draft.Get(key)==InfrastructureEdit.Value(original,key),"Type selection changed definition-owned "+key);
        static IEnumerable<(string Key,string Value)> Recipe(string text)=>InfrastructureDefinitions.Directives(text).Where(d=>d.Key is "$PHASE" or "$AMOUNT_BASIS" or "$COST_RESOURCE" or "$SHOW");
        Check(Recipe(draft.Text).SequenceEqual(Recipe(original)),"Type selection changed the authored construction recipe.");
        foreach(string token in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL","PRIMARY_MATERIAL","SECONDARY_MATERIAL","PILLAR_MATERIAL"}) {
            string value=draft.Get(token)??throw new IOException("Selected bridge type omitted "+token);
            Check(value==Path.GetFileName(value)&&draft.LayoutAssets.ContainsKey(value),"Type asset was not staged locally: "+token);
        }
        Check(RailBridgeTypeLibrary.Match(runtime,draft).Entry?.Id==type.Id,"Selected staged type was not recognized.");
        _=Project(draft,"mid");Check(localBefore.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Cost projection wrote selected assets.");
        string committed=DefinitionSave.Prepare(draft).Commit();
        Check(Path.GetFullPath(committed).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Type save changed definition destination.");
        var reopened=Open();Check(!reopened.Dirty&&RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==type.Id,"Saved rail bridge type did not reopen with the selected identity.");
        foreach(string key in retained)Check(reopened.Get(key)==InfrastructureEdit.Value(original,key),"Type Save changed definition-owned "+key);
        Check(Recipe(reopened.Text).SequenceEqual(Recipe(original)),"Type Save changed recipe or display phases.");
        Check(reopened.Get("CURVED_ALIGNMENT")!=null,"Curved selected type lost its alignment.");
        foreach(var pair in type.Models)Check(Hash(Configuration.Within(reopened.AssetFolder,reopened.Get(pair.Key)!))==Hash(pair.Value),"Selected model contents did not publish locally: "+pair.Key);
        foreach(var pair in type.Materials) {
            string name=reopened.Get(pair.Key)!;string file=Configuration.Within(reopened.AssetFolder,name);
            Check(Path.GetFileName(name)==name&&File.Exists(file),"Selected material did not publish locally: "+pair.Key);
            foreach(var directive in InfrastructureDefinitions.Directives(File.ReadAllText(file)).Where(d=>d.Key.Contains("TEXTURE",StringComparison.Ordinal)&&d.Key.Contains("MTL",StringComparison.Ordinal))) {
                string texture=directive.Value.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries)[1].Trim('"');
                Check(texture==Path.GetFileName(texture)&&File.Exists(Configuration.Within(reopened.AssetFolder,texture)),"Selected material has a missing/nonlocal texture: "+texture);
            }
        }
        _=Project(reopened,"late");
        Console.WriteLine("PASS rail bridge picker/name retention, compatibility transitions, repeated-CR input, repeated selection/conflicts, and type production save/reopen: "+type.Id);
        TestBlankBridge(root,runtime,type);
        Check(templates.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Type selection/project/save modified its source catalogue/template/assets.");
        Console.WriteLine("PASS rail bridge catalogue apply/project/production save/reopen: "+type.Id);
        return new {Family="rail_bridges",Id=reopened.Get("INTERNAL_NAME"),catalogueType=type.Id,pickerCancelAndAccept=true,unsavedNameRetained=true,repeatedCrInput=true,modifiedModelStaysLocal=true,compatibilityTransitions=true,repeatedChoices=true,explicitRemovalAndFallback=true,aliasConflictRejected=true,blankCreation=true,localModelsAndMaterials=true,sourceCataloguePreserved=true,productionSave=true};
    }
    static void TestRepeatedTypeChoices(Func<DefinitionDraft> open,RailBridgeTypeEntry first,RailBridgeTypeEntry second)
    {
        var draft=open();string original=draft.Text;
        RailBridgeTypeApplication.Apply(draft,first);
        var expected=draft.LayoutAssets.ToDictionary(p=>p.Key,p=>Convert.ToHexString(SHA256.HashData(p.Value)));
        RailBridgeTypeApplication.Apply(draft,second);Check(draft.Get("CURVED_ALIGNMENT")==null,"Straight type restored a removed curved-alignment flag.");
        RailBridgeTypeApplication.Apply(draft,first);
        Check(expected.Count==draft.LayoutAssets.Count&&expected.All(p=>draft.LayoutAssets.TryGetValue(p.Key,out var bytes)&&Convert.ToHexString(SHA256.HashData(bytes))==p.Value),"Repeated type selection retained obsolete detached assets.");
        Check(expected.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(draft.ImportedAssets.Keys),"Repeated type selection retained obsolete imported assets.");
        string alias=expected.Keys.First(k=>k.EndsWith(".nmf",StringComparison.Ordinal));
        foreach(bool imported in new[]{false,true}) {
            var conflict=open();(imported?conflict.ImportedAssets:conflict.LayoutAssets)[alias]=[255];
            bool rejected=false;try{RailBridgeTypeApplication.Apply(conflict,first);}catch(IOException){rejected=true;}
            Check(rejected&&conflict.Text==original&&(imported?conflict.ImportedAssets:conflict.LayoutAssets)[alias].SequenceEqual(new byte[]{255}),"Conflicting detached alias was accepted or partially changed draft state.");
        }
        var required=new Dictionary<string,string?>(first.RequiredTokens,StringComparer.Ordinal) { ["TEXTURE_V_SCALE"]=null };
        required.Remove("DECK_VERTICAL_OFFSET");
        var defaults=new Dictionary<string,string?>(first.EditorDefaults,StringComparer.Ordinal) { ["TEXTURE_V_SCALE"]="0.5",["DECK_VERTICAL_OFFSET"]="7.25" };
        var removal=first with {RequiredTokens=required,EditorDefaults=defaults,DefinitionText=BridgeStructure.Remove(first.DefinitionText,"DECK_VERTICAL_OFFSET")};
        var optional=open();RailBridgeTypeApplication.Apply(optional,removal);
        Check(optional.Get("TEXTURE_V_SCALE")==null&&optional.Get("DECK_VERTICAL_OFFSET")=="7.25","Explicit token removal/default fallback precedence is incorrect.");
    }
    static void TestBlankBridge(string root,string runtime,RailBridgeTypeEntry type)
    {
        var draft=InfrastructureCreation.Empty(root,"rail_bridges");
        var profile=new RailClassLibrary(runtime).Load().Single(p=>p.Id=="CONVENTIONAL_WOOD");
        RailBridgeCreation.New(draft,type,profile);
        Check(!Directory.Exists(draft.AssetFolder)&&draft.Get("RAIL_CLASS")==profile.Id&&draft.Get("FORM")=="BRIDGE","Blank creation wrote a directory or lost its selected class/form.");
        Check(!InfrastructureDefinitions.Directives(draft.Text).Any(d=>d.Key=="$COST_RESOURCE"),"Blank creation copied an existing definition's recipe.");
        bool rejected=false;try{draft.ValidateSave();}catch(IOException){rejected=true;}Check(rejected,"Incomplete blank bridge was accepted for Save.");
        draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\"Regression blank railway bridge\"");
        Check(profile.RequiredPhases.All(phase=>InfrastructureDefinitions.Directives(draft.Text).Any(d=>d.Key=="$PHASE"&&d.Value==phase)),"Blank bridge omits a required class phase.");
        if(ConstructionResourceEdits.Phases.Matches(draft.Text).Count==0)
            draft.Text=ConstructionResourceEdits.AddPhase(draft.Text,"SOVIET_CONSTRUCTION_BRICKS_LAYING");
        for(int phase=0;phase<ConstructionResourceEdits.Phases.Matches(draft.Text).Count;phase++)
            draft.Text=ConstructionResourceEdits.Add(draft.Text,phase,"workers",1);
        draft.Text=ConstructionResourceEdits.Add(draft.Text,0,"bricks",0.1m);
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Blank cost projection published a definition folder.");
        byte[] initialIcon=draft.BareIcon??throw new IOException("Blank bridge has no detached icon.");
        draft.GeneratedLayoutIcon=DefinitionIcon.Prepare(initialIcon);
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Generated-icon cost projection published a definition folder.");
        draft.GeneratedLayoutIcon=null;draft.BareIcon=DefinitionIcon.Prepare(initialIcon);
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Replacement-icon cost projection published a definition folder.");
        string path=DefinitionSave.Prepare(draft).Commit();
        var reopened=new DefinitionDraft(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        Check(!reopened.Dirty&&reopened.Get("RAIL_CLASS")==profile.Id&&RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==type.Id,"Blank bridge did not save/reopen with selected class/type.");
        Check(File.Exists(Configuration.Within(reopened.AssetFolder,reopened.Get("ICON")!)),"Blank bridge icon was not published.");
        Console.WriteLine("PASS detached blank rail bridge creation/project/production save/reopen.");
    }
    static object TestBridgeWidth(string root,string runtime,InfrastructureDefinition source)
    {
        string folder=Path.Combine(root,"rail_bridges/custom/width_regression"),path=Path.Combine(folder,"definition.ini");
        string sourceFolder=Path.GetDirectoryName(source.Path)!;
        foreach(string asset in Directory.EnumerateFiles(sourceFolder,"*",SearchOption.AllDirectories)
            .Where(file=>Path.GetExtension(file).ToLowerInvariant() is ".nmf" or ".mtl" or ".dds" or ".png" or ".nmfdebug"))
            CopyFile(asset,Configuration.Within(folder,Path.GetRelativePath(sourceFolder,asset)));
        Directory.CreateDirectory(folder);
        File.WriteAllText(path,InfrastructureEdit.Set(source.Original,"INTERNAL_NAME","width_regression"));
        DefinitionDraft Open()=>new(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        var initial=Open();var initialWidth=RailBridgeWidth.Read(initial);
        var originalType=RailBridgeTypeLibrary.Match(runtime,initial).Entry??throw new IOException("Width specimen has no catalogue type.");
        double minimum=RailBridgeClearance.Calculate(initial).MinimumWidth;
        Check(double.IsFinite(initialWidth.WidthMetres)&&initialWidth.WidthMetres>0&&double.IsFinite(minimum)&&minimum>0,"Bridge width or minimum is not a positive finite distance.");
        double baseline=Math.Ceiling(Math.Max(initialWidth.WidthMetres,minimum+1)*2)/2;
        RailBridgeWidth.Set(initial,baseline);DefinitionSave.Prepare(initial).Commit();
        var protectedAssets=Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(file=>file,Hash);
        string original=File.ReadAllText(path);
        static double Display(TextBlock control) {
            string value=Regex.Match(control.Text??"",@"[0-9]+(?:[.,][0-9]+)?").Value;
            return double.Parse(value,System.Globalization.CultureInfo.CurrentCulture);
        }
        static void Near(double actual,double expected,string message)=>Check(Math.Abs(actual-expected)<0.011,message+" Expected "+expected+", actual "+actual+".");
        MainWindow? window=null;
        try {
            window=Create(path);window.Show();Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Bridge width controls did not open.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Current bridge width readout is wrong.");
            Near(Display(Named<TextBlock>(window,"RailBridgeMinimumWidth")),minimum,"Minimum bridge width readout is wrong.");
            Click(Named<Button>(window,"IncreaseRailBridgeWidth"));
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline+0.5,"Width plus did not add half a metre.");
            Click(Named<Button>(window,"DecreaseRailBridgeWidth"));
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Width minus did not remove half a metre.");
            int decreases=0;
            while(Named<Button>(window,"DecreaseRailBridgeWidth").IsEnabled&&decreases++<128)
                Click(Named<Button>(window,"DecreaseRailBridgeWidth"));
            Check(!Named<Button>(window,"DecreaseRailBridgeWidth").IsEnabled,"Width decrease did not stop at the minimum.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),minimum,"Final width decrement did not clamp to minimum.");
            Close(window);window=null;
            Check(protectedAssets.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Discarding width edits changed definition assets.");
            window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;window.Show();
            Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Bridge width controls did not reopen after discard.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Discarded width edit survived reopening.");
            Click(Named<Button>(window,"IncreaseRailBridgeWidth"));
            Check(protectedAssets.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Width edit published assets before Save.");
            Click(Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save"));Wait(()=>closed,"Width review Save did not close the editor.");
            Check(File.ReadAllText(path)==original,"Width review Save replaced the source definition.");
            var candidate=Open();candidate.Text=File.ReadAllText(Path.Combine(folder,"definition_injector.bak"));
            Near(RailBridgeWidth.Read(candidate).WidthMetres,baseline+0.5,"Width review did not retain the changed model geometry.");
            string preview=candidate.PreviewText();string widthModel=candidate.Get(RailBridgeWidth.Read(candidate).WidthModelKey)!;
            Check(InfrastructureEdit.Value(preview,RailBridgeWidth.Read(candidate).WidthModelKey)==widthModel,"Preview references a different width model from the draft.");
            _=Project(candidate,"mid");Check(File.ReadAllText(path)==original,"Width cost preview changed the source definition.");
            DefinitionSave.Prepare(candidate).Commit();
            var reopened=Open();Near(RailBridgeWidth.Read(reopened).WidthMetres,baseline+0.5,"Production Save/reopen lost bridge width.");
            Check(RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==originalType.Id,"Width Save/reopen lost its confirmed catalogue type.");
            var reselected=Open();RailBridgeTypeApplication.Apply(reselected,originalType);
            Near(RailBridgeWidth.Read(reselected).WidthMetres,initialWidth.WidthMetres,"Reselecting the same type did not restore natural model width.");
            window=Create(path);window.Show();Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Saved width UI did not reopen.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline+0.5,"Reopened width UI lost the saved value.");
            Console.WriteLine("PASS rail bridge width readout/steps/discard/preview/production save/reopen.");
            return new {Family="rail_bridges",Id="width_regression",baselineWidth=baseline,minimumWidth=minimum,savedWidth=baseline+0.5,widthSteps=true,discardPreservedSource=true,preview=true,productionSave=true};
        }finally {if(window!=null)Close(window);}
    }
    static MainWindow Create(string path)=>new(DefinitionEditorLaunch.Parse(["--edit-definition",path])??throw new IOException("Direct launch not recognized.")) {ReviewDefinitionExports=true,Width=1360,Height=900};
    static JsonElement Project(DefinitionDraft draft,string era){using var json=JsonDocument.Parse(DefinitionSave.ProjectCostsAsync(draft,era).GetAwaiter().GetResult());return json.RootElement.Clone();}
    static void Check(bool value,string message){if(!value)throw new IOException(message);}
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static void CopyFile(string from,string to){Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(from,to,true);}
    static void CopyTree(string from,string to){if(Directory.Exists(from))foreach(string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories))CopyFile(file,Configuration.Within(to,Path.GetRelativePath(from,file)));}
    static IEnumerable<T> Controls<T>(Control owner) where T:Control=>owner.GetVisualDescendants().OfType<T>().Concat(owner.GetLogicalDescendants().OfType<T>()).Distinct();
    static T Named<T>(Control owner,string name) where T:Control=>Controls<T>(owner).SingleOrDefault(c=>c.Name==name)??throw new IOException("Missing "+typeof(T).Name+" named "+name);
    static bool Shown(Control control)=>control.IsVisible&&control.GetLogicalAncestors().OfType<Control>().All(c=>c.IsVisible);
    // Compare authored summary fields, not template-generated button labels that
    // appear in the visual tree only after layout or opening a modal picker.
    static string Summary(Control control)=>control is TextBlock text?text.Text??"":control is Border {Child:Grid grid}
        ?string.Join("\n",grid.Children.OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<TextBlock>()).Select(t=>t.Text))
        :throw new IOException("Unexpected rail summary control: "+control.GetType().Name);
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Wait(Func<bool> done,string error){var end=DateTime.UtcNow.AddSeconds(30);while(!done()&&DateTime.UtcNow<end){Pump();Thread.Sleep(10);}Check(done(),error);}
    static void Close(Window window){if(!window.IsVisible)return;window.Close();Pump();foreach(var child in window.OwnedWindows.ToArray()){var discard=Controls<Button>(child).FirstOrDefault(b=>b.Content?.ToString()=="Discard changes");if(discard!=null)Click(discard);else child.Close();}}
}
