namespace WorldOverhaul.Injector;

// Placement and operating settings belong to definitions; models and their
// dimensions remain in the catalogue. Only authored optional scalars are shown.
internal static class UtilityDefinitionSettings
{
    internal static bool Supports(string family) => family is "pipes" or "heating" or "industrial_pipes" or "conveyors" or "fences";

    internal static bool IsPrimary(string family, string key) => Supports(family) && (key is
        "MINIMUM_RADIUS" or "MIN_CURVE_RADIUS" or
        "PLACEMENT_CLEARANCE" or "PLACEMENT_WIDTH" or "UNDERGROUND_OFFSET" || (family, key) is
        ("pipes", "EFFECTIVE_RADIUS" or "NOMINAL_FLOW_SCALE") or
        ("heating", "CAPACITY" or "MAX_RUN_LENGTH" or "PILLAR_DISTANCE") or
        ("industrial_pipes", "MAX_RUN_LENGTH") or
        ("conveyors", "CONNECTOR_ANGLE_LIMIT") or
        ("fences", "VERTICAL_OFFSET"));

    internal static string Label(string key) => key switch
    {
        "MIN_CURVE_RADIUS" => "Minimum curve radius (m)",
        "DEFAULT_CURVE_RADIUS" => "Initial curve radius (m)",
        "MAX_CURVE_RADIUS" => "Maximum selectable curve radius (m)",
        "PLACEMENT_CLEARANCE" => "Placement clearance (m)",
        "PLACEMENT_WIDTH" => "Placement width (m)",
        "EFFECTIVE_RADIUS" => "Effective flow radius (m)",
        "VISUAL_DIAMETER" => "Visual pipe diameter (m)",
        "UNDERGROUND_OFFSET" => "Underground vertical offset (m)",
        "MAX_RUN_LENGTH" => "Maximum run length (m)",
        "SAMPLE_DISTANCE" => "Sample spacing (m)",
        "CONNECTOR_ANGLE_LIMIT" => "Connector angle limit (degrees)",
        "MAX_SAMPLES" => "Maximum sample count",
        "PILLAR_STACK_LIMIT" => "Maximum stacked pillar count",
        "PILLAR_INTERVAL_COUNT" => "Samples between pillars",
        "PILLAR_END_CLEARANCE" => "Pillar end clearance (m)",
        "PILLAR_VERTICAL_OFFSET" => "Pillar vertical offset (m)",
        "CARGO_VERTICAL_OFFSET" => "Cargo vertical offset (m)",
        "PORTAL_MAX_DEPTH" => "Maximum portal depth (m)",
        "PORTAL_TERRAIN_THRESHOLD" => "Portal terrain threshold (m)",
        "GRAVITY_HEIGHT_TOLERANCE" => "Gravity height tolerance (m)",
        "PUMP_ENERGY_REFERENCE_RADIUS" => "Pump energy reference radius (m)",
        _ => DefinitionDraft.Label(key)
    };

    internal static string? Help(string key) => key switch
    {
        "PLACEMENT_CLEARANCE" => "Additional margin in metres kept clear of nearby infrastructure.",
        "EFFECTIVE_RADIUS" => "Radius used for flow calculations. The visible pipe diameter is a separate setting.",
        "NOMINAL_FLOW_SCALE" => "Multiplier used with the effective radius to calculate nominal flow.",
        "UNDERGROUND_OFFSET" => "Vertical offset below the alignment, in metres; negative values lower the pipe.",
        "MAX_RUN_LENGTH" => "Maximum length of one run, in metres.",
        "SAMPLE_DISTANCE" or "CENTERLINE_SAMPLE_SPACING" => "Distance between alignment samples. Smaller spacing increases geometry and placement work.",
        "MAX_SAMPLES" => "Limits alignment samples in one conveyor run. Together with sample spacing, this limits run length and geometry work.",
        "PILLAR_STACK_LIMIT" => "Limits repeated pillar pieces beneath the route. Larger values permit more geometry at tall supports.",
        "PILLAR_INTERVAL_COUNT" => "Number of alignment samples between successive supports.",
        "MAX_SLOPE_COMPONENT" => "Vertical component of the normalized direction; this value is not a percentage or an angle.",
        "PRESSURE_RESEARCH_MULTIPLIER" => "Multiplier applied to the pipeline range when the corresponding pressure research is available.",
        "TIME_BASE" or "TIME_MULTIPLIER" or "TRANSFER_FACTOR" => "Authored flow simulation coefficient. It is separate from the model's dimensions.",
        _ => null
    };
}
