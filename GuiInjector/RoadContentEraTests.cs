using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal static class RoadContentEraTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Use a fresh era-test output folder.");
        string target=Path.Combine(output,"WorldOverhaul"),source=Path.Combine(runtime,"vfx/infrastructure/content/lights"),destination=Path.Combine(target,"vfx/infrastructure/content/lights");
        Directory.CreateDirectory(destination);
        foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories)){string to=Path.Combine(destination,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(file,to);}
        void Check(bool value,string message){if(!value)throw new Exception("Light eras: "+message);}
        var library=new RoadContentLibrary(target);var entries=library.Load(RoadContentKind.Lights);
        Check(entries.Count>0,"current catalogue load");
        foreach(var entry in entries){var d=library.Edit(entry);Check(d.Eras.Count==4,"all eras "+entry.Id);foreach(var era in RoadContentDraft.EraNames){d.SelectedEra=era;Check(File.Exists(d.ModelPath)&&File.Exists(d.MaterialPath)&&(d.PreviewPath.Length==0||File.Exists(d.PreviewPath)),"era assets "+entry.Id+" "+era);Check(library.MaterialText(d).Contains("$SUBMATERIAL"),"era JSON material");}}
        var selected=entries.First(e=>e.Data["era"]?["old"]?["lamps"] is JsonArray lamps&&lamps.Count>0);
        var original=selected.Data["era"]!.AsObject();
        var draft=library.Edit(selected);
        Check(draft.SelectedEra=="mid","edit starts with Mid");
        draft.Data["name"]="Renamed light";draft.Data["future_metadata"]=123;
        var saved=library.Save(draft);
        foreach(string era in new[]{"old","mid","late"})
            Check(JsonNode.DeepEquals(saved.Data["era"]![era],original[era]),"rename preserves "+era);
        Check(JsonNode.DeepEquals(saved.Data["era"]!["default"],saved.Data["era"]!["mid"]),"rename publishes Mid as default");
        draft=library.Edit(saved);draft.SelectedEra="old";
        draft.ActiveData["lamps"]![0]!["offset_x"]=2.125;draft.ActiveData["future_era_metadata"]="keep";
        saved=library.Save(draft);
        Check(saved.Data["era"]!["old"]!["lamps"]![0]!["offset_x"]!.GetValue<double>()==2.125,"old point save");
        foreach(string era in new[]{"mid","late"})
            Check(JsonNode.DeepEquals(saved.Data["era"]![era],original[era]),"untouched era "+era);
        Check(saved.Data["era"]!["old"]!["future_era_metadata"]!.GetValue<string>()=="keep","unknown era field");
        var copy=library.CopyDraft(saved);copy.Data["name"]="Era copy";copy.ActiveData["lamps"]=new JsonArray();copy.PreviewPath="";
        var copied=library.Save(copy);
        Check(copied.IsCustom&&copied.Id!=saved.Id,"copy identity");
        Check(copied.Data["model"]==null&&copied.Data["lamps"]==null,"copy does not flatten eras");
        var copiedEras=copied.Data["era"]!.AsObject();
        Check(JsonNode.DeepEquals(copiedEras["default"],copiedEras["mid"]),"edited Mid copy also serves as default");
        Check(copiedEras["mid"]!["lamps"]!.AsArray().Count==0&&copiedEras["mid"]!["preview"]==null,"optional picture and lamp list");
        foreach(string era in RoadContentDraft.EraNames)
            foreach(string role in new[]{"model","material","preview","preview_top"})
                if(copiedEras[era]![role] is {} file)Check(File.Exists(Path.Combine(copied.Folder,file.GetValue<string>())),"copied physical "+role);
        var blank=library.NewDraft(RoadContentKind.Lights);blank.Data["name"]="Blank era group";var template=library.Edit(saved);
        blank.ModelPath=template.ModelPath;blank.MaterialPath=template.MaterialPath;blank.PreviewPath=template.PreviewPath;
        var old=blank.Eras["old"];var late=blank.Eras["late"];
        Check(!old.UseMid&&!late.UseMid,"a blank draft must not assume either optional era uses Mid");
        var cataloguePath=Path.Combine(destination,"lights.json");
        var beforeFailedSave=File.ReadAllBytes(cataloguePath);
        bool refused=false;
        try{library.Save(blank);}catch(IOException){refused=true;}
        Check(refused&&File.ReadAllBytes(cataloguePath).SequenceEqual(beforeFailedSave),"incomplete eras cannot publish a new item");
        old.UseMid=true;
        Check(library.Validate(blank)!=null,"choosing Mid for Old still leaves Late unresolved");
        late.UseMid=true;
        Check(library.Validate(blank)==null,"both explicit Mid selections complete the appearances");
        var added=library.Save(blank);
        Check(added.Data["era"]!.AsObject().Count==4&&added.Data["model"]==null,"new group schema");
        foreach(string era in RoadContentDraft.EraNames)
            Check(JsonNode.DeepEquals(added.Data["era"]![era],added.Data["era"]!["mid"]),"explicitly matching "+era+" must be saved with Mid's assets");
        var reopened=library.Edit(added);Check(reopened.SelectedEra=="mid"&&File.Exists(reopened.ModelPath)&&File.Exists(reopened.MaterialPath),"reopen a Mid-only new group");
        LightModelPlacementTests.Run(library,added);
        VerifyGeneratedPreviewFiles(library,added,cataloguePath);
        var stale=library.Edit(saved);File.AppendAllText(Path.Combine(destination,"lights.json")," ");bool rejected=false;try{library.Save(stale);}catch(IOException){rejected=true;}Check(rejected,"external conflict");
        foreach(string type in new[]{"tram","trolley"}){rejected=false;try{library.NewDraft(RoadContentKind.Barriers,type);}catch(ArgumentException){rejected=true;}Check(rejected,"relocated prop type "+type);}
        Console.WriteLine("Light era catalogue checks passed: "+entries.Count+" groups, four eras, edit/copy/new/preservation/conflicts.");
    }

    static void VerifyGeneratedPreviewFiles(RoadContentLibrary library,RoadContentEntry shared,string catalogue)
    {
        byte[] frame=SurfaceLibraryTests.FramePng;
        string unrelated=Path.Combine(shared.Folder,"old","preview_top.png");
        Directory.CreateDirectory(Path.GetDirectoryName(unrelated)!);
        File.WriteAllText(unrelated,"unrelated asset");
        var draft=library.Edit(shared);
        var images=draft.DistinctAppearances().ToDictionary(item=>item.Appearance,_=>new LightPreviewImages(frame,frame));
        byte[] before=File.ReadAllBytes(catalogue);
        var filesBefore=Directory.GetFiles(shared.Folder,"*",SearchOption.AllDirectories).ToDictionary(path=>path,File.ReadAllBytes);
        images[draft.Eras["late"]]=new(frame,frame[..^5]);
        try{library.Save(draft,lightPreviews:images);throw new Exception("Accepted a truncated generated top view.");}
        catch(InvalidDataException){}
        if(!File.ReadAllBytes(catalogue).SequenceEqual(before)||
            !filesBefore.Keys.ToHashSet().SetEquals(Directory.GetFiles(shared.Folder,"*",SearchOption.AllDirectories))||
            filesBefore.Any(pair=>!File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)))
            throw new Exception("Failed light-preview generation published files.");

        images[draft.Eras["late"]]=new(frame,frame);
        var saved=library.Save(draft,lightPreviews:images);
        string[] Paths(RoadContentEntry entry)=>new[]{"mid","old","late"}.SelectMany(era=>new[]{"preview","preview_top"}
            .Select(role=>entry.Data["era"]![era]![role]!.GetValue<string>())).ToArray();
        var firstPaths=Paths(saved);
        if(firstPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=6||firstPaths.Any(p=>!File.ReadAllBytes(Path.Combine(saved.Folder,p)).SequenceEqual(frame))||
            File.ReadAllText(unrelated)!="unrelated asset")
            throw new Exception("The light editor overwrote another appearance or an unrelated preview.");
        var reopened=library.Edit(saved);
        var next=library.Save(reopened,lightPreviews:reopened.DistinctAppearances().ToDictionary(item=>item.Appearance,_=>new LightPreviewImages(frame,frame)));
        if(!firstPaths.SequenceEqual(Paths(next)))throw new Exception("Repeated light captures changed catalogue preview filenames.");
    }
}
