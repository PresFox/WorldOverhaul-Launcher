#pragma once


#include <array>
#include <cstddef>
#include <cstdint>
#include <cwctype>
#include <filesystem>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <string_view>
#include <unordered_map>
#include <variant>
#include <vector>

struct C3D_MATERIAL;
struct C3D_MESH;
struct C3DAPI_TEXTURE;

namespace wo_infrastructure::registry {

// Offline identity only. Never passed to the Core DLL or interpreted as an ABI.
struct OfflineAssetHandle { std::uint64_t value{}; };

namespace fs = std::filesystem;

class CatalogueAssetRegistry;

// Asset identity survives pointer resolution so a later era transition can
// rebuild bindings without reverse-searching C3D resource addresses.
struct CatalogueAssetReference {
    std::wstring family;
    std::wstring identifier;
    std::wstring appearance;
    std::wstring role;
    bool eraEnabled{};
    std::wstring bindingRole;
    std::wstring selectedEra{L"default"};
};

enum class InfrastructureDomain : std::uint8_t {
    Roads,
    RoadBridges,
    Rails,
    RailBridges,
    Footpaths,
    Electricity,
    WaterSewage,
    Heating,
    Fences,
    // Appended after every existing domain so published ordering and the
    // shared footpaths identity ledger keep their established numbering.
    FootBridges,
    RoadTunnels,
    FactoryConnections,
    Conveyors,
    IndustrialPipes,
    Cableways,
    Airports,
    FootTunnels,
};

// Data/asset admission does not imply native placement or construction support.
constexpr bool IsRegistryOnlyDomain(InfrastructureDomain domain) noexcept {
    return domain >= InfrastructureDomain::RoadTunnels && domain <= InfrastructureDomain::FootTunnels;
}

enum class DefinitionSource : std::uint8_t { Native, Custom };
enum class InfrastructureSnapGroup : std::uint8_t {
    TerrainFollowing = 1,
    Elevated = 2,
    Underground = 3,
};
enum class AssetKind : std::uint8_t { Icon, Texture, Material, Mesh };
enum class RepeatedObjectKind : std::uint8_t { GenericMesh, Streetlight, Tree };
enum class RailPowerMode : std::uint8_t { None, Overhead, Integrated };
enum class WaterSewageNetworkKind : std::uint8_t { Water, Sewage };

struct Float3 {
    float x{};
    float y{};
    float z{};
};

struct MeshLocalBounds {
    Float3 minimum;
    Float3 maximum;
};

struct InfrastructureIdentity {
    int manager{};
    int mainType{};
    int subType{};
    auto operator<=>(const InfrastructureIdentity&) const = default;
};

struct ConstructionResource {
    std::wstring internalName;
    float amount{};
};

struct ConstructionPhase {
    std::wstring phaseToken;
    std::wstring amountBasis;
    std::optional<int> activeFromYear;
    std::optional<int> activeBeforeYear;
    std::vector<std::wstring> visualChannels;
    std::vector<ConstructionResource> resources;
    // Present only for phases composed from a selected catalogue payload.
    std::optional<std::wstring> catalogueSource;
    std::optional<std::wstring> catalogueEra;
    std::optional<std::wstring> catalogueRole;
};

struct Directive {
    std::wstring token;
    std::vector<std::wstring> arguments;
    std::size_t line{};
};

enum class LaneOverlayKind : std::uint8_t {
    Surface,
    OverheadWire,
};

enum class LaneDirection : std::uint8_t { AToB, BToA, Both, None };

struct MaterialVariants {
    C3D_MATERIAL* normal{};
    C3D_MATERIAL* blueprint{};
};

struct SeasonalMaterialVariants {
    C3D_MATERIAL* grow{};
    C3D_MATERIAL* harvest{};
    C3D_MATERIAL* winter{};
    OfflineAssetHandle growAsset{};
    OfflineAssetHandle harvestAsset{};
    OfflineAssetHandle winterAsset{};
};

struct LaneOverlayDefinition {
    LaneOverlayKind kind{LaneOverlayKind::Surface};
    MaterialVariants materials;
    float verticalOffsetMeters{};
    float longitudinalRepeatMeters{1.0f};
    CatalogueAssetReference catalogueReference;
    // The overlay is centred within the lane and defaults to the lane width.
    float widthMeters{};
};

struct LaneDefinition {
    std::wstring kind;
    float widthMeters{};
    std::wstring direction;
    std::vector<std::wstring> supports;
    std::vector<std::wstring> crossing;
    MaterialVariants surface;
    float surfaceLongitudinalRepeatMeters{1.0f};
    std::vector<LaneOverlayDefinition> overlays;
    bool supportsTrams{};
    bool supportsTrolleybuses{};
    bool supportsRoadMarkings{true};
    int renderChannel{1};
    CatalogueAssetReference catalogueReference;
    // The legacy string remains available to existing consumers. Both values
    // are populated from the same validated lane directive.
    LaneDirection directionValue{LaneDirection::None};
    float centerOffsetMeters{};
};

// Registry kinds retain the LANE_ directive prefix. Accept the historical
// unprefixed names too so derived endpoint and geometry views agree.
inline bool IsDividerLaneKind(const std::wstring_view kind) noexcept {
    const auto equals = [kind](const std::wstring_view expected) {
        if (kind.size() != expected.size()) return false;
        for (std::size_t i = 0; i < kind.size(); ++i)
            if (std::towupper(kind[i]) != expected[i]) return false;
        return true;
    };
    return equals(L"LANE_SPECIAL_DIVIDER") || equals(L"LANE_DIVIDER") ||
        equals(L"SPECIAL_DIVIDER") || equals(L"DIVIDER");
}

// Authored RGB channels, not normalized floats or a packed native colour.
struct LampColorRgb {
    std::uint8_t red{255};
    std::uint8_t green{255};
    std::uint8_t blue{255};
};

// Lamp strength: a factor 1..5 on the lamp's ground light patch (1 = the native patch).
inline constexpr float MinimumLampStrength = 1.0f;
inline constexpr float MaximumLampStrength = 5.0f;

struct RepeatedObjectLightPoint {
    Float3 offsetMeters;
    float radiusMeters{};
    LampColorRgb color;
    float strength{MinimumLampStrength};
};

enum class RepeatedObjectEditKind : std::uint8_t {
    None,
    Light,
    Tree,
    Furniture,
    Barrier,
    Pole,
};

struct RepeatedObjectDefinition {
    RepeatedObjectKind kind{};
    // Trees use this combined catalogue mesh/material for their surrounding
    // hole, fence or wall, not for the tree itself.
    C3D_MESH* object{};
    float lateralOffsetMeters{};
    float verticalOffsetMeters{};
    float spacingMeters{};
    float rotationDegrees{};
    float turnRate{};
    std::vector<RepeatedObjectLightPoint> lightPoints;
    CatalogueAssetReference catalogueReference;
    bool seasonal{};
    SeasonalMaterialVariants seasonalMaterials;
    // Trees retain the exact native type name independently from their surround.
    // Placement stays road-relative; no runtime planting occurs here.
    std::wstring treeType;
    std::uint32_t size{125};
    std::uint32_t growth{1};
    // Absolute first station along the road, before repeating at spacingMeters.
    float startSpacingMeters{};
    // Launcher authoring provenance: full lane index, including special lanes.
    // Unowned/generated objects remain ineligible for editing by default.
    std::size_t authoringLaneIndex{static_cast<std::size_t>(-1)};
    RepeatedObjectEditKind editKind{RepeatedObjectEditKind::None};
};

struct LinearInfrastructureLayout {
    std::vector<LaneDefinition> lanes;
    float totalWidthMeters{};
    float halfWidthMeters{};
    float endpointLateralScale{1.0f};
};

// The travel direction traffic reads from a lane: the normalised directionValue (NormalizeAuthoredOneWay), else
// the authored string for a hand-built layout that never went through BindLayout.
inline LaneDirection LaneTravelDirection(const LaneDefinition& lane) noexcept {
    if (lane.directionValue != LaneDirection::None) return lane.directionValue;
    const auto is = [&](const std::wstring_view expected) {
        if (lane.direction.size() != expected.size()) return false;
        for (std::size_t i = 0; i < expected.size(); ++i)
            if (std::towupper(lane.direction[i]) != expected[i]) return false;
        return true;
    };
    if (is(L"A_TO_B") || is(L"AB")) return LaneDirection::AToB;
    if (is(L"B_TO_A") || is(L"BA")) return LaneDirection::BToA;
    if (is(L"BOTH") || is(L"BIDIRECTIONAL")) return LaneDirection::Both;
    return LaneDirection::None;
}

// D1 (DIRECTION_RAIL_DOTS_ROUND.md): an authored one-way layout (every non-divider road-traffic lane runs one
// common direction, A_TO_B or B_TO_A) always travels from the drag start (native end A) to the drag end, whatever
// its $DIRECTION. Sets those lanes' directionValue to AToB; the authored `direction` string stays for the
// launcher/editor export and the dump. Twin of router/network/graph_only_content.cpp SupportsRoadTraffic +
// IsAuthoredOneWay (the registry cannot depend on router code): keep the lane predicate identical.
inline bool NormalizeAuthoredOneWay(LinearInfrastructureLayout& layout) noexcept {
    const auto same = [](const std::wstring_view value, const std::wstring_view expected) {
        if (value.size() != expected.size()) return false;
        for (std::size_t i = 0; i < expected.size(); ++i)
            if (std::towupper(value[i]) != expected[i]) return false;
        return true;
    };
    const auto roadTraffic = [&](const LaneDefinition& lane) {
        if (lane.supportsTrams || lane.supportsTrolleybuses) return true;
        for (const auto& category : lane.supports)
            if (same(category, L"ROAD_VEHICLES") || same(category, L"VEHICLES") || same(category, L"SERVICE_VEHICLES") ||
                same(category, L"EMERGENCY_VEHICLES") || same(category, L"TRAMS") || same(category, L"TROLLEYBUSES"))
                return true;
        return false;
    };
    auto common = LaneDirection::None;
    for (const auto& lane : layout.lanes) {
        if (IsDividerLaneKind(lane.kind) || !roadTraffic(lane)) continue;
        const auto direction = LaneTravelDirection(lane);
        if (direction != LaneDirection::AToB && direction != LaneDirection::BToA) return false;
        if (common != LaneDirection::None && common != direction) return false;
        common = direction;
    }
    if (common == LaneDirection::None) return false;
    for (auto& lane : layout.lanes)
        if (!IsDividerLaneKind(lane.kind) && roadTraffic(lane)) lane.directionValue = LaneDirection::AToB;
    return true;
}

struct InfrastructureIcon {
    // C3D resolves this path from media_soviet.
    std::string relativePath;
    // Non-owning and valid only for the registry generation that loaded it.
    C3DAPI_TEXTURE* texture{};
    OfflineAssetHandle coreAsset{};
};

struct ConnectionTypeIcons {
    InfrastructureIcon input;
    InfrastructureIcon output;
    // Also the sole marker for types without directional artwork. Empty paths
    // mean no native artwork for that slot; they are not invented fallbacks.
    InfrastructureIcon both;
    // Native road preview reverses its one-way marker selection with the
    // preview orientation. Paths below describe the non-reversed case.
    bool swapInputOutputOnReversedPreview{};
};

// Shared ordinary connection types, not building-local connector geometry or
// live segment/node attachments. Admission is owned by infrastructure/classes,
// not this table. No dead-connection kinds are registered here.
struct ConnectionTypeDefinition {
    std::wstring internalName;
    // Single identity namespace for native and configured kinds. Zero is ROAD.
    std::uint32_t kind{};
    ConnectionTypeIcons icons;
    // Empty for built-in native rows; otherwise the configuration source.
    fs::path definitionFile;
    // Infrastructure definition used for the internal connection. Preserve the
    // definition's exact name; empty means no selection has been assigned.
    std::wstring internalConnection;
    // Optional manager metadata; not a connection identity or lookup key.
    std::int32_t managerId{};
};

struct ToolAdditionDefinition {
    int manager{};
    int mainType{};
    int subType{};
    std::wstring internalName;
    InfrastructureIcon icon;
    std::wstring displayName;
    // Absent when no title override was requested (or in an asset-free build).
    std::optional<std::int32_t> localizationId;
    std::wstring category;
    std::wstring subcategory;
};

struct RoadSurfaceAssets {
    MaterialVariants foundation;
    float foundationLongitudinalRepeatMeters{1.0f};
};

struct RoadLine {
    std::wstring style;
    float widthMeters{};
    float stripeLengthMeters{};
    float gapLengthMeters{};
    float centerOffsetMeters{};
    float verticalOffsetMeters{0.01f};
    MaterialVariants materials;
    CatalogueAssetReference catalogueReference;
};

struct RailSurfaceAssets {
    MaterialVariants rail;
    MaterialVariants sleepers;
    MaterialVariants ballast;
    MaterialVariants wire;
    C3D_MATERIAL* tunnelTube{};
    C3D_MATERIAL* tunnelTubeBlueprint{};
    std::vector<C3D_MESH*> sleeperMeshes;
    C3D_MESH* pole{};
    C3D_MESH* tunnelPortal{};
};

struct RoadPlacementProperties {
    std::optional<float> maximumSlopeComponent;
    std::optional<float> maximumSampleTurnAngle;
    std::optional<float> minimumCurveRadiusMeters;
    std::optional<float> defaultCurveRadiusMeters;
    std::optional<float> maximumCurveRadiusMeters;
    std::optional<float> placementClearanceMeters;
};

// Authored structure inputs shared by all bridge/pillar families. Absence of a
// scalar is deliberate: mesh-dependent cadence and unsupported native defaults
// must not silently become arbitrary numbers. Existing typed domain fields stay
// available to their current consumers.
struct StructureProperties {
    std::optional<float> pillarDistanceMeters;
    std::optional<float> pillarSpacingMeters;
    std::optional<float> pillarEndClearanceMeters;
    std::optional<float> deckVerticalOffsetMeters;
    std::optional<float> meshWidthFactor;
    // Native manual bridge endpoint height range: [0,35] metres.
    float maximumEndHeightMeters{35.0f};
    float minHeight{};
    bool overBuildingsAllowed{};
    // Additive crossing-probe tolerance, not the complete vertical clearance.
    float crossingHeightToleranceMeters{};
};

struct FamilyProfileValues {
    // Zero disables that snap dimension, or leaves parallel spacing unselected.
    float relativeAngleStepDegrees{};
    float gridAngleStepDegrees{};
    float lengthStepMeters{};
    float radiusStepMeters{};
    float parallelSpacingMeters{};
};

struct RoadDefinitionData {
    RoadSurfaceAssets surfaces;
    LinearInfrastructureLayout layout;
    std::vector<RoadLine> roadLines;
    std::vector<RepeatedObjectDefinition> repeatedObjects;
    float maximumDrivingSpeedKmh{};
    float walkingSpeedPercent{};
    bool rainSensitive{};
    RoadPlacementProperties placement;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{4.0f};
    float verticalOffsetMeters{0.38f};
    float maximumCrossSlopeAngleRadians{0.25f};
    float earthworkSlopeAngleRadians{0.1f};
    // Longitudinal ribbon UV advance per metre; independent of DDS dimensions.
    float textureVScale{0.05f};
};

struct RoadBridgeDefinitionData {
    LinearInfrastructureLayout layout;
    std::vector<RoadLine> roadLines;
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    std::vector<RepeatedObjectDefinition> repeatedObjects;
    float maximumDrivingSpeedKmh{};
    float walkingSpeedPercent{};
    RoadPlacementProperties placement;
    std::optional<float> placementClearanceMeters;
    std::optional<float> deckVerticalOffsetMeters;
    // Lane course above the deck model origin; independent of pillar support depth.
    float surfaceVerticalOffsetMeters{};
    std::optional<float> meshWidthFactor;
    std::optional<float> pillarDistanceMeters;
    std::optional<float> pillarSpacingMeters;
    // Bridge-only authoring limits, independent of the legacy placement fields.
    std::optional<float> minimumCurveRadiusMeters;
    std::optional<float> maximumSlopePercent;
    bool isRamp{};
    bool allowMerge{};
    bool allowSplitAndMerge{};
    C3D_MESH* primarySide{};
    C3D_MESH* secondarySide{};
    // Signed road-centerline X coordinates: negative/left, positive/right.
    std::array<float, 2> sideOffsetsMeters{};
    bool curvedAlignment{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    RoadSurfaceAssets surfaces;
    float textureVScale{0.05f};
};

enum class RailPlacementMode : std::uint8_t { Standard, Metro };
enum class RailForm : std::uint8_t { Surface, Bridge, Tunnel };
struct NetworkCurveLimits {
    float minimumRadiusMeters{}, defaultRadiusMeters{}, maximumRadiusMeters{};
};

struct RailMetroGeometry {
    float wallOffsetMeters{2.5f};
    float wallHeightMeters{2.0f};
    // Applied to both wall edges: default bottom -0.5, top +1.5.
    float wallVerticalOffsetMeters{-0.5f};
    float stripLowerHeightMeters{0.24f};
    float stripUpperHeightMeters{0.42f};
    float stripInnerOffsetMeters{1.8f};
    float stripOuterOffsetMeters{1.95f};
};

// Optional profile data. The editor validates this even when the game runs
// with its own train dynamics. An omitted setting is distinct from zero.
struct RailDynamicsDefinition {
    std::optional<float> adhesion;
    std::optional<float> rollingResistanceA, rollingResistanceB;
    std::optional<float> airDrag;
    std::optional<float> curveTolerance;
    std::optional<float> servicePassengerBrake, serviceFreightBrake;
    std::optional<float> emergencyBrake;
    std::optional<float> stationSpeedKmh, stopReleaseSpeedKmh;
    std::optional<float> gradeForce;
};

struct RailClassDefinition {
    std::wstring internalName;
    // Optional authored builder label; distinct class IDs may share this label.
    std::wstring displayName;
    std::wstring tutorialName;
    std::optional<float> maxTrackSpeedKmh;
    std::wstring signalModel;
    std::optional<float> signalPostLateralMeters;
    float minBridgeHeight{};
    // Heights in metres above the shared base supplied by the builder.
    float ballastHeightMeters{0.26f};
    float ballastEdgeHeightMeters{0.0f};
    float sleeperHeightMeters{0.26f};
    float railBaseHeightMeters{0.26f};
    float railProfileHeightMeters{0.12f};
    float railProfileHalfWidthMeters{0.05f};
    std::vector<RailForm> formSupport{RailForm::Surface, RailForm::Bridge, RailForm::Tunnel};
    bool allowSplitAndMerge{};
    bool constructionWithoutTrackBuilder{};
    bool bridgeCanCrossBuildings{};
    // Class bridge side clearance in metres, nonnegative; default zero.
    float bridgeBuildingSideClearanceMeters{};
    std::wstring badgeFilename;
    std::wstring badgeRelativePath;
    C3DAPI_TEXTURE* badge{};
    float gaugeMeters{};
    float trackWidthMeters{};
    float minimumCurveRadiusMeters{};
    float maximumSlopePercent{};
    // Uppercase, unique within each list, in declaration order.
    std::vector<std::wstring> vehicleGroups;
    std::vector<std::wstring> serviceGroups;
    // $COMPATIBLE_CONNECTION: the rail-manager connection types (ConnectionTypeDefinition::internalName, uppercase)
    // this class's track may attach to. Checked against the connection types when the registry is built.
    std::vector<std::wstring> compatibleConnections{L"RAIL"};
    // Minimum phase membership only; recipes retain costs and extra stages.
    // Phase-to-skill compatibility remains in Core's construction registry.
    std::vector<std::wstring> requiredPhases;
    RailPlacementMode placementMode{RailPlacementMode::Standard};
    // Only bridge forms use these; ordinary track limits above stay independent.
    std::optional<float> bridgeMinimumCurveRadiusMeters;
    std::optional<float> bridgeMaximumSlopePercent;
    // Class-owned asset bindings; definitions borrow these generation pointers.
    RailSurfaceAssets surfaces;
    C3D_MATERIAL* railProfileMaterial{};
    std::optional<float> sleeperDistanceMeters;
    std::unordered_map<std::wstring, std::wstring> assetSelectors;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{1.5f};
    float maximumSampleTurnAngleRadians{0.2f};
    // Authored selector seed; queries clamp it to the selected form's minimum.
    float initialCurveRadiusMeters{50.0f};
    float maximumSelectableRadiusMeters{2500.0f};
    // Optional class-owned overhead pole placement metadata (metres).
    std::optional<float> catenaryDistanceMeters;
    std::optional<float> catenaryOffsetMeters;
    // Case-normalized authoring category; empty when unspecified.
    std::wstring upgradeCategory;
    RailMetroGeometry metroGeometry;
    RailDynamicsDefinition dynamics;
    std::vector<ConstructionPhase> catalogueConstruction;
};

// One $VEHICLE_GROUP of rail_classes.ini: what a rail vehicle's $INFRASTRUCTURE.RAIL_VEHICLE_GROUP names and what the
// route and consist checks compare. Derived from the published rail classes; every class of the group shares its gauge.
// A service entry comes from a $SERVICE_GROUP (track builders): it has no gauge and runs on every class that lists it.
struct VehicleGroupDefinition {
    std::wstring name;        // uppercase, as $VEHICLE_GROUP / $SERVICE_GROUP stores it
    float gaugeMeters{};      // the $GAUGE every class of the group has; 0 for a service entry
    bool service{};           // made from a $SERVICE_GROUP (never also a $VEHICLE_GROUP)
};

struct RoadLineDefinition {
    std::wstring internalName;
    std::wstring style;
    float widthMeters{};
    float stripeLengthMeters{};
    float gapLengthMeters{};
    MaterialVariants materials;
    CatalogueAssetReference catalogueReference;
};

struct RoadMarkingDefinition {
    std::wstring semanticName;
    C3D_MATERIAL* material{};
    std::uint16_t rotationDegrees{};
    std::uint32_t repeated{};
};

enum class RegistryIssueSeverity : std::uint8_t { Error, Debug, Warning };

struct RailConversionData {
    std::vector<std::wstring> targets;
    std::wstring group;
};

// Native rail tunnel minimum length is sample-count based, not a metre chord.
// SOVIET64 296644a9: 1404FCAF0 tunnel preview / 140552090 tube geometry;
// see MANAGED_TUNNELS_AND_LEVEL_CROSSINGS_RESEARCH.md section 6.
struct RailTunnelProperties {
    float minimumCoverMeters{3.0f};
    float approachLengthMeters{35.0f};
    float portalTerrainThresholdMeters{1.5f};
    float bottomOffsetMeters{-0.25f};
    std::uint32_t minimumSampleCount{50};
    std::uint32_t minimumSampleCountOneUndergroundEnd{32};
    std::uint32_t minimumSampleCountBothUndergroundEnds{14};
    float undergroundApproachThresholdMeters{0.5f};
    float undergroundApproachLengthMeters{};
    float tubeWidthMeters{5.0f};
    float tubeHeightMeters{6.0f};
    float maximumEndpointGradePercent{19.35f};
    float maximumEndDepthMeters{40.0f};
    float undergroundEndDepthMeters{1.5f};
    // Longitudinal tube U advance per nominal sample interval, not per metre.
    float tubeTextureUScale{0.04f};
};

struct RailDefinitionData {
    RailSurfaceAssets surfaces;
    float maximumSpeedKmh{};
    const RailClassDefinition* railClass{};
    RailPowerMode powerMode{};
    bool tunnel{};
    std::optional<float> sleeperDistanceMeters;
    std::optional<float> placementClearanceMeters;
    RailConversionData conversion;
    std::vector<CatalogueAssetReference> catalogueBindings;
    RailTunnelProperties tunnelGeometry;
    float textureVScale{0.06f};
};

struct RailBridgeDefinitionData {
    bool pillarsInsideBuildingsOnly{};
    std::optional<float> maxSpanLengthMeters;
    float minHeight{};
    bool allowSplitAndMerge{};
    RailSurfaceAssets surfaces;
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    float maximumSpeedKmh{};
    const RailClassDefinition* railClass{};
    RailPowerMode powerMode{};
    std::optional<float> sleeperDistanceMeters;
    std::optional<float> placementClearanceMeters;
    std::optional<float> deckVerticalOffsetMeters;
    std::optional<float> pillarDistanceMeters;
    RailConversionData conversion;
    bool curvedAlignment{};
    float trackOffset{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float textureVScale{0.06f};
};

struct FootpathDefinitionData {
    RoadSurfaceAssets surfaces;
    LinearInfrastructureLayout layout;
    std::vector<RepeatedObjectDefinition> repeatedObjects;
    float maximumRoadVehicleSpeedKmh{};
    float walkingSpeedPercent{};
    RoadPlacementProperties placement;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{2.0f};
    float verticalOffsetMeters{0.38f};
    float maximumCrossSlopeAngleRadians{0.625f};
    float textureVScale{0.1f};
};

struct ElectricityOverheadAssets {
    C3D_MESH* pylon{};
    C3D_MATERIAL* wire{};
};

struct ElectricityUndergroundAssets {
    C3D_MESH* cable{};
    C3D_MESH* portal{};
};

using ElectricityAssets = std::variant<
    ElectricityOverheadAssets,
    ElectricityUndergroundAssets>;

struct ElectricityDefinitionData {
    ElectricityAssets assets;
    float capacityMw{};
    std::optional<float> pillarDistanceMeters;
    std::optional<float> modelExtentFactor;
    std::optional<Float3> wireReference;
    std::vector<Float3> wireAttachments;
    // Zero-based permutation of wireAttachments for building connections.
    // Empty preserves native endpoint selection for native definitions; custom
    // definitions use their ordinary attachment order when this is omitted.
    std::vector<std::uint32_t> wireEndpointOrder;
    std::vector<CatalogueAssetReference> catalogueBindings;
    // Sampling applies to underground cables; height offset to overhead lines.
    std::optional<float> sampleDistanceMeters;
    std::optional<float> verticalOffsetMeters;
    float placementClearanceMeters{};
    // Underground-only portal geometry; overhead definitions leave these unset.
    std::optional<float> undergroundOffsetMeters;
    std::optional<float> portalTerrainThresholdMeters;
    NetworkCurveLimits curve{10.0f, 10.0f, 15.0f};
};

struct WaterSewageAssets {
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    C3D_MESH* channel{};
    C3D_MESH* portal{};
    C3D_MESH* alternate{};
    C3D_MATERIAL* ribbon{};
    C3D_MATERIAL* detail{};
};

struct WaterSewageDefinitionData {
    WaterSewageAssets assets;
    WaterSewageNetworkKind networkKind{};
    float effectiveRadiusMeters{};
    float nominalFlowScale{};
    float visualDiameterMeters{};
    float placementWidthMeters{};
    std::optional<float> undergroundOffsetMeters;

