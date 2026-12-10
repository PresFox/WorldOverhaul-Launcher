using System.Text.Json.Nodes;
using System.Numerics;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal static class NativeAssetPreviewTests
{
    internal static void Run(string root)
    {
        CatalogueMaterialAdjustmentTests.Run(root);
        LightTopPreview(root);
        string game = Path.Combine(root, "asset-preview"), media = Path.Combine(game,"media_soviet"), source = Path.Combine(game,"source");
        Directory.CreateDirectory(media); Directory.CreateDirectory(source);
        string mesh = Path.Combine(source,"mesh.nmf"), material = Path.Combine(source,"material.mtl");
        File.WriteAllBytes(mesh,[1,2,3]); File.WriteAllBytes(Path.Combine(source,"diffuse.dds"),[4,5]);
        File.WriteAllBytes(Path.Combine(media,"spec.dds"),[6,7]);
        string original = "# keep\r\n$SUBMATERIAL model\r\n$TEXTURE_MTL 0 diffuse.dds ; authored\r\n$TEXTURE_NOMIP 1 spec.dds\r\n$END\r\n";
        File.WriteAllText(material,original);
        string owned;
        using(var files = new NativeAssetPreviewFiles(media)) {
            owned = files.Root;
            var request = new NativeAssetScene([new("model",mesh,material,Position:new(0,10,0),MeshPart:2,AxisScale:new(2,1,1))]);
            var first = files.Stage(request); var second = files.Stage(request);
            Require(first.Models[0].Model != second.Models[0].Model,"immutable revision paths");
            Require(first.Models[0].MeshPart==2 && first.Models[0].AxisScale?.X==2,"model shape parameters");
            string staged = File.ReadAllText(first.Models[0].Material);
            Require(staged.Contains("# keep\r\n") && staged.Contains("; authored") && staged.Contains("$TEXTURE_NOMIP_MTL"),"material directives/comments");
            Require(!staged.Contains("diffuse.dds") && !staged.Contains("spec.dds"),"textures staged independently");
            File.WriteAllBytes(Path.Combine(source,"diffuse.dds"),[9]);
            Require(Directory.GetFiles(Path.GetDirectoryName(first.Models[0].Model)!,"*.dds").Any(p=>File.ReadAllBytes(p).SequenceEqual(new byte[]{4,5})),"old revision owns unchanged texture");
            var data = new JsonObject { ["name"]="Test tree", ["type"]="tree", ["seasons"]=new JsonObject{["seasons"]=true} };
            var assets = new Dictionary<string,string> { ["model"]=mesh,["material"]=material,["material_fall"]=material,["material_winter"]=material };
            string tree = files.StageTree(data,assets);
            var copy = JsonNode.Parse(File.ReadAllText(tree))!["trees"]![0]!;
            Require(copy["location"]!.GetValue<string>()=="local" && data["location"]==null,"tree draft isolation");
            Require(File.Exists(Path.Combine(Path.GetDirectoryName(tree)!,"preview_1",copy["model"]!.GetValue<string>())),"tree owned model");
            bool rejected=false;
            try { files.Stage(request with { Models=[new("bad",Path.Combine(source,"missing.nmf"),material)] }); }
            catch(FileNotFoundException) { rejected=true; }
            Require(rejected && File.Exists(first.Models[0].Model),"missing asset preserves prior files");
        }
        Require(!Directory.Exists(owned),"private files disposed");
        Require(File.ReadAllText(material)==original && File.Exists(mesh),"sources preserved");
        string longGame=Path.Combine(game,new string('x',100));
        using(var longFiles=new NativeAssetPreviewFiles(Path.Combine(longGame,"media_soviet"))) {
            var draft=new NativeAssetScene([new("long",mesh,material,"$SUBMATERIAL model\n$TEXTURE_MTL 0 diffuse.dds\n$END\n")]);
            var staged=longFiles.Stage(draft);
            Require(staged.Models[0].Model.Length<120,"long installation uses short model staging");
            var data=new JsonObject{["name"]="Long path tree",["type"]="tree",["seasons"]=new JsonObject{["seasons"]=false}};
            // This material only references a local texture, independent of the synthetic media root.
            string local=Path.Combine(source,"local.mtl");File.WriteAllText(local,draft.Models[0].MaterialText);
            string catalogue=longFiles.StageTree(data,new Dictionary<string,string>{["model"]=mesh,["material"]=local});
            Require(catalogue.Length>120 && Path.GetRelativePath(Path.Combine(longGame,"media_soviet"),catalogue).Length<100,"Forestry long installation has short engine-relative catalogue");
        }
    }
    static void Require(bool value,string label) { if(!value) throw new InvalidOperationException("Native asset preview: "+label); }

    static void LightTopPreview(string root)
    {
        Vector3[] vertices=[new(-.2f,0,-.1f),new(.2f,0,.1f),new(2,7,1)];
        var bounds=Bounds3.FromPoints(vertices);
        var mesh=new SceneMesh("lamp",vertices,[],null,null,null,[0,1,2],[],bounds);
        var model=new SceneModel("test",[],[mesh],bounds);
        LightLamp[] lights=[new(new(2,7,1),.5f,new(1,0,0),1),new(new(-1,4,0),.5f,new(0,0,1),.5f)];
        var frame=LightTopImage.Frame(bounds,model,lights);
        var plate=new byte[frame.Size*frame.Size*4];
        int cx=-frame.Left,cy=-frame.Top;
        int head=((cy+20)*frame.Size+cx+40)*4;
        plate[head+1]=255;plate[head+3]=255;
        // A second pixel from the native shader happens to match the blue reserved for the base.
        plate[head+4]=255;plate[head+5]=160;plate[head+7]=254;
        byte[] image=LightTopImage.Compose(frame,plate,lights,new(1,1,[255,255,255,112]));
        string path=Path.Combine(root,"calibrated-light-top.png");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(path,image);
        using var decoded=LaneTopPreview.Load(path)!;
        Require(decoded.Base==new SKPoint(cx,cy) && decoded.MarkerBounds==new SKRectI(cx-4,cy-2,cx+4,cy+2),"top attachment and physical foot");
        Require(decoded.Bitmap.Width==frame.Width && decoded.Bitmap.Height==frame.Height&&frame.Width!=frame.Height,"rectangular world footprint after square capture");
        SKColor At(int x,int z)=>decoded.Bitmap.GetPixel(cx+x,cy+z);
        Require(At(40,20)==SKColors.Lime && At(39,20)==new SKColor(255,0,0,112),"native model covers the +X,+Z night pool at 20 px/metre");
        Require(At(-20,0)==new SKColor(0,0,255,56) && decoded.Bitmap.GetPixel(0,0).Alpha==0,"separate lamp strengths and transparent surroundings");
        var side=LightPreviewGeometry.SideCamera(bounds,lights,0);
        Require(float.IsFinite(side.Y) && side.Z<bounds.Min.Z && side.Pitch<0,"side frames pole and offset heads");
        bool refused=false;
        try { LightTopImage.Frame(bounds,model,[lights[0] with {Radius=200}]); }
        catch(InvalidDataException){refused=true;}
        Require(refused,"unreadable oversized preview refused before allocation");
    }

    internal static void QueueTests()
    {
        var gate = new TaskCompletionSource();
        var calls = new List<(string Id,bool Preserve)>();
        using var preview = new NativeAssetPreview((scene,preserve) => {
            calls.Add((scene.Models.Single().Id,preserve));
            return calls.Count==1 ? gate.Task : Task.CompletedTask;
        });
        NativeAssetScene Scene(string id) => new([new(id,"unused.nmf","unused.mtl")]);
        preview.ShowScene(Scene("first"));
        Task draining = preview.FlushPendingAsync();
        preview.ShowScene(Scene("obsolete")); preview.ShowScene(Scene("latest"));
        Require(ReferenceEquals(draining,preview.FlushPendingAsync()),"in-flight ownership retained");
        gate.SetResult(); Dispatcher.UIThread.RunJobs();
        Require(draining.IsCompletedSuccessfully,"latest drain completed");
        Require(calls.Select(c=>c.Id).SequenceEqual(new[]{"first","latest"}),"obsolete request skipped");
        Require(!calls[0].Preserve&&calls[1].Preserve,"frame once then preserve");
        preview.ShowScene(Scene("switch"),preserveView:false);preview.ShowScene(Scene("switch-edited"));
        preview.FlushPendingAsync().GetAwaiter().GetResult();
        Require(calls[^1].Id=="switch-edited"&&!calls[^1].Preserve,"reframe survives debounce of same selection edits");
        JunctionSignalQueueTests();
    }

    static void JunctionSignalQueueTests()
    {
        var loading = new TaskCompletionSource();
        var applying = new TaskCompletionSource();
        var scenes = new List<(string Era, bool Preserve, NativeViewerJunctionSignal? Signal)>();
        var signals = new List<NativeViewerJunctionSignal?>();
        using var preview = new NativeAssetPreview((scene, preserve, signal) => {
            scenes.Add((scene.Junction!.Era, preserve, signal));
            return scenes.Count == 1 ? loading.Task : Task.CompletedTask;
        }, signal => {
            signals.Add(signal);
            return signal?.Phase == "pause" ? applying.Task : Task.CompletedTask;
        });
        NativeAssetScene Scene(string era, bool crossing = true)
        {
            var appearance = new JsonObject();
            if (crossing) appearance["pedestrian_crossing"] = new JsonObject();
            return new([], Junction: new(era, appearance, new Dictionary<string, string>()));
        }

        preview.SetJunctionSignalPhase("traffic_light", "vehicle", "wait");
        preview.ShowScene(Scene("mid"));
        Task first = preview.FlushPendingAsync();
        Require(scenes.Single().Signal?.Phase == "wait", "initial junction load carries the selected phase");
        preview.SetJunctionSignalPhase("traffic_light", "vehicle", "pause");
        preview.SetJunctionSignalPhase("traffic_light", "vehicle", "go");
        loading.SetResult();
        Dispatcher.UIThread.RunJobs();
        Require(first.IsCompletedSuccessfully && signals.Single()?.Phase == "go" && scenes.Count == 1,
            "phase clicks during a junction load apply only the latest phase without reframing");

        preview.SetJunctionSignalPhase("traffic_light", "vehicle", "pause");
        preview.ShowScene(Scene("late"));
        preview.ClearJunctionSignalPhase();
        preview.SetJunctionSignalPhase("pedestrian_crossing", "pedestrian", "go");
        Task second = preview.FlushPendingAsync();
        applying.SetResult();
        Dispatcher.UIThread.RunJobs();
        Require(second.IsCompletedSuccessfully && scenes[^1] == ("late", true, new NativeViewerJunctionSignal("pedestrian_crossing", "pedestrian", "go")) && signals.Count == 2,
            "latest phase survives a queued era change during an in-flight fast update");

        preview.ShowScene(Scene("old", crossing: false));
        preview.FlushPendingAsync().GetAwaiter().GetResult();
        Require(scenes[^1].Signal == null, "a crossing phase does not go to an appearance without its crossing");
        preview.ShowScene(Scene("late"));
        preview.FlushPendingAsync().GetAwaiter().GetResult();
        preview.ClearJunctionSignalPhase();
        preview.FlushPendingAsync().GetAwaiter().GetResult();
        Require(signals.Count == 3 && signals[^1] == null, "non-head selection clears the loaded phase without rebuilding");
    }
}
