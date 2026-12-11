using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class RailDefinitionSummary : StackPanel
{
    readonly TextBlock className = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock classLimits = new();
    readonly TextBlock classSpeed = new();
    readonly TextBlock bridgeName = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock bridgeLimits = new();
    readonly TextBlock alignment = new() { Name = "RailBridgeAlignment" };
    readonly bool showTrackWidth;

    internal RailDefinitionSummary(Button changeClass, Button? changeBridge)
    {
        showTrackWidth = changeBridge == null;
        Spacing = 4;
        Grid.SetIsSharedSizeScope(this, true);
        Children.Add(Row("RailClassSummary", "Rail class", changeClass, className, classLimits, classSpeed));
        if (changeBridge != null)
            Children.Add(Row("RailBridgeSummary", "Bridge type", changeBridge, bridgeName, bridgeLimits, alignment));
    }

    internal void SetClass(RailClassEntry? entry, string? id)
    {
        className.Text = entry == null ? id ?? "Choose a rail class" : $"{entry.Name} ({entry.Id})";
        classLimits.Text = entry == null ? "" : $"Gauge {Number(entry.Gauge)} m";
        if (entry != null && showTrackWidth)
            classLimits.Text += $"\nTrack width {Number(entry.TrackWidth)} m";
        classSpeed.Text = entry == null ? "" : $"Maximum track speed {Limit(MainWindow.RailClassMaximumTrackSpeed(entry), "km/h")}";
    }

    internal void SetBridge(RailBridgeTypeDetails type)
    {
        bridgeName.Text = type.IsLocal ? type.TypeName + " (local definition)" : type.TypeName;
        bridgeLimits.Text = $"Maximum speed {Limit(type.MaxSpeedKmh, "km/h")}";
        alignment.Text = type.Alignment + " alignment";
        ToolTip.SetTip(bridgeName, type.Note);
    }

    static string Number(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);
    static string Limit(double? value, string unit) => value is double amount ? $"{Number(amount)} {unit}" : "unspecified";

    static Border Row(string name, string label, Button change, params TextBlock[] fields)
    {
        // Matching proportional columns keep both rows aligned while allowing every
        // text cell (including long class IDs) to wrap within its available width.
        var grid = new Grid { ColumnDefinitions = new("0.8*,2*,1.2*,1.5*,Auto"), ColumnSpacing = 10 };
        grid.ColumnDefinitions[4].SharedSizeGroup = "RailSummaryChange";
        grid.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];
            field.TextWrapping = TextWrapping.Wrap;
            field.VerticalAlignment = VerticalAlignment.Center;
            field.Margin = new Thickness(0, 2);
            Grid.SetColumn(field, index + 1);
            grid.Children.Add(field);
        }
        change.HorizontalAlignment = HorizontalAlignment.Stretch;
        change.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(change, 4); grid.Children.Add(change);
        return new Border { Name = name, Padding = new Thickness(8, 4), BorderThickness = new Thickness(1),
            BorderBrush = Brush.Parse("#D9D3C3"), Background = Brush.Parse("#FFFCF5"), Child = grid };
    }
}
