using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// Stacks the <see cref="BuildingViewport"/> under its <see cref="ViewportOverlay"/> and a centred
/// banner. A 2 s watchdog started on attach shows the banner when no OpenGL context has become
/// ready (headless or software rendering); <see cref="BuildingViewport.GlStateChanged"/> shows or
/// hides it from then on.
/// </summary>
public sealed class BuildingViewportHost : Grid
{
    readonly Border _banner;
    readonly TextBlock _bannerText;
    DispatcherTimer? _watchdog;

    readonly bool useGameRenderer;
    Border? shaderWarning;
    NativeViewerSeason season = NativeViewerSeason.Spring;
    NativeViewerTerrainPreset terrain = NativeViewerTerrainPreset.BuildingPlain;
    float hour = 12;
    public event Action<string>? NativeStatusChanged;

    public BuildingViewportHost() : this(false) { }

    internal BuildingViewportHost(bool useGameRenderer)
    {
        this.useGameRenderer = useGameRenderer;
        Viewport = new BuildingViewport(useGameRenderer);
        Overlay = new ViewportOverlay();

        _bannerText = new TextBlock
        {
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 480,
        };
        _banner = new Border
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(220, 45, 45, 45)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16, 10, 16, 10),
            IsHitTestVisible = false,
            IsVisible = false,
            Child = _bannerText,
        };

        Children.Add(Viewport);
        Children.Add(Overlay);
        Children.Add(TopControls);
        Children.Add(_banner);

        Viewport.GlStateChanged += OnGlStateChanged;
        Viewport.FrameRendered += () => Overlay.Update(Viewport);
        SizeChanged += (_, _) => Overlay.Update(Viewport);
    }

    public BuildingViewport Viewport { get; }
    public ViewportOverlay Overlay { get; }

    // Keep pop-out tools and shader notices below the top row even when it wraps.
    internal StackPanel TopControls { get; } = new() { VerticalAlignment = VerticalAlignment.Top, Spacing = 4 };

    internal void StartGameRenderer(string gameRoot)
    {
        if (!useGameRenderer || Viewport.GameRenderer != null) return;
        Viewport.GameRenderer = new BuildingGameView(gameRoot, Viewport, text => NativeStatusChanged?.Invoke(text), CheckShaders);
        Viewport.GameRenderer.SetTerrain(terrain);
        Viewport.GameRenderer.SetLighting(hour, season);
        Viewport.GameRenderer.Invalidate();
    }

    // The viewer checks the actual cache and compiled effects. A renderer error,
    // missing model or absent optional component alone is not a shader rejection.
    internal void CheckShaders(JsonElement status)
    {
        if (!status.TryGetProperty("worldLights", out var lights) || lights.ValueKind != JsonValueKind.Object ||
            !lights.TryGetProperty("rejectedShaders", out var rejected) || rejected.ValueKind != JsonValueKind.Array ||
            rejected.GetArrayLength() == 0) return;
        var names = string.Join(", ", rejected.EnumerateArray().Select(value => value.ToString()));
        if (shaderWarning != null)
        {
            if (shaderWarning.IsVisible) ToolTip.SetTip(shaderWarning, names);
            return;
        }

        EditorLog.Write("WorldLight shaders rejected by NativeViewer: " + names);
        var title = EditorControls.Label("Some lighting shaders couldn’t load");
        title.FontWeight = FontWeight.SemiBold;
        var message = EditorControls.Label("Run the game once with WorldOverhaul and load a map to update the shaders. Then reopen the editor.");
        var card = new Border
        {
            Name = "ShaderWarning", Background = EditorTheme.Warning, BorderBrush = EditorTheme.WarningBorder,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(94, 0, 20, 0), Padding = new Thickness(12, 8), MaxWidth = 475,
        };
        var close = EditorControls.Button("Dismiss", () => card.IsVisible = false);
        close.Name = "DismissShaderWarning";
        close.VerticalAlignment = VerticalAlignment.Center;
        close.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(close, 1);
        card.Child = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { new StackPanel { Spacing = 3, Children = { title, message } }, close },
        };
        ToolTip.SetTip(card, names);
        shaderWarning = card;
        TopControls.Children.Add(card);
    }

    internal void SetTimeOfDay(float value)
    {
        hour = value;
        Viewport.GameRenderer?.SetLighting(hour, season);
    }

    internal void SetTerrain(NativeViewerTerrainPreset value)
    {
        terrain = value;
        Viewport.GameRenderer?.SetTerrain(value);
    }

    internal void SetSeason(NativeViewerSeason value)
    {
        season = value;
        Viewport.GameRenderer?.SetLighting(hour, season);
    }

    internal bool HasGameRenderer => Viewport.GameRenderer != null;
    public async Task StopGameRendererAsync()
    {
        if (Viewport.GameRenderer is not { } renderer) return;
        await renderer.DisposeAsync();
        Viewport.GameRenderer = null;
        if (shaderWarning != null) TopControls.Children.Remove(shaderWarning);
        shaderWarning = null;
    }

    /// <summary>The share of the host's height a floating control panel gets (the user's feedback
    /// of 2026-09-23 wanted the Cut slider about a third of the view).</summary>
    const double ControlsHeightShare = 0.32;

    /// <summary>Floats a control panel over the 3D view, above the label overlay and below the
    /// banner; the caller aligns it, which is what makes the three slots the editor uses — the view
    /// strip at the top left, the view top row at the top right and the mode dock at the bottom
    /// centre (a panel with <c>HorizontalAlignment.Center</c>, <c>VerticalAlignment.Bottom</c> and a
    /// bottom margin). A panel with a background takes the clicks over it; the rest of the view stays
    /// hit-testable. With <paramref name="fitHeight"/> its height follows the host so a vertical
    /// slider inside it scales with the view (clamped to 150..320 px).</summary>
    public void AddControls(Control panel, bool fitHeight = false)
    {
        ArgumentNullException.ThrowIfNull(panel);
        Children.Insert(Children.IndexOf(_banner), panel);
        if (!fitHeight) return;
        void Fit() => panel.Height = Math.Clamp(Bounds.Height * ControlsHeightShare, 150, 320);
        SizeChanged += (_, _) => Fit();
        Fit();
    }

    /// <summary>True while the "no GL" banner is showing.</summary>
    public bool IsBannerVisible => _banner.IsVisible;

    /// <summary>True while the 2 s watchdog timer runs. For the smoke test.</summary>
    internal bool IsWatchdogActive => _watchdog != null;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (useGameRenderer) return;
        _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchdog.Tick += OnWatchdog;
        _watchdog.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _watchdog?.Stop();
        _watchdog = null;
        base.OnDetachedFromVisualTree(e);
    }

    void OnWatchdog(object? sender, EventArgs e)
    {
        _watchdog!.Stop();
        _watchdog = null;
        if (!Viewport.IsGlReady) ShowBanner();
    }

    void OnGlStateChanged()
    {
        if (Viewport.IsGlReady) HideBanner();
        else ShowBanner();
    }

    void ShowBanner()
    {
        _bannerText.Text = $"3D preview unavailable: {Viewport.GlFailure ?? "no OpenGL context"}. Editing still works.";
        _banner.IsVisible = true;
    }

    void HideBanner() => _banner.IsVisible = false;
}
