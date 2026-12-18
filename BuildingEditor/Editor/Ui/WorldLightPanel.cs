using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>One draft at a time. Apply, leaving the panel or saving commits it to the session.</summary>
internal sealed partial class WorldLightPanel : Grid
{
    readonly WorldLightCatalogue _catalogue;
    readonly Action _changed;
    readonly Action<Vector3?> _mount;
    readonly Action<string?> _previewScene;
    readonly ComboBox _lamps = Choice("LampSelection");
    readonly ComboBox _fixture = Choice("LampFixture");
    readonly ComboBox _era = Choice("LampEra");
    readonly ComboBox _mode = Choice("LampMode");
    readonly TextBox _strength = Field("Strength");
    readonly TextBox _group = Field("Group");
    readonly TextBox[] _position = [Field("X"), Field("Y"), Field("Z")];
    readonly TextBox[] _rotation = [Field("Yaw"), Field("Pitch"), Field("Roll")];
    readonly TextBox _swivel = Field("Swivel"), _tilt = Field("Tilt");
    readonly TextBox _horizontal = Field("Horizontal"), _vertical = Field("Vertical");
    readonly TextBox[] _rgb = [Field("Red"), Field("Green"), Field("Blue")];
    IEnumerable<TextBox> Fields => [.. _position, .. _rotation, .. _rgb, _strength, _group, _swivel, _tilt, _horizontal, _vertical];
    readonly TextBlock _count = EditorControls.Caption("");
    readonly TextBlock _notice = EditorControls.Caption("");
    readonly TextBlock _details = EditorControls.Label("");
    readonly TextBlock _power = EditorControls.Caption("");
    readonly TextBlock _limits = EditorControls.Caption("");
    readonly TextBlock _error = EditorControls.Label("");
    readonly Image _preview = new() { Width = 90, Height = 84, Stretch = Stretch.Uniform };
    readonly Border _colour = new() { CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
        BorderBrush = EditorTheme.InputBorder, Height = 29, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Button _new, _remove, _apply, _revert, _pick;
    readonly Grid _angles, _turn;
    readonly Control _body;
    readonly Control _verticalField, _swivelField;
    readonly TextBlock _horizontalName;
    readonly ScrollViewer _scroll;
    EditorSession? _session;
    BuildingDocument? _source;
    IReadOnlyList<WorldLightBlock> _blocks = [];
    int _index;
    bool _binding, _picking;
    public bool Pending { get; private set; }
    WorldLightBlock? Block => _index >= 0 && _index < _blocks.Count ? _blocks[_index] : null;
    WorldLightFixture? Fixture => _fixture.SelectedIndex >= 0 ? _catalogue.Fixtures[_fixture.SelectedIndex] : null;
    WorldLightEra Era => (WorldLightEra)Math.Max(0, _era.SelectedIndex);
    bool Writable => _session is { IsWritable: true, Mode: EditorMode.WorldOverhaul } &&
        (Block?.CanEdit ?? _blocks.Count < WorldLightBlocks.MaximumLamps) && _catalogue.Error == null;

    internal static ToggleButton ModeButton(Action select)
    {
        var bulb = new PathIcon
        {
            Data = Avalonia.Media.Geometry.Parse("M9,21 L15,21 L15,23 L9,23 Z M9,19 L9,17 C9,14 5,13 5,8 A7,7 0 1 1 19,8 C19,13 15,14 15,17 L15,19 Z"),
            Width = 22, Height = 26, Foreground = EditorTheme.ButtonText,
        };
        var button = new ToggleButton
        {
            Name = "ModeWorldLight", Width = 60, Height = 50, Padding = new Thickness(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    bulb,
                    new TextBlock { Text = "WorldLight", FontSize = 9, FontWeight = FontWeight.SemiBold },
                },
            },
        };
        ToolTip.SetTip(button, "Place and configure WorldLight fixtures");
        Avalonia.Automation.AutomationProperties.SetName(button, "WorldLight");
        button.IsCheckedChanged += (_, _) => bulb.Foreground = button.IsChecked == true ? Brush.Parse("#FFCE48") : EditorTheme.ButtonText;
        button.Click += (_, _) => select();
        return button;
    }

