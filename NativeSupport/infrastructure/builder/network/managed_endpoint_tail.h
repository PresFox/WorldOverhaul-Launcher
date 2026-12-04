#pragma once

#include "builder/network/managed_segment_tail.h"

#include <cstdint>
#include <limits>
#include <memory>
#include <atomic>
#include <vector>
#include <span>
#include <utility>

namespace wo_infrastructure::builder::segment_ownership {

struct NativeEndpointCompat;
using WorldEndpointId = std::uint64_t;
using ManagedConnectionClassId = std::uint32_t;
using ManagedRouteClassId = std::uint32_t;
using ManagedServiceClassId = std::uint32_t;
using ManagedEndpointTransitionId = std::uint64_t;

inline constexpr std::uint32_t NoManagedClass = 0;

enum class ManagedInfrastructureDomain : std::uint8_t {
    Roads,
    RoadBridges,
    Rails,
    RailBridges,
    Footpaths,
    Electricity,
    WaterSewage,
    Heating,
};

enum class ManagedEndpointSide : std::uint8_t {
    A,
    B,
    External,
};

enum class ManagedEndpointPortKind : std::uint8_t {
    RoadLane,
    FootpathLane,
    RailTrack,
    Electricity,
    Water,
    Sewage,
    Heating,
    Auxiliary,
};

enum class ManagedEndpointTravel : std::uint8_t {
    None = 0,
    Enter = 1U << 0,
    Exit = 1U << 1,
    Cross = 1U << 2,
};

// Capabilities describe what may use a lane endpoint. They deliberately do
// not participate in physical endpoint sharing: a normal road lane and a
// tram-capable road lane can meet physically while the tram movement ends.
enum class ManagedLaneCapability : std::uint64_t {
    None = 0,
    RoadVehicles = 1ull << 0,
    Pedestrians = 1ull << 1,
    Tram = 1ull << 2,
    Trolley = 1ull << 3,
};

constexpr ManagedLaneCapability operator|(const ManagedLaneCapability left,
    const ManagedLaneCapability right) noexcept {
    return static_cast<ManagedLaneCapability>(
        static_cast<std::uint64_t>(left) |
        static_cast<std::uint64_t>(right));
}

constexpr ManagedLaneCapability& operator|=(ManagedLaneCapability& left,
    const ManagedLaneCapability right) noexcept {
    left = left | right;
    return left;
}

constexpr bool HasCapability(const ManagedLaneCapability value,
    const ManagedLaneCapability flag) noexcept {
    return (static_cast<std::uint64_t>(value) &
        static_cast<std::uint64_t>(flag)) != 0;
}

constexpr ManagedEndpointTravel operator|(const ManagedEndpointTravel left,
    const ManagedEndpointTravel right) noexcept {
    return static_cast<ManagedEndpointTravel>(
        static_cast<std::uint8_t>(left) |
        static_cast<std::uint8_t>(right));
}

constexpr bool HasTravel(const ManagedEndpointTravel value,
    const ManagedEndpointTravel flag) noexcept {
    return (static_cast<std::uint8_t>(value) &
        static_cast<std::uint8_t>(flag)) != 0;
}

// One physical connection exposed by an attached segment at this endpoint.
// Lane-capable infrastructure creates one port per lane. Other network
// families can expose one or more typed conduit ports through the same record.
struct ManagedEndpointPort {
    WorldLanePortId id{NoLanePort};
    WorldLaneId laneId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedEndpointPortKind kind{ManagedEndpointPortKind::Auxiliary};
    ManagedEndpointTravel travel{ManagedEndpointTravel::None};
    ManagedLaneDirection laneDirection{ManagedLaneDirection::None};
    ManagedLaneFeature laneFeatures{ManagedLaneFeature::None};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    float widthMeters{};
    float lateralOffsetMeters{};
    float verticalOffsetMeters{};
    ManagedFloat3 worldPosition;
    // First inward lane point used to derive a continuation guide when this
    // shared lane endpoint has exactly one incident port.
    ManagedFloat3 guidePoint;
    float nominalCapacity{};
    std::vector<TrafficCategoryId> supports;
    std::vector<TrafficCategoryId> crossing;
    std::vector<TrafficCategoryId> allowedLongitudinal;
    std::vector<TrafficCategoryId> allowedCrossing;
};

struct ManagedLaneEndpointIncident final {
    WorldSegmentId segmentId{};
    WorldLaneId laneId{};
    WorldLanePortId portId{NoLanePort};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedEndpointSide side{ManagedEndpointSide::External};
    ManagedEndpointTravel travel{ManagedEndpointTravel::None};
    ManagedLaneDirection laneDirection{ManagedLaneDirection::None};
    ManagedLaneFeature laneFeatures{ManagedLaneFeature::None};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    ManagedFloat3 guidePoint;
    std::vector<TrafficCategoryId> supports;
    std::vector<TrafficCategoryId> crossing;
    std::vector<TrafficCategoryId> allowedLongitudinal;
    std::vector<TrafficCategoryId> allowedCrossing;
};

struct ManagedLaneEndpointContent final {
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    // Position is revision-owned because conversion/rebuild may move a lane
    // boundary while preserving the endpoint object's stable identity.
    ManagedFloat3 worldPosition;
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    std::vector<ManagedLaneEndpointIncident> incidents;
};

using ManagedLaneEndpointContentPtr =
    std::shared_ptr<const ManagedLaneEndpointContent>;

// This object has a stable address for its lifetime. The parent native
// endpoint remains the engine-compatible graph endpoint; this object is the
// lane-specific managed boundary layered on top of it.
struct ManagedLaneEndpoint final {
    WorldLaneEndpointId id{NoLaneEndpoint};
    NativeEndpointCompat* parentNativeEndpoint{};
    WorldEndpointId parentEndpointId{};
    ManagedEndpointPortKind kind{ManagedEndpointPortKind::Auxiliary};
    ManagedConnectionClassId connectionClass{NoManagedClass};
    ManagedFloat3 worldPosition;
    std::atomic<ManagedLaneEndpointContentPtr> content;

