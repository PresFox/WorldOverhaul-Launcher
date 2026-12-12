using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

// Read the authored block, including optional and repeated directives that
// the basic editor never writes. An omitted setting is distinct from zero.
internal static class RailClassAdvancedSettings
{
    static readonly IBrush Paper = Brush.Parse("#FCF9F0"), Alternate = Brush.Parse("#F5F0E3"),
        Header = Brush.Parse("#E5DDC8"), Edge = Brush.Parse("#BBB29C"), Muted = Brush.Parse("#656554");

    internal static Control Build(string block, string className)
    {
        var grid = new Grid { ColumnDefinitions = new("*,1.2*,*"), RowDefinitions = new("Auto,Auto,Auto"),
            ColumnSpacing = 10, RowSpacing = 8 };
        var caption = new TextBlock { Text = $"{className}   ·   Read only   ·   A dash means no value is set.",
            FontSize = 14, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumnSpan(caption, 3);
        grid.Children.Add(caption);

        Group(0, 1, "Track geometry",
            ("GAUGE", "Gauge (m)"), ("TRACK_WIDTH", "Track width (m)"),
            ("BALLAST_HEIGHT", "Ballast height (m)"), ("BALLAST_EDGE_HEIGHT", "Ballast edge height (m)"),
            ("SLEEPER_HEIGHT", "Sleeper height (m)"), ("RAIL_BASE_HEIGHT", "Rail base height (m)"),
            ("RAIL_PROFILE_HEIGHT", "Rail height (m)"), ("RAIL_PROFILE_HALF_WIDTH", "Rail half-width (m)"));
        Group(1, 1, "Network and construction",
            ("FORM_SUPPORT", "Supported forms"), ("PLACEMENT_MODE", "Placement mode"),
            ("VEHICLE_GROUP", "Vehicle group"), ("SERVICE_GROUP", "Service group"),
            ("COMPATIBLE_CONNECTION", "Connections"), ("UPGRADE_CATEGORY", "Upgrade category"),
            ("CONSTRUCTION_WITHOUT_TRACK_BUILDER", "Build without track builder"),
            ("REQUIRED_PHASE", "Required phases"));
        Group(2, 1, "Train dynamics",
            ("ADHESION", "Adhesion"), ("ROLLING_RESISTANCE", "Rolling resistance (A, B)"),
            ("AIR_DRAG", "Air drag"), ("CURVE_TOLERANCE", "Curve tolerance"),
            ("SERVICE_BRAKE", "Service brake (m/s²)"), ("EMERGENCY_BRAKE", "Emergency brake (m/s²)"),
            ("STATION_SPEED", "Station speed (km/h)"), ("STOP_RELEASE_SPEED", "Stop release speed (km/h)"),
            ("GRADE_FORCE", "Grade force factor"));
        Group(0, 2, "Curves and bridges",
            ("INITIAL_CURVE_RADIUS", "Initial curve radius (m)"),
            ("MAXIMUM_SELECTABLE_RADIUS", "Maximum selectable radius (m)"),
            ("SAMPLE_DISTANCE", "Sample spacing (m)"),
            ("MAX_SAMPLE_TURN_ANGLE", "Maximum sample turn (rad)"),
            ("BRIDGE_BUILDING_SIDE_CLEARANCE", "Building side clearance (m)"));
        Group(1, 2, "Assets and tutorial",
            ("WIRE_MATERIAL", "Wire material"), ("BADGE", "Class badge"), ("TUTORIAL_NAME", "Tutorial"));
        Group(2, 2, "Metro geometry",
            ("METRO_WALL_OFFSET", "Wall offset (m)"), ("METRO_WALL_HEIGHT", "Wall height (m)"),
            ("METRO_WALL_VERTICAL_OFFSET", "Wall vertical offset (m)"),
            ("METRO_STRIP_INNER_OFFSET", "Strip inner offset (m)"), ("METRO_STRIP_OUTER_OFFSET", "Strip outer offset (m)"),
            ("METRO_STRIP_LOWER_HEIGHT", "Strip lower height (m)"), ("METRO_STRIP_UPPER_HEIGHT", "Strip upper height (m)"));
        return grid;

        void Group(int column, int row, string heading, params (string Key, string Label)[] fields)
        {
            var items = new StackPanel();
            items.Children.Add(new Border { Background = Header, Padding = new(10, 5),
                Child = new TextBlock { Text = heading, FontSize = 15, FontWeight = FontWeight.SemiBold } });
            foreach (var (key, label) in fields)
            {
                var values = SettingsTokens.Entries(block, key).Select(match => match.Groups[1].Value.Trim()).ToArray();
                string text = values.Length == 0 ? "—" : string.Join(Environment.NewLine, values);
                var name = new TextBlock { Text = label, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap };
                var value = new TextBlock { Name = "RailClassAdvanced_" + key, Text = text, FontSize = key == "REQUIRED_PHASE" ? 12 : 14,
                    TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
                if (values.Length == 0) value.Foreground = Muted;
                AutomationProperties.SetName(value, label + " $" + key);
                Grid.SetColumn(value, 1);
                var line = new Grid { ColumnDefinitions = new(column == 1 ? "Auto,*" : "2.2*,*"),
                    ColumnSpacing = 6, MinHeight = 24, Margin = new(10, 0), Children = { name, value } };
                ToolTip.SetTip(line, "$" + key);
                items.Children.Add(new Border { Background = items.Children.Count % 2 == 0 ? Alternate : Paper, Child = line });
            }
            var section = new Border { Background = Paper, BorderBrush = Edge, BorderThickness = new(1),
                CornerRadius = new(4), ClipToBounds = true, Child = items };
            Grid.SetRow(section, row);
            Grid.SetColumn(section, column);
            grid.Children.Add(section);
        }
    }
}
