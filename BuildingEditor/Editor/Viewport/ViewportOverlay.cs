using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// The transparent layer over the viewport: a HUD line in the top-left corner and one pooled
/// label per mesh at the mesh's projected bounds centre. Input passes through by default;
/// callers can opt into clickable world labels. Each label is a plain
/// <see cref="TextBlock"/> backed by a same-sized <see cref="Border"/> sibling that paints the
/// launcher-panel card behind it (UI-R13b, 2026-09-23: "make the overall look of the
/// buildingeditor match the worldoverhaul gui") — TextBlock has no border or corner-radius of its
/// own, and its own <c>Render</c> is sealed, so it cannot paint one itself. The card sits one
/// <see cref="Visual.ZIndex"/> behind its label regardless of add order, and keeping the label a
/// bare, un-wrapped <see cref="TextBlock"/> child of this <see cref="Canvas"/> matters: the
/// ui-smoke-test's <c>OverlayLabels</c> helper finds the labels via
/// <c>Canvas.Children.OfType&lt;TextBlock&gt;()</c>, which a <see cref="Border"/>-wrapped label
/// would not satisfy.
/// </summary>
public sealed class ViewportOverlay : Canvas
{
    static readonly IBrush LabelBackground = Brush.Parse("#E6F8F3E8");   // EditorTheme.Panel at 90 %

    readonly TextBlock _hud = new()
    {
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
        Foreground = EditorTheme.TextStrong,
        Padding = new Thickness(6, 2, 6, 2),
        IsVisible = false,
    };
    readonly Border _hudCard = NewCard();
    readonly List<(Canvas Pin, TextBlock Number)> _lampPins = [];
    IReadOnlyList<(int Number, Vector3 Position)> _lampMounts = [];
    IImage? _lampMarker;
    internal Vector3? LampMount => _lampMounts.Count == 0 ? null : _lampMounts[0].Position;

    internal void SetLampMarker(IImage marker) => _lampMarker = marker;

