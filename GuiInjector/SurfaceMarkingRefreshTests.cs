using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless;

namespace WorldOverhaul.Injector;

internal static class SurfaceMarkingRefreshTests
{
    internal static void Run(string output,string runtime)
    {
        SurfaceMarkingCurrentTests.Run(Path.Combine(output,"current"),runtime);
        string fixture=Path.Combine(output,"current/game/WorldOverhaul"),imports=Path.Combine(output,"imports");
        Directory.CreateDirectory(imports);
        void Check(bool value,string why){if(!value)throw new IOException("Surface/marking refresh: "+why);}
        var surfaces=new SurfaceLibrary(fixture);
        foreach(var entry in surfaces.Load()) {
            var draft=surfaces.Edit(entry);
            string replacement=Path.Combine(imports,entry.Id+".dds");
            File.Copy(draft.DiffusePath,replacement);
            Check(surfaces.ValidateDraftTexture(draft,replacement,false)==null,"replacement dimensions "+entry.Id);
            if(draft.OriginalTextureWidth==2048||draft.OriginalTextureHeight==1024){
                draft.DiffusePath=replacement;surfaces.Save(draft,false,SurfaceLibraryTests.FramePng);
                Check(surfaces.Edit(surfaces.Load().Single(e=>e.Id==entry.Id)).OriginalTextureWidth==draft.OriginalTextureWidth,"authored dimension round trip");
            }
        }
        var one=surfaces.Load().First(e=>surfaces.Edit(e).BlueprintPath.Length>0);
        var blueprint=surfaces.Edit(one);string importedBlueprint=Path.Combine(imports,"blueprint.dds");
        File.Copy(blueprint.BlueprintPath,importedBlueprint);blueprint.BlueprintPath=importedBlueprint;blueprint.Phases=[];
        surfaces.Save(blueprint,false,SurfaceLibraryTests.FramePng);
        Check(surfaces.Edit(surfaces.Load().Single(e=>e.Id==one.Id)).Phases.Count==0,"empty construction recipe");
        var scene=surfaces.NativePreview(surfaces.Edit(surfaces.Load().Single(e=>e.Id==one.Id)));
        Check(scene.RoadSurface is {} road && road.MaterialText.Contains(" 0 \"") && scene.Surfaces is null,
            "surface draft goes to the native two-lane road renderer");
        string json=Path.Combine(fixture,"vfx/infrastructure/content/surfaces/surfaces.json");
        var document=JsonNode.Parse(File.ReadAllText(json))!;var metadata=document["surfaces"]!.AsArray()[0]!;metadata["source"]="BlenderCodex";
        File.WriteAllText(json,document.ToJsonString());Check(surfaces.Load().Single(e=>e.Id==CatalogueIdentity.Reference(metadata.AsObject())).IsCustom,"named author is editable");

        var markings=new RoadMarkingLibrary(fixture);var source=markings.Load().First(e=>markings.Edit(e).BlueprintTexturePath.Length>0);
        var copy=markings.CopyDraft(source);var sourceBytes=File.ReadAllBytes(copy.BlueprintTexturePath);markings.Save(copy);
        Check(copy.Id!=source.Id,"marking fresh copy identity");
        var saved=markings.Edit(markings.Load().Single(e=>e.Id==copy.Id));
        Check(saved.BlueprintTexturePath!=markings.Edit(source).BlueprintTexturePath&&File.ReadAllBytes(saved.BlueprintTexturePath).SequenceEqual(sourceBytes),"independent blueprint asset");
        saved.BlueprintColour="rgb(12, 34, 56)";markings.Save(saved);
        saved=markings.Edit(markings.Load().Single(e=>e.Id==copy.Id));Check(saved.BlueprintColour=="rgb(12, 34, 56)","blueprint colour round trip");
        saved.BlueprintColour="rgb(999, 0, 0)";Check(markings.Validate(saved)!=null,"invalid RGB rejected");
        saved.BlueprintColour="rgb(12, 34, 56)";saved.BlueprintTexturePath="";markings.Save(saved);
        saved=markings.Edit(markings.Load().Single(e=>e.Id==copy.Id));Check(saved.BlueprintTexturePath.Length==0,"explicit removal of texture reference");
        var markingScene=markings.NativePreview(saved);Check(markingScene.Surfaces?.Count==1&&markingScene.Surfaces[0].Layer.MaterialIsTexture,"native marking texture plane");
        RunSurfaceRemoval(Path.Combine(output,"surface-removal"),runtime);
        Console.WriteLine("PASS surface/marking refresh: authored import dimensions, blueprint ownership/edit/removal, empty recipes, author identity and native scene inputs.");
    }

