namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private static LauncherMode RouteMinimumMode(MenuEntry entry)
    {
        string id = entry.Id;
        if (id is "create_content" or "share_content" or "infra_rendering" or "infra_tools" ||
            id.StartsWith("infra_asset_", StringComparison.Ordinal) ||
            id.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal) && entry.Parent == "infrastructure")
            return LauncherMode.ContentCreator;

        if (id is "edit_definitions" or "core_phases" or "core_skills" or "infra_definitions" or "infra_traffic" or "infra_rail_classes" ||
            id.StartsWith("infra_edit_", StringComparison.Ordinal) ||
            InfrastructureDefinitions.Families.Any(family => id == "infra_" + family.Id))
            return LauncherMode.ContentEditor;

        return LauncherMode.Player;
    }

    private string AccessibleRoute(string id)
    {
        var entry = menu.FirstOrDefault(candidate => candidate.Id == id);
        string destination = entry?.Id ?? "home";
        while (entry != null)
        {
            if (UiAudience.CurrentMode < RouteMinimumMode(entry))
                destination = entry.Parent == "root" ? "home" : entry.Parent;
            entry = menu.FirstOrDefault(candidate => candidate.Id == entry.Parent);
        }
        return destination;
    }

    private void KeepAccessiblePage()
    {
        string destination = AccessibleRoute(currentPage);
        if (destination != currentPage)
            Navigate(destination);
    }
}
