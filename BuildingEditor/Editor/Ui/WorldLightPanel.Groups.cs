using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    readonly ToggleButton _showBeams = new() { Name = "LampShowBeams", IsChecked = true };
    readonly StackPanel _members = new() { Spacing = 5 };
    readonly TextBox _groupName = new()
    {
        Name = "LampGroupName", FontSize = 12, Padding = new Thickness(6, 3), MinWidth = 0,
        MinHeight = 29, VerticalContentAlignment = VerticalAlignment.Center, Watermark = "Group name", MaxLength = 63,
    };
    readonly ComboBox _group = Choice("LampGroup");
    readonly TextBlock _summary = Heading("");
    Grid _nameRow = null!;

    Control BuildSelection()
    {
        _icons.Apply(_showBeams, "beams_move", "Aim", "Show beam handles and drag to aim");
        _showBeams.IsCheckedChanged += (_, _) => PreviewScene();
        Avalonia.Automation.AutomationProperties.SetName(_group, "Add to group");
        _group.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _group.VerticalAlignment = VerticalAlignment.Center;
        _group.SelectionChanged += (_, _) =>
        {
            if (_binding || _group.SelectedIndex < 0) return;
            _nameRow.IsVisible = _group.SelectedIndex == _group.ItemCount - 1;
            if (_nameRow.IsVisible)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_nameRow.IsVisible) _groupName.Focus(); });
                return;
            }
            if (_group.SelectedIndex > 0 && _group.SelectedItem is string name) SetGroup(_selected.ToArray(), name);
        };
        Avalonia.Automation.AutomationProperties.SetName(_groupName, "Group name");
        ToolTip.SetTip(_groupName, "Up to 63 letters A–Z, digits or underscores");
        void CreateGroup()
        {
            string name = (_groupName.Text ?? "").Trim().ToUpperInvariant();
            if (name.Length == 0) { Message("Enter a group name."); return; }
            if (_blocks.Any(b => b.Lamp.Group == name)) { Message("Choose a new name or join the existing group."); return; }
            SetGroup(_selected.ToArray(), name);
        }
        var assign = EditorControls.Button("Create", CreateGroup);
        assign.Name = "LampAssignGroup";
        _nameRow = Row("*,Auto", _groupName, assign);
        _groupName.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) CreateGroup();
            else if (e.Key == Avalonia.Input.Key.Escape) _group.SelectedIndex = 0;
            else return;
            e.Handled = true;
        };
        _summary.TextTrimming = TextTrimming.CharacterEllipsis;
        var icons = Scroll(_members, 320);
        icons.MinHeight = 178;
        return EditorControls.Vertical(icons, Row("*,1.2*,Auto", _summary, _group, _showBeams), _nameRow);
    }

    void BindMembers()
    {
        _members.Children.Clear();
        _groupName.Text = "";
        _nameRow.IsVisible = false;
        int count = _blocks.Count + (Adding ? 1 : 0);
        var grouped = Enumerable.Range(0, count).GroupBy(i => Lamp(i).Group).ToArray();
        var cards = new WrapPanel();
        var choices = new List<string> { "Add to group" };
        foreach (var group in grouped.Where(g => g.Key.Length > 0))
        {
            cards.Children.Add(GroupCard(group.Key, group.ToArray()));
            choices.Add(group.Key);
        }
        choices.Add("Create new");
        if (cards.Children.Count > 0) _members.Children.Add(cards);
        int[] loose = grouped.FirstOrDefault(g => g.Key.Length == 0)?.ToArray() ?? [];
        int selected = loose.Count(_selected.Contains);
        if (loose.Length > 0)
        {
            _members.Children.Add(EditorControls.Label($"Ungrouped · {selected} of {loose.Length} selected"));
            var row = new WrapPanel();
            var all = new ToggleButton { Name = "LampAll", IsChecked = selected == loose.Length, IsEnabled = !Adding };
            _icons.Apply(all, "lamp_all", "All", "Select all ungrouped lights", 38);
            all.Click += (_, _) => ToggleSelection(loose);
            row.Children.Add(all);
            foreach (int i in loose) row.Children.Add(Member(i, false));
            _members.Children.Add(row);
        }
        _group.ItemsSource = choices;
        var groups = _selected.Select(i => Lamp(i).Group).Distinct().ToArray();
        _group.SelectedIndex = groups.Length == 1 && groups[0] != "" ? choices.IndexOf(groups[0]) : 0;
        _group.IsEnabled = _selected.Count > 0 && _selected.All(Editable);
        _showBeams.IsEnabled = _selected.Count > 0;
        ShowActive();
    }

    void ShowActive()
    {
        _summary.Text = _selected.Count switch
        {
            0 => _blocks.Count == 0 ? "No lights" : "Select a light",
            1 => Adding ? "New light" : $"Light #{_selected[0] + 1}",
            _ => $"#{_selected[0]+1} active · {_selected.Count} selected",
        };
        foreach (var (index, row) in _modelRows)
        {
            bool active = _selected.Count > 1 && _selected[0] == index;
            row.BorderBrush = active ? Brush.Parse("#D99825") : EditorTheme.CardBorder;
            row.Background = active ? Brush.Parse("#F8E7CC") : EditorTheme.SectionBody;
        }
    }

    void MakeActive(int index)
    {
        if (_selected.Count == 0 || _selected[0] == index || !_selected.Remove(index)) return;
        _selected.Insert(0, index);
        ShowActive();
        ShowMount();
    }

    void ActivateBeam(int index)
    {
        if (_selected.Contains(index)) MakeActive(index);
        else Select([index, .. _selected]);
    }

    void ToggleSelection(int[] indices)
    {
        var others = _selected.Except(indices);
        Select(indices.All(_selected.Contains) ? others.ToArray() : [.. indices, .. others]);
    }

    Control GroupCard(string name, int[] indices)
    {
        bool active = indices.Any(_selected.Contains);
        bool whole = indices.All(_selected.Contains);
        var title = Heading(name);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(3, 0);
        ToolTip.SetTip(title, name);
        var tiles = new WrapPanel();
        foreach (int i in indices) tiles.Children.Add(Member(i, true));
        // The group selector always occupies the bottom right corner of the three-column card.
        while (tiles.Children.Count % 3 != 2) tiles.Children.Add(new Border { Width = 49, Height = 48 });
        var select = new ToggleButton { Name = "LampGroup_" + name, IsChecked = whole, IsEnabled = !Adding };
        _icons.Apply(select, "group_select", "All", $"Select the whole group · {name}", 38);
        select.Click += (_, _) => ToggleSelection(indices);
        tiles.Children.Add(new Border { Width = 49, Height = 48, Child = select });
        var content = EditorControls.Vertical(title, tiles);
        content.Spacing = 1;
        return new Border
        {
            Width = 166, Padding = new Thickness(6, 4), Margin = new Thickness(0, 0, 6, 2),
            Background = active ? Brush.Parse("#F8E7CC") : EditorTheme.SectionBody,
            BorderBrush = active ? Brush.Parse("#D99825") : EditorTheme.ButtonBorder,
            BorderThickness = new Thickness(1.5), Child = content,
        };
    }

    Control Member(int i, bool grouped)
    {
        var fixture = Fixture(i);
        var member = new ToggleButton
        {
            Name = "LampMember" + i, IsChecked = _selected.Contains(i), IsEnabled = !Adding || i == _blocks.Count,
        };
        string tip = $"#{i + 1} · {fixture?.Name ?? Lamp(i).Fixture}\nClick to activate. Click the active light to deselect.";
        _icons.Apply(member, "lamp_" + fixture?.Shape.ToString().ToLowerInvariant(), (i+1).ToString(), tip, 38);
        member.Click += (_, _) =>
        {
            if (Adding) { member.IsChecked = true; return; }
            if (_selected.Count > 0 && _selected[0] == i) ToggleSelection([i]);
            else
            {
                member.IsChecked = true;
                ActivateBeam(i);
            }
        };
        var cell = new Grid { Width = grouped ? 49 : 44, Height = grouped ? 48 : 40, Children = { member } };
        if (grouped && Editable(i))
        {
            var remove = new Button { Name = "LampUngroup" + i, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, IsEnabled = !Adding || i == _blocks.Count };
            _icons.Apply(remove, "cross", "×", $"Remove light #{i+1} from this group", 16);
            remove.Click += (_, _) => SetGroup([i], "");
            cell.Children.Add(remove);
        }
        return cell;
    }

    void Select(IReadOnlyList<int> indices)
    {
        if (!FinishEdits()) { Bind(); return; }
        _selected.Clear();
        _selected.AddRange(indices);
        Bind();
    }

    void SetGroup(int[] indices, string name)
    {
        if (!Writable || _session == null || _source != _session.Document || indices.Length == 0) return;
        try
        {
            if (_placementIndex is int pending && indices.Length == 1 && indices[0] == pending)
            {
                WorldLightBlocks.ValidateGroup(name);
                _drafts[pending] = Lamp(pending) with { Group = name };
                Bind();
                _view.Focus();
                return;
            }
            if (!FinishEdits()) return;
            var next = WorldLightBlocks.UpdateGroups(_source, indices, name);
            _selected.Clear();
            _selected.AddRange(indices);
            if (ReferenceEquals(next, _source)) Bind();
            else _session.Apply(next, name.Length == 0 ? "Ungroup WorldLight lamps" : "Group WorldLight lamps");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Message(ex.Message); }
    }
}
