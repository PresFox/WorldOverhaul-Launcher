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
    readonly ScrollViewer appearance = Table("RailClassAppearanceTable");
    readonly bool guideway;

    internal RailClassPreviewTables(string runtime, RailClassLibrary library, RailClassDraft draft,
        NumericUpDown? mastOffset, NumericUpDown signalOffset, Action changed)
    {
        guideway = draft.Settings.GetValueOrDefault("FORM_SUPPORT") == "BRIDGE";
        ColumnDefinitions = new("2*,3*");
        ColumnSpacing = 10;
        Children.Add(appearance);
        var packs = Table("RailClassPacksTable");
        SetColumn(packs, 1);
        Children.Add(packs);
        // Only read existing catalogue choices. The draft keeps references and
        // never opens a model or material for editing.
        using var catalogue = new RailClassAssets(runtime, draft);
        if (!guideway)
        {
            var rows = Appearance();
            foreach (var (key, label) in new[] {
                ("SLEEPER_MODEL", "Sleepers"), ("RAIL_MATERIAL", "Rails"), ("BALLAST_MATERIAL", "Ballast"),
                ("RAIL_TEXTURE", "Rail surface"), ("SLEEPER_MATERIAL", "Sleeper surface") })
            {
                var picker = Choices(key, label);
                var source = Label(picker.SelectedItem?.ToString() ?? "Unavailable");
                ToolTip.SetTip(source, source.Text);
                picker.IsVisible = false;
                var edit = CatalogueAppearanceTable.ActionButton("RailClassEdit_" + key, "Edit");
                edit.MinHeight = 28;
                edit.MinWidth = 66;
                edit.Padding = new(8, 2);
                edit.VerticalAlignment = VerticalAlignment.Center;
                edit.HorizontalAlignment = HorizontalAlignment.Stretch;
                edit.IsEnabled = picker.IsEnabled;
                AutomationProperties.SetName(edit, "Edit " + label);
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
                    source.Text = picker.SelectedItem?.ToString();
                    ToolTip.SetTip(source, source.Text);
                };
                picker.DropDownClosed += (_, _) =>
                {
                    picker.IsVisible = false;
                    source.IsVisible = true;
                };
                Row(rows, Label(label), new Grid { Children = { source, picker } }, edit);
            }
            appearance.Content = rows;
        }

        var equipment = new Grid { ColumnDefinitions = new("*,172"), Background = Edge,
            RowSpacing = 1, ColumnSpacing = 1 };
        era.HorizontalAlignment = HorizontalAlignment.Right;
        Row(equipment, Label("Catenary & signals"), era);
        Control catenary = guideway ? Label("Integrated power") : Choices("CATANARY_SET", "Catenary set");
        Row(equipment, Field("Catenary set", catenary),
            Field("Mast offset (m)", mastOffset is null ? Label("Not applicable") : mastOffset));
        Row(equipment, Field("Signal set", Choices("SIGNAL_MODEL", "Signal set")), Field("Signal offset (m)", signalOffset));
        packs.Content = equipment;

        ComboBox Choices(string key, string label)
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
            var picker = new ComboBox { Name = "RailClass_" + key, ItemsSource = options, SelectedItem = active,
                IsEnabled = available, HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center, MinHeight = 32, FontSize = 14 };
            AutomationProperties.SetName(picker, label);
            ToolTip.SetTip(picker, error ?? active?.Name);
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is not RailClassAssetOption selection) return;
                ToolTip.SetTip(picker, selection.Name);
                if (selection.Reference.Length == 0) draft.Settings.Remove(key);
                else draft.Settings[key] = selection.Reference;
                changed();
            };
            return picker;
        }
    }

    internal void ShowAssets(JsonElement reply, string selectedEra)
    {
        era.Text = char.ToUpperInvariant(selectedEra[0]) + selectedEra[1..] + " era";
        if (!guideway || !reply.TryGetProperty("railAssets", out var assets)) return;
        // Deck and tower models belong to the guideway definition, outside
        // the five surface selectors of a ground class.
        var rows = Appearance();
        foreach (var item in assets.EnumerateArray())
        {
            string? role = item.GetProperty("role").GetString();
            if (role is not ("guideway" or "tower")) continue;
            string file = Path.GetFileName(item.GetProperty("model").GetString()!);
            Row(rows, Label(role == "tower" ? "End tower" : "Guideway"), Label(file), Label(""));
        }
        appearance.Content = rows;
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
