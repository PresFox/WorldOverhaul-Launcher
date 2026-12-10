using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal static class CatalogueModelHelp
{
    internal static TextBlock FormatGuide() => new()
    {
        Name = "ImportFormatHelp", Margin = new(12, 0, 12, 8), TextWrapping = TextWrapping.Wrap,
        Text = "OBJ and GLB models convert to NMF automatically. GLB also generates its game material (MTL). " +
            "For OBJ or native NMF, choose an MTL or assign textures during import. PNG and JPEG textures convert to DDS."
    };

    internal static void DisabledReason(Control control, string? reason)
    {
        ToolTip.SetShowOnDisabled(control, true);
        ToolTip.SetTip(control, reason);
        AutomationProperties.SetHelpText(control, reason ?? "");
    }
}
