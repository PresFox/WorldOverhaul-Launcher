// Included inside the registry parser's private namespace. These families are
// registry-only until their native consumers have independently been migrated.
struct ExternalField {
    std::wstring_view token;
    char kind; // p positive, n nonnegative, f finite, i positive integer, a asset, e enum, c RGBA, b boolean 0/1
    bool required{true};
};

std::vector<ExternalField> ExternalSchema(InfrastructureDomain domain) {
    switch (domain) {
    case InfrastructureDomain::RoadTunnels:
    case InfrastructureDomain::FootTunnels: return {
        {L"TEXTURE_V_SCALE",'p',false},{L"TUBE_TEXTURE_U_SCALE",'p',false},
        {L"MAX_DRIVING_SPEED",'p'},{L"MAX_WALKING_SPEED",'p'},
        {L"FOUNDATION_TEXTURE",'a',false},
        {L"ENTRANCE_MODEL",'a'},{L"ENTRANCE_MATERIAL",'a'},
        {L"TUNNEL_MATERIAL",'a'},{L"TUNNEL_BLUEPRINT_MATERIAL",'a'},
        {L"TUNNEL_MINIMUM_CHORD_LENGTH",'p',false},{L"TUNNEL_MINIMUM_COVER",'n',false},
        {L"TUNNEL_APPROACH_LENGTH",'n',false},{L"PORTAL_TERRAIN_THRESHOLD",'n',false},{L"TUNNEL_BOTTOM_OFFSET",'f',false},
        {L"TUNNEL_MINIMUM_CHORD_ONE_UNDERGROUND_END",'p',false},
        {L"TUNNEL_MINIMUM_CHORD_BOTH_UNDERGROUND_ENDS",'p',false},
        {L"TUNNEL_TUBE_WIDTH",'p',false},{L"TUNNEL_TUBE_HEIGHT",'p',false},
        {L"TUNNEL_MAXIMUM_GRADE",'n',false},{L"TUNNEL_MAXIMUM_END_DEPTH",'n',false},
        {L"TUNNEL_UNDERGROUND_END_DEPTH",'n',false},
        {L"MAX_SLOPE_COMPONENT",'n',false},{L"MAX_SAMPLE_TURN_ANGLE",'n',false},
        {L"MINIMUM_RADIUS",'p',false},{L"INITIAL_CURVE_RADIUS",'p',false},
        {L"MAXIMUM_SELECTABLE_RADIUS",'p',false},{L"PLACEMENT_CLEARANCE",'n',false}};
    case InfrastructureDomain::FactoryConnections: return {
        {L"WIDTH",'p',false},
        {L"VERTICAL_OFFSET",'f',false},
        {L"MAX_CROSS_SLOPE_ANGLE",'n',false},
        {L"SAMPLE_DISTANCE",'p'},{L"PLACEMENT_CLEARANCE",'n'},
        {L"MIN_CURVE_RADIUS",'p'},{L"DEFAULT_CURVE_RADIUS",'p'},{L"MAX_CURVE_RADIUS",'p'},
        {L"MAX_SAMPLES",'i'},{L"FORKLIFT_MAX_SAMPLES",'i'},{L"MAX_SLOPE_COMPONENT",'n'},
        {L"FOUNDATION_MATERIAL",'a'},{L"GRAVEL_MATERIAL",'a'},{L"SURFACE_MATERIAL",'a'},
        {L"EDGE_MATERIAL",'a'},{L"ARROWS_MATERIAL",'a'},{L"ARROWS_FORWARD_MATERIAL",'a'},
        {L"ARROWS_REVERSE_MATERIAL",'a'},{L"EDGE_BLUEPRINT_MATERIAL",'a'},
        {L"SURFACE_BLUEPRINT_MATERIAL",'a'},{L"ARROWS_BLUEPRINT_MATERIAL",'a'}};
    case InfrastructureDomain::Conveyors: return {
        {L"VERTICAL_OFFSET",'f',false},
        {L"MINIMUM_RADIUS",'p',false},{L"INITIAL_CURVE_RADIUS",'p',false},{L"MAXIMUM_SELECTABLE_RADIUS",'p',false},
        {L"TRANSPORT_FAMILY",'e'}, {L"PRIMARY_MODEL",'a'},{L"PRIMARY_MATERIAL",'a'},
        {L"SECONDARY_MODEL",'a'},{L"SECONDARY_MATERIAL",'a'},{L"PILLAR_MODEL",'a'},{L"PILLAR_MATERIAL",'a'},
        {L"PILLAR_VERTICAL_OFFSET",'f'},{L"PILLAR_FOOTPRINT_FACTOR",'p'},{L"PILLAR_END_CLEARANCE",'n'},
        {L"PILLAR_DISTANCE",'p',false},{L"PILLAR_SPACING",'p',false},
        {L"DECK_VERTICAL_OFFSET",'f',false},{L"MESH_WIDTH_FACTOR",'p',false},
        {L"MAX_END_HEIGHT",'n',false},{L"MIN_HEIGHT",'n',false},{L"OVER_BUILDINGS_ALLOWED",'b',false},
        {L"SAMPLE_DISTANCE",'p'},{L"MAX_SAMPLES",'i'},{L"PLACEMENT_CLEARANCE",'n'},
        {L"CONNECTOR_ANGLE_LIMIT",'p'},{L"CARGO_VERTICAL_OFFSET",'f'},{L"CARGO_VISUAL_SCALE",'p'}};
    case InfrastructureDomain::IndustrialPipes: return {
        {L"VERTICAL_OFFSET",'f',false},
        {L"PIPE_MEDIUM",'e'},{L"SAMPLE_DISTANCE",'p'},{L"PLACEMENT_CLEARANCE",'n'},
        {L"MIN_CURVE_RADIUS",'p'},{L"DEFAULT_CURVE_RADIUS",'p'},{L"MAX_CURVE_RADIUS",'p'},
        {L"MAX_RUN_LENGTH",'p'},{L"PRESSURE_RESEARCH_MULTIPLIER",'p',false},
        {L"PRIMARY_MODEL",'a'},{L"PRIMARY_MATERIAL",'a'},
        {L"SECONDARY_MODEL",'a',false},{L"SECONDARY_MATERIAL",'a',false},
        {L"PILLAR_MODEL",'a',false},{L"PILLAR_MATERIAL",'a',false},
        {L"PORTAL_MODEL",'a',false},{L"PORTAL_MATERIAL",'a',false},
        {L"PILLAR_INTERVAL_COUNT",'i',false},{L"PILLAR_STACK_LIMIT",'i',false},
        {L"PILLAR_DISTANCE",'p',false},{L"PILLAR_SPACING",'p',false},{L"PILLAR_END_CLEARANCE",'n',false},
        {L"DECK_VERTICAL_OFFSET",'f',false},{L"MESH_WIDTH_FACTOR",'p',false},
        {L"MAX_END_HEIGHT",'n',false},{L"MIN_HEIGHT",'n',false},{L"OVER_BUILDINGS_ALLOWED",'b',false},
        {L"UNDERGROUND_OFFSET",'f',false},{L"PORTAL_MAX_DEPTH",'n',false}};
    case InfrastructureDomain::Cableways: return {
        {L"TEXTURE_V_SCALE",'p',false},
        {L"WIDTH",'p',false},
        {L"VERTICAL_OFFSET",'f',false},
        {L"WIRES_MATERIAL",'a'},{L"ROPE_HALF_WIDTH_LIGHT",'p'},{L"ROPE_HALF_WIDTH_HEAVY",'p'},
        {L"MAX_ROUTE_LENGTH",'p'},{L"MIN_TERRAIN_CLEARANCE",'n'},
        {L"SAG_COEFFICIENT",'n'},{L"SAMPLE_DISTANCE",'p'}};
    case InfrastructureDomain::Airports: return {
        {L"SAMPLE_DISTANCE",'p',false},{L"VERTICAL_OFFSET",'f',false},
        {L"AIRPORT_KIND",'e'},{L"SURFACE_CLASS",'e'},{L"MAX_SPEED",'p'},{L"WIDTH",'p'},
        {L"MIN_LENGTH",'p'},{L"MIN_CURVE_RADIUS",'p'},{L"DEFAULT_CURVE_RADIUS",'p'},{L"MAX_CURVE_RADIUS",'p'},
        {L"MAX_SLOPE_COMPONENT",'n'},{L"MAX_CROSS_SLOPE_ANGLE",'n'},{L"EARTHWORK_SLOPE_ANGLE",'n'},
        {L"BASE_MATERIAL",'a'},
        {L"BASE_SIBERIA_MATERIAL",'a',false},{L"SURFACE_MATERIAL",'a',false},
        {L"OUTSIDE_MATERIAL",'a',false},
        {L"CENTERLINE_MATERIAL",'a',false},{L"THRESHOLD_MATERIAL",'a',false},{L"NUMBERS_MATERIAL",'a',false},
        {L"LIGHT_MODEL",'a',false},{L"LIGHT_MATERIAL",'a',false},
        {L"LIGHT_SIDE_OFFSET",'f',false},{L"LIGHT_HEIGHT",'f',false},{L"LIGHT_INTERVAL",'p',false},
        {L"SIDE_LIGHT_COLOR",'c',false},{L"SIDE_LIGHT_SIZE",'p',false},{L"SIDE_LIGHT_VERTICAL_OFFSET",'f',false},
        {L"END_LIGHT_COLOR",'c',false},{L"END_LIGHT_SIZE",'p',false},{L"END_LIGHT_VERTICAL_OFFSET",'f',false},
        {L"END_LIGHT_COUNT_PER_SIDE",'i',false},{L"END_LIGHT_SPACING",'p',false},
        {L"APPROACH_LENGTH",'p',false},{L"APPROACH_HALF_WIDTH",'p',false},
        {L"APPROACH_RISE",'n',false},{L"APPROACH_HEIGHT",'n',false},
        {L"MAX_EMPTY_WEIGHT_EXCLUSIVE",'p',false}};
    default: return {};
    }
}

