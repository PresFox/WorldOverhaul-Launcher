using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

/// <summary>Shared material controls. The owning draft defines which material the values address.</summary>
internal sealed class CatalogueMaterialSliders : CatalogueAppearanceTable
{
    readonly Action changed;
    internal Slider Diffuse { get; }
    internal Slider Specular { get; }
    internal Slider Bump { get; }

    internal CatalogueMaterialSliders(string idPrefix, double diffuse, double specular, double bump, Action changed)
        : base("Material settings", "Auto,*,Auto", "Setting", "Adjustment", "Value")
    {
        this.changed = changed;
        Diffuse = AddSlider(idPrefix + "DiffuseStrength", "Diffuse", diffuse);
        Specular = AddSlider(idPrefix + "SpecularStrength", "Specular", specular);
        Bump = AddSlider(idPrefix + "BumpStrength", "Bump", bump);
    }

    internal Slider AddSlider(string name, string label, double value, double min = 0, double max = 2,
        double step = .01, bool percent = true)
    {
        var slider = new Slider { Name = name, Minimum = min, Maximum = max, Value = value,
            TickFrequency = step, SmallChange = step, IsSnapToTickEnabled = true, MinHeight = 32,
            Padding = default, Margin = default, VerticalAlignment = VerticalAlignment.Center };
        var display = new TextBlock { MinWidth = 45, TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center };
        void Update() => display.Text = slider.Value.ToString(percent ? "P0" : "0");
        Update();
        slider.PropertyChanged += (_, e) => {
            if (e.Property != Slider.ValueProperty) return;
            Update();
            changed();
        };
        AutomationProperties.SetName(slider, percent ? label + " strength" : label);
        AddRow(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, slider, display);
        return slider;
    }
}
