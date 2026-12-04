#pragma once
#include "builder/core/registry.h"
#include <algorithm>
#include <cmath>
#include <optional>

namespace wo_infrastructure::builder::lane_policy
{
using namespace segment_ownership;
struct Access { std::vector<TrafficCategoryId> longitudinal, crossing; };
struct SegmentMetadataEdit {
    WorldSegmentId segment{};
    std::uint64_t expectedRevision{}, expectedGeneration{};
    bool isRoundabout{};
};
struct Edit
{
    WorldSegmentId segment{};
    std::uint32_t lane{NoLaneIndex};
    ManagedLaneDirection direction{ManagedLaneDirection::None};
    bool followRegistry{};
    bool markings{};
    float origin{};
    float stationSign{1};
    std::uint64_t expectedRevision{}, expectedGeneration{};
    bool directionPolicy{true};
    std::optional<Access> access;
    bool resetAccess{};
    std::optional<traffic::LaneConditions> conditions;
};
inline float Distance(ManagedFloat3 a, ManagedFloat3 b)
{
    return std::sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y) +
                     (a.z - b.z) * (a.z - b.z));
}
inline float Length(const std::vector<ManagedFloat3> &line)
{
    float result = 0;
    for (std::size_t i = 1; i < line.size(); ++i)
        result += Distance(line[i - 1], line[i]);
    return result;
}
inline float Station(const std::vector<ManagedFloat3> &line, ManagedFloat3 point)
{
    float best = 1e30f, station = 0, result = 0;
    for (std::size_t i = 1; i < line.size(); ++i)
    {
        const auto a = line[i - 1], b = line[i];
        const float length = Distance(a, b);
        if (length < 1e-5f)
            continue;
        const float t = std::clamp(((point.x - a.x) * (b.x - a.x) + (point.y - a.y) * (b.y - a.y) +
                                    (point.z - a.z) * (b.z - a.z)) /
                                       (length * length),
                                   0.f, 1.f);
        const ManagedFloat3 q{a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t};
        const float d = Distance(q, point);
        if (d < best)
        {
            best = d;
            result = station + t * length;
        }
        station += length;
    }
    return result;
}
inline bool Vehicle(const ManagedLane &lane)
{
    constexpr auto mask = ManagedLaneCapability::RoadVehicles | ManagedLaneCapability::Tram |
                          ManagedLaneCapability::Trolley;
    return !HasFeature(lane.features, ManagedLaneFeature::Divider) &&
           (lane.capabilityBits & static_cast<std::uint64_t>(mask));
}
inline ManagedLaneDirection DefaultDirection(const ManagedLane& lane)
{
    return lane.constructionDirection == ManagedLaneDirection::None ? lane.registryDirection : lane.constructionDirection;
}
inline bool Apply(ManagedLane &lane, const Edit &edit)
{
    const auto direction = edit.followRegistry ? DefaultDirection(lane) : edit.direction;
    if (edit.directionPolicy && (!Vehicle(lane) ||
        (direction != ManagedLaneDirection::AToB && direction != ManagedLaneDirection::BToA) ||
        !std::isfinite(edit.origin) || (edit.stationSign != 1 && edit.stationSign != -1)))
        return false;
    if(edit.access&&edit.resetAccess)return false;
    const auto validList=[](const auto& values,const auto& supported) {
        std::vector<TrafficCategoryId> seen;
        for(auto value:values) {
            if(!value||std::find(supported.begin(),supported.end(),value)==supported.end()||
                std::find(seen.begin(),seen.end(),value)!=seen.end())return false;
            seen.push_back(value);
        }
        return true;
    };
    if(edit.access&&(!validList(edit.access->longitudinal,lane.supports)||
        !validList(edit.access->crossing,lane.crossing)))return false;
    if(edit.conditions&&static_cast<unsigned>(edit.conditions->surface)>
        static_cast<unsigned>(traffic::SurfaceState::Impassable))return false;
    if(edit.directionPolicy) {
        lane.direction = direction;
        lane.directionEdited = true;
        lane.directionFollowsRegistry = edit.followRegistry;
        lane.oneWayMarkingsEnabled = edit.markings;
        lane.markingOriginMeters = edit.origin;
        lane.markingStationSign = edit.stationSign;
    }
    if(edit.access) {
        if(!lane.accessEdited){lane.registryAllowedLongitudinal=lane.allowedLongitudinal;lane.registryAllowedCrossing=lane.allowedCrossing;}
        lane.allowedLongitudinal=edit.access->longitudinal;lane.allowedCrossing=edit.access->crossing;lane.accessEdited=true;
    } else if(edit.resetAccess&&lane.accessEdited) {
        lane.allowedLongitudinal=std::move(lane.registryAllowedLongitudinal);
        lane.allowedCrossing=std::move(lane.registryAllowedCrossing);lane.accessEdited=false;
    }
    if(edit.conditions)lane.conditions=*edit.conditions;
    return true;
}
inline std::optional<Edit> ForEndpoint(const ManagedSegmentSnapshot &segment, WorldLaneId laneId,
                                       std::uint32_t index, ManagedEndpointSide side,
                                       std::uint64_t revision, std::uint64_t generation, bool reset)
{
    if (!segment.id || !segment.content || segment.content->revision != revision ||
        segment.content->registryGeneration != generation ||
        (side != ManagedEndpointSide::A && side != ManagedEndpointSide::B))
        return {};
    const auto lane = std::find_if(
        segment.content->lanes.begin(), segment.content->lanes.end(),
        [&](const auto &l) { return l.id == laneId && l.definitionLaneIndex == index; });
    if (lane == segment.content->lanes.end() || !Vehicle(*lane))
        return {};
    return Edit{segment.id,
                index,
                side == ManagedEndpointSide::A ? ManagedLaneDirection::BToA
                                               : ManagedLaneDirection::AToB,
                reset,
                !reset,
                lane->markingOriginMeters,
                lane->markingStationSign,
                revision,
                generation};
}
inline void Inherit(ManagedLane &lane, const ManagedLane &old)
{
    lane.conditions=old.conditions;
    if(old.accessEdited) {
        lane.registryAllowedLongitudinal=lane.allowedLongitudinal;lane.registryAllowedCrossing=lane.allowedCrossing;
        lane.allowedLongitudinal=old.allowedLongitudinal;lane.allowedCrossing=old.allowedCrossing;
        std::erase_if(lane.allowedLongitudinal,[&](auto c){return std::find(lane.supports.begin(),lane.supports.end(),c)==lane.supports.end();});
        std::erase_if(lane.allowedCrossing,[&](auto c){return std::find(lane.crossing.begin(),lane.crossing.end(),c)==lane.crossing.end();});
        lane.accessEdited=true;
    }
    lane.directionEdited = old.directionEdited;
    lane.directionFollowsRegistry = old.directionFollowsRegistry;
    if (old.directionEdited)
        lane.direction = old.directionFollowsRegistry ? DefaultDirection(lane) : old.direction;
    lane.oneWayMarkingsEnabled = old.oneWayMarkingsEnabled;
    lane.markingOriginMeters = old.markingOriginMeters;
    lane.markingStationSign = old.markingStationSign;
    if (lane.centerline.size() > 1 && old.centerline.size() > 1)
    {
        const auto first = Station(old.centerline, lane.centerline.front());
        const auto last = Station(old.centerline, lane.centerline.back());
        lane.markingOriginMeters += old.markingStationSign * first;
        if (last < first)
        {
            std::swap(lane.conditions.changeAcrossLeft,lane.conditions.changeAcrossRight);
            lane.markingStationSign = -old.markingStationSign;
            if (lane.directionEdited && !lane.directionFollowsRegistry)
                lane.direction = lane.direction == ManagedLaneDirection::AToB
                                     ? ManagedLaneDirection::BToA
                                     : ManagedLaneDirection::AToB;
        }
    }
}
std::shared_ptr<ManagedSegmentContent> Clone(ManagedSegmentContentPtr source);
ManagedSegmentTrafficStatePtr Traffic(const ManagedSegmentContent &content,
                                      ManagedSegmentTrafficStatePtr previous = {});
} // namespace wo_infrastructure::builder::lane_policy
