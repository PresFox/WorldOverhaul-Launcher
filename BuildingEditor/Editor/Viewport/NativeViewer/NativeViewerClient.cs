using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

public sealed record NativeViewerOptions(string Executable, string GameRoot,
    nint ParentWindow = 0, int Width = 800, int Height = 600, string? StartupCommands = null,
    string? Model = null, string? Material = null, NativeViewerCameraMode CameraMode = NativeViewerCameraMode.Free,
    bool Interactive = false, bool Underground = false, NativeViewerCameraStart? CameraStart = null,
    NativeViewerLighting Lighting = NativeViewerLighting.Day, string? Road = null, string RoadEra = "default", float RoadLength = 250, string? ContentRoot = null,
    bool Trees = false, string? TreeCatalogue = null, bool Hidden = false, float? TimeOfDay = null,
    NativeViewerModelShaderProfile ModelShader = NativeViewerModelShaderProfile.Generic,
    NativeViewerTerrainPreset Terrain = NativeViewerTerrainPreset.Flat, NativeViewerWater? Water = null,
    string? RoadSourceDefinition = null, bool PreviewFog = false, bool RoadJunctions = false,
    string? Rail = null, string? RailSourceDefinition = null, string RailEra = "default", float RailLength = 200,
    string RailForm = "auto", string? Bridge = null, string? BridgeSourceDefinition = null,
    string BridgeEra = "default", float BridgeLength = 200, float BridgeHeight = 6);

public enum NativeViewerCameraMode { Free, Off, Orbit, ZoomOnly, PointOrbit, CenterOrbit, Ground, FirstPersonEditor }
public enum NativeViewerControlTip { Orbit, Slide, Ground, FirstPersonEditor }
public enum NativeViewerCameraStart { Top }
public enum NativeViewerLighting { Day, Night }
public enum NativeViewerDayPhase { Dawn, Day, Dusk, Night }
public enum NativeViewerPrimitiveType { Sphere, Box }
public enum NativeViewerBillboardStyle { Sprite, LampGlow, GroundLight, SignalGlow }
public enum NativeViewerSeason { Spring, SummerFall, Winter }
public enum NativeViewerEra { Old, Mid, Late }
public enum NativeViewerModelShaderProfile { Generic, Infrastructure, Sleeper, Vehicle }
public enum NativeViewerSurfaceShaderProfile { Road, BridgeDeck, RailBallast, RailTrack, RailRibbon, RailWire, Wire, Fence }
public enum NativeViewerTerrainPreset { Flat, River, Coast, Bridge, BuildingPlain, BuildingCoast, BuildingMountains, BuildingBorder, BridgeAsset, ElectricityLine }
/// <summary>Explicit water override. A null startup option keeps the terrain preset's default.</summary>
public readonly record struct NativeViewerWater(bool Enabled, float Level = 0);
public readonly record struct NativeViewerVector(float X, float Y, float Z);
public readonly record struct NativeViewerColor(float R, float G, float B, float A = 1);
public sealed record NativeViewerPrimitive(string Id, NativeViewerPrimitiveType Type, NativeViewerVector Position,
    NativeViewerVector Rotation, NativeViewerVector Dimensions, NativeViewerColor Color, bool Visible = true, bool Pickable = true,
    bool DepthTest = true);
/// <summary>Camera-facing textured quad. Width and height are scene units; alpha is supported.</summary>
public sealed record NativeViewerBillboard(string Id, string Texture, NativeViewerVector Position,
    float Width, float Height, NativeViewerColor Color, bool Visible = true, bool Pickable = true, bool DepthTest = true,
    NativeViewerBillboardStyle Style = NativeViewerBillboardStyle.Sprite, float Strength = 1, NativeViewerVector? Facing = null,
    int? FlashPhase = null);
public sealed record NativeViewerRoadEditTarget(int LaneIndex, string Kind);
public sealed record NativeViewerJunctionSignal(string Element, string Family, string Phase);
public sealed record NativeViewerRailCatalogueDraft(string Source, string Draft);
public sealed record NativeViewerClick(string Button, float X, float Y, string HitKind, string? ObjectId, NativeViewerVector? WorldPosition,
    NativeViewerRoadEditTarget? EditTarget = null, long SceneRevision = 0);
public sealed record NativeViewerHover(float X, float Y, string HitKind, string? ObjectId, NativeViewerVector? WorldPosition,
    NativeViewerRoadEditTarget? EditTarget = null, long SceneRevision = 0);

public readonly record struct NativeViewerCamera(float X, float Y, float Z, float Yaw, float Pitch);
public sealed record NativeViewerBridgeSpecimen(float HalfLength, float BankElevation, bool CurvedAlignment,
    bool SmoothCurves, float? PillarSpacing, float? PillarDistance, float? PillarEndClearance, float? DeckVerticalOffset,
    IReadOnlyList<float> SideOffsets, float? MinimumRadius = null, float SurfaceVerticalOffset = 0);
public sealed record NativeViewerTree(string Id, string Type, NativeViewerVector Position);
public sealed record NativeViewerSeasonalMaterials(string Grow, string Harvest, string Winter);
/// <summary>A mesh instance; positions are absolute scene coordinates, rotation is in radians, and Scale is a positive uniform factor.</summary>
public sealed record NativeViewerModelInstance(string Id, string Model, string Material,
    NativeViewerVector Position, NativeViewerVector Rotation = default, bool MirrorX = false,
    NativeViewerModelShaderProfile ShaderProfile = NativeViewerModelShaderProfile.Generic,
    NativeViewerSeasonalMaterials? SeasonalMaterials = null, float Scale = 1, int MeshPart = -1,
    NativeViewerVector? AxisScale = null, bool TransientModel = false)
{
    public string? BuildingDefinition { get; init; }
    public string? EmissiveMaterial { get; init; }
    public string? EmissiveModel { get; init; }
}
/// <summary>Native surface vertex with an explicit normal and tangent for rail and wire geometry.</summary>
public readonly record struct NativeViewerSurfaceVertex(float X, float Y, float Z, float U, float V,
    float TangentX = 1, float TangentZ = 0, float NormalX = 0, float NormalY = 1, float NormalZ = 0, float TangentY = 0, float Alpha = 1);
/// <summary>An indexed triangle layer using one of the game's infrastructure surface shader profiles.</summary>
public sealed record NativeViewerSurfaceLayer(string Id, string Material,
    IReadOnlyList<NativeViewerSurfaceVertex> Vertices, IReadOnlyList<uint> Indices,
    NativeViewerSurfaceShaderProfile ShaderProfile = NativeViewerSurfaceShaderProfile.Road,
    bool MaterialIsTexture = false, ushort TextureRotationDegrees = 0);

