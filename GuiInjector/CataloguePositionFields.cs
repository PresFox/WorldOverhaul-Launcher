using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class CataloguePositionFields : Grid
{
    internal NumericUpDown[] Axes { get; } = new NumericUpDown[3];

    internal CataloguePositionFields(string prefix, string title, string help)
    {
        ColumnDefinitions = new("Auto,*");
        RowDefinitions = new("Auto,Auto");
        ColumnSpacing = 8;
        var label = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(label, help);
        AutomationProperties.SetHelpText(this, help);
        Children.Add(label);
        var axes = new Grid { ColumnDefinitions = new("*,*,*"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 6 };
        for (int i = 0; i < Axes.Length; i++)
        {
            string axis = "XYZ"[i].ToString();
            var input = Axes[i] = new NumericUpDown
            {
                Name = prefix + axis, Minimum = decimal.MinValue, Maximum = decimal.MaxValue,
                Increment = .1m, FormatString = "0.###", ShowButtonSpinner = true, MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 13, Padding = new(4,2)
            };
            string caption = "Model position " + axis + (i == 1 ? " (height) in metres" : " in metres");
            AutomationProperties.SetName(input, caption);
            ToolTip.SetTip(input, caption);
            var field = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 4 };
            field.Children.Add(new TextBlock { Text = axis, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(input, 1);
            field.Children.Add(input);
            Grid.SetColumn(field, i);
            axes.Children.Add(field);
        }
        Grid.SetColumn(axes, 1);
        Children.Add(axes);
        SizeChanged += (_, e) =>
        {
            bool wrap = e.NewSize.Width < 440;
            Grid.SetRow(axes, wrap ? 1 : 0);
            Grid.SetColumn(axes, wrap ? 0 : 1);
            Grid.SetColumnSpan(axes, wrap ? 2 : 1);
            RowSpacing = wrap ? 3 : 0;
            bool stack = e.NewSize.Width < 280;
            for (int i = 0; i < axes.Children.Count; i++)
            {
                var field = axes.Children[i];
                Grid.SetRow(field, stack ? i : 0);
                Grid.SetColumn(field, stack ? 0 : i);
                Grid.SetColumnSpan(field, stack ? 3 : 1);
            }
        };
    }
}
