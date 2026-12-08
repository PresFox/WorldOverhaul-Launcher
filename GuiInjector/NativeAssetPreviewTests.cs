using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal static class NativeAssetPreviewTests
{
    internal static void Run(string root)
    {
        CatalogueMaterialAdjustmentTests.Run(root);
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
    }
}
