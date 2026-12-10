#pragma once
#include "registry/assets/catalogue_asset_selection.h"
#include "registry/infrastructure_registry.h"
#include <map>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <tuple>
#include <vector>

namespace wo_infrastructure::registry
{
// Lossless logical JSON metadata: Number.text preserves numeric spelling/precision.
struct CatalogueJson
{
    enum class Kind
    {
        Null,
        Boolean,
        Number,
        String,
        Array,
        Object
    } kind{Kind::Null};
    bool boolean{};
    double number{};
    std::wstring text;
    std::vector<CatalogueJson> array;
    std::map<std::wstring, CatalogueJson> object;
    const CatalogueJson *Find(std::wstring_view key) const
    {
        const auto found = object.find(std::wstring(key));
        return found == object.end() ? nullptr : &found->second;
    }
};
inline std::wstring NormalizeCatalogueKey(std::wstring_view value)
{
    std::wstring normalized(value);
    for (auto &c : normalized)
        if (c >= L'A' && c <= L'Z')
            c += L'a' - L'A';
    return normalized;
}
struct JunctionLightPoint
{
    std::wstring light;
    Float3 offset;
    C3DAPI_TEXTURE *emissive{};
    std::wstring id;
    std::wstring face;
    Float3 rotationDegrees;
};
struct JunctionTrafficLight
{
    C3D_MESH *pole{};
    C3D_MESH *light{};
    float glow{};
    std::vector<JunctionLightPoint> lights;
    std::wstring lightOffsetOrigin;
    std::optional<Float3> lightModelCenter;
};
struct JunctionCrossingGroup
{
    float glow{};
    std::optional<float> lensSize;
    std::vector<std::size_t> lights;
};
struct JunctionPedestrianCrossing : JunctionTrafficLight
{
    std::array<JunctionCrossingGroup, 4> groups;
};
inline constexpr wchar_t JunctionMarkingCrossing[] = L"pedestrian_crossing";
inline constexpr wchar_t JunctionMarkingStopLine[] = L"intersection_stop_line";
inline constexpr wchar_t JunctionMarkingGiveWay[] = L"intersection_shark_teeth";
struct JunctionMarkings
{
    C3D_MATERIAL *crossing{};
    C3D_MATERIAL *stopLine{};
    C3D_MATERIAL *giveWay{};
};
struct CatalogueSignAssembly
{
    C3D_MESH *pole{};
    C3D_MESH *sign{};
    Float3 offset;
    Float3 rotationDegrees;
};
struct CatalogueWireAttachment
{
    std::wstring wire;
    Float3 offset;
};
struct CataloguePole
{
    C3D_MESH *model{};
    std::optional<float> wireHeight;
    std::vector<CatalogueWireAttachment> wires;
    // Editor thumbnails remain filenames/metadata, not runtime textures.
    std::wstring preview;
    std::wstring previewTop;
};
struct CatalogueSignalLight
{
    std::wstring light;
    Float3 offset;
    C3DAPI_TEXTURE *emissive{};
    float yawRadians{};
    std::uint32_t flashPhase{};
    std::wstring id;
    Float3 worldOffsetMeters;
};
struct CatalogueRailSignal
{
    C3D_MESH *model{};
    float glow{};
    std::vector<CatalogueSignalLight> lights;
    bool mirrorX{};
    std::wstring supportEmbeddedIn;
    bool supportRequired{};
};
struct CatalogueBarrierMotion
{
    Float3 pivot;
    Float3 axis;
    float openAngleRadians{};
    float closedAngleRadians{};
};
struct CatalogueRailCrossing
{
    C3D_MESH *pole{};
    C3D_MESH *barrier{};
    bool mirrorX{};
    float glow{};
    CatalogueBarrierMotion motion;
    std::vector<CatalogueSignalLight> lights;
};
struct CatalogueAssetEra
{
    CatalogueJson metadata;
    // Descriptive dimensions do not participate in resource admission. Invalid
    // individual dimensions remain unavailable with a source diagnostic.
    // Float3 stores width, height, length in x, y, z respectively.
    std::map<std::wstring, std::optional<Float3>> dimensions;
    std::vector<ConstructionPhase> construction;
    bool seasonal{};
    SeasonalMaterialVariants seasonalMaterials;
    // Selected-era placement adjustment for repeated meshes; metres, signed.
    float verticalOffsetMeters{};
    std::map<std::wstring, C3D_MESH *> meshes;
    std::map<std::wstring, C3D_MATERIAL *> materials;
    std::map<std::wstring, C3DAPI_TEXTURE *> textures;
    C3D_MATERIAL *surfaceNormal{};
    C3D_MATERIAL *surface180{};
    C3D_MATERIAL *surfaceBlueprint{};
    OfflineAssetHandle surfaceBlueprintAsset{};
    std::uint32_t surfaceTextureWidth{};
    std::uint32_t surfaceTextureHeight{};
    // Successful descriptors retain resource provenance, dimensions, selective
    // mesh bounds and material bindings for definition/class composition, but
    // never source bytes. Composition reloads a mesh through its validated file
    // path and borrows the material. C3D owns the objects.
    std::vector<LoadedAsset> assets;
    // Pole-local assembly coordinates in metres, already after mesh mirroring.
    // Preserve authored order; absence means no configured attachment points.
    std::vector<Float3> wireAttachments;
    // Selected light payload: model-local offsets/radii, unnormalized 0..255
    // RGB channels and per-lamp strength from the complete selected era row.
    std::vector<RepeatedObjectLightPoint> lamps;
    // junctions/traffic_light: resolved assembly and variable-length light list.
    std::optional<JunctionTrafficLight> trafficLight;
    JunctionMarkings junctionMarkings;
    std::optional<JunctionPedestrianCrossing> pedestrianCrossing;
    std::optional<CatalogueSignAssembly> priorityMain;
    std::optional<CatalogueSignAssembly> priorityGiveway;
    // Selected transport-equipment row, with authored data and resolved assets.
    std::optional<CataloguePole> pole;
    std::optional<CatalogueRailSignal> railSignal;
    std::optional<CatalogueRailSignal> chainSignal;
    std::optional<CatalogueRailCrossing> railCrossing;
};
struct CatalogueAssetRecord
{
    std::wstring family;
    std::wstring identifier;
    std::uint64_t localId{};
    std::wstring internalName;
    std::wstring category;
    // Authoritative catalogue-root capability, never inferred from entry rows.
    bool eraEnabled{};
    // Authored source row selected for this generation. Its loaded assets and
    // data live in defaultAssets, even when this is old, mid or late.
    std::wstring selectedEra{L"default"};
    fs::path catalogueFile;
    fs::path assetDirectory;
    CatalogueJson metadata;
    CatalogueJson groupMetadata;
    std::optional<CatalogueAssetEra> defaultAssets;
    // Appearance overrides use the selected-era geometry and complete immutable
    // material bindings. These are not additional eras.
    std::map<std::wstring, CatalogueAssetEra> appearances;
    // A returned era is complete; no mixing resources from different eras.
    const CatalogueAssetEra *ResolveEra(std::wstring_view era, bool progression = true) const
    {
        // Selection happens once during loading, not at consumer lookup time.
        // Alternate authored rows are not retained in the published snapshot.
        (void)era;
        (void)progression;
        return defaultAssets ? &*defaultAssets : nullptr;
    }
    const CatalogueAssetEra *ResolveAppearance(std::wstring_view appearance = {}) const
    {
        if (appearance.empty())
            return ResolveEra(L"default");
        const auto found = appearances.find(NormalizeCatalogueKey(appearance));
        return found == appearances.end() ? nullptr : &found->second;
    }
};
struct CatalogueFamilyCounts
{
    std::size_t discovered{}, accepted{}, erasLoaded{}, erasFailed{};
};
class CatalogueAssetRegistry final
{
  public:
    std::uint64_t Generation() const noexcept
    {
        return generation_;
    }
    std::wstring_view RequestedEra() const noexcept
    {
        return requestedEra_;
    }
    std::span<const CatalogueAssetRecord> Records() const noexcept
    {
        return records_;
    }
    const CatalogueAssetRecord *Find(std::wstring_view family, std::wstring_view identifier) const
    {
        const auto found = index_.find({NormalizeCatalogueKey(family), NormalizeCatalogueKey(identifier)});
        return found == index_.end() ? nullptr : &records_[found->second];
    }
    // Exact Find stays side-effect free. Binding code may try this identifier
    // once after a failed selection; missing configuration means no fallback.
    std::wstring_view FallbackIdentifier(std::wstring_view family) const
    {
        const auto found = fallbacks_.find(NormalizeCatalogueKey(family));
        return found == fallbacks_.end() ? std::wstring_view(L"none") : std::wstring_view(found->second);
    }
    // Complete selected sets, including all assembly members. No name lookup,
    // asset loading or era switching. Borrowed for this snapshot's generation.
    const CatalogueAssetEra *LevelCrossings() const noexcept { return SelectedSet(levelCrossingsIndex_); }
    const CatalogueAssetEra *Junctions() const noexcept { return SelectedSet(junctionsIndex_); }
    const CatalogueAssetEra *RailSignals() const noexcept { return SelectedSet(railSignalsIndex_); }
    const CatalogueSetSelection &SelectedSets() const noexcept { return selectedSets_; }
    const std::map<std::wstring, CatalogueJson> &Documents() const noexcept
    {
        return documents_;
    }
    const std::map<std::wstring, CatalogueFamilyCounts> &Counts() const noexcept
    {
        return counts_;
    }
    std::span<const RegistryIssue> Issues() const noexcept
    {
        return issues_;
    }
    // Local, unscaled extents collected during loading, never by a query-time
    // C3D call. The borrowed result has this snapshot's generation lifetime.
    const MeshLocalBounds *GetMeshBounds(const C3D_MESH *mesh) const noexcept
    {
        const auto found = meshBounds_.find(mesh);
        return found == meshBounds_.end() ? nullptr : &found->second;
    }
    // Returned diagnostics include their source file and survive rejection of
    // the corresponding record. Empty means no recorded rejection explains it.
    std::wstring UnavailableReason(std::wstring_view family, std::wstring_view identifier,
                                   std::wstring_view appearance = {}) const
    {
        if (const auto *record = Find(family, identifier);
            record && record->ResolveAppearance(appearance))
            return {};
        const auto normalizedFamily = NormalizeCatalogueKey(family);
        const auto normalizedId = NormalizeCatalogueKey(identifier);
        const auto normalizedAppearance = NormalizeCatalogueKey(appearance);
        const auto exact = unavailableReasons_.find({normalizedFamily, normalizedId, normalizedAppearance});
        if (exact != unavailableReasons_.end())
            return exact->second;
        if (!normalizedAppearance.empty())
        {
            const auto base = unavailableReasons_.find({normalizedFamily, normalizedId, L""});
            if (base != unavailableReasons_.end())
                return base->second;
        }
        const auto familyFailure = familyFailures_.find(normalizedFamily);
        if (familyFailure != familyFailures_.end())
            return familyFailure->second;
        const auto discoveryFailure = familyFailures_.find(L"");
        return discoveryFailure == familyFailures_.end() ? std::wstring{} : discoveryFailure->second;
    }

