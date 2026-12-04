using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

/// <summary>Reusable child C3D renderer with native input and managed popup overlays.</summary>
public sealed partial class NativeViewerViewport : NativeControlHost
{
    public string? ViewerExecutable { get; set; }
    public string? GameRoot { get; set; }
    public string? StartupCommands { get; set; }
    public string? Model { get; set; }
    public string? Material { get; set; }
    public NativeViewerModelShaderProfile ModelShader { get; set; } = NativeViewerModelShaderProfile.Generic;
    public NativeViewerTerrainPreset Terrain { get; set; } = NativeViewerTerrainPreset.Flat;
    public NativeViewerWater? Water { get; set; }
    /// <summary>Initial camera mode, updated by the camera controls. PointOrbit orbits the clicked world point; CenterOrbit pans with A/D around a centred target. Ground uses mouse look and WASD at eye level. Camera input is active while hovering the scene.</summary>
    public NativeViewerCameraMode CameraMode { get; set; } = NativeViewerCameraMode.Free;
    /// <summary>Show a separate first-person editing action instead of Ground view. Set before attaching the viewport.</summary>
    public bool FirstPersonEditorControl { get; set; }
    bool firstPersonEditorAvailable=true;
    public bool FirstPersonEditorAvailable {
        get=>firstPersonEditorAvailable;
        set {if(firstPersonEditorAvailable==value)return;firstPersonEditorAvailable=value;refreshCameraControls?.Invoke();}
    }
    public string? ContentRoot { get; set; }
    public bool Trees { get; set; }
    public string? TreeCatalogue { get; set; }
    public bool Hidden { get; set; }
    public bool PreviewFog { get; set; }
    /// <summary>Include the reference T and X junctions when loading a road preview.</summary>
    public bool RoadJunctions { get; set; }
    public string? Road { get; set; }
    /// <summary>Original definition used to resolve assets when Road points to an unsaved preview copy.</summary>
    public string? RoadSourceDefinition { get; set; }
    public string RoadEra { get; set; } = "default";
    public float RoadLength { get; set; } = 250;
    public string? Rail { get; set; }
    /// <summary>Original rail definition used to resolve assets when Rail points to an unsaved preview copy.</summary>
    public string? RailSourceDefinition { get; set; }
    public string RailEra { get; set; } = "default";
    public float RailLength { get; set; } = 200;
    /// <summary>Auto uses the definition's authored form. An explicit ground, bridge or tunnel form must match the definition.</summary>
    public string RailForm { get; set; } = "auto";
    public string? Bridge { get; set; }
    /// <summary>Original bridge definition used to resolve assets when Bridge points to an unsaved preview copy.</summary>
    public string? BridgeSourceDefinition { get; set; }
    public string BridgeEra { get; set; } = "default";
    public float BridgeLength { get; set; } = 200;
    /// <summary>Requested deck height in metres; native loading clamps to the authored supported range.</summary>
    public float BridgeHeight { get; set; } = 6;
    public NativeViewerCameraStart? CameraStart { get; set; }
    public NativeViewerLighting Lighting { get; set; } = NativeViewerLighting.Day;
    /// <summary>Initial preview clock in decimal hours (0..24). Overrides Lighting when supplied.</summary>
    public float? TimeOfDay { get; set; }
    public float SelectedTimeOfDay => timeOfDay;
    public bool Interactive { get; set; }
    public bool Underground { get; set; }
    // Bindable at startup or while the viewport is running. Hiding a control does
    // not change its selected value or restart the native viewer.
    public static readonly StyledProperty<bool> LightControlProperty = AvaloniaProperty.Register<NativeViewerViewport, bool>(nameof(LightControl));
    public static readonly StyledProperty<bool> SeasonControlProperty = AvaloniaProperty.Register<NativeViewerViewport, bool>(nameof(SeasonControl));
    public static readonly StyledProperty<bool> EraControlProperty = AvaloniaProperty.Register<NativeViewerViewport, bool>(nameof(EraControl));
    public static readonly StyledProperty<bool> ResetViewControlProperty = AvaloniaProperty.Register<NativeViewerViewport, bool>(nameof(ResetViewControl));
    public bool LightControl { get => GetValue(LightControlProperty); set => SetValue(LightControlProperty, value); }
    public bool SeasonControl { get => GetValue(SeasonControlProperty); set => SetValue(SeasonControlProperty, value); }
    public bool EraControl { get => GetValue(EraControlProperty); set => SetValue(EraControlProperty, value); }
    public bool ResetViewControl { get => GetValue(ResetViewControlProperty); set => SetValue(ResetViewControlProperty, value); }
    /// <summary>Optional initial season. When omitted, retain the native/startup-command season.</summary>
    public NativeViewerSeason? Season { get; set; }
    public NativeViewerSeason SelectedSeason { get; private set; } = NativeViewerSeason.SummerFall;
    public NativeViewerEra? SelectedEra { get; private set; }
    public bool IsLoadingEra => pendingEraChanges != 0;
    public NativeViewerClient? Client { get; private set; }
    public event Action<NativeViewerClient>? Ready;
    public event Action<Exception>? Failed;
    public event Action<NativeViewerClick>? Clicked;
    public event Action<NativeViewerHover>? Hovered;
    public event Action<NativeViewerCameraMode>? CameraModeChanged;
    public event Action<NativeViewerSeason>? SeasonChanged;
    public event Action<NativeViewerEra>? EraChanged;
    CancellationTokenSource? lifetime;
    readonly DispatcherTimer resizeTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer daylightTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly DispatcherTimer controlTipTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    readonly Queue<NativeViewerControlTip> controlTipQueue = new();
    Popup? controlTipPopup;
    TextBlock? controlTipText;
    Popup? editHoverPopup;
    TextBlock? editHoverText;
    string? editHoverMessage;
    NativeViewerControlTip? currentControlTip;
    readonly List<Popup> overlays = [];
    readonly List<Control> overlayGroups = [];
    readonly Dictionary<NativeViewerEra, Button> eraButtons = [];
    readonly SemaphoreSlim eraChanges = new(1, 1);
    int pendingEraChanges;
    Control? eraChoices, eraLoadingPanel;
    LoadingWheel? eraLoadingSpinner;
    Window? overlayOwner;
    nint hostWindow;
    int generation, lastWidth, lastHeight;
    float timeOfDay = 12;
    bool sendingDaylight, changingEra, changingSeason;
    Action? refreshCameraControls;
    readonly SemaphoreSlim interactionChanges = new(1, 1);
    int interactionRevision;
    bool interactionsRequested = true, interactionEnabled = true;
    int groundControlInset, sentGroundControlInset = -1;
    double overlayScale;
    NativeViewerClient? groundInsetSender;
    bool groundInsetFailed;

