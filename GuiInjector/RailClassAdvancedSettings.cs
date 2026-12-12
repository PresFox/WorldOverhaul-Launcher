using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed partial class RailClassAdvancedSettings : Grid
{
    static readonly IBrush Paper = Brush.Parse("#FCF9F0"), Alternate = Brush.Parse("#F5F0E3"),
        Header = Brush.Parse("#E5DDC8"), Edge = Brush.Parse("#BBB29C"), Muted = Brush.Parse("#656554");
    readonly RailClassDraft draft;
    readonly Action changed;
    readonly NumericUpDown gauge, width, rollingA, rollingB, passenger, freight;

    internal RailClassAdvancedSettings(RailClassDraft draft, RailClassLibrary library, string className, Action changed)
    {
        this.draft = draft;
        this.changed = changed;
        IsEnabled = !RailClassLibrary.IsReadOnly(draft);
        ColumnDefinitions = new("*,1.2*,1.1*");
        RowDefinitions = new("Auto,Auto");
        ColumnSpacing = 10;
        RowSpacing = 8;
        var caption = new TextBlock { Text = className, FontSize = 14, Foreground = Muted };
        SetColumnSpan(caption, 3);
        Children.Add(caption);

        var geometry = Section(0, "Track geometry");
        gauge = Number(geometry, "GAUGE", "Gauge (m)", .001m, (decimal)draft.Gauge);
        width = Number(geometry, "TRACK_WIDTH", "Track width (m)", .01m, (decimal)draft.TrackWidth);
        gauge.ValueChanged += (_, _) => { if (gauge.Value is {} n) draft.Gauge = (double)n; changed(); };
        width.ValueChanged += (_, _) => { if (width.Value is {} n) draft.TrackWidth = (double)n; changed(); };
        Scalar(geometry, "BALLAST_HEIGHT", "Ballast height (m)", .01m);
        Scalar(geometry, "BALLAST_EDGE_HEIGHT", "Ballast edge height (m)", .01m);
        Scalar(geometry, "SLEEPER_HEIGHT", "Sleeper height (m)", .01m);
        Scalar(geometry, "RAIL_BASE_HEIGHT", "Rail base height (m)", .01m);
        Scalar(geometry, "RAIL_PROFILE_HEIGHT", "Rail height (m)", .01m);
        Scalar(geometry, "RAIL_PROFILE_HALF_WIDTH", "Rail half-width (m)", .001m);

        BuildNetwork(Section(1, "Network"), library);

        var dynamics = Section(2, "Train dynamics");
        Scalar(dynamics, "ADHESION", "Adhesion", .01m,
            "Limits how much pulling force the wheels can transfer to the rail. Higher values allow stronger acceleration.");
        rollingA = Number(dynamics, "ROLLING_RESISTANCE_A", "Rolling resistance A", 1, Value("ROLLING_RESISTANCE"),
            "Constant resistance per tonne, in N/t. Increasing it makes trains lose speed faster even at low speeds.");
        rollingB = Number(dynamics, "ROLLING_RESISTANCE_B", "Rolling resistance B", .01m, Value("ROLLING_RESISTANCE", 1),
            "Additional resistance per tonne for every km/h of speed. A higher value makes it harder to maintain speed.");
        BindPair("ROLLING_RESISTANCE", rollingA, rollingB);
        Scalar(dynamics, "AIR_DRAG", "Air drag", .05m,
            "Air resistance grows with the square of speed. This coefficient is measured in N/(km/h)².");
        Scalar(dynamics, "CURVE_TOLERANCE", "Curve tolerance", .01m,
            "Fraction of straight-track speed allowed at the minimum curve radius. At three times that radius, full speed is allowed.");
        passenger = Number(dynamics, "SERVICE_BRAKE_PASSENGER", "Passenger brake (m/s²)", .05m, Value("SERVICE_BRAKE"),
            "Normal braking rate for passenger trains. A higher rate shortens the stopping distance.");
        freight = Number(dynamics, "SERVICE_BRAKE_FREIGHT", "Freight brake (m/s²)", .05m, Value("SERVICE_BRAKE", 1),
            "Normal braking rate for freight trains. Leave this blank to use the passenger rate.", () => passenger.Value);
        BindPair("SERVICE_BRAKE", passenger, freight);
        Scalar(dynamics, "EMERGENCY_BRAKE", "Emergency brake (m/s²)", .05m,
            "Deceleration during emergency braking. A higher rate brings the train to a stop sooner.");
        Scalar(dynamics, "STATION_SPEED", "Station speed (km/h)", 5,
            "Limits the speed of trains travelling through a station.");
        Scalar(dynamics, "STOP_RELEASE_SPEED", "Stop release speed (km/h)", 1,
            "Approach speed at which the game takes over the final crawl to a stop.");
        Scalar(dynamics, "GRADE_FORCE", "Grade force factor", .05m,
            "Scales the effect of gravity on slopes. Use 1 for the actual grade or 0 to ignore it.");
        dynamics.Children.Add(new Border
        {
            Name = "RailClassDynamicsNotice", Background = Brush.Parse("#F7E9C4"), Padding = new(10, 7),
            Child = new TextBlock { Text = "These settings only take effect when rail dynamics is enabled in Infrastructure → Rail.",
                Foreground = Brush.Parse("#664A16"), FontSize = 13, TextWrapping = TextWrapping.Wrap }
        });
    }

    internal void ValidateInputs()
    {
        if (gauge.Value == null || width.Value == null)
            throw new InvalidDataException("Enter both the gauge and the track width.");
        if (string.IsNullOrWhiteSpace(draft.VehicleGroup) || string.IsNullOrWhiteSpace(draft.ServiceGroup))
            throw new InvalidDataException("Select at least one vehicle group and one service group.");
        if (draft.Settings.GetValueOrDefault("FORM_SUPPORT") == "")
            throw new InvalidDataException("Select at least one supported form.");
        if (draft.Settings.GetValueOrDefault("COMPATIBLE_CONNECTION") == "")
            throw new InvalidDataException("Select at least one connection.");
        if (rollingA.Value.HasValue != rollingB.Value.HasValue)
            throw new InvalidDataException("Enter both rolling resistance values or clear both.");
        if (passenger.Value == null && freight.Value != null)
            throw new InvalidDataException("Enter a passenger brake rate before overriding the freight rate.");
    }

    StackPanel Section(int column, string title)
    {
        var items = new StackPanel();
        items.Children.Add(new Border { Background = Header, Padding = new(10, 5),
            Child = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold } });
        var section = new Border { Background = Paper, BorderBrush = Edge, BorderThickness = new(1),
            CornerRadius = new(4), ClipToBounds = true, Child = items };
        SetRow(section, 1);
        SetColumn(section, column);
        Children.Add(section);
        return items;
    }

    static void AddRow(StackPanel section, Control row, string key, int verticalPadding = 3)
    {
        ToolTip.SetTip(row, "$" + key);
        section.Children.Add(new Border { Background = section.Children.Count % 2 == 0 ? Alternate : Paper,
            Padding = new(8, verticalPadding), Child = row });
    }

    decimal? Value(string key, int index = 0)
    {
        var raw = Tokens(draft.Settings.GetValueOrDefault(key)).ElementAtOrDefault(index);
        return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    void Scalar(StackPanel section, string key, string label, decimal step, string? help = null)
    {
        var field = Number(section, key, label, step, Value(key), help);
        field.ValueChanged += (_, _) =>
        {
            if (field.Value is {} n) draft.Settings[key] = n.ToString(CultureInfo.InvariantCulture);
            else draft.Settings.Remove(key);
            changed();
        };
    }

    void BindPair(string key, NumericUpDown first, NumericUpDown second)
    {
        void Update()
        {
            if (key == "SERVICE_BRAKE")
                second.Watermark = first.Value?.ToString("0.####", CultureInfo.CurrentCulture) ?? "—";
            if (first.Value == null && second.Value == null) draft.Settings.Remove(key);
            else if (first.Value is {} a && (second.Value != null || key == "SERVICE_BRAKE"))
                draft.Settings[key] = a.ToString(CultureInfo.InvariantCulture) +
                    (second.Value is {} b ? " " + b.ToString(CultureInfo.InvariantCulture) : "");
            changed();
        }
        first.ValueChanged += (_, _) => Update();
        second.ValueChanged += (_, _) => Update();
    }

    static NumericUpDown Number(StackPanel section, string key, string label, decimal step, decimal? value,
        string? help = null, Func<decimal?>? inherit = null)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,74,Auto"), ColumnSpacing = 4, MinHeight = 28 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 13, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center });
        if (help != null)
        {
            var info = ConstructionCostPresentation.Info("RailClassInfo_" + key, help);
            AutomationProperties.SetName(info, "About " + label);
            SetColumn(info, 1);
            row.Children.Add(info);
        }
        var input = new NumericUpDown
        {
            Name = "RailClassAdvanced_" + key, Value = value, Increment = step, ShowButtonSpinner = false,
            Watermark = inherit?.Invoke()?.ToString("0.####", CultureInfo.CurrentCulture) ?? "—",
            FormatString = "0.########", ParsingNumberStyle = NumberStyles.Float, TextAlignment = TextAlignment.Center,
            Padding = new(2, 6), MinHeight = 32, Height = 32, FontSize = 13, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(input, label);
        if (help != null) AutomationProperties.SetHelpText(input, help);
        SetColumn(input, 3);
        row.Children.Add(input);
        foreach (bool plus in new[] { false, true })
        {
            var button = new RepeatButton
            {
                Name = input.Name + (plus ? "_Plus" : "_Minus"), Content = plus ? "+" : "−",
                Width = 25, Height = 26, MinHeight = 0, MinWidth = 0, Padding = new(0), FontSize = 16,
                Background = Brush.Parse("#DFEBF1"), Foreground = Brush.Parse("#254C64"), CornerRadius = new(3),
                BorderBrush = Brush.Parse("#96AEB9"), BorderThickness = new(1),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(button, (plus ? "Increase " : "Decrease ") + label);
            button.Click += (_, _) => input.Value = (input.Value ?? inherit?.Invoke() ?? 0m) + (plus ? step : -step);
            SetColumn(button, plus ? 4 : 2);
            row.Children.Add(button);
        }
        AddRow(section, row, key switch
        {
            "ROLLING_RESISTANCE_A" or "ROLLING_RESISTANCE_B" => "ROLLING_RESISTANCE",
            "SERVICE_BRAKE_PASSENGER" or "SERVICE_BRAKE_FREIGHT" => "SERVICE_BRAKE", _ => key
        }, verticalPadding: 1);
        return input;
    }
}
