// Implemented in infrastructure_registry.cpp so parser drafts and lowering
// helpers stay private. This is a launcher adapter, not a game service/API.
namespace wo_infrastructure::registry {

std::string OfflineUtf8(const std::wstring& value) { return ToUtf8(value); }

static InfrastructureDefinition ReadLinearPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader,
    InfrastructureDomain domain, const std::string& label) {
    std::vector<RegistryIssue> issues;
    auto parsed = ParseDirectiveFile(fs::absolute(inputFile), issues);
    if (parsed && !logicalFile.empty()) {
        // Unsaved text can live in a cache. Asset and domain resolution still
        // use the checked logical source definition, without writing there.
        const auto logical = fs::absolute(logicalFile).lexically_normal();
        const auto relative = logical.lexically_relative(paths.configRoot.lexically_normal());
        if (relative.empty() || relative.is_absolute() || *relative.begin() == L".." ||
            DomainFromRelative(relative) != domain)
            throw std::runtime_error(label + " source definition must belong to its config/infrastructure domain.");
        parsed->path = logical;
    }
    DefinitionDraft draft;
    const auto fail = [&](const std::string& message) {
        std::string error = message;
        for (const auto& issue : issues) if (issue.severity == RegistryIssueSeverity::Error)
            error += "\nLine " + std::to_string(issue.line) + ": " + ToUtf8(issue.message);
        throw std::runtime_error(error);
    };
    if (!parsed || !LowerCatalogueDefinition(*parsed, draft, paths, catalogue, issues) ||
        !ParseDefinition(*parsed, paths, draft, issues)) fail(label + " definition parsing failed.");
    if (draft.domain != domain || !draft.domainData ||
        (domain == InfrastructureDomain::Roads && !std::holds_alternative<RoadDefinitionData>(*draft.domainData)) ||
        (domain == InfrastructureDomain::RoadBridges && !std::holds_alternative<RoadBridgeDefinitionData>(*draft.domainData)) ||
        (domain == InfrastructureDomain::Footpaths && !std::holds_alternative<FootpathDefinitionData>(*draft.domainData)))
        fail("This preview requires a flat " + label + " definition.");
    std::vector<LoadedAsset> assets;
    std::wstring loadError;
    InfrastructureIcon icon;
    if ((domain == InfrastructureDomain::RoadBridges || domain == InfrastructureDomain::Footpaths) && !logicalFile.empty() &&
        fs::absolute(inputFile).lexically_normal() != fs::absolute(logicalFile).lexically_normal())
        draft.previewAssetDirectory = fs::absolute(inputFile).parent_path();
    if (!LoadAssets(draft, paths, assets, issues)) fail(label + " asset loading failed.");
    if (!loader.loadDefinition ||
        !loader.loadDefinition(loader.context, draft.internalName, assets, loadError))
        throw std::runtime_error(label + " asset descriptor binding failed: " + ToUtf8(loadError));
    if (!PrepareBlueprintBindings(draft, assets, false, issues) ||
        !BindIcon(draft, assets, icon, false, issues) ||
        !BindDomainAssets(draft, assets, false, issues) ||
        !BindRoadLines(draft, profiles, issues) ||
        !FinishDefinitionBinding(draft, assets, false, issues)) fail(label + " asset binding failed.");
    for (const auto& issue : issues)
        if (issue.severity == RegistryIssueSeverity::Error) fail(label + " definition rejected.");
    InfrastructureDefinition definition;
    definition.domain = draft.domain;
    definition.internalName = draft.internalName;
    if (domain == InfrastructureDomain::RoadBridges) {
        definition.definitionFile = parsed->path;
        definition.definitionDirectory = parsed->path.parent_path();
        definition.isNative = draft.isNative;
        definition.identity = {0, draft.nativeMainType.value_or(0), draft.nativeSubType.value_or(0)};
        auto& structure = definition.structure;
        structure.pillarDistanceMeters = FloatValue(draft, L"PILLAR_DISTANCE");
        structure.pillarSpacingMeters = FloatValue(draft, L"PILLAR_SPACING");
        structure.pillarEndClearanceMeters = FloatValue(draft, L"PILLAR_END_CLEARANCE");
        structure.deckVerticalOffsetMeters = FloatValue(draft, L"DECK_VERTICAL_OFFSET");
        structure.meshWidthFactor = FloatValue(draft, L"MESH_WIDTH_FACTOR");
        structure.maximumEndHeightMeters = FloatValue(draft, L"MAX_END_HEIGHT").value_or(35.0f);
        structure.minHeight = FloatValue(draft, L"MIN_HEIGHT").value_or(0.0f);
        structure.overBuildingsAllowed = FloatValue(draft, L"OVER_BUILDINGS_ALLOWED").value_or(0.0f) != 0;
        if (structure.minHeight > structure.maximumEndHeightMeters)
            fail("Bridge minimum height exceeds its maximum height.");
    }
    definition.domainData = std::move(*draft.domainData);
    definition.directives = std::move(parsed->directives);
    return definition;
}