  private:
    friend struct CatalogueRegistryBuilder;
    const CatalogueAssetEra *SelectedSet(const std::optional<std::size_t> &index) const noexcept {
        if (!index) return nullptr;
        const auto &payload = records_[*index].defaultAssets;
        return payload ? &*payload : nullptr;
    }
    CatalogueSetSelection selectedSets_;
    std::optional<std::size_t> levelCrossingsIndex_, junctionsIndex_, railSignalsIndex_;
    std::uint64_t generation_{};
    std::wstring requestedEra_{L"default"};
    std::vector<CatalogueAssetRecord> records_;
    std::map<std::pair<std::wstring, std::wstring>, std::size_t> index_;
    std::map<std::wstring, std::wstring> fallbacks_;
    std::map<std::wstring, CatalogueJson> documents_;
    std::map<std::wstring, CatalogueFamilyCounts> counts_;
    std::vector<RegistryIssue> issues_;
    std::map<const C3D_MESH *, MeshLocalBounds> meshBounds_;
    std::map<std::tuple<std::wstring, std::wstring, std::wstring>, std::wstring> unavailableReasons_;
    std::map<std::wstring, std::wstring> familyFailures_;
};
struct CatalogueAssetBuildResult
{
    std::shared_ptr<const CatalogueAssetRegistry> registry;
    std::vector<RegistryIssue> issues;
};
// Logical family JSON path -> complete offline draft JSON. Resources may be
// mirrored beside the draft; unchanged entries still resolve in the original group.
using CataloguePreviewFiles = std::map<fs::path, fs::path>;

CatalogueAssetBuildResult BuildCatalogueAssetRegistry(const RegistryBuildPaths &paths,
                                                      const RegistryNativeAssetLoader &loader,
                                                      std::uint64_t generation,
                                                      std::wstring_view requestedEra = L"default",
                                                      const CatalogueSetSelection &selectedSets = {},
                                                      const std::filesystem::path &stagedJunctionCatalogue = {},
    const CataloguePreviewFiles &previewFiles = {});
std::shared_ptr<const CatalogueAssetRegistry> GetCatalogueAssetRegistry() noexcept;
void PublishCatalogueAssetRegistry(std::shared_ptr<const CatalogueAssetRegistry> registry) noexcept;
void ClearCatalogueAssetRegistry() noexcept;
bool WriteCatalogueAssetDump(const CatalogueAssetRegistry &registry, const fs::path &path,
                             std::wstring &error);
} // namespace wo_infrastructure::registry
