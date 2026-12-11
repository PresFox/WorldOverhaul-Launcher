using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class RailBridgeWidthControl : StackPanel
{
    const double Step = 0.5;
    const double Tolerance = 0.0001;
    readonly DefinitionDraft draft;
    readonly TextBlock current = new() {
        Name = "RailBridgeWidth", MinWidth = 66, TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold
    };
    readonly TextBlock minimum = new() { Name = "RailBridgeMinimumWidth", FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly Button decrease = Arrow("DecreaseRailBridgeWidth", "←", "Decrease bridge width");
    readonly Button increase = Arrow("IncreaseRailBridgeWidth", "→", "Increase bridge width");
    double measuredWidth, minimumWidth;
    internal string? SaveIssue { get; private set; }

    internal RailBridgeWidthControl(DefinitionDraft draft, Action<Action> edit, Action resized)
    {
        this.draft = draft;
        VerticalAlignment = VerticalAlignment.Center;
        Spacing = 3;
        Children.Add(new TextBlock { Text = "Bridge width", FontSize = 12 });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { decrease, current, increase } });
        Children.Add(minimum);

        void Change(double delta) => edit(() => {
            double target = Math.Max(minimumWidth, measuredWidth + delta);
            RailBridgeWidth.Set(draft, target);
            Refresh();
            resized();
        });
        decrease.Click += (_, _) => Change(-Step);
        increase.Click += (_, _) => Change(Step);
        Refresh();
    }

    internal void Refresh()
    {
        try {
            measuredWidth = RailBridgeWidth.Read(draft).WidthMetres;
            var clearance = RailBridgeClearance.Calculate(draft);
            minimumWidth = clearance.MinimumEditableWidth;
            SaveIssue = clearance.WidthError(measuredWidth);
            current.Text = Metres(measuredWidth);
            minimum.Text = "Minimum " + Metres(minimumWidth) + (SaveIssue == null ? "" : "\nWiden to save");
            if (SaveIssue == null) minimum.ClearValue(TextBlock.ForegroundProperty);
            else minimum.Foreground = Avalonia.Media.Brush.Parse("#9C352A");
            ToolTip.SetTip(minimum, clearance.Details);
            decrease.IsEnabled = measuredWidth > minimumWidth + Tolerance;
            increase.IsEnabled = true;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) {
            SaveIssue = "Cannot check bridge width: " + ex.Message;
            current.Text = "Unavailable";
            minimum.Text = "Minimum unavailable";
            ToolTip.SetTip(minimum, ex.Message);
            increase.IsEnabled = decrease.IsEnabled = false;
        }
    }

    static string Metres(double width) => width.ToString("0.00", CultureInfo.CurrentCulture) + " m";

    static Button Arrow(string name, string glyph, string title)
    {
        var button = new Button { Name = name, Content = glyph, MinWidth = 32, Height = 28,
            Padding = new Thickness(5, 1), HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Classes.Add("editorAction");
        AutomationProperties.SetName(button, title);
        ToolTip.SetTip(button, title + " by 0.5 m");
        return button;
    }
}
