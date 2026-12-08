using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Copies one installed entry into an isolated fixture; installed assets are read-only inputs.
internal static class LaneLightCopyTests
{
    internal static void Run(string output,string runtime)
    {
        if(Path.Exists(output))throw new IOException("Use a fresh lane-light copy-test output folder.");
        string fixture=Path.Combine(output,"WorldOverhaul"),catalogueRoot=Path.Combine(fixture,"vfx/infrastructure/content/lights");
        var installed=new RoadContentLibrary(runtime);
        var template=installed.Load(RoadContentKind.Lights).First(e=>
            string.Equals(e.Data["source"]?.GetValue<string>()?.Trim(),"Native",StringComparison.OrdinalIgnoreCase)&&
            e.Data["era"] is JsonObject eras&&eras["old"]?["lamps"] is JsonArray lamps&&lamps.Count>0);
        var document=JsonNode.Parse(File.ReadAllText(Path.Combine(runtime,"vfx/infrastructure/content/lights/lights.json")))!.AsObject();
        var sourceData=(JsonObject)template.Data.DeepClone();
        sourceData["future_metadata"]=new JsonObject{["description"]="preserve this nested authored value"};
        document["lights"]=new JsonArray(sourceData);
        string sourceFolder=Path.Combine(catalogueRoot,sourceData["asset_directory"]!.GetValue<string>());
        foreach(var file in Snapshot(template.Folder))Write(Path.Combine(sourceFolder,file.Key),file.Value);
        foreach(string era in RoadContentDraft.EraNames){
            sourceData["era"]![era]!["future_era_data"]=new JsonObject{["asset"]=era+"/additional.asset",["value"]=era};
            Write(Path.Combine(sourceFolder,era,"additional.asset"),System.Text.Encoding.UTF8.GetBytes(era+" retained bytes"));
        }
        string catalogue=Path.Combine(catalogueRoot,"lights.json");File.WriteAllText(catalogue,document.ToJsonString());

        // Older materials can still contain explicit native-media references. Include only their dependencies.
        string sourceMedia=Path.Combine(Path.GetDirectoryName(runtime)!,"media_soviet"),targetMedia=Path.Combine(output,"media_soviet");
        foreach(string material in Directory.GetFiles(sourceFolder,"*.mtl",SearchOption.AllDirectories))
            foreach(Match match in Regex.Matches(File.ReadAllText(material),@"(?m)^\s*\$(TEXTURE(?:_MTL)?(?:_NOMIP)?|TEXTURE_NOMIP_MTL)\s+\d+\s+([^\r\n]+)"))
                if(!match.Groups[1].Value.Contains("MTL")){
                    string relative=match.Groups[2].Value.Trim();Write(Configuration.Within(targetMedia,relative),File.ReadAllBytes(Configuration.Within(sourceMedia,relative)));
                }

        var library=new RoadContentLibrary(fixture);var original=library.Load(RoadContentKind.Lights).Single();
        var originalFiles=Snapshot(original.Folder);byte[] originalCatalogue=File.ReadAllBytes(catalogue);
        var cancelled=library.CopyDraft(original);
        Check(cancelled.Existing==null&&cancelled.Data["id"]==null&&cancelled.Data["internal_name"]==null,"copy allocated identity before Save");
        Check(cancelled.OriginalFiles.Count==0&&cancelled.CopiedFiles.Count==originalFiles.Count,"copy source and destination snapshots are not separate");
        cancelled.Data["name"]="Discarded copy";cancelled.Eras["old"].Data["lamps"]![0]!["strength"]=2.5;
        Check(Same(originalFiles,Snapshot(original.Folder))&&File.ReadAllBytes(catalogue).SequenceEqual(originalCatalogue),"opening/cancelling a copy changed installed data");
        Check(Directory.GetDirectories(catalogueRoot).Length==1,"opening a copy published assets");

        var copy=library.CopyDraft(original);copy.Data["name"]="Independent light";
        copy.Eras["old"].Data["lamps"]![0]!["strength"]=2.5;
        var saved=library.Save(copy,true);
        Check(saved.IsCustom&&saved.Id!=original.Id&&saved.Folder!=original.Folder,"copy overwrote its source");
        Check(saved.Data["id"]!.GetValue<ulong>()==original.Data["id"]!.GetValue<ulong>()+1,"copy did not allocate the next unused numeric ID");
        Check(Path.GetFileName(saved.Folder)==saved.Id,"copy folder is not its combined identifier");
        Check(saved.Data["future_metadata"]!.ToJsonString()==original.Data["future_metadata"]!.ToJsonString(),"copy lost unrelated entry metadata");
        foreach(string era in RoadContentDraft.EraNames){
            // The editor publishes Mid as the default appearance.
            var before=original.Data["era"]![era=="default"?"mid":era]!;var after=saved.Data["era"]![era]!;
            Check(after["future_era_data"]!.ToJsonString()==before["future_era_data"]!.ToJsonString(),"copy lost unknown era data: "+era);
            Check(after["construction_phases"]!.ToJsonString()==before["construction_phases"]!.ToJsonString(),"copy lost the era recipe: "+era);
            foreach(string key in new[]{"model","material","preview"})if(before[key]!=null){
                Check(after[key]!.GetValue<string>()==before[key]!.GetValue<string>(),"copy changed an authored asset path: "+era+" "+key);
                Check(File.Exists(Configuration.Within(saved.Folder,after[key]!.GetValue<string>())),"copy omitted an asset: "+era+" "+key);
            }
            if(era!="old")Check(after.ToJsonString()==before.ToJsonString(),"copy changed an unedited era: "+era);
        }
        Check(saved.Data["era"]!["old"]!["lamps"]![0]!["strength"]!.GetValue<double>()==2.5,"copy did not save the selected era's lamp edit");
        Check(Same(originalFiles,Snapshot(saved.Folder)),"copy omitted or changed an owned asset, including unknown files");
        Check(Same(originalFiles,Snapshot(original.Folder)),"copy changed source assets");
        var reopened=library.Edit(saved);Check(reopened.Existing?.Id==saved.Id&&reopened.Eras.Count==4,"saved entry cannot be reopened");
        reopened.Data["name"]="Renamed custom light";var renamed=library.Save(reopened,true);
        Check(renamed.Id==saved.Id&&renamed.Folder==saved.Folder,"existing-entry edit allocated a new identity");

        var second=library.Save(library.CopyDraft(library.Load(RoadContentKind.Lights).Single(e=>e.Id==original.Id)));
        Check(second.Id!=saved.Id&&second.Data["id"]!.GetValue<ulong>()>saved.Data["id"]!.GetValue<ulong>(),"repeated copy reused an ID");
        string copiedMaterial=Configuration.Within(renamed.Folder,renamed.Data["era"]!["old"]!["material"]!.GetValue<string>());
        File.AppendAllText(copiedMaterial,"\n# independent copy edit\n");
        Check(Same(originalFiles,Snapshot(original.Folder)),"copied material is not independent");

        var stale=library.CopyDraft(library.Load(RoadContentKind.Lights).Single(e=>e.Id==original.Id));
        string unknown=Path.Combine(original.Folder,"old/additional.asset");byte[] unknownBefore=File.ReadAllBytes(unknown);
        File.AppendAllText(unknown,"external change");
        byte[] catalogueBefore=File.ReadAllBytes(catalogue);int folderCount=Directory.GetDirectories(catalogueRoot).Length;
        Throws(()=>library.Save(stale),"changed copy source was accepted");
        Check(File.ReadAllBytes(catalogue).SequenceEqual(catalogueBefore)&&Directory.GetDirectories(catalogueRoot).Length==folderCount,"rejected copy published data");
        File.WriteAllBytes(unknown,unknownBefore);
        stale=library.CopyDraft(library.Load(RoadContentKind.Lights).Single(e=>e.Id==original.Id));
        File.AppendAllText(catalogue," ");Throws(()=>library.Save(stale),"changed catalogue was accepted");
        Console.WriteLine("PASS lane light copies: deferred IDs, cancel without writes, all eras and owned assets, independent saves, existing-entry editing, source/catalogue conflicts.");
    }
    static void Check(bool condition,string message){if(!condition)throw new IOException("Lane light copy: "+message);}
    static void Throws(Action action,string message){try{action();}catch(IOException){return;}throw new IOException("Lane light copy: "+message);}
    static void Write(string path,byte[] bytes){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,bytes);}
    static Dictionary<string,byte[]> Snapshot(string folder)=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(p=>Path.GetRelativePath(folder,p),File.ReadAllBytes,StringComparer.OrdinalIgnoreCase);
    static bool Same(Dictionary<string,byte[]> left,Dictionary<string,byte[]> right)=>left.Count==right.Count&&left.All(p=>right.TryGetValue(p.Key,out var bytes)&&p.Value.SequenceEqual(bytes));
}
