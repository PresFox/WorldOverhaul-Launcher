using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>A single pick: the mesh under the cursor, the triangle, the hit point and its distance.</summary>
public readonly record struct PickResult(SceneMeshData Mesh, int Triangle, Vector3 Point, float Distance);

internal readonly record struct FixtureTurn(string Fixture, string Part, float Yaw);

/// <summary>
/// Shares the editor camera, hit testing and tools across viewport consumers. The building editor
/// presents native C3D frames. Asset thumbnail consumers can attach the OpenGL surface.
/// </summary>
public sealed partial class BuildingViewport : Grid
{
    const float PickDragThreshold = 4f;
    const float MoveIntervalSeconds = 0.016f;

    readonly ViewportCamera _camera = new();
    readonly object _uploadLock = new();
    readonly object _screenshotLock = new();
    readonly HashSet<Key> _heldKeys = [];

    volatile BuildingScene? _scene;
    BuildingScene? _pendingScene;
    volatile float _cutHeight = float.PositiveInfinity;
    volatile bool _wireframe;
    volatile bool _showGrid = true;
    volatile bool _isGlReady;
    volatile string? _glDescription;
    volatile string? _glFailure;
    volatile GlBindings? _gl;
    Action<WriteableBitmap?>? _pendingScreenshot;
    bool _frontPreviewScreenshot;
    bool _topPreviewScreenshot;
    bool _sceneUploaded;
    volatile OverlayBatch? _overlay;
    BuildingGraphSnapshot? routingGraph;
    BuildingGraphLaneUsage? routingUsage;
    BuildingRoutingOverlay? routingOverview;
    BuildingRoutingOverlay? routingOverlay;
    internal IReadOnlyList<SharedThroughAisle> ThroughAisles { get; private set; } = [];
    internal bool ShowingDepartures { get; private set; }
    internal bool HasUnassignedRoutingLanes { get; private set; }
    bool showRoutingGraph;
    RoutingLayers routingLayers = RoutingLayers.All;
    volatile BuildingScene? _undergroundScene;
    volatile bool _showUnderground;
    volatile RgbaImage? _groundImage;
    IViewportInputHandler? _inputHandler;

    DispatcherTimer? _moveTimer;
    Point _pressPointer;
    Point _lastPointer;
    bool _leftDown;
    bool _middleDown;
    bool _rightDown;
    bool _dragged;
    bool _shiftDown;
    bool _handlerGesture;
    bool _digStroke, _suppressLeftRelease;
    Point? _lastDigPoint;
    static Cursor? digCursor;

    readonly AssetGlSurface? glSurface;
    readonly NativeFrameSurface? frameSurface;
    sealed class NativeFrameSurface(BuildingViewport owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawNativeFrame(context);
    }
    internal BuildingGameView? GameRenderer { get; set; }
    internal BuildingSite? Site { get; set; }
    internal event Action? SiteHeightChanged;
    internal void UpdateSiteHeight(BuildingSite site)
    {
        if (Site == site) return;
        Site = site;
        SiteHeightChanged?.Invoke();
    }
    internal string? LampPreview { get; private set; }
    internal IReadOnlyList<FixtureTurn>? LampTurns { get; private set; }
    internal void SetLampPreview(string? value, IReadOnlyList<FixtureTurn>? turns = null)
    {
        if (LampPreview == value && LampTurns == turns) return;
        LampPreview = value;
        LampTurns = turns;
        GameRenderer?.Invalidate();
    }
    internal bool UsesGameRenderer { get; }

    public BuildingViewport() : this(false) { }

    internal BuildingViewport(bool useGameRenderer)
    {
        UsesGameRenderer = useGameRenderer;
        _camera.UseGameProjection = useGameRenderer;
        if (!useGameRenderer)
        {
            glSurface = new AssetGlSurface(this) { IsHitTestVisible = false };
            Children.Add(glSurface);
        }
        else
        {
            frameSurface = new NativeFrameSurface(this) { IsHitTestVisible = false };
            Children.Add(frameSurface);
        }
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Focusable = true;
        LostFocus += (_, _) => ResetMovement();
    }

