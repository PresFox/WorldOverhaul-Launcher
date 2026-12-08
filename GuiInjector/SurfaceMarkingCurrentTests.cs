using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Uses an isolated copy of the current tester data. Never writes into the supplied runtime.
internal static class SurfaceMarkingCurrentTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Choose a fresh surface/marking test output.");
        string fixture=Path.Combine(output,"game/WorldOverhaul");
        void CopyTree(string from,string to){Directory.CreateDirectory(to);foreach(string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories)){string target=Path.Combine(to,Path.GetRelativePath(from,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);}}
        foreach(string kind in new[]{"surfaces","markings"})CopyTree(Path.Combine(runtime,"vfx/infrastructure/content",kind),Path.Combine(fixture,"vfx/infrastructure/content",kind));
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),targetMedia=Path.Combine(output,"game/media_soviet");
        Directory.CreateDirectory(Path.Combine(targetMedia,"buildings"));
        foreach(string blank in new[]{"blankspecular.dds","blankbump.dds"})File.Copy(Path.Combine(media,"buildings",blank),Path.Combine(targetMedia,"buildings",blank));
        if(Directory.Exists(Path.Combine(media,"resources")))CopyTree(Path.Combine(media,"resources"),Path.Combine(targetMedia,"resources"));
        void Check(bool ok,string message){if(!ok)throw new IOException("Current surface/marking test: "+message);}
        void Reject(Action action){try{action();}catch(IOException){return;}throw new IOException("Expected conflict rejection.");}
        string surfaces=Path.Combine(fixture,"vfx/infrastructure/content/surfaces"),surfaceJson=Path.Combine(surfaces,"surfaces.json");
        var library=new SurfaceLibrary(fixture);var entries=library.Load();Check(entries.Count>0,"surfaces load");
        foreach(var entry in entries)Check(library.Edit(entry).Id==entry.Id,"surface edit loads "+entry.Id);
        var selected=entries.First(e=>e.Id.Contains("asphalt"));var draft=library.Edit(selected);byte[] preview=File.ReadAllBytes(selected.PreviewPath),material=File.ReadAllBytes(Path.Combine(selected.Folder,draft.MaterialName));
        var original=JsonNode.Parse(File.ReadAllText(surfaceJson))!["surfaces"]!.AsArray().OfType<JsonObject>().Single(j=>CatalogueIdentity.Reference(j)==selected.Id).DeepClone();
        draft.Name+=" renamed";library.Save(draft,false,preview);
        Check(File.ReadAllBytes(selected.PreviewPath).SequenceEqual(preview),"rename preserves authored preview");
        Check(File.ReadAllBytes(Path.Combine(selected.Folder,draft.MaterialName)).SequenceEqual(material),"rename preserves material");
        var changed=JsonNode.Parse(File.ReadAllText(surfaceJson))!["surfaces"]!.AsArray().OfType<JsonObject>().Single(j=>CatalogueIdentity.Reference(j)==selected.Id);
        Check(changed["id"]!.ToJsonString()==original["id"]!.ToJsonString()&&changed["internal_name"]!.ToJsonString()==original["internal_name"]!.ToJsonString(),"immutable identity");
        Check(changed["material_definition"]==null,"no inline MTL generated");
        var edit=library.Edit(library.Load().Single(e=>e.Id==selected.Id));edit.SpecularPower=37;library.Save(edit,false,SurfaceLibraryTests.FramePng);Check(library.Edit(library.Load().Single(e=>e.Id==selected.Id)).SpecularPower==37,"external MTL roundtrip");
        var copy=library.CopyDraft(library.Load().Single(e=>e.Id==selected.Id));var added=library.Save(copy,false,SurfaceLibraryTests.FramePng);Check(added.Id!=selected.Id&&added.Folder!=selected.Folder,"copy fresh identity");
        var newNode=JsonNode.Parse(File.ReadAllText(surfaceJson))!["surfaces"]!.AsArray().OfType<JsonObject>().Single(j=>CatalogueIdentity.Reference(j)==added.Id);
        if(newNode["blueprint"] is JsonValue bp)Check(File.Exists(Path.Combine(added.Folder,bp.GetValue<string>())),"copy owns blueprint");
        var stale=library.Edit(added);File.AppendAllText(Path.Combine(added.Folder,stale.MaterialName),"\n# external");Reject(()=>library.Save(stale,false,SurfaceLibraryTests.FramePng));
        var markings=new RoadMarkingLibrary(fixture);var marking=markings.Load().First();var markingDraft=markings.Edit(marking);byte[] markingPreview=File.ReadAllBytes(marking.Preview);markingDraft.Name+=" renamed";markings.Save(markingDraft);Check(File.ReadAllBytes(marking.Preview).SequenceEqual(markingPreview),"marking rename preserves authored preview");
        var width=markings.Edit(markings.Load().Single(e=>e.Id==marking.Id));width.Width=.29;markings.Save(width);Check(markings.Edit(markings.Load().Single(e=>e.Id==marking.Id)).Width==.29,"marking scalar roundtrip");
        var fresh=markings.NewDraft();fresh.Id="test_new";fresh.Name="Test new";markings.Save(fresh);Check(markings.Load().Any(e=>e.Id==fresh.Id)&&fresh.Id!="test_new","new marking numeric identity");
        var markingStale=markings.Edit(markings.Load().Single(e=>e.Id==fresh.Id));File.AppendAllText(markingStale.Existing!.Preview,"external");Reject(()=>markings.Save(markingStale));
        Console.WriteLine("PASS current surface/marking catalogue identities, external MTL, authored previews, copy blueprint ownership, scalar roundtrips and conflict detection.");
    }
}
