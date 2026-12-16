#pragma once

#include <filesystem>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {

enum class VehicleMotionKind { Unsupported, Road, RailLocomotive, RailWagon };

struct VehicleMotionParticle {
    std::string effect;
    // Authored local coordinates. Flip X when the body is loaded mirrored.
    float x{}, y{}, z{};
    bool joint{};
};

struct VehicleMotionAnimation {
    std::filesystem::path mesh_path, clip_path;
    // Authored movement rate. Native frame advance is seconds * speed / 100 * rate.
    float rate{30};
};

struct VehicleMotionTrainOffsets {
    // Signed additions to the model's max Z and min Z, respectively, in metres.
    std::optional<float> forward_bbox_correction, backward_bbox_correction;
    // Distances used to sample a car's heading on track, in metres.
    std::optional<float> forward_axis_distance, backward_axis_distance;
};

struct VehicleMotionScript {
    VehicleMotionKind kind{VehicleMotionKind::Unsupported};
    bool steam{};
    std::filesystem::path mesh_path, material_path;
    std::optional<float> speed_kmh;
    std::vector<VehicleMotionParticle> particles;
    std::optional<VehicleMotionAnimation> animation;
    VehicleMotionTrainOffsets train;
    std::vector<std::string> diagnostics;
};

// Reads one explicitly selected vehicle definition. Missing assets are reported
// in diagnostics. Returned paths retain their spelling under a mounted media
// root so the renderer can use them to resolve media-relative textures.
VehicleMotionScript read_vehicle_motion_script(
    const std::filesystem::path& vehicle_script, const std::filesystem::path& media_root);

}