    [[nodiscard]] ManagedLaneEndpointContentPtr Snapshot() const noexcept {
        return content.load(std::memory_order_acquire);
    }
    void Publish(ManagedLaneEndpointContentPtr value) noexcept {
        content.store(std::move(value), std::memory_order_release);
    }
};

// Registry-derived state for one segment meeting this endpoint. Every string
// class from the registry is resolved to a generation-local numeric ID before
// publication; this snapshot never retains parser strings or definition
// pointers.
struct ManagedEndpointAttachment {
    WorldSegmentId segmentId{};
    ManagedInfrastructureIdentity definitionIdentity;
    ManagedInfrastructureDomain domain{ManagedInfrastructureDomain::Roads};
    ManagedEndpointSide side{ManagedEndpointSide::External};
    ManagedConnectionClassId connectionClass{NoManagedClass};
    ManagedRouteClassId routeClass{NoManagedClass};
    ManagedServiceClassId serviceClass{NoManagedClass};
    float endpointLateralScale{1.0f};
    float minimumConnectionAngleRadians{};
    float maximumConnectionAngleRadians{};
    bool hasConnectionAngleRange{};
    float gaugeMeters{};
    float trackWidthMeters{};
    std::uint32_t powerMode{};
    std::uint32_t networkKind{};
    std::vector<ManagedEndpointPort> ports;
    // Physical approach frame; the native endpoint position remains the
    // shared graph hub and is not an authoritative approach origin.
    ManagedFloat3 approachOrigin;
    ManagedFloat3 inwardGuide;
    bool hasExplicitOrigin{};
};

enum class ManagedJunctionBindingKind : std::uint8_t {
    EndpointAlignment,
    InteriorAttachment,
    SplitContinuation,
};

struct ManagedJunctionLaneRef {
    WorldSegmentId segmentId{};
    ManagedEndpointSide side{ManagedEndpointSide::External};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
};

// Physical correspondence, independent of current traffic direction. Runtime
// port IDs may change on rebuild; resolve these references against the same
// immutable junction snapshot. Save code must remap segment IDs on load.
struct ManagedJunctionLanePair {
    ManagedJunctionLaneRef first;
    ManagedJunctionLaneRef second;
};

struct ManagedJunctionBinding {
    std::uint64_t id{};
    ManagedJunctionBindingKind kind{ManagedJunctionBindingKind::EndpointAlignment};
    std::uint64_t registryGeneration{};
    std::vector<ManagedJunctionLanePair> lanes;
};

// Historical split selection, not a lane-to-lane turning permission. References
// name the resulting approaches; sample index/revision describe the source at
// click time, before native splitting changed its sample buffer.
struct ManagedInteriorConnection {
    ManagedJunctionLaneRef retained;
    ManagedJunctionLaneRef continuation;
    WorldSegmentId branchSegment{};
    ManagedEndpointSide branchSide{ManagedEndpointSide::External};
    std::uint64_t registryGeneration{};
    std::uint64_t sourceRevision{};
    std::uint32_t sourceSample{};
    ManagedFloat3 centerlinePosition;
    ManagedFloat3 clickedPosition; // difference from centerline is lateral offset
};

enum class ManagedEndpointMovement : std::uint8_t {
    Continue,
    Left,
    Right,
    UTurn,
    Merge,
    Diverge,
    Crossing,
    Transfer,
};

// Generated graph topology is published with the same endpoint snapshot as
// its registry-derived ports, preventing readers from combining revisions.
struct ManagedEndpointTransition {
    ManagedEndpointTransitionId id{};
    WorldLanePortId fromPort{NoLanePort};
    WorldLanePortId toPort{NoLanePort};
    ManagedEndpointMovement movement{ManagedEndpointMovement::Continue};
    float traversalCost{};
    std::vector<TrafficCategoryId> allowedCategories;
};

struct ManagedEndpointContent final {
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    ManagedFloat3 worldPosition;
    std::vector<ManagedEndpointAttachment> attachments;
    std::vector<ManagedLaneEndpointPtr> laneEndpoints;
    std::vector<ManagedEndpointTransition> transitions;
    // Empty on adopted native junctions: absence is not inferred connectivity.
    std::vector<ManagedJunctionBinding> bindings;
    std::vector<ManagedInteriorConnection> interiorConnections;
};

[[nodiscard]] const ManagedEndpointPort* ResolveJunctionLane(
    const ManagedEndpointContent& junction,
    const ManagedJunctionLaneRef& lane) noexcept;

[[nodiscard]] bool ResolveJunctionApproachOrigin(
    const ManagedEndpointContent& junction, WorldSegmentId segmentId,
    ManagedEndpointSide side, ManagedFloat3& origin) noexcept;

[[nodiscard]] bool IsValidJunctionBinding(const ManagedEndpointContent& junction,
    const ManagedJunctionBinding& binding) noexcept;
[[nodiscard]] bool IsValidInteriorConnection(const ManagedEndpointContent& junction,
    const ManagedInteriorConnection& connection) noexcept;

// Call after an approach is removed/rebuilt and before snapshot publication.
void PruneInvalidJunctionBindings(ManagedEndpointContent& junction) noexcept;

// Rebuilds the shared lane-boundary view from per-segment ports while reusing
// matching objects from the previous immutable endpoint snapshot.
[[nodiscard]] bool RebuildManagedLaneEndpoints(
    NativeEndpointCompat* parentEndpoint, WorldEndpointId parentEndpointId,
    const ManagedEndpointContent* previous,
    ManagedEndpointContent& next) noexcept;

[[nodiscard]] ManagedLaneEndpointPtr FindLaneEndpointByPort(
    const ManagedEndpointContent& content, WorldLanePortId portId) noexcept;

[[nodiscard]] ManagedLaneCapability DeriveManagedLaneCapabilities(
    const ManagedEndpointPort& port) noexcept;
// The registry preserves CROSSING ALL as a wildcard category token.
[[nodiscard]] bool HasAllTrafficCategories(
    std::span<const TrafficCategoryId> categories) noexcept;

using ManagedEndpointContentPtr =
    std::shared_ptr<const ManagedEndpointContent>;

struct ManagedEndpointContentSlot final {
    ManagedEndpointContentSlot() noexcept;
    ~ManagedEndpointContentSlot() noexcept;
    ManagedEndpointContentSlot(const ManagedEndpointContentSlot&) = delete;
    ManagedEndpointContentSlot& operator=(
        const ManagedEndpointContentSlot&) = delete;

    [[nodiscard]] bool Initialize() noexcept;
    [[nodiscard]] ManagedEndpointContentPtr Snapshot() const noexcept;
    [[nodiscard]] bool Publish(ManagedEndpointContentPtr content) noexcept;
    void Clear() noexcept;

private:
    struct State;
    std::unique_ptr<State> state_;
};

}  // namespace wo_infrastructure::builder::segment_ownership
