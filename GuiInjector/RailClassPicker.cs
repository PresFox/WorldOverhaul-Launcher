using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    internal static bool SharesUpgradeCategory(RailClassEntry entry, RailClassEntry? other) =>
        entry.Settings.TryGetValue("UPGRADE_CATEGORY", out var category) && !string.IsNullOrWhiteSpace(category) &&
        string.Equals(category, other?.Settings.GetValueOrDefault("UPGRADE_CATEGORY"), StringComparison.OrdinalIgnoreCase);

    internal static double? RailClassMaximumTrackSpeed(RailClassEntry entry)
    {
        string? value = SettingsTokens.Read(entry.Block, "MAX_TRACK_SPEED");
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double speed)
            && double.IsFinite(speed) && speed > 0 ? speed : null;
    }

    internal static bool RailClassSupportsDefinition(RailClassEntry entry, DefinitionDraft draft)
    {
        string form = (draft.Get("FORM") ?? (draft.Family == "rail_bridges" ? "BRIDGE" : "SURFACE")).ToUpperInvariant();
        if (form is not ("SURFACE" or "BRIDGE" or "TUNNEL")) return false;
        string? support = SettingsTokens.Read(entry.Block, "FORM_SUPPORT") ?? entry.Settings.GetValueOrDefault("FORM_SUPPORT");
        // The native registry defaults an omitted FORM_SUPPORT to all three forms.
        return support == null || support.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(form, StringComparer.OrdinalIgnoreCase);
    }

    internal async Task<RailClassEntry?> ChooseDefinitionRailClassAsync(Window owner, DefinitionDraft draft,
        IReadOnlyList<RailClassEntry> existing)
    {
        var images = new List<Bitmap>();
        string? currentId = draft.Get("RAIL_CLASS");
        var current = existing.FirstOrDefault(entry => string.Equals(entry.Id, currentId, StringComparison.OrdinalIgnoreCase));
        var choices = existing.Where(entry => string.IsNullOrWhiteSpace(currentId) || entry == current || SharesUpgradeCategory(entry, current))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        RailClassEntry? selected = choices.FirstOrDefault(entry => string.Equals(entry.Id, draft.Get("RAIL_CLASS"), StringComparison.OrdinalIgnoreCase));
        var dialog = new Window {
            Name = "RailClassPicker", Title = "Choose rail class", Width = 1000, Height = 680,
            MinWidth = 480, MinHeight = 340, ShowInTaskbar = false, Icon = owner.Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F5EFE1")
        };
        var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 10 };
        var toolbar = new StackPanel { Spacing = 6 };
        toolbar.Children.Add(CatalogueText("Choose a rail class", 20, "#2B342A", true));
        var search = AddCatalogueSearch(toolbar, new WrapPanel(), "", "Search rail classes by name or ID");
        search.Name = "RailClassSearch";
        body.Children.Add(toolbar);
        var cards = CatalogueGrid();
        var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); body.Children.Add(scroll);
        var status = CatalogueText("", 13, "#546050"); status.Name = "RailClassPickerSelection";
        Grid.SetRow(status, 2); body.Children.Add(status);
        var cancel = EditorActionButton("Cancel", () => dialog.Close((RailClassEntry?)null));
        cancel.Name = "CancelRailClass"; cancel.IsCancel = true; cancel.Classes.Add("secondaryAction");
        var apply = EditorActionButton("Select rail class", () => { if (selected != null) dialog.Close(selected); });
        apply.Name = "SelectRailClass"; apply.IsDefault = true; apply.Classes.Add("saveAction");
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, apply } };
        Grid.SetRow(footer, 3); body.Children.Add(footer);
        dialog.Content = body;
        var tiles = new Dictionary<RailClassEntry, Button>();
        void Selection()
        {
            bool visibleSelection = selected != null && cards.Children.Contains(tiles[selected]);
            apply.IsEnabled = visibleSelection;
            status.Text = visibleSelection ? $"Selected: {selected!.Name} ({selected.Id})" : "Choose a compatible rail class.";
            foreach (var (entry, tile) in tiles) {
                bool active = entry == selected;
                var frame = (Border)tile.Content!;
                frame.BorderBrush = Brush.Parse(active ? "#365F79" : "#B6B39F");
                frame.Background = Brush.Parse(active ? "#E3EFF5" : "#FFFEF9");
                AutomationProperties.SetHelpText(tile, active ? "Selected rail class" : "Choose this rail class");
            }
        }
        void Filter()
        {
            cards.Children.Clear();
            string query = search.Text?.Trim() ?? "";
            foreach (var entry in choices.Where(entry => entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase)))
                cards.Children.Add(tiles[entry]);
            scroll.Offset = default;
            Selection();
            if (cards.Children.Count == 0) status.Text = choices.Length > 0 ? "No rail classes match this search." :
                "No rail classes are available for this definition.";
        }
        try {
            foreach (var entry in choices) {
                var groups = entry.VehicleGroup.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(RailGroupLabel).ToArray();
                var frame = RailClassCard(entry, groups, images);
                frame.BorderThickness = new(2);
                var tile = new Button {
                    Name = "ClassPick_" + entry.Id, Content = frame, Padding = new(0), BorderThickness = new(0),
                    Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
                };
                AutomationProperties.SetName(tile, entry.Name + " (" + entry.Id + ")");
                tile.Click += (_, _) => { selected = entry; Selection(); };
                tiles.Add(entry, tile);
            }
            search.TextChanged += (_, _) => Filter();
            Filter();
            return await dialog.ShowDialog<RailClassEntry?>(owner);
        } finally { foreach (var image in images) image.Dispose(); }
    }
}