    internal static void RunSurfaceRemoval(string output,string runtime)
    {
        if(Path.Exists(output))throw new IOException("Use a fresh surface-removal fixture.");
        string sourceRoot=Path.Combine(runtime,"vfx/infrastructure/content/surfaces");
        var document=JsonNode.Parse(File.ReadAllText(Path.Combine(sourceRoot,"surfaces.json")))!;
        var node=document["surfaces"]!.AsArray()[0]!.AsObject();node["source"]="BlenderCodex";
        string id=CatalogueIdentity.Reference(node),assetDirectory=node["asset_directory"]!.GetValue<string>();
        string fixture=Path.Combine(output,"WorldOverhaul"),root=Path.Combine(fixture,"vfx/infrastructure/content/surfaces");
        Directory.CreateDirectory(root);
        string sourceAssets=Configuration.Within(sourceRoot,assetDirectory),assets=Configuration.Within(root,assetDirectory);
        foreach(string file in Directory.EnumerateFiles(sourceAssets,"*",SearchOption.AllDirectories)){
            string target=Configuration.Within(assets,Path.GetRelativePath(sourceAssets,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
        }
        string catalogue=Path.Combine(root,"surfaces.json");File.WriteAllText(catalogue,document.ToJsonString());
        string definition=Path.Combine(fixture,"config/infrastructure/roads/custom/test.ini");Directory.CreateDirectory(Path.GetDirectoryName(definition)!);
        File.WriteAllText(definition,"# comment\n$SURFACE \""+id.ToUpperInvariant()+"\"\n");
        var before=Directory.EnumerateFiles(fixture,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
        var library=new SurfaceLibrary(fixture);var entry=library.Load().Single(e=>e.Id==id);bool rejected=false;
        try{library.Remove(entry);}catch(IOException error) when(error.Message.Contains("referenced")){rejected=true;}
        if(!rejected)throw new IOException("Referenced surface removal was not rejected.");
        var after=Directory.EnumerateFiles(fixture,"*",SearchOption.AllDirectories).ToArray();
        if(after.Length!=before.Count||before.Any(pair=>!File.Exists(pair.Key)||!File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)))throw new IOException("Rejected surface removal changed fixture bytes.");
        File.WriteAllText(definition,"# $SURFACE "+id+"\n;$SURFACE "+id+"\n$SURFACE unrelated_surface_999\n");
        library.Remove(entry);
        if(Directory.Exists(assets)||library.Load().Any(e=>e.Id==id))throw new IOException("Comment-only surface reference prevented removal.");
        Console.WriteLine("PASS surface removal: active quoted/case-insensitive reference rejects before mutation; comments do not block unused removal.");
    }

    internal static void RunUi(string output,string runtime)
    {
        Run(output,runtime);
        string fixture=Path.Combine(output,"current/game/WorldOverhaul");
        SelfTests.SuppressSteamRefresh=SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        var surfaceLibrary=new SurfaceLibrary(fixture);
        var surface=new SurfaceEditorDialog(surfaceLibrary,surfaceLibrary.Edit(surfaceLibrary.Load().First()),headless:true);
        var markingLibrary=new RoadMarkingLibrary(fixture);
        var marking=new RoadMarkingEditorDialog(markingLibrary,markingLibrary.Edit(markingLibrary.Load().First()),headless:true);
        void Capture(Avalonia.Controls.Window window,string name){
            window.Show();Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)window.Width,(int)window.Height),new Avalonia.Vector(96,96));
            bitmap.Render(window);bitmap.Save(Path.Combine(output,name+".png"));window.Close();
        }
        Capture(surface,"surface-blueprint-native-controls");Capture(marking,"marking-blueprint-native-controls");
        Console.WriteLine("PASS headless surface and marking editor captures.");
    }
}
