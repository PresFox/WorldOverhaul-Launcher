using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;

// The caller provides an isolated runtime fixture, never an installed game directory.
internal static class CurrentRoadContentTests
{
    internal static void Run(string fixtureRuntime)
    {
        var library=new RoadContentLibrary(fixtureRuntime);
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.Barriers}){
            var entries=library.Load(kind);
            Check(entries.Count>0,"Current catalogue is empty: "+kind);
            foreach(var entry in entries){
                Check(entry.Id==CatalogueIdentity.Reference(entry.Data),"Combined identity mismatch.");
                var draft=library.Edit(entry);
                Check(draft.Eras.Count==(draft.EraSupported?4:0),"Era shape mismatch.");
                foreach(var active in draft.Eras.Count>0?draft.Eras.Values:new[]{draft}.AsEnumerable()){
                    Check(File.Exists(active.ModelPath)&&File.Exists(active.MaterialPath),"Missing nested asset.");
                    Check(library.MaterialText(active).Contains("$SUBMATERIAL"),"External MTL not loaded.");
                }
            }
            var original=entries[0];var edit=library.Edit(original);
            var before=original.Data.DeepClone().AsObject();var files=Directory.GetFiles(original.Folder,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
            edit.Data["name"]=original.Name+" revised";
            edit.ActiveData["derived_from"]="preserve-authored-metadata";edit.ActiveData["offset"]=0.31;edit.ActiveData["width_m"]=123.0;
            if(edit.Kind==RoadContentKind.Lights&&edit.ActiveData["lamps"] is JsonArray lamps&&lamps.Count>0){lamps[0]!["color"]=new JsonArray(23,67,101);lamps[0]!["strength"]=2.5;}
            var saved=library.Save(edit);
            Check(saved.Id==original.Id,"Rename changed identity.");
            var savedAppearance=saved.Data["era"]?["default"]??saved.Data;Check(savedAppearance["derived_from"]?.GetValue<string>()=="preserve-authored-metadata"&&savedAppearance["offset"]?.GetValue<double>()==0.31&&savedAppearance["width_m"]?.GetValue<double>()==123.0,"Unedited metadata deleted.");
            foreach(var file in files)Check(File.ReadAllBytes(file.Key).AsSpan().SequenceEqual(file.Value),"Unrelated owned asset changed: "+file.Key);
            if(edit.Eras.Count>0){
                Check(edit.SelectedEra=="mid"&&JsonNode.DeepEquals(saved.Data["era"]!["default"],saved.Data["era"]!["mid"]),"Edited Mid must also be the stored Default.");
                foreach(string era in new[]{"old","late"})Check(JsonNode.DeepEquals(saved.Data["era"]![era],before["era"]![era]),"Unselected era changed: "+era);
            }
            Check(!saved.Data.ToJsonString().Contains("material_definition"),"Inline material generated.");
            var copy=library.CopyDraft(saved);var copied=library.Save(copy);
            Check(copied.Id!=saved.Id&&copied.Folder!=saved.Folder,"Copy reused identity or folder.");
            Check(copied.Data["id"]!.GetValue<ulong>()>saved.Data["id"]!.GetValue<ulong>(),"Copy did not allocate numeric ID.");
            var stale=library.Edit(copied);File.AppendAllText(stale.MaterialPath,"\n# external change\n");
            bool rejected=false;try{library.Save(stale);}catch(IOException){rejected=true;}Check(rejected,"External edit was overwritten.");
        }
    }
    private static void Check(bool condition,string message){if(!condition)throw new IOException(message);}
}
