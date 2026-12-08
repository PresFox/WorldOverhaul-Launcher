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

    internal static TabItem Tab(string title, string? name = null, Control? caption = null)
    {
        var tab = new TabItem { Header = caption ?? (object)title, Name = name,
            FontSize = 15, FontWeight = FontWeight.SemiBold, Height = 48, Margin = new(0, 0, 6, 0) };
        AutomationProperties.SetName(tab, title);
        tab.Template = new FuncControlTemplate<TabItem>((control, _) =>
        {
            var label = new ContentPresenter { Content = control.Header, FontSize = 15, FontWeight = FontWeight.SemiBold,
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
            return border;
        });
        return tab;
    }

    internal static StackPanel Actions(Button cancel, Button save)
    {
        foreach (var button in new[] { cancel, save })
        {
            button.Classes.Set("editorAction", true);
            button.FontSize = 14;
            button.FontWeight = FontWeight.SemiBold;
            button.MinWidth = 112;
            button.Height = 42;
            button.Padding = new(10, 4);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
        }
        cancel.Classes.Set("roadCancelAction", true);
        save.Classes.Set("saveAction", true);
        save.Classes.Set("roadSaveAction", true);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { cancel, save } };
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
            Children.Add(tabs);
            SetColumn(actions, 2);
            Children.Add(actions);
            if (selector != null)
            {
                selector.HorizontalAlignment = HorizontalAlignment.Center;
                selector.VerticalAlignment = VerticalAlignment.Center;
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
