using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

/// <summary>One grid keeps the header and every asset or material row on the same column boundaries.</summary>
internal class CatalogueAppearanceTable : Border
{
    static readonly IBrush Edge = Brush.Parse("#C3BAA5"), Divider = Brush.Parse("#D9D1BF"),
        Header = Brush.Parse("#DFD8C6"), Paper = Brush.Parse("#FCF9F1");
    const double ActionHeight = 38, HeaderActionMargin = 3;
    readonly Grid grid;

    internal CatalogueAppearanceTable(string? title, string columns, params string[] headings)
    {
        grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        if (title == null) Child = grid;
        else
        {
            StyleSection(this, title);
            Child = new StackPanel { Children = { Heading(title), grid } };
        }
        AddRow(headings.Select(text => (Control)new TextBlock {
            Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
        }).ToArray());
    }

    internal static Border ScrollableSection(string title, Control body, Control? action = null)
    {
        var section = new Border();
        StyleSection(section, title);
        var header = new Grid { ColumnDefinitions = new("*,Auto"), MinHeight = ActionHeight + 2 * HeaderActionMargin,
            Children = { Heading(title) } };
        if (action != null)
        {
            action.Margin = new(0, HeaderActionMargin, 10, HeaderActionMargin);
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 1);
            header.Children.Add(action);
        }
        var rows = new Grid { RowDefinitions = new("Auto,*") };
        rows.RowDefinitions[0].SharedSizeGroup = "CatalogueSettingsHeader";
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = body
        };
        Grid.SetRow(scroll, 1);
        rows.Children.Add(header);
        rows.Children.Add(scroll);
        section.Child = rows;
        return section;
    }

    static TextBlock Heading(string title) => new()
    {
        Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold,
        Margin = new(12, 8), VerticalAlignment = VerticalAlignment.Center
    };

    static void StyleSection(Border section, string title)
    {
        section.Background = Paper;
        section.BorderBrush = Edge;
        section.BorderThickness = new Thickness(1);
        section.CornerRadius = new CornerRadius(4);
        section.ClipToBounds = true;
        AutomationProperties.SetName(section, title);
    }

    internal static CatalogueAppearanceTable Assets()
    {
        var table=new CatalogueAppearanceTable("Assets", "Auto,*,Auto", "Asset", "File", "Actions");
        table.grid.ColumnDefinitions[0].MinWidth=100;
        table.grid.ColumnDefinitions[2].MinWidth=168;
        return table;
    }

    internal static TextBlock AssetLabel(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    internal static Button ActionButton(string name, string text, Action? clicked = null, string role = "catalogueEditAction")
    {
        var button = new Button { Name = name, Content = text, Classes = { "editorAction", role },
            FontSize = 14, MinHeight = ActionHeight, MinWidth = 124, Padding = new(10, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center };
        if (clicked != null) button.Click += (_, _) => clicked();
        return button;
    }

    internal static Button GeneratePreview(string name,Action generate) =>
        ActionButton(name,"Generate preview",generate,"saveAction");

    // Hide the cells together so an optional asset leaves neither an empty row nor its borders.
    internal sealed class Row(IReadOnlyList<Border> cells)
    {
        internal bool IsVisible
        {
            get => cells[0].IsVisible;
            set { foreach (var cell in cells) cell.IsVisible = value; }
        }
        internal bool IsEnabled
        {
            get => cells[0].IsEnabled;
            set { foreach (var cell in cells) cell.IsEnabled = value; }
        }
    }

    internal Row AddRow(params Control[] cells)
    {
        if (cells.Length != grid.ColumnDefinitions.Count)
            throw new ArgumentException("Supply one cell per column.", nameof(cells));
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var borders = new Border[cells.Length];
        for (int column = 0; column < cells.Length; column++)
        {
            var cell = new Border {
                Background = row == 0 ? Header : Paper, BorderBrush = Divider,
                BorderThickness = new Thickness(column == 0 ? 0 : 1, 1, 0, 0),
                Padding = new Thickness(8, row == 0 ? 5 : 6), Child = cells[column]
            };
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
            borders[column] = cell;
        }
        return new Row(borders);
    }
}
