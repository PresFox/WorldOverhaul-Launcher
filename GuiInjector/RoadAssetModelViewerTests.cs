using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class RoadAssetModelViewerTests
{
    internal static int RunLive(string[] args)
    {
        try
        {
            ViewerSmokeApp.RuntimeRoot = Path.GetFullPath(Program.Argument(args, "--runtime-root") ?? throw new ArgumentException("--runtime-root required"));
            ViewerSmokeApp.Output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new ArgumentException("--output required"));
            if (Directory.Exists(ViewerSmokeApp.Output) || File.Exists(ViewerSmokeApp.Output)) throw new IOException("Use a new output directory.");
            Directory.CreateDirectory(ViewerSmokeApp.Output);
            return AppBuilder.Configure<ViewerSmokeApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    public sealed class ViewerSmokeApp : Application
    {
        internal static string RuntimeRoot = "", Output = "";
        public override void Initialize() { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light; Styles.Add(new FluentTheme()); }
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var viewer = new RoadAssetModelViewer();
                var window = new Window { Title = "Road asset viewer validation", Width = 720, Height = 720, Content = viewer };
                desktop.MainWindow = window;
                window.Opened += async (_, _) =>
                {
                    int code = 1;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                    try
                    {
                        var library=new RoadContentLibrary(RuntimeRoot);
                        var lights=library.Load(RoadContentKind.Lights);
                        var lamp=library.Edit(lights.FirstOrDefault(e=>e.Data["internal_name"]?.GetValue<string>()=="moscow_single")??lights.First());
                        string mediaRoot=Path.Combine(Path.GetDirectoryName(RuntimeRoot)!,"media_soviet");
                        viewer.LoadModel(lamp.ModelPath,lamp.MaterialPath,mediaRoot);
                        if (!viewer.HasModel) throw new IOException(viewer.Error);
                        viewer.SetLampOffsets([new Vector3(3, 10.67f, 0)], 0);
                        async Task<byte[]> Capture(bool top=false)
                        {
                            var result = new TaskCompletionSource<byte[]>();
                            viewer.CapturePreview(bytes => { if (bytes == null) result.TrySetException(new IOException(viewer.Error??"Preview capture failed.")); else result.TrySetResult(bytes); },topPreview:top);
                            return await result.Task.WaitAsync(timeout.Token);
                        }
                        var solid = await Capture();
                        File.WriteAllBytes(Path.Combine(Output, "light-model-native.png"), solid);
                        using(var image=SkiaSharp.SKBitmap.Decode(solid))
                            if(image.Width!=512||image.Height!=512||solid.Length<1500)throw new IOException("Missing native catalogue photo.");
                        viewer.SetLampOffsets([new Vector3(-2, 8, 1)], 0);
                        var moved = await Capture();
                        if (!moved.SequenceEqual(solid)) throw new IOException("Lamp editing markers leaked into the clean native preview.");
                        var prop=library.Load(RoadContentKind.Barriers).First();
                        var draft=library.Edit(prop);
                        viewer.LoadModel(draft.ModelPath,draft.MaterialPath,mediaRoot);
                        while (!viewer.Host.Viewport.IsGlReady) await Task.Delay(100, timeout.Token);
                        var topBytes=await Capture(true);
                        File.WriteAllBytes(Path.Combine(Output,"prop-top.png"),topBytes);
                        using(var topImage=SkiaSharp.SKBitmap.Decode(topBytes)){
                            var bounds=NmfReader.Read(draft.ModelPath).Bounds;
                            double expected=bounds.Extent.X/bounds.Extent.Z,actual=(double)topImage.Width/topImage.Height;
                            if(Math.Abs(actual/expected-1)>.15)throw new IOException("Top preview lost model width/length proportions.");
                        }
                        Console.WriteLine("PASS cropped top preview retains prop width/length proportions");
                        File.WriteAllText(Path.Combine(Output, "result.txt"), "PASS: native front preview, no lamp markers, transparent top preview. " + viewer.Host.Viewport.GlDescription);
                        Console.WriteLine("PASS catalogue viewer capture: " + viewer.Host.Viewport.GlDescription);
                        code = 0;
                    }
                    catch (Exception ex)
                    {
                        string message = ex is OperationCanceledException ? "Model viewer capture timed out. " + viewer.Host.Viewport.GlFailure : ex.ToString();
                        File.WriteAllText(Path.Combine(Output, "result.txt"), "FAIL: " + message);
                        Console.Error.WriteLine(message);
                    }
                    finally { viewer.Dispose(); desktop.Shutdown(code); }
                };
            }
            base.OnFrameworkInitializationCompleted();
        }
    }

    internal static void Run(string runtimeRoot)
    {
        foreach(var token in new[]{"$TEXTURE","$TEXTURE_MTL","$TEXTURE_NOMIP","$TEXTURE_NOMIP_MTL"}){
            var parsed=MtlMaterials.Parse("$SUBMATERIAL test\n"+token+" 0 diffuse.dds\n"+token+" 1 spec.dds\n$END\n").Single();
            if(parsed.DiffuseTexture!="diffuse.dds"||parsed.DiffuseRelativeToMtl!=token.EndsWith("_MTL"))throw new Exception("Texture token or path root lost: "+token);
        }
        var library=new RoadContentLibrary(runtimeRoot);
        foreach(var kind in new[]{RoadContentKind.Lights,RoadContentKind.Barriers})foreach(var entry in library.Load(kind)){
            var draft=library.Edit(entry);
            var textured=RoadAssetModelViewer.LoadScene(draft.ModelPath,draft.MaterialPath,Path.Combine(Path.GetDirectoryName(runtimeRoot)!,"media_soviet"));
            if(textured.Materials.Count==0||textured.Materials.Any(m=>m.Diffuse==null||m.Problem!=null))throw new Exception("Catalogue texture missing: "+entry.Id+" "+string.Join(";",textured.Materials.Select(m=>m.Problem)));
        }
        var surfaces = Path.Combine(runtimeRoot, "vfx", "infrastructure", "surfaces");
        var models = Directory.EnumerateFiles(surfaces, "*.nmf", SearchOption.AllDirectories)
            .Where(p => p.Contains("lights", StringComparison.OrdinalIgnoreCase) || p.Contains("barriers", StringComparison.OrdinalIgnoreCase) || p.Contains("props", StringComparison.OrdinalIgnoreCase)).Take(30).ToArray();
        if (models.Length == 0) throw new Exception("Model viewer fixtures missing.");
        foreach (var path in models)
        {
            var expected = NmfReader.Read(path);
            var material = Path.ChangeExtension(path, ".mtl");
            var scene = RoadAssetModelViewer.LoadScene(path, File.Exists(material) ? material : null, Path.Combine(Path.GetDirectoryName(runtimeRoot)!, "media_soviet"));
            if (scene.Bounds != expected.Bounds || scene.Meshes.Count != expected.Meshes.Count) throw new Exception("Model viewer altered geometry: " + path);
        }
        var positions = new[] { new Vector3(-2, 6, 0), new Vector3(2, 6, 0) };
        var overlay = RoadAssetModelViewer.BuildOverlay(positions, 1, 2);
        if (overlay.Handles.Count != 2 || overlay.Handles[0].Point != positions[0] || overlay.Handles[1].Point != positions[1] || overlay.Handles[0].Color == overlay.Handles[1].Color || overlay.Lines.Count != 9)
            throw new Exception("Model viewer lamp position/selection overlay incorrect.");
        var changed = RoadAssetModelViewer.BuildOverlay([new Vector3(3, 8, 1)], 0, 2);
        if (changed.Handles.Count != 1 || changed.Handles[0].Point != new Vector3(3, 8, 1)) throw new Exception("Model viewer retained old offsets.");
        var circles=RoadAssetModelViewer.BuildOverlay(positions,0,2,[5,3]);
        var yellow=circles.Lines.Where(l=>l.Color==new Vector4(1,1,0,1)).ToArray();
        if(yellow.Length!=192)throw new Exception("Expected one radius circle per lamp.");
        for(int i=0;i<yellow.Length;i++){
            int lamp=i/96;float radius=lamp==0?5:3;
            foreach(var point in new[]{yellow[i].A,yellow[i].B}){
                float distance=Vector2.Distance(new(point.X,point.Z),new(positions[lamp].X,positions[lamp].Z));
                if(Math.Abs(distance-radius)>.001f||Math.Abs(point.Y-.02f)>.001f)throw new Exception("Light radius circle offset or scale is wrong.");
            }
        }
        Console.WriteLine($"PASS model viewer: {models.Length} installed NMF fixtures and lamp markers");
    }
}

