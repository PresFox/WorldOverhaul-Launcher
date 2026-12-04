#include "builder/roads/placement_diagnostics.h"
#include "builder/junctions/managed_junction_geometry.h"
#include "builder/core/builder_constants.h"

#include <clipper2/clipper.engine.h>

#include <algorithm>
#include <cmath>
#include <iterator>
#include <map>
#include <numbers>
#include <set>
#include <source_location>
#include <string>
#include <tuple>
#include <limits>

namespace wo_infrastructure::builder::segment_ownership {
namespace {

namespace bcc = builder_core::constants;
constexpr const char* ConstantsSite = "managed_junction_geometry";

// ValidateManagedJunctionGeometry rejecting one junction of an isolating build is reported by
// the caller once, with the line of the failed check; its own severity-2 line is muted.
thread_local bool g_validationQuiet{};
thread_local unsigned g_lastValidationLine{};
struct ValidationQuiet final {
    bool previous{g_validationQuiet};
    ValidationQuiet() noexcept { g_validationQuiet = true; }
    ~ValidationQuiet() noexcept { g_validationQuiet = previous; }
    ValidationQuiet(const ValidationQuiet&) = delete;
    ValidationQuiet& operator=(const ValidationQuiet&) = delete;
};
bool ValidationFail(const std::source_location where = std::source_location::current()) noexcept {
    g_lastValidationLine = static_cast<unsigned>(where.line());
    return g_validationQuiet ? false : placement_diagnostics::Fail("junction geometry validation failed", where);
}

bool Finite(const ManagedFloat3& p) noexcept {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}

const ManagedJunctionApproach* FindApproach(const ManagedJunction& junction,
    const ManagedJunctionApproachId id) noexcept {
    const auto found = std::find_if(junction.approaches.begin(),
        junction.approaches.end(), [id](const auto& approach) {
            return approach.id == id;
        });
    return found == junction.approaches.end() ? nullptr : &*found;
}

const ManagedJunctionPort* FindPort(const ManagedJunctionApproach& approach,
    const std::uint32_t lane) noexcept {
    const auto found = std::find_if(approach.ports.begin(), approach.ports.end(),
        [lane](const auto& port) {
            return port.definitionLaneIndex == lane;
        });
    return found == approach.ports.end() ? nullptr : &*found;
}

using PhysicalKey = std::tuple<ManagedJunctionApproachId, std::uint32_t,
    ManagedJunctionApproachId, std::uint32_t>;

PhysicalKey Key(const ManagedJunctionMovement& movement) noexcept {
    const auto first = std::pair{movement.from.approachId,
        movement.from.definitionLaneIndex};
    const auto second = std::pair{movement.to.approachId,
        movement.to.definitionLaneIndex};
    return first < second ? PhysicalKey{first.first, first.second,
        second.first, second.second} : PhysicalKey{second.first, second.second,
        first.first, first.second};
}

ManagedFloat3 Add(const ManagedFloat3& a, const ManagedFloat3& b) noexcept {
    return {a.x + b.x, a.y + b.y, a.z + b.z};
}

ManagedFloat3 Subtract(const ManagedFloat3& a,
    const ManagedFloat3& b) noexcept {
    return {a.x - b.x, a.y - b.y, a.z - b.z};
}

ManagedFloat3 Scale(const ManagedFloat3& value, const float scale) noexcept {
    return {value.x * scale, value.y * scale, value.z * scale};
}

float Cross2D(const ManagedFloat3& a, const ManagedFloat3& b) noexcept {
    return a.x * b.z - a.z * b.x;
}

float Cross2D(const ManagedFloat3& a, const ManagedFloat3& b,
    const ManagedFloat3& c) noexcept {
    return (b.x - a.x) * (c.z - b.z) -
        (b.z - a.z) * (c.x - b.x);
}

float DistanceSquared2D(const ManagedFloat3& a,
    const ManagedFloat3& b) noexcept {
    const float x = b.x - a.x;
    const float z = b.z - a.z;
    return x * x + z * z;
}

ManagedFloat3 Quadratic(const ManagedFloat3& a, const ManagedFloat3& control,
    const ManagedFloat3& b, const float t) noexcept {
    const float u = 1.0f - t;
    return Add(Add(Scale(a, u * u), Scale(control, 2.0f * u * t)),
        Scale(b, t * t));
}

struct ApproachFrame final {
    const ManagedJunctionApproach* approach{};
    ManagedFloat3 direction;
    ManagedFloat3 right;
    ManagedFloat3 left;
    float angle{};
};

bool BuildFrame(const ManagedJunctionApproach& approach,
    const ManagedLaneCapability surfaceCapability,
    ApproachFrame& output) {
    const auto reference = std::find_if(approach.ports.begin(),approach.ports.end(),
        [&](const auto& port) { return HasCapability(port.capabilities,surfaceCapability); });
    const auto tangent = reference != approach.ports.end() && reference->boundary ?
        reference->boundary->outwardTangent : approach.outwardTangent;
    const float length = std::hypot(tangent.x,tangent.z);
    if (!std::isfinite(length) || length <= 0.0001f) return false;
    output.approach = &approach;
    output.direction = {tangent.x / length, 0.0f,tangent.z / length};
    output.angle = std::atan2(output.direction.z, output.direction.x);
    const ManagedFloat3 normal{-output.direction.z, 0.0f,
        output.direction.x};
    float leftEdge = -std::numeric_limits<float>::infinity();
    float rightEdge = std::numeric_limits<float>::infinity();
    bool found{};
    for (const auto& port : approach.ports) {
        if (!HasCapability(port.capabilities, surfaceCapability)) continue;
        const auto center = ManagedJunctionBoundaryPosition(port);
        const float lateral = center.x * normal.x + center.z * normal.z;
        const float candidateLeft = lateral + port.widthMeters * 0.5f;
        const float candidateRight = lateral - port.widthMeters * 0.5f;
        if (candidateLeft > leftEdge) {
            leftEdge = candidateLeft;
            output.left = Add(center, Scale(normal, port.widthMeters * 0.5f));
        }
        if (candidateRight < rightEdge) {
            rightEdge = candidateRight;
            output.right = Add(center, Scale(normal, -port.widthMeters * 0.5f));
        }
        found = true;
    }
    return found && Finite(output.left) && Finite(output.right);
}

// `maximumReach`: ROAD_JUNCTION_CORNER_MAX_REACH, no rounded curb return beyond it along an arm.
bool CornerControl(const ApproachFrame& first, const ApproachFrame& second, const float maximumReach,
    ManagedFloat3& control) noexcept {
    const auto u = Scale(first.direction, -1.0f);
    const auto v = Scale(second.direction, -1.0f);
    const float denominator = Cross2D(u, v);
    if (std::abs(denominator) <= 0.001f) return false;
    const auto delta = Subtract(second.right, first.left);
    const float alongFirst = Cross2D(delta, v) / denominator;
    const float alongSecond = Cross2D(delta, u) / denominator;
    if (!std::isfinite(alongFirst) || !std::isfinite(alongSecond) ||
        alongFirst < 0.0f || alongSecond < 0.0f ||
        alongFirst > maximumReach || alongSecond > maximumReach) return false;
    control = Add(first.left, Scale(u, alongFirst));
    control.y = (first.left.y + second.right.y) * 0.5f;
    return Finite(control);
}

bool UnionApproachProfiles(const ManagedJunction& junction,
    const std::vector<ApproachFrame>& frames,
    const ManagedLaneCapability capability,
    ManagedJunctionSurface& surface) {
    auto& boundary = surface.boundary;
    if (boundary.empty()) return false;
    const auto origin = boundary.front();
    Clipper2Lib::PathsD paths;
    std::vector<std::vector<ManagedFloat3>> profiles;
    const auto append = [&](std::vector<ManagedFloat3> profile) {
        Clipper2Lib::PathD path;
        path.reserve(profile.size());
        double area{};
        for (std::size_t i = 0; i < profile.size(); ++i) {
            const auto& a = profile[i];
            const auto& b = profile[(i + 1) % profile.size()];
            const double ax = static_cast<double>(a.x) - origin.x;
            const double az = static_cast<double>(a.z) - origin.z;
            const double bx = static_cast<double>(b.x) - origin.x;
            const double bz = static_cast<double>(b.z) - origin.z;
            path.emplace_back(ax, az);
            area += ax * bz - bx * az;
        }
        if (std::abs(area) <= 0.00001) return;
        if (area < 0.0) std::reverse(path.begin(), path.end());
        paths.push_back(std::move(path));
        profiles.push_back(std::move(profile));
    };
    // The angular outline supplies the spaces and rounded returns between
    // mouths. Actual lane footprints restore coverage where short, overlapping
    // mouths make that outline cross itself. No physical port is relocated.
    append(boundary);
    for (const auto& frame : frames) {
        const ManagedFloat3 normal{-frame.direction.z, 0.0f, frame.direction.x};
        for (const auto& port : frame.approach->ports) {
            if (!HasCapability(port.capabilities, capability)) continue;
            const auto halfWidth = Scale(normal, port.widthMeters * 0.5f);
            const auto cut = ManagedJunctionBoundaryPosition(port);
            append({Subtract(port.worldPosition, halfWidth),
                Add(port.worldPosition, halfWidth), Add(cut, halfWidth),
                Subtract(cut, halfWidth)});
        }
    }
    // The central fill owns road movement coverage. Union each corridor's
    // actual strip quads instead of drawing many coplanar road ribbons over it.
    std::set<PhysicalKey> corridors;
    for (const auto& movement : junction.movements) {
        if (movement.movement == ManagedEndpointMovement::Crossing ||
            !HasCapability(movement.capabilities, capability) ||
            !corridors.insert(Key(movement)).second) continue;
        const auto* fromApproach = FindApproach(junction, movement.from.approachId);
        const auto* toApproach = FindApproach(junction, movement.to.approachId);
        if (!fromApproach || !toApproach) return false;
        const auto* from = FindPort(*fromApproach, movement.from.definitionLaneIndex);
        const auto* to = FindPort(*toApproach, movement.to.definitionLaneIndex);
        if (!from || !to || movement.centerline.size() < 2) return false;
        const float halfWidth = std::min(from->widthMeters, to->widthMeters) * 0.5f;
        std::vector<ManagedFloat3> left, right;
        for (std::size_t i = 0; i < movement.centerline.size(); ++i) {
            const auto before = i ? i-1 : i;
            const auto after = std::min(i+1,movement.centerline.size()-1);
            const auto delta = Subtract(movement.centerline[after],movement.centerline[before]);
            const float length = std::hypot(delta.x,delta.z);
            if (!std::isfinite(length) || length <= 0.0001f) return false;
            const ManagedFloat3 offset{-delta.z * halfWidth / length,0,delta.x * halfWidth / length};
            left.push_back(Add(movement.centerline[i],offset));
            right.push_back(Subtract(movement.centerline[i],offset));
            if (i) append({left[i-1],left[i],right[i],right[i-1]});
        }
    }
    // Quantize once on a grid representable by native world-space floats.
    // Finer intersections can cross again when rounded back to the game near
    // map edges, invalidating an otherwise simple Clipper polygon.
    float maximumCoordinate = 1.0f;
    for (const auto& profile : profiles)
        for (const auto& point : profile)
            maximumCoordinate = std::max({maximumCoordinate,std::abs(point.x),std::abs(point.z)});
    const double nativeSpacing = std::nextafter(maximumCoordinate,
        std::numeric_limits<float>::infinity()) - maximumCoordinate;
    int precision = 4;
    while (precision > -8 && std::pow(2.0,-std::ilogb(std::pow(10.0,precision))-1) < nativeSpacing)
        --precision;
    Clipper2Lib::ClipperD clipper(precision);
    clipper.PreserveCollinear(false);
    clipper.AddSubject(paths);
    Clipper2Lib::PathsD united;
    if (!clipper.Execute(Clipper2Lib::ClipType::Union,
            Clipper2Lib::FillRule::Positive, united)) return false;
    const auto convert = [&](const Clipper2Lib::PathD& path) {
        std::vector<ManagedFloat3> result;
        result.reserve(path.size());
        for (const auto& point : path) {
            const double x = point.x + origin.x;
            const double z = point.y + origin.z;
            double nearest = std::numeric_limits<double>::infinity();
            float height = origin.y;
            // New intersection vertices inherit height from their input edge;
            // this also preserves the original boundary elevations on slopes.
            for (const auto& profile : profiles) {
                for (std::size_t i = 0; i < profile.size(); ++i) {
                    const auto& a = profile[i];
                    const auto& b = profile[(i + 1) % profile.size()];
                    const double dx = static_cast<double>(b.x) - a.x;
                    const double dz = static_cast<double>(b.z) - a.z;
                    const double lengthSquared = dx * dx + dz * dz;
                    const double t = lengthSquared > 0.0 ? std::clamp(
                        ((x - a.x) * dx + (z - a.z) * dz) / lengthSquared,
                        0.0, 1.0) : 0.0;
                    const double ex = x - a.x - t * dx;
                    const double ez = z - a.z - t * dz;
                    const double distance = ex * ex + ez * ez;
                    if (distance < nearest) {
                        nearest = distance;
                        height = static_cast<float>(a.y + t * (b.y - a.y));
                    }
                }
            }
            result.push_back({static_cast<float>(x), height, static_cast<float>(z)});
        }
        return result;
    };
    surface.contours.clear();
    for (const auto& path : united) {
        auto contour = convert(path);
        if (contour.size() >= 3) surface.contours.push_back(std::move(contour));
    }
    return !surface.contours.empty();
}

ManagedJunctionPort AsPort(const ManagedJunctionDivider& divider) {
    ManagedJunctionPort port;
    port.laneId = divider.laneId;
    port.definitionLaneIndex = divider.definitionLaneIndex;
    port.worldPosition = divider.worldPosition;
    port.outwardGuide = divider.outwardGuide;
    port.boundary = divider.boundary;
    port.widthMeters = divider.widthMeters;
    port.laneFeatures = divider.laneFeatures;
    return port;
}

float OppositeScore(const ManagedJunctionApproach& first,
    const ManagedJunctionApproach& second) noexcept {
    const auto normalize = [](const ManagedFloat3& value) {
        const float length = std::hypot(value.x, value.z);
        return length > 0.0001f ? ManagedFloat3{value.x / length, 0.0f,
            value.z / length} : ManagedFloat3{};
    };
    const auto a = normalize(first.outwardTangent);
    const auto b = normalize(second.outwardTangent);
    return -(a.x * b.x + a.z * b.z);
}

std::vector<std::pair<std::size_t, std::size_t>> MatchDividers(
    const ManagedJunctionApproach& first,
    const ManagedJunctionApproach& second) {
    std::vector<std::pair<std::size_t, std::size_t>> best;
    float bestDistance = std::numeric_limits<float>::infinity();
    const auto firstCount = static_cast<std::ptrdiff_t>(first.dividers.size());
    const auto secondCount = static_cast<std::ptrdiff_t>(second.dividers.size());
    for (std::ptrdiff_t shift = -secondCount + 1;
         shift < firstCount; ++shift) {
        std::vector<std::pair<std::size_t, std::size_t>> candidate;
        float distance{};
        for (std::ptrdiff_t firstIndex = 0;
             firstIndex < firstCount; ++firstIndex) {
            const auto secondIndex = firstIndex - shift;
            if (secondIndex < 0 || secondIndex >= secondCount) continue;
            candidate.emplace_back(static_cast<std::size_t>(firstIndex),
                static_cast<std::size_t>(secondIndex));
            distance += std::sqrt(DistanceSquared2D(
                first.dividers[static_cast<std::size_t>(firstIndex)].worldPosition,
                second.dividers[static_cast<std::size_t>(secondIndex)].worldPosition));
        }
        if (candidate.size() > best.size() ||
            (candidate.size() == best.size() && distance < bestDistance)) {
            best = std::move(candidate);
            bestDistance = distance;
        }
    }
    return best;
}

void Expand(ManagedJunctionBounds& bounds, const ManagedFloat3& point,
    const float horizontalPadding = 0.0f,
    const float verticalPadding = 0.0f) noexcept {
    bounds.minimum.x = std::min(bounds.minimum.x,
        point.x - horizontalPadding);
    bounds.minimum.y = std::min(bounds.minimum.y,
        point.y - verticalPadding);
    bounds.minimum.z = std::min(bounds.minimum.z,
        point.z - horizontalPadding);
    bounds.maximum.x = std::max(bounds.maximum.x,
        point.x + horizontalPadding);
    bounds.maximum.y = std::max(bounds.maximum.y,
        point.y + verticalPadding);
    bounds.maximum.z = std::max(bounds.maximum.z,
        point.z + horizontalPadding);
}

// True unless the road's content is known and has no lane-surface layer with a material for
// the lane (a foot bridge is drawn as deck nodes only). Unknown content counts as usable.
bool HasLaneSurfaceMaterial(std::span<const ManagedJunctionPolicySegment> segments,
    const WorldSegmentId segmentId, const std::uint32_t lane) noexcept {
    const auto found = std::find_if(segments.begin(), segments.end(),
        [&](const auto& s) { return s.id == segmentId; });
    if (found == segments.end() || !found->content) return true;
    return std::any_of(found->content->renderLayers.begin(), found->content->renderLayers.end(),
        [&](const auto& layer) {
            return layer.kind == ManagedRenderLayerKind::LaneSurface && layer.material &&
                std::find(layer.sourceLaneIndices.begin(), layer.sourceLaneIndices.end(), lane) !=
                    layer.sourceLaneIndices.end();
        });
}

// The fill takes its material from an approach whose road has a lane surface with a material;
// only when no approach has one is the first widest approach used (the caller then skips the fill).
bool BuildSurface(const ManagedJunction& junction,
    const ManagedLaneCapability surfaceCapability,
    ManagedJunctionSurface& output,
    std::span<const ManagedJunctionPolicySegment> segments) {
    // ROAD_JUNCTION_CORNER_MAX_REACH and the curb-return interior points; a missing key builds no surface.
    const auto reach = bcc::RequireFloat(bcc::Key::ROAD_JUNCTION_CORNER_MAX_REACH, ConstantsSite);
    const auto sample1 = bcc::RequireFloat(bcc::Key::ROAD_JUNCTION_CORNER_RETURN_SAMPLE_1, ConstantsSite);
    const auto sample2 = bcc::RequireFloat(bcc::Key::ROAD_JUNCTION_CORNER_RETURN_SAMPLE_2, ConstantsSite);
    const auto sample3 = bcc::RequireFloat(bcc::Key::ROAD_JUNCTION_CORNER_RETURN_SAMPLE_3, ConstantsSite);
    if (!reach || !sample1 || !sample2 || !sample3) return false;
    std::vector<ApproachFrame> frames;
    frames.reserve(junction.approaches.size());
    for (const auto& approach : junction.approaches) {
        ApproachFrame frame;
        if (!BuildFrame(approach, surfaceCapability, frame)) continue;
        frames.push_back(frame);
    }
    if (frames.size() < 2) return false;
    std::sort(frames.begin(), frames.end(), [](const auto& a, const auto& b) {
        return a.angle < b.angle;
    });
    output.junctionId = junction.id;
    float sourceWidth = -1.0f;
    bool sourceUsable = false;
    for (const auto& frame : frames) {
        float width{};
        for (const auto& port : frame.approach->ports)
            if (HasCapability(port.capabilities, surfaceCapability)) width += port.widthMeters;
        auto source = std::find_if(frame.approach->ports.begin(),
            frame.approach->ports.end(), [&](const auto& port) {
                return HasCapability(port.capabilities, surfaceCapability) &&
                    HasLaneSurfaceMaterial(segments, frame.approach->segmentId, port.definitionLaneIndex);
            });
        const bool usable = source != frame.approach->ports.end();
        if (!usable) source = std::find_if(frame.approach->ports.begin(),
            frame.approach->ports.end(), [&](const auto& port) {
                return HasCapability(port.capabilities, surfaceCapability);
            });
        if (source == frame.approach->ports.end()) continue;
        if (sourceUsable && !usable) continue;
        if (usable == sourceUsable && (width < sourceWidth || (width == sourceWidth &&
                frame.approach->segmentId >= output.sourceSegmentId))) continue;
        output.sourceSegmentId = frame.approach->segmentId;
        output.sourceDefinitionLaneIndex = source->definitionLaneIndex;
        output.capabilities = surfaceCapability;
        sourceWidth = width;
        sourceUsable = usable;
    }
    if (!output.sourceSegmentId) return false;
    for (std::size_t index = 0; index < frames.size(); ++index) {
        const auto& frame = frames[index];
        const auto& next = frames[(index + 1) % frames.size()];
        output.boundary.push_back(frame.right);
        output.boundary.push_back(frame.left);
        ManagedFloat3 control;
        if (CornerControl(frame, next, *reach, control)) {
            for (const float t : {*sample1, *sample2, *sample3})
                output.boundary.push_back(Quadratic(frame.left, control,
                    next.right, t));
        }
    }
    if (output.boundary.size() < 4) return false;
    if (!UnionApproachProfiles(junction, frames, surfaceCapability, output)) return false;
    return TriangulateManagedJunctionSurface(output);
}

}  // namespace

bool BuildManagedJunctionGeometry(const ManagedJunctionNetwork& network,
    ManagedJunctionGeometry& output, std::span<const ManagedJunctionPolicySegment> segments,
    std::vector<ManagedJunctionGeometryFailure>* failures) noexcept {
    try {
        // ROAD_JUNCTION_OPPOSITE_ANGLE as a cosine (kept a hair inside the limit); a missing key prepares nothing.
        const auto oppositeDegrees = bcc::RequireDouble(bcc::Key::ROAD_JUNCTION_OPPOSITE_ANGLE, ConstantsSite);
        if (!oppositeDegrees) return placement_diagnostics::Fail("junction geometry preparation failed");
        const float oppositeCosine = static_cast<float>(std::cos(*oppositeDegrees * std::numbers::pi / 180.0)) - 1.0e-6f;
        ManagedJunctionGeometry next;
        next.junctionRevision = network.revision;
        // Builds one junction into `out`. Returns false when the junction cannot be built, with
        // `why` naming the cause. With `failures` null the failure is also logged here (the
        // old all-or-nothing behaviour); with it the caller reports the failure once.
        const auto buildJunction = [&](const ManagedJunction& junction, ManagedJunctionGeometry& out,
            std::vector<ManagedJunctionApproachSkip>* skips, std::string& why) -> bool {
            const auto fail = [&](const char* token) {
                why = token;
                return failures ? false : placement_diagnostics::Fail("junction geometry preparation failed");
            };
            if (!ValidateManagedJunction(junction)) return fail("invalid_junction");
            // Native receiving halves already meet at their shared endpoint.
            // Keep their graph connection, but remove the demolished mouth.
            // P10 (OD-8): a dead-end turnaround keeps its road surface; no mouth.
            if (IsManagedReceivingRoadContinuation(junction) || IsManagedPedestrianSideJunction(junction) ||
                IsManagedLaneMergeJunction(junction) || IsManagedTurnaroundJunction(junction)) return true;
            const auto* existing = ExistingJunctionRoad(junction);
            if (existing) {
                if (!BuildManagedJunctionApproachSurfaces(junction, out.approachSurfaces, segments, skips)) {
                    why = "approach_surfaces_failed";
                    return failures ? false : placement_diagnostics::Detail("junction approach surface preparation failed");
                }
                ManagedJunctionSurface fill;
                fill.junctionId=junction.id;
                fill.sourceSegmentId=existing->segmentId;
                fill.capabilities=ManagedLaneCapability::RoadVehicles;
                const auto materialPort=std::find_if(existing->ports.begin(),existing->ports.end(),[](const auto& p) {
                    return HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) ||
                        HasCapability(p.capabilities,ManagedLaneCapability::Tram) ||
                        HasCapability(p.capabilities,ManagedLaneCapability::Trolley);
                });
                const float length=std::hypot(existing->outwardTangent.x,existing->outwardTangent.z);
                if (length<=0.00001f) return fail("degenerate_tangent");
                const ManagedFloat3 along{existing->outwardTangent.x/length,0,existing->outwardTangent.z/length};
                const ManagedFloat3 lateral{-along.z,0,along.x};
                for (const auto& divider:existing->dividers) {
                    const auto opening=ManagedJunctionDividerOpening(junction,*existing,divider);
                    if (!opening) continue;
                    if (materialPort==existing->ports.end()) return fail("no_material_port");
                    fill.sourceDefinitionLaneIndex=materialPort->definitionLaneIndex;
                    fill.capabilities=materialPort->capabilities;
                    fill.center=divider.worldPosition;
                    const auto point=[&](float t,float side) {
                        return ManagedFloat3{divider.worldPosition.x+along.x*t+lateral.x*side,
                            divider.worldPosition.y,divider.worldPosition.z+along.z*t+lateral.z*side};
                    };
                    const float half=divider.widthMeters*0.5f;
                    std::vector<ManagedFloat3> ring={point(opening->first,-half),point(opening->second,-half),
                        point(opening->second,half),point(opening->first,half)};
                    const auto base=static_cast<std::uint32_t>(fill.boundary.size());
                    fill.boundary.insert(fill.boundary.end(),ring.begin(),ring.end());
                    fill.contours.push_back(std::move(ring));
                    fill.triangleIndices.insert(fill.triangleIndices.end(),{base,base+2,base+1,base,base+3,base+2});
                }
                if (!fill.boundary.empty()) out.surfaces.push_back(std::move(fill));
            } else {
                // Endpoint-only transitions have no receiving interior road.
                ManagedJunctionSurface surface;
                if (!BuildSurface(junction, ManagedLaneCapability::RoadVehicles,
                        surface, segments) &&
                    !BuildSurface(junction, ManagedLaneCapability::Pedestrians,
                        surface, segments)) return fail("no_surface_source");
                out.surfaces.push_back(std::move(surface));
            }
            std::set<PhysicalKey> emitted;
            for (const auto& movement : junction.movements) {
                // Crossings are graph topology. Their visible markings need a
                // dedicated registry-backed material and must not be rendered
                // as an ordinary lane-surface ribbon across the carriageway.
                if (movement.movement == ManagedEndpointMovement::Crossing)
                    continue;
                // P10 (OD-8): a U-turn turns on the arm's own pavement; no ribbon.
                if (movement.movement == ManagedEndpointMovement::UTurn)
                    continue;
                if (existing &&
                    !HasCapability(movement.capabilities, ManagedLaneCapability::Tram) &&
                    !HasCapability(movement.capabilities, ManagedLaneCapability::Trolley))
                    continue;
                if (!emitted.insert(Key(movement)).second) continue;
                const auto* fromApproach = FindApproach(junction,
                    movement.from.approachId);
                const auto* toApproach = FindApproach(junction,
                    movement.to.approachId);
                if (!fromApproach || !toApproach) return fail("movement_approach_missing");
                if (existing &&
                    (fromApproach->segmentId == existing->segmentId ||
                     fromApproach->kind == ManagedJunctionApproachKind::ReceivingRoadEnd) &&
                    (toApproach->segmentId == existing->segmentId ||
                     toApproach->kind == ManagedJunctionApproachKind::ReceivingRoadEnd)) continue;
                const auto* from = FindPort(*fromApproach,
                    movement.from.definitionLaneIndex);
                const auto* to = FindPort(*toApproach,
                    movement.to.definitionLaneIndex);
                if (!from || !to) return fail("movement_port_missing");
                ManagedJunctionRibbon ribbon;
                ribbon.junctionId = junction.id;
                ribbon.movementId = movement.id;
                ribbon.sourceSegmentId = fromApproach->segmentId;
                ribbon.sourceDefinitionLaneIndex = from->definitionLaneIndex;
                ribbon.destinationSegmentId = toApproach->segmentId;
                ribbon.destinationDefinitionLaneIndex = to->definitionLaneIndex;
                ribbon.capabilities = movement.capabilities;
                ribbon.widthMeters = std::min(from->widthMeters, to->widthMeters);
                ribbon.centerline = movement.centerline;
                out.ribbons.push_back(std::move(ribbon));
            }
            std::map<ManagedJunctionApproachId,
                ManagedJunctionApproachId> opposite;
            for (const auto& source : junction.approaches) {
                float bestScore = oppositeCosine;
                ManagedJunctionApproachId best{};
                for (const auto& destination : junction.approaches) {
                    if (source.id == destination.id) continue;
                    const float score = OppositeScore(source, destination);
                    if (score > bestScore) {
                        bestScore = score;
                        best = destination.id;
                    }
                }
                if (best) opposite[source.id] = best;
            }
            for (const auto& source : junction.approaches) {
                if (existing) continue;
                const auto paired = opposite.find(source.id);
                if (paired == opposite.end() || source.id >= paired->second)
                    continue;
                const auto reverse = opposite.find(paired->second);
                if (reverse == opposite.end() || reverse->second != source.id)
                    continue;
                const auto* destination = FindApproach(junction,
                    paired->second);
                if (!destination) return fail("divider_approach_missing");
                for (const auto [firstIndex, secondIndex] :
                    MatchDividers(source, *destination)) {
                    const auto from = AsPort(source.dividers[firstIndex]);
                    const auto to = AsPort(destination->dividers[secondIndex]);
                    ManagedJunctionDividerRibbon ribbon;
                    ribbon.junctionId = junction.id;
                    ribbon.sourceSegmentId = source.segmentId;
                    ribbon.sourceDefinitionLaneIndex =
                        from.definitionLaneIndex;
                    ribbon.destinationSegmentId = destination->segmentId;
                    ribbon.destinationDefinitionLaneIndex =
                        to.definitionLaneIndex;
                    ribbon.widthMeters = std::min(from.widthMeters,
                        to.widthMeters);
                    ribbon.centerline = BuildManagedJunctionCurve(from, to);
                    out.dividerRibbons.push_back(std::move(ribbon));
                }
            }
            ManagedJunctionBounds bounds;
            bounds.junctionId = junction.id;
            const float infinity = std::numeric_limits<float>::infinity();
            bounds.minimum = {infinity, infinity, infinity};
            bounds.maximum = {-infinity, -infinity, -infinity};
            for (const auto& surface : out.surfaces) {
                if (surface.junctionId != junction.id) continue;
                for (const auto& value : surface.boundary)
                    Expand(bounds, value, 0.05f, 0.05f);
            }
            for (const auto& surface : out.approachSurfaces) {
                if (surface.junctionId != junction.id) continue;
                for (const auto& value : surface.left) Expand(bounds, value, 0.05f, 0.05f);
                for (const auto& value : surface.right) Expand(bounds, value, 0.05f, 0.05f);
            }
            for (const auto& ribbon : out.ribbons) {
                if (ribbon.junctionId != junction.id) continue;
                for (const auto& value : ribbon.centerline)
                    Expand(bounds, value, ribbon.widthMeters * 0.5f, 0.1f);
            }
            for (const auto& ribbon : out.dividerRibbons) {
                if (ribbon.junctionId != junction.id) continue;
                for (const auto& value : ribbon.centerline)
                    Expand(bounds, value, ribbon.widthMeters * 0.5f, 0.1f);
            }
            // A junction that produced no surface fails validation (bounds without a surface: 513 on the vanilla
            // Moscow map, 2026-10-21); name it and its approach kinds.
            if (!std::any_of(out.surfaces.begin(), out.surfaces.end(),
                    [&](const auto& s) { return s.junctionId == junction.id; }) &&
                !std::any_of(out.approachSurfaces.begin(), out.approachSurfaces.end(),
                    [&](const auto& s) { return s.junctionId == junction.id; })) {
                // An isolating call has nothing to draw for this junction: it is dropped, not pushed
                // as bounds without a surface (which could only fail validation).
                // When approaches were skipped the missing surface is their defect, not an absence.
                if (failures) {
                    why = skips && !skips->empty() ? "approaches_skipped" : "no_surface";
                    return false;
                }
                std::string reason = "junction without surface id=" + std::to_string(junction.id) +
                    " existing_road=" + (existing ? "yes" : "no") + " approach_kinds=";
                for (const auto& approach : junction.approaches)
                    reason += std::to_string(static_cast<int>(approach.kind)) + ",";
                placement_diagnostics::Detail(reason.c_str());
            }
            out.bounds.push_back(bounds);
            return true;
        };
        if (!failures) {
            std::string why;
            for (const auto& junction : network.junctions)
                if (!buildJunction(junction, next, nullptr, why)) return false;
            if (!ValidateManagedJunctionGeometry(next)) return placement_diagnostics::Detail("junction geometry validation rejected prepared geometry");
            output = std::move(next);
            return true;
        }
        // Isolating mode: each junction is built and validated alone, then merged. A junction
        // that fails is dropped and recorded; it never fails another junction or the call.
        const auto append = [](auto& to, auto& from) {
            to.insert(to.end(), std::make_move_iterator(from.begin()), std::make_move_iterator(from.end()));
        };
        for (const auto& junction : network.junctions) {
            ManagedJunctionGeometry local;
            local.junctionRevision = network.revision;
            std::vector<ManagedJunctionApproachSkip> skips;
            std::string why;
            bool built = buildJunction(junction, local, &skips, why);
            if (built) {
                bool valid;
                {
                    const ValidationQuiet quiet;
                    valid = ValidateManagedJunctionGeometry(local);
                }
                if (!valid) {
                    built = false;
                    why = "validation_rejected line=" + std::to_string(g_lastValidationLine);
                }
            }
            if (!built) {
                ManagedJunctionGeometryFailure failure;
                failure.junctionId = junction.id;
                failure.dropped = true;
                failure.benign = why == "no_surface";
                failure.reason = std::move(why);
                failure.skippedApproaches = std::move(skips);
                failures->push_back(std::move(failure));
                continue;
            }
            if (!skips.empty()) {
                ManagedJunctionGeometryFailure failure;
                failure.junctionId = junction.id;
                failure.reason = "approach_skipped";
                failure.skippedApproaches = std::move(skips);
                failures->push_back(std::move(failure));
            }
            append(next.ribbons, local.ribbons);
            append(next.dividerRibbons, local.dividerRibbons);
            append(next.surfaces, local.surfaces);
            append(next.bounds, local.bounds);
            append(next.approachSurfaces, local.approachSurfaces);
        }
        output = std::move(next);
        return true;
    } catch (...) {
        return placement_diagnostics::Fail("junction geometry preparation failed");
    }
}

