using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed record NativeAssetModel(string Id, string Model, string Material, string? MaterialText = null,
    NativeViewerVector Position = default, NativeViewerVector Rotation = default,
    NativeViewerModelShaderProfile Shader = NativeViewerModelShaderProfile.Infrastructure,
    float Scale = 1, int MeshPart = -1, NativeViewerVector? AxisScale = null);
internal sealed record NativeAssetSurface(NativeViewerSurfaceLayer Layer, string? MaterialText = null);
internal sealed record NativeAssetScene(IReadOnlyList<NativeAssetModel> Models,
    IReadOnlyList<NativeAssetSurface>? Surfaces = null, IReadOnlyList<NativeViewerPrimitive>? Markers = null,
    IReadOnlyList<NativeViewerBillboard>? Lights = null);

/// <summary>One private native process per editor. Draft files never replace catalogue assets.</summary>
internal sealed class NativeAssetPreview : Border, IDisposable
{
    readonly TextBlock status = new() { Text = "Choose an asset to preview.", Margin = new(8), Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    readonly DockPanel panel = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly NativeAssetPreviewFiles files;
    readonly Func<NativeAssetScene, bool, Task>? testTransport;
    NativeAssetScene? requested;
    (JsonObject Data, IReadOnlyDictionary<string,string> Assets)? requestedTree;
    NativeViewerClient? owned;
    long revision, rendered = -1;
    long frameRequest, framed;
    bool busy, loaded, disposed;
    Task pending = Task.CompletedTask;
    internal NativeViewerViewport? Viewport { get; }
    internal event Action<NativeViewerClick>? Clicked;
    internal event Action<NativeViewerEra>? EraChanged;
    internal string? Error { get; private set; }

    internal NativeAssetPreview(string gameRoot, bool headless = false, bool lightControl = true,
        bool seasonControl = false, bool eraControl = false)
    {
        MinHeight = 250; Background = Brush.Parse("#303638"); ClipToBounds = true;
        files = new NativeAssetPreviewFiles(Path.Combine(gameRoot, "media_soviet"));
        DockPanel.SetDock(status, Dock.Top); panel.Children.Add(status); Child = panel;
        debounce.Tick += (_, _) => { debounce.Stop(); if (!busy) pending = FlushAsync(); };
        string helper = Path.Combine(AppContext.BaseDirectory, "WorldOverhaul.NativeViewer.exe");
        bool isHeadless = Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime;
        if (headless || isHeadless) {
            status.Text = "Native asset preview";
            return;
        }
        Viewport = new NativeViewerViewport { ViewerExecutable = helper, GameRoot = gameRoot,
            ContentRoot = Path.Combine(gameRoot, "WorldOverhaul"), CameraMode = NativeViewerCameraMode.CenterOrbit,
            Interactive = true, TimeOfDay = 12, LightControl = lightControl, SeasonControl = seasonControl,
            EraControl = eraControl, ResetViewControl = true, Season = NativeViewerSeason.Spring };
        Viewport.Ready += client => { owned = client; if (!busy) pending = FlushAsync(); };
        Viewport.InitializationFailed += Fail;
        Viewport.Failed += Fail;
        Viewport.Clicked += value => Clicked?.Invoke(value);
        Viewport.EraChanged += value => EraChanged?.Invoke(value);
        panel.Children.Add(Viewport);
    }

    internal void ShowScene(NativeAssetScene scene, bool preserveView = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // Snapshot collections so callers may continue editing their draft.
        requested = scene with { Models = scene.Models.ToArray(), Surfaces = scene.Surfaces?.Select(surface => surface with {
            Layer = surface.Layer with { Vertices = surface.Layer.Vertices.ToArray(), Indices = surface.Layer.Indices.ToArray() }
        }).ToArray(),
            Markers = scene.Markers?.ToArray(), Lights = scene.Lights?.ToArray() };
        requestedTree = null;
        if (!preserveView) ++frameRequest;
        ++revision; debounce.Stop(); debounce.Start();
    }

    internal NativeAssetPreview(Func<NativeAssetScene,bool,Task> transport) : this(Path.GetTempPath(), true) { testTransport = transport; }
    internal Task FlushPendingAsync() { debounce.Stop(); if (!busy) pending = FlushAsync(); return pending; }

    internal void ShowTree(JsonObject data, IReadOnlyDictionary<string,string> assets, bool preserveView = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        requestedTree = ((JsonObject)data.DeepClone(), new Dictionary<string,string>(assets)); requested = null;
        if (!preserveView) ++frameRequest;
        ++revision; debounce.Stop(); debounce.Start();
    }

    async Task FlushAsync()
    {
        var client = Viewport?.Client;
        if (busy || disposed || (testTransport == null && (owned == null || client == null))) return;
        busy = true;
        try {
            while (!disposed && (requested != null || requestedTree != null) && rendered != revision) {
                long current = revision;
                var next = requested; var tree = requestedTree;
                long frame = frameRequest;
                bool preserve = loaded && frame == framed;
                try {
                    // Preparation runs outside the UI thread. Each revision has unique immutable paths,
                    // including textures: C3D caches resources by filename.
                    if (testTransport != null) await testTransport(next!, preserve);
                    else if (tree is {} species) {
                        string catalogue = await Task.Run(() => files.StageTree(species.Data, species.Assets));
                        if (disposed) return;
                        if (current != revision) continue;
                        await client!.RefreshTreesAsync(catalogue, [new("tree", "preview", new(0,10,0))], preserveView:preserve);
                    } else {
                        var staged = await Task.Run(() => files.Stage(next!));
                        if (disposed) return;
                        if (current != revision) continue;
                        await client!.ReplaceAssetSceneAsync(staged.Models, staged.Surfaces, next!.Markers ?? [], staged.Lights, preserve);
                    }
                    loaded = true;
                    framed = frame;
                    if (current == revision) { rendered = current; Error = null; status.IsVisible = false; }
                } catch (Exception error) {
                    if (disposed) return;
                    if (current == revision) { Fail(error); break; }
                }
            }
        } finally { busy = false; }
    }

    void Fail(Exception error) { if (disposed) return; Error = error.Message; status.Text = "Preview unavailable: " + error.Message; status.IsVisible = true; }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; debounce.Stop(); panel.Children.Clear(); _ = ReleaseAsync();
    }
    async Task ReleaseAsync()
    {
        try { if (owned != null) await owned.DisposeAsync(); await pending; }
        finally { files.Dispose(); }
    }
}
