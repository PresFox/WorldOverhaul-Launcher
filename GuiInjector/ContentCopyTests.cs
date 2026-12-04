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
        var installedSurfaces=new SurfaceLibrary(runtime);var template=installedSurfaces.Load().First(e=>e.Id=="asphalt_lane");
        Folder(template.Folder);Asset(Path.Combine(sourceRoot,"surfaces/surfaces.json"),Path.Combine(root,"surfaces/surfaces.json"));
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
        foreach(string file in Directory.EnumerateFiles(Path.Combine(media,"resources"),"*.png"))Asset(file,Path.Combine(output,"media_soviet/resources",Path.GetFileName(file)));
        foreach(string name in new[]{"blankbump.dds","blankspecular.dds"})Asset(Path.Combine(media,"buildings",name),Path.Combine(output,"media_soviet/buildings",name));
        var surfaces=new SurfaceLibrary(target);template=surfaces.Load().Single(e=>e.Id==template.Id);
        string surfaceCatalogue=Path.Combine(root,"surfaces/surfaces.json");
        var surfaceDocument=JsonNode.Parse(File.ReadAllText(surfaceCatalogue))!.AsObject();
        var surfaceNode=surfaceDocument["surfaces"]!.AsArray().OfType<JsonObject>().Single(n=>(string?)n["id"]==template.Id);
        CatalogueMaterial.Set(surfaceNode,CatalogueMaterial.Read(surfaceNode)+"\n// Copy preservation fixture\n");
        File.WriteAllText(surfaceCatalogue,surfaceDocument.ToJsonString());
        var before=Snapshot(template.Folder);byte[] catalogueBefore=File.ReadAllBytes(Path.Combine(root,"surfaces/surfaces.json"));
        var edit=surfaces.Edit(template);var copy=surfaces.CopyDraft(template);
        Check(copy.Existing==null&&copy.OriginalFiles.Count==0&&copy.Source=="Custom","surface copy is still an edit");
        Check(copy.Id!=template.Id&&copy.Name.EndsWith(" - Copy")&&copy.DiffusePath==edit.DiffusePath,"surface template assets/identity");
        Check(copy.SpecularPower==edit.SpecularPower&&copy.RenderChannel==edit.RenderChannel&&copy.Phases.Count==edit.Phases.Count,"surface settings lost");
        copy.DiffuseColor[0]=.6;copy.Phases[0].Cost["workers"]=.123;
        Check(edit.DiffuseColor[0]!=.6&&edit.Phases[0].Cost.GetValueOrDefault("workers")!=.123,"surface settings are shared");
        Check(File.ReadAllBytes(Path.Combine(root,"surfaces/surfaces.json")).SequenceEqual(catalogueBefore)&&!Directory.Exists(Path.Combine(root,"surfaces",copy.Id)),"surface draft wrote files");
        copy.Id+="_renamed";
        var saved=surfaces.Save(copy);Check(saved.IsCustom&&saved.Folder!=template.Folder,"surface copy save replaced template");
        Check(File.ReadAllText(Path.Combine(saved.Folder,copy.Id+".mtl")).Contains("// Copy preservation fixture"),"surface material template lost after identifier edit");
        var savedDraft=surfaces.Edit(saved);Check(savedDraft.Phases[0].Cost["workers"]==.123&&savedDraft.DiffuseColor[0]==.6,"copied surface values not saved");
        Check(Same(before,Snapshot(template.Folder)),"surface source modified");
        var second=surfaces.CopyDraft(template);surfaces.Save(second);
        Check(surfaces.CopyDraft(template).Id!=second.Id,"surface copy identifier collision");

        var installed=new RoadContentLibrary(runtime);
        Asset(Path.Combine(sourceRoot,"lights/lights.json"),Path.Combine(root,"lights/lights.json"));
        Asset(Path.Combine(sourceRoot,"props/props.json"),Path.Combine(root,"props/props.json"));
        var templates=new[]{installed.Load(RoadContentKind.Lights).First(e=>e.Id=="side")}.Concat(installed.Load(RoadContentKind.Barriers).GroupBy(e=>(string?)e.Data["type"]).Select(g=>g.First())).ToArray();
        foreach(var entry in templates){
            Folder(entry.Folder);
            var sourceDraft=installed.Edit(entry);
            foreach(Match match in Regex.Matches(installed.MaterialText(sourceDraft),@"(?m)^\s*\$(TEXTURE(?:_MTL)?(?:_NOMIP)?|TEXTURE_NOMIP_MTL)\s+\d+\s+([^\r\n]+)")){
                if(match.Groups[1].Value.Contains("MTL"))continue;
                string relative=match.Groups[2].Value.Trim();Asset(Configuration.Within(media,relative),Configuration.Within(Path.Combine(output,"media_soviet"),relative));
            }
        }
        var library=new RoadContentLibrary(target);
        foreach(var selected in templates){
            var entry=library.Load(selected.Kind).Single(e=>e.Id==selected.Id);var original=Snapshot(entry.Folder);string json=entry.Data.ToJsonString();
            var draft=library.CopyDraft(entry);string id=(string)draft.Data["id"]!;
            Check(draft.Existing==null&&draft.OriginalFiles.Count==0&&(bool?)draft.Data["native"]==false&&(string?)draft.Data["source"]=="Custom","content copy edit/native state");
            Check(id!=entry.Id&&draft.ModelPath==Path.Combine(entry.Folder,(string)entry.Data["model"]!),"content model/identity lost");
            if(entry.Kind==RoadContentKind.Lights){draft.Data["lamps"]![0]!["offset_y"]=8.765;Check(entry.Data.ToJsonString()==json,"lamp arrays shared");}
            else Check((string?)draft.Data["type"]==(string?)entry.Data["type"],"prop type lost");
            Check(id=="","content identifier generated before save");
            var result=library.Save(draft);Check(result.IsCustom&&result.Folder!=entry.Folder,"content copy overwrote template");
            Check(Regex.IsMatch(result.Id,@"^[a-z][a-z0-9_]*_\d{3}$"),"generated identifier lacks three digits");
            Check(Same(original,Snapshot(entry.Folder))&&library.Load(entry.Kind).Single(e=>e.Id==entry.Id).Data.ToJsonString()==json,"content source changed");
            var another=library.Save(library.CopyDraft(entry));Check(another.Id!=result.Id,"content copy identifier collision");
        }
        foreach(string type in new[]{"barrier","tram","trolley"})Check((string?)library.NewDraft(RoadContentKind.Barriers,type).Data["type"]==type,"blank prop type selection");
        bool rejected=false;try{library.NewDraft(RoadContentKind.Barriers,"unknown");}catch(ArgumentException){rejected=true;}Check(rejected,"invalid prop type accepted");
        Console.WriteLine("PASS content copy: unsaved independent drafts; surface shading/costs; light lamps; all prop types; custom saves; original assets preserved; unique IDs.");
    }
    static Dictionary<string,byte[]> Snapshot(string folder)=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(folder,p),File.ReadAllBytes,StringComparer.OrdinalIgnoreCase);
    static bool Same(Dictionary<string,byte[]> left,Dictionary<string,byte[]> right)=>left.Count==right.Count&&left.All(p=>right.TryGetValue(p.Key,out var bytes)&&p.Value.SequenceEqual(bytes));
}