/// <summary>Owns one isolated native renderer. Commands are newline-delimited JSON on redirected stdio.</summary>
public sealed class NativeViewerClient : IAsyncDisposable
{
    readonly Process process;
    readonly SemaphoreSlim writer = new(1, 1);
    readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> pending = new();
    readonly TaskCompletionSource<nint> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Exception? failure;
    long nextId;
    long roadSceneRevision;
    int cameraMode;
    int disposed;
    readonly object disposeGate = new();
    Task? shutdown;
    public nint WindowHandle { get; private set; }
    public int ProcessId => process.Id;
    public long RoadSceneRevision => Interlocked.Read(ref roadSceneRevision);
    public NativeViewerCameraMode CameraMode => (NativeViewerCameraMode)Volatile.Read(ref cameraMode);
    public event Action<string>? Diagnostic;
    /// <summary>Raised on the protocol reader thread; the viewport marshals this to the UI thread.</summary>
    public event Action<NativeViewerClick>? Clicked;
    /// <summary>Raised on the protocol reader thread; the viewport marshals this to the UI thread.</summary>
    public event Action<NativeViewerHover>? Hovered;
    /// <summary>Raised on the protocol reader thread after native input or an acknowledged command changes the camera mode.</summary>
    public event Action<NativeViewerCameraMode>? CameraModeChanged;
    readonly object controlTipGate = new();
    readonly Queue<NativeViewerControlTip> pendingControlTips = new();
    Action<NativeViewerControlTip>? controlTipRequested;
    /// <summary>Native input guidance; early startup events wait for the viewport subscription.</summary>
    public event Action<NativeViewerControlTip> ControlTipRequested {
        add {
            NativeViewerControlTip[] queued;
            lock (controlTipGate) {
                controlTipRequested += value;
                queued = pendingControlTips.ToArray(); pendingControlTips.Clear();
            }
            foreach (var tip in queued) { try { value(tip); } catch { /* Isolate host callbacks. */ } }
        }
        remove { lock (controlTipGate) controlTipRequested -= value; }
    }
    void RaiseControlTip(NativeViewerControlTip tip)
    {
        Action<NativeViewerControlTip>? callback;
        lock (controlTipGate) {
            callback = controlTipRequested;
            if (callback is null) {
                if (pendingControlTips.Count < 8) pendingControlTips.Enqueue(tip);
                return;
            }
        }
        try { callback(tip); } catch { /* Client callbacks must not stop protocol reads. */ }
    }

