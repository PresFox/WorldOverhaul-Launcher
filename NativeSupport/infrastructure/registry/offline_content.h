#pragma once

#include "registry/assets/catalogue_asset_registry.h"

namespace wo_infrastructure::registry {

// Local-tool boundary: callers supply roots and an optional descriptor loader.
// Parser drafts remain private to the compiled reader; no Core/Loader API is
// linked, and these operations do not allocate persistent definition identities.
// The logical source's registered family selects the road or footpath parser.
InfrastructureDefinition ReadRoadPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader);

InfrastructureDefinition ReadFootpathPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const CatalogueAssetRegistry& catalogue, const InfrastructureRegistry& profiles,
    const RegistryNativeAssetLoader& loader);

InfrastructureDefinition ReadRailPreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader);

InfrastructureDefinition ReadBridgePreviewDefinition(
    const RegistryBuildPaths& paths, const fs::path& inputFile,
    const fs::path& logicalFile, const CatalogueAssetRegistry& catalogue,
    const InfrastructureRegistry& profiles, const RegistryNativeAssetLoader& loader);

RailClassDefinition ReadRailClassPreviewProfile(const fs::path& profileFile, std::wstring_view classId);
void BindRailClassPreviewProfile(RailClassDefinition& profile, const RegistryBuildPaths& paths,
    const CatalogueAssetRegistry& catalogue, const RegistryNativeAssetLoader& loader);
InfrastructureDefinition ReadRailClassPreviewStructure(const RegistryBuildPaths& paths,
    const fs::path& file, const CatalogueAssetRegistry& catalogue,
    const RailClassDefinition& profile, const RegistryNativeAssetLoader& loader);

std::string OfflineUtf8(const std::wstring& value);

int ValidateEditorCatalogues(const fs::path& config, const fs::path& vfx,
    const fs::path& media, const std::wstring& era, const fs::path& report);
struct RailClassAssetValidation {
    std::wstring family;
    std::wstring reference;
    std::wstring era;
};
int ValidateEditorRailClasses(const fs::path& candidate, const fs::path& config,
    const std::wstring& changedClass, const CataloguePreviewFiles& draftFiles = {},
    const std::vector<RailClassAssetValidation>& editedAssets = {});
int ValidateEditorDefinition(const fs::path& config, const fs::path& file,
    const fs::path& vfx, const fs::path& media, const fs::path& report,
    const std::wstring& viewingEra = L"default", bool costs = false);

} // namespace wo_infrastructure::registry
