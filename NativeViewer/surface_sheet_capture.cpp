#include "surface_sheet_capture.h"
#include "engine_host.h"
#include "road_comparison.h"
#include "road_layer.h"
#include "road_lamp_billboard.h"
#include "surface_sheet_image.h"
#include "registry/offline_content.h"
#include "registry/assets/dds_dimensions.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/road_geometry_probe.h"
#include <array>
#include <cmath>
#include <cstdio>
#include <numbers>
#include <optional>

namespace native_viewer {
namespace {
namespace registry = wo_infrastructure::registry;
namespace probe = wo_infrastructure::builder::geometry_probe;
namespace constants = wo_infrastructure::builder::builder_core::constants;

constexpr float lane_width = 4.6f;
constexpr float divider_width = 0.5f;
constexpr int half_length = 60;

// The capture poses are relative to the road; the sun stays in world space.
struct SheetRoadFrame {
    float yaw, sine, cosine;

    explicit SheetRoadFrame(float degrees)
        : yaw(degrees * (std::numbers::pi_v<float> / 180.f)), sine(std::sin(yaw)), cosine(std::cos(yaw)) {}

    SceneVector world_point(SceneVector local) const {
        return {cosine * local.x + sine * local.z, local.y, -sine * local.x + cosine * local.z};
    }

