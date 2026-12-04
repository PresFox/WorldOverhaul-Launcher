#include "rendering/managed_junction_priority_visuals.h"
#include "builder/core/builder_constants.h"
#include "builder/network/managed_lane_policy.h"
#include <algorithm>
#include <cmath>
#include <set>

namespace wo_infrastructure::rendering::junction_priority_visuals
{
namespace
{
using Rule = traffic::PriorityRule;
// Audited installed 512x1024 DDS: six teeth occupy alpha pixels x20..494,
// y37..134 and point toward increasing V. Crop the empty atlas vertically,
// keeping a small transparent margin; reuse the registered material unchanged.
constexpr float TeethVMinimum = 32.f / 1024.f, TeethVMaximum = 140.f / 1024.f;
ManagedFloat3 Point(const ManagedLane &lane, float station)
{
    for (std::size_t i = 1; i < lane.centerline.size(); ++i)
    {
        const auto a = lane.centerline[i-1], b = lane.centerline[i];
        const float length = builder::lane_policy::Distance(a, b);
        if (length > 1e-6f && station <= length)
        {
            const float t = std::clamp(station / length, 0.f, 1.f);
            return {a.x + (b.x-a.x)*t, a.y + (b.y-a.y)*t, a.z + (b.z-a.z)*t};
        }
        station -= length;
    }
    return lane.centerline.back();
}
float Height(const ManagedSegmentSnapshot &segment, std::uint32_t lane)
{
    for (const auto &layer : segment.content->renderLayers)
        if (layer.kind == ManagedRenderLayerKind::LaneSurface &&
            std::find(layer.sourceLaneIndices.begin(), layer.sourceLaneIndices.end(), lane) !=
                layer.sourceLaneIndices.end())
            return layer.verticalOffsetMeters;
    return 0;
}
Rule Effective(const ManagedJunction &junction, const ManagedJunctionApproach &approach,
               std::uint32_t lane)
{
    Rule fallback = Rule::Uncontrolled;
    for (const auto &control : junction.controls.incoming)
        if (control.approach == approach.id)
        {
            if (control.laneIndex == lane) return control.priority;
            if (control.laneIndex == NoLaneIndex) fallback = control.priority;
        }
    return fallback;
}
bool Incoming(const ManagedJunctionApproach &approach, const ManagedLane &lane)
{
    if (!builder::lane_policy::Vehicle(lane)) return false;
    if (approach.kind == ManagedJunctionApproachKind::InteriorBefore)
        return lane.direction == ManagedLaneDirection::AToB;
    if (approach.kind == ManagedJunctionApproachKind::InteriorAfter)
        return lane.direction == ManagedLaneDirection::BToA;
    return (approach.segmentSide == ManagedEndpointSide::A && lane.direction == ManagedLaneDirection::BToA) ||
           (approach.segmentSide == ManagedEndpointSide::B && lane.direction == ManagedLaneDirection::AToB);
}
bool Finite(ManagedFloat3 p)
{
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}
// The roadside sign walks upstream in these steps, at most this far, off another approach's road (live 2026-10-24,
// junction 3077: a branch merging on the right put the host's priority sign inside the branch's lanes).
constexpr float SignSearchStepMeters = .5f, SignSearchMaximumMeters = 25.f;
// Plan distance from `p` to a lane's centreline polyline; infinity for an unusable lane.
float PlanDistance(const ManagedLane &lane, ManagedFloat3 p)
{
    float best = INFINITY;
    for (std::size_t i = 1; i < lane.centerline.size(); ++i)
    {
        const auto a = lane.centerline[i-1], b = lane.centerline[i];
        const float dx = b.x - a.x, dz = b.z - a.z, length2 = dx*dx + dz*dz;
        const float t = length2 > 1e-12f ? std::clamp(((p.x-a.x)*dx + (p.z-a.z)*dz) / length2, 0.f, 1.f) : 0.f;
        best = std::min(best, std::hypot(p.x - (a.x + dx*t), p.z - (a.z + dz*t)));
    }
    return best;
}
struct Inbound
{
    const ManagedLane *lane;
    const ManagedJunctionPort *port;
    Rule rule;
    float sign, boundary, lineNear, lineFar;
};
bool ValidateControls(const ManagedJunction &junction)
{
    std::set<std::pair<ManagedJunctionApproachId, std::uint32_t>> used;
    for (const auto &control : junction.controls.incoming)
    {
        if (control.priority > Rule::Stop || !used.emplace(control.approach, control.laneIndex).second)
            return false;
        const auto approach = std::find_if(junction.approaches.begin(), junction.approaches.end(),
            [&](const auto &a) { return a.id == control.approach; });
        if (approach == junction.approaches.end() || (control.laneIndex != NoLaneIndex &&
            std::none_of(approach->ports.begin(), approach->ports.end(),
                [&](const auto &p) { return p.definitionLaneIndex == control.laneIndex; }))) return false;
    }
    return true;
}
} // namespace

bool Build(std::span<const ManagedSegmentSnapshot> segments, const ManagedJunctionNetwork &network,
           std::span<const road_markings::Decal> existingMarkings,
           const Assets &assets, Output &output, const ManagedJunctionNetwork* cutNetwork) noexcept
{
    try
    {
        Output next;
        for (const auto &junction : network.junctions)
        {
            if (!ValidateControls(junction)) return false;
            if (IsManagedRoadConnection(junction) || junction.controls.signalsEnabled || junction.controls.incoming.empty()) continue;
            // ROAD_SIGN_YIELD_TEETH_DEPTH / _CLEARANCE: the yield teeth band and its gap to the crosswalk (m);
            // ROAD_SIGN_PRIORITY_EDGE_OFFSET / _SCALE: the roadside sign beyond the road edge and its mesh scale.
            // A missing key builds no priority visuals.
            namespace bcc = builder::builder_core::constants;
            constexpr const char* site = "managed_junction_priority_visuals";
            const auto yieldDepth = bcc::RequireFloat(bcc::Key::ROAD_SIGN_YIELD_TEETH_DEPTH, site);
            const auto yieldClearance = bcc::RequireFloat(bcc::Key::ROAD_SIGN_YIELD_TEETH_CLEARANCE, site);
            const auto signEdgeOffset = bcc::RequireFloat(bcc::Key::ROAD_SIGN_PRIORITY_EDGE_OFFSET, site);
            const auto signScale = bcc::RequireFloat(bcc::Key::ROAD_SIGN_PRIORITY_SCALE, site);
            if (!yieldDepth || !yieldClearance || !signEdgeOffset || !signScale) return false;
            for (const auto &approach : junction.approaches)
            {
                const auto segment = std::find_if(segments.begin(), segments.end(),
                    [&](const auto &s) { return s.id == approach.segmentId; });
                if (segment == segments.end() || !segment->content) continue;
                std::vector<Inbound> incoming;
                for (const auto &port : approach.ports)
                {
                    const auto lane = std::find_if(segment->content->lanes.begin(), segment->content->lanes.end(),
                        [&](const auto &l) { return l.definitionLaneIndex == port.definitionLaneIndex; });
                    if (lane == segment->content->lanes.end() || !Incoming(approach, *lane)) continue;
                    if (lane->centerline.size() < 2 || !std::isfinite(lane->widthMeters) || lane->widthMeters <= 0 ||
                        !std::all_of(lane->centerline.begin(), lane->centerline.end(), Finite)) return false;
                    const float sign = lane->direction == ManagedLaneDirection::BToA ? 1.f : -1.f;
                    const float boundary = builder::lane_policy::Station(lane->centerline, ManagedJunctionBoundaryPosition(port));
                    float yieldNear = boundary;
                    for (const auto &marking : existingMarkings)
                        if (marking.kind == road_markings::Kind::Crossing && marking.junction == junction.id &&
                            marking.approach == approach.id && marking.segment == segment->id &&
                            marking.lane == lane->definitionLaneIndex)
                            for (const auto &v : marking.vertices)
                            {
                                const float station = builder::lane_policy::Station(lane->centerline,
                                    {v.position[0], v.position[1], v.position[2]});
                                if ((station - yieldNear) * sign > 0) yieldNear = station;
                            }
                    yieldNear += *yieldClearance * sign;
                    incoming.push_back({&*lane, &port, Effective(junction, approach, lane->definitionLaneIndex),
                                        sign, boundary, yieldNear, yieldNear + *yieldDepth * sign});
                }
                if (incoming.empty()) continue;
                for (const auto &item : incoming)
                {
                    // Prepare resources independently of construction progress, as
                    // for arrows/crossings. The renderer gates them on the live
                    // supporting road; cached lane conditions can predate completion.
                    if (item.rule != Rule::Yield || !item.lane->supportsRoadMarkings) continue;
                    if (!assets.sharkTeethMaterial) return false;
                    road_markings::Decal paint{road_markings::Kind::Yield, segment->id,
                        item.lane->definitionLaneIndex, junction.id, assets.sharkTeethMaterial};
                    paint.approach = approach.id;
                    if (!road_markings::PrepareLaneMarking(paint, *segment, *item.lane,
                        std::min(item.lineNear, item.lineFar), std::max(item.lineNear, item.lineFar),
                        cutNetwork ? *cutNetwork : network, existingMarkings, item.lane->widthMeters, TeethVMinimum, TeethVMaximum)) return false;
                    if (!paint.vertices.empty()) next.markings.push_back(std::move(paint));
                }
                const auto rule = incoming.front().rule;
                if ((rule != Rule::Yield && rule != Rule::Priority) ||
                    std::any_of(incoming.begin(), incoming.end(), [&](const auto &item) {
                        return item.rule != rule;
                    })) continue;
                void *mesh = rule == Rule::Yield ? assets.giveWayMesh : assets.priorityMesh;
                if (!mesh) return false;
                const auto &reference = incoming.front();
                const float length = builder::lane_policy::Length(reference.lane->centerline);
                float signStation = (reference.lineNear + reference.lineFar) * .5f;
                if (signStation < 0 || signStation > length) continue;
                auto outward = reference.port->boundary ? reference.port->boundary->outwardTangent : approach.outwardTangent;
                const float tangentLength = std::hypot(outward.x, outward.z);
                if (!Finite(outward) || tangentLength <= 1e-6f) return false;
                outward = {outward.x / tangentLength, 0, outward.z / tangentLength};
                // The pole beyond the complete road at a station, for an outward direction there.
                const auto roadside = [&](const float station, const ManagedFloat3 out, ManagedFloat3 &position) {
                    const auto center = Point(*reference.lane, station);
                    // Incoming right equals outward left. Include sidewalks/dividers
                    // in the road profile so the pole is outside the complete road.
                    const ManagedFloat3 right{-out.z, 0, out.x};
                    float outer = -1e30f;
                    ManagedFloat3 edgePoint;
                    for (const auto &lane : segment->content->lanes)
                    {
                        if (lane.centerline.size() < 2 || !std::isfinite(lane.widthMeters) || lane.widthMeters <= 0) continue;
                        const auto point = Point(lane, builder::lane_policy::Station(lane.centerline, center));
                        const float offset = (point.x - center.x) * right.x + (point.z - center.z) * right.z + lane.widthMeters * .5f;
                        if (offset > outer)
                        {
                            outer = offset;
                            edgePoint = {point.x + right.x * lane.widthMeters * .5f,
                                         point.y + Height(*segment, lane.definitionLaneIndex),
                                         point.z + right.z * lane.widthMeters * .5f};
                        }
                    }
                    if (outer == -1e30f || !Finite(edgePoint)) return false;
                    position = {edgePoint.x + right.x * *signEdgeOffset, edgePoint.y, edgePoint.z + right.z * *signEdgeOffset};
                    return true;
                };
                // The other roads of the junction (an interior pair shares this segment: never itself).
                std::vector<const ManagedLane *> others;
                for (const auto &other : junction.approaches)
                {
                    if (other.segmentId == segment->id) continue;
                    const auto found = std::find_if(segments.begin(), segments.end(),
                        [&](const auto &s) { return s.id == other.segmentId; });
                    if (found == segments.end() || !found->content) continue;
                    for (const auto &lane : found->content->lanes)
                        if (lane.centerline.size() >= 2 && std::isfinite(lane.widthMeters) && lane.widthMeters > 0)
                            others.push_back(&lane);
                }
                // The pole keeps the edge offset from every other road as from its own.
                const auto onOtherRoad = [&](const ManagedFloat3 p) {
                    return std::any_of(others.begin(), others.end(), [&](const ManagedLane *lane) {
                        return PlanDistance(*lane, p) < lane->widthMeters * .5f + *signEdgeOffset;
                    });
                };
                ManagedFloat3 position;
                if (!roadside(signStation, outward, position)) return false;
                // Upstream (reference.sign) until the pole is off the other roads, the outward taken from the lane
                // there; nowhere within SignSearchMaximumMeters (or the lane's start): no sign.
                bool clear = !onOtherRoad(position);
                for (float walked = SignSearchStepMeters; !clear && walked <= SignSearchMaximumMeters;
                     walked += SignSearchStepMeters)
                {
                    const float station = signStation + walked * reference.sign;
                    const float ahead = station + SignSearchStepMeters * reference.sign;
                    if (station < 0 || station > length || ahead < 0 || ahead > length) break;
                    const auto here = Point(*reference.lane, station), there = Point(*reference.lane, ahead);
                    const float run = std::hypot(there.x - here.x, there.z - here.z);
                    if (!(run > 1e-6f)) break;
                    const ManagedFloat3 out{(there.x - here.x) / run, 0, (there.z - here.z) / run};
                    if (!roadside(station, out, position)) return false;
                    outward = out;
                    clear = !onOtherRoad(position);
                }
                if (!clear) continue;
                Sign sign;
                sign.segment = segment->id; sign.junction = junction.id; sign.approach = approach.id;
                sign.priority = rule; sign.mesh = mesh; sign.forward = outward;
                // Shared roadsign.nmf hash 4f1ea519... has front normal +Z;
                // C3D's load conversion mirrors X, preserving this front axis.
                // C3DVec3GetRotationXY(+Z) returns yaw zero. Keep the pole upright.
                sign.position = position;
                sign.scale = {*signScale, *signScale, *signScale};
                next.signs.push_back(sign);
            }
        }
        output = std::move(next);
        return true;
    }
    catch (...) { return false; }
}
} // namespace wo_infrastructure::rendering::junction_priority_visuals
