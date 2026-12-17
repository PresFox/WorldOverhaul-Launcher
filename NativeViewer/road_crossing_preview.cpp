#include "road_crossing_preview.h"
#include "rendering/road_markings.h"
#include "builder/core/builder_constants.h"
#include <algorithm>
#include <cmath>
#include <cwctype>
#include <stdexcept>

namespace native_viewer {
namespace reg = wo_infrastructure::registry;
namespace probe = wo_infrastructure::builder::geometry_probe;
namespace so = wo_infrastructure::builder::segment_ownership;
namespace paint = wo_infrastructure::rendering::road_markings;

std::vector<RoadDividerPassage> build_divider_passages(const reg::RoadDefinitionData& road,
    const probe::RoadGeometryProbeBatch& geometry, std::span<const float> stations) {
    if (stations.empty()) return {};
    namespace constants = wo_infrastructure::builder::builder_core::constants;
    const auto width = constants::RequireFloat(constants::Key::ROAD_MARKING_CROSSING_WIDTH, "divider_preview");
    const auto separation = constants::RequireFloat(constants::Key::ROAD_MARKING_HEIGHT_OFFSET, "divider_preview");
    const auto lane_height = constants::RequireFloat(constants::Key::ROAD_LANE_SURFACE_VERTICAL_OFFSET, "divider_preview");
    if (!width || !separation || !lane_height || *width <= 0 || geometry.samples.size() < 2)
        throw std::invalid_argument("Divider passage requires a valid road and crossing dimensions.");
    std::vector<RoadDividerPassage> result;
    for (const auto& divider : geometry.layers) {
        if (divider.kind != probe::RoadProbeLayerKind::LaneSurface) continue;
        if (divider.sourceIndex >= road.layout.lanes.size())
            throw std::invalid_argument("Divider surface does not identify a road lane.");
        if (!reg::IsDividerLaneKind(road.layout.lanes[divider.sourceIndex].kind)) continue;
        const probe::RoadProbeLayer* donor = nullptr;
        bool donor_pedestrian = false;
        for (const auto& candidate : geometry.layers) {
            if (candidate.kind != probe::RoadProbeLayerKind::LaneSurface || !candidate.material ||
                candidate.sourceIndex >= road.layout.lanes.size()) continue;
            const auto& lane = road.layout.lanes[candidate.sourceIndex];
            if (reg::IsDividerLaneKind(lane.kind)) continue;
            const bool pedestrian = std::find(lane.supports.begin(), lane.supports.end(), L"PEDESTRIANS") != lane.supports.end();
            if (!donor || (pedestrian && !donor_pedestrian) ||
                (pedestrian == donor_pedestrian && std::abs(candidate.centerOffsetMeters-divider.centerOffsetMeters) <
                    std::abs(donor->centerOffsetMeters-divider.centerOffsetMeters))) {
                donor = &candidate;
                donor_pedestrian = pedestrian;
            }
        }
        if (!donor) throw std::runtime_error("Divider passage has no neighbouring walkable surface.");
        reg::FootpathDefinitionData path;
        path.layout.totalWidthMeters = *width;
        auto lane = road.layout.lanes[donor->sourceIndex];
        lane.kind = L"LANE_GENERAL";
        lane.widthMeters = *width;
        lane.supports = {L"PEDESTRIANS"};
        lane.overlays.clear();
        lane.supportsTrams = lane.supportsTrolleybuses = false;
        path.layout.lanes.push_back(std::move(lane));
        reg::InfrastructureDefinition definition;
        definition.domain = reg::InfrastructureDomain::Footpaths;
        definition.domainData = std::move(path);
        for (std::size_t crossing = 0; crossing < stations.size(); ++crossing) {
            const float station = stations[crossing];
            if (!std::isfinite(station)) throw std::invalid_argument("Non-finite divider passage station.");
            // The viewer owns a straight road; interpolate its shared base, not
            // independently sampled terrain. The probe adds lane height once.
            const auto next = std::find_if(geometry.samples.begin()+1, geometry.samples.end(),
                [station](const auto& sample) { return sample.z >= station; });
            if (next == geometry.samples.end() || station < geometry.samples.front().z)
                throw std::invalid_argument("Divider passage lies outside the road.");
            const auto& prior = *(next-1);
            const float span = next->z-prior.z;
            if (span <= 0) throw std::invalid_argument("Divider preview requires ordered road samples.");
            const float base = prior.y+(next->y-prior.y)*(station-prior.z)/span;
            const float y = base+divider.verticalOffsetMeters-*lane_height+*separation;
            const float left = divider.centerOffsetMeters-divider.widthMeters*.5f;
            const float right = divider.centerOffsetMeters+divider.widthMeters*.5f;
            probe::RoadGeometryProbeBatch patch;
            if (!probe::BuildRoadGeometryProbeBatch(definition, {{left,y,station,0,-1},{right,y,station,0,-1}}, patch) ||
                patch.layers.size() != 1)
                throw std::runtime_error("Production footpath builder rejected the divider passage.");
            auto surface = std::move(patch.layers.front());
            surface.sourceIndex = divider.sourceIndex;
            // Retain the donor's metres-per-texel across a narrower footpath.
            for (auto& vertex : surface.vertices) vertex.v *= *width/donor->widthMeters;
            result.push_back({crossing, std::move(surface)});
        }
    }
    return result;
}

std::vector<RoadPreviewLayer> build_crossing_preview(const reg::RoadDefinitionData& road,
    const probe::RoadGeometryProbeBatch& geometry, std::span<const float> stations,
    const std::filesystem::path& crossing_texture,
    std::vector<RoadPreviewData::CrossingPoint>* crossing_points) {
    if (stations.empty()) return {};
    if (crossing_texture.empty() || geometry.samples.size() < 2 ||
        !std::isfinite(geometry.declaredWidthMeters) || geometry.declaredWidthMeters <= 0)
        throw std::invalid_argument("Crossing preview requires a road and authored crossing texture.");
    auto extension = crossing_texture.extension().wstring();
    std::transform(extension.begin(), extension.end(), extension.begin(), ::towlower);
    auto content = std::make_shared<so::ManagedSegmentContent>();
    content->definitionIdentity = {geometry.identity.manager, geometry.identity.mainType, geometry.identity.subType};
    for (const auto& surface : geometry.layers) {
        if (surface.kind != probe::RoadProbeLayerKind::LaneSurface) continue;
        if (surface.sourceIndex >= road.layout.lanes.size())
            throw std::invalid_argument("Crossing surface does not identify a road lane.");
        const auto& definition = road.layout.lanes[surface.sourceIndex];
        if (reg::IsDividerLaneKind(definition.kind)) continue;
        const auto supports = [&](const wchar_t* name) {
            return std::any_of(definition.supports.begin(), definition.supports.end(), [&](auto value) {
                std::transform(value.begin(), value.end(), value.begin(), ::towupper);
                return value == name;
            });
        };
        const bool traffic = supports(L"ROAD_VEHICLES") || supports(L"VEHICLES") ||
            supports(L"SERVICE_VEHICLES") || supports(L"EMERGENCY_VEHICLES") ||
            supports(L"TRAMS") || supports(L"TROLLEYBUSES") ||
            definition.supportsTrams || definition.supportsTrolleybuses;
        if (!traffic || !definition.supportsRoadMarkings) continue;
        so::ManagedLane lane;
        lane.id = surface.sourceIndex + 1;
        lane.definitionLaneIndex = surface.sourceIndex;
        lane.widthMeters = surface.widthMeters;
        lane.centerOffsetMeters = surface.centerOffsetMeters;
        lane.capabilityBits = static_cast<std::uint64_t>(so::ManagedLaneCapability::RoadVehicles);
        lane.supportsRoadMarkings = definition.supportsRoadMarkings;
        for (const auto& sample : geometry.samples)
            lane.centerline.push_back({sample.x + sample.normalX * surface.centerOffsetMeters,
                sample.y, sample.z + sample.normalZ * surface.centerOffsetMeters});
        content->lanes.push_back(std::move(lane));
        so::ManagedRenderLayer layer;
        layer.kind = so::ManagedRenderLayerKind::LaneSurface;
        layer.sourceLaneIndices.push_back(surface.sourceIndex);
        layer.verticalOffsetMeters = surface.verticalOffsetMeters;
        content->renderLayers.push_back(std::move(layer));
    }
    so::ManagedSegmentSnapshot snapshot;
    snapshot.id = 1;
    snapshot.content = content;
    std::vector<RoadPreviewLayer> result;
    for (std::size_t crossing = 0; crossing < stations.size(); ++crossing) {
        if (!std::isfinite(stations[crossing])) throw std::invalid_argument("Non-finite crossing station.");
        const float half = geometry.declaredWidthMeters * .5f + 1.f;
        const std::array<so::ManagedFloat3, 2> path{{{-half, 0, stations[crossing]}, {half, 0, stations[crossing]}}};
        std::vector<paint::Decal> decals;
        // The CPU geometry builder carries this opaque identity but never uses
        // or dereferences a native material. Upload resolves the supplied MTL or DDS.
        if (!paint::BuildCrossingPreview(snapshot, path, content.get(), decals))
            throw std::runtime_error("Production crosswalk geometry rejected the road preview.");
        for (const auto& decal : decals) {
            RoadPreviewLayer layer;
            layer.id = "road_crossing_" + std::to_string(crossing) + "_lane_" + std::to_string(decal.lane);
            layer.material_path = crossing_texture;
            layer.material_is_texture = extension == L".dds";
            layer.native_uv = true;
            for (const auto& v : decal.vertices)
                layer.vertices.push_back({v.position[0], v.position[1], v.position[2],
                    v.surface[0], v.surface[1], v.tangent[0], v.tangent[2],
                    v.normal[0], v.normal[1], v.normal[2], v.tangent[1], v.surface[2]});
            // Production emits a strip with degenerate triangle connectors;
            // the viewer's common surface stream consumes indexed triangles.
            for (std::uint32_t i = 2; i < layer.vertices.size(); ++i) {
                std::uint32_t a = i - 2, b = i - 1;
                if (i & 1u) std::swap(a, b);
                const auto& p = layer.vertices[a]; const auto& q = layer.vertices[b]; const auto& r = layer.vertices[i];
                const float area = (q.x - p.x) * (r.z - p.z) - (q.z - p.z) * (r.x - p.x);
                if (std::abs(area) > 1e-7f) layer.indices.insert(layer.indices.end(), {a, b, i});
            }
            if (!layer.indices.empty()) {
                if (crossing_points) {
                    RoadPreviewData::CrossingPoint point;
                    point.road = snapshot.id; point.lane = decal.lane;
                    float left = 1e6f, right = -1e6f;
                    for (const auto& vertex : layer.vertices) {
                        left = std::min(left, vertex.x); right = std::max(right, vertex.x);
                    }
                    point.x = (left + right) * .5f; point.z = stations[crossing];
                    for (const auto index : layer.indices) {
                        const auto& vertex = layer.vertices[index];
                        point.triangles.push_back({vertex.x, vertex.z});
                    }
                    crossing_points->push_back(std::move(point));
                }
                result.push_back(std::move(layer));
            }
        }
    }
    return result;
}
}
