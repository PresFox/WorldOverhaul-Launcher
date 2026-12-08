using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Real catalogue fixtures exercise publication without touching the installation.
internal static class CurrentContentRoundTripTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Choose a fresh content round-trip output directory.");
        string source=Path.Combine(runtime,"vfx/infrastructure/content");
        string fixture=Path.Combine(output,"WorldOverhaul"),content=Path.Combine(fixture,"vfx/infrastructure/content");
        string[] groups=["lights","barriers","surfaces","markings"];
        var protectedFiles=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string group in groups){
            string from=Path.Combine(source,group),to=Path.Combine(content,group);
            foreach(string file in Directory.GetFiles(from,"*",SearchOption.AllDirectories)){
                protectedFiles[file]=Hash(file);string copy=Path.Combine(to,Path.GetRelativePath(from,file));Directory.CreateDirectory(Path.GetDirectoryName(copy)!);File.Copy(file,copy);
            }
        }
        string installedMedia=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
        foreach(string name in new[]{"blankspecular.dds","blankbump.dds"}){
            string target=Path.Combine(output,"media_soviet/buildings",name);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Path.Combine(installedMedia,"buildings",name),target);
        }
        string resources=Path.Combine(output,"media_soviet/resources");Directory.CreateDirectory(resources);
        foreach(string file in Directory.GetFiles(Path.Combine(installedMedia,"resources"),"*.png"))File.Copy(file,Path.Combine(resources,Path.GetFileName(file)));

        int lights=LightEras(fixture),surfaces=Surfaces(fixture),markings=Markings(fixture);
        CurrentRoadContentTests.Run(fixture);
        foreach(var pair in protectedFiles)Check(File.Exists(pair.Key)&&Hash(pair.Key)==pair.Value,"Installed source changed: "+pair.Key);
        Console.WriteLine($"PASS current content round trips: {lights} complete light groups, {surfaces} surfaces, {markings} marking profiles; source files protected.");
    }

    private static int LightEras(string runtime)
    {
        var library=new RoadContentLibrary(runtime);var entries=library.Load(RoadContentKind.Lights);
        foreach(var initial in entries){
            var entry=library.Load(RoadContentKind.Lights).Single(e=>e.Id==initial.Id);
            var expected=entry.Data.DeepClone().AsObject();var assets=Hashes(entry.Folder);
            var rename=library.Edit(entry);rename.Data["name"]=entry.Name+" renamed";
            var renamed=library.Save(rename);
            Check(renamed.Data["era"]!.ToJsonString()==expected["era"]!.ToJsonString(),"Rename changed era metadata: "+entry.Id);
            SameAssets(entry.Folder,assets);

            var edit=library.Edit(renamed);edit.SelectedEra="old";
            edit.ActiveData["future_light_metadata"]=new JsonArray("retained",7);
            if(edit.ActiveData["lamps"] is JsonArray lamps&&lamps.Count>0){
                lamps[0]!["color"]=new JsonArray(13,79,193);lamps[0]!["strength"]=2.75;
            }
            string oldExpected=edit.ActiveData.ToJsonString();
            var saved=library.Save(edit);var reopened=library.Edit(library.Load(RoadContentKind.Lights).Single(e=>e.Id==saved.Id));
            Check(reopened.Eras["old"].Data.ToJsonString()==oldExpected,"Edited era did not round trip: "+entry.Id);
            foreach(string era in new[]{"default","mid","late"})Check(saved.Data["era"]![era]!.ToJsonString()==expected["era"]![era]!.ToJsonString(),"Unselected era changed: "+entry.Id+" "+era);
            SameAssets(entry.Folder,assets);
        }
        return entries.Count;
    }

    private static int Surfaces(string runtime)
    {
        var library=new SurfaceLibrary(runtime);var entries=library.Load();
        foreach(var entry in entries){
            var draft=library.Edit(entry);var assets=Hashes(entry.Folder);
            var before=JsonNode.Parse(draft.OriginalEntry!)!.AsObject();
            draft.Name=entry.Name+" renamed";
            Check(library.Validate(draft)==null,"Current surface rejected: "+entry.Id+": "+library.Validate(draft));
            if(entry.Id=="brick_lane_3"){
                string headerFixture=Path.Combine(runtime,"cache/native-dds-header.dds");Directory.CreateDirectory(Path.GetDirectoryName(headerFixture)!);
                byte[] texture=File.ReadAllBytes(draft.DiffusePath);File.WriteAllBytes(headerFixture,texture);
                Check(library.ValidateTexture(headerFixture)==null,"Native single-slice depth=1 header was rejected.");
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(texture.AsSpan(24),2);File.WriteAllBytes(headerFixture,texture);
                Check(library.ValidateTexture(headerFixture)!=null,"Multi-slice depth was accepted.");
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(texture.AsSpan(24),1);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(texture.AsSpan(112),0x200);File.WriteAllBytes(headerFixture,texture);
                Check(library.ValidateTexture(headerFixture)!=null,"Cubemap caps were accepted.");
            }
            if(entry.Id=="airport_gravel_19"){
                string retainedSpecular=draft.SpecularPath;
                string selected=Path.Combine(runtime,"cache/selected-airport-spec.dds");Directory.CreateDirectory(Path.GetDirectoryName(selected)!);File.Copy(retainedSpecular,selected);
                draft.SpecularPath=selected;
                Check(library.Validate(draft)!=null,"Newly selected mismatched-width optional map was accepted.");
                draft.SpecularPath=retainedSpecular;
            }
            var saved=library.Save(draft,false,File.ReadAllBytes(entry.PreviewPath));var reopened=library.Edit(saved);var after=JsonNode.Parse(reopened.OriginalEntry!)!.AsObject();
            Check(after["id"]!.ToJsonString()==before["id"]!.ToJsonString()&&after["internal_name"]!.ToJsonString()==before["internal_name"]!.ToJsonString(),"Surface identity changed.");
            foreach(string key in new[]{"blueprint","description","set","source","cost_unit","construction_phases"})Check(JsonNode.DeepEquals(before[key],after[key]),"Surface metadata changed: "+entry.Id+" "+key);
            SameAssets(entry.Folder,assets);
        }
        return entries.Count;
    }

    private static int Markings(string runtime)
    {
        var library=new RoadMarkingLibrary(runtime);var entries=library.Load();
        string json=Path.Combine(runtime,"vfx/infrastructure/content/markings/markings.json");
        JsonObject Item(string id)=>JsonNode.Parse(File.ReadAllText(json))!["markings"]!.AsArray().OfType<JsonObject>().Single(j=>CatalogueIdentity.Reference(j)==id);
        foreach(var entry in entries){
            var before=Item(entry.Id).DeepClone().AsObject();var draft=library.Edit(entry);var assets=Hashes(draft.OriginalFolder!);
            draft.Name=entry.Name+" renamed";library.Save(draft);var after=Item(entry.Id);var reopened=library.Edit(library.Load().Single(e=>e.Id==entry.Id));
            Check(reopened.Name==draft.Name,"Marking rename lost.");
            foreach(string key in new[]{"blueprint","description","set","source","token","texture","preview","id","internal_name"})Check(JsonNode.DeepEquals(before[key],after[key]),"Marking metadata changed: "+entry.Id+" "+key);
            SameAssets(draft.OriginalFolder!,assets);
        }
        return entries.Count;
    }

    private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static Dictionary<string,string> Hashes(string folder)=>Directory.GetFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(f=>Path.GetRelativePath(folder,f),Hash,StringComparer.OrdinalIgnoreCase);
    private static void SameAssets(string folder,Dictionary<string,string> expected){var actual=Hashes(folder);Check(actual.Count==expected.Count&&expected.All(p=>actual.TryGetValue(p.Key,out var h)&&h==p.Value),"Owned asset bytes changed: "+folder);}
    private static void Check(bool condition,string message){if(!condition)throw new IOException(message);}
}
