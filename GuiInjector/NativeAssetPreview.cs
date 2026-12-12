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
    float Scale = 1, int MeshPart = -1, NativeViewerVector? AxisScale = null,
    IReadOnlyDictionary<string, CatalogueNormalAdjustment>? NormalMaps = null, bool MirrorX = false);
internal sealed record NativeAssetSurface(NativeViewerSurfaceLayer Layer, string? MaterialText = null);
internal sealed record NativeRoadSurfaceMaterial(string Path, string MaterialText, CatalogueNormalAdjustment? Normal = null);
internal sealed record NativeJunctionPreview(string Era, JsonObject Appearance, IReadOnlyDictionary<string,string> Emissives,
    IReadOnlyDictionary<string,string>? Markings = null);
internal sealed record NativeRailBridgePreview(string Definition, string SourceDefinition, string Era,
    IReadOnlyDictionary<string,byte[]> Assets);
internal sealed record NativeAssetScene(IReadOnlyList<NativeAssetModel> Models,
    IReadOnlyList<NativeAssetSurface>? Surfaces = null, IReadOnlyList<NativeViewerPrimitive>? Markers = null,
    IReadOnlyList<NativeViewerBillboard>? Lights = null, NativeRoadSurfaceMaterial? RoadSurface = null, NativeViewerBridgeSpecimen? Bridge = null,
    NativeJunctionPreview? Junction = null, NativeFactoryConnectionPreview? FactoryConnection = null, bool ElectricityLine = false,
    bool UndergroundElectricityLine = false, NativeRailBridgePreview? RailBridge = null, IReadOnlyList<string>? FramingModels = null);

/// <summary>One private native process per editor. Draft files never replace catalogue assets.</summary>
internal sealed class NativeAssetPreview : Border, IDisposable
{
    readonly TextBlock status = new() { Text = "Choose an asset to preview.", Margin = new(8), Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    readonly DockPanel panel = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly NativeAssetPreviewFiles files;
    readonly Func<NativeAssetScene, bool, NativeViewerJunctionSignal?, Task>? testTransport;
    readonly Func<NativeViewerJunctionSignal?, Task>? testSignalTransport;
    NativeAssetScene? requested;
    (JsonObject Data, IReadOnlyDictionary<string,string> Assets)? requestedTree;
    NativeViewerClient? owned;
    NativeViewerJunctionSignal? requestedSignal, appliedSignal;
    long revision, rendered = -1;
    long renderedSceneRevision;
    long frameRequest, framed;
    long focusRequest;
    bool busy, loaded, disposed, bridgeWater, underground;
    Task pending = Task.CompletedTask;
    internal NativeViewerViewport? Viewport { get; }
    internal NativeViewerLighting InitialLighting { get; }
    internal event Action<NativeViewerClick>? Clicked;
    internal event Action<NativeViewerEra>? EraChanged;
    internal string? Error { get; private set; }

    internal NativeAssetPreview(string gameRoot, bool headless = false, bool lightControl = true,
        bool seasonControl = false, bool eraControl = false, NativeViewerLighting initialLighting = NativeViewerLighting.Day)
    {
        InitialLighting = initialLighting;
        Background = Brush.Parse("#303638"); ClipToBounds = true;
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
            Interactive = true, Lighting = InitialLighting, LightControl = lightControl, SeasonControl = seasonControl,
            EraControl = eraControl, ResetViewControl = true, Season = NativeViewerSeason.Spring };
        Viewport.Ready += client => {
            owned = client; loaded = false; bridgeWater = false; underground = false; rendered = -1; renderedSceneRevision = 0;
            appliedSignal = null;
            if (!busy) pending = FlushAsync();
        };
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
        requested = scene with { Models = scene.Models.ToArray(), FramingModels = scene.FramingModels?.ToArray(), Surfaces = scene.Surfaces?.Select(surface => surface with {
            Layer = surface.Layer with { Vertices = surface.Layer.Vertices.ToArray(), Indices = surface.Layer.Indices.ToArray() }
        }).ToArray(),
            Markers = scene.Markers?.ToArray(), Lights = scene.Lights?.ToArray(),
            Bridge = scene.Bridge is {} bridge ? bridge with { SideOffsets = bridge.SideOffsets.ToArray() } : null,
            RailBridge = scene.RailBridge is {} railBridge ? railBridge with {
                Assets = new Dictionary<string,byte[]>(railBridge.Assets,StringComparer.OrdinalIgnoreCase)
            } : null,
            Junction = scene.Junction is {} junction ? junction with {
                Appearance = (JsonObject)junction.Appearance.DeepClone(),
                Emissives = new Dictionary<string,string>(junction.Emissives),
                Markings = junction.Markings == null ? null : new Dictionary<string,string>(junction.Markings, StringComparer.OrdinalIgnoreCase)
            } : null,
            FactoryConnection = scene.FactoryConnection is {} factory
                ? factory with { Materials = new Dictionary<string,NativeFactoryMaterial>(factory.Materials, StringComparer.Ordinal) }
                : null };
        requestedTree = null;
        if (!preserveView) ++frameRequest;
        ++revision; debounce.Stop(); debounce.Start();
    }

