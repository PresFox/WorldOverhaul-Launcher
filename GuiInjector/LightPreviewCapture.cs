using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// One private renderer per Save. All eras use a clean, fixed view and keep the
// editor's camera, clock, selection and pending rendering independent.
internal sealed class LightPreviewCapture : IAsyncDisposable
{
    readonly RoadContentLibrary library;
    readonly NativeViewerClient client;
    readonly NativeAssetPreviewFiles files;
    readonly string mediaRoot;
    RgbaImage? poolTexture;

    LightPreviewCapture(RoadContentLibrary library, NativeViewerClient client, string gameRoot)
    {
        this.library = library;
        this.client = client;
        mediaRoot = Path.Combine(gameRoot,"media_soviet");
        files = new(mediaRoot);
    }

    internal static async Task<LightPreviewCapture> StartAsync(RoadContentLibrary library,string runtime,CancellationToken token=default)
    {
        runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtime));
        string game = Directory.GetParent(runtime)!.FullName;
        string executable = Path.Combine(AppContext.BaseDirectory,"WorldOverhaul.NativeViewer.exe");
        var client = await NativeViewerClient.StartAsync(new(executable,game,CameraMode:NativeViewerCameraMode.Off,Width:512,Height:512,Hidden:true,
            ContentRoot:runtime,Lighting:NativeViewerLighting.Night),token);
        return new(library,client,game);
    }

    internal async Task<LightPreviewImages> CaptureAsync(RoadContentDraft appearance,CancellationToken token=default)
    {
        var lights = appearance.Data["lamps"]?.AsArray().OfType<JsonObject>().Select(LightLamp.From).ToArray() ?? [];
        float vertical = LightModelPlacement.Position(appearance).Y;
        var shift = LightModelPlacement.MeshShift(appearance);
        var position = new Vector3(shift.X, LightPreviewGeometry.GroundY + vertical, shift.Z);
        var model = new NativeAssetModel("light",appearance.ModelPath,appearance.MaterialPath,library.MaterialText(appearance),
            new(position.X,position.Y,position.Z),NormalMaps:library.NormalMaps(appearance));
        var billboards = new List<NativeViewerBillboard>();
        for(int i=0;i<lights.Length;i++) {
            var lamp=lights[i];
            LightPreviewGeometry.AddLamp(billboards,i,new(lamp.Position.X,lamp.Position.Y+position.Y,lamp.Position.Z),
                lamp.Radius,lamp.Colour,lamp.Strength);
        }
        var (geometry,staged) = await Task.Run(() => (NmfReader.Read(appearance.ModelPath),
            files.Stage(new([model], Lights:billboards))),token);
        if(geometry.Bounds.IsEmpty)throw new IOException("The light model has no geometry to photograph.");
        var bounds = new Bounds3(geometry.Bounds.Min+position, geometry.Bounds.Max+position);
        var plan = LightTopImage.Frame(bounds,geometry,lights);
        var result = await client.ReplaceAssetSceneAsync(staged.Models,staged.Surfaces,[],staged.Lights,token:token);
        long revision = result.GetProperty("roadSceneRevision").GetInt64();
        await client.SetEditorCameraAsync(LightPreviewGeometry.SideCamera(bounds,lights,position.Y),token);
        byte[] side = await client.CaptureLightSideAsync(revision,token);
        byte[] topPlate = await client.CaptureLightTopAsync(revision,plan.Size,plan.CenterX,plan.CenterZ,plan.WorldWidth,token);
        byte[] top = await Task.Run(()=>{
            if(lights.Length>0 && poolTexture==null){
                string path=Path.Combine(mediaRoot,"lamp_decal.dds");
                poolTexture=DdsImage.Decode(File.ReadAllBytes(path),path);
            }
            return LightTopImage.Compose(plan,topPlate,lights,poolTexture);
        },token);
        return new(side,top);
    }

    public async ValueTask DisposeAsync()
    {
        try { await client.DisposeAsync(); }
        finally { files.Dispose(); }
    }
}

internal static class LightPreviewGeometry
{
    internal const float GroundY=10;

    internal static void AddLamp(List<NativeViewerBillboard> list,int index,NativeViewerVector position,
        float radius,NativeViewerColor colour,float strength)
    {
        if(radius<=0)return;
        list.Add(new("glow-"+index,"",position,1.2f,1.2f,colour,Pickable:false,Style:NativeViewerBillboardStyle.LampGlow,Strength:strength));
        list.Add(new("ground-"+index,"",new(position.X,GroundY,position.Z),radius*2,radius*2,colour,Pickable:false,
            Style:NativeViewerBillboardStyle.GroundLight,Strength:strength));
    }

    internal static NativeViewerCamera SideCamera(Bounds3 bounds,IReadOnlyList<LightLamp> lamps,float modelY)
    {
        foreach(var lamp in lamps) {
            var p=lamp.Position with {Y=lamp.Position.Y+modelY};
            bounds=bounds.Union(new(p-new Vector3(.6f),p+new Vector3(.6f)));
        }
        bool lookAlongZ=bounds.Extent.X>=bounds.Extent.Z;
        const float pitch=-.08f;
        float planarWidth=lookAlongZ?bounds.Extent.X:bounds.Extent.Z;
        float depth=lookAlongZ?bounds.Extent.Z:bounds.Extent.X;
        float height=bounds.Extent.Y*MathF.Cos(pitch)+depth*MathF.Abs(MathF.Sin(pitch));
        float distance=.5f*(depth+bounds.Extent.Y*MathF.Abs(MathF.Sin(pitch)))+
            Math.Max(1f,Math.Max(height,planarWidth))*.59f/MathF.Tan(MathF.PI/8);
        var center=bounds.Center;
        float horizontal=distance*MathF.Cos(pitch);
        return new(center.X-(lookAlongZ?0:horizontal),center.Y-distance*MathF.Sin(pitch),
            center.Z-(lookAlongZ?horizontal:0),lookAlongZ?0:MathF.PI/2,pitch);
    }
}
