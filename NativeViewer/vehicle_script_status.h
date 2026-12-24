#pragma once

#include "vehicle_motion_script.h"
#include "../InjectorUpdater/src/json.h"

#include <Windows.h>
#include <array>
#include <filesystem>
#include <optional>
#include <string>
#include <utility>

namespace native_viewer {
namespace vehicle_script_status_detail {
using updater::Json;

inline Json text(const std::string& value) {
    if (value.empty()) return Json::String({});
    const auto size = static_cast<int>(value.size());
    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, value.data(), size, nullptr, 0))
        return Json::String(value);

    // Older scripts can use the installation's Windows ANSI code page.
    const int wide_size = MultiByteToWideChar(CP_ACP, 0, value.data(), size, nullptr, 0);
    if (!wide_size) return Json::Null();
    std::wstring wide(wide_size, L'\0');
    if (!MultiByteToWideChar(CP_ACP, 0, value.data(), size, wide.data(), wide_size))
        return Json::Null();
    const int utf8_size = WideCharToMultiByte(CP_UTF8, 0, wide.data(), wide_size, nullptr, 0, nullptr, nullptr);
    if (!utf8_size) return Json::Null();
    std::string utf8(utf8_size, '\0');
    if (!WideCharToMultiByte(CP_UTF8, 0, wide.data(), wide_size, utf8.data(), utf8_size, nullptr, nullptr))
        return Json::Null();
    return Json::String(std::move(utf8));
}

inline Json path(const std::filesystem::path& value) {
    const auto utf8 = value.generic_u8string();
    return Json::String({utf8.begin(), utf8.end()});
}

inline Json coordinates(float x, float y, float z) {
    auto vector = Json::Object();
    vector.set("x", Json::Number(x));
    vector.set("y", Json::Number(y));
    vector.set("z", Json::Number(z));
    return vector;
}

inline Json coordinates(const std::array<float, 3>& value) {
    return coordinates(value[0], value[1], value[2]);
}

inline Json optional_number(const std::optional<float>& value) {
    return value ? Json::Number(*value) : Json::Null();
}

inline const char* kind_name(VehicleMotionKind kind) {
    switch (kind) {
        case VehicleMotionKind::Road: return "road";
        case VehicleMotionKind::RailLocomotive: return "railLocomotive";
        case VehicleMotionKind::RailWagon: return "railWagon";
        case VehicleMotionKind::Other: return "other";
        default: return "unsupported";
    }
}

inline Json animation(const VehicleMotionAnimation& source) {
    auto item = Json::Object();
    item.set("model", path(source.mesh_path));
    item.set("animation", path(source.clip_path));
    item.set("rate", Json::Number(source.rate));
    item.set("offsetForward", Json::Number(source.offset_forward));
    item.set("offsetBackward", Json::Number(source.offset_backward));
    return item;
}

inline Json particles(const VehicleMotionScript& script, bool joint) {
    auto particles = Json::Array();
    for (const auto& source : script.particles) {
        if (source.joint != joint) continue;
        auto entry = Json::Object();
        entry.set("effect", text(source.effect));
        entry.set("position", coordinates(source.x, source.y, source.z));
        entry.set("joint", Json::Bool(source.joint));
        if (source.core_moving) {
            entry.set("trigger", Json::String("MOVING"));
            entry.set("alpha", Json::Number(source.alpha));
            entry.set("size", Json::Number(source.size));
            entry.set("minKmh", Json::Number(source.min_kmh));
            entry.set("maxKmh", source.max_kmh == std::numeric_limits<float>::max()
                ? Json::Null() : Json::Number(source.max_kmh));
            entry.set("perM", Json::Number(source.per_m));
        }
        particles.push(std::move(entry));
    }
    return particles;
}

inline Json cargo_slot(const VehicleCargoSlot& source) {
    auto item = Json::Object();
    item.set("joint", Json::Bool(source.joint));
    item.set("vehicle", Json::Bool(source.vehicle));
    item.set("bone", text(source.bone));
    item.set("rotation", coordinates(source.rotation));
    item.set("minPosition", coordinates(source.min_position));
    item.set("maxPosition", coordinates(source.max_position));
    item.set("minScale", coordinates(source.min_scale));
    item.set("maxScale", coordinates(source.max_scale));
    return item;
}
}

inline void append_vehicle_script_status(updater::Json& item, const VehicleMotionScript& script) {
    namespace detail = vehicle_script_status_detail;
    using updater::Json;

    item.set("vehicleKind", Json::String(detail::kind_name(script.kind)));
    item.set("type", detail::text(script.type));
    item.set("name", detail::text(script.name));
    item.set("transport", detail::text(script.transport));
    item.set("capacity", Json::Number(script.capacity));
    item.set("steam", Json::Bool(script.steam));
    item.set("speedKmh", detail::optional_number(script.speed_kmh));

    auto allowed_resources = Json::Array();
    for (const auto& resource : script.allowed_resources) allowed_resources.push(detail::text(resource));
    item.set("allowedResources", std::move(allowed_resources));

    auto trainset = Json::Array();
    for (const auto& member : script.members) {
        auto entry = Json::Object();
        entry.set("reference", detail::text(member.reference));
        entry.set("reverse", Json::Bool(member.reverse));
        trainset.push(std::move(entry));
    }
    item.set("trainset", std::move(trainset));

    auto train_offsets = Json::Object();
    train_offsets.set("forwardBboxCorrection", detail::optional_number(script.train.forward_bbox_correction));
    train_offsets.set("backwardBboxCorrection", detail::optional_number(script.train.backward_bbox_correction));
    train_offsets.set("forwardAxisDistance", detail::optional_number(script.train.forward_axis_distance));
    train_offsets.set("backwardAxisDistance", detail::optional_number(script.train.backward_axis_distance));
    item.set("trainOffsets", std::move(train_offsets));

    auto folders = Json::Array();
    for (const auto& source : script.particle_folders) {
        auto entry = Json::Object();
        entry.set("path", detail::path(source.path));
        entry.set("prefix", Json::String(source.prefix));
        folders.push(std::move(entry));
    }
    item.set("particleFolders", std::move(folders));
    item.set("particles", detail::particles(script, false));

    auto animations = Json::Object();
    for (const auto& [role, source] : script.animations)
        animations.set(role, detail::animation(source));
    if (script.animation && !script.animations.contains("movement"))
        animations.set("movement", detail::animation(*script.animation));
    item.set("animations", std::move(animations));

    auto joint = Json::Null();
    if (script.joint) {
        joint = Json::Object();
        joint.set("model", detail::path(script.joint->mesh_path));
        joint.set("offset", Json::Number(script.joint->offset));
        joint.set("guideOffset", Json::Number(script.joint->guide_offset));
    }
    item.set("joint", std::move(joint));

    auto cargo_slots = Json::Array();
    for (const auto& source : script.cargo) cargo_slots.push(detail::cargo_slot(source));
    item.set("cargoSlots", std::move(cargo_slots));
}

}