    internal NativeAssetPreview(Func<NativeAssetScene,bool,Task> transport) : this((scene, preserve, _) => transport(scene, preserve)) { }
    internal NativeAssetPreview(Func<NativeAssetScene,bool,NativeViewerJunctionSignal?,Task> transport,
        Func<NativeViewerJunctionSignal?,Task>? signalTransport = null) : this(Path.GetTempPath(), true)
    {
        testTransport = transport;
        testSignalTransport = signalTransport;
    }
    internal Task FlushPendingAsync() { debounce.Stop(); if (!busy) pending = FlushAsync(); return pending; }

    internal void SetJunctionSignalPhase(string element, string family, string phase) =>
        QueueJunctionSignal(new(element, family, phase));

    internal void ClearJunctionSignalPhase() => QueueJunctionSignal(null);

    void QueueJunctionSignal(NativeViewerJunctionSignal? signal)
    {
        if (disposed || requestedSignal == signal) return;
        requestedSignal = signal;
        if (!busy && rendered == revision && requested?.Junction != null) pending = FlushAsync();
    }

    NativeViewerJunctionSignal? SignalFor(NativeAssetScene? scene)
    {
        if (scene?.Junction is not {} junction) return null;
        return requestedSignal?.Element == "pedestrian_crossing" && junction.Appearance["pedestrian_crossing"] is not JsonObject
            ? null : requestedSignal;
    }

    internal async Task FocusJunctionElementAsync(string element)
    {
        long selection = ++focusRequest;
        if (disposed || Viewport == null || requested?.Junction == null) return;
        try
        {
            if (await Viewport.Initialization != null || disposed || selection != focusRequest) return;
            await FlushPendingAsync();
            if (disposed || selection != focusRequest || requested?.Junction == null || rendered != revision ||
                renderedSceneRevision <= 0 || !IsVisible || Viewport.Client is not {} client) return;
            await client.FocusJunctionElementAsync(element, renderedSceneRevision);
        }
        catch (Exception error) { if (!disposed && selection == focusRequest) Fail(error); }
    }

