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
    readonly IReadOnlyDictionary<int, string>? textureNames;
    internal Slider Diffuse { get; }
    internal Slider Specular { get; }
    internal Slider Bump { get; }

    internal CatalogueMaterialSliders(string idPrefix, double diffuse, double specular, double bump, Action changed,
        IReadOnlyDictionary<int, string>? textureNames = null, string? title = "Material settings")
        : base(title, textureNames == null ? "Auto,*,Auto" : "Auto,*,1.25*,Auto",
            textureNames == null ? ["Setting", "Adjustment", "Value"] : ["Setting", "Texture", "Adjustment", "Value"])
    {
        this.changed = changed;
        this.textureNames = textureNames;
        Diffuse = AddSlider(idPrefix + "DiffuseStrength", "Diffuse", diffuse, textureSlot: 0);
        Specular = AddSlider(idPrefix + "SpecularStrength", "Specular", specular, textureSlot: 1);
        Bump = AddSlider(idPrefix + "BumpStrength", "Bump", bump, textureSlot: 2);
    }

    internal Slider AddSlider(string name, string label, double value, double min = 0, double max = 2,
        double step = .01, bool percent = true, int textureSlot = -1)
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
        var channel = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        if (textureNames == null) AddRow(channel, slider, display);
        else
        {
            string? filename = textureNames.GetValueOrDefault(textureSlot);
            var file = new TextBlock { Name = name.Replace("Strength", "Map"), Text = filename ?? "—",
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(file, filename ?? "No texture in this slot");
            AddRow(channel, file, slider, display);
        }
        return slider;
    }
}
