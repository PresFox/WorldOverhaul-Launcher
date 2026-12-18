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
    readonly WorldLightIcons _icons;
    readonly HashSet<int> _members = [];
    readonly ToggleButton _showBeams = new() { Name = "LampShowBeams", IsChecked = true };
    readonly ToggleButton _groupsButton = new() { Name = "LampGroups" };
    readonly WrapPanel _tiles = new();
    readonly TextBox _groupName = Field("GroupName");
    readonly StackPanel _groupPanel = new() { IsVisible = false, Spacing = 4 };
    readonly Button _assign = new() { Name = "LampAssignGroup" };
    readonly Button _join = new() { Name = "LampJoinGroup" };
    readonly Button _ungroup = new() { Name = "LampUngroup" };
    readonly Dictionary<WorldLightMode, ToggleButton> _modes = [];
    WorldLightMode _mode;
    Dictionary<int, Vector2>? _draftTurns;

    Control BuildModes()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var mode in new[] { WorldLightMode.Off, WorldLightMode.Night, WorldLightMode.Always })
        {
            var button = new ToggleButton { Name = "LampMode" + mode };
            _icons.Apply(button, "mode_" + mode.ToString().ToLowerInvariant(), mode.ToString(), mode.ToString());
            button.Click += (_, _) =>
            {
                bool changed = mode != _mode;
                SetMode(mode);
                if (changed) Edit();
            };
            _modes.Add(mode, button);
            row.Children.Add(button);
        }
        return row;
    }

    void SetMode(WorldLightMode mode)
    {
        _mode = mode;
        foreach (var (value, button) in _modes)
        {
            button.IsChecked = mode == value;
            button.IsEnabled = Writable;
        }
    }

    Control BuildSelection()
    {
        _icons.Apply(_showBeams, "beams_move", "Aim", "Show beam handles");
        _icons.Apply(_groupsButton, "group_select", "Group", "Edit groups");
        _icons.Apply(_assign, "group_new", "New", "Group the checked lights under this name");
        _icons.Apply(_join, "group_add", "Join", "Add checked lights to an existing group");
        _icons.Apply(_ungroup, "cross", "×", "Ungroup checked lights", 25);
        _showBeams.IsCheckedChanged += (_, _) => PreviewScene();
        _groupsButton.IsCheckedChanged += (_, _) =>
        {
            _groupPanel.IsVisible = _groupsButton.IsChecked == true;
            if (_groupPanel.IsVisible) { BindMembers(); _scroll.Offset = default; }
        };
        _assign.Click += (_, _) => SetGroup((_groupName.Text ?? "").Trim());
        _ungroup.Click += (_, _) => SetGroup("");
        _groupName.Watermark = "Group name";
        _groupName.MaxLength = 63;
        _groupName.TextChanged += (_, _) => GroupActions();
        ToolTip.SetTip(_groupName, "Up to 63 letters A–Z, digits or underscores");
        _groupPanel.Children.Add(new ScrollViewer
        {
            Content = _tiles, MaxHeight = 112, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        _groupPanel.Children.Add(Row("*,Auto,Auto,Auto", _groupName, _assign, _join, _ungroup));
        return Row("Auto,Auto", _showBeams, _groupsButton);
    }

    bool SameGroup(int index) => index == _index || (Block?.Lamp.Group is { Length: > 0 } group &&
        index < _blocks.Count && _blocks[index].Lamp.Group == group);

    void BindMembers()
    {
        _members.Clear();
        _tiles.Children.Clear();
        for (int i = 0; i < _blocks.Count; i++)
        {
            int index = i;
            var lamp = _blocks[i].Lamp;
            var fixture = _catalogue.Find(lamp.Fixture);
            string label = $"{i + 1}   {fixture?.Name ?? lamp.Fixture}";
            if (lamp.Group != "") label += "  ·  " + lamp.Group;
            var valid = _blocks[i] is { CanEdit: true, HasRequiredFields: true };
            if (valid && SameGroup(i)) _members.Add(i);
            var member = new ToggleButton
            {
                Name = "LampMember" + i, IsChecked = _members.Contains(i), IsEnabled = valid,
            };
            _icons.Apply(member, "lamp_" + fixture?.Shape.ToString().ToLowerInvariant(), (i+1).ToString(), label);
            member.IsCheckedChanged += (_, _) =>
            {
                if (member.IsChecked == true) _members.Add(index);
                else _members.Remove(index);
                GroupActions();
            };
            _tiles.Children.Add(new Grid
            {
                Margin = new Thickness(0, 0, 6, 3),
                Children = { member, new TextBlock { Text = (i+1).ToString(), IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    FontSize = 10, FontWeight = FontWeight.Bold, Foreground = EditorTheme.TextStrong,
                    Background = EditorTheme.Panel, Padding = new Thickness(2, 0) } },
            });
        }
        var names = _blocks.Select(b => b.Lamp.Group).Where(g => g.Length != 0).Distinct().Order().ToList();
        var menu = new MenuFlyout();
        foreach (string name in names)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => SetGroup(name);
            menu.Items.Add(item);
        }
        _join.Flyout = names.Count > 0 ? menu : null;
        _groupName.Text = Block?.Lamp.Group ?? "";
        GroupActions();
    }

    void GroupActions()
    {
        bool writable = _session?.IsWritable == true && _catalogue.Error == null && _members.Count > 0 &&
            _members.All(i => i < _blocks.Count);
        _groupName.IsEnabled = writable;
        _assign.IsEnabled = writable && !string.IsNullOrWhiteSpace(_groupName.Text);
        _join.IsEnabled = writable && _join.Flyout != null;
        _ungroup.IsEnabled = writable && _members.Any(i => _blocks[i].Lamp.Group.Length > 0);
    }

    void SetGroup(string name)
    {
        if (Pending || _session is not { IsWritable: true } || _source != _session.Document || _members.Count == 0) return;
        try
        {
            var next = WorldLightBlocks.UpdateGroups(_source, _members, name);
            _error.IsVisible = false;
            _groupsButton.IsChecked = false;
            if (!ReferenceEquals(next, _source))
            {
                if (!_members.Contains(_index)) _index = _members.Min();
                _session.Apply(next, name.Length == 0 ? "Ungroup WorldLight lamps" : "Group WorldLight lamps");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ReportError(ex); }
    }

    // Numeric aiming and dragging use the same membership, mirror plane and joint limits.
    Dictionary<int, Vector2> Followers(WorldLightLamp lamp)
    {
        if (_draftTurns != null) return _draftTurns;
        if (Block?.Lamp is not { Group.Length: > 0 } start || start.Turn == lamp.Turn || start.Fixture != lamp.Fixture) return [];
        var group = new List<WorldLightBeam>();
        for (int i = 0; i < _blocks.Count; i++)
            if (SameGroup(i) && _blocks[i] is { CanEdit: true, HasRequiredFields: true } &&
                WorldLightBeam.Create(i, i == _index ? lamp with { Turn = start.Turn } : _blocks[i].Lamp,
                    _catalogue, Era, Placed) is { } beam) group.Add(beam);
        return WorldLightBeam.Turns(group, _index, lamp.Turn)
            .Where(p => p.Key != _index && p.Value.Turn != _blocks[p.Key].Lamp.Turn)
            .ToDictionary(p => p.Key, p => p.Value.Turn);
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
        if (Pending)
        {
            _draftTurns ??= Followers(ReadForm());
            foreach (var (index, turn) in turns)
                if (index == _index) DisplayTurn(turn);
                else _draftTurns[index] = turn;
            Feedback();
            return;
        }
        try
        {
            if (turns.Count > 0)
            {
                var next = WorldLightBlocks.UpdateTurns(_source, turns);
                if (!ReferenceEquals(next, _source)) { _session.Apply(next, "Aim WorldLight beams"); return; }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { ReportError(ex); }
        if (Block != null) DisplayTurn(Block.Lamp.Turn);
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
