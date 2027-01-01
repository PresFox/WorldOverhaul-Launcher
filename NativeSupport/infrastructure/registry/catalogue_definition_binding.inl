// Included after the ordinary typed parser/binders. Catalogue selectors are
// lowered to that same schema, while their resources remain prebound and never
// enter the definition-directory filename search.
const LoadedAsset* CatalogueDescriptor(const CatalogueAssetEra& era,
    const std::wstring_view role, const AssetKind kind) {
    const auto found = std::find_if(era.assets.begin(), era.assets.end(), [&](const LoadedAsset& asset) {
        return asset.role == role && (asset.kind == kind ||
            (kind == AssetKind::Material && asset.kind == AssetKind::Texture && !asset.retainTextureObject));
    });
    return found == era.assets.end() ? nullptr : &*found;
}

std::optional<float> CatalogueNumber(const CatalogueJson& object, const std::wstring_view key) {
    const auto* value = object.Find(key);
    if (!value || value->kind != CatalogueJson::Kind::Number || !std::isfinite(value->number) ||
        std::abs(value->number) > (std::numeric_limits<float>::max)()) return std::nullopt;
    return static_cast<float>(value->number);
}

std::wstring CatalogueString(const CatalogueJson& object, const std::wstring_view key) {
    const auto* value = object.Find(key);
    return value && value->kind == CatalogueJson::Kind::String ? value->text : std::wstring{};
}

CatalogueAssetReference CatalogueReference(const CatalogueAssetRecord& record,
    std::wstring role, std::wstring appearance = {}) {
    return {record.family, record.identifier, std::move(appearance), std::move(role), record.eraEnabled, {}, record.selectedEra};
}

// Binding owns fallback diagnostics and retains the actual selected identity.
// Never alias exact registry Find results or follow another fallback recursively.
bool SelectCatalogueAsset(const CatalogueAssetRegistry& catalogue,
    std::wstring_view family, std::wstring_view identifier, std::wstring_view appearance,
    std::wstring_view category, const fs::path& file, std::size_t line,
    const std::wstring& context, std::vector<RegistryIssue>& issues,
    const CatalogueAssetRecord*& record, const CatalogueAssetEra*& era) {
    const auto attempt = [&](std::wstring_view selected, std::wstring& reason) {
        record = catalogue.Find(family, selected);
        era = record ? record->ResolveAppearance(appearance) : nullptr;
        if (!era) {
            reason = catalogue.UnavailableReason(family, selected, appearance);
            if (reason.empty()) reason = L"missing or unusable entry/appearance";
            return false;
        }
        if (!category.empty() && NormalizeCatalogueKey(record->category) != NormalizeCatalogueKey(category)) {
            reason = L"incompatible category " + record->category + L"; expected " + std::wstring(category);
            return false;
        }
        return true;
    };
    std::wstring reason;
    if (attempt(identifier, reason)) return true;
    const auto fallback = catalogue.FallbackIdentifier(family);
    const auto chain = context + L" -> " + std::wstring(family) + L"/" + std::wstring(identifier) +
        (appearance.empty() ? L"" : L"/appearance/" + std::wstring(appearance)) + L" -> " + reason;
    std::wstring fallbackReason;
    if (fallback != L"none" && NormalizeCatalogueKey(identifier) != fallback && attempt(fallback, fallbackReason)) {
        issues.push_back({file, line, chain + L"; using fallback " + record->identifier,
            RegistryIssueSeverity::Warning});
        return true;
    }
    if (fallbackReason.empty()) fallbackReason = fallback == L"none" ? L"no replacement configured" :
        L"already tried this entry; no recursive fallback";
    issues.push_back({file, line, chain + L"; fallback=" + std::wstring(fallback) +
        L" -> " + fallbackReason + L"; dependent definition/class rejected", RegistryIssueSeverity::Warning});
    record = nullptr;
    era = nullptr;
    return false;
}

// Copy each selected logical use exactly once. Resource descriptors are shared,
// but construction sequences are not merged by phase name or scaled by geometry.
bool AppendCatalogueConstruction(const CatalogueAssetRecord& record, const CatalogueAssetEra& era,
    const std::wstring& role, std::vector<ConstructionPhase>& destination, std::wstring& error,
    const bool fullRecipe = false) {
    if (!record.eraEnabled && !fullRecipe) return true;
    if (fullRecipe && era.construction.empty()) {
        error = record.family + L"/" + record.identifier + L" -> full construction recipe is empty";
        return false;
    }
    auto phases = era.construction;
    for (auto& phase : phases) {
        phase.amountBasis = phase.amountBasis.empty() ? L"SEGMENT_LENGTH" : Upper(phase.amountBasis);
        if (phase.amountBasis != L"SEGMENT_LENGTH" || phase.phaseToken.empty() ||
            phase.resources.empty() || std::any_of(phase.resources.begin(), phase.resources.end(), [](const auto& resource) {
                return resource.internalName.empty() || !std::isfinite(resource.amount) || resource.amount < 0;
            })) {
            error = record.family + L"/" + record.identifier + L" -> invalid " +
                (fullRecipe ? L"full construction recipe; expected SEGMENT_LENGTH basis" :
                    L"era construction addition; expected SEGMENT_LENGTH basis");
            return false;
        }
        phase.catalogueSource = record.family + L"/" + record.identifier;
        phase.catalogueEra = record.selectedEra;
        if (!phase.catalogueRole || phase.catalogueRole->empty()) phase.catalogueRole = role;
    }
    destination.insert(destination.end(), phases.begin(), phases.end());
    return true;
}

