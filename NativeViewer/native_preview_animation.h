#pragma once

#include "terrain_scene.h"

#include <cstddef>

namespace native_viewer {

// Owns the contents of a private C3D managed mesh. The host owns the mesh
// object's storage and must outlive the preview.
class NativePreviewAnimation {
public:
    NativePreviewAnimation(EngineHost& host, void* private_mesh, const std::filesystem::path& naf,
                           SceneVector position, SceneVector rotation);
    ~NativePreviewAnimation();
    NativePreviewAnimation(const NativePreviewAnimation&) = delete;
    NativePreviewAnimation& operator=(const NativePreviewAnimation&) = delete;

    // Transformed bind-pose bounds for initial framing.
    ModelBounds bounds() const noexcept { return bounds_; }
    int frame_count() const noexcept { return frame_count_; }
    int source_fps() const noexcept { return source_fps_; }
    float frame(const PreviewTime& time) const noexcept;
    void draw(void* shader, const PreviewTime& time) const;

private:
    using MeshDestroy = void (*)(void*);
    EngineHost& host_;
    void* mesh_;
    MeshDestroy destroy_;
    alignas(16) mutable std::array<std::byte, 0xc0> node_{};
    ModelBounds bounds_{};
    int frame_count_{}, source_fps_{};
};

} // namespace native_viewer
