using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal static class DefinitionEditorHeader
{
    internal const double PageInset = 12, ContentSpacing = 8, SelectorButtonHeight = 34;
    const double TabHeight = 48, TabFontSize = 15;
    static readonly IBrush Selected = Brush.Parse("#454C3C"), Hover = Brush.Parse("#EEE4CD"),
        Idle = Brush.Parse("#DFD8C6"), Accent = Brush.Parse("#B49A58"), Edge = Brush.Parse("#B4AD96"),
        Ink = Brush.Parse("#353D30");

    internal static TabControl TabStrip(string name, params TabItem[] items)
    {
        var tabs = new TabControl { Name = name, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) tabs.Items.Add(item);
        tabs.SelectedIndex = 0;
        return tabs;
    }

    internal static TabItem Tab(string title, string? name = null, Control? caption = null, bool shareButtonWidth = false)
    {
        var tab = new TabItem { Header = caption ?? (object)title, Name = name,
            FontSize = TabFontSize, FontWeight = FontWeight.SemiBold, Height = TabHeight, Margin = new(0, 0, 6, 0) };
        AutomationProperties.SetName(tab, title);
        tab.Template = new FuncControlTemplate<TabItem>((control, _) =>
        {
            var label = new ContentPresenter { Content = control.Header, FontSize = TabFontSize, FontWeight = FontWeight.SemiBold,
                VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
            var border = new Border { Padding = new(14, 7), CornerRadius = new(4), BorderThickness = new(2), Child = label };
            void Refresh()
            {
                border.Background = control.IsSelected ? Selected : control.IsPointerOver ? Hover : Idle;
                border.BorderBrush = control.IsSelected || control.IsKeyboardFocusWithin ? Accent : Edge;
                label.Foreground = control.IsSelected ? Brushes.White : Ink;
            }
            void Changed(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == TabItem.IsSelectedProperty || e.Property == Control.IsPointerOverProperty ||
                    e.Property == Control.IsKeyboardFocusWithinProperty) Refresh();
            }
            border.AttachedToVisualTree += (_, _) => { control.PropertyChanged += Changed; Refresh(); };
            border.DetachedFromVisualTree += (_, _) => control.PropertyChanged -= Changed;
            Refresh();
            return shareButtonWidth ? SharedButtonCell(border) : border;
        });
        return tab;
    }

    internal static StackPanel Actions(Button cancel, Button save, bool alignWithTabs = false, Button? next = null)
    {
        foreach (var button in new[] { cancel, save })
        {
            button.Classes.Set("editorAction", true);
            SizeHeaderButton(button, alignWithTabs);
        }
        cancel.Classes.Set("roadCancelAction", true);
        save.Classes.Set("saveAction", true);
        save.Classes.Set("roadSaveAction", true);
        Control primary = save;
        if (next != null)
        {
            next.Classes.Add("editorAction");
            next.Classes.Add("catalogueEditAction");
            next.Classes.Add("headerNextAction");
            SizeHeaderButton(next, alignWithTabs);
            primary = new Grid { Children = { save, next } };
        }
        // The tab strip reserves a small gap below its faces. Align with their top edge.
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = alignWithTabs ? VerticalAlignment.Top : VerticalAlignment.Center,
            Children = { alignWithTabs ? SharedButtonCell(cancel) : cancel, alignWithTabs ? SharedButtonCell(primary) : primary } };
    }

    internal static void SizeHeaderButton(Button button, bool alignWithTabs = true)
    {
        button.FontSize = alignWithTabs ? TabFontSize : 14;
        button.FontWeight = FontWeight.SemiBold;
        button.MinWidth = 112;
        button.Height = alignWithTabs ? TabHeight : 42;
        button.Padding = new(10, 4);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        if (alignWithTabs) button.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    internal static ColumnDefinition SharedButtonColumn() =>
        new() { Width = GridLength.Auto, SharedSizeGroup = "CatalogueHeaderButton" };

    static Grid SharedButtonCell(Control face)
    {
        var cell = new Grid();
        cell.ColumnDefinitions.Add(SharedButtonColumn());
        cell.Children.Add(face);
        return cell;
    }

    internal sealed class Bar : Grid
    {
        readonly Control tabs, actions;
        readonly Control? selector;
        readonly bool allowWrap;

        internal Bar(Control tabs, Control? selector, Control actions, bool allowWrap = false)
        {
            this.tabs = tabs;
            this.selector = selector;
            this.actions = actions;
            this.allowWrap = allowWrap;
            ColumnDefinitions = new("Auto,*,Auto");
            ColumnSpacing = 12;
            if (allowWrap) tabs.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(tabs);
            SetColumn(actions, 2);
            Children.Add(actions);
            if (selector != null)
            {
                selector.HorizontalAlignment = HorizontalAlignment.Center;
                selector.VerticalAlignment = allowWrap ? VerticalAlignment.Top : VerticalAlignment.Center;
                SetColumn(selector, 1);
                Children.Add(selector);
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (allowWrap)
            {
                foreach (var child in Children) child.Measure(Size.Infinity);
                double firstRow = tabs.DesiredSize.Width + actions.DesiredSize.Width + 2 * ColumnSpacing;
                bool wrapActions = firstRow > availableSize.Width;
                bool wrapSelector = selector != null && firstRow + selector.DesiredSize.Width > availableSize.Width;
                int rows = 1 + (wrapSelector ? 1 : 0) + (wrapActions ? 1 : 0);
                if (Math.Max(1, RowDefinitions.Count) != rows)
                {
                    RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", rows)));
                    RowSpacing = ColumnSpacing;
                }
                if (selector != null)
                {
                    Place(selector, 1, wrapSelector ? 1 : 0);
                    selector.HorizontalAlignment = wrapSelector ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                }
                Place(actions, 2, wrapActions ? rows - 1 : 0);
                actions.HorizontalAlignment = HorizontalAlignment.Right;
            }
            return base.MeasureOverride(availableSize);
        }

        static void Place(Control group, int column, int row)
        {
            SetRow(group, row);
            SetColumn(group, row == 0 ? column : 0);
            SetColumnSpan(group, row == 0 ? 1 : 3);
        }
    }
}
