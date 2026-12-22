using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Drafts are keyed by block index in one immutable document snapshot.</summary>
internal sealed partial class WorldLightPanel : Grid
{
    readonly WorldLightCatalogue _catalogue;
    readonly Action _changed;
    readonly WorldLightMarkers _markers;
    readonly WorldLightIcons _icons;
    readonly WorldLightBeamTool _beams;
    readonly BuildingViewport _view;
    readonly ComboBox _placed = Choice("LampPlacementEra");
    readonly TextBlock _count = EditorControls.Caption("");
    readonly TextBlock _notice = EditorControls.Caption("");
    readonly TextBlock _error = EditorControls.Label("");
    readonly Button _new, _duplicate, _remove;
    readonly Border _model = new()
    {
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 3),
    };
    readonly Dictionary<string, Bitmap> _pictures = [];
    readonly List<int> _selected = [];
    readonly Dictionary<int, WorldLightLamp> _drafts = [];
    EditorSession? _session;
    BuildingDocument? _source;
    IReadOnlyList<WorldLightBlock> _blocks = [];
    bool _binding, _committingSettings, _choosingModel;
    int? _placementIndex;
    int[]? _beforePlacement;
    public bool Pending => _placementIndex == null && _drafts.Count > 0;
    bool HasLightScene => _session is { Mode: EditorMode.WorldOverhaul } session &&
        ReferenceEquals(_source, session.Document);
    bool PreviewActive => IsVisible && HasLightScene;
    bool Adding => _drafts.ContainsKey(_blocks.Count);
    bool Writable => _session is { IsWritable: true, Mode: EditorMode.WorldOverhaul } && _catalogue.Error == null;
    bool Editable(int i) => Writable && (i == _blocks.Count || _blocks[i] is { CanEdit: true, HasRequiredFields: true });
    WorldLightLamp Lamp(int i) => _drafts.TryGetValue(i, out var draft) ? draft : _blocks[i].Lamp;
    WorldLightFixture? Fixture(int i) => _catalogue.Find(Lamp(i).Fixture);
    WorldLightEra _era;
    internal WorldLightEra Era
    {
        get => _era;
        set
        {
            if (_era == value) return;
            _era = value;
            PlacementChoices();
            if (PreviewActive) Bind();
            else PublishFixtures();
        }
    }
    WorldLightEra Placed => _placed.SelectedIndex > 0 ? (WorldLightEra)_placed.SelectedIndex : Era;

    internal static ToggleButton ModeButton(WorldLightIcons icons, Action select)
    {
        var image = icons.Picture("lamp_all_normal");
        var bulb = new PathIcon
        {
            Data = Avalonia.Media.Geometry.Parse("M9,21 L15,21 L15,23 L9,23 Z M9,19 L9,17 C9,14 5,13 5,8 A7,7 0 1 1 19,8 C19,13 15,14 15,17 L15,19 Z"),
            Width = 22, Height = 26,
        };
        var button = new ToggleButton
        {
            Name = "ModeWorldLight", Width = 60, Height = 50, Padding = new Thickness(2),
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    image == null ? bulb : new Image { Width = 29, Height = 29, Source = image },
                    new TextBlock { Text = "WorldLight", FontSize = 9, FontWeight = FontWeight.SemiBold },
                },
            },
        };
        ToolTip.SetTip(button, "Place and configure WorldLight fixtures");
        Avalonia.Automation.AutomationProperties.SetName(button, "WorldLight");
        button.Click += (_, _) => select();
        return button;
    }

    public WorldLightPanel(WorldLightCatalogue catalogue, WorldLightIcons icons, Action changed,
        WorldLightMarkers markers, BuildingViewport viewport,
        string gameRoot, Action<double> setHour)
    {
        Name = "WorldLightPanel";
        _catalogue = catalogue;
        _changed = changed;
        _markers = markers;
        _icons = icons;
        _view = viewport;
        viewport.BeamTool = _beams = new WorldLightBeamTool(viewport, gameRoot, Aim, BeginPlacement, MovePlacement,
            HoverPlacement, markers, ActivateBeam, RotateMount);
        viewport.FrameRendered += RefreshPlacement;
        // Picked is raised for an unclaimed click on the model or the background.
        // Marker, beam, placement and camera gestures have already been handled.
        viewport.Picked += _ =>
        {
            if (PreviewActive && _placementIndex == null && _slide == null && _selected.Count > 0)
                Select([]);
        };
        _new = EditorControls.DarkButton("+ Add light", () => ChooseModel(null));
        _duplicate = EditorControls.Button("Duplicate light", Duplicate);
        _remove = EditorControls.DangerButton("Remove light", Remove);
        _new.Name = "LampNew";
        _duplicate.Name = "LampDuplicate";
        ToolTip.SetTip(_duplicate, "Place a copy of the active light with its settings, aim and group.");
        _remove.Name = "LampRemove";
        foreach (var button in new[] { _remove, _duplicate, _new })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new Thickness(4, 5);
        }
        _error.Name = "LampError";
        _count.Foreground = EditorTheme.DarkText;
        _count.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(_count, "Each light occupies one of 64 shared building part slots.");
        PlacementChoices();
        ToolTip.SetTip(_placed, "Choose an earlier construction era to keep the percentage of each light’s original maximum.");
        var title = Heading("WorldLight");
        title.FontSize = 15;
        title.Foreground = EditorTheme.DarkText;
        var header = new Border { Background = EditorTheme.Dark, Padding = new Thickness(10, 7),
            CornerRadius = new CornerRadius(3), Child = Row("*,Auto", title, _count) };
        var day = EditorControls.Button("Day", () => setHour(12));
        var night = EditorControls.DarkButton("Night", () => setHour(22));
        day.Name = "LampDay";
        night.Name = "LampNight";
        var body = EditorControls.Vertical(_notice, BuildSelection(), Row("1.1*,1.1*,*", _remove, _duplicate, _new),
            _model, BuildSettings(), Named("Placed in", _placed));
        var scroll = Scroll(body, double.PositiveInfinity);
        scroll.Margin = new Thickness(0, 7);
        var footer = EditorControls.Vertical(_error, Row("*,*", day, night));
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        SetRow(scroll, 1);
        SetRow(footer, 2);
        Children.Add(header);
        Children.Add(scroll);
        Children.Add(footer);
        _placed.SelectionChanged += (_, _) => { if (!_binding) Bind(); };
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (_, _) =>
        {
            // A gesture or picker uses one set of joints from start to finish.
            if (!PreviewActive || !IsEffectivelyVisible || _binding || _adjustingSettings || _beams.IsDragging ||
                _slide != null || _groundTurn != null || _placementIndex != null || _choosingModel ||
                _nameRow.IsVisible || _group.IsDropDownOpen || _placed.IsDropDownOpen) return;
            if (!_catalogue.ReloadFixtures()) return;
            ReleasePictures();
            Bind();
        };
        AttachedToVisualTree += (_, _) => refresh.Start();
        DetachedFromVisualTree += (_, _) => { refresh.Stop(); ReleasePictures(); };
    }

    static ScrollViewer Scroll(Control child, double height) => new()
    {
        Content = child, MaxHeight = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    static ComboBox Choice(string name) => new()
    {
        Name = name, FontSize = 12, Padding = new Thickness(6, 3), MinHeight = 29,
        HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 390,
    };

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
        _drafts.Clear();
        _placementIndex = null;
        _beforePlacement = null;
        _placementTwist = 0;
        // A simulated placement year belongs to this preview, never to the next building.
        _binding = true;
        _placed.SelectedIndex = 0;
        _binding = false;
        IsEnabled = false;
        ClearGuides();
        _view.SetLampPreview(null);
        ReleasePictures();
    }

    void PlacementChoices()
    {
        _binding = true;
        int previous = _placed.SelectedIndex;
        string[] labels = ["New here", "Old", "Mid", "Late"];
        _placed.ItemsSource = labels[..((int)Era + 1)];
        _placed.SelectedIndex = previous > 0 && previous <= (int)Era ? previous : 0;
        _placed.IsEnabled = Era != WorldLightEra.Default;
        _binding = false;
    }

    public void Refresh(EditorSession? session, bool entering = false)
    {
        if (session == null || session.Mode != EditorMode.WorldOverhaul) { ClearBuilding(); return; }
        // The building owns the fixtures. Only their editing controls depend on the active tab.
        bool opening = !ReferenceEquals(_session, session);
        if (entering || opening)
        {
            if (_catalogue.ReloadFixtures(force: true)) ReleasePictures();
            _selected.Clear();
            _showBeams.IsChecked = true;
        }
        if (!opening && ReferenceEquals(_source, session.Document))
        {
            if (entering) Bind();
            else if (IsVisible) ShowMount();
            return;
        }
        _session = session;
        _source = session.Document;
        IsEnabled = true;
        _blocks = WorldLightBlocks.Read(_source);
        ResetDraft();
        if (!IsVisible)
        {
            PublishFixtures();
            return;
        }
        if (_committingSettings)
        {
            // Rebuilding the sliders would lose focus and the chosen hue at zero saturation.
            Actions();
            PreviewScene();
            return;
        }
        Bind();
    }

    void ResetDraft()
    {
        _adjustingSettings = false;
        _drafts.Clear();
        EndSlide();
        _placementIndex = null;
        _beforePlacement = null;
        _placementTwist = 0;
        _selected.RemoveAll(i => i >= _blocks.Count);
    }

    void Bind()
    {
        StopRotation(redraw: false);
        EndSlide();
        _binding = true;
        try
        {
            _error.IsVisible = false;
            _count.Text = $"{_blocks.Count} / {WorldLightBlocks.MaximumLamps} lights";
            BindMembers();
            BindActiveLight();
        }
        finally { _binding = false; }
        Actions();
        PreviewScene();
    }

    bool CanUseModel(int? replacing = null) =>
        Enumerable.Range(0, _blocks.Count).Count(i => i != replacing && !Lamp(i).IsBulb) < WorldLightBlocks.MaximumPartLamps;

    void Actions()
    {
        _new.IsEnabled = Writable && _blocks.Count < WorldLightBlocks.MaximumLamps &&
            _blocks.All(b => b.CanEdit) && _catalogue.Fixtures.Count > 0;
        var targets = ControlTargets();
        _duplicate.IsEnabled = _new.IsEnabled && _placementIndex == null && targets.Length > 0 &&
            Editable(targets[0]) && Fixture(targets[0])?.GetVariant(Era) != null &&
            (Lamp(targets[0]).IsBulb || CanUseModel());
        _remove.IsEnabled = Writable && targets.Length > 0 && (Adding || targets.All(i => _blocks[i].CanEdit));
        _remove.Content = targets.Length > 1 ? $"Remove {targets.Length} lights" : "Remove light";
        _changed();
    }

    void ShowNotices()
    {
        var notices = new List<string>();
        if (_catalogue.Error != null) notices.Add(_catalogue.Error);
        if (_catalogue.Warnings.Count > 0) notices.Add(_catalogue.Warnings[0]);
        if (_session?.IsWritable != true) notices.Add("This building is read-only.");
        if (_blocks.Count >= WorldLightBlocks.MaximumLamps) notices.Add("Light limit reached. Remove a light to add another.");
        else if (!CanUseModel()) notices.Add($"All {WorldLightBlocks.MaximumPartLamps} fixture slots are in use. You can still add bare bulbs.");
        if (ControlTargets().Any(i => Fixture(i)?.GetVariant(Era)?.Emitters.Count > 1))
            notices.Add("On a building, only this model’s first head emits light.");
        foreach (int i in ControlTargets().Where(i => i < _blocks.Count))
        {
            var block = _blocks[i];
            if (Fixture(i) == null) notices.Add($"Missing fixture “{block.Lamp.Fixture}”. Choose a replacement.");
            if (!block.CanEdit || !block.HasRequiredFields) notices.Add("Repair the incomplete lamp in Edit ini.");
            notices.AddRange(block.Problems);
        }
        _notice.Text = string.Join("\n", notices.Distinct());
        _notice.IsVisible = notices.Count > 0;
        ToolTip.SetTip(_notice, string.Join("\n", notices.Concat(_catalogue.Warnings.Skip(1))));
        if (_placementIndex is int placing) Message(Fixture(placing)?.Surface == WorldLightSurface.Ground
            ? "Click dry ground or a level yard. Wheel turns 5° · R turns 90° · Shift + wheel zooms · Esc cancels."
            : PlacementHint, false);
    }

    void Message(string text, bool error = true)
    {
        _error.Text = text.Split(Environment.NewLine)[0];
        _error.Foreground = error ? EditorTheme.ErrorText : EditorTheme.Text;
        _error.IsVisible = true;
    }

    async void ChooseModel(int? index)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || !Writable) return;
        var snapshot = _source;
        var current = index is int i ? Fixture(i) : null;
        var picker = new WorldLightModelPicker(_catalogue, Era, current, CanUseModel(index), _icons.Picture("lamp_point_normal"));
        if (index == null) picker.Title = "Add light";
        WorldLightFixture? fixture;
        _choosingModel = true;
        try { fixture = await picker.ShowDialog<WorldLightFixture?>(owner); }
        finally { _choosingModel = false; }
        if (fixture == null || snapshot != _source || !PreviewActive) return;
        if (index is int target) ChangeModel(target, fixture);
        else BeginNew(fixture);
        if (_placementIndex != null) _view.Focus();
    }

    void Duplicate()
    {
        if (!_duplicate.IsEnabled || _selected.Count == 0 || Fixture(_selected[0]) is not { } fixture) return;
        BeginNew(fixture, Lamp(_selected[0]));
        _view.Focus();
    }

    void BeginNew(WorldLightFixture fixture, WorldLightLamp? copy = null)
    {
        if (!_new.IsEnabled || !FinishEdits() || (fixture.Size != WorldLightSize.Bulb && !CanUseModel())) return;
        int i = _blocks.Count;
        _beforePlacement = _selected.ToArray();
        _selected.Clear();
        _selected.Add(i);
        _placementTwist = 0;
        _placementIndex = i;
        _drafts[i] = copy ?? new(fixture.Id, Vector3.Zero, Math.Min(1000, _catalogue.Settings.MaximumStrength(fixture.Size, Placed)));
        Bind();
    }

    void ChangeModel(int i, WorldLightFixture fixture)
    {
        if (!_selected.Contains(i) || !Editable(i) || Fixture(i) == fixture) return;
        MakeActive(i);
        var lamp = Lamp(i);
        var rotation = Fixture(i) is { } previous ?
            WorldLightMountPlacement.ChangeSurface(lamp.Rotation, previous.Surface, fixture.Surface) : lamp.Rotation;
        bool bulb = fixture.Size == WorldLightSize.Bulb;
        if (!bulb && !CanUseModel(i)) return;
        bool far = !bulb && lamp.FarLight;
        var settings = _catalogue.Settings;
        float strength = lamp.Strength;
        if (lamp.IsBulb != bulb)
        {
            float percent = settings.PlacementPercent(strength, Fixture(i)?.Size ?? WorldLightSize.Large, Placed, lamp.FarLight);
            strength = settings.MaximumStrength(fixture.Size, Placed, far) * (percent / 100f);
        }
        _drafts[i] = lamp with { Fixture = fixture.Id, Rotation = rotation, Angle = null, Turn = default,
            TurnsPerMinute = 0, FarLight = far, Strength = strength };
        if (_placementIndex == null && WorldLightMountPlacement.Fits(_view, fixture, Era, lamp.Position, rotation, out _))
        {
            Commit();
            return;
        }
        // A replacement with a different footprint needs its own supported contact.
        _beforePlacement ??= _selected.ToArray();
        _placementTwist = 0;
        _placementIndex = i;
        _selected.Clear();
        _selected.Add(i);
        Bind();
    }

    void ReleasePictures()
    {
        StopRotation(redraw: false);
        EndSlide();
        _model.Child = null;
        foreach (var picture in _pictures.Values) picture.Dispose();
        _pictures.Clear();
    }

    Bitmap? Picture(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (_pictures.TryGetValue(path, out var image)) return image;
        try
        {
            using var input = File.OpenRead(path);
            return _pictures[path] = Bitmap.DecodeToWidth(input, 128);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException)
        {
            EditorLog.Write($"Cannot load light preview {path}. {ex.Message}");
            return null;
        }
    }

    void BindActiveLight()
    {
        _model.Child = null;
        _model.IsVisible = _selected.Count > 0;
        if (_model.IsVisible)
        {
            int i = _selected[0];
            var fixture = Fixture(i);
            var preview = new Image { Name = "LampPreviewImage" + i, Width = 54, Height = 54,
                Stretch = Stretch.Uniform, Source = Lamp(i).IsBulb ? _icons.Picture("lamp_point_normal") : Picture(fixture?.GetVariant(Era)?.PreviewPath) };
            EnableFixtureDrag(preview, i);
            var change = EditorControls.Button("Change model", () => ChooseModel(i));
            change.Name = "LampChangeModel" + i;
            change.IsEnabled = Editable(i);
            change.VerticalAlignment = VerticalAlignment.Center;
            var name = Heading(fixture?.Name ?? Lamp(i).Fixture);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(name, name.Text);
            var details = EditorControls.Caption(fixture == null ? "Missing model" : Lamp(i).IsBulb ?
                "Point light · No model" : $"{fixture.Shape} · {fixture.Surface} mount");
            var labels = EditorControls.Vertical(name, details);
            labels.Spacing = 1;
            labels.VerticalAlignment = VerticalAlignment.Center;
            _model.BorderBrush = _selected.Count > 1 ? Brush.Parse("#D99825") : EditorTheme.CardBorder;
            _model.Background = _selected.Count > 1 ? Brush.Parse("#F8E7CC") : EditorTheme.SectionBody;
            _model.Child = Row("Auto,Auto,*,Auto", Heading($"#{i + 1}"), preview, labels, change);
        }
        ShowActive();
        BindSettings();
        ShowNotices();
    }

    public void Revert()
    {
        _beams.Cancel();
        if (_beforePlacement != null)
        {
            _selected.Clear();
            _selected.AddRange(_beforePlacement);
        }
        ResetDraft();
        Bind();
    }

    public bool FinishEdits()
    {
        _beams.Cancel();
        if (_placementIndex != null) Revert();
        return !Pending || Commit();
    }

    bool Commit()
    {
        if (!Pending || !Writable || _session == null || _source != _session.Document) return false;
        try
        {
            foreach (var (i, lamp) in _drafts)
            {
                if (i < _blocks.Count && _blocks[i].Lamp is { } original && original.Position == lamp.Position &&
                    original.Rotation == lamp.Rotation && original.Fixture == lamp.Fixture) continue;
                if (Fixture(i) is not { } fixture) throw new InvalidOperationException("Choose an installed fixture.");
                if (!WorldLightMountPlacement.Fits(_view, fixture, Era, lamp.Position, lamp.Rotation, out var error))
                    throw new InvalidOperationException($"Light {i + 1} · {error}");
            }
            var next = WorldLightBlocks.UpdateMany(_source, _drafts);
            if (ReferenceEquals(next, _source)) Revert();
            else
            {
                _committingSettings = _drafts.All(pair => pair.Value.Fixture == _blocks[pair.Key].Lamp.Fixture);
                try { _session.Apply(next, "Edit WorldLight selection"); }
                finally { _committingSettings = false; }
            }
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Message(ex.Message);
            return false;
        }
    }

    void Remove()
    {
        if (!_remove.IsEnabled || _session == null || _source != _session.Document) return;
        if (Adding) { Revert(); return; }
        var targets = ControlTargets();
        if (!FinishEdits()) return;
        var next = WorldLightBlocks.DeleteMany(_source, targets);
        _selected.RemoveAll(targets.Contains);
        for (int n = 0; n < _selected.Count; ++n)
            _selected[n] -= targets.Count(i => i < _selected[n]);
        if (_selected.Count == 0 && targets.Length < _blocks.Count)
            _selected.Add(Math.Min(targets.Min(), _blocks.Count - targets.Length - 1));
        _session.Apply(next, "Remove WorldLight selection");
    }
}