bool LowerCatalogueDefinition(ParsedFile& parsed, DefinitionDraft& draft,
    const RegistryBuildPaths& paths, const CatalogueAssetRegistry& catalogue,
    std::vector<RegistryIssue>& issues) {
    const auto domain = DomainFromRelative(parsed.path.lexically_relative(paths.configRoot));
    if (!domain) return false;
    draft.authoredDirectives = parsed.directives;
    if (*domain == InfrastructureDomain::Footpaths) {
        // Older single-lane paths place their light row after the lane. Move
        // just that block inside its owner for the ordinary repeated-object reader.
        auto& directives = parsed.directives;
        const auto token = [](std::wstring_view name) {
            return [name](const Directive& directive) { return directive.token == name; };
        };
        if (std::count_if(directives.begin(), directives.end(), token(L"LANE_ADD")) == 1 &&
            std::count_if(directives.begin(), directives.end(), token(L"LIGHTS")) == 1) {
            const auto laneEnd = std::find_if(directives.begin(), directives.end(), token(L"LANE_ADD"));
            const auto light = std::find_if(laneEnd + 1, directives.end(), token(L"LIGHTS"));
            const auto lightEnd = std::find_if(light, directives.end(), token(L"LIGHTS_ADD"));
            if (lightEnd != directives.end()) std::rotate(laneEnd, light, lightEnd + 1);
        }
    }
    std::vector<Directive> lowered;
    std::optional<std::size_t> lane, repeated;
    std::size_t lanes{}, repeatedObjects{}, equalSurfaceRun{};
    C3D_MATERIAL* previousSurface{};
    bool laneHasSurface{};
    const Directive* laneStart{};
    const LaneKind* laneKind{};
    bool laneHasWireTexture{};
    bool lightBlock{};
    bool treeBlock{};
    const Directive* lightSelector{};
    const Directive* treeHoleSelector{};
    const auto* name = First(parsed.directives, L"INTERNAL_NAME");
    const std::wstring owner = name && name->arguments.size() == 1 ? name->arguments[0] : L"<unnamed>";
    const auto fail = [&](const Directive& directive, const std::wstring& chain) {
        Issue(issues, parsed.path, directive.line, owner + L" -> $" + directive.token + L" -> " + chain);
        return false;
    };
    const auto select = [&](const Directive& directive, std::wstring_view family,
                            std::wstring_view appearance, const CatalogueAssetRecord*& record,
                            const CatalogueAssetEra*& era, std::wstring_view category = {}) {
        if (directive.arguments.size() != 1 || directive.arguments[0].empty())
            return fail(directive, L"expects one catalogue identifier");
        return SelectCatalogueAsset(catalogue, family, directive.arguments[0], appearance, category,
            parsed.path, directive.line, owner + L" -> $" + directive.token, issues, record, era);
    };
    const auto emit = [&](std::wstring token, std::vector<std::wstring> arguments, std::size_t line) {
        lowered.push_back({std::move(token), std::move(arguments), line});
    };
    const auto contribute = [&](const Directive& directive, const CatalogueAssetRecord& record,
                                const CatalogueAssetEra& era, const std::wstring& role, bool full = false) {
        std::wstring error;
        if (full) draft.catalogueFullConstruction.emplace();
        return AppendCatalogueConstruction(record, era, role,
            full ? *draft.catalogueFullConstruction : draft.catalogueConstruction, error, full) || fail(directive, error);
    };
    const auto bind = [&](const Directive& directive, const CatalogueAssetRecord& record,
                          const CatalogueAssetEra& era, std::wstring sourceRole, AssetKind kind,
                          std::wstring targetRole, std::wstring token, std::wstring appearance = {}) {
        const auto* descriptor = CatalogueDescriptor(era, sourceRole, kind);
        if (!descriptor || !descriptor->nativeObject)
            return fail(directive, record.family + L"/" + record.identifier + L" -> " + sourceRole + L" -> missing compatible resource");
        if (draft.catalogueReferences.contains(targetRole))
            return fail(directive, L"duplicate asset role " + targetRole);
        LoadedAsset borrowed = *descriptor;
        borrowed.role = targetRole;
        borrowed.createNativeObject = false;
        borrowed.textureMaterialOwnerRole.clear();
        borrowed.textureMaterialSlot.reset();
        borrowed.queryMeshLocalBounds = false;
        if (kind == AssetKind::Material) {
            borrowed.blueprintNativeObject = era.surfaceBlueprint;
            borrowed.coreBlueprint = era.surfaceBlueprintAsset;
        }
        draft.catalogueAssets.push_back(std::move(borrowed));
        auto reference = CatalogueReference(record, sourceRole, appearance);
        reference.bindingRole = targetRole;
        draft.catalogueReferences.emplace(targetRole, std::move(reference));
        if (kind == AssetKind::Mesh)
            draft.catalogueVerticalOffsets.emplace(targetRole, era.verticalOffsetMeters);
        draft.catalogueSourceLines.insert(directive.line);
        // This is only a schema placeholder. The copied descriptor retains the
        // true catalogue-relative path and is retrieved by target role later.
        if (!token.empty()) emit(std::move(token), {fs::path(descriptor->configuredName).filename().wstring()}, directive.line);
        return true;
    };
    const auto mesh = [&](const Directive& directive, const CatalogueAssetRecord& record,
                          const CatalogueAssetEra& era, const std::wstring& role,
                          const std::wstring& target, const std::wstring& token,
                          const std::wstring& materialToken, const std::wstring& appearance = {}) {
        return bind(directive, record, era, role + L"_MODEL", AssetKind::Mesh, target,
                   token, appearance) &&
            bind(directive, record, era, role + L"_MATERIAL", AssetKind::Material,
                 target == token ? materialToken : target.substr(0, target.size() - 5) + L"MATERIAL", materialToken, appearance);
    };
    const auto surface = [&](const Directive& directive, const std::wstring& target,
                             const std::wstring& token, bool alternating) {
        const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
        if (!select(directive, L"surfaces", {}, record, era)) return false;
        bool rotated{};
        if (alternating) {
            equalSurfaceRun = previousSurface && previousSurface == era->surfaceNormal ? equalSurfaceRun + 1 : 0;
            previousSurface = era->surfaceNormal;
            laneHasSurface = true;
            rotated = equalSurfaceRun % 2 != 0;
        }
        if (!bind(directive, *record, *era, rotated ? L"surface180" : L"surface",
                AssetKind::Material, target, token)) return false;
        auto& resource = draft.catalogueAssets.back();
        resource.textureWidth = era->surfaceTextureWidth;
        resource.textureHeight = era->surfaceTextureHeight;
        return contribute(directive, *record, *era, target);
    };
    const auto repeatedMesh = [&](const Directive& directive, bool light) {
        const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
        const auto family = light ? L"lights" :
            directive.token == L"TREE_HOLE_MODEL" ? L"tree_holes" :
            directive.token == L"BARRIER_MODEL" ? L"barriers" : L"props";
        if (!select(directive, family, {}, record, era)) return false;
        const auto target = L"REPEATED_OBJECT_" + std::to_wstring(*repeated) + L"_MODEL";
        if (era->seasonal) {
            if (!bind(directive, *record, *era, L"model_MODEL", AssetKind::Mesh, target, L"MODEL")) return false;
            draft.catalogueSeasonalMaterials.emplace(*repeated, era->seasonalMaterials);
        } else if (!mesh(directive, *record, *era, L"model", target, L"MODEL", L"MATERIAL")) return false;
        if (!contribute(directive, *record, *era, target)) return false;
        if (light) {
            if (era->lamps.empty())
                return fail(directive, record->identifier + L" -> lamps -> expected at least one lamp");
            auto& lamps = draft.catalogueLamps[directive.line];
            for (const auto& lamp : era->lamps) {
                lamps.push_back(lamp);
                emit(L"LAMP", {}, directive.line);
                emit(L"OFFSET_X", {std::to_wstring(lamp.offsetMeters.x)}, directive.line);
                emit(L"OFFSET_Y", {std::to_wstring(lamp.offsetMeters.y)}, directive.line);
                emit(L"OFFSET_Z", {std::to_wstring(lamp.offsetMeters.z)}, directive.line);
                emit(L"RADIUS", {std::to_wstring(lamp.radiusMeters)}, directive.line);
                emit(L"LAMP_ADD", {}, directive.line);
            }
        }
        return true;
    };
    std::unordered_set<std::wstring> setSelectors;
    for (const auto& directive : parsed.directives) {
        const auto& token = directive.token;
        if (*domain == InfrastructureDomain::Airports && token.ends_with(L"_BLUEPRINT_MATERIAL")) {
            DebugIssue(issues, parsed.path, directive.line, owner + L" -> $" + token +
                L" is superseded by $BLUEPRINT_TEXTURE; ignored without loading its asset");
            continue;
        }
        if (const LaneKind* const kind = FindLaneKind(token)) {
            if (lane || repeated) return fail(directive, L"nested or unterminated lane/object block");
            lane = lanes++;
            laneHasSurface = false;
            laneStart = &directive;
            laneKind = kind;
            laneHasWireTexture = false;
        }
        if (lane && !repeated && token == L"WIRES_TEXTURE") laneHasWireTexture = true;
        if (token == L"LIGHTS" || token == L"MESH" || token == L"TREE") {
            if (token == L"TREE" && (*domain == InfrastructureDomain::RoadBridges ||
                *domain == InfrastructureDomain::FootBridges || *domain == InfrastructureDomain::RailBridges))
                return fail(directive, L"trees are not allowed on bridges");
            if (!lane || repeated) return fail(directive, L"repeated-object blocks require an active lane and cannot nest");
            repeated = repeatedObjects++;
            lightBlock = token == L"LIGHTS";
            treeBlock = token == L"TREE";
            lightSelector = nullptr;
            treeHoleSelector = nullptr;
        }
        if (token == L"LANE_ADD") {
            if (repeated) return fail(directive, L"close the repeated-object block before $LANE_ADD");
            // Both tram kinds share the same track material and construction recipe.
            if (lane && laneKind && (laneKind->rails || (laneKind->trolleybuses && !laneHasWireTexture))) {
                const std::wstring_view overlayToken = laneKind->rails ? L"$LANE_SPECIAL_TRAM" : L"$LANE_SPECIAL_TROLLEY";
                const CatalogueAssetRecord* overlay{};
                for (const auto& candidate : catalogue.Records()) {
                    if (candidate.family != L"overlays" ||
                        Upper(CatalogueString(candidate.metadata, L"lane_token")) != overlayToken) continue;
                    if (overlay) return fail(*laneStart, L"multiple overlay entries declare this lane token");
                    overlay = &candidate;
                }
                if (!overlay || !overlay->ResolveAppearance())
                    return fail(*laneStart, L"overlays -> missing or invalid catalogue lane overlay");
                const auto& era = *overlay->ResolveAppearance();
                const auto role = L"LANE_" + std::to_wstring(*lane) +
                    (laneKind->rails ? L"_TRACKS_TEXTURE" : L"_WIRES_TEXTURE");
                // Secondary is catalogue metadata/resources, not a second lane layer.
                if (!bind(*laneStart, *overlay, era, L"primary", AssetKind::Material, role, {}) ||
                    !contribute(*laneStart, *overlay, era, role)) return false;
                if (overlay->metadata.Find(L"width_m")) {
                    const auto width = CatalogueNumber(overlay->metadata, L"width_m");
                    if (!width || *width <= 0) return fail(*laneStart, L"overlays -> width_m must be a positive finite number");
                    draft.catalogueOverlayWidths.emplace(role, *width);
                }
            }
            if (!laneHasSurface) { previousSurface = nullptr; equalSurfaceRun = 0; }
            lane.reset();
            laneStart = nullptr;
            laneKind = nullptr;
        }
        if (token == L"LIGHTS_ADD" || token == L"MESH_ADD" || token == L"TREE_ADD") {
            if (!repeated || token != (lightBlock ? L"LIGHTS_ADD" : treeBlock ? L"TREE_ADD" : L"MESH_ADD"))
                return fail(directive, L"mismatched repeated-object closing directive");
            if (lightBlock) {
                if (!lightSelector) return fail(directive, L"lights block requires $LIGHT_MODEL");
                if (!repeatedMesh(*lightSelector, true)) return false;
            } else if (treeBlock) {
                const Directive defaultHole{L"TREE_HOLE_MODEL", {L"tree_hole_native_5"}, directive.line};
                if (!repeatedMesh(treeHoleSelector ? *treeHoleSelector : defaultHole, false)) return false;
            }
            repeated.reset();
            lightSelector = nullptr;
            treeHoleSelector = nullptr;
        }
        if (token == L"BLUEPRINT_TEXTURE") {
            if (directive.arguments.size() != 1 || !IsBareFilename(directive.arguments.front()) ||
                Lower(fs::path(directive.arguments.front()).extension().wstring()) != L".dds" ||
                !setSelectors.insert(token).second) return fail(directive, L"expects one filename-only DDS and may occur once");
        }
        if (token == L"FOUNDATION_SURFACE") {
            if (*domain != InfrastructureDomain::Roads && *domain != InfrastructureDomain::RoadBridges &&
                *domain != InfrastructureDomain::RoadTunnels &&
                *domain != InfrastructureDomain::FootTunnels &&
                *domain != InfrastructureDomain::Footpaths && *domain != InfrastructureDomain::FootBridges)
                return fail(directive, L"not supported by this family");
            if (!surface(directive, L"FOUNDATION_TEXTURE", L"FOUNDATION_TEXTURE", false)) return false;
            continue;
        }
        if (token == L"SURFACE" && lane && !repeated) {
            if (!surface(directive, L"LANE_" + std::to_wstring(*lane) + L"_SURFACE_TEXTURE", L"SURFACE_TEXTURE", true)) return false;
            continue;
        }
        if (token == L"LIGHT_MODEL" && repeated) {
            if (!lightBlock) return fail(directive, L"selector requires a lights block");
            if (directive.arguments.size() != 1 || directive.arguments[0].empty())
                return fail(directive, L"expects one catalogue identifier");
            if (lightSelector) return fail(directive, L"may occur once per lights block");
            lightSelector = &directive;
            // Resolve only the selected reference when the complete block closes.
            continue;
        }
        if (token == L"TREE_HOLE_MODEL" && repeated) {
            if (!treeBlock) return fail(directive, L"selector requires a tree block");
            if (directive.arguments.size() != 1 || directive.arguments[0].empty())
                return fail(directive, L"expects one catalogue identifier");
            if (treeHoleSelector) return fail(directive, L"may occur once per tree block");
            treeHoleSelector = &directive;
            continue;
        }
        if ((token == L"PROP_MODEL" || token == L"BARRIER_MODEL") && repeated) {
            if (lightBlock || treeBlock)
                return fail(directive, L"selector requires a mesh block; trees accept only $TREE_HOLE_MODEL");
            if (!repeatedMesh(directive, false)) return false;
            continue;
        }
        if (repeated && treeBlock && (token == L"MODEL" || token == L"MATERIAL"))
            return fail(directive, L"tree surrounds use a tree_holes catalogue $TREE_HOLE_MODEL, not local files");
        if (token == L"POLE_MODEL" && lane && !repeated) {
            const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
            if (!laneKind || !laneKind->overheadWire)
                return fail(directive, L"pole selector requires a tram or trolley lane with wire");
            const bool tram = laneKind->rails;
            if (!select(directive, tram ? L"tram_poles" : L"trolley_poles", {}, record, era, tram ? L"tram" : L"trolley") ||
                !mesh(directive, *record, *era, L"pole", L"LANE_" + std::to_wstring(*lane) + L"_POLE_MODEL", L"POLE_MODEL", L"POLE_MATERIAL") ||
                !contribute(directive, *record, *era, L"LANE_" + std::to_wstring(*lane) + L"_POLE_MODEL")) return false;
            if (era->pole && era->pole->wireHeight)
                draft.catalogueWireHeights.emplace(*lane, *era->pole->wireHeight);
            continue;
        }
        if ((*domain == InfrastructureDomain::WaterSewage || *domain == InfrastructureDomain::FootBridges) &&
            (token == L"PRIMARY_MODEL" || token == L"SECONDARY_MODEL" || token == L"PILLAR_MODEL" ||
             token == L"CHANNEL_MODEL" || token == L"PORTAL_MODEL" || token == L"ALTERNATE_MODEL")) {
            const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
            if (!select(directive, *domain == InfrastructureDomain::WaterSewage ? L"plumbing" : L"foot_bridges", {}, record, era)) return false;
            if (*domain == InfrastructureDomain::FootBridges) {
                if (Lower(CatalogueString(record->metadata,L"category")) != Lower(token.substr(0, token.size()-6)))
                    return fail(directive, record->identifier + L" -> incompatible foot-bridge part category");
            } else {
                const auto type = Lower(CatalogueString(record->metadata,L"type"));
                const auto required = token == L"PILLAR_MODEL" ? L"pillar" : token == L"CHANNEL_MODEL" ? L"channel" :
                    token == L"PORTAL_MODEL" ? L"portal" : L"pipe";
                if (type != required && !(token == L"SECONDARY_MODEL" && type == L"pipe_end"))
                    return fail(directive, record->identifier + L" -> incompatible plumbing part type " + type);
            }
            if (!mesh(directive, *record, *era, L"model", token, token, token.substr(0, token.size()-5) + L"MATERIAL") ||
                !contribute(directive, *record, *era, token)) return false;
            continue;
        }
        if (*domain == InfrastructureDomain::Airports && (token == L"BASE_SURFACE" || token == L"BASE_SIBERIA_SURFACE" ||
                token == L"SURFACE" || token == L"OUTSIDE_SURFACE")) {
            const auto target = token == L"SURFACE" ? L"SURFACE_MATERIAL" :
                token.substr(0, token.size()-7) + L"MATERIAL";
            if (!surface(directive, target, target, false)) return false;
            continue;
        }
        if (*domain == InfrastructureDomain::Airports && token == L"LIGHT_MODEL") {
            const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
            if (!select(directive, L"lights", {}, record, era) ||
                !mesh(directive, *record, *era, L"model", L"LIGHT_MODEL", L"LIGHT_MODEL", L"LIGHT_MATERIAL") ||
                !contribute(directive, *record, *era, token)) return false;
            continue;
        }
        const std::wstring family = token == L"ELECTRICITY_MODEL" && *domain == InfrastructureDomain::Electricity ? L"electricity" :
            token == L"HEATING_MODEL" && *domain == InfrastructureDomain::Heating ? L"heating" :
            token == L"FENCE_MODEL" && *domain == InfrastructureDomain::Fences ? L"fences" :
            token == L"CONVEYOR_MODEL" && *domain == InfrastructureDomain::Conveyors ? L"conveyors" :
            token == L"FACTORY_CONNECTION_MODEL" && *domain == InfrastructureDomain::FactoryConnections ? L"factory_connections" :
            token == L"INDUSTRIAL_PIPE_MODEL" && *domain == InfrastructureDomain::IndustrialPipes ? L"industrial_pipes" : L"";
        if (!family.empty()) {
            if (!setSelectors.insert(token).second) return fail(directive, L"may occur once");
            std::wstring appearance;
            if (family == L"electricity") {
                const auto* selected = First(parsed.directives, L"ELECTRICITY_VARIANT");
                if (selected) {
                    if (selected->arguments.size() != 1 || selected->arguments[0].empty()) return fail(*selected, L"expects one appearance identifier");
                    appearance = selected->arguments[0];
                }
            }
            const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
            if (!select(directive, family, appearance, record, era) ||
                !contribute(directive, *record, *era, token,
                    family == L"conveyors" || family == L"factory_connections")) return false;
            for (const auto& [role, pointer] : era->meshes) {
                const auto modelToken = Upper(role) + L"_MODEL";
                const auto materialToken = family == L"electricity" && role == L"pylon" ? L"PILLAR_MATERIAL" :
                    (family == L"heating" && role == L"primary" ? L"MATERIAL" : Upper(role) + L"_MATERIAL");
                if (!mesh(directive, *record, *era, role, modelToken, modelToken, materialToken, appearance)) return false;
            }
            for (const auto& [role, pointer] : era->materials) {
                if (role.ends_with(L"_MATERIAL") || era->meshes.contains(role)) continue;
                const auto target = Upper(role) + L"_MATERIAL";
                // The factory schema calls its edge role EDGE, not EDGES.
                const auto tokenName = target == L"EDGES_MATERIAL" ? L"EDGE_MATERIAL" :
                    target == L"EDGES_BLUEPRINT_MATERIAL" ? L"EDGE_BLUEPRINT_MATERIAL" : target;
                if (!bind(directive, *record, *era, role, AssetKind::Material, tokenName, tokenName, appearance)) return false;
            }
            if (family == L"electricity") {
                for (const auto key : {L"wire_reference", L"model_extent_factor"}) {
                    const auto* value = era->metadata.Find(key);
                    if (!value) continue;
                    if (std::wstring_view(key) == L"model_extent_factor") {
                        const auto number = CatalogueNumber(era->metadata, key);
                        if (!number || *number <= 0) return fail(directive, record->identifier + L" -> invalid model_extent_factor");
                        emit(L"MODEL_EXTENT_FACTOR", {std::to_wstring(*number)}, directive.line);
                    } else {
                        std::vector<std::wstring> coordinates;
                        for (const auto axis : {L"x", L"y", L"z"}) {
                            const auto number = CatalogueNumber(*value, axis);
                            if (!number) return fail(directive, record->identifier + L" -> invalid wire_reference");
                            coordinates.push_back(std::to_wstring(*number));
                        }
                        emit(L"WIRE_REFERENCE", std::move(coordinates), directive.line);
                    }
                }
                if (const auto* attachments = era->metadata.Find(L"wire_attachments")) {
                    if (attachments->kind != CatalogueJson::Kind::Array) return fail(directive, L"wire_attachments must be an array");
                    for (const auto& attachment : attachments->array) {
                        std::vector<std::wstring> coordinates;
                        for (const auto axis : {L"x", L"y", L"z"}) {
                            const auto number = CatalogueNumber(attachment, axis);
                            if (!number) return fail(directive, record->identifier + L" -> invalid wire_attachment");
                            coordinates.push_back(std::to_wstring(*number));
                        }
                        emit(L"WIRE_ATTACHMENT", std::move(coordinates), directive.line);
                    }
                }
                if (const auto* order = era->metadata.Find(L"wire_endpoint_order")) {
                    if (order->kind != CatalogueJson::Kind::Array) return fail(directive, L"wire_endpoint_order must be an array");
                    std::vector<std::wstring> indices;
                    for (const auto& value : order->array) {
                        if (value.kind != CatalogueJson::Kind::Number || value.number < 0 ||
                            value.number > UINT32_MAX || std::floor(value.number) != value.number)
                            return fail(directive, L"wire_endpoint_order requires nonnegative integers");
                        indices.push_back(std::to_wstring(static_cast<std::uint32_t>(value.number)));
                    }
                    emit(L"WIRE_ENDPOINT_ORDER", std::move(indices), directive.line);
                }
            }
            continue;
        }
        if (token == L"ELECTRICITY_VARIANT") {
            if (*domain != InfrastructureDomain::Electricity || !First(parsed.directives, L"ELECTRICITY_MODEL") ||
                !setSelectors.insert(token).second) return fail(directive, L"requires one electricity model and may occur once");
            continue;
        }
        static const std::unordered_set<std::wstring> selectors{
            L"SURFACE", L"FOUNDATION_SURFACE", L"LIGHT_MODEL", L"PROP_MODEL", L"BARRIER_MODEL", L"TREE_HOLE_MODEL",
            L"LIGHT_MODEL_OLD", L"LIGHT_MODEL_MID", L"LIGHT_MODEL_LATE",
            L"ELECTRICITY_MODEL", L"HEATING_MODEL", L"FENCE_MODEL", L"CONVEYOR_MODEL",
            L"FACTORY_CONNECTION_MODEL", L"INDUSTRIAL_PIPE_MODEL", L"BASE_SURFACE",
            L"BASE_SIBERIA_SURFACE", L"OUTSIDE_SURFACE"};
        if (selectors.contains(token)) return fail(directive, L"catalogue selector is not valid in this domain/block");
        lowered.push_back(directive);
    }
    parsed.directives = std::move(lowered);
    return true;
}

