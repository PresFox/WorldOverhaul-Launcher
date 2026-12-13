using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

// Current installed definitions are inputs only. All editor exports and native
// parser commits happen in the newly-created fixture under --output.
internal static class UtilityDefinitionEditorTests
{
    static readonly (string Family,string Id,string Scalar,string Model)[] Samples = [
        ("pipes","waterpipe_1","EFFECTIVE_RADIUS","PRIMARY_MODEL"),
        ("pipes","sewagepipe_1","EFFECTIVE_RADIUS","PRIMARY_MODEL"),
        ("heating","heating_pipe_small","CAPACITY","HEATING_MODEL"),
        ("industrial_pipes","pipe","MIN_CURVE_RADIUS","INDUSTRIAL_PIPE_MODEL"),
        ("conveyors","bulk","MINIMUM_RADIUS","CONVEYOR_MODEL"),
        ("conveyors","conveyor","MINIMUM_RADIUS","CONVEYOR_MODEL"),
        ("fences","fence_prefab","VERTICAL_OFFSET","FENCE_MODEL"),
        ("fences","fence_plank_free","VERTICAL_OFFSET","FENCE_MODEL")];

    internal static int Run(string runtime,string output)
    {
        runtime=Path.GetFullPath(runtime);output=Path.GetFullPath(output);
        Check(!Path.Exists(output)&&!output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Use a new output directory outside the runtime.");
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul");
        string liveRoot=Path.Combine(runtime,"config/infrastructure"),root=Path.Combine(copyRuntime,"config/infrastructure");
        var sources=Samples.Select(s=>(Sample:s,Source:InfrastructureDefinitions.Read(liveRoot,s.Family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==s.Id))).ToArray();
        var protectedFiles=sources.SelectMany(s=>Directory.EnumerateFiles(Path.GetDirectoryName(s.Source.Path)!,"*",SearchOption.AllDirectories)).Distinct().ToDictionary(p=>p,Hash);
        Directory.CreateDirectory(output);
        CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
        foreach(string directory in Directory.EnumerateDirectories(liveRoot)) {
            string name=Path.GetFileName(directory);
            string relative=name is "_profiles" or "connections"?name:Path.Combine(name,"profiles");
            CopyTree(Path.Combine(liveRoot,relative),Path.Combine(root,relative));
        }
        foreach(var sample in sources)CopyTree(Path.GetDirectoryName(sample.Source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,sample.Source.Path)))!);
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),copyMedia=Path.Combine(game,"media_soviet");
        Directory.CreateDirectory(copyMedia);
        foreach(string mtl in Directory.EnumerateFiles(game,"*.mtl",SearchOption.AllDirectories).ToArray())
            foreach(Match match in Regex.Matches(File.ReadAllText(mtl),@"(?mi)^[ \t]*\$TEXTURE(?:_NOMIP)?[ \t]+\d+[ \t]+(\S+)")) {
                string relative=match.Groups[1].Value,source=Configuration.Within(media,relative);
                if(File.Exists(source))CopyFile(source,Configuration.Within(copyMedia,relative));
            }
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
        var evidence=new List<object>();
        var failures=new List<string>();
        try {
            foreach(var entry in sources) {
                var sample=entry.Sample;
                string path=Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path));
                DefinitionDraft Open()=>new(root,sample.Family,InfrastructureDefinitions.Parse(path,File.ReadAllText(path),sample.Family)!);
                bool staleFence=sample.Id=="fence_prefab";
                if(staleFence)File.WriteAllText(path,ConstructionBaseEdit.Set(File.ReadAllText(path),0,0,12345m));
                var original=Open();string untouched=original.Text;
                if(staleFence)
                    Check(Prices(untouched).Contains(("$COST_RESOURCE","workers 12345"))&&
                        !Prices(original.PreviewText()).Contains(("$COST_RESOURCE","workers 12345")),
                        "Opening the fence did not replace its deliberately stale worker price.");
                bool instant=original.Get("INSTANT_CONSTRUCTION")!=null;
                Check(instant==(sample.Id=="fence_plank_free"),"Unexpected instant-construction fixture: "+sample.Id);
                var before=Project(original,"default");var old=Project(original,"old");
                Check(before.GetProperty("base").GetRawText()==old.GetProperty("base").GetRawText(),"Era changed base recipe: "+sample.Id);
                Check(original.Text==untouched&&!original.Dirty,"Opening costs dirtied definition: "+sample.Id);
                // Instant construction is metadata; its authored recipe can remain
                // present for a later non-instant definition. Do not equate that
                // recipe with what the running game charges for this fence.
                if(!instant)Check(before.GetProperty("total").GetArrayLength()>0,"Priced utility has no projected recipe: "+sample.Id);

                var request=DefinitionEditorLaunch.Parse(["--edit-definition",path])??throw new IOException("Direct launch not recognized.");
                var window=new MainWindow(request) {ReviewDefinitionExports=true,Width=1360,Height=900};
                bool closed=false;window.Closed+=(_,_)=>closed=true;
                string selected=original.Get(sample.Model)!;
                try {
                    window.Show();Wait(()=>window.GetVisualDescendants().OfType<TabControl>().Any(t=>t.Name=="UtilityDefinitionTabs"),"Utility editor did not open: "+sample.Id);
                    var tabs=Named<TabControl>(window,"UtilityDefinitionTabs");
                    Check(tabs.ItemCount==2&&tabs.SelectedIndex==0,"Utility must open Line settings, including a free fence.");
                    Check(Shown(Named<StackPanel>(window,"UtilityLineSettings"))&&!Shown(Named<StackPanel>(window,"UtilityConstructionPage")),"Wrong initial tab content.");
                    Check(Named<TextBox>(window,"DefinitionName").Text==entry.Source.Name,"Wrong definition opened.");
                    Check(Named<UtilityDefinitionModelCard>(window,"UtilityDefinitionModelCard").IsEffectivelyVisible,"Model card is absent.");
                    Check(!window.GetVisualDescendants().OfType<ComboBox>().Any(c=>c.Name==sample.Model),"Raw model combo leaked into utility settings.");
                    var advanced=Controls<Button>(window).SingleOrDefault(b=>b.Content is TextBlock t&&t.Text?.EndsWith("Advanced settings",StringComparison.Ordinal)==true)
                        ??throw new IOException("Advanced heading missing. Buttons: "+string.Join(" | ",Controls<Button>(window).Select(b=>b.Content is TextBlock t?t.Text:b.Content?.ToString())));
                    var advancedBody=((StackPanel)advanced.Parent!).Children.OfType<StackPanel>().Last();
                    Check(!advancedBody.IsVisible,"Advanced settings must start collapsed.");
                    Click(advanced);Check(advancedBody.IsVisible,"Advanced heading does not expand.");Click(advanced);
                    foreach(var field in Controls<TextBox>(advancedBody).Where(c=>!string.IsNullOrEmpty(c.Name)))
                        Check(original.Get(field.Name!)!=null,"Advanced settings invented an unauthored/default property: "+field.Name);
                    if(!instant&&sample.Family!="conveyors")
                    {
                        tabs.SelectedIndex=1;Pump();
                        RoadConstructionUiTests.CheckBasePrices(window,original.PreviewText());
                        tabs.SelectedIndex=0;Pump();
                    }
                    Check(File.ReadAllText(path)==untouched,"Opening/tabs wrote the definition.");
                    var value=Named<TextBox>(window,sample.Scalar);
                    string changed=sample.Scalar=="VERTICAL_OFFSET"?"-0.125":sample.Scalar=="CAPACITY"?"1100":sample.Scalar=="EFFECTIVE_RADIUS"?"0.45":"12";
                    value.Text=changed;Named<TextBox>(window,"DefinitionName").Text=entry.Source.Name+" regression";Pump();
                    var options=DefinitionCatalogueReferences.Read(copyRuntime,sample.Family,sample.Model,original.Get("NETWORK_KIND"),original.Text);
                    var replacement=staleFence?options.Single(o=>o.Id=="fence_1"):
                        options.FirstOrDefault(o=>o.Id!=selected)??options.First(o=>o.Id==selected);
                    Click(Named<Button>(window,"ChangeUtilityModel_"+sample.Model));
                    Wait(()=>window.OwnedWindows.Any(w=>w.Name=="UtilityModelPicker"),"Model picker did not open.");
                    var picker=window.OwnedWindows.Single(w=>w.Name=="UtilityModelPicker");
                    var option=Controls<Button>(picker).First(b=>(AutomationProperties.GetName(b)??"").StartsWith(replacement.Name+" ",StringComparison.Ordinal));
                    Click(option);Click(Named<Button>(picker,"SelectUtilityModel"));Wait(()=>!picker.IsVisible,"Model picker did not close.");selected=replacement.Id;
                    Check(string.IsNullOrEmpty(Named<TextBlock>(window,"DefinitionEditorError").Text),"Model selection failed: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                    tabs.SelectedIndex=1;Pump();
                    Check(!Shown(Named<StackPanel>(window,"UtilityLineSettings"))&&Shown(Named<StackPanel>(window,"UtilityConstructionPage")),"Cost tab routing failed.");
                    var expectedDraft=Open();
                    expectedDraft.Set(sample.Model,selected);
                    expectedDraft.Set(sample.Scalar,changed);
                    string expectedRecipe=expectedDraft.PreviewText();
                    if(staleFence)
                        Check(!Prices(expectedRecipe).SequenceEqual(Prices(original.PreviewText()))&&
                            Prices(expectedRecipe).Any(row=>row.Item1=="$COST_RESOURCE"&&row.Item2.StartsWith("boards ",StringComparison.Ordinal))&&
                            !Prices(expectedRecipe).Any(row=>row.Item1=="$COST_RESOURCE"&&row.Item2.StartsWith("prefabpanels ",StringComparison.Ordinal)),
                            "The replacement plank fence did not price boards instead of prefab panels.");
                    if(!instant)Named<Slider>(window,"CostModifier").Value=150;
                    if(sample.Family=="conveyors")
                        Check(!Controls<NumericUpDown>(window).Any(c=>c.Name?.StartsWith("BaseCost",StringComparison.Ordinal)==true),
                            "Catalogue-owned conveyor recipe showed definition price fields.");
                    else if(!instant)
                        RoadConstructionUiTests.CheckBasePrices(window,expectedRecipe);
                    if(staleFence)
                    {
                        Click(Named<Button>(window,"ResetConstructionCosts"));
                        var modifier=Named<Slider>(window,"CostModifier");
                        Check(modifier.Value==100,"Reset did not return the cost modifier to 100 percent.");
                        RoadConstructionUiTests.CheckBasePrices(window,expectedRecipe);
                        modifier.Value=150;Pump();
                    }
                    tabs.SelectedIndex=0;Pump();Check(Named<TextBox>(window,sample.Scalar).Text==changed,"Tab routing lost scalar edit.");
                    var save=Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save");
                    Wait(()=>save.IsEnabled,"Save remains disabled: "+sample.Id);Click(save);Wait(()=>closed,"Review Save did not close: "+sample.Id);
                    string review=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"_injector.bak");
                    Check(File.ReadAllText(path)==untouched,"Review export changed source fixture.");
                    string reviewed=File.ReadAllText(review);
                    Check(InfrastructureEdit.Value(reviewed,sample.Model)==selected&&InfrastructureEdit.Value(reviewed,sample.Scalar)==changed,"UI export lost model/scalar edits.");
                    var draft=Open();draft.Text=reviewed;
                    // This is the production parser/staging/commit entrypoint, within the fixture.
                    string committed=DefinitionSave.Prepare(draft).Commit();
                    Check(Path.GetFullPath(committed).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Production Save returned another path: "+committed+" instead of "+path);
                    var reopened=Open();Check(!reopened.Dirty&&reopened.Get(sample.Scalar)==changed&&reopened.Get(sample.Model)==selected,"Saved edit did not reopen cleanly.");
                    Check((reopened.Get("INSTANT_CONSTRUCTION")!=null)==instant,"Save changed instant construction.");
                    if(!instant)Check(reopened.Get("COST_BUILD_MODIFY")=="1.5","Cost modifier did not roundtrip.");
                    Check(reopened.Get("INTERNAL_NAME")==sample.Id,"Save changed identity.");
                    Check(Prices(expectedRecipe).SequenceEqual(Prices(reviewed)),
                        "Review export did not use the selected model's catalogue recipe.");
                    Check(Prices(reviewed).SequenceEqual(Prices(reopened.Text)),
                        "Production Save changed the reviewed catalogue recipe.");
                    _=Project(reopened,"default");
                    evidence.Add(new {sample.Family,sample.Id,instant,modelBefore=original.Get(sample.Model),modelAfter=selected,modelChanged=original.Get(sample.Model)!=selected,scalar=sample.Scalar,changed,uiReview=true,productionSave=true});
                    Console.WriteLine("PASS utility UI and production save/reopen: "+sample.Id);
                }catch(Exception error){failures.Add(sample.Id+": "+error.Message);Console.WriteLine("FAIL "+sample.Id+": "+error);}
                finally {Close(window);}
            }
        }finally {Check(protectedFiles.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"An input definition/asset was changed.");}
        File.WriteAllText(Path.Combine(output,"utility-editor-results.json"),JsonSerializer.Serialize(new {passed=evidence,failures},new JsonSerializerOptions {WriteIndented=true}));
        Check(failures.Count==0,string.Join(Environment.NewLine,failures));
        return 0;
    }
    static IEnumerable<(string,string)> Prices(string text)=>InfrastructureDefinitions.Directives(text)
        .Where(d=>d.Key is "$PHASE" or "$COST_RESOURCE" or "$SHOW" or "$AMOUNT_BASIS");
    static JsonElement Project(DefinitionDraft draft,string era){using var json=JsonDocument.Parse(DefinitionSave.ProjectCostsAsync(draft,era).GetAwaiter().GetResult());return json.RootElement.Clone();}
    static void Check(bool value,string message){if(!value)throw new IOException(message);}
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static void CopyFile(string from,string to){Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(from,to,true);}
    static void CopyTree(string from,string to){if(Directory.Exists(from))foreach(string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories))CopyFile(file,Configuration.Within(to,Path.GetRelativePath(from,file)));}
    static IEnumerable<T> Controls<T>(Control owner) where T:Control=>owner.GetVisualDescendants().OfType<T>().Concat(owner.GetLogicalDescendants().OfType<T>()).Distinct();
    static T Named<T>(Control owner,string name) where T:Control=>Controls<T>(owner).SingleOrDefault(c=>c.Name==name)??throw new IOException("Missing "+typeof(T).Name+" named "+name);
    // Hidden tab content may not have a visual parent until it is first shown.
    static bool Shown(Control control)=>control.IsVisible&&control.GetLogicalAncestors().OfType<Control>().All(c=>c.IsVisible);
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Wait(Func<bool> done,string error){var end=DateTime.UtcNow.AddSeconds(30);while(!done()&&DateTime.UtcNow<end){Pump();Thread.Sleep(10);}Check(done(),error);}
    static void Close(Window window){if(!window.IsVisible)return;window.Close();Pump();foreach(var child in window.OwnedWindows.ToArray()){var discard=child.GetVisualDescendants().OfType<Button>().FirstOrDefault(b=>b.Content?.ToString()=="Discard changes");if(discard!=null)Click(discard);else child.Close();}}
}
