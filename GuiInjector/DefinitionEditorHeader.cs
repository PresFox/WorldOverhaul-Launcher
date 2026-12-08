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
    static readonly IBrush Selected = Brush.Parse("#454C3C"), Hover = Brush.Parse("#EEE4CD"),
        Idle = Brush.Parse("#DFD8C6"), Accent = Brush.Parse("#B49A58"), Edge = Brush.Parse("#B4AD96"),
        Ink = Brush.Parse("#353D30");

    internal static TabItem Tab(string title, string? name = null, Control? caption = null)
    {
        var tab = new TabItem { Header = caption ?? (object)title, Name = name,
            FontSize = 15, FontWeight = FontWeight.SemiBold, Height = 42, Margin = new(0, 0, 6, 0) };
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
}