bool BindCatalogueRailClass(RailClassDefinition& railClass, const RegistryBuildPaths& paths,
    const CatalogueAssetRegistry& catalogue, const RegistryNativeAssetLoader* loader,
    std::vector<RegistryIssue>& issues, std::size_t& loaded, bool allowIncomplete = false) {
    DefinitionDraft draft;
    draft.internalName = L"rail_class/" + railClass.internalName;
    draft.directory = paths.configRoot / L"rails/profiles";
    draft.file = draft.directory / L"rail_classes.ini";
    std::vector<LoadedAsset> assets;
    const auto fail = [&](const std::wstring& detail) {
        Issue(issues, draft.file, 0, draft.internalName + L" -> " + detail);
        return false;
    };
    const auto selection = [&](std::wstring_view token, std::wstring_view family,
                               const CatalogueAssetRecord*& record, const CatalogueAssetEra*& era,
                               std::wstring_view category = {}) {
        const auto name = railClass.assetSelectors.find(std::wstring(token));
        if (name == railClass.assetSelectors.end()) return fail(L"$" + std::wstring(token) + L" -> missing required class selector");
        const std::wstring& id = name->second;
        return SelectCatalogueAsset(catalogue, family, id, {}, category, draft.file, 0,
            draft.internalName + L" -> $" + std::wstring(token), issues, record, era);
    };
    const auto borrow = [&](const CatalogueAssetRecord& record, const CatalogueAssetEra& era,
                            std::wstring_view source, AssetKind kind, const std::wstring& target) {
        const auto* asset = CatalogueDescriptor(era, source, kind);
        if (!asset || !asset->nativeObject) return fail(record.family + L"/" + record.identifier + L" -> " + std::wstring(source) + L" -> unavailable compatible resource");
        auto copy = *asset;
        copy.role = target;
        copy.createNativeObject = false;
        copy.blueprintNativeObject = era.surfaceBlueprint;
        copy.coreBlueprint = era.surfaceBlueprintAsset;
        assets.push_back(std::move(copy));
        auto reference = CatalogueReference(record, std::wstring(source));
        reference.bindingRole = target;
        railClass.catalogueBindings.push_back(std::move(reference));
        return true;
    };
    const auto flat = railClass.assetSelectors.find(L"RAIL_TEXTURE");
    if (!allowIncomplete && flat == railClass.assetSelectors.end()) return fail(L"$RAIL_TEXTURE -> missing class-local flat rail DDS");
    if (flat != railClass.assetSelectors.end()) {
        // Unlike ordinary fallback lookup, this texture is explicitly class-local.
        if (!fs::is_regular_file(draft.directory / flat->second)) return fail(L"$RAIL_TEXTURE -> missing " + flat->second);
        if (!AppendAsset(draft, paths, L"RAIL_TEXTURE", flat->second, assets, issues, 0)) return false;
    }
    const auto has = [&](const wchar_t* key) { return !allowIncomplete || railClass.assetSelectors.contains(key); };
    const CatalogueAssetRecord* record{}; const CatalogueAssetEra* era{};
    if (has(L"BALLAST_MATERIAL") && (!selection(L"BALLAST_MATERIAL", L"ballast", record, era, L"ballast") ||
        !borrow(*record, *era, L"surface", AssetKind::Material, L"BALLAST_TEXTURE"))) return false;
    if (has(L"RAIL_MATERIAL") && (!selection(L"RAIL_MATERIAL", L"rail_materials", record, era, L"rails") ||
        !borrow(*record, *era, L"surface", AssetKind::Material, L"RAIL_PROFILE_MATERIAL"))) return false;
    if (has(L"SLEEPER_MATERIAL") && (!selection(L"SLEEPER_MATERIAL", L"sleeper_materials", record, era, L"sleepers") ||
        !borrow(*record, *era, L"flat", AssetKind::Material, L"SLEEPER_TEXTURE"))) return false;
    if (has(L"SLEEPER_MATERIAL")) {
        const auto sleeperMaterial = era->materials.find(L"surface");
        if (sleeperMaterial == era->materials.end() || !sleeperMaterial->second)
            return fail(record->identifier + L" -> surface -> missing 3D sleeper material");
        C3D_MATERIAL* selectedSleeperMaterial = sleeperMaterial->second;
        const auto* selectedMaterialDescriptor = CatalogueDescriptor(*era, L"surface", AssetKind::Material);
        if (!selectedMaterialDescriptor) return fail(record->identifier + L" -> surface -> missing descriptor");
        const auto selectedMaterialHandle = selectedMaterialDescriptor->coreAsset;
        auto materialReference = CatalogueReference(*record, L"surface");
        materialReference.bindingRole = L"SLEEPER_MODEL_MATERIAL";
        railClass.catalogueBindings.push_back(std::move(materialReference));
        if (has(L"SLEEPER_MODEL")) {
            if (!selection(L"SLEEPER_MODEL", L"sleeper_models", record, era, L"sleepers")) return false;
            const auto* sleeper = CatalogueDescriptor(*era, L"model_MODEL", AssetKind::Mesh);
            if (!sleeper) return fail(record->identifier + L" -> model -> missing sleeper model");
            auto composite = *sleeper;
            composite.role = L"SLEEPER_MODEL";
            composite.nativeObject = nullptr;
            composite.coreAsset = {};
            composite.coreGeneration = 0;
            composite.createNativeObject = true;
            composite.meshMaterialObjectRole.clear();
            composite.meshMaterialOverride = selectedSleeperMaterial;
            composite.meshMaterialHandle = selectedMaterialHandle;
            composite.queryMeshLocalBounds = false;
            assets.push_back(std::move(composite));
            auto sleeperReference = CatalogueReference(*record, L"model_MODEL");
            sleeperReference.bindingRole = L"SLEEPER_MODEL";
            railClass.catalogueBindings.push_back(std::move(sleeperReference));
        }
    }
    if (has(L"WIRE_MATERIAL") && (!selection(L"WIRE_MATERIAL", L"rail_wires", record, era, L"wires") ||
        !borrow(*record, *era, L"surface", AssetKind::Material, L"WIRE_TEXTURE"))) return false;
    if (has(L"CATANARY_SET") && (!selection(L"CATANARY_SET", L"rail_catenary", record, era, L"rail_catenary") ||
        !borrow(*record, *era, L"pole_MODEL", AssetKind::Mesh, L"POLE_MODEL"))) return false;
    std::wstring constructionError;
    if (has(L"CATANARY_SET") && !AppendCatalogueConstruction(*record, *era, L"CATANARY_SET", railClass.catalogueConstruction, constructionError))
        return fail(constructionError);
    if (loader && loader->loadDefinition) {
        std::wstring error;
        try {
            if (!loader->loadDefinition(loader->context, draft.internalName, assets, error))
                return fail(L"native C3D class assets -> " + error);
        } catch (...) { return fail(L"native C3D class asset callback raised an exception"); }
    }
    const bool native = loader && loader->loadDefinition;
    const auto material = [&](std::wstring_view role, MaterialVariants& destination) {
        const auto* asset = FindAsset(assets, role);
        if (!asset && allowIncomplete) return true;
        if (!asset || (native && !asset->nativeObject)) return fail(std::wstring(role) + L" -> native material unavailable");
        destination = {static_cast<C3D_MATERIAL*>(asset->nativeObject), static_cast<C3D_MATERIAL*>(asset->blueprintNativeObject)};
        return true;
    };
    if (!material(L"RAIL_TEXTURE", railClass.surfaces.rail) ||
        !material(L"BALLAST_TEXTURE", railClass.surfaces.ballast) ||
        !material(L"SLEEPER_TEXTURE", railClass.surfaces.sleepers) ||
        !material(L"WIRE_TEXTURE", railClass.surfaces.wire)) return false;
    if ((has(L"RAIL_MATERIAL") && !BindRequiredNative(draft, assets, L"RAIL_PROFILE_MATERIAL", railClass.railProfileMaterial, native, issues)) ||
        (has(L"CATANARY_SET") && !BindRequiredNative(draft, assets, L"POLE_MODEL", railClass.surfaces.pole, native, issues))) return false;
    C3D_MESH* mesh{};
    if (has(L"SLEEPER_MODEL") && has(L"SLEEPER_MATERIAL")) {
        if (!BindRequiredNative(draft, assets, L"SLEEPER_MODEL", mesh, native, issues)) return false;
        railClass.surfaces.sleeperMeshes = {mesh};
    }
    loaded += std::count_if(assets.begin(), assets.end(), [](const auto& asset) { return asset.createNativeObject && asset.nativeObject; });
    return true;
}

