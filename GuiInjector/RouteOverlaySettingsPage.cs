using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void RouteDebugSettings()
    {
        AddInfrastructureHeader();
        var layout = new StackPanel { Margin = new(20, 12, 20, 40) };
        page.Children.Add(layout);
        var feedback = new StackPanel { Margin = new(16, 0) };
        var body = AddComponentConfiguration(layout, "RoadDebugOverlay", "Road debug overlay", LauncherMode.Player,
            ComponentConfigurationBackButton("infrastructure"), feedback);
        string text = BeginAdvancedSettings("infrastructure/route_debug.ini", out var attach, target: feedback, allowMissing: true);
        RouteOverlaySettings settings;
        try { settings = new RouteOverlaySettings(text); }
        catch (InvalidDataException ex)
        {
            feedback.Children.Add(Text(ex.Message));
            return;
        }
        var autosave = attach(() => settings.Text, settings.Validate);
        if (settings.InvalidKeys.Count > 0)
        {
            body.Children.Add(Text("Infrastructure cannot load these saved values: " + string.Join(", ", settings.InvalidKeys) + "."));
            body.Children.Add(StyleLauncherAction(ActionButton("Restore defaults for these values", () =>
            {
                settings.RepairInvalidValues();
                if (autosave.Flush()) Navigate("infra_route_debug");
            }), "configurationAction"));
            return;
        }
        void Change(string key, string value)
        {
            settings.Set(key, value);
            autosave.Schedule();
        }
        var startup = AddConfigurationSection(body, "OverlayStartup", "In-game panel");
        var routes = AddConfigurationSection(body, "OverlayRoutes", "Vehicle routes");
        var junctions = AddConfigurationSection(body, "OverlayJunctions", "Junction turn lines");

        ComboBox Choice(string key, IEnumerable<string> options, string value, Func<string, string> label)
        {
            return new ComboBox
            {
                Name = "CurrentSetting_" + key, MinWidth = 150,
                ItemsSource = options, SelectedItem = value,
                ItemTemplate = new FuncDataTemplate<string>((item, _) => new TextBlock { Text = label(item) })
            };
        }
        CheckBox Toggle(StackPanel section, string key, string label, string help)
        {
            var input = new CheckBox { Name = "CurrentSetting_" + key, IsChecked = settings.Enabled(key) };
            input.IsCheckedChanged += (_, _) =>
            {
                bool enabled = input.IsChecked == true;
                if (enabled != settings.Enabled(key)) Change(key, enabled ? "ON" : "OFF");
            };
            TrafficInputRow(section, label, input, help);
            return input;
        }
        var keyPicker = Choice("ROUTE_DEBUG_KEY", OverlayHotkeys(settings.Key), settings.Key, key => key);
        keyPicker.SelectionChanged += (_, _) => { if (keyPicker.SelectedItem is string key) Change("ROUTE_DEBUG_KEY", key); };
        TrafficInputRow(startup, "Panel shortcut", keyPicker, "Press this key in game to open or close Traffic overlays.");

        var mode = Choice("ROUTE_DEBUG", ["OFF", "SELECTED", "ALL"], settings.Mode, value => value switch
        {
            "SELECTED" => "Selected vehicle", "ALL" => "Nearby vehicles", _ => "Off"
        });
        TrafficInputRow(startup, "Vehicle routes at startup", mode, "Choose whose planned route is visible when the game starts.");
        var lights = Toggle(startup, "ROUTE_DEBUG_LIGHTS", "Show traffic lights at startup", "Mark signalised lanes and crossings with their current light colour.");
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is not string selection) return;
            Change("ROUTE_DEBUG", selection);
            // Older files inherit the light state from the route mode until the player chooses it separately.
            lights.IsChecked = settings.Enabled("ROUTE_DEBUG_LIGHTS");
        };
        Toggle(startup, "ROUTE_DEBUG_TURN_LINES", "Show turn lines at startup", "Draw the paths vehicles can take through nearby junctions.");
        Toggle(routes, "ROUTE_DEBUG_STANDSTILL", "Show waiting-time dots", "Stack a dot above a stopped vehicle for each waiting interval.");

        foreach (var spec in RouteOverlaySettings.Numbers)
        {
            var (group, label, help, unit) = spec.Key switch
            {
                "ROUTE_DEBUG_RADIUS" => (routes, "Camera radius", "Include vehicles within this distance in Nearby vehicles mode.", " m"),
                "ROUTE_DEBUG_LOOKAHEAD" => (routes, "Route ahead", "How far ahead of each vehicle to draw its planned route.", " m"),
                "ROUTE_DEBUG_TRAIL" => (routes, "Travelled trail", "How much of the path behind each vehicle to draw. Zero hides the trail.", " m"),
                "ROUTE_DEBUG_MARKER_SIZE" => (routes, "Route dot size", "Adjust the size of the dots along a vehicle’s route.", ""),
                "ROUTE_DEBUG_MAX_MARKERS" => (routes, "Route marker limit", "Maximum route markers drawn across all vehicles per frame.", ""),
                "ROUTE_DEBUG_STANDSTILL_STEP" => (routes, "Waiting time per dot", "How long a stopped vehicle waits before another dot appears.", " s"),
                "ROUTE_DEBUG_TURN_RADIUS" => (junctions, "Turn-line radius", "Draw junction turns within this distance of the camera.", " m"),
                "ROUTE_DEBUG_MAX_TURN_MARKERS" => (junctions, "Turn-line marker limit", "Maximum additional dots used to draw junction turns per frame.", ""),
                _ => throw new InvalidOperationException("Missing overlay control for " + spec.Key)
            };
            double initial = settings.Number(spec.Key);
            string Format(double value) => (spec.Integer ? value.ToString("N0") : ((float)value).ToString("G")) + unit;
            AddSettingsSlider(group, "CurrentSetting_" + spec.Key, label, help, Math.Min(initial, spec.UiMinimum),
                spec.Maximum, spec.Step, initial, Format, value =>
                {
                    string token = spec.Integer ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
                        : ((float)value).ToString("R", CultureInfo.InvariantCulture);
                    Change(spec.Key, token);
                });
        }
    }

    private static IEnumerable<string> OverlayHotkeys(string saved)
    {
        var keys = Enumerable.Range(1, 24).Select(n => "F" + n)
            .Concat("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(c => c.ToString()))
            .Concat(Enumerable.Range(1, 254).Select(n => $"0X{n:X2}"));
        return keys.Append(saved).Distinct(StringComparer.Ordinal);
    }
}
