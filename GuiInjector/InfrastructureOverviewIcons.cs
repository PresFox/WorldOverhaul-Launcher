using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal static class InfrastructureOverviewIcons
{
    private const string Rail = "M7 3V21 M17 3V21 M4 5H20 M4 10H20 M4 15H20 M4 20H20";
    private const string Pipe = "M4 5H12Q19 5 19 12V20 M4 11H12Q13 11 13 12V20 M3 4V12 M12 21H20";
    private const string Heating = "M5 4V18Q5 20 7 20Q9 20 9 18V6Q9 4 11 4Q13 4 13 6V18Q13 20 15 20Q17 20 17 18V6Q17 4 19 4V20 M2 8H5 M19 16H22";
    private const string Pylon = "M5 22L12 2L19 22 M7 16H17 M9 10H15 M4 7H20 M4 7V10 M20 7V10";
    private const string RoadBridge = "M2 9H22 M2 13H22 M5 13V21 M19 13V21 M5 20Q12 8 19 20";
    private const string FootBridge = "M2 14Q12 1 22 14 M2 17Q12 4 22 17 M7 9V12 M12 7V10 M17 9V12 M4 15V21 M20 15V21";
    private const string TunnelPortal = "M3 21V11A9 9 0 0 1 21 11V21 M1 21H23";
    private const string Fence = "M3 9H21 M3 16H21 M5 21V5L7 3L9 5V21 M15 21V5L17 3L19 5V21";
    private const string Conveyor = "M4 14L17 5Q20 3 22 6Q24 9 21 11L8 20Q5 22 3 19Q1 16 4 14Z M6 16L7 18 M11 12L12 14 M16 9L17 11";
    private const string FactoryConnection = "M3 6H8V18H3V6Z M16 6H21V18H16V6Z M8 10H16 M8 14H16 M5 9V10 M19 14V15";
    private const string IndustrialPipe = "M2 9H22 M2 15H22 M6 7V17 M18 7V17 M12 9V5 M9 5H15";
    private const string Signal = "M8 2H16Q18 2 18 4V16Q18 18 16 18H8Q6 18 6 16V4Q6 2 8 2Z M12 18V22 M9 22H15 M12 5V6 M12 9V10 M12 13V14";
    private const string Asset = "M12 3L21 8V17L12 22L3 17V8L12 3Z M3 8L12 13L21 8 M12 13V22 M7.5 5.5L16.5 10.5";

    private static readonly IBrush RoadGreen = Brush.Parse("#315F48");
    private static readonly IBrush SteelBlue = Brush.Parse("#285B78");
    private static readonly IBrush RailViolet = Brush.Parse("#604F79");
    private static readonly IBrush BarrierBrown = Brush.Parse("#76513F");
    private static readonly IBrush PowerSage = Brush.Parse("#456258");
    private static readonly IBrush TimberBrown = Brush.Parse("#765C3F");
    private static readonly IBrush TreeGreen = Brush.Parse("#426B43");
    private static readonly IBrush GroundOlive = Brush.Parse("#75654B");
    private static readonly IBrush Slate = Brush.Parse("#56636A");

    // Match the subject colours on Create content. Configuration actions share steel blue.
    internal static IBrush TileBrush(string key) => key.ToLowerInvariant() switch
    {
        "infra_rail_classes" => RailViolet,
        "infra_traffic" or "infra_rendering" or "infra_tools" or "infra_route_debug"
            or "infra_component_settings" => SteelBlue,
        "roads" or "road_bridges" or "road_tunnels" or "footpaths" or "foot_bridges" or "foot_tunnels"
            or "infra_asset_road_bridges_bridges" or "infra_asset_foot_bridges_foot_bridges"
            or "infra_asset_surfaces_surfaces" => RoadGreen,
        "rails" or "rail_bridges" or "infra_asset_rail_bridges_bridges" or "infra_asset_rail_classes" or "infra_asset_rail_crossings_rail_crossings"
            or "infra_asset_rails_ballast" or "infra_asset_rails_rail_materials"
            or "infra_asset_rails_sleeper_materials" or "infra_asset_rails_sleeper_models" => RailViolet,
        "electricity" or "infra_asset_electricity_electricity" or "infra_asset_rails_rail_wires"
            or "infra_asset_poles_rail_catenary" or "infra_asset_poles_tram_poles" or "infra_asset_poles_trolley_poles" => PowerSage,
        "pipes" or "heating" or "infra_asset_plumbing_plumbing" or "infra_asset_heating_heating"
            or "infra_asset_lights_lights" or "infra_asset_junctions_junctions" => SteelBlue,
        "conveyors" or "factory_connections" or "industrial_pipes" or "infra_asset_conveyors_conveyors"
            or "infra_asset_factory_connections_factory_connections" or "infra_asset_industrial_pipes_industrial_pipes"
            or "infra_asset_props_props" => TimberBrown,
        "cableways" or "fences" or "infra_asset_fences_fences" or "infra_asset_barriers_barriers" => BarrierBrown,
        "infra_asset_core_trees" => TreeGreen,
        "infra_asset_tree_holes_tree_holes" => GroundOlive,
        _ => Slate
    };

    // Family and action icons use the same 24-unit coordinate system.
    internal static Geometry For(string key) => StreamGeometry.Parse(key.ToLowerInvariant() switch
    {
        "roads" => "M3 21L8 3 M21 21L16 3 M12 3V6 M12 10V13 M12 17V21",
        "footpaths" => "M12 3A2 2 0 1 0 16 3A2 2 0 1 0 12 3Z M5 11L9 10L12 7L15 11L20 12 M12 7L10 14L7 21 M10 14L15 16L18 21",
        "road_tunnels" => TunnelPortal + " M8 21L10 13 M16 21L14 13 M12 16V18",
        "foot_tunnels" => TunnelPortal + " M7 17H11V14H14V11H17",
        "road_bridges" or "infra_asset_road_bridges_bridges" => RoadBridge,
        "foot_bridges" or "infra_asset_foot_bridges_foot_bridges" => FootBridge,
        "rail_bridges" or "infra_asset_rail_bridges_bridges" => "M2 8H22 M2 12H22 M5 5V8 M10 5V8 M14 5V8 M19 5V8 M4 12V21 M20 12V21 M4 20Q12 9 20 20",
        "rails" or "infra_asset_rail_classes" or "infra_asset_rails_rail_materials" or "infra_asset_rails_sleeper_materials" or "infra_asset_rails_sleeper_models" => Rail,
        "electricity" or "infra_asset_electricity_electricity" or "infra_asset_poles_rail_catenary" or "infra_asset_rails_rail_wires" => Pylon,
        "pipes" or "infra_asset_plumbing_plumbing" => Pipe,
        "heating" or "infra_asset_heating_heating" => Heating,
        "industrial_pipes" or "infra_asset_industrial_pipes_industrial_pipes" => IndustrialPipe,
        "conveyors" or "infra_asset_conveyors_conveyors" => Conveyor,
        "factory_connections" or "infra_asset_factory_connections_factory_connections" => FactoryConnection,
        "airports" => "M12 2L13.5 4V9L21 13V16L13.5 13V18L16 20V22L12 21L8 22V20L10.5 18V13L3 16V13L10.5 9V4L12 2Z",
        "cableways" => "M2 7L22 3 M12 5V10 M6 10H18L20 13V19Q20 21 18 21H6Q4 21 4 19V13L6 10Z M4 15H20 M12 10V15",
        "fences" or "infra_asset_fences_fences" => Fence,
        "infra_traffic" => Signal,
        "infra_rail_classes" => "M6 3V21 M18 3V21 M3 4H21 M3 20H21 M6 12H18 M9 9L6 12L9 15 M15 9L18 12L15 15",
        "infra_rendering" or "infra_asset_overlays_overlays" => "M12 3L21 8L12 13L3 8L12 3Z M3 12L12 17L21 12 M3 16L12 21L21 16",
        "infra_tools" => "M14 4Q17 2 21 4L17 8L17 11H20L22 8Q23 13 19 15Q16 17 13 15L7 21Q5 23 3 21Q1 19 3 17L10 10Q9 6 14 4Z",
        "infra_route_debug" => "M4 15A2.5 2.5 0 1 0 4 20A2.5 2.5 0 1 0 4 15Z M6.5 17.5H13Q16 17.5 16 14.5V11Q16 8 19 8H22 M19 5L22 8L19 11",
        "infra_component_settings" => "M3 6H21 M3 12H21 M3 18H21 M8 3V9 M16 9V15 M10 15V21",
        "infra_asset_poles_tram_poles" => "M4 22H10 M7 22V6Q7 4 9 4H19 M18 4V9.2 M12 13L23 6",
        "infra_asset_poles_trolley_poles" => "M4 22H10 M7 22V6Q7 4 9 4H21 M16 4V9.1 M21 4V11.2 M11 12L23 5 M11 17L23 10",
        "infra_asset_junctions_junctions" => Signal,
        "infra_asset_rails_ballast" => "M3 20L6 16L9 19L12 15L15 19L18 16L21 20 M5 12L8 8L11 12 M13 10L16 6L19 10",
        "infra_asset_rail_crossings_rail_crossings" => "M6 3L18 13 M18 3L6 13 M12 13V20 M4 20H20",
        "infra_asset_barriers_barriers" => "M2 7H22V14H2V7Z M5 14V21 M19 14V21 M4 7L10 14 M11 7L17 14 M18 7L22 11",
        "infra_asset_lights_lights" => "M5 21H13 M9 21V8Q9 3 14 3H20V7H14 M15 10L13 13 M18 10V14 M21 10L23 13",
        "infra_asset_markings_markings" => "M5 3V21 M19 3V21 M12 4V7 M12 11V14 M12 18V21",
        "infra_asset_props_props" => "M4 5H20V11H4V5Z M4 11V15H20V11 M6 15V21 M18 15V21 M2 15H22",
        "infra_asset_surfaces_surfaces" => "M3 3H21V21H3V3Z M3 9H21 M3 15H21 M9 3V9 M15 9V15 M8 15V21",
        "infra_asset_tree_holes_tree_holes" => "M2 14L12 8L22 14L12 20L2 14Z M8 14Q12 10 16 14Q12 18 8 14Z",
        "infra_asset_core_trees" => "M12 2L5 10H8L3 16H10V22H14V16H21L16 10H19L12 2Z",
        _ => Asset
    });
}
