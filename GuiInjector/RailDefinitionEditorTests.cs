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
        ("rails","rail_tunel"),("rail_bridges","rail_bridge"),("rail_bridges","rail_bridge_curved"),("rail_bridges","rail_bridge_monorail")];

    internal static int Run(string runtime,string output)
    {
        runtime=Path.GetFullPath(runtime);output=Path.GetFullPath(output);
        Check(!Path.Exists(output)&&!output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Use a new isolated output directory.");
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul"),liveRoot=Path.Combine(runtime,"config/infrastructure"),root=Path.Combine(copyRuntime,"config/infrastructure");
        var sources=Samples.Select(s=>(Sample:s,Source:InfrastructureDefinitions.Read(liveRoot,s.Family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==s.Id))).ToArray();
        var protectedFiles=sources.SelectMany(s=>Directory.EnumerateFiles(Path.GetDirectoryName(s.Source.Path)!,"*",SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(liveRoot,"rails/profiles"),"*",SearchOption.AllDirectories)).Distinct().ToDictionary(p=>p,Hash);
        Directory.CreateDirectory(output);
        CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
        CopyTree(Path.Combine(runtime,"vfx/launcher"),Path.Combine(copyRuntime,"vfx/launcher"));
        foreach(string directory in Directory.EnumerateDirectories(liveRoot)) {
            string name=Path.GetFileName(directory),relative=name is "_profiles" or "connections"?name:Path.Combine(name,"profiles");
            CopyTree(Path.Combine(liveRoot,relative),Path.Combine(root,relative));
        }
        foreach(var entry in sources)CopyTree(Path.GetDirectoryName(entry.Source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path)))!);
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),copyMedia=Path.Combine(game,"media_soviet");Directory.CreateDirectory(copyMedia);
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
                    string selectedClass=original.Get("RAIL_CLASS")=="CONVENTIONAL_WOOD"?"CONVENTIONAL_CONCRETE":original.Get("RAIL_CLASS")=="CONVENTIONAL_CONCRETE"?"CONVENTIONAL_WOOD":original.Get("RAIL_CLASS")!;
                    var old=Project(original,"old");var late=Project(original,"late");
                    Check(old.GetProperty("base").GetRawText()==late.GetProperty("base").GetRawText()&&original.Text==untouched&&!original.Dirty,"Era preview changed authored rail recipe.");
                    Check(late.GetProperty("total").GetArrayLength()>0,"Rail cost projection is empty.");
                    window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;window.Show();Wait(()=>Controls<TabControl>(window).Any(t=>t.Name=="RailDefinitionTabs"),"Rail tabs did not open: "+sample.Id);
                    var tabs=Named<TabControl>(window,"RailDefinitionTabs");
                    Check(tabs.ItemCount==2&&tabs.SelectedIndex==0&&Shown(Named<StackPanel>(window,"RailLineSettings")),"Rail did not open settings tab.");
                    Check(!Shown(Named<StackPanel>(window,"RailConstructionPage")),"Construction tab is initially visible.");
                    var advanced=Controls<Button>(window).Single(b=>b.Content is TextBlock t&&t.Text?.EndsWith("Advanced settings",StringComparison.Ordinal)==true);
                    var advancedBody=((StackPanel)advanced.Parent!).Children.OfType<StackPanel>().Last();Check(!advancedBody.IsVisible,"Advanced settings starts expanded.");
                    Check(Shown(Named<RailDefinitionModelCards>(window,"RailDefinitionModelCards")),"Rail model cards are absent.");
                    var inherited=Named<Expander>(window,"InheritedRailAssets");Check(!inherited.IsExpanded,"Inherited assets must start collapsed.");inherited.IsExpanded=true;Pump();
                    Check(Controls<TextBlock>(inherited).Any(t=>t.Text?.StartsWith("Inherited from rail class",StringComparison.Ordinal)==true),"Inherited model/material provenance is absent.");
                    Click(Named<Button>(window,"EditDefinitionRailAssets"));
                    Check(advancedBody.IsVisible&&Controls<Expander>(advancedBody).Any(e=>e.Header?.ToString()=="Models & textures"&&e.IsExpanded),"Edit/import assets did not expose advanced model controls.");
                    foreach(var field in Controls<TextBox>(advancedBody).Where(c=>c.IsEffectivelyEnabled&&!c.IsReadOnly&&!string.IsNullOrEmpty(c.Name)))
                        Check(original.Get(field.Name!)!=null,"Rail Advanced invented an unauthored property: "+field.Name);
                    if(sample.Family=="rail_bridges") {
                        Check(Named<TextBox>(window,"InheritedBridgeGrade").IsReadOnly&&Named<TextBox>(window,"InheritedBridgeRadius").IsReadOnly,"Class bridge limits must be read-only.");
                        Check(Named<CheckBox>(window,"CURVED_ALIGNMENT").IsChecked==(original.Get("CURVED_ALIGNMENT")!=null),"Curved bridge classification changed on open.");
                    }
                    var classes=Named<ComboBox>(window,"Railclass");
                    classes.SelectedIndex=classes.Items.Cast<object>().Select((item,index)=>(item,index)).Single(v=>v.item.ToString()!.EndsWith("("+selectedClass+")",StringComparison.Ordinal)).index;Pump();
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
        }finally {Check(protectedFiles.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Rail input files were modified.");}
        File.WriteAllText(Path.Combine(output,"rail-editor-results.json"),JsonSerializer.Serialize(new {passed,failures},new JsonSerializerOptions {WriteIndented=true}));
        Check(failures.Count==0,string.Join(Environment.NewLine,failures));return 0;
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
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Wait(Func<bool> done,string error){var end=DateTime.UtcNow.AddSeconds(30);while(!done()&&DateTime.UtcNow<end){Pump();Thread.Sleep(10);}Check(done(),error);}
    static void Close(Window window){if(!window.IsVisible)return;window.Close();Pump();foreach(var child in window.OwnedWindows.ToArray()){var discard=Controls<Button>(child).FirstOrDefault(b=>b.Content?.ToString()=="Discard changes");if(discard!=null)Click(discard);else child.Close();}}
}
