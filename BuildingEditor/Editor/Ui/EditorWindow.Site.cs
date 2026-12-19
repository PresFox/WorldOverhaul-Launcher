using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    async void ChangeBuildingSite()
    {
        var viewport = Host.Viewport;
        if (_project == null || _projectBusy || _browsing || viewport.GameRenderer is not { } renderer ||
            _terrainSelector.SelectedItem is not ComboBoxItem { Tag: NativeViewerTerrainPreset terrain }) return;
        var next = await ChooseSiteAsync(terrain, renderer.CurrentSite, viewport.Scene, _session?.Document);
        if (next is not { } site || IsClosed || _stoppingRenderer) return;
        viewport.Site = site;
        SaveEditorState();
        _gridToggle.IsChecked = true;
        viewport.Camera.Fit(site.Bounds.Union(viewport.VisibleScene?.Bounds ?? Bounds3.Empty).Union(viewport.RoutingBounds));
        viewport.RequestNextFrameRendering();
    }

    async Task<BuildingSite?> ChooseSiteAsync(NativeViewerTerrainPreset terrain, BuildingSite? current,
        BuildingScene? scene = null, BuildingDocument? document = null)
    {
        var viewport = Host.Viewport;
        if (viewport.GameRenderer is not { } renderer) return null;
        var result = new TaskCompletionSource<BuildingSite?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = new CancellationTokenSource();
        void Cancel() => result.TrySetResult(null);
        void OnClosed(object? sender, EventArgs args) => Cancel();
        var requirements = scene != null && document != null ? new BuildingSiteRequirements(scene, document) : null;
        var map = new BuildingSiteMap(renderer, current, scene, requirements, lifetime.Token)
        {
            Name = "BuildingSiteMap", Cursor = new Cursor(StandardCursorType.Cross), Focusable = true,
        };
        map.Placed += site => result.TrySetResult(site);
        var loading = new TextBlock
        {
            Text = "Loading map…", Foreground = EditorTheme.HeroText, FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        void Refresh()
        {
            loading.IsVisible = renderer.MapBitmap == null;
            map.FrameReady();
        }

        static TextBlock Value(string name) => new()
        {
            Name = name, FontSize = 17, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        static Button Step(string label, string tip, Action change)
        {
            var button = EditorControls.Button(label, change);
            button.Width = 44;
            button.MinHeight = 34;
            button.FontSize = 18;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(button, tip);
            Avalonia.Automation.AutomationProperties.SetName(button, tip);
            return button;
        }
        static Control Setting(string name, string shortcut, Button less, TextBlock value, Button more)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 4 };
            var title = new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, FontSize = 15 };
            var keys = new TextBlock { Text = shortcut, Foreground = EditorTheme.TextMuted, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumnSpan(title, 3);
            Grid.SetColumnSpan(keys, 3);
            row.Children.Add(title);
            row.Children.Add(keys);
            Grid.SetRow(less, 1);
            Grid.SetRow(value, 1);
            Grid.SetRow(more, 1);
            Grid.SetColumn(value, 1);
            Grid.SetColumn(more, 2);
            row.Children.Add(less);
            row.Children.Add(value);
            row.Children.Add(more);
            return row;
        }

        var size = Value("SiteSize");
        var turn = Value("SiteRotation");
        var height = Value("SiteHeightOffset");
        var smaller = Step("−", "Decrease grid size by 20 m", () => map.Adjust(size: -20));
        var larger = Step("+", "Increase grid size by 20 m", () => map.Adjust(size: 20));
        var left = Step("↶", "Turn left by 15° (Q)", () => map.Adjust(turn: -15));
        var right = Step("↷", "Turn right by 15° (E)", () => map.Adjust(turn: 15));
        var lower = Step("−", "Lower by 1 m (Page Down)", () => map.Adjust(height: -1));
        var raise = Step("+", "Raise by 1 m (Page Up)", () => map.Adjust(height: 1));
        var ground = EditorControls.Label("Height starts at the average of dry ground under the grid. Water is excluded.");
        ground.FontSize = 13;
        ground.MinHeight = 36;
        var hint = EditorControls.Label("");
        hint.FontSize = 15;
        hint.LineHeight = 21;
        var legend = EditorControls.Label(requirements?.Hint ?? "");
        legend.FontSize = 14;
        legend.IsVisible = legend.Text?.Length > 0;
        var keys = EditorControls.Caption("Wheel to zoom. Hold Shift with Q/E or PgUp/PgDn for 1° or 0.1 m steps.");
        keys.FontSize = 13;
        var place = EditorControls.PrimaryButton(scene is { Meshes.Count: > 0 } ? "Place building" : "Apply site", map.Place);
        place.Name = "PlaceBuildingSite";
        place.IsVisible = !map.ClickToPlace;
        var move = EditorControls.Button("Follow cursor", map.FollowCursor);
        move.IsVisible = !map.ClickToPlace;
        var original = EditorControls.Button("Use current location", map.UseCurrentLocation);
        original.IsVisible = current.HasValue;
        var cancel = EditorControls.Button("Cancel", Cancel);
        foreach (var button in new[] { place, move, original, cancel })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.MinHeight = 34;
            button.FontSize = 14;
        }
        void UpdateControls()
        {
            size.Text = $"{map.Metres:0} × {map.Metres:0} m";
            turn.Text = $"{map.Yaw:0.##}°";
            height.Text = $"{map.Offset:+0.0;-0.0;0.0} m";
            smaller.IsEnabled = map.Metres > 20;
            larger.IsEnabled = map.Metres < 1000;
            lower.IsEnabled = map.Offset > -100;
            raise.IsEnabled = map.Offset < 100;
            place.IsEnabled = map.CanPlace;
            move.IsEnabled = map.Locked;
            hint.Foreground = map.Failed ? EditorTheme.ErrorText : EditorTheme.Text;
            hint.Text = map.Failed ? "Could not read the ground height. Click another location or cancel."
                : map.ClickToPlace ? "Click the map to centre your grid. You can move it later with Building site."
                : map.Locked ? "Location locked. Click elsewhere to move it, or press Enter to place it."
                : "Move the cursor to preview the site. Click to lock the location, then adjust and place it.";
            if (map.Sample is { } site)
                ground.Text = (map.HasLand ? $"Dry ground average {site.Origin.Y - site.HeightOffset:0.0} m"
                    : "No dry land. Using sea level (0 m).") + $"\nSite height {site.Origin.Y:0.0} m";
            else if (map.Failed)
                ground.Text = "Ground height unavailable.";
        }
        map.Changed += UpdateControls;
        UpdateControls();

        var controls = new StackPanel
        {
            Spacing = 12, Margin = new Thickness(22, 18),
            Children =
            {
                new TextBlock
                {
                    Text = current.HasValue ? "Move or resize your site" : "Choose a building site",
                    FontFamily = EditorTheme.DisplayFont, FontSize = 25, TextWrapping = TextWrapping.Wrap,
                    Foreground = EditorTheme.TextStrong,
                },
                hint, legend,
                Setting("Grid size", "", smaller, size, larger),
                Setting("Rotation", "Q / E", left, turn, right),
                Setting("Height offset", "PgDn / PgUp", lower, height, raise),
                ground, keys,
            },
        };
        var actions = new StackPanel { Margin = new Thickness(22, 6, 22, 18), Spacing = 6, Children = { original, move, place, cancel } };
        Grid.SetRow(actions, 1);
        var sidebar = new Grid
        {
            Background = EditorTheme.Panel, RowDefinitions = new RowDefinitions("*,Auto"),
            Children =
            {
                new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = controls,
                },
                actions,
            },
        };
        var page = new Grid
        {
            Name = "ChooseBuildingSite", Background = EditorTheme.Band,
            ColumnDefinitions = new ColumnDefinitions("*,346"), Children = { map, loading, sidebar },
        };
        Grid.SetColumn(sidebar, 1);
        Grid.SetColumnSpan(page, 2);
        page.AddHandler(KeyDownEvent, (_, e) =>
        {
            if ((e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
            bool fine = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            switch (e.Key)
            {
                case Key.Escape: Cancel(); break;
                case Key.Enter when map.IsFocused && map.CanPlace: map.Place(); break;
                case Key.Q: map.Adjust(turn: fine ? -1 : -15); break;
                case Key.E: map.Adjust(turn: fine ? 1 : 15); break;
                case Key.PageDown: map.Adjust(height: fine ? -.1f : -1); break;
                case Key.PageUp: map.Adjust(height: fine ? .1f : 1); break;
                default: return;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        _browsing = true;
        Closed += OnClosed;
        viewport.FrameRendered += Refresh;
        try
        {
            _toolbar.IsEnabled = _sidePanel.IsEnabled = Host.IsEnabled = false;
            _body.Children.Add(page);
            renderer.ShowSiteMap(terrain);
            Refresh();
            map.Focus();
            return await result.Task;
        }
        finally
        {
            lifetime.Cancel();
            viewport.FrameRendered -= Refresh;
            Closed -= OnClosed;
            _body.Children.Remove(page);
            _browsing = false;
            _toolbar.IsEnabled = Host.IsEnabled = true;
            _sidePanel.IsEnabled = _project != null;
            if (!IsClosed && !_stoppingRenderer)
            {
                renderer.ShowSiteMap(null);
                viewport.Focus();
            }
        }
    }
}
