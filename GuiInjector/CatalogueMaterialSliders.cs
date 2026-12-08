using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WorldOverhaul.Injector;

/// <summary>Shared material controls. The owning draft defines which material the values address.</summary>
internal sealed class CatalogueMaterialSliders : StackPanel
{
    internal Slider Diffuse { get; }
    internal Slider Specular { get; }
    internal Slider Bump { get; }

    internal CatalogueMaterialSliders(string idPrefix, double diffuse, double specular, double bump, Action changed)
    {
        Spacing = 4;
        Diffuse = Add("Diffuse", diffuse);
        Specular = Add("Specular", specular);
        Bump = Add("Bump", bump);

        Slider Add(string label, double value)
        {
            var row = new Grid { ColumnDefinitions = new("80,*,48"), ColumnSpacing = 6 };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var slider = new Slider { Name = idPrefix + label + "Strength", Minimum = 0, Maximum = 2,
                Value = value, TickFrequency = .01, SmallChange = .01, IsSnapToTickEnabled = true, MinHeight = 32 };
            var display = new TextBlock { Text = $"{value:P0}", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(slider, 1); row.Children.Add(slider);
            Grid.SetColumn(display, 2); row.Children.Add(display);
            Avalonia.Automation.AutomationProperties.SetName(slider, label + " strength");
            slider.PropertyChanged += (_, e) => {
                if (e.Property != Slider.ValueProperty) return;
                display.Text = $"{slider.Value:P0}";
                changed();
            };
            Children.Add(row);
            return slider;
        }
    }
}
