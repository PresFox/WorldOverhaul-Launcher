#include "rendering/road_marking_geometry.h"

namespace wo_infrastructure::rendering::road_markings {
bool BuildCrossingPreview(const ManagedSegmentSnapshot& segment, std::span<const ManagedFloat3> path,
                          void* material, std::vector<Decal>& output) noexcept
{
    try {
        const TuningScope tuning;
        if (!tuning.Loaded() || !segment.content || !material || path.size() < 2 ||
            !(T().crossingWidth > 0) || !(T().crossingTextureRepeat > 0)) return false;
        const std::vector<ManagedFloat3> centerline(path.begin(), path.end());
        if (!FiniteLine(centerline)) return false;
        std::vector<float> stations(path.size());
        for (std::size_t i = 1; i < stations.size(); ++i)
            stations[i] = stations[i - 1] + builder::lane_policy::Distance(path[i - 1], path[i]);
        if (!(stations.back() > 0) || !std::isfinite(stations.back())) return false;
        std::vector<Decal> next;
        for (const auto& lane : segment.content->lanes) {
            if (!builder::lane_policy::Vehicle(lane) || !lane.supportsRoadMarkings) continue;
            if (!FiniteLine(lane.centerline) || lane.centerline.size() < 2 ||
                !std::isfinite(lane.widthMeters) || !(lane.widthMeters > 0)) return false;
            const auto crossing = LaneCrossing(centerline, stations, lane);
            if (!crossing) continue;
            const auto route = CrossingPath(centerline, stations, crossing->begin, crossing->end);
            const auto surfaces = OutsideSurfaces({}, lane);
            Decal decal{Kind::Crossing, segment.id, lane.definitionLaneIndex, 0, material};
            float distance = crossing->begin;
            for (std::size_t i = 1; i < route.size(); ++i) {
                const auto a = route[i - 1], b = route[i];
                const PathsD subject{Path(Quad(a, b, T().crossingWidth))};
                for (const auto& surface : surfaces) {
                    const auto clipped = IntersectLocal(subject, PathsD{Path(surface)});
                    if (!clipped.empty() && !Emit(decal, clipped, surface, a,
                        {b.x - a.x, b.y - a.y, b.z - a.z}, T().crossingWidth,
                        T().crossingTextureRepeat, distance / T().crossingTextureRepeat, 1,
                        Height(segment, lane.definitionLaneIndex))) return false;
                }
                distance += builder::lane_policy::Distance(a, b);
            }
            if (!decal.vertices.empty()) next.push_back(std::move(decal));
        }
        output = std::move(next);
        return true;
    } catch (...) { return false; }
}
} // namespace wo_infrastructure::rendering::road_markings
