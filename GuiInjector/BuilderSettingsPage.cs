using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using System.Globalization;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void BuilderSettings(StackPanel editor, StackPanel feedback)
    {
        try
        {
            string original = BeginAdvancedSettings("infrastructure/builder_constants.ini", out var attach,
                target: feedback, errorName: "BuilderSettingsError", allowMissing: true);
            if (original.Contains('\0')) throw new InvalidDataException("Invalid builder constants file.");
            var draft = new BuilderSettingsDraft(original);
            var controls = new StackPanel { Name = "BuilderSettings", Spacing = 14 };
            var sliders = new Dictionary<string, Slider>();
            var refresh = new List<Action>();

            UniformGrid Section(string id, string title, string? help = null, int columns = 2, TextBlock? details = null)
            {
                var section = AddConfigurationSection(controls, "Builder" + id, title);
                if (help != null) section.Children.Add(TrafficHelp(help));
                var grid = new UniformGrid { Columns = columns, Margin = new(-5) };
                section.Children.Add(grid);
                if (details != null) section.Children.Add(details);
                return grid;
            }

            Slider Field(UniformGrid section, string key, string label, string help, double fallback,
                double min, double max, double step, string unit = " m", string? subject = null,
                Func<double, double>? distance = null, bool hardMaximum = false)
            {
                double initial = draft.Read(key, fallback);
                if (initial < 0 || (min > 0 && initial == 0) || (hardMaximum && initial > max) ||
                    (key == "TOOL_PLACE_DOT_MAX" && (initial > int.MaxValue || initial != Math.Truncate(initial))))
                    throw new InvalidDataException($"Invalid value for ${key}.");
                var slider = new Slider
                {
                    Name = "Builder_" + key, Minimum = Math.Min(initial, min), Maximum = Math.Max(initial, max),
                    TickFrequency = step, SmallChange = step, LargeChange = step * 5,
                    IsSnapToTickEnabled = true, Value = initial
                };
                sliders.Add(key, slider);
                AutomationProperties.SetName(slider, subject == null ? label : subject + " · " + label);
                var value = new TextBlock
                {
                    Name = slider.Name + "_Value", Foreground = Brush.Parse("#185B76"),
                    FontWeight = FontWeight.SemiBold, FontSize = 17, TextWrapping = TextWrapping.Wrap
                };
                var heading = new StackPanel { Spacing = 4, Children = { TrafficLabel(label), value } };
                if (help.Length > 0) heading.Children.Add(TrafficHelp(help));
                Grid.SetRow(slider, 1);
                var body = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 4, Children = { heading, slider } };
                var row = ComponentSettingsRow(body);
                row.Margin = new(5);
                section.Children.Add(row);
                refresh.Add(() =>
                {
                    string labelText = slider.Value.ToString("0.####", CultureInfo.CurrentCulture) + unit;
                    if (distance != null) labelText += $"  ·  {distance(slider.Value):0.####} m";
                    value.Text = labelText;
                    AutomationProperties.SetHelpText(slider, value.Text + " " + help);
                });
                return slider;
            }

            // Constrain the moving slider, never silently change its partner.
            void Ordered(Slider lower, Slider upper)
            {
                if (lower.Value > upper.Value)
                    throw new InvalidDataException($"{AutomationProperties.GetName(lower)} exceeds {AutomationProperties.GetName(upper)}.");
                double ceiling = lower.Maximum, floor = upper.Minimum;
                refresh.Add(() =>
                {
                    lower.Maximum = Math.Min(ceiling, upper.Value);
                    upper.Minimum = Math.Max(floor, lower.Value);
                });
            }

            var dots = Section("Dots", "Attachment dots");
            var radius = Field(dots, "TOOL_PLACE_DOT_RADIUS", "Search radius", "Show points this far from the cursor. The radius must cover the reach of free ends.", 5, 0.1, 50, 0.1);
            Field(dots, "TOOL_PLACE_DOT_MAX", "Maximum visible dots", "Limit the number of nearby attachment points shown at once.", 128, 0, 512, 1, "");
            Field(dots, "TOOL_PLACE_DOT_MIN_SPACING", "Minimum dot spacing", "Keep nearby dots apart so you can pick the right connection.", 2.5, 0, 10, 0.1);
            Field(dots, "TOOL_PLACE_RAMP_DOT_SPACING", "Bridge ramp spacing", "Set the interval between possible merge points on a ramp.", 2, 0.1, 20, 0.1);

            var snap = Section("Snap", "Zoom and snapping");
            Field(snap, "TOOL_PLACE_DOT_ZOOM_REFERENCE", "Zoom distance", "Beyond this camera distance, dots grow to stay visible on screen.", 30, 1, 200, 1);
            Field(snap, "TOOL_PLACE_SNAP_DWELL_MS", "Snap delay", "Rest the cursor near a dot for this long. Zero snaps immediately.", 150, 0, 1500, 10, " ms");
            // The component still validates both stick radii against its separate release limits.
            var normalLimit = Field(snap, "TOOL_PLACE_SNAP_STICK_RADIUS", "Standard reach limit", "Limits dot growth and grab distance at junctions, sockets and alignment points.",
                1, 0.05, draft.Read("TOOL_PLACE_SNAP_RELEASE_RADIUS", 2), 0.05, hardMaximum: true);
            var endLimit = Field(snap, "TOOL_PLACE_SNAP_END_STICK_RADIUS", "Free end reach limit", "Free ends use the larger of the two limits, within the search radius.",
                5, 0.05, draft.Read("TOOL_PLACE_SNAP_END_RELEASE_RADIUS", 6.5), 0.05, hardMaximum: true);
            Ordered(endLimit, radius);
            controls.Children.Add(TrafficHelp("Grab pulls the cursor onto a dot. Release lets it go as you move away. " +
                "Percentages are relative to the dot size. The distances shown are from its centre at close zoom, " +
                "after applying the reach limit. Release must be at least as large as Grab."));

            void Dot(string kind, string title, string explanation, double size, double grab, double release)
            {
                var details = kind == "SOCKET" ? TrafficHelp("") : null;
                var section = Section(kind, title, explanation, columns: 3, details: details);
                string prefix = "TOOL_PLACE_DOT_" + kind;
                var drawn = Field(section, prefix + "_SIZE", "Dot size", "", size, 0.05, 2, 0.01, subject: title);
                double Limit() => kind == "END" ? Math.Max(normalLimit.Value, endLimit.Value) : normalLimit.Value;
                var stick = Field(section, prefix + "_GRAB_PERCENT", "Grab", "", grab, 1, 1500, 1, "%", title,
                    percent => BuilderSettingsDraft.CloseReach(drawn.Value, percent, percent, Limit()).Grab);
                var letGo = Field(section, prefix + "_RELEASE_PERCENT", "Release", "", release, 1, 2000, 1, "%", title,
                    percent => BuilderSettingsDraft.CloseReach(drawn.Value, stick.Value, percent, Limit()).Release);
                Ordered(stick, letGo);
                if (details == null) return;
                details.Name = "BuilderSocketDistances";
                refresh.Add(() =>
                {
                    var square = BuilderSettingsDraft.CloseReach(2 * drawn.Value, stick.Value, letGo.Value, Limit());
                    var ramp = BuilderSettingsDraft.CloseReach(drawn.Value, stick.Value, letGo.Value, Limit());
                    details.Text = $"Square sockets have a size of {2 * drawn.Value:0.####} m, grab at {square.Grab:0.####} m " +
                        $"and release at {square.Release:0.####} m. Stepped ramp sockets release at {ramp.Grab + 0.25:0.####} m.";
                });
            }
            Dot("END", "Free ends", "Loose ends and dead ends where you can extend an existing piece.", 0.5, 500, 650);
            Dot("ROAD_END", "Junctions", "Points where two or more pieces already meet.", 0.35, 285, 570);
            Dot("SOCKET", "Branch sockets", "Start a branch along a piece. Square sockets are twice the size. Stepped ramp sockets release 0.25 m beyond their grab distance.", 0.3, 333, 666);
            Dot("ALIGNMENT", "Lane alignment", "Line up lanes at an existing road junction.", 0.4, 250, 500);

            var parallel = Section("Capture", "Parallel snapping",
                "The guide catches a drag beside an existing piece. Sideways reach is the minimum spacing multiplied by the reach factor, plus the margin, within the limits below.");
            var angle = Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_DEGREES", "Capture angle", "How closely the drag must follow the direction of the existing piece.", 25, 0, 90, 1, "°");
            var hold = Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_HOLD_DEGREES", "Release angle", "How far you can turn before the guide lets go.", 40, 0, 90, 1, "°");
            Ordered(angle, hold);
            Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_FACTOR", "Reach factor", "Scale the sideways reach with the width of the two pieces.", 1.5, 0, 5, 0.05, "×");
            Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_MARGIN", "Extra margin", "Add this much reach after applying the factor.", 2, 0, 20, 0.1);
            var minimum = Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_MIN", "Minimum reach", "Keep the guide within reach even for narrow pieces.", 6, 0, 50, 0.1);
            var maximum = Field(parallel, "TOOL_PLACE_PARALLEL_CAPTURE_MAX", "Maximum reach", "Limit how far the guide can pull the cursor sideways.", 16, 0, 100, 0.1);
            Ordered(minimum, maximum);

            var gaps = Section("Spacing", "Parallel spacing");
            Field(gaps, "TOOL_PARALLEL_SNAP_CLEARANCE", "Side clearance", "Leave this much space between the edges of two parallel pieces.", 1, 0, 20, 0.1);
            Field(gaps, "TOOL_PARALLEL_SNAP_END_CLEARANCE", "End clearance", "Hide parallel guides near a piece’s end so you can connect to it directly.", 5, 0, 50, 0.1);
            Field(gaps, "TOOL_PARALLEL_DEFAULT_GAP", "Gap between copies", "Minimum gap between copies made with Parallel N.", 0.5, 0, 20, 0.1);
            Field(gaps, "TOOL_PARALLEL_ROW_SAME_WAY_DEGREES", "Row alignment", "Group ends in the same row if their directions differ by at most this angle.", 15, 0, 90, 1, "°");

            void Refresh() { foreach (var update in refresh) update(); }
            Refresh();
            var autosave = attach(draft.Export, () => { });
            foreach (var (key, slider) in sliders)
                slider.PropertyChanged += (_, args) =>
                {
                    if (args.Property != RangeBase.ValueProperty) return;
                    draft.Set(key, slider.Value);
                    Refresh();
                    autosave.Schedule();
                };
            editor.Children.Add(controls);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            feedback.Children.Add(Text("Builder settings unavailable. " + ex.Message));
            log.WriteException("Builder settings unavailable", ex);
        }
    }
}