bool ValidateManagedJunctionGeometry(
    const ManagedJunctionGeometry& geometry) noexcept {
    try {
        std::set<std::tuple<ManagedJunctionId, ManagedJunctionMovementId>> ids;
        for (const auto& ribbon : geometry.ribbons) {
            if (!ribbon.junctionId || !ribbon.movementId ||
                !ribbon.sourceSegmentId || !ribbon.destinationSegmentId ||
                ribbon.sourceDefinitionLaneIndex == NoLaneIndex ||
                ribbon.destinationDefinitionLaneIndex == NoLaneIndex ||
                !std::isfinite(ribbon.widthMeters) || ribbon.widthMeters <= 0.0f ||
                ribbon.centerline.size() < 2 ||
                !ids.insert({ribbon.junctionId, ribbon.movementId}).second)
                return ValidationFail();
            for (const auto& point : ribbon.centerline)
                if (!Finite(point)) return ValidationFail();
        }
        std::set<std::tuple<ManagedJunctionId, WorldSegmentId, std::uint32_t,
            WorldSegmentId, std::uint32_t>> dividerIds;
        for (const auto& ribbon : geometry.dividerRibbons) {
            if (!ribbon.junctionId || !ribbon.sourceSegmentId ||
                !ribbon.destinationSegmentId ||
                ribbon.sourceDefinitionLaneIndex == NoLaneIndex ||
                ribbon.destinationDefinitionLaneIndex == NoLaneIndex ||
                !std::isfinite(ribbon.widthMeters) ||
                ribbon.widthMeters <= 0.0f || ribbon.centerline.size() < 2 ||
                !dividerIds.insert({ribbon.junctionId,
                    ribbon.sourceSegmentId,
                    ribbon.sourceDefinitionLaneIndex,
                    ribbon.destinationSegmentId,
                    ribbon.destinationDefinitionLaneIndex}).second)
                return ValidationFail();
            for (const auto& point : ribbon.centerline)
                if (!Finite(point)) return ValidationFail();
        }
        std::set<ManagedJunctionId> surfaceIds;
        for (const auto& surface : geometry.surfaces) {
            if (!surface.junctionId || !surface.sourceSegmentId ||
                surface.sourceDefinitionLaneIndex == NoLaneIndex ||
                !surfaceIds.insert(surface.junctionId).second ||
                !Finite(surface.center) || surface.boundary.size() < 3 ||
                surface.contours.empty() || surface.triangleIndices.empty() ||
                surface.triangleIndices.size() % 3 != 0)
                return ValidationFail();
            for (const auto& point : surface.boundary)
                if (!Finite(point)) return ValidationFail();
            double expectedArea{};
            for (const auto& ring : surface.contours) {
                if (ring.size()<3) return ValidationFail();
                const auto origin = ring.front();
                double area{};
                for (std::size_t i=0; i<ring.size(); ++i) {
                    const auto& a=ring[i];
                    const auto& b=ring[(i+1)%ring.size()];
                    area += (static_cast<double>(a.x)-origin.x)*(static_cast<double>(b.z)-origin.z) -
                        (static_cast<double>(b.x)-origin.x)*(static_cast<double>(a.z)-origin.z);
                }
                expectedArea += area*0.5;
            }
            if (expectedArea<=0) return ValidationFail();
            double triangleArea{};
            for (std::size_t index = 0;
                 index < surface.triangleIndices.size(); index += 3) {
                const auto a = surface.triangleIndices[index];
                const auto b = surface.triangleIndices[index + 1];
                const auto c = surface.triangleIndices[index + 2];
                if (a >= surface.boundary.size() ||
                    b >= surface.boundary.size() ||
                    c >= surface.boundary.size() ||
                    Cross2D(surface.boundary[a], surface.boundary[b],
                        surface.boundary[c]) >= -0.00000001f) return ValidationFail();
                triangleArea -= static_cast<double>(Cross2D(surface.boundary[a],
                    surface.boundary[b],surface.boundary[c]))*0.5;
            }
            if (std::abs(triangleArea-expectedArea)>std::max(0.001,expectedArea*0.00001)) return ValidationFail();
        }
        std::set<std::tuple<ManagedJunctionId, ManagedJunctionApproachId, std::uint32_t>> approachSurfaces;
        for (const auto& surface : geometry.approachSurfaces) {
            const placement_diagnostics::Scope diagnosticScope("approach", surface.approachId);
            if (!surface.junctionId || !surface.approachId || !surface.sourceSegmentId ||
                !surface.existingSegmentId || surface.sourceSegmentId == surface.existingSegmentId ||
                surface.definitionLaneIndex == NoLaneIndex || surface.left.size() < 2 ||
                surface.left.size() != surface.right.size() ||
                surface.left.size() != surface.overlayCenterline.size() ||
                !approachSurfaces.insert({surface.junctionId, surface.approachId,
                    surface.definitionLaneIndex}).second) return ValidationFail();
            for (std::size_t i = 0; i < surface.left.size(); ++i)
                if (!Finite(surface.left[i]) || !Finite(surface.right[i]) ||
                    !Finite(surface.overlayCenterline[i])) return ValidationFail();
            bool hasArea{};
            for (std::size_t i=1;i<surface.left.size();++i) {
                for (const float area : {
                    Cross2D(surface.left[i-1],surface.right[i-1],surface.left[i]),
                    Cross2D(surface.right[i-1],surface.right[i],surface.left[i])}) {
                    if (std::abs(area)<0.000001f) continue; // tapered tip
                    // A local fold is not a placement veto. Keep the native
                    // strip as generated; visual repair is a separate decision.
                    // Non-finite and wholly collapsed surfaces remain invalid.
                    if (!std::isfinite(area)) return ValidationFail();
                    hasArea=true;
                }
            }
            if (!hasArea) return ValidationFail();
            surfaceIds.insert(surface.junctionId);
        }
        std::set<ManagedJunctionId> boundIds;
        for (const auto& bounds : geometry.bounds) {
            if (!bounds.junctionId ||
                !boundIds.insert(bounds.junctionId).second ||
                !Finite(bounds.minimum) || !Finite(bounds.maximum) ||
                bounds.minimum.x > bounds.maximum.x ||
                bounds.minimum.y > bounds.maximum.y ||
                bounds.minimum.z > bounds.maximum.z ||
                !surfaceIds.contains(bounds.junctionId)) return ValidationFail();
        }
        if (boundIds != surfaceIds) return ValidationFail();
        return true;
    } catch (...) {
        return ValidationFail();
    }
}

}  // namespace wo_infrastructure::builder::segment_ownership
