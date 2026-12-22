#include "scene_citizen.h"
#include "../NativeSupport/core/citizens/rig_check.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <fstream>
#include <numbers>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
namespace rig = world_overhaul::core::citizens::rig;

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

SceneCitizenClip checked_clip(SceneCitizenCache& cache, const fs::path& mesh, const fs::path& path) {
    if (path.empty())
        throw std::invalid_argument("No matching animation for " + mesh.filename().string() +
            ". Supply a walk or idle clip, or choose an explicit animation.");
    auto clip = cache.clips.find(path);
    if (clip == cache.clips.end()) {
        const auto header = read_clip_header(path);
        clip = cache.clips.emplace(path,SceneCitizenClip{path,header.frames,header.fps}).first;
    }
    if (!cache.compatible.contains({mesh,path})) {
        auto [bones,inserted] = cache.bones.try_emplace(mesh);
        if (inserted && !rig::ReadMeshBones(mesh,bones->second))
            throw std::invalid_argument("Cannot read the skeleton of " + mesh.filename().string());
        std::vector<std::string> tracks;
        std::uint32_t frames{};
        if (!rig::ReadClipTracks(path,tracks,frames) || !rig::Fits(bones->second,tracks))
            throw std::invalid_argument("Animation " + path.filename().string() +
                " does not fit the skeleton of " + mesh.filename().string());
        cache.compatible.emplace(mesh,path);
    }
    return clip->second;
}

bool finite(const SceneCitizen& citizen) {
    return std::isfinite(citizen.x) && std::isfinite(citizen.z) &&
        (!citizen.yaw || std::isfinite(*citizen.yaw)) &&
        std::isfinite(citizen.to_x) && std::isfinite(citizen.to_z) && std::isfinite(citizen.speed);
}

// Workers wrap at frameCount - 1. The last sample closes the loop for interpolation,
// so a dance with 193 samples at 30 fps takes 6.4 seconds, not 193/30.
double intervals(const SceneCitizenClip& clip, const SceneCitizenAnimation& step) {
    return std::max(1.,double(clip.frames)-1.-step.start_frame);
}

} // namespace

std::optional<SceneCitizenAsset> prepare_scene_citizen(const CitizenPreviewCatalogue& catalogue,
    const fs::path& media_root, const SceneCitizen& citizen, SceneSeason season, SceneCitizenCache* shared) {
    if (!finite(citizen) || citizen.speed < 0.f)
        throw std::invalid_argument("Scene citizen coordinates and speed must be finite and speed nonnegative");
    const auto season_number = static_cast<int>(season) + 1;
    if (season_number < 1 || season_number > 3)
        throw std::invalid_argument("Scene citizen season is invalid");
    const auto& model = citizen.model;
    std::optional<CitizenPreviewLook> look;
    if (!model.file.empty()) {
        // A stock mesh named by path still inherits its own walk and idle.
        look = catalogue.named(model.file,citizen.seed);
        if (!look) {
            look.emplace();
            look->mesh_path = model.file;
            const auto stem = model.file.stem().u8string();
            look->model_id.assign(stem.begin(),stem.end());
        }
    } else if (!model.id.empty()) {
        look = catalogue.named(model.id,citizen.seed);
        if (!look) throw std::invalid_argument("Unknown or unavailable citizen model or list '" + model.id + "'");
    } else {
        look = catalogue.select(citizen.era,season_number,citizen.seed,true);
        if (!look) return std::nullopt;
    }
    if (!model.skin.empty()) look->material_path = model.skin;
    if (look->material_path.empty() || !fs::is_regular_file(look->material_path))
        throw std::invalid_argument("Supply a valid MTL or DDS skin for " + look->model_id);
    look->material_is_texture = _wcsicmp(look->material_path.extension().c_str(),L".dds") == 0;
    look->scale = model.scale;
    if (!model.walk.empty()) look->walk_clip_path = model.walk;
    if (!model.idle.empty()) look->idle_clip_path = model.idle;
    const auto media = media_directory(media_root);
    const auto resolve_clip = [&](const fs::path& path) {
        if (path.empty()) return fs::path{};
        return path.is_absolute() ? path.lexically_normal() : (media / path).lexically_normal();
    };
    SceneCitizenAsset asset{*look,resolve_clip(look->walk_clip_path),resolve_clip(look->idle_clip_path)};
    SceneCitizenCache local;
    auto& cache = shared ? *shared : local;
    if (citizen.animations.empty()) {
        const bool moving = citizen.speed > 0 &&
            std::hypot(double(citizen.to_x)-citizen.x,double(citizen.to_z)-citizen.z) > .000001;
        if (moving) {
            const auto clip = checked_clip(cache,look->mesh_path,asset.walk_animation_path);
            asset.walk_frame_count = clip.frames;
            asset.walk_source_fps = clip.fps;
        }
        if (!moving || !citizen.repeat) {
            const auto clip = checked_clip(cache,look->mesh_path,asset.idle_animation_path);
            asset.idle_frame_count = clip.frames;
            asset.idle_source_fps = clip.fps;
        }
    } else {
        double end{};
        for (const auto& step : citizen.animations) {
            const auto& path = step.file == "walk" ? asset.walk_animation_path :
                step.file == "idle" ? asset.idle_animation_path : step.file;
            auto clip = checked_clip(cache,look->mesh_path,path);
            if (step.start_frame >= clip.frames || !step.repeat || !std::isfinite(step.speed) || step.speed <= 0)
                throw std::invalid_argument("Invalid startFrame, repeat or speed for " + path.filename().string());
            end += intervals(clip,step) * step.repeat / (clip.fps * double(step.speed));
            clip.end_seconds = end;
            asset.sequence.push_back(std::move(clip));
        }
    }
    return asset;
}

