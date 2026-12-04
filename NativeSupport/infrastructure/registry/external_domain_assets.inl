bool BindExternalAssets(DefinitionDraft& definition, std::vector<LoadedAsset>& assets,
    bool requireNative, std::vector<RegistryIssue>& issues) {
    bool valid = true;
    const auto bind = [&](std::wstring_view role, auto*& destination) {
        valid = BindOptionalNative(definition, assets, role, destination, requireNative, issues) && valid;
    };
    std::visit([&](auto& data) {
        using T = std::decay_t<decltype(data)>;
        if constexpr (std::is_same_v<T,RoadTunnelDefinitionData>) {
            bind(L"ENTRANCE_MODEL",data.entrance); bind(L"TUNNEL_MATERIAL",data.tube); bind(L"TUNNEL_BLUEPRINT_MATERIAL",data.tubeBlueprint);
            valid = BindOptionalMaterialVariants(definition, assets, L"FOUNDATION_TEXTURE",
                data.surfaces.foundation, requireNative, issues) && valid;
            valid = BindLayout(definition, assets, data.layout, data.surfaces, requireNative, issues,
                &data.repeatedObjects) && valid;
        } else if constexpr (std::is_same_v<T,FactoryConnectionDefinitionData>) {
            bind(L"FOUNDATION_MATERIAL",data.foundation); bind(L"GRAVEL_MATERIAL",data.gravel); bind(L"SURFACE_MATERIAL",data.surface);
            bind(L"EDGE_MATERIAL",data.edges); bind(L"ARROWS_MATERIAL",data.arrows); bind(L"ARROWS_FORWARD_MATERIAL",data.arrowsForward);
            bind(L"ARROWS_REVERSE_MATERIAL",data.arrowsReverse); bind(L"EDGE_BLUEPRINT_MATERIAL",data.edgesBlueprint);
            bind(L"SURFACE_BLUEPRINT_MATERIAL",data.surfaceBlueprint); bind(L"ARROWS_BLUEPRINT_MATERIAL",data.arrowsBlueprint);
        } else if constexpr (std::is_same_v<T,ConveyorDefinitionData>) {
            bind(L"PRIMARY_MODEL",data.primary); bind(L"SECONDARY_MODEL",data.secondary); bind(L"PILLAR_MODEL",data.pillar);
        } else if constexpr (std::is_same_v<T,IndustrialPipeDefinitionData>) {
            bind(L"PRIMARY_MODEL",data.primary); bind(L"SECONDARY_MODEL",data.secondary); bind(L"PILLAR_MODEL",data.pillar); bind(L"PORTAL_MODEL",data.portal);
        } else if constexpr (std::is_same_v<T,CablewayDefinitionData>) {
            bind(L"WIRES_MATERIAL",data.wires);
        } else if constexpr (std::is_same_v<T,AirportDefinitionData>) {
            MaterialVariants base, surface;
            valid = BindRequiredMaterialVariants(definition, assets, L"BASE_MATERIAL",
                base, requireNative, issues) && valid;
            valid = BindOptionalMaterialVariants(definition, assets, L"SURFACE_MATERIAL",
                surface, requireNative, issues) && valid;
            data.base = base.normal;
            data.baseBlueprint = base.blueprint;
            data.surface = surface.normal;
            data.surfaceBlueprint = surface.blueprint;
            bind(L"BASE_SIBERIA_MATERIAL",data.baseSiberia); bind(L"OUTSIDE_MATERIAL",data.outside);
            // Keep selected catalogue variants when no definition override exists.
            // BLUEPRINT_TEXTURE is applied by Prepare/FinishDefinitionBinding.
            bind(L"CENTERLINE_MATERIAL",data.centerline); bind(L"THRESHOLD_MATERIAL",data.threshold); bind(L"NUMBERS_MATERIAL",data.numbers); bind(L"LIGHT_MODEL",data.light);
        }
    },*definition.domainData);
    return valid;
}
