using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class RoadContentRefreshTests
{
    internal static void Run(string output,string runtime)
    {
        if(Path.Exists(output))throw new IOException("Choose a fresh content refresh test output.");
        string fixture=Path.Combine(output,"WorldOverhaul"),root=Path.Combine(fixture,"vfx/infrastructure/content");
        var sourceHashes=new Dictionary<string,string>();
        foreach(string group in new[]{"lights","props","barriers","tree_holes","poles"}){
            string source=Path.Combine(runtime,"vfx/infrastructure/content",group);
            foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
                sourceHashes[file]=Hash(file);string copy=Path.Combine(root,group,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(copy)!);File.Copy(file,copy);
            }
        }
        string media=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet");
        var dependencies=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"buildings/blankspecular.dds","buildings/blankbump.dds"};
        foreach(string mtl in Directory.GetFiles(root,"*.mtl",SearchOption.AllDirectories))
            foreach(Match match in Regex.Matches(File.ReadAllText(mtl),@"(?im)^\s*\$TEXTURE(?:_NOMIP)?\s+\d+\s+([^\r\n]+)"))dependencies.Add(match.Groups[1].Value.Trim().Trim('"'));
        foreach(string dependency in dependencies){string target=Configuration.Within(Path.Combine(output,"media_soviet"),dependency);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Configuration.Within(media,dependency),target);}
        var library=new RoadContentLibrary(fixture);
        var samplePole=library.Edit(library.Load(RoadContentKind.TramPoles).First());
        samplePole.ActiveData["wire_height"]=17.25;
        var sampleRecipe=new JsonArray(new JsonObject{["phase"]="TEST_PHASE",["cost"]=new JsonObject{["workers"]=1}});
        samplePole.ActiveData["construction_phases"]=sampleRecipe;
        var copiedPole=library.CopyDraft(library.Save(samplePole));
        Check(copiedPole.ActiveData["wire_height"]!.GetValue<double>()==17.25&&JsonNode.DeepEquals(copiedPole.ActiveData["construction_phases"],sampleRecipe),
            "copy keeps its own pole height and recipe");
        var blankPole=library.NewDraft(RoadContentKind.TramPoles);
        foreach(var era in blankPole.Eras.Values)
            Check(era.Data["wire_height"]!.GetValue<double>()==RoadContentLibrary.DefaultWireHeight&&era.Data["construction_phases"]!.AsArray().Count==0,
                "blank pole uses its own defaults in every era");
        foreach(var kind in Enum.GetValues<RoadContentKind>())foreach(var entry in library.Load(kind)){
            Check(entry.IsCustom==!RoadContentLibrary.IsNative(entry.Data),"source classification");
            Check(library.Validate(library.Edit(entry))==null,"current entry validates: "+entry.Id+": "+library.Validate(library.Edit(entry)));
        }
        Check(!RoadContentLibrary.IsNative(new JsonObject{["source"]="Forza",["native"]=true}),"source is authoritative");
        Check(RoadContentLibrary.IsNative(new JsonObject{["source"]="nAtIvE",["native"]=false}),"Native source classification");
        // C3D resolves range indexes through the NMF name table and falls back
        // to the first MTL record. A high range index does not require that many MTL records.
        foreach(string id in new[]{"overhead_pylon_15","overhead_pylon_16"}){
            string nmf=Path.Combine(runtime,"vfx/infrastructure/content/electricity",id,"pylon.nmf");
            sourceHashes[nmf]=Hash(nmf);string importedModel=Path.Combine(output,id+".nmf");File.Copy(nmf,importedModel);
            var parsed=WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(File.ReadAllBytes(importedModel),importedModel);
            Check(parsed.Meshes.SelectMany(m=>m.Ranges).Max(r=>r.MaterialIndex)>=2,"indexed NMF name fixture");
            var fallback=library.CopyDraft(library.Load(RoadContentKind.Lights).First());fallback.ModelPath=importedModel;
            Check(library.Validate(fallback)==null,"native material name fallback accepted: "+id+": "+library.Validate(fallback));
        }
        var prop=library.Load(RoadContentKind.Props).First(e=>e.Data["era"]?["old"]?["material_variants"]!=null);
        var original=Files(prop.Folder);var draft=library.Edit(prop);draft.SelectedEra="old";draft.SelectSeason("winter");
        string imported=Path.Combine(Path.GetDirectoryName(draft.MaterialPath)!,"selected-winter.mtl");
        // Import from a separate source folder, retaining its texture roots.
        string importFolder=Path.Combine(output,"import");Directory.CreateDirectory(importFolder);
        foreach(string file in Directory.GetFiles(Path.GetDirectoryName(draft.MaterialPath)!))File.Copy(file,Path.Combine(importFolder,Path.GetFileName(file)));
        imported=Path.Combine(importFolder,Path.GetFileName(draft.MaterialPath));File.AppendAllText(imported,"\n# independent winter edit\n");
        draft.MaterialPath=imported;draft.Active.MaterialImported=true;
        draft.SelectSeason("grow");draft.SelectSeason("winter");Check(draft.MaterialPath==imported,"season selection retains import");
        draft.ActiveData["construction_phases"]=new JsonArray(new JsonObject{["phase"]="TEST_PHASE",["future_phase"]=17,["cost"]=new JsonObject{["steel"] = .25,["workers"]=1}});
        draft.Data["description"]="Description edit";draft.Data["set"]="Test set";draft.Data["source"]="Replacement supplier";
        var saved=library.Save(draft);var reopen=library.Edit(saved);reopen.SelectedEra="old";reopen.SelectSeason("winter");
        Check(saved.Data.ContainsKey("set")==prop.Data.ContainsKey("set")&&JsonNode.DeepEquals(saved.Data["set"],prop.Data["set"]),"editing preserved the original set");
        Check(JsonNode.DeepEquals(reopen.Data["source"],prop.Data["source"]),"a shared prop keeps its original source on reopen");
        Check(File.ReadAllText(reopen.MaterialPath).Contains("# independent winter edit"),"season MTL saved");
        Check(JsonNode.DeepEquals(saved.Data["era"]!["default"],saved.Data["era"]!["mid"]),"default mirrors Mid");
        foreach(string era in new[]{"mid","late"})Check(JsonNode.DeepEquals(saved.Data["era"]![era],prop.Data["era"]![era]),"other era preserved: "+era);
        foreach(string season in new[]{"grow","harvest"})Check(JsonNode.DeepEquals(saved.Data["era"]!["old"]!["material_variants"]![season],prop.Data["era"]!["old"]!["material_variants"]![season]),"other season reference preserved");
        foreach(var file in original)Check(Hash(Path.Combine(prop.Folder,file.Key))==file.Value,"authored asset unchanged: "+file.Key);
        Check(saved.Data["era"]!["old"]!["construction_phases"]![0]!["future_phase"]!.GetValue<int>()==17,"phase metadata preserved");
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.TreeHoles}){
            var entry=library.Load(kind).First();var edit=library.Edit(entry);edit.SelectedEra="mid";
            edit.ActiveData["construction_phases"]=new JsonArray();if(kind==RoadContentKind.TreeHoles)edit.ActiveData["verticalOffset"]=-.17;
            string top=edit.PreviewTopPath;byte[] topBefore=File.ReadAllBytes(top);edit.Data["name"]=entry.Name+" test";
            var result=library.Save(edit);Check(File.ReadAllBytes(top).SequenceEqual(topBefore),"top unchanged after edit");
            Check(result.Data["era"]!["mid"]!["construction_phases"]!.AsArray().Count==0,"empty recipe retained");
            var copy=library.CopyDraft(result);Check(!copy.Data.ContainsKey("id"),"copy remains unsaved");
            var copied=library.Save(copy);Check(copied.Id!=result.Id&&copied.Folder!=result.Folder,"fresh identity and folder");
            Check((string?)copied.Data["source"]=="Custom"&&!copied.Data.ContainsKey("set"),"a new catalogue copy must have Custom provenance: "+kind);
            var copyEdit=library.Edit(copied);File.AppendAllText(copyEdit.MaterialPath,"\n# external change\n");bool rejected=false;
            try{library.Save(copyEdit);}catch(IOException){rejected=true;}Check(rejected,"external change rejected");
        }
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        var dialogDraft=library.Edit(saved);var dialog=new RoadContentEditorDialog(library,dialogDraft,fixture);dialog.Show();Pump();
        try{
            T Find<T>(string name)where T:Control=>dialog.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
            CatalogueTabTests.Details(dialog);
            Check(Find<TextBox>("ContentCategory").IsReadOnly,"category read-only");
            Check(Find<TextBox>("ContentDescription").Text=="Description edit","description populated");
            CatalogueTabTests.Appearance(dialog);
            Check(Find<TextBox>("ContentPreviewTop").IsReadOnly,"explicit authored top import");
            Find<Button>("CatalogueEraOld").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Find<ComboBox>("ContentSeason").SelectedIndex=2;Pump();
            Check(dialogDraft.Active.SelectedSeason=="winter","winter material selectable");
            using var bitmap=new RenderTargetBitmap(new PixelSize(1080,840),new Vector(96,96));bitmap.Render(dialog);bitmap.Save(Path.Combine(output,"furniture-editor.png"));
            dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CancelRoadContent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(!dialog.IsVisible,"viewing era/season alone does not mark dirty");
        }finally{dialog.Close();Pump();}
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.TreeHoles,RoadContentKind.TramPoles,RoadContentKind.TrolleyPoles}){
            var entry=library.Load(kind).First();var uiDraft=library.Edit(entry);string baseline=uiDraft.Data.ToJsonString();
            var view=new RoadContentEditorDialog(library,uiDraft,fixture);view.Show();Pump();
            try{
                view.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="CatalogueEraOld").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(view.GetVisualDescendants().OfType<NumericUpDown>().Any(c=>c.Name==(kind==RoadContentKind.Lights?"Lamp1Strength":kind==RoadContentKind.TreeHoles?"TreeHoleVerticalOffset":"PoleWireHeight")),"current appearance controls visible");
                using var image=new RenderTargetBitmap(new PixelSize(1080,840),new Vector(96,96));image.Render(view);image.Save(Path.Combine(output,kind+"-controls.png"));
                view.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="CancelRoadContent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(!view.IsVisible&&uiDraft.Data.ToJsonString()==baseline,"open/cancel unchanged: "+kind);
            }finally{view.Close();Pump();}
        }
        var poleDraft=library.CopyDraft(library.Load(RoadContentKind.TramPoles).First());
        var poleEditor=new RoadContentEditorDialog(library,poleDraft,fixture);poleEditor.Show();Pump();
        try{
            var height=poleEditor.GetVisualDescendants().OfType<NumericUpDown>().Single(c=>c.Name=="PoleWireHeight");
            var save=poleEditor.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="SaveRoadContent");
            var initial=height.Value;Check(save.IsEnabled&&initial>0,"complete pole template is ready");
            height.Value=null;Pump();Check(!save.IsEnabled&&poleDraft.ActiveData["wire_height"]==null,"missing wire height blocks a pole copy");
            height.Value=initial;Pump();Check(save.IsEnabled,"restoring wire height clears the warning");
        }finally{poleEditor.Close();Pump();}
        var recipeData=new JsonObject{["construction_phases"]=new JsonArray(new JsonObject{
            ["phase"]="TEST_PHASE",["future_metadata"]=23,["cost"]=new JsonObject{["workers"]=1,["steel"]=.25}})};
        using var recipe=new CatalogueRecipeEditor(recipeData);
        var recipeHost=new Window{Content=recipe};recipeHost.Show();Pump();
        try{
            Button ButtonNamed(string name)=>recipe.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name);
            var phase=recipeData["construction_phases"]![0]!.AsObject();
            recipe.GetVisualDescendants().OfType<NumericUpDown>().Single(b=>b.Name=="ContentCost_steel").Value=.5m;
            CatalogueRecipeEditor.Validate(recipeData);Check(phase["cost"]!["steel"]!.GetValue<double>()==.5&&phase["future_metadata"]!.GetValue<int>()==23,"recipe controls preserve metadata");
            recipe.GetVisualDescendants().OfType<Button>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Delete steel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(phase["cost"]!.AsObject().Count==1,"remove resource");
            ButtonNamed("DeleteCataloguePhase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(recipeData["construction_phases"]!.AsArray().Count==0,"remove final phase");
            ButtonNamed("ResetCatalogueConstruction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(recipeData["construction_phases"]![0]!["cost"]!["steel"]!.GetValue<double>()==.25,"restore original recipe");
        }finally{recipeHost.Close();Pump();}
        RoadContentEraTests.Run(Path.Combine(output,"light-eras"),runtime);
        foreach(var file in sourceHashes)Check(Hash(file.Key)==file.Value,"installed source unchanged");
        Console.WriteLine("PASS road content refresh: all current entries, season/era isolation, authored previews, metadata, recipes, identities, conflicts and headless controls.");
    }
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static Dictionary<string,string> Files(string folder)=>Directory.GetFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(folder,p),Hash);
    static void Check(bool ok,string message){if(!ok)throw new IOException(message);}
}
