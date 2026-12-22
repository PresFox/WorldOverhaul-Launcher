#include "native_preview_animation.h"

#include "engine_host.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <fstream>
#include <limits>
#include <string>
#include <unordered_set>
#include <vector>

namespace native_viewer {
namespace {

constexpr std::size_t track_name_bytes = 64;
constexpr std::size_t matrix_bytes = 64;
constexpr std::size_t clip_header_bytes = 32;
constexpr std::size_t max_clip_bytes = 256 * 1024 * 1024;
constexpr unsigned max_tracks = 32767;
constexpr std::int16_t max_draw_bones = 24;
constexpr std::int16_t max_worker_draw_bones = 72;

template<class T>
T read_value(const void* data, std::size_t offset) {
    T value{};
    std::memcpy(&value, static_cast<const std::byte*>(data) + offset, sizeof(value));
    return value;
}

bool finite(SceneVector v) {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}

struct NativeClip {
    std::vector<char> bytes;
    std::unordered_set<std::string> track_names;
    unsigned frames{}, fps{};
};

NativeClip read_clip(const std::filesystem::path& path) {
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    const auto length = input.tellg();
    if (length < static_cast<std::streamoff>(clip_header_bytes) ||
        length > static_cast<std::streamoff>(max_clip_bytes))
        throw std::invalid_argument("Cannot read NAF animation or its size is outside the preview range");

    NativeClip clip;
    clip.bytes.resize(static_cast<std::size_t>(length));
    input.seekg(0);
    if (!input.read(clip.bytes.data(), static_cast<std::streamsize>(clip.bytes.size())))
        throw std::invalid_argument("Could not read the complete NAF animation");
    const auto* data = clip.bytes.data();
    constexpr char magic[] = "B3DAM\0" "10";
    if (std::memcmp(data, magic, 8) != 0)
        throw std::invalid_argument("Animation must be a version 10 NAF clip");
    const auto track_count = read_value<std::uint32_t>(data, 0x0c);
    clip.fps = read_value<std::uint32_t>(data, 0x10);
    clip.frames = read_value<std::uint32_t>(data, 0x18);
    const auto stride = track_name_bytes + std::uint64_t{clip.frames} * matrix_bytes;
    if (!track_count || track_count > max_tracks || !clip.frames || !clip.fps || clip.fps > 1000 ||
        clip_header_bytes + track_count * stride != clip.bytes.size())
        throw std::invalid_argument("NAF animation header and sample data do not agree");

    for (unsigned index = 0; index < track_count; ++index) {
        const auto* track = data + clip_header_bytes + index * stride;
        const auto* end = std::find(track, track + track_name_bytes, '\0');
        if (end == track || end == track + track_name_bytes || !clip.track_names.emplace(track, end).second)
            throw std::invalid_argument("NAF track names must be nonempty, terminated and unique");
        for (auto offset = track_name_bytes; offset < stride; offset += sizeof(float))
            if (!std::isfinite(read_value<float>(track, offset)))
                throw std::invalid_argument("NAF track contains a nonfinite matrix");
    }
    return clip;
}

void validate_binding(void* mesh, const NativeClip& clip, bool worker_skin) {
    // Loaded 1.2.0.9 C3D_MESH node table and animated draw group's palette.
    // The animation loader allocates by track count but indexes by mesh node.
    constexpr std::size_t mesh_node_count = 0x44, mesh_nodes = 0x58, node_stride = 0xf8;
    constexpr std::size_t node_name = 0x08, node_geometry = 0xe8;
    constexpr std::size_t geometry_group_count = 0x0c, geometry_groups = 0x30, group_stride = 0x18;
    constexpr std::size_t group_palette_count = 0x0a, group_palette = 0x10;
    const auto count = read_value<std::uint32_t>(mesh, mesh_node_count);
    const auto* nodes = read_value<const std::byte*>(mesh, mesh_nodes);
    if (!nodes || !count || count > 65536)
        throw std::invalid_argument("Animated NMF has no valid native node table");

    std::vector<bool> matched(count);
    for (unsigned index = 0; index < count; ++index) {
        const auto* node = nodes + index * node_stride;
        if (read_value<std::uint32_t>(node, 0) != 1) continue;
        const auto* name = reinterpret_cast<const char*>(node + node_name);
        const auto* end = std::find(name, name + track_name_bytes, '\0');
        if (end == name + track_name_bytes)
            throw std::invalid_argument("Animated NMF bone name is unterminated");
        matched[index] = clip.track_names.contains(std::string(name, end));
        if (matched[index] && index >= clip.track_names.size())
            throw std::invalid_argument("Animated NMF bone index exceeds the native NAF binding table");
    }

    bool has_skin = false;
    for (unsigned index = 0; index < count; ++index) {
        const auto* node = nodes + index * node_stride;
        if (read_value<std::uint32_t>(node, 0) != 0) continue;
        const auto* geometry = read_value<const std::byte*>(node, node_geometry);
        if (!geometry)
            throw std::invalid_argument("Animated NMF geometry is missing");
        const auto group_count = read_value<std::uint32_t>(geometry, geometry_group_count);
        const auto* groups = read_value<const std::byte*>(geometry, geometry_groups);
        if (group_count > 65536 || (group_count && !groups))
            throw std::invalid_argument("Animated NMF draw group table is invalid");
        for (unsigned group_index = 0; group_index < group_count; ++group_index) {
            const auto* group = groups + group_index * group_stride;
            const auto palette_count = read_value<std::int16_t>(group, group_palette_count);
            const auto* palette = read_value<const std::uint16_t*>(group, group_palette);
            if (palette_count <= 0 || palette_count > (worker_skin ? max_worker_draw_bones : max_draw_bones) || !palette)
                throw std::invalid_argument(worker_skin ? "Worker NMF draw group needs a native skin palette of 1..72 bones"
                    : "Animated NMF draw group needs a native skin palette of 1..24 bones");
            for (int bone = 0; bone < palette_count; ++bone) {
                if (palette[bone] >= count || !matched[palette[bone]])
                    throw std::invalid_argument("Animated NMF skin palette references a bone without a matching NAF track");
            }
            has_skin = true;
        }
    }
    if (!has_skin)
        throw std::invalid_argument("Animated NMF contains no skinned draw groups");
}

ModelBounds transformed_bounds(EngineHost& host, void* mesh, void* node) {
    ModelBounds local{};
    host.resolve<void* (*)(void*, ModelBounds*)>("?GetEntireMeshBoudingBox@C3D_MESH@@QEAA?AVC3DBBOX@@XZ")
        (mesh, &local);
    if (!finite(local.minimum) || !finite(local.maximum) ||
        local.minimum.x > local.maximum.x || local.minimum.y > local.maximum.y || local.minimum.z > local.maximum.z)
        throw std::invalid_argument("Animated NMF has invalid bind-pose bounds");
    alignas(16) std::array<float, 16> matrix{};
    host.resolve<void* (*)(void*, float*)>("?GetMatrix@C3D_NODE@@QEAA?AVC3DMATRIX@@XZ")(node, matrix.data());
    const auto transform = host.resolve<SceneVector* (*)(SceneVector*, const SceneVector*, const float*)>(
        "?C3DVec3TransformCoord@@YAPEAVC3DVECTOR3@@PEAV1@PEBV1@PEBVC3DMATRIX@@@Z");
    const float infinity = std::numeric_limits<float>::infinity();
    ModelBounds result{{infinity, infinity, infinity}, {-infinity, -infinity, -infinity}};
    for (float x : {local.minimum.x, local.maximum.x}) {
        for (float y : {local.minimum.y, local.maximum.y}) {
            for (float z : {local.minimum.z, local.maximum.z}) {
                const SceneVector corner{x, y, z};
                SceneVector point{};
                transform(&point, &corner, matrix.data());
                if (!finite(point))
                    throw std::invalid_argument("Animated model transform produces invalid bounds");
                result.minimum = {std::min(result.minimum.x, point.x), std::min(result.minimum.y, point.y),
                                  std::min(result.minimum.z, point.z)};
                result.maximum = {std::max(result.maximum.x, point.x), std::max(result.maximum.y, point.y),
                                  std::max(result.maximum.z, point.z)};
            }
        }
    }
    return result;
}

template<class Fn>
Fn shader_method(void* shader, std::size_t byte_offset) {
    return reinterpret_cast<Fn>((*static_cast<void***>(shader))[byte_offset / sizeof(void*)]);
}

} // namespace

NativePreviewAnimation::NativePreviewAnimation(EngineHost& host, void* private_mesh,
                                               const std::filesystem::path& naf,
                                               SceneVector position, SceneVector rotation, float scale, bool worker_skin)
    : host_(host), mesh_(private_mesh), destroy_(host.resolve<MeshDestroy>("?Destroy@C3D_MESH@@QEAAXXZ")),
      scale_(scale), worker_skin_(worker_skin) {
    if (!mesh_) throw std::invalid_argument("Animation requires a private loaded NMF");
    try {
        if (!finite(position) || !finite(rotation))
            throw std::invalid_argument("Animation position and rotation must be finite");
        if (!std::isfinite(scale_) || scale_ <= 0.f)
            throw std::invalid_argument("Animation scale must be finite and positive");
        auto clip = read_clip(naf);
        validate_binding(mesh_, clip, worker_skin_);
        host_.resolve<void* (*)(void*)>("??0C3D_NODE@@QEAA@XZ")(node_.data());
        transform_ = host_.resolve<NodeTransform>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z");
        set_transform(position, rotation);
        bounds_ = transformed_bounds(host_, mesh_, node_.data());
        host_.resolve<void (*)(void*, int)>("?AnimationAllocate@C3D_MESH@@QEAAXH@Z")(mesh_, 1);
        host_.resolve<void (*)(void*, unsigned, char*)>("?AnimationLoadFromMemory@C3D_MESH@@QEAAXIPEAD@Z")
            (mesh_, 0, clip.bytes.data());
        frame_count_ = host_.resolve<int (*)(void*, int)>("?AnimationGetNumFrames@C3D_MESH@@QEAAHH@Z")(mesh_, 0);
        if (frame_count_ != static_cast<int>(clip.frames))
            throw std::runtime_error("C3D did not bind the NAF frame range");
        source_fps_ = static_cast<int>(clip.fps);
    } catch (...) {
        destroy_(mesh_);
        throw;
    }
}

NativePreviewAnimation::~NativePreviewAnimation() {
    destroy_(mesh_);
}

void NativePreviewAnimation::set_transform(SceneVector position, SceneVector rotation) {
    alignas(16) const SceneVector at = position;
    alignas(16) const SceneVector angles = rotation;
    alignas(16) const SceneVector scale{scale_, scale_, scale_};
    transform_(node_.data(), &at, &angles, &scale);
}

void NativePreviewAnimation::set_motion(SceneVector position, SceneVector rotation, double source_frame) {
    if (!finite(position) || !finite(rotation) || !std::isfinite(source_frame))
        throw std::invalid_argument("Animation motion requires finite position, rotation and source frame");
    auto sample = std::fmod(source_frame, static_cast<double>(frame_count_));
    if (sample < 0) sample += frame_count_;
    motion_frame_ = static_cast<float>(std::min(sample, static_cast<double>(frame_count_ - 1)));
    set_transform(position, rotation);
}

float NativePreviewAnimation::frame(const PreviewTime& time) const noexcept {
    if (motion_frame_) return *motion_frame_;
    if (!time.controlled) return 0.f;
    // Keep exact loop boundaries even when the clip and timeline rates differ.
    const auto period = std::int64_t(frame_count_) * time.fps;
    const double sample = double((time.frame * source_fps_) % period) / time.fps;
    return static_cast<float>(std::min(sample, static_cast<double>(frame_count_ - 1)));
}

std::optional<std::array<float,16>> NativePreviewAnimation::bone_matrix(
    const std::string& bone, const PreviewTime& time) const {
    // The exported C++ method returns a matrix by value on x64. C3D leaves
    // the hidden return buffer untouched when the draw palette lacks a name.
    using Sample = float* (*)(void*, float*, const char*, int, float, int, int, int, float, bool);
    const auto sample=host_.resolve<Sample>(
        "?GetBoneMatrixForAnimation@C3D_MESH@@QEAA?AVC3DMATRIX@@PEADHMHHHM_N@Z");
    alignas(16) std::array<float,16> matrix;
    matrix.fill(std::numeric_limits<float>::quiet_NaN());
    sample(mesh_,matrix.data(),bone.c_str(),0,frame(time),0,-1,0,0.f,false);
    for(const auto value:matrix)if(!std::isfinite(value))return std::nullopt;
    return matrix;
}

void NativePreviewAnimation::draw(void* shader, const PreviewTime& time) const {
    draw_passes(shader,time,{});
}

void NativePreviewAnimation::draw_workers(void* shader, const PreviewTime& time, std::span<const WorkerDraw> workers) {
    if (workers.empty()) return;
    for (const auto& worker : workers)
        if (!worker.clip || !worker.clip->worker_skin_ || &worker.clip->host_ != &workers.front().clip->host_)
            throw std::invalid_argument("Worker draw requires a bound citizen clip from the current engine");
    workers.front().clip->draw_passes(shader,time,workers);
}

void NativePreviewAnimation::draw_passes(void* shader, const PreviewTime& time, std::span<const WorkerDraw> workers) const {
    if (!shader) throw std::invalid_argument("Animation requires the C3D model shader");
    using Void = void (*)(void*);
    auto* middlepoint = host_.middlepoint();
    const auto set_node = host_.resolve<void (*)(void*, void*, bool, bool, bool, float)>(
        "?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z");
    const auto render = host_.resolve<void (*)(void*, int, float, int, bool, bool, void*, float, int, int,
                                               float, bool, float)>(
        "?RenderAnimation@C3D_MESH@@QEAAXHMH_N0PEAV1@MHHM0M@Z");
    host_.resolve<void (*)(void*, void*, const char*)>(
        "?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")
        (middlepoint, shader, worker_skin_ ? "BumpAnimWorker" : "BumpAnim");
    host_.resolve<Void>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ")(middlepoint);
    if (worker_skin_) {
        // The game uses ScaleFactorWorker for screen-size adjustment. Keep
        // it at one, since this preview already scales the scene node.
        const auto scale_handle = shader_method<const char* (*)(void*, const char*)>(shader, 0x50)
            (shader, "ScaleFactorWorker");
        if (!scale_handle) throw std::runtime_error("C3D BumpAnimWorker has no ScaleFactorWorker parameter");
        host_.resolve<void (*)(void*, const char*, float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")
            (middlepoint, scale_handle, 1.f);
        host_.resolve<Void>("?RenderingSetDefaultMaterial@C3D_MIDDLEPOINT@@QEAAXXZ")(middlepoint);
    }
    const auto passes = shader_method<unsigned (*)(void*)>(shader, 0x30)(shader);
    for (unsigned pass = 0; pass < passes; ++pass) {
        shader_method<void (*)(void*, unsigned, int)>(shader, 0x40)(shader, pass, -1);
        const auto issue = [&](const NativePreviewAnimation& animation) {
            set_node(middlepoint, animation.node_.data(), true, true, false, 0.f);
            render(animation.mesh_, 0, animation.frame(time), 0, true, worker_skin_, nullptr, 0.f, -1, 0, 0.f, worker_skin_, -1.f);
        };
        if (workers.empty()) issue(*this);
        // Share the worker shader and its 72-bone palette setup across the crowd.
        // Each pose is consumed immediately before the clip is reused.
        for (const auto& worker : workers) {
            worker.clip->set_motion(worker.position,worker.rotation,worker.frame);
            issue(*worker.clip);
        }
        shader_method<Void>(shader, 0x48)(shader);
    }
    shader_method<Void>(shader, 0x38)(shader);
    if (!passes) throw std::runtime_error(worker_skin_ ? "C3D BumpAnimWorker has no render passes"
        : "C3D BumpAnim has no render passes");
}

} // namespace native_viewer