    public WorldLightPanel(WorldLightCatalogue catalogue, Action changed, Action<Vector3?> mount,
        BuildingViewport viewport, string gameRoot, Action<double> setHour)
    {
        Name = "WorldLightPanel";
        _catalogue = catalogue;
        _changed = changed;
        _mount = mount;
        _previewScene = viewport.SetLampPreview;
        viewport.BeamTool = _beams = new WorldLightBeamTool(viewport, gameRoot, Aim);
        _new = EditorControls.DarkButton("+ New lamp", () => Bind(_blocks.Count));
        _remove = EditorControls.DangerButton("Remove", Remove);
        _apply = EditorControls.PrimaryButton("Add lamp", () => Commit());
        _revert = EditorControls.Button("Reset", Revert);
        _pick = EditorControls.Button("Pick on model", () => Picking(!_picking));
        _new.Name = "LampNew";
        _remove.Name = "LampRemove";
        _apply.Name = "LampApply";
        _pick.Name = "LampPick";
        _error.Foreground = EditorTheme.ErrorText;
        _error.Name = "LampError";
        _power.Name = "LampEffectiveStrength";
        _count.Foreground = EditorTheme.DarkText;
        ToolTip.SetTip(_count, "Each lamp uses one of the building's 64 part slots. Other components can also use slots.");
        _count.VerticalAlignment = VerticalAlignment.Center;
        _group.Watermark = "Optional";
        _group.MaxLength = 63;
        _era.ItemsSource = Enum.GetNames<WorldLightEra>();
        _era.SelectedIndex = 0;
        _mode.ItemsSource = Enum.GetNames<WorldLightMode>();
        _fixture.ItemsSource = catalogue.Fixtures.Select(f => f.Name).ToArray();
        _fixture.PlaceholderText = "Choose a fixture";
        ToolTip.SetTip(_era, "Preview the model and limits for an era. The building keeps one lamp definition for all eras.");
        ToolTip.SetTip(_strength, "Strength in building.ini, from 0 to 12000. WorldLight applies the size and era settings in the game.");
        ToolTip.SetTip(_group, "Up to 63 letters A–Z, digits and underscores");
        ToolTip.SetTip(_tilt, "Positive tilt points down.");
        ToolTip.SetTip(_pick, "Click a visible surface to copy its model coordinates to the mount.");
        _power.TextWrapping = TextWrapping.Wrap;
        var title = new TextBlock { Text = "WorldLight", FontWeight = FontWeight.SemiBold, FontSize = 15,
            Foreground = EditorTheme.DarkText };
        var header = new Border { Background = EditorTheme.Dark, Padding = new Thickness(10, 7),
            CornerRadius = new CornerRadius(3), Child = Row("*,Auto", title, _count) };
        var day = EditorControls.Button("Day", () => setHour(12));
        var night = EditorControls.DarkButton("Night", () => setHour(22));
        day.Name = "LampDay";
        night.Name = "LampNight";
        ToolTip.SetTip(day, "View the building at noon. Night lamps are off.");
        ToolTip.SetTip(night, "View the building at 22:00. Night and Always lamps are on.");
        var top = EditorControls.Vertical(header, Row("*,Auto", _lamps, _new),
            BuildSelection(), Row("*,Auto,Auto", _showBeams, day, night));
        var intro = Row("Auto,*", _preview,
            EditorControls.Vertical(_details, Row("Auto,*", EditorControls.Label("Preview era"), _era)));
        _swivelField = Named("Swivel °", _swivel);
        _turn = Row("*,*", _swivelField, Named("Tilt °", _tilt));
        _horizontalName = EditorControls.Caption("Horizontal °");
        _verticalField = Named("Vertical °", _vertical);
        _angles = Row("*,*", EditorControls.Vertical(_horizontalName, _horizontal), _verticalField);
        var mountRow = Row("*,Auto", Heading("Mount position · metres"), _pick);
        _body = EditorControls.Vertical(
            Heading("Fixture"), _fixture, intro,
            mountRow, Row("*,*,*", Named("X", _position[0]), Named("Y · height", _position[1]), Named("Z", _position[2])),
            Row("*,*,*", Named("Yaw °", _rotation[0]), Named("Pitch °", _rotation[1]), Named("Roll °", _rotation[2])),
            _turn, _limits, Heading("Light"), Row("*,*,*", Named("Strength", _strength), Named("Mode", _mode), Named("Group", _group)),
            _power, Row("*,*,*,46", Named("Red", _rgb[0]), Named("Green", _rgb[1]), Named("Blue", _rgb[2]), _colour),
            _angles, EditorControls.Caption("Requires building power. Mirrored buildings mirror the lamp automatically."));
        _scroll = new ScrollViewer
        {
            Content = EditorControls.Vertical(_notice, _groupPanel, _body),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 7),
        };
        var footer = EditorControls.Vertical(_error, Row("Auto,*,Auto,Auto", _remove, new Border(), _revert, _apply));
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        SetRow(_scroll, 1);
        SetRow(footer, 2);
        Children.Add(top);
        Children.Add(_scroll);
        Children.Add(footer);
        _lamps.SelectionChanged += (_, _) =>
        {
            if (!_binding && !Pending && _lamps.SelectedIndex >= 0)
            {
                _selected.Clear();
                Bind(_lamps.SelectedIndex);
            }
        };
        _era.SelectionChanged += (_, _) => { if (!_binding) ShowVariant(); };
        _fixture.SelectionChanged += (_, _) =>
        {
            if (_binding) return;
            _binding = true;
            _horizontal.Text = _vertical.Text = "";
            _swivel.Text = _tilt.Text = "0";
            _binding = false;
            ShowVariant();
            Edit();
        };
        _mode.SelectionChanged += (_, _) => Edit();
        foreach (var box in Fields)
            box.PropertyChanged += (_, args) => { if (args.Property == TextBox.TextProperty) Edit(); };
        DetachedFromVisualTree += (_, _) => ReleasePreview();
    }

    static ComboBox Choice(string name) => new()
    {
        Name = name, FontSize = 12, Padding = new Thickness(6, 3), MinHeight = 29,
        HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 390,
    };

    static TextBox Field(string key)
    {
        var box = new TextBox { Name = "Lamp" + key, FontSize = 12, Padding = new Thickness(6, 3),
            MinWidth = 0, MinHeight = 29, VerticalContentAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(box, key);
        return box;
    }

    static TextBlock Heading(string text) => new()
    {
        Text = text, Foreground = EditorTheme.TextStrong, FontWeight = FontWeight.SemiBold,
        FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 0),
    };

    static Control Named(string label, Control field) => EditorControls.Vertical(EditorControls.Caption(label), field);

    static Grid Row(string columns, params Control[] children)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        for (int i = 0; i < children.Length; ++i)
        {
            if (i > 0) children[i].Margin = new Thickness(7, 0, 0, 0);
            SetColumn(children[i], i);
            row.Children.Add(children[i]);
        }
        return row;
    }

    public void ClearBuilding()
    {
        _source = null;
        _session = null;
        _blocks = [];
        _selected.Clear();
        _beams.Show([], new HashSet<int>(), false, false);
        _index = 0;
        Pending = false;
        IsEnabled = false;
        _mount(null);
        _previewScene(null);
    }

    public void Refresh(EditorSession? session)
    {
        if (session == null) return;
        if (session.Mode != EditorMode.WorldOverhaul) { ClearBuilding(); return; }
        if (ReferenceEquals(_source, session.Document)) { ShowMount(); return; }
        if (!ReferenceEquals(_session, session)) { _index = 0; _selected.Clear(); _groupPanel.IsVisible = false; }
        _session = session;
        _source = session.Document;
        IsEnabled = true;
        var blocks = WorldLightBlocks.Read(_source);
        if (_blocks.Count != blocks.Count) _selected.Clear();
        _blocks = blocks;
        Bind(Math.Clamp(_index, 0, Math.Max(0, _blocks.Count - 1)));
    }

    static string Number(float n) => n == 0 ? "0" : n.ToString("R", CultureInfo.InvariantCulture);
    static void SetVector(TextBox[] boxes, Vector3 v)
    {
        boxes[0].Text = Number(v.X);
        boxes[1].Text = Number(v.Y);
        boxes[2].Text = Number(v.Z);
    }

    void Bind(int index)
    {
        _binding = true;
        _index = index;
        Pending = false;
        if (Block == null) { _selected.Clear(); _groupPanel.IsVisible = false; }
        else if (_selected.Count == 0) _selected.Add(index);
        Picking(false);
        _error.IsVisible = false;
        var block = Block;
        var current = block?.Lamp ?? new WorldLightLamp(_catalogue.Fixtures.FirstOrDefault()?.Id ?? "", Vector3.Zero, 1000);
        _count.Text = $"{_blocks.Count} / {WorldLightBlocks.MaximumLamps} lamps";
        var entries = _blocks.Select((b, i) => $"{i+1}   {_catalogue.Find(b.Lamp.Fixture)?.Name ?? b.Lamp.Fixture}").ToList();
        if (block == null) entries.Add(_session?.IsWritable == true ? "New lamp" : "No lamps");
        _lamps.ItemsSource = entries;
        _lamps.SelectedIndex = index;
        _fixture.SelectedIndex = _catalogue.Fixtures.ToList().FindIndex(f => f.Id.Equals(current.Fixture, StringComparison.OrdinalIgnoreCase));
        _mode.SelectedIndex = (int)current.Mode;
        SetVector(_position, current.Position);
        SetVector(_rotation, current.Rotation);
        _strength.Text = Number(current.Strength);
        _group.Text = current.Group;
        _swivel.Text = Number(current.Turn.X);
        _tilt.Text = Number(current.Turn.Y);
        _rgb[0].Text = current.Color.R.ToString();
        _rgb[1].Text = current.Color.G.ToString();
        _rgb[2].Text = current.Color.B.ToString();
        _horizontal.Text = current.Angle is { } a ? Number(a.Horizontal) : "";
        _vertical.Text = current.Angle?.Vertical is { } v ? Number(v) : "";
        _body.IsVisible = _catalogue.Error == null && (block != null || _session?.IsWritable == true);
        // The era is purely a preview choice, even for read-only buildings.
        foreach (var field in Fields) field.IsReadOnly = !Writable;
        _fixture.IsEnabled = _mode.IsEnabled = _pick.IsEnabled = Writable;
        _remove.IsVisible = block != null && Writable;
        _new.IsVisible = block != null && _session?.IsWritable == true && _catalogue.Error == null;
        _apply.IsVisible = Writable;
        _apply.Content = block == null ? "Add lamp" : "Apply";
        var notices = new List<string>();
        if (_catalogue.Error != null) notices.Add(_catalogue.Error);
        if (_catalogue.Warnings.Count > 0) notices.Add(_catalogue.Warnings[0]);
        if (_session?.IsWritable != true) notices.Add("This building is read-only.");
        if (_blocks.Count >= WorldLightBlocks.MaximumLamps) notices.Add("Lamp limit reached. Remove a lamp before adding another.");
        if (block != null)
        {
            if (Fixture == null) notices.Add($"Missing fixture “{current.Fixture}”. Choose a replacement or check the installed catalogue.");
            if (!block.CanEdit) notices.Add("Repair the block in Edit ini before editing this lamp.");
            notices.AddRange(block.Problems);
        }
        _notice.Text = string.Join("\n", notices);
        _notice.IsVisible = notices.Count > 0;
        ToolTip.SetTip(_notice, string.Join("\n", notices.Concat(_catalogue.Warnings.Skip(1))));
        _scroll.Offset = default;
        _binding = false;
        BindSelection();
        ShowVariant();
        Actions();
    }

    void Actions()
    {
        _new.IsEnabled = !Pending && _blocks.Count < WorldLightBlocks.MaximumLamps && _blocks.All(b => b.CanEdit);
        _lamps.IsEnabled = !Pending && _blocks.Count > 0;
        _remove.IsEnabled = !Pending;
        _selection.IsEnabled = _groupsButton.IsEnabled = _groupPanel.IsEnabled = !Pending && Block != null;
        _revert.IsVisible = Pending || Block == null && _blocks.Count > 0;
        _revert.Content = Block == null && _blocks.Count > 0 ? "Cancel" : "Reset";
        _apply.IsEnabled = Writable && Fixture != null && (Block == null || Pending || !Block.HasRequiredFields);
        _changed();
    }

    void Picking(bool enabled)
    {
        _picking = enabled;
        _pick.Content = enabled ? "Cancel pick" : "Pick on model";
        if (!_binding) PreviewScene();
        if (enabled)
        {
            _error.Text = "Click a surface in the building view to place the mount.";
            _error.Foreground = EditorTheme.Text;
        }
        _error.IsVisible = enabled;
    }

    public void Pick(Vector3 point)
    {
        if (!_picking || !Writable) return;
        Picking(false);
        _binding = true;
        // Only round new mouse picks to the millimetres used by the component's placement tag.
        // Existing and hand-entered coordinates retain their original precision.
        static float Millimetres(float v) => MathF.Round(v, 3);
        SetVector(_position, new(Millimetres(point.X), Millimetres(point.Y), Millimetres(point.Z)));
        _binding = false;
        Edit();
    }

    void ReleasePreview()
    {
        var bitmap = _preview.Source as Bitmap;
        _preview.Source = null;
        bitmap?.Dispose();
    }

    void ShowVariant()
    {
        ReleasePreview();
        var fixture = Fixture;
        var variant = fixture?.GetVariant(Era);
        if (variant?.PreviewPath is { } path)
        {
            try
            {
                using var input = File.OpenRead(path);
                _preview.Source = Bitmap.DecodeToWidth(input, 180);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            { EditorLog.Write("WorldLight preview unavailable. " + ex.Message); }
        }
        _preview.IsVisible = _preview.Source != null;
        _details.Text = fixture == null ? "Fixture unavailable" :
            variant == null ? $"No model for {Era}" :
            $"{fixture.Shape}  ·  {fixture.Size}  ·  {fixture.Surface} mount" +
            (variant.Era != Era ? "  ·  Default model" : "");
        ToolTip.SetTip(_details, fixture?.Id);
        _turn.IsVisible = variant?.Pitch != null || variant?.Yaw != null;
        _swivelField.IsVisible = variant?.Yaw != null;
        _turn.ColumnDefinitions[0].Width = _swivelField.IsVisible ? GridLength.Star : new GridLength(0);
        _turn.Children[1].Margin = _swivelField.IsVisible ? new Thickness(7, 0, 0, 0) : default;
        _angles.IsVisible = variant?.HorizontalAngle != null;
        _verticalField.IsVisible = variant?.VerticalAngle != null;
        _angles.ColumnDefinitions[1].Width = _verticalField.IsVisible ? GridLength.Star : new GridLength(0);
        _horizontalName.Text = fixture?.Shape == WorldLightShape.Spot ? "Cone angle °" : "Horizontal angle °";
        _horizontal.Watermark = $"Auto · {variant?.HorizontalAngle:g}°";
        _vertical.Watermark = $"Auto · {variant?.VerticalAngle:g}°";
        Feedback();
    }

    static bool TryNumber(TextBox field, out float value) =>
        float.TryParse(field.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && float.IsFinite(value);

    static float Value(TextBox field)
    {
        if (TryNumber(field, out float value)) return value;
        throw new FormatException($"Enter a number for {field.Name![4..]}.");
    }

    static Vector3 Vector(TextBox[] b) => new(Value(b[0]), Value(b[1]), Value(b[2]));
    static byte Channel(TextBox field) =>
        byte.TryParse(field.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte value)
            ? value : throw new FormatException("Red, green and blue need whole numbers from 0 to 255.");

    void Edit()
    {
        if (_binding || !Writable) return;
        Pending = true;
        _error.IsVisible = _picking;
        Feedback();
        Actions();
    }

    public void ShowMount()
    {
        Vector3? point = null;
        if (IsVisible && _source != null && (Block != null || Pending) &&
            TryNumber(_position[0], out float x) && TryNumber(_position[1], out float y) && TryNumber(_position[2], out float z))
            point = new(x, y, z);
        _mount(point);
    }

    void Feedback()
    {
        var variant = Fixture?.GetVariant(Era);
        var limits = new List<string>();
        void Travel(string name, TextBox field, WorldLightTurnLimit? limit)
        {
            if (limit is not { } l) return;
            string text = $"{name} {l.Min:g}° to {l.Max:g}°";
            if (TryNumber(field, out float value) && Math.Abs(l.Hold(value) - value) > 0.0001f)
                text += $" → {l.Hold(value):0.##}°";
            limits.Add(text);
        }
        Travel("Swivel", _swivel, variant?.Yaw);
        Travel("Tilt", _tilt, variant?.Pitch);
        _limits.Text = string.Join("   ·   ", limits);
        _limits.IsVisible = limits.Count > 0;
        _power.Text = "";
        if (Fixture is { } f && TryNumber(_strength, out float strength) && strength is >= 0 and <= 12000)
        {
            var settings = _catalogue.Settings;
            float effective = settings.EffectiveStrength(strength, f.Size, Era);
            float max = settings.MaximumStrength(f.Size, Era);
            float range = MathF.Sqrt(Math.Max(0, effective / .3f - 1));
            _power.Text = $"{Era}   ·   Strength {effective:0.##} of {max:0.##}   ·   Reach {range:0.#} m";
            if (variant?.HorizontalAngle is { } horizontal)
            {
                static float Beam(TextBox field, float widest) =>
                    TryNumber(field, out float a) && a > 0 ? Math.Min(a, widest) : widest;
                _power.Text += $"\nBeam {Beam(_horizontal, horizontal):0.##}°";
                if (variant.VerticalAngle is { } vertical) _power.Text += $" × {Beam(_vertical, vertical):0.##}°";
            }
        }
        _colour.Background = byte.TryParse(_rgb[0].Text, out var r) && byte.TryParse(_rgb[1].Text, out var g)
            && byte.TryParse(_rgb[2].Text, out var b) ? new SolidColorBrush(Color.FromRgb(r,g,b)) : Brushes.Transparent;
        ShowMount();
        PreviewScene();
    }

    void PreviewScene(IReadOnlyDictionary<int, Vector2>? turns = null)
    {
        if (_source == null || _catalogue.Error != null)
        {
            _beams.Show([], new HashSet<int>(), false, false);
            _previewScene(null);
            return;
        }
        WorldLightLamp? draft = null;
        if (Pending)
        {
            // While a number is being typed, keep the last valid view. The
            // document and its history change only when the edit is applied.
            try
            {
                draft = ReadForm();
                WorldLightBlocks.Validate(draft);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException)
            {
                _beams.Show([], new HashSet<int>(), false, false);
                return;
            }
        }
        var lamps = new List<WorldLightLamp>();
        var beams = new List<WorldLightBeam>();
        var uncolored = new HashSet<int>();
        int count = _blocks.Count + (Block == null && draft != null ? 1 : 0);
        for (int i = 0; i < count && lamps.Count < WorldLightBlocks.MaximumLamps; ++i)
        {
            var block = i < _blocks.Count ? _blocks[i] : null;
            var lamp = i == _index && draft != null ? draft :
                block is { CanEdit: true, HasRequiredFields: true } ? block.Lamp : null;
            if (lamp == null) continue;
            if (turns != null && turns.TryGetValue(i, out var turn)) lamp = lamp with { Turn = turn };
            lamps.Add(lamp);
            if (_showBeams.IsChecked != true || !(Pending ? i == _index : _selected.Contains(i))) continue;
            if (WorldLightBeam.Create(i, lamp, _catalogue, Era) is not { } beam) continue;
            beams.Add(beam);
            if (block?.HasColor != true && lamp.Color == WorldLightColor.White) uncolored.Add(i);
        }
        _beams.Show(beams, uncolored, !_picking && _session?.IsWritable == true, turns != null);
        _previewScene(lamps.Count == 0 ? null : WorldLightPreview.Serialize(_catalogue, lamps, Era));
    }

    WorldLightLamp ReadForm()
    {
        var fixture = Fixture ?? throw new FormatException("Choose an installed fixture.");
        var variant = fixture.GetVariant(Era) ?? throw new FormatException("No model for this era.");
        WorldLightAngle? angle = null;
        if (fixture.Shape != WorldLightShape.Point &&
            (!string.IsNullOrWhiteSpace(_horizontal.Text) || fixture.Shape == WorldLightShape.Flood && !string.IsNullOrWhiteSpace(_vertical.Text)))
        {
            if (fixture.Shape == WorldLightShape.Flood &&
                (string.IsNullOrWhiteSpace(_horizontal.Text) || string.IsNullOrWhiteSpace(_vertical.Text)))
                throw new FormatException("Enter both beam angles or leave both empty for the widest beam.");
            angle = new(Value(_horizontal), fixture.Shape == WorldLightShape.Flood ? Value(_vertical) : null);
        }
        return new WorldLightLamp(fixture.Id, Vector(_position), Value(_strength))
        {
            Rotation = Vector(_rotation),
            Turn = new Vector2(variant.Yaw != null ? Value(_swivel) : 0, variant.Pitch != null ? Value(_tilt) : 0),
            Color = new(Channel(_rgb[0]), Channel(_rgb[1]), Channel(_rgb[2])),
            Angle = angle,
            Mode = (WorldLightMode)_mode.SelectedIndex,
            Group = (_group.Text ?? "").Trim(),
        };
    }

    public void Revert()
    {
        Bind(Block == null ? Math.Max(0, _blocks.Count - 1) : _index);
    }

    public bool FinishEdits()
    {
        _beams.Cancel();
        Picking(false);
        return !Pending || Commit();
    }

    bool Commit()
    {
        if (!Writable || _session == null || _source != _session.Document) return false;
        Picking(false);
        try
        {
            var lamp = ReadForm();
            var block = Block;
            var next = block == null ? WorldLightBlocks.Add(_source, lamp) : WorldLightBlocks.Update(_source, block, lamp);
            if (ReferenceEquals(next, _source)) Bind(_index);
            else _session.Apply(next, block == null ? "Add WorldLight lamp" : "Edit WorldLight lamp");
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            ReportError(ex);
            return false;
        }
    }

    void Remove()
    {
        if (Block is { CanEdit: true } block && Writable && _session != null && _source == _session.Document)
            _session.Apply(WorldLightBlocks.Delete(_source, block), "Remove WorldLight lamp");
    }
}
