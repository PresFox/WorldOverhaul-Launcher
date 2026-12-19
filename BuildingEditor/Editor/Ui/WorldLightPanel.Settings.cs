using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    readonly Dictionary<WorldLightMode, ToggleButton> _modes = [];
    readonly TextBlock _modeName = Heading("");
    readonly Border _colour = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(4) };
    readonly CheckBox _noShadows = new() { Name = "LampNoShadows", Content = "No shadows", FontSize = 12 };
    readonly StackPanel _settings = new() { Spacing = 6 };
    bool _adjustingSettings;
    WorldLightSlider _hue = null!, _saturation = null!;
    Setting _strength = null!, _spot = null!, _width = null!, _height = null!, _rpm = null!;

    sealed class Setting : StackPanel
    {
        public WorldLightSlider Slider { get; }
        public string Label { get; set; }
        readonly TextBlock _caption = Heading("");
        readonly string _unit;
        public Setting(WorldLightIcons icons, string key, string label, string unit, int minimum, int maximum,
            Action<float> changed)
        {
            Label = label;
            _unit = unit;
            Slider = new WorldLightSlider(icons) { Name = "Lamp" + key, Maximum = maximum, Minimum = minimum };
            Avalonia.Automation.AutomationProperties.SetName(Slider, label);
            Children.Add(_caption);
            Children.Add(Slider);
            Slider.ValueChanged += (_, _) =>
            {
                UpdateLabel();
                changed((float)Slider.Value);
            };
            UpdateLabel();
        }
        void UpdateLabel() => _caption.Text = $"{Label} · {Slider.Value:0.#}{_unit}";
        public void Set(double value, double maximum)
        {
            Slider.Maximum = maximum;
            Slider.Value = value;
            UpdateLabel();
        }
    }

    Control BuildSettings()
    {
        // A whole slider gesture is one undo step. Keyboard changes and toggle
        // clicks can commit at once without waiting for a separate panel action.
        _settings.AddHandler(PointerPressedEvent, (_, _) => _adjustingSettings = true,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _settings.AddHandler(PointerReleasedEvent, (_, _) => EndAdjustment(), handledEventsToo: true);
        _settings.AddHandler(PointerCaptureLostEvent, (_, _) => EndAdjustment(), handledEventsToo: true);
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var mode in new[] { WorldLightMode.Off, WorldLightMode.Night, WorldLightMode.Always })
        {
            var button = new ToggleButton { Name = "LampMode" + mode };
            _icons.Apply(button, "mode_" + mode.ToString().ToLowerInvariant(), mode.ToString(), ModeName(mode), 40);
            button.Click += (_, _) =>
            {
                EditSelection((lamp, _) => lamp with { Mode = mode });
                ShowMode();
            };
            _modes.Add(mode, button);
            modes.Children.Add(button);
        }

        _hue = new WorldLightSlider(_icons, "hue") { Name = "LampHue", Maximum = 360 };
        _saturation = new WorldLightSlider(_icons, "white") { Name = "LampSaturation", Maximum = 100 };
        Avalonia.Automation.AutomationProperties.SetName(_hue, "Hue");
        Avalonia.Automation.AutomationProperties.SetName(_saturation, "Saturation");
        _hue.ValueChanged += (_, _) => SetColour();
        _saturation.ValueChanged += (_, _) => SetColour();
        _colour.Child = new Image { Source = _icons.Picture("swatch_frame"), Stretch = Stretch.Fill };
        var tones = new StackPanel { Children = { _hue, _saturation } };
        var colour = new StackPanel { Children = { Heading("Colour"), Row("*,Auto", tones, _colour) } };
        _settings.Children.Add(Row("137,*", EditorControls.Vertical(_modeName, modes), colour));

        _strength = new(_icons, "Strength", "Strength", "%", 0, 100, percent =>
        {
            EditSelection((lamp, fixture) =>
            {
                float cap = _catalogue.Settings.MaximumStrength(fixture.Size, Placed);
                return cap > 0 ? lamp with { Strength = cap * percent / 100f } : lamp;
            });
            if (!_binding) ShowStrength();
        });
        _spot = new(_icons, "Spot", "Spot beam", "°", 5, 179, value =>
            EditSelection((lamp, f) => f.Shape == WorldLightShape.Spot ? lamp with { Angle = new(value) } : lamp));
        _width = new(_icons, "Horizontal", "Beam width", "°", 5, 179, value => ChangeFlood(value, false));
        _height = new(_icons, "Vertical", "Beam height", "°", 5, 179, value => ChangeFlood(value, true));
        _rpm = new(_icons, "Rpm", "Rotation", " rpm", -120, 120, value =>
            EditSelection((lamp, f) => f.Mount == WorldLightMount.PanRotate ? lamp with { TurnsPerMinute = value } : lamp));
        _rpm.Slider.TickFrequency = _rpm.Slider.SmallChange = .5;
        ToolTip.SetTip(_rpm, "Rotating fixtures turn in the game. The editor shows the starting angle.");
        ToolTip.SetTip(_noShadows, "Only terrain blocks this light.");
        _noShadows.IsCheckedChanged += (_, _) =>
        {
            if (_noShadows.IsChecked is bool value) EditSelection((lamp, _) => lamp with { NoShadows = value });
        };
        _settings.Children.Add(Row("*,*", _spot, _strength));
        _settings.Children.Add(Row("*,*", _width, _height));
        _settings.Children.Add(Row("*,*", _rpm, _noShadows));
        return _settings;
    }

    void BindSettings()
    {
        _settings.IsVisible = _selected.Count > 0 && _selected.All(i => Fixture(i)?.GetVariant(Era) != null);
        if (!_settings.IsVisible) return;
        _settings.IsEnabled = _selected.All(Editable);
        ShowMode();
        var shadows = _selected.Select(i => Lamp(i).NoShadows).Distinct().ToArray();
        _noShadows.IsChecked = shadows.Length == 1 ? shadows[0] : null;
        var settings = _catalogue.Settings;
        _strength.IsEnabled = _selected.Any(i => settings.MaximumStrength(Fixture(i)!.Size, Placed) > 0);
        _strength.Set(_selected.Average(i => settings.PlacementPercent(Lamp(i).Strength, Fixture(i)!.Size, Placed)), 100);
        ShowStrength();
        var rotating = _selected.Where(i => Fixture(i)!.Mount == WorldLightMount.PanRotate).ToArray();
        _rpm.IsVisible = rotating.Length > 0;
        if (_rpm.IsVisible) _rpm.Set(rotating.Average(i => Lamp(i).TurnsPerMinute), 120);
        var spots = _selected.Where(i => Fixture(i)!.Shape == WorldLightShape.Spot).ToArray();
        var floods = _selected.Where(i => Fixture(i)!.Shape == WorldLightShape.Flood).ToArray();
        _spot.Label = floods.Length > 0 ? "Spot beam" : "Beam width";
        BindBeam(_spot, spots);
        BindBeam(_width, floods);
        BindBeam(_height, floods, vertical: true);
        // A point or flood has no spot control. Use that space for the strength track.
        SetColumn(_strength, spots.Length > 0 ? 1 : 0);
        SetColumnSpan(_strength, spots.Length > 0 ? 1 : 2);
        _strength.Margin = new Thickness(spots.Length > 0 ? 7 : 0, 0, 0, 0);
        SetColumn(_noShadows, rotating.Length > 0 ? 1 : 0);
        _noShadows.Margin = new Thickness(rotating.Length > 0 ? 7 : 0, 0, 0, 0);
        if (_width.Parent is Grid floodRow) floodRow.IsVisible = floods.Length > 0;
        var colors = _selected.Select(i => Lamp(i).Color).ToArray();
        double red = Math.Round(colors.Average(c => c.R), MidpointRounding.AwayFromZero);
        double green = Math.Round(colors.Average(c => c.G), MidpointRounding.AwayFromZero);
        double blue = Math.Round(colors.Average(c => c.B), MidpointRounding.AwayFromZero);
        double peak = Math.Max(red, Math.Max(green, blue));
        double span = peak - Math.Min(red, Math.Min(green, blue));
        double sector = span == 0 ? 0 : peak == red ? (green - blue) / span :
            peak == green ? (blue - red) / span + 2 : (red - green) / span + 4;
        _hue.Value = (sector < 0 ? sector + 6 : sector) * 60;
        _saturation.Value = peak == 0 ? 0 : span / peak * 100;
        SetColour();
    }

    void BindBeam(Setting control, int[] indices, bool vertical = false)
    {
        control.IsVisible = indices.Length > 0;
        if (!control.IsVisible) return;
        float Maximum(int i)
        {
            var v = Fixture(i)!.GetVariant(Era)!;
            return (vertical ? v.VerticalAngle : v.HorizontalAngle) ?? 5;
        }
        float Current(int i)
        {
            var angle = Lamp(i).Angle;
            bool flood = Fixture(i)!.Shape == WorldLightShape.Flood;
            if (flood != (angle?.Vertical != null)) return Maximum(i);
            return Math.Min((vertical ? angle?.Vertical : angle?.Horizontal) ?? Maximum(i), Maximum(i));
        }
        control.Set(indices.Average(Current), Math.Max(5, indices.Max(Maximum)));
    }

    void ChangeFlood(float value, bool vertical) => EditSelection((lamp, fixture) =>
    {
        if (fixture.Shape != WorldLightShape.Flood || fixture.GetVariant(Era) is not
            { HorizontalAngle: float width, VerticalAngle: float height }) return lamp;
        var existing = lamp.Angle is { Vertical: not null } angle ? angle : new WorldLightAngle(width, height);
        return lamp with { Angle = vertical ? existing with { Vertical = value } : existing with { Horizontal = value } };
    });

    static string ModeName(WorldLightMode mode) => mode switch
    {
        WorldLightMode.Night => "At night", WorldLightMode.Always => "Day and night", _ => "Off"
    };

    void ShowMode()
    {
        var modes = _selected.Select(i => Lamp(i).Mode).Distinct().ToArray();
        _modeName.Text = "Mode · " + (modes.Length == 1 ? ModeName(modes[0]) : "Mixed");
        foreach (var (value, button) in _modes) button.IsChecked = modes.Length == 1 && modes[0] == value;
    }

    void ShowStrength()
    {
        var settings = _catalogue.Settings;
        ToolTip.SetTip(_strength, string.Join("\n", _selected.Select(i =>
        {
            var size = Fixture(i)!.Size;
            float effective = settings.EffectiveStrength(Lamp(i).Strength, size, Era, Placed);
            float reach = MathF.Sqrt(Math.Max(0, effective / .3f - 1));
            return $"#{i+1} · {effective:0.##} of {settings.MaximumStrength(size, Era):0.##} · Reach {reach:0.#} m";
        })));
    }

    // Same hue and white ramps as worldLight's lamp_controls.cpp. Intensity is independent.
    void SetColour()
    {
        WorldLightColor Colour(double saturation)
        {
            byte Channel(double offset)
            {
                double k = (_hue.Value / 60 + offset) % 6;
                double away = Math.Clamp(Math.Min(k, 4 - k), 0, 1);
                return (byte)Math.Round(255 * (1 - saturation / 100 * away), MidpointRounding.AwayFromZero);
            }
            return new(Channel(5), Channel(3), Channel(1));
        }
        var hue = Colour(100);
        _saturation.SetHue(Color.FromRgb(hue.R, hue.G, hue.B));
        var color = Colour(_saturation.Value);
        _colour.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        ToolTip.SetTip(_colour, $"RGB · {color.R} · {color.G} · {color.B}");
        EditSelection((lamp, _) => lamp with { Color = color });
    }

    void EndAdjustment()
    {
        _adjustingSettings = false;
        if (Pending) Commit();
    }

    void EditSelection(Func<WorldLightLamp, WorldLightFixture, WorldLightLamp> change)
    {
        if (_binding || !_settings.IsEnabled || !_settings.IsVisible) return;
        foreach (int i in _selected)
        {
            var lamp = Lamp(i);
            var next = change(lamp, Fixture(i)!);
            if (next != lamp) _drafts[i] = next;
        }
        if (_placementIndex == null) _error.IsVisible = false;
        if (!_adjustingSettings && Pending) { Commit(); return; }
        Actions();
        PreviewScene();
    }
}
