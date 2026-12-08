using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace WorldOverhaul.Injector;

internal static class CatalogueEditorFields
{
    internal static StackPanel Field(string label, Control input) => Field(new TextBlock { Text = label }, input);

    internal static StackPanel Field(TextBlock caption, Control input)
    {
        caption.FontSize = 12;
        // A required field may already be paired with its warning icon.
        var target = input is Grid { Children: [var field, CatalogueIssueIcon] } ? field : input;
        if (target is TextBox or NumericUpDown or ComboBox)
        {
            var editor = (TemplatedControl)target;
            editor.FontSize = 13;
            editor.MinHeight = 32;
            editor.Padding = new Thickness(8, 4);
            AutomationProperties.SetLabeledBy(editor, caption);
        }
        return new StackPanel { Spacing = 2, Children = { caption, input } };
    }

    internal static Grid Pair(Control left, Control right)
    {
        var row = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 14 };
        row.Children.Add(left);
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }

    internal static Expander Advanced(string title, Control content) => new()
    {
        Header = title,
        Content = content,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
}
