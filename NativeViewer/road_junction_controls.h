#pragma once

#include "rendering/junction_signal_visuals.h"
#include "junction_signal_preview.h"
#include "builder/roads/road_geometry_probe.h"
#include "registry/assets/catalogue_asset_registry.h"
#include <filesystem>
#include <functional>
#include <string>
#include <string_view>

namespace native_viewer {

struct RoadJunctionMeshSource {
    std::filesystem::path path;
    bool mirror_x{};
};
using RoadJunctionMeshResolver = std::function<RoadJunctionMeshSource(void*)>;

// Offline equivalent of c3d_nodes::DescribeMesh: authored object indices/names
// and loaded-space header bounds. Reads no engine objects and writes no files.
std::vector<wo_infrastructure::rendering::c3d_nodes::MeshPart>
read_road_junction_mesh_parts(const std::filesystem::path&, bool mirror_x);

struct RoadJunctionControlModel {
    std::string id;
    void* mesh{};
    int mesh_part{-1};
    wo_infrastructure::builder::segment_ownership::ManagedFloat3 position;
    // XYZ Euler degrees, matching the viewer's X-then-Y-then-Z convention.
    wo_infrastructure::builder::segment_ownership::ManagedFloat3 rotation_degrees;
    wo_infrastructure::builder::segment_ownership::ManagedFloat3 scale{1,1,1};
    std::string focus_element;
    bool focus_face{};
};
struct RoadJunctionControlGlow {
    std::string id;
    void* texture{};
    wo_infrastructure::builder::segment_ownership::ManagedFloat3 position,forward;
    float size{};
    float strength{1};
    std::optional<JunctionSignalLens> preview_lens;
};
struct RoadJunctionControls {
    std::vector<RoadJunctionControlModel> models;
    std::vector<RoadJunctionControlGlow> glows;
    std::vector<wo_infrastructure::rendering::road_markings::Decal> priority_markings;
};

// Uses production approach/sign/mast placement and the selected complete
// junction catalogue set. The illustrative scene displays host-road signals
// green and side-branch signals red;
// this prepares no traffic controller and changes no live controls.
RoadJunctionControls prepare_road_junction_controls(
    std::span<const wo_infrastructure::builder::segment_ownership::ManagedSegmentSnapshot>,
    const wo_infrastructure::builder::segment_ownership::ManagedJunctionNetwork&,
    std::span<const wo_infrastructure::rendering::road_markings::Decal> markings,
    const wo_infrastructure::registry::InfrastructureRegistry&,
    const RoadJunctionMeshResolver&, bool catalogue_overview=false, std::string_view green="main");

// The catalogue fixture reuses the ordinary road preview's central zebra and
// sidewalk approaches. Place the optional straight assemblies at that crossing.
RoadJunctionControls prepare_road_pedestrian_signals(
    const wo_infrastructure::registry::JunctionPedestrianCrossing&,
    const wo_infrastructure::registry::RoadDefinitionData&,
    const wo_infrastructure::builder::geometry_probe::RoadGeometryProbeBatch&,
    float crossing_station,float crossing_width,const RoadJunctionMeshResolver&);

} // namespace native_viewer
