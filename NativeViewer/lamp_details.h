#pragma once

#include "world_light_layout.h"
#include <functional>
#include <unordered_map>

namespace native_viewer {
class EngineHost;
struct SceneVector;

// Draw through the fixture pass. C3D owns the mesh and materials until the
// device is released. Supply the entire ordered wire list, including off lamps.
class LampWires {
public:
    void draw(EngineHost& host, std::span<const WorldLight> lamps, SceneVector eye, void* camera,
              const std::function<void(void* mesh, void* node)>& draw_mesh);

private:
    void* material(EngineHost& host, std::uint32_t rgb);
    void* mesh_{};
    void* specular_{};
    void* bump_{};
    std::unordered_map<std::uint32_t, void*> materials_;
    std::vector<std::size_t> order_;
};
}
