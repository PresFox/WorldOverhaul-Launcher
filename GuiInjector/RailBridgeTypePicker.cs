using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal static class RailBridgeTypePicker
{
    internal static async Task<bool> ChooseDefinitionRailBridgeTypeAsync(Window owner, DefinitionDraft draft)
    {
        if (draft.Family != "rail_bridges") throw new IOException("Choose a rail bridge definition.");
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        bool guideway = RailDefinitionKind.IsElevatedGuideway(draft.Family, draft.Get("RAIL_CLASS"));
        if (await ChooseAsync(owner, ReadChoices(runtime, guideway), guideway, draft) is not {} selected) return false;
        RailBridgeTypeApplication.Apply(draft, selected);
        return true;
    }

    // Creation can choose a type before making a detached identity. No choice
    // creates a folder or saves a definition; callers own the eventual editor.
    internal static IReadOnlyList<RailBridgeTypeEntry> ReadChoices(string runtimeRoot, bool guideway) =>
        RailBridgeTypeLibrary.Read(runtimeRoot).Where(type => SupportsScope(type, guideway)).ToArray();

    internal static bool SupportsScope(RailBridgeTypeEntry type, bool guideway)
    {
        if (type.CompatibleRailClasses.Count > 0)
            return type.CompatibleRailClasses.Any(classId => RailDefinitionKind.IsGuidewayClass(classId) == guideway);
        return RailDefinitionKind.IsGuidewayClass(InfrastructureEdit.Value(type.DefinitionText, "RAIL_CLASS")) == guideway;
    }

    internal static async Task<RailBridgeTypeEntry?> ChooseAsync(Window owner,
        IReadOnlyList<RailBridgeTypeEntry> choices, bool guideway, DefinitionDraft? draft = null)
    {
        string noun = guideway ? "guideway" : "rail bridge";
        string title = "Choose " + noun + " type";
        var dialog = new Window {
            Name = "RailBridgeTypePicker", Title = title, Width = 1040, Height = 680,
            MinWidth = 720, MinHeight = 480, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush.Parse("#F0E9D8"), Foreground = Brush.Parse("#29352F")
        };
        var images = new List<Bitmap>();
        RailBridgeTypeEntry? selected = null;
        var body = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
        body.Children.Add(new StackPanel { Spacing = 5, Children = {
            new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = draft == null ? $"Choose the structure for the new {noun}." : $"Choose the structure and icon. A lower speed limit will reduce the {noun}’s maximum speed.",
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#68624F") }
        } });
        var search = new TextBox { Name = "RailBridgeTypeSearch", Watermark = $"Search {noun} types…" };
        Grid.SetRow(search, 1); body.Children.Add(search);
        var cards = new WrapPanel { Name = "RailBridgeTypeChoices", Orientation = Orientation.Horizontal };
        var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2); body.Children.Add(scroll);
        var status = new TextBlock { Name = "RailBridgeTypeStatus", TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Foreground = Brush.Parse("#68624F") };
        var cancel = new Button { Name = "CancelRailBridgeType", Content = "Cancel", IsCancel = true };
        cancel.Classes.Add("secondaryAction"); cancel.Click += (_, _) => dialog.Close((RailBridgeTypeEntry?)null);
        var apply = new Button { Name = "SelectRailBridgeType", Content = guideway ? "Select guideway type" : "Select bridge type", IsDefault = true, IsEnabled = false };
        apply.Classes.Add("saveAction");
        apply.Click += (_, _) => { if (selected != null) dialog.Close(selected); };
        var footer = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 10 };
        footer.Children.Add(status); Grid.SetColumn(cancel, 1); footer.Children.Add(cancel); Grid.SetColumn(apply, 2); footer.Children.Add(apply);
        Grid.SetRow(footer, 3); body.Children.Add(footer); dialog.Content = body;
        var tiles = new Dictionary<RailBridgeTypeEntry, Button>();
        void UpdateSelection()
        {
            apply.IsEnabled = selected != null;
            status.Text = selected == null ? title + "." : "Selected: " + selected.Name;
            foreach (var (entry, tile) in tiles)
            {
                bool active = entry == selected;
                tile.BorderBrush = Brush.Parse(active ? "#78501F" : "#B6B39F");
                tile.Background = Brush.Parse(active ? "#E8DEC4" : "#FFFCF3");
                if (active) AutomationProperties.SetHelpText(tile, $"Selected {noun} type");
            }
        }
        void Filter()
        {
            cards.Children.Clear(); string query = search.Text?.Trim() ?? "";
            foreach (var entry in choices.Where(entry => entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase))) cards.Children.Add(tiles[entry]);
            scroll.Offset = default; UpdateSelection();
            if (cards.Children.Count == 0) status.Text = choices.Count == 0 ? $"No {noun} types are installed." : $"No {noun} types match this search.";
        }
        try
        {
            foreach (var entry in choices)
            {
                var card = new Button { Name = "RailBridgeType_" + entry.Id, Width = 304, Margin = new Thickness(5), Padding = new Thickness(14),
                    BorderThickness = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var content = new StackPanel { Spacing = 9 };
                var picture = new Border { Height = 110, Background = Brush.Parse("#E8E1CE"), CornerRadius = new CornerRadius(4) };
                if (entry.PreviewPath is {} preview && File.Exists(preview))
                {
                    try { var bitmap = new Bitmap(preview); images.Add(bitmap); picture.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform }; }
                    catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException) { }
                }
                picture.Child ??= new TextBlock { Text = "No preview image", Foreground = Brush.Parse("#68624F"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(picture);
                content.Children.Add(new TextBlock { Text = entry.Name, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
                string alignment = entry.BridgeType == "curved" ? "Curved alignment" : "Straight only";
                content.Children.Add(new TextBlock { Text = alignment, Foreground = Brush.Parse("#37523C"), FontWeight = FontWeight.SemiBold });
                content.Children.Add(new TextBlock {
                    Text = "Compatible rail classes: " + (entry.CompatibleRailClasses.Count == 0 ? "not restricted" : string.Join(", ", entry.CompatibleRailClasses)),
                    TextWrapping = TextWrapping.Wrap
                });
                if (entry.MaxSpeedKmh is {} speed) content.Children.Add(new TextBlock { Text = $"Maximum speed: {speed:0.##} km/h" });
                string? reason = draft == null ? null : RailBridgeTypeApplication.UnavailableReason(draft, entry);
                if (reason != null)
                {
                    card.IsEnabled = false;
                    content.Children.Add(new TextBlock { Text = reason, Foreground = Brush.Parse("#AD3838"), TextWrapping = TextWrapping.Wrap });
                    ToolTip.SetTip(card, reason); ToolTip.SetShowOnDisabled(card, true);
                }
                AutomationProperties.SetName(card, entry.Name + ", " + alignment);
                card.Content = content;
                card.Click += (_, _) => { selected = entry; UpdateSelection(); };
                tiles.Add(entry, card);
            }
            search.TextChanged += (_, _) => Filter();
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close((RailBridgeTypeEntry?)null); } };
            Filter();
            return await dialog.ShowDialog<RailBridgeTypeEntry?>(owner);
        }
        finally { foreach (var image in images) image.Dispose(); }
    }
}
