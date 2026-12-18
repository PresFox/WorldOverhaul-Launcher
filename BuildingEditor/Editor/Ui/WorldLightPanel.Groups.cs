using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    readonly WorldLightBeamTool _beams;
    readonly HashSet<int> _selected = [];
    readonly ComboBox _selection = Choice("LampBeamSelection");
    readonly CheckBox _showBeams = new() { Name = "LampShowBeams", Content = "Show beams", IsChecked = true, FontSize = 12 };
    readonly StackPanel _members = new() { Spacing = 1 };
    readonly TextBox _groupName = Field("GroupName");
    readonly Border _groupPanel = new()
    {
        IsVisible = false, Padding = new Thickness(7), BorderThickness = new Thickness(1),
        BorderBrush = EditorTheme.CardBorder, CornerRadius = new CornerRadius(3),
    };
    Button _groupsButton = null!, _assign = null!, _ungroup = null!;
    string[] _groupNames = [];
    string _suggestedName = "";
    bool _selecting;

    Control BuildSelection()
    {
        _groupsButton = EditorControls.Button("Groups", () =>
        {
            _groupPanel.IsVisible = !_groupPanel.IsVisible;
            _scroll.Offset = default;
        });
        _groupsButton.Name = "LampGroups";
        _assign = EditorControls.PrimaryButton("Group", () => SetGroup((_groupName.Text ?? "").Trim()));
        _assign.Name = "LampAssignGroup";
        _ungroup = EditorControls.Button("Ungroup", () => SetGroup(""));
        _ungroup.Name = "LampUngroup";
        _groupName.Watermark = "Group name";
        _groupName.MaxLength = 63;
        _groupName.TextChanged += (_, _) => GroupActions();
        ToolTip.SetTip(_groupName, "Use up to 63 letters A–Z, digits or underscores. Use an existing name to join that group.");
        ToolTip.SetTip(_showBeams, "Drag an orange handle to aim a spotlight or tilt a beam. Esc cancels the drag.");
        ToolTip.SetTip(_selection, "Choose which lamps to display and aim together. The fields below edit one lamp.");
        _groupPanel.Child = EditorControls.Vertical(Heading("Aim together"),
            new ScrollViewer
            {
                Content = _members, MaxHeight = 142, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
            Row("*,Auto,Auto", _groupName, _assign, _ungroup),
            EditorControls.Caption("Drag an orange handle to aim the selection. Opposite sides swivel in reverse."));
        _selection.SelectionChanged += (_, _) =>
        {
            if (_selecting || _binding || Pending || _selection.SelectedIndex < 0) return;
            int choice = _selection.SelectedIndex;
            if (choice >= 2 + _groupNames.Length) return;
            _selected.Clear();
            if (choice == 0) _selected.Add(_index);
            else
                for (int i = 0; i < _blocks.Count; i++)
                    if (Selectable(i) && (choice == 1 || _blocks[i].Lamp.Group == _groupNames[choice - 2])) _selected.Add(i);
            if (_selected.Count > 0 && !_selected.Contains(_index)) Bind(_selected.Min());
            else { BindSelection(); PreviewScene(); }
        };
        _showBeams.IsCheckedChanged += (_, _) => PreviewScene();
        return Row("Auto,*,Auto", Heading("Aim"), _selection, _groupsButton);
    }

    bool Selectable(int i) => _blocks[i] is { CanEdit: true, HasRequiredFields: true };

    void BindSelection()
    {
        _members.Children.Clear();
        _groupNames = _blocks.Where(b => b.CanEdit && b.HasRequiredFields && b.Lamp.Group != "")
            .Select(b => b.Lamp.Group).Distinct().Order().ToArray();
        for (int i = 0; i < _blocks.Count; i++)
        {
            int index = i;
            var lamp = _blocks[i].Lamp;
            string label = $"{i + 1}   {_catalogue.Find(lamp.Fixture)?.Name ?? lamp.Fixture}";
            if (lamp.Group != "") label += "  ·  " + lamp.Group;
            var member = new CheckBox
            {
                Name = "LampMember" + i, IsChecked = _selected.Contains(i), IsEnabled = Selectable(i),
                HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 26, Padding = new Thickness(3, 0),
                Content = new TextBlock { Text = label, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            ToolTip.SetTip(member, label);
            member.IsCheckedChanged += (_, _) =>
            {
                if (member.IsChecked == true) _selected.Add(index);
                else _selected.Remove(index);
                ShowSelection(keepName: true);
                PreviewScene();
            };
            _members.Children.Add(member);
        }
        ShowSelection();
    }

    void ShowSelection(bool keepName = false)
    {
        _selecting = true;
        var choices = new List<string> { "This lamp", $"All lamps ({_blocks.Count(b => b.CanEdit && b.HasRequiredFields)})" };
        choices.AddRange(_groupNames.Select(name => $"{name} ({_blocks.Count(b => b.CanEdit && b.HasRequiredFields && b.Lamp.Group == name)})"));
        string? group = _selected.Count > 0 ? _blocks[_selected.First()].Lamp.Group : null;
        if (group == "" || _selected.Any(i => _blocks[i].Lamp.Group != group)) group = null;
        int groupIndex = group == null ? -1 : Array.IndexOf(_groupNames, group);
        int choice;
        if (Block == null || _selected.SetEquals([_index])) choice = 0;
        else if (groupIndex >= 0 && _selected.Count == _blocks.Count(b => b.CanEdit && b.HasRequiredFields && b.Lamp.Group == group))
            choice = groupIndex + 2;
        else if (_selected.Count > 0 && _selected.Count == _blocks.Count(b => b.CanEdit && b.HasRequiredFields)) choice = 1;
        else { choice = choices.Count; choices.Add($"Selected ({_selected.Count})"); }
        _selection.ItemsSource = choices;
        _selection.SelectedIndex = choice;
        if (!keepName || _groupName.Text == _suggestedName) _groupName.Text = group ?? "";
        _suggestedName = group ?? "";
        _selecting = false;
        GroupActions();
    }

    void GroupActions()
    {
        bool writable = _session?.IsWritable == true && _catalogue.Error == null && _selected.Count > 0 &&
            _selected.All(Selectable);
        _groupName.IsEnabled = writable;
        _assign.IsEnabled = writable && !string.IsNullOrWhiteSpace(_groupName.Text);
        _ungroup.IsEnabled = writable && _selected.Any(i => _blocks[i].Lamp.Group.Length > 0);
    }

    void SetGroup(string name)
    {
        if (Pending || _session is not { IsWritable: true } || _source != _session.Document || _selected.Count == 0) return;
        try
        {
            var next = WorldLightBlocks.UpdateGroups(_source, _selected, name);
            _error.IsVisible = false;
            if (!ReferenceEquals(next, _source))
                _session.Apply(next, name.Length == 0 ? "Ungroup WorldLight lamps" : "Group WorldLight lamps");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ReportError(ex); }
    }

    void Aim(IReadOnlyDictionary<int, Vector2> turns, bool commit)
    {
        if (_session is not { IsWritable: true } || _source != _session.Document || _picking) return;
        if (!commit)
        {
            if (!Pending && Block != null) DisplayTurn(turns.GetValueOrDefault(_index, Block.Lamp.Turn));
            PreviewScene(turns);
            return;
        }
        if (Pending && turns.TryGetValue(_index, out var draft))
        {
            DisplayTurn(draft);
            Feedback();
            return;
        }
        try
        {
            if (turns.Count > 0 && !Pending)
            {
                var next = WorldLightBlocks.UpdateTurns(_source, turns);
                if (!ReferenceEquals(next, _source)) { _session.Apply(next, "Aim WorldLight beams"); return; }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ReportError(ex); }
        if (!Pending && Block != null) DisplayTurn(Block.Lamp.Turn);
        PreviewScene();
    }

    void DisplayTurn(Vector2 turn)
    {
        _binding = true;
        _swivel.Text = Number(turn.X);
        _tilt.Text = Number(turn.Y);
        _binding = false;
    }

    void ReportError(Exception ex)
    {
        _error.Text = ex.Message.Split(Environment.NewLine)[0];
        _error.Foreground = EditorTheme.ErrorText;
        _error.IsVisible = true;
    }
}
