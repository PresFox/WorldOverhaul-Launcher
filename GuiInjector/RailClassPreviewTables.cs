using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal sealed class RailClassPreviewTables : Grid
{
    readonly TextBlock era = Label("Mid era");
    readonly Grid components = Appearance();
    readonly int fixedRows;
    readonly bool guideway;

    internal RailClassPreviewTables(string runtime, RailClassLibrary library, RailClassDraft draft,
        NumericUpDown? mastOffset, NumericUpDown signalOffset, Action changed)
    {
        guideway = draft.Settings.GetValueOrDefault("FORM_SUPPORT") == "BRIDGE";
        ColumnDefinitions = new("2*,3*");
        ColumnSpacing = 10;
        var appearance = Table("RailClassAppearanceTable");
        appearance.Content = components;
        Children.Add(appearance);
        var packs = Table("RailClassPacksTable");
        SetColumn(packs, 1);
        Children.Add(packs);
        // Only read existing catalogue choices. The draft keeps references and
        // never opens a model or material for editing.
        using var catalogue = new RailClassAssets(runtime, draft);
        if (!guideway)
        {
            foreach (var (key, label) in new[] {
                ("SLEEPER_MODEL", "Sleepers"), ("RAIL_MATERIAL", "Rails"), ("BALLAST_MATERIAL", "Ballast"),
                ("RAIL_TEXTURE", "Rail surface"), ("SLEEPER_MATERIAL", "Sleeper surface") })
            {
                var (options, active, available, error) = Choices(key);
                var picker = new ComboBox { Name = "RailClass_" + key, ItemsSource = options, SelectedItem = active,
                    IsEnabled = available, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center, MinHeight = 32, FontSize = 14 };
                AutomationProperties.SetName(picker, label);
                ToolTip.SetTip(picker, error ?? active?.Name);
                var source = Label(active?.Name ?? "Unavailable");
                ToolTip.SetTip(source, source.Text);
                var edit = EditButton(key, label, available);
                edit.Click += (_, _) =>
                {
                    source.IsVisible = false;
                    picker.IsVisible = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!picker.IsEffectivelyVisible) return;
                        picker.Focus();
                        picker.IsDropDownOpen = true;
                    }, DispatcherPriority.Loaded);
                };
                picker.SelectionChanged += (_, _) =>
                {
                    if (picker.SelectedItem is not RailClassAssetOption selection) return;
                    ToolTip.SetTip(picker, selection.Name);
                    Apply(key, source, selection);
                };
                picker.DropDownClosed += (_, _) =>
                {
                    picker.IsVisible = false;
                    source.IsVisible = true;
                };
                Row(components, Label(label), new Grid { Children = { source, picker } }, edit);
            }
        }

        var wire = Selector("WIRE_MATERIAL", "Wire material");
        Row(components, Label("Railway wires"), wire.Source, wire.Edit);
        fixedRows = components.RowDefinitions.Count;
        var equipment = new Grid { ColumnDefinitions = new("*,172"), Background = Edge,
            RowSpacing = 1, ColumnSpacing = 1 };
        era.HorizontalAlignment = HorizontalAlignment.Right;
        Row(equipment, Label("Catenary & signals"), era);
        Row(equipment, guideway ? Field("Catenary set", Label("Integrated power")) : Pack("CATANARY_SET", "Catenary set"),
            Field("Mast offset (m)", mastOffset is null ? Label("Not applicable") : mastOffset));
        Row(equipment, Pack("SIGNAL_MODEL", "Signal set"), Field("Signal offset (m)", signalOffset));
        packs.Content = equipment;

        Control Pack(string key, string label)
        {
            var (source, edit) = Selector(key, label);
            SetColumn(edit, 1);
            return Field(label, new Grid { ColumnDefinitions = new("*,74"), ColumnSpacing = 8,
                MinHeight = 32, Children = { source, edit } });
        }

        (TextBlock Source, Button Edit) Selector(string key, string label)
        {
            var (options, active, available, error) = Choices(key);
            var source = Label(active?.Name ?? "Unavailable");
            source.Name = "RailClass_" + key;
            ToolTip.SetTip(source, error ?? source.Text);
            var edit = EditButton(key, label.ToLowerInvariant(), available);
            edit.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is not Window owner) return;
                var selection = await ChoosePack(owner, label, options, active);
                if (selection == null || selection == active) return;
                active = selection;
                Apply(key, source, selection);
            };
            return (source, edit);
        }

        void Apply(string key, TextBlock source, RailClassAssetOption selection)
        {
            source.Text = selection.Name;
            ToolTip.SetTip(source, source.Text);
            if (selection.Reference.Length == 0) draft.Settings.Remove(key);
            else draft.Settings[key] = selection.Reference;
            changed();
        }

        (List<RailClassAssetOption>, RailClassAssetOption?, bool, string?) Choices(string key)
        {
            var options = new List<RailClassAssetOption>();
            string current = draft.Settings.GetValueOrDefault(key, "");
            string? error = null;
            try
            {
                if (key == "RAIL_TEXTURE")
                    options.AddRange(library.Choices(key).Select(file => new RailClassAssetOption(file, file)));
                else options.AddRange(catalogue.Options(key));
                if (key == "SIGNAL_MODEL")
                {
                    var inherited = catalogue.DefaultReference(key);
                    var name = options.FirstOrDefault(o => o.Reference == inherited)?.Name;
                    options.Insert(0, new("", name == null ? "Default" : "Default · " + name));
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or
                InvalidDataException or ArgumentException or InvalidOperationException) { error = ex.Message; }
            bool available = options.Count > 0;
            var active = options.FirstOrDefault(o => o.Reference.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (active == null && current.Length > 0)
            {
                active = new(current, current);
                options.Add(active);
            }
            return (options, active, available, error);
        }
    }

    static Button EditButton(string key, string label, bool available)
    {
        var edit = CatalogueAppearanceTable.ActionButton("RailClassEdit_" + key, "Edit");
        edit.MinHeight = 28;
        edit.MinWidth = 66;
        edit.Padding = new(8, 2);
        edit.VerticalAlignment = VerticalAlignment.Center;
        edit.HorizontalAlignment = HorizontalAlignment.Stretch;
        edit.IsEnabled = available;
        AutomationProperties.SetName(edit, "Edit " + label);
        return edit;
    }

    static Task<RailClassAssetOption?> ChoosePack(Window owner, string label,
        IReadOnlyList<RailClassAssetOption> options, RailClassAssetOption? active)
    {
        var dialog = new Window { Name = "RailClassPackPicker", Title = label, Icon = owner.Icon,
            Width = 440, MinWidth = 320, Height = Math.Clamp(118 + 40 * options.Count, 220, 460), MinHeight = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Paper };
        var choices = new ListBox { ItemsSource = options, SelectedItem = active, Background = Paper };
        AutomationProperties.SetName(choices, label);
        var cancel = new Button { Content = "Cancel", IsCancel = true, Classes = { "editorAction", "secondaryAction" } };
        var select = new Button { Content = "Select", IsDefault = true, IsEnabled = active != null,
            Classes = { "editorAction", "saveAction" } };
        choices.SelectionChanged += (_, _) => select.IsEnabled = choices.SelectedItem != null;
        cancel.Click += (_, _) => dialog.Close(null);
        select.Click += (_, _) => dialog.Close(choices.SelectedItem);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, select } };
        SetRow(actions, 1);
        dialog.Content = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 12,
            Margin = new(16), Children = { choices, actions } };
        dialog.Opened += (_, _) => choices.Focus();
        return dialog.ShowDialog<RailClassAssetOption?>(owner);
    }

    internal void ShowAssets(JsonElement reply, string selectedEra)
    {
        era.Text = char.ToUpperInvariant(selectedEra[0]) + selectedEra[1..] + " era";
        if (!guideway || !reply.TryGetProperty("railAssets", out var assets)) return;
        // Refresh only the preview's deck and tower rows. The authored wire
        // selection belongs to the class and survives a change of era.
        while (components.RowDefinitions.Count > fixedRows)
        {
            components.Children.RemoveRange(components.Children.Count - components.ColumnDefinitions.Count,
                components.ColumnDefinitions.Count);
            components.RowDefinitions.RemoveAt(components.RowDefinitions.Count - 1);
        }
        foreach (var item in assets.EnumerateArray())
        {
            string? role = item.GetProperty("role").GetString();
            if (role is not ("guideway" or "tower")) continue;
            string file = Path.GetFileName(item.GetProperty("model").GetString()!);
            Row(components, Label(role == "tower" ? "End tower" : "Guideway"), Label(file), Label(""));
        }
    }

    static readonly IBrush Edge = Brush.Parse("#C9C0AB"), Header = Brush.Parse("#E5DDC8"),
        Paper = Brush.Parse("#FCF9F0"), Alternate = Brush.Parse("#F5F0E3");

    static ScrollViewer Table(string name) => new()
    {
        Name = name, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Label("Loading rail assets…")
    };

    static TextBlock Label(string text) => new() { Text = text, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center };

    static Grid Appearance()
    {
        var rows = new Grid { ColumnDefinitions = new("1.1*,2*,90"), Background = Edge, RowSpacing = 1, ColumnSpacing = 1 };
        Row(rows, Label("Component"), Label("Source"), Label(""));
        return rows;
    }

    static Control Field(string title, Control value)
    {
        value.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 5, Margin = new(4),
            Children = { Label(title), value } };
    }

    static void Row(Grid grid, params Control[] cells)
    {
        int r = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = r == 0 ? GridLength.Auto : GridLength.Star, MinHeight = 32 });
        for (int c = 0; c < cells.Length; c++)
        {
            if (r == 0 && cells[c] is TextBlock heading) heading.FontWeight = FontWeight.SemiBold;
            var cell = new Border { Background = r == 0 ? Header : r % 2 == 1 ? Paper : Alternate,
                Padding = new(8, 3), Child = cells[c] };
            SetRow(cell, r);
            SetColumn(cell, c);
            grid.Children.Add(cell);
        }
    }
}
