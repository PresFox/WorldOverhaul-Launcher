#include "builder/network/managed_endpoint_tail.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cwctype>
#include <string_view>
#include <utility>

namespace wo_infrastructure::builder::segment_ownership {
namespace {

std::atomic<WorldLaneEndpointId> g_nextLaneEndpointId{1};
constexpr float LaneEndpointMergeToleranceMeters = 0.25f;

TrafficCategoryId CategoryId(const std::wstring_view value) noexcept {
    std::uint32_t hash = 2166136261u;
    for (const auto character : value) {
        const auto folded = static_cast<std::uint16_t>(std::towupper(character));
        hash ^= folded & 0xffu;
        hash *= 16777619u;
        hash ^= folded >> 8u;
        hash *= 16777619u;
    }
    return hash ? hash : 1u;
}

bool Contains(const std::vector<TrafficCategoryId>& values,
    const TrafficCategoryId value) noexcept {
    return std::binary_search(values.begin(), values.end(), value);
}

ManagedLaneCapability DeriveCapabilities(
    const ManagedEndpointPort& port) noexcept {
    auto result = port.capabilities;
    if (HasAllTrafficCategories(port.supports))
        result |= ManagedLaneCapability::RoadVehicles | ManagedLaneCapability::Pedestrians |
            ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley;
    static const auto road = CategoryId(L"ROAD_VEHICLES");
    static const auto vehicles = CategoryId(L"VEHICLES");
    static const auto pedestrian = CategoryId(L"PEDESTRIAN");
    static const auto pedestrians = CategoryId(L"PEDESTRIANS");
    static const auto trams = CategoryId(L"TRAMS");
    static const auto trolleybuses = CategoryId(L"TROLLEYBUSES");
    if (Contains(port.supports, road) || Contains(port.supports, vehicles))
        result |= ManagedLaneCapability::RoadVehicles;
    if (Contains(port.supports, pedestrian) ||
        Contains(port.supports, pedestrians))
        result |= ManagedLaneCapability::Pedestrians;
    if (Contains(port.supports, trams) ||
        HasFeature(port.laneFeatures, ManagedLaneFeature::Tram))
        result |= ManagedLaneCapability::Tram;
    if (Contains(port.supports, trolleybuses) ||
        HasFeature(port.laneFeatures, ManagedLaneFeature::Trolley))
        result |= ManagedLaneCapability::Trolley;
    return result;
}

bool SamePosition(const ManagedFloat3& left,
    const ManagedFloat3& right) noexcept {
    const float dx = left.x - right.x;
    const float dy = left.y - right.y;
    const float dz = left.z - right.z;
    return dx * dx + dy * dy + dz * dz <=
        LaneEndpointMergeToleranceMeters * LaneEndpointMergeToleranceMeters;
}

bool Compatible(const ManagedLaneEndpoint& endpoint,
    const ManagedEndpointPortKind kind,
    const ManagedConnectionClassId connectionClass,
    const ManagedFloat3& position) noexcept {
    const auto content = endpoint.Snapshot();
    const auto& currentPosition = content ? content->worldPosition :
        endpoint.worldPosition;
    return endpoint.kind == kind &&
        endpoint.connectionClass == connectionClass &&
        SamePosition(currentPosition, position);
}

}  // namespace

const ManagedEndpointPort* ResolveJunctionLane(
    const ManagedEndpointContent& junction,
    const ManagedJunctionLaneRef& lane) noexcept {
    if (!lane.segmentId || lane.side == ManagedEndpointSide::External ||
        lane.definitionLaneIndex == NoLaneIndex) return nullptr;
    for (const auto& approach : junction.attachments) {
        if (approach.segmentId != lane.segmentId || approach.side != lane.side)
            continue;
        for (const auto& port : approach.ports) {
            if (port.definitionLaneIndex == lane.definitionLaneIndex)
                return &port;
        }
    }
    return nullptr;
}

bool ResolveJunctionApproachOrigin(const ManagedEndpointContent& junction,
    const WorldSegmentId segmentId, const ManagedEndpointSide side,
    ManagedFloat3& origin) noexcept {
    if (!segmentId || side == ManagedEndpointSide::External) return false;
    for (const auto& approach : junction.attachments) {
        if (approach.segmentId != segmentId || approach.side != side ||
            !approach.hasExplicitOrigin) continue;
        const auto& value = approach.approachOrigin;
        if (!std::isfinite(value.x) || !std::isfinite(value.y) ||
            !std::isfinite(value.z)) return false;
        origin = value;
        return true;
    }
    return false;
}

bool IsValidJunctionBinding(const ManagedEndpointContent& junction,
    const ManagedJunctionBinding& binding) noexcept {
    if (!binding.id || binding.lanes.empty() ||
        binding.registryGeneration != junction.registryGeneration) return false;
    const auto sameLane = [](const ManagedJunctionLaneRef& a,
        const ManagedJunctionLaneRef& b) {
        return a.segmentId == b.segmentId && a.side == b.side &&
            a.definitionLaneIndex == b.definitionLaneIndex;
    };
    for (std::size_t i = 0; i < binding.lanes.size(); ++i) {
        const auto& pair = binding.lanes[i];
        if (pair.first.segmentId == pair.second.segmentId &&
            pair.first.side == pair.second.side) return false;
        if (!ResolveJunctionLane(junction, pair.first) ||
            !ResolveJunctionLane(junction, pair.second)) return false;
        for (std::size_t j = 0; j < i; ++j) {
            const auto& previous = binding.lanes[j];
            if ((sameLane(pair.first, previous.first) &&
                 sameLane(pair.second, previous.second)) ||
                (sameLane(pair.first, previous.second) &&
                 sameLane(pair.second, previous.first))) return false;
        }
    }
    return true;
}

void PruneInvalidJunctionBindings(ManagedEndpointContent& junction) noexcept {
    std::erase_if(junction.bindings, [&](const auto& binding) {
        return !IsValidJunctionBinding(junction, binding);
    });
    std::erase_if(junction.interiorConnections,[&](const auto& connection) {
        return !IsValidInteriorConnection(junction,connection);
    });
}

bool IsValidInteriorConnection(const ManagedEndpointContent& junction,
    const ManagedInteriorConnection& connection) noexcept {
    if(connection.registryGeneration!=junction.registryGeneration || !connection.sourceRevision ||
        connection.sourceSample==UINT32_MAX || connection.retained.side!=ManagedEndpointSide::B ||
        connection.continuation.side!=ManagedEndpointSide::A ||
        (connection.branchSide!=ManagedEndpointSide::A && connection.branchSide!=ManagedEndpointSide::B) ||
        connection.retained.segmentId==connection.continuation.segmentId ||
        connection.branchSegment==connection.retained.segmentId ||
        connection.branchSegment==connection.continuation.segmentId ||
        connection.retained.definitionLaneIndex!=connection.continuation.definitionLaneIndex ||
        !ResolveJunctionLane(junction,connection.retained) || !ResolveJunctionLane(junction,connection.continuation)) return false;
    for(const auto* point:{&connection.centerlinePosition,&connection.clickedPosition})
        if(!std::isfinite(point->x) || !std::isfinite(point->y) || !std::isfinite(point->z)) return false;
    const ManagedEndpointAttachment* retained{};
    const ManagedEndpointAttachment* continuation{};
    for(const auto& approach:junction.attachments) {
        if(approach.segmentId==connection.retained.segmentId && approach.side==connection.retained.side) retained=&approach;
        if(approach.segmentId==connection.continuation.segmentId && approach.side==connection.continuation.side) continuation=&approach;
    }
    if(!retained || !continuation || retained->definitionIdentity.manager!=continuation->definitionIdentity.manager ||
        retained->definitionIdentity.mainType!=continuation->definitionIdentity.mainType ||
        retained->definitionIdentity.subType!=continuation->definitionIdentity.subType) return false;
    return std::any_of(junction.attachments.begin(),junction.attachments.end(),[&](const auto& approach) {
        return approach.segmentId==connection.branchSegment && approach.side==connection.branchSide;
    });
}

struct ManagedEndpointContentSlot::State final {
    std::atomic<ManagedEndpointContentPtr> active;
};

ManagedEndpointContentSlot::ManagedEndpointContentSlot() noexcept = default;
ManagedEndpointContentSlot::~ManagedEndpointContentSlot() noexcept = default;

bool ManagedEndpointContentSlot::Initialize() noexcept {
    if (state_) return true;
    try {
        state_ = std::make_unique<State>();
        return true;
    } catch (...) {
        return false;
    }
}

ManagedEndpointContentPtr ManagedEndpointContentSlot::Snapshot() const noexcept {
    if (!state_) return {};
    return state_->active.load(std::memory_order_acquire);
}

bool ManagedEndpointContentSlot::Publish(
    ManagedEndpointContentPtr content) noexcept {
    if (!state_) return false;
    state_->active.store(std::move(content), std::memory_order_release);
    return true;
}

void ManagedEndpointContentSlot::Clear() noexcept {
    if (state_) state_->active.store({}, std::memory_order_release);
}

bool RebuildManagedLaneEndpoints(NativeEndpointCompat* const parentEndpoint,
    const WorldEndpointId parentEndpointId,
    const ManagedEndpointContent* const previous,
    ManagedEndpointContent& next) noexcept {
    try {
        struct Assembly final {
            ManagedLaneEndpointPtr endpoint;
            std::shared_ptr<ManagedLaneEndpointContent> content;
        };
        PruneInvalidJunctionBindings(next);
        std::vector<Assembly> assemblies;
        std::vector<ManagedLaneEndpointPtr> reusable = previous ?
            previous->laneEndpoints : std::vector<ManagedLaneEndpointPtr>{};

        for (const auto& attachment : next.attachments) {
            for (const auto& port : attachment.ports) {
                if (!port.id || (port.kind != ManagedEndpointPortKind::RoadLane &&
                    port.kind != ManagedEndpointPortKind::FootpathLane))
                    continue;

                auto found = std::find_if(assemblies.begin(), assemblies.end(),
                    [&](const Assembly& value) {
                        return value.endpoint->kind == port.kind &&
                            value.endpoint->connectionClass ==
                                attachment.connectionClass &&
                            SamePosition(value.content->worldPosition,
                                port.worldPosition);
                    });
                if (found == assemblies.end()) {
                    ManagedLaneEndpointPtr endpoint;
                    const auto reusableMatch = std::find_if(reusable.begin(),
                        reusable.end(), [&](const ManagedLaneEndpointPtr& value) {
                            return value && Compatible(*value, port.kind,
                                attachment.connectionClass, port.worldPosition);
                        });
                    if (reusableMatch != reusable.end()) {
                        endpoint = *reusableMatch;
                        reusable.erase(reusableMatch);
                    } else {
                        endpoint = std::make_shared<ManagedLaneEndpoint>();
                        endpoint->id = g_nextLaneEndpointId.fetch_add(1,
                            std::memory_order_relaxed);
                        if (!endpoint->id) endpoint->id = g_nextLaneEndpointId.fetch_add(
                            1, std::memory_order_relaxed);
                        endpoint->parentNativeEndpoint = parentEndpoint;
                        endpoint->parentEndpointId = parentEndpointId;
                        endpoint->kind = port.kind;
                        endpoint->connectionClass = attachment.connectionClass;
                        endpoint->worldPosition = port.worldPosition;
                    }
                    auto content = std::make_shared<ManagedLaneEndpointContent>();
                    content->revision = next.revision;
                    content->registryGeneration = next.registryGeneration;
                    content->worldPosition = port.worldPosition;
                    assemblies.push_back({std::move(endpoint), std::move(content)});
                    found = std::prev(assemblies.end());
                }

                ManagedLaneEndpointIncident incident;
                incident.segmentId = attachment.segmentId;
                incident.laneId = port.laneId;
                incident.portId = port.id;
                incident.definitionLaneIndex = port.definitionLaneIndex;
                incident.side = attachment.side;
                incident.travel = port.travel;
                incident.laneDirection = port.laneDirection;
                incident.laneFeatures = port.laneFeatures;
                incident.capabilities = DeriveCapabilities(port);
                incident.guidePoint = port.guidePoint;
                incident.supports = port.supports;
                incident.crossing = port.crossing;
                incident.allowedLongitudinal = port.allowedLongitudinal;
                incident.allowedCrossing = port.allowedCrossing;
                found->content->capabilities |= incident.capabilities;
                found->content->incidents.push_back(std::move(incident));
            }
        }

        next.laneEndpoints.clear();
        next.laneEndpoints.reserve(assemblies.size());
        for (auto& assembly : assemblies) {
            std::sort(assembly.content->incidents.begin(),
                assembly.content->incidents.end(), [](const auto& left,
                    const auto& right) {
                    if (left.segmentId != right.segmentId)
                        return left.segmentId < right.segmentId;
                    return left.portId < right.portId;
                });
            assembly.endpoint->Publish(std::move(assembly.content));
            next.laneEndpoints.push_back(std::move(assembly.endpoint));
        }
        std::sort(next.laneEndpoints.begin(), next.laneEndpoints.end(),
            [](const auto& left, const auto& right) {
                return left->id < right->id;
            });
        return true;
    } catch (...) {
        return false;
    }
}

ManagedLaneEndpointPtr FindLaneEndpointByPort(
    const ManagedEndpointContent& content,
    const WorldLanePortId portId) noexcept {
    try {
        for (const auto& endpoint : content.laneEndpoints) {
            if (!endpoint) continue;
            const auto snapshot = endpoint->Snapshot();
            if (!snapshot) continue;
            if (std::any_of(snapshot->incidents.begin(),
                snapshot->incidents.end(), [portId](const auto& incident) {
                    return incident.portId == portId;
                })) return endpoint;
        }
    } catch (...) {}
    return {};
}

ManagedLaneCapability DeriveManagedLaneCapabilities(
    const ManagedEndpointPort& port) noexcept {
    return DeriveCapabilities(port);
}

bool HasAllTrafficCategories(std::span<const TrafficCategoryId> categories) noexcept {
    static const auto all = CategoryId(L"ALL");
    return std::find(categories.begin(), categories.end(), all) != categories.end();
}

}  // namespace wo_infrastructure::builder::segment_ownership
