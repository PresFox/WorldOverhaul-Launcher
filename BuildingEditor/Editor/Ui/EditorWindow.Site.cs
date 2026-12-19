using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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
        var next = await ChooseSiteAsync(terrain, renderer.CurrentSite);
        if (next is not { } site || IsClosed || _stoppingRenderer) return;
        viewport.Site = site;
        SaveEditorState();
        _gridToggle.IsChecked = true;
        viewport.Camera.Fit(site.Bounds.Union(viewport.VisibleScene?.Bounds ?? Bounds3.Empty).Union(viewport.RoutingBounds));
        viewport.RequestNextFrameRendering();
    }

    async Task<BuildingSite?> ChooseSiteAsync(NativeViewerTerrainPreset terrain, BuildingSite? current)
    {
        var viewport = Host.Viewport;
        if (viewport.GameRenderer is not { } renderer) return null;
        var result = new TaskCompletionSource<BuildingSite?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = new CancellationTokenSource();
        void Cancel() => result.TrySetResult(null);
        void OnClosed(object? sender, EventArgs args) => Cancel();
        var map = new BuildingSiteMap(renderer, current)
        {
            Name = "BuildingSiteMap", Cursor = new Cursor(StandardCursorType.Cross),
        };
        var loading = new TextBlock
        {
            Text = "Loading map…", Foreground = EditorTheme.HeroText, FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        void Refresh()
        {
            loading.IsVisible = renderer.MapBitmap == null;
            map.InvalidateVisual();
        }

        var size = new TextBlock
        {
            FontSize = 17, FontWeight = FontWeight.SemiBold, MinWidth = 144, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Button smaller = null!, larger = null!;
        smaller = EditorControls.Button("−", () => Resize(-20));
        larger = EditorControls.Button("+", () => Resize(20));
        foreach (var button in new[] { smaller, larger })
        {
            button.Width = 38;
            button.FontSize = 18;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        ToolTip.SetTip(smaller, "Decrease grid size by 20 m");
        ToolTip.SetTip(larger, "Increase grid size by 20 m");
        void Resize(int change)
        {
            map.Metres = Math.Clamp(map.Metres + change, 20, 1000);
            size.Text = $"{map.Metres:0} × {map.Metres:0} m";
            smaller.IsEnabled = map.Metres > 20;
            larger.IsEnabled = map.Metres < 1000;
            map.InvalidateVisual();
        }
        Resize(0);

        var cancel = EditorControls.Button("Cancel", Cancel);
        var keep = EditorControls.PrimaryButton("Apply size at current location", () =>
        {
            if (current is { } site) result.TrySetResult(site with { Size = map.Metres });
        });
        keep.IsVisible = current.HasValue;
        foreach (var button in new[] { keep, cancel })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.MinHeight = 36;
            button.FontSize = 14;
        }
        var hint = new TextBlock
        {
            Text = "Use the mouse wheel to zoom in or out.", TextWrapping = TextWrapping.Wrap,
            FontSize = 14, Foreground = EditorTheme.TextMuted,
        };
        var controls = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 16,
            Children =
            {
                new TextBlock
                {
                    Text = current.HasValue ? "Move or resize your site" : "Choose a building location",
                    FontFamily = EditorTheme.DisplayFont, FontSize = 27, TextWrapping = TextWrapping.Wrap,
                    Foreground = EditorTheme.TextStrong,
                },
                new TextBlock
                {
                    Text = current.HasValue
                        ? "Click the map to move the building and its grid together. The gold outline marks the current site."
                        : "Click the map to centre the grid on your building location. You can move it freely or make it bigger later with Building site.",
                    FontSize = 16, LineHeight = 23, TextWrapping = TextWrapping.Wrap,
                },
                hint,
                new TextBlock { Text = "Grid size", FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new Thickness(0, 10, 0, -6) },
                EditorControls.Horizontal(smaller, size, larger),
                keep,
                cancel,
            },
        };
        var sidebar = new Border { Background = EditorTheme.Panel, Padding = new Thickness(28), Child = controls };
        var page = new Grid
        {
            Name = "ChooseBuildingSite", Background = EditorTheme.Band,
            ColumnDefinitions = new ColumnDefinitions("*,346"), Children = { map, loading, sidebar },
        };
        Grid.SetColumn(sidebar, 1);
        Grid.SetColumnSpan(page, 2);
        page.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Cancel();
        };
        map.Chosen += async point =>
        {
            if (!map.IsEnabled || result.Task.IsCompleted) return;
            map.IsEnabled = controls.IsEnabled = false;
            try
            {
                result.TrySetResult(await renderer.PickSiteAsync(point, map.Metres, lifetime.Token));
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error)
            {
                EditorLog.WriteException("Choosing a building site", error);
                hint.Text = "Unable to read the ground height. Try another location or cancel.";
                map.IsEnabled = controls.IsEnabled = true;
                cancel.Focus();
            }
        };

        _browsing = true;
        Closed += OnClosed;
        viewport.FrameRendered += Refresh;
        try
        {
            // The viewport stays attached and sized so its C3D frame stream can supply the map.
            _toolbar.IsEnabled = _sidePanel.IsEnabled = Host.IsEnabled = false;
            _body.Children.Add(page);
            renderer.ShowSiteMap(terrain);
            Refresh();
            cancel.Focus();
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