    CameraState camera(SceneVector eye, SceneVector target) const {
        const auto position = world_point(eye);
        const float dx = target.x - eye.x, dz = target.z - eye.z;
        return {position.x, preview_ground_elevation + eye.y, position.z, yaw + std::atan2(dx, dz),
            std::atan2(target.y - eye.y, std::hypot(dx, dz))};
    }
};

struct RoadSheetSample {
    std::vector<RoadPreviewLayer> layers;
    updater::Json layout = updater::Json::Object();
};

RoadSheetSample surface_sample(const std::filesystem::path& material, const SheetMaterial& sample,
    const std::filesystem::path& asphalt_path, const SheetMaterial& asphalt, float road_width,
    const std::filesystem::path& builder_constants, const SheetRoadFrame& frame,
    const std::vector<RoadSheetLine>& lines = {}, const std::map<std::filesystem::path, void*>& materials = {}) {
    registry::InfrastructureDefinition definition;
    auto& road = definition.domainData.emplace<registry::RoadDefinitionData>();
    road.layout.totalWidthMeters = road_width;
    const auto strip = [](float width, const SheetMaterial& surface) {
        registry::LaneDefinition lane;
        lane.widthMeters = width;
        lane.surface.normal = static_cast<C3D_MATERIAL*>(surface.native);
        lane.surfaceLongitudinalRepeatMeters =
            registry::SurfaceLongitudinalRepeatMeters(width, registry::ReadDdsDimensions(surface.paths[0]));
        return lane;
    };
    auto lane = strip(lane_width, sample);
    lane.direction = L"A_TO_B";
    lane.directionValue = registry::LaneDirection::AToB;
    road.layout.lanes.push_back(lane);
    if (!asphalt_path.empty()) {
        auto divider = strip(divider_width, asphalt);
        divider.kind = L"LANE_DIVIDER";
        road.layout.lanes.push_back(divider);
    }
    lane.direction = L"B_TO_A";
    lane.directionValue = registry::LaneDirection::BToA;
    road.layout.lanes.push_back(lane);
    for (const auto& paint : lines) {
        auto& line = road.roadLines.emplace_back();
        line.style = paint.style;
        line.widthMeters = paint.width;
        line.stripeLengthMeters = paint.stripe;
        line.gapLengthMeters = paint.gap;
        line.centerOffsetMeters = paint.offset;
        line.materials.normal = static_cast<C3D_MATERIAL*>(materials.at(paint.material_path));
    }

    std::vector<probe::RoadProbeSample> samples;
    const auto right = frame.world_point({1, 0, 0});
    for (int station = -half_length; station <= half_length; station += 2) {
        const auto point = frame.world_point({0, preview_ground_elevation, static_cast<float>(station)});
        samples.push_back({point.x, point.y, point.z, right.x, right.z});
    }

    probe::RoadGeometryProbeBatch batch;
    static thread_local constants::Table tuning;
    tuning = constants::Defaults();
    std::vector<registry::RegistryIssue> issues;
    for (const auto& entry : registry::ReadBuilderConstantOverrides(builder_constants, issues)) {
        if (const auto key = constants::Find(registry::OfflineUtf8(entry.key)))
            tuning.Set(*key, entry.value);
    }
    for (const auto& issue : issues)
        if (issue.severity != registry::RegistryIssueSeverity::Debug)
            std::fprintf(stderr, "Builder constants %ls:%zu: %ls\n", issue.file.c_str(), issue.line, issue.message.c_str());
    constants::SetProvider([]() noexcept -> const constants::Table* { return &tuning; }, nullptr);
    struct Reset { ~Reset() { constants::SetProvider(nullptr, nullptr); } } reset;
    if (!probe::BuildRoadGeometryProbeBatch(definition, samples, batch) ||
        batch.layers.size() != road.layout.lanes.size() + lines.size() || batch.expectedLineLayers != lines.size())
        throw std::runtime_error("Could not generate the road surface sample");

    RoadSheetSample result;
    auto strips = updater::Json::Array();
    auto markings = updater::Json::Array();
    for (auto& ribbon : batch.layers) {
        if (ribbon.kind == probe::RoadProbeLayerKind::RoadLine) {
            auto& layer = result.layers.emplace_back();
            layer.id = "surface-sheet-line-" + std::to_string(ribbon.sourceIndex);
            const auto& paint = lines.at(ribbon.sourceIndex);
            layer.material_path = paint.material_path;
            layer.material_is_texture = paint.material_is_texture;
            layer.road_user_surface = true;
            layer.indices = std::move(ribbon.indices);
            layer.set_probe_vertices(ribbon);
            auto info = updater::Json::Object();
            info.set("style", updater::Json::String(ribbon.dashed ? "dashed" : "solid"));
            info.set("widthMeters", updater::Json::Number(ribbon.widthMeters));
            info.set("centerOffsetMeters", updater::Json::Number(ribbon.centerOffsetMeters));
            info.set("stripeLengthMeters", updater::Json::Number(ribbon.stripeLengthMeters));
            info.set("gapLengthMeters", updater::Json::Number(ribbon.gapLengthMeters));
            markings.push(std::move(info));
            continue;
        }
        const bool is_divider = registry::IsDividerLaneKind(road.layout.lanes.at(ribbon.sourceIndex).kind);
        auto& layer = result.layers.emplace_back();
        layer.material_path = is_divider ? asphalt_path : material;
        layer.id = "surface-sheet-lane-" + std::to_string(ribbon.sourceIndex);
        // In either layout only the second strip can be an even-numbered
        // occurrence in a run of consecutive identical surfaces.
        const auto& lane_surface = road.layout.lanes.at(ribbon.sourceIndex).surface;
        layer.texture_rotation_degrees = ribbon.sourceIndex == 1 && lane_surface.normal == lane.surface.normal ? 180 : 0;
        layer.road_user_surface = !is_divider;
        layer.indices = std::move(ribbon.indices);
        layer.set_probe_vertices(ribbon);
        auto info = updater::Json::Object();
        info.set("kind", updater::Json::String(is_divider ? "divider" : "lane"));
        info.set("material", updater::Json::String(registry::OfflineUtf8(layer.material_path.filename().wstring())));
        info.set("widthMeters", updater::Json::Number(ribbon.widthMeters));
        info.set("centerOffsetMeters", updater::Json::Number(ribbon.centerOffsetMeters));
        info.set("textureRotationDegrees", updater::Json::Integer(layer.texture_rotation_degrees));
        info.set("longitudinalRepeatMeters", updater::Json::Number(ribbon.longitudinalRepeatMeters));
        info.set("longitudinalTexturePhase", updater::Json::Number(ribbon.longitudinalTexturePhase));
        strips.push(std::move(info));
    }
    result.layout.set("lanes", std::move(strips));
    if (!lines.empty()) result.layout.set("lines", std::move(markings));
    result.layout.set("widthMeters", updater::Json::Number(road_width));
    result.layout.set("lengthMeters", updater::Json::Number(2 * half_length));
    return result;
}

updater::Json install_sheet_streetlights(const RoadPreviewData& fixture, float surface_y,
    TerrainScene& scene, BillboardLayer& billboards, const SheetRoadFrame& frame) {
    using updater::Json;
    std::vector<ModelInstanceState> poles;
    std::vector<BillboardState> billboards_to_draw;
    auto pole_positions = Json::Array();
    auto light_points = Json::Array();
    for (const auto& accessory : fixture.accessories) {
        auto pole = road_model_instance(accessory);
        pole.position = frame.world_point(pole.position);
        pole.position.y += surface_y;
        pole.rotation.y += frame.yaw;
        pole_positions.push(vector_json(pole.position));
        poles.push_back(std::move(pole));
    }
    for (auto lamp : fixture.lights) {
        const auto head = frame.world_point({lamp.x, surface_y + lamp.y, lamp.z});
        lamp.x = head.x;
        lamp.y = head.y;
        lamp.z = head.z;
        lamp.ground_height = surface_y - preview_ground_elevation;
        const auto id = "sheet-light-" + std::to_string(light_points.items().size());
        billboards_to_draw.push_back(road_lamp_billboard(lamp, id, false));
        billboards_to_draw.push_back(road_lamp_billboard(lamp, id, true));

        auto point = vector_json(head);
        point.set("radius", Json::Number(lamp.radius));
        point.set("strength", Json::Number(lamp.strength));
        auto color = Json::Array();
        for (auto channel : {lamp.red, lamp.green, lamp.blue}) color.push(Json::Integer(channel));
        point.set("color", std::move(color));
        light_points.push(std::move(point));
    }
    scene.replace_model_instances(poles);
    billboards.replace(billboards_to_draw);
    auto details = Json::Object();
    details.set("powered", Json::Bool(!poles.empty()));
    if (!poles.empty()) {
        details.set("catalogId", Json::String(registry::OfflineUtf8(fixture.internal_name)));
        details.set("model", Json::String(poles.front().model));
        details.set("material", Json::String(poles.front().material));
    }
    details.set("poles", std::move(pole_positions));
    details.set("lights", std::move(light_points));
    return details;
}

}

CameraState road_surface_preview_camera() {
    return SheetRoadFrame(0).camera({6.f, 8.f, 10.f}, {0, 0, 0});
}

updater::Json install_road_surface_preview(const std::filesystem::path& material,
    const std::filesystem::path& runtime_root, RoadLayer& roads) {
    if (!material.is_absolute() || _wcsicmp(material.extension().c_str(), L".mtl") != 0 ||
        !std::filesystem::is_regular_file(material))
        throw std::invalid_argument("Road surface preview requires an existing absolute .mtl path");
    const auto prepared = roads.load_sheet_material(material);
    auto sample = surface_sample(material, prepared, {}, prepared, 2 * lane_width,
        runtime_root / L"config/infrastructure/builder_constants.ini", SheetRoadFrame(0));
    roads.replace(sample.layers, {{material, prepared.native}});
    sample.layout.set("material", updater::Json::String(registry::OfflineUtf8(material.wstring())));
    return std::move(sample.layout);
}

void present_sheet_frames(EngineHost& engine, const std::function<void(float)>& draw_scene, unsigned count) {
    for (unsigned frame = 0; frame < count; ++frame) {
        draw_scene(0.f);
        engine.end_frame();
    }
}

updater::Json capture_surface_sheet_road(const std::filesystem::path& material, const SheetMaterial& prepared,
    const std::filesystem::path& runtime_root, const std::filesystem::path& media_root,
    EngineHost& engine, TerrainScene& scene, RoadLayer& roads, BillboardLayer& billboards,
    const std::function<void(float)>& draw_scene, SurfaceSheetImage& sheet,
    const std::filesystem::path& comparison_directory, float heading_degrees, const RoadSheetOptions& options) {
    const SheetRoadFrame frame(heading_degrees);
    auto frames = updater::Json::Array();
    const std::wstring era(surface_sheet_era.begin(), surface_sheet_era.end());
    const float road_width = 2 * lane_width + (options.include_divider ? divider_width : 0.f);
    const auto fixture = prepare_road_sheet_fixture(runtime_root / L"vfx/infrastructure", media_root, era,
                                                  road_width * .5f, 2 * half_length, options);
    std::optional<SheetMaterial> divider_material;
    if (options.include_divider && !std::filesystem::equivalent(material, fixture.divider_material))
        divider_material = roads.load_sheet_material(fixture.divider_material);
    const auto& asphalt = divider_material ? *divider_material : prepared;
    std::map<std::filesystem::path, void*> materials{{material, prepared.native}};
    if (options.include_divider) materials.emplace(fixture.divider_material, asphalt.native);
    // Both edges and every dash share one override. Keep the pavement and
    // divider bindings intact, even if the caller reuses one of their MTLs.
    std::optional<SheetMaterial> marker;
    for (const auto& line : fixture.lines) {
        const auto& path = line.material_path;
        if (materials.contains(path)) continue;
        if (line.material_is_texture) {
            materials.emplace(path, roads.load_sheet_line(path));
        } else if (path == options.marker_material) {
            try {
                marker = roads.load_sheet_material(path);
            } catch (const std::exception& e) {
                throw std::invalid_argument(std::string("Cannot load --marker material: ") + e.what());
            }
            materials.emplace(path, marker->native);
        } else {
            materials.emplace(path, roads.load_sheet_material(path).native);
        }
    }
    auto sample = surface_sample(material, prepared, fixture.divider_material, asphalt, road_width,
        runtime_root / L"config/infrastructure/builder_constants.ini", frame, fixture.lines, materials);
    if (!options.marker_material.empty()) {
        const auto& active = marker ? *marker : options.marker_material == material ? prepared : asphalt;
        sample.layout.set("markerMaterial", active.material_data);
    }
    roads.replace(sample.layers, materials);
    // The power supply is available for the whole capture. The managed streetlight
    // draw uses the active native lighting to fade the glow and ground patch.
    auto streetlights = install_sheet_streetlights(fixture.streetlights, roads.layers().front().vertices.front().y,
                                                  scene, billboards, frame);

    struct View { std::wstring_view label; CameraState camera; };
    constexpr float down = -std::numbers::pi_v<float> / 2;
    const std::array<View, 3> views{{
        // Road runs horizontally in plan, with both shoulders in frame.
        {L"Plan view", {0, preview_ground_elevation + 31.f, 0, frame.yaw + down, down}},
        {L"Three-quarter view", frame.camera({8, 14, 22}, {0, 0, 2})},
        {L"Grazing detail", frame.camera({2.7f, 2.1f, -36}, {0, 0, -29})},
    }};
    // Keep the caller's season. Each cell uses the same terrain, native road
    // shader, material slots, camera projection and postprocessing as the viewer.
    for (unsigned row = 0; row < surface_sheet_phases.size(); ++row) {
        const auto& lighting = surface_sheet_phases[row];
        scene.set_phase(lighting.phase);
        streetlights.set("groundLightDarkness", updater::Json::Number(scene.clock_lighting().darkness));
        present_sheet_frames(engine, draw_scene, sheet_phase_settle_frames);
        for (unsigned column = 0; column < views.size(); ++column) {
            scene.set_camera(views[column].camera);
            present_sheet_frames(engine, draw_scene, sheet_camera_settle_frames);
            scene.set_capture_adapted_luminance_multiplier(lighting.road_adapted_multipliers[column]);
            draw_scene(0.f);
            std::filesystem::path screenshot;
            if (!comparison_directory.empty())
                screenshot = comparison_directory / road_comparison_frame_name(column, lighting.phase);
            sheet.add_render(row, column, lighting.label, views[column].label, screenshot);
            record_sheet_frame(frames, scene, row, column, views[column].label, screenshot, &streetlights, &sample.layout);
            engine.end_frame();
        }
    }
    billboards.replace({});
    scene.clear_model_instances();
    return frames;
}
}
