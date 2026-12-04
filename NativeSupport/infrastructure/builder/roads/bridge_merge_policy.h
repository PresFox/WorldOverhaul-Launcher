#pragma once

#include "builder/core/builder_constants.h"
#include "registry/infrastructure_registry.h"
#include "builder/network/managed_segment_tail.h"
#include <cmath>
#include <span>

namespace wo_infrastructure::builder::lane_attachment {

inline bool IsBridgeRamp(const wo_infrastructure::registry::InfrastructureDefinition* definition) noexcept {
    if (!definition || definition->disabled || !definition->placeable ||
        definition->domain != wo_infrastructure::registry::InfrastructureDomain::RoadBridges) return false;
    const auto* bridge = std::get_if<wo_infrastructure::registry::RoadBridgeDefinitionData>(&definition->domainData);
    return bridge && bridge->isRamp;
}

inline bool AllowsBridgeMerge(const wo_infrastructure::registry::InfrastructureDefinition* definition) noexcept {
    if (!definition || definition->disabled ||
        definition->domain != wo_infrastructure::registry::InfrastructureDomain::RoadBridges) return false;
    const auto* bridge = std::get_if<wo_infrastructure::registry::RoadBridgeDefinitionData>(&definition->domainData);
    // A ramp may receive another ramp even without general merge permission.
    return bridge && (bridge->allowMerge || bridge->isRamp);
}

inline bool BridgeAttachmentTargetAllowed(bool ramp,
    const wo_infrastructure::registry::InfrastructureDefinition* target) noexcept {
    // Ramp selection restricts bridge sockets, not ordinary road connections.
    if (!target || target->domain!=wo_infrastructure::registry::InfrastructureDomain::RoadBridges)
        return true;
    return ramp && AllowsBridgeMerge(target);
}

using BridgePoint = segment_ownership::ManagedFloat3;
inline bool FiniteBridgePoint(const BridgePoint& p) noexcept {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}

// Physical tangents only: lane direction edits must never change admission.
inline bool BridgeSampleTangent(std::span<const BridgePoint> axis, std::size_t sample,
    BridgePoint& tangent) noexcept {
    if (sample >= axis.size() || !FiniteBridgePoint(axis[sample])) return false;
    BridgePoint before{}, after{};
    const auto direction = [&](std::size_t i, bool preceding, BridgePoint& value) {
        if (!FiniteBridgePoint(axis[i])) return false;
        const float sign = preceding ? -1.f : 1.f;
        const float x = (axis[i].x-axis[sample].x)*sign;
        const float z = (axis[i].z-axis[sample].z)*sign;
        const float length = std::hypot(x,z);
        if (!std::isfinite(length) || length < .001f) return false;
        value = {x/length,0,z/length}; return true;
    };
    bool hasBefore{}, hasAfter{};
    for (auto i=sample; i>0 && !hasBefore;) hasBefore=direction(--i,true,before);
    for (auto i=sample+1; i<axis.size() && !hasAfter; ++i) hasAfter=direction(i,false,after);
    tangent={before.x+after.x,0,before.z+after.z};
    return (hasBefore || hasAfter) && std::hypot(tangent.x,tangent.z)>.001f;
}

inline bool BridgeMergeAngleAllowed(const BridgePoint& bridge, const BridgePoint& ramp) noexcept {
    if (!FiniteBridgePoint(bridge) || !FiniteBridgePoint(ramp)) return false;
    const double a=std::hypot(double(bridge.x),double(bridge.z));
    const double b=std::hypot(double(ramp.x),double(ramp.z));
    // Joins have no angle cap; malformed or degenerate directions still reject.
    return a>=.001 && b>=.001;
}

inline bool BridgeSocketPosition(const segment_ownership::ManagedSegmentContent& content,
    const segment_ownership::ManagedLane& lane, std::size_t sample, int edge,
    BridgePoint& position) noexcept {
    if ((edge!=-1 && edge!=1) || sample>=content.centerline.size() ||
        sample>=lane.centerline.size() || !std::isfinite(lane.widthMeters) || lane.widthMeters<=0)
        return false;
    // Side identity is retained for merge policy, but the attachment itself
    // belongs on the outermost vehicle lane centre, not another half-width out.
    position=lane.centerline[sample];
    return FiniteBridgePoint(position);
}

// A branch terminates at a lane socket. Reject any subsequent passage through
// the receiving centreline at deck height (within ROAD_BRIDGE_RAMP_CROSSING_HEIGHT); an unrelated over/underpass is
// not a join. A missing constant counts as a crossing (the join is refused).
inline bool BridgeRampCrossesTarget(std::span<const BridgePoint> ramp,
    std::span<const BridgePoint> target) noexcept {
    const auto crossingHeight = builder_core::constants::RequireFloat(
        builder_core::constants::Key::ROAD_BRIDGE_RAMP_CROSSING_HEIGHT, "bridge_merge_policy");
    if (!crossingHeight) return true;
    const auto cross=[](double x,double z,double a,double b) {return x*b-z*a;};
    for (std::size_t i=1;i<ramp.size();++i) for (std::size_t j=1;j<target.size();++j) {
        const auto a=ramp[i-1], b=ramp[i], c=target[j-1], d=target[j];
        if (!FiniteBridgePoint(a)||!FiniteBridgePoint(b)||!FiniteBridgePoint(c)||!FiniteBridgePoint(d)) return true;
        const double rx=double(b.x)-a.x, rz=double(b.z)-a.z;
        const double sx=double(d.x)-c.x, sz=double(d.z)-c.z;
        const double den=cross(rx,rz,sx,sz);
        if (std::abs(den)<1.e-9) continue;
        const double t=cross(double(c.x)-a.x,double(c.z)-a.z,sx,sz)/den;
        const double u=cross(double(c.x)-a.x,double(c.z)-a.z,rx,rz)/den;
        if (t<0 || t>1 || u<0 || u>1) continue;
        // Contact at the ramp's terminal points is expected. Interior vertices
        // still count so inserting a sample cannot hide a crossing.
        if ((i==1 && t<=1.e-6) || (i+1==ramp.size() && t>=1.-1.e-6)) continue;
        if (std::abs((a.y+t*(b.y-a.y))-(c.y+u*(d.y-c.y)))<*crossingHeight) return true;
    }
    return false;
}

inline bool BridgeMergeGeometryAllowed(std::span<const BridgePoint> ramp, bool atStart,
    const BridgePoint& socket, std::span<const BridgePoint> target, std::size_t sample) noexcept {
    // ROAD_BRIDGE_RAMP_SOCKET_DISTANCE: the ramp end lies this close to its socket (plan and height).
    const auto socketDistance = builder_core::constants::RequireFloat(
        builder_core::constants::Key::ROAD_BRIDGE_RAMP_SOCKET_DISTANCE, "bridge_merge_policy");
    if (!socketDistance || ramp.size()<2 || !FiniteBridgePoint(socket)) return false;
    const auto endpoint=atStart?ramp.front():ramp.back();
    if (!FiniteBridgePoint(endpoint) || std::hypot(endpoint.x-socket.x,endpoint.z-socket.z)>*socketDistance ||
        std::abs(endpoint.y-socket.y)>*socketDistance) return false;
    BridgePoint bridge{}, branch{};
    if (!BridgeSampleTangent(target,sample,bridge) ||
        !BridgeSampleTangent(ramp,atStart?0:ramp.size()-1,branch)) return false;
    return BridgeMergeAngleAllowed(bridge,branch) && !BridgeRampCrossesTarget(ramp,target);
}
} // namespace wo_infrastructure::builder::lane_attachment