void LoadCatalogueRoadLines(const CatalogueAssetRegistry& catalogue,
    std::vector<RoadLineDefinition>& output, std::vector<RegistryIssue>& issues) {
    for (const auto& record : catalogue.Records()) {
        if (record.family != L"markings") continue;
        const auto token = Upper(CatalogueString(record.metadata, L"token"));
        if (!token.starts_with(L"$ADD_LINES ")) continue;
        const auto* era = record.ResolveAppearance();
        const auto fail = [&](const std::wstring& reason) {
            Issue(issues, record.catalogueFile, 0, L"markings/" + record.identifier + L" -> " + reason);
        };
        if (!era || !era->surfaceNormal) { fail(L"default material unavailable"); continue; }
        RoadLineDefinition line;
        line.internalName = Upper(record.identifier);
        line.style = Upper(CatalogueString(record.metadata, L"style"));
        if (line.style.empty()) { fail(L"missing non-empty style"); continue; }
        if (line.style != L"SOLID" && line.style != L"DASHED") {
            DebugIssue(issues, record.catalogueFile, 0, L"line profile=" + record.identifier +
                L" invalid style=" + line.style + L" fallback=DASHED");
            line.style = L"DASHED";
        }
        const auto width = CatalogueNumber(record.metadata, L"width_m");
        const auto stripe = CatalogueNumber(record.metadata, L"stripe_length_m");
        const auto gap = CatalogueNumber(record.metadata, L"gap_length_m");
        if (!width || *width <= 0 || (line.style == L"DASHED" && (!stripe || *stripe <= 0 || !gap || *gap <= 0))) {
            fail(L"width and dashed stripe/gap lengths must be positive finite numbers"); continue;
        }
        line.widthMeters = *width;
        line.stripeLengthMeters = line.style == L"DASHED" ? *stripe : 0;
        line.gapLengthMeters = line.style == L"DASHED" ? *gap : 0;
        line.materials = {era->surfaceNormal, era->surfaceBlueprint};
        line.catalogueReference = CatalogueReference(record, L"surface");
        line.catalogueReference.bindingRole = L"ROAD_LINE";
        output.push_back(std::move(line));
    }
}

