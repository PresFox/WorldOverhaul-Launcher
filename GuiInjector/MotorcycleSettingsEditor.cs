using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IconPath = Avalonia.Controls.Shapes.Path;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private sealed class MotorcycleSettingsEditor(TrafficSettingsDraft draft)
    {
        private const int PercentLimit = 75;
        private static readonly Geometry CarIcon = Geometry.Parse(
            "M2 13L4 10L7 9L10 5H17L21 10L25 11Q27 12 27 15V17H25 " +
            "M18 17H10 M4 17H2V13 M8 10H20 M14 6V10 " +
            "M10 17A3 3 0 1 1 4 17A3 3 0 1 1 10 17Z M25 17A3 3 0 1 1 19 17A3 3 0 1 1 25 17Z");
        private static readonly Geometry BikeIcon = Geometry.Parse(
            "F0 M0 17A5 5 0 1 1 10 17A5 5 0 1 1 0 17Z M2 17A3 3 0 1 0 8 17A3 3 0 1 0 2 17Z " +
            "M20 17A5 5 0 1 1 30 17A5 5 0 1 1 20 17Z M22 17A3 3 0 1 0 28 17A3 3 0 1 0 22 17Z " +
            "M1 9L7 9L10 11H13L16 8Q18 7 20 9L21 11L18 13L16 17H11L9 14L5 17L4 16L7 12L2 12Z " +
            "M16 4H20L26 17L24 18L19 7H16Z M6 18H16L18 16L19 17L17 20H5Z");
        private static readonly IBrush CarColour = Brush.Parse("#4A565E");
        private static readonly IBrush BikeColour = Brush.Parse("#225B78");
        private readonly List<Row> rows = [];
        private readonly Dictionary<string, double> sharedValues = [];
        private readonly Dictionary<string, MotorcycleAdjustment> adjustments = [];
        private readonly TextBlock profileWarning = new()
        {
            Name = "MotorcycleBrakingWarning", Foreground = Brush.Parse("#86440E"),
            TextWrapping = TextWrapping.Wrap, IsVisible = false
        };
        private bool refreshing;

        private sealed record Row(MotorcycleTrafficField Field, MotorcycleAdjustment Original,
            Slider Slider, TextBlock Percent, TextBlock Car, TextBlock Bike, TextBlock Note);

        internal void Build(StackPanel section, SettingsAutosave autosave)
        {
            section.Children.Add(TrafficHelp("Each slider adjusts motorcycles relative to other road vehicles, from −75% to +75%. At 0%, both use the same value."));
            section.Children.Add(profileWarning);
            foreach (var field in MotorcycleTrafficSettings.Fields)
            {
                var slider = new Slider
                {
                    Name = "MotorcycleSlider_" + field.Key, Minimum = -PercentLimit, Maximum = PercentLimit,
                    TickFrequency = 1, SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true
                };
                var label = TrafficLabel(field.Label);
                ToolTip.SetTip(label, field.Description);
                AutomationProperties.SetName(slider, field.Label + " motorcycle adjustment, percent");
                var car = ValueLabel("MotorcycleShared_" + field.Key, CarColour);
                var bike = ValueLabel("MotorcycleEffective_" + field.Key, BikeColour);
                var carReadout = VehicleReadout(car, false);
                var bikeReadout = VehicleReadout(bike, true);
                Grid.SetColumn(carReadout, 1);
                Grid.SetColumn(bikeReadout, 2);
                var heading = new Grid { ColumnDefinitions = new("*,145,145"), ColumnSpacing = 12,
                    Children = { label, carReadout, bikeReadout } };
                var percent = ValueLabel("MotorcyclePercent_" + field.Key, BikeColour);
                percent.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(percent, 1);
                var centre = new Border { Width = 2, Height = 12, CornerRadius = new(1), Background = Brush.Parse("#A48958"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                var track = new Grid { Children = { centre, slider } };
                var adjustment = new Grid { ColumnDefinitions = new("*,72"), ColumnSpacing = 12, Children = { track, percent } };
                var note = new TextBlock { Name = "MotorcycleNote_" + field.Key, TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush.Parse("#86440E"), FontSize = 13, IsVisible = false };
                section.Children.Add(ComponentSettingsRow(new StackPanel { Spacing = 3, Children = { heading, adjustment, note } }));

                var row = new Row(field, MotorcycleAdjustment.FromToken(draft.Motorcycle(field.Key)), slider, percent, car, bike, note);
                rows.Add(row);
                sharedValues.Add(field.BaseKey, draft.Number(field.BaseKey));
                adjustments.Add(field.Key, row.Original);
                slider.PropertyChanged += (_, args) =>
                {
                    if (args.Property != RangeBase.ValueProperty || refreshing) return;
                    double percentChange = slider.Value;
                    if (percentChange == AsPercent(row.Original, sharedValues[field.BaseKey]))
                        adjustments[field.Key] = row.Original;
                    else
                        adjustments[field.Key] = percentChange == 0 ? default : new(MotorcycleAdjustmentMode.Percent, percentChange);
                    Refresh();
                    autosave.Schedule();
                };
            }
            Refresh();
        }

        private static TextBlock ValueLabel(string name, IBrush colour) => new()
        {
            Name = name, Foreground = colour, FontSize = 15, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        private static StackPanel VehicleReadout(TextBlock value, bool motorcycle)
        {
            var icon = new IconPath
            {
                Name = motorcycle ? "MotorcycleBikeIcon" : "MotorcycleCarIcon", Data = motorcycle ? BikeIcon : CarIcon,
                Width = 25, Height = 19, Stretch = Stretch.Uniform,
                Stroke = motorcycle ? null : CarColour, Fill = motorcycle ? BikeColour : null,
                StrokeThickness = 1.7, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            var readout = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { icon, value } };
            ToolTip.SetTip(readout, motorcycle ? "Calculated motorcycle value" : "Other road vehicles");
            return readout;
        }

        private static double? AsPercent(MotorcycleAdjustment adjustment, double shared) => adjustment.Mode switch
        {
            MotorcycleAdjustmentMode.Percent => adjustment.Amount,
            MotorcycleAdjustmentMode.Fixed when shared != 0 => adjustment.Amount / shared * 100,
            MotorcycleAdjustmentMode.Fixed when adjustment.Amount != 0 => null,
            _ => 0
        };

        private static string FormatValue(MotorcycleTrafficField field, double value)
        {
            string unit = field.Unit is "" or "%" ? field.Unit : " " + field.Unit;
            return (value * field.DisplayScale).ToString("G6", CultureInfo.CurrentCulture) + unit;
        }

        internal void SharedValueChanged(string key)
        {
            if (!sharedValues.ContainsKey(key)) return;
            sharedValues[key] = draft.Number(key);
            Refresh();
        }

        private void Refresh()
        {
            var preview = MotorcycleTrafficSettings.Evaluate(sharedValues, adjustments);
            refreshing = true;
            try
            {
                foreach (var row in rows)
                {
                    var field = row.Field;
                    var values = preview.Values[field.Key];
                    double? percent = AsPercent(adjustments[field.Key], values.Shared);
                    row.Slider.Value = Math.Clamp(percent ?? 0, -PercentLimit, PercentLimit);
                    row.Percent.Text = percent is double p ? p.ToString("+0.##;-0.##;0", CultureInfo.CurrentCulture) + "%" : "—";
                    row.Car.Text = FormatValue(field, values.Shared);
                    row.Bike.Text = FormatValue(field, values.Effective);
                    AutomationProperties.SetName(row.Car, "Other road vehicles, " + row.Car.Text);
                    AutomationProperties.SetName(row.Bike, "Motorcycles, " + row.Bike.Text);
                    AutomationProperties.SetHelpText(row.Slider, $"{field.Description} Other road vehicles {row.Car.Text}. Motorcycles {row.Bike.Text}.");
                    string? note = null;
                    if (percent == null)
                        note = "The saved adjustment is a fixed amount. Moving the slider will replace it with a percentage of the zero car value.";
                    else if (values.Shared == 0)
                        note = "With a car value of zero, every percentage gives zero.";
                    else if (percent is < -PercentLimit or > PercentLimit)
                        note = "The saved adjustment is outside the slider range. Move the slider to set a new percentage.";
                    else if (values.IsLimited && !preview.UsesSharedProfile)
                        note = "The game limits the motorcycle value to " + row.Bike.Text + ".";
                    row.Note.Text = note;
                    row.Note.IsVisible = note != null;
                }
                profileWarning.IsVisible = preview.UsesSharedProfile;
                if (preview.UsesSharedProfile)
                    profileWarning.Text = preview.Values.Values.Any(value => !double.IsFinite(value.Limited))
                        ? "A motorcycle value exceeds the game's numeric range. Motorcycles use the car values for all settings."
                        : "Emergency braking must be at least as strong as comfortable braking and stronger than safe lane-change braking. Until then, motorcycles use the car values for all settings.";
            }
            finally { refreshing = false; }
        }

        internal string Export()
        {
            if (rows.All(row => adjustments[row.Field.Key] == row.Original)) return draft.Text;
            var result = new TrafficSettingsDraft(draft.Text);
            foreach (var row in rows)
            {
                var adjustment = adjustments[row.Field.Key];
                if (adjustment != row.Original) result.Motorcycle(row.Field.Key, adjustment.ToToken());
            }
            return result.Text;
        }
    }
}
