#pragma once

#include "vehicle_cargo.h"

#include <filesystem>
#include <map>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {

enum class VehicleMotionKind { Unsupported, Road, RailLocomotive, RailWagon, Other };

struct VehicleMotionParticle {
    std::string effect;
    // Authored local coordinates. Flip X when the body is loaded mirrored.
    float x{}, y{}, z{};
    bool joint{};
};

struct VehicleMotionBlinker {
    // Native local coordinates. Negative X is left, positive X is right.
    float x{}, y{}, z{};
    float phase{};
    bool trailer{};
    bool derived{};
};

struct VehicleMotionAnimation {
    std::filesystem::path mesh_path, clip_path;
    // Authored movement rate. Native frame advance is seconds * speed / 100 * rate.
    float rate{30};
    // Work-pose position adds heading * (offset_forward - offset_backward).
    float offset_forward{}, offset_backward{};
};

struct VehicleMotionTrainOffsets {
    // Signed additions to the model's max Z and min Z, respectively, in metres.
    std::optional<float> forward_bbox_correction, backward_bbox_correction;
    // Distances used to sample a car's heading on track, in metres.
    std::optional<float> forward_axis_distance, backward_axis_distance;
};

struct VehicleTrainMember {
    std::string reference;
    bool reverse{};
};

struct VehicleJoint {
    std::filesystem::path mesh_path;
    // The second authored value is the signed guide offset.
    float offset{}, guide_offset{};
};

struct VehicleMotionScript {
    VehicleMotionKind kind{VehicleMotionKind::Unsupported};
    // Name is the authored display text or numeric localization ID.
    std::string type, name, transport;
    float capacity{};
    bool steam{};
    std::filesystem::path mesh_path, material_path;
    std::optional<float> speed_kmh;
    std::vector<VehicleMotionParticle> particles;
    // The game's turn indicator renderer requires a forward light.
    bool has_forward_lights{};
    std::vector<VehicleMotionBlinker> blinkers;
    // Retained for callers that only play the movement overlay.
    std::optional<VehicleMotionAnimation> animation;
    std::map<std::string, VehicleMotionAnimation> animations;
    VehicleMotionTrainOffsets train;
    std::vector<std::string> allowed_resources;
    std::vector<VehicleTrainMember> members;
    std::optional<VehicleJoint> joint;
    std::vector<VehicleCargoSlot> cargo;
    std::vector<std::string> diagnostics;
};

// Reads one explicitly selected vehicle definition. Missing assets are reported
// in diagnostics. Returned paths retain their spelling under a mounted media
// root so the renderer can use them to resolve media-relative textures.
VehicleMotionScript read_vehicle_motion_script(
    const std::filesystem::path& vehicle_script, const std::filesystem::path& media_root);

}