    public ViewportCamera Camera => _camera;

    /// <summary>The scene to draw. Set from the UI thread; uploaded on the next render.</summary>
    public BuildingScene? Scene
    {
        get => _scene;
        set
        {
            if (!ReferenceEquals(_scene?.Building, value?.Building)) CancelTerrainStroke();
            _scene = value;
            if (!UsesGameRenderer) lock (_uploadLock) { _pendingScene = value; }
            RequestNextFrameRendering();
        }
    }

    /// <summary>Geometry above this world height is discarded; +Infinity disables the cut.</summary>
    public float CutHeight
    {
        get => _cutHeight;
        set { _cutHeight = value; RequestNextFrameRendering(); }
    }

    public bool Wireframe
    {
        get => _wireframe;
        set { _wireframe = value; RequestNextFrameRendering(); }
    }

    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; RequestNextFrameRendering(); }
    }

    /// <summary>The overlay batch to draw. Set on the UI thread; the batch is immutable once set.</summary>
    public OverlayBatch? Overlay
    {
        get => _overlay;
        set { _overlay = value; RequestNextFrameRendering(); }
    }

    internal bool ViewingRoutingGraph => routingGraph != null || legacyRoutingGraph != null;
    internal OverlayBatch? DisplayedOverlay => legacyRoutingGraph != null ? (showLegacyRouting ? legacyRoutingOverlay?.Guides : null) : routingGraph != null
        ? (showRoutingGraph ? routingOverlay?.Guides : null) : Overlay;
    internal Bounds3 RoutingBounds => legacyRoutingOverlay?.Bounds ?? routingOverview?.Bounds ?? Bounds3.Empty;
    bool _pickModelOnly;
    internal bool PickModelOnly
    {
        get => _pickModelOnly;
        set
        {
            if (_pickModelOnly == value) return;
            _pickModelOnly = value;
            BeamTool?.Cancel();
            RefreshBeams();
        }
    }
    internal WorldLightBeamTool? BeamTool { get; set; }
    internal void RefreshBeams() => frameSurface?.InvalidateVisual();
    IViewportInputHandler? ActiveInputHandler => ViewingRoutingGraph || legacyPositionPick != null ? null :
        PickModelOnly ? BeamTool : _inputHandler;

    internal void SetRoutingGraph(BuildingGraphSnapshot? graph, bool visible = true, RoutingLayers layers = RoutingLayers.All)
    {
        if (graph != null && legacyRoutingGraph != null) SetLegacyRoutingGraph(null);
        bool graphChanged = !ReferenceEquals(graph, routingGraph);
        bool layersChanged = layers != routingLayers;
        if (!graphChanged && !layersChanged && visible == showRoutingGraph) return;
        if (graphChanged || !visible || !layers.HasFlag(RoutingLayers.Bays)) CancelBayGesture();
        routingLayers = layers;
        if (graphChanged)
        {
            routingGraph = graph;
            routingUsage = graph == null ? null : new BuildingGraphLaneUsage(graph);
            HasUnassignedRoutingLanes = graph is { DynamicAccess: false } && graph.Lanes.Any(lane => !routingUsage!.ServesBay(lane.Id));
            ThroughAisles = graph == null || graph.DynamicAccess ? [] : SharedThroughAisles.Build(graph, routingUsage!);
            routingOverview = graph == null ? null : new BuildingRoutingOverlay(graph, routingUsage!, null, false, throughAisles: ThroughAisles);
            selectedRoutingBays = [];
            lastPickedBay = null;
            ShowingDepartures = false;
            if (graph != null) CancelTerrainStroke();
        }
        showRoutingGraph = visible;
        if (graphChanged || layersChanged) UpdateRoutingOverlay();
        RequestNextFrameRendering();
    }

    void UpdateRoutingOverlay()
    {
        if (routingGraph == null || routingUsage == null || routingLayers == RoutingLayers.None)
            routingOverlay = null;
        else if (selectedRoutingBays.Count == 0 && routingLayers == RoutingLayers.All)
            routingOverlay = routingOverview;
        else
            routingOverlay = BuildingRoutingOverlay.ForSelection(routingGraph, routingUsage, selectedRoutingBays, ShowingDepartures, routingLayers, ThroughAisles);
    }

    internal void FitRoutingGraph()
    {
        if (RoutingBounds.IsEmpty) return;
        _camera.Fit(RoutingBounds);
        RequestNextFrameRendering();
    }

    /// <summary>Drawn instead of <see cref="Scene"/> while <see cref="ShowUnderground"/> is set.</summary>
    public BuildingScene? UndergroundScene
    {
        get => _undergroundScene;
        set { _undergroundScene = value; RequestNextFrameRendering(); }
    }

    /// <summary>The tile drawn over the ground plane (the game's grass); null draws it flat green.
    /// Set from the UI thread; uploaded on the next render and kept for a context loss.</summary>
    public RgbaImage? GroundTexture
    {
        get => _groundImage;
        set { _groundImage = value; RequestNextFrameRendering(); }
    }

    /// <summary>The underground view: the underground model is drawn instead of the building, the
    /// ground turns see-through and the camera may dive below ground.</summary>
    public bool ShowUnderground
    {
        get => _showUnderground;
        set
        {
            _showUnderground = value;
            if (value) SetDigTool(false, TerrainBrushRadius, TerrainDigDepth);
            _camera.AllowBelowGround = value;
            RequestNextFrameRendering();
        }
    }

    public bool TerrainDigEnabled { get; private set; }
    public float TerrainBrushRadius { get; private set; } = 8f;
    public float TerrainDigDepth { get; private set; } = 1f;

    public void SetDigTool(bool enabled, float radius, float depth)
    {
        if (!float.IsFinite(radius) || radius is <= 0 or > 500) throw new ArgumentOutOfRangeException(nameof(radius));
        if (!float.IsFinite(depth) || depth is <= 0 or > 256) throw new ArgumentOutOfRangeException(nameof(depth));
        TerrainBrushRadius = radius;
        TerrainDigDepth = depth;
        enabled = enabled && UsesGameRenderer && !ShowUnderground;
        if (TerrainDigEnabled == enabled) return;
        TerrainDigEnabled = enabled;
        if (!enabled) CancelTerrainStroke();
        Cursor = enabled || legacyPositionPick != null ? digCursor ??= new Cursor(StandardCursorType.Cross) : null;
    }

    public void ResetTerrainEdits()
    {
        CancelTerrainStroke();
        GameRenderer?.ResetTerrainEdits();
    }

    public void ResetAllTerrainEdits()
    {
        CancelTerrainStroke();
        GameRenderer?.ResetAllTerrainEdits();
    }

    internal void CancelTerrainStroke()
    {
        _digStroke = false;
        _lastDigPoint = null;
        GameRenderer?.DiscardTerrainDabs();
    }

    void DigAt(Point position)
    {
        if (_lastDigPoint is { } previous)
        {
            var delta = position - previous;
            var pixelsSquared = delta.X * delta.X + delta.Y * delta.Y;
            if (pixelsSquared < 1) return;
            if (PlanePoint(previous, 0) is { } from && PlanePoint(position, 0) is { } to)
            {
                float spacing = TerrainBrushRadius * .25f;
                if (Vector3.DistanceSquared(from, to) < spacing * spacing) return;
            }
            else if (pixelsSquared < PickDragThreshold * PickDragThreshold) return;
        }
        if (GameRenderer?.QueueTerrainDab(position, TerrainBrushRadius, TerrainDigDepth) == true)
            _lastDigPoint = position;
    }

    /// <summary>Consumed first for pointers, the wheel and keys; <c>true</c> means the event is done.</summary>
    public IViewportInputHandler? InputHandler
    {
        get => _inputHandler;
        set => _inputHandler = value;
    }

    /// <summary>The current scene's world bounds (the underground scene's while shown).</summary>
    internal BuildingScene? VisibleScene => _showUnderground && _undergroundScene != null ? _undergroundScene : _scene;
    public Bounds3 SceneBounds => VisibleScene?.Bounds ?? Bounds3.Empty;

    /// <summary>True while the 16 ms move timer runs (a move key is held). For the smoke test.</summary>
    internal bool IsMoveTimerActive => _moveTimer != null;

    /// <summary>True between a successful init and a deinit/loss.</summary>
    public bool IsGlReady => _isGlReady;

    /// <summary>"&lt;Renderer&gt; | &lt;Version&gt;" once the context is up.</summary>
    public string? GlDescription => _glDescription;

    /// <summary>Why the viewport cannot render, when it cannot.</summary>
    public string? GlFailure => _glFailure;

    /// <summary>Raised on the UI thread after init, deinit, loss or a failure.</summary>
    public event Action? GlStateChanged;

    /// <summary>Raised on the UI thread after each rendered frame, for the overlay.</summary>
    public event Action? FrameRendered;

    /// <summary>A left click without drag; null when nothing was hit.</summary>
    public event Action<PickResult?>? Picked;

    /// <summary>Frames the current scene's bounds and requests a frame.</summary>
    public void Fit()
    {
        var bounds = (VisibleScene?.ViewBounds ?? Bounds3.Empty).Union(RoutingBounds);
        if (Site is { } site && VisibleScene?.Bounds.IsEmpty != false)
            bounds = site.Bounds.Union(RoutingBounds);
        if (bounds.IsEmpty) return;
        _camera.Fit(bounds);
        RequestNextFrameRendering();
    }

    /// <summary>
    /// Picks the mesh under a logical pointer position using the uncorrected view projection.
    /// </summary>
    public bool TryPick(Point logicalPosition, out PickResult result)
    {
        result = default;
        var scene = VisibleScene;
        if (scene == null || !TryPickRay(logicalPosition, out var ray)) return false;
        if (!scene.Pick(ray, _cutHeight, out var mesh, out int triangle, out float distance)) return false;
        var hit = ray.At(distance);
        if (UsesGameRenderer && ToScreen(hit) == null) return false;
        result = new PickResult(mesh, triangle, hit, distance);
        return true;
    }

    /// <summary>The pick ray through a logical pointer position (uncorrected view projection).</summary>
    public Ray PickRay(Point logical) => TryPickRay(logical, out var ray) ? ray : Ray.Create(Vector3.Zero, Vector3.UnitZ);

    bool TryPickRay(Point logical, out Ray ray)
    {
        ray = default;
        float width = (float)Bounds.Width;
        float height = (float)Bounds.Height;
        if (width <= 0 || height <= 0) return false;
        var screen = new Vector2((float)logical.X, (float)logical.Y);
        if (UsesGameRenderer)
        {
            var uv = new Vector2(screen.X / width, screen.Y / height);
            ray = GameRenderer?.DisplayedPickRay(uv) ?? ViewportCamera.GamePickRay(_camera.ToNativeCamera(0), uv, width / height);
        }
        else
        {
            if (!Matrix4x4.Invert(DisplayProjection, out var inverse)) return false;
            ray = Project.Unproject(screen, width, height, inverse);
        }
        return true;
    }

    /// <summary>The point on the horizontal plane at <paramref name="height"/> under the pointer, or null.</summary>
    public Vector3? PlanePoint(Point logical, float height)
    {
        var ray = PickRay(logical);
        return Pick.Plane(ray, height, out float t) ? ray.At(t) : null;
    }

    /// <summary>A mesh hit (respecting <see cref="CutHeight"/>) else the ground plane, raised by lift.</summary>
    public Vector3? SurfacePoint(Point logical, float lift)
    {
        var ray = PickRay(logical);
        var scene = VisibleScene;
        if (scene != null && scene.Pick(ray, _cutHeight, out _, out _, out float distance))
            return ray.At(distance) + new Vector3(0f, lift, 0f);
        return Pick.Plane(ray, 0f, out float t) ? ray.At(t) + new Vector3(0f, lift, 0f) : null;
    }

    /// <summary>True when a mesh is hit nearer than <paramref name="world"/> by more than .05 m.</summary>
    public bool Occluded(Point logical, Vector3 world)
    {
        var ray = PickRay(logical);
        var scene = VisibleScene;
        if (scene == null || !scene.Pick(ray, _cutHeight, out _, out _, out float distance)) return false;
        float target = Vector3.Distance(world, ray.Origin);
        return distance < target - 0.05f;
    }

    /// <summary>The logical-pixel position of a world point, or null behind the camera.</summary>
    public Vector2? ToScreen(Vector3 world)
    {
        float width = (float)Bounds.Width;
        float height = (float)Bounds.Height;
        return Project.ToScreen(world, DisplayProjection, width, height, UsesGameRenderer);
    }

    /// <summary>
    /// Captures after the next frame that has the scene uploaded. The callback runs on the UI
    /// thread and receives null when GL is unavailable or the readback failed.
    /// </summary>
    public void RequestScreenshot(Action<WriteableBitmap?> onCaptured, bool frontPreview=false, bool topPreview=false)
    {
        ArgumentNullException.ThrowIfNull(onCaptured);
        if (UsesGameRenderer)
        {
            if (GameRenderer != null) GameRenderer.RequestScreenshot(onCaptured);
            else PostToUi(() => onCaptured(null));
            return;
        }
        if (_gl == null || !_isGlReady)
        {
            PostToUi(() => onCaptured(null));
            return;
        }
        lock (_screenshotLock) { _pendingScreenshot = onCaptured; _frontPreviewScreenshot=frontPreview || topPreview; _topPreviewScreenshot=topPreview; }
        RequestNextFrameRendering();
    }

    void PostToUi(Action action)
    {
        try { Dispatcher.UIThread.Post(action); }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException) { }
    }

    void PostGlStateChanged() => PostToUi(() => GlStateChanged?.Invoke());

    internal Matrix4x4 DisplayProjection => GameRenderer?.DisplayedProjection
        ?? _camera.ViewProjection((float)(Bounds.Height > 0 ? Bounds.Width / Bounds.Height : 1));

    public void RequestNextFrameRendering()
    {
        if (glSurface != null) glSurface.RequestNextFrameRendering();
        else
        {
            GameRenderer?.Invalidate();
            frameSurface?.InvalidateVisual();
        }
    }

    internal void NativeFramePresented()
    {
        frameSurface?.InvalidateVisual();
        if (legacyPositionPick != null) positionGuide?.InvalidateVisual();
        FrameRendered?.Invoke();
    }

    internal void DrawNativeFrame(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Transparent, rect);
        if (GameRenderer?.Bitmap is not { } bitmap) return;
        context.DrawImage(bitmap, rect);
        DrawNativeEditorOverlays(context, DisplayProjection);
        if (PickModelOnly) BeamTool?.Draw(context);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RequestNextFrameRendering();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CancelLegacyPositionPick();
        ResetMovement();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        _pressPointer = point.Position;
        _lastPointer = point.Position;
        _dragged = false;
        _leftDown = point.Properties.IsLeftButtonPressed;
        _middleDown = point.Properties.IsMiddleButtonPressed;
        _rightDown = point.Properties.IsRightButtonPressed;
        if (legacyPositionPick != null)
        {
            positionPressArmed = point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed &&
                _leftDown && !_middleDown && !_rightDown && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            ShowPositionGuide(positionPressArmed ? point.Position : null);
            _handlerGesture = false;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (CanPickRoutingBays && _leftDown && !_middleDown && !_rightDown && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            bayGesture = e.KeyModifiers;
        else
            CancelBayGesture();

        if (TerrainDigEnabled && !ViewingRoutingGraph)
        {
            _handlerGesture = false;
            _suppressLeftRelease = _leftDown;
            _digStroke = _leftDown && !_middleDown && !_rightDown && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            _lastDigPoint = null;
            if (_digStroke) DigAt(point.Position);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        var handler = ActiveInputHandler;
        if (handler != null && handler.OnPointerPressed(ToEvent(e, e.ClickCount)))
        {
            _handlerGesture = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        _handlerGesture = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (legacyPositionPick != null)
        {
            var buttons = e.GetCurrentPoint(this).Properties;
            bool navigating = alt || buttons.IsMiddleButtonPressed || buttons.IsRightButtonPressed;
            if (navigating) positionPressArmed = false;
            ShowPositionGuide(navigating ? null : position);
        }
        if (_digStroke)
        {
            var buttons = e.GetCurrentPoint(this).Properties;
            if (!alt && buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed && !buttons.IsMiddleButtonPressed)
            {
                DigAt(position);
                _lastPointer = position;
                e.Handled = true;
                return;
            }
            CancelTerrainStroke();
        }
        var handler = TerrainDigEnabled || _suppressLeftRelease ? null : ActiveInputHandler;
        // The handler is consulted on every move (not only after a consumed press) so armed
        // placement previews and drags track the cursor; it returns false when it has nothing to do.
        if (handler != null && handler.OnPointerMoved(ToEvent(e)))
        {
            _lastPointer = e.GetPosition(this);
            e.Handled = true;
            return;
        }
        var delta = position - _lastPointer;
        // Right button (or left + Alt) orbits, the middle button pans.
        bool orbit = _rightDown || (_leftDown && alt);
        if (orbit)
        {
            CancelBayGesture();
            _camera.Orbit((float)delta.X, (float)delta.Y);
            _dragged = true;
            RequestNextFrameRendering();
        }
        else if (_middleDown)
        {
            CancelBayGesture();
            _camera.Pan((float)delta.X, (float)delta.Y);
            _dragged = true;
            RequestNextFrameRendering();
        }
        else if (_leftDown || _middleDown || _rightDown)
        {
            var fromPress = position - _pressPointer;
            if (fromPress.X * fromPress.X + fromPress.Y * fromPress.Y > PickDragThreshold * PickDragThreshold)
                _dragged = true;
            if (_dragged && bayGesture.HasValue) ShowBayMarquee(position);
        }
        _lastPointer = position;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var handler = ActiveInputHandler;
        if (_handlerGesture && handler != null)
        {
            if (handler == BeamTool && e.InitialPressMouseButton != MouseButton.Left) BeamTool?.Cancel();
            else handler.OnPointerReleased(ToEvent(e));
            _handlerGesture = false;
            var p = e.GetCurrentPoint(this);
            if (!p.Properties.IsLeftButtonPressed && !p.Properties.IsMiddleButtonPressed && !p.Properties.IsRightButtonPressed)
                e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        _handlerGesture = false;
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (e.InitialPressMouseButton == MouseButton.Left)
        {
            if (_leftDown && !alt && !_suppressLeftRelease)
            {
                if (legacyPositionPick != null)
                    TryFinishLegacyPositionPick(e.GetPosition(this));
                else if (bayGesture is { } modifiers && CanPickRoutingBays)
                    FinishBayGesture(e.GetPosition(this), modifiers);
                else if (legacyRoutingGraph != null && showLegacyRouting && !_dragged)
                    PickLegacyRoutingRecord(e.GetPosition(this));
                else if (!ViewingRoutingGraph && !_dragged && !TerrainDigEnabled)
                {
                    bool hit = TryPick(e.GetPosition(this), out var pick);
                    Picked?.Invoke(hit ? pick : null);
                }
            }
            positionPressArmed = false;
            _leftDown = false;
            CancelBayGesture();
            _digStroke = _suppressLeftRelease = false;
            _lastDigPoint = null;
        }
        if (e.InitialPressMouseButton == MouseButton.Middle) _middleDown = false;
        if (e.InitialPressMouseButton == MouseButton.Right) _rightDown = false;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed && !point.Properties.IsRightButtonPressed)
            e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        BeamTool?.Cancel();
        positionPressArmed = false;
        CancelBayGesture();
        if (_digStroke) CancelTerrainStroke();
        _suppressLeftRelease = false;
        _leftDown = _middleDown = _rightDown = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        HandleWheel(e);
    }

    // A fixture dragged from the side panel keeps pointer capture on its image.
    internal void HandleWheel(PointerWheelEventArgs e)
    {
        var handler = TerrainDigEnabled ? null : ActiveInputHandler;
        if (handler != null && handler.OnWheel(ToEvent(e), (float)e.Delta.Y))
        {
            e.Handled = true;
            return;
        }
        _camera.Zoom((float)e.Delta.Y);
        RequestNextFrameRendering();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (legacyPositionPick != null)
        {
            if (e.Key == Key.Escape)
            {
                CancelLegacyPositionPick();
                e.Handled = true;
                return;
            }
            if (e.Key is Key.LeftAlt or Key.RightAlt) positionPressArmed = false;
        }
        if (e.Key == Key.Escape && bayGesture.HasValue)
        {
            CancelBayGesture();
            e.Handled = true;
            return;
        }
        var handler = ActiveInputHandler;
        if (handler != null && handler.OnKeyDown(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift) _shiftDown = true;
        if (IsMoveKey(e.Key) && _heldKeys.Add(e.Key)) StartMoveTimer();
        // Mark only the keys the viewport uses; every other key bubbles so the window's shortcuts
        // (F/G/L/X) can fire while the viewport has focus.
        if (e.Key is Key.LeftShift or Key.RightShift || IsMoveKey(e.Key)) e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftShift or Key.RightShift) _shiftDown = false;
        if (_heldKeys.Remove(e.Key) && _heldKeys.Count == 0) StopMoveTimer();
        if (e.Key is Key.LeftShift or Key.RightShift || IsMoveKey(e.Key)) e.Handled = true;
    }

    static bool IsMoveKey(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E;

    ViewportPointerEvent ToEvent(PointerEventArgs e, int clickCount = 0)
    {
        var props = e.GetCurrentPoint(this).Properties;
        var button = props.IsMiddleButtonPressed ? MouseButton.Middle
            : props.IsRightButtonPressed ? MouseButton.Right
            : MouseButton.Left;
        return new ViewportPointerEvent(e.GetPosition(this), button, e.KeyModifiers, clickCount);
    }

    void StartMoveTimer()
    {
        if (_moveTimer != null) return;
        _moveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _moveTimer.Tick += OnMoveTick;
        _moveTimer.Start();
    }

    void StopMoveTimer()
    {
        _moveTimer?.Stop();
        _moveTimer = null;
    }

    void ResetMovement()
    {
        positionPressArmed = false;
        CancelBayGesture();
        if (_digStroke) CancelTerrainStroke();
        _suppressLeftRelease = false;
        StopMoveTimer();
        _heldKeys.Clear();
        _shiftDown = false;
        _leftDown = _middleDown = _rightDown = false;
        _handlerGesture = false;
    }

    void OnMoveTick(object? sender, EventArgs e)
    {
        float multiplier = _shiftDown ? 3f : 1f;
        float forward = (Held(Key.W) ? 1f : 0f) - (Held(Key.S) ? 1f : 0f);
        float right = (Held(Key.D) ? 1f : 0f) - (Held(Key.A) ? 1f : 0f);
        float up = (Held(Key.E) ? 1f : 0f) - (Held(Key.Q) ? 1f : 0f);
        if (forward == 0f && right == 0f && up == 0f) return;
        _camera.Move(forward * multiplier, right * multiplier, up * multiplier, MoveIntervalSeconds);
        RequestNextFrameRendering();
    }

    bool Held(Key key) => _heldKeys.Contains(key);
}
