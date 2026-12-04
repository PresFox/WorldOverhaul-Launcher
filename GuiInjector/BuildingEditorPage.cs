using Avalonia.Controls;
using WorldOverhaul.BuildingEditor;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private EditorWindow? buildingEditor;
    private BuildingLocation? lastOpenedBuilding;
    private bool buildingEditorCloseConfirmed;

    private void BuildingEditorPage()
    {
        page.Children.Add(Text("Open the Building Editor to create and edit buildings. It runs in its own resizable window and lists Workshop buildings from this launcher's Steam subscription list.", true));
        var open = AsyncButton("Open building editor", OpenBuildingEditorButton);
        open.Name = "OpenBuildingEditor";
        page.Children.Add(open);
        if (lastOpenedBuilding is { } last)
            page.Children.Add(Text("Last opened: " + last.Name, true));
        page.Children.Add(Text(inventory == null
            ? (injectorConfig.Settings.SteamAutoRefresh ? "Loading subscribed mods…" : "Automatic refresh is off. Refresh the Workshop page to read Steam subscriptions.")
            : (workshopRefreshed ? "Steam subscriptions" : "Last subscription snapshot") + " · building items listed from this launcher's Steam list", true));
    }

    /// <summary>The editor's hand-over: the selected game root, the launcher's live-or-cached Steam
    /// inventory (mapped to the editor's item record), the launcher's session log and the cache path
    /// the editor falls back to when the launcher has no inventory yet.</summary>
    private EditorEnvironment EditorEnvironment() => new(
        gameRoot,
        () => inventory == null
            ? null
            : (IReadOnlyList<WorkshopInventoryItem>)inventory.Items.Select(i => new WorkshopInventoryItem(i.Id, i.State, i.Folder)).ToList(),
        log.Write,
        Path.Combine(RuntimeRoot, "cache", "gui_injector", "workshop_inventory.json"));

    private async Task OpenBuildingEditorButton()
    {
        try
        {
            var dialog = new OpenBuildingDialog(EditorEnvironment());
            var chosen = await dialog.ShowAsync(this);
            if (chosen is { } location) OpenBuildingEditor(location);
        }
        catch (Exception ex) { log.WriteException("HANDLED Building editor open failed", ex); SetStatus(ex.Message); }
    }

    /// <summary>Opens the editor on <paramref name="location"/> (no dialog). A second open of an
    /// already-open editor just activates it, so there is never more than one editor window.</summary>
    internal void OpenBuildingEditor(BuildingLocation location)
    {
        if (buildingEditor is { IsClosed: false } open)
        {
            ActivateEditor(open);
            return;
        }
        buildingEditorCloseConfirmed = false;
        var editor = new EditorWindow(EditorEnvironment(), location) { Name = "BuildingEditorWindow" };
        buildingEditor = editor;
        lastOpenedBuilding = location;
        // The editor's own Open ▾ may switch buildings, so the last opened one is read back on close.
        editor.Closed += (_, _) =>
        {
            lastOpenedBuilding = editor.Location;
            if (ReferenceEquals(buildingEditor, editor)) buildingEditor = null;
        };
        editor.Show();
        log.Write($"Building editor opened: {location.Name} ({location.Source})");
    }

    private static void ActivateEditor(EditorWindow editor)
    {
        if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
        editor.Activate();
        editor.Focus();
    }
}
