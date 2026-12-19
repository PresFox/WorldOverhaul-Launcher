using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    readonly StackPanel _settings = new() { Spacing = 6 };
    bool _adjustingSettings;

    sealed class Setting : StackPanel
    {
        public WorldLightSlider Slider { get; }
        public string Label { get; set; }
        readonly TextBlock _caption = Heading("");
        readonly string _unit;
        public Setting(WorldLightIcons icons, string key, string label, string unit, int minimum, int maximum,
            Action<float> changed, bool fitCaption = false)
        {
            Label = label;
            _unit = unit;
            Slider = new WorldLightSlider(icons) { Name = "Lamp" + key, Maximum = maximum, Minimum = minimum };
            Avalonia.Automation.AutomationProperties.SetName(Slider, label);
            Children.Add(fitCaption ? new Viewbox
            {
                Child = _caption, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left,
            } : _caption);
            Children.Add(Slider);
            Slider.ValueChanged += (_, _) =>
            {
                UpdateLabel();
                changed((float)Slider.Value);
            };
            UpdateLabel();
        }
        public void UpdateLabel(string detail = "") => _caption.Text = $"{Label} · {Slider.Value:0.#}{_unit}{detail}";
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
        return _settings;
    }

    void BindSettings()
    {
        // Keep selection order. Only lamps sharing a named group share sliders.
        var sets = _selected.GroupBy(i =>
        {
            string group = Lamp(i).Group;
            return (Group: group, Single: group.Length == 0 ? i : -1);
        }).ToArray();
        var rows = _settings.Children;
        while (rows.Count > sets.Length) rows.RemoveAt(rows.Count - 1);
        for (int i = 0; i < sets.Length; ++i)
        {
            if (i == rows.Count) rows.Add(new LampSettings(this, i));
            var (group, single) = sets[i].Key;
            string? title = sets.Length == 1 ? null : single >= 0 ? $"Light #{single+1}" : group;
            ((LampSettings)rows[i]).ShowMembers(sets[i].ToArray(), title);
        }
        _settings.IsVisible = rows.Any(row => row.IsVisible);
    }

    void EndAdjustment()
    {
        _adjustingSettings = false;
        if (Pending) Commit();
    }

    void EditSettings(int[] members, Func<WorldLightLamp, WorldLightFixture, WorldLightLamp> change)
    {
        if (_selected.Count > 0 && !members.Contains(_selected[0])) MakeActive(members[0]);
        foreach (int i in members)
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

    sealed class LampSettings : StackPanel
    {
        readonly Dictionary<WorldLightMode, ToggleButton> _modes = [];
        readonly TextBlock _modeName = Heading("");
        readonly Border _colour = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(4) };
        readonly CheckBox _noShadows = new() { Content = "No shadows", FontSize = 12 };
        readonly TextBlock _title = Heading("");
        readonly Border _heading;
        readonly WorldLightPanel _panel;
        int[] _members = [];
        readonly WorldLightSlider _hue, _saturation;
        readonly Setting _strength, _spot, _width, _height, _rpm;

        public LampSettings(WorldLightPanel panel, int index)
        {
            _panel = panel;
            Spacing = 6;
            string suffix = index == 0 ? "" : $"_{index+1}";
            Name = "LampSettings" + suffix;
            _noShadows.Name = "LampNoShadows" + suffix;
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            _heading = new Border
            {
                Background = EditorTheme.SectionBody, BorderBrush = EditorTheme.CardBorder,
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(6, 1, 6, 4), Child = _title,
            };
            Children.Add(_heading);
            var icons = panel._icons;
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var mode in new[] { WorldLightMode.Off, WorldLightMode.Night, WorldLightMode.Always })
            {
                var button = new ToggleButton { Name = "LampMode" + mode + suffix };
                icons.Apply(button, "mode_" + mode.ToString().ToLowerInvariant(), mode.ToString(), ModeName(mode), 40);
                button.Click += (_, _) =>
                {
                    EditSelection((lamp, _) => lamp with { Mode = mode });
                    ShowMode();
                };
                _modes.Add(mode, button);
                modes.Children.Add(button);
            }

            _hue = new WorldLightSlider(icons, "hue") { Name = "LampHue" + suffix, Maximum = 360 };
            _saturation = new WorldLightSlider(icons, "white") { Name = "LampSaturation" + suffix, Maximum = 100 };
            Avalonia.Automation.AutomationProperties.SetName(_hue, "Hue");
            Avalonia.Automation.AutomationProperties.SetName(_saturation, "Saturation");
            _hue.ValueChanged += (_, _) => SetColour();
            _saturation.ValueChanged += (_, _) => SetColour();
            _colour.Child = new Image { Source = icons.Picture("swatch_frame"), Stretch = Stretch.Fill };
            var tones = new StackPanel { Children = { _hue, _saturation } };
            var colour = new StackPanel { Children = { Heading("Colour"), Row("*,Auto", tones, _colour) } };
            Children.Add(Row("137,*", EditorControls.Vertical(_modeName, modes), colour));

            _strength = new(icons, "Strength" + suffix, "Strength", "%", 0, 100, percent =>
            {
                EditSelection((lamp, fixture) =>
                {
                    float cap = _panel._catalogue.Settings.MaximumStrength(fixture.Size, _panel.Placed);
                    return cap > 0 ? lamp with { Strength = cap * percent / 100f } : lamp;
                });
                if (!_panel._binding) ShowStrength();
            }, fitCaption: true);
            _spot = new(icons, "Spot" + suffix, "Spot beam", "°", 5, 179, value =>
                EditSelection((lamp, f) => f.Shape == WorldLightShape.Spot ? lamp with { Angle = new(value) } : lamp));
            _width = new(icons, "Horizontal" + suffix, "Beam width", "°", 5, 179, value => ChangeFlood(value, false));
            _height = new(icons, "Vertical" + suffix, "Beam height", "°", 5, 179, value => ChangeFlood(value, true));
            _rpm = new(icons, "Rpm" + suffix, "Rotation", " rpm", -120, 120, value =>
                EditSelection((lamp, f) => f.Mount == WorldLightMount.PanRotate ? lamp with { TurnsPerMinute = value } : lamp));
            _rpm.Slider.TickFrequency = _rpm.Slider.SmallChange = .5;
            ToolTip.SetTip(_rpm, "Rotating fixtures turn in the game. The editor shows the starting angle.");
            ToolTip.SetTip(_noShadows, "Only terrain blocks this light.");
            _noShadows.IsCheckedChanged += (_, _) =>
            {
                if (_noShadows.IsChecked is bool value) EditSelection((lamp, _) => lamp with { NoShadows = value });
            };
            Children.Add(Row("*,*", _spot, _strength));
            Children.Add(Row("*,*", _width, _height));
            Children.Add(Row("*,*", _rpm, _noShadows));
        }

        public void ShowMembers(int[] members, string? title)
        {
            _members = members;
            _heading.IsVisible = title != null;
            _title.Text = title;
            ToolTip.SetTip(_title, title);
            IsVisible = _members.All(i => _panel.Fixture(i)?.GetVariant(_panel.Era) != null);
            if (!IsVisible) return;
            IsEnabled = _members.All(_panel.Editable);
            ShowMode();
            var shadows = _members.Select(i => _panel.Lamp(i).NoShadows).Distinct().ToArray();
            _noShadows.IsChecked = shadows.Length == 1 ? shadows[0] : null;
            var settings = _panel._catalogue.Settings;
            _strength.IsEnabled = _members.Any(i => settings.MaximumStrength(_panel.Fixture(i)!.Size, _panel.Placed) > 0);
            _strength.Set(_members.Average(i => settings.PlacementPercent(_panel.Lamp(i).Strength, _panel.Fixture(i)!.Size, _panel.Placed)), 100);
            ShowStrength();
            var rotating = _members.Where(i => _panel.Fixture(i)!.Mount == WorldLightMount.PanRotate).ToArray();
            _rpm.IsVisible = rotating.Length > 0;
            if (_rpm.IsVisible) _rpm.Set(rotating.Average(i => _panel.Lamp(i).TurnsPerMinute), 120);
            var spots = _members.Where(i => _panel.Fixture(i)!.Shape == WorldLightShape.Spot).ToArray();
            var floods = _members.Where(i => _panel.Fixture(i)!.Shape == WorldLightShape.Flood).ToArray();
            _spot.Label = floods.Length > 0 ? "Spot beam" : "Beam width";
            BindBeam(_spot, spots);
            BindBeam(_width, floods);
            BindBeam(_height, floods, vertical: true);
            // A point or flood has no spot control. Use that space for the strength track.
            Grid.SetColumn(_strength, spots.Length > 0 ? 1 : 0);
            Grid.SetColumnSpan(_strength, spots.Length > 0 ? 1 : 2);
            _strength.Margin = new Thickness(spots.Length > 0 ? 7 : 0, 0, 0, 0);
            Grid.SetColumn(_noShadows, rotating.Length > 0 ? 1 : 0);
            _noShadows.Margin = new Thickness(rotating.Length > 0 ? 7 : 0, 0, 0, 0);
            if (_width.Parent is Grid floodRow) floodRow.IsVisible = floods.Length > 0;
            var colors = _members.Select(i => _panel.Lamp(i).Color).ToArray();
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
                var v = _panel.Fixture(i)!.GetVariant(_panel.Era)!;
                return (vertical ? v.VerticalAngle : v.HorizontalAngle) ?? 5;
            }
            float Current(int i)
            {
                var angle = _panel.Lamp(i).Angle;
                bool flood = _panel.Fixture(i)!.Shape == WorldLightShape.Flood;
                if (flood != (angle?.Vertical != null)) return Maximum(i);
                return Math.Min((vertical ? angle?.Vertical : angle?.Horizontal) ?? Maximum(i), Maximum(i));
            }
            control.Set(indices.Average(Current), Math.Max(5, indices.Max(Maximum)));
        }

        void ChangeFlood(float value, bool vertical) => EditSelection((lamp, fixture) =>
        {
            if (fixture.Shape != WorldLightShape.Flood || fixture.GetVariant(_panel.Era) is not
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
            var modes = _members.Select(i => _panel.Lamp(i).Mode).Distinct().ToArray();
            _modeName.Text = "Mode · " + (modes.Length == 1 ? ModeName(modes[0]) : "Mixed");
            foreach (var (value, button) in _modes) button.IsChecked = modes.Length == 1 && modes[0] == value;
        }

        void ShowStrength()
        {
            var settings = _panel._catalogue.Settings;
            // Report the full reach even when the aiming guide ends at a nearby wall.
            var readings = _members.Select(i =>
            {
                var size = _panel.Fixture(i)!.Size;
                float effective = settings.EffectiveStrength(_panel.Lamp(i).Strength, size, _panel.Era, _panel.Placed);
                float reach = MathF.Sqrt(Math.Max(0, effective / .3f - 1));
                return (Reach: reach, Tip: $"#{i+1} · {effective:0.##} of {settings.MaximumStrength(size, _panel.Era):0.##} · Reach {reach:0.#} m");
            }).ToArray();
            string near = readings.Min(r => r.Reach).ToString("0.#");
            string far = readings.Max(r => r.Reach).ToString("0.#");
            _strength.UpdateLabel(near == far ? $" · {near} m" : $" · {near}–{far} m");
            ToolTip.SetTip(_strength, string.Join("\n", readings.Select(r => r.Tip)));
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

        void EditSelection(Func<WorldLightLamp, WorldLightFixture, WorldLightLamp> change)
        {
            if (_panel._binding || !IsEnabled || !IsVisible || Parent == null) return;
            _panel.EditSettings(_members, change);
        }
    }
}