    // Retained as explicit configuration coefficients. Runtime conversion and
    // flow formulas remain separate behavior owned by the pipe domain.
    std::optional<float> headLimit;
    std::optional<float> transferFactor;
    std::optional<float> timeBase;
    std::optional<float> timeMultiplier;
    std::optional<float> gravityHeightTolerance;
    std::optional<float> pumpEnergyReferenceRadius;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{2.8f};
    NetworkCurveLimits curve{7.0f, 15.0f, 200.0f};
};

struct HeatingAbovegroundAssets {
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
};

struct HeatingUndergroundAssets {
    C3D_MESH* primary{};
    C3D_MESH* portal{};
};

using HeatingAssets = std::variant<
    HeatingAbovegroundAssets,
    HeatingUndergroundAssets>;

struct HeatingDefinitionData {
    HeatingAssets assets;
    float capacity{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{4.0f};
    float verticalOffsetMeters{0.38f};
    float placementClearanceMeters{1.0f};
    float undergroundOffsetMeters{-0.9f};
    float portalTerrainThresholdMeters{1.5f};
    float pillarDistanceMeters{16.0f};
    std::uint32_t pillarStackLimit{30};
    float maximumRunLengthMeters{1000.0f};
    NetworkCurveLimits curve{11.0f, 15.0f, 200.0f};
};

struct FenceDefinitionData {
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    float centerlineSampleSpacingMeters{2.0f};
    float placementClearanceRadiusMeters{2.0f};
    float verticalOffsetMeters{-0.05f};
    float minimumRadiusMeters{0.1f};
    float maximumSelectableRadiusMeters{200.0f};
    // Initial setting only; never stores the live player's mutable radius.
    float initialCurveRadiusMeters{10.0f};
    std::vector<CatalogueAssetReference> catalogueBindings;
    // Required $FENCE_STYLE: MESH = 0 (flexible), PANEL = 1 (rigid).
    std::int32_t style{};
    float maximumSlopeComponent{0.475f};
    float textureVScale{0.05f};
};

// Drawn pedestrian bridges (native manager 4, main type 10). Lane geometry and
// surface/placement metadata mirror FootpathDefinitionData. The primary,
// secondary and pillar members are registry-owned C3D_MESH* data pointers
// published from the definition's loaded assets. Runtime adapters select these
// assets at the shared native bridge mesh reads and publish pedestrian routing
// data; native bridge generation and lifecycle retain ownership. Appended so
// the existing variant alternative indices are preserved.
struct FootBridgeDefinitionData {
    RoadSurfaceAssets surfaces;
    LinearInfrastructureLayout layout;
    std::vector<RepeatedObjectDefinition> repeatedObjects;
    float maximumRoadVehicleSpeedKmh{};
    float walkingSpeedPercent{};
    RoadPlacementProperties placement;
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float textureVScale{0.1f};
};

struct RoadTunnelDefinitionData {
    C3D_MESH* entrance{};
    C3D_MATERIAL* tube{};
    C3D_MATERIAL* tubeBlueprint{};
    float maximumDrivingSpeedKmh{}, walkingSpeedPercent{};
    float minimumChordLengthMeters{}, minimumCoverMeters{}, approachLengthMeters{};
    float portalTerrainThresholdMeters{}, bottomOffsetMeters{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    RoadSurfaceAssets surfaces;
    LinearInfrastructureLayout layout;
    std::vector<RoadLine> roadLines;
    // Generated tram/trolley lane poles; tunnel-shell meshes remain separate.
    std::vector<RepeatedObjectDefinition> repeatedObjects;
    RoadPlacementProperties placement;
    bool rainSensitive{};
    // Foot-tunnel chord exceptions count a snapped endpoint or one below
    // undergroundEndDepthMeters (native default 1.5 m) as underground. Rail
    // tunnels use sample counts instead and must not be converted to metres.
    std::optional<float> minimumChordLengthOneUndergroundEndMeters;
    std::optional<float> minimumChordLengthBothUndergroundEndsMeters;
    // Full procedural tube dimensions, independent of lane/ribbon width.
    // Road defaults; the foot-tunnel parser supplies its family defaults.
    float tubeWidthMeters{9.0f};
    float tubeHeightMeters{4.0f};
    float maximumEndpointGradePercent{19.35f};
    float maximumEndDepthMeters{40.0f};
    // Foot tunnels only. Roads have no underground-end admission threshold.
    std::optional<float> undergroundEndDepthMeters;
    float textureVScale{0.05f};
    // Longitudinal tube U advance per nominal sample interval. Foot: 0.25.
    float tubeTextureUScale{0.3f};
};

// Foot tunnels use the same lane/portal/tube payload; domain and identity retain
// the manager-4 distinction without changing existing variant indices.
using FootTunnelDefinitionData = RoadTunnelDefinitionData;

struct FactoryConnectionDefinitionData {
    C3D_MATERIAL* foundation{};
    C3D_MATERIAL* gravel{};
    C3D_MATERIAL* surface{};
    C3D_MATERIAL* edges{};
    C3D_MATERIAL* arrows{};
    C3D_MATERIAL* arrowsForward{};
    C3D_MATERIAL* arrowsReverse{};
    C3D_MATERIAL* edgesBlueprint{};
    C3D_MATERIAL* surfaceBlueprint{};
    C3D_MATERIAL* arrowsBlueprint{};
    float sampleDistanceMeters{}, placementClearanceMeters{}, maximumSlopeComponent{};
    NetworkCurveLimits curve;
    std::uint32_t maximumSamples{}, forkliftMaximumSamples{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float verticalOffsetMeters{0.38f};
    float maximumCrossSlopeAngleRadians{0.4f};
    float widthMeters{9.2f};
};

enum class ConveyorTransportFamily : std::uint8_t { Aggregate, Bulk };
struct ConveyorDefinitionData {
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    ConveyorTransportFamily transportFamily{};
    float pillarVerticalOffsetMeters{}, pillarFootprintFactor{}, pillarEndClearanceMeters{};
    float sampleDistanceMeters{}, placementClearanceMeters{}, connectorAngleLimitDegrees{};
    std::uint32_t maximumSamples{};
    float cargoVerticalOffsetMeters{}, cargoVisualScale{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float verticalOffsetMeters{0.38f};
    NetworkCurveLimits curve{17.0f, 25.0f, 2500.0f};
};

enum class IndustrialPipeMedium : std::uint8_t { Liquid, Steam };
struct IndustrialPipeDefinitionData {
    C3D_MESH* primary{};
    C3D_MESH* secondary{};
    C3D_MESH* pillar{};
    C3D_MESH* portal{};
    IndustrialPipeMedium medium{};
    bool underground{};
    float sampleDistanceMeters{}, placementClearanceMeters{}, maximumRunLengthMeters{};
    NetworkCurveLimits curve;
    std::optional<float> pressureResearchMultiplier;
    std::optional<std::uint32_t> pillarIntervalCount, pillarStackLimit;
    std::optional<float> undergroundOffsetMeters, portalMaximumDepthMeters;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float verticalOffsetMeters{0.38f};
};

struct CablewayDefinitionData {
    C3D_MATERIAL* wires{};
    float ropeHalfWidthLightMeters{}, ropeHalfWidthHeavyMeters{};
    float maximumRouteLengthMeters{}, minimumTerrainClearanceMeters{};
    float sagCoefficient{}, sampleDistanceMeters{};
    std::vector<CatalogueAssetReference> catalogueBindings;
    float verticalOffsetMeters{0.38f};
    // Ground ribbon only; the two rope half-widths are independent.
    float groundStripWidthMeters{9.2f};
    float textureVScale{0.05f};
};

enum class AirportKind : std::uint8_t { Taxiway, Runway };
enum class AirportSurfaceClass : std::uint8_t { Paved, Mud };
struct AirportLightData {
    std::array<float, 4> color{};
    float size{}, verticalOffsetMeters{};
};
struct AirportDefinitionData {
    AirportKind kind{};
    AirportSurfaceClass surfaceClass{};
    C3D_MATERIAL* base{};
    C3D_MATERIAL* baseSiberia{};
    C3D_MATERIAL* baseBlueprint{};
    C3D_MATERIAL* surface{};
    C3D_MATERIAL* surfaceBlueprint{};
    C3D_MATERIAL* outside{};
    C3D_MATERIAL* centerline{};
    C3D_MATERIAL* threshold{};
    C3D_MATERIAL* numbers{};
    C3D_MESH* light{};
    float maximumSpeedKmh{}, widthMeters{}, minimumLengthMeters{};
    NetworkCurveLimits curve;
    float maximumSlopeComponent{}, maximumCrossSlopeAngleRadians{}, earthworkSlopeAngleRadians{};
    std::optional<float> lightSideOffsetMeters, lightHeightMeters, lightIntervalMeters;
    std::optional<AirportLightData> sideLight, endLight;
    std::optional<float> approachLengthMeters, approachHalfWidthMeters, approachRiseMeters, approachHeightMeters;
    std::optional<float> maximumEmptyWeightExclusive;
    std::vector<CatalogueAssetReference> catalogueBindings;
    float sampleDistanceMeters{8.0f};
    float verticalOffsetMeters{0.38f};
    // Distribution settings only; they do not enable absent end lights.
    std::uint32_t endLightCountPerSide{3};
    float endLightSpacingMeters{4.0f};
};

using InfrastructureDomainData = std::variant<
    RoadDefinitionData,
    RoadBridgeDefinitionData,
    RailDefinitionData,
    RailBridgeDefinitionData,
    FootpathDefinitionData,
    ElectricityDefinitionData,
    WaterSewageDefinitionData,
    HeatingDefinitionData,
    FenceDefinitionData,
    FootBridgeDefinitionData,
    RoadTunnelDefinitionData,
    FactoryConnectionDefinitionData,
    ConveyorDefinitionData,
    IndustrialPipeDefinitionData,
    CablewayDefinitionData,
    AirportDefinitionData>;

struct LoadedAsset {
    AssetKind kind{};
    std::wstring role;
    std::wstring configuredName;
    fs::path absolutePath;
    fs::path c3dRelativePath;
    std::shared_ptr<const std::vector<std::byte>> bytes;
    bool runtimeResource{};
    bool createNativeObject{};
    void* nativeObject{};
    std::optional<MeshLocalBounds> meshLocalBounds;
    bool queryMeshLocalBounds{};
    std::uint32_t textureWidth{};
    std::uint32_t textureHeight{};
    void* blueprintNativeObject{};
    // Present only for registry-level road markings. Zero loads the original
    // DDS; 90 and 180 request an in-memory rotated DDS upload.
    std::optional<std::uint16_t> textureRotationDegrees;
    // When set on a mesh asset, the already-created native material object from
    // the named sibling asset is assigned with C3D_MESH::SetMaterial.
    std::wstring meshMaterialObjectRole;
    // Optional texture-only companion for a procedurally created material.
    // The referenced sibling asset owns the C3D_MATERIAL; this asset supplies
    // the C3D texture activated in the specified TEXTURE_MTL slot.
    std::wstring textureMaterialOwnerRole;
    std::optional<std::uint32_t> textureMaterialSlot;
    // Retain the loaded C3D texture itself instead of wrapping it in a
    // procedurally created material. Used by runtime-selectable texture sets.
    bool retainTextureObject{};
    // Catalogue-only explicit load option; legacy INI assets retain false.
    bool meshMirrorX{};
    // A new immutable mesh instance may reuse an already-loaded material.
    // Never rebind an existing catalogue mesh when selecting an appearance.
    void* meshMaterialOverride{};
    // Retained descriptor identities from the source format. The launcher never
    // passes these values to Core; its preview adapter owns native resources.
    OfflineAssetHandle coreAsset{};
    OfflineAssetHandle coreBlueprint{};
    OfflineAssetHandle meshMaterialHandle{};
    std::uint64_t coreGeneration{};
    // Material descriptor roles in Core's grow/harvest/winter order.
    std::array<std::wstring, 3> seasonalMaterialRoles{};
};

struct RegistryNativeAssetLoader {
    void* context{};
    bool (*loadDefinition)(void* context, std::wstring_view internalName,
        std::vector<LoadedAsset>& assets, std::wstring& error){};
    bool (*registerLocalization)(void* context, std::wstring_view internalName,
        std::wstring_view displayName, std::int32_t& localizationId,
        std::wstring& error){};
    // Localization is a separate service, not part of the asset adapter.
    // Older injected fixtures may use the shared context for both callbacks.
    void* localizationContext{};
    [[nodiscard]] void* LocalizationContext() const noexcept {
        return localizationContext ? localizationContext : context;
    }
};

struct InfrastructureDefinition {
    InfrastructureDomain domain{};
    DefinitionSource source{};
    InfrastructureIdentity identity{};
    std::wstring internalName;
    std::wstring displayName;
    std::int32_t localizationId{};
    InfrastructureIcon icon;
    std::wstring category;
    std::wstring subcategory;
    std::wstring researchId;
    std::optional<int> requiredYear;
    bool disabled{};
    bool placeable{true};
    fs::path definitionFile;
    fs::path definitionDirectory;
    std::vector<ConstructionPhase> construction;
    InfrastructureDomainData domainData;
    std::vector<Directive> directives;
    // Parallel-snap grouping only; does not grant endpoint compatibility.
    InfrastructureSnapGroup snapGroup{InfrastructureSnapGroup::TerrainFollowing};
    // Shared definition metadata; construction consumers apply this explicitly.
    float costBuildModify{1.0f};
    // Explicit game-native replacement policy, independent of folder origin.
    bool isNative{};
    // Optional collection metadata, owned by the current registry generation.
    std::wstring collectionName;
    std::int32_t collectionLocalizationId{};
    InfrastructureIcon collectionIcon;
    // Explicit instant completion metadata; registry-only domains do not yet
    // dispatch construction recipes. Missing industrial recipes are NOT free.
    bool instantConstruction{};
    StructureProperties structure;
};

struct RegistryIssue {
    fs::path file;
    std::size_t line{};
    std::wstring message;
    RegistryIssueSeverity severity{RegistryIssueSeverity::Error};
};

struct RegistryBuildPaths {
    fs::path configRoot;
    fs::path stateRoot;
    fs::path vfxRoot;
    fs::path mediaRoot;
    fs::path cacheRoot;
};

struct RegistryBuildResult;

struct BuilderConstant {
    std::wstring key;
    double value{};
};

// Reads just the optional builder tuning for previews that have no catalogue or road definition.
[[nodiscard]] std::vector<BuilderConstant> ReadBuilderConstantOverrides(
    const fs::path& path, std::vector<RegistryIssue>& issues);

class InfrastructureRegistry final {
public:
    InfrastructureRegistry() = default;
    InfrastructureRegistry(InfrastructureRegistry&&) noexcept = default;
    InfrastructureRegistry& operator=(InfrastructureRegistry&&) noexcept = default;
    InfrastructureRegistry(const InfrastructureRegistry&) = delete;
    InfrastructureRegistry& operator=(const InfrastructureRegistry&) = delete;

