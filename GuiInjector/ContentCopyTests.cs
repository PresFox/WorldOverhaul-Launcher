using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class ContentCopyTests
{
    internal static void Run(string output,string runtime)
    {
        if(Path.Exists(output))throw new IOException("Use a fresh copy-test output folder.");
        string target=Path.Combine(output,"WorldOverhaul"),sourceRoot=Path.Combine(runtime,"vfx/infrastructure/content"),root=Path.Combine(target,"vfx/infrastructure/content");
        Directory.CreateDirectory(root);
        void Check(bool ok,string message){if(!ok)throw new Exception("Content copy: "+message);}
        void Asset(string source,string destination){Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.Copy(source,destination,true);}
        void Folder(string source){foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))Asset(file,Path.Combine(root,Path.GetRelativePath(sourceRoot,file)));}
        var installedSurfaces=new SurfaceLibrary(runtime);var template=installedSurfaces.Load().First(e=>installedSurfaces.Edit(e).Phases.Count>0);
        Folder(template.Folder);Asset(Path.Combine(sourceRoot,"surfaces/surfaces.json"),Path.Combine(root,"surfaces/surfaces.json"));
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
        foreach(string file in Directory.EnumerateFiles(Path.Combine(media,"resources"),"*.png"))Asset(file,Path.Combine(output,"media_soviet/resources",Path.GetFileName(file)));
        foreach(string name in new[]{"blankbump.dds","blankspecular.dds"})Asset(Path.Combine(media,"buildings",name),Path.Combine(output,"media_soviet/buildings",name));
        var surfaces=new SurfaceLibrary(target);template=surfaces.Load().Single(e=>e.Id==template.Id);
        string surfaceCatalogue=Path.Combine(root,"surfaces/surfaces.json");
        File.AppendAllText(Path.Combine(template.Folder,surfaces.Edit(template).MaterialName),"\n// Copy preservation fixture\n");
        var before=Snapshot(template.Folder);byte[] catalogueBefore=File.ReadAllBytes(Path.Combine(root,"surfaces/surfaces.json"));
        var edit=surfaces.Edit(template);var copy=surfaces.CopyDraft(template);
        Check(copy.Existing==null&&copy.CopyFolder==template.Folder&&copy.Source=="Custom","surface copy is still an edit");
        Check(copy.Id!=template.Id&&copy.Name.EndsWith(" - Copy")&&copy.DiffusePath==edit.DiffusePath,"surface template assets/identity");
        Check(copy.SpecularPower==edit.SpecularPower&&copy.RenderChannel==edit.RenderChannel&&copy.Phases.Count==edit.Phases.Count,"surface settings lost");
        copy.DiffuseColor[0]=.6;copy.Phases[0].Cost["workers"]=.123;
        Check(edit.DiffuseColor[0]!=.6&&edit.Phases[0].Cost.GetValueOrDefault("workers")!=.123,"surface settings are shared");
        Check(File.ReadAllBytes(Path.Combine(root,"surfaces/surfaces.json")).SequenceEqual(catalogueBefore)&&!Directory.Exists(Path.Combine(root,"surfaces",copy.Id)),"surface draft wrote files");
        copy.Id+="_renamed";
        var saved=surfaces.Save(copy,false,SurfaceLibraryTests.FramePng);Check(saved.IsCustom&&saved.Folder!=template.Folder,"surface copy save replaced template");
        Check(File.ReadAllText(Path.Combine(saved.Folder,copy.Id+".mtl")).Contains("// Copy preservation fixture"),"surface material template lost after identifier edit");
        var savedDraft=surfaces.Edit(saved);Check(savedDraft.Phases[0].Cost["workers"]==.123&&savedDraft.DiffuseColor[0]==.6,"copied surface values not saved");
        Check(Same(before,Snapshot(template.Folder)),"surface source modified");
        var second=surfaces.CopyDraft(template);surfaces.Save(second,false,SurfaceLibraryTests.FramePng);
        Check(surfaces.CopyDraft(template).Id!=second.Id,"surface copy identifier collision");

        var installed=new RoadContentLibrary(runtime);
        foreach(string group in new[]{"lights","props","barriers","tree_holes","poles"})Folder(Path.Combine(sourceRoot,group));
        var library=new RoadContentLibrary(target);
        foreach(var kind in Enum.GetValues<RoadContentKind>()){
            var selected=installed.Load(kind).First();
            var entry=library.Load(kind).Single(e=>e.Id==selected.Id);
            var original=Snapshot(entry.Folder);var json=entry.Data.DeepClone();
            var draft=library.CopyDraft(entry);
            Check(draft.Existing==null&&draft.OriginalFiles.Count==0&&(bool?)draft.Data["native"]==false&&(string?)draft.Data["source"]=="Custom","content copy edit/native state");
            Check(!draft.Data.ContainsKey("id")&&!draft.Data.ContainsKey("internal_name"),"content identifier generated before save");
            var sourceAppearance=(entry.Data["era"]?["mid"]??entry.Data).AsObject();
            Check(draft.ModelPath==Configuration.Within(entry.Folder,sourceAppearance["model"]!.GetValue<string>()),"content model lost");
            if(kind==RoadContentKind.Lights){
                draft.ActiveData["lamps"]![0]!["offset_y"]=8.765;
                Check(JsonNode.DeepEquals(entry.Data,json),"lamp arrays shared");
            }
            var result=library.Save(draft);
            Check(result.IsCustom&&result.Folder!=entry.Folder&&result.Id==CatalogueIdentity.Reference(result.Data),"independent copy with a valid numeric identity");
            Check(Same(original,Snapshot(entry.Folder))&&JsonNode.DeepEquals(library.Load(kind).Single(e=>e.Id==entry.Id).Data,json),"content source changed");
            var another=library.Save(library.CopyDraft(entry));Check(another.Id!=result.Id,"content copy identifier collision");
        }
        Check((string?)library.NewDraft(RoadContentKind.Barriers).Data["type"]=="barrier","blank barrier type");
        foreach(string type in new[]{"tram","trolley","unknown"}){
            bool rejected=false;try{library.NewDraft(RoadContentKind.Barriers,type);}catch(ArgumentException){rejected=true;}
            Check(rejected,"unsupported barrier type accepted");
        }
        Console.WriteLine("PASS content copy: unsaved independent drafts; surface shading/costs; light lamps; all prop types; custom saves; original assets preserved; unique IDs.");
    }
    static Dictionary<string,byte[]> Snapshot(string folder)=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(folder,p),File.ReadAllBytes,StringComparer.OrdinalIgnoreCase);
    static bool Same(Dictionary<string,byte[]> left,Dictionary<string,byte[]> right)=>left.Count==right.Count&&left.All(p=>right.TryGetValue(p.Key,out var bytes)&&p.Value.SequenceEqual(bytes));
}