bool ValidateExternalDomain(const DefinitionDraft& definition, std::vector<RegistryIssue>& issues) {
    const auto schema = ExternalSchema(definition.domain);
    static const std::unordered_set<std::wstring> general{
        L"INTERNAL_NAME",L"NAME",L"NAME_STR",L"ICON",L"CATEGORY",L"SUBCATEGORY",
        L"MAINTYPE",L"SUBTYPE",L"IS_NATIVE",L"DISABLED",L"RESEARCH_REQUIRED",L"YEAR_REQUIRED",
        L"COLLECTION_STR",L"COLLECTION_ICON",L"COST_BUILD_MODIFY",L"BLUEPRINT_TEXTURE",L"INSTANT_CONSTRUCTION"};
    static const std::unordered_set<std::wstring> phases{
        L"PHASE",L"COST_RESOURCE",L"AMOUNT_BASIS",L"SHOW",L"ACTIVE_FROM_YEAR",L"ACTIVE_BEFORE_YEAR"};
    std::unordered_set<std::wstring> seen;
    bool roadLayout{};
    for (const auto& directive : definition.directives) {
        const auto& token = directive.token;
        // ParseDefinition has already validated the complete road-layout block,
        // including per-lane singleton fields. Do not treat its repeated lane
        // fields as domain-level singleton directives.
        if (definition.domain == InfrastructureDomain::RoadTunnels ||
            definition.domain == InfrastructureDomain::FootTunnels) {
            if (token == L"ROAD_LAYOUT_START") { roadLayout = true; continue; }
            if (token == L"ROAD_LAYOUT_END") { roadLayout = false; continue; }
            if (roadLayout) continue;
        }
        if (phases.contains(token) || token == L"COST_BUILD_MODIFY") continue;
        const auto fail = [&](std::wstring reason) {
            Issue(issues, definition.file, directive.line, definition.internalName + L" -> $" + token + L" " + reason);
            return false;
        };
        if (!seen.insert(token).second) return fail(L"may occur once");
        if (general.contains(token) || token.starts_with(L"CATEGORY_") || token.starts_with(L"SUBCATEGORY_")) continue;
        const auto field = std::find_if(schema.begin(), schema.end(), [&](const ExternalField& item) { return item.token == token; });
        if (field == schema.end()) return fail(L"is not supported by this domain");
        if (field->kind == 'b') {
            const auto boolean = directive.arguments.size() == 1 ? ParseFloat(directive.arguments[0]) : std::nullopt;
            if (!boolean || (*boolean != 0.0f && *boolean != 1.0f))
                return fail(L"expects 0 or 1");
        } else if (field->kind == 'c') {
            if (directive.arguments.size() != 4) return fail(L"expects four finite RGBA components in [0,1]");
            for (const auto& argument : directive.arguments) {
                const auto value = ParseFloat(argument);
                if (!value || *value < 0 || *value > 1) return fail(L"expects four finite RGBA components in [0,1]");
            }
        } else {
            if (directive.arguments.size() != 1 || directive.arguments[0].empty()) return fail(L"expects one non-empty value");
            const auto& argument = directive.arguments[0];
            if (field->kind == 'a') {
                if (!IsBareFilename(argument)) return fail(L"expects a filename without directory components");
            } else if (field->kind == 'i') {
                const auto value = ParseInt(argument);
                if (!value || *value <= 0) return fail(L"expects a positive integer");
            } else if (field->kind == 'e') {
                const auto value = Upper(argument);
                const bool valid = token == L"TRANSPORT_FAMILY" ? (value == L"AGGREGATE" || value == L"BULK") :
                    token == L"PIPE_MEDIUM" ? (value == L"LIQUID" || value == L"STEAM") :
                    token == L"AIRPORT_KIND" ? (value == L"TAXIWAY" || value == L"RUNWAY") : (value == L"PAVED" || value == L"MUD");
                if (!valid) return fail(L"has an invalid enum value: " + argument);
            } else {
                const auto value = ParseFloat(argument);
                if (!value || (field->kind == 'p' && *value <= 0) || (field->kind == 'n' && *value < 0))
                    return fail(L"has an invalid finite numeric value: " + argument);
                if (token == L"CONNECTOR_ANGLE_LIMIT" && *value > 180) return fail(L"cannot exceed 180 degrees");
            }
        }
    }
    bool valid = true;
    for (const auto& field : schema) if (field.required) valid = RequireDirective(definition, field.token, issues) && valid;
    const auto string = [&](std::wstring_view token) { const auto* item=First(definition.directives,token); return item ? Upper(item->arguments[0]) : std::wstring{}; };
    const int expectedMain = (definition.domain == InfrastructureDomain::RoadTunnels ||
        definition.domain == InfrastructureDomain::FootTunnels) ? 20 :
        definition.domain == InfrastructureDomain::FactoryConnections ? 1 :
        definition.domain == InfrastructureDomain::Airports ? (string(L"AIRPORT_KIND")==L"RUNWAY" ? 1 : 0) : 10;
    if (definition.nativeMainType && *definition.nativeMainType != expectedMain &&
        !(definition.domain == InfrastructureDomain::IndustrialPipes && *definition.nativeMainType == 20)) {
        Issue(issues,definition.file,0,L"$MAINTYPE conflicts with this domain/form"); valid=false;
    }
    const auto value = [&](std::wstring_view token) { const auto* item = First(definition.directives, token); return item ? ParseFloat(item->arguments[0]).value_or(0) : 0; };
    if (seen.contains(L"MIN_CURVE_RADIUS") &&
        (value(L"MIN_CURVE_RADIUS") > value(L"DEFAULT_CURVE_RADIUS") || value(L"DEFAULT_CURVE_RADIUS") > value(L"MAX_CURVE_RADIUS"))) {
        Issue(issues, definition.file, 0, L"curve radii must satisfy minimum <= default <= maximum"); valid = false;
    }
    const auto ordered = [&](std::wstring_view lower, std::wstring_view upper) {
        if (seen.contains(std::wstring(lower)) && seen.contains(std::wstring(upper)) && value(lower) > value(upper)) {
            Issue(issues, definition.file, 0, L"$" + std::wstring(lower) + L" must not exceed $" + std::wstring(upper));
            valid = false;
        }
    };
    ordered(L"MINIMUM_RADIUS",L"INITIAL_CURVE_RADIUS");
    ordered(L"INITIAL_CURVE_RADIUS",L"MAXIMUM_SELECTABLE_RADIUS");
    ordered(L"MINIMUM_RADIUS",L"MAXIMUM_SELECTABLE_RADIUS");
    ordered(L"MIN_HEIGHT",L"MAX_END_HEIGHT");
    const auto requireGroup = [&](std::initializer_list<std::wstring_view> tokens) {
        const bool any = std::any_of(tokens.begin(), tokens.end(), [&](auto token) { return seen.contains(std::wstring(token)); });
        if (any) for (auto token : tokens) valid = RequireDirective(definition, token, issues) && valid;
    };
    requireGroup({L"LIGHT_MODEL",L"LIGHT_MATERIAL",L"LIGHT_SIDE_OFFSET",L"LIGHT_HEIGHT"});
    requireGroup({L"SIDE_LIGHT_COLOR",L"SIDE_LIGHT_SIZE",L"SIDE_LIGHT_VERTICAL_OFFSET"});
    requireGroup({L"END_LIGHT_COLOR",L"END_LIGHT_SIZE",L"END_LIGHT_VERTICAL_OFFSET"});
    requireGroup({L"APPROACH_LENGTH",L"APPROACH_HALF_WIDTH",L"APPROACH_RISE",L"APPROACH_HEIGHT"});
    requireGroup({L"SECONDARY_MODEL",L"SECONDARY_MATERIAL"});
    requireGroup({L"PILLAR_MODEL",L"PILLAR_MATERIAL"});
    requireGroup({L"PORTAL_MODEL",L"PORTAL_MATERIAL"});
    const auto require = [&](std::initializer_list<std::wstring_view> tokens) {
        for (auto token : tokens) valid=RequireDirective(definition,token,issues)&&valid;
    };
    const auto reject = [&](std::initializer_list<std::wstring_view> tokens) {
        for (auto token : tokens) if (seen.contains(std::wstring(token))) {
            Issue(issues,definition.file,First(definition.directives,token)->line,
                L"$"+std::wstring(token)+L" is incompatible with this form"); valid=false;
        }
    };
    if (definition.domain == InfrastructureDomain::IndustrialPipes) {
        if (definition.nativeMainType.value_or(definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos ? 20 : 10)==20) {
            require({L"PORTAL_MODEL",L"PORTAL_MATERIAL",L"UNDERGROUND_OFFSET",L"PORTAL_MAX_DEPTH"});
            reject({L"SECONDARY_MODEL",L"SECONDARY_MATERIAL",L"PILLAR_MODEL",L"PILLAR_MATERIAL",L"PILLAR_INTERVAL_COUNT",L"PILLAR_STACK_LIMIT",
                L"PILLAR_DISTANCE",L"PILLAR_SPACING",L"PILLAR_END_CLEARANCE",L"DECK_VERTICAL_OFFSET",L"MESH_WIDTH_FACTOR",
                L"MAX_END_HEIGHT",L"MIN_HEIGHT",L"OVER_BUILDINGS_ALLOWED"});
        } else {
            require({L"SECONDARY_MODEL",L"SECONDARY_MATERIAL",L"PILLAR_MODEL",L"PILLAR_MATERIAL",L"PILLAR_INTERVAL_COUNT",L"PILLAR_STACK_LIMIT"});
            reject({L"PORTAL_MODEL",L"PORTAL_MATERIAL",L"UNDERGROUND_OFFSET",L"PORTAL_MAX_DEPTH"});
        }
    }
    if (definition.domain == InfrastructureDomain::Airports) {
        if (string(L"SURFACE_CLASS")==L"PAVED") require({L"SURFACE_MATERIAL"});
        if (string(L"AIRPORT_KIND")==L"TAXIWAY") reject({L"APPROACH_LENGTH",L"APPROACH_HALF_WIDTH",L"APPROACH_RISE",L"APPROACH_HEIGHT",L"MAX_EMPTY_WEIGHT_EXCLUSIVE"});
    }
    if (definition.domain == InfrastructureDomain::RoadTunnels)
        reject({L"TUNNEL_UNDERGROUND_END_DEPTH"});
    return valid;
}

