#pragma once
#include <optional>

#include "router/traffic/traffic_policy_types.h"

#include <array>
#include <atomic>
#include <cstdint>
#include <limits>
#include <memory>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::geometry_probe { struct RoadProbeLayer; }

namespace wo_infrastructure::builder::segment_ownership {

using WorldLaneId = std::uint64_t;
using WorldLanePortId = std::uint64_t;
using WorldLaneEndpointId = std::uint64_t;
using WorldSegmentId = std::uint64_t;
using TrafficCategoryId = std::uint32_t;
using ManagedLayerId = std::uint64_t;
using ManagedRepeatedObjectId = std::uint64_t;

inline constexpr std::uint32_t NoLaneIndex =
    std::numeric_limits<std::uint32_t>::max();
inline constexpr std::uint32_t NoNativeSampleIndex =
    std::numeric_limits<std::uint32_t>::max();
inline constexpr WorldLanePortId NoLanePort = 0;
inline constexpr WorldLaneEndpointId NoLaneEndpoint = 0;

struct ManagedLaneEndpoint;
using ManagedLaneEndpointPtr = std::shared_ptr<ManagedLaneEndpoint>;

struct ManagedFloat3 {
    float x{};
    float y{};
    float z{};
};

enum class ManagedLaneDirection : std::uint8_t {
    None,
    Both,
    AToB,
    BToA,
};

enum class ManagedLaneFeature : std::uint32_t {
    None = 0,
    Divider = 1U << 0,
    Tram = 1U << 1,
    Trolley = 1U << 2,
};

// Physical users supported by this lane. The capability enum is declared by
// the endpoint layer; storing its bits here keeps the segment model acyclic.
using ManagedLaneCapabilityBits = std::uint64_t;

constexpr ManagedLaneFeature operator|(const ManagedLaneFeature left,
    const ManagedLaneFeature right) noexcept {
    return static_cast<ManagedLaneFeature>(
        static_cast<std::uint32_t>(left) |
        static_cast<std::uint32_t>(right));
}

constexpr bool HasFeature(const ManagedLaneFeature value,
    const ManagedLaneFeature feature) noexcept {
    return (static_cast<std::uint32_t>(value) &
        static_cast<std::uint32_t>(feature)) != 0;
}

// A lane is a physical strip ordered left-to-right while looking from the
// segment's A endpoint toward B. Category IDs are resolved by the registry
// integration layer; this tail deliberately stores no parser strings.
struct ManagedLane {
    WorldLaneId id{};
    std::uint32_t definitionLaneIndex{};
    ManagedLaneDirection direction{ManagedLaneDirection::None};
    // An explicit tool edit survives regeneration from the road definition.
    bool directionEdited{};
    ManagedLaneDirection registryDirection{ManagedLaneDirection::None};
    // For authored one-way roads, the native persisted direction records draw
    // order. registryDirection above is the registry's normalised direction (D1: an authored
    // one-way lane is A_TO_B whatever its $DIRECTION token); no saved state reads it.
    ManagedLaneDirection constructionDirection{ManagedLaneDirection::None};
    bool directionFollowsRegistry{};
    bool oneWayMarkingsEnabled{};
    bool supportsRoadMarkings{true};
    // Continuous distance coordinate inherited through splits, independent of travel.
    float markingOriginMeters{};
    float markingStationSign{1.0f};
    ManagedLaneFeature features{ManagedLaneFeature::None};
    ManagedLaneCapabilityBits capabilityBits{};
    float widthMeters{};
    float centerOffsetMeters{};
    float maximumSpeedKmh{};
    // Fraction of base walking speed a pedestrian achieves on this lane's
    // surface (registry $MAX_WALKING_SPEED percent / 100). 1.0 = full speed.
    float walkingSpeedFactor{1.0f};
    WorldLanePortId endpointAPort{NoLanePort};
    WorldLanePortId endpointBPort{NoLanePort};
    // Stable shared lane-boundary objects. Adjacent segment lanes meeting the
    // same physical parent endpoint may reference the same object.
    ManagedLaneEndpointPtr endpointA;
    ManagedLaneEndpointPtr endpointB;
    std::vector<TrafficCategoryId> supports;
    std::vector<TrafficCategoryId> crossing;
    std::vector<TrafficCategoryId> allowedLongitudinal;
    std::vector<TrafficCategoryId> allowedCrossing;
    std::vector<ManagedFloat3> centerline;
    traffic::LaneConditions conditions;
    bool accessEdited{};
    std::vector<TrafficCategoryId> registryAllowedLongitudinal, registryAllowedCrossing;
    // Original closed registry vocabulary, retained for v3 save fingerprints.
    std::vector<TrafficCategoryId> authoredSupports, authoredCrossing;
};

enum class ManagedRenderLayerKind : std::uint8_t {
    Foundation,
    LaneSurface,
    Line,
    Overlay,
    Rail,
    Sleeper,
    Ballast,
    Wire,
    TunnelTube,
    PipeRibbon,
    Detail,
    Auxiliary,
    RoadMarking,
};

enum class ManagedRenderContext : std::uint32_t {
    None = 0,
    Finished = 1U << 0,
    Construction = 1U << 1,
    Blueprint = 1U << 2,
    Preview = 1U << 3,
    Underground = 1U << 4,
};

constexpr ManagedRenderContext operator|(const ManagedRenderContext left,
    const ManagedRenderContext right) noexcept {
    return static_cast<ManagedRenderContext>(
        static_cast<std::uint32_t>(left) |
        static_cast<std::uint32_t>(right));
}

enum class ManagedConstructionRevealMode : std::uint8_t {
    EntireLayer,
    ElementRange,
};

// Opaque native resources are stable heap objects. Their C3D destructors must
// not be replaced by byte copies, so the managed collection owns them through
// a move-only handle and a domain-supplied noexcept release adapter.
class ManagedNativeResource final {
public:
    using ReleaseFn = void (*)(void* context, void* resource) noexcept;

