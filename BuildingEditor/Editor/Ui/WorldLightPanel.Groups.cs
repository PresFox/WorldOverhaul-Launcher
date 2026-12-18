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
    readonly Button _create = new() { Name = "LampNewGroup" };
    readonly Button _join = new() { Name = "LampJoinGroup" };
    readonly TextBlock _summary = Heading("");
    Grid _nameRow = null!;

    Control BuildSelection()
    {
        _icons.Apply(_showBeams, "beams_move", "Aim", "Show beam handles and drag to aim");
        _icons.Apply(_create, "group_new", "New", "Create a group from the selected lights");
        _icons.Apply(_join, "group_add", "Join", "Add selected lights to an existing group");
        _showBeams.IsCheckedChanged += (_, _) => PreviewScene();
        Avalonia.Automation.AutomationProperties.SetName(_groupName, "Group name");
        ToolTip.SetTip(_groupName, "Up to 63 letters A–Z, digits or underscores");
        var assign = EditorControls.Button("Create", () =>
        {
            string name = (_groupName.Text ?? "").Trim().ToUpperInvariant();
            if (name.Length == 0) { Message("Enter a group name."); return; }
            if (_blocks.Any(b => b.Lamp.Group == name)) { Message("Choose a new name or join the existing group."); return; }
            SetGroup(_selected.ToArray(), name);
        });
        assign.Name = "LampAssignGroup";
        _nameRow = Row("*,Auto,Auto", _groupName, assign, EditorControls.Button("Cancel", () => _nameRow.IsVisible = false));
        _create.Click += (_, _) =>
        {
            _nameRow.IsVisible = !_nameRow.IsVisible;
            if (_nameRow.IsVisible) _groupName.Focus();
        };
        _summary.TextTrimming = TextTrimming.CharacterEllipsis;
        return EditorControls.Vertical(Scroll(_members, 213), Row("*,Auto,Auto,Auto", _summary, _create, _join, _showBeams), _nameRow);
    }

    void BindMembers()
    {
        _members.Children.Clear();
        _groupName.Text = "";
        _nameRow.IsVisible = false;
        int count = _blocks.Count + (Adding ? 1 : 0);
        var grouped = Enumerable.Range(0, count).GroupBy(i => Lamp(i).Group).ToArray();
        var cards = new WrapPanel();
        var menu = new MenuFlyout();
        foreach (var group in grouped.Where(g => g.Key.Length > 0))
        {
            var indices = group.ToArray();
            cards.Children.Add(GroupCard(group.Key, indices));
            var item = new MenuItem { Header = group.Key };
            item.Click += (_, _) => SetGroup(_selected.ToArray(), group.Key);
            menu.Items.Add(item);
        }
        if (cards.Children.Count > 0) _members.Children.Add(cards);
        int[] loose = grouped.FirstOrDefault(g => g.Key.Length == 0)?.ToArray() ?? [];
        int selected = loose.Count(_selected.Contains);
        if (loose.Length > 0)
        {
            _members.Children.Add(EditorControls.Label($"Ungrouped · {selected} of {loose.Length} selected"));
            var row = new WrapPanel();
            var all = new ToggleButton { Name = "LampAll", IsChecked = selected == loose.Length, IsEnabled = !Adding };
            _icons.Apply(all, "lamp_all", "All", "Select all ungrouped lights", 38);
            all.Click += (_, _) => Select(selected == loose.Length ? [] : loose);
            row.Children.Add(all);
            foreach (int i in loose) row.Children.Add(Member(i, false));
            _members.Children.Add(row);
        }
        _join.Flyout = menu.Items.Count == 0 ? null : menu;
        _create.IsEnabled = !Adding && selected > 0 && _selected.All(Editable);
        _join.IsEnabled = _create.IsEnabled && _join.Flyout != null;
        _showBeams.IsEnabled = _selected.Count > 0;
        _summary.Text = _selected.Count switch
        {
            0 => count == 0 ? "No lights" : "Select a light",
            1 => Adding ? "New light" : $"Light #{_selected[0] + 1}",
            _ when selected == 0 => $"{Lamp(_selected[0]).Group} · {_selected.Count} lights",
            _ => $"{selected} lights selected",
        };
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
        select.Click += (_, _) => Select(whole ? [] : indices);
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
        string tip = $"#{i + 1} · {fixture?.Name ?? Lamp(i).Fixture}";
        _icons.Apply(member, "lamp_" + fixture?.Shape.ToString().ToLowerInvariant(), (i+1).ToString(), tip, 38);
        member.Click += (_, _) =>
        {
            if (Adding) { member.IsChecked = true; return; }
            if (grouped) { Select([i]); return; }
            var next = _selected.Where(n => Lamp(n).Group == "").ToList();
            if (!next.Remove(i)) next.Insert(0, i);
            Select(next);
        };
        var cell = new Grid { Width = grouped ? 49 : 44, Height = grouped ? 48 : 40, Children = { member } };
        if (grouped && Editable(i))
        {
            var remove = new Button { Name = "LampUngroup" + i, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, IsEnabled = !Adding };
            _icons.Apply(remove, "cross", "×", $"Remove light #{i+1} from this group", 16);
            remove.Click += (_, _) => SetGroup([i], "");
            cell.Children.Add(remove);
        }
        return cell;
    }

    void Select(IReadOnlyList<int> indices)
    {
        if (!FinishEdits()) { BindMembers(); return; }
        _selected.Clear();
        _selected.AddRange(indices);
        Bind();
    }

    void SetGroup(int[] indices, string name)
    {
        if (!Writable || _session == null || _source != _session.Document || indices.Length == 0 || !FinishEdits()) return;
        try
        {
            var next = WorldLightBlocks.UpdateGroups(_source, indices, name);
            _selected.Clear();
            _selected.AddRange(indices);
            if (ReferenceEquals(next, _source)) Bind();
            else _session.Apply(next, name.Length == 0 ? "Ungroup WorldLight lamps" : "Group WorldLight lamps");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Message(ex.Message); }
    }
}