bool BuildExternalDomain(DefinitionDraft& definition, std::vector<RegistryIssue>& issues) {
    const auto f = [&](std::wstring_view token) { return FloatValue(definition, token).value_or(0); };
    const auto i = [&](std::wstring_view token) -> std::optional<std::uint32_t> {
        const auto* item = First(definition.directives, token);
        return item ? std::optional<std::uint32_t>(static_cast<std::uint32_t>(*ParseInt(item->arguments[0]))) : std::nullopt;
    };
    const auto curve = [&] { return NetworkCurveLimits{f(L"MIN_CURVE_RADIUS"),f(L"DEFAULT_CURVE_RADIUS"),f(L"MAX_CURVE_RADIUS")}; };
    switch (definition.domain) {
    case InfrastructureDomain::RoadTunnels:
    case InfrastructureDomain::FootTunnels: {
        RoadTunnelDefinitionData data;
        const bool foot = definition.domain == InfrastructureDomain::FootTunnels;
        data.textureVScale=FloatValue(definition,L"TEXTURE_V_SCALE").value_or(foot ? 0.1f : 0.05f);
        data.tubeTextureUScale=FloatValue(definition,L"TUBE_TEXTURE_U_SCALE").value_or(foot ? 0.25f : 0.3f);
        data.maximumDrivingSpeedKmh=f(L"MAX_DRIVING_SPEED"); data.walkingSpeedPercent=f(L"MAX_WALKING_SPEED");
        data.tubeWidthMeters=FloatValue(definition,L"TUNNEL_TUBE_WIDTH").value_or(foot ? 3.0f : 9.0f);
        data.tubeHeightMeters=FloatValue(definition,L"TUNNEL_TUBE_HEIGHT").value_or(foot ? 2.5f : 4.0f);
        data.maximumEndpointGradePercent=FloatValue(definition,L"TUNNEL_MAXIMUM_GRADE").value_or(foot ? 25.82f : 19.35f);
        data.maximumEndDepthMeters=FloatValue(definition,L"TUNNEL_MAXIMUM_END_DEPTH").value_or(40.0f);
        if (foot) data.undergroundEndDepthMeters=FloatValue(definition,L"TUNNEL_UNDERGROUND_END_DEPTH").value_or(1.5f);
        // SOVIET64 296644a9: preview 1404FCAF0, tunnel rules 6142-6188 /
        // 10132-10170; geometry 140552090, bottom offsets 5935-5947.
        data.minimumChordLengthMeters=FloatValue(definition,L"TUNNEL_MINIMUM_CHORD_LENGTH").value_or(foot ? 32.0f : 80.0f);
        data.minimumCoverMeters=FloatValue(definition,L"TUNNEL_MINIMUM_COVER").value_or(foot ? 2.0f : 3.0f);
        data.approachLengthMeters=FloatValue(definition,L"TUNNEL_APPROACH_LENGTH").value_or(foot ? 15.0f : 35.0f);
        data.portalTerrainThresholdMeters=FloatValue(definition,L"PORTAL_TERRAIN_THRESHOLD").value_or(1.5f);
        data.bottomOffsetMeters=FloatValue(definition,L"TUNNEL_BOTTOM_OFFSET").value_or(foot ? 0.0f : -0.1f);
        data.minimumChordLengthOneUndergroundEndMeters=FloatValue(definition,L"TUNNEL_MINIMUM_CHORD_ONE_UNDERGROUND_END");
        data.minimumChordLengthBothUndergroundEndsMeters=FloatValue(definition,L"TUNNEL_MINIMUM_CHORD_BOTH_UNDERGROUND_ENDS");
        if (foot) {
            if (!data.minimumChordLengthOneUndergroundEndMeters) data.minimumChordLengthOneUndergroundEndMeters=21.0f;
            if (!data.minimumChordLengthBothUndergroundEndsMeters) data.minimumChordLengthBothUndergroundEndsMeters=10.0f;
        }
        data.placement.maximumSlopeComponent=FloatValue(definition,L"MAX_SLOPE_COMPONENT");
        data.placement.maximumSampleTurnAngle=FloatValue(definition,L"MAX_SAMPLE_TURN_ANGLE");
        data.placement.minimumCurveRadiusMeters=FloatValue(definition,L"MINIMUM_RADIUS");
        data.placement.defaultCurveRadiusMeters=FloatValue(definition,L"INITIAL_CURVE_RADIUS");
        data.placement.maximumCurveRadiusMeters=FloatValue(definition,L"MAXIMUM_SELECTABLE_RADIUS");
        data.placement.placementClearanceMeters=FloatValue(definition,L"PLACEMENT_CLEARANCE");
        definition.domainData=data; break;
    }
    case InfrastructureDomain::FactoryConnections: {
        FactoryConnectionDefinitionData data;
        data.widthMeters=FloatValue(definition,L"WIDTH").value_or(data.widthMeters);
        data.maximumCrossSlopeAngleRadians=FloatValue(definition,L"MAX_CROSS_SLOPE_ANGLE").value_or(data.maximumCrossSlopeAngleRadians);
        data.verticalOffsetMeters=FloatValue(definition,L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.sampleDistanceMeters=f(L"SAMPLE_DISTANCE"); data.placementClearanceMeters=f(L"PLACEMENT_CLEARANCE");
        data.maximumSlopeComponent=f(L"MAX_SLOPE_COMPONENT"); data.curve=curve();
        data.maximumSamples=*i(L"MAX_SAMPLES"); data.forkliftMaximumSamples=*i(L"FORKLIFT_MAX_SAMPLES"); definition.domainData=data; break;
    }
    case InfrastructureDomain::Conveyors: {
        ConveyorDefinitionData data;
        if (!ResolveConfiguredCurve(definition,data.curve,issues)) return false;
        data.verticalOffsetMeters=FloatValue(definition,L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.transportFamily=StringValue(definition,L"TRANSPORT_FAMILY")==L"BULK" ? ConveyorTransportFamily::Bulk : ConveyorTransportFamily::Aggregate;
        data.pillarVerticalOffsetMeters=f(L"PILLAR_VERTICAL_OFFSET"); data.pillarFootprintFactor=f(L"PILLAR_FOOTPRINT_FACTOR");
        data.pillarEndClearanceMeters=f(L"PILLAR_END_CLEARANCE"); data.sampleDistanceMeters=f(L"SAMPLE_DISTANCE");
        data.maximumSamples=*i(L"MAX_SAMPLES"); data.placementClearanceMeters=f(L"PLACEMENT_CLEARANCE");
        data.connectorAngleLimitDegrees=f(L"CONNECTOR_ANGLE_LIMIT"); data.cargoVerticalOffsetMeters=f(L"CARGO_VERTICAL_OFFSET");
        data.cargoVisualScale=f(L"CARGO_VISUAL_SCALE"); definition.domainData=data; break;
    }
    case InfrastructureDomain::IndustrialPipes: {
        IndustrialPipeDefinitionData data;
        data.verticalOffsetMeters=FloatValue(definition,L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.medium=StringValue(definition,L"PIPE_MEDIUM")==L"STEAM" ? IndustrialPipeMedium::Steam : IndustrialPipeMedium::Liquid;
        data.underground=definition.nativeMainType.value_or(definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos ? 20 : 10)==20;
        data.sampleDistanceMeters=f(L"SAMPLE_DISTANCE"); data.placementClearanceMeters=f(L"PLACEMENT_CLEARANCE");
        data.maximumRunLengthMeters=f(L"MAX_RUN_LENGTH"); data.curve=curve();
        data.pressureResearchMultiplier=FloatValue(definition,L"PRESSURE_RESEARCH_MULTIPLIER");
        data.pillarIntervalCount=i(L"PILLAR_INTERVAL_COUNT"); data.pillarStackLimit=i(L"PILLAR_STACK_LIMIT");
        data.undergroundOffsetMeters=FloatValue(definition,L"UNDERGROUND_OFFSET"); data.portalMaximumDepthMeters=FloatValue(definition,L"PORTAL_MAX_DEPTH");
        definition.domainData=data; break;
    }
    case InfrastructureDomain::Cableways: {
        CablewayDefinitionData data;
        data.textureVScale=FloatValue(definition,L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.groundStripWidthMeters=FloatValue(definition,L"WIDTH").value_or(data.groundStripWidthMeters);
        data.verticalOffsetMeters=FloatValue(definition,L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.ropeHalfWidthLightMeters=f(L"ROPE_HALF_WIDTH_LIGHT"); data.ropeHalfWidthHeavyMeters=f(L"ROPE_HALF_WIDTH_HEAVY");
        data.maximumRouteLengthMeters=f(L"MAX_ROUTE_LENGTH"); data.minimumTerrainClearanceMeters=f(L"MIN_TERRAIN_CLEARANCE");
        data.sagCoefficient=f(L"SAG_COEFFICIENT"); data.sampleDistanceMeters=f(L"SAMPLE_DISTANCE"); definition.domainData=data; break;
    }
    case InfrastructureDomain::Airports: {
        AirportDefinitionData data;
        data.sampleDistanceMeters=FloatValue(definition,L"SAMPLE_DISTANCE").value_or(data.sampleDistanceMeters);
        data.verticalOffsetMeters=FloatValue(definition,L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.kind=StringValue(definition,L"AIRPORT_KIND")==L"RUNWAY" ? AirportKind::Runway : AirportKind::Taxiway;
        data.surfaceClass=StringValue(definition,L"SURFACE_CLASS")==L"MUD" ? AirportSurfaceClass::Mud : AirportSurfaceClass::Paved;
        data.maximumSpeedKmh=f(L"MAX_SPEED"); data.widthMeters=f(L"WIDTH"); data.minimumLengthMeters=f(L"MIN_LENGTH"); data.curve=curve();
        data.maximumSlopeComponent=f(L"MAX_SLOPE_COMPONENT"); data.maximumCrossSlopeAngleRadians=f(L"MAX_CROSS_SLOPE_ANGLE");
        data.earthworkSlopeAngleRadians=f(L"EARTHWORK_SLOPE_ANGLE");
        data.lightSideOffsetMeters=FloatValue(definition,L"LIGHT_SIDE_OFFSET"); data.lightHeightMeters=FloatValue(definition,L"LIGHT_HEIGHT");
        data.lightIntervalMeters=FloatValue(definition,L"LIGHT_INTERVAL");
        const auto light = [&](std::wstring prefix) -> std::optional<AirportLightData> {
            const auto* color=First(definition.directives,prefix+L"_COLOR"); if (!color) return {};
            AirportLightData result; for (std::size_t n=0;n<4;++n) result.color[n]=*ParseFloat(color->arguments[n]);
            result.size=f(prefix+L"_SIZE"); result.verticalOffsetMeters=f(prefix+L"_VERTICAL_OFFSET"); return result;
        };
        data.sideLight=light(L"SIDE_LIGHT"); data.endLight=light(L"END_LIGHT");
        data.endLightCountPerSide=i(L"END_LIGHT_COUNT_PER_SIDE").value_or(data.endLightCountPerSide);
        data.endLightSpacingMeters=FloatValue(definition,L"END_LIGHT_SPACING").value_or(data.endLightSpacingMeters);
        data.approachLengthMeters=FloatValue(definition,L"APPROACH_LENGTH"); data.approachHalfWidthMeters=FloatValue(definition,L"APPROACH_HALF_WIDTH");
        data.approachRiseMeters=FloatValue(definition,L"APPROACH_RISE"); data.approachHeightMeters=FloatValue(definition,L"APPROACH_HEIGHT");
        data.maximumEmptyWeightExclusive=FloatValue(definition,L"MAX_EMPTY_WEIGHT_EXCLUSIVE"); definition.domainData=data; break;
    }
    default: return false;
    }
    return true;
}
