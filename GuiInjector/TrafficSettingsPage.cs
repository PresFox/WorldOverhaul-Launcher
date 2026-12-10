using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void AddInfrastructureTrafficPlayerSettings(StackPanel traffic, StackPanel saveFeedback)
    {
        TrafficSettingsDraft draft;
        Func<Func<string>, Action, SettingsAutosave> attach;
        try
        {
            draft = new TrafficSettingsDraft(BeginAdvancedSettings("infrastructure/traffic.ini", out attach,
                target: saveFeedback, errorName: "InfrastructureTrafficSettingsError"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            traffic.Children.Add(new TextBlock
            {
                Text = "Traffic settings unavailable. " + ex.Message,
                Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap
            });
            log.WriteException("Traffic settings unavailable", ex);
            return;
        }

        var controls = new TrafficSettingRows(draft, attach(() => draft.Text, draft.Validate));
        controls.NumberSlider(traffic, "STUCK_WARNING_SECONDS", "Warn about stuck vehicles after",
            "Show one warning after this many game seconds without a route or progress. Vehicles waiting at a full destination get twice as long. The recovery limit can shorten this delay. Zero disables warnings.", 0, 3600, 10, " s");
        controls.NumberSlider(traffic, "STUCK_VEHICLE_SECONDS", "Send stuck vehicles home after",
            "Send stuck vehicles home after this many game seconds without a route or progress. Vehicles waiting at a full destination get twice as long. Zero disables recovery.", 0, 3600, 10, " s");
        controls.SliderField(traffic, "SNOW_SPEED_EFFECT", "Snow slowdown",
            "100% uses the game's standard slowdown. Higher values slow traffic more, and at 190% the deepest snow stops traffic. Snowploughs keep the standard slowdown.",
            10, 190, 1, draft.SnowSpeedEffectPercent, value => value.ToString("0.##", CultureInfo.CurrentCulture) + "%",
            draft.SetSnowSpeedEffectPercent);
        controls.Toggle(traffic, "PEDESTRIAN_SURFACE_SPEED", "PedestrianSurfaceSpeed", "Use surface walking speeds",
            "Adjust walking speed using each lane's surface factor.");
    }

    private void TrafficSettings()
    {
        AddInfrastructureHeader();
        var settings = new StackPanel { Name = "TrafficInlineSettings", Spacing = 18, Margin = new(20, 12, 20, 40) };
        page.Children.Add(settings);
        var saveFeedback = new StackPanel { Margin = new(16, 0) };
        var editor = AddComponentConfiguration(settings, "TrafficEditorConfiguration", "Traffic Editor configuration",
            LauncherMode.ContentEditor, ComponentConfigurationBackButton("infrastructure"), saveFeedback);

        var draft = new TrafficSettingsDraft(BeginAdvancedSettings("infrastructure/traffic.ini", out var attach, target: saveFeedback));
        var motorcycles = new MotorcycleSettingsEditor(draft);
        var autosave = attach(motorcycles.Export, draft.Validate);
        var controls = new TrafficSettingRows(draft, autosave, motorcycles.SharedValueChanged);

        var walking = AddConfigurationSection(editor, "TrafficWalkingSettings", "Walking");
        controls.NumberSlider(walking, "PEDESTRIAN_SPEED", "Pedestrian speed", "Walking speed before any enabled surface adjustment. 100% is 1.4 m/s.",
            50, 150, 1, "%", TrafficSettingsDraft.PedestrianSpeedBaseline);
        controls.NumberSlider(walking, "WALKING_TIME_BUDGET", "Walking time budget", "Maximum walking time considered by the route finder.", 10, 900, 1, " s");
        var following = AddConfigurationSection(editor, "TrafficFollowingSettings", "Following & braking");
        controls.NumberSlider(following, "ACCELERATION", "Acceleration", "How quickly vehicles gain speed.", .1, 5, .1, " m/s²");
        controls.NumberSlider(following, "VEHICLE_ACCELERATION_PER_KW_PER_TON", "Acceleration per engine power",
            "Engine limit per kW/tonne. The acceleration setting remains the upper bound. Horse carts use native acceleration.", 0, 1, .01, " m/s² per kW/t");
        controls.NumberSlider(following, "VEHICLE_ACCELERATION_MINIMUM", "Minimum engine acceleration", "Lower bound of the engine-power acceleration limit.", .01, 5, .01, " m/s²");
        controls.NumberSlider(following, "COMFORTABLE_BRAKING", "Comfortable braking", "Normal deceleration. This cannot exceed emergency braking.", .1, 10, .1, " m/s²");
        controls.NumberSlider(following, "EMERGENCY_BRAKING", "Emergency braking", "Maximum braking. This must exceed safe lane-change braking.", .2, 20, .1, " m/s²");
        controls.NumberSlider(following, "TIME_HEADWAY", "Following time", "Time gap to the vehicle in front.", .1, 5, .1, " s");
        controls.NumberSlider(following, "MINIMUM_GAP", "Minimum gap", "Standstill space between vehicles.", 0, 10, .1, " m");
        var lanes = AddConfigurationSection(editor, "TrafficLaneChangeSettings", "Lane changes");
        controls.NumberSlider(lanes, "POLITENESS", "Consideration for other drivers", "Higher values give more weight to the effect on nearby vehicles.", 0, 1, .05, "");
        controls.NumberSlider(lanes, "SAFE_LANE_CHANGE_BRAKING", "Safe braking during lane changes", "Maximum braking imposed on a following vehicle when changing lanes.", .1, 10, .1, " m/s²");
        controls.NumberSlider(lanes, "LANE_CHANGE_THRESHOLD", "Benefit needed to change lanes", "Higher values discourage changes with little benefit.", 0, 2, .05, " m/s²");
        controls.NumberSlider(lanes, "KEEP_RIGHT_BIAS", "Keep-right preference", "Extra preference for the rightmost free lane.", 0, 2, .05, " m/s²");
        controls.NumberSlider(lanes, "LANE_CHANGE_SECONDS", "Lane-change duration", "Time taken to complete a lane change.", .1, 10, .1, " s");
        controls.NumberSlider(lanes, "LANE_CHANGE_COOLDOWN", "Time between lane changes", "Minimum pause before another lane change.", 0, 20, .1, " s");
        controls.NumberSlider(lanes, "KEEP_RIGHT_CLEAR_DISTANCE", "Keep-right clear distance", "Minimum clear distance ahead before moving back to the right.", 0, 200, 1, " m");
        controls.NumberSlider(lanes, "KEEP_RIGHT_CLEAR_HEADWAY", "Keep-right clear headway", "Required time clearance ahead and behind, based on vehicle speeds.", 0, 15, .1, " s");
        var overtaking = AddConfigurationSection(editor, "TrafficOvertakingSettings", "Overtaking");
        controls.NumberSlider(overtaking, "OVERTAKE_SLOW_RATIO", "Slow-vehicle speed threshold", "Consider overtaking when the leader travels below this percentage of your vehicle's target speed.", 0, 100, 1, "%", 1);
        controls.NumberSlider(overtaking, "OVERTAKE_DELAY", "Delay before overtaking", "How long the leader must remain below the speed threshold.", 0, 30, .1, " s");
        controls.NumberSlider(overtaking, "OVERTAKE_MIN_GAP", "Minimum overtaking gap", "Base clearance required in the target lane, in addition to the time-based gaps.", 0, 20, .1, " m");
        controls.NumberSlider(overtaking, "OVERTAKE_FRONT_HEADWAY", "Overtaking front headway", "Extra space ahead based on your vehicle's speed.", 0, 10, .1, " s");
        controls.NumberSlider(overtaking, "OVERTAKE_REAR_HEADWAY", "Overtaking rear headway", "Extra space behind based on the approaching vehicle's speed.", 0, 10, .1, " s");
        motorcycles.Build(AddConfigurationSection(editor, "TrafficMotorcycleSettings", "Motorcycles"), autosave);
        var signals = AddConfigurationSection(editor, "TrafficSignalSettings", "Traffic lights");
        var mode = new ComboBox
        {
            Name = "Traffic_SIGNAL_MODE", ItemsSource = new[] { "Fixed", "Actuated" },
            SelectedIndex = draft.Mode("SIGNAL_MODE") == "FIXED" ? 0 : 1
        };
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            draft.SignalMode(mode.SelectedIndex == 0 ? "FIXED" : "ACTUATED");
            autosave.Schedule();
        };
        TrafficInputRow(signals, "Signal mode", mode, "Fixed signals use their authored times. Actuated signals use the timing controls below to respond to traffic.");
        controls.NumberSlider(signals, "SIGNAL_MIN_GREEN", "Minimum green", "Shortest green before an empty approach can end its phase.", .1, 120, .1, " s");
        controls.NumberSlider(signals, "SIGNAL_MAX_GREEN", "Maximum green with waiting traffic", "Green limit when another approach is waiting. This must be at least the minimum green.", .1, 300, .1, " s");
        controls.NumberSlider(signals, "SIGNAL_GAP", "Empty-approach gap", "End green after this long without traffic, once minimum green has elapsed.", .1, 30, .1, " s");
        controls.NumberSlider(signals, "SIGNAL_DETECTOR_DISTANCE", "Detector distance", "How far upstream approaching traffic calls for green.", 1, 300, 1, " m");
        controls.Toggle(signals, "SIGNAL_SKIP_EMPTY_PHASES", "Traffic_SIGNAL_SKIP_EMPTY_PHASES", "Skip empty phases",
            "Skip phases without waiting traffic in actuated mode.");

        var creator = AddComponentConfiguration(settings, "TrafficCreatorConfiguration", "Traffic creator configuration", LauncherMode.ContentCreator);
        var fleet = AddConfigurationSection(creator, "TrafficFleetSettings", "Fleet speed");
        controls.NumberSlider(fleet, "FLEET_SPEED_CAP", "Vehicle speed limit", "Cap the top speed of every vehicle. Zero leaves each vehicle's native speed uncapped.", 0, 60, .5, " m/s");
    }

    private static TextBlock TrafficLabel(string text) => new()
    {
        Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#252B26"),
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };
    private static TextBlock TrafficHelp(string text) => new()
    {
        Text = text, FontSize = 14, LineHeight = 20, TextWrapping = TextWrapping.Wrap, Classes = { "muted" }
    };
    private static void TrafficInputRow(StackPanel section, string label, Control input, string? help = null)
    {
        var caption = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { TrafficLabel(label) } };
        if (help != null) caption.Children.Add(TrafficHelp(help));
        Grid.SetColumn(input, 1);
        AutomationProperties.SetName(input, label);
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 16, Children = { caption, input } };
        section.Children.Add(ComponentSettingsRow(row));
    }

    private static void AddSettingsSlider(StackPanel section, string name, string label, string help,
        double minimum, double maximum, double step, double initial, Func<double, string> format, Action<double> change)
    {
        var value = new TextBlock { Text = format(initial), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(value, 1);
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Children = { TrafficLabel(label), value } };
        var slider = new Slider
        {
            Name = name, Minimum = minimum, Maximum = maximum, TickFrequency = step, SmallChange = step,
            LargeChange = step * 5, IsSnapToTickEnabled = true, Value = Math.Clamp(initial, minimum, maximum)
        };
        AutomationProperties.SetName(slider, label);
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != RangeBase.ValueProperty) return;
            change(slider.Value);
            value.Text = format(slider.Value);
        };
        if (initial < minimum || initial > maximum)
            help += " The current value is outside the slider range and is preserved until you move it.";
        var row = new StackPanel { Spacing = 6, Children = { heading, TrafficHelp(help), slider } };
        section.Children.Add(ComponentSettingsRow(row));
    }

    private sealed class TrafficSettingRows(TrafficSettingsDraft draft, SettingsAutosave autosave, Action<string>? onNumberChanged = null)
    {
        public void Toggle(StackPanel section, string key, string name, string label, string help)
        {
            var input = new CheckBox { Name = name, IsChecked = draft.Mode(key) == "ON", VerticalAlignment = VerticalAlignment.Center };
            input.IsCheckedChanged += (_, _) =>
            {
                draft.Toggle(key, input.IsChecked == true);
                autosave.Schedule();
            };
            TrafficInputRow(section, label, input, help);
        }
        public void SliderField(StackPanel section, string key, string label, string help, double minimum, double maximum,
            double step, double initial, Func<double, string> format, Action<double> edit)
        {
            AddSettingsSlider(section, "Traffic_" + key, label, help, minimum, maximum, step, initial, format, value =>
            {
                edit(value);
                onNumberChanged?.Invoke(key);
                autosave.Schedule();
            });
        }
        public void NumberSlider(StackPanel section, string key, string label, string help, double minimum, double maximum,
            double step, string unit, double baseline = 0)
        {
            double raw = draft.Number(key);
            double initial = baseline > 0 ? raw / baseline * 100 : raw;
            string Format(double value) => value.ToString(baseline > 0 ? "0" : "0.##", CultureInfo.CurrentCulture) + unit +
                (key == "PEDESTRIAN_SPEED" ? " · " + (value * baseline / 100).ToString("0.##", CultureInfo.CurrentCulture) + " m/s" : "");
            SliderField(section, key, label, help, minimum, maximum, step, initial, Format,
                value => draft.Number(key, baseline > 0 ? value * baseline / 100 : value));
        }
    }
}