    [[nodiscard]] std::span<const InfrastructureDefinition> Definitions() const noexcept;
    [[nodiscard]] std::span<const ConnectionTypeDefinition> ConnectionTypes() const noexcept;
    // All returned views/pointers borrow this immutable registry generation.
    // Name lookup is case-insensitive and allocation-free; unknown keys return null.
    [[nodiscard]] const ConnectionTypeDefinition* FindConnectionType(std::wstring_view internalName) const noexcept;
    // The same kind lookup serves native and configured connections.
    [[nodiscard]] const ConnectionTypeDefinition* FindConnectionType(std::uint32_t kind) const noexcept;
    [[nodiscard]] std::span<const RailClassDefinition> RailClasses() const noexcept;
    [[nodiscard]] std::span<const VehicleGroupDefinition> VehicleGroups() const noexcept;   // first-appearance order
    [[nodiscard]] std::span<const RoadLineDefinition> RoadLines() const noexcept;
    [[nodiscard]] std::span<const RoadMarkingDefinition> RoadMarkings() const noexcept;
    [[nodiscard]] std::span<const ToolAdditionDefinition> ToolAdditions() const noexcept;
    [[nodiscard]] std::span<const std::wstring> DisabledToolNames() const noexcept;
    // FIX_ROUND_2.md C9.5: the Error issues of this build whose file lies under the Roads, RoadBridges, RoadTunnels,
    // Footpaths, FootBridges or FootTunnels root. The load step converts missing road types to mud only while it is 0.
    [[nodiscard]] std::size_t RoadFamilyRejects() const noexcept { return roadFamilyRejects_; }
    [[nodiscard]] std::span<const BuilderConstant> BuilderConstants() const noexcept {
        return builderConstants_;
    }
    // Allocation-free, case-insensitive key lookup (without the INI '$').
    [[nodiscard]] std::optional<std::size_t> FindBuilderConstantIndex(
        std::wstring_view key) const noexcept;
    [[nodiscard]] std::optional<double> GetBuilderConstant(
        std::wstring_view key) const noexcept;
    // Hot path: resolve the key once, then use this bounds-checked vector read.
    // Indices belong to this snapshot only; resolve again after a generation change.
    [[nodiscard]] std::optional<double> GetBuilderConstant(std::size_t index) const noexcept {
        return index < builderConstants_.size()
            ? std::optional<double>{builderConstants_[index].value} : std::nullopt;
    }
    [[nodiscard]] const std::shared_ptr<const CatalogueAssetRegistry>& CatalogueAssets() const noexcept {
        return catalogueAssets_;
    }
    [[nodiscard]] std::span<const FamilyProfileValues> FamilyProfiles() const noexcept {
        return familyProfiles_;
    }
    [[nodiscard]] const FamilyProfileValues* FindFamilyProfile(
        InfrastructureDomain domain) const noexcept {
        const auto index = static_cast<std::size_t>(domain);
        return index < familyProfiles_.size() ? &familyProfiles_[index] : nullptr;
    }
    // Local definition meshes only; catalogue resources retain their own
    // immutable bounds. The returned pointer borrows this registry generation.
    [[nodiscard]] const MeshLocalBounds* FindMeshBounds(const C3D_MESH* mesh) const noexcept {
        const auto found = meshBounds_.find(mesh);
        return found != meshBounds_.end() ? &found->second : nullptr;
    }
    [[nodiscard]] const InfrastructureDefinition* Find(std::wstring_view internalName) const noexcept;
    [[nodiscard]] const InfrastructureDefinition* Find(InfrastructureIdentity identity) const noexcept;
    // Road/footpath managers: ground, bridge and tunnel lane layouts. Missing
    // definitions or definitions without lanes return an empty view. No copies.
    // The view borrows this snapshot; do not retain it across C3D generations.
    [[nodiscard]] std::span<const LaneDefinition> GetLanes(
        InfrastructureIdentity identity) const noexcept;
    // Source-compatible road-manager (0) convenience overload.
    [[nodiscard]] std::span<const LaneDefinition> GetLanes(
        int mainType, int subType) const noexcept;
    [[nodiscard]] std::vector<const InfrastructureDefinition*> FindAll(
        std::optional<int> manager, std::optional<int> mainType,
        std::optional<int> subType) const;
    [[nodiscard]] const RailClassDefinition* FindRailClass(
        std::wstring_view internalName) const noexcept;
    // A class name that is not a $VEHICLE_GROUP (HSR, CONVENTIONAL_WOOD, ...) returns null.
    [[nodiscard]] const VehicleGroupDefinition* FindVehicleGroup(
        std::wstring_view name) const noexcept;
    [[nodiscard]] const RoadLineDefinition* FindRoadLine(
        std::wstring_view internalName) const noexcept;
    [[nodiscard]] const RoadMarkingDefinition* FindRoadMarking(
        std::wstring_view semanticName, std::uint16_t rotationDegrees) const;

private:
    struct CaseInsensitiveKeyHash {
        using is_transparent = void;
        static constexpr wchar_t Fold(wchar_t value) noexcept {
            return value >= L'a' && value <= L'z'
                ? static_cast<wchar_t>(value - L'a' + L'A') : value;
        }
        std::size_t operator()(std::wstring_view key) const noexcept {
            std::uint64_t value = 14695981039346656037ull;
            for (const auto character : key) {
                value ^= static_cast<std::uint64_t>(Fold(character));
                value *= 1099511628211ull;
            }
            return static_cast<std::size_t>(value);
        }
    };
    struct CaseInsensitiveKeyEqual {
        using is_transparent = void;
        bool operator()(std::wstring_view left, std::wstring_view right) const noexcept {
            if (left.size() != right.size()) return false;
            for (std::size_t index = 0; index < left.size(); ++index)
                if (CaseInsensitiveKeyHash::Fold(left[index]) != CaseInsensitiveKeyHash::Fold(right[index]))
                    return false;
            return true;
        }
    };
    struct NameHash {
        using is_transparent = void;
        std::size_t operator()(std::wstring_view name) const noexcept {
            return std::hash<std::wstring_view>{}(name);
        }
    };
    friend RegistryBuildResult BuildInfrastructureRegistry(
        const RegistryBuildPaths& paths, bool writeIdentityLedgers,
        const RegistryNativeAssetLoader* nativeAssetLoader,
        std::shared_ptr<const CatalogueAssetRegistry> catalogueAssets);
    std::shared_ptr<const CatalogueAssetRegistry> catalogueAssets_;
    std::vector<InfrastructureDefinition> definitions_;
    std::vector<ConnectionTypeDefinition> connectionTypes_;
    std::unordered_map<std::wstring, std::size_t,
        CaseInsensitiveKeyHash, CaseInsensitiveKeyEqual> connectionTypesByName_;
    std::unordered_map<std::uint32_t, std::size_t> connectionTypesByKind_;
    std::vector<RailClassDefinition> railClasses_;
    std::vector<VehicleGroupDefinition> vehicleGroups_;
    std::vector<RoadLineDefinition> roadLines_;
    std::vector<RoadMarkingDefinition> roadMarkings_;
    std::vector<ToolAdditionDefinition> toolAdditions_;
    std::vector<std::wstring> disabledToolNames_;
    std::unordered_map<std::wstring, std::size_t, NameHash, std::equal_to<>> byName_;
    std::unordered_map<std::uint64_t, std::size_t> byIdentity_;
    std::unordered_map<std::wstring, std::size_t> railClassesByName_;
    std::unordered_map<std::wstring, std::size_t> vehicleGroupsByName_;  // key uppercase
    std::unordered_map<std::wstring, std::size_t> roadLinesByName_;
    std::unordered_map<std::wstring, std::size_t> roadMarkingsByNameAndRotation_;
    std::array<FamilyProfileValues,
        static_cast<std::size_t>(InfrastructureDomain::FootTunnels) + 1> familyProfiles_{};
    std::unordered_map<const C3D_MESH*, MeshLocalBounds> meshBounds_;
    std::vector<BuilderConstant> builderConstants_;
    std::unordered_map<std::wstring, std::size_t,
        CaseInsensitiveKeyHash, CaseInsensitiveKeyEqual> builderConstantsByKey_;
    std::size_t roadFamilyRejects_{};
};

struct RegistryBuildResult {
    std::shared_ptr<const InfrastructureRegistry> registry;
    std::vector<RegistryIssue> issues;
    std::size_t discovered{};
    std::size_t accepted{};
    std::size_t disabled{};
    std::size_t identitiesAdded{};
    std::size_t nativeAssetsLoaded{};
    bool stateWritten{};
};

[[nodiscard]] RegistryBuildResult BuildInfrastructureRegistry(
    const RegistryBuildPaths& paths, bool writeIdentityLedgers,
    const RegistryNativeAssetLoader* nativeAssetLoader,
    std::shared_ptr<const CatalogueAssetRegistry> catalogueAssets);

[[nodiscard]] std::wstring_view DomainName(InfrastructureDomain domain) noexcept;

}  // namespace wo_infrastructure::registry
