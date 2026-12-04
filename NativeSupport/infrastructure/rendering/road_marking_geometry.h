#pragma once
// Internal CPU-only geometry shared by production road paint and standalone
// previews. The implementations are moved intact from road_markings.cpp; keep
// clipping, triangulation, texture phase and height policy in this one place.
#include "rendering/road_markings.h"
#include "builder/core/builder_constants.h"
#include "builder/network/managed_lane_policy.h"
#include <algorithm>
#include <clipper2/clipper.h>
#include <cmath>
#include <map>
#include <optional>

namespace wo_infrastructure::rendering::road_markings {
namespace {
using namespace Clipper2Lib;
using V = c3d_geometry::NativeInfrastructureVertex;
namespace bcc = builder::builder_core::constants;
// The paint rules are builder constants (ROAD_MARKING_*, builder_constants.ini; RB-J). Every public entry point of this
// file loads them once into a Tuning (TuningScope) and the helpers below read it; a missing key refuses the entry
// (false), the helper having reported it. No default lives in code.
struct Tuning
{
    float crossingWidth{}, crossingTextureRepeat{}, heightOffset{};
    float arrowMaxWidth{}, arrowMinWidth{}, arrowLengthFactor{}, arrowBoundarySetback{}, startArrowOffset{};
    float stopLineOffset{}, stopLineLength{}, stopLineArrowGap{};
    float crossingSearchDistance{}, crossingClearance{}, paintClearance{};
    float mergeArrowMinWidth{}, mergePaintEndClearance{}, mergePaintChainOffset{};
    float previewArrowLengthFraction{}, previewMinLaneLength{}, spanPreviewMinLaneLength{};
    bool twoWayAutoArrows{};
};
std::optional<Tuning> LoadTuning() noexcept
{
    using Key = bcc::Key;
    constexpr const char* site = "road_markings";
    Tuning t;
    const std::pair<float Tuning::*, Key> rows[] = {
        {&Tuning::crossingWidth, Key::ROAD_MARKING_CROSSING_WIDTH},
        {&Tuning::crossingTextureRepeat, Key::ROAD_MARKING_CROSSING_TEXTURE_REPEAT},
        {&Tuning::heightOffset, Key::ROAD_MARKING_HEIGHT_OFFSET},
        {&Tuning::arrowMaxWidth, Key::ROAD_MARKING_ARROW_MAX_WIDTH},
        {&Tuning::arrowMinWidth, Key::ROAD_MARKING_ARROW_MIN_WIDTH},
        {&Tuning::arrowLengthFactor, Key::ROAD_MARKING_ARROW_LENGTH_FACTOR},
        {&Tuning::arrowBoundarySetback, Key::ROAD_MARKING_ARROW_BOUNDARY_SETBACK},
        {&Tuning::startArrowOffset, Key::ROAD_MARKING_START_ARROW_OFFSET},
        {&Tuning::stopLineOffset, Key::ROAD_MARKING_STOP_LINE_OFFSET},
        {&Tuning::stopLineLength, Key::ROAD_MARKING_STOP_LINE_LENGTH},
        {&Tuning::stopLineArrowGap, Key::ROAD_MARKING_STOP_LINE_ARROW_GAP},
        {&Tuning::crossingSearchDistance, Key::ROAD_MARKING_CROSSING_SEARCH_DISTANCE},
        {&Tuning::crossingClearance, Key::ROAD_MARKING_CROSSING_CLEARANCE},
        {&Tuning::paintClearance, Key::ROAD_MARKING_PAINT_CLEARANCE},
        {&Tuning::mergeArrowMinWidth, Key::ROAD_MARKING_MERGE_ARROW_MIN_WIDTH},
        {&Tuning::mergePaintEndClearance, Key::ROAD_MARKING_MERGE_PAINT_END_CLEARANCE},
        {&Tuning::mergePaintChainOffset, Key::ROAD_MARKING_MERGE_PAINT_CHAIN_OFFSET},
        {&Tuning::previewArrowLengthFraction, Key::ROAD_MARKING_PREVIEW_ARROW_LENGTH_FRACTION},
        {&Tuning::previewMinLaneLength, Key::ROAD_MARKING_PREVIEW_MIN_LANE_LENGTH},
        {&Tuning::spanPreviewMinLaneLength, Key::ROAD_MARKING_SPAN_PREVIEW_MIN_LANE_LENGTH},
    };
    bool complete = true;
    for (const auto& [member, key] : rows)
    {
        const auto value = bcc::RequireFloat(key, site);
        if (!value) complete = false;
        else t.*member = *value;
    }
    const auto twoWay = bcc::RequireSwitch(Key::ROAD_MARKING_TWO_WAY_AUTO_ARROWS, site);
    if (!twoWay || !complete) return std::nullopt;
    t.twoWayAutoArrows = *twoWay;
    return t;
}
thread_local const Tuning* g_tuning = nullptr;
// Valid only inside a TuningScope that loaded (every entry point below opens one).
const Tuning& T() noexcept { return *g_tuning; }
class TuningScope
{
public:
    TuningScope() noexcept : previous_(g_tuning)
    {
        if (previous_) { ok_ = true; return; }   // nested: the outer entry loaded
        loaded_ = LoadTuning();
        if (!loaded_) return;
        g_tuning = &*loaded_;
        ok_ = true;
    }
    ~TuningScope() { g_tuning = previous_; }
    TuningScope(const TuningScope&) = delete;
    TuningScope& operator=(const TuningScope&) = delete;
    [[nodiscard]] bool Loaded() const noexcept { return ok_; }

private:
    const Tuning* previous_{};
    std::optional<Tuning> loaded_;
    bool ok_{};
};
ManagedFloat3 Mix(ManagedFloat3 a, ManagedFloat3 b, float t)
{
    return {a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t};
}
ManagedFloat3 Point(const std::vector<ManagedFloat3> &line, float station,
                    RepeatedSamplingWork* work = nullptr)
{
    if (work) ++work->endpointSamples;
    for (std::size_t i = 1; i < line.size(); ++i)
    {
        if (work) ++work->endpointSegments;
        const auto d = builder::lane_policy::Distance(line[i - 1], line[i]);
        if (d > 1e-6f && station <= d)
            return Mix(line[i - 1], line[i], std::max(0.f, station) / d);
        station -= d;
    }
    return line.back();
}
struct CrossingRange
{
    ManagedFloat3 point;
    float begin{}, end{};
};
std::optional<CrossingRange> LaneCrossing(const std::vector<ManagedFloat3> &path,
                                        const std::vector<float> &stations,
                                        const ManagedLane &lane)
{
    // A pedestrian movement can enter/leave a shared vehicle lane or follow
    // its centre. A centreline contact alone is not a crossing: require the
    // route to traverse both physical sides, then retain only that portion.
    const auto &centerline = lane.centerline;
    for (std::size_t i = 1; i < path.size(); ++i)
        for (std::size_t k = 1; k < centerline.size(); ++k)
        {
            const auto a = path[i - 1], b = path[i];
            const auto c = centerline[k - 1], d = centerline[k];
            const double ax = double(b.x) - a.x, az = double(b.z) - a.z;
            const double bx = double(d.x) - c.x, bz = double(d.z) - c.z;
            const double determinant = ax * bz - az * bx;
            const double scale = std::hypot(ax, az) * std::hypot(bx, bz);
            if (scale == 0 || std::abs(determinant) <= scale * 1e-7)
                continue;
            const double dx = double(c.x) - a.x, dz = double(c.z) - a.z;
            const double alongPath = (dx * bz - dz * bx) / determinant;
            const double alongLane = (dx * az - dz * ax) / determinant;
            if (alongPath >= -1e-7 && alongPath <= 1 + 1e-7 &&
                alongLane >= -1e-7 && alongLane <= 1 + 1e-7)
            {
                const auto point = Mix(a, b, float(std::clamp(alongPath, 0.0, 1.0)));
                const float station = stations[i - 1] +
                    (stations[i] - stations[i - 1]) * float(std::clamp(alongPath, 0.0, 1.0));
                const double laneLength = std::hypot(bx, bz);
                const double direction = determinant < 0 ? 1.0 : -1.0;
                const auto side = [&](ManagedFloat3 p) {
                    return ((double(p.z) - point.z) * bx -
                            (double(p.x) - point.x) * bz) / laneLength * direction;
                };
                const auto limit = [&](bool before) -> std::optional<float> {
                    double previousSide = 0;
                    float previousStation = station;
                    bool crossedSide = false;
                    const double halfWidth = lane.widthMeters * .5;
                    // Include enough centreline past the lane edge for the
                    // finite-width walking band, without carrying a later
                    // longitudinal leg onto the road when paint is relocated.
                    const double paintExtent = halfWidth + T().crossingWidth * .5;
                    for (std::ptrdiff_t n = before ? std::ptrdiff_t(i) - 1 : std::ptrdiff_t(i);
                         n >= 0 && n < std::ptrdiff_t(path.size()); n += before ? -1 : 1)
                    {
                        const auto index = static_cast<std::size_t>(n);
                        const double value = side(path[index]) * (before ? -1 : 1);
                        const double progress = value - previousSide;
                        const float step = std::abs(stations[index] - previousStation);
                        if (step > 1e-5f && progress <= step * 1e-7)
                            return crossedSide ? std::optional<float>{previousStation} : std::nullopt;
                        if (value >= paintExtent && progress > 0)
                            return previousStation + (stations[index] - previousStation) *
                                float((paintExtent - previousSide) / progress);
                        crossedSide |= value >= halfWidth - 1e-4;
                        previousSide = value;
                        previousStation = stations[index];
                    }
                    return crossedSide ? std::optional<float>{previousStation} : std::nullopt;
                };
                const auto begin = limit(true), end = limit(false);
                if (begin && end && *end > *begin)
                    return CrossingRange{point, *begin, *end};
            }
        }
    return {};
}
std::vector<ManagedFloat3> CrossingPath(const std::vector<ManagedFloat3> &path,
                                      const std::vector<float> &stations, float begin, float end)
{
    std::vector<ManagedFloat3> result;
    result.push_back(Point(path, begin));
    for (std::size_t i = 1; i < path.size(); ++i)
        if (stations[i] > begin && stations[i] < end) result.push_back(path[i]);
    result.push_back(Point(path, end));
    return result;
}
float Height(const ManagedSegmentSnapshot &s, std::uint32_t lane)
{
    for (const auto &l : s.content->renderLayers)
        if (l.kind == ManagedRenderLayerKind::LaneSurface &&
            std::find(l.sourceLaneIndices.begin(), l.sourceLaneIndices.end(), lane) !=
                l.sourceLaneIndices.end())
            return l.verticalOffsetMeters;
    return 0;
}
PathD Path(const std::array<ManagedFloat3, 4> &q)
{
    PathD p;
    for (auto v : q)
        p.push_back(PointD(v.x, v.z));
    if (Area(p) < 0)
        std::reverse(p.begin(), p.end());
    return p;
}
bool Overlap(const RectD &a, const RectD &b)
{
    // Clipper rounds to four decimal places. Keep near-touching bounds in the
    // exact operation so this rejection cannot alter its rounding behavior.
    constexpr double margin = .0002;
    return a.IsValid() && b.IsValid() && a.left <= b.right + margin &&
           b.left <= a.right + margin && a.top <= b.bottom + margin &&
           b.top <= a.bottom + margin;
}
struct ClipPaths {
    using Cell=std::pair<std::int64_t,std::int64_t>;
    PathsD paths;
    std::vector<RectD> bounds;
    std::map<Cell,std::vector<std::size_t>> cells;
    std::vector<std::size_t> large;
    RectD aggregate{1e30,1e30,-1e30,-1e30};
    static std::optional<Cell> Locate(double x,double y) {
        x=std::floor(x/32);y=std::floor(y/32);
        if(!std::isfinite(x)||!std::isfinite(y)||std::abs(x)>1.e15||std::abs(y)>1.e15) return {};
        return Cell{static_cast<std::int64_t>(x),static_cast<std::int64_t>(y)};
    }
    ClipPaths(PathsD value={}) { Append(std::move(value)); }
    bool empty() const noexcept {return paths.empty();}
    void Append(PathsD value) {
        for(auto& path:value) {
            const auto index=paths.size();const auto box=GetBounds(path);
            paths.push_back(std::move(path));bounds.push_back(box);
            if(!box.IsValid()) continue;
            aggregate.left=std::min(aggregate.left,box.left);aggregate.top=std::min(aggregate.top,box.top);
            aggregate.right=std::max(aggregate.right,box.right);aggregate.bottom=std::max(aggregate.bottom,box.bottom);
            const auto lo=Locate(box.left,box.top),hi=Locate(box.right,box.bottom);
            if(lo&&hi&&hi->first-lo->first<32&&hi->second-lo->second<32) {
                for(auto x=lo->first;x<=hi->first;++x)for(auto y=lo->second;y<=hi->second;++y)
                    cells[{x,y}].push_back(index);
            } else large.push_back(index);
        }
    }
    void Rewind(std::size_t count) {
        if(count>=paths.size())return;
        paths.resize(count);*this=ClipPaths(std::move(paths));
    }
    PathsD Nearby(const RectD& box) const {
        if(!Overlap(box,aggregate)) return {};
        constexpr double margin=.0002;
        const auto lo=Locate(box.left-margin,box.top-margin),hi=Locate(box.right+margin,box.bottom+margin);
        std::vector<std::size_t> indices;
        if(lo&&hi&&hi->first-lo->first<64&&hi->second-lo->second<64) {
            indices=large;
            for(auto x=lo->first;x<=hi->first;++x)for(auto y=lo->second;y<=hi->second;++y) {
                const auto found=cells.find({x,y});
                if(found!=cells.end())indices.insert(indices.end(),found->second.begin(),found->second.end());
            }
            std::sort(indices.begin(),indices.end());
            indices.erase(std::unique(indices.begin(),indices.end()),indices.end());
        } else for(std::size_t i=0;i<paths.size();++i)indices.push_back(i);
        PathsD result;
        for(const auto i:indices)if(Overlap(box,bounds[i]))result.push_back(paths[i]);
        return result;
    }
};
PathsD IntersectLocal(const PathsD &subject, const ClipPaths &clips)
{
    if (subject.empty() || clips.empty()) return {};
    auto nearby=clips.Nearby(GetBounds(subject));
    if (nearby.empty()) return {};
    return Intersect(subject, nearby, FillRule::NonZero, 4);
}
PathsD DifferenceLocal(const PathsD &subject, const ClipPaths &clips)
{
    if (subject.empty()) return {};
    auto nearby=clips.Nearby(GetBounds(subject));
    if (nearby.empty()) return subject;
    return Difference(subject, nearby, FillRule::NonZero, 4);
}
PathsD DecalPaths(const Decal &decal)
{
    PathsD paths;
    for (std::size_t k = 2; k < decal.vertices.size(); ++k)
    {
        const auto a = decal.vertices[k-2].position, b = decal.vertices[k-1].position,
                   c = decal.vertices[k].position;
        PathD path{{a[0],a[2]}, {b[0],b[2]}, {c[0],c[2]}};
        const double area = Area(path);
        if (std::abs(area) < 1e-7) continue;
        if (area < 0) std::reverse(path.begin(), path.end());
        paths.push_back(std::move(path));
    }
    return paths;
}
RectD DecalBounds(const Decal &decal)
{
    RectD bounds{1e30, 1e30, -1e30, -1e30};
    for (const auto &v : decal.vertices)
    {
        bounds.left = std::min(bounds.left, double(v.position[0]));
        bounds.right = std::max(bounds.right, double(v.position[0]));
        bounds.top = std::min(bounds.top, double(v.position[2]));
        bounds.bottom = std::max(bounds.bottom, double(v.position[2]));
    }
    return bounds;
}
std::array<ManagedFloat3, 4> Quad(ManagedFloat3 a, ManagedFloat3 b, float width)
{
    const auto d = std::hypot(b.x - a.x, b.z - a.z);
    if (d < 1e-5f)
        return {a, a, b, b};
    const float nx = -(b.z - a.z) / d * width * .5f, nz = (b.x - a.x) / d * width * .5f;
    return {{{a.x + nx, a.y, a.z + nz},
             {a.x - nx, a.y, a.z - nz},
             {b.x - nx, b.y, b.z - nz},
             {b.x + nx, b.y, b.z + nz}}};
}
void Triangle(std::vector<V> &out, V a, V b, V c)
{
    const float area = (b.position[0] - a.position[0]) * (c.position[2] - a.position[2]) -
                       (b.position[2] - a.position[2]) * (c.position[0] - a.position[0]);
    if (std::abs(area) < 1e-7f)
        return;
    if (area > 0)
        std::swap(b, c);
    if (!out.empty())
    {
        if ((out.size() + 2) & 1u)
            std::swap(b, c);
        out.push_back(out.back());
        out.push_back(a);
    }
    out.push_back(a);
    out.push_back(b);
    out.push_back(c);
}
// Boolean clipping retains one distance coordinate, so lane seams cannot restart stripes.
bool Emit(Decal &decal, const PathsD &paths, const std::array<ManagedFloat3, 4> &surface,
          ManagedFloat3 origin, ManagedFloat3 forward, float width, float length, float vStart,
          float sign, float height)
{
    ManagedJunctionSurface tess;
    bool hasPositiveContour = false;
    for (const auto &path : paths)
    {
        std::vector<ManagedFloat3> contour;
        for (auto p : path) {
            const ManagedFloat3 point{float(p.x), 0, float(p.y)};
            if (contour.empty() || point.x != contour.back().x || point.z != contour.back().z)
                contour.push_back(point);
        }
        if (contour.size() > 1 && contour.front().x == contour.back().x &&
            contour.front().z == contour.back().z)
            contour.pop_back();
        if (contour.size() < 3) continue;
        // Clipper retains finer coordinates than the engine's float vertices.
        // A seam sliver can collapse at world scale; it has no drawable paint
        // and must not make publication of the entire junction fail.
        double area{};
        const auto anchor = contour.front();
        for (std::size_t i = 0; i < contour.size(); ++i) {
            const auto a = contour[i], b = contour[(i + 1) % contour.size()];
            area += (double(a.x) - anchor.x) * (double(b.z) - anchor.z) -
                    (double(b.x) - anchor.x) * (double(a.z) - anchor.z);
        }
        if (area == 0) continue;
        hasPositiveContour |= area > 0;
        tess.contours.push_back(std::move(contour));
    }
    // Positive-winding fill has no paint when clipping leaves only negative
    // seam fragments. Keep negative contours alongside real outer contours:
    // they represent holes and must not be reversed or filled independently.
    if (!hasPositiveContour)
        return true;
    // Paint is optional visual geometry. Failed local tessellation must not
    // discard earlier decals or restart the entire network marking build.
    if (!TriangulateManagedJunctionSurface(tess))
        return false;
    const float size = std::hypot(forward.x, forward.z);
    if (size < 1e-5f)
        return true;
    const float distanceScale = std::sqrt(size * size + forward.y * forward.y) / size;
    forward.x /= size;
    forward.z /= size;
    const auto a = surface[0], b = surface[1], c = surface[3];
    const float determinant = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
    auto vertex = [&](ManagedFloat3 p) {
        const float dx = p.x - a.x, dz = p.z - a.z;
        const float u =
            std::abs(determinant) > 1e-8f ? (dx * (c.z - a.z) - dz * (c.x - a.x)) / determinant : 0;
        const float v =
            std::abs(determinant) > 1e-8f ? ((b.x - a.x) * dz - (b.z - a.z) * dx) / determinant : 0;
        V result;
        result.position = {p.x, a.y + u * (b.y - a.y) + v * (c.y - a.y) + height + T().heightOffset, p.z};
        const float sx = (std::abs(determinant) > 1e-8f)
                             ? ((b.y - a.y) * (c.z - a.z) - (c.y - a.y) * (b.z - a.z)) / determinant
                             : 0;
        const float sz = (std::abs(determinant) > 1e-8f)
                             ? ((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) / determinant
                             : 0;
        const float norm = std::sqrt(sx * sx + sz * sz + 1);
        result.normal = {-sx / norm, 1 / norm, -sz / norm};
        const float rise = sx * forward.x + sz * forward.z,
                    tangentNorm = std::sqrt(1 + rise * rise);
        result.tangent = {forward.x / tangentNorm, rise / tangentNorm, forward.z / tangentNorm};
        const float lateral =
            (-(p.x - origin.x) * forward.z + (p.z - origin.z) * forward.x) / width + .5f;
        const float along =
            ((p.x - origin.x) * forward.x + (p.z - origin.z) * forward.z) * distanceScale / length +
            vStart;
        // Rotation-0 junction artwork points toward -V, with its left branch
        // at low U. Our positive lateral axis is geometric left, so only the
        // arrow U coordinate needs reflection. Repeated materials retain
        // their independently selected registry rotation and orientation.
        const float uCoord = decal.kind == Kind::Arrow ? 1 - lateral : lateral;
        result.surface = {sign > 0 ? uCoord : 1 - uCoord, sign > 0 ? 1 - along : along, 1};
        return result;
    };
    for (std::size_t i = 0; i + 2 < tess.triangleIndices.size(); i += 3)
        Triangle(decal.vertices, vertex(tess.boundary[tess.triangleIndices[i]]),
                 vertex(tess.boundary[tess.triangleIndices[i + 1]]),
                 vertex(tess.boundary[tess.triangleIndices[i + 2]]));
    return true;
}
std::vector<std::array<ManagedFloat3, 4>> OutsideSurfaces(
    const std::vector<std::pair<float,float>>& excluded, const ManagedLane &lane)
{
    std::vector<std::array<ManagedFloat3, 4>> surfaces;
    float station = 0;
    for (std::size_t k = 1; k < lane.centerline.size(); ++k)
    {
        const auto a = lane.centerline[k - 1], b = lane.centerline[k];
        const float step = builder::lane_policy::Distance(a, b);
        if (step <= 1e-6f) continue;
        std::vector<std::pair<float, float>> intervals{{station, station + step}};
        for (auto cut : excluded)
        {
            std::vector<std::pair<float, float>> kept;
            for (auto range : intervals)
                if (cut.second <= range.first || cut.first >= range.second)
                    kept.push_back(range);
                else
                {
                    if (cut.first > range.first) kept.emplace_back(range.first, cut.first);
                    if (cut.second < range.second) kept.emplace_back(cut.second, range.second);
                }
            intervals = std::move(kept);
        }
        for (auto range : intervals)
            surfaces.push_back(Quad(Mix(a, b, (range.first - station) / step),
                                    Mix(a, b, (range.second - station) / step), lane.widthMeters));
        station += step;
    }
    return surfaces;
}
bool FiniteLine(const std::vector<ManagedFloat3>& line) noexcept
{
    return std::all_of(line.begin(), line.end(), [](const auto& p) {
        return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
    });
}

} // namespace
} // namespace wo_infrastructure::rendering::road_markings
