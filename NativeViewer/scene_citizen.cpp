#include "scene_citizen.h"

#include <array>
#include <cmath>
#include <cstdint>
#include <fstream>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;

constexpr std::uint64_t naf_header_bytes = 32;
constexpr std::uint64_t naf_track_name_bytes = 64;
constexpr std::uint64_t naf_matrix_bytes = 64;
constexpr std::uint64_t max_clip_bytes = 256ull * 1024ull * 1024ull;

std::uint32_t read_u32(const std::array<unsigned char, static_cast<std::size_t>(naf_header_bytes)>& bytes,
                       std::size_t offset) {
    return std::uint32_t(bytes[offset]) | (std::uint32_t(bytes[offset + 1]) << 8) |
        (std::uint32_t(bytes[offset + 2]) << 16) | (std::uint32_t(bytes[offset + 3]) << 24);
}

struct ClipHeader {
    std::uint32_t frames{}, fps{};
};

ClipHeader read_clip_header(const fs::path& path) {
    std::error_code ec;
    const auto size = fs::file_size(path, ec);
    if (ec || size < naf_header_bytes || size > max_clip_bytes)
        throw std::invalid_argument("Citizen NAF clip is missing, unreadable or outside the supported size range");
    std::ifstream input(path, std::ios::binary);
    std::array<unsigned char, static_cast<std::size_t>(naf_header_bytes)> bytes{};
    if (!input || !input.read(reinterpret_cast<char*>(bytes.data()), static_cast<std::streamsize>(bytes.size())))
        throw std::invalid_argument("Could not read the citizen NAF header");
    constexpr std::array<unsigned char, 8> magic{'B', '3', 'D', 'A', 'M', 0, '1', '0'};
    for (std::size_t i = 0; i < magic.size(); ++i)
        if (bytes[i] != magic[i]) throw std::invalid_argument("Citizen animation must be a version 10 NAF clip");
    const auto tracks = read_u32(bytes, 0x0c);
    const auto fps = read_u32(bytes, 0x10);
    const auto frames = read_u32(bytes, 0x18);
    if (!tracks || tracks > 32767 || !frames || !fps || fps > 1000)
        throw std::invalid_argument("Citizen NAF header has invalid track, frame or frame-rate values");
    const std::uint64_t stride = naf_track_name_bytes + std::uint64_t{frames} * naf_matrix_bytes;
    if (naf_header_bytes + std::uint64_t{tracks} * stride != size)
        throw std::invalid_argument("Citizen NAF header does not match the clip data size");
    return {frames, fps};
}

fs::path media_directory(const fs::path& path) {
    const auto absolute = fs::absolute(path).lexically_normal();
    if (absolute.filename() == "media_soviet") return absolute;
    return absolute / "media_soviet";
}

bool finite(const SceneCitizen& citizen) {
    return std::isfinite(citizen.x) && std::isfinite(citizen.z) &&
        std::isfinite(citizen.to_x) && std::isfinite(citizen.to_z) && std::isfinite(citizen.speed);
}

} // namespace

std::optional<SceneCitizenAsset> prepare_scene_citizen(const CitizenPreviewCatalogue& catalogue,
    const fs::path& media_root, const SceneCitizen& citizen, SceneSeason season) {
    if (!finite(citizen) || citizen.speed < 0.f)
        throw std::invalid_argument("Scene citizen coordinates and speed must be finite and speed nonnegative");
    const auto season_number = static_cast<int>(season) + 1;
    if (season_number < 1 || season_number > 3)
        throw std::invalid_argument("Scene citizen season is invalid");
    const auto look = catalogue.select(citizen.era, season_number, citizen.seed, true);
    if (!look) return std::nullopt;
    if (look->walk_clip_path.empty() || look->idle_clip_path.empty()) return std::nullopt;
    const auto media = media_directory(media_root);
    const auto resolve_clip = [&](const fs::path& path) {
        return path.is_absolute() ? path.lexically_normal() : (media / path).lexically_normal();
    };
    const auto walk_path = resolve_clip(look->walk_clip_path);
    const auto idle_path = resolve_clip(look->idle_clip_path);
    const auto walk_header = read_clip_header(walk_path);
    const auto idle_header = read_clip_header(idle_path);
    return SceneCitizenAsset{*look, walk_path, idle_path,
        walk_header.frames, walk_header.fps, idle_header.frames, idle_header.fps};
}

SceneCitizenPose sample_scene_citizen(const SceneCitizenAsset& asset,
    const SceneCitizen& citizen, double elapsed_seconds) {
    if (!finite(citizen) || citizen.speed < 0.f || !std::isfinite(elapsed_seconds) || elapsed_seconds < 0.0)
        throw std::invalid_argument("Scene citizen sample needs finite coordinates, nonnegative speed and time");
    if (!asset.walk_frame_count || !asset.walk_source_fps ||
        !asset.idle_frame_count || !asset.idle_source_fps)
        throw std::invalid_argument("Scene citizen asset has no valid animation timing");

    const double dx = double(citizen.to_x) - citizen.x;
    const double dz = double(citizen.to_z) - citizen.z;
    const double length = std::hypot(dx, dz);
    const bool has_route = citizen.speed > 0.f && length > 0.000001;
    const double travelled = has_route ? double(citizen.speed) * elapsed_seconds : 0.0;
    const bool walking = has_route && (citizen.repeat || travelled < length);
    double fraction = 0.0;
    float heading = 0.f;
    if (has_route) {
        if (citizen.repeat) {
            const double loop_length = 2.0 * length;
            const double along = std::fmod(travelled, loop_length);
            if (along <= length) {
                fraction = along / length;
                heading = static_cast<float>(std::atan2(dx, dz));
            } else {
                fraction = (loop_length - along) / length;
                heading = static_cast<float>(std::atan2(-dx, -dz));
            }
        } else {
            fraction = std::min(travelled / length, 1.0);
            heading = static_cast<float>(std::atan2(dx, dz));
        }
    }

    const float x = static_cast<float>(double(citizen.x) + dx * fraction);
    const float z = static_cast<float>(double(citizen.z) + dz * fraction);
    constexpr double nominal_walk_speed = 1.4; // metres per second for the authored native walk cadence
    const auto frame_count = walking ? asset.walk_frame_count : asset.idle_frame_count;
    const auto fps = walking ? asset.walk_source_fps : asset.idle_source_fps;
    const double rate = walking ? double(citizen.speed) / nominal_walk_speed : 1.0;
    const double frame = std::fmod(elapsed_seconds * fps * rate, static_cast<double>(frame_count));
    return {{x, preview_ground_elevation, z}, heading, static_cast<float>(frame), walking};
}

} // namespace native_viewer