SceneCitizenPose sample_scene_citizen(const SceneCitizenAsset& asset,
    const SceneCitizen& citizen, double elapsed_seconds) {
    if (!finite(citizen) || citizen.speed < 0.f || !std::isfinite(elapsed_seconds) || elapsed_seconds < 0.0)
        throw std::invalid_argument("Scene citizen sample needs finite coordinates, nonnegative speed and time");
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
    if (citizen.yaw) heading = *citizen.yaw * (std::numbers::pi_v<float> / 180.f);
    if (!asset.sequence.empty()) {
        // Absolute-time sampling keeps interactive playback, seeks and offline film frames in sync.
        const auto& sequence = asset.sequence;
        const double duration = sequence.back().end_seconds;
        const double time = citizen.loop ? std::fmod(elapsed_seconds,duration) : elapsed_seconds;
        const auto clip = std::upper_bound(sequence.begin(),sequence.end(),time,
            [](double seconds,const SceneCitizenClip& c) { return seconds < c.end_seconds; });
        if (clip == sequence.end())
            return {{x,preview_ground_elevation,z},heading,static_cast<float>(sequence.back().frames-1),
                    walking,sequence.size()-1};
        const auto index = static_cast<std::size_t>(clip-sequence.begin());
        const auto& step = citizen.animations.at(index);
        const double local = time - (index ? sequence[index-1].end_seconds : 0.);
        const double frame = step.start_frame + std::fmod(local*clip->fps*step.speed,intervals(*clip,step));
        return {{x,preview_ground_elevation,z},heading,static_cast<float>(std::min(frame,double(clip->frames-1))),
                walking,index};
    }
    constexpr double nominal_walk_speed = 1.4; // metres per second for the authored native walk cadence
    const auto frame_count = walking ? asset.walk_frame_count : asset.idle_frame_count;
    const auto fps = walking ? asset.walk_source_fps : asset.idle_source_fps;
    if (!frame_count || !fps) throw std::invalid_argument("Scene citizen asset has no valid animation timing");
    const double rate = walking ? double(citizen.speed) / nominal_walk_speed : 1.0;
    const double frame = std::fmod(elapsed_seconds * fps * rate, static_cast<double>(frame_count));
    return {{x, preview_ground_elevation, z}, heading, static_cast<float>(frame), walking, walking ? 1u : 0u};
}

} // namespace native_viewer
