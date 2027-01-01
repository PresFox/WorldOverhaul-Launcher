using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Real current-schema fixtures, copied before every mutation. This exercises the
// production native validator, staging, publication and reload, not just Apply().
internal static class CurrentDefinitionSaveTests
{
    internal static void Run(string output,string runtime)
    {
        output=Path.GetFullPath(output);runtime=Path.GetFullPath(runtime);
        if(Path.Exists(output)||output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a new isolated output directory outside the runtime.");
        static void Check(bool condition,string message){if(!condition)throw new IOException(message);}
        static string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        static void CopyTree(string source,string destination)
        {
            if(!Directory.Exists(source))return;
            foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories)) {
                string target=Configuration.Within(destination,Path.GetRelativePath(source,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
            }
        }
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul");
        string liveRoot=Path.Combine(runtime,"config/infrastructure"),root=Path.Combine(copyRuntime,"config/infrastructure");
        Directory.CreateDirectory(output);
        CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
        foreach(string family in Directory.EnumerateDirectories(liveRoot)) {
            string name=Path.GetFileName(family);
            string relative=name is "_profiles" or "connections"?name:Path.Combine(name,"profiles");
            CopyTree(Path.Combine(liveRoot,relative),Path.Combine(root,relative));
        }
        var sources=new List<(string Family,InfrastructureDefinition Source,string Hash)>();
        foreach(var (family,id) in new[]{("roads","road_asphalt"),("footpaths","pedestrianway_brick"),("rails","rail_wood")}) {
            var source=InfrastructureDefinitions.Read(liveRoot,family).Single(s=>RoadText.Get(s.Original,"INTERNAL_NAME")==id);
            sources.Add((family,source,Hash(source.Path)));
            CopyTree(Path.GetDirectoryName(source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,source.Path)))!);
        }
        foreach(string family in new[]{"foot_bridges","road_tunnels","foot_tunnels"}) {
            var source=InfrastructureDefinitions.Read(liveRoot,family).First(s=>s.Error==null);
            sources.Add((family,source,Hash(source.Path)));
            CopyTree(Path.GetDirectoryName(source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,source.Path)))!);
        }
        // Preserve the existing media-relative material convention within the
        // isolated game root; never let the validator fall through to live media.
        string liveMedia=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
        Directory.CreateDirectory(Path.Combine(game,"media_soviet"));
        Directory.CreateDirectory(Path.Combine(game,"media_soviet","editor"));
        File.Copy(Path.Combine(liveMedia,"editor","tool_road_tunel.png"),Path.Combine(game,"media_soviet","editor","tool_road_tunel.png"));
        foreach(string material in Directory.EnumerateFiles(game,"*.mtl",SearchOption.AllDirectories).ToArray())
            foreach(Match match in Regex.Matches(File.ReadAllText(material),@"(?mi)^[ \t]*\$TEXTURE(?:_NOMIP)?[ \t]+\d+[ \t]+(\S+)")) {
                string relative=match.Groups[1].Value,source=Configuration.Within(liveMedia,relative);
                if(!File.Exists(source))continue;
                string target=Configuration.Within(Path.Combine(game,"media_soviet"),relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,true);
            }
        var catalogue=new RoadCatalogue(copyRuntime);
        var footpaths=new RoadCatalogue(copyRuntime,footpath:true);
        foreach(var sample in sources) {
            var active=sample.Family=="footpaths"?footpaths:catalogue;
            string path=Path.Combine(root,Path.GetRelativePath(liveRoot,sample.Source.Path));
            DefinitionDraft Open()=>new(root,sample.Family,InfrastructureDefinitions.Parse(path,File.ReadAllText(path),sample.Family)!);
            var draft=Open();
            string beforeProjection=draft.Text;
            using(var initial=JsonDocument.Parse(DefinitionSave.ProjectCostsAsync(draft,"default").GetAwaiter().GetResult()))
            using(var old=JsonDocument.Parse(DefinitionSave.ProjectCostsAsync(draft,"old").GetAwaiter().GetResult())) {
                Check(initial.RootElement.GetProperty("base").GetRawText()==old.RootElement.GetProperty("base").GetRawText(),"Viewing era changed the base construction recipe.");
                foreach(var projection in new[]{initial,old}) {
                    var json=projection.RootElement;
                    Check(json.GetProperty("total").GetArrayLength()==json.GetProperty("base").GetArrayLength()+json.GetProperty("eraAdditions").GetArrayLength(),"Cost projection lost repeated phases.");
                }
            }
            Check(draft.Text==beforeProjection,"Cost projection modified the draft.");
            string renamed=sample.Source.Name+" audit save";
            draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\""+renamed+"\"");
            string? blueprintBefore=null;
            string? replacementSurface=null;
            if(sample.Family is "roads" or "footpaths") {
                draft.Layout=new RoadLayoutDraft(draft,active);
                draft.Layout.ClampDrivingSpeed();
                replacementSurface=active.Surfaces.First(s=>s.Id!=draft.Layout.Lanes[0].Surface&&s.Phases.Count>0).Id;
                string blueprint=Path.Combine(draft.AssetFolder,"blueprint.dds");
                if(File.Exists(blueprint))blueprintBefore=Hash(blueprint);
                draft.Layout.Lanes[0].Surface=replacementSurface;
                draft.Layout.Apply();
            } else if(sample.Family=="rails")draft.Set("MAX_SPEED","79");
            else {
                draft.Layout=new RoadLayoutDraft(draft,catalogue);
                draft.Layout.ClampDrivingSpeed();
                draft.Layout.Lanes[0].Direction=draft.Layout.Lanes[0].Direction=="A_TO_B"?"B_TO_A":"A_TO_B";
                draft.Layout.Apply();
            }
            foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"})
                if(draft.Flag(prefix) is {Length:>0} flag)draft.Text+="\n$"+flag+"\n";
            string icon=draft.Get("ICON")!;
            string iconHash=Hash(Configuration.Within(draft.AssetFolder,icon));
            static string Recipe(string text)=>string.Join("\n",InfrastructureDefinitions.Directives(text)
                .Where(row=>row.Key is "$PHASE" or "$COST_RESOURCE" or "$SHOW" or "$AMOUNT_BASIS"));
            string expected=Recipe(draft.PreviewText());
            string saved=DefinitionSave.Prepare(draft).Commit();
            Check(Path.GetFullPath(saved).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Save returned another definition path: "+saved+" instead of "+path);
            var reopened=Open();
            Check(Recipe(reopened.Text)==expected&&Recipe(reopened.PreviewText())==expected,"Saved prices changed on reopen.");
            foreach(string prefix in new[]{"CATEGORY_","SUBCATEGORY_"})
                Check(InfrastructureDefinitions.Directives(reopened.Text).Count(d=>d.Key.StartsWith("$"+prefix,StringComparison.OrdinalIgnoreCase))<=1,"Save duplicated classification.");
            Check(reopened.Get("NAME_STR")==renamed,"Saved name did not reopen.");
            Check(reopened.Get("INTERNAL_NAME")==draft.Get("INTERNAL_NAME"),"Save changed definition identity.");
            if(sample.Family=="roads")
                Check(File.Exists(Configuration.Within(reopened.AssetFolder,reopened.Get("ICON")!)),"Generated road icon missing.");
            else if(sample.Family=="road_tunnels") {
                var art=RoadLayoutRenderer.RenderStructure(draft,draft.Text);
                Check(File.ReadAllBytes(Configuration.Within(reopened.AssetFolder,reopened.BasicIconName)).SequenceEqual(art.Base),
                    "Tunnel did not retain the clean icon base.");
                var savedIcon=File.ReadAllBytes(Configuration.Within(reopened.AssetFolder,reopened.Get("ICON")!));
                Check(savedIcon.SequenceEqual(art.Icon)&&RoadLayoutRenderer.RenderStructure(reopened,reopened.Text).Icon.SequenceEqual(savedIcon),
                    "Tunnel preview, saved icon and reopened icon differ.");
            }
            else Check(Hash(Configuration.Within(reopened.AssetFolder,icon))==iconHash,"Required icon was removed/changed.");
            if(sample.Family is "roads" or "footpaths") {
                var layout=new RoadLayoutDraft(reopened,active);
                Check(layout.Lanes[0].Surface==replacementSurface,"Surface selection did not reopen.");
                string blueprint=Configuration.Within(reopened.AssetFolder,reopened.Get("BLUEPRINT_TEXTURE")!);
                Check(File.Exists(blueprint),"Generated blueprint dependency was removed.");
                Check(blueprintBefore==null||Hash(blueprint)!=blueprintBefore,"Blueprint did not follow surface selection.");
                _=WorldOverhaul.BuildingEditor.Formats.DdsImage.Decode(File.ReadAllBytes(blueprint),blueprint);
            } else if(sample.Family=="rails") {
                Check(reopened.Get("MAX_SPEED")=="79","Rail scalar did not reopen.");
                Check(reopened.Get("RAIL_CLASS")==draft.Get("RAIL_CLASS"),"Rail class reference was lost.");
            } else {
                var layout=new RoadLayoutDraft(reopened,catalogue);
                Check(layout.Lanes.Count==draft.Layout!.Lanes.Count,"Structure lane count changed on reopen.");
                Check(reopened.Get("BLUEPRINT_TEXTURE")==RoadText.Get(sample.Source.Original,"BLUEPRINT_TEXTURE"),"Lane edit replaced a structure's blueprint.");
                Check(reopened.Text.Contains("$ROAD_LAYOUT_START")==sample.Source.Original.Contains("$ROAD_LAYOUT_START"),"Structure layout syntax changed.");
            }
            // A second commit with no edits must retain all published assets.
            var assets=Directory.EnumerateFiles(reopened.AssetFolder).Where(f=>Path.GetExtension(f)!=".ini").ToDictionary(f=>f,Hash);
            DefinitionSave.Prepare(reopened).Commit();
            Check(assets.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Unchanged save lost a retained dependency.");
            Console.WriteLine("PASS current-schema production save/reopen: "+sample.Family);
        }
        Check(sources.All(s=>Hash(s.Source.Path)==s.Hash),"Live source definition changed.");
        Console.WriteLine("PASS: copied road, footpath, rail, footbridge and tunnel saves; catalogue references, blueprint/icon retention, no-op saves and live INI hashes.");
    }
}
