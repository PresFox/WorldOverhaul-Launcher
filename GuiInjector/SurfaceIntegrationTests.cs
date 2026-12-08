namespace WorldOverhaul.Injector;
internal static partial class DefinitionSaveTests
{
    private static void TestSurfaceLibrarySave(string root,string runtime,string sourceRuntime)
    {
        CopyTree(Path.Combine(sourceRuntime,"config/core"),Path.Combine(runtime,"config/core"));
        string game=Directory.GetParent(runtime)!.FullName,sourceGame=Directory.GetParent(sourceRuntime)!.FullName;
        string blanks=Path.Combine(game,"media_soviet/buildings");Directory.CreateDirectory(blanks);
        foreach(string name in new[]{"blankbump.dds","blankspecular.dds"})File.Copy(Path.Combine(sourceGame,"media_soviet/buildings",name),Path.Combine(blanks,name),true);
        CopyTree(Path.Combine(sourceGame,"media_soviet/resources"),Path.Combine(game,"media_soviet/resources"));
        var library=new SurfaceLibrary(runtime);var surface=library.NewDraft();
        surface.Id="integration_test_surface";surface.Name="Integration test surface";surface.RenderChannel=2;
        surface.DiffusePath=Path.Combine(runtime,"vfx/infrastructure/content/surfaces/asphalt_lane/asphalt_lane.dds");
        surface.Phases.Add(new SurfacePhaseDraft{Token="SOVIET_CONSTRUCTION_GRAVEL_LAYING",ShowChannel=1,Cost=new(){{"workers",.2},{"gravel",.1}}});
        surface.Phases.Add(new SurfacePhaseDraft{Token="SOVIET_CONSTRUCTION_ASPHALT_ROLLING",ShowChannel=2,Cost=new(){{"workers",.15}}});
        var entry=library.Save(surface,false,SurfaceLibraryTests.FramePng);Check(entry.IsCustom,"created surface not custom");
        var catalogue=new RoadCatalogue(runtime);Check(catalogue.Surfaces.Any(s=>s.Id==surface.Id),"new surface not discoverable by road editor");
        foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
            var source=InfrastructureDefinitions.Read(root,family).First();
            var draft=new DefinitionDraft(root,family,source);var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;
            foreach(var lane in model.Lanes)lane.Surface=surface.Id;
            model.Apply();draft.Save();
            string saved=File.ReadAllText(source.Path);
            Check(saved.Contains(surface.Id+".mtl")&&saved.Contains("$COST_RESOURCE workers"),"road export omitted custom surface or workers");
            Check(File.Exists(Path.Combine(Path.GetDirectoryName(source.Path)!,surface.Id+".dds")),"exported diffuse absent");
            Console.WriteLine("PASS "+family+": created surface exported, native INI/material/DDS validation passed and assets copied in isolated fixture.");
        }
        var roads=library.FindAffectedRoads(library.Edit(entry));
        Check(roads.Count==3,"surface update should discover roads, footpaths and road bridges");
        var iniBefore=roads.ToDictionary(path=>path,File.ReadAllBytes);
        var materials=roads.Select(path=>Path.Combine(Path.GetDirectoryName(path)!,surface.Id+".mtl")).ToArray();
        var materialBefore=materials.ToDictionary(path=>path,File.ReadAllBytes);
        var appearance=library.Edit(entry);appearance.SpecularPower=60;appearance.DiffuseStrength=.65;
        library.Save(appearance,false,SurfaceLibraryTests.FramePng);
        Check(materialBefore.All(pair=>File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),"opt-out modified existing road assets");
        appearance=library.Edit(entry);appearance.SpecularPower=74;appearance.SpecularStrength=1.25;
        library.Save(appearance,true,SurfaceLibraryTests.FramePng);
        var expectedMaterial=File.ReadAllBytes(Path.Combine(entry.Folder,surface.Id+".mtl"));
        Check(materials.All(path=>File.ReadAllBytes(path).SequenceEqual(expectedMaterial)),"opt-in did not copy updated material");
        Check(iniBefore.All(pair=>File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),"surface update rewrote road INI");
        Console.WriteLine("PASS surface propagation: opt-out preserves copied assets; opt-in updates referenced roads, footpaths and road bridges, retaining INI bytes.");
        library.Remove(entry);
        Check(!library.Load().Any(e=>e.Id==surface.Id),"removed custom surface remains in catalogue");
        foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
            var source=InfrastructureDefinitions.Read(root,family).First();
            Check(File.Exists(Path.Combine(Path.GetDirectoryName(source.Path)!,surface.Id+".dds")),"library removal deleted definition's independent assets");
        }
    }
}