    ManagedNativeResource() noexcept = default;
    ManagedNativeResource(void* resource, void* context,
        ReleaseFn release) noexcept;
    ~ManagedNativeResource() noexcept;

    ManagedNativeResource(const ManagedNativeResource&) = delete;
    ManagedNativeResource& operator=(const ManagedNativeResource&) = delete;
    ManagedNativeResource(ManagedNativeResource&& other) noexcept;
    ManagedNativeResource& operator=(ManagedNativeResource&& other) noexcept;

    [[nodiscard]] void* Get() const noexcept;
    [[nodiscard]] explicit operator bool() const noexcept;
    [[nodiscard]] void* Release() noexcept;
    void Reset(void* resource = nullptr, void* context = nullptr,
        ReleaseFn release = nullptr) noexcept;

private:
    void* resource_{};
    void* context_{};
    ReleaseFn release_{};
};

// A road can publish validated CPU lanes before C3D accepts its drawing data.
// A successful retry fills this one-way slot; topology and layer metadata do
// not change. Policy copies share the slot just as they share resource owners.
struct ManagedDeferredRoadGeometry final {
    struct Ready final {
        ManagedNativeResource geometry;
        std::uint32_t elementCount{};
    };
    std::atomic<std::shared_ptr<const Ready>> ready;
};

// All generated ribbons use the same collection. A surface, marking, tram
// overlay, rail, wire, or pipe differs by role and source lanes rather than by
// occupying a fixed native segment slot.
struct ManagedRenderLayer {
    ManagedLayerId id{};
    ManagedRenderLayerKind kind{ManagedRenderLayerKind::Auxiliary};
    std::vector<std::uint32_t> sourceLaneIndices;
    ManagedNativeResource geometry;
    std::shared_ptr<ManagedDeferredRoadGeometry> deferredGeometry;
    // Immutable CPU input for logical ribbon cuts; shares the existing probe
    // representation rather than rebuilding registry geometry or UVs.
    std::shared_ptr<const geometry_probe::RoadProbeLayer> sourceGeometry;
    void* material{};  // Borrowed C3D material; definition assets outlive segments.
    void* blueprintMaterial{};  // Borrowed registry-generation material variant.
    // Native AppendRenderRecord count. For generated triangle strips this is
    // the primitive count (uploaded vertex count minus two).
    std::uint32_t elementCount{};
    std::uint32_t firstElement{};
    std::uint8_t primitiveOrAuxMode{};
    std::int32_t renderState{-1};
    std::array<float, 4> overrideValue{};
    // Registry geometry measurements used when this layer is continued into
    // managed junction geometry. They are independent of the owning lane's
    // full width (for example an overhead wire or narrow marking ribbon).
    float widthMeters{};
    float longitudinalRepeatMeters{1.0f};
    float verticalOffsetMeters{};
    // Registry road-line placement and pattern. Non-line layers leave these
    // values at their defaults.
    float centerOffsetMeters{};
    bool dashed{};
    float stripeLengthMeters{};
    float gapLengthMeters{};
    ManagedRenderContext contexts{ManagedRenderContext::Finished};
    ManagedConstructionRevealMode revealMode{
        ManagedConstructionRevealMode::EntireLayer};
    std::uint32_t constructionChannel{};
};

enum class ManagedRepeatedObjectKind : std::uint8_t {
    GenericMesh,
    Light,
};
enum class ManagedBridgeSide : std::uint8_t { None, Left, Right };

// World frame of a native bridge piece's node (bridge_D A1): T(0) and the
// scaled axes axis_k = T(e_k) - T(0) of its PRS, plus the mesh's local box.
// Lets a lane-merge trim narrow or shorten a piece by its real footprint
// (managed_piece_refit.h). Derived at import; never serialized.
struct ManagedNativePieceFrame {
    ManagedFloat3 origin, axisX, axisY, axisZ;
    float minX{}, maxX{}, minZ{}, maxZ{};
};

struct ManagedRepeatedObject {
    ManagedRepeatedObjectId id{};
    std::uint32_t definitionObjectIndex{};
    ManagedRepeatedObjectKind kind{ManagedRepeatedObjectKind::GenericMesh};
    void* mesh{};  // Borrowed C3D mesh; definition assets outlive segments.
    ManagedNativeResource node;
    ManagedFloat3 worldPosition;
    ManagedFloat3 forward;
    ManagedFloat3 scale{1.0f, 1.0f, 1.0f};
    float additionalYawDegrees{};
    std::array<std::byte, 0xC0> nativeNode{};
    bool hasNativeNode{};
    // Native structural collection uses the bridge bucket, not accessories.
    bool nativeBridgeStructure{};
    std::uint32_t constructionChannel{1};
    // Original road sample station before lateral/vertical placement offsets.
    // Native bridge structural nodes have no roadside repeat station.
    float roadSampleStation{-1.0f};
    float roadLateralOffsetMeters{};
    // Side pieces retain their parent span's reveal position without adding
    // independent construction steps. Index is into this content's objects.
    std::size_t constructionParentIndex{std::numeric_limits<std::size_t>::max()};
    ManagedBridgeSide bridgeSide{ManagedBridgeSide::None};
    // Full transformed side-mesh extent along the road, in horizontal metres.
    // Derived with the native PRS at content publication; never serialized.
    std::optional<std::array<float, 2>> bridgeSpanMeters;
    // World origin of an imported native bridge node, read from its native
    // PRS at import. CloneStoredNode copies the node bytes only, so
    // worldPosition stays unset for native deck/pillar/accessory pieces (only
    // OffsetClonedSide writes it for walls). Derived; never serialized.
    std::optional<ManagedFloat3> nativeOrigin;
    // Native frame of a deck span (structure record tag 0) or a cloned side
    // wall (after OffsetClonedSide); unset for pillars, accessories, registry
    // repeats and any PRS that is not an upright scaled rotation. Runtime only.
    std::optional<ManagedNativePieceFrame> nativeFrame;
};

// These are generated world-space emission points. A single repeated light
// object may own any number of them; the definition keeps their local offsets.
struct ManagedLightPoint {
    ManagedRepeatedObjectId repeatedObjectId{};
    ManagedFloat3 worldPosition;
    float radius{};
    // Generated receiving surface, separate from the elevated lamp head.
    // Native terrain sampling can raise this onto roadside terrain.
    ManagedFloat3 surfacePosition;
    ManagedFloat3 surfaceNormal{0.0f, 1.0f, 0.0f};
    // The registry lamp's RGB (0..255, white when the catalogue gives none): head glow and ground patch both take it.
    std::uint8_t red{255}, green{255}, blue{255};
    // The registry lamp's strength (1..5): a factor on its ground patch.
    float strength{1.0f};
};

struct ManagedInfrastructureIdentity {
    std::int32_t manager{-1};
    std::int32_t mainType{};
    std::int32_t subType{};
};

// Rebuilds publish a complete immutable snapshot. Geometry/node resources from
// the previous revision remain alive until every reader releases its snapshot.
struct ManagedSegmentContent final {
    // Normally identity; missing-SHOW fallback can share native phase progress.
    std::array<unsigned,6> constructionProgressSources{0,1,2,3,4,5};
    bool isRoundabout{};
    // Policy-only copies borrow buffers/nodes from this immutable resource owner.
    std::shared_ptr<const ManagedSegmentContent> resourceOwner;
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    ManagedInfrastructureIdentity definitionIdentity;
    std::vector<ManagedFloat3> centerline;
    // One entry per managed centreline sample. Synthesized endpoint samples do
    // not exist in the native segment vector and use NoNativeSampleIndex.
    std::vector<std::uint32_t> nativeSampleIndices;
    std::vector<ManagedLane> lanes;
    std::vector<ManagedRenderLayer> renderLayers;
    std::vector<ManagedRepeatedObject> repeatedObjects;
    std::vector<ManagedLightPoint> lightPoints;
};

using ManagedSegmentContentPtr =
    std::shared_ptr<const ManagedSegmentContent>;

struct ManagedSegmentContentSlot final {
    ManagedSegmentContentSlot() noexcept;
    ~ManagedSegmentContentSlot() noexcept;
    ManagedSegmentContentSlot(const ManagedSegmentContentSlot&) = delete;
    ManagedSegmentContentSlot& operator=(const ManagedSegmentContentSlot&) = delete;

    [[nodiscard]] bool Initialize() noexcept;
    [[nodiscard]] ManagedSegmentContentPtr Snapshot() const noexcept;
    [[nodiscard]] bool Publish(ManagedSegmentContentPtr content) noexcept;
    void Clear() noexcept;

private:
    struct State;
    std::unique_ptr<State> state_;
};

}  // namespace wo_infrastructure::builder::segment_ownership
