using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private const string StreetFurnitureGroup = "infra_asset_group_street_furniture";
    private const string TransitPolesGroup = "infra_asset_group_transit_poles";
    private sealed record InfrastructureAssetEditor(string Route, string Label, Action? Open,
        string Parent, InfrastructureAssetEditor[]? Members = null);
    private readonly List<InfrastructureAssetEditor> infrastructureAssetEditors = [];
    private bool assetFromCreateContent;

    private void RefreshInfrastructureAssetEditors()
    {
        infrastructureAssetEditors.Clear();
        menu.RemoveAll(entry => entry.Id.StartsWith("infra_asset_", StringComparison.Ordinal));
        void Add(string folder, string stem)
        {
            string key = (folder + "/" + stem).ToLowerInvariant();
            if (key is "rails/ballast" or "overlays/overlays"
                or "poles/rail_catenary" or "rails/rail_materials" or "rail_signals/rail_signals"
                or "rails/rail_wires" or "rails/sleeper_materials" or "rails/sleeper_models") return;

            string parent = key switch
            {
                "markings/markings" => "create_content",
                "props/props" or "barriers/barriers" or "tree_holes/tree_holes" => StreetFurnitureGroup,
                "poles/tram_poles" or "poles/trolley_poles" => TransitPolesGroup,
                _ => "infrastructure"
            };
            string label = key switch
            {
                "road_bridges/bridges" => "Road bridge types", "rail_bridges/bridges" => "Rail bridge types", "props/props" => "Street furniture",
                "poles/tram_poles" => "Tram poles", "poles/trolley_poles" => "Trolley poles",
                "electricity/electricity" => "Pylons & wires", "junctions/junctions" => "Junctions & traffic lights",
                "rail_crossings/rail_crossings" => "Railway crossings",
                "foot_bridges/foot_bridges" => "Footbridges", "tree_holes/tree_holes" => "Tree holes",
                "core/trees" => "Trees", _ => AssemblyCatalogue.Families.GetValueOrDefault(folder) ?? CoreFriendly(stem)
            };
            Action? action = key switch
            {
                "surfaces/surfaces" => SurfaceLibraryOverview,
                "markings/markings" => MarkingContentOverview,
                "lights/lights" => () => RoadContentOverview(RoadContentKind.Lights),
                "barriers/barriers" => () => RoadContentOverview(RoadContentKind.Barriers),
                "props/props" => () => RoadContentOverview(RoadContentKind.Props),
                "tree_holes/tree_holes" => () => RoadContentOverview(RoadContentKind.TreeHoles),
                "poles/tram_poles" => () => RoadContentOverview(RoadContentKind.TramPoles),
                "poles/trolley_poles" => () => RoadContentOverview(RoadContentKind.TrolleyPoles),
                "electricity/electricity" => ElectricityContentOverview,
                "core/trees" => TreeContentOverview,
                _ when AssemblyCatalogue.Families.ContainsKey(folder) && stem==(folder is "road_bridges" or "rail_bridges"?"bridges":folder)
                    => () => AssemblyContentOverview(folder),
                _ => null
            };
            infrastructureAssetEditors.Add(new("infra_asset_" + key.Replace('/', '_'), label, action, parent));
        }
        try
        {
            string root = Configuration.Within(RuntimeRoot, "vfx/infrastructure/content");
            if (Directory.Exists(root))
                foreach (string folder in Directory.EnumerateDirectories(root))
                {
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                    try
                    {
                        string safeFolder = Configuration.Within(root, Path.GetFileName(folder));
                        foreach (string file in Directory.EnumerateFiles(safeFolder, "*.json", SearchOption.TopDirectoryOnly))
                        {
                            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                            Configuration.Within(safeFolder, Path.GetFileName(file));
                            Add(Path.GetFileName(folder), Path.GetFileNameWithoutExtension(file));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    { log.Write("Asset catalogue discovery unavailable: " + ex.Message); }
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { log.Write("Asset catalogue discovery unavailable: " + ex.Message); }
        try
        {
            string trees = Configuration.Within(RuntimeRoot, "vfx/core/trees/trees.json");
            if (File.Exists(trees) && (File.GetAttributes(trees) & FileAttributes.ReparsePoint) == 0) Add("core", "trees");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { log.Write("Tree catalogue discovery unavailable: " + ex.Message); }
        if (File.Exists(Configuration.Within(RuntimeRoot, "config/infrastructure/rails/profiles/rail_classes.ini")))
            infrastructureAssetEditors.Add(new("infra_asset_rail_classes", "Rail classes", RailClassOverview, "infrastructure"));
        void AddGroup(string route, string label)
        {
            var members = infrastructureAssetEditors.Where(editor => editor.Parent == route)
                .OrderBy(editor => editor.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (members.Length != 0)
                infrastructureAssetEditors.Add(new(route, label, () => OpenAssetEditorGroup(members), "infrastructure", members));
        }
        AddGroup(StreetFurnitureGroup, "Street furniture");
        AddGroup(TransitPolesGroup, "Tram & trolley poles");
        infrastructureAssetEditors.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Label, right.Label));
        foreach (var editor in infrastructureAssetEditors) menu.Add(new(editor.Route, editor.Parent, editor.Label));
    }

    private void AddInfrastructureAssetEditors(StackPanel target)
    {
        var body = AddConfigurationSection(target, "InfrastructureAssetEditors", "Asset editors");
        var categories = infrastructureAssetEditors.Where(editor => editor.Parent == "infrastructure").ToArray();
        if (categories.Length == 0)
        {
            body.Children.Add(Text("No asset catalogues are available in this installation.", true));
            return;
        }
        var grid = AssetEditorGrid(categories);
        grid.Name = "InfrastructureAssetEditorsGrid";
        body.Children.Add(grid);
    }

    private Grid AssetEditorGrid(IEnumerable<InfrastructureAssetEditor> editors, int columns = 3, bool showDescriptions = false) =>
        ComponentActionGrid(editors.Select(editor =>
        {
            string? detail = editor.Members == null ? CreateContentDescription(editor.Route)
                : string.Join(", ", editor.Members.Select(member => member.Label));
            string help = editor.Open == null ? "The asset editor for this catalogue is not available yet."
                : detail ?? "Browse and edit " + editor.Label.ToLowerInvariant() + ".";
            return InfrastructureOverviewAction("OpenAssetEditor_" + editor.Route, editor.Label, editor.Route, help,
                available: editor.Open != null, tiles: editor.Members?.Select(member => InfrastructureVectorTile(member.Route)),
                showCaption: showDescriptions && editor.Open != null && detail != null);
        }), columns);

    private void OpenAssetEditorGroup(InfrastructureAssetEditor[] members)
    {
        page.Children.Insert(0, AssetEditorsBackButton("infrastructure"));
        var panel = Panel(AssetEditorGrid(members, Math.Min(members.Length, 3)));
        UiAudience.SetMinimumMode(panel, LauncherMode.ContentCreator);
        page.Children.Add(panel);
    }

    private void AddAssetLibraryBackButton()
    {
        var editor = infrastructureAssetEditors.FirstOrDefault(entry => entry.Route == currentPage);
        if (editor != null) page.Children.Add(AssetEditorsBackButton(editor.Parent));
    }

    private Button AssetEditorsBackButton(string parent)
    {
        if (parent == "infrastructure" && assetFromCreateContent) parent = "create_content";
        string opener = "OpenAssetEditor_" + currentPage;
        string label = parent == "infrastructure" ? "Asset editors" : menu.Single(entry => entry.Id == parent).Label;
        var back = EditorActionButton("Back to " + label, () => ReturnToOverviewCard(parent, opener), "secondaryAction");
        back.Name = "AssetEditorsBack";
        back.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        return back;
    }

    private void ReturnToOverviewCard(string parent, string opener)
    {
        Navigate(parent);
        Dispatcher.UIThread.Post(() =>
        {
            if (currentPage != parent) return;
            var card = page.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Name == opener);
            card?.Focus();
            card?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }
}
