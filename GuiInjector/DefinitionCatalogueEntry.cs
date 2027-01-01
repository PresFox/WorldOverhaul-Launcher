using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed record DefinitionCatalogueEntry(
    string Family,
    InfrastructureDefinition Definition,
    string TypeLabel,
    string Tile,
    DateTime LastEdited,
    string? TopPreview,
    IReadOnlyDictionary<string, string[]> Facets,
    IReadOnlyList<(string Label, string Value)> Facts)
{
    private const int MaximumPreviewBytes = 8 * 1024 * 1024;

    internal static string BrowserFamily(string family, InfrastructureDefinition definition) =>
        family == "rail_bridges" &&
        RailDefinitionKind.IsElevatedGuideway(family, InfrastructureDefinitions.Directives(definition.Original)
            .FirstOrDefault(directive => directive.Key == "$RAIL_CLASS").Value)
            ? "rails" : family;

    internal static IEnumerable<(string Family, InfrastructureDefinition Definition)> ReadScope(
        string root, IReadOnlyList<string> families)
    {
        var storageFamilies = families.Contains("rails") && !families.Contains("rail_bridges")
            ? families.Append("rail_bridges") : families;
        return storageFamilies.SelectMany(family => InfrastructureDefinitions.Read(root, family, forListing: true)
            .Where(definition => families.Contains(BrowserFamily(family, definition)))
            .Select(definition => (family, definition)));
    }

    internal static DefinitionCatalogueEntry From(string family, InfrastructureDefinition definition)
    {
        var directives = InfrastructureDefinitions.Directives(definition.Original);
        string Value(string key) => directives.FirstOrDefault(entry => entry.Key == "$" + key).Value ?? "";
        bool Has(string key) => directives.Any(entry => entry.Key == "$" + key);
        string[] Categories(string prefix) => directives
            .Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(entry => Label(entry.Key[prefix.Length..])).Distinct().ToArray();

        var facets = new Dictionary<string, string[]> { ["Source"] = [Source(definition.Path, Has("IS_NATIVE"))] };
        var facts = new List<(string Label, string Value)>();
        void Facet(string label, params string[] values)
        {
            var present = values.Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (present.Length > 0) facets[label] = present;
        }
        void Fact(string label, string value)
        {
            if (value.Length > 0) facts.Add((label, value));
        }
        void Number(string label, string key, string unit = "") => Fact(label, WithUnit(Value(key), unit));

        var tile = TileFor(family);
        var type = TypeLabelFor(family);
        switch (family)
        {
            case "roads":
            case "road_bridges":
            case "road_tunnels":
            case "footpaths":
            case "foot_bridges":
            case "foot_tunnels":
                Facet("Form", family switch
                {
                    "road_bridges" or "foot_bridges" => "Bridge",
                    "road_tunnels" or "foot_tunnels" => "Tunnel",
                    _ => "Surface"
                });
                var lanes = ReadLanes(directives);
                bool walking = family.StartsWith("foot", StringComparison.Ordinal);
                var vehicleLanes = lanes.Where(lane => lane.IsVehicleLane).ToArray();
                var laneCount = walking ? lanes.Length : vehicleLanes.Length;
                double width = lanes.Sum(lane => lane.Width);
                if (width > 0 && double.IsFinite(width))
                    Fact("Width", width.ToString("0.##", CultureInfo.CurrentCulture) + " m");
                if (lanes.Length > 0)
                {
                    var count = laneCount.ToString(CultureInfo.CurrentCulture);
                    Fact("Lanes", count);
                    if (!walking) Facet("Lanes", count);
                }
                Number(walking ? "Walk speed" : "Speed",
                    walking ? "MAX_WALKING_SPEED" : "MAX_DRIVING_SPEED", walking ? "%" : " km/h");
                if (family is "roads" or "road_bridges" or "road_tunnels" or "footpaths")
                {
                    Facet("Category", Categories("$CATEGORY_"));
                    Facet("Subcategory", Categories("$SUBCATEGORY_"));
                }
                if (!walking) Facet("Direction", Direction(vehicleLanes));
                Facet("Access", Access(lanes));
                var surfaceLanes = vehicleLanes.Length == 0 ? lanes : vehicleLanes;
                Facet("Surface", surfaceLanes.Select(lane => SurfaceLabel(lane.Surface)).ToArray());
                if (family == "road_bridges")
                {
                    Facet("Structure", Has("IS_RAMP") || Has("CATEGORY_ROAD_BRIDGE_RAMP") ? "Ramp" : "Span");
                    Facet("Alignment", Has("CURVED_ALIGNMENT") ? "Curves supported" : "Straight only");
                }
                if (family == "foot_bridges")
                {
                    string deck = CatalogueIdentifier(Value("PRIMARY_MODEL"));
                    Facet("Deck model", Label(deck.StartsWith("primary_", StringComparison.OrdinalIgnoreCase) ? deck[8..] : deck));
                }
                break;

            case "rails":
            case "rail_bridges":
                string railClass = Label(Value("RAIL_CLASS"));
                if (RailDefinitionKind.IsElevatedGuideway(family, Value("RAIL_CLASS")))
                {
                    tile = TileFor("rails");
                    type = railClass + " guideway";
                }
                string power = Value("POWER_MODE") switch
                {
                    "NONE" => "Unelectrified",
                    "OVERHEAD" => "Overhead",
                    "INTEGRATED" => "Integrated",
                    var other => Label(other)
                };
                Facet("Rail class", railClass);
                Facet("Power", power);
                Facet("Form", family == "rail_bridges" ? "Bridge" : Label(Value("FORM")));
                if (family == "rail_bridges")
                    Facet("Alignment", Has("CURVED_ALIGNMENT") ? "Curves supported" : "Straight only");
                Number("Speed", "MAX_SPEED", " km/h");
                Fact("Rail class", railClass);
                if (family == "rail_bridges") Number("Pillar spacing", "PILLAR_DISTANCE", " m");
                else Fact("Power", power);
                break;

            case "electricity":
                bool low = Has("CATEGORY_ELECTRICITY_LOW_VOLTAGE");
                tile = low ? "low_voltage" : "high_voltage";
                string voltage = low ? "Low voltage" : Has("CATEGORY_ELECTRICITY_HIGH_VOLTAGE") ? "High voltage" : "";
                if (voltage.Length > 0) type = voltage + " line";
                string powerPlacement = Has("SUBCATEGORY_UNDERGROUND") ? "Underground" :
                    Has("SUBCATEGORY_OVERHEAD") ? "Overhead" : "";
                Facet("Voltage", voltage);
                Facet("Placement", powerPlacement);
                Number("Capacity", "CAPACITY_MW", " MW");
                Fact("Placement", powerPlacement);
                Number("Pillar spacing", "PILLAR_DISTANCE", " m");
                break;

            case "heating":
                string heatPlacement = Has("SUBCATEGORY_UNDERGROUND") ? "Underground" :
                    Has("SUBCATEGORY_ABOVE_GROUND") ? "Above ground" : "";
                Facet("Placement", heatPlacement);
                Number("Capacity", "CAPACITY");
                Fact("Placement", heatPlacement);
                Number("Max length", "MAX_RUN_LENGTH", " m");
                break;

            case "pipes":
                string network = Value("NETWORK_KIND");
                if (network.Length == 0)
                    network = Has("SUBCATEGORY_SEWAGE") ? "SEWAGE" : Has("SUBCATEGORY_WATER") ? "WATER" : "";
                if (network == "SEWAGE") tile = "sewage";
                if (network is "SEWAGE" or "WATER") type = Label(network) + " pipe";
                Facet("Network", Label(network));
                Number("Radius", "EFFECTIVE_RADIUS", " m");
                Number("Width", "PLACEMENT_WIDTH", " m");
                Number("Flow scale", "NOMINAL_FLOW_SCALE");
                break;

            case "airports":
                string airportKind = Label(Value("AIRPORT_KIND"));
                if (airportKind.Length > 0) type = airportKind;
                string surfaceClass = Label(Value("SURFACE_CLASS"));
                Facet("Airport kind", airportKind);
                Facet("Surface", surfaceClass);
                Fact("Type", airportKind);
                Number("Width", "WIDTH", " m");
                Number("Speed", "MAX_SPEED", " km/h");
                break;

            case "conveyors":
                string transport = Label(Value("TRANSPORT_FAMILY"));
                Facet("Cargo", transport);
                Facet("Construction", Has("INSTANT_CONSTRUCTION") ? "Instant" : "Phased");
                Fact("Cargo", transport);
                Number("Clearance", "PLACEMENT_CLEARANCE", " m");
                break;

            case "industrial_pipes":
                string medium = Label(Value("PIPE_MEDIUM"));
                string pipePlacement = Has("SUBCATEGORY_LIQUID_UNDERGROUND") ? "Underground" :
                    Has("SUBCATEGORY_LIQUID_SURFACE") || Has("SUBCATEGORY_STEAM_SURFACE") ? "Above ground" : "";
                Facet("Medium", medium);
                Facet("Placement", pipePlacement);
                Fact("Medium", medium);
                Fact("Placement", pipePlacement);
                Number("Max length", "MAX_RUN_LENGTH", " m");
                break;

            case "factory_connections":
                Facet("Connection model", Label(CatalogueIdentifier(Value("FACTORY_CONNECTION_MODEL"))));
                Number("Width", "WIDTH", " m");
                Number("Clearance", "PLACEMENT_CLEARANCE", " m");
                break;

            case "cableways":
                Facet("Rope type",
                    ReadNumber(Value("ROPE_HALF_WIDTH_LIGHT")) is > 0 ? "Light" : "",
                    ReadNumber(Value("ROPE_HALF_WIDTH_HEAVY")) is > 0 ? "Heavy" : "");
                Number("Width", "WIDTH", " m");
                Number("Min clearance", "MIN_TERRAIN_CLEARANCE", " m");
                Number("Max length", "MAX_ROUTE_LENGTH", " m");
                break;

            case "fences":
                string style = Label(Value("FENCE_STYLE"));
                Facet("Style", style);
                Facet("Use", Categories("$SUBCATEGORY_"));
                Fact("Style", style);
                Number("Clearance", "PLACEMENT_CLEARANCE", " m");
                break;
        }

        var (lastEdited, topPreview) = Files(definition);
        return new(family, definition, type, tile, lastEdited, topPreview, facets, facts);
    }

    internal static string TileFor(string family) => family switch
    {
        "roads" or "road_tunnels" => "road",
        "road_bridges" => "road_bridge",
        "footpaths" or "foot_bridges" or "foot_tunnels" => "pedestrian",
        "rails" => "rail",
        "rail_bridges" => "rail_bridge",
        "electricity" => "high_voltage",
        "heating" => "heating",
        "pipes" => "water",
        "fences" => "fence",
        "airports" => "airplane",
        "cableways" => "cableway",
        "conveyors" => "conveyor",
        "factory_connections" => "cargo_connection",
        "industrial_pipes" => "industrial_pipes",
        _ => ""
    };

    private static string TypeLabelFor(string family) => family switch
    {
        "roads" => "Road",
        "road_bridges" => "Road bridge",
        "road_tunnels" => "Road tunnel",
        "footpaths" => "Footpath",
        "foot_bridges" => "Footbridge",
        "foot_tunnels" => "Foot tunnel",
        "rails" => "Railway",
        "rail_bridges" => "Railway bridge",
        "electricity" => "Power line",
        "heating" => "Heating pipe",
        "pipes" => "Plumbing pipe",
        "fences" => "Fence",
        "airports" => "Airport",
        "cableways" => "Cableway",
        "conveyors" => "Conveyor",
        "factory_connections" => "Factory connection",
        "industrial_pipes" => "Industrial pipeline",
        _ => Label(family)
    };

    private static string Source(string path, bool native)
    {
        var parts = Path.GetDirectoryName(path)?.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (parts.Contains("workshop", StringComparer.OrdinalIgnoreCase)) return "Workshop";
        if (parts.Contains("custom", StringComparer.OrdinalIgnoreCase)) return "Custom";
        return native || parts.Contains("native", StringComparer.OrdinalIgnoreCase) ? "Native" : "Custom";
    }

    private static (DateTime LastEdited, string? TopPreview) Files(InfrastructureDefinition definition)
    {
        var lastEdited = DateTime.MinValue;
        if (!Path.IsPathFullyQualified(definition.Path)) return (lastEdited, null);
        try
        {
            string directory = Path.GetDirectoryName(definition.Path)!;
            var file = new FileInfo(Configuration.Within(directory, Path.GetFileName(definition.Path)));
            if (!file.Exists) return (lastEdited, null);
            lastEdited = file.LastWriteTimeUtc;
            var preview = new FileInfo(Configuration.Within(directory, "preview_top.png"));
            return (lastEdited, preview.Exists && preview.Length is > 0 and <= MaximumPreviewBytes ? preview.FullName : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (lastEdited, null);
        }
    }

    private sealed record Lane(string Kind, double Width, string Direction, string Surface, string[] Supports)
    {
        internal bool IsVehicleLane => Allows("ROAD_VEHICLES") || Allows("TRAMS") || Allows("TROLLEYBUSES")
            || Kind is "$LANE_SPECIAL_TRAM" or "$LANE_SPECIAL_TRAM_UNWIRED" or "$LANE_SPECIAL_TROLLEY";
        internal bool Allows(string token) => Supports.Contains(token) ||
            (token is "PEDESTRIANS" or "ROAD_VEHICLES" && Supports.Contains("ALL"));
    }

    private static Lane[] ReadLanes(List<(string Key, string Value)> directives)
    {
        var lanes = new List<Lane>();
        Lane? lane = null;
        foreach (var (key, value) in directives)
        {
            if (key == "$LANE" || key.StartsWith("$LANE_SPECIAL_", StringComparison.Ordinal))
            {
                lane = new(key, 0, "", "", []);
                continue;
            }
            if (lane == null) continue;
            if (key == "$LANE_ADD")
            {
                lanes.Add(lane);
                lane = null;
                continue;
            }
            lane = key switch
            {
                "$WIDTH" when ReadNumber(value) is double width && width > 0 => lane with { Width = width },
                "$DIRECTION" => lane with { Direction = value.ToUpperInvariant() },
                "$SURFACE" or "$SURFACE_TEXTURE" => lane with { Surface = value },
                "$SUPPORTS" => lane with { Supports = value.ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) },
                _ => lane
            };
        }
        return lanes.ToArray();
    }

    private static string Direction(Lane[] vehicleLanes)
    {
        bool towardsA = vehicleLanes.Any(lane => lane.Direction is "B_TO_A" or "BOTH");
        bool towardsB = vehicleLanes.Any(lane => lane.Direction is "A_TO_B" or "BOTH");
        return towardsA && towardsB ? "Two-way" : towardsA || towardsB ? "One-way" : "";
    }

    private static string[] Access(Lane[] lanes)
    {
        var labels = new List<string>();
        if (lanes.Any(lane => lane.Allows("PEDESTRIANS"))) labels.Add("Allows pedestrians");
        if (lanes.Any(lane => lane.Allows("ROAD_VEHICLES"))) labels.Add("Allows road vehicles");
        return labels.ToArray();
    }

    private static string SurfaceLabel(string surface)
    {
        string identifier = CatalogueIdentifier(surface);
        if (identifier.EndsWith("_lane", StringComparison.OrdinalIgnoreCase)) identifier = identifier[..^5];
        return Label(identifier);
    }

    private static string CatalogueIdentifier(string reference)
    {
        string identifier = Path.GetFileNameWithoutExtension(reference);
        int last = identifier.LastIndexOf('_');
        if (last >= 0 && ulong.TryParse(identifier.AsSpan(last + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            identifier = identifier[..last];
        return identifier;
    }

    private static string Label(string value) => value.ToUpperInvariant() switch
    {
        "ROAD_TWOWAY_SMALL" => "Small two-way roads",
        "ROAD_TWOWAY_LARGE" => "Large two-way roads",
        "ROAD_ONEWAY_SMALL" => "Small one-way roads",
        "ROAD_ONEWAY_LARGE" => "Large one-way roads",
        "ROAD_BRIDGE_TWOWAY_SMALL" => "Small two-way bridges",
        "ROAD_BRIDGE_TWOWAY_LARGE" => "Large two-way bridges",
        "ROAD_BRIDGE_ONEWAY_SMALL" => "Small one-way bridges",
        "ROAD_BRIDGE_ONEWAY_LARGE" => "Large one-way bridges",
        "ROAD_BRIDGE_RAMP" => "Bridge ramp",
        "FACTORYCONNECTION" => "Factory connection",
        "HSR" => "High-speed rail",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant().Replace('_', ' '))
    };

    private static double? ReadNumber(string raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value : null;

    private static string WithUnit(string raw, string unit) =>
        ReadNumber(raw) is double value ? value.ToString("0.##", CultureInfo.CurrentCulture) + unit : "";
}
