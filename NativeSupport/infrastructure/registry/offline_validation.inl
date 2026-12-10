// Launcher validation adapters; compiled with the local reader.
namespace wo_infrastructure::registry {
// Offline descriptors are never dereferenced or passed to C3D. The local
// catalogue parser validates files/material metadata; this adapter supplies only
// identity handles required by its existing lowering/binding contracts.
RegistryNativeAssetLoader OfflineCatalogueLoader() {
    RegistryNativeAssetLoader loader{};
    loader.loadDefinition=[](void*,std::wstring_view,std::vector<LoadedAsset>& assets,std::wstring&) {
        static std::uintptr_t identity=0x10000;
        for(auto& asset:assets)if(asset.createNativeObject)asset.nativeObject=reinterpret_cast<void*>(++identity);
        return true;
    };
    return loader;
}
void RequireCatalogue(const CatalogueAssetBuildResult& catalogue,std::vector<RegistryIssue>& issues,bool strictInventory=false) {
    // The snapshot reader suppresses unavailable catalogue entries individually. An
    // unrelated broken prop must not block a road save; lowering/binding below
    // still rejects every unavailable entry actually referenced by the draft.
    // Inventory mode is deliberately strict and reports all suppressed entries.
    if(strictInventory||!catalogue.registry)issues.insert(issues.end(),catalogue.issues.begin(),catalogue.issues.end());
    if(!catalogue.registry)throw std::runtime_error("Catalogue snapshot unavailable.");
    if(strictInventory&&std::any_of(catalogue.issues.begin(),catalogue.issues.end(),[](const auto& issue){return issue.severity==RegistryIssueSeverity::Error;}))
        throw std::runtime_error("Catalogue asset validation failed.");
}
int ValidateEditorCatalogues(const fs::path& config,const fs::path& vfx,const fs::path& media,const std::wstring& era,const fs::path& report) {
    std::vector<RegistryIssue> issues;
    try {
        RegistryBuildPaths paths{fs::absolute(config),config.parent_path()/L"state",fs::absolute(vfx),fs::absolute(media),config.parent_path()/L"cache"};
        auto catalogue=BuildCatalogueAssetRegistry(paths,OfflineCatalogueLoader(),1,era);
        RequireCatalogue(catalogue,issues,true);
        std::wstring error;
        if(!WriteCatalogueAssetDump(*catalogue.registry,report,error))throw std::runtime_error(ToUtf8(error));
        std::cout<<"PASS: "<<catalogue.registry->Documents().size()<<" catalogue documents, "<<catalogue.registry->Records().size()<<" accepted records.\n";
        return 0;
    } catch(const std::exception& error) {
        std::cerr<<error.what()<<'\n';
        for(const auto& issue:issues)if(issue.severity==RegistryIssueSeverity::Error)std::cerr<<"Line "<<issue.line<<": "<<ToUtf8(issue.message)<<'\n';
        return 1;
    }
}
int ValidateEditorRailClasses(const fs::path& candidate, const fs::path& config,
    const std::wstring& changedClass, const CataloguePreviewFiles& draftFiles,
    const std::vector<RailClassAssetValidation>& editedAssets) {
    std::vector<RegistryIssue> issues;
    std::vector<RailClassDefinition> classes;
    try {
        if (!LoadRailClasses(candidate, classes, issues)) throw std::runtime_error("Rail class catalogue rejected by the launcher parser.");
        const auto runtime=config.parent_path().parent_path();
        RegistryBuildPaths paths{fs::absolute(config), runtime/L"state",runtime/L"vfx/infrastructure",runtime.parent_path()/L"media_soviet",runtime/L"cache"};
        auto loader=OfflineCatalogueLoader();
        auto catalogue=BuildCatalogueAssetRegistry(paths,loader,1,L"default",{}, {}, draftFiles);
        RequireCatalogue(catalogue,issues);
        auto checks = editedAssets;
        const auto changed = std::find_if(classes.begin(), classes.end(), [&](const auto& profile) {
            return profile.internalName == Upper(changedClass);
        });
        if (changed != classes.end() && !changed->signalModel.empty())
            checks.push_back({L"rail_signals", changed->signalModel, L"default"});
        std::map<std::pair<std::wstring, std::wstring>, CatalogueAssetBuildResult> views;
        for (const auto& asset : checks) {
            const auto key = std::pair{asset.era, asset.family == L"rail_signals" ? asset.reference : std::wstring{}};
            const auto* view = &catalogue;
            if (key.first != L"default" || !key.second.empty()) {
                auto [it, inserted] = views.try_emplace(key);
                if (inserted) {
                    CatalogueSetSelection selected;
                    if (!key.second.empty()) selected.railSignalsId = key.second;
                    it->second = BuildCatalogueAssetRegistry(paths, loader, 1, key.first, selected, {}, draftFiles);
                }
                view = &it->second;
            }
            RequireCatalogue(*view, issues);
            const auto* record = view->registry->Find(asset.family, asset.reference);
            if (record && record->selectedEra == asset.era) continue;
            const auto reason = view->registry->UnavailableReason(asset.family, asset.reference);
            throw std::runtime_error(ToUtf8(asset.family + L"/" + asset.reference + L"/" + asset.era +
                L" is unavailable" + (reason.empty() ? L"." : L": " + reason)));
        }
        std::size_t nativeLoaded=0;
        for(auto& profile:classes)if(!BindCatalogueRailClass(profile,paths,*catalogue.registry,nullptr,issues,nativeLoaded))throw std::runtime_error("Rail class catalogue binding failed.");
        // Definitions are read only. No assets, persistent IDs, hooks or runtime state are loaded.
        std::vector<fs::path> definitions;
        for(const auto family : {L"rails", L"rail_bridges"}) for(const auto tier : {L"native", L"custom"}) AppendDefinitionFiles(fs::absolute(config)/family/tier, definitions, issues);
        for (const auto& file : definitions) {
            auto parsed = ParseDirectiveFile(file, issues);
            if (!parsed) continue;
            const auto* selection = First(parsed->directives, L"RAIL_CLASS");
            if (!selection || selection->arguments.empty() || Upper(selection->arguments.front()) != Upper(changedClass)) continue;
            DefinitionDraft draft;
            if (!LowerCatalogueDefinition(*parsed,draft,paths,*catalogue.registry,issues)||!ParseDefinition(*parsed, paths, draft, issues)) throw std::runtime_error("A railway using this class could not be parsed: " + ToUtf8(file.wstring()));
            const auto profile = std::find_if(classes.begin(), classes.end(), [&](const auto& c){ return c.internalName == Upper(changedClass); });
            if (profile == classes.end()) throw std::runtime_error("Selected rail class is missing.");
            draft.phases.insert(draft.phases.end(),profile->catalogueConstruction.begin(),profile->catalogueConstruction.end());
            for (const auto& phase : profile->requiredPhases)
                if (std::none_of(draft.phases.begin(), draft.phases.end(), [&](const auto& p){return Upper(p.phaseToken)==phase;}))
                    throw std::runtime_error(ToUtf8(file.wstring()) + " requires construction phase " + ToUtf8(phase));
        }
        if (std::any_of(issues.begin(), issues.end(), [](const auto& i){return i.severity==RegistryIssueSeverity::Error;})) throw std::runtime_error("Rail class validation reported errors.");
        return 0;
    } catch(const std::exception& error) {
        std::cerr << error.what() << '\n';
        for (const auto& issue : issues) if(issue.severity==RegistryIssueSeverity::Error) std::cerr << "Line " << issue.line << ": " << ToUtf8(issue.message) << '\n';
        return 1;
    }
}
int ValidateEditorDefinition(const fs::path& config, const fs::path& file,
    const fs::path& vfx, const fs::path& media, const fs::path& report,
    const std::wstring& viewingEra, bool costs) {
    RegistryBuildPaths paths{fs::absolute(config), config.parent_path()/L"state",
        fs::absolute(vfx), fs::absolute(media), config.parent_path()/L"cache"};
    std::vector<RegistryIssue> issues;
    std::vector<LoadedAsset> assets;
    try {
        // Candidate is .bak, so discovery only loads the copied class/line profiles.
        // Persistent identity allocation is disabled; unrelated live definitions are
        // never loaded or rewritten by this helper.
        auto loader=OfflineCatalogueLoader();
        auto catalogue=BuildCatalogueAssetRegistry(paths,loader,1,viewingEra);
        RequireCatalogue(catalogue,issues);
        auto profiles = BuildInfrastructureRegistry(paths, false,nullptr,catalogue.registry);
        auto parsed = ParseDirectiveFile(fs::absolute(file), issues);
        DefinitionDraft draft;
        if (!parsed || !LowerCatalogueDefinition(*parsed,draft,paths,*catalogue.registry,issues)||!ParseDefinition(*parsed, paths, draft, issues))
            throw std::runtime_error("Definition parsing failed.");
        if(draft.domain==InfrastructureDomain::Rails||draft.domain==InfrastructureDomain::RailBridges) {
            const auto* profile=profiles.registry?profiles.registry->FindRailClass(draft.railClassName):nullptr;
            if(!profile){issues.insert(issues.end(),profiles.issues.begin(),profiles.issues.end());throw std::runtime_error("Selected rail class is unavailable.");}
            draft.phases.insert(draft.phases.end(),profile->catalogueConstruction.begin(),profile->catalogueConstruction.end());
            if(auto* rail=std::get_if<RailDefinitionData>(&*draft.domainData))rail->railClass=profile;
            if(auto* bridge=std::get_if<RailBridgeDefinitionData>(&*draft.domainData)) {
                bridge->railClass=profile;bridge->allowSplitAndMerge=profile->allowSplitAndMerge;
                if(profile->minBridgeHeight>0)bridge->minHeight=profile->minBridgeHeight;
            }
        }
        InfrastructureIcon icon;
        if (!LoadAssets(draft, paths, assets, issues) ||
            !PrepareBlueprintBindings(draft,assets,false,issues) ||
            !BindIcon(draft, assets, icon, false, issues) ||
            !BindDomainAssets(draft, assets, false, issues) ||
            !profiles.registry || !BindRoadLines(draft, *profiles.registry, issues) ||
            !FinishDefinitionBinding(draft,assets,false,issues))
            throw std::runtime_error("Definition asset validation failed.");
        if (draft.domain == InfrastructureDomain::Rails || draft.domain == InfrastructureDomain::RailBridges) {
            const auto* profile = profiles.registry->FindRailClass(draft.railClassName);
            if (!profile) throw std::runtime_error("Selected rail class is unavailable.");
            for (const auto& phase : profile->requiredPhases)
                if (std::none_of(draft.phases.begin(), draft.phases.end(), [&](const auto& p){ return Upper(p.phaseToken) == phase; }))
                    throw std::runtime_error("Rail class requires phase " + ToUtf8(phase));
        }
        if (std::any_of(issues.begin(), issues.end(), [](const auto& i){ return i.severity == RegistryIssueSeverity::Error; }))
            throw std::runtime_error("The parser reported an error.");
        std::ofstream output(report, std::ios::binary | std::ios::trunc);
        if(costs) {
            auto quote=[](const std::wstring& value) {
                std::string escaped="\"";
                for(unsigned char c:ToUtf8(value)) {
                    if(c=='"'||c=='\\') { escaped+='\\';escaped+=c; }
                    else if(c<32) { const char* hex="0123456789abcdef";escaped+="\\u00";escaped+=hex[c>>4];escaped+=hex[c&15]; }
                    else escaped+=c;
                }
                return escaped+'"';
            };
            auto phases=[&](int subset) {
                output<<'[';bool first=true;
                for(const auto& phase:draft.phases) {
                    if(subset==0&&phase.catalogueSource)continue;
                    if(subset==1&&!phase.catalogueSource)continue;
                    if(!first)output<<',';first=false;
                    output<<"{\"phaseToken\":"<<quote(phase.phaseToken)<<",\"amountBasis\":"<<quote(phase.amountBasis)
                        <<",\"catalogueSource\":"<<quote(phase.catalogueSource.value_or(L""))
                        <<",\"catalogueEra\":"<<quote(phase.catalogueEra.value_or(L""))
                        <<",\"catalogueRole\":"<<quote(phase.catalogueRole.value_or(L""))
                        <<",\"activeFromYear\":"<<(phase.activeFromYear?std::to_string(*phase.activeFromYear):"null")
                        <<",\"activeBeforeYear\":"<<(phase.activeBeforeYear?std::to_string(*phase.activeBeforeYear):"null")<<",\"visualChannels\":[";
                    bool firstChannel=true;
                    for(const auto& channel:phase.visualChannels) {if(!firstChannel)output<<',';firstChannel=false;output<<quote(channel);}
                    output<<"],\"resources\":[";
                    bool firstResource=true;
                    for(const auto& resource:phase.resources) {
                        if(!firstResource)output<<',';firstResource=false;
                        output<<"{\"resource\":"<<quote(resource.internalName)<<",\"amount\":"<<resource.amount<<'}';
                    }
                    output<<"]}";
                }
                output<<']';
            };
            output.precision(std::numeric_limits<float>::max_digits10);
            const bool catalogueOwned = draft.domain == InfrastructureDomain::Conveyors ||
                draft.domain == InfrastructureDomain::FactoryConnections;
            output<<"{\"constructionOwnership\":\""<<(catalogueOwned ? "catalogue" : "definition")<<"\",\"costBuildModify\":"<<draft.costBuildModify<<",\"base\":";phases(0);output<<",\"eraAdditions\":";phases(1);output<<",\"total\":";phases(2);output<<'}';
            output.close();if(!output)throw std::runtime_error("Cannot write cost projection.");return 0;
        }
        output << "WORLDOVERHAUL_DEFINITION_VALIDATION_V1\n";
        std::set<fs::path> required;
        for (const auto& asset : assets) {
            if (asset.absolutePath.parent_path() == draft.directory) required.insert(asset.absolutePath.filename());
            else {
                const auto relative=asset.absolutePath.lexically_relative(draft.directory);
                if(!relative.empty()&&!relative.is_absolute()&&*relative.begin()!=L"..")
                    throw std::runtime_error("Nested definition-local assets are not supported by atomic editor saving: "+ToUtf8(relative.wstring()));
            }
        }
        for (const auto& name : required) output << ToUtf8(name.wstring()) << '\n';
        output.close();
        if (!output) throw std::runtime_error("Cannot write validation result.");
        std::cout << "PASS: launcher definition parser, asset dependencies and bindings.\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        for (const auto& issue : issues)
            if (issue.severity == RegistryIssueSeverity::Error)
                std::cerr << "Line " << issue.line << ": " << ToUtf8(issue.message) << '\n';
        return 1;
    }
}
}