    public NativeViewerViewport()
    {
        controlTipTimer.Tick += (_, _) => ShowNextControlTip();
        resizeTimer.Tick += async (_, _) => {
            resizeTimer.Stop();
            if (Client is not { } client) return;
            var (width, height) = PixelSize();
            SynchronizeChildWindow(width, height);
            if (width == lastWidth && height == lastHeight) return;
            try {
                await client.ResizeAsync(width, height, lifetime?.Token ?? default);
                if (ReferenceEquals(Client, client)) { lastWidth = width; lastHeight = height; }
            } catch (OperationCanceledException) { }
            catch (Exception error) { if (ReferenceEquals(Client, client)) Failed?.Invoke(error); }
        };
        daylightTimer.Tick += async (_, _) => {
            daylightTimer.Stop();
            if (Client is not { } client || sendingDaylight) return;
            var value = timeOfDay;
            sendingDaylight = true;
            try { await client.SetTimeOfDayAsync(value, lifetime?.Token ?? default); }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (ReferenceEquals(Client, client)) Failed?.Invoke(error); }
            finally { sendingDaylight = false; if (timeOfDay != value && Client is not null) daylightTimer.Start(); }
        };
        // NativeControlHost can resize its HWND during a DPI/layout pass without
        // changing the viewport's logical Bounds.
        LayoutUpdated += (_, _) => {
            if (Client is null) return;
            var (width, height) = PixelSize();
            if (width != lastWidth || height != lastHeight) resizeTimer.Start();
            if (width != lastWidth || height != lastHeight || overlayScale != (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) ||
                overlays.Any(popup => popup.IsOpen != (OverlayHostVisible && OverlayEnabled(popup.Child?.Name))) ||
                (controlTipPopup is { } tip && tip.IsOpen != (GuidanceHostVisible && interactionEnabled && currentControlTip.HasValue && !EditHoverVisible)) ||
                (editHoverPopup is { } hover && hover.IsOpen != EditHoverVisible))
                UpdateOverlayPlacement();
        };
    }

    (int Width, int Height) PixelSize()
    {
        if (hostWindow != 0 && GetClientRect(hostWindow, out var client) && client.Right > 1 && client.Bottom > 1)
            return (Math.Clamp(client.Right, 16, 8192), Math.Clamp(client.Bottom, 16, 8192));
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return (Math.Clamp((int)Math.Ceiling((Bounds.Width > 0 ? Bounds.Width : 800) * scale), 16, 8192),
            Math.Clamp((int)Math.Ceiling((Bounds.Height > 0 ? Bounds.Height : 600) * scale), 16, 8192));
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows() || parent.HandleDescriptor != "HWND")
            throw new PlatformNotSupportedException("Native C3D viewports require a Windows HWND (Windows or Wine/Proton).");
        const uint childStyle = 0x40000000 | 0x10000000 | 0x02000000 | 0x04000000;
        var hwnd = CreateWindowExW(0, "STATIC", "", childStyle, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        hostWindow = hwnd;
        timeOfDay = TimeOfDay ?? (Lighting == NativeViewerLighting.Night ? 0 : 12);
        SelectedEra = Enum.TryParse<NativeViewerEra>(Bridge is not null ? BridgeEra : Rail is not null ? RailEra : RoadEra, true, out var initialEra) && Enum.IsDefined(initialEra) ? initialEra : null;
        lifetime = new CancellationTokenSource();
        if (initialization.Task.IsCompleted) initialization = NewInitialization();
        var current = ++generation;
        var size = PixelSize();
        lastWidth = size.Width; lastHeight = size.Height;
        var token = lifetime.Token;
        Dispatcher.UIThread.Post(() => {
            if (current == generation && !token.IsCancellationRequested)
                _ = StartViewerAsync(hwnd, size.Width, size.Height, current, token);
        }, DispatcherPriority.Loaded);
        return new PlatformHandle(hwnd, "HWND");
    }

    async Task StartViewerAsync(nint hwnd, int width, int height, int current, CancellationToken token)
    {
        NativeViewerClient? client = null;
        bool initialized = false;
        try {
            if (string.IsNullOrWhiteSpace(GameRoot))
                throw new InvalidOperationException("The game installation path is missing. Configure the game installation before reopening the editor.");
            string helper = ViewerExecutable ?? NativeViewerLocator.Resolve(GameRoot);
            string initialRoadEra = RoadEra;
            string initialRailEra = RailEra;
            string initialBridgeEra = BridgeEra;
            var initialCameraMode = CameraMode;
            client = await NativeViewerClient.StartAsync(new(helper, GameRoot, ParentWindow: hwnd, Width: width, Height: height,
                StartupCommands: StartupCommands, Model: Model, Material: Material, CameraMode: initialCameraMode,
                Interactive: Interactive, Underground: Underground, CameraStart: CameraStart, Lighting: Lighting,
                Road: Road, RoadEra: initialRoadEra, RoadLength: RoadLength, ContentRoot: ContentRoot,
                Trees: Trees, TreeCatalogue: TreeCatalogue, Hidden: Hidden, TimeOfDay: TimeOfDay,
                ModelShader: ModelShader, Terrain: Terrain, Water: Water, RoadSourceDefinition: RoadSourceDefinition,
                PreviewFog: PreviewFog, RoadJunctions: RoadJunctions, Rail: Rail, RailSourceDefinition: RailSourceDefinition,
                RailEra: initialRailEra, RailLength: RailLength, RailForm: RailForm,
                Bridge: Bridge, BridgeSourceDefinition: BridgeSourceDefinition, BridgeEra: initialBridgeEra,
                BridgeLength: BridgeLength, BridgeHeight: BridgeHeight), token);
            if (current != generation || token.IsCancellationRequested) { await client.DisposeAsync(); return; }
            Client = client;
            sentGroundControlInset = -1;
            groundInsetFailed = false;
            var initialState = await client.GetStateAsync(token);
            if (current != generation || token.IsCancellationRequested) { await client.DisposeAsync(); return; }
            // Startup command files may override the supplied initial clock.
            if (initialState.TryGetProperty("timeOfDay", out var nativeTime)) timeOfDay = nativeTime.GetSingle();
            if (initialCameraMode != CameraMode) await client.SetCameraModeAsync(CameraMode, token);
            ApplyCameraMode(client.CameraMode);
            if (Season is { } season) {
                await client.SetSeasonAsync(season, token);
                SelectedSeason = season;
            } else if (initialState.TryGetProperty("season", out var nativeSeason)) {
                SelectedSeason = nativeSeason.GetString() switch {
                    "grow" => NativeViewerSeason.Spring, "winter" => NativeViewerSeason.Winter,
                    _ => NativeViewerSeason.SummerFall
                };
            }
            // A host can choose an era while the child is still initializing.
            if (Road is not null && initialRoadEra != RoadEra) await client.SetRoadEraAsync(RoadEra, token);
            if (Rail is not null && initialRailEra != RailEra) await client.SetRailEraAsync(RailEra, token);
            if (Bridge is not null && initialBridgeEra != BridgeEra) await client.SetBridgeEraAsync(BridgeEra, token);
            if (current != generation || token.IsCancellationRequested) { await client.DisposeAsync(); return; }
            if (!interactionsRequested) await SetInteractionEnabledAsync(false, token);
            if (current != generation || token.IsCancellationRequested) { await client.DisposeAsync(); return; }
            var currentSize = PixelSize();
            SynchronizeChildWindow(currentSize.Width, currentSize.Height);
            client.Clicked += click => {
                int interaction = Volatile.Read(ref interactionRevision);
                Dispatcher.UIThread.Post(() => {
                    if (current == generation && ReferenceEquals(Client, client) && interactionEnabled && interaction == interactionRevision)
                        Clicked?.Invoke(click);
                });
            };
            client.Hovered += hover => {
                int interaction = Volatile.Read(ref interactionRevision);
                Dispatcher.UIThread.Post(() => {
                    if (current == generation && ReferenceEquals(Client, client) && interactionEnabled && interaction == interactionRevision)
                        Hovered?.Invoke(hover);
                });
            };
            client.CameraModeChanged += _ => Dispatcher.UIThread.Post(() => {
                if (current != generation || !ReferenceEquals(Client, client)) return;
                ApplyCameraMode(client.CameraMode);
            });
            client.ControlTipRequested += tip => Dispatcher.UIThread.Post(() => {
                if (current == generation && ReferenceEquals(Client, client)) QueueControlTip(tip);
            });
            ApplyCameraMode(client.CameraMode);
            OpenOverlay();
            initialized = true;
            initialization.TrySetResult(null);
            Ready?.Invoke(client);
            resizeTimer.Start();
        } catch (OperationCanceledException) when (token.IsCancellationRequested) { if (client is not null) await client.DisposeAsync(); }
        catch (Exception error) {
            if (ReferenceEquals(Client, client)) { Client = null; CloseOverlay(); }
            if (client is not null) await StopViewerAsync(client);
            if (current == generation && !token.IsCancellationRequested) {
                if (initialized) Failed?.Invoke(error);
                else await HandleInitializationFailureAsync(error, current, token);
            }
        }
    }

    /// <summary>Applies a camera mode and then raises CameraModeChanged on the UI thread, including native Escape changes.</summary>
    public async Task SetCameraModeAsync(NativeViewerCameraMode mode, CancellationToken cancellationToken = default)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime?.Token ?? default);
        linked.Token.ThrowIfCancellationRequested();
        int current = generation;
        if (Client is not { } client) { ApplyCameraMode(mode); return; }
        await client.SetCameraModeAsync(mode, linked.Token);
        if (current == generation && ReferenceEquals(Client, client)) ApplyCameraMode(client.CameraMode);
    }

    void ApplyCameraMode(NativeViewerCameraMode mode)
    {
        if (CameraMode == mode) return;
        CameraMode = mode;
        ClearControlTips();
        SetEditHoverText(null);
        refreshCameraControls?.Invoke();
        CameraModeChanged?.Invoke(mode);
    }

    /// <summary>Suspends native camera input and picking while a host loads content or shows an editor dialog.</summary>
    public async Task SetInteractionEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        Dispatcher.UIThread.VerifyAccess();
        cancellationToken.ThrowIfCancellationRequested();
        int revision = ++interactionRevision;
        interactionsRequested = enabled;
        interactionEnabled = false;
        ClearControlTips();
        SetEditHoverText(null);
        refreshCameraControls?.Invoke();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime?.Token ?? default);
        await interactionChanges.WaitAsync(linked.Token);
        try {
            int current = generation;
            if (Client is { } client) {
                if (!enabled) await client.SetInputSuspendedAsync(true, linked.Token);
                await client.SetInteractiveAsync(enabled && Interactive, linked.Token);
                if (enabled) await client.SetInputSuspendedAsync(false, linked.Token);
                if (current != generation || !ReferenceEquals(Client, client)) return;
            }
            if (revision == interactionRevision) interactionEnabled = enabled;
        } finally {
            interactionChanges.Release();
            refreshCameraControls?.Invoke();
        }
    }

    /// <summary>Shows the host-resolved edit target in the viewport's owned, input-transparent glass overlay.</summary>
    public void SetEditHoverText(string? text)
    {
        Dispatcher.UIThread.VerifyAccess();
        editHoverMessage = string.IsNullOrWhiteSpace(text) ? null : text;
        if (editHoverText is not null) editHoverText.Text = editHoverMessage ?? "";
        UpdateControlTipPlacement();
        UpdateEditHoverPlacement();
    }

    /// <summary>Updates the road and era controls, including default, without raising the user-only EraChanged event. Call on the UI thread.</summary>
    public Task SetRoadEraAsync(string era, CancellationToken cancellationToken = default) =>
        SetDefinitionEraAsync(era, PreviewDefinitionKind.Road, cancellationToken);

    /// <summary>Updates the rail and era controls, including default, without raising the user-only EraChanged event. Call on the UI thread.</summary>
    public Task SetRailEraAsync(string era, CancellationToken cancellationToken = default) =>
        SetDefinitionEraAsync(era, PreviewDefinitionKind.Rail, cancellationToken);

    /// <summary>Updates the bridge and era controls, including default, without raising the user-only EraChanged event. Call on the UI thread.</summary>
    public Task SetBridgeEraAsync(string era, CancellationToken cancellationToken = default) =>
        SetDefinitionEraAsync(era, PreviewDefinitionKind.Bridge, cancellationToken);

    enum PreviewDefinitionKind { Road, Rail, Bridge }
    PreviewDefinitionKind ActiveDefinitionKind => Bridge is not null ? PreviewDefinitionKind.Bridge : Rail is not null ? PreviewDefinitionKind.Rail : PreviewDefinitionKind.Road;

    async Task SetDefinitionEraAsync(string era, PreviewDefinitionKind kind, CancellationToken cancellationToken)
    {
        Dispatcher.UIThread.VerifyAccess();
        ArgumentNullException.ThrowIfNull(era);
        string value = era.Trim().ToLowerInvariant();
        if (value is not ("default" or "old" or "mid" or "late"))
            throw new ArgumentException("Preview era must be default, old, mid, or late.", nameof(era));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime?.Token ?? default);
        bool entered = false;
        pendingEraChanges++;
        UpdateEraLoading();
        try {
            await eraChanges.WaitAsync(linked.Token);
            entered = true;
            int current = generation;
            var client = Client;
            var definition = kind switch { PreviewDefinitionKind.Bridge => Bridge, PreviewDefinitionKind.Rail => Rail, _ => Road };
            var selected = kind switch { PreviewDefinitionKind.Bridge => BridgeEra, PreviewDefinitionKind.Rail => RailEra, _ => RoadEra };
            if (client is not null && definition is not null && !selected.Equals(value, StringComparison.OrdinalIgnoreCase)) {
                if (kind == PreviewDefinitionKind.Bridge) await client.SetBridgeEraAsync(value, linked.Token);
                else if (kind == PreviewDefinitionKind.Rail) await client.SetRailEraAsync(value, linked.Token);
                else await client.SetRoadEraAsync(value, linked.Token);
                if (current != generation || !ReferenceEquals(Client, client)) return;
            }
            ApplySelectedEra(value, kind);
        } finally {
            if (entered) eraChanges.Release();
            pendingEraChanges--;
            UpdateEraLoading();
        }
    }

    void UpdateEraLoading()
    {
        if (eraChoices is not null) {
            // Keep its measured size so the four overlay groups do not jump.
            eraChoices.Opacity = IsLoadingEra ? 0 : 1;
            eraChoices.IsHitTestVisible = !IsLoadingEra;
        }
        if (eraLoadingPanel is not null) eraLoadingPanel.IsVisible = IsLoadingEra;
        eraLoadingSpinner?.SetRunning(IsLoadingEra);
        foreach (var button in eraButtons.Values) button.IsEnabled = !IsLoadingEra && !changingEra;
    }

    void ApplySelectedEra(string era, PreviewDefinitionKind kind)
    {
        if (kind == PreviewDefinitionKind.Bridge) BridgeEra = era;
        else if (kind == PreviewDefinitionKind.Rail) RailEra = era;
        else RoadEra = era;
        SelectedEra = Enum.TryParse<NativeViewerEra>(era, true, out var selected) && Enum.IsDefined(selected) ? selected : null;
        foreach (var pair in eraButtons) pair.Value.Classes.Set("selected", pair.Key == SelectedEra);
    }

    void OpenOverlay()
    {
        if (overlays.Count != 0) return;
        var groups = (WrapPanel)CreateOverlayContent();
        groups.Children.Clear();
        // Separate popup HWNDs avoid NativeControlHost airspace and leave the gaps
        // between controls as genuine scene input, rather than one invisible bar.
        foreach (var group in overlayGroups) {
            var popup = new Popup { PlacementTarget = this, Placement = PlacementMode.AnchorAndGravity,
                PlacementAnchor = PopupAnchor.Bottom, PlacementGravity = PopupGravity.Top,
                ShouldUseOverlayLayer = false, IsLightDismissEnabled = false, WindowManagerAddShadowHint = false,
                Topmost = false, TakesFocusFromNativeControl = false,
                Child = group };
            popup.Opened += (_, _) => {
                if (TopLevel.GetTopLevel(group) is { } root) {
                    root.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
                    root.Background = Brushes.Transparent;
                    if (root.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle)
                        PositionOverlayAboveOwner(handle.Handle);
                }
            };
            overlays.Add(popup);
            LogicalChildren.Add(popup);
        }
        controlTipText = new TextBlock { Name = "CameraControlTipText", FontSize = 12,
            FontWeight = FontWeight.SemiBold, Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var tipGlass = GlassPanel("CameraControlTip", controlTipText);
        controlTipPopup = CreateGuidancePopup(tipGlass);
        editHoverText = new TextBlock { Name = "EditHoverText", FontSize = 12,
            FontWeight = FontWeight.SemiBold, Foreground = Brushes.White,
            Text = editHoverMessage ?? "", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        editHoverPopup = CreateGuidancePopup(GlassPanel("EditHoverHint", editHoverText));
        overlayOwner = TopLevel.GetTopLevel(this) as Window;
        if (overlayOwner is not null) {
            overlayOwner.PropertyChanged += OverlayOwnerPropertyChanged;
            overlayOwner.Activated += OverlayOwnerActivationChanged;
            overlayOwner.Deactivated += OverlayOwnerActivationChanged;
        }
        UpdateOverlayPlacement();
    }

    Popup CreateGuidancePopup(Control glass)
    {
        glass.IsHitTestVisible = false;
        glass.ClipToBounds = true;
        var popup = new Popup { PlacementTarget = this, Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.Top, PlacementGravity = PopupGravity.Bottom,
            ShouldUseOverlayLayer = false, IsLightDismissEnabled = false, WindowManagerAddShadowHint = false,
            Topmost = false, TakesFocusFromNativeControl = false, IsHitTestVisible = false, Child = glass };
        popup.Opened += (_, _) => {
            if (TopLevel.GetTopLevel(glass) is { } root) {
                root.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
                root.Background = Brushes.Transparent;
                if (root.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle) {
                    // Guidance never takes focus or handles mouse input.
                    SetWindowLongPtrW(handle.Handle, -20, new nint(GetWindowLongPtrW(handle.Handle, -20).ToInt64() | 0x20 | 0x08000000));
                    PositionOverlayAboveOwner(handle.Handle);
                }
            }
        };
        LogicalChildren.Add(popup);
        return popup;
    }

    static Border GlassPanel(string name, Control content) => new() {
        Name = name, Child = content, Margin = new Thickness(4),
        Padding = new Thickness(9, 6), CornerRadius = new CornerRadius(10),
        BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(165, 236, 239, 242)),
        Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), BoxShadow = BoxShadows.Parse("0 2 5 0 #500D1013"),
        Cursor = new Cursor(StandardCursorType.Arrow)
    };

    void QueueControlTip(NativeViewerControlTip tip)
    {
        bool appropriate = tip switch {
            NativeViewerControlTip.Ground => CameraMode == NativeViewerCameraMode.Ground,
            NativeViewerControlTip.FirstPersonEditor => CameraMode == NativeViewerCameraMode.FirstPersonEditor,
            NativeViewerControlTip.Slide => CameraMode == NativeViewerCameraMode.CenterOrbit,
            _ => CameraMode is NativeViewerCameraMode.CenterOrbit or NativeViewerCameraMode.PointOrbit
        };
        if (!appropriate || !interactionEnabled || controlTipPopup is null) return;
        if (tip is NativeViewerControlTip.Ground or NativeViewerControlTip.FirstPersonEditor) ClearControlTips();
        if (currentControlTip == tip || controlTipQueue.Contains(tip)) return;
        controlTipQueue.Enqueue(tip);
        if (currentControlTip is null) ShowNextControlTip();
    }

    void ShowNextControlTip()
    {
        controlTipTimer.Stop();
        currentControlTip = controlTipQueue.Count == 0 ? null : controlTipQueue.Dequeue();
        if (controlTipText is not null) controlTipText.Text = currentControlTip switch {
            NativeViewerControlTip.Orbit => "Scroll wheel to zoom in, click and move to orbit",
            NativeViewerControlTip.Slide => "Use A and D to slide the camera sideways",
            NativeViewerControlTip.Ground => "Mouse to look, WASD to walk, press Exit view to stop",
            NativeViewerControlTip.FirstPersonEditor => FirstPersonEditorTip,
            _ => ""
        };
        UpdateControlTipPlacement();
        if (currentControlTip.HasValue) controlTipTimer.Start();
    }

    void ClearControlTips()
    {
        controlTipQueue.Clear(); controlTipTimer.Stop(); currentControlTip = null;
        if (controlTipPopup is not null) controlTipPopup.IsOpen = false;
    }

    void UpdateControlTipPlacement()
    {
        if (controlTipPopup?.Child is not { } child) return;
        if (!currentControlTip.HasValue || !GuidanceHostVisible || !interactionEnabled || EditHoverVisible) { controlTipPopup.IsOpen = false; return; }
        double available = Math.Max(1, Bounds.Width - 24);
        child.MaxWidth = available;
        child.Measure(new Size(available, double.PositiveInfinity));
        var size = child.DesiredSize;
        controlTipPopup.PlacementRect = new Rect(Math.Max(0, (Bounds.Width - size.Width) / 2), 8, Math.Max(1, size.Width), 1);
        controlTipPopup.IsOpen = true;
    }

    const string FirstPersonEditorTip = "W/S to walk, A/D to turn, middle-drag to look. Click an object or lane marker to edit; Exit editor to finish.";

    bool EditHoverVisible => editHoverMessage is not null && interactionEnabled &&
        CameraMode == NativeViewerCameraMode.FirstPersonEditor && GuidanceHostVisible;

    void UpdateEditHoverPlacement()
    {
        if (editHoverPopup?.Child is not { } child) return;
        if (!EditHoverVisible) { editHoverPopup.IsOpen = false; return; }
        double available = Math.Max(1, Bounds.Width - 24);
        child.MaxWidth = available;
        child.MaxHeight = Math.Max(1, Bounds.Height - 24);
        child.Measure(new Size(available, child.MaxHeight));
        var size = child.DesiredSize;
        editHoverPopup.PlacementRect = new Rect(Math.Max(0, (Bounds.Width - size.Width) / 2), 8, Math.Max(1, size.Width), 1);
        editHoverPopup.IsOpen = true;
    }

    Control CreateOverlayContent()
    {
        overlayGroups.Clear();
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Controls.Documents.TextElement.SetForeground(panel, Brushes.White);
        Button OverlayButton(string name, string label) => new() {
            Name = name, Content = label, Foreground = Brushes.White,
            Classes = { "viewer-glass-button" },
            Padding = new Thickness(9, 5), Margin = new Thickness(1), FontSize = 12,
            FontWeight = FontWeight.SemiBold, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand), MinHeight = 32
        };
        static StackPanel Group(string label) {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            group.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.Medium, Opacity = .85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            return group;
        }
        void AddGroup(string name, Control content) {
            var glass = GlassPanel(name, content);
            glass.IsVisible = OverlayEnabled(name);
            Avalonia.Controls.Documents.TextElement.SetForeground(glass, Brushes.White);
            glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button")) {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, new SolidColorBrush(Color.FromArgb(28, 242, 244, 246))),
                    new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(55, 240, 243, 246))) }
            });
            glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button").Class("selected")) {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, GlassBrush(true)),
                    new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(220, 224, 232, 240))) }
            });
            // Style the Fluent template's presenter for the pointer states too.
            foreach (var (pseudoClass, alpha) in new[] { (":pointerover", (byte)90), (":pressed", (byte)135) })
                glass.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-glass-button").Class(pseudoClass)
                    .Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter")) {
                    Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromArgb(alpha, 210, 219, 228))),
                        new Setter(Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(220, 234, 240, 246))) }
                });
            overlayGroups.Add(glass); panel.Children.Add(glass);
        }
        {
            var row = Group("Time");
            row.MinHeight = 34; // Match the button rows, including their margins.
            var clock = new TextBlock { Name = "TimeOfDayLabel", Text = FormatTime(timeOfDay), Width = 38,
                FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Name = "DaylightSlider", Minimum = 0, Maximum = 24, Value = timeOfDay, Width = 140,
                Height = 32, MinHeight = 0, Margin = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(210, 218, 227)),
                Background = new SolidColorBrush(Color.FromArgb(150, 30, 34, 39)),
                TickFrequency = .25, IsSnapToTickEnabled = true, SmallChange = .25, LargeChange = 1,
                VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Arrow) };
            slider.Resources["SliderPreContentMargin"] = new GridLength(6);
            slider.Resources["SliderPostContentMargin"] = new GridLength(6);
            slider.Resources["SliderThumbBackground"] = new SolidColorBrush(Color.FromRgb(233, 238, 242));
            slider.Resources["SliderThumbBackgroundPointerOver"] = Brushes.White;
            slider.Resources["SliderThumbBackgroundPressed"] = new SolidColorBrush(Color.FromRgb(188, 200, 212));
            ToolTip.SetTip(slider, "Time of day — move the sun (00:00–24:00)");
            slider.ValueChanged += (_, _) => {
                timeOfDay = (float)slider.Value; clock.Text = FormatTime(timeOfDay);
                daylightTimer.Stop(); daylightTimer.Start();
            };
            row.Children.Add(slider);
            row.Children.Add(clock);
            AddGroup("LightOverlay", row);
        }
        {
            var seasons = Group("Season");
            var buttons = new Dictionary<NativeViewerSeason, Button>();
            foreach (var item in new[] { (NativeViewerSeason.Spring, "♧ Grow", "Spring / grow"),
                (NativeViewerSeason.SummerFall, "☀ Harvest", "Summer–fall / harvest"), (NativeViewerSeason.Winter, "❄ Winter", "Winter") }) {
                var button = OverlayButton("Season" + item.Item1, item.Item2);
                ToolTip.SetTip(button, item.Item3);
                buttons.Add(item.Item1, button);
                void Refresh() { foreach (var pair in buttons) pair.Value.Classes.Set("selected", pair.Key == SelectedSeason); }
                button.Click += async (_, _) => {
                    if (changingSeason) return;
                    var current = generation; var client = Client;
                    changingSeason = true;
                    foreach (var entry in buttons.Values) entry.IsEnabled = false;
                    try {
                        if (client is not null) await client.SetSeasonAsync(item.Item1, lifetime?.Token ?? default);
                        if (current != generation || !ReferenceEquals(Client, client)) return;
                        Season = SelectedSeason = item.Item1; Refresh(); SeasonChanged?.Invoke(SelectedSeason);
                    } catch (OperationCanceledException) { }
                    catch (Exception error) { if (current == generation) Failed?.Invoke(error); }
                    finally { changingSeason = false; foreach (var entry in buttons.Values) entry.IsEnabled = true; }
                };
                seasons.Children.Add(button);
                Refresh();
            }
            AddGroup("SeasonOverlay", seasons);
        }
        {
            var eras = Group("Era");
            var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            eraChoices = choices;
            eraLoadingSpinner = new LoadingWheel { Name = "EraLoadingSpinner", Width = 20, Height = 20 };
            eraLoadingPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsVisible = IsLoadingEra, IsHitTestVisible = false,
                Children = { eraLoadingSpinner, new TextBlock { Name = "EraLoadingLabel", Text = "Loading era…",
                    FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center } } };
            var content = new Grid();content.Children.Add(choices);content.Children.Add(eraLoadingPanel);eras.Children.Add(content);
            eraButtons.Clear();
            var buttons = eraButtons;
            foreach (var era in Enum.GetValues<NativeViewerEra>()) {
                var button = OverlayButton("Era" + era, era.ToString());
                buttons.Add(era, button);
                void Refresh() { foreach (var pair in buttons) pair.Value.Classes.Set("selected", pair.Key == SelectedEra); }
                button.Click += async (_, _) => {
                    if (changingEra) return;
                    var current = generation; var client = Client;
                    changingEra = true;
                    foreach (var entry in buttons.Values) entry.IsEnabled = false;
                    try {
                        if (Bridge is not null) {
                            if (client is null) return;
                            await SetBridgeEraAsync(era.ToString(), lifetime?.Token ?? default);
                        } else if (Rail is not null) {
                            if (client is null) return;
                            await SetRailEraAsync(era.ToString(), lifetime?.Token ?? default);
                        } else if (Road is not null) {
                            if (client is null) return;
                            await SetRoadEraAsync(era.ToString(), lifetime?.Token ?? default);
                        }
                        if (current != generation || !ReferenceEquals(Client, client)) return;
                        ApplySelectedEra(era.ToString().ToLowerInvariant(), ActiveDefinitionKind); EraChanged?.Invoke(era);
                    } catch (OperationCanceledException) { }
                    catch (Exception error) { if (current == generation) Failed?.Invoke(error); }
                    finally { changingEra = false; UpdateEraLoading(); }
                };
                choices.Children.Add(button); Refresh();
            }
            AddGroup("EraOverlay", eras);
            UpdateEraLoading();
        }
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            var reset = OverlayButton("ResetView", "↺ Reset view");
            var modeButtons = new Dictionary<NativeViewerCameraMode, Button>();
            var editorCaption = new TextBlock { Text = "First person editor", Foreground = Brushes.White,
                FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            bool changingCamera = false;
            void RefreshCameraButtons() {
                reset.IsEnabled = !changingCamera && interactionEnabled;
                foreach (var pair in modeButtons) {
                    bool exitEditor = CameraMode == NativeViewerCameraMode.FirstPersonEditor &&
                        pair.Key is NativeViewerCameraMode.CenterOrbit or NativeViewerCameraMode.FirstPersonEditor;
                    pair.Value.IsEnabled = !changingCamera && (interactionEnabled || exitEditor) &&
                        (pair.Key != NativeViewerCameraMode.FirstPersonEditor || FirstPersonEditorAvailable || exitEditor);
                    pair.Value.Classes.Set("selected", pair.Key == CameraMode && pair.Key != NativeViewerCameraMode.FirstPersonEditor);
                    if (pair.Key == NativeViewerCameraMode.Ground)
                        pair.Value.Content = CameraMode == NativeViewerCameraMode.Ground ? "Exit view" : "Ground view";
                    else if (pair.Key == NativeViewerCameraMode.FirstPersonEditor) {
                        bool editing = CameraMode == NativeViewerCameraMode.FirstPersonEditor;
                        pair.Value.Classes.Set("editing", editing);
                        editorCaption.Text = editing ? "Exit editor" : "First person editor";
                        ToolTip.SetTip(pair.Value,!editing&&!FirstPersonEditorAvailable?"Add a lane and wait for the bridge preview to load before entering the editor.":FirstPersonEditorTip);
                        ToolTip.SetShowOnDisabled(pair.Value,true);
                    }
                }
                UpdateOverlayPlacement();
            }
            refreshCameraControls = RefreshCameraButtons;
            reset.Click += async (_, _) => {
                if (changingCamera || Client is not { } client) return;
                var current = generation;
                changingCamera = true; RefreshCameraButtons();
                try { await client.ResetViewAsync(lifetime?.Token ?? default); }
                catch (OperationCanceledException) { }
                catch (Exception error) { if (current == generation && ReferenceEquals(Client, client)) Failed?.Invoke(error); }
                finally { changingCamera = false; RefreshCameraButtons(); }
            };
            row.Children.Add(reset);
            foreach (var item in new[] {
                (NativeViewerCameraMode.CenterOrbit, "Orbit", "Hover the scene: A/D pans, drag rotates and the wheel zooms. Zoom in for more panning room; the main road stays in view."),
                FirstPersonEditorControl ? (NativeViewerCameraMode.FirstPersonEditor, "First person editor", FirstPersonEditorTip) :
                    (NativeViewerCameraMode.Ground, "Ground view", "Ground view — WASD walks while the pointer is over the scene; the lower control strip pauses mouse look. Esc or Exit view returns to Orbit. The cursor stays free.") }) {
                bool editorAction = item.Item1 == NativeViewerCameraMode.FirstPersonEditor;
                var button = editorAction ? CreateEditorActionButton(editorCaption) : OverlayButton("Camera" + item.Item1, item.Item2);
                ToolTip.SetTip(button, item.Item3);
                modeButtons.Add(item.Item1, button);
                button.Click += async (_, _) => {
                    var mode = (item.Item1 is NativeViewerCameraMode.Ground or NativeViewerCameraMode.FirstPersonEditor) && CameraMode == item.Item1
                        ? NativeViewerCameraMode.CenterOrbit : item.Item1;
                    if (changingCamera || CameraMode == mode || Client is not { } client) return;
                    var current = generation;
                    changingCamera = true; RefreshCameraButtons();
                    try {
                        await SetCameraModeAsync(mode, lifetime?.Token ?? default);
                    } catch (OperationCanceledException) { }
                    catch (Exception error) { if (current == generation && ReferenceEquals(Client, client)) Failed?.Invoke(error); }
                    finally { changingCamera = false; RefreshCameraButtons(); }
                };
                if (editorAction) {
                    overlayGroups.Add(button);
                    panel.Children.Add(button);
                } else row.Children.Add(button);
            }
            RefreshCameraButtons();
            AddGroup("ResetOverlay", row);
        }
        return panel;
    }

    static Button CreateEditorActionButton(TextBlock caption)
    {
        var button = new Button {
            Name = "EditorActionOverlay", Classes = { "viewer-editor-action" },
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
                Children = {
                    new TextBlock { Text = "☭", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 36,
                        Foreground = Brush.Parse("#FFD65C"), VerticalAlignment = VerticalAlignment.Center },
                    caption
                } },
            MinHeight = 44, MinWidth = 220, Padding = new Thickness(16, 7),
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        foreach (var editing in new[] { false, true }) {
            string background = editing ? "#B83232" : "#0078D4";
            string border = editing ? "#F07B7B" : "#66B9F6";
            Selector ActionSelector(Selector? s) {
                var selector = s.OfType<Button>().Class("viewer-editor-action");
                return editing ? selector.Class("editing") : selector;
            }
            button.Styles.Add(new Style(ActionSelector) {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, Brush.Parse(background)),
                    new Setter(TemplatedControl.BorderBrushProperty, Brush.Parse(border)),
                    new Setter(TemplatedControl.ForegroundProperty, Brushes.White) }
            });
            foreach (var (state, color) in new[] {
                (":pointerover", editing ? "#D84040" : "#168DE8"),
                (":pressed", editing ? "#912626" : "#005A9E") })
                button.Styles.Add(new Style(s => ActionSelector(s).Class(state).Template()
                    .OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter")) {
                    Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Brush.Parse(color)),
                        new Setter(Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty, Brush.Parse(border)) }
                });
        }
        button.Styles.Add(new Style(s => s.OfType<Button>().Class("viewer-editor-action").Class(":disabled")) {
            Setters = { new Setter(OpacityProperty, .55) }
        });
        return button;
    }

    static LinearGradientBrush GlassBrush(bool selected) => new() {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = selected
            ? new GradientStops { new(Color.FromArgb(185, 224, 230, 236), 0), new(Color.FromArgb(175, 130, 141, 152), .48), new(Color.FromArgb(205, 72, 83, 94), 1) }
            : new GradientStops { new(Color.FromArgb(155, 226, 229, 232), 0), new(Color.FromArgb(100, 145, 150, 156), .48), new(Color.FromArgb(155, 65, 70, 76), .5), new(Color.FromArgb(180, 48, 53, 59), 1) }
    };

    static string FormatTime(float hour) {
        var minutes = (int)Math.Round(hour * 60);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    bool OverlayEnabled(string? name) => name switch {
        "LightOverlay" => LightControl, "SeasonOverlay" => SeasonControl,
        "EraOverlay" => EraControl, "ResetOverlay" => ResetViewControl,
        "EditorActionOverlay" => FirstPersonEditorControl, _ => false
    };

    bool OverlayHostVisible => IsEffectivelyVisible &&
        (overlayOwner is null || (overlayOwner.IsVisible && overlayOwner.WindowState != WindowState.Minimized));
    bool GuidanceHostVisible => OverlayHostVisible && (overlayOwner is null || overlayOwner.IsActive);

    void PositionOverlayAboveOwner(nint popupHandle)
    {
        const uint keepBoundsAndFocus = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        // PopupImpl creates WS_EX_TOPMOST even when Popup.Topmost is false.
        // Demotion alone puts it above every normal window, including applications
        // covering our inactive owner. Inserting behind a normal window both
        // demotes and places it correctly in a single operation.
        var ownerHandle = GetWindow(popupHandle, 4); // GW_OWNER: actual popup owner
        var panelHandles = overlays.Where(popup => popup.IsOpen && popup.Child is not null)
            .Select(popup => TopLevel.GetTopLevel(popup.Child!)?.TryGetPlatformHandle()?.Handle ?? 0).ToHashSet();
        if (controlTipPopup is { IsOpen: true, Child: { } tip })
            panelHandles.Add(TopLevel.GetTopLevel(tip)?.TryGetPlatformHandle()?.Handle ?? 0);
        if (editHoverPopup is { IsOpen: true, Child: { } hover })
            panelHandles.Add(TopLevel.GetTopLevel(hover)?.TryGetPlatformHandle()?.Handle ?? 0);
        panelHandles.Add(popupHandle);
        var anchor = ownerHandle != 0 ? GetWindow(ownerHandle, 3) : 0; // GW_HWNDPREV
        while (anchor != 0 && panelHandles.Contains(anchor)) anchor = GetWindow(anchor, 3);
        // If the owner is the highest ordinary window, use the top of that band.
        // Inserting behind the owner itself would put the panel underneath it.
        if (anchor == 0 || (GetWindowLongPtrW(anchor, -20).ToInt64() & 8) != 0) anchor = new nint(-2);
        SetWindowPos(popupHandle, anchor, 0, 0, 0, 0, keepBoundsAndFocus);
    }

    void UpdateOverlayPlacement()
    {
        UpdateControlTipPlacement();
        UpdateEditHoverPlacement();
        overlayScale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        foreach (var group in overlayGroups) group.IsVisible = OverlayEnabled(group.Name);
        if (overlays.Count == 0) { QueueGroundControlInset(0); return; }
        const double inset = 8, gap = 2;
        var available = Math.Max(1, Bounds.Width - inset * 2);
        var rows = new List<List<Popup>>();
        var row = new List<Popup>(); double rowWidth = 0;
        foreach (var popup in overlays) {
            if (popup.Child is not { } child || !OverlayEnabled(child.Name)) { popup.IsOpen = false; continue; }
            child.MaxWidth = available;
            child.Measure(new Size(available, double.PositiveInfinity));
            var width = child.DesiredSize.Width;
            if (child.Name == "EditorActionOverlay") {
                // Keep the editing action independent of the bottom settings row.
                popup.PlacementRect = new Rect(Math.Max(inset, Bounds.Width - inset - width), inset,
                    Math.Max(1, width), Math.Max(1, child.DesiredSize.Height));
                popup.IsOpen = OverlayHostVisible;
                continue;
            }
            if (row.Count != 0 && rowWidth + gap + width > available) {
                rows.Add(row); row = []; rowWidth = 0;
            }
            rowWidth += (row.Count == 0 ? 0 : gap) + width;
            row.Add(popup);
        }
        if (row.Count != 0) rows.Add(row);
        var totalHeight = rows.Sum(items => items.Max(popup => popup.Child!.DesiredSize.Height)) + Math.Max(0, rows.Count - 1) * gap;
        var top = Math.Max(inset, Bounds.Height - inset - totalHeight);
        // Reserve the complete bottom band, including the open gaps between
        // popup HWNDs, so the pointer can reach every control without turning.
        var controlBand = rows.Count != 0 && OverlayHostVisible ? Math.Max(0, Bounds.Height - Math.Max(0, top - inset)) : 0;
        QueueGroundControlInset((int)Math.Clamp(Math.Ceiling(controlBand * overlayScale), 0, 8192));
        foreach (var items in rows) {
            var width = items.Sum(popup => popup.Child!.DesiredSize.Width);
            var height = items.Max(popup => popup.Child!.DesiredSize.Height);
            var rowGap = items.Count > 1 ? Math.Max(gap, (available - width) / (items.Count - 1)) : 0;
            var left = items.Count > 1 || items[0].Child!.Name == "LightOverlay" ? inset
                : items[0].Child!.Name == "ResetOverlay" ? Bounds.Width - inset - width
                : (Bounds.Width - width) / 2;
            left = Math.Max(inset, left);
            foreach (var popup in items) {
                var size = popup.Child!.DesiredSize;
                // A nonempty rectangle is required: Avalonia intersects it with
                // the viewport before translating the bottom anchor to screen space.
                popup.PlacementRect = new Rect(left, inset, Math.Max(1, size.Width), Math.Max(1, top + height - inset));
                left += size.Width + rowGap;
                popup.IsOpen = OverlayHostVisible;
            }
            top += height + gap;
        }
    }

    void QueueGroundControlInset(int inset)
    {
        groundControlInset = inset;
        if (Client is not { } client || groundInsetFailed || ReferenceEquals(groundInsetSender, client) || sentGroundControlInset == inset) return;
        groundInsetSender = client;
        _ = SendGroundControlInsetAsync(client, generation, lifetime?.Token ?? default);
    }

    async Task SendGroundControlInsetAsync(NativeViewerClient client, int current, CancellationToken token)
    {
        try {
            while (current == generation && ReferenceEquals(Client, client) && !token.IsCancellationRequested &&
                sentGroundControlInset != groundControlInset) {
                var value = groundControlInset;
                await client.SetGroundControlInsetAsync(value, token);
                if (current != generation || !ReferenceEquals(Client, client)) return;
                sentGroundControlInset = value;
            }
        } catch (OperationCanceledException) { }
        catch (Exception error) {
            if (current == generation && ReferenceEquals(Client, client)) { groundInsetFailed = true; Failed?.Invoke(error); }
        } finally {
            if (ReferenceEquals(groundInsetSender, client)) groundInsetSender = null;
        }
    }
    void OverlayOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change) {
        if (change.Property == Window.WindowStateProperty || change.Property == IsVisibleProperty)
            UpdateOverlayPlacement();
    }

    void OverlayOwnerActivationChanged(object? sender, EventArgs e) => UpdateOverlayPlacement();

    void CloseOverlay()
    {
        ClearControlTips();
        if (controlTipPopup is not null) LogicalChildren.Remove(controlTipPopup);
        controlTipPopup = null; controlTipText = null;
        if (editHoverPopup is not null) { editHoverPopup.IsOpen = false; LogicalChildren.Remove(editHoverPopup); }
        editHoverPopup = null; editHoverText = null; editHoverMessage = null;
        daylightTimer.Stop();
        eraLoadingSpinner?.SetRunning(false);
        if (overlayOwner is not null) {
            overlayOwner.PropertyChanged -= OverlayOwnerPropertyChanged;
            overlayOwner.Activated -= OverlayOwnerActivationChanged;
            overlayOwner.Deactivated -= OverlayOwnerActivationChanged;
            overlayOwner = null;
        }
        foreach (var popup in overlays) {
            popup.IsOpen = false;
            LogicalChildren.Remove(popup);
        }
        overlays.Clear(); overlayGroups.Clear(); eraButtons.Clear();
        QueueGroundControlInset(0);
        refreshCameraControls = null;
        eraChoices = eraLoadingPanel = null; eraLoadingSpinner = null;
    }

    // No circular progress control exists in this Avalonia control set. Animate
    // a small ring on the managed UI thread while C3D loads in its own process.
    sealed class LoadingWheel : Control
    {
        readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(70) };
        int step;
        bool running;
        public LoadingWheel() { timer.Tick += (_, _) => { step = (step + 1) % 12; InvalidateVisual(); }; }
        public void SetRunning(bool value) { running = value; if (running) timer.Start(); else timer.Stop(); }
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (running) timer.Start(); }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { timer.Stop(); base.OnDetachedFromVisualTree(e); }
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
            double radius = Math.Max(0, Math.Min(Bounds.Width, Bounds.Height) / 2 - 2);
            for (int i = 0; i < 12; i++) {
                double angle = (i + step) * Math.PI / 6;
                var brush = new SolidColorBrush(Color.FromArgb((byte)(45 + i * 19), 245, 247, 249));
                context.DrawEllipse(brush, null, new Point(centre.X + Math.Cos(angle) * radius, centre.Y + Math.Sin(angle) * radius), 1.6, 1.6);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty) {
            UpdateOverlayPlacement();
            if (Client is not null) { resizeTimer.Stop(); resizeTimer.Start(); }
        }
        if (change.Property == LightControlProperty || change.Property == SeasonControlProperty ||
            change.Property == EraControlProperty || change.Property == ResetViewControlProperty || change.Property == IsVisibleProperty)
            UpdateOverlayPlacement();
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        ++generation;
        initialization.TrySetCanceled();
        CloseOverlay();
        resizeTimer.Stop();
        lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null;
        var client = Client; Client = null;
        if (client is not null) _ = StopViewerAsync(client);
        hostWindow = 0;
        DestroyWindow(control.Handle);
    }

    void SynchronizeChildWindow(int width, int height)
    {
        if (Client is not { } client || client.WindowHandle == 0) return;
        // Keep the renderer at the host's client origin, in actual physical pixels.
        SetWindowPos(client.WindowHandle, 0, 0, 0, width, height, 0x0004 | 0x0010);
    }

    static async Task StopViewerAsync(NativeViewerClient client)
    {
        try { await client.DisposeAsync(); } catch { /* Already exited or parent destroyed. */ }
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DestroyWindow(nint window);
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetClientRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
