using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    private static void Check(bool value,string message){if(!value)throw new IOException(message);}
    private static Dictionary<string,string> Hashes(string folder)=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(folder,p),p=>{using var f=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(f));});
    private static bool Equal(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static void CopyTree(string from,string to){foreach(string p in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories)){string target=Configuration.Within(to,Path.GetRelativePath(from,p));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(p,target);}}
    internal static int Run(string[] args)
    {
        try {
            string runtime=Path.GetFullPath(Program.Argument(args,"--runtime-root")??throw new IOException("--runtime-root required"));
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new IOException("--output required"));
            if(Directory.Exists(output)||output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Use a new output folder outside the live runtime.");
            string liveRoot=Path.Combine(runtime,"config/infrastructure"),game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul"),root=Path.Combine(copyRuntime,"config/infrastructure");
            if(args.Contains("--catalogue-preparation-only")) { TestCataloguePreparation(root); return 0; }
            var before=Hashes(liveRoot);Directory.CreateDirectory(output);
            try {
                CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
                foreach(string p in new[]{"_profiles","rails/profiles"})CopyTree(Path.Combine(liveRoot,p),Path.Combine(root,p));
                var samples=new[]{("roads","road_asphalt_divided"),("road_bridges","road_bridge_prefab"),("footpaths","pedestrianway_brick")};
                var copied=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var (family,id) in args.Contains("--sleeper-material-only")?OtherSamples.Where(s=>s.Family=="rails"):args.Contains("--foot-bridges-only")?OtherSamples.Where(s=>s.Family=="foot_bridges"):(args.Contains("--content-library-only")||args.Contains("--surface-library-only"))?samples:args.Contains("--light-picker-only")?samples.Where(s=>s.Item1!="road_bridges"):samples.Concat(OtherSamples).Concat(new[]{("rails","rail_eletric"),("rail_bridges","rail_bridge_t")})) {
                    var candidates=InfrastructureDefinitions.Read(liveRoot,family).Where(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==id);
                    var source=(args.Contains("--light-picker-only")||args.Contains("--surface-library-only")||args.Contains("--content-library-only"))?candidates.First():candidates.Single();
                    if(copied.Add(Path.GetDirectoryName(source.Path)!))CopyTree(Path.GetDirectoryName(source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,source.Path)))!);
                }
                // Some native utilities intentionally resolve models/icons from
                // media_soviet instead of shipping a copy beside each definition.
                string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
                var nativeNames=Directory.EnumerateFiles(root,"*.ini",SearchOption.AllDirectories)
                    .SelectMany(p=>InfrastructureDefinitions.Directives(File.ReadAllText(p)))
                    .SelectMany(d=>d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
                    .Where(n=>new[]{".png",".dds",".mtl",".nmf"}.Contains(Path.GetExtension(n),StringComparer.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach(string relative in new[]{"paths","editor/models","editor","buildings",""})
                    foreach(string name in nativeNames) {
                        if(Path.GetFileName(name)!=name)continue;
                        string source=Path.Combine(media,relative,name);if(!File.Exists(source))continue;
                        string target=Configuration.Within(Path.Combine(game,"media_soviet"),Path.Combine(relative,name));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,true);
                    }
                // Native $TEXTURE references remain media-relative; copy those inputs
                // once so every parser invocation is isolated from the live files.
                foreach(string mtl in Directory.EnumerateFiles(game,"*.mtl",SearchOption.AllDirectories).ToArray())
                    foreach(Match m in Regex.Matches(File.ReadAllText(mtl),@"(?mi)^\s*\$TEXTURE(?:_NOMIP)?\s+\d+\s+(\S+)")) {
                        string relative=m.Groups[1].Value;
                        string source=Configuration.Within(Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),relative);
                        if(!File.Exists(source))continue;
                        string target=Configuration.Within(Path.Combine(game,"media_soviet"),relative);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,true);
                    }
                if(args.Contains("--sleeper-material-only")) {
                    var source=InfrastructureDefinitions.Read(root,"rails").Single();
                    var draft=new DefinitionDraft(root,"rails",source);
                    string name=draft.Get("SLEEPER_MESH_MATERIAL")!;
                    string path=Configuration.Within(draft.AssetFolder,name);
                    var material=new SleeperMaterial(path,game);
                    material.Appearance.SpecularPower=47;material.Appearance.DiffuseStrength=.65;
                    draft.LayoutAssets[name]=material.Serialize();draft.MaterialOriginals[name]=material.Original;
                    Check(draft.Dirty,"Material-only draft must be dirty");draft.Save();
                    var reopened=new SleeperMaterial(path,game);
                    Check(reopened.Appearance.SpecularPower==47&&Math.Abs(reopened.Appearance.DiffuseStrength-.65)<.000001,"Parser-validated sleeper MTL save/reopen");
                    Console.WriteLine("PASS sleeper MTL: isolated launcher-parser Save and reopen; live assets unchanged.");return 0;
                }
                if(args.Contains("--surface-library-only")) {TestSurfaceLibrarySave(root,copyRuntime,runtime);return 0;}
                if(args.Contains("--content-library-only")) {TestRoadContentLibrarySave(root,copyRuntime,runtime);return 0;}
                if(args.Contains("--light-picker-only")) {TestLightSaves(root,copyRuntime);return 0;}
                if(args.Contains("--bridge-limits-only")) {TestBridgeLimits(root);return 0;}
                if(args.Contains("--bridge-library-only")) {TestBridgeLibrary(root,copyRuntime,output);return 0;}
                if(args.Contains("--divider-barriers-only")) {TestDividerBarriers(root,copyRuntime);return 0;}
                if(args.Contains("--foot-bridges-only")) {TestOtherFamilies(root,copyRuntime,output,true);return 0;}
                var catalogue=new RoadCatalogue(copyRuntime);
                foreach(var (family,id) in samples) {
                    var definition=InfrastructureDefinitions.Read(root,family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==id);string folder=Path.GetDirectoryName(definition.Path)!;
                    DefinitionDraft Open(){var d=new DefinitionDraft(root,family,InfrastructureDefinitions.Parse(definition.Path,File.ReadAllText(definition.Path),family)!);d.Layout=new RoadLayoutDraft(d,catalogue);return d;}
                    var draft=Open();var model=draft.Layout!;string firstSurface=model.Lanes[0].Surface;
                    var replacement=catalogue.Surfaces.First(s=>s.Id=="gravel_lane");
                    File.WriteAllText(Path.Combine(folder,"keep-notes.txt"),"user notes");File.WriteAllText(Path.Combine(folder,"keep_original.bak"),"original backup");
                    File.WriteAllBytes(Path.Combine(folder,"obsolete.dds"),[1,2,3]);File.WriteAllBytes(Path.Combine(folder,"old.nmfdebug"),[1]);
                    // Existing same-named material must be replaced with the catalogue bytes.
                    File.WriteAllText(Path.Combine(folder,Path.GetFileName(replacement.Material)),"outdated material");
                    model.Lanes[0].Surface=replacement.Id;model.SetLight("LEFT",true);model.Apply();if(model.Bridge){model.BridgeWidth=model.RequiredBridgeWidth;model.Apply();}
                    if(model.Bridge){draft.SetBridgeLimit("BRIDGE_MAXIMUM_GRADE","0");draft.SetBridgeLimit("BRIDGE_MINIMUM_RADIUS","85.5");model.Apply();Check(draft.Get("BRIDGE_MAXIMUM_GRADE")=="0"&&draft.Get("BRIDGE_MINIMUM_RADIUS")=="85.5","Layout apply lost bridge limits");}
                    draft.Set("COST_BUILD_MODIFY","1.3");using(var renderer=new RoadLayoutRenderer())draft.GeneratedLayoutIcon=renderer.Icon(model);
                    string result=draft.Save();Check(result==definition.Path,"Save did not replace the live INI");
                    Check(!File.Exists(Path.Combine(folder,"obsolete.dds"))&&!File.Exists(Path.Combine(folder,"old.nmfdebug")),"obsolete assets remain");
                    Check(File.ReadAllText(Path.Combine(folder,"keep-notes.txt"))=="user notes"&&File.ReadAllText(Path.Combine(folder,"keep_original.bak"))=="original backup","notes/backups were removed");
                    Check(File.ReadAllBytes(Path.Combine(folder,Path.GetFileName(replacement.Material))).SequenceEqual(File.ReadAllBytes(replacement.Material)),"catalogue filename/material not preserved");
                    Check(RoadText.Get(File.ReadAllText(result),"ICON")=="icon.png"&&File.Exists(Path.Combine(folder,"icon.png")),"generated icon not saved as icon.png");
                    Check(!File.ReadAllText(result).Contains("layout_"),"hashed layout names were exported");
                    if(family=="roads")Check(File.Exists(Path.Combine(folder,"barrier.nmf"))&&File.Exists(Path.Combine(folder,"barrier.dds")),"unrelated mesh/material dependency removed");
                    var reopened=Open();Check(!reopened.Dirty,"saved definition reopened dirty");
                    if(model.Bridge)Check(reopened.Get("BRIDGE_MAXIMUM_GRADE")=="0"&&reopened.Get("BRIDGE_MINIMUM_RADIUS")=="85.5","Parser-validated save lost bridge limits");
                    reopened.Layout!.Lanes[0].Surface=firstSurface;reopened.Layout.Apply();reopened.Save();
                    Check(!File.Exists(Path.Combine(folder,Path.GetFileName(replacement.Material))),"second save did not remove replaced surface");
                    Console.WriteLine("PASS "+family+": live save/parser, canonical filenames/overwrite, dependency cleanup, preserved backups/mesh, clean reopen and second save.");
                    void Reject(Action<DefinitionDraft> change,string label,bool locked=false) {
                        var rejected=Open();change(rejected);var snapshot=Hashes(folder);bool failed=false;
                        FileStream? held=locked?new FileStream(Path.Combine(folder,"icon.png"),FileMode.Open,FileAccess.Read,FileShare.Read):null;
                        try {rejected.Save();}catch(IOException e){failed=true;File.WriteAllText(Path.Combine(output,family+"-"+label+".txt"),e.ToString());}finally{held?.Dispose();}
                        Check(failed,"save accepted "+label);Check(Equal(snapshot,Hashes(folder)),"failed save changed files: "+label);
                    }
                    Reject(d=>d.Text=Regex.Replace(d.Text,@"(?m)^\$WIDTH[^\r\n]*","$WIDTH invalid"),"invalid-token");
                    if(model.Bridge) {
                        Reject(d=>d.Set("BRIDGE_MINIMUM_RADIUS","0"),"zero-turn-radius");
                        Reject(d=>d.Set("BRIDGE_MAXIMUM_GRADE","-1"),"negative-bridge-grade");
                        var defaults=Open();defaults.SetBridgeLimit("BRIDGE_MAXIMUM_GRADE","");defaults.SetBridgeLimit("BRIDGE_MINIMUM_RADIUS","");defaults.Layout!.Apply();defaults.Save();
                        Check(Open().Get("BRIDGE_MAXIMUM_GRADE")==null&&Open().Get("BRIDGE_MINIMUM_RADIUS")==null,"Clearing bridge limits did not restore omitted defaults");
                    }
                    Reject(d=>{var lane=d.Layout!.Lanes[0];d.Layout.Lanes[0].Surface=replacement.Id;d.Layout.Apply();string name=Path.GetFileName(replacement.Material);d.LayoutAssets[name]=Encoding.UTF8.GetBytes("$SUBMATERIAL test\n$TEXTURE_MTL 0 missing.dds\n$TEXTURE_MTL 1 missing.dds\n$TEXTURE_MTL 2 missing.dds\n$END\n");},"missing-dependency");
                    Reject(d=>{d.Layout!.Lanes[0].Surface=replacement.Id;d.Layout.Lights.Clear();d.Layout.Apply();using var r=new RoadLayoutRenderer();d.GeneratedLayoutIcon=r.Icon(d.Layout);},"locked-icon-rollback",true);
                    Console.WriteLine("PASS "+family+": parser rejects invalid INI/missing material dependency without writes; locked-file rollback restores all files.");
                }
                TestOtherFamilies(root,copyRuntime,output);
                TestMatchingBridges(root,copyRuntime,output);
                SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
                Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
                var window=new MainWindow(game);window.Show();Dispatcher.UIThread.RunJobs();
                try {
                    foreach(var family in new[]{"roads","rails","heating"}) {
                    var source=InfrastructureDefinitions.Read(root,family).First();
                    var completed=window.EditInfrastructure(root,family,source);Dispatcher.UIThread.RunJobs();
                    var editorHost=RoadEditorWindowTests.EditorHost(window);
                    var name=RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="DefinitionName");name.Text="Saved through the editor";Dispatcher.UIThread.RunJobs();
                    int bridgeCount=InfrastructureDefinitions.Read(root,"road_bridges").Count;
                    if(family=="roads") {
                        // Change the pedestrian width so the saved road has no existing match.
                        var editor=RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<RoadLayoutEditor>().Single();
                        editor.Model.Lanes[0].Width=2.7;editor.Model.Apply();
                        var unsaved=Hashes(Path.GetDirectoryName(source.Path)!);
                        RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
                        var canceled=RoadEditorWindowTests.OwnedWindows(window).OfType<RoadIconDialog>().Single();
                        using(var capture=new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(600,205),new Avalonia.Vector(96,96))){capture.Render(canceled);capture.Save(Path.Combine(output,"road-icon-dialog.png"));}
                        canceled.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CancelRoadIconSave").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
                        Check(!completed.IsCompleted&&editorHost.IsEnabled&&Equal(unsaved,Hashes(Path.GetDirectoryName(source.Path)!)),"canceling icon prompt saved files or left editor locked");
                    }
                    RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(family=="roads") {
                        Dispatcher.UIThread.RunJobs();var iconDialog=RoadEditorWindowTests.OwnedWindows(window).OfType<RoadIconDialog>().Single();
                        Check(File.ReadAllText(source.Path)==source.Original,"road was saved before icon choice");
                        iconDialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="GenerateRoadIconAndSave").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
                    }
                    Check(!editorHost.IsEnabled,"Save did not lock editing during asynchronous validation");
                    var deadline=DateTime.UtcNow.AddSeconds(35);
                    bool offered=false;
                    while(!completed.IsCompleted&&DateTime.UtcNow<deadline){Dispatcher.UIThread.RunJobs();if(!offered&&RoadEditorWindowTests.OwnedWindows(window).OfType<MatchingBridgeDialog>().Any()){offered=true;ExerciseMatchingDialog(window,output);}Thread.Sleep(10);}
                    Dispatcher.UIThread.RunJobs();
                    string? error=RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t=>t.Name=="DefinitionEditorError")?.Text;
                    Check(completed.IsCompletedSuccessfully&&completed.Result&&window.IsEnabled,"Asynchronous Save failed: "+error);
                    Check(RoadText.Get(File.ReadAllText(source.Path),"NAME_STR")=="Saved through the editor","UI save did not update the live INI");
                    if(family=="roads") {
                        Check(offered&&InfrastructureDefinitions.Read(root,"road_bridges").Count==bridgeCount+2,"Save did not offer/create both selected bridge types");
                        var road=MatchingBridge.Open(root,source.Path,catalogue);Check(MatchingBridge.Exists(road),"created bridges not matched after Save");
                        using(var renderer=new RoadLayoutRenderer())Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source.Path)!,"icon.png")).SequenceEqual(renderer.Icon(road)),"Generate and save did not publish current road icon");
                        var again=window.EditInfrastructure(root,family,InfrastructureDefinitions.Parse(source.Path,File.ReadAllText(source.Path),family)!);Dispatcher.UIThread.RunJobs();
                        RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        deadline=DateTime.UtcNow.AddSeconds(35);while(!again.IsCompleted&&DateTime.UtcNow<deadline){Dispatcher.UIThread.RunJobs();Check(!RoadEditorWindowTests.OwnedWindows(window).OfType<MatchingBridgeDialog>().Any()&&!RoadEditorWindowTests.OwnedWindows(window).OfType<RoadIconDialog>().Any(),"unchanged road prompted again");Thread.Sleep(10);}
                        Check(again.IsCompletedSuccessfully&&again.Result,"second road save failed");
                        int createdCount=InfrastructureDefinitions.Read(root,"road_bridges").Count;
                        var skipped=window.EditInfrastructure(root,family,InfrastructureDefinitions.Parse(source.Path,File.ReadAllText(source.Path),family)!);Dispatcher.UIThread.RunJobs();
                        var skipEditor=RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<RoadLayoutEditor>().Single();skipEditor.Model.Lanes[0].Width=3.1;skipEditor.Model.Apply();
                        byte[] keepIcon=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source.Path)!,"icon.png"));
                        RoadEditorWindowTests.EditorHost(window).GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();RoadEditorWindowTests.OwnedWindows(window).OfType<RoadIconDialog>().Single().GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="KeepRoadIcon").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        deadline=DateTime.UtcNow.AddSeconds(35);bool skippedOffer=false;
                        while(!skipped.IsCompleted&&DateTime.UtcNow<deadline) {
                            Dispatcher.UIThread.RunJobs();
                            if(RoadEditorWindowTests.OwnedWindows(window).OfType<MatchingBridgeDialog>().FirstOrDefault() is {} dialog) {
                                skippedOffer=true;dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="SkipMatchingBridges").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            }
                            Thread.Sleep(10);
                        }
                        Check(skippedOffer&&skipped.IsCompletedSuccessfully&&skipped.Result&&InfrastructureDefinitions.Read(root,"road_bridges").Count==createdCount,"Not now did not preserve saved road without creating bridges");
                        Check(Math.Abs(MatchingBridge.Open(root,source.Path,catalogue).Lanes[0].Width-3.1)<0.00001,"skipping bridges lost saved road edit");
                        Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source.Path)!,"icon.png")).SequenceEqual(keepIcon),"Save without new icon changed icon bytes");
                        Console.WriteLine("PASS road icon modal: Cancel writes nothing, Generate and save publishes current preview, unchanged save does not prompt, Keep saves layout while preserving icon.");
                        Console.WriteLine("PASS actual Save: missing layout offers modal, two checked types created, existing matching layout suppresses next offer.");
                        Console.WriteLine("PASS Not now: modal skipped, road edit remains saved, no bridge created.");
                    }
                    Console.WriteLine("PASS "+family+": actual editor Save validates asynchronously, prevents concurrent edits and returns to the list after live commit.");
                    }
                }finally{window.Close();}
            } finally {
                bool preserved=Equal(before,Hashes(liveRoot));File.WriteAllText(Path.Combine(output,"preservation.json"),JsonSerializer.Serialize(new{preserved,files=before.Count}));Check(preserved,"Live installation changed during tests");
            }
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
