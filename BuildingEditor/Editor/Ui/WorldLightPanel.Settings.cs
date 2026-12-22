using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    LampSettings _settings = null!;
    bool _adjustingSettings;
    readonly DispatcherTimer _rotationTimer = new() { Interval = TimeSpan.FromSeconds(1d / 30) };
    readonly Dictionary<int, double> _rotationDegrees = [];
    long _rotationTime;
    Button _testRotation = null!;

    void ToggleRotation()
    {
        if (_rotationTimer.IsEnabled) { StopRotation(); return; }
        if (!PreviewActive || _placementIndex != null || _slide != null) return;
        foreach (int i in ControlTargets())
            if (Fixture(i)?.Mount == WorldLightMount.PanRotate) _rotationDegrees[i] = 0;
        if (_rotationDegrees.Count == 0) return;
        _rotationTime = Stopwatch.GetTimestamp();
        _testRotation.Content = "Stop rotation";
        _rotationTimer.Start();
        PreviewScene();
    }

    void AdvanceRotation()
    {
        if (!_rotationTimer.IsEnabled) return;
        if (!PreviewActive || !IsEffectivelyVisible) { StopRotation(); return; }
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(_rotationTime, now).TotalSeconds;
        _rotationTime = now;
        // Integrate signed rpm, so changing speed never jumps back to the starting angle.
        foreach (int i in _rotationDegrees.Keys)
            _rotationDegrees[i] = (_rotationDegrees[i] + Lamp(i).TurnsPerMinute * 6 * seconds) % 360;
        PreviewScene();
    }

    void StopRotation(bool redraw = true)
    {
        if (!_rotationTimer.IsEnabled) return;
        _rotationTimer.Stop();
        _rotationDegrees.Clear();
        _testRotation.Content = "Test rotation";
        if (!redraw) return;
        if (PreviewActive) { _settings.UpdateRotationButton(); PreviewScene(); }
        else PublishFixtures();
    }

    sealed class Setting : StackPanel
    {
        public WorldLightSlider Slider { get; }
        public string Label { get; set; }
        readonly TextBlock _caption = Heading("");
        readonly string _unit;
        public Setting(WorldLightIcons icons, string key, string label, string unit, double minimum, double maximum,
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
        public void SetSeconds(float[] times, double minimum, double maximum, double step, bool held)
        {
            // Different periods in one group can clamp the same gesture to
            // different values. Keep the thumb under the pointer until release.
            double average = times.Average();
            if (!held)
            {
                Slider.Minimum = minimum;
                Slider.Maximum = maximum;
                Slider.TickFrequency = Slider.SmallChange = step;
                Slider.Value = average;
            }
            string value = times.Max() - times.Min() > .001f ? "Mixed" : $"{average:0.###} s";
            _caption.Text = $"{Label} · {value}";
        }
        public void Set(double value, double maximum)
        {
            Slider.Maximum = maximum;
            Slider.Value = value;
            UpdateLabel();
        }
        public void SetAngle(float value, WorldLightTurnLimit? limit)
        {
            IsVisible = limit.HasValue;
            if (limit is not { } axis) return;
            Slider.Minimum = axis.Min;
            Set(value, axis.Max);
            ToolTip.SetTip(this, $"{Label} · {axis.Min:0.#}° to {axis.Max:0.#}°");
        }
    }

    Control BuildSettings()
    {
        _testRotation = EditorControls.Button("Test rotation", ToggleRotation);
        _testRotation.Name = "LampTestRotation";
        _testRotation.HorizontalAlignment = HorizontalAlignment.Stretch;
        _testRotation.HorizontalContentAlignment = HorizontalAlignment.Center;
        _rotationTimer.Tick += (_, _) => AdvanceRotation();
        _settings = new LampSettings(this) { IsVisible = false };
        // A whole slider gesture is one undo step. Keyboard changes and toggle
        // clicks can commit at once without waiting for a separate panel action.
        _settings.AddHandler(PointerPressedEvent, (_, _) => _adjustingSettings = true,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _settings.AddHandler(PointerReleasedEvent, (_, _) => EndAdjustment(), handledEventsToo: true);
        _settings.AddHandler(PointerCaptureLostEvent, (_, _) => EndAdjustment(), handledEventsToo: true);
        return _settings;
    }

    // Selection keeps beams visible. Only selected members of the active named
    // group share controls. Ungrouped lamps are always independent.
    int[] ControlTargets()
    {
        if (_selected.Count == 0) return [];
        int active = _selected[0];
        string group = Lamp(active).Group;
        if (group.Length == 0 || _placementIndex != null) return [active];
        return _selected.Where(i => Lamp(i).Group == group).ToArray();
    }

    void BindSettings()
    {
        var targets = ControlTargets();
        if (targets.Length == 0) { _settings.IsVisible = false; return; }
        string? title = targets.Length > 1 ? $"{Lamp(targets[0]).Group} · {targets.Length} lights" : null;
        _settings.ShowMembers(targets, title);
    }

    void EndAdjustment()
    {
        _adjustingSettings = false;
        if (Pending) Commit();
        _settings.EndDrag();
    }

    void EditSettings(int[] members, Func<int, WorldLightLamp, WorldLightLamp> change)
    {
        foreach (int i in members)
        {
            var lamp = Lamp(i);
            var next = change(i, lamp);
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
        readonly CheckBox _farLight = new() { Name = "LampFarLight", Content = "Far light", FontSize = 12 };
        readonly CheckBox _blink = new() { Name = "LampBlink", Content = "Blink", FontSize = 12 };
        readonly TextBlock _title = Heading("");
        readonly Border _heading;
        readonly WorldLightPanel _panel;
        int[] _members = [];
        readonly WorldLightSlider _hue, _saturation;
        readonly Setting _strength, _spot, _width, _height, _tilt, _rotation, _rpm;
        readonly Grid _aim;
        WorldLightBeam[]? _beforeAimDrag;
        readonly Setting _every, _litFor, _start;
        readonly Grid _timing;
        Dictionary<int, WorldLightBlink?>? _beforeBlinkDrag;

        public LampSettings(WorldLightPanel panel)
        {
            _panel = panel;
            Spacing = 6;
            Name = "LampSettings";
            _noShadows.Name = "LampNoShadows";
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
                var button = new ToggleButton { Name = "LampMode" + mode };
                icons.Apply(button, "mode_" + mode.ToString().ToLowerInvariant(), mode.ToString(), ModeName(mode), 40);
                button.Click += (_, _) =>
                {
                    EditSelection((lamp, _) => lamp with { Mode = mode });
                    ShowMode();
                };
                _modes.Add(mode, button);
                modes.Children.Add(button);
            }

            _hue = new WorldLightSlider(icons, "hue") { Name = "LampHue", Maximum = 360 };
            _saturation = new WorldLightSlider(icons, "white") { Name = "LampSaturation", Maximum = 100 };
            Avalonia.Automation.AutomationProperties.SetName(_hue, "Hue");
            Avalonia.Automation.AutomationProperties.SetName(_saturation, "Saturation");
            _hue.ValueChanged += (_, _) => SetColour();
            _saturation.ValueChanged += (_, _) => SetColour();
            _colour.Child = new Image { Source = icons.Picture("swatch_frame"), Stretch = Stretch.Fill };
            var tones = new StackPanel { Children = { _hue, _saturation } };
            var colour = new StackPanel { Children = { Heading("Colour"), Row("*,Auto", tones, _colour) } };
            Children.Add(Row("137,*", EditorControls.Vertical(_modeName, modes), colour));

            _strength = new(icons, "Strength", "Strength", "%", 0, 100, percent =>
            {
                EditSelection((lamp, fixture) =>
                {
                    float cap = _panel._catalogue.Settings.MaximumStrength(fixture.Size, _panel.Placed, lamp.FarLight);
                    return cap > 0 ? lamp with { Strength = cap * (percent / 100f) } : lamp;
                });
            }, fitCaption: true);
            _spot = new(icons, "Spot", "Spot beam", "°", 5, 179, value =>
                EditSelection((lamp, f) => f.Shape == WorldLightShape.Spot ? lamp with { Angle = new(value) } : lamp));
            _width = new(icons, "Horizontal", "Beam width", "°", 5, 179, value => ChangeFlood(value, false));
            _height = new(icons, "Vertical", "Beam height", "°", 5, 179, value => ChangeFlood(value, true));
            _tilt = new(icons, "Tilt", "Tilt", "°", -90, 90, value => ChangeAim(value, tilt: true));
            _rotation = new(icons, "Rotation", "Rotation", "°", 0, 360, value => ChangeAim(value, tilt: false));
            foreach (var angle in new[] { _tilt, _rotation })
                angle.Slider.TickFrequency = angle.Slider.SmallChange = .1;
            _aim = Row("*,*", _tilt, _rotation);
            _rpm = new(icons, "Rpm", "Rotation speed", " rpm", -120, 120, value =>
                EditSelection((lamp, f) => f.Mount == WorldLightMount.PanRotate ? lamp with { TurnsPerMinute = value } : lamp),
                fitCaption: true);
            _rpm.Slider.TickFrequency = _rpm.Slider.SmallChange = .5;
            ToolTip.SetTip(_rpm, "Turns per minute. Negative speeds reverse the direction. Zero holds the head still.");
            ToolTip.SetTip(_noShadows, "Only terrain blocks this light.");
            _noShadows.IsCheckedChanged += (_, _) =>
            {
                if (_noShadows.IsChecked is bool value)
                    EditSelection((lamp, f) => f.Size == WorldLightSize.Bulb ? lamp : lamp with { NoShadows = value });
            };
            ToolTip.SetTip(_farLight, $"Reach up to 1 km. The first {WorldLightPreview.FarLightSlots} far lights in the world use the extended range. Others shine as ordinary lights.");
            _farLight.IsCheckedChanged += (_, _) =>
            {
                if (_panel._binding || _farLight.IsChecked is not bool enabled) return;
                EditSelection((lamp, fixture) => fixture.Size == WorldLightSize.Bulb ? lamp :
                    _panel._catalogue.Settings.WithFarLight(lamp, fixture.Size, _panel.Placed, enabled));
                // Re-read the percentage and enabled state, including a zero cap,
                // without applying the group's average to individual lamps.
                _panel._binding = true;
                try { BindStrength(); }
                finally { _panel._binding = false; }
            };
            Children.Add(Row("*,*", _spot, _strength));
            Children.Add(Row("*,*", _width, _height));
            Children.Add(_aim);
            Children.Add(Row("*,*", _rpm, panel._testRotation));
            ToolTip.SetTip(_blink, "Synchronise this light with the shared clock. Switch off to shine steadily.");
            _blink.IsCheckedChanged += (_, _) =>
            {
                if (_blink.IsChecked is bool enabled)
                    EditBlink(old => enabled ? old ?? new WorldLightBlink(1f) : null);
            };
            _every = new(icons, "BlinkEvery", "Every", " s", 0, 10, seconds =>
                EditBlink(old => seconds < .05f ? null : old is { } b
                    ? new WorldLightBlink(seconds, Math.Min(seconds, b.LitFor), b.Start % seconds)
                    : new WorldLightBlink(seconds), _every), fitCaption: true);
            _litFor = new(icons, "BlinkLitFor", "Lit for", " s", .05, 10, seconds =>
                EditBlink(old => old is { } b ? b with { LitFor = Math.Min(seconds, b.Every) } : null, _litFor), fitCaption: true);
            _start = new(icons, "BlinkStart", "Start", " s", 0, 10, seconds =>
                EditBlink(old => old is { } b ? b with { Start = seconds % b.Every } : null, _start), fitCaption: true);
            ToolTip.SetTip(_every, "Seconds between flashes on the shared clock. Zero makes the light steady.");
            ToolTip.SetTip(_litFor, "Seconds the light stays on during each cycle.");
            ToolTip.SetTip(_start, "Seconds after each cycle begins. Stagger matching lights to make a chase.");
            Children.Add(Row("1.25*,*,*", _noShadows, _farLight, _blink));
            _timing = Row("*,*,*", _every, _litFor, _start);
            Children.Add(_timing);
        }

        public void UpdateRotationButton()
        {
            bool running = _panel._rotationTimer.IsEnabled;
            bool hasSpeed = _members.Any(i => _panel.Fixture(i)?.Mount == WorldLightMount.PanRotate &&
                _panel.Lamp(i).TurnsPerMinute != 0);
            _panel._testRotation.IsEnabled = running || (_panel._placementIndex == null && hasSpeed);
            ToolTip.SetTip(_panel._testRotation, running ? "Stop and restore the starting angle." :
                _panel._placementIndex != null ? "Place the light first." :
                hasSpeed ? "Preview this rotation without changing the saved aim." : "Choose a nonzero rotation speed first.");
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
            var fixtures = _members.Where(i => _panel.Fixture(i)!.Size != WorldLightSize.Bulb).ToArray();
            _noShadows.IsVisible = _farLight.IsVisible = fixtures.Length != 0;
            Grid.SetColumn(_blink, fixtures.Length == 0 ? 0 : 2);
            var shadows = fixtures.Select(i => _panel.Lamp(i).NoShadows).Distinct().ToArray();
            _noShadows.IsChecked = shadows.Length == 1 ? shadows[0] : null;
            var farLights = fixtures.Select(i => _panel.Lamp(i).FarLight).Distinct().ToArray();
            _farLight.IsChecked = farLights.Length == 1 ? farLights[0] : null;
            _beforeBlinkDrag = null;
            _beforeAimDrag = null;
            BindBlink();
            BindStrength();
            var variant = _panel.Fixture(members[0])!.GetVariant(_panel.Era)!;
            var turn = WorldLightBeam.HeldTurn(variant, _panel.Lamp(members[0]));
            _tilt.SetAngle(turn.Y, variant.Pitch);
            _rotation.SetAngle(turn.X, variant.Yaw);
            _aim.IsVisible = _tilt.IsVisible || _rotation.IsVisible;
            Grid.SetColumnSpan(_tilt, _rotation.IsVisible ? 1 : 2);
            var rotating = _members.Where(i => _panel.Fixture(i)!.Mount == WorldLightMount.PanRotate).ToArray();
            _rpm.IsVisible = rotating.Length > 0;
            if (_rpm.Parent is Grid rotationRow) rotationRow.IsVisible = _rpm.IsVisible;
            if (_rpm.IsVisible) _rpm.Set(rotating.Average(i => _panel.Lamp(i).TurnsPerMinute), 120);
            UpdateRotationButton();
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

        // The active head leads, just as when dragging its beam. Use the same group
        // even with the guides hidden, and keep each starting pose across a drag.
        WorldLightBeam[] AimStart(int active)
        {
            var lamp = _panel.Lamp(active);
            IEnumerable<int> indices = lamp.Group.Length == 0 || _panel._placementIndex != null
                ? [active]
                : _panel.PreviewLamps().Where(p => p.Lamp.Group == lamp.Group).Select(p => p.Index);
            return indices.Select(i => WorldLightBeam.Create(i, _panel.Lamp(i), _panel._catalogue,
                _panel.Era, _panel.Placed)).OfType<WorldLightBeam>().ToArray();
        }

        void ChangeAim(float degrees, bool tilt)
        {
            if (_panel._binding || !IsEnabled || !IsVisible || Parent == null || _members.Length == 0) return;
            _panel.StopRotation(redraw: false);
            int active = _members[0];
            var start = _beforeAimDrag ?? AimStart(active);
            if (start.FirstOrDefault(b => b.Index == active) is not { } leader) return;
            if (_panel._adjustingSettings) _beforeAimDrag = start;
            var requested = tilt ? new Vector2(leader.Turn.X, degrees) : new Vector2(degrees, leader.Turn.Y);
            var turns = WorldLightBeam.Turns(start, active, requested);
            var changes = new Dictionary<int, Vector2>();
            foreach (var beam in start)
            {
                if (!turns.TryGetValue(beam.Index, out var next) || (!tilt && beam.Aim == null)) continue;
                var original = beam.Lamp.Turn;
                // Preserve the other axis, even if a different era limits its current pose.
                changes[beam.Index] = tilt
                    ? next.Turn.Y == beam.Turn.Y ? original : new(beam.Aim == null ? 0 : original.X, next.Turn.Y)
                    : next.Turn.X == beam.Turn.X ? original : new(next.Turn.X, original.Y);
            }
            _panel.EditSettings(changes.Keys.ToArray(), (i, lamp) => lamp with { Turn = changes[i] });
            UpdateRotationButton();
        }

        public void FollowBeam(IReadOnlyDictionary<int, Vector2> turns)
        {
            if (!IsVisible || _members.Length == 0 || _panel.Fixture(_members[0])?.GetVariant(_panel.Era) is not { } variant) return;
            int active = _members[0];
            var turn = turns.TryGetValue(active, out var moving) ? moving : WorldLightBeam.HeldTurn(variant, _panel.Lamp(active));
            bool binding = _panel._binding;
            _panel._binding = true;
            try { _tilt.Slider.Value = turn.Y; _rotation.Slider.Value = turn.X; }
            finally { _panel._binding = binding; }
        }

        void EditBlink(Func<WorldLightBlink?, WorldLightBlink?> change, Setting? slider = null)
        {
            if (_panel._binding || !IsEnabled || !IsVisible || Parent == null) return;
            // Dragging through a shorter cycle must not permanently truncate a flash
            // or wrap its start before the user reaches the intended duration.
            if (_panel._adjustingSettings)
                _beforeBlinkDrag ??= _members.ToDictionary(i => i, i => _panel.Lamp(i).Blink);
            _panel.EditSettings(_members, (i, lamp) => lamp with
            {
                Blink = change(_beforeBlinkDrag == null ? lamp.Blink : _beforeBlinkDrag[i])
            });
            BindBlink(_panel._adjustingSettings ? slider : null);
        }

        public void EndDrag()
        {
            _beforeAimDrag = null;
            if (_beforeBlinkDrag == null) return;
            _beforeBlinkDrag = null;
            if (_panel._selected.Count > 0) BindBlink();
        }

        void BindBlink(Setting? held = null)
        {
            bool binding = _panel._binding;
            _panel._binding = true;
            try
            {
                var all = _members.Select(i => _panel.Lamp(i).Blink).ToArray();
                var active = all.OfType<WorldLightBlink>().ToArray();
                _blink.IsChecked = active.Length == 0 ? false : active.Length == all.Length ? true : null;
                _timing.IsVisible = active.Length != 0 || _beforeBlinkDrag != null;
                if (!_timing.IsVisible) return;

                // Match worldLight's quarter-second rhythm and 50 ms flashes.
                // Keep longer or finer authored timings visible without changing the INI.
                var periods = all.Select(b => b?.Every ?? 0f).ToArray();
                double longest = periods.Max();
                _every.SetSeconds(periods, 0, Math.Max(10, longest), longest < .25 ? .05 : .25, held == _every);
                _litFor.IsVisible = _start.IsVisible = active.Length != 0;
                if (active.Length == 0) return;

                var durations = active.Select(b => b.LitFor).ToArray();
                var starts = active.Select(b => b.Start).ToArray();
                double litStep = longest <= .05f ? .01 : .05;
                double delayStep = longest <= .25 ? .01 : .25;
                double last = (Math.Ceiling(longest / delayStep - .00001) - 1) * delayStep;
                _litFor.SetSeconds(durations, Math.Min(litStep, durations.Min()), longest, litStep, held == _litFor);
                _start.SetSeconds(starts, 0, Math.Max(last, starts.Max()), delayStep, held == _start);
            }
            finally { _panel._binding = binding; }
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

        void BindStrength()
        {
            var settings = _panel._catalogue.Settings;
            _strength.IsEnabled = _members.Any(i =>
                settings.MaximumStrength(_panel.Fixture(i)!.Size, _panel.Placed, _panel.Lamp(i).FarLight) > 0);
            _strength.Set(_members.Average(i =>
            {
                var lamp = _panel.Lamp(i);
                return settings.PlacementPercent(lamp.Strength, _panel.Fixture(i)!.Size, _panel.Placed, lamp.FarLight);
            }), 100);
            ShowStrength();
        }

        void ShowStrength()
        {
            var settings = _panel._catalogue.Settings;
            var preview = _panel._blocks.Count >= WorldLightPreview.FarLightSlots
                ? _panel.PreviewLamps().ToDictionary(entry => entry.Index, entry => entry.Lamp) : null;
            // Report the full reach even when the aiming guide ends at a nearby wall.
            var readings = _members.Select(i =>
            {
                var fixture = _panel.Fixture(i)!;
                var authored = _panel.Lamp(i);
                var lamp = preview?.GetValueOrDefault(i) ?? authored;
                float effective = settings.EffectiveStrength(lamp.Strength, fixture.Size, _panel.Era, _panel.Placed, lamp.FarLight);
                float maximum = settings.MaximumStrength(fixture.Size, _panel.Era, lamp.FarLight);
                float reach = WorldLightBeam.LightReach(effective);
                string fallback = authored.FarLight && !lamp.FarLight ? " · Far light limit reached" : "";
                return (Reach: reach, Tip: $"#{i+1} · {effective:0.##} of {maximum:0.##} · Reach {reach:0.#} m{fallback}");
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
            _panel.EditSettings(_members, (i, lamp) => change(lamp, _panel.Fixture(i)!));
            ShowStrength();
            UpdateRotationButton();
        }
    }
}