    static string CameraModeToken(NativeViewerCameraMode mode) => mode switch {
        NativeViewerCameraMode.Free => "Free",
        NativeViewerCameraMode.Off => "Off",
        NativeViewerCameraMode.Orbit => "Orbit",
        NativeViewerCameraMode.ZoomOnly => "ZoomOnly",
        NativeViewerCameraMode.PointOrbit => "point-orbit",
        NativeViewerCameraMode.CenterOrbit => "center-orbit",
        NativeViewerCameraMode.Ground => "Ground",
        NativeViewerCameraMode.FirstPersonEditor => "FirstPersonEditor",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), "Unknown native viewer camera mode.")
    };
    static string ModelShaderToken(NativeViewerModelShaderProfile profile) => profile switch {
        NativeViewerModelShaderProfile.Generic => "generic",
        NativeViewerModelShaderProfile.Infrastructure => "infrastructure",
        NativeViewerModelShaderProfile.Sleeper => "sleeper",
        NativeViewerModelShaderProfile.Vehicle => "vehicle",
        _ => throw new ArgumentOutOfRangeException(nameof(profile), "Unknown model shader profile.")
    };
    static string SurfaceShaderToken(NativeViewerSurfaceShaderProfile profile) => profile switch {
        NativeViewerSurfaceShaderProfile.Road => "road",
        NativeViewerSurfaceShaderProfile.BridgeDeck => "bridgeDeck",
        NativeViewerSurfaceShaderProfile.RailBallast => "railBallast",
        NativeViewerSurfaceShaderProfile.RailTrack => "railTrack",
        NativeViewerSurfaceShaderProfile.RailRibbon => "railRibbon",
        NativeViewerSurfaceShaderProfile.RailWire => "railWire",
        NativeViewerSurfaceShaderProfile.Fence => "fence",
        NativeViewerSurfaceShaderProfile.Wire => "wire",
        _ => throw new ArgumentOutOfRangeException(nameof(profile), "Unknown surface shader profile.")
    };
    static string TerrainPresetToken(NativeViewerTerrainPreset preset) => preset switch {
        NativeViewerTerrainPreset.Flat => "flat",
        NativeViewerTerrainPreset.ElectricityLine => "electricity-line",
        NativeViewerTerrainPreset.River => "river",
        NativeViewerTerrainPreset.Coast => "coast",
        NativeViewerTerrainPreset.Bridge => "bridge",
        NativeViewerTerrainPreset.BridgeAsset => "bridge-asset",
        NativeViewerTerrainPreset.BuildingPlain => "building-plain",
        NativeViewerTerrainPreset.BuildingCoast => "building-coast",
        NativeViewerTerrainPreset.BuildingMountains => "building-mountains",
        NativeViewerTerrainPreset.BuildingBorder => "building-border",
        _ => throw new ArgumentOutOfRangeException(nameof(preset), "Unknown terrain preset.")
    };
    static string RailEraToken(string era) => era switch {
        "default" or "old" or "mid" or "late" => era,
        _ => throw new ArgumentOutOfRangeException(nameof(era), "Rail era must be default, old, mid or late.")
    };
    static string RailFormToken(string form) => form switch {
        "auto" => "auto",
        "ground" or "surface" => "ground",
        "bridge" or "tunnel" => form,
        _ => throw new ArgumentOutOfRangeException(nameof(form), "Rail form must be auto, ground, bridge or tunnel.")
    };
    static float RailLengthValue(float length) => float.IsFinite(length) && length >= 1 && length <= 1000
        ? length : throw new ArgumentOutOfRangeException(nameof(length), "Rail length must be from 1 to 1000 metres.");

    static string BridgeEraToken(string era) => era switch {
        "default" or "old" or "mid" or "late" => era,
        _ => throw new ArgumentOutOfRangeException(nameof(era), "Bridge era must be default, old, mid or late.")
    };
    static float BridgeLengthValue(float length) => float.IsFinite(length) && length >= 1 && length <= 1000
        ? length : throw new ArgumentOutOfRangeException(nameof(length), "Bridge length must be from 1 to 1000 metres.");
    static float BridgeHeightValue(float height) => float.IsFinite(height) && height > 0
        ? height : throw new ArgumentOutOfRangeException(nameof(height), "Bridge height must be finite and positive.");

    NativeViewerClient(NativeViewerOptions options)
    {
        cameraMode = (int)options.CameraMode;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The C3D viewer requires Windows or the Windows launcher running under Wine/Proton.");
        if (options.Width < 16 || options.Width > 8192 || options.Height < 16 || options.Height > 8192)
            throw new ArgumentOutOfRangeException(nameof(options), "Native viewport dimensions must be from 16 to 8192 pixels.");
        if (options.TimeOfDay is { } hour && (!float.IsFinite(hour) || hour < 0 || hour > 24))
            throw new ArgumentOutOfRangeException(nameof(options), "Time of day must be from 0 to 24 hours.");
        if (options.Road is not null && options.Rail is not null)
            throw new ArgumentException("Choose either a road or a rail definition for the initial preview.", nameof(options));
        if (options.Bridge is not null && (options.Model is not null || options.Road is not null || options.Rail is not null))
            throw new ArgumentException("Choose either a bridge, model, road or rail for the initial preview.", nameof(options));
        var modelShader = ModelShaderToken(options.ModelShader);
        var terrainPreset = TerrainPresetToken(options.Terrain);
        if (options.Water is { } waterOption && !float.IsFinite(waterOption.Level))
            throw new ArgumentOutOfRangeException(nameof(options), "Water level must be finite.");
        var start = new ProcessStartInfo(Path.GetFullPath(options.Executable)) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetFullPath(options.GameRoot)
        };
        start.ArgumentList.Add("--stdio");
        start.ArgumentList.Add("--game-root"); start.ArgumentList.Add(Path.GetFullPath(options.GameRoot));
        start.ArgumentList.Add("--width"); start.ArgumentList.Add(options.Width.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--height"); start.ArgumentList.Add(options.Height.ToString(CultureInfo.InvariantCulture));
        if (options.ParentWindow != 0) {
            start.ArgumentList.Add("--parent-hwnd"); start.ArgumentList.Add(((ulong)options.ParentWindow).ToString(CultureInfo.InvariantCulture));
        }
        if (options.StartupCommands is not null) {
            start.ArgumentList.Add("--startup"); start.ArgumentList.Add(Path.GetFullPath(options.StartupCommands));
        }
        start.ArgumentList.Add("--camera-mode"); start.ArgumentList.Add(CameraModeToken(options.CameraMode));
        if (options.Model is not null) { start.ArgumentList.Add("--model"); start.ArgumentList.Add(Path.GetFullPath(options.Model)); }
        if (options.Material is not null) { start.ArgumentList.Add("--material"); start.ArgumentList.Add(Path.GetFullPath(options.Material)); }
        if (options.ModelShader != NativeViewerModelShaderProfile.Generic) { start.ArgumentList.Add("--model-shader"); start.ArgumentList.Add(modelShader); }
        if (options.Terrain != NativeViewerTerrainPreset.Flat) { start.ArgumentList.Add("--terrain"); start.ArgumentList.Add(terrainPreset); }
        if (options.Water is { } initialWater) {
            start.ArgumentList.Add("--water-level"); start.ArgumentList.Add(initialWater.Level.ToString(CultureInfo.InvariantCulture));
            if (!initialWater.Enabled) start.ArgumentList.Add("--no-water");
        }
        if (options.Interactive) start.ArgumentList.Add("--interactive");
        if (options.PreviewFog) start.ArgumentList.Add("--preview-fog");
        if (options.RoadJunctions) start.ArgumentList.Add("--road-junctions");
        if (options.Underground) start.ArgumentList.Add("--underground");
        if (options.CameraStart is { } cameraStart) {
            start.ArgumentList.Add("--camera-start");
            start.ArgumentList.Add(cameraStart switch { NativeViewerCameraStart.Top => "top", _ => throw new ArgumentOutOfRangeException(nameof(options), "Unknown camera start.") });
        }
        start.ArgumentList.Add("--lighting");
        start.ArgumentList.Add(options.Lighting switch { NativeViewerLighting.Day => "day", NativeViewerLighting.Night => "night", _ => throw new ArgumentOutOfRangeException(nameof(options), "Unknown initial lighting.") });
        if (options.TimeOfDay is { } time) {
            start.ArgumentList.Add("--time"); start.ArgumentList.Add(time.ToString(CultureInfo.InvariantCulture));
        }
        if (options.ContentRoot is not null) { start.ArgumentList.Add("--content-root"); start.ArgumentList.Add(Path.GetFullPath(options.ContentRoot)); }
        if (options.Trees) start.ArgumentList.Add("--trees");
        if (options.TreeCatalogue is not null) { start.ArgumentList.Add("--tree-catalogue"); start.ArgumentList.Add(Path.GetFullPath(options.TreeCatalogue)); }
        if (options.Hidden) start.ArgumentList.Add("--hidden");
        if (options.Road is not null) {
            start.ArgumentList.Add("--road"); start.ArgumentList.Add(Path.GetFullPath(options.Road));
            start.ArgumentList.Add("--road-era"); start.ArgumentList.Add(options.RoadEra);
            start.ArgumentList.Add("--road-length"); start.ArgumentList.Add(options.RoadLength.ToString(CultureInfo.InvariantCulture));
            if (options.RoadSourceDefinition is not null) { start.ArgumentList.Add("--road-source"); start.ArgumentList.Add(Path.GetFullPath(options.RoadSourceDefinition)); }
        }
        if (options.Rail is not null) {
            start.ArgumentList.Add("--rail"); start.ArgumentList.Add(Path.GetFullPath(options.Rail));
            start.ArgumentList.Add("--rail-era"); start.ArgumentList.Add(RailEraToken(options.RailEra));
            start.ArgumentList.Add("--rail-length"); start.ArgumentList.Add(RailLengthValue(options.RailLength).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--rail-form"); start.ArgumentList.Add(RailFormToken(options.RailForm));
            if (options.RailSourceDefinition is not null) { start.ArgumentList.Add("--rail-source"); start.ArgumentList.Add(Path.GetFullPath(options.RailSourceDefinition)); }
        }
        if (options.Bridge is not null) {
            start.ArgumentList.Add("--bridge"); start.ArgumentList.Add(Path.GetFullPath(options.Bridge));
            start.ArgumentList.Add("--bridge-era"); start.ArgumentList.Add(BridgeEraToken(options.BridgeEra));
            start.ArgumentList.Add("--bridge-length"); start.ArgumentList.Add(BridgeLengthValue(options.BridgeLength).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--bridge-height"); start.ArgumentList.Add(BridgeHeightValue(options.BridgeHeight).ToString(CultureInfo.InvariantCulture));
            if (options.BridgeSourceDefinition is not null) { start.ArgumentList.Add("--bridge-source"); start.ArgumentList.Add(Path.GetFullPath(options.BridgeSourceDefinition)); }
        }
        process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.Exited += (_, _) => Fail(new IOException("The native viewer process exited."));
        try {
            if (!process.Start()) throw new IOException("Could not start the native viewer.");
            _ = ReadResponsesAsync();
            _ = ReadDiagnosticsAsync();
        } catch { process.Dispose(); throw; }
    }

    public static async Task<NativeViewerClient> StartAsync(NativeViewerOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(options.Executable))
            throw new FileNotFoundException("The native viewer helper is missing. Repair the launcher installation before reopening the editor.", options.Executable);
        var client = new NativeViewerClient(options);
        try {
            var startupTimeout = options.Trees || options.TreeCatalogue is not null || options.Road is not null || options.Rail is not null || options.Bridge is not null || options.Model is not null
                ? TimeSpan.FromSeconds(120) : TimeSpan.FromSeconds(30);
            try {
                client.WindowHandle = await client.ready.Task.WaitAsync(startupTimeout, cancellationToken).ConfigureAwait(false);
            } catch (TimeoutException error) {
                throw new TimeoutException($"The native viewer did not initialize within {startupTimeout.TotalSeconds:0} seconds. Reopen the editor to try again.", error);
            }
            return client;
        } catch { await client.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public Task<JsonElement> PingAsync(CancellationToken token = default) => SendAsync("ping", cancellationToken: token);
    public Task<JsonElement> GetStateAsync(CancellationToken token = default) => SendAsync("getState", cancellationToken: token);
    /// <summary>Sets a host-controlled camera exactly, including below the terrain. Requires camera mode Off.</summary>
    public Task<JsonElement> SetEditorCameraAsync(NativeViewerCamera camera, CancellationToken token = default) =>
        SendAsync("setEditorCamera", new { x = camera.X, y = camera.Y, z = camera.Z, yaw = camera.Yaw, pitch = camera.Pitch }, token);
    public Task<JsonElement> SetCameraAsync(NativeViewerCamera camera, CancellationToken token = default) =>
        SendAsync("setCamera", new { x = camera.X, y = camera.Y, z = camera.Z, yaw = camera.Yaw, pitch = camera.Pitch }, token);

    public Task<JsonElement> FocusAssetModelAsync(string model, long sceneRevision, bool reverseFace, CancellationToken token = default) =>
        SendAsync("focusAssetModel", new { model, sceneRevision, reverseFace }, token);
    public Task<JsonElement> MoveCameraAsync(float forward, float right, float up, float yaw, float pitch, CancellationToken token = default) =>
        SendAsync("moveCamera", new { forward, right, up, yaw, pitch }, token);
    public Task<JsonElement> SetEnvironmentAsync(bool terrain, bool sky, string weather = "day", CancellationToken token = default) =>
        SendAsync("setEnvironment", new { terrain, sky, weather }, token);
    public Task<JsonElement> SetEnvironmentAsync(bool terrain, bool sky, bool shadows, string weather = "day", CancellationToken token = default) =>
        SendAsync("setEnvironment", new { terrain, sky, weather, shadows }, token);
    public Task<JsonElement> ResizeAsync(int width, int height, CancellationToken token = default) => SendAsync("resize", new { width, height }, token);
    public Task<JsonElement> SetInputAsync(bool enabled, CancellationToken token = default) => SendAsync("setInput", new { enabled }, token);
    /// <summary>Pauses native camera input without changing its selected mode.</summary>
    public Task<JsonElement> SetInputSuspendedAsync(bool suspended, CancellationToken token = default) =>
        SendAsync("setInput", new { suspended }, token);
    public Task<JsonElement> SetGroundControlInsetAsync(int groundControlInset, CancellationToken token = default) =>
        SendAsync("setInput", new { groundControlInset = Math.Clamp(groundControlInset, 0, 8192) }, token);
    public Task<JsonElement> SetVisibleAsync(bool visible, CancellationToken token = default) => SendAsync("setVisible", new { visible }, token);
    public Task<JsonElement> RenderFrameAsync(CancellationToken token = default) => SendAsync("renderFrame", cancellationToken: token);
    /// <summary>A square daylight PNG of the loaded footpath, sized for subsequent icon downsampling.</summary>
    public async Task<byte[]> CaptureFootpathIconAsync(long sceneRevision, CancellationToken token = default)
    {
        var state = await GetStateAsync(token);
        if (sceneRevision <= 0 || state.GetProperty("roadSceneRevision").GetInt64() != sceneRevision)
            throw new IOException("Wait for the updated footpath preview before taking its picture.");
        int size = Math.Min(512, Math.Min(state.GetProperty("width").GetInt32(), state.GetProperty("height").GetInt32()));
        using var frame = new BuildingFrameStream(size, size);
        return await frame.CapturePreviewImageAsync(this, "captureFootpathIcon", sceneRevision, token);
    }

    /// <summary>Renders the draft material using the viewer's two adjoining 4.6 m road lanes.</summary>
    public Task<JsonElement> SetRoadSurfacePreviewAsync(string material, bool preserveView = true, CancellationToken token = default) =>
        SendAsync("setRoadSurfacePreview", new { material = Path.GetFullPath(material), preserveView }, token);

    /// <summary>Renders the authored material roles on a procedural factory connection.</summary>
    public Task<JsonElement> SetFactoryConnectionPreviewAsync(float width, float verticalOffset, float sampleDistance,
        IReadOnlyDictionary<string,string> materials, string? selectedRole = null, bool preserveView = true,
        CancellationToken token = default) =>
        SendAsync("setFactoryConnectionPreview", new
        {
            width, verticalOffset, sampleDistance,
            materials = materials.ToDictionary(pair => pair.Key, pair => Path.GetFullPath(pair.Value), StringComparer.Ordinal),
            selectedRole = selectedRole ?? "", preserveView
        }, token);

    /// <summary>Shows the draft signal and sign assemblies on a road junction in the selected era.</summary>
    public Task<JsonElement> SetJunctionPreviewAsync(string catalogue, string era, bool preserveView, CancellationToken token = default) =>
        SetJunctionPreviewAsync(catalogue, era, preserveView, null, token);

    public Task<JsonElement> SetJunctionPreviewAsync(string catalogue, string era, bool preserveView,
        NativeViewerJunctionSignal? signal, CancellationToken token)
    {
        catalogue = Path.GetFullPath(catalogue);
        return SendAsync("setJunctionPreview", signal == null ? new { catalogue, era, preserveView } : (object)new {
            catalogue, era, preserveView, signalElement = signal.Element, signalFamily = signal.Family, signalPhase = signal.Phase
        }, token);
    }

    public Task<JsonElement> SetJunctionSignalPhaseAsync(long sceneRevision, NativeViewerJunctionSignal? signal, CancellationToken token = default) =>
        SendAsync("setJunctionSignalPhase", signal == null ? new { sceneRevision } : (object)new {
            sceneRevision, element = signal.Element, family = signal.Family, phase = signal.Phase
        }, token);

    public Task<JsonElement> FocusJunctionElementAsync(string element, long sceneRevision, CancellationToken token = default) =>
        SendAsync("focusJunctionElement", new { element, sceneRevision }, token);

    /// <summary>Captures a square catalogue image of the specified road-surface revision at noon.</summary>
    public Task<byte[]> CaptureRoadSurfacePreviewAsync(long sceneRevision, CancellationToken token = default) =>
        CaptureCataloguePreviewAsync("captureRoadSurfacePreview",sceneRevision,token);

    /// <summary>Photographs a model or ribbon from the current native camera, without editing markers.</summary>
    public Task<byte[]> CaptureAssetPreviewAsync(long sceneRevision, CancellationToken token = default) =>
        CaptureCataloguePreviewAsync("captureAssetPreview",sceneRevision,token);

    /// <summary>Photographs the loaded finished rail or rail bridge, fitted to a square frame.
    /// Rejects stale revisions and restores the editor camera after capture.</summary>
    public Task<byte[]> CaptureRailDefinitionPreviewAsync(long sceneRevision, CancellationToken token = default) =>
        CaptureCataloguePreviewAsync("captureRailDefinitionPreview", sceneRevision, token);

    public Task<byte[]> CaptureLightSideAsync(long sceneRevision, CancellationToken token = default) =>
        CaptureCataloguePreviewAsync("captureLightSide",sceneRevision,token);

    /// <summary>A square orthographic model plate in straight BGRA, +X right and +Z down.</summary>
    public async Task<byte[]> CaptureLightTopAsync(long sceneRevision, int size, float centerX, float centerZ,
        float worldWidth, CancellationToken token = default)
    {
        if (sceneRevision <= 0) throw new ArgumentOutOfRangeException(nameof(sceneRevision));
        if (size is < 16 or > 4096) throw new ArgumentOutOfRangeException(nameof(size));
        using var frame = new BuildingFrameStream(size, size);
        return await frame.CaptureLightTopAsync(this, sceneRevision, centerX, centerZ, worldWidth, token);
    }

    /// <summary>Transparent orthographic Right (+X) elevation of all loaded models.
    /// Returns square straight BGRA rows, top-to-bottom, with world +Y upward.</summary>
    public async Task<byte[]> CaptureModelSideAsync(long sceneRevision, int size, CancellationToken token = default)
    {
        if (sceneRevision <= 0) throw new ArgumentOutOfRangeException(nameof(sceneRevision));
        if (size is < 16 or > 4096) throw new ArgumentOutOfRangeException(nameof(size));
        using var frame = new BuildingFrameStream(size, size);
        return await frame.CaptureModelSideAsync(this, sceneRevision, token);
    }

    async Task<byte[]> CaptureCataloguePreviewAsync(string command,long sceneRevision,CancellationToken token)
    {
        if (sceneRevision <= 0) throw new ArgumentOutOfRangeException(nameof(sceneRevision));
        using var frame = new BuildingFrameStream(512, 512);
        return await frame.CapturePreviewImageAsync(this, command, sceneRevision, token);
    }

    public Task<JsonElement> SetCameraModeAsync(NativeViewerCameraMode mode, CancellationToken token = default) => SendAsync("setCameraMode", new { mode = CameraModeToken(mode) }, token);
    public Task<JsonElement> LoadModelAsync(string model, string material, CancellationToken token = default) => SendAsync("loadModel", new { model = Path.GetFullPath(model), material = Path.GetFullPath(material) }, token);
    public Task<JsonElement> LoadModelAsync(string model, string material, NativeViewerModelShaderProfile shaderProfile, CancellationToken token = default) =>
        SendAsync("loadModel", new { model = Path.GetFullPath(model), material = Path.GetFullPath(material), shaderProfile = ModelShaderToken(shaderProfile) }, token);
    static object ModelInstance(NativeViewerModelInstance instance) => new {
        id = instance.Id, model = Path.GetFullPath(instance.Model), material = Path.GetFullPath(instance.Material),
        position = Vector(instance.Position), rotation = Vector(instance.Rotation), mirrorX = instance.MirrorX, transientModel = instance.TransientModel,
        buildingDefinition = instance.BuildingDefinition,
        emissiveMaterial = instance.EmissiveMaterial is { } night ? Path.GetFullPath(night) : null,
        emissiveModel = instance.EmissiveModel is { } windows ? Path.GetFullPath(windows) : null,
        shaderProfile = ModelShaderToken(instance.ShaderProfile), scale = instance.Scale,
        meshPart = instance.MeshPart, axisScale = Vector(instance.AxisScale ?? new NativeViewerVector(1, 1, 1)),
        seasonalMaterials = instance.SeasonalMaterials is { } seasonal ? new {
            grow = Path.GetFullPath(seasonal.Grow), harvest = Path.GetFullPath(seasonal.Harvest), winter = Path.GetFullPath(seasonal.Winter)
        } : null
    };
    /// <summary>Atomically replaces only the instance collection, preserving the standalone model and surface layers.</summary>
    public Task<JsonElement> ReplaceModelInstancesAsync(IEnumerable<NativeViewerModelInstance> instances, CancellationToken token = default) =>
        SendAsync("replaceModelInstances", new { instances = instances.Select(ModelInstance).ToArray() }, token);
    public Task<JsonElement> ClearModelInstancesAsync(CancellationToken token = default) => SendAsync("clearModelInstances", cancellationToken: token);
    public Task<JsonElement> SetBridgeAssetPreviewAsync(IEnumerable<NativeViewerModelInstance> roles,
        NativeViewerBridgeSpecimen bridge, bool preserveView = false, CancellationToken token = default) =>
        SendAsync("setBridgeAssetPreview", new {
            instances = roles.Select(ModelInstance).ToArray(), preserveView,
            halfLength = bridge.HalfLength, bankElevation = bridge.BankElevation,
            curvedAlignment = bridge.CurvedAlignment, smoothCurves = bridge.SmoothCurves,
            pillarSpacing = bridge.PillarSpacing, pillarDistance = bridge.PillarDistance,
            pillarEndClearance = bridge.PillarEndClearance, deckVerticalOffset = bridge.DeckVerticalOffset,
            sideOffsets = bridge.SideOffsets, minimumRadius = bridge.MinimumRadius, surfaceVerticalOffset = bridge.SurfaceVerticalOffset
        }, token);
    /// <summary>Replaces an editor scene as one native transaction. A rejected load retains the previous scene.</summary>
    public Task<JsonElement> ReplaceAssetSceneAsync(IEnumerable<NativeViewerModelInstance> instances,
        IEnumerable<NativeViewerSurfaceLayer> layers, IEnumerable<NativeViewerPrimitive> primitives,
        IEnumerable<NativeViewerBillboard> billboards, bool preserveView = true, CancellationToken token = default) =>
        ReplaceAssetSceneAsync(instances, layers, primitives, billboards, preserveView, false, token);
    public Task<JsonElement> ReplaceAssetSceneAsync(IEnumerable<NativeViewerModelInstance> instances,
        IEnumerable<NativeViewerSurfaceLayer> layers, IEnumerable<NativeViewerPrimitive> primitives,
        IEnumerable<NativeViewerBillboard> billboards, bool preserveView, bool electricityLine, CancellationToken token) =>
        ReplaceAssetSceneAsync(instances, layers, primitives, billboards, preserveView, electricityLine, false, token);
    public Task<JsonElement> ReplaceAssetSceneAsync(IEnumerable<NativeViewerModelInstance> instances,
        IEnumerable<NativeViewerSurfaceLayer> layers, IEnumerable<NativeViewerPrimitive> primitives,
        IEnumerable<NativeViewerBillboard> billboards, bool preserveView, bool electricityLine, bool undergroundElectricityLine, CancellationToken token) =>
        ReplaceAssetSceneAsync(instances, layers, primitives, billboards, preserveView, electricityLine, undergroundElectricityLine, token, null);

    public Task<JsonElement> ReplaceAssetSceneAsync(IEnumerable<NativeViewerModelInstance> instances,
        IEnumerable<NativeViewerSurfaceLayer> layers, IEnumerable<NativeViewerPrimitive> primitives,
        IEnumerable<NativeViewerBillboard> billboards, bool preserveView, bool electricityLine,
        bool undergroundElectricityLine, CancellationToken token, IReadOnlyList<string>? framingModels) =>
        SendAsync("replaceAssetScene", new { instances = instances.Select(ModelInstance).ToArray(),
            layers = layers.Select(SurfaceLayer).ToArray(), primitives = primitives.Select(Primitive).ToArray(),
            billboards = billboards.Select(Billboard).ToArray(), preserveView, electricityLine, undergroundElectricityLine, framingModels }, token);
    /// <summary>Reloads a private draft species catalogue through native Forestry, retaining season.</summary>
    public Task<JsonElement> RefreshTreesAsync(string catalogue, IEnumerable<NativeViewerTree> trees, CancellationToken token = default, bool preserveView = true) =>
        SendAsync("refreshTrees", new { catalogue = Path.GetFullPath(catalogue), trees = trees.Select(Tree).ToArray(), preserveView }, token);
    static object SurfaceLayer(NativeViewerSurfaceLayer layer) => new {
        id = layer.Id, material = Path.GetFullPath(layer.Material), materialIsTexture = layer.MaterialIsTexture,
        shaderProfile = SurfaceShaderToken(layer.ShaderProfile), textureRotationDegrees = layer.TextureRotationDegrees,
        vertices = layer.Vertices.Select(v => new {
            x = v.X, y = v.Y, z = v.Z, u = v.U, v = v.V, tangentX = v.TangentX, tangentZ = v.TangentZ,
            normalX = v.NormalX, normalY = v.NormalY, normalZ = v.NormalZ, tangentY = v.TangentY, alpha = v.Alpha
        }).ToArray(), indices = layer.Indices
    };
    /// <summary>Atomically replaces only the surface collection. Coordinates are absolute; existing meshes remain.</summary>
    public Task<JsonElement> ReplaceSurfaceLayersAsync(IEnumerable<NativeViewerSurfaceLayer> layers, CancellationToken token = default) =>
        SendAsync("replaceSurfaceLayers", new { layers = layers.Select(SurfaceLayer).ToArray() }, token);
    public Task<JsonElement> ClearSurfaceLayersAsync(CancellationToken token = default) => SendAsync("clearSurfaceLayers", cancellationToken: token);
    /// <summary>Changes terrain and restores its default water: river/coast on at zero, flat off at zero.</summary>
    public Task<JsonElement> SetTerrainPresetAsync(NativeViewerTerrainPreset preset, CancellationToken token = default) =>
        SendAsync("setTerrainPreset", new { preset = TerrainPresetToken(preset) }, token);
    /// <summary>Lowers the preview terrain under a physical viewport pixel. Radius and depth are in metres.</summary>
    public Task<JsonElement> DigTerrainAsync(float x, float y, float radius, float depth, CancellationToken token = default)
    {
        if (!float.IsFinite(x) || x < 0) throw new ArgumentOutOfRangeException(nameof(x));
        if (!float.IsFinite(y) || y < 0) throw new ArgumentOutOfRangeException(nameof(y));
        if (!float.IsFinite(radius) || radius <= 0 || radius > 500) throw new ArgumentOutOfRangeException(nameof(radius));
        if (!float.IsFinite(depth) || depth <= 0 || depth > 256) throw new ArgumentOutOfRangeException(nameof(depth));
        return SendAsync("digTerrain", new { x, y, radius, depth }, token);
    }
    /// <summary>Restores the current preview terrain preset to its original heightfield.</summary>
    public Task<JsonElement> ResetTerrainEditsAsync(CancellationToken token = default) =>
        SendAsync("resetTerrainEdits", cancellationToken: token);
    public Task<JsonElement> SetWaterAsync(NativeViewerWater water, CancellationToken token = default) =>
        SetWaterAsync(water.Enabled, water.Level, token);
    /// <summary>Changes only supplied water properties; the override survives viewport resizing.</summary>
    public Task<JsonElement> SetWaterAsync(bool? enabled = null, float? level = null, CancellationToken token = default)
    {
        if (level is { } height && !float.IsFinite(height)) throw new ArgumentOutOfRangeException(nameof(level), "Water level must be finite.");
        var values = new Dictionary<string, object>();
        if (enabled is { } isEnabled) values["enabled"] = isEnabled;
        if (level is { } waterLevel) values["level"] = waterLevel;
        return SendAsync("setWater", values, token);
    }
    /// <summary>Loads a saved definition or cached draft, retaining the logical source path for local assets.</summary>
    public Task<JsonElement> LoadRoadAsync(string definition, string era = "default", float length = 250, CancellationToken token = default,
        string? sourceDefinition = null, bool preserveView = false, bool junctionScene = false)
    {
        var values = new Dictionary<string, object> { ["definition"] = Path.GetFullPath(definition), ["era"] = era, ["length"] = length, ["preserveView"] = preserveView };
        if (sourceDefinition is not null) values["sourceDefinition"] = Path.GetFullPath(sourceDefinition);
        values["junctionScene"] = junctionScene;
        return SendAsync("loadRoad", values, token);
    }
    public Task<JsonElement> ClearRoadAsync(CancellationToken token = default) => SendAsync("clearRoad", cancellationToken: token);
    public Task<JsonElement> SetRoadEraAsync(NativeViewerEra era, CancellationToken token = default) =>
        SetRoadEraAsync(era.ToString().ToLowerInvariant(), token);
    public Task<JsonElement> SetRoadEraAsync(string era, CancellationToken token = default)
    {
        if (era is not ("default" or "old" or "mid" or "late")) throw new ArgumentOutOfRangeException(nameof(era), "Road era must be default, old, mid or late.");
        return SendAsync("setRoadEra", new { era }, token);
    }
    /// <summary>Loads a rail definition or cached draft using its logical source for local assets. Replaces the current road/rail preview.</summary>
    public Task<JsonElement> LoadRailAsync(string definition, string era = "default", float length = 200, CancellationToken token = default,
        string? sourceDefinition = null, bool preserveView = false, string form = "auto")
    {
        var values = new Dictionary<string, object> { ["definition"] = Path.GetFullPath(definition),
            ["era"] = RailEraToken(era), ["length"] = RailLengthValue(length), ["form"] = RailFormToken(form), ["preserveView"] = preserveView };
        if (sourceDefinition is not null) values["sourceDefinition"] = Path.GetFullPath(sourceDefinition);
        return SendRailSceneAsync("loadRail", values, token);
    }
    async Task<JsonElement> SendRailSceneAsync(string command, object values, CancellationToken token)
    {
        var response = await SendAsync(command, values, token);
        if (!response.TryGetProperty("roadSceneRevision", out var revision) ||
            !revision.TryGetInt64(out long value) || value <= 0)
            throw new IOException("The native rail preview did not acknowledge its scene revision.");
        // The shared response reader publishes this before completing SendAsync.
        // Require the same explicit contract for every rail/bridge load and era change.
        return response;
    }

    public Task<JsonElement> ClearRailAsync(CancellationToken token = default) => SendAsync("clearRail", cancellationToken: token);
    public Task<JsonElement> SetRailClassPreviewAsync(string profileFile, string classId, string era,
        IReadOnlyList<NativeViewerRailCatalogueDraft> catalogueDrafts, string section, bool preserveView, string? tramPoleId,
        CancellationToken token = default, bool basic = false) =>
        SendAsync("setRailClassPreview", new {
            profileFile = Path.GetFullPath(profileFile), classId, era = RailEraToken(era),
            catalogueDrafts = catalogueDrafts.Select(file => new { source = Path.GetFullPath(file.Source), draft = Path.GetFullPath(file.Draft) }).ToArray(),
            section, preserveView, basic, tramPoleId = tramPoleId ?? ""
        }, token);
    public Task<JsonElement> FocusRailClassSectionAsync(string section, long sceneRevision, CancellationToken token = default) =>
        SendAsync("focusRailClassSection", new { section, sceneRevision }, token);
    public Task<JsonElement> SetRailEraAsync(NativeViewerEra era, CancellationToken token = default) =>
        SetRailEraAsync(era.ToString().ToLowerInvariant(), token);
    public Task<JsonElement> SetRailEraAsync(string era, CancellationToken token = default) =>
        SendRailSceneAsync("setRailEra", new { era = RailEraToken(era) }, token);
    /// <summary>Loads a road or rail bridge definition, replacing the model/road/rail preview. Height is clamped natively to the authored range.</summary>
    public Task<JsonElement> LoadBridgeAsync(string definition, string era = "default", float length = 200, float height = 6,
        CancellationToken token = default, string? sourceDefinition = null, bool preserveView = false)
    {
        var values = new Dictionary<string, object> { ["definition"] = Path.GetFullPath(definition),
            ["era"] = BridgeEraToken(era), ["length"] = BridgeLengthValue(length), ["height"] = BridgeHeightValue(height),
            ["preserveView"] = preserveView };
        if (sourceDefinition is not null) values["sourceDefinition"] = Path.GetFullPath(sourceDefinition);
        return SendRailSceneAsync("loadBridge", values, token);
    }
    public Task<JsonElement> ClearBridgeAsync(CancellationToken token = default) => SendAsync("clearBridge", cancellationToken: token);
    public Task<JsonElement> SetBridgeEraAsync(NativeViewerEra era, CancellationToken token = default) =>
        SetBridgeEraAsync(era.ToString().ToLowerInvariant(), token);
    public Task<JsonElement> SetBridgeEraAsync(string era, CancellationToken token = default) =>
        SendRailSceneAsync("setBridgeEra", new { era = BridgeEraToken(era) }, token);
    public Task<JsonElement> ResetViewAsync(CancellationToken token = default) => SendAsync("resetView", cancellationToken: token);
    public Task<JsonElement> ListTreeTypesAsync(CancellationToken token = default) => SendAsync("listTreeTypes", cancellationToken: token);
    static object Tree(NativeViewerTree tree) => new { id = tree.Id, type = tree.Type, position = Vector(tree.Position) };
    public Task<JsonElement> ReplaceTreesAsync(IEnumerable<NativeViewerTree> trees, CancellationToken token = default) =>
        SendAsync("replaceTrees", new { trees = trees.Select(Tree).ToArray() }, token);
    public Task<JsonElement> ClearTreesAsync(CancellationToken token = default) => SendAsync("clearTrees", cancellationToken: token);
    public Task<JsonElement> SetDaylightAsync(float value, CancellationToken token = default) => SendAsync("setDaylight", new { value }, token);
    /// <summary>Sets the preview clock (decimal hours 0..24), native sun direction, sky and lighting.</summary>
    public Task<JsonElement> SetTimeOfDayAsync(float hour, CancellationToken token = default) => SendAsync("setTime", new { hour }, token);
    public Task<JsonElement> SetPhaseAsync(NativeViewerDayPhase phase, CancellationToken token = default) =>
        SendAsync("setPhase", new { phase = phase switch {
            NativeViewerDayPhase.Dawn => "dawn",
            NativeViewerDayPhase.Day => "day",
            NativeViewerDayPhase.Dusk => "dusk",
            NativeViewerDayPhase.Night => "night",
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        } }, token);
    /// <summary>Opt into native distance fog around a protected preview area.</summary>
    public Task<JsonElement> SetPreviewFogAsync(bool enabled, float length = 200, float width = 20, CancellationToken token = default) =>
        SendAsync("setPreviewFog", new { enabled, length, width }, token);
    public Task<JsonElement> SetSeasonAsync(NativeViewerSeason season, CancellationToken token = default) => SendAsync("setSeason", new {
        season = season switch { NativeViewerSeason.Spring => "grow", NativeViewerSeason.SummerFall => "harvest", NativeViewerSeason.Winter => "winter", _ => throw new ArgumentOutOfRangeException(nameof(season)) }
    }, token);
    public Task<JsonElement> SetInteractiveAsync(bool enabled, CancellationToken token = default) => SendAsync("setInteractive", new { enabled }, token);
    public Task<JsonElement> SetUndergroundAsync(bool enabled, CancellationToken token = default) => SendAsync("setUnderground", new { enabled }, token);
    static object Vector(NativeViewerVector value) => new { x = value.X, y = value.Y, z = value.Z };
    static object Primitive(NativeViewerPrimitive p) => new { id = p.Id, type = p.Type.ToString().ToLowerInvariant(),
        position = Vector(p.Position), rotation = Vector(p.Rotation), dimensions = Vector(p.Dimensions),
        color = new { r = p.Color.R, g = p.Color.G, b = p.Color.B, a = p.Color.A }, visible = p.Visible, pickable = p.Pickable,
        depthTest = p.DepthTest };
    public Task<JsonElement> AddPrimitiveAsync(NativeViewerPrimitive primitive, CancellationToken token = default) => SendAsync("addPrimitive", new { primitive = Primitive(primitive) }, token);
    public Task<JsonElement> UpdatePrimitiveAsync(NativeViewerPrimitive primitive, CancellationToken token = default) => SendAsync("updatePrimitive", new { primitive = Primitive(primitive) }, token);
    public Task<JsonElement> RemovePrimitiveAsync(string objectId, CancellationToken token = default) => SendAsync("removePrimitive", new { objectId }, token);

    static object Billboard(NativeViewerBillboard b) => new { id = b.Id, texture = string.IsNullOrEmpty(b.Texture) ? "" : Path.GetFullPath(b.Texture),
        position = Vector(b.Position), width = b.Width, height = b.Height,
        color = new { r = b.Color.R, g = b.Color.G, b = b.Color.B, a = b.Color.A },
        visible = b.Visible, pickable = b.Pickable, depthTest = b.DepthTest,
        style = b.Style switch { NativeViewerBillboardStyle.Sprite => "sprite", NativeViewerBillboardStyle.LampGlow => "lampGlow",
            NativeViewerBillboardStyle.GroundLight => "groundLight", NativeViewerBillboardStyle.SignalGlow => "signalGlow",
            _ => throw new ArgumentOutOfRangeException(nameof(b), "Unknown billboard style.") }, strength = b.Strength,
        forward = b.Facing is {} direction ? Vector(direction) : null, flashPhase = b.FlashPhase };
    public Task<JsonElement> AddBillboardAsync(NativeViewerBillboard billboard, CancellationToken token = default) => SendAsync("addBillboard", new { billboard = Billboard(billboard) }, token);
    public Task<JsonElement> UpdateBillboardAsync(NativeViewerBillboard billboard, CancellationToken token = default) => SendAsync("updateBillboard", new { billboard = Billboard(billboard) }, token);
    public Task<JsonElement> RemoveBillboardAsync(string objectId, CancellationToken token = default) => SendAsync("removeBillboard", new { objectId }, token);

    public async Task<JsonElement> SendAsync(string command, object? arguments = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfUnavailable();
        var id = Interlocked.Increment(ref nextId);
        var request = new Dictionary<string, object?>();
        if (arguments is not null) {
            var fields = JsonSerializer.SerializeToElement(arguments);
            if (fields.ValueKind != JsonValueKind.Object) throw new ArgumentException("Command arguments must be an object.", nameof(arguments));
            foreach (var field in fields.EnumerateObject()) request[field.Name] = field.Value.Clone();
        }
        request["id"] = id; request["command"] = command;
        var wire = JsonSerializer.Serialize(request);
        if (Encoding.UTF8.GetByteCount(wire) > 4 * 1024 * 1024)
            throw new ArgumentException("Native viewer commands must not exceed 4 MiB of UTF-8 JSON.", nameof(arguments));
        // Native commands execute synchronously. Cancellation stops the caller's
        // wait, but cannot undo a command already sent. Keep draining that reply
        // before admitting another command, even if the caller has gone away.
        return await ExecuteCommandAsync(id, command, wire, cancellationToken)
            .WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    static TimeSpan CommandTimeout(string command) => command switch {
        "loadRoad" or "setRoadEra" or "loadRail" or "setRailEra" or "loadBridge" or "setBridgeEra" or "loadModel" or "replaceModelInstances" or "replaceWorldLights" or
        "replaceAssetScene" or "setBridgeAssetPreview" or "setJunctionPreview" or "setRailClassPreview" or "setFactoryConnectionPreview" or "refreshTrees" or "replaceTrees" or "replaceSurfaceLayers" or "captureLightSide" or "captureLightTop" or "captureModelSide" or
        "setSeason" or "setTerrainPreset" or "digTerrain" or "resetTerrainEdits" or "resize" or "addBillboard" or "updateBillboard" or
        "clearRoad" or "clearRail" or "clearTrees" or "setEnvironment" or "setUnderground"
            => TimeSpan.FromSeconds(120),
        _ => TimeSpan.FromSeconds(15)
    };

    void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Volatile.Read(ref failure) is { } error)
            throw new IOException("The native viewer connection is no longer available. Reopen the preview to reconnect.", error);
    }

    async Task<JsonElement> ExecuteCommandAsync(long id, string command, string wire, CancellationToken cancellationToken)
    {
        // Time spent queued behind a cold scene load is not a response timeout.
        // Hold the gate through acknowledgement, not just through the pipe write.
        await writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfUnavailable();
            var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = completion;
            var budget = CommandTimeout(command);
            using var timeout = new CancellationTokenSource(budget);
            try {
                ThrowIfUnavailable(); // The reader may have failed while registering the request.
                await process.StandardInput.WriteLineAsync(wire.AsMemory(), timeout.Token).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
                return await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            } catch (OperationCanceledException error) when (timeout.IsCancellationRequested) {
                var timedOut = new TimeoutException($"Native viewer command '{command}' timed out after {budget.TotalSeconds:0} seconds. Reopen the preview to reconnect.", error);
                // The native outcome is unknown. Do not silently discard a late
                // reply and let a retry mutate an out-of-sync scene.
                Fail(timedOut);
                throw timedOut;
            } catch (IOException error) when (!completion.Task.IsCompleted) {
                Fail(error); // A pipe failure is terminal; an ok:false reply is not.
                throw;
            } finally { pending.TryRemove(id, out _); }
        } finally { writer.Release(); }
    }

    static NativeViewerVector? ReadWorldPosition(JsonElement response) =>
        response.TryGetProperty("worldPosition", out var point) && point.ValueKind == JsonValueKind.Object
            ? new(point.GetProperty("x").GetSingle(), point.GetProperty("y").GetSingle(), point.GetProperty("z").GetSingle()) : null;

    static NativeViewerRoadEditTarget? ReadEditTarget(JsonElement response) =>
        response.TryGetProperty("editTarget", out var target) && target.ValueKind == JsonValueKind.Object &&
        target.TryGetProperty("laneIndex", out var lane) && lane.TryGetInt32(out var index) &&
        target.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
            ? new(index, kind.GetString()!) : null;

    static long ReadSceneRevision(JsonElement response) =>
        response.TryGetProperty("sceneRevision", out var revision) && revision.TryGetInt64(out var value) ? value : 0;

    void ApplyCameraMode(JsonElement nativeMode)
    {
        if (nativeMode.ValueKind != JsonValueKind.String ||
            !Enum.TryParse<NativeViewerCameraMode>(nativeMode.GetString()!.Replace("-", ""), true, out var mode) || !Enum.IsDefined(mode)) return;
        if (Interlocked.Exchange(ref cameraMode, (int)mode) == (int)mode) return;
        try { CameraModeChanged?.Invoke(mode); } catch { /* Client callbacks must not stop protocol reads. */ }
    }

    async Task ReadResponsesAsync()
    {
        try {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line) {
                using var document = JsonDocument.Parse(line);
                var response = document.RootElement;
                if (response.TryGetProperty("event", out var kind) && kind.GetString() == "ready") {
                    if (response.GetProperty("protocol").GetInt32() != 1) throw new IOException("Unsupported native viewer protocol.");
                    var handle = ulong.Parse(response.GetProperty("hwnd").GetString()!, CultureInfo.InvariantCulture);
                    ready.TrySetResult((nint)handle);
                } else if (response.TryGetProperty("event", out kind) && kind.GetString() == "click") {
                    var click = new NativeViewerClick(response.GetProperty("button").GetString()!, response.GetProperty("x").GetSingle(),
                        response.GetProperty("y").GetSingle(), response.GetProperty("hitKind").GetString()!,
                        response.TryGetProperty("objectId", out var objectId) ? objectId.GetString() : null,
                        ReadWorldPosition(response), ReadEditTarget(response), ReadSceneRevision(response));
                    try { Clicked?.Invoke(click); } catch { /* Client callbacks must not stop protocol reads. */ }
                } else if (response.TryGetProperty("event", out kind) && kind.GetString() == "hover") {
                    var hover = new NativeViewerHover(response.GetProperty("x").GetSingle(), response.GetProperty("y").GetSingle(),
                        response.GetProperty("hitKind").GetString()!, response.TryGetProperty("objectId", out var objectId) ? objectId.GetString() : null,
                        ReadWorldPosition(response), ReadEditTarget(response), ReadSceneRevision(response));
                    try { Hovered?.Invoke(hover); } catch { /* Client callbacks must not stop protocol reads. */ }
                } else if (response.TryGetProperty("event", out kind) && kind.GetString() == "cameraMode") {
                    if (response.TryGetProperty("mode", out var nativeMode)) ApplyCameraMode(nativeMode);
                } else if (response.TryGetProperty("event", out kind) && kind.GetString() == "controlTip") {
                    if (response.TryGetProperty("tip", out var nativeTip) && nativeTip.ValueKind == JsonValueKind.String &&
                        Enum.TryParse<NativeViewerControlTip>(nativeTip.GetString()!.Replace("-", ""), true, out var tip) && Enum.IsDefined(tip))
                        RaiseControlTip(tip);
                } else if (response.TryGetProperty("id", out var idValue) && idValue.TryGetInt64(out var id) && pending.TryRemove(id, out var request)) {
                    if (response.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True) {
                        if (response.TryGetProperty("roadSceneRevision", out var revision) && revision.TryGetInt64(out var value))
                            Interlocked.Exchange(ref roadSceneRevision, value);
                        if (response.TryGetProperty("cameraMode", out var mode)) ApplyCameraMode(mode);
                        request.TrySetResult(response.Clone());
                    }
                    else request.TrySetException(new IOException(response.TryGetProperty("error", out var error) ? error.ToString() : "Native viewer command failed."));
                } else if (response.TryGetProperty("event", out kind) && kind.GetString() == "error") {
                    Fail(new IOException(response.ToString()));
                }
            }
            Fail(new EndOfStreamException("The native viewer command stream closed."));
        } catch (Exception error) { Fail(error); }
    }

    async Task ReadDiagnosticsAsync()
    {
        try {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line) {
                try { Diagnostic?.Invoke(line); } catch { /* A subscriber must not block draining the child pipe. */ }
            }
        } catch (Exception error) { if (Volatile.Read(ref disposed) == 0) Fail(error); }
    }
    void Fail(Exception error)
    {
        Interlocked.CompareExchange(ref failure, error, null);
        ready.TrySetException(error);
        foreach (var pair in pending) if (pending.TryRemove(pair.Key, out var request)) request.TrySetException(error);
    }

    public ValueTask DisposeAsync()
    {
        // Host detachment and editor cleanup can both await shutdown. Neither
        // may release its draft assets before the shared helper has exited.
        lock (disposeGate) return new ValueTask(shutdown ??= DisposeCoreAsync());
    }

    async Task DisposeCoreAsync()
    {
        Interlocked.Exchange(ref disposed, 1);
        try {
            if (!process.HasExited) {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try {
                    await writer.WaitAsync(timeout.Token).ConfigureAwait(false);
                    try {
                        await process.StandardInput.WriteLineAsync("{\"id\":0,\"command\":\"shutdown\"}".AsMemory(), timeout.Token).ConfigureAwait(false);
                        await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
                    } finally { writer.Release(); }
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                } catch (Exception) when (!process.HasExited) { process.Kill(); await process.WaitForExitAsync().ConfigureAwait(false); }
            }
        } finally { Fail(new ObjectDisposedException(nameof(NativeViewerClient))); process.Dispose(); }
    }
}
