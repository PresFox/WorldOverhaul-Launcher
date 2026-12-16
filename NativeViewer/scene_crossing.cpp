#include "scene_crossing.h"
#include "core_settings.h"
#include "rail_preview_descriptors.h"
#include "registry/assets/catalogue_asset_registry.h"

#include <algorithm>
#include <cmath>
#include <fstream>
#include <numbers>
#include <stdexcept>

namespace native_viewer {
namespace {
using reg::Float3;

Float3 operator+(Float3 a, Float3 b) {
    return {a.x + b.x, a.y + b.y, a.z + b.z};
}
Float3 operator-(Float3 a, Float3 b) {
    return {a.x - b.x, a.y - b.y, a.z - b.z};
}
Float3 operator*(Float3 a, float b) {
    return {a.x * b, a.y * b, a.z * b};
}
Float3 rotate_about_axis(Float3 v, Float3 axis, float cosine, float sine) {
    const Float3 cross{axis.y * v.z - axis.z * v.y, axis.z * v.x - axis.x * v.z, axis.x * v.y - axis.y * v.x};
    const float dot = axis.x * v.x + axis.y * v.y + axis.z * v.z;
    return v * cosine + cross * sine + axis * (dot * (1.f - cosine));
}
Float3 orient_fixture(Float3 v, float side) {
    // The opposite fixture is turned 180 degrees around Y.
    return {v.x * side, v.y, v.z * side};
}
void set_arm_rotation(RoadPreviewAccessory& arm, Float3 x, Float3 y, Float3 z) {
    // TerrainScene applies Euler angles about X, Y, Z in that order.
    constexpr float degrees = 180.f / std::numbers::pi_v<float>;
    const float horizontal = std::hypot(x.x, x.y);
    arm.yaw_degrees = std::atan2(-x.z, horizontal) * degrees;
    if (horizontal > .0001f) {
        arm.pitch_degrees = std::atan2(y.z, z.z) * degrees;
        arm.roll_degrees = std::atan2(x.y, x.x) * degrees;
    } else {
        arm.roll_degrees = std::atan2(-y.x, y.y) * degrees;
    }
}
RoadPreviewAccessory crossing_model(const RailDescriptors& descriptors, const reg::LoadedAsset& asset,
    std::string id, Float3 position) {
    if (!asset.meshMaterialOverride) throw std::runtime_error("Crossing model has no material binding.");
    RoadPreviewAccessory model;
    model.id = std::move(id);
    model.mesh_path = asset.absolutePath;
    model.material_path = descriptors.asset(asset.meshMaterialOverride).absolutePath;
    model.mirror_x = asset.meshMirrorX;
    model.x = position.x;
    model.y = position.y;
    model.z = position.z;
    model.shader_profile = ModelShaderProfile::Infrastructure;
    return model;
}
}

RoadPreviewData prepare_scene_crossing(const std::filesystem::path& game_root,
    const std::string& crossing_id, float road_width, float rail_width, bool closed,
    const std::filesystem::path& content_root) {
    if (!std::isfinite(road_width) || road_width <= 0 || !std::isfinite(rail_width) || rail_width <= 0)
        throw std::invalid_argument("Level crossing requires positive finite road and rail widths.");
    const auto root = std::filesystem::absolute(game_root);
    const auto runtime = content_root.empty()?root / "WorldOverhaul":content_root;
    const auto config = runtime / "config/infrastructure";
    const reg::RegistryBuildPaths paths{config, config.parent_path() / "state", runtime / "vfx/infrastructure",
        root / "media_soviet", config.parent_path() / "cache"};
    reg::CatalogueSetSelection sets;
    std::string selected = crossing_id;
    if (selected.empty()) {
        std::ifstream settings(config / "settings.ini");
        if (const auto value = core_settings::read(settings, "level_crossings_id"))
            selected = core_settings::trim(std::string_view(*value).substr(0, value->find_first_of("#;")));
    }
    if (!selected.empty()) sets.levelCrossingsId = std::filesystem::u8path(selected).wstring();

    RailDescriptors descriptors;
    reg::RegistryNativeAssetLoader loader{};
    loader.context = &descriptors;
    loader.loadDefinition = &RailDescriptors::load;
    const auto catalogue = reg::BuildCatalogueAssetRegistry(paths, loader, 1, L"default", sets);
    const auto* era = catalogue.registry ? catalogue.registry->LevelCrossings() : nullptr;
    if (!era || !era->railCrossing ||
        (!crossing_id.empty() && !catalogue.registry->Find(L"rail_crossings", sets.levelCrossingsId)))
        throw std::runtime_error("Installed level crossing is unavailable" +
            (selected.empty() ? std::string(".") : ": " + selected));

    const auto& crossing = *era->railCrossing;
    const auto& post_mesh = descriptors.asset(crossing.pole);
    const auto& arm_mesh = descriptors.asset(crossing.barrier);
    if (!post_mesh.meshLocalBounds || !arm_mesh.meshLocalBounds)
        throw std::runtime_error("Installed crossing post or barrier has no mesh bounds.");
    const auto& post_bounds = *post_mesh.meshLocalBounds;
    const auto& arm_bounds = *arm_mesh.meshLocalBounds;
    // The descriptor bounds already include the catalogue X reflection.
    const auto post_center = (post_bounds.minimum + post_bounds.maximum) * .5f;
    const auto pivot = (arm_bounds.minimum + arm_bounds.maximum) * .5f + crossing.motion.pivot;
    const auto axis = crossing.motion.axis;
    const float reach = arm_bounds.maximum.y - pivot.y;
    const float axis_length = std::hypot(axis.x, axis.y, axis.z);
    if (!std::isfinite(reach) || reach <= 0 || !std::isfinite(axis_length) || axis_length <= 0)
        throw std::runtime_error("Installed crossing barrier needs a valid axis and a hinge below the arm tip.");

    constexpr float road_clearance = .15f;
    constexpr float rail_clearance = 1.55f;
    const float post_x = road_width * .5f + std::max(0.f, -post_bounds.minimum.x) + road_clearance;
    const float post_z = rail_width * .5f + rail_clearance;
    const float arm_scale = std::max(1.f, post_x / reach);
    if (arm_scale > 50.f) throw std::runtime_error("Installed crossing barrier is too short for the road width.");
    const float angle = closed ? crossing.motion.closedAngleRadians : crossing.motion.openAngleRadians;
    const float sine = std::sin(angle), cosine = std::cos(angle);
    const auto unit_axis = axis * (1.f / axis_length);
    const auto turn_arm = [&](Float3 v) { return rotate_about_axis(v, unit_axis, cosine, sine); };
    const auto arm_offset = pivot - turn_arm({pivot.x, pivot.y * arm_scale, pivot.z});

    RoadPreviewData result;
    result.internal_name = catalogue.registry->SelectedSets().levelCrossingsId;
    for (const float side : {1.f, -1.f}) {
        const std::string end = side > 0 ? "near" : "far";
        const Float3 origin{side * post_x, 0, -side * post_z};
        auto post = crossing_model(descriptors, post_mesh, "crossing_pole_" + end, origin);
        post.yaw_degrees = side > 0 ? 0.f : 180.f;
        result.accessories.push_back(std::move(post));

        auto arm = crossing_model(descriptors, arm_mesh, "crossing_barrier_" + end, origin + orient_fixture(arm_offset, side));
        arm.axis_scale = {1, arm_scale, 1};
        set_arm_rotation(arm, orient_fixture(turn_arm({1, 0, 0}), side),
            orient_fixture(turn_arm({0, 1, 0}), side), orient_fixture(turn_arm({0, 0, 1}), side));
        result.accessories.push_back(std::move(arm));

        if (!closed || crossing.glow <= 0) continue;
        for (const auto& lamp : crossing.lights) {
            if (!lamp.emissive || lamp.flashPhase > 1) continue;
            const auto position = origin + orient_fixture(post_center + lamp.offset, side) + lamp.worldOffsetMeters;
            const auto forward = orient_fixture({std::sin(lamp.yawRadians), 0, std::cos(lamp.yawRadians)}, side);
            RoadPreviewLight light;
            light.x = position.x;
            light.y = position.y;
            light.z = position.z;
            light.signal_texture = descriptors.asset(lamp.emissive).absolutePath;
            light.signal_size = crossing.glow;
            light.signal_forward = {forward.x, forward.y, forward.z};
            light.flash_phase = static_cast<int>(lamp.flashPhase);
            light.ground_patch = false;
            result.lights.push_back(std::move(light));
        }
    }
    return result;
}
}