InfrastructureDefinition ReadRoadPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader) {
    const auto source = fs::absolute(logicalFile.empty() ? inputFile : logicalFile).lexically_normal();
    const bool footpath = DomainFromRelative(source.lexically_relative(paths.configRoot.lexically_normal())) == InfrastructureDomain::Footpaths;
    return ReadLinearPreviewDefinition(paths, inputFile, source, catalogue, profiles, loader,
        footpath ? InfrastructureDomain::Footpaths : InfrastructureDomain::Roads, footpath ? "Footpath" : "Road");
}

InfrastructureDefinition ReadFootpathPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const CatalogueAssetRegistry& catalogue, const InfrastructureRegistry& profiles,
    const RegistryNativeAssetLoader& loader) {
    return ReadLinearPreviewDefinition(paths, inputFile, inputFile, catalogue, profiles,
        loader, InfrastructureDomain::Footpaths, "Footpath");
}

static InfrastructureDefinition ReadRailPreviewDefinitionImpl(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry* profiles, const RailClassDefinition* classOverride,
    const RegistryNativeAssetLoader& loader) {
    std::vector<RegistryIssue> issues;
    auto parsed = ParseDirectiveFile(fs::absolute(inputFile), issues);
    const auto logical = fs::absolute(logicalFile.empty() ? inputFile : logicalFile).lexically_normal();
    const auto relative = logical.lexically_relative(paths.configRoot.lexically_normal());
    const auto domain = DomainFromRelative(relative);
    if (relative.empty() || relative.is_absolute() || *relative.begin() == L".." ||
        (domain != InfrastructureDomain::Rails && domain != InfrastructureDomain::RailBridges))
        throw std::runtime_error("Rail source definition must belong to config/infrastructure/rails or rail_bridges.");
    if (parsed) parsed->path = logical;
    DefinitionDraft draft;
    const auto fail = [&](const char* message) {
        std::string error = message;
        for (const auto& issue : issues) if (issue.severity == RegistryIssueSeverity::Error)
            error += "\nLine " + std::to_string(issue.line) + ": " + ToUtf8(issue.message);
        throw std::runtime_error(error);
    };
    if (!parsed || !LowerCatalogueDefinition(*parsed, draft, paths, catalogue, issues) ||
        !ParseDefinition(*parsed, paths, draft, issues)) fail("Rail definition parsing failed.");
    if (!draft.domainData) fail("Rail definition has no domain data.");
    const auto* railClass = classOverride ? classOverride : profiles->FindRailClass(draft.railClassName);
    if (!railClass) throw std::runtime_error("Rail class unavailable: " + ToUtf8(draft.railClassName));
    if (auto* rail = std::get_if<RailDefinitionData>(&*draft.domainData)) rail->railClass = railClass;
    else if (auto* bridge = std::get_if<RailBridgeDefinitionData>(&*draft.domainData)) {
        bridge->railClass = railClass;
        bridge->allowSplitAndMerge = railClass->allowSplitAndMerge;
        if (railClass->minBridgeHeight > 0) bridge->minHeight = railClass->minBridgeHeight;
    } else fail("This preview requires a rail or rail bridge definition.");
    draft.phases.insert(draft.phases.end(), railClass->catalogueConstruction.begin(), railClass->catalogueConstruction.end());
    // A class change can leave its construction recipe incomplete while the user
    // edits the draft. Geometry does not consume that recipe: keep rendering the
    // current class and staged models instead of leaving the previous scene on
    // screen. The registry build used for Save/cost validation still checks the
    // required phases; this preview adapter neither fills nor rewrites them.
    std::vector<LoadedAsset> assets;
    std::wstring loadError;
    InfrastructureIcon icon;
    // Keep logical identity/domain resolution while loading detached draft assets
    // from the immutable preview directory, as the road/footpath adapter does.
    if (fs::absolute(inputFile).lexically_normal() != logical)
        draft.previewAssetDirectory = fs::absolute(inputFile).parent_path();
    if (!LoadAssets(draft, paths, assets, issues)) fail("Rail asset loading failed.");
    if (!loader.loadDefinition || !loader.loadDefinition(loader.context, draft.internalName, assets, loadError))
        throw std::runtime_error("Rail asset descriptor binding failed: " + ToUtf8(loadError));
    if (!PrepareBlueprintBindings(draft, assets, false, issues) ||
        !BindIcon(draft, assets, icon, false, issues) ||
        !BindDomainAssets(draft, assets, false, issues) ||
        !FinishDefinitionBinding(draft, assets, false, issues)) fail("Rail asset binding failed.");
    for (const auto& issue : issues)
        if (issue.severity == RegistryIssueSeverity::Error) fail("Rail definition rejected.");
    InfrastructureDefinition definition;
    definition.domain = draft.domain;
    definition.internalName = draft.internalName;
    definition.definitionFile = logical;
    definition.isNative = draft.isNative;
    definition.identity = {1, draft.nativeMainType.value_or(0), draft.nativeSubType.value_or(0)};
    definition.definitionDirectory = logical.parent_path();
    definition.structure.pillarDistanceMeters = FloatValue(draft, L"PILLAR_DISTANCE");
    definition.structure.pillarSpacingMeters = FloatValue(draft, L"PILLAR_SPACING");
    definition.structure.pillarEndClearanceMeters = FloatValue(draft, L"PILLAR_END_CLEARANCE");
    definition.structure.deckVerticalOffsetMeters = FloatValue(draft, L"DECK_VERTICAL_OFFSET");
    definition.structure.meshWidthFactor = FloatValue(draft, L"MESH_WIDTH_FACTOR");
    definition.structure.maximumEndHeightMeters = FloatValue(draft, L"MAX_END_HEIGHT").value_or(35.0f);
    definition.structure.minHeight = FloatValue(draft, L"MIN_HEIGHT").value_or(railClass->minBridgeHeight);
    definition.structure.overBuildingsAllowed = FloatValue(draft, L"OVER_BUILDINGS_ALLOWED").value_or(railClass->bridgeCanCrossBuildings ? 1.0f : 0.0f) != 0;
    if (definition.structure.minHeight > definition.structure.maximumEndHeightMeters)
        throw std::runtime_error("Rail structure minimum height exceeds its maximum height.");
    definition.domainData = std::move(*draft.domainData);
    definition.directives = std::move(parsed->directives);
    return definition;
}