bool PrepareBlueprintBindings(const DefinitionDraft& draft, std::vector<LoadedAsset>& assets,
    const bool native, std::vector<RegistryIssue>& issues) {
    const auto* declared = First(draft.directives, L"BLUEPRINT_TEXTURE");
    const auto* blueprint = FindAsset(assets, L"BLUEPRINT_TEXTURE");
    if (declared && (declared->arguments.size() != 1 || !blueprint || (native && !blueprint->nativeObject))) {
        Issue(issues, draft.file, declared->line, draft.internalName + L" -> BLUEPRINT_TEXTURE -> declared material unavailable");
        return false;
    }
    for (auto& asset : assets) {
        if (asset.kind == AssetKind::Mesh || asset.kind == AssetKind::Icon) continue;
        if (blueprint) {
            asset.blueprintNativeObject = blueprint->nativeObject;
            asset.coreBlueprint = blueprint->coreAsset;
        } else if (const auto* fallback = FindAsset(assets, asset.role + L"_BLUEPRINT")) {
            asset.blueprintNativeObject = fallback->nativeObject;
            asset.coreBlueprint = fallback->coreAsset;
        }
        else if (asset.role == L"RAIL_TEXTURE" || asset.role == L"SLEEPER_TEXTURE" ||
                 asset.role == L"BALLAST_TEXTURE" || asset.role == L"WIRE_TEXTURE") {
            const auto role = asset.role.substr(0, asset.role.size() - 8) + L"_BLUEPRINT_TEXTURE";
            if (const auto* explicitLayer = FindAsset(assets, role)) {
                asset.blueprintNativeObject = explicitLayer->nativeObject;
                asset.coreBlueprint = explicitLayer->coreAsset;
            }
        }
    }
    return true;
}

