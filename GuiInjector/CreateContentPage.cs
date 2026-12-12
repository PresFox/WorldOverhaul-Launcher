namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void CreateContentOverview()
    {
        var categories = infrastructureAssetEditors.Where(editor => editor.Parent is "infrastructure" or "create_content").ToArray();
        if (categories.Length == 0)
        {
            page.Children.Add(Text("No asset catalogues are available in this installation.", true));
            return;
        }
        var grid = AssetEditorGrid(categories, showDescriptions: true);
        grid.Name = "CreateContentTiles";
        page.Children.Add(grid);
    }

    private static string? CreateContentDescription(string route) => route switch
    {
        "infra_asset_conveyors_conveyors" => "Aggregate and bulk conveyors",
        "infra_asset_factory_connections_factory_connections" => "Connections between industrial buildings",
        "infra_asset_fences_fences" => "Fences, walls and panel designs",
        "infra_asset_foot_bridges_foot_bridges" => "Footbridge decks and supports",
        "infra_asset_heating_heating" => "Above-ground and underground heating pipes",
        "infra_asset_industrial_pipes_industrial_pipes" => "Pipelines for industrial facilities",
        "infra_asset_junctions_junctions" => "Signal poles, traffic lights and signs",
        "infra_asset_lights_lights" => "Streetlights and lamp models",
        "infra_asset_markings_markings" => "Road lines, colours and dash spacing",
        "infra_asset_plumbing_plumbing" => "Water and sewage pipes",
        "infra_asset_electricity_electricity" => "Pylons, cables and wire attachments",
        "infra_asset_rail_bridges_bridges" => "Railway bridge decks and piers",
        "infra_asset_rail_classes" => "Track dimensions and operating limits",
        "infra_asset_rail_crossings_rail_crossings" => "Crossing signals and moving barriers",
        "infra_asset_road_bridges_bridges" => "Road bridge decks and piers",
        "infra_asset_surfaces_surfaces" => "Road, footpath and divider surfaces",
        "infra_asset_core_trees" => "Tree species and seasonal appearances",
        _ => null
    };
}
