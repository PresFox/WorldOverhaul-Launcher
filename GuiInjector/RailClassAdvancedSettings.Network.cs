using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed partial class RailClassAdvancedSettings
{
    static string[] Tokens(string? value) => value?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
    static string Label(string value) => value.Equals("HSR", StringComparison.OrdinalIgnoreCase) ? "HSR" :
        DefinitionDraft.Label(value.Replace("SOVIET_CONSTRUCTION_", "", StringComparison.OrdinalIgnoreCase));

    void BuildNetwork(StackPanel section, RailClassLibrary library)
    {
        // Use the same snapshot as the draft. Removing a class's only reference
        // to a group must not remove it from this session's list of choices.
        var classes = RailClassLibrary.Parse(draft.Snapshot);
        Multi(section, "VEHICLE_GROUP", "Vehicle group", Tokens(draft.VehicleGroup),
            classes.SelectMany(c => Tokens(c.VehicleGroup)), values => draft.VehicleGroup = string.Join(" ", values));
        Multi(section, "SERVICE_GROUP", "Service group", Tokens(draft.ServiceGroup),
            classes.SelectMany(c => Tokens(c.ServiceGroup)), values => draft.ServiceGroup = string.Join(" ", values));

        var refreshConnections = Setting("COMPATIBLE_CONNECTION", "Connections", ["RAIL"], "RAIL");
        const string upgrade = "UPGRADE_CATEGORY";
        var category = draft.Settings.GetValueOrDefault(upgrade);
        var categories = classes.Select(c => c.Settings.GetValueOrDefault(upgrade)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
        var select = Dropdown(upgrade, "Upgrade category");
        select.ItemsSource = categories;
        select.SelectedIndex = Array.FindIndex(categories, c => c.Equals(category, StringComparison.OrdinalIgnoreCase));
        select.PlaceholderText = "Choose…";
        select.SelectionChanged += (_, _) =>
        {
            if (select.SelectedItem is not string value) return;
            draft.Settings[upgrade] = value;
            changed();
        };
        AddRow(section, HeaderRow("Upgrade category", select), upgrade);
        Setting("FORM_SUPPORT", "Supported forms", ["SURFACE", "BRIDGE", "TUNNEL"], "SURFACE BRIDGE TUNNEL");
        var refreshPhases = Multi(section, "REQUIRED_PHASE", "Required phases", draft.RequiredPhases,
            classes.SelectMany(c => c.RequiredPhases), values => draft.RequiredPhases = [.. values]);

        // The Core validator reads the full installed phase catalogue. The
        // current selections remain usable while it runs off the UI thread.
        section.Loaded += Populate;
        async void Populate(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
        {
            section.Loaded -= Populate;
            try
            {
                refreshConnections(await Task.Run(library.RailConnections), null);
                var phases = await Task.Run(library.ConstructionPhases);
                var names = phases.ToDictionary(p => p.Token.TrimStart('$'), p => Label(p.Name), StringComparer.OrdinalIgnoreCase);
                refreshPhases(names.Keys, names);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                section.Children.Add(new TextBlock { Text = "Some choices could not be loaded. " + ex.Message,
                    FontSize = 12, Margin = new(8), Foreground = Brush.Parse("#903729"), TextWrapping = TextWrapping.Wrap });
            }
        }

        Action<IEnumerable<string>, Dictionary<string,string>?> Setting(string key, string title,
            string[] options, string fallback)
        {
            var original = draft.Settings.GetValueOrDefault(key);
            return Multi(section, key, title, Tokens(original ?? fallback), options, values =>
            {
                string selection = string.Join(" ", values);
                if (original == null && selection == fallback) draft.Settings.Remove(key);
                else draft.Settings[key] = selection;
            });
        }
    }

    static ComboBox Dropdown(string key, string label)
    {
        var box = new ComboBox
        {
            Name = "RailClassAdvanced_" + key, FontSize = 13, MinHeight = 26, Height = 28, Padding = new(6, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(box, label);
        return box;
    }

    static Grid HeaderRow(string title, ComboBox box)
    {
        var row = new Grid { ColumnDefinitions = new("*,122"), ColumnSpacing = 6, MinHeight = 30 };
        row.Children.Add(new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    sealed record Choice(string Token, string Name)
    {
        public override string ToString() => Name;
    }

    Action<IEnumerable<string>, Dictionary<string,string>?> Multi(StackPanel section, string key, string label,
        IEnumerable<string> values, IEnumerable<string> choices, Action<List<string>> write)
    {
        var selected = values.ToList();
        var options = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        var box = Dropdown(key, "Add to " + label);
        var tags = new WrapPanel { Name = "RailClassTags_" + key };
        var body = new StackPanel { Children = { HeaderRow(label, box), tags } };
        AddRow(section, body, key);
        Dictionary<string,string>? captions = null;
        string Caption(string token) => captions?.GetValueOrDefault(token) ?? Label(token);

        void Refresh()
        {
            var available = options.Except(selected, StringComparer.OrdinalIgnoreCase)
                .Select(token => new Choice(token, Caption(token))).OrderBy(c => c.Name).ToArray();
            box.SelectedIndex = -1;
            box.ItemsSource = available;
            box.IsEnabled = available.Length > 0;
            box.PlaceholderText = box.IsEnabled ? "Add…" : "All added";
            tags.Children.Clear();
            foreach (string token in selected)
            {
                var caption = Caption(token);
                var chip = new Button
                {
                    Name = "RailClassRemove_" + key + "_" + token,
                    Margin = new(0, 2, 5, 2), Padding = new(7, 1), MinHeight = 24, CornerRadius = new(4),
                    Background = Brush.Parse("#E2EBEF"), BorderBrush = Brush.Parse("#A1B3BD"), BorderThickness = new(1),
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children =
                    {
                        new TextBlock { Text = caption, FontSize = 13, Foreground = Brush.Parse("#28465B"),
                            MaxWidth = 250, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = "×", FontSize = 15, FontWeight = FontWeight.Bold,
                            Foreground = Brush.Parse("#A32E26"), VerticalAlignment = VerticalAlignment.Center }
                    } }
                };
                AutomationProperties.SetName(chip, "Remove " + caption);
                ToolTip.SetTip(chip, "Remove " + token);
                chip.Click += (_, _) => { selected.Remove(token); Commit(); };
                tags.Children.Add(chip);
            }
        }
        void Commit()
        {
            write(selected);
            Refresh();
            changed();
        }
        void Extend(IEnumerable<string> extra, Dictionary<string,string>? names)
        {
            options.UnionWith(extra);
            captions = names;
            Refresh();
        }
        Extend(choices, null);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not Choice item || selected.Contains(item.Token, StringComparer.OrdinalIgnoreCase)) return;
            selected.Add(item.Token);
            Commit();
        };
        return Extend;
    }
}
