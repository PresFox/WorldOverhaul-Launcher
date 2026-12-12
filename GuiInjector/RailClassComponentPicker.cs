using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal static class RailClassComponentPicker
{
    const int CardWidth = 184, CardHeight = 166, Gap = 10;

    internal static async Task<RailClassAssetOption?> ChooseAsync(Window owner, string key, string label,
        IReadOnlyList<RailClassAssetOption> options, RailClassAssetOption? active, string era,
        Func<RailClassAssetOption, IEnumerable<string>> previews)
    {
        int count = options.Count + 1;
        int columns = count <= 5 ? count : Math.Min(5, (count + 1) / 2);
        int rows = (count + columns - 1) / columns;
        var dialog = new Window
        {
            Name = "RailClassComponentPicker", Title = label, Icon = owner.Icon, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            // Reserve room for the scrollbar and pixel rounding at fractional Windows scaling.
            Width = Math.Max(448, columns * (CardWidth + Gap) + 56),
            Height = Math.Min(640, 152 + rows * (CardHeight + Gap)), MinWidth = 448, MinHeight = 300,
            Background = Brush.Parse("#F0E9D8"), Foreground = Brush.Parse("#29352F")
        };
        var header = new Grid { Children = { new TextBlock
        {
            Text = "Choose " + label.ToLowerInvariant(), FontSize = 23, FontWeight = FontWeight.SemiBold
        } } };
        if (key is "CATANARY_SET" or "SIGNAL_MODEL")
            header.Children.Add(new TextBlock { Text = char.ToUpperInvariant(era[0]) + era[1..] + " era",
                FontSize = 14, Foreground = Brush.Parse("#625F50"), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center });
        var cards = new WrapPanel { Name = "RailClassComponentChoices", Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new(Gap, 0, 0, 0) };
        cards.Children.Add(ComingSoon(create: true));
        var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Classes = { "editorAction", "secondaryAction" } };
        var select = new Button { Content = "Select", IsDefault = true, Classes = { "editorAction", "saveAction" } };
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = Gap };
        footer.Children.Add(ComingSoon(create: false));
        Grid.SetColumn(cancel, 2);
        Grid.SetColumn(select, 3);
        footer.Children.Add(cancel);
        footer.Children.Add(select);
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        dialog.Content = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12,
            Children = { header, scroll, footer } };

        RailClassAssetOption? selected = active;
        var tiles = new List<(Button Card, Border Check)>();
        var images = new Dictionary<string, Bitmap?>(StringComparer.OrdinalIgnoreCase);
        void Highlight(RailClassAssetOption? choice)
        {
            selected = choice;
            select.IsEnabled = selected != null;
            foreach (var (card, check) in tiles)
            {
                bool chosen = Equals(card.Tag, choice);
                card.Classes.Set("selected", chosen);
                card.BorderBrush = Brush.Parse(chosen ? "#78501F" : "#B5A889");
                card.Background = Brush.Parse(chosen ? "#EBDBB6" : "#FFFBF2");
                card.BorderThickness = new(chosen ? 3 : 1);
                card.Padding = new(chosen ? 6 : 8);
                check.IsVisible = chosen;
                AutomationProperties.SetHelpText(card, chosen ? "Selected" : "Choose this option");
            }
        }
        try
        {
            foreach (var option in options)
            {
                var check = new Border
                {
                    Background = Brush.Parse("#78501F"), CornerRadius = new(12), Width = 24, Height = 24,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "✓", FontSize = 16, FontWeight = FontWeight.Bold,
                        Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center }
                };
                var name = new TextBlock { Text = key == "RAIL_TEXTURE" ? TextureLabel(option.Name) : option.Name,
                    FontSize = 14, FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(name, 1);
                var card = new Button
                {
                    Name = "RailClassOption_" + tiles.Count, Tag = option, Width = CardWidth, Height = CardHeight,
                    Margin = new(0, 0, Gap, Gap), CornerRadius = new(5),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                    Content = new Grid { RowDefinitions = new("*,42"), RowSpacing = 4,
                        Children = { Preview(option, previews, images, key == "RAIL_TEXTURE"), check, name } }
                };
                AutomationProperties.SetName(card, option.Name);
                ToolTip.SetTip(card, option.Name);
                card.Click += (_, _) => Highlight(option);
                cards.Children.Add(card);
                tiles.Add((card, check));
            }
            Highlight(active);
            cancel.Click += (_, _) => dialog.Close(null);
            select.Click += (_, _) => { if (selected != null) dialog.Close(selected); };
            return await dialog.ShowDialog<RailClassAssetOption?>(owner);
        }
        finally { foreach (var image in images.Values) image?.Dispose(); }
    }

    static string TextureLabel(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
        if (name.Length == 0) return file;
        return name.Equals("hsr", StringComparison.OrdinalIgnoreCase) ? "HSR" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    static Button ComingSoon(bool create)
    {
        string title = create ? "Create new" : "Edit model";
        var text = new StackPanel { Spacing = create ? 6 : 0, VerticalAlignment = VerticalAlignment.Center };
        if (create) text.Children.Add(new TextBlock { Text = "+", FontSize = 44, HorizontalAlignment = HorizontalAlignment.Center });
        text.Children.Add(new TextBlock { Text = title, FontSize = create ? 17 : 15,
            FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        text.Children.Add(new TextBlock { Text = "(coming soon)", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new Button
        {
            Name = create ? "RailClassCreateNew" : "RailClassEditModel", IsEnabled = false,
            Width = create ? CardWidth : 126, Height = create ? CardHeight : 48,
            Margin = create ? new(0, 0, Gap, Gap) : default,
            Foreground = Brush.Parse(create ? "#386348" : "#415D70"),
            Template = new FuncControlTemplate<Button>((_, _) => new Border
            {
                CornerRadius = new(5), BorderThickness = new(1), Child = text,
                Background = Brush.Parse(create ? "#E5EFE5" : "#E1E9EB"),
                BorderBrush = Brush.Parse(create ? "#79A389" : "#9EAEB5")
            })
        };
        AutomationProperties.SetName(button, title + " (coming soon)");
        return button;
    }

    static Control Preview(RailClassAssetOption option, Func<RailClassAssetOption, IEnumerable<string>> previews,
        Dictionary<string, Bitmap?> images, bool railSurface)
    {
        if (option.DisablesComponent)
            return new TextBlock { Text = "⊘", FontSize = 46, Foreground = Brush.Parse("#958C7A"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var panel = new Grid { ColumnSpacing = 4, ClipToBounds = true };
        try
        {
            foreach (string path in previews(option))
            {
                if (!images.TryGetValue(path, out var bitmap))
                    images[path] = bitmap = path.EndsWith(".nmf", StringComparison.OrdinalIgnoreCase)
                        ? RailComponentMeshPreview.Render(path) : MainWindow.CatalogueReadThumbnail(path, railSurface ? 768 : 160);
                if (bitmap == null) continue;
                // Show a full-width section of the long rail strip at its true aspect ratio.
                var image = new Image { Source = bitmap, Stretch = railSurface ? Stretch.UniformToFill : Stretch.Uniform };
                RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
                Grid.SetColumn(image, panel.ColumnDefinitions.Count);
                panel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                panel.Children.Add(image);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or
            UnauthorizedAccessException or InvalidOperationException or JsonException or NotSupportedException)
        {
            // Artwork is optional. A missing image must not prevent selection.
        }
        if (panel.Children.Count == 0) panel.Children.Add(new TextBlock { Text = "No preview",
            Foreground = Brush.Parse("#746E61"), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center });
        return panel;
    }
}
