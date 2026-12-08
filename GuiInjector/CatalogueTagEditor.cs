using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class CatalogueTagEditor : StackPanel
{
    readonly WrapPanel chips = new();
    readonly TextBox input;
    readonly List<string> tags = [];
    readonly Action changed;

    internal CatalogueTagEditor(string inputName, IEnumerable<string> values, Action changed)
    {
        this.changed = changed;
        input = new TextBox
        {
            Name = inputName, Watermark = "Type a tag and press Enter",
            MinHeight = 32, Padding = new Thickness(8, 4)
        };
        AutomationProperties.SetName(input, "Add tag");
        input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitPending();
        }, RoutingStrategies.Tunnel);
        foreach (var tag in values) AddChip(tag);
        Children.Add(chips);
        Children.Add(input);
    }

    internal IReadOnlyList<string> Tags => tags;
    internal string PendingText => input.Text ?? "";

    internal void CommitPending()
    {
        var value = PendingText.Trim();
        input.Text = "";
        if (value.Length == 0 || tags.Contains(value, StringComparer.OrdinalIgnoreCase)) return;
        AddChip(value);
        changed();
    }

    void AddChip(string value)
    {
        var label = new TextBlock
        {
            Text = value, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 240, TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(label, value);
        var remove = new Button
        {
            Content = "×", Tag = value, MinHeight = 26, MinWidth = 26, Padding = new Thickness(3, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = Brush.Parse("#A12E25"), FontSize = 18, FontWeight = FontWeight.SemiBold
        };
        AutomationProperties.SetName(remove, "Remove tag " + value);
        ToolTip.SetTip(remove, "Remove tag " + value);
        var chip = new Border
        {
            Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(8, 1, 2, 1),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Background = Brush.Parse("#F8F3E8"), BorderBrush = Brush.Parse("#BFB49B"),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { label, remove } }
        };
        tags.Add(value);
        chips.Children.Add(chip);
        remove.Click += (_, _) =>
        {
            int index = chips.Children.IndexOf(chip);
            tags.RemoveAt(index);
            chips.Children.RemoveAt(index);
            input.Focus();
            changed();
        };
    }
}
