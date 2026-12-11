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
    readonly TextBlock bridgeName = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock bridgeLimits = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 640 };
    readonly TextBlock alignment = new() { Name = "RailBridgeAlignment" };

    internal RailDefinitionSummary(Button changeClass, Button? changeBridge)
    {
        Spacing = 4;
        Children.Add(Row("RailClassSummary", "Rail class", changeClass, className, classLimits));
        if (changeBridge != null)
            Children.Add(Row("RailBridgeSummary", "Bridge type", changeBridge, bridgeName, bridgeLimits, alignment));
    }

    internal void SetClass(RailClassEntry? entry, string? id)
    {
        className.Text = entry == null ? id ?? "Choose a rail class" : $"{entry.Name} ({entry.Id})";
        classLimits.Text = entry == null ? "" : $"Gauge {Number(entry.Gauge)} m    ·    Maximum track speed {Limit(MainWindow.RailClassMaximumTrackSpeed(entry), "km/h")}";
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
        var grid = new Grid { ColumnDefinitions = new("95,*,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var values = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var field in fields) { field.Margin = new Thickness(0, 2, 14, 2); values.Children.Add(field); }
        Grid.SetColumn(values, 1); grid.Children.Add(values);
        Grid.SetColumn(change, 2); grid.Children.Add(change);
        return new Border { Name = name, Padding = new Thickness(8, 4), BorderThickness = new Thickness(1),
            BorderBrush = Brush.Parse("#D9D3C3"), Background = Brush.Parse("#FFFCF5"), Child = grid };
    }
}
