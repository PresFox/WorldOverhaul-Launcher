using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static partial class SurfaceLibraryTests
{
    private static void CentralCatalogue(string output,string installed)
    {
        static bool SamePath(string a,string b)=>Path.GetFullPath(a).Equals(Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
        string runtime=Path.Combine(output,"central-fixture/WorldOverhaul"),game=Directory.GetParent(runtime)!.FullName;
        string surfaces=Path.Combine(runtime,"vfx/infrastructure/content/surfaces");
        Directory.CreateDirectory(surfaces);
        string buildings=Path.Combine(game,"media_soviet/buildings");Directory.CreateDirectory(buildings);
        foreach(string name in new[]{"blankbump.dds","blankspecular.dds"})
            WriteBlank(Path.Combine(buildings,name),Path.Combine(Directory.GetParent(installed)!.FullName,"media_soviet/buildings",name));
        SeedNative(surfaces);SeedRoadCatalogueMetadata(surfaces);
        string folder=Path.Combine(surfaces,"native_lane");
        var item=(JsonObject)ReadFixtureEntry(folder).DeepClone();
        File.Move(Path.Combine(folder,"native_lane.dds"),Path.Combine(folder,"paint.dds"));
        File.Move(Path.Combine(folder,"native_lane.mtl"),Path.Combine(folder,"finish.mtl"));
        File.Move(Path.Combine(folder,"preview.png"),Path.Combine(folder,"thumb.png"));
        File.WriteAllText(Path.Combine(folder,"finish.mtl"),File.ReadAllText(Path.Combine(folder,"finish.mtl")).Replace("native_lane.dds","paint.dds"));
        item["asset_directory"]="native_lane";item["diffuse"]="paint.dds";item["material"]="finish.mtl";
        item["preview"]="thumb.png";item["bump"]="native_lane_bump.dds";item["spec"]="native_lane_spec.dds";
        item["source"]="Native";item["set"]="Authored set";item["unknown_entry"]=new JsonObject{{"keep",17}};
        const string legacyBlueprint="legacy-blueprint.dds";
        item["blueprint"]=legacyBlueprint;
        item["construction_phases"]![0]!["role"]="foundation";
        var sibling=(JsonObject)item.DeepClone();sibling["id"]=2;sibling["internal_name"]="unrelated_lane";sibling["asset_directory"]="unrelated_lane";
        string siblingFolder=Path.Combine(surfaces,"unrelated_lane");Directory.CreateDirectory(siblingFolder);
        foreach(string file in Directory.GetFiles(folder))File.Copy(file,Path.Combine(siblingFolder,Path.GetFileName(file)));
        byte[] legacyBytes=[1,2,3];
        File.WriteAllBytes(Path.Combine(siblingFolder,legacyBlueprint),legacyBytes);
        var document=new JsonObject{["schemaVersion"]=3,["unrelated_root"]=new JsonArray("preserve",17),["surfaces"]=new JsonArray(item,sibling)};
        string path=Path.Combine(surfaces,"surfaces.json");
        void Write(JsonObject json)=>File.WriteAllText(path,json.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default){WriteIndented=true}));
        JsonObject Read()=>JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        JsonObject Entry(string folderName)=>Read()["surfaces"]!.AsArray().OfType<JsonObject>().Single(n=>(string?)n["asset_directory"]==folderName);
        Write(document);
        var library=new SurfaceLibrary(runtime);
        // Removed per-folder metadata must never become an alternate catalogue.
        File.WriteAllText(Path.Combine(folder,"surface.json"),"{ invalid obsolete metadata");
        Check(library.Load().Count==2,"obsolete per-folder metadata affected the central catalogue");
        File.Delete(Path.Combine(folder,"surface.json"));
        byte[] authoritative=File.ReadAllBytes(path);File.Delete(path);
        try {
            Throws<IOException>(()=>library.Load(),"missing central catalogue silently fell back");
            Throws<IOException>(()=>library.NewDraft(),"new surface draft bypassed missing central catalogue");
        } finally {File.WriteAllBytes(path,authoritative);}
        var native=library.Load().Single(e=>e.Id=="native_lane_1");
        Check(native.Source=="Native"&&!native.IsCustom,"central source/native metadata not loaded");
        Check(SamePath(native.PreviewPath,Path.Combine(folder,"thumb.png")),"explicit preview path ignored");
        string mtl=Path.Combine(folder,"finish.mtl");byte[] authored=File.ReadAllBytes(mtl);
        File.Delete(mtl);
        try { Throws<IOException>(()=>library.Edit(native),"missing authored MTL was silently accepted"); }
        finally { File.WriteAllBytes(mtl,authored); }
        var draft=library.Edit(native);
        Check(SamePath(draft.DiffusePath,Path.Combine(folder,"paint.dds")),"explicit diffuse ignored");
        Check(draft.SpecularPower==24,"explicit material not read");
        string siblingBefore=Entry("unrelated_lane").ToJsonString();
        draft.Name="Updated native";draft.SpecularPower=52;draft.Phases[0].Cost["workers"]=.4;
        library.Save(draft,false,FramePng);
        Check(File.ReadAllText(Path.Combine(folder,"finish.mtl")).Contains("$SPECULARPOWER 52"),"declared material not updated");
        Check(!File.Exists(Path.Combine(folder,"surface.json"))&&!File.Exists(Path.Combine(folder,"native_lane.mtl")),"central edit created legacy metadata or inferred material");
        var changed=Entry("native_lane");
        Check((string?)changed["set"]=="Authored set","editing changed the legacy set");
        Check((string?)changed["blueprint"]==legacyBlueprint&&!File.Exists(Path.Combine(folder,legacyBlueprint)),"missing legacy blueprint blocked or changed during edit");
        Check(CatalogueMaterial.Read(changed,folder).Contains("$SPECULARPOWER 52")&&!changed.ContainsKey("material_definition"),"edited MTL was not authoritative");
        Check((string?)changed["source"]=="Native"&&(string?)changed["diffuse"]=="paint.dds"&&(string?)changed["material"]=="finish.mtl","source/explicit paths not preserved");
        Check((int?)changed["unknown_entry"]?["keep"]==17&&(string?)changed["construction_phases"]?[0]?["role"]=="foundation","entry/phase metadata lost");
        Check(Entry("unrelated_lane").ToJsonString()==siblingBefore&&Read()["unrelated_root"]!.ToJsonString()==document["unrelated_root"]!.ToJsonString(),"unrelated catalogue metadata changed");
        Throws<InvalidDataException>(()=>library.Remove(library.Load().Single(e=>e.Id==native.Id)),"native entry removal allowed");
        var stale=library.Edit(library.Load().Single(e=>e.Id==native.Id));
        var external=Read();external["external_writer"]=true;Write(external);
        var folderBefore=FolderHashes(folder);byte[] catalogueBefore=File.ReadAllBytes(path);
        stale.SpecularPower=99;
        Throws<IOException>(()=>library.Save(stale,false,FramePng),"stale central edit overwrote other writer");
        Check(SameHashes(folderBefore,FolderHashes(folder))&&catalogueBefore.SequenceEqual(File.ReadAllBytes(path)),"stale save changed assets/catalogue");
        var siblingEntry=library.Load().Single(e=>e.Id=="unrelated_lane_2");
        var siblingCopy=library.Save(library.CopyDraft(siblingEntry),false,FramePng);
        Check(siblingCopy.Source=="Custom"&&!Entry(siblingCopy.Id).ContainsKey("set"),"copy inherited source or set from its template");
        Check((string?)Entry(siblingCopy.Id)["blueprint"]==legacyBlueprint&&File.ReadAllBytes(Path.Combine(siblingCopy.Folder,legacyBlueprint)).SequenceEqual(legacyBytes),"copy lost opaque legacy blueprint reference or file");
        var add=library.NewDraft();add.Id="central_custom";add.Name="Central custom";
        add.DiffusePath=Path.Combine(folder,"paint.dds");add.Phases.Add(new SurfacePhaseDraft{Token="PHASE_ROAD",ShowChannel=2,Cost=new(){{"workers",.2}}});
        var staleAdd=library.NewDraft();staleAdd.Id="stale_custom";staleAdd.Name="Stale custom";
        staleAdd.DiffusePath=add.DiffusePath;staleAdd.Phases.Add(new SurfacePhaseDraft{Token="PHASE_ROAD",ShowChannel=2,Cost=new(){{"workers",.2}}});
        var created=library.Save(add,false,FramePng);
        Throws<IOException>(()=>library.Save(staleAdd,false,FramePng),"new draft with stale central snapshot overwrote another addition");
        Check(!Directory.Exists(Path.Combine(surfaces,staleAdd.Id)),"stale creation left published assets");
        Check(created.IsCustom&&created.Source=="Custom"&&(bool?)Entry(add.Id)["native"]==false&&!Entry(add.Id).ContainsKey("set"),"new central ownership/source wrong");
        Check(!File.Exists(Path.Combine(created.Folder,"surface.json")),"central add wrote legacy metadata");
        Check(!Entry(add.Id).ContainsKey("blueprint"),"blank surface acquired a legacy blueprint");
        Check(new RoadCatalogue(runtime).Surfaces.Any(e=>e.Id==add.Id),"road editor cannot discover new central surface");
        // A publication error must leave both catalogue and asset tree untouched.
        var blocked=library.Edit(created);blocked.SpecularPower=77;
        folderBefore=FolderHashes(created.Folder);catalogueBefore=File.ReadAllBytes(path);
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            Throws<IOException>(()=>library.Save(blocked,false,FramePng),"locked shared catalogue save unexpectedly succeeded");
        Check(SameHashes(folderBefore,FolderHashes(created.Folder))&&catalogueBefore.SequenceEqual(File.ReadAllBytes(path)),"publication failure did not preserve originals");
        library.Remove(library.Load().Single(e=>e.Id==add.Id));
        Check(!Read()["surfaces"]!.AsArray().OfType<JsonObject>().Any(n=>CatalogueIdentity.Reference(n)==add.Id)&&!Directory.Exists(created.Folder),"central removal left metadata/assets");
        Check(Entry("unrelated_lane").ToJsonString()==siblingBefore,"custom removal altered unrelated entry");
        Console.WriteLine("PASS central surfaces: explicit assets/source, unknown metadata, native protection, shared add/remove, stale writer rejection and publication rollback.");
    }
}
