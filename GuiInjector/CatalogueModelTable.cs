using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

/// <summary>One selectable entry per model role. Editors supply the model facts and any
/// placement or replace controls, and use the selected key to show its material.</summary>
internal sealed class CatalogueModelTable : Border
{
    static readonly IBrush Paper = Brush.Parse("#FCF9F1"), Header = Brush.Parse("#DFD8C6"),
        Edge = Brush.Parse("#C3BAA5"), Divider = Brush.Parse("#D9D1BF"),
        SelectedEdge = Brush.Parse("#166B80"), SelectedPaper = Brush.Parse("#F0F7F6");
    const string Columns = "1.3*,1.25*,0.75*";
    readonly ListBox models = new()
    {
        Padding = new(0), BorderThickness = new(0), Background = Paper,
        HorizontalAlignment = HorizontalAlignment.Stretch, SelectionMode = SelectionMode.Single
    };
    readonly Dictionary<string,(ListBoxItem Item, Border Outline)> entries = new(StringComparer.Ordinal);
    readonly Thickness cellPadding;

    internal string? SelectedKey => (models.SelectedItem as ListBoxItem)?.Tag as string;
    internal event Action<string>? SelectionChanged;

    internal CatalogueModelTable(string title = "Models", bool compact = false)
    {
        cellPadding = new(7, compact ? 2 : 4);
        Background = Paper;
        BorderBrush = Edge;
        BorderThickness = new(1);
        CornerRadius = new(4);
        ClipToBounds = true;
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetName(models, title);
        ScrollViewer.SetHorizontalScrollBarVisibility(models, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(models, ScrollBarVisibility.Disabled);
        models.ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel());
        var heading = new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new(10,compact ? 2 : 5) };
        var columns = SummaryGrid(Caption("Model"), Caption("Size (W × H × L)"), Caption("Triangles"));
        var labels = new Border
        {
            Background = Header, BorderBrush = Divider, BorderThickness = new(0,1,0,1),
            Padding = new(2,0), Child = columns
        };
        Child = new StackPanel { Children = { heading, labels, models } };
        models.SelectionChanged += (_, e) =>
        {
            if (e.Source != models) return;
            RefreshOutlines();
            if (SelectedKey is {} key) SelectionChanged?.Invoke(key);
        };
    }

    void RefreshOutlines()
    {
        foreach (var (item, outline) in entries.Values)
        {
            bool selected = ReferenceEquals(item,models.SelectedItem);
            outline.Classes.Set("selected",selected);
            outline.BorderBrush = selected ? SelectedEdge : Divider;
            outline.Background = selected ? SelectedPaper : Paper;
        }
    }

    static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
    };

    Grid SummaryGrid(params Control[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new(Columns) };
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = new Border
            {
                Padding = cellPadding, BorderBrush = Divider,
                BorderThickness = new(i == 0 ? 0 : 1,0,0,0), Child = cells[i]
            };
            Grid.SetColumn(cell,i);
            grid.Children.Add(cell);
        }
        return grid;
    }

    internal void AddModel(string key, Control name, Control dimensions, Control triangles,
        Control? placement = null, Control? action = null, string? rowName = null)
    {
        if (entries.ContainsKey(key)) throw new ArgumentException("The model key already exists.", nameof(key));
        var body = new StackPanel();
        body.Children.Add(SummaryGrid(name, dimensions, triangles));
        foreach (var extra in new[] { placement, action })
        {
            if (extra == null) continue;
            body.Children.Add(new Border
            {
                Padding = cellPadding, BorderBrush = Divider, BorderThickness = new(0,1,0,0), Child = extra
            });
        }
        var outline = new Border
        {
            Name = rowName == null ? null : rowName+"Outline", Child = body, Background = Paper,
            BorderThickness = new(2), BorderBrush = Divider, CornerRadius = new(3)
        };
        var item = new ListBoxItem
        {
            Name = rowName, Tag = key, Content = outline, Padding = new(0), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            // A plain presenter keeps the native selection/keyboard/accessibility
            // behavior and leaves the full-entry outline as its visible indicator.
            Template = new FuncControlTemplate<ListBoxItem>((parent, _) =>
                new ContentPresenter
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    [!ContentPresenter.ContentProperty] = parent[!ContentControl.ContentProperty]
                })
        };
        AutomationProperties.SetLabeledBy(item, name);
        entries.Add(key,(item,outline));
        models.Items.Add(item);
        item.AddHandler(InputElement.PointerPressedEvent, (_,e) =>
        {
            if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) Select(key);
        }, RoutingStrategies.Tunnel, handledEventsToo:true);
        item.AddHandler(InputElement.GotFocusEvent, (_,_) => Select(key),
            RoutingStrategies.Bubble, handledEventsToo:true);
        if (models.SelectedIndex < 0) Select(key);
        RefreshOutlines();
    }

    internal void Select(string key)
    {
        if (entries.TryGetValue(key,out var entry) && models.SelectedItem != entry.Item)
            models.SelectedItem = entry.Item;
    }

    internal void ClearModels()
    {
        entries.Clear();
        models.Items.Clear();
    }
}