    internal async Task FocusRailCrossingSectionAsync(string section)
    {
        string id = section switch {
            "pole" or "lights" => "crossing_pole_near",
            "barrier" => "crossing_barrier_near",
            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
        long selection = ++focusRequest;
        if (disposed || Viewport == null) return;
        try {
            if (await Viewport.Initialization != null || disposed || selection != focusRequest) return;
            await FlushPendingAsync();
            if (disposed || selection != focusRequest || requested?.Models.Any(model => model.Id == id) != true ||
                rendered != revision || renderedSceneRevision <= 0 || !IsVisible || Viewport.Client is not {} client) return;
            await client.FocusAssetModelAsync(id, renderedSceneRevision, reverseFace: true);
        }
        catch (Exception error) { if (!disposed && selection == focusRequest) Fail(error); }
    }

    internal Task<byte[]> CaptureRoadSurfacePreviewAsync() => CapturePreviewAsync(roadSurface:true);
    internal Task<byte[]> CaptureModelPreviewAsync() => CapturePreviewAsync(roadSurface:false);

    async Task<byte[]> CapturePreviewAsync(bool roadSurface)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Viewport is null || (requested is null && requestedTree is null) || (requested?.RoadSurface is not null) != roadSurface)
            throw new InvalidOperationException("Open the selected asset in the native viewer to generate its preview.");
        long requestedRevision = revision;
        if (await Viewport.Initialization is {} failure)
            throw new IOException("The native viewer could not initialize.", failure);
        await FlushPendingAsync();
        if (disposed || rendered != requestedRevision || revision != requestedRevision || Viewport.Client is not {} client || renderedSceneRevision <= 0)
            throw new IOException(Error ?? "Wait for the selected asset to finish rendering, then try again.");
        long sceneRevision = renderedSceneRevision;
        byte[] png = roadSurface ? await client.CaptureRoadSurfacePreviewAsync(sceneRevision) : requested?.RailBridge != null
            ? await client.CaptureRailDefinitionPreviewAsync(sceneRevision) : await client.CaptureAssetPreviewAsync(sceneRevision);
        if (disposed || revision != requestedRevision || Viewport.Client != client || sceneRevision != client.RoadSceneRevision)
            throw new IOException("The asset changed while its preview was being captured. Generate the preview again.");
        return png;
    }

    internal void ShowTree(JsonObject data, IReadOnlyDictionary<string,string> assets, bool preserveView = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        requestedTree = ((JsonObject)data.DeepClone(), new Dictionary<string,string>(assets)); requested = null;
        if (!preserveView) ++frameRequest;
        ++revision; debounce.Stop(); debounce.Start();
    }

    async Task FlushAsync()
    {
        if (busy || disposed) return;
        busy = true;
        try {
            while (!disposed && (requested != null || requestedTree != null)) {
                var client = owned;
                if (testTransport == null && (client == null || client != Viewport?.Client)) return;
                long current = revision;
                var next = requested; var tree = requestedTree;
                var signal = SignalFor(next);
                if (rendered == current) {
                    // Coalesce lamp clicks with each other and with scene loads. The fast
                    // update targets the frame currently owned by this connection.
                    if (next?.Junction == null || signal == appliedSignal) break;
                    try {
                        if (testTransport != null) {
                            if (testSignalTransport != null) await testSignalTransport(signal);
                        } else {
                            if (renderedSceneRevision <= 0) break;
                            var reply = await client!.SetJunctionSignalPhaseAsync(renderedSceneRevision, signal);
                            if (!reply.GetProperty("applied").GetBoolean()) {
                                if (client != owned || current != revision || signal != SignalFor(requested)) continue;
                                break;
                            }
                        }
                        if (client == owned) appliedSignal = signal;
                    } catch (Exception error) {
                        if (disposed) return;
                        if (client != owned || current != revision || signal != SignalFor(requested)) continue;
                        Fail(error);
                        break;
                    }
                    continue;
                }
                long frame = frameRequest;
                bool preserve = loaded && frame == framed;
                bool previousWater = bridgeWater;
                bool previousUnderground = underground;
                async Task SelectUnderground(bool enabled)
                {
                    if (enabled == underground) return;
                    await client!.SetUndergroundAsync(enabled);
                    if (client == owned) underground = enabled;
                }
                async Task SelectTerrain(bool water)
                {
                    if (water == bridgeWater) return;
                    await client!.SetTerrainPresetAsync(water ? NativeViewerTerrainPreset.BridgeAsset : NativeViewerTerrainPreset.Flat);
                    if (client == owned) bridgeWater = water;
                }
                try {
                    // Preparation runs outside the UI thread. Each revision has unique immutable paths,
                    // including textures: C3D caches resources by filename.
                    if (testTransport != null) await testTransport(next!, preserve, signal);
                    else if (tree is {} species) {
                        string catalogue = await Task.Run(() => files.StageTree(species.Data, species.Assets));
                        if (disposed) return;
                        if (client != owned || current != revision) continue;
                        await SelectTerrain(false);
                        await SelectUnderground(false);
                        if (client != owned || current != revision) continue;
                        var reply = await client!.RefreshTreesAsync(catalogue, [new("tree", "preview", new(0,10,0))], preserveView:preserve);
                        renderedSceneRevision = reply.TryGetProperty("roadSceneRevision",out var value) ? value.GetInt64() : 0;
                    } else {
                        var staged = await Task.Run(() => files.Stage(next!));
                        if (disposed) return;
                        if (client != owned || current != revision) continue;
                        if (next!.Bridge == null && next.RailBridge == null) await SelectTerrain(false);
                        // Asset replacements carry mode in their native transaction. The other
                        // preview commands restore normal mode before they frame their scene.
                        if (next.Bridge != null || next.RailBridge != null || staged.JunctionCatalogue != null || staged.FactoryMaterials != null || staged.RoadSurfaceMaterial != null)
                            await SelectUnderground(false);
                        if (client != owned || current != revision) continue;
                        if (next.RailBridge is {} railBridge && staged.RailBridgeDefinition is {} railDefinition) {
                            await client!.SetTerrainPresetAsync(NativeViewerTerrainPreset.Bridge);
                            await client.SetWaterAsync(true);
                            if (client != owned || current != revision) continue;
                            var reply = await client.LoadBridgeAsync(railDefinition, railBridge.Era, length:200, height:10,
                                sourceDefinition:railBridge.SourceDefinition, preserveView:preserve);
                            if (client == owned) bridgeWater = true;
                            renderedSceneRevision = reply.GetProperty("roadSceneRevision").GetInt64();
                        } else if (next.Bridge is {} bridge) {
                            var reply = await client!.SetBridgeAssetPreviewAsync(staged.Models, bridge, preserve);
                            if (client == owned) bridgeWater = true;
                            renderedSceneRevision = reply.GetProperty("roadSceneRevision").GetInt64();
                        } else if (staged.JunctionCatalogue is {} catalogue) {
                            if (client != owned || current != revision) continue;
                            signal = SignalFor(next);
                            var reply = await client!.SetJunctionPreviewAsync(catalogue, next.Junction!.Era, preserve, signal, default);
                            renderedSceneRevision = reply.GetProperty("roadSceneRevision").GetInt64();
                        } else if (staged.FactoryMaterials is {} factoryMaterials && next.FactoryConnection is {} factory) {
                            var reply = await client!.SetFactoryConnectionPreviewAsync(factory.Width, factory.VerticalOffset,
                                factory.SampleDistance, factoryMaterials, factory.SelectedRole, preserve);
                            renderedSceneRevision = reply.GetProperty("roadSceneRevision").GetInt64();
                        } else if (staged.RoadSurfaceMaterial is {} material) {
                            var reply = await client!.SetRoadSurfacePreviewAsync(material, preserve);
                            renderedSceneRevision = reply.GetProperty("roadSceneRevision").GetInt64();
                        } else {
                            var reply = await client!.ReplaceAssetSceneAsync(staged.Models, staged.Surfaces, next!.Markers ?? [], staged.Lights, preserve,
                                next.ElectricityLine, next.UndergroundElectricityLine, default, next.FramingModels);
                            if (client == owned) underground = next.ElectricityLine && next.UndergroundElectricityLine;
                            // Older helpers can display a model, but cannot take a revision-checked catalogue image.
                            renderedSceneRevision = reply.TryGetProperty("roadSceneRevision",out var value) ? value.GetInt64() : 0;
                        }
                    }
                    if (client != owned) continue;
                    appliedSignal = signal;
                    loaded = true;
                    framed = frame;
                    if (current == revision) { rendered = current; Error = null; status.IsVisible = false; }
                } catch (Exception error) {
                    if (disposed) return;
                    if (client != owned) continue;
                    try { await SelectTerrain(previousWater); await SelectUnderground(previousUnderground); }
                    catch (Exception restoreError) { Fail(restoreError); break; }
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