bool FinishDefinitionBinding(DefinitionDraft& draft, std::vector<LoadedAsset>& assets,
    const bool native, std::vector<RegistryIssue>& issues) {
    if (!draft.domainData) return true;
    const auto* blueprint = FindAsset(assets, L"BLUEPRINT_TEXTURE");
    bool valid = true;
    const auto variants = [&](MaterialVariants& value, const wchar_t* role) {
        if (value.normal && blueprint) value.blueprint = static_cast<C3D_MATERIAL*>(blueprint->nativeObject);
        if (native && value.normal && !value.blueprint) {
            Issue(issues, draft.file, 0, draft.internalName + L" -> " + role + L" -> blueprint material unavailable");
            valid = false;
        }
    };
    std::visit([&](auto& domain) {
        for (const auto& [role, reference] : draft.catalogueReferences) domain.catalogueBindings.push_back(reference);
        std::sort(domain.catalogueBindings.begin(), domain.catalogueBindings.end(), [](const auto& left, const auto& right) {
            return std::tie(left.family,left.identifier,left.appearance,left.role,left.bindingRole) <
                std::tie(right.family,right.identifier,right.appearance,right.role,right.bindingRole);
        });
        if constexpr (requires { domain.railClass; domain.surfaces.rail; }) {
            domain.catalogueBindings.insert(domain.catalogueBindings.end(), domain.railClass->catalogueBindings.begin(), domain.railClass->catalogueBindings.end());
            if (!domain.sleeperDistanceMeters) domain.sleeperDistanceMeters = domain.railClass->sleeperDistanceMeters;
            variants(domain.surfaces.rail, L"rail"); variants(domain.surfaces.sleepers, L"sleepers");
            variants(domain.surfaces.ballast, L"ballast"); variants(domain.surfaces.wire, L"wire");
        }
        if constexpr (requires { domain.surfaces.foundation; }) variants(domain.surfaces.foundation, L"foundation");
        if constexpr (requires { domain.layout; }) {
            for (auto& lane : domain.layout.lanes) {
                variants(lane.surface, L"lane surface");
                for (auto& overlay : lane.overlays) variants(overlay.materials, L"lane overlay");
            }
        }
        if constexpr (requires { domain.roadLines; })
            for (auto& line : domain.roadLines) variants(line.materials, L"road line");
        if (blueprint) {
            auto* material = static_cast<C3D_MATERIAL*>(blueprint->nativeObject);
            if constexpr (requires { domain.baseBlueprint; domain.surfaceBlueprint; }) {
                domain.baseBlueprint = material;
                if (domain.surface) domain.surfaceBlueprint = material;
            }
            if constexpr (requires { domain.edgesBlueprint; domain.arrowsBlueprint; }) {
                domain.edgesBlueprint = material;
                domain.surfaceBlueprint = material;
                domain.arrowsBlueprint = material;
            }
            if constexpr (requires { domain.tubeBlueprint; }) domain.tubeBlueprint = material;
            if constexpr (requires { domain.surfaces.tunnelTubeBlueprint; })
                if (domain.surfaces.tunnelTube) domain.surfaces.tunnelTubeBlueprint = material;
        }
    }, *draft.domainData);
    return valid;
}
