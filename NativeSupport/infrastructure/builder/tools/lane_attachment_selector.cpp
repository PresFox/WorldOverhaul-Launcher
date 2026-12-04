#include "builder/tools/lane_attachment_selector.h"
#include "builder/roads/bridge_merge_policy.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/managed_definition_facts.h"
#include "builder/junctions/managed_junction.h"
#include "registry/infrastructure_registry.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cwctype>
#include <limits>
#include <numbers>
#include <string_view>
#include <unordered_map>

namespace wo_infrastructure::builder::lane_attachment {
namespace {

using namespace segment_ownership;

namespace bcc = builder_core::constants;
constexpr const char* ConstantsSite = "lane_attachment_selector";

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

bool Contains(const std::vector<TrafficCategoryId>& categories,
    const TrafficCategoryId category) noexcept {
    return std::binary_search(categories.begin(), categories.end(), category);
}

bool SupportsRoad(const ManagedLane& lane) noexcept {
    static const auto road = CategoryId(L"ROAD_VEHICLES");
    static const auto vehicles = CategoryId(L"VEHICLES");
    return Contains(lane.supports, road) || Contains(lane.supports, vehicles);
}

bool Eligible(const ManagedLane& lane, const ToolFamily tool) noexcept {
    if (HasFeature(lane.features, ManagedLaneFeature::Divider)) return false;
    static const auto pedestrian = CategoryId(L"PEDESTRIANS");
    return tool == ToolFamily::Footpath ? Contains(lane.supports, pedestrian) : SupportsRoad(lane);
}

bool Better(const Candidate& candidate, const Candidate& current) noexcept {
    if (candidate.distanceMeters != current.distanceMeters)
        return candidate.distanceMeters < current.distanceMeters;
    if (candidate.segmentId != current.segmentId)
        return candidate.segmentId < current.segmentId;
    if (candidate.definitionLaneIndex != current.definitionLaneIndex)
        return candidate.definitionLaneIndex < current.definitionLaneIndex;
    return candidate.nativeSampleIndex < current.nativeSampleIndex;
}

}  // namespace

bool NearRoadEnd(const ManagedSegmentContent& content, const std::size_t sample,
    const float clearanceMeters) noexcept {
    if (content.definitionIdentity.manager != 0 || sample >= content.centerline.size() ||
        content.nativeSampleIndices.size() != content.centerline.size() ||
        !std::isfinite(clearanceMeters) || clearanceMeters < 0) return false;
    const auto first = std::find_if(content.nativeSampleIndices.begin(), content.nativeSampleIndices.end(),
        [](auto index) { return index != NoNativeSampleIndex; });
    const auto last = std::find_if(content.nativeSampleIndices.rbegin(), content.nativeSampleIndices.rend(),
        [](auto index) { return index != NoNativeSampleIndex; });
    if (first == content.nativeSampleIndices.end()) return false;
    const auto& point = content.centerline[sample];
    for (const auto index : {static_cast<std::size_t>(first - content.nativeSampleIndices.begin()),
            content.nativeSampleIndices.size() - 1 - static_cast<std::size_t>(last - content.nativeSampleIndices.rbegin())}) {
        const auto& end = content.centerline[index];
        if (std::hypot(double(point.x) - end.x, double(point.z) - end.z) <= clearanceMeters) return true;
    }
    return false;
}

bool AllowsSideSocket(const Candidate& candidate, const ManagedSegmentContent&,
    const bool, const bool occupied) noexcept {
    // Endpoint profile alignments have their own lane-group occupancy check.
    // Side attachments depend on occupancy, never distance to a road end.
    return candidate.endpointAlignment || !occupied;
}

std::vector<ManagedJunctionLaneRef> OpenNativeTJunctionSockets(
    const ManagedJunction& junction) noexcept try {
    if (junction.runtimeUnavailable || !junction.compatibilityEndpointId ||
        junction.approaches.size() != 3) return {};
    std::array<std::array<double,2>,3> directions;
    std::set<WorldSegmentId> segments;
    for (std::size_t i = 0; i < directions.size(); ++i) {
        const auto& approach = junction.approaches[i];
        const double length = std::hypot(double(approach.outwardTangent.x),
                                         double(approach.outwardTangent.z));
        if (approach.kind != ManagedJunctionApproachKind::SegmentEnd ||
            !approach.segmentId || !segments.insert(approach.segmentId).second ||
            approach.segmentSide == ManagedEndpointSide::External ||
            approach.definitionIdentity.manager != 0 || !std::isfinite(length) || length < .001)
            return {};
        directions[i] = {approach.outwardTangent.x / length, approach.outwardTangent.z / length};
    }
    const auto dot = [&](std::size_t a, std::size_t b) {
        return directions[a][0] * directions[b][0] + directions[a][1] * directions[b][1];
    };
    // The opposite-arm boundary used by junction movement pairing (ROAD_JUNCTION_OPPOSITE_ANGLE, kept a hair inside the
    // limit). A Y or ambiguous near-parallel fan does not establish a free fourth side. A missing key opens no side.
    const auto oppositeDegrees = bcc::RequireDouble(bcc::Key::ROAD_JUNCTION_OPPOSITE_ANGLE, ConstantsSite);
    if (!oppositeDegrees) return {};
    const double oppositeCosine = std::cos(*oppositeDegrees * std::numbers::pi / 180.0) - 1.0e-6;
    std::optional<std::array<std::size_t,3>> arms;
    for (std::size_t a = 0; a < 3; ++a) for (std::size_t b = a + 1; b < 3; ++b) {
        const auto stem = 3 - a - b;
        if (-dot(a,b) <= oppositeCosine || std::abs(dot(a,stem)) >= oppositeCosine ||
            std::abs(dot(b,stem)) >= oppositeCosine) continue;
        if (arms) return {};
        arms = std::array{a,b,stem};
    }
    if (!arms) return {};
    std::vector<ManagedJunctionLaneRef> result;
    for (const auto i : {(*arms)[0],(*arms)[1]}) {
        const auto& approach = junction.approaches[i];
        const auto& stem = directions[(*arms)[2]];
        const double nx = -directions[i][1], nz = directions[i][0];
        const double towardOpenSide = (stem[0] * nx + stem[1] * nz) > 0 ? -1 : 1;
        const ManagedJunctionPort* outer{};
        double nearest = std::numeric_limits<double>::infinity(), farthest = -nearest;
        bool ambiguous{};
        for (const auto& port : approach.ports) {
            if (HasFeature(port.laneFeatures,ManagedLaneFeature::Divider) ||
                (!Contains(port.supports,CategoryId(L"ROAD_VEHICLES")) &&
                 !Contains(port.supports,CategoryId(L"VEHICLES")))) continue;
            if (!port.laneId || port.definitionLaneIndex == NoLaneIndex ||
                !FiniteBridgePoint(port.worldPosition) || !std::isfinite(port.widthMeters) ||
                port.widthMeters <= 0) return {};
            const double lateral = towardOpenSide *
                (double(port.worldPosition.x) * nx + double(port.worldPosition.z) * nz);
            nearest = std::min(nearest,lateral);
            if (lateral > farthest + .001) {
                farthest = lateral; outer = &port; ambiguous = false;
            } else if (std::abs(lateral-farthest) <= .001) ambiguous = true;
        }
        // A shared centre lane has no separate opposite-side socket; do not
        // turn the already occupied point into a second physical approach.
        if (!outer || ambiguous || farthest-nearest <= .001) return {};
        result.push_back({approach.segmentId,approach.segmentSide,outer->definitionLaneIndex});
    }
    return result;
} catch (...) { return {}; }

std::vector<ManagedJunctionLaneRef> ManagedPedestrianSideSockets(
    const ManagedJunction& junction, const ManagedEndpointContent& firstFootpath) noexcept try {
    if (junction.runtimeUnavailable || firstFootpath.attachments.empty() ||
        firstFootpath.registryGeneration != junction.registryGeneration) return {};
    // FOOTPATH_SIDE_JOIN_ON_BRIDGES: 1 lets a footpath side-join a road bridge hub too (a bridge is a definition of
    // registry form Bridge); FOOTPATH_SIDE_JOIN_MAX_KINK: the receiving road halves must run within this angle (deg)
    // of straight. A missing key opens no side socket.
    const auto onBridges = bcc::RequireSwitch(bcc::Key::FOOTPATH_SIDE_JOIN_ON_BRIDGES, ConstantsSite);
    const auto maximumKink = bcc::RequireDouble(bcc::Key::FOOTPATH_SIDE_JOIN_MAX_KINK, ConstantsSite);
    if (!onBridges || !maximumKink) return {};
    std::vector<const ManagedJunctionApproach*> receiving;
    for (const auto& approach : junction.approaches) {
        if (approach.definitionIdentity.manager == 0 &&
            (*onBridges || !IsManagedBridgeDefinition(approach.definitionIdentity)) &&
            (approach.kind == ManagedJunctionApproachKind::SegmentEnd ||
             approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd) &&
            approach.segmentSide != ManagedEndpointSide::External) receiving.push_back(&approach);
        else if (approach.kind != ManagedJunctionApproachKind::Branch ||
            approach.definitionIdentity.manager != 4) return {};
    }
    if (receiving.size() != 2 || receiving[0]->segmentId == receiving[1]->segmentId)
        return {};
    std::sort(receiving.begin(),receiving.end(),[](const auto* a,const auto* b){return a->id<b->id;});
    const auto& owner=*receiving.front();
    const auto unit=[](ManagedFloat3 p) {
        const auto length=std::hypot(p.x,p.z);
        return length>.0001f ? ManagedFloat3{p.x/length,0,p.z/length}:ManagedFloat3{};
    };
    const auto axis=unit(owner.outwardTangent), other=unit(receiving.back()->outwardTangent);
    if (axis.x*other.x+axis.z*other.z > -std::cos(*maximumKink * std::numbers::pi / 180.0) + 1.0e-6) return {};
    const auto across=[&](ManagedFloat3 p) {return -(p.x-owner.physicalOrigin.x)*axis.z+
        (p.z-owner.physicalOrigin.z)*axis.x;};
    float occupiedSide{};
    for (const auto& attachment:firstFootpath.attachments) {
        if (attachment.definitionIdentity.manager!=4 || attachment.ports.empty()) return {};
        // The native footpath end may lie on the road centre. Its own inward
        // guide identifies the first roadside; never use pointer presence alone.
        const auto guide=attachment.inwardGuide;
        const auto direction=unit({guide.x-attachment.approachOrigin.x,0,
                                  guide.z-attachment.approachOrigin.z});
        const float side=-direction.x*axis.z+direction.z*axis.x;
        if (std::abs(side)<.5f || (occupiedSide && occupiedSide*side<=0)) return {};
        occupiedSide=side;
    }
    const float farSign=occupiedSide>0 ? -1.f:1.f;
    const auto pedestrian=[](const ManagedJunctionPort& port) {
        return HasCapability(port.capabilities,ManagedLaneCapability::Pedestrians) &&
            !HasFeature(port.laneFeatures,ManagedLaneFeature::Divider) &&
            Contains(port.supports,CategoryId(L"PEDESTRIANS"));
    };
    const ManagedJunctionPort* selected{};float best=-std::numeric_limits<float>::infinity();
    bool ambiguous{};
    for (const auto& port:owner.ports) if(pedestrian(port)) {
        const float score=across(port.worldPosition)*farSign;
        if(score>best+.001f){best=score;selected=&port;ambiguous=false;}
        else if(std::abs(score-best)<=.001f)ambiguous=true;
    }
    if(!selected || ambiguous || best<=.001f ||
        (!Contains(selected->allowedLongitudinal,CategoryId(L"PEDESTRIANS")) &&
         !HasAllTrafficCategories(selected->allowedLongitudinal))) return {};
    for(const auto& branch:junction.approaches) if(branch.kind==ManagedJunctionApproachKind::Branch &&
        branch.attachedSourceLaneIndex==selected->definitionLaneIndex) return {};
    std::vector<ManagedJunctionLaneRef> result;
    for(const auto* approach:receiving) {
        if(!approach->id || !approach->segmentId || approach->ports.empty() ||
            std::any_of(approach->ports.begin(),approach->ports.end(),[](const auto& port){
                return !port.laneId || port.definitionLaneIndex==NoLaneIndex || !std::isfinite(port.widthMeters) ||
                    port.widthMeters<=0 || !FiniteBridgePoint(port.worldPosition) || !FiniteBridgePoint(port.outwardGuide);
            }))return {};
        const ManagedJunctionPort* match{};
        for(const auto& port:approach->ports) if(pedestrian(port) &&
            std::hypot(port.worldPosition.x-selected->worldPosition.x,
                       port.worldPosition.z-selected->worldPosition.z)<=.25f &&
            std::abs(port.worldPosition.y-selected->worldPosition.y)<=.5f) {
            if(match)return {};match=&port;
        }
        if(!match || (!Contains(match->allowedLongitudinal,CategoryId(L"PEDESTRIANS")) &&
                      !HasAllTrafficCategories(match->allowedLongitudinal)))return {};
        result.push_back({approach->segmentId,approach->segmentSide,match->definitionLaneIndex});
    }
    return result;
} catch(...) {return {};}

void SideSocketAvailabilityIndex::IncludePedestrianSockets(
    const std::vector<ManagedJunctionLaneRef>& sockets) {
    for(const auto& socket:sockets)
        pedestrianOpenLanes_[{socket.segmentId,socket.side}].insert(socket.definitionLaneIndex);
}

void SideSocketAvailabilityIndex::IncludeJunction(const ManagedJunction& junction) {
    for (const auto& socket : OpenNativeTJunctionSockets(junction))
        nativeOpenLanes_[{socket.segmentId,socket.side}].insert(socket.definitionLaneIndex);
    std::set<std::uint32_t> branches;
    for (const auto& approach : junction.approaches)
        if (approach.kind == ManagedJunctionApproachKind::Branch)
            branches.insert(approach.attachedSourceLaneIndex);
    // A stored lane merge/split occupies only its own host lane at the station
    // plus its contact zone on the ramp side. The opposite side of the host
    // stays open (user 2026-10-08): a second lane-merge branch is appended to
    // the same interior junction (PrepareManagedInteriorSideJunction:
    // Appended), and an ordinary T there takes the native split fallback.
    // A quarantined junction keeps the usual skip below.
    if (!junction.runtimeUnavailable) for (const auto& approach : junction.approaches) {
        if (approach.kind != ManagedJunctionApproachKind::Branch || !approach.laneMerge) continue;
        // Ramp half-width across its own outward tangent, from its port and
        // divider edges around the physical origin.
        const double length = std::hypot(double(approach.outwardTangent.x), double(approach.outwardTangent.z));
        double lowest = std::numeric_limits<double>::infinity(), highest = -lowest;
        const auto extend = [&](const ManagedFloat3& p, float width) {
            if (!(length >= .001) || !FiniteBridgePoint(p) || !std::isfinite(width) || width < 0) return;
            const double lateral = ((double(p.x) - approach.physicalOrigin.x) * -approach.outwardTangent.z +
                (double(p.z) - approach.physicalOrigin.z) * approach.outwardTangent.x) / length;
            lowest = std::min(lowest, lateral - width * .5);
            highest = std::max(highest, lateral + width * .5);
        };
        for (const auto& port : approach.ports) extend(port.worldPosition, port.widthMeters);
        for (const auto& divider : approach.dividers) extend(divider.worldPosition, divider.widthMeters);
        const float halfWidth = std::isfinite(highest) && highest > lowest ?
            static_cast<float>((highest - lowest) * .5) : 0.0f;
        if (const auto zone = lane_merge_zone::MakeContactZone(approach, halfWidth))
            contactZones_.push_back(*zone);
    }
    // Every approach that terminates on a road end already occupies that
    // terminal. This is the exclusion that physical road-end proximity used to
    // provide, so it must survive the removal of the 5 m clearance test.
    for (const auto& approach : junction.approaches)
        if (approach.kind == ManagedJunctionApproachKind::SegmentEnd ||
            approach.kind == ManagedJunctionApproachKind::Branch ||
            approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd)
            connectedEnds_.insert({approach.segmentId, approach.segmentSide});
    std::set<End> firstEnds;
    for (const auto& approach : junction.approaches) {
        const End end{approach.segmentId, approach.segmentSide};
        // The first approach of a hub on this end decides its classification.
        if (firstEnds.insert(end).second) {
            if (approach.kind == ManagedJunctionApproachKind::Branch)
                branchEnds_.insert(end);
            if (approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd)
                receivingLanes_[end].insert(branches.begin(), branches.end());
        }
        if (approach.kind == ManagedJunctionApproachKind::InteriorBefore ||
            approach.kind == ManagedJunctionApproachKind::InteriorAfter) {
            for (const auto lane : branches)
                occupied_.emplace(approach.segmentId, approach.sampleInterval, lane);
        }
    }
}

bool SideSocketAvailabilityIndex::Allows(const Candidate& candidate,
    const ManagedSegmentContent& content) const noexcept {
    if (candidate.endpointAlignment) return true;
    // No new socket inside a lane merge's host contact (lead default for
    // no_split WP-I I2). Roads well above or below the contact (a road
    // passing under a bridge merge) are not part of it: ROAD_MERGE_CONTACT_ZONE_HEIGHT_TOLERANCE. A missing key
    // admits no new socket.
    const auto contactHeightTolerance = bcc::RequireFloat(bcc::Key::ROAD_MERGE_CONTACT_ZONE_HEIGHT_TOLERANCE, ConstantsSite);
    if (!contactHeightTolerance) return false;
    for (const auto& zone : contactZones_)
        if (std::abs(candidate.lanePosition.y - zone.hostCentre.y) <= *contactHeightTolerance &&
            lane_merge_zone::InContactZone(zone, candidate.lanePosition)) return false;
    const End end{candidate.segmentId, candidate.endpointSide};
    const auto receiving = receivingLanes_.find(end);
    const bool boundary = candidate.laneEndpoint &&
        candidate.endpointSide != ManagedEndpointSide::External;
    const bool occupied = boundary ?
        branchEnds_.contains(end) || (receiving != receivingLanes_.end() &&
            receiving->second.contains(candidate.definitionLaneIndex)) :
        candidate.endpointSide == ManagedEndpointSide::External &&
            occupied_.contains({candidate.segmentId,
                static_cast<std::uint32_t>(candidate.sampleInterval), candidate.definitionLaneIndex});
    const auto nativeOpen = nativeOpenLanes_.find(end);
    const bool openNativeT = candidate.toolFamily == ToolFamily::Road && boundary &&
        nativeOpen != nativeOpenLanes_.end() && nativeOpen->second.contains(candidate.definitionLaneIndex);
    const auto pedestrianOpen=pedestrianOpenLanes_.find(end);
    const bool openPedestrian=candidate.operation==AttachmentOperation::ManagedPedestrianSide &&
        candidate.toolFamily==ToolFamily::Footpath && boundary &&
        pedestrianOpen!=pedestrianOpenLanes_.end() &&
        pedestrianOpen->second.contains(candidate.definitionLaneIndex);
    const bool receivingRoadEnd = receiving != receivingLanes_.end();
    // A connected road end stays closed by native junction incidence instead of
    // by distance. The two sockets a junction deliberately leaves open are the
    // receiving-side boundary and the recognized native T through-lanes.
    if (boundary && !receivingRoadEnd && !openNativeT && !openPedestrian && connectedEnds_.contains(end))
        return false;
    return AllowsSideSocket(candidate, content, receivingRoadEnd || openNativeT || openPedestrian,
        occupied);
}

int OutsideApproachSide(const ManagedSegmentContent& content, const std::size_t sample,
    const ManagedFloat3& origin) noexcept {
    ManagedFloat3 tangent{};
    if (!FiniteBridgePoint(origin) || !BridgeSampleTangent(content.centerline,sample,tangent)) return 0;
    const auto& anchor=content.centerline[sample];
    const double length=std::hypot(double(tangent.x),double(tangent.z));
    double lateral=((double(origin.z)-anchor.z)*tangent.x-
        (double(origin.x)-anchor.x)*tangent.z)/length;
    // Native sample normals can retain the opposite handedness after reversal.
    // Match authored offset signs to published lane geometry rather than
    // assuming a left/right convention from the axis direction alone.
    double orientation{}, strongest{};
    for (const auto& lane:content.lanes) {
        if (sample>=lane.centerline.size() || !std::isfinite(lane.centerOffsetMeters) ||
            std::abs(lane.centerOffsetMeters)<.001f) continue;
        const auto& p=lane.centerline[sample];
        const double projection=((double(p.z)-anchor.z)*tangent.x-
            (double(p.x)-anchor.x)*tangent.z)/length;
        if (std::isfinite(projection) && std::abs(projection)>strongest) {
            strongest=std::abs(projection); orientation=projection*lane.centerOffsetMeters;
        }
    }
    if (orientation<0) lateral=-lateral;
    double left=std::numeric_limits<double>::infinity(),right=-left;
    for (const auto& lane:content.lanes) {
        if (!std::isfinite(lane.centerOffsetMeters) || !std::isfinite(lane.widthMeters) ||
            lane.widthMeters<0) continue;
        left=std::min(left,double(lane.centerOffsetMeters)-lane.widthMeters*.5);
        right=std::max(right,double(lane.centerOffsetMeters)+lane.widthMeters*.5);
    }
    if (!std::isfinite(left)) return 0;
    constexpr double tolerance=.05;
    return lateral<left-tolerance ? -1 : lateral>right+tolerance ? 1 : 0;
}

bool AllowsApproach(const Candidate& candidate, const ManagedSegmentContent& content,
    const ManagedFloat3& origin) noexcept {
    // Profile matching and current socket validation admit endpoint alignments.
    // Their arrival direction is local to the terminal, not the distant start
    // of a curved road. Keep the fixed-origin rule for ordinary side sockets.
    if (candidate.endpointAlignment) return true;
    const auto side=OutsideApproachSide(content,candidate.sampleInterval,origin);
    if (!side) return true; // Preserve end-to-end extensions and starts within the road.
    if (candidate.bridgeEdge && candidate.bridgeEdge!=side) return false;
    const ManagedLane* outer{};
    for (const auto& lane:content.lanes) {
        if (!Eligible(lane,candidate.toolFamily) || !std::isfinite(lane.centerOffsetMeters) ||
            lane.centerline.size()!=content.centerline.size()) continue;
        if (!outer || side*lane.centerOffsetMeters>side*outer->centerOffsetMeters ||
            (lane.centerOffsetMeters==outer->centerOffsetMeters && lane.definitionLaneIndex<outer->definitionLaneIndex))
            outer=&lane;
    }
    return outer && candidate.definitionLaneIndex==outer->definitionLaneIndex;
}

std::vector<AlignmentStrip> BuildAlignmentStrips(
    const wo_infrastructure::registry::LinearInfrastructureLayout& layout,
    const ManagedEndpointSide selectedSide) {
    std::vector<AlignmentStrip> result;
    if (selectedSide==ManagedEndpointSide::External) return result;
    if (!std::isfinite(layout.totalWidthMeters) || layout.totalWidthMeters <= 0) return result;
    float left = -layout.totalWidthMeters * 0.5f;
    for (std::size_t i = 0; i < layout.lanes.size(); ++i) {
        const auto& lane = layout.lanes[i];
        if (!std::isfinite(lane.widthMeters) || lane.widthMeters <= 0) return {};
        const bool divider = wo_infrastructure::registry::IsDividerLaneKind(lane.kind);
        const bool vehicle = std::any_of(lane.supports.begin(), lane.supports.end(),
            [](const std::wstring& category) {
                return _wcsicmp(category.c_str(), L"ROAD_VEHICLES") == 0 ||
                    _wcsicmp(category.c_str(), L"VEHICLES") == 0;
            });
        if (divider || vehicle) {
            auto travel=ManagedEndpointTravel::None;
            // D1: the normalised direction (an authored one-way lane is A->B), not the authored token.
            const auto direction=wo_infrastructure::registry::LaneTravelDirection(lane);
            if (direction==wo_infrastructure::registry::LaneDirection::Both)
                travel=ManagedEndpointTravel::Enter|ManagedEndpointTravel::Exit;
            else if (direction==wo_infrastructure::registry::LaneDirection::AToB)
                travel=selectedSide==ManagedEndpointSide::A ? ManagedEndpointTravel::Exit : ManagedEndpointTravel::Enter;
            else if (direction==wo_infrastructure::registry::LaneDirection::BToA)
                travel=selectedSide==ManagedEndpointSide::A ? ManagedEndpointTravel::Enter : ManagedEndpointTravel::Exit;
            result.push_back({divider, static_cast<std::uint32_t>(i),
                left + lane.widthMeters * 0.5f, lane.widthMeters,travel,
                lane.supportsTrams,lane.supportsTrolleybuses});
        }
        left += lane.widthMeters;
    }
    if (selectedSide==ManagedEndpointSide::B) {
        std::reverse(result.begin(),result.end());
        for (auto& strip:result) strip.center=-strip.center;
    }
    return result;
}

std::vector<LaneAlignment> FindEndpointAlignments(
    const std::vector<AlignmentStrip>& existing,
    const std::vector<AlignmentStrip>& selected,
    const std::vector<std::uint32_t>& unavailableExisting,
    const bool requireSameProfile) {
    std::vector<LaneAlignment> result;
    if (existing.empty() || selected.empty()) return result;
    for (const auto* strips : {&existing, &selected})
        for (const auto& strip : *strips)
            if (!std::isfinite(strip.center) || !std::isfinite(strip.width) ||
                strip.width <= 0.0f) return {};
    std::size_t best{};
    for (int shift = 1 - static_cast<int>(selected.size());
        shift < static_cast<int>(existing.size()); ++shift) {
        LaneAlignment candidate;
        bool valid = true;
        float eMin = std::numeric_limits<float>::max(), eMax = -eMin;
        float sMin = eMin, sMax = -eMin;
        for (int j = 0; j < static_cast<int>(selected.size()); ++j) {
            const int i = j + shift;
            if (i < 0 || i >= static_cast<int>(existing.size())) continue;
            const auto& e = existing[i];
            const auto& s = selected[j];
            if (e.divider != s.divider) { valid = false; break; }
            if (e.divider) continue;
            // Attachment pairs physical lanes. Conflicting travel directions
            // remain player-editable policies; movement generation filters
            // illegal traffic without hiding an otherwise usable road end.
            if (requireSameProfile &&
                (e.supportsTrams!=s.supportsTrams || e.supportsTrolleybuses!=s.supportsTrolleybuses ||
                 std::abs(e.width-s.width)>0.001f)) { valid=false;break; }
            if (std::find(unavailableExisting.begin(), unavailableExisting.end(),
                e.definitionIndex) != unavailableExisting.end()) { valid = false; break; }
            candidate.existingGroup.push_back(e.definitionIndex);
            candidate.selectedGroup.push_back(s.definitionIndex);
            eMin = std::min(eMin, e.center - e.width * 0.5f);
            eMax = std::max(eMax, e.center + e.width * 0.5f);
            sMin = std::min(sMin, s.center - s.width * 0.5f);
            sMax = std::max(sMax, s.center + s.width * 0.5f);
        }
        const auto overlap = candidate.existingGroup.size();
        if (requireSameProfile &&
            (overlap!=static_cast<std::size_t>(std::count_if(existing.begin(),existing.end(),[](const auto& s) {return !s.divider;})) ||
             overlap!=static_cast<std::size_t>(std::count_if(selected.begin(),selected.end(),[](const auto& s) {return !s.divider;})))) continue;
        if (!valid || !overlap || overlap < best) continue;
        if (overlap > best) { result.clear(); best = overlap; }
        candidate.originOffset = (eMin + eMax - sMin - sMax) * 0.5f;
        result.push_back(std::move(candidate));
    }
    return result;
}

bool HasNativePriorityTarget(const ToolFamily tool,
    const NativeTargetState& targets) noexcept {
    // genericA is an interior native sample target, not a persistent endpoint.
    if (targets.genericB || targets.building) return true;
    return tool == ToolFamily::Footpath && targets.footpathEndpoint;
}

bool IsLaneStationJunction(const ManagedEndpointContent& endpoint) noexcept {
    return !endpoint.interiorConnections.empty() || endpoint.attachments.size() > 2;
}

bool IsJunctionLaneGroupAvailable(const ManagedEndpointContent& junction,
    const WorldSegmentId segment, const ManagedEndpointSide side,
    const std::vector<std::uint32_t>& group) noexcept {
    if (group.empty() || (junction.attachments.size() != 1 && junction.bindings.empty()))
        return false;
    if (junction.attachments.size() > 1) {
        for (const auto& approach : junction.attachments) {
            bool known = false;
            for (const auto& binding : junction.bindings) {
                if (!IsValidJunctionBinding(junction,binding)) return false;
                for (const auto& pair : binding.lanes)
                    for (const auto* ref : {&pair.first,&pair.second})
                        if (ref->segmentId == approach.segmentId && ref->side == approach.side) known = true;
            }
            for (const auto& connection : junction.interiorConnections) {
                if (!IsValidInteriorConnection(junction,connection)) return false;
                if (connection.branchSegment == approach.segmentId && connection.branchSide == approach.side)
                    known = true;
            }
            // Native incidence survives invalidated/missing managed metadata.
            // An unrecorded approach may occupy any of the apparently free
            // lanes; retaining other bindings does not prove availability.
            if (!known) return false;
        }
    }
    for (const auto& connection : junction.interiorConnections) {
        if (!IsValidInteriorConnection(junction, connection)) return false;
        // An interior branch joins the shared hub as a whole approach. Its
        // precise turning permissions are unspecified, but it is not a free
        // terminal merely because it has no endpoint-alignment lane pairs.
        if (connection.branchSegment == segment && connection.branchSide == side)
            return false;
    }
    for (const auto lane : group) {
        if (!ResolveJunctionLane(junction, {segment, side, lane})) return false;
        for (const auto& binding : junction.bindings) {
            // Unknown or stale relationships must not advertise lanes as free.
            if (!IsValidJunctionBinding(junction, binding)) return false;
            for (const auto& pair : binding.lanes)
                for (const auto* ref : {&pair.first, &pair.second})
                    if (ref->segmentId == segment && ref->side == side &&
                        ref->definitionLaneIndex == lane) return false;
        }
    }
    return true;
}

std::vector<LaneAlignment> FindAvailableEndpointAlignments(
    const ManagedEndpointContent& endpoint, const WorldSegmentId segment,
    const ManagedEndpointSide side, const std::vector<AlignmentStrip>& existing,
    const std::vector<AlignmentStrip>& selected, const bool managedConnected,
    const bool requireSameProfile) {
    if (!endpoint.interiorConnections.empty() ||
        (managedConnected && endpoint.bindings.empty())) return {};
    std::vector<std::uint32_t> unavailable;
    for (const auto& strip : existing)
        if (!strip.divider && !IsJunctionLaneGroupAvailable(endpoint,segment,side,{strip.definitionIndex}))
            unavailable.push_back(strip.definitionIndex);
    return FindEndpointAlignments(existing,selected,unavailable,requireSameProfile);
}

bool IsCurrentEndpointAlignment(const Candidate& candidate,
    const std::wstring_view selectedDefinition, const std::uint64_t registryGeneration,
    const ManagedSegmentSnapshot& segment, const ManagedEndpointSnapshot& endpoint) noexcept {
    return candidate.endpointAlignment && !candidate.existingGroup.empty() &&
        candidate.existingGroup.size() == candidate.selectedGroup.size() &&
        candidate.selectedDefinition == selectedDefinition &&
        candidate.registryGeneration == registryGeneration &&
        candidate.segment == segment.native && candidate.segmentId == segment.id &&
        candidate.parentEndpoint == endpoint.native && candidate.parentEndpointId == endpoint.id &&
        segment.content && endpoint.content &&
        segment.content->registryGeneration == registryGeneration &&
        endpoint.content->registryGeneration == registryGeneration &&
        segment.content->revision == candidate.contentRevision &&
        endpoint.content->revision == candidate.endpointRevision &&
        IsJunctionLaneGroupAvailable(*endpoint.content, segment.id,
            candidate.endpointSide, candidate.existingGroup);
}

bool EndpointReservationsOverlap(const Candidate& start, const Candidate& finish) noexcept {
    if (!start.endpointAlignment || !finish.endpointAlignment ||
        start.parentEndpointId != finish.parentEndpointId ||
        start.segmentId != finish.segmentId || start.endpointSide != finish.endpointSide)
        return false;
    return std::any_of(start.existingGroup.begin(),start.existingGroup.end(),[&](const auto lane) {
        return std::find(finish.existingGroup.begin(),finish.existingGroup.end(),lane) != finish.existingGroup.end();
    });
}

ResolvedPlacementAnchor ResolveManagedPlacementStart(const Candidate& candidate,
    const bool current, const std::wstring_view selectedDefinition) {
    ResolvedPlacementAnchor result;
    if (!current || candidate.selectedDefinition != selectedDefinition ||
        (candidate.endpointAlignment && candidate.selectedEndpointSide != ManagedEndpointSide::A)) {
        result.kind = PlacementAnchorKind::Rejected;
        return result;
    }
    result.kind = candidate.endpointAlignment ? PlacementAnchorKind::PersistentEndpoint :
        PlacementAnchorKind::ManagedSideSocket;
    if (candidate.endpointAlignment) result.persistentEndpoint = candidate.parentEndpoint;
    result.managedSocket = candidate;
    return result;
}

struct NearbyCandidateIndex::Data {
    struct Cell { std::int64_t x{}, z{}; bool operator==(const Cell&) const = default; };
    struct Hash {
        std::size_t operator()(const Cell& cell) const noexcept {
            const auto x=std::hash<std::int64_t>{}(cell.x), z=std::hash<std::int64_t>{}(cell.z);
            return x ^ (z + 0x9e3779b9u + (x << 6) + (x >> 2));
        }
    };
    struct Point { std::size_t segment{}, lane{}, sample{}; ManagedEndpointSide side{}; ManagedFloat3 position; std::int8_t bridgeEdge{}; };
    ToolFamily tool{};
    std::vector<ManagedSegmentSnapshot> segments;
    std::vector<Point> points;
    std::unordered_map<Cell,std::vector<std::size_t>,Hash> cells;
    std::vector<std::size_t> unbounded;
    double minimumY{std::numeric_limits<double>::infinity()};
    double maximumY{-std::numeric_limits<double>::infinity()};
    static std::optional<Cell> Locate(double x,double z) noexcept {
        x=std::floor(x/32.0); z=std::floor(z/32.0);
        if(!std::isfinite(x)||!std::isfinite(z)||std::abs(x)>1.e15||std::abs(z)>1.e15) return {};
        return Cell{static_cast<std::int64_t>(x),static_cast<std::int64_t>(z)};
    }
};

bool BuildNearbyCandidateIndex(const std::vector<ManagedSegmentSnapshot>& segments,
    const ToolFamily tool, NearbyCandidateIndex& output, bool bridgeEdges) noexcept {
    try {
        auto next=std::make_shared<NearbyCandidateIndex::Data>(); next->segments=segments; next->tool=tool;
        // ROAD_BRIDGE_SIDE_SOCKETS_AT_LANE_EDGE: 1 gives a bridge definition sockets on both outer lanes. A missing
        // key builds no index.
        const auto bridgeSideSockets = bcc::RequireSwitch(bcc::Key::ROAD_BRIDGE_SIDE_SOCKETS_AT_LANE_EDGE, ConstantsSite);
        if (!bridgeSideSockets) return false;
        for (std::size_t si=0;si<segments.size();++si) {
            const auto& segment=segments[si];
            if (!segment.content) continue;
            const auto identity=segment.content->definitionIdentity;
            const bool bridgeSockets=bridgeEdges && *bridgeSideSockets && identity.manager==0 &&
                IsManagedBridgeDefinition(identity);
            const auto& centerline = segment.content->centerline;
            const auto& nativeSampleIndices =
                segment.content->nativeSampleIndices;
            if (nativeSampleIndices.size() != centerline.size()) continue;
            const auto firstNative = std::find_if(nativeSampleIndices.begin(),
                nativeSampleIndices.end(), [](const std::uint32_t value) {
                    return value != NoNativeSampleIndex;
                });
            const auto lastNative = std::find_if(nativeSampleIndices.rbegin(),
                nativeSampleIndices.rend(), [](const std::uint32_t value) {
                    return value != NoNativeSampleIndex;
                });
            if (firstNative == nativeSampleIndices.end() ||
                lastNative == nativeSampleIndices.rend())
                continue;
            const auto firstBoundary = static_cast<std::size_t>(
                std::distance(nativeSampleIndices.begin(), firstNative));
            const auto lastBoundary = nativeSampleIndices.size() - 1U -
                static_cast<std::size_t>(
                    std::distance(nativeSampleIndices.rbegin(), lastNative));
            if (firstBoundary == lastBoundary) continue;

            const ManagedLane* leftmost = nullptr;
            const ManagedLane* rightmost = nullptr;
            for (const auto& lane : segment.content->lanes) {
                if (!Eligible(lane, tool) ||
                    centerline.size() != lane.centerline.size() ||
                    !std::isfinite(lane.centerOffsetMeters)) continue;
                if (!leftmost || lane.centerOffsetMeters < leftmost->centerOffsetMeters ||
                    (lane.centerOffsetMeters == leftmost->centerOffsetMeters &&
                        lane.definitionLaneIndex < leftmost->definitionLaneIndex))
                    leftmost = &lane;
                if (!rightmost || lane.centerOffsetMeters > rightmost->centerOffsetMeters ||
                    (lane.centerOffsetMeters == rightmost->centerOffsetMeters &&
                        lane.definitionLaneIndex < rightmost->definitionLaneIndex))
                    rightmost = &lane;
            }
            if (!leftmost) continue;
            const std::array<const ManagedLane*, 2> outside{leftmost, rightmost};
            for (std::size_t slot = 0; slot < outside.size(); ++slot) {
                if (!bridgeSockets && slot == 1 && outside[1] == outside[0]) continue;
                const auto& lane = *outside[slot];
                for (std::size_t index = firstBoundary; index <= lastBoundary; ++index) {
                    // Bridge endpoints use lane-profile alignment separately.
                    // Side sockets need samples on both sides for a real split.
                    if (bridgeSockets && (index==firstBoundary || index==lastBoundary)) continue;
                    const auto nativeIndex = nativeSampleIndices[index];
                    if (nativeIndex == NoNativeSampleIndex) continue;
                    const auto side = index == firstBoundary ? ManagedEndpointSide::A :
                        index == lastBoundary ? ManagedEndpointSide::B :
                        ManagedEndpointSide::External;
                    const auto laneEndpoint = side == ManagedEndpointSide::A ?
                        lane.endpointA : side == ManagedEndpointSide::B ?
                        lane.endpointB : ManagedLaneEndpointPtr{};
                    auto position = lane.centerline[index];
                    if (laneEndpoint) {
                        const auto endpoint = laneEndpoint->Snapshot();
                        if (!endpoint || endpoint->registryGeneration !=
                                segment.content->registryGeneration) continue;
                        position = endpoint->worldPosition;
                    }
                    const auto bridgeEdge=static_cast<std::int8_t>(bridgeSockets ? (slot==0 ? -1:1) : 0);
                    if (bridgeSockets && !BridgeSocketPosition(*segment.content,lane,index,bridgeEdge,position)) continue;
                    const auto& anchor = centerline[index];
                    if (!std::isfinite(anchor.x) || !std::isfinite(anchor.y) ||
                        !std::isfinite(anchor.z)) continue;
                    if (!std::isfinite(position.x) || !std::isfinite(position.y) ||
                        !std::isfinite(position.z)) continue;
                    const auto pointIndex=next->points.size();
                    next->minimumY=std::min(next->minimumY,double(position.y));
                    next->maximumY=std::max(next->maximumY,double(position.y));
                    next->points.push_back({si,static_cast<std::size_t>(&lane-segment.content->lanes.data()),index,side,position,bridgeEdge});
                    if(const auto cell=NearbyCandidateIndex::Data::Locate(position.x,position.z))
                        next->cells[*cell].push_back(pointIndex);
                    else next->unbounded.push_back(pointIndex);
                }
            }
        }
        output.data_=std::move(next); return true;
    } catch (...) {
        return false;
    }
}

std::vector<Candidate> CollectNearby(const ManagedFloat3& cursor,
    const NearbyCandidateIndex& index,const float maximumDistanceMeters,
    const ManagedFloat3* viewDirection, const ManagedFloat3* approachOrigin) noexcept {
    try {
        if(!index.data_||!std::isfinite(cursor.x)||!std::isfinite(cursor.y)||!std::isfinite(cursor.z)||
            !std::isfinite(maximumDistanceMeters)||maximumDistanceMeters<=0) return {};
        const auto& data=*index.data_;
        if (data.points.empty()) return {};
        const double range=double(maximumDistanceMeters)*1.000001+.0001;
        double dx{},dy{},dz{};
        double minX=cursor.x,maxX=cursor.x,minZ=cursor.z,maxZ=cursor.z;
        if (viewDirection) {
            const double length=std::hypot(double(viewDirection->x),double(viewDirection->y),double(viewDirection->z));
            if (!std::isfinite(length) || length<.001) return {};
            dx=viewDirection->x/length;dy=viewDirection->y/length;dz=viewDirection->z/length;
            // Query the existing X/Z cells swept by the viewing ray through
            // this index's actual height range, rather than a terrain sphere.
            if (std::abs(dy)>1.e-6) {
                const double a=(data.minimumY-range-cursor.y)/dy;
                const double b=(data.maximumY+range-cursor.y)/dy;
                minX=std::min(cursor.x+a*dx,cursor.x+b*dx);maxX=std::max(cursor.x+a*dx,cursor.x+b*dx);
                minZ=std::min(cursor.z+a*dz,cursor.z+b*dz);maxZ=std::max(cursor.z+a*dz,cursor.z+b*dz);
            } else {
                minX=minZ=-std::numeric_limits<double>::infinity();
                maxX=maxZ=std::numeric_limits<double>::infinity();
            }
        }
        const auto lo=NearbyCandidateIndex::Data::Locate(minX-range,minZ-range);
        const auto hi=NearbyCandidateIndex::Data::Locate(maxX+range,maxZ+range);
        std::vector<std::size_t> nearby;
        if(lo&&hi&&hi->x-lo->x<64&&hi->z-lo->z<64) {
            nearby=data.unbounded;
            for(auto x=lo->x;x<=hi->x;++x) for(auto z=lo->z;z<=hi->z;++z) {
                const auto found=data.cells.find({x,z});
                if(found!=data.cells.end()) nearby.insert(nearby.end(),found->second.begin(),found->second.end());
            }
            std::sort(nearby.begin(),nearby.end());
        } else {
            nearby.reserve(data.points.size());
            for(std::size_t i=0;i<data.points.size();++i) nearby.push_back(i);
        }
        const float maximumSquared=maximumDistanceMeters*maximumDistanceMeters;
        std::vector<Candidate> candidates;
        for(const auto pi:nearby) {
            const auto& point=data.points[pi];
            const float x=cursor.x-point.position.x,y=cursor.y-point.position.y,z=cursor.z-point.position.z;
            double distanceSquared=x*x+y*y+z*z;
            if (viewDirection) {
                const double along=x*dx+y*dy+z*dz;
                const double rx=x-along*dx,ry=y-along*dy,rz=z-along*dz;
                distanceSquared=rx*rx+ry*ry+rz*rz;
            }
            if(!std::isfinite(distanceSquared) || distanceSquared>maximumSquared) continue;
            const auto& segment=data.segments[point.segment];
            const auto& lane=segment.content->lanes[point.lane];
            Candidate candidate;
            candidate.bridgeEdge=point.bridgeEdge; candidate.bridgeMerge=point.bridgeEdge!=0;
            candidate.toolFamily=data.tool;candidate.segment=segment.native;candidate.segmentId=segment.id;
            candidate.laneId=lane.id;candidate.endpointSide=point.side;
            candidate.portId=point.side==ManagedEndpointSide::A?lane.endpointAPort:
                point.side==ManagedEndpointSide::B?lane.endpointBPort:NoLanePort;
            candidate.laneEndpoint=point.side==ManagedEndpointSide::A?lane.endpointA:
                point.side==ManagedEndpointSide::B?lane.endpointB:ManagedLaneEndpointPtr{};
            candidate.definitionLaneIndex=lane.definitionLaneIndex;
            candidate.sampleInterval=point.sample;candidate.nativeSampleIndex=segment.content->nativeSampleIndices[point.sample];
            // Positive authored offsets retain native side zero.
            candidate.nativeSide=(lane.centerOffsetMeters+point.bridgeEdge*lane.widthMeters*.5f)>=0?0u:1u;
            candidate.registryGeneration=segment.content->registryGeneration;candidate.contentRevision=segment.content->revision;
            candidate.distanceMeters=static_cast<float>(std::sqrt(distanceSquared));candidate.lanePosition=point.position;
            candidate.centerlineAnchor=segment.content->centerline[point.sample];
            if (approachOrigin && !AllowsApproach(candidate,*segment.content,*approachOrigin)) continue;
            if(candidates.size()<256) candidates.push_back(std::move(candidate));
            else {
                const auto farthest=std::max_element(candidates.begin(),candidates.end(),Better);
                if(Better(candidate,*farthest)) *farthest=std::move(candidate);
            }
        }
        return candidates;
    } catch(...) {return {};}
}

std::vector<Candidate> CollectNearby(const ManagedFloat3& cursor,const ToolFamily tool,
    const std::vector<ManagedSegmentSnapshot>& segments,const float maximumDistanceMeters) noexcept {
    if(!std::isfinite(cursor.x)||!std::isfinite(cursor.y)||!std::isfinite(cursor.z)||
        !std::isfinite(maximumDistanceMeters)||maximumDistanceMeters<=0) return {};
    NearbyCandidateIndex index;
    if(!BuildNearbyCandidateIndex(segments,tool,index)) return {};
    return CollectNearby(cursor,index,maximumDistanceMeters);
}

std::optional<Candidate> SelectNearest(const ManagedFloat3& cursor,
    const ToolFamily tool, const std::vector<ManagedSegmentSnapshot>& segments,
    const float maximumDistanceMeters) noexcept {
    const auto candidates = CollectNearby(cursor, tool, segments, maximumDistanceMeters);
    std::optional<Candidate> best;
    for (const auto& candidate : candidates)
        if (!best || Better(candidate, *best)) best = candidate;
    return best;
}

std::uint32_t FindLaneUnderPoint(const ManagedSegmentContent& content,
    const ManagedFloat3& point) noexcept {
    if (!std::isfinite(point.x) || !std::isfinite(point.y) ||
        !std::isfinite(point.z)) return NoLaneIndex;
    // TOOL_LANE_PICK_VERTICAL_TOLERANCE: the lane under the point lies within this height of it.
    const auto verticalTolerance = bcc::RequireFloat(bcc::Key::TOOL_LANE_PICK_VERTICAL_TOLERANCE, ConstantsSite);
    if (!verticalTolerance) return NoLaneIndex;
    float best = std::numeric_limits<float>::infinity();
    std::uint32_t result = NoLaneIndex;
    for (const auto& lane : content.lanes) {
        if (!(lane.widthMeters > 0.0f)) continue;
        for (std::size_t i = 1; i < lane.centerline.size(); ++i) {
            const auto& a = lane.centerline[i - 1];
            const auto& b = lane.centerline[i];
            const float dx = b.x - a.x, dz = b.z - a.z;
            const float length2 = dx * dx + dz * dz;
            if (!(length2 > 0.000001f)) continue;
            const float t = ((point.x - a.x) * dx + (point.z - a.z) * dz) / length2;
            if (t < 0.0f || t > 1.0f) continue;
            if (std::abs(point.y - (a.y + t * (b.y - a.y))) > *verticalTolerance) continue;
            const float px = point.x - (a.x + t * dx);
            const float pz = point.z - (a.z + t * dz);
            const float distance2 = px * px + pz * pz;
            const float halfWidth = lane.widthMeters * 0.5f;
            if (distance2 <= halfWidth * halfWidth && distance2 < best) {
                best = distance2;
                result = lane.definitionLaneIndex;
            }
        }
    }
    return result;
}

}  // namespace wo_infrastructure::builder::lane_attachment