    // The primary fixture comes first. Keep each number with its pin so it never participates
    // in the mesh label toggle or intercepts a drag on the model.
    internal void SetLampMounts(IReadOnlyList<(int Number, Vector3 Position)> mounts)
    {
        _lampMounts = mounts;
        while (_lampPins.Count < mounts.Count)
        {
            bool primary = _lampPins.Count == 0;
            double size = primary ? 40 : 28;
            var accent = primary ? Brush.Parse("#FFCE48") : EditorTheme.Panel;
            var pin = new Canvas
            {
                Width = size, Height = size, ZIndex = primary ? 6 : 5,
                IsVisible = false, IsHitTestVisible = false,
            };
            pin.Children.Add(new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                BorderThickness = new Thickness(primary ? 3 : 1), BorderBrush = accent,
                Background = Brush.Parse("#40202020"),
                Child = _lampMarker is null ? null : new Image { Source = _lampMarker },
            });
            var number = new TextBlock
            {
                FontSize = primary ? 12 : 11, FontWeight = FontWeight.Bold,
                TextAlignment = TextAlignment.Center, Foreground = EditorTheme.TextStrong,
            };
            var badge = new Border
            {
                MinWidth = 19, Padding = new Thickness(3, 0), CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1), BorderBrush = EditorTheme.TextStrong,
                Background = accent, Child = number,
            };
            SetLeft(badge, size - 5);
            SetTop(badge, -4);
            pin.Children.Add(badge);
            Children.Add(pin);
            _lampPins.Add((pin, number));
        }
        for (int i = 0; i < mounts.Count; i++)
            _lampPins[i].Number.Text = mounts[i].Number.ToString();
        for (int i = mounts.Count; i < _lampPins.Count; i++)
            _lampPins[i].Pin.IsVisible = false;
    }

    readonly List<TextBlock> _labels = [];
    readonly List<Border> _labelCards = [];
    readonly List<TextBlock> _worldLabels = [];
    readonly List<Border> _worldLabelCards = [];
    IReadOnlyList<(Vector3 World, string Text, bool Endpoint)> _worldLabelData = Array.Empty<(Vector3, string, bool)>();

    public ViewportOverlay()
    {
        IsHitTestVisible = false;
        Children.Add(_hud);
        Children.Add(_hudCard);
        Canvas.SetLeft(_hud, 8);
        Canvas.SetTop(_hud, 8);
    }

    /// <summary>Whether the per-mesh name labels are drawn. False hides them all. Off at start (the
    /// user's request of 2026-09-24 — "Also, set labels off by default"); the window's Labels toggle
    /// starts unchecked to match and Edit nodes switches both on.</summary>
    public bool ShowLabels { get; set; } = false;
    public bool ShowMeshLabels { get; set; } = true;
    public event Action<int>? WorldLabelClicked;
    public int SelectedWorldLabel { get; set; } = -1;
    public bool InteractiveWorldLabels { get => IsHitTestVisible; set => IsHitTestVisible=value; }

    /// <summary>Sets the world-anchored labels (marker names and bay end points) drawn by
    /// <see cref="Update"/>. <see cref="Endpoint"/> labels sit just below their point, others above.</summary>
    public void SetWorldLabels(IReadOnlyList<(Vector3 World, string Text, bool Endpoint)> labels)
    {
        _worldLabelData = labels ?? Array.Empty<(Vector3, string, bool)>();
    }

    /// <summary>The HUD text; an empty or null value hides the box.</summary>
    public string Hud
    {
        get => _hud.Text ?? "";
        set
        {
            _hud.Text = value ?? "";
            _hud.IsVisible = _hud.Text.Length > 0;
            SyncCard(_hudCard, _hud);
        }
    }

    /// <summary>
    /// Repositions the labels for the viewport's current scene and camera. Called after each
    /// rendered frame and after size changes. Meshes behind the camera or outside the control
    /// hide their label; unused pooled labels are hidden too.
    /// </summary>
    public void Update(BuildingViewport viewport)
    {
        var scene = viewport.VisibleScene;
        for (int i = 0; i < _lampMounts.Count; i++)
        {
            var pin = _lampPins[i].Pin;
            if (scene == null || viewport.ViewingRoutingGraph ||
                viewport.ToScreen(_lampMounts[i].Position) is not { } at ||
                at.X < 0 || at.Y < 0 || at.X > viewport.Bounds.Width || at.Y > viewport.Bounds.Height)
            {
                pin.IsVisible = false;
                continue;
            }
            SetLeft(pin, at.X - pin.Width / 2);
            SetTop(pin, at.Y - pin.Height / 2);
            pin.IsVisible = true;
        }
        int count = ShowMeshLabels ? scene?.Meshes.Count ?? 0 : 0;
        if (!ShowLabels || scene == null || viewport.ViewingRoutingGraph)
        {
            for (int i = 0; i < _labels.Count; i++) _labels[i].IsVisible = false;
            for (int i = 0; i < _worldLabels.Count; i++) _worldLabels[i].IsVisible = false;
            SyncCards();
            return;
        }

        float width = (float)viewport.Bounds.Width;
        float height = (float)viewport.Bounds.Height;
        var viewProjection = viewport.DisplayProjection;

        EnsureLabels(count);
        for (int i = 0; i < count; i++)
        {
            var label = _labels[i];
            var mesh = scene.Meshes[i];
            var screen = Project.ToScreen(mesh.Mesh.Bounds.Center, viewProjection, width, height, viewport.UsesGameRenderer);
            if (screen is not { } at || at.X < 0f || at.Y < 0f || at.X > width || at.Y > height)
            {
                label.IsVisible = false;
                continue;
            }
            label.Text = mesh.Mesh.Name;
            label.IsVisible = true;
            Canvas.SetLeft(label, at.X + 6);
            Canvas.SetTop(label, at.Y);
        }
        for (int i = count; i < _labels.Count; i++) _labels[i].IsVisible = false;

        UpdateWorldLabels(viewport, viewProjection, width, height);
        SyncCards();
    }

    void UpdateWorldLabels(BuildingViewport viewport, Matrix4x4 viewProjection, float width, float height)
    {
        int count = _worldLabelData.Count;
        EnsureWorldLabels(count);
        for (int i = 0; i < count; i++)
        {
            var label = _worldLabels[i];
            var (world, text, endpoint) = _worldLabelData[i];
            var screen = Project.ToScreen(world, viewProjection, width, height, viewport.UsesGameRenderer);
            if (screen is not { } at || at.X < -40f || at.Y < -20f || at.X > width + 40f || at.Y > height + 20f)
            {
                label.IsVisible = false;
                continue;
            }
            label.Text = text;
            bool selected=i==SelectedWorldLabel;
            label.FontWeight=selected?FontWeight.Bold:FontWeight.Normal;
            _worldLabelCards[i].Background=selected?Brush.Parse("#FFE273"):LabelBackground;
            _worldLabelCards[i].BorderBrush=selected?Brush.Parse("#8A5600"):EditorTheme.CardBorder;
            label.IsVisible = true;
            // Main labels sit centred above the point; bay end points sit just below-right of it.
            Canvas.SetLeft(label, endpoint ? at.X + 6 : at.X - 36);
            Canvas.SetTop(label, endpoint ? at.Y + 8 : at.Y - 26);
        }
        for (int i = count; i < _worldLabels.Count; i++) _worldLabels[i].IsVisible = false;
    }

    void EnsureWorldLabels(int count)
    {
        while (_worldLabels.Count < count)
        {
            var label = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = EditorTheme.TextStrong,
                Padding = new Thickness(3, 1, 3, 1),
                IsVisible = false,
            };
            int index=_worldLabels.Count;
            label.PointerPressed+=(_,e)=>{
                if(!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed)return;
                WorldLabelClicked?.Invoke(index);e.Handled=true;
            };
            _worldLabels.Add(label);
            Children.Add(label);

            var card = NewCard();
            _worldLabelCards.Add(card);
            Children.Add(card);
        }
    }

    void EnsureLabels(int count)
    {
        while (_labels.Count < count)
        {
            var label = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = EditorTheme.TextStrong,
                Padding = new Thickness(3, 1, 3, 1),
                IsVisible = false,
            };
            _labels.Add(label);
            Children.Add(label);

            var card = NewCard();
            _labelCards.Add(card);
            Children.Add(card);
        }
    }

    /// <summary>A blank launcher-panel card (UI-R13b): cream fill, 1 px CardBorder stroke, 2 px
    /// corner radius. <see cref="SyncCard"/> sizes, positions and shows/hides it to match its label
    /// on every <see cref="Update"/>; it always paints one <see cref="Visual.ZIndex"/> behind its
    /// label, regardless of which was added to <see cref="Canvas.Children"/> first.</summary>
    static Border NewCard() => new()
    {
        Background = LabelBackground,
        BorderBrush = EditorTheme.CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(2),
        ZIndex = -1,
        IsVisible = false,
    };

    /// <summary>Matches <paramref name="card"/>'s visibility, size and position to
    /// <paramref name="label"/>'s current state. <see cref="Layoutable.Measure"/> is called
    /// explicitly so the card's size reflects <paramref name="label"/>'s current text right away,
    /// instead of lagging a frame behind Avalonia's own deferred layout pass.</summary>
    static void SyncCard(Border card, TextBlock label)
    {
        card.IsVisible = label.IsVisible;
        if (!label.IsVisible) return;
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        card.Width = label.DesiredSize.Width;
        card.Height = label.DesiredSize.Height;
        Canvas.SetLeft(card, Canvas.GetLeft(label));
        Canvas.SetTop(card, Canvas.GetTop(label));
    }

    void SyncCards()
    {
        for (int i = 0; i < _labels.Count; i++) SyncCard(_labelCards[i], _labels[i]);
        for (int i = 0; i < _worldLabels.Count; i++) SyncCard(_worldLabelCards[i], _worldLabels[i]);
    }
}
