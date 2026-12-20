using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>The building editor owns camera and input. C3D renders its current scene into a
/// shared frame so Avalonia can composite the editing controls directly over the building.</summary>
internal sealed class BuildingGameView(string gameRoot, BuildingViewport viewport, Action<string> setStatus,
    Action<JsonElement> checkShaders) : IAsyncDisposable
{
    readonly CancellationTokenSource lifetime = new();
    readonly List<Action<WriteableBitmap?>> screenshots = [];
    readonly LinkedList<TerrainDab> terrainDabs = new();
    readonly HashSet<NativeViewerTerrainPreset> terrainResets = [];
    NativeViewerClient? client;
    BuildingFrameStream? frames;
    BuildingNativeScene? staging;
    readonly BuildingEditorSurfaces surfaces = new(gameRoot);
    bool nativeUnderground;
    NativeViewerTerrainPreset nativeTerrain;
    PixelSize nativeSize;
    float siteElevation;
    float nativeHour = 12;
    NativeViewerSeason nativeSeason = NativeViewerSeason.SummerFall;
    GeometryState? loaded;
    IReadOnlyList<NativeViewerModelInstance> localModels = [];
    BuildingSite? loadedSite;
    string? submittedLamps, lampError;
    FrameState? presented;
    GeometryState? rejected;
    Task running = Task.CompletedTask;
    float hour = 12;
    NativeViewerSeason season = NativeViewerSeason.Spring;
    NativeViewerTerrainPreset terrain = NativeViewerTerrainPreset.BuildingPlain;
    NativeViewerTerrainPreset? overview;
    BuildingMapCamera mapCamera = BuildingMapCamera.Full;
    BuildingScene? previewScene;
    BuildingSite previewSite;
    bool pending, scheduled, failed, disposed, hasReportedReady;
    IDisposable? blinkTimer;
    bool blinkDue;

    sealed record GeometryState(BuildingScene? Main, BuildingScene? Underground, float Cut, bool Wire);
    sealed record FrameState(GeometryState Model, bool Grid, bool Underground, NativeViewerCamera Camera,
        PixelSize Pixels, float Hour, NativeViewerSeason Season, NativeViewerTerrainPreset Terrain, BuildingSite Site,
        OverlayBatch? Overlay, Bounds3 GuideBounds, string? Lamps, BuildingMapCamera? Map = null,
        IReadOnlyList<FixtureTurn>? Turns = null)
    {
        public bool Overview => Map.HasValue;
    }
    sealed record TerrainDab(FrameState Frame, float X, float Y, float Radius, float Depth);

    public WriteableBitmap? Bitmap => presented is { Overview: false } frame &&
        ReferenceEquals(frame.Model.Main?.Building, viewport.Scene?.Building) ? frames?.Bitmap : null;
    public WriteableBitmap? MapBitmap => presented is { Overview: true } frame && frame.Terrain == overview
        ? frames?.Bitmap : null;
    public BuildingMapCamera? DisplayedMap => MapBitmap == null ? null : presented?.Map;
    public BuildingSite? MapSite => presented is { Overview: true } frame && frame.Terrain == overview && frame.Site.Size > 0
        ? frame.Site : null;
    public BuildingSite CurrentSite => viewport.Site ?? new BuildingSite(new(0, siteElevation, 0), 0);
    public Matrix4x4? DisplayedProjection { get; private set; }
    public Vector3? DisplayedEye => presented is { Overview: false } frame
        ? new Vector3(frame.Camera.X, frame.Camera.Y, frame.Camera.Z) : null;

    public Ray? DisplayedPickRay(Vector2 uv)
    {
        if (presented is not { Overview: false } frame) return null;
        return ViewportCamera.GamePickRay(frame.Camera, uv, (float)frame.Pixels.Width / frame.Pixels.Height);
    }

    // Send the displayed ray, not a screen coordinate. The native camera may already
    // be rendering the next frame when the request reaches it.
    internal async Task<(Vector3 Point, Vector3 Normal)?> PickGroundAsync(Ray ray, float radius, CancellationToken token)
    {
        if (client == null || disposed || failed || presented is not { Overview: false, Underground: false } frame ||
            frame.Site != CurrentSite || frame.Terrain != nativeTerrain || overview != null) return null;
        var start = frame.Site.ToWorld(ray.Origin);
        var direction = frame.Site.WorldDirection(ray.Direction);
        var reply = await client.SendAsync("pickBuildingTerrain", new
        {
            x = start.X, y = start.Y, z = start.Z, dx = direction.X, dy = direction.Y, dz = direction.Z, radius
        }, token);
        if (!reply.GetProperty("hit").GetBoolean() || disposed || frame.Site != CurrentSite ||
            frame.Terrain != nativeTerrain || overview != null) return null;
        float Read(string key) => reply.GetProperty(key).GetSingle();
        return (frame.Site.ToLocal(new(Read("x"), Read("y"), Read("z"))),
            frame.Site.LocalDirection(new(Read("nx"), Read("ny"), Read("nz"))));
    }

    public void ShowSiteMap(NativeViewerTerrainPreset? preset)
    {
        viewport.CancelTerrainStroke();
        overview = preset;
        mapCamera = BuildingMapCamera.Full;
        previewScene = null;
        previewSite = default;
        Invalidate();
    }

    public void SetMapCamera(BuildingMapCamera camera)
    {
        if (overview == null || camera == mapCamera) return;
        mapCamera = camera;
        Invalidate();
    }

    public void PreviewSite(BuildingScene? scene, BuildingSite site)
    {
        if (overview == null || previewScene == scene && previewSite == site) return;
        previewScene = scene;
        previewSite = site;
        Invalidate();
    }

    public async Task<(BuildingSite Site, bool HasLand)> PickSiteAsync(Vector2 point, float size, float yaw,
        float heightOffset, CancellationToken token, BuildingMapCamera? projection = null)
    {
        // Zoom samples a single point with size zero.
        if (!float.IsFinite(size) || size is < 0 or > BuildingSite.MaximumSize)
            throw new ArgumentOutOfRangeException(nameof(size));
        var camera = projection ?? BuildingMapCamera.Full;
        var reply = await client!.SendAsync("getBuildingSite", new
        {
            x = point.X, z = point.Y, size, yaw, projected = projection.HasValue,
            eyeX = camera.Center.X, eyeY = camera.Height, eyeZ = camera.Center.Y,
        }, token);
        float Read(string key) => reply.GetProperty(key).GetSingle();
        var site = new BuildingSite(new(Read("x"), Read("y") + heightOffset, Read("z")), size, yaw, heightOffset);
        return (site, reply.GetProperty("landSamples").GetInt32() > 0);
    }

    public void SetTerrain(NativeViewerTerrainPreset value)
    {
        if (value != terrain) viewport.CancelTerrainStroke();
        terrain = value;
        Invalidate();
    }

    public void DiscardTerrainDabs() => terrainDabs.Clear();

    public void ResetTerrainEdits()
    {
        terrainDabs.Clear();
        terrainResets.Add(terrain);
        Invalidate();
    }

    public void ResetAllTerrainEdits()
    {
        terrainDabs.Clear();
        terrainResets.UnionWith([NativeViewerTerrainPreset.BuildingPlain,
            NativeViewerTerrainPreset.BuildingCoast, NativeViewerTerrainPreset.BuildingMountains,
            NativeViewerTerrainPreset.BuildingBorder]);
        Invalidate();
    }

    bool CanDig(FrameState frame) => viewport.TerrainDigEnabled && !disposed && !failed &&
        !frame.Overview && overview == null && !frame.Underground && !viewport.ShowUnderground && frame.Terrain == terrain &&
        frame.Pixels == ViewSize() && frame.Site == CurrentSite && frame.Camera == viewport.Camera.ToNativeCamera(0) &&
        ReferenceEquals(frame.Model.Main?.Building, viewport.Scene?.Building);

    public bool QueueTerrainDab(Point position, float radius, float depth)
    {
        if (presented is not { } frame || !CanDig(frame)) return false;
        var size = viewport.Bounds.Size;
        if (!(position.X >= 0 && position.X < size.Width && position.Y >= 0 && position.Y < size.Height)) return false;
        // C3D raycasts physical client pixels. Avalonia pointer coordinates are logical and
        // the displayed render target can also be capped below the window's physical size.
        float x = Math.Min(frame.Pixels.Width - 1, (float)(position.X * frame.Pixels.Width / size.Width));
        float y = Math.Min(frame.Pixels.Height - 1, (float)(position.Y * frame.Pixels.Height / size.Height));
        // Keep the start and the latest cursor position when input outpaces heightfield uploads.
        if (terrainDabs.Count == 4) terrainDabs.RemoveLast();
        terrainDabs.AddLast(new TerrainDab(frame, x, y, radius, depth));
        Invalidate();
        return true;
    }

    async Task<bool> ApplyTerrainEditsAsync(NativeViewerClient ready, FrameState state, CancellationToken token)
    {
        if (state.Overview || state.Terrain != terrain) return false;
        bool changed = false;
        while (terrainDabs.First is { Value: var dab })
        {
            terrainDabs.RemoveFirst();
            // Input may have arrived while the helper was changing the model, camera, or size.
            if (!CanDig(dab.Frame) || state.Terrain != dab.Frame.Terrain || state.Pixels != dab.Frame.Pixels ||
                state.Camera != dab.Frame.Camera || state.Underground ||
                !ReferenceEquals(state.Model.Main?.Building, dab.Frame.Model.Main?.Building)) continue;
            var reply = await ready.DigTerrainAsync(dab.X, dab.Y, dab.Radius, dab.Depth, token);
            changed |= reply.GetProperty("changed").GetBoolean();
            if (terrainDabs.Count > 0) pending = true;
            break;
        }
        return changed;
    }

    public void SetLighting(float time, NativeViewerSeason value)
    {
        hour = time;
        season = value;
        Invalidate();
    }

    public void RequestScreenshot(Action<WriteableBitmap?> callback)
    {
        if (disposed || failed) { callback(null); return; }
        screenshots.Add(callback);
        Invalidate();
    }

    public void Invalidate()
    {
        if (disposed || failed) return;
        pending = true;
        if (scheduled) return;
        scheduled = true;
        // Coalesce scene, tool, camera and size changes made during the same UI update.
        Dispatcher.UIThread.Post(() => { if (!disposed) running = UpdateAsync(); }, DispatcherPriority.Render);
    }

    // The viewer already timed the next on/off edge against the captured frame.
    // A blink requests pixels only. Keep the camera, fixtures and shadow maps.
    void RefreshBlink()
    {
        blinkTimer = null;
        if (disposed || failed || overview != null || presented?.Lamps == null) return;
        if (!viewport.IsEffectivelyVisible || TopLevel.GetTopLevel(viewport) is Window { WindowState: WindowState.Minimized })
        {
            blinkTimer = DispatcherTimer.RunOnce(RefreshBlink, TimeSpan.FromMilliseconds(250));
            return;
        }
        blinkDue = true;
        Invalidate();
    }

    PixelSize ViewSize()
    {
        var scale = TopLevel.GetTopLevel(viewport)?.RenderScaling ?? 1;
        var size = viewport.Bounds.Size;
        return new PixelSize(Math.Clamp((int)Math.Round(size.Width * scale), 16, 8192),
            Math.Clamp((int)Math.Round(size.Height * scale), 16, 8192));
    }

    FrameState ReadState(PixelSize pixels)
    {
        if (overview is { } preset)
            return new FrameState(new(previewScene, null, float.PositiveInfinity, false), false, false,
                new(mapCamera.Center.X, mapCamera.Height, mapCamera.Center.Y, 0, -MathF.PI / 2),
                new PixelSize(2048, 2048), 12, season, preset, previewSite, null, Bounds3.Empty, null, mapCamera);
        var geometry = new GeometryState(viewport.Scene, viewport.ShowUnderground ? viewport.UndergroundScene : null,
            viewport.CutHeight, viewport.Wireframe);
        var site = CurrentSite;
        var lamps = geometry.Main == null || geometry.Wire || viewport.ShowUnderground ? null : viewport.LampPreview;
        return new FrameState(geometry, viewport.ShowGrid, viewport.ShowUnderground, viewport.Camera.ToNativeCamera(0),
            pixels, hour, season, terrain, site, viewport.DisplayedOverlay,
            (viewport.VisibleScene?.ViewBounds ?? Bounds3.Empty).Union(viewport.RoutingBounds),
            lamps, Turns: lamps == null ? null : viewport.LampTurns);
    }

    async Task UpdateAsync()
    {
        var token = lifetime.Token;
        try
        {
            while (pending && !disposed)
            {
                pending = false;
                if (viewport.Bounds.Width <= 0 || viewport.Bounds.Height <= 0) continue;
                var requestedTerrain = overview ?? terrain;
                var pixels = ViewSize();
                bool terrainChanged = false;
                if (client == null)
                {
                    setStatus("Starting game renderer…");
                    client = await NativeViewerClient.StartAsync(new NativeViewerOptions(
                        NativeViewerLocator.Resolve(gameRoot), gameRoot, Width: pixels.Width, Height: pixels.Height,
                        Hidden: true, CameraMode: NativeViewerCameraMode.Off, Terrain: requestedTerrain,
                        ContentRoot: Path.Combine(gameRoot, "WorldOverhaul"), TimeOfDay: 12), token);
                    var initial = await client.GetStateAsync(token);
                    checkShaders(initial);
                    siteElevation = initial.GetProperty("groundElevation").GetSingle();
                    nativeTerrain = requestedTerrain;
                    nativeSize = pixels;
                    client.Diagnostic += text => EditorLog.Write("C3D: " + text);
                }
                else if (nativeTerrain != requestedTerrain)
                {
                    var result = await client.SetTerrainPresetAsync(requestedTerrain, token);
                    siteElevation = result.GetProperty("groundElevation").GetSingle();
                    nativeTerrain = requestedTerrain;
                    terrainChanged = true;
                }
                // A newer selection may have arrived while the native heightfield was rebuilding.
                if ((overview ?? terrain) != nativeTerrain) continue;
                if (overview == null && terrainResets.Remove(nativeTerrain))
                {
                    await client.ResetTerrainEditsAsync(token);
                    terrainChanged = true;
                }
                if (overview == null && viewport.Site is { } previous)
                {
                    // Reopened sites and model imports can outgrow the previous grid.
                    // Preserve a larger user selection and sample only when the area changes.
                    var scene = viewport.Scene;
                    float size = Math.Clamp(previous.Size, BuildingSite.MinimumSize(scene), BuildingSite.MaximumSize);
                    if (terrainChanged || size != previous.Size)
                    {
                        var p = previous.Origin;
                        var adjusted = await PickSiteAsync(new(p.X, p.Z), size, previous.Yaw,
                            previous.HeightOffset, token);
                        if (overview == null && terrain == nativeTerrain && viewport.Site == previous && viewport.Scene == scene)
                            viewport.UpdateSiteHeight(adjusted.Site);
                    }
                }
                if ((overview ?? terrain) != nativeTerrain) continue;
                var state = ReadState(pixels);
                if (rejected == state.Model) { DeliverScreenshots(false); continue; }
                var projection = viewport.Camera.ViewProjection((float)state.Pixels.Width / state.Pixels.Height);
                bool sceneChanged = terrainChanged || state != presented;
                bool checkLamps = false;
                if (sceneChanged)
                {
                    if (frames == null || frames.Width != state.Pixels.Width || frames.Height != state.Pixels.Height)
                        await ResizeAsync(client, state.Pixels, token);
                    if (loaded != state.Model || loadedSite != state.Site)
                    {
                        try { await LoadModelAsync(client, state.Model, state.Site, token); }
                        catch (Exception error) when (!token.IsCancellationRequested &&
                            error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        {
                            rejected = state.Model;
                            presented = null;
                            DisplayedProjection = null;
                            viewport.NativeFramePresented();
                            EditorLog.WriteException("Displaying the building model", error);
                            setStatus("Could not display building · " + error.Message);
                            DeliverScreenshots(false);
                            continue;
                        }
                    }
                    // Rotation tests move only yaw joints. Restore the authored
                    // fixture set once at stop instead of reloading meshes every frame.
                    bool replaceLamps = state.Lamps != submittedLamps || state.Turns == null && presented?.Turns != null;
                    if (replaceLamps)
                    {
                        await UpdateLampsAsync(client, state.Lamps, token);
                        checkLamps = state.Lamps != null && lampError == null;
                    }
                    if (state.Turns != null && lampError == null && (replaceLamps || state.Turns != presented?.Turns))
                    {
                        try
                        {
                            foreach (var joint in state.Turns)
                                await client.SendAsync("setFixtureTurn", new
                                {
                                    fixture = joint.Fixture, part = joint.Part, turn = new { yaw = joint.Yaw }
                                }, token);
                        }
                        catch (IOException ex) when (!token.IsCancellationRequested)
                        {
                            lampError = "Cannot preview lamp rotation · " + ex.Message;
                        }
                    }
                    await surfaces.UpdateAsync(client, state.GuideBounds, state.Grid, state.Overlay,
                        state.Overview ? default : state.Site, token);
                    if (state.Underground != nativeUnderground)
                    {
                        await client.SetUndergroundAsync(state.Underground, token);
                        nativeUnderground = state.Underground;
                    }
                    if (state.Hour != nativeHour)
                    {
                        await client.SetTimeOfDayAsync(state.Hour, token);
                        nativeHour = state.Hour;
                    }
                    if (state.Season != nativeSeason)
                    {
                        await client.SetSeasonAsync(state.Season, token);
                        nativeSeason = state.Season;
                    }
                    var c = state.Camera;
                    // Keep the frame and input rays local. Only the game renderer sees
                    // the world transform. The map camera already uses world coordinates.
                    if (!state.Overview)
                    {
                        var eye = state.Site.ToWorld(new(c.X, c.Y, c.Z));
                        c = c with { X = eye.X, Y = eye.Y, Z = eye.Z,
                            Yaw = MathF.IEEERemainder(c.Yaw + state.Site.Radians, MathF.Tau) };
                    }
                    await client.SendAsync("setEditorCamera", new
                    {
                        x = c.X, y = c.Y, z = c.Z, yaw = c.Yaw, pitch = c.Pitch,
                        fov = state.Map?.Fov ?? 45f,
                    }, token);
                }
                bool dug = await ApplyTerrainEditsAsync(client, state, token);
                if (sceneChanged || dug || blinkDue)
                {
                    blinkTimer?.Dispose();
                    blinkTimer = null;
                    blinkDue = false;
                    if (!await frames!.CaptureAsync(client, token)) return;
                    // The atlas is built during drawing. Inspect it only after
                    // a new fixture set has actually reached the renderer.
                    if (checkLamps || presented == null || state.Model != presented.Model || terrainChanged)
                    {
                        var status = await client.GetStateAsync(token);
                        checkShaders(status);
                        if (!state.Overview && state.Model.Main != null && state.Model.Main != presented?.Model.Main
                            && status.TryGetProperty("modelInstances", out var instances)
                            && status.TryGetProperty("worldLights", out var lighting))
                        {
                            bool nightSkin = instances.EnumerateArray().Any(m => m.TryGetProperty("emissiveMaterial", out _));
                            EditorLog.Write($"C3D building lighting at {state.Hour:0.##} h · night material loaded={nightSkin}, " +
                                $"lamps published={lighting.GetProperty("published")}/{lighting.GetProperty("requested")}, " +
                                $"missing bindings={lighting.GetProperty("missingBindings")}");
                        }
                        if (checkLamps && status.TryGetProperty("worldLights", out var lights))
                        {
                            if (lights.TryGetProperty("error", out var error) && error.GetString() is { Length: > 0 } reason)
                                lampError = "WorldLight · " + reason;
                            else if (lights.TryGetProperty("missingBindings", out var missing) && missing.GetInt32() > 0)
                                lampError = "WorldLight · A fixture could not attach to this building.";
                        }
                    }
                    if (disposed || token.IsCancellationRequested) return;
                    frames.PresentFrame();
                    presented = state;
                    if (state.Lamps != null && frames.NextBlink is { } delay)
                        blinkTimer = DispatcherTimer.RunOnce(RefreshBlink, delay);
                    DisplayedProjection = state.Overview ? null : projection;
                    if (!hasReportedReady)
                    {
                        EditorLog.Write("Building viewport displayed a C3D frame.");
                        hasReportedReady = true;
                    }
                    setStatus(lampError ?? "C3D game renderer");
                }
                viewport.NativeFramePresented();
                if (!pending) DeliverScreenshots(true);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (disposed) return;
            failed = true;
            presented = null;
            viewport.NativeFramePresented();
            EditorLog.WriteException("Building game renderer", error);
            setStatus("Game renderer unavailable · " + error.Message);
            DeliverScreenshots(false);
            // Schedule the dialog separately so its owner can finish closing and release the renderer.
            _ = NativeViewerViewport.WarnAndCloseEditorAsync(viewport, error, token);
        }
        finally { scheduled = false; }
    }

    async Task UpdateLampsAsync(NativeViewerClient ready, string? payload, CancellationToken token)
    {
        lampError = null;
        try
        {
            // Only a shape-based legacy building supplies an INI to the viewer.
            // Clearing the managed fixtures can never resurrect a saved fixture.
            using var json = JsonDocument.Parse(payload ?? """{"fixtures":[]}""");
            await ready.SendAsync("replaceWorldLights", json.RootElement, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is IOException or ArgumentException)
        {
            // A missing model must not bring down the building preview or
            // leave a previous building's lights attached to the new model.
            lampError = "WorldLight preview unavailable · " + ex.Message;
            EditorLog.WriteException("Previewing fixtures", ex);
            if (submittedLamps != null)
                await ready.SendAsync("replaceWorldLights", new { fixtures = Array.Empty<object>() }, token);
        }
        submittedLamps = payload;
    }

    async Task ResizeAsync(NativeViewerClient ready, PixelSize pixels, CancellationToken token)
    {
        var next = new BuildingFrameStream(pixels.Width, pixels.Height);
        try
        {
            if (nativeSize != pixels)
            {
                await ready.ResizeAsync(pixels.Width, pixels.Height, token);
                nativeSize = pixels;
            }
            await next.ConfigureAsync(ready, token);
        }
        catch { next.Dispose(); throw; }
        frames?.Dispose();
        frames = next;
    }

    async Task LoadModelAsync(NativeViewerClient ready, GeometryState geometry, BuildingSite site, CancellationToken token)
    {
        // A transformed BuildingScene retains the LoadedBuilding owning the document.
        // A reopen or reimport gets a new owner, including for the same file path.
        var reuse = staging != null && ReferenceEquals(geometry.Main?.Building, loaded?.Main?.Building);
        var next = reuse ? staging : geometry.Main == null ? null : new BuildingNativeScene();
        try
        {
            var models = localModels;
            if (geometry != loaded)
                models = !geometry.Wire && geometry.Main is { } scene
                    ? await Task.Run(() => next!.Stage(scene, geometry.Underground, geometry.Cut), token) : [];
            // Keep the exact current NMF (including an unsaved transform or cut) on a terrain
            // change. Only its world placement changes. Picking and camera orbit stay local.
            var placed = models.Select(m =>
            {
                var p = site.ToWorld(new(m.Position.X, m.Position.Y, m.Position.Z));
                return m with { Position = new(p.X, p.Y, p.Z),
                    Rotation = m.Rotation with { Y = m.Rotation.Y + site.Radians } };
            });
            await ready.ReplaceModelInstancesAsync(placed, token);
            next?.Commit(models);
            if (!reuse) staging?.Dispose();
            staging = next;
            loaded = geometry;
            localModels = models;
            loadedSite = site;
            rejected = null;
        }
        catch
        {
            if (!reuse) next?.Dispose();
            throw;
        }
    }

    void DeliverScreenshots(bool success)
    {
        if (screenshots.Count == 0) return;
        var callbacks = screenshots.ToArray();
        screenshots.Clear();
        foreach (var callback in callbacks)
        {
            WriteableBitmap? image = null;
            try { if (success && Bitmap != null) image = CaptureWithOverlays(); }
            catch (Exception error) { EditorLog.WriteException("Capturing building viewport", error); }
            callback(image);
        }
    }

    WriteableBitmap CaptureWithOverlays()
    {
        var size = presented!.Pixels;
        var dpi = new Avalonia.Vector(96 * size.Width / viewport.Bounds.Width, 96 * size.Height / viewport.Bounds.Height);
        using var rendered = new RenderTargetBitmap(size, dpi);
        using (var context = rendered.CreateDrawingContext()) viewport.DrawNativeFrame(context);
        var result = new WriteableBitmap(size, dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var target = result.Lock();
            rendered.CopyPixels(target, AlphaFormat.Premul);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    Task? shutdown;
    public ValueTask DisposeAsync() => new(shutdown ??= StopAsync());

    async Task StopAsync()
    {
        disposed = true;
        blinkTimer?.Dispose();
        lifetime.Cancel();
        viewport.ReleaseNativeEditorOverlays();
        DeliverScreenshots(false);

        try
        {
            await running;
            if (client != null) await client.DisposeAsync();
        }
        catch (Exception error) { EditorLog.WriteException("Closing building game renderer", error); }
        finally { frames?.Dispose(); staging?.Dispose(); surfaces.Dispose(); lifetime.Dispose(); }
    }
}
