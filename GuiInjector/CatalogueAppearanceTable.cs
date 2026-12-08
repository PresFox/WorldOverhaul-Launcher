using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

/// <summary>One grid keeps the header and every asset or material row on the same column boundaries.</summary>
internal class CatalogueAppearanceTable : Border
{
    static readonly IBrush Edge = Brush.Parse("#C3BAA5"), Divider = Brush.Parse("#D9D1BF"),
        Header = Brush.Parse("#DFD8C6"), Paper = Brush.Parse("#FCF9F1");
    readonly Grid grid;

    internal CatalogueAppearanceTable(string title, string columns, params string[] headings)
    {
        Background = Paper;
        BorderBrush = Edge;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        ClipToBounds = true;
        AutomationProperties.SetName(this, title);
        var heading = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Margin = new(12, 8) };
        grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        var body = new StackPanel { Children = { heading, grid } };
        Child = body;
        AddRow(headings.Select(text => (Control)new TextBlock {
            Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
        }).ToArray());
    }

    internal void AddRow(params Control[] cells)
    {
        if (cells.Length != grid.ColumnDefinitions.Count)
            throw new ArgumentException("Supply one cell per column.", nameof(cells));
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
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
        }
    }
}
