#pragma once

#include "terrain_scene.h"

#include <cstddef>
#include <optional>

namespace native_viewer {

// Owns the contents of a private C3D managed mesh. The host owns the mesh
// object's storage and must outlive the preview.
class NativePreviewAnimation {
public:
    // Stock citizens use the 72-bone worker shader, with their 0.1 scale
    // applied by the node just like the normal animated model scale.
    NativePreviewAnimation(EngineHost& host, void* private_mesh, const std::filesystem::path& naf,
                           SceneVector position, SceneVector rotation, float scale = 1.f,
                           bool worker_skin = false);
    ~NativePreviewAnimation();
    NativePreviewAnimation(const NativePreviewAnimation&) = delete;
    NativePreviewAnimation& operator=(const NativePreviewAnimation&) = delete;

    // Transformed bind-pose bounds for initial framing.
    ModelBounds bounds() const noexcept { return bounds_; }
    int frame_count() const noexcept { return frame_count_; }
    int source_fps() const noexcept { return source_fps_; }
    void set_motion(SceneVector position, SceneVector rotation, double source_frame);
    float frame(const PreviewTime& time) const noexcept;
    std::optional<std::array<float,16>> bone_matrix(const std::string& bone, const PreviewTime& time) const;
    void draw(void* shader, const PreviewTime& time) const;

    struct WorkerDraw {
        NativePreviewAnimation* clip;
        SceneVector position, rotation;
        float frame;
    };
    static void draw_workers(void* shader, const PreviewTime& time, std::span<const WorkerDraw> workers);

private:
    void draw_passes(void* shader, const PreviewTime& time, std::span<const WorkerDraw> workers) const;
    using MeshDestroy = void (*)(void*);
    using NodeTransform = void (*)(void*, const SceneVector*, const SceneVector*, const SceneVector*);
    void set_transform(SceneVector position, SceneVector rotation);

    EngineHost& host_;
    void* mesh_;
    MeshDestroy destroy_;
    NodeTransform transform_{};
    alignas(16) mutable std::array<std::byte, 0xc0> node_{};
    ModelBounds bounds_{};
    float scale_{1.f};
    bool worker_skin_{};
    int frame_count_{}, source_fps_{};
    std::optional<float> motion_frame_;
};

} // namespace native_viewer
