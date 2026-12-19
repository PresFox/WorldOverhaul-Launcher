using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Building viewport controls and environment settings.</summary>
public sealed partial class EditorWindow
{
    /// <summary>The snap steps offered by the dropdown; the checkbox beside it turns snapping on
    /// (off = step 0, as the old "0 m" entry did).</summary>
    static readonly float[] SnapSteps = [0.25f, 0.5f, 1f];
    static readonly string[] SnapLabels = ["0.25 m", "0.5 m", "1 m"];
    const int DefaultSnapIndex = 1;

    CheckBox _snapEnabled = null!;
    ComboBox _snapBox = null!;
    ToggleButton _undergroundToggle = null!;
    ToggleButton _digToggle = null!;

    /// <summary>Keep the era and tool groups together, wrapping below the usual viewer width.</summary>
    Control BuildViewTopRow()
    {
        _snapEnabled = new CheckBox
        {
            Name = "SnapEnabled",
            Content = "Snap",
            FontSize = 12,
            Foreground = Brushes.White,
            MinHeight = 0,
            Height = 32,
            Padding = new Thickness(4, 0, 2, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // The Fluent theme's box grid is 32 px tall and top-aligned; centre it on the checkbox's
        // own line so the box lines up with the SnapBox combo and the toggles beside it (UI-R9-A).
        _snapEnabled.TemplateApplied += (_, e) =>
        {
            var box = e.NameScope.Find<Border>("NormalRectangle");
            if (box?.Parent is Grid grid)
            {
                grid.Height = double.NaN;
                grid.VerticalAlignment = VerticalAlignment.Center;
            }
        };
        ToolTip.SetTip(_snapEnabled, "Snap placed and dragged points to the step beside (F1 cycles grid, grid + snap, off)");
        _snapBox = new ComboBox
        {
            Name = "SnapBox",
            FontSize = 12,
            MinHeight = 0,
            Height = 32,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 0),
            Width = 84,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (string label in SnapLabels) _snapBox.Items.Add(label);
        _snapBox.SelectedIndex = DefaultSnapIndex;
        ToolTip.SetTip(_snapBox, "Snap step");
        _snapEnabled.IsCheckedChanged += (_, _) => ApplySnap();
        _snapBox.SelectionChanged += (_, _) => ApplySnap();

        _undergroundToggle = EditorControls.Toggle("Underground", false, SetUndergroundView);
        _undergroundToggle.Name = "UndergroundToggle";
        SmallToggle(_undergroundToggle);
        SmallToggle(_wireToggle);
        ToolTip.SetTip(_wireToggle, "Wireframe: the building as its edge lines only (X)");

        var digSettings = BuildDigSettings(out _digToggle);
        var row = EditorControls.Horizontal(_snapEnabled, _snapBox, _undergroundToggle, _wireToggle, _digToggle);
        row.Spacing = 3;
        var tools = new Border
        {
            Name = "ViewTopRow", Padding = new Thickness(9, 6), Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Child = EditorControls.Vertical(row, digSettings),
        };
        OverlayTheme.Apply(tools);
        var eras = BuildEraControl();
        var bar = new Grid
        {
            Margin = new Thickness(94, 4, 6, 0), ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"), Children = { eras, tools },
        };
        Grid.SetColumn(tools, 1);
        bar.SizeChanged += (_, e) =>
        {
            bool wrap = e.NewSize.Width < 720;
            Grid.SetColumn(tools, wrap ? 0 : 1);
            Grid.SetRow(tools, wrap ? 1 : 0);
            Grid.SetColumnSpan(tools, wrap ? 2 : 1);
            Grid.SetColumnSpan(eras, wrap ? 2 : 1);
            eras.HorizontalAlignment = wrap ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        };
        return bar;
    }

    WorldLightEra _previewEra;
    readonly Dictionary<WorldLightEra, Button> _eraButtons = new();

    Border BuildEraControl()
    {
        var row = OverlayTheme.Group("Era");
        foreach (var era in new[] { WorldLightEra.Old, WorldLightEra.Mid, WorldLightEra.Late })
        {
            var button = OverlayTheme.OverlayButton("Era" + era, era.ToString());
            button.MinWidth = 62;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(button, $"Preview the {era} era. Click again to turn eras off.");
            button.Click += (_, _) => SelectPreviewEra(_previewEra == era ? WorldLightEra.Default : era);
            _eraButtons.Add(era, button);
            row.Children.Add(button);
        }
        var card = OverlayTheme.GlassPanel("PreviewEra", row);
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    void SelectPreviewEra(WorldLightEra era)
    {
        _previewEra = era;
        foreach (var (value, button) in _eraButtons)
            button.Classes.Set("selected", value == era);
        if (_lights != null) _lights.Era = era;
        SaveEditorState();
    }

    Control BuildDigSettings(out ToggleButton toggle)
    {
        static TextBlock Caption(string text) => new()
        {
            Text = text, FontSize = 12, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var settings = new Grid
        {
            Name = "DigSettings", IsVisible = false, RowSpacing = 4, ColumnSpacing = 6,
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
        };
        var tip = Caption("Click or drag to dig. Changes are preview only.");
        Grid.SetColumnSpan(tip, 3);
        settings.Children.Add(tip);

        Slider AddSlider(int row, string name, string label, double min, double max, double step, double initial)
        {
            var caption = Caption(label);
            var slider = new Slider
            {
                Name = name, Minimum = min, Maximum = max, Value = initial,
                TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step,
                LargeChange = step * 5, MinHeight = 0, Height = 24,
            };
            Avalonia.Automation.AutomationProperties.SetName(slider, label + " in metres");
            var value = Caption($"{initial:0.##} m");
            value.MinWidth = 40;
            slider.ValueChanged += (_, _) => value.Text = $"{slider.Value:0.##} m";
            Grid.SetRow(caption, row);
            Grid.SetRow(slider, row); Grid.SetColumn(slider, 1);
            Grid.SetRow(value, row); Grid.SetColumn(value, 2);
            settings.Children.Add(caption); settings.Children.Add(slider); settings.Children.Add(value);
            return slider;
        }

        var radius = AddSlider(1, "DigRadius", "Brush radius", 1, 40, 1, 8);
        var depth = AddSlider(2, "DigDepth", "Depth per application", 0.25, 5, 0.25, 1);
        var reset = OverlayTheme.OverlayButton("ResetTerrain", "Reset terrain");
        reset.Click += (_, _) => Host.Viewport.ResetTerrainEdits();
        reset.HorizontalAlignment = HorizontalAlignment.Right;
        ToolTip.SetTip(reset, "Restore the selected landscape to its original shape.");
        Grid.SetRow(reset, 3); Grid.SetColumnSpan(reset, 3);
        settings.Children.Add(reset);

        void SetDig(bool enabled) => Host.Viewport.SetDigTool(enabled, (float)radius.Value, (float)depth.Value);
        var dig = EditorControls.Toggle("Dig terrain", false, enabled =>
        {
            settings.IsVisible = enabled;
            SetDig(enabled);
        });
        dig.Name = "DigTerrain";
        SmallToggle(dig);
        ToolTip.SetTip(dig, "Lower the ground around the building in the preview.");
        radius.ValueChanged += (_, _) => SetDig(dig.IsChecked == true);
        depth.ValueChanged += (_, _) => SetDig(dig.IsChecked == true);
        toggle = dig;
        return settings;
    }

    ComboBox _terrainSelector = null!;

    void SelectTerrain(NativeViewerTerrainPreset preset) =>
        _terrainSelector.SelectedItem = _terrainSelector.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, preset));

    Control BuildTerrainControl(NativeViewerTerrainPreset initial)
    {
        static ComboBoxItem Option(string name, NativeViewerTerrainPreset preset, string description)
        {
            var item = new ComboBoxItem { Content = name, Tag = preset };
            ToolTip.SetTip(item, description);
            return item;
        }

        var terrain = new ComboBox
        {
            Name = "PreviewTerrain", FontSize = 12, MinWidth = 116, MinHeight = 29,
            Padding = new Thickness(9, 4), VerticalAlignment = VerticalAlignment.Center,
            Items =
            {
                Option("Grassy plain", NativeViewerTerrainPreset.BuildingPlain, "A grassy island with a level building site 50 m above the sea."),
                Option("Coastline", NativeViewerTerrainPreset.BuildingCoast, "A low island with a 300 m straight beach and a building site 4 m above the sea."),
                Option("Mountains", NativeViewerTerrainPreset.BuildingMountains, "A rocky ridge overlooks a level island building site 50 m above the sea."),
                Option("Straight border", NativeViewerTerrainPreset.BuildingBorder, "A straight national border crosses the level grassy building site."),
            },
        };
        EditorControls.Restyle(terrain);
        Avalonia.Automation.AutomationProperties.SetName(terrain, "Preview terrain");
        ToolTip.SetTip(terrain, "Choose an island in a 4 × 4 km sea. Each island has a 500 × 500 m level building area.");
        terrain.SelectionChanged += (_, _) =>
        {
            if (terrain.SelectedItem is not ComboBoxItem { Tag: NativeViewerTerrainPreset preset }) return;
            Host.SetTerrain(preset);
            SaveEditorState();
        };
        _terrainSelector = terrain;
        SelectTerrain(initial);
        return terrain;
    }

    Slider _previewTime = null!;
    ComboBox _previewSeason = null!;

    Control BuildEnvironmentControl(NativeViewerTerrainPreset initial)
    {
        static TextBlock Caption(string text) => new()
        {
            Text = text, Foreground = EditorTheme.Text, FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var clock = Caption("12:00");
        var time = _previewTime = new Slider
        {
            Name = "TimeOfDaySlider", Minimum = 0, Maximum = 24, Value = 12, Width = 140,
            MinHeight = 0, Height = 24, SmallChange = 0.25, LargeChange = 1,
            TickFrequency = 0.25, IsSnapToTickEnabled = true,
        };
        Avalonia.Automation.AutomationProperties.SetName(time, "Time of day");
        ToolTip.SetTip(time, "Change the sunlight in the viewport");
        time.ValueChanged += (_, _) =>
        {
            int minutes = (int)Math.Round(time.Value * 60);
            clock.Text = $"{minutes / 60:00}:{minutes % 60:00}";
            Host.SetTimeOfDay((float)time.Value);
            SaveEditorState();
        };

        static ComboBox Choice(string name, string label, string[] items)
        {
            var box = new ComboBox
            {
                Name = name, ItemsSource = items, SelectedIndex = 0, FontSize = 12, MinHeight = 27,
                Padding = new Thickness(6, 2), MinWidth = 118, VerticalAlignment = VerticalAlignment.Center,
            };
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            return box;
        }

        var season = _previewSeason = Choice("PreviewSeason", "Preview season", ["Spring", "Summer–fall", "Winter"]);
        season.SelectionChanged += (_, _) =>
        {
            if (season.SelectedIndex < 0) return;
            Host.SetSeason((NativeViewerSeason)season.SelectedIndex);
            SaveEditorState();
        };
        Host.Viewport.SiteHeightChanged += SaveEditorState;
        var flyout = new Flyout();
        var site = EditorControls.Button("Building site", () =>
        {
            flyout.Hide();
            ChangeBuildingSite();
        });
        site.Name = "BuildingSite";
        site.IsVisible = Host.Viewport.UsesGameRenderer;
        ToolTip.SetTip(site, "Move the building or change its grid size on this map.");
        var body = EditorControls.Vertical(
            EditorControls.Horizontal(Caption("Map"), BuildTerrainControl(initial), site),
            EditorControls.Horizontal(Caption("Time of day"), time, clock),
            EditorControls.Horizontal(Caption("Season"), season));
        var card = new Border { Background = EditorTheme.Panel, Padding = new Thickness(10), Child = body };
        EditorControls.Restyle(card);
        flyout.Content = card;
        var button = new DropDownButton
        {
            Name = "PreviewLighting", Content = "Environment", FontSize = 12,
            Padding = new Thickness(9, 5), MinHeight = 29,
            Background = EditorTheme.Button, Foreground = EditorTheme.ButtonText,
            Flyout = flyout,
        };
        EditorControls.Paint(button, EditorTheme.Button, EditorTheme.ButtonHover, EditorTheme.ButtonPressed,
            EditorTheme.ButtonText, EditorTheme.ButtonBorder);
        return button;
    }

    /// <summary>The snap step the tool state uses: the dropdown's step while the checkbox is on,
    /// else 0 (free placement).</summary>
    float SnapStepSetting => _snapEnabled.IsChecked == true && _snapBox.SelectedIndex >= 0 && _snapBox.SelectedIndex < SnapSteps.Length
        ? SnapSteps[_snapBox.SelectedIndex]
        : 0f;

    void ApplySnap()
    {
        if (_toolState != null) _toolState.SnapStep = SnapStepSetting;
    }

    /// <summary>Fired by <see cref="ToolState.Changed"/>; keeps the Roads panel in step with the
    /// tool's selection. The palettes it also used to highlight are gone (UI-R17).</summary>
    void OnToolChanged()
    {
        RebuildRoadsPanel();
    }

    void SetUndergroundView(bool on)
    {
        if (on) _digToggle.IsChecked = false;
        _digToggle.IsEnabled = !on && _workspaceMode != WorkspaceMode.WorldLight;
        if (_toolState != null) _toolState.UndergroundView = on;
        Host.Viewport.ShowUnderground = on;
        if (on) Host.Viewport.Fit();
    }
}