InfrastructureDefinition ReadRailPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader) {
    return ReadRailPreviewDefinitionImpl(paths, inputFile, logicalFile, catalogue, &profiles, nullptr, loader);
}

RailClassDefinition ReadRailClassPreviewProfile(const fs::path& profileFile, std::wstring_view classId) {
    std::vector<RailClassDefinition> profiles;
    std::vector<RegistryIssue> issues;
    LoadRailClasses(profileFile, profiles, issues);
    const auto id = Upper(std::wstring(classId));
    for (auto& profile : profiles) if (profile.internalName == id) return std::move(profile);
    std::string message = "Rail class draft unavailable: " + ToUtf8(id);
    for (const auto& issue : issues) if (issue.severity == RegistryIssueSeverity::Error)
        message += "\nLine " + std::to_string(issue.line) + ": " + ToUtf8(issue.message);
    throw std::runtime_error(message);
}

void BindRailClassPreviewProfile(RailClassDefinition& profile, const RegistryBuildPaths& paths,
    const CatalogueAssetRegistry& catalogue, const RegistryNativeAssetLoader& loader) {
    std::vector<RegistryIssue> issues;
    std::size_t loaded{};
    if (BindCatalogueRailClass(profile, paths, catalogue, &loader, issues, loaded, true)) return;
    std::string message = "Rail class draft asset binding failed.";
    for (const auto& issue : issues) message += "\n" + ToUtf8(issue.message);
    throw std::runtime_error(message);
}

InfrastructureDefinition ReadRailClassPreviewStructure(const RegistryBuildPaths& paths,
    const fs::path& file, const CatalogueAssetRegistry& catalogue,
    const RailClassDefinition& profile, const RegistryNativeAssetLoader& loader) {
    return ReadRailPreviewDefinitionImpl(paths, file, file, catalogue, nullptr, &profile, loader);
}

InfrastructureDefinition ReadBridgePreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader) {
    const auto logical = fs::absolute(logicalFile.empty() ? inputFile : logicalFile).lexically_normal();
    const auto relative = logical.lexically_relative(paths.configRoot.lexically_normal());
    if (relative.empty() || relative.is_absolute() || *relative.begin() == L"..")
        throw std::runtime_error("Bridge source definition must belong to config/infrastructure.");
    const auto domain = DomainFromRelative(relative);
    if (domain == InfrastructureDomain::RailBridges)
        return ReadRailPreviewDefinition(paths, inputFile, logical, catalogue, profiles, loader);
    if (domain != InfrastructureDomain::RoadBridges)
        throw std::runtime_error("Bridge source definition must belong to road_bridges or rail_bridges.");
    return ReadLinearPreviewDefinition(paths, inputFile, logical, catalogue, profiles,
        loader, InfrastructureDomain::RoadBridges, "Road bridge");
}

} // namespace wo_infrastructure::registry
